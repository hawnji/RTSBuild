using System;
using System.Collections.Generic;

namespace RTS.Sim
{
    /// <summary>
    /// Last Stand: wave after wave attacks from the edges of the map. The attackers have no base. Every fifth wave brings a
    /// hero. Survive the last wave to win.
    /// </summary>
    public class HordeSystem
    {
        const float Pause = 40f;            // seconds between waves
        const float Overrun = 150f;         // the next wave comes after this long even if the last one still stands

        readonly World _w;
        readonly List<Vec2> _gates = new List<Vec2>();
        public HordeSystem(World w) { _w = w; }

        BattlefieldState S => _w.Field.State;
        public bool Active => _w.Settings.Mode == GameMode.LastStand;

        public Player Attackers()
        {
            foreach (var p in _w.Players) if (p.IsHorde) return p;
            return null;
        }

        /// <summary>Adds the attackers to a new Last Stand world. Call after the players have been added.</summary>
        public void Setup(AIDifficulty difficulty)
        {
            var enemy = _w.Players[0].Faction == FactionId.Alliance ? FactionId.Dominion : FactionId.Alliance;
            int team = 0;
            foreach (var p in _w.Players) team = Math.Max(team, p.Team + 1);
            var h = _w.AddPlayer("The Horde", enemy, team, false, difficulty, enemy == FactionId.Alliance ? 0 : 1);
            h.IsAI = false; h.IsHorde = true; h.Credits = 0;
            h.StartCell = new Int2(_w.Map.Width / 2, _w.Map.Height / 2);
            foreach (var p in _w.Players) if (p != h && p.ColorIndex == h.ColorIndex) h.ColorIndex = 4;
        }

        public void Update()
        {
            if (!Active || _w.GameOver) return;
            var h = Attackers();
            if (h == null) return;
            if (_w.Tick % World.TicksPerSecond != 0) return;
            S.WaveUnitsLeft = 0;
            foreach (var u in _w.UnitsOf(h.Id)) S.WaveUnitsLeft++;
            if (S.WaveActive && S.WaveUnitsLeft <= S.Wave / 4)
            {
                S.WaveActive = false;
                S.NextWave = Math.Min(S.NextWave, _w.Time + Pause);
                _w.Emit(new SimEvent { Type = SimEventType.WaveCleared, Player = -1, Value = S.Wave });
                foreach (var p in _w.Players) if (!p.IsNeutral && !p.IsHorde && !p.Defeated && !p.Soldier) p.Credits += 300 + 60 * S.Wave;
            }
            if (S.Wave < _w.Settings.Waves && _w.Time >= S.NextWave)
            {
                S.Wave++;
                S.WaveActive = true;
                S.NextWave = _w.Time + Overrun;
                SendWave(h);
                _w.Emit(new SimEvent { Type = SimEventType.WaveIncoming, Player = -1, Value = S.Wave });
            }
            // Attackers that ran out of orders look for the next target.
            if (_w.Tick % (World.TicksPerSecond * 4) == 0)
                foreach (var u in new List<Unit>(_w.UnitsOf(h.Id)))
                    if (u.IsIdle && u.TargetId == 0) _w.Commands.AttackMove(new[] { u.Id }, h.Id, Target(u.Pos));
        }

        /// <summary>The last wave has been beaten.</summary>
        public bool Survived => S.Wave >= _w.Settings.Waves && !S.WaveActive && S.WaveUnitsLeft == 0;

        Vec2 Target(Vec2 from)
        {
            Vec2 best = _w.Map.Width > 0 ? new Vec2(_w.Map.Width / 2f, _w.Map.Height / 2f) : from; float bd = float.MaxValue;
            foreach (var b in _w.Buildings)
            {
                if (b.Dead || b.IsWallLike || b.Def.Role == BuildingRole.Civilian) continue;
                var p = _w.GetPlayer(b.Owner);
                if (p == null || p.IsNeutral || p.IsHorde) continue;
                float d = Vec2.Distance(b.Center, from);
                if (d < bd) { bd = d; best = b.Center; }
            }
            if (bd < float.MaxValue) return best;
            foreach (var u in _w.Units)
            {
                var p = _w.GetPlayer(u.Owner);
                if (u.Dead || p == null || p.IsNeutral || p.IsHorde) continue;
                float d = Vec2.Distance(u.Pos, from);
                if (d < bd) { bd = d; best = u.Pos; }
            }
            return best;
        }

        /// <summary>Places near the edge that ground vehicles can reach the bases from, away from the bases.</summary>
        void FindGates()
        {
            var m = _w.Map;
            var start = Int2.Floor(Target(new Vec2(m.Width / 2f, m.Height / 2f)));
            var from = _w.Pathfinder.NearestPassable(start, MoveClass.Vehicle, -99, 12);
            var seen = new bool[m.Width * m.Height];
            var q = new Queue<Int2>();
            q.Enqueue(from); seen[m.Index(from.X, from.Y)] = true;
            while (q.Count > 0)
            {
                var c = q.Dequeue();
                for (int d = 0; d < 4; d++)
                {
                    int nx = c.X + (d == 0 ? 1 : d == 1 ? -1 : 0), ny = c.Y + (d == 2 ? 1 : d == 3 ? -1 : 0);
                    if (!m.InBounds(nx, ny) || seen[m.Index(nx, ny)] || !m.PassableStatic(nx, ny, MoveClass.Vehicle)) continue;
                    seen[m.Index(nx, ny)] = true; q.Enqueue(new Int2(nx, ny));
                }
            }
            _gates.Clear();
            for (int pass = 0; pass < 2 && _gates.Count == 0; pass++)
                for (int y = 2; y < m.Height - 2; y += 3)
                    for (int x = 2; x < m.Width - 2; x += 3)
                    {
                        bool edge = x < 6 || y < 6 || x >= m.Width - 6 || y >= m.Height - 6;
                        if (!edge || !seen[m.Index(x, y)]) continue;
                        var p = new Vec2(x + 0.5f, y + 0.5f);
                        bool close = false;
                        foreach (var b in _w.Buildings) if (!b.Dead && !(_w.GetPlayer(b.Owner)?.IsNeutral ?? true) && b.DistanceTo(p) < (pass == 0 ? 26 : 12)) { close = true; break; }
                        if (!close) _gates.Add(p);
                    }
            if (_gates.Count == 0) _gates.Add(new Vec2(m.Width / 2f, m.Height / 2f));
        }

        void SendWave(Player h)
        {
            FindGates();
            int defenders = 0;
            foreach (var p in _w.Players) if (!p.IsNeutral && !p.IsHorde && !p.Defeated) defenders += p.Soldier ? 0 : 1;
            float scale = 0.7f + 0.3f * (int)h.Difficulty;
            float budget = (500 + 420 * S.Wave + 28 * S.Wave * S.Wave) * scale * (0.4f + 0.6f * Math.Max(1, defenders));
            var pool = new List<UnitDef>();
            foreach (var id in Catalog.Faction(h.Faction).Units)
            {
                var u = Catalog.Unit(id);
                if (u.Weapons.Count == 0 || u.Tier > 1 + S.Wave / 3 || u.Has(UnitAbility.Hero) || u.Has(UnitAbility.Harvester) || u.Has(UnitAbility.Transport) || u.Deposit != DepositKind.None) continue;
                if (u.Category == UnitCategory.Naval || u.Locomotor == Locomotor.Air) continue;
                if (u.Category == UnitCategory.Aircraft && S.Wave < 6) continue;
                var c = SkirmishAI.Classify(u);
                if (c.antiArmor < 0.3f && c.antiInf < 0.3f) continue;      // flak alone breaks no base
                pool.Add(u);
            }
            // Waves come from one side at first, later from two and three.
            int sides = Math.Min(_gates.Count, 1 + S.Wave / 4);
            var gates = new List<Vec2>();
            for (int i = 0; i < sides; i++) gates.Add(_gates[_w.Rng.Range(0, _gates.Count)]);
            var wave = new List<UnitDef>();
            if (S.Wave % 5 == 0) wave.Add(Catalog.HeroOf(h.Faction));
            while (budget > 100 && wave.Count < 60)
            {
                var u = pool[_w.Rng.Range(0, pool.Count)];
                if (u.Cost > budget + 100 && wave.Count > 0) { budget -= 60; continue; }
                wave.Add(u);
                budget -= u.Cost;
            }
            for (int i = 0; i < wave.Count; i++)
            {
                var gate = gates[i % gates.Count];
                var mc = wave[i].Category == UnitCategory.Infantry ? MoveClass.Foot : wave[i].Category == UnitCategory.Aircraft ? MoveClass.Air : MoveClass.Vehicle;
                var cell = _w.FindFreeCellNear(gate + _w.Rng.InsideCircle(3f), mc, 6);
                if (!cell.HasValue) continue;
                var u = _w.SpawnUnit(wave[i].Id, h.Id, cell.Value.Center);
                _w.Commands.AttackMove(new[] { u.Id }, h.Id, Target(u.Pos));
            }
        }
    }
}
