using System;
using System.Collections.Generic;

namespace RTS.Sim
{
    /// <summary>
    /// Infantry in civilian buildings. The building fights for them until they leave or it falls. Also lets infantry fire
    /// out of a transport that took the Gun Carrier path, and heals them in a Medevac.
    /// </summary>
    public class GarrisonSystem
    {
        readonly World _w;
        public GarrisonSystem(World w) { _w = w; }

        public bool CanEnter(Building b, Unit u)
        {
            if (b == null || b.Dead || b.Def.GarrisonSlots <= b.Garrison.Count || u.Def.Category != UnitCategory.Infantry) return false;
            return b.Garrison.Count > 0 ? b.Owner == u.Owner : _w.GetPlayer(b.Owner)?.IsNeutral ?? false;
        }

        public void Enter(Building b, Unit u)
        {
            b.Garrison.Add(u.Id);
            u.CarrierId = b.Id;
            u.DugIn = false; u.TargetId = 0;
            _w.Movement.Stop(u);
            u.CurrentOrder = Order.None; u.OrderQueue.Clear();
            u.Pos = b.Center; u.PrevPos = u.Pos;
            if (b.Owner != u.Owner) { b.OriginalOwner = b.Owner; b.Owner = u.Owner; }
            _w.Emit(new SimEvent { Type = SimEventType.Garrisoned, Player = u.Owner, EntityId = b.Id, OtherId = u.Id, Pos = b.Center });
        }

        public void Evacuate(Building b, float health = 1f)
        {
            foreach (var id in b.Garrison)
            {
                var u = _w.GetUnit(id);
                if (u == null) continue;
                u.CarrierId = 0;
                var cell = _w.FindFreeCellNear(new Vec2(b.Center.X, b.Origin.Y - 0.5f), u.MoveClass, 5, _w.TeamOf(u.Owner));
                u.Pos = cell.HasValue ? cell.Value.Center : b.Center; u.PrevPos = u.Pos;
                u.GuardPos = u.Pos; u.HasGuardPos = true;
                u.Hp *= health;
            }
            b.Garrison.Clear();
            GiveBack(b);
        }

        void GiveBack(Building b) { if (b.Def.GarrisonSlots > 0) b.Owner = b.OriginalOwner; }

        public void Remove(Building b, Unit u)
        {
            b.Garrison.Remove(u.Id);
            if (b.Garrison.Count == 0) GiveBack(b);
        }

        /// <summary>Fire that gets inside: shared between the people in the building.</summary>
        public void Burn(Building b, float damage, int sourceId)
        {
            float each = damage / Math.Max(1, b.Garrison.Count);
            foreach (var id in b.Garrison.ToArray())
            {
                var u = _w.GetUnit(id);
                if (u == null) continue;
                u.Hp -= each;
                if (u.Hp <= 0) _w.Kill(u, sourceId);
            }
        }

        public void Update(Building b)
        {
            foreach (var id in b.Garrison) FireFromInside(_w.GetUnit(id), b.Center);
        }

        /// <summary>Called every tick for a transport with passengers.</summary>
        public void Update(Unit carrier)
        {
            var path = carrier.PathDef;
            if (path == null || carrier.Disabled || !path.PassengersFire && !path.HealsPassengers) return;
            foreach (var id in carrier.Passengers)
            {
                var u = _w.GetUnit(id);
                if (u == null) continue;
                if (path.HealsPassengers) u.Hp = Math.Min(u.MaxHp, u.Hp + u.MaxHp * 0.06f * World.Dt);
                if (path.PassengersFire) FireFromInside(u, carrier.Pos);
            }
        }

        void FireFromInside(Unit u, Vec2 from)
        {
            if (u == null || !u.IsArmed || u.Stance == Stance.HoldFire) return;
            u.Pos = from;
            _w.Combat.TickWeapons(u, World.Dt);
            u.AcquireTimer -= World.Dt;
            var t = _w.Get(u.TargetId);
            bool valid = t != null && _w.IsEnemy(u.Owner, t.Owner) && _w.Combat.CanTarget(u, t) && _w.Combat.VisibleTo(t, _w.TeamOf(u.Owner)) && _w.Combat.InRange(u, t);
            if (!valid && u.AcquireTimer <= 0)
            {
                u.AcquireTimer = 0.6f;
                t = _w.Combat.FindTarget(u, from, _w.Combat.MaxRangeAny(u));
                u.TargetId = t?.Id ?? 0;
                valid = t != null;
            }
            if (valid) _w.Combat.Engage(u, t);
        }
    }
}
