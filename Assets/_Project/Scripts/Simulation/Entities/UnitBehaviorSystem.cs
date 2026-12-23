using System;
using System.Collections.Generic;

namespace RTS.Sim
{
    /// <summary>
    /// Per-unit order execution: move, attack, attack-move, guard, patrol, stances, transports, engineers,
    /// MCV deployment, aircraft ammunition / rearm / return-to-base, passive healing abilities and veterancy regen.
    /// </summary>
    public class UnitBehaviorSystem
    {
        readonly World _w;
        readonly List<Unit> _near = new List<Unit>();

        public UnitBehaviorSystem(World w) { _w = w; }

        public void UpdateAll()
        {
            var list = _w.Units;
            for (int i = 0; i < list.Count; i++)
            {
                var u = list[i];
                if (u.Dead) continue;
                if (u.IsInside)
                {
                    var c = _w.Get(u.CarrierId);
                    if (c == null) { u.CarrierId = 0; continue; }
                    u.Pos = c.Pos; u.PrevPos = c.Pos;
                    continue;
                }
                Timers(u);
                _w.Combat.TickWeapons(u, World.Dt);
                if ((_w.Tick + u.Id) % 8 == 0) Passive(u);
                if (u.ActiveCooldowns.Length > 0 && AbilitySystem.CountOf(u) > 0) _w.Abilities.Tick(u);
                if (u.Passengers.Count > 0) _w.Garrisons.Update(u);
                if (u.Driven) _w.Combat.DriveWeapons(u);
                else Think(u);
            }
        }

        void Timers(Unit u)
        {
            float dt = World.Dt;
            if (u.SuppressedTimer > 0) u.SuppressedTimer -= dt;
            if (u.EmpTimer > 0) u.EmpTimer -= dt;
            if (u.HasteTimer > 0) u.HasteTimer -= dt;
            if (u.SmokeTimer > 0) u.SmokeTimer -= dt;
            if (u.RapidTimer > 0) u.RapidTimer -= dt;
            if (u.ChargeTimer > 0) u.ChargeTimer -= dt;
            if (u.CloakTimer > 0) u.CloakTimer -= dt;
            if (u.SurfaceTimer > 0) { u.SurfaceTimer -= dt; if (u.SurfaceTimer <= 0) u.Submerged = true; }
            if (u.Hp < u.MaxHp && u.Def.Has(UnitAbility.Champion) && _w.Time - u.LastDamagedTime > 6f) u.Hp = Math.Min(u.MaxHp, u.Hp + u.MaxHp * 0.008f * dt);
            if (u.Rank >= 2 && u.Hp < u.MaxHp && _w.Time - u.LastDamagedTime > 5f) u.Hp = Math.Min(u.MaxHp, u.Hp + u.MaxHp * 0.01f * dt);
        }

        // ------------------------------------------------------------------ Orders
        public void SetOrder(Unit u, Order o, bool queue)
        {
            if (queue && (u.CurrentOrder.Type != OrderType.None || u.Moving))
            {
                if (u.OrderQueue.Count < 16) u.OrderQueue.Add(o);
                return;
            }
            u.OrderQueue.Clear();
            Begin(u, o);
        }

        void Begin(Unit u, Order o)
        {
            u.CurrentOrder = o;
            u.TargetId = 0;
            u.ChaseTimer = 0;
            if (u.IsAir && u.AState == AirState.Landing && o.Type != OrderType.Rearm) u.AState = AirState.Flying;     // breaks off the landing
            if (u.Def.Has(UnitAbility.Harvester) && o.Type != OrderType.Harvest && o.Type != OrderType.None && o.Type != OrderType.ReturnCargo)
                u.HState = HarvestState.Idle;
            switch (o.Type)
            {
                case OrderType.Move:
                case OrderType.AttackMove:
                    if (ReadyOnRunway(u)) u.AState = AirState.TakingOff;
                    _w.Movement.RequestMove(u, o.Pos);
                    u.HasGuardPos = false;
                    break;
                case OrderType.Patrol:
                    _w.Movement.RequestMove(u, o.Pos);
                    break;
                case OrderType.Stop:
                    _w.Movement.Stop(u);
                    u.CurrentOrder = Order.None;
                    u.GuardPos = u.Pos; u.HasGuardPos = true;
                    break;
                case OrderType.Guard:
                    u.GuardPos = o.Pos; u.HasGuardPos = true;
                    _w.Movement.RequestMove(u, o.Pos);
                    break;
                case OrderType.Harvest:
                    u.HState = HarvestState.Seeking; u.DockId = 0;
                    if (o.Pos != Vec2.Zero) { u.LastHarvestPos = o.Pos; u.HasLastHarvest = true; }
                    u.CurrentOrder = Order.None;
                    break;
                case OrderType.ReturnCargo:
                    if (u.HState != HarvestState.Unloading) u.HState = HarvestState.Returning;     // it is already at it
                    u.CurrentOrder = Order.None;
                    break;
                case OrderType.Attack:
                    u.TargetId = o.TargetId;
                    if (ReadyOnRunway(u) && (u.Def.Ammo == 0 || u.Ammo > 0)) u.AState = AirState.TakingOff;
                    break;
            }
        }

        /// <summary>Parked, not in the hangar, and allowed to fly: an order can send it off at once.</summary>
        bool ReadyOnRunway(Unit u) => u.IsAir && u.AState == AirState.Docked && u.ServiceStep == ServiceSystem.None && !_w.Field.Storm;

        void Complete(Unit u)
        {
            u.CurrentOrder = Order.None;
            if (u.OrderQueue.Count > 0)
            {
                var next = u.OrderQueue[0];
                u.OrderQueue.RemoveAt(0);
                Begin(u, next);
            }
            else if (!u.IsAir)
            {
                u.GuardPos = u.Pos; u.HasGuardPos = true;
            }
        }

        // ------------------------------------------------------------------ Thinking
        void Think(Unit u)
        {
            if (u.Disabled && u.Def.Category != UnitCategory.Infantry) return;
            if (u.IsAir) { ThinkAir(u); return; }
            var o = u.CurrentOrder;
            switch (o.Type)
            {
                case OrderType.None: Idle(u); break;
                case OrderType.Move:
                    if (!u.Moving) Complete(u);
                    else OpportunityFire(u);
                    break;
                case OrderType.AttackMove: AttackMove(u, o.Pos, false); break;
                case OrderType.Patrol: Patrol(u); break;
                case OrderType.Attack: AttackTarget(u, o.TargetId, true); break;
                case OrderType.ForceFireGround:
                    if (_w.Bridges.BrokenAt(o.Pos)) { _w.Movement.Stop(u); Complete(u); break; }     // the bridge is down
                    if (_w.Combat.EngageGround(u, o.Pos)) _w.Movement.Stop(u);
                    else if (!u.Moving) _w.Movement.RequestMove(u, o.Pos);
                    break;
                case OrderType.Guard: Guard(u); break;
                case OrderType.Deploy: Deploy(u); break;
                case OrderType.Enter: Enter(u, o.TargetId); break;
                case OrderType.Unload: Unload(u); break;
                case OrderType.Capture: Capture(u, o.TargetId); break;
                case OrderType.RepairAtDepot: RepairAtDepot(u, o.TargetId); break;
                case OrderType.Follow: Follow(u, o.TargetId); break;
                case OrderType.Demolish: AttackTarget(u, o.TargetId, true); break;
                case OrderType.Garrison: Garrison(u, o.TargetId); break;
                case OrderType.UseAbility: UseAbility(u); break;
                case OrderType.RepairBridge: RepairBridge(u); break;
                case OrderType.Hijack: if (!_w.Tricks.Hijack(u, o.TargetId) && !u.Dead) { _w.Movement.Stop(u); Complete(u); } break;
                case OrderType.Tunnel: if (!_w.Tricks.Travel(u, o.TargetId)) Complete(u); break;
                default: Complete(u); break;
            }
        }

        void Idle(Unit u)
        {
            if (u.Def.Has(UnitAbility.CaptureRepair) && LookForRepairs(u)) return;
            if (u.Def.Has(UnitAbility.Hijack) && u.Stance == Stance.Aggressive && (_w.Tick + u.Id) % 10 == 0)
            {
                var prey = _w.Tricks.VehicleToSteal(u);
                if (prey != null) { Begin(u, new Order(OrderType.Hijack, prey.Pos, prey.Id)); return; }
            }
            if (u.Def.Has(UnitAbility.Harvester)) { _w.Economy.UpdateHarvester(u); if (!u.IsArmed) return; }
            if (!u.IsArmed || u.Stance == Stance.HoldFire) return;
            var target = _w.Get(u.TargetId);
            bool valid = target != null && _w.IsEnemy(u.Owner, target.Owner) && _w.Combat.CanTarget(u, target) && _w.Combat.VisibleTo(target, _w.TeamOf(u.Owner));
            u.AcquireTimer -= World.Dt;
            if (!valid || u.AcquireTimer <= 0)
            {
                u.AcquireTimer = 0.55f;
                float radius = u.Stance == Stance.HoldPosition ? _w.Combat.MaxRangeAny(u) : Math.Max(u.SightRange, _w.Combat.MaxRangeAny(u));
                var best = _w.Combat.FindTarget(u, u.Pos, radius);
                if (best != null && (!valid || best.Id != u.TargetId))
                {
                    // Keep current target if it is still attackable and in range.
                    if (!(valid && _w.Combat.InRange(u, target))) { target = best; u.TargetId = best.Id; valid = true; }
                }
            }
            if (!valid) { u.TargetId = 0; ReturnToGuard(u); return; }
            if (_w.Combat.Engage(u, target)) { if (u.Moving) _w.Movement.Stop(u); return; }
            if (u.Stance == Stance.HoldPosition) { u.TargetId = 0; return; }
            // Chase limited by stance
            float leash = u.Stance == Stance.Guard ? 5f : 12f;
            if (u.HasGuardPos && Vec2.Distance(u.Pos, u.GuardPos) > leash) { u.TargetId = 0; _w.Movement.RequestMove(u, u.GuardPos); return; }
            Chase(u, target);
        }

        void ReturnToGuard(Unit u)
        {
            if (!u.HasGuardPos || u.Moving) return;
            if (Vec2.Distance(u.Pos, u.GuardPos) > 2.5f && u.Stance != Stance.Aggressive) _w.Movement.RequestMove(u, u.GuardPos);
        }

        void Chase(Unit u, Entity target)
        {
            if (_w.Combat.TooClose(u, target))
            {
                // Artillery backs away from targets inside its minimum range.
                if (!u.Moving) { var away = (u.Pos - target.Pos).Normalized * 3f; _w.Movement.RequestMove(u, u.Pos + away); }
                return;
            }
            u.ChaseTimer -= World.Dt;
            if (!u.Moving || u.ChaseTimer <= 0)
            {
                u.ChaseTimer = 1.2f;
                Vec2 dest = target is Building b ? NearestPointOn(b, u.Pos) : target.Pos;
                _w.Movement.RequestMove(u, dest);
            }
        }

        static Vec2 NearestPointOn(Building b, Vec2 p)
        {
            float x = SMath.Clamp(p.X, b.Origin.X - 0.5f, b.Origin.X + b.W + 0.5f);
            float y = SMath.Clamp(p.Y, b.Origin.Y - 0.5f, b.Origin.Y + b.H + 0.5f);
            return new Vec2(x, y);
        }

        void OpportunityFire(Unit u)
        {
            if (!u.IsArmed || u.Stance == Stance.HoldFire) return;
            u.AcquireTimer -= World.Dt;
            var t = _w.Get(u.TargetId);
            if (t == null || u.AcquireTimer <= 0)
            {
                u.AcquireTimer = 0.6f;
                t = _w.Combat.FindTarget(u, u.Pos, _w.Combat.MaxRangeAny(u));
                u.TargetId = t?.Id ?? 0;
            }
            if (t != null && _w.Combat.InRange(u, t)) _w.Combat.Engage(u, t, false);
        }

        void AttackMove(Unit u, Vec2 dest, bool patrol)
        {
            var target = _w.Get(u.TargetId);
            bool valid = target != null && _w.IsEnemy(u.Owner, target.Owner) && _w.Combat.CanTarget(u, target) && _w.Combat.VisibleTo(target, _w.TeamOf(u.Owner));
            u.AcquireTimer -= World.Dt;
            if (u.AcquireTimer <= 0 || !valid)
            {
                u.AcquireTimer = 0.5f;
                var t = _w.Combat.FindTarget(u, u.Pos, Math.Max(u.SightRange, _w.Combat.MaxRangeAny(u)));
                if (t != null && (!valid || !_w.Combat.InRange(u, target))) { target = t; u.TargetId = t.Id; valid = true; }
            }
            if (valid)
            {
                if (_w.Combat.Engage(u, target)) { if (u.Moving) _w.Movement.Stop(u); }
                else Chase(u, target);
                return;
            }
            u.TargetId = 0;
            if (Vec2.Distance(u.Pos, dest) < 1.5f || (!u.Moving && Vec2.Distance(u.Pos, dest) < 3.5f))
            {
                if (!patrol) { _w.Movement.Stop(u); Complete(u); }
                return;
            }
            if (!u.Moving) _w.Movement.RequestMove(u, dest);
        }

        void Patrol(Unit u)
        {
            var o = u.CurrentOrder;
            AttackMove(u, o.Pos, true);
            if (u.TargetId == 0 && Vec2.Distance(u.Pos, o.Pos) < 1.6f)
            {
                var swapped = new Order(OrderType.Patrol, o.Pos2) { Pos2 = o.Pos };
                u.CurrentOrder = swapped;
                _w.Movement.RequestMove(u, swapped.Pos);
            }
        }

        void AttackTarget(Unit u, int targetId, bool forced)
        {
            var t = _w.Get(targetId);
            if (t == null || !(_w.Combat.CanTarget(u, t) || u.CurrentOrder.Type == OrderType.Demolish))
            { _w.Movement.Stop(u); Complete(u); return; }
            if (!_w.Combat.VisibleTo(t, _w.TeamOf(u.Owner)) && !(t is Building))
            {
                // Lost sight: move to last known position then give up.
                if (!u.Moving) { Complete(u); }
                return;
            }
            u.TargetId = t.Id;
            if (_w.Combat.Engage(u, t)) { if (u.Moving) _w.Movement.Stop(u); }
            else Chase(u, t);
        }

        void Guard(Unit u)
        {
            var o = u.CurrentOrder;
            // Guarding a friendly unit: follow it.
            if (o.TargetId != 0)
            {
                var g = _w.Get(o.TargetId);
                if (g == null || !_w.IsAlly(g.Owner, u.Owner)) { Complete(u); return; }
                u.GuardPos = g.Pos;
            }
            var t = _w.Get(u.TargetId);
            bool valid = t != null && _w.IsEnemy(u.Owner, t.Owner) && _w.Combat.VisibleTo(t, _w.TeamOf(u.Owner)) && Vec2.Distance(t.Pos, u.GuardPos) < u.SightRange + 4;
            u.AcquireTimer -= World.Dt;
            if (!valid && u.AcquireTimer <= 0)
            {
                u.AcquireTimer = 0.5f;
                var nt = _w.Combat.FindTarget(u, u.GuardPos, u.SightRange + 2f);
                if (nt != null) { t = nt; u.TargetId = nt.Id; valid = true; }
            }
            if (valid)
            {
                if (_w.Combat.Engage(u, t)) { if (u.Moving) _w.Movement.Stop(u); }
                else Chase(u, t);
                return;
            }
            u.TargetId = 0;
            if (Vec2.Distance(u.Pos, u.GuardPos) > 2.2f && !u.Moving) _w.Movement.RequestMove(u, u.GuardPos);
        }

        void Follow(Unit u, int targetId)
        {
            var t = _w.Get(targetId);
            if (t == null) { Complete(u); return; }
            if (Vec2.Distance(u.Pos, t.Pos) > 3f && (!u.Moving || (_w.Tick + u.Id) % 15 == 0)) _w.Movement.RequestMove(u, t.Pos);
            OpportunityFire(u);
        }

        // ------------------------------------------------------------------ Special orders
        void Deploy(Unit u)
        {
            if (string.IsNullOrEmpty(u.Def.DeploysInto)) { Complete(u); return; }
            var def = Catalog.Building(u.DeploysIntoDef());
            var origin = new Int2((int)Math.Floor(u.Pos.X) - def.Width / 2, (int)Math.Floor(u.Pos.Y) - def.Height / 2);
            if (_w.Production.CanPlaceIgnoringUnit(u.Owner, def, origin, false, u.Id, requireAdjacency: false))
            {
                var b = _w.SpawnBuilding(def.Id, u.Owner, origin, false);
                b.Hp = b.MaxHp * u.HpRatio;
                _w.Emit(new SimEvent { Type = SimEventType.Deployed, Player = u.Owner, EntityId = b.Id, Pos = b.Center, Text = def.Id });
                u.Dead = true; // silently removed (not a loss)
                var p = _w.GetPlayer(u.Owner); if (p != null) p.Stats.UnitsBuilt--;
            }
            else
            {
                _w.Emit(new SimEvent { Type = SimEventType.CannotPlace, Player = u.Owner, EntityId = u.Id, Pos = u.Pos });
                Complete(u);
            }
        }

        void Enter(Unit u, int transportId)
        {
            var t = _w.GetUnit(transportId);
            if (t == null || !_w.IsAlly(t.Owner, u.Owner) || !CanBoard(t, u)) { _w.Movement.Stop(u); Complete(u); return; }
            float reach = t.IsAir ? 1.4f : 1.3f + t.Radius;
            if (Vec2.Distance(u.Pos, t.Pos) <= reach && (!t.IsAir || t.Height < 1.5f || t.Def.Locomotor == Locomotor.Helicopter))
            {
                t.Passengers.Add(u.Id);
                u.CarrierId = t.Id;
                _w.Movement.Stop(u);
                u.CurrentOrder = Order.None; u.OrderQueue.Clear();
                _w.Emit(new SimEvent { Type = SimEventType.Loaded, Player = u.Owner, EntityId = t.Id, OtherId = u.Id, Pos = t.Pos });
                return;
            }
            if (!u.Moving || (_w.Tick + u.Id) % 20 == 0)
            {
                var dest = t.MoveClass == MoveClass.Naval ? ShorePointNear(t.Pos, u.MoveClass) : t.Pos;
                _w.Movement.RequestMove(u, dest);
            }
        }

        void Garrison(Unit u, int buildingId)
        {
            var b = _w.GetBuilding(buildingId);
            if (!_w.Garrisons.CanEnter(b, u)) { _w.Movement.Stop(u); Complete(u); return; }
            if (b.DistanceTo(u.Pos) <= ArmsReach) { _w.Garrisons.Enter(b, u); return; }
            if (!u.Moving || (_w.Tick + u.Id) % 30 == 0) _w.Movement.RequestMove(u, NearestPointOn(b, u.Pos));
        }

        /// <summary>Walks into range and uses the ability whose number is in Pos2.X.</summary>
        void UseAbility(Unit u)
        {
            var o = u.CurrentOrder;
            int index = (int)o.Pos2.X;
            var def = AbilitySystem.Get(u, index);
            var t = _w.Get(o.TargetId);
            if (def == null || !AbilitySystem.Ready(u, index) || (def.Target == AbilityTarget.Enemy && t == null)) { Complete(u); return; }
            var pos = t != null ? t.Pos : o.Pos;
            if (AbilitySystem.InRange(u, def, pos))
            {
                _w.Movement.Stop(u);
                u.Moving = false;
                _w.Abilities.Use(u, index, pos, o.TargetId);
                if (u.CurrentOrder.Type == OrderType.UseAbility) Complete(u);
                return;
            }
            if (!u.Moving || (_w.Tick + u.Id) % 15 == 0) _w.Movement.RequestMove(u, pos);
        }

        Vec2 ShorePointNear(Vec2 p, MoveClass mc)
        {
            var c = _w.FindFreeCellNear(p, mc, 4);
            return c.HasValue ? c.Value.Center : p;
        }

        public bool CanBoard(Unit transport, Unit passenger)
        {
            if (!transport.Def.Has(UnitAbility.Transport) || transport.Dead) return false;
            if (passenger.IsAir || passenger.MoveClass == MoveClass.Naval) return false;
            if (passenger.Def.Category == UnitCategory.Vehicle && !transport.Def.TransportVehicles) return false;
            if (transport.Def.Id == "ca_mule" || transport.Def.Id == "id_mole")
                if (!(passenger.Def.Has(UnitAbility.CaptureRepair) || passenger.Def.Has(UnitAbility.HealInfantry))) return false;
            int used = 0;
            foreach (var pid in transport.Passengers)
            {
                var p = _w.GetUnit(pid);
                if (p != null) used += p.Def.Category == UnitCategory.Vehicle ? 3 : 1;
            }
            int need = passenger.Def.Category == UnitCategory.Vehicle ? 3 : 1;
            return used + need <= transport.Def.TransportCapacity;
        }

        void Unload(Unit u)
        {
            if (u.Passengers.Count == 0) { Complete(u); return; }
            if (u.Moving) return;
            if (u.IsAir && u.Height > 0.6f)
            {
                // Helicopters descend to unload.
                if (!_w.Map.PassableStatic((int)u.Pos.X, (int)u.Pos.Y, MoveClass.Foot)) { Complete(u); return; }
                u.Height = SMath.MoveTowards(u.Height, 0.5f, 3f * World.Dt);
                return;
            }
            int unloaded = 0;
            for (int i = u.Passengers.Count - 1; i >= 0; i--)
            {
                var p = _w.GetUnit(u.Passengers[i]);
                if (p == null) { u.Passengers.RemoveAt(i); continue; }
                var cell = _w.FindFreeCellNear(u.Pos, p.MoveClass, 4, _w.TeamOf(u.Owner));
                if (!cell.HasValue) break;
                p.CarrierId = 0;
                p.Pos = cell.Value.Center + _w.Rng.InsideCircle(0.25f); p.PrevPos = p.Pos;
                p.GuardPos = p.Pos; p.HasGuardPos = true;
                u.Passengers.RemoveAt(i);
                unloaded++;
            }
            if (unloaded > 0) _w.Emit(new SimEvent { Type = SimEventType.Unloaded, Player = u.Owner, EntityId = u.Id, Pos = u.Pos, Value = unloaded });
            if (u.Passengers.Count == 0 || unloaded == 0) Complete(u);
        }

        /// <summary>How far from a wall an engineer can work. Has to cover someone standing diagonally off a corner.</summary>
        const float ArmsReach = 1.35f;

        /// <summary>An idle engineer of a person starts on damaged friendly structures nearby by itself, unless told to hold position.</summary>
        bool LookForRepairs(Unit u)
        {
            if (u.Moving || u.Stance == Stance.HoldPosition || (_w.Tick + u.Id) % 15 != 0 || (_w.GetPlayer(u.Owner)?.IsAI ?? true)) return false;
            Building best = null; float bd = 7f;
            foreach (var b in _w.Buildings)
            {
                if (b.Dead || b.Selling || b.BuildUp < 1f || b.Hp >= b.MaxHp || b.Def.GarrisonSlots > 0 || !_w.IsAlly(b.Owner, u.Owner)) continue;
                float d = b.DistanceTo(u.Pos);
                if (d < bd) { bd = d; best = b; }
            }
            if (best == null) return false;
            Begin(u, new Order(OrderType.Capture, best.Center, best.Id));
            return true;
        }

        void Capture(Unit u, int buildingId)
        {
            var b = _w.GetBuilding(buildingId);
            if (b == null || !u.Def.Has(UnitAbility.CaptureRepair)) { Complete(u); return; }
            if (_w.IsAlly(b.Owner, u.Owner) && (b.Hp >= b.MaxHp || b.Def.GarrisonSlots > 0)) { if (u.Moving) _w.Movement.Stop(u); Complete(u); return; }
            if (b.DistanceTo(u.Pos) <= ArmsReach)
            {
                var me = _w.GetPlayer(u.Owner);
                if (_w.IsAlly(b.Owner, u.Owner))
                {
                    // Stands beside it and works until it is whole. Engineers survive this; only captures use them up.
                    if (u.Moving) _w.Movement.Stop(u);
                    var at = new Vec2(SMath.Clamp(u.Pos.X, b.Origin.X, b.Origin.X + b.W), SMath.Clamp(u.Pos.Y, b.Origin.Y, b.Origin.Y + b.H));
                    if (at != u.Pos) u.Facing = SMath.RotateTowards(u.Facing, (at - u.Pos).Angle, u.Def.TurnRate * World.Dt);
                    b.Hp = Math.Min(b.MaxHp, b.Hp + Math.Max(25f, b.MaxHp * 0.035f) * World.Dt);
                    if ((_w.Tick + u.Id) % 6 == 0) _w.Emit(new SimEvent { Type = SimEventType.Repairing, Player = u.Owner, EntityId = b.Id, Pos = at });
                    return;
                }
                bool neutral = _w.GetPlayer(b.Owner)?.IsNeutral ?? true;
                if (b.Def.Capturable && (neutral || b.HpRatio <= 0.5f || b.Def.Role == BuildingRole.TechStructure))
                {
                    _w.ChangeOwner(b, u.Owner);
                    u.Dead = true;
                }
                else
                {
                    // Sabotage: engineers damage structures that are too healthy to capture.
                    _w.Combat.Damage(b, b.MaxHp * 0.25f, null, u.Id, u.Owner, 1f);
                    u.Dead = true;
                }
                if (me != null) me.Stats.UnitsBuilt--; // consumed, not lost
                Complete(u);
                return;
            }
            if (!u.Moving || (_w.Tick + u.Id) % 30 == 0) _w.Movement.RequestMove(u, NearestPointOn(b, u.Pos));
        }

        void RepairBridge(Unit u)
        {
            var o = u.CurrentOrder;
            if (!_w.Bridges.NeedsWork(o.TargetId)) { _w.Movement.Stop(u); Complete(u); return; }
            // Not from on top of it, or the last stretch would be built under their own feet.
            if (_w.Bridges.At(u.Pos) == 0 && _w.Bridges.InReach(o.TargetId, u.Pos, out var at))
            {
                if (u.Moving) _w.Movement.Stop(u);
                u.Facing = SMath.RotateTowards(u.Facing, (at - u.Pos).Angle, u.Def.TurnRate * World.Dt);
                if (_w.Bridges.Work(o.TargetId, u, at)) Complete(u);
                return;
            }
            if (!u.Moving || (_w.Tick + u.Id) % 45 == 0) _w.Movement.RequestMove(u, o.Pos);
        }

        void RepairAtDepot(Unit u, int depotId)
        {
            var d = _w.GetBuilding(depotId);
            if (!_w.Service.VisitDepot(u, d)) return;
            if (u.Moving) _w.Movement.Stop(u);
            Complete(u);
            if (u.CurrentOrder.Type != OrderType.None || d == null) return;
            if (u.Def.Has(UnitAbility.Harvester)) { u.HState = HarvestState.Seeking; return; }
            // Make room for the next one.
            if (d.DistanceTo(u.Pos) > 1.5f) return;
            var spot = _w.FindFreeCellNear(u.Pos + (u.Pos - d.Center).Normalized * 3f, u.MoveClass, 4, _w.TeamOf(u.Owner));
            if (!spot.HasValue) return;
            u.GuardPos = spot.Value.Center;
            _w.Movement.RequestMove(u, u.GuardPos);
        }

        // ------------------------------------------------------------------ Aircraft
        void ThinkAir(Unit u)
        {
            var o = u.CurrentOrder;
            bool needsAmmo = u.Def.Ammo > 0 && u.Ammo <= 0;
            if (u.AState == AirState.Docked)
            {
                Rearm(u);
                bool sortie = o.Type == OrderType.Move || o.Type == OrderType.Attack || o.Type == OrderType.AttackMove || o.Type == OrderType.Patrol || o.Type == OrderType.Guard
                    || o.Type == OrderType.ForceFireGround || o.Type == OrderType.AirPatrol;
                // A patrol only leaves in full order: it is meant to go on for a long time.
                bool ready = o.Type == OrderType.AirPatrol ? u.Ammo >= u.Def.Ammo && u.Hp >= u.MaxHp : !needsAmmo || o.Type == OrderType.Move;
                bool go = !_w.Field.Storm && sortie && ready;
                if (_w.Service.ServiceAircraft(u, go)) return;
                if (_w.Field.Storm) return;     // nothing takes off in a storm
                if (sortie)
                {
                    if (ready) { u.AState = AirState.TakingOff; if (o.Type != OrderType.Attack && o.Type != OrderType.Guard) _w.Movement.RequestMove(u, o.Pos); }
                }
                else if (o.Type != OrderType.None && o.Type != OrderType.Rearm) Complete(u);
                return;
            }
            if (u.AState == AirState.TakingOff) return;
            if (needsAmmo && o.Type != OrderType.Move && o.Type != OrderType.Unload && o.Type != OrderType.Rearm)
            {
                ReturnToPad(u);
                return;
            }
            switch (o.Type)
            {
                case OrderType.Attack:
                    {
                        var t = _w.Get(o.TargetId);
                        if (t == null || !_w.Combat.CanTarget(u, t)) { Complete(u); break; }
                        if (!_w.Combat.VisibleTo(t, _w.TeamOf(u.Owner)) && !(t is Building)) { Complete(u); break; }
                        AirEngage(u, t);
                    }
                    break;
                case OrderType.Move:
                    if (!u.Moving) Complete(u);
                    else if (u.Def.Locomotor == Locomotor.Helicopter) OpportunityFire(u);
                    break;
                case OrderType.AttackMove:
                case OrderType.Patrol:
                case OrderType.Guard:
                    {
                        var center = o.Type == OrderType.Guard ? u.GuardPos : u.Pos;
                        var t = _w.Get(u.TargetId);
                        if (t == null || !_w.Combat.VisibleTo(t, _w.TeamOf(u.Owner)) || (_w.Tick + u.Id) % 10 == 0)
                        {
                            var nt = _w.Combat.FindTarget(u, center, u.SightRange + 1);
                            if (nt != null) t = nt;
                            u.TargetId = t?.Id ?? 0;
                        }
                        if (t != null && u.IsArmed) AirEngage(u, t);
                        else
                        {
                            if (o.Type == OrderType.Patrol && Vec2.Distance(u.Pos, o.Pos) < 1.5f)
                            {
                                u.CurrentOrder = new Order(OrderType.Patrol, o.Pos2) { Pos2 = o.Pos };
                                _w.Movement.RequestMove(u, o.Pos2);
                            }
                            else if (o.Type == OrderType.AttackMove && Vec2.Distance(u.Pos, o.Pos) < 1.5f) Complete(u);
                            else if (!u.Moving && o.Type != OrderType.Guard) _w.Movement.RequestMove(u, o.Pos);
                            else if (o.Type == OrderType.Guard && !u.Moving && Vec2.Distance(u.Pos, u.GuardPos) > 2) _w.Movement.RequestMove(u, u.GuardPos);
                        }
                    }
                    break;
                case OrderType.AirPatrol: AirPatrol(u); break;
                case OrderType.ForceFireGround: BombGround(u, o.Pos); break;
                case OrderType.Unload: Unload(u); break;
                case OrderType.UseAbility: UseAbility(u); break;
                case OrderType.Rearm: ReturnToPad(u); break;
                case OrderType.None:
                    if (u.Def.Locomotor == Locomotor.Air)
                    {
                        // Jets return to base when idle.
                        if (u.Def.Has(UnitAbility.Recon) && u.Moving) break;
                        if (HasPadAvailable(u)) ReturnToPad(u);
                    }
                    else if (u.IsArmed && u.Stance != Stance.HoldFire)
                    {
                        var t = _w.Get(u.TargetId);
                        if (t == null || (_w.Tick + u.Id) % 10 == 0) { t = _w.Combat.FindTarget(u, u.Pos, u.SightRange); u.TargetId = t?.Id ?? 0; }
                        if (t != null && Vec2.Distance(u.Pos, t.Pos) < u.SightRange + 3) AirEngage(u, t);
                    }
                    break;
                default: Complete(u); break;
            }
        }

        public const float PatrolRadius = 4.5f, PatrolReach = 11f;

        /// <summary>
        /// Circles over a place. Aircraft that can fight others take on enemy aircraft near it and leave the ground alone, the
        /// rest attack ground targets there. They go home to rearm or for repairs and come back by themselves.
        /// </summary>
        void AirPatrol(Unit u)
        {
            var o = u.CurrentOrder;
            if ((u.HpRatio < 0.45f || u.AState == AirState.Landing) && HasPadAvailable(u)) { u.TargetId = 0; ReturnToPad(u); return; }
            if (u.IsArmed && u.Stance != Stance.HoldFire)
            {
                int team = _w.TeamOf(u.Owner);
                bool fighter = (_w.Combat.TargetMask(u) & TargetLayer.Air) != 0;
                var t = _w.Get(u.TargetId);
                if (t != null && (!_w.Combat.CanTarget(u, t) || !_w.Combat.VisibleTo(t, team) || Vec2.Distance(t.Pos, o.Pos) > PatrolReach + 4f || fighter && t.Layer != TargetLayer.Air)) t = null;
                if (t == null && (_w.Tick + u.Id) % 5 == 0)
                {
                    if (!fighter) t = _w.Combat.FindTarget(u, o.Pos, PatrolReach - 2f);
                    else
                    {
                        float best = float.MaxValue;
                        foreach (var e in _w.Units)
                        {
                            if (e.Dead || !e.IsAir || e.Layer != TargetLayer.Air || !_w.IsEnemy(u.Owner, e.Owner) || Vec2.Distance(e.Pos, o.Pos) > PatrolReach) continue;
                            float d = Vec2.Distance(e.Pos, u.Pos);
                            if (d < best && _w.Combat.CanTarget(u, e) && _w.Combat.VisibleTo(e, team)) { best = d; t = e; }
                        }
                    }
                }
                u.TargetId = t?.Id ?? 0;
                if (t != null) { AirEngage(u, t); return; }
            }
            // Always heads for a point further along the circle.
            var from = u.Pos - o.Pos;
            float angle = from.SqrLength < 0.5f ? u.Id : from.Angle;
            var next = o.Pos + Vec2.FromAngle(angle + 0.9f) * PatrolRadius;
            next = new Vec2(SMath.Clamp(next.X, 1f, _w.Map.Width - 1f), SMath.Clamp(next.Y, 1f, _w.Map.Height - 1f));
            if (from.Length > PatrolRadius * 2.5f) next = o.Pos;
            if (!u.Moving || (_w.Tick + u.Id) % 8 == 0) _w.Movement.RequestMove(u, next);
        }

        /// <summary>Attacks a place on the ground. A bridge is finished when it is down.</summary>
        void BombGround(Unit u, Vec2 pos)
        {
            if (_w.Bridges.BrokenAt(pos)) { Complete(u); return; }
            if (u.Def.Locomotor == Locomotor.Air)
            {
                _w.Movement.RequestMove(u, pos);
                u.MoveGoal = pos; u.Moving = true;
                _w.Combat.EngageGround(u, pos, false);
            }
            else if (_w.Combat.EngageGround(u, pos)) u.Moving = false;
            else if (!u.Moving || (_w.Tick + u.Id) % 15 == 0) _w.Movement.RequestMove(u, pos);
        }

        void AirEngage(Unit u, Entity t)
        {
            u.TargetId = t.Id;
            bool jet = u.Def.Locomotor == Locomotor.Air;
            float d = Vec2.Distance(u.Pos, t.Pos);
            bool bomber = u.Weapons.Count > 0 && u.Weapons[0].Def != null && u.Weapons[0].Def.Projectile == ProjectileKind.Bomb;
            if (jet)
            {
                // Strafing runs: fly at the target; overshoot and loop back.
                _w.Movement.RequestMove(u, t.Pos + Vec2.FromAngle(u.Facing) * (bomber ? 0.5f : -1f));
                u.MoveGoal = t.Pos;
                u.Moving = true;
                _w.Combat.Engage(u, t, false);
            }
            else
            {
                float range = _w.Combat.MaxRange(u, t.Layer);
                if (d > range * 0.85f)
                {
                    if (!u.Moving || (_w.Tick + u.Id) % 15 == 0) _w.Movement.RequestMove(u, t.Pos);
                }
                else
                {
                    u.Moving = false;
                    u.Facing = SMath.RotateTowards(u.Facing, (t.Pos - u.Pos).Angle, u.Def.TurnRate * 1.5f * World.Dt);
                }
                _w.Combat.Engage(u, t, true);
            }
        }

        bool HasPadAvailable(Unit u)
        {
            if (u.PadBuildingId != 0 && _w.GetBuilding(u.PadBuildingId)?.Owner == u.Owner) return true;
            return FindPad(u, out _, out _);
        }

        bool FindPad(Unit u, out Building pad, out int index)
        {
            pad = null; index = -1;
            float best = float.MaxValue;
            foreach (var b in _w.Buildings)
            {
                if (b.Dead || b.Owner != u.Owner || b.Pads.Length == 0 || b.BuildUp < 1) continue;
                int i = _w.Service.FreeSlot(b, u);
                float d = Vec2.Distance(u.Pos, b.Center);
                if (i >= 0 && d < best) { best = d; pad = b; index = i; }
            }
            return pad != null;
        }

        void ReturnToPad(Unit u)
        {
            var pad = _w.GetBuilding(u.PadBuildingId);
            if (u.AState == AirState.Landing && pad != null) return;      // already on its way down
            if (pad == null || u.PadIndex < 0 || pad.Owner != u.Owner)
            {
                _w.ReleasePad(u);
                if (!FindPad(u, out pad, out int idx))
                {
                    // Nowhere to land: helicopters hover, jets orbit near home.
                    if (u.Def.Locomotor == Locomotor.Air)
                    {
                        var home = _w.GetPlayer(u.Owner)?.StartCell.Center ?? u.Pos;
                        if (!u.Moving && Vec2.Distance(u.Pos, home) > 4) _w.Movement.RequestMove(u, home);
                    }
                    if (u.CurrentOrder.Type == OrderType.Rearm) Complete(u);
                    return;
                }
                _w.Service.Assign(u, pad, idx);
            }
            var pos = ServiceSystem.ParkingSpot(pad, u.PadIndex);
            float d = Vec2.Distance(u.Pos, pos);
            if (u.Def.Locomotor == Locomotor.Air && ServiceSystem.HasHangar(pad))
            {
                // Jets line up with the runway before they come down.
                var line = ServiceSystem.Approach(pad, u.PadIndex);
                if (Vec2.Distance(u.Pos, line) < 2.5f) { u.AState = AirState.Landing; u.MoveGoal = pos; u.Moving = true; }
                else if (!u.Moving || Vec2.Distance(u.MoveGoal, line) > 0.5f) _w.Movement.RequestMove(u, line);
                return;
            }
            if (d < 2.5f || (u.Def.Locomotor == Locomotor.Helicopter && d < 4))
            {
                u.AState = AirState.Landing;
                u.MoveGoal = pos;
                u.Moving = true;
            }
            else if (!u.Moving || Vec2.Distance(u.MoveGoal, pos) > 0.5f) { _w.Movement.RequestMove(u, pos); }
        }

        void Rearm(Unit u)
        {
            var pad = _w.GetBuilding(u.PadBuildingId);
            if (pad == null) { u.AState = AirState.TakingOff; return; }
            u.RearmTimer += World.Dt;
            var p = _w.GetPlayer(u.Owner);
            float per = 1.2f * (p != null ? p.Mods.UnitMult(TechEffectKind.ReloadMult, u.Def) : 1f);
            if (pad.Owner == u.Owner && p != null && p.LowPower) per *= 2f;
            if (u.RearmTimer >= per)
            {
                u.RearmTimer = 0;
                if (u.Ammo < u.Def.Ammo) u.Ammo = Math.Min(u.Def.Ammo, u.Ammo + Math.Max(1, u.Def.Ammo / 6));
            }
            if (u.CurrentOrder.Type == OrderType.Rearm && u.Ammo >= u.Def.Ammo && u.Hp >= u.MaxHp && u.ServiceStep == ServiceSystem.None) Complete(u);
        }

        // ------------------------------------------------------------------ Passive abilities (every 8 ticks)
        void Passive(Unit u)
        {
            float dt = World.Dt * 8;
            if (u.Def.HealRate <= 0 || u.Disabled) return;
            bool inf = u.Def.Has(UnitAbility.HealInfantry);
            bool veh = u.Def.Has(UnitAbility.RepairVehicles);
            bool nav = u.Def.Has(UnitAbility.RepairNaval);
            _w.Spatial.UnitsNear(u.Pos, 3f, _near);
            Unit best = null; float worst = 1f;
            foreach (var o in _near)
            {
                if (o == u || !_w.IsAlly(o.Owner, u.Owner) || o.Hp >= o.MaxHp || o.IsInside) continue;
                bool ok = (inf && o.Def.Category == UnitCategory.Infantry) || (veh && o.Def.Category == UnitCategory.Vehicle) || (nav && o.Def.Category == UnitCategory.Naval);
                if (!ok) continue;
                if (o.HpRatio < worst) { worst = o.HpRatio; best = o; }
            }
            if (best != null)
            {
                best.Hp = Math.Min(best.MaxHp, best.Hp + u.Def.HealRate * dt);
                if ((_w.Tick / 8) % 4 == 0) _w.Emit(new SimEvent { Type = SimEventType.Healed, Player = u.Owner, EntityId = best.Id, OtherId = u.Id, Pos = best.Pos });
            }
        }
    }

    public static class UnitExtensions
    {
        public static string DeploysIntoDef(this Unit u) => u.Def.DeploysInto;
    }
}
