using System;
using System.Collections.Generic;

namespace RTS.Sim
{
    /// <summary>State of wrecks, storms and the Last Stand. Kept in one class so that it is saved in one piece.</summary>
    [Serializable]
    public class BattlefieldState
    {
        public List<Wreck> Wrecks = new List<Wreck>();
        public float NextStorm = 260f;
        public float StormLeft;
        public bool StormWarned;
        // Last Stand
        public int Wave;
        public float NextWave = 150f;
        public bool WaveActive;
        public int WaveUnitsLeft;
    }

    /// <summary>Things that happen on the battlefield itself: wrecks to salvage, storms, and crystal that grows.</summary>
    public class BattlefieldSystem
    {
        public const int MaxSalvage = 3;
        const float WreckLife = 100f, StormWarning = 15f, StormLength = 40f;

        readonly World _w;
        public BattlefieldState State = new BattlefieldState();
        readonly List<Unit> _near = new List<Unit>();

        public BattlefieldSystem(World w) { _w = w; }

        public bool Storm => State.StormLeft > 0;

        /// <summary>How far units see now, compared with a clear day.</summary>
        public float SightFactor(bool air)
        {
            float f = _w.Settings.Has(Twist.Darkness) ? 0.65f : 1f;
            if (Storm) f *= air ? 0.4f : 0.6f;
            return f;
        }

        public void Update()
        {
            if (_w.Tick % 3 == 0) Salvage(World.Dt * 3);
            if (_w.Settings.Has(Twist.Storms)) UpdateStorm();
            if (_w.Settings.Has(Twist.LivingAurite)) UpdateCrystal();
        }

        // ------------------------------------------------------------------ Wrecks
        public void LeaveWreck(Unit u)
        {
            if (u.Def.Category != UnitCategory.Vehicle || u.Def.Cost < 350 || u.Def.Has(UnitAbility.Kamikaze)) return;
            var c = Int2.Floor(u.Pos);
            if (!MapData.IsLandPassable(_w.Map.Get(c))) return;
            if (State.Wrecks.Count >= 60) State.Wrecks.RemoveAt(0);
            State.Wrecks.Add(new Wreck { Id = _w.NextId++, Pos = u.Pos, Facing = u.Facing, DefId = u.DefId, TimeLeft = WreckLife });
            _w.Emit(new SimEvent { Type = SimEventType.WreckLeft, Player = -1, Pos = u.Pos, Text = u.DefId });
        }

        void Salvage(float dt)
        {
            for (int i = State.Wrecks.Count - 1; i >= 0; i--)
            {
                var wr = State.Wrecks[i];
                wr.TimeLeft -= dt;
                if (wr.TimeLeft <= 0) { State.Wrecks.RemoveAt(i); continue; }
                if (wr.TimeLeft > WreckLife - 2f) continue;    // still burning
                _w.Spatial.UnitsNear(wr.Pos, 1.0f, _near);
                Unit by = null;
                foreach (var u in _near)
                {
                    var p = _w.GetPlayer(u.Owner);
                    if (u.Def.Category != UnitCategory.Vehicle || u.Def.Has(UnitAbility.Harvester) || p == null || p.IsNeutral || p.IsHorde) continue;
                    // The Dominion wants a gun that can still be improved to have it.
                    if (by == null || KeepsGuns(p) && u.IsArmed && u.Salvage < MaxSalvage && !(by.IsArmed && by.Salvage < MaxSalvage)) by = u;
                }
                if (by == null) continue;
                Take(by, wr);
                State.Wrecks.RemoveAt(i);
            }
        }

        /// <summary>Some sides bolt salvaged guns onto their tanks, the others sell the metal.</summary>
        static bool KeepsGuns(Player p) => !Catalog.Faction(p.Faction).Precise;

        void Take(Unit u, Wreck wr)
        {
            var p = _w.GetPlayer(u.Owner);
            var e = new SimEvent { Type = SimEventType.Salvaged, Player = u.Owner, EntityId = u.Id, Pos = wr.Pos, Text = wr.DefId };
            if (KeepsGuns(p) && u.IsArmed && u.Salvage < MaxSalvage)
            {
                u.Salvage++;
                u.Hp = Math.Min(u.MaxHp, u.Hp + u.MaxHp * 0.1f);
            }
            else
            {
                float value = (Catalog.Unit(wr.DefId)?.Cost ?? 0) * (KeepsGuns(p) ? 0.15f : 0.2f);
                p.Credits += value;
                e.Value = value;
            }
            _w.Emit(e);
        }

        // ------------------------------------------------------------------ Storms
        void UpdateStorm()
        {
            var s = State;
            if (s.StormLeft > 0)
            {
                s.StormLeft -= World.Dt;
                if (s.StormLeft > 0) return;
                s.StormLeft = 0; s.StormWarned = false;
                s.NextStorm = _w.Time + _w.Rng.Range(170f, 280f);
                _w.Emit(new SimEvent { Type = SimEventType.StormEnded, Player = -1 });
                return;
            }
            if (!s.StormWarned && _w.Time >= s.NextStorm - StormWarning)
            {
                s.StormWarned = true;
                _w.Emit(new SimEvent { Type = SimEventType.StormWarning, Player = -1, Value = StormWarning });
            }
            if (_w.Time < s.NextStorm) return;
            s.StormLeft = StormLength;
            _w.Emit(new SimEvent { Type = SimEventType.StormStarted, Player = -1, Value = StormLength });
            // Aircraft that have a pad go home. The others fly on slowly.
            foreach (var u in _w.Units)
                if (!u.Dead && u.IsAir && u.AState == AirState.Flying && !u.Driven && u.Passengers.Count == 0) _w.Behavior.SetOrder(u, new Order(OrderType.Rearm, u.Pos), false);
        }

        // ------------------------------------------------------------------ Living aurite
        public bool Crystal(Vec2 p)
        {
            var c = Int2.Floor(p);
            if (!_w.Settings.Has(Twist.LivingAurite) || !_w.Map.InBounds(c.X, c.Y)) return false;
            int i = _w.Map.Index(c.X, c.Y);
            return _w.Map.OreKind[i] == 1 && _w.Map.Ore[i] > 200;
        }

        void UpdateCrystal()
        {
            var m = _w.Map;
            if (_w.Tick % World.TicksPerSecond == 0)
                foreach (var u in _w.Units)
                {
                    if (u.Dead || u.IsInside || u.Def.Category != UnitCategory.Infantry || !Crystal(u.Pos)) continue;
                    u.Hp -= 4; u.LastDamagedTime = _w.Time;
                    if (u.Hp <= 0) _w.Kill(u, 0);
                }
            if (_w.Tick % (World.TicksPerSecond * 3) != 0) return;
            var ripe = new List<int>();
            int covered = 0;
            for (int i = 0; i < m.Ore.Length; i++)
            {
                if (m.OreKind[i] != 1 || m.Ore[i] <= 0) continue;
                covered++;
                if (m.Ore[i] >= 450) ripe.Add(i); else m.Ore[i] += 45;
            }
            if (ripe.Count == 0 || covered > m.Ore.Length / 16) return;
            for (int k = 0; k < 2 + ripe.Count / 40; k++)
            {
                int i = ripe[_w.Rng.Range(0, ripe.Count)];
                int x = i % m.Width + _w.Rng.Range(-1, 2), y = i / m.Width + _w.Rng.Range(-1, 2);
                if (!m.InBounds(x, y)) continue;
                int j = m.Index(x, y);
                var t = m.Cells[j];
                if (m.Ore[j] > 0 || !MapData.IsLandPassable(t) || t == Terrain.Bridge || t == Terrain.Shallow || _w.BuildingGrid[j] != 0) continue;
                m.OreKind[j] = 1; m.Ore[j] = 90;
            }
        }
    }
}
