using System;
using System.Collections.Generic;

namespace RTS.Sim
{
    /// <summary>
    /// The single gateway through which human input and AI controllers act on the world. Every command validates
    /// ownership, so the AI can never do anything the player could not.
    /// </summary>
    public class Commands
    {
        readonly World _w;
        public Commands(World w) { _w = w; }

        List<Unit> Owned(IEnumerable<int> ids, int player)
        {
            var l = new List<Unit>();
            foreach (var id in ids)
            {
                var u = _w.GetUnit(id);
                if (u != null && u.Owner == player && !u.IsInside && !u.Driven) l.Add(u);
            }
            return l;
        }

        /// <summary>Computes formation slots so a group arrives in an orderly block instead of a pile.</summary>
        public List<Vec2> FormationSlots(List<Unit> units, Vec2 target)
        {
            var slots = new List<Vec2>();
            if (units.Count == 0) return slots;
            var centroid = Vec2.Zero;
            foreach (var u in units) centroid += u.Pos;
            centroid /= units.Count;
            var dir = (target - centroid);
            if (dir.SqrLength < 0.01f) dir = new Vec2(0, 1);
            dir = dir.Normalized;
            var right = new Vec2(dir.Y, -dir.X);
            int n = units.Count;
            int cols = Math.Max(1, (int)Math.Ceiling(Math.Sqrt(n * 1.5f)));
            float spacing = 1.15f;
            for (int i = 0; i < n; i++)
            {
                int row = i / cols, col = i % cols;
                int inRow = Math.Min(cols, n - row * cols);
                float x = (col - (inRow - 1) * 0.5f) * spacing;
                float y = -row * spacing;
                slots.Add(target + right * x + dir * y);
            }
            return slots;
        }

        void GroupOrder(List<Unit> units, OrderType type, Vec2 pos, bool queue, bool formation)
        {
            if (units.Count == 0) return;
            if (!formation || units.Count == 1)
            {
                foreach (var u in units) _w.Behavior.SetOrder(u, new Order(type, pos), queue);
                return;
            }
            // Sort so that combat units take the front rows and support units the back.
            units.Sort((a, b) => Rank(a).CompareTo(Rank(b)));
            var slots = FormationSlots(units, pos);
            // Greedy assignment by distance keeps crossings low.
            var free = new List<Vec2>(slots);
            foreach (var u in units)
            {
                int best = 0; float bd = float.MaxValue;
                for (int i = 0; i < free.Count; i++)
                {
                    float d = Vec2.SqrDistance(free[i], u.Pos);
                    if (d < bd) { bd = d; best = i; }
                }
                var slot = free[best];
                free.RemoveAt(best);
                var mc = u.MoveClass;
                var c = Int2.Floor(slot);
                if (mc != MoveClass.Air && !_w.Passable(c.X, c.Y, mc, _w.TeamOf(u.Owner))) slot = pos;
                _w.Behavior.SetOrder(u, new Order(type, slot), queue);
            }
        }

        static int Rank(Unit u)
        {
            if (u.Def.Model == "tank_heavy" || u.Def.Model == "tank_mbt") return 0;
            if (u.Def.Category == UnitCategory.Infantry) return 1;
            if (u.Def.Model == "howitzer" || u.Def.Model == "mlrs" || u.Def.Model == "siege") return 3;
            return 2;
        }

        public void Move(IEnumerable<int> ids, int player, Vec2 pos, bool queue = false, bool formation = true) =>
            GroupOrder(Owned(ids, player), OrderType.Move, pos, queue, formation);

        public void AttackMove(IEnumerable<int> ids, int player, Vec2 pos, bool queue = false) =>
            GroupOrder(Owned(ids, player), OrderType.AttackMove, pos, queue, true);

        public void Attack(IEnumerable<int> ids, int player, int targetId, bool queue = false)
        {
            var t = _w.Get(targetId);
            if (t == null) return;
            foreach (var u in Owned(ids, player))
            {
                if (!u.IsArmed) continue;
                if (u.Def.Has(UnitAbility.Demolition) && t is Building && _w.IsEnemy(player, t.Owner))
                    _w.Behavior.SetOrder(u, new Order(OrderType.Demolish, t.Pos, targetId), queue);
                else if (_w.Combat.CanTarget(u, t))
                    _w.Behavior.SetOrder(u, new Order(OrderType.Attack, t.Pos, targetId), queue);
            }
        }

        public void ForceFire(IEnumerable<int> ids, int player, Vec2 pos)
        {
            foreach (var u in Owned(ids, player)) if (u.IsArmed && (!u.IsAir || (_w.Combat.TargetMask(u) & (TargetLayer.Ground | TargetLayer.Structure)) != 0)) _w.Behavior.SetOrder(u, new Order(OrderType.ForceFireGround, pos), false);
        }

        public void Guard(IEnumerable<int> ids, int player, Vec2 pos, int guardTarget = 0)
        {
            foreach (var u in Owned(ids, player))
            {
                var o = new Order(OrderType.Guard, pos, guardTarget);
                _w.Behavior.SetOrder(u, o, false);
            }
        }

        public void Patrol(IEnumerable<int> ids, int player, Vec2 pos)
        {
            foreach (var u in Owned(ids, player))
            {
                // Aircraft circle over the place, everyone else walks between it and here.
                var o = u.IsAir ? new Order(OrderType.AirPatrol, pos) : new Order(OrderType.Patrol, pos) { Pos2 = u.Pos };
                _w.Behavior.SetOrder(u, o, false);
            }
        }

        public void Stop(IEnumerable<int> ids, int player)
        {
            foreach (var u in Owned(ids, player)) { _w.Behavior.SetOrder(u, new Order(OrderType.Stop, u.Pos), false); u.TargetId = 0; }
        }

        /// <summary>Sends each unit a short way off in its own direction.</summary>
        public void Scatter(IEnumerable<int> ids, int player)
        {
            foreach (var u in Owned(ids, player))
                Move(new[] { u.Id }, player, u.Pos + _w.Rng.InsideCircle(1f).Normalized * 2.5f, false, false);
        }

        /// <summary>Every unit guards the spot it stands on.</summary>
        public void GuardHere(IEnumerable<int> ids, int player)
        {
            foreach (var u in Owned(ids, player)) _w.Behavior.SetOrder(u, new Order(OrderType.Guard, u.Pos), false);
        }

        public void SetStance(IEnumerable<int> ids, int player, Stance s)
        {
            foreach (var u in Owned(ids, player))
            {
                u.Stance = s;
                if (s == Stance.HoldPosition) { _w.Movement.Stop(u); u.GuardPos = u.Pos; u.HasGuardPos = true; }
                if (s == Stance.HoldFire) u.TargetId = 0;
            }
        }

        public void Deploy(IEnumerable<int> ids, int player)
        {
            foreach (var u in Owned(ids, player))
            {
                if (u.Def.Has(UnitAbility.DeployToHQ)) _w.Behavior.SetOrder(u, new Order(OrderType.Deploy, u.Pos), false);
                else if (u.Passengers.Count > 0) _w.Behavior.SetOrder(u, new Order(OrderType.Unload, u.Pos), false);
                else if (u.Def.Locomotor == Locomotor.Submarine) { u.Submerged = !u.Submerged; u.SurfaceTimer = u.Submerged ? 0 : 999; }
            }
        }

        public void Enter(IEnumerable<int> ids, int player, int transportId)
        {
            var t = _w.GetUnit(transportId);
            if (t == null) return;
            foreach (var u in Owned(ids, player))
                if (u.Id != transportId && _w.Behavior.CanBoard(t, u)) _w.Behavior.SetOrder(u, new Order(OrderType.Enter, t.Pos, transportId), false);
        }

        public void Unload(IEnumerable<int> ids, int player, Vec2? at = null)
        {
            foreach (var u in Owned(ids, player))
            {
                if (u.Passengers.Count == 0) continue;
                if (at.HasValue)
                {
                    _w.Behavior.SetOrder(u, new Order(OrderType.Move, at.Value), false);
                    _w.Behavior.SetOrder(u, new Order(OrderType.Unload, at.Value), true);
                }
                else _w.Behavior.SetOrder(u, new Order(OrderType.Unload, u.Pos), false);
            }
        }

        public void Capture(IEnumerable<int> ids, int player, int buildingId)
        {
            var b = _w.GetBuilding(buildingId);
            if (b == null) return;
            foreach (var u in Owned(ids, player))
                if (u.Def.Has(UnitAbility.CaptureRepair)) _w.Behavior.SetOrder(u, new Order(OrderType.Capture, b.Center, buildingId), false);
        }

        /// <summary>Engineers go to the nearest bank they can reach and repair or rebuild a bridge.</summary>
        public void RepairBridge(IEnumerable<int> ids, int player, int bridge)
        {
            if (!_w.Bridges.NeedsWork(bridge)) return;
            foreach (var u in Owned(ids, player))
            {
                if (!u.Def.Has(UnitAbility.CaptureRepair)) continue;
                var spot = _w.Bridges.WorkSpot(bridge, u.Pos, u.MoveClass, _w.TeamOf(u.Owner));
                if (spot.HasValue) _w.Behavior.SetOrder(u, new Order(OrderType.RepairBridge, spot.Value.Center, bridge), false);
            }
        }

        public void Harvest(IEnumerable<int> ids, int player, Vec2 pos)
        {
            foreach (var u in Owned(ids, player))
                if (u.Def.Has(UnitAbility.Harvester)) _w.Behavior.SetOrder(u, new Order(OrderType.Harvest, pos), false);
        }

        /// <summary>Sends harvesters home, to a refinery of the player's choice if one is given.</summary>
        public void ReturnCargo(IEnumerable<int> ids, int player, int refineryId = 0)
        {
            var dock = _w.GetBuilding(refineryId);
            foreach (var u in Owned(ids, player))
            {
                if (!u.Def.Has(UnitAbility.Harvester)) continue;
                if (dock != null && dock.Owner == player) u.DockId = dock.Id;
                _w.Behavior.SetOrder(u, new Order(OrderType.ReturnCargo, u.Pos), false);
            }
        }

        public void RepairAtDepot(IEnumerable<int> ids, int player, int depotId)
        {
            foreach (var u in Owned(ids, player))
                if (u.Def.Category == UnitCategory.Vehicle && u.Hp < u.MaxHp) _w.Behavior.SetOrder(u, new Order(OrderType.RepairAtDepot, Vec2.Zero, depotId), false);
        }

        public void ReturnToBase(IEnumerable<int> ids, int player)
        {
            foreach (var u in Owned(ids, player)) if (u.IsAir) _w.Behavior.SetOrder(u, new Order(OrderType.Rearm, u.Pos), false);
        }

        public void Follow(IEnumerable<int> ids, int player, int targetId)
        {
            foreach (var u in Owned(ids, player)) if (u.Id != targetId) _w.Behavior.SetOrder(u, new Order(OrderType.Follow, u.Pos, targetId), false);
        }

        // ------------------------------------------------------------------ Promotions, garrisons and driving
        public bool ChoosePath(IEnumerable<int> ids, int player, int path, bool always = false)
        {
            bool any = false;
            var p = _w.GetPlayer(player);
            foreach (var id in ids)
            {
                var u = _w.GetUnit(id);
                if (u == null || u.Owner != player || p == null || path < 1) continue;
                if (_w.Abilities.ChoosePath(u, path)) any = true;
                if (always && Catalog.PathsOf(u.Def) != null) p.DefaultPaths[u.DefId] = path;
            }
            // The rest of that type follows at once if the choice is meant to last.
            if (always && any)
                foreach (var u in _w.UnitsOf(player))
                    if (u.NeedsPath && p.DefaultPaths.TryGetValue(u.DefId, out int d)) _w.Abilities.ChoosePath(u, d);
            return any;
        }

        public void SetAutoCast(IEnumerable<int> ids, int player, bool on)
        {
            foreach (var u in Owned(ids, player)) u.AutoCast = on;
        }

        public void Hijack(IEnumerable<int> ids, int player, int targetId)
        {
            var t = _w.GetUnit(targetId);
            foreach (var u in Owned(ids, player))
                if (_w.Tricks.CanHijack(u, t)) _w.Behavior.SetOrder(u, new Order(OrderType.Hijack, t.Pos, targetId), false);
        }

        /// <summary>Through the nearest tunnel entrance and out at this one. Units that do not fit walk there.</summary>
        public void Tunnel(IEnumerable<int> ids, int player, int exitId)
        {
            var exit = _w.GetBuilding(exitId);
            if (!_w.Tricks.IsTunnel(exit, player)) return;
            foreach (var u in Owned(ids, player))
                if (TrickSystem.FitsTunnel(u)) _w.Behavior.SetOrder(u, new Order(OrderType.Tunnel, exit.Center, exitId), false);
                else Move(new[] { u.Id }, player, exit.ExitCell.Center);
        }

        public bool Train(IEnumerable<int> ids, int player)
        {
            bool any = false;
            foreach (var u in Owned(ids, player)) any |= _w.Tricks.Train(u);
            return any;
        }

        public void Garrison(IEnumerable<int> ids, int player, int buildingId)
        {
            var b = _w.GetBuilding(buildingId);
            foreach (var u in Owned(ids, player))
                if (_w.Garrisons.CanEnter(b, u)) _w.Behavior.SetOrder(u, new Order(OrderType.Garrison, b.Center, buildingId), false);
        }

        public void Evacuate(int buildingId, int player)
        {
            var b = _w.GetBuilding(buildingId);
            if (b != null && b.Owner == player && b.Garrison.Count > 0) _w.Garrisons.Evacuate(b);
        }

        /// <summary>Units that a person can drive: armed ones, except jets.</summary>
        public static bool CanDrive(Unit u) => u != null && !u.Dead && u.IsArmed && !u.IsInside && u.Def.Locomotor != Locomotor.Air && !u.Def.Has(UnitAbility.Harvester);

        public bool Drive(int unitId, int player, bool on)
        {
            foreach (var o in _w.UnitsOf(player)) if (o.Driven) Release(o);
            var u = _w.GetUnit(unitId);
            if (!on || !_w.Settings.DirectControl || u == null || u.Owner != player || !CanDrive(u)) return !on;
            _w.Behavior.SetOrder(u, new Order(OrderType.Stop, u.Pos), false);
            u.Driven = true; u.TargetId = 0;
            u.DriveForward = 0; u.DriveSide = 0; u.DriveFire = false;
            u.DriveAim = u.Pos + Vec2.FromAngle(u.TurretFacing) * 5f;
            return true;
        }

        public static void Release(Unit u)
        {
            if (!u.Driven) return;
            u.Driven = false; u.DriveFire = false; u.DriveForward = 0; u.DriveSide = 0;
            u.Moving = false; u.Path.Clear(); u.PathPending = false;
            u.MoveGoal = u.Pos; u.GuardPos = u.Pos; u.HasGuardPos = true;
        }

        public void Steer(int unitId, int player, Vec2 aim, int forward, int side, bool fire)
        {
            var u = _w.GetUnit(unitId);
            if (u == null || u.Owner != player || !u.Driven) return;
            u.DriveAim = aim; u.DriveFire = fire;
            u.DriveForward = SMath.Clamp(forward, -1, 1); u.DriveSide = SMath.Clamp(side, -1, 1);
        }

        // ------------------------------------------------------------------ Structures
        public void Sell(int buildingId, int player)
        {
            var b = _w.GetBuilding(buildingId);
            if (b != null && b.Owner == player && b.BuildUp >= 1f && b.HackTimer <= 0 && b.Def.Role != BuildingRole.Civilian && b.Def.Deposit == DepositKind.None) _w.Economy.StartSale(b);
        }

        public void ToggleRepair(int buildingId, int player)
        {
            var b = _w.GetBuilding(buildingId);
            if (b != null && b.Def.GarrisonSlots > 0) return;      // shelters are not repaired
            if (b != null && b.Owner == player && b.Hp < b.MaxHp) b.Repairing = !b.Repairing;
            else if (b != null && b.Owner == player) b.Repairing = false;
        }

        public void SetRally(int buildingId, int player, Vec2 pos)
        {
            var b = _w.GetBuilding(buildingId);
            if (b != null && b.Owner == player) { b.Rally = pos; b.HasRally = true; }
        }

        public bool Enqueue(int player, string defId, bool tech = false, int count = 1) => _w.Production.Enqueue(player, defId, tech, count);
        public void Cancel(int player, ProductionQueueType q, string defId) => _w.Production.Cancel(player, q, defId);
        public void Hold(int player, ProductionQueueType q) => _w.Production.ToggleHold(player, q);
        public Building Place(int player, ProductionQueueType q, Int2 origin, bool rotated) => _w.Production.Place(player, q, origin, rotated);
        public bool LaunchPower(int player, SupportPowerKind kind, Vec2 target) => _w.Powers.Launch(player, kind, target);
    }
}
