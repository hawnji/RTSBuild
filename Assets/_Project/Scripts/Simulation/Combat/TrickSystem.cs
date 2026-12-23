using System;
using System.Collections.Generic;

namespace RTS.Sim
{
    [Serializable]
    public class Mine
    {
        public int Id, Owner;
        public Vec2 Pos;
        public float Arming;          // seconds until it is live
    }

    /// <summary>
    /// What sets the three younger sides apart: mines, tunnels, stolen vehicles and fake buildings (Militia), projected copies
    /// and hacking (Mirror Corps), and champions that are trained for credits (Warlords).
    /// </summary>
    public class TrickSystem
    {
        public const int MaxMines = 30, MinesPerUse = 5, Copies = 4;
        public const float MineRadius = 1.3f, MineDamage = 170f, CopyTime = 40f, HackTime = 20f, TakeoverTime = 15f, AmbushBonus = 1.5f, CopyFragility = 3f;

        readonly World _w;
        readonly List<Unit> _near = new List<Unit>();
        public readonly List<Mine> Mines = new List<Mine>();

        public TrickSystem(World w) { _w = w; }

        public void Update()
        {
            for (int i = 0; i < _w.Units.Count; i++)
            {
                var u = _w.Units[i];
                if (u.Dead) continue;
                if (u.HackTimer > 0) HackRunsOut(u);
                if (u.CopyTimer > 0) { u.CopyTimer -= World.Dt; if (u.CopyTimer <= 0) Fade(u); }
            }
            foreach (var b in _w.Buildings) if (!b.Dead && b.HackTimer > 0) HackRunsOut(b);
            UpdateMines();
        }

        // ------------------------------------------------------------------ Mines
        void UpdateMines()
        {
            for (int i = Mines.Count - 1; i >= 0; i--)
            {
                var m = Mines[i];
                if (m.Arming > 0) { m.Arming -= World.Dt; continue; }
                if (_w.BuildingAtCell((int)m.Pos.X, (int)m.Pos.Y) != null) { Mines.RemoveAt(i); continue; }
                if ((_w.Tick + m.Id) % 3 != 0) continue;
                _w.Spatial.UnitsNear(m.Pos, 0.75f, _near);
                bool hit = false;
                foreach (var u in _near) if (!u.IsAir && !u.IsInside && u.MoveClass != MoveClass.Naval && _w.IsEnemy(m.Owner, u.Owner)) { hit = true; break; }
                if (!hit) continue;
                Mines.RemoveAt(i);
                _w.Powers.AreaDamage(m.Pos, MineRadius, MineDamage, "HE", m.Owner, 0, false);
                _w.Emit(new SimEvent { Type = SimEventType.Explosion, Player = m.Owner, Pos = m.Pos, Value = 1.2f, Text = "bombard" });
            }
        }

        public int MinesOf(int player) { int n = 0; foreach (var m in Mines) if (m.Owner == player) n++; return n; }

        public bool LayMines(Unit u, Vec2 pos)
        {
            bool any = false;
            for (int i = 0; i < MinesPerUse; i++)
            {
                var at = i == 0 ? pos : pos + Vec2.FromAngle(i * SMath.TwoPI / (MinesPerUse - 1)) * 1.3f;
                var c = Int2.Floor(at);
                if (!_w.Passable(c.X, c.Y, MoveClass.Vehicle) || _w.Bridges.At(c.X, c.Y) != 0 || Mines.Exists(m => Vec2.Distance(m.Pos, at) < 0.9f)) continue;
                if (MinesOf(u.Owner) >= MaxMines) Mines.RemoveAt(Mines.FindIndex(m => m.Owner == u.Owner));      // the oldest one goes
                Mines.Add(new Mine { Id = _w.NextId++, Owner = u.Owner, Pos = at, Arming = 2f });
                any = true;
            }
            return any;
        }

        /// <summary>A team sees its own mines, and those of others where it can detect hidden things.</summary>
        public bool MineVisible(Mine m, int team) => _w.TeamOf(m.Owner) == team || _w.Fog.IsVisible(team, m.Pos) && _w.Fog.Detected(team, m.Pos);

        // ------------------------------------------------------------------ Projected copies
        /// <summary>Copies look like the main tank of the side, or like the hero if a hero projects them.</summary>
        public bool Project(Unit u, float duration)
        {
            var def = Catalog.Unit(Catalog.Faction(u.Def.Faction).Tank);
            for (int i = 0; i < Copies; i++)
            {
                var cell = _w.FindFreeCellNear(u.Pos + Vec2.FromAngle(u.Facing + SMath.PI * 0.25f + i * SMath.PI * 0.5f) * 1.8f, MoveClass.Vehicle, 3, _w.TeamOf(u.Owner));
                if (!cell.HasValue) continue;
                var c = _w.SpawnUnit(u.Def.Has(UnitAbility.Hero) && i < 2 ? u.DefId : def.Id, u.Owner, cell.Value.Center + _w.Rng.InsideCircle(0.2f), u.Facing);
                c.CopyTimer = duration;
                c.GuardPos = c.Pos; c.HasGuardPos = true;
                var p = _w.GetPlayer(u.Owner);
                if (p != null) p.Stats.UnitsBuilt--;
                // They go where the projector's friends are going.
                foreach (var o in Friends(u, 5f))
                    if (o.CurrentOrder.Type == OrderType.AttackMove || o.CurrentOrder.Type == OrderType.Move) { _w.Behavior.SetOrder(c, new Order(OrderType.AttackMove, o.CurrentOrder.Pos), false); break; }
            }
            return true;
        }

        List<Unit> Friends(Unit u, float radius)
        {
            _w.Spatial.UnitsNear(u.Pos, radius, _near);
            return _near.FindAll(o => o != u && o.Owner == u.Owner && o.IsArmed && !o.IsAir);
        }

        /// <summary>A copy is gone without a wreck, and nobody gets credit for it.</summary>
        public void Fade(Unit u)
        {
            if (u.Dead) return;
            u.Dead = true;
            _w.Emit(new SimEvent { Type = SimEventType.CopyFaded, Player = -1, OtherId = u.Owner, EntityId = u.Id, Pos = u.Pos, Text = u.DefId });
        }

        // ------------------------------------------------------------------ Taking over what belongs to the enemy
        public bool CanHack(Entity t)
        {
            if (t == null || t.Dead || t.HackTimer > 0 || t.Invulnerable) return false;
            if (t is Building b) return b.IsDefense && b.BuildUp >= 1f && b.Def.Faction != FactionId.Neutral;
            var u = (Unit)t;
            return u.Def.Category == UnitCategory.Vehicle && u.Passengers.Count == 0 && !u.Driven && Takeable(u);
        }

        static bool Takeable(Unit u) => !u.Def.Has(UnitAbility.Hero) && !u.Def.Has(UnitAbility.Champion) && !u.Def.Has(UnitAbility.DeployToHQ);

        public bool Hack(Entity t, int player, float seconds)
        {
            if (!CanHack(t) || !_w.IsEnemy(player, t.Owner)) return false;
            if (t is Unit u && u.CopyTimer > 0) { Fade(u); return true; }
            int from = t.Owner;
            _w.ChangeOwner(t, player, Takeover.Hacked);
            t.HackedFrom = from; t.HackTimer = seconds;
            if (t is Unit moved) Settle(moved);
            return true;
        }

        void HackRunsOut(Entity e)
        {
            e.HackTimer -= World.Dt;
            if (e.HackTimer > 0) return;
            e.HackTimer = 0;
            var p = _w.GetPlayer(e.HackedFrom);
            if (p == null || p.Defeated) return;          // nobody is left to have it back
            if (e is Building b) b.Selling = false;
            _w.ChangeOwner(e, p.Id, Takeover.Returned);
            if (e is Unit u) Settle(u);
        }

        void Settle(Unit u)
        {
            _w.Movement.Stop(u);
            _w.Service.Release(u);
            u.DockId = 0; u.GuardPos = u.Pos; u.HasGuardPos = true;
            if (u.Def.Has(UnitAbility.Harvester)) u.HState = HarvestState.Idle;
        }

        public bool CanHijack(Unit thief, Entity t) =>
            t is Unit u && !u.Dead && thief.Def.Has(UnitAbility.Hijack) && u.Def.Category == UnitCategory.Vehicle && !u.IsInside && Takeable(u) && _w.IsEnemy(thief.Owner, u.Owner);

        /// <summary>Called every tick while a hijacker is after a vehicle. Returns false when it is over.</summary>
        public bool Hijack(Unit thief, int targetId)
        {
            var t = _w.GetUnit(targetId);
            if (!CanHijack(thief, t) || !_w.Combat.VisibleTo(t, _w.TeamOf(thief.Owner))) return false;
            if (Vec2.Distance(thief.Pos, t.Pos) > t.Radius + 0.75f)
            {
                if (!thief.Moving || (_w.Tick + thief.Id) % 8 == 0) _w.Movement.RequestMove(thief, t.Pos);
                return true;
            }
            if (t.CopyTimer > 0) { Fade(t); return false; }
            foreach (var id in t.Passengers.ToArray())
            {
                var p = _w.GetUnit(id);
                if (p == null) continue;
                p.CarrierId = 0; p.Pos = p.PrevPos = t.Pos + _w.Rng.InsideCircle(0.8f);
                if (!_w.Passable((int)p.Pos.X, (int)p.Pos.Y, p.MoveClass)) p.Pos = p.PrevPos = t.Pos;
            }
            t.Passengers.Clear();
            t.HackTimer = 0;
            _w.ChangeOwner(t, thief.Owner, Takeover.Stolen);
            Settle(t);
            thief.Dead = true;
            var me = _w.GetPlayer(thief.Owner);
            if (me != null) me.Stats.UnitsBuilt--;      // consumed, not lost
            return false;
        }

        /// <summary>The closest vehicle an idle hijacker goes for by itself.</summary>
        public Unit VehicleToSteal(Unit thief)
        {
            _w.Spatial.UnitsNear(thief.Pos, 7f, _near);
            Unit best = null; float bd = float.MaxValue;
            foreach (var t in _near)
            {
                if (!CanHijack(thief, t) || !_w.Combat.VisibleTo(t, _w.TeamOf(thief.Owner))) continue;
                float d = Vec2.Distance(thief.Pos, t.Pos) * (t.Moving ? 2f : 1f);
                if (d < bd) { bd = d; best = t; }
            }
            return best;
        }

        // ------------------------------------------------------------------ Tunnels
        public static bool FitsTunnel(Unit u) => !u.IsAir && u.MoveClass != MoveClass.Naval && !u.Def.Has(UnitAbility.Harvester) && !u.Driven &&
            (u.Def.Category == UnitCategory.Infantry || u.Def.Armor == ArmorType.Light);

        public bool IsTunnel(Entity e, int player) => e is Building b && !b.Dead && b.Def.Role == BuildingRole.Tunnel && b.BuildUp >= 1f && _w.IsAlly(b.Owner, player);

        /// <summary>Called every tick while a unit is on its way through. Returns false when it is over.</summary>
        public bool Travel(Unit u, int exitId)
        {
            var exit = _w.GetBuilding(exitId);
            if (!IsTunnel(exit, u.Owner) || !FitsTunnel(u)) return false;
            Building entry = exit; float bd = exit.DistanceTo(u.Pos);
            foreach (var b in _w.Buildings)
            {
                if (!IsTunnel(b, u.Owner)) continue;
                float d = b.DistanceTo(u.Pos);
                if (d < bd - 0.01f) { bd = d; entry = b; }
            }
            if (bd <= 1.6f)
            {
                _w.Movement.Stop(u);
                if (entry == exit) return false;
                var around = exit.Center + Vec2.FromAngle(u.Id * 2.4f) * 2f;
                var cell = _w.FindFreeCellNear(around, u.MoveClass, 5, _w.TeamOf(u.Owner));
                if (!cell.HasValue) return true;         // crowded at the other end: wait
                _w.Emit(new SimEvent { Type = SimEventType.Tunneled, Player = u.Owner, EntityId = u.Id, OtherId = exit.Id, Pos = u.Pos, Pos2 = cell.Value.Center });
                u.Pos = u.PrevPos = cell.Value.Center + _w.Rng.InsideCircle(0.25f);
                u.GuardPos = u.Pos; u.HasGuardPos = true; u.TargetId = 0;
                return false;
            }
            if (!u.Moving || (_w.Tick + u.Id) % 30 == 0)
                _w.Movement.RequestMove(u, new Vec2(SMath.Clamp(u.Pos.X, entry.Origin.X - 0.5f, entry.Origin.X + entry.W + 0.5f), SMath.Clamp(u.Pos.Y, entry.Origin.Y - 0.5f, entry.Origin.Y + entry.H + 0.5f)));
            return true;
        }

        /// <summary>A tunnel can be dug next to any own soldier, but not under the enemy's nose.</summary>
        public bool CanDigAt(int player, Vec2 center)
        {
            bool near = false;
            foreach (var u in _w.Spatial.UnitsNear(center, 6f, _w))
                if (u.Owner == player && !u.IsAir && u.MoveClass != MoveClass.Naval && u.CopyTimer <= 0) { near = true; break; }
            if (!near) return false;
            foreach (var b in _w.Buildings) if (!b.Dead && _w.IsEnemy(player, b.Owner) && b.DistanceTo(center) < 7f) return false;
            return true;
        }

        // ------------------------------------------------------------------ Champions
        /// <summary>How many champions follow a warlord: more with better halls.</summary>
        public int ChampionLimit(int player) => 10 + (_w.HasRole(player, BuildingRole.TechCenter, true) ? 4 : 0) + (_w.HasRole(player, BuildingRole.ResearchLab, true) ? 4 : 0);

        public int Champions(int player)
        {
            int n = 0;
            foreach (var u in _w.Units) if (!u.Dead && u.Owner == player && u.CopyTimer <= 0 && u.Def.Has(UnitAbility.Champion)) n++;
            var p = _w.GetPlayer(player);
            if (p != null) foreach (var q in p.Queues) foreach (var it in q) if (Catalog.Unit(it.DefId)?.Has(UnitAbility.Champion) == true) n += it.Count;
            return n;
        }

        public static bool CanTrain(Unit u) => u != null && !u.Dead && u.Rank < 2 && u.Def.Has(UnitAbility.Champion);
        public static int TrainCost(Unit u) => (int)(u.Def.Cost * (u.Rank == 0 ? 0.35f : 0.5f) / 10f) * 10;

        public bool Train(Unit u)
        {
            var p = _w.GetPlayer(u.Owner);
            int cost = TrainCost(u);
            if (!CanTrain(u) || p == null || p.Credits < cost) return false;
            p.Credits -= cost;
            u.Rank++;
            u.Xp = Math.Max(u.Xp, Math.Max(300, u.Def.Cost) * (u.Rank == 1 ? 1f : 2.5f));
            u.Hp = Math.Min(u.MaxHp, u.Hp + u.MaxHp * 0.25f);
            _w.Emit(new SimEvent { Type = SimEventType.Promoted, Player = u.Owner, EntityId = u.Id, Pos = u.Pos, Value = u.Rank });
            _w.Abilities.OnPromoted(u);
            return true;
        }
    }
}
