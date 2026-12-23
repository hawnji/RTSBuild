using System;
using System.Collections.Generic;

namespace RTS.Sim
{
    /// <summary>
    /// Repairs that need a place: vehicles drive onto a repair pad, stop, are repaired and drive off again; aircraft have a
    /// parking spot on the runway of their airfield, roll into its hangar for repairs and roll back out. Harvesters drive over
    /// the platform of a refinery in the same way.
    /// A unit keeps where it is in that in <see cref="Unit.ServiceStep"/>; the structure notes who holds its pad or hangar
    /// in <see cref="Building.Servicing"/>.
    /// </summary>
    public class ServiceSystem
    {
        public const int None = 0, Entering = 1, Inside = 2, Leaving = 3;
        const float VehicleRate = 0.08f, AircraftRate = 0.07f;     // share of full health per second
        const float TaxiSpeed = 1.5f;

        readonly World _w;
        readonly List<Unit> _near = new List<Unit>();

        public ServiceSystem(World w) { _w = w; }

        /// <summary>The unit on the pad or in the hangar, or null.</summary>
        public Unit Guest(Building b)
        {
            var u = _w.GetUnit(b.Servicing);
            if (u != null && u.ServiceId == b.Id && u.ServiceStep != None && !u.IsInside) return u;
            b.Servicing = 0;
            return null;
        }

        void Claim(Unit u, Building b, int step)
        {
            b.Servicing = u.Id; u.ServiceId = b.Id; u.ServiceStep = step;
        }

        /// <summary>Forgets the visit, wherever the unit is.</summary>
        public void Release(Unit u)
        {
            var b = _w.GetBuilding(u.ServiceId);
            if (b != null && b.Servicing == u.Id) b.Servicing = 0;
            u.ServiceId = 0; u.ServiceStep = None;
        }

        // ================================================================== Repair pads
        static IEnumerable<Int2> Entrances(Building d)
        {
            // The front and both sides are open; the workshop stands at the back.
            yield return new Int2(d.Origin.X + d.W / 2, d.Origin.Y - 1);
            yield return new Int2(d.Origin.X - 1, d.Origin.Y + d.H / 2);
            yield return new Int2(d.Origin.X + d.W, d.Origin.Y + d.H / 2);
        }

        Int2? Entrance(Building d, Unit u, Vec2 near, Int2? avoid)
        {
            int team = _w.TeamOf(u.Owner);
            Int2? best = null; float bd = float.MaxValue;
            foreach (var c in Entrances(d))
            {
                if (!_w.Passable(c.X, c.Y, u.MoveClass, team)) continue;
                float s = Vec2.Distance(c.Center, near) + (avoid.HasValue && avoid.Value == c ? 100f : 0f);
                if (avoid.HasValue)
                {
                    _w.Spatial.UnitsNear(c.Center, 1f, _near);
                    foreach (var o in _near) if (o != u && !o.IsAir) s += 5f;
                }
                if (s < bd) { bd = s; best = c; }
            }
            return best ?? _w.FindFreeCellNear(new Vec2(d.Center.X, d.Origin.Y - 0.5f), u.MoveClass, 4, team);
        }

        /// <summary>True on the open part of a repair pad, where somebody at the wheel may drive.</summary>
        public bool OnOpenPad(int x, int y, int team)
        {
            var d = _w.BuildingAtCell(x, y);
            if (d == null || d.Def.Role != BuildingRole.RepairDepot || d.BuildUp < 1f || _w.TeamOf(d.Owner) != team) return false;
            int mx = d.Origin.X + d.W / 2, my = d.Origin.Y + d.H / 2;
            return (x == mx && y <= my) || y == my;
        }

        /// <summary>One tick of the order to visit a repair pad. Returns true once there is nothing left to do.</summary>
        public bool VisitDepot(Unit u, Building d)
        {
            if (u.ServiceStep != None) return false;
            if (d == null || !_w.IsAlly(d.Owner, u.Owner) || u.Hp >= u.MaxHp) return true;
            var guest = Guest(d);
            float dist = Vec2.Distance(u.Pos, d.Center);
            if (guest != null || !d.Operational)
            {
                // Wait for a turn a few steps away, so that the one on the pad can get out.
                if (dist > 6f) { if (!u.Moving) _w.Movement.RequestMove(u, d.Center); }
                else if (dist < 5f && u.Moving) _w.Movement.Stop(u);
                return false;
            }
            var door = Entrance(d, u, u.Pos, null);
            if (!door.HasValue) return true;
            if (Vec2.Distance(u.Pos, door.Value.Center) < 0.8f || (!u.Moving && d.DistanceTo(u.Pos) < 1.4f))
            {
                _w.Movement.Stop(u);
                u.OrderedEntry = door.Value;
                Claim(u, d, Entering);
                u.Moving = true;
                return false;
            }
            if (!u.Moving || Vec2.Distance(u.MoveGoal, door.Value.Center) > 1f) _w.Movement.RequestMove(u, door.Value.Center);
            return false;
        }

        void LeaveDepot(Unit u, Building d)
        {
            var c = Entrance(d, u, u.Pos, u.OrderedEntry);
            u.ServicePoint = c.HasValue ? c.Value.Center : new Vec2(d.Center.X, d.Origin.Y - 0.5f);
            u.ServiceId = d.Id; u.ServiceStep = Leaving;
            u.Moving = true;
        }

        /// <summary>Moves a vehicle that is driving on or off a pad. Those few steps ignore the structure in the way.</summary>
        public void DriveOnPad(Unit u, float speed)
        {
            var d = _w.GetBuilding(u.ServiceId);
            if (d != null && d.Def.Role == BuildingRole.Refinery) { DriveOnDock(u, d, speed); return; }
            if (d == null || d.Def.Role != BuildingRole.RepairDepot || u.Driven) { Release(u); return; }
            if (u.ServiceStep != Leaving && (u.CurrentOrder.Type != OrderType.RepairAtDepot || u.CurrentOrder.TargetId != d.Id || !_w.IsAlly(d.Owner, u.Owner))) LeaveDepot(u, d);
            if (u.ServiceStep == Inside) { u.Speed = 0; u.Moving = false; return; }
            _w.Movement.PushAside(u);
            if (!Roll(u, u.ServiceStep == Entering ? d.Center : u.ServicePoint, Math.Min(speed, 1.8f), u.Def.TurnRate)) return;
            if (u.ServiceStep == Entering) { u.ServiceStep = Inside; u.Moving = false; u.Speed = 0; return; }
            Release(u);
            if (!u.PathPending) { u.Moving = false; u.Speed = 0; }
        }

        // ================================================================== Refineries
        // A lane with a ramp at both ends runs along the front of a refinery, over the pit in its middle. Harvesters drive
        // through it: up at one end, tip the load backwards into the pit, down at the other end.
        // DockLane and DockStop must match "Refinery" in Tools/BlenderModels/structures.py.
        public const float DockLane = 0.62f, DockStop = 0.4f;

        /// <summary>Cells from which a harvester can drive up, best first: both ends of the lane, then the front.</summary>
        static IEnumerable<Int2> DockCells(Building d, bool fromLeft)
        {
            int l = d.Origin.X - 1, r = d.Origin.X + d.W, y = d.Origin.Y;
            yield return new Int2(fromLeft ? l : r, y);
            yield return new Int2(fromLeft ? r : l, y);
            for (int k = 0; k < d.W; k++) yield return new Int2(fromLeft ? d.Origin.X + k : r - 1 - k, y - 1);
        }

        /// <summary>
        /// The cell where a harvester should start up the ramp. With next = 1 the one after its present choice, for when that
        /// cannot be reached.
        /// </summary>
        public Int2 DockEntrance(Building d, Unit u, int next)
        {
            int team = _w.TeamOf(u.Owner);
            Int2? first = null; bool passed = next == 0;
            foreach (var c in DockCells(d, u.Pos.X < d.Center.X))
            {
                if (!_w.Passable(c.X, c.Y, u.MoveClass, team)) continue;
                if (first == null) first = c;
                if (passed) return c;
                if (c == u.OrderedEntry) passed = true;
            }
            return first ?? new Int2(d.Origin.X + d.W / 2, d.Origin.Y - 1);
        }

        public void DriveOntoDock(Unit u, Building d)
        {
            // It faces the end where it will leave.
            int team = _w.TeamOf(u.Owner);
            bool right = _w.Passable(d.Origin.X + d.W, d.Origin.Y, u.MoveClass, team), left = _w.Passable(d.Origin.X - 1, d.Origin.Y, u.MoveClass, team);
            bool toRight = u.Pos.X < d.Center.X ? right || !left : right && !left;
            u.ServicePoint = new Vec2(d.Center.X + (toRight ? DockStop : -DockStop), d.Origin.Y + DockLane);
            Claim(u, d, Entering);
            u.Moving = true;
        }

        public void LeaveDock(Unit u, Building d)
        {
            int team = _w.TeamOf(u.Owner);
            Int2? to = null;
            foreach (var c in DockCells(d, SMath.Cos(u.Facing) < 0)) if (_w.Passable(c.X, c.Y, u.MoveClass, team)) { to = c; break; }
            if (to == null) to = _w.FindFreeCellNear(new Vec2(d.Center.X, d.Origin.Y - 0.5f), u.MoveClass, 4, team);
            u.ServicePoint = to.HasValue ? to.Value.Center : new Vec2(d.Center.X, d.Origin.Y - 0.5f);
            u.ServiceId = d.Id; u.ServiceStep = Leaving;
            u.Moving = true;
        }

        void DriveOnDock(Unit u, Building d, float speed)
        {
            if (u.ServiceStep != Leaving && (u.HState != HarvestState.Unloading || u.Owner != d.Owner || d.Selling)) LeaveDock(u, d);
            if (u.ServiceStep == Inside) { u.Speed = 0; u.Moving = false; return; }
            _w.Movement.PushAside(u);
            if (!Roll(u, u.ServicePoint, Math.Min(speed, 1.8f), u.Def.TurnRate)) return;
            if (u.ServiceStep == Entering)
            {
                float ahead = u.ServicePoint.X > d.Center.X ? 0f : SMath.PI;
                u.Facing = SMath.RotateTowards(u.Facing, ahead, u.Def.TurnRate * World.Dt);
                if (SMath.Abs(SMath.WrapAngle(ahead - u.Facing)) > 0.02f) return;
                u.ServiceStep = Inside; u.Moving = false; u.Speed = 0;
                return;
            }
            Release(u);
            if (!u.PathPending) { u.Moving = false; u.Speed = 0; }
        }

        /// <summary>Turns towards the point, then rolls to it. True on arrival.</summary>
        static bool Roll(Unit u, Vec2 goal, float speed, float turn)
        {
            var to = goal - u.Pos;
            float d = to.Length;
            if (d < 0.06f) { u.Speed = 0; return true; }
            u.Facing = SMath.RotateTowards(u.Facing, to.Angle, turn * World.Dt);
            if (SMath.Abs(SMath.WrapAngle(to.Angle - u.Facing)) > 0.35f) { u.Speed = 0; return false; }
            u.Speed = SMath.MoveTowards(u.Speed, speed, speed * 3f * World.Dt);
            u.Pos += to / d * Math.Min(u.Speed * World.Dt, d);
            return false;
        }

        /// <summary>Called a few times a second for every repair pad.</summary>
        public void DepotTick(Building d, Player p, float dt)
        {
            var guest = Guest(d);
            if (guest != null && guest.ServiceStep == Inside)
            {
                if (guest.Hp >= guest.MaxHp) LeaveDepot(guest, d);
                else Mend(guest, p, dt);
                return;
            }
            // Vehicles that ended up here in another way: somebody drives them, or did.
            _w.Spatial.UnitsNear(d.Center, 1.6f, _near);
            foreach (var u in _near)
            {
                if (u.Def.Category != UnitCategory.Vehicle || u.ServiceStep != None || !d.Covers((int)u.Pos.X, (int)u.Pos.Y) || !_w.IsAlly(u.Owner, d.Owner)) continue;
                if (u.Driven) { if (guest == null && u.Hp < u.MaxHp && Vec2.Distance(u.Pos, d.Center) < 0.9f) { Mend(u, p, dt); return; } continue; }
                if (u.Moving) continue;
                if (guest == null && u.Hp < u.MaxHp && u.CurrentOrder.Type == OrderType.None)
                {
                    u.CurrentOrder = new Order(OrderType.RepairAtDepot, Vec2.Zero, d.Id);
                    Claim(u, d, Entering); u.Moving = true;
                }
                else LeaveDepot(u, d);
                return;
            }
        }

        void Mend(Unit u, Player p, float dt)
        {
            float hp = Math.Min(u.MaxHp * VehicleRate * dt, u.MaxHp - u.Hp);
            float cost = u.Def.Cost * 0.2f * (hp / u.MaxHp);
            if (p.Credits < cost)
            {
                if (p.IsHuman && _w.Time - p.FundsCooldown > 8) { p.FundsCooldown = _w.Time; _w.Emit(new SimEvent { Type = SimEventType.InsufficientFunds, Player = p.Id }); }
                return;
            }
            p.Credits -= cost; p.Stats.CreditsSpent += cost;
            u.Hp = Math.Min(u.MaxHp, u.Hp + hp);
            _w.Emit(new SimEvent { Type = SimEventType.Repairing, Player = u.Owner, EntityId = u.Id, Pos = u.Pos });
        }

        // ================================================================== Airfields
        /// <summary>Saves from before the runways hold smaller airfields with four pads and no hangar to roll into.</summary>
        public static bool HasHangar(Building b) => b.Pads.Length > 0 && b.W >= 5;

        /// <summary>Where the aircraft of slot index stands: one behind the other on the two lanes of the runway.</summary>
        public static Vec2 ParkingSpot(Building b, int index)
        {
            if (HasHangar(b)) return new Vec2(b.Origin.X + (index == 0 ? 1.0f : 2.75f), b.Origin.Y + (index == 0 ? 0.55f : 1.4f));
            return new Vec2(b.Origin.X + 0.75f + (index % 2) * (b.W - 1.5f), b.Origin.Y + 0.6f + (index / 2) * Math.Max(0.8f, b.H - 1.2f));
        }

        static Vec2 HangarDoor(Building b) => new Vec2(b.Origin.X + 1.5f, b.Origin.Y + 1.7f);
        static Vec2 HangarBay(Building b) => new Vec2(b.Origin.X + 1.5f, b.Origin.Y + 3.05f);

        /// <summary>Jets come in from this side, take off towards +X, and park facing that way.</summary>
        public static Vec2 Approach(Building b, int index)
        {
            var s = ParkingSpot(b, index);
            return HasHangar(b) ? new Vec2(Math.Max(1.5f, s.X - 6.5f), s.Y) : s;
        }

        /// <summary>True for a jet on its way to the start of its landing.</summary>
        public bool LiningUp(Unit u)
        {
            var b = _w.GetBuilding(u.PadBuildingId);
            return b != null && u.PadIndex >= 0 && HasHangar(b) && Vec2.Distance(u.MoveGoal, Approach(b, u.PadIndex)) < 0.1f;
        }

        /// <summary>Aircraft a player has room for: two for each airfield.</summary>
        public int Capacity(int player)
        {
            int n = 0;
            foreach (var b in _w.Buildings) if (!b.Dead && b.Owner == player && b.Pads.Length > 0 && b.BuildUp >= 1f && !b.Selling) n += b.Pads.Length;
            return n;
        }

        public int AircraftOf(int player)
        {
            int n = 0;
            foreach (var u in _w.Units) if (!u.Dead && u.Owner == player && u.IsAir) n++;
            return n;
        }

        /// <summary>Slots that are neither taken nor promised to an aircraft in production.</summary>
        public int FreeSlots(Player p)
        {
            int n = Capacity(p.Id) - AircraftOf(p.Id);
            foreach (var it in p.Queues[(int)ProductionQueueType.Aircraft]) n -= it.Count;
            return n;
        }

        public int FreeSlot(Building b, Unit u = null)
        {
            for (int i = 0; i < b.Pads.Length; i++)
                if (b.Pads[i] == 0 || (u != null && b.Pads[i] == u.Id) || _w.GetUnit(b.Pads[i]) == null) return i;
            return -1;
        }

        public void Assign(Unit u, Building b, int slot)
        {
            _w.ReleasePad(u);
            b.Pads[slot] = u.Id; u.PadBuildingId = b.Id; u.PadIndex = slot;
        }

        /// <summary>A new aircraft: rolls out of the hangar if that is free, else it already stands on the runway.</summary>
        public void Deliver(Unit u, Building b, int slot)
        {
            Assign(u, b, slot);
            u.AState = AirState.Docked; u.Height = 0; u.Facing = u.TurretFacing = 0f;
            u.Pos = ParkingSpot(b, slot);
            if (HasHangar(b) && Guest(b) == null) { u.Pos = HangarBay(b); u.Facing = -SMath.PI / 2; Claim(u, b, Leaving); }
            u.PrevPos = u.Pos; u.MoveGoal = u.Pos;
        }

        /// <summary>Repairs of a parked aircraft. Returns true while it is busy and cannot take off.</summary>
        public bool ServiceAircraft(Unit u, bool wantsOut)
        {
            var b = _w.GetBuilding(u.PadBuildingId);
            if (b == null) { Release(u); return false; }
            if (!HasHangar(b))
            {
                if (u.Hp < u.MaxHp) u.Hp = Math.Min(u.MaxHp, u.Hp + u.MaxHp * AircraftRate * 0.5f * World.Dt);
                return false;
            }
            switch (u.ServiceStep)
            {
                case None:
                    if (wantsOut || u.Hp >= u.MaxHp || !b.Operational || Guest(b) != null) return false;
                    Claim(u, b, Entering);
                    break;
                case Entering:
                    if (wantsOut) u.ServiceStep = Leaving;
                    break;
                case Inside:
                    if (b.Operational)
                    {
                        float rate = _w.GetPlayer(b.Owner)?.LowPower == true ? 0.5f : 1f;
                        u.Hp = Math.Min(u.MaxHp, u.Hp + u.MaxHp * AircraftRate * rate * World.Dt);
                        if ((_w.Tick + u.Id) % 8 == 0) _w.Emit(new SimEvent { Type = SimEventType.Repairing, Player = u.Owner, EntityId = u.Id, Pos = HangarDoor(b) });
                    }
                    if (wantsOut || u.Hp >= u.MaxHp) u.ServiceStep = Leaving;
                    break;
            }
            return true;
        }

        /// <summary>Moves an aircraft on the ground between its parking spot and the hangar.</summary>
        public void Taxi(Unit u)
        {
            var b = _w.GetBuilding(u.PadBuildingId);
            if (b == null || u.PadIndex < 0 || !HasHangar(b)) { Release(u); return; }
            Vec2 door = HangarDoor(b), bay = HangarBay(b), spot = ParkingSpot(b, u.PadIndex);
            float turn = 3.5f;
            if (u.ServiceStep == Inside) { u.Facing = SMath.RotateTowards(u.Facing, -SMath.PI / 2, turn * World.Dt); return; }
            bool inDoorway = SMath.Abs(u.Pos.X - door.X) < 0.08f;
            if (u.ServiceStep == Entering)
            {
                bool through = inDoorway && u.Pos.Y > door.Y - 0.08f;
                if (Roll(u, through ? bay : door, TaxiSpeed, turn) && through) u.ServiceStep = Inside;
            }
            else if (u.Pos.Y > door.Y + 0.07f) Roll(u, door, TaxiSpeed, turn);
            else if (Roll(u, spot, TaxiSpeed, turn)) Release(u);
            u.TurretFacing = u.Facing;
        }

        /// <summary>The airfield is gone or lost: everything that belongs to it needs a new home.</summary>
        public void Disband(Building b)
        {
            for (int i = 0; i < b.Pads.Length; i++)
            {
                var a = _w.GetUnit(b.Pads[i]);
                b.Pads[i] = 0;
                if (a == null || a.PadBuildingId != b.Id) continue;
                Release(a);
                if (a.AState != AirState.Flying) a.AState = AirState.TakingOff;
                a.PadBuildingId = 0; a.PadIndex = -1;
            }
            b.Servicing = 0;
        }
    }
}
