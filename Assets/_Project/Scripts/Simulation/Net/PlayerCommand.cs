using System;
using System.Collections.Generic;
using System.IO;

namespace RTS.Sim
{
    public enum CommandKind : byte
    {
        Move, AttackMove, Attack, ForceFire, Guard, GuardHere, Patrol, Stop, Scatter, SetStance, Deploy, Enter, Capture, Harvest,
        ReturnCargo, RepairAtDepot, ReturnToBase, Sell, ToggleRepair, SetRally, Enqueue, Cancel, Hold, Place, LaunchPower,
        ChoosePath, UseAbility, SetAutoCast, Garrison, Evacuate, Drive, Steer, PickCommander, ChooseKit, RepairBridge,
        Hijack, Tunnel, Train,
        Leave,          // a person left an online match (Flag: by choice). Only the host may add this one
        Count
    }

    /// <summary>
    /// One order from a person at the keyboard, as data. Every order goes through this class, so what happens in a
    /// single-player game is exactly what happens on every PC of an online match.
    /// </summary>
    public class PlayerCommand
    {
        public const int MaxIds = 2000;
        static readonly int[] NoIds = new int[0];

        public CommandKind Kind;
        public int Player;
        public int[] Ids = NoIds;
        public int Target;          // entity id, or a small number whose meaning depends on the kind (stance, queue, power)
        public Vec2 Pos;
        public bool Queue, Flag;
        public string DefId = "";

        /// <summary>Carries the order out. Returns false if it was not possible.</summary>
        public bool Apply(World w)
        {
            w.Recorder?.Add(w.Tick, this);
            var p = w.GetPlayer(Player);
            if (p == null || p.IsNeutral || (p.Defeated && Kind != CommandKind.Leave)) return false;
            var c = w.Commands;
            switch (Kind)
            {
                case CommandKind.Move: c.Move(Ids, Player, Pos, Queue, Flag); return true;
                case CommandKind.AttackMove: c.AttackMove(Ids, Player, Pos, Queue); return true;
                case CommandKind.Attack: c.Attack(Ids, Player, Target, Queue); return true;
                case CommandKind.ForceFire: c.ForceFire(Ids, Player, Pos); return true;
                case CommandKind.Guard: c.Guard(Ids, Player, Pos, Target); return true;
                case CommandKind.GuardHere: c.GuardHere(Ids, Player); return true;
                case CommandKind.Patrol: c.Patrol(Ids, Player, Pos); return true;
                case CommandKind.Stop: c.Stop(Ids, Player); return true;
                case CommandKind.Scatter: c.Scatter(Ids, Player); return true;
                case CommandKind.SetStance: c.SetStance(Ids, Player, (Stance)Target); return true;
                case CommandKind.Deploy: c.Deploy(Ids, Player); return true;
                case CommandKind.Enter: c.Enter(Ids, Player, Target); return true;
                case CommandKind.Capture: c.Capture(Ids, Player, Target); return true;
                case CommandKind.RepairBridge: c.RepairBridge(Ids, Player, Target); return true;
                case CommandKind.Hijack: c.Hijack(Ids, Player, Target); return true;
                case CommandKind.Tunnel: c.Tunnel(Ids, Player, Target); return true;
                case CommandKind.Train: return c.Train(Ids, Player);
                case CommandKind.Harvest: c.Harvest(Ids, Player, Pos); return true;
                case CommandKind.ReturnCargo: c.ReturnCargo(Ids, Player, Target); return true;
                case CommandKind.RepairAtDepot: c.RepairAtDepot(Ids, Player, Target); return true;
                case CommandKind.ReturnToBase: c.ReturnToBase(Ids, Player); return true;
                case CommandKind.Sell: c.Sell(Target, Player); return true;
                case CommandKind.ToggleRepair: c.ToggleRepair(Target, Player); return true;
                case CommandKind.SetRally: c.SetRally(Target, Player, Pos); return true;
                case CommandKind.Enqueue: return c.Enqueue(Player, DefId, Flag);
                case CommandKind.Cancel: c.Cancel(Player, (ProductionQueueType)Target, DefId); return true;
                case CommandKind.Hold: c.Hold(Player, (ProductionQueueType)Target); return true;
                case CommandKind.Place: return c.Place(Player, (ProductionQueueType)Target, Int2.Floor(Pos), Flag) != null;
                case CommandKind.LaunchPower: return c.LaunchPower(Player, (SupportPowerKind)Target, Pos);
                case CommandKind.ChoosePath: return c.ChoosePath(Ids, Player, Target, Flag);
                case CommandKind.UseAbility: return w.Abilities.Order(Player, Ids, DefId, Pos, Target);
                case CommandKind.SetAutoCast: c.SetAutoCast(Ids, Player, Flag); return true;
                case CommandKind.Garrison: c.Garrison(Ids, Player, Target); return true;
                case CommandKind.Evacuate: c.Evacuate(Target, Player); return true;
                case CommandKind.Drive: return c.Drive(Ids.Length > 0 ? Ids[0] : 0, Player, Flag);
                case CommandKind.Steer: c.Steer(Ids.Length > 0 ? Ids[0] : 0, Player, Pos, Target / 3 - 1, Target % 3 - 1, Flag); return true;
                case CommandKind.PickCommander: return w.Commanders.Pick(Player, Target);
                case CommandKind.ChooseKit: w.Soldiers.ChooseKit(p, Target); return true;
                case CommandKind.Leave: Departure.Apply(w, p, Flag); return true;
            }
            return false;
        }

        public void Write(BinaryWriter w)
        {
            w.Write((byte)Kind);
            w.Write((byte)Player);
            w.Write((byte)((Queue ? 1 : 0) | (Flag ? 2 : 0)));
            w.Write(Target);
            w.Write(Pos.X); w.Write(Pos.Y);
            w.Write(DefId ?? "");
            w.Write((ushort)Ids.Length);
            foreach (var id in Ids) w.Write(id);
        }

        /// <summary>Reads and checks one order. Throws InvalidDataException on anything the game itself would never send.</summary>
        public static PlayerCommand Read(BinaryReader r)
        {
            var c = new PlayerCommand { Kind = (CommandKind)r.ReadByte(), Player = r.ReadByte() };
            int flags = r.ReadByte();
            c.Queue = (flags & 1) != 0; c.Flag = (flags & 2) != 0;
            c.Target = r.ReadInt32();
            c.Pos = new Vec2(r.ReadSingle(), r.ReadSingle());
            c.DefId = r.ReadString();
            int n = r.ReadUInt16();
            if (n > MaxIds) throw new InvalidDataException("Too many units in one order.");
            if (n > 0) c.Ids = new int[n];
            for (int i = 0; i < n; i++) c.Ids[i] = r.ReadInt32();
            c.Validate();
            return c;
        }

        void Validate()
        {
            if (Kind >= CommandKind.Count) throw new InvalidDataException("Unknown order.");
            if (!(Math.Abs(Pos.X) < 10000f) || !(Math.Abs(Pos.Y) < 10000f)) throw new InvalidDataException("Order outside the map.");
            int limit = int.MaxValue;
            switch (Kind)
            {
                case CommandKind.SetStance: limit = Enum.GetValues(typeof(Stance)).Length; break;
                case CommandKind.Cancel: case CommandKind.Hold: case CommandKind.Place: limit = Enum.GetValues(typeof(ProductionQueueType)).Length; break;
                case CommandKind.LaunchPower: limit = (int)SupportPowerKind.Count; break;
                case CommandKind.ChoosePath: case CommandKind.ChooseKit: limit = 3; break;
                case CommandKind.Steer: limit = 9; break;
                case CommandKind.PickCommander: limit = 2; break;
            }
            if (limit != int.MaxValue && (Target < 0 || Target >= limit)) throw new InvalidDataException("Order out of range.");
        }
    }

    /// <summary>
    /// The orders the interface gives for the person playing. Offline they are carried out at once. In an online match
    /// Outgoing is set, and they are sent to be carried out by every PC in the same simulation step.
    /// </summary>
    public class PlayerOrders
    {
        readonly World _w;
        public Action<PlayerCommand> Outgoing;
        public PlayerOrders(World w) { _w = w; }

        bool Send(PlayerCommand c)
        {
            if (Outgoing == null) return c.Apply(_w);
            Outgoing(c);
            return true;
        }

        static int[] Copy(IEnumerable<int> ids)
        {
            var l = new List<int>(ids);
            if (l.Count > PlayerCommand.MaxIds) l.RemoveRange(PlayerCommand.MaxIds, l.Count - PlayerCommand.MaxIds);
            return l.ToArray();
        }

        void Units(CommandKind k, IEnumerable<int> ids, int player, Vec2 pos = default(Vec2), int target = 0, bool queue = false, bool flag = false) =>
            Send(new PlayerCommand { Kind = k, Ids = Copy(ids), Player = player, Pos = pos, Target = target, Queue = queue, Flag = flag });

        public void Move(IEnumerable<int> ids, int player, Vec2 pos, bool queue = false, bool formation = true) => Units(CommandKind.Move, ids, player, pos, 0, queue, formation);
        public void AttackMove(IEnumerable<int> ids, int player, Vec2 pos, bool queue = false) => Units(CommandKind.AttackMove, ids, player, pos, 0, queue);
        public void Attack(IEnumerable<int> ids, int player, int target, bool queue = false) => Units(CommandKind.Attack, ids, player, default(Vec2), target, queue);
        public void ForceFire(IEnumerable<int> ids, int player, Vec2 pos) => Units(CommandKind.ForceFire, ids, player, pos);
        public void Guard(IEnumerable<int> ids, int player, Vec2 pos, int target = 0) => Units(CommandKind.Guard, ids, player, pos, target);
        public void GuardHere(IEnumerable<int> ids, int player) => Units(CommandKind.GuardHere, ids, player);
        public void Patrol(IEnumerable<int> ids, int player, Vec2 pos) => Units(CommandKind.Patrol, ids, player, pos);
        public void Stop(IEnumerable<int> ids, int player) => Units(CommandKind.Stop, ids, player);
        public void Scatter(IEnumerable<int> ids, int player) => Units(CommandKind.Scatter, ids, player);
        public void SetStance(IEnumerable<int> ids, int player, Stance s) => Units(CommandKind.SetStance, ids, player, default(Vec2), (int)s);
        public void Deploy(IEnumerable<int> ids, int player) => Units(CommandKind.Deploy, ids, player);
        public void Enter(IEnumerable<int> ids, int player, int transport) => Units(CommandKind.Enter, ids, player, default(Vec2), transport);
        public void Capture(IEnumerable<int> ids, int player, int building) => Units(CommandKind.Capture, ids, player, default(Vec2), building);
        public void RepairBridge(IEnumerable<int> ids, int player, int bridge) => Units(CommandKind.RepairBridge, ids, player, default(Vec2), bridge);
        public void Hijack(IEnumerable<int> ids, int player, int vehicle) => Units(CommandKind.Hijack, ids, player, default(Vec2), vehicle);
        public void Tunnel(IEnumerable<int> ids, int player, int exit) => Units(CommandKind.Tunnel, ids, player, default(Vec2), exit);
        public void Train(IEnumerable<int> ids, int player) => Units(CommandKind.Train, ids, player);
        public void Harvest(IEnumerable<int> ids, int player, Vec2 pos) => Units(CommandKind.Harvest, ids, player, pos);
        public void ReturnCargo(IEnumerable<int> ids, int player, int refinery = 0) => Units(CommandKind.ReturnCargo, ids, player, default(Vec2), refinery);
        public void RepairAtDepot(IEnumerable<int> ids, int player, int depot) => Units(CommandKind.RepairAtDepot, ids, player, default(Vec2), depot);
        public void ReturnToBase(IEnumerable<int> ids, int player) => Units(CommandKind.ReturnToBase, ids, player);

        public void Sell(int building, int player) => Send(new PlayerCommand { Kind = CommandKind.Sell, Player = player, Target = building });
        public void ToggleRepair(int building, int player) => Send(new PlayerCommand { Kind = CommandKind.ToggleRepair, Player = player, Target = building });
        public void SetRally(int building, int player, Vec2 pos) => Send(new PlayerCommand { Kind = CommandKind.SetRally, Player = player, Target = building, Pos = pos });

        public void ChoosePath(IEnumerable<int> ids, int player, int path, bool always) => Units(CommandKind.ChoosePath, ids, player, default(Vec2), path, false, always);
        public bool UseAbility(IEnumerable<int> ids, int player, string ability, Vec2 pos, int target = 0) =>
            Send(new PlayerCommand { Kind = CommandKind.UseAbility, Ids = Copy(ids), Player = player, DefId = ability, Pos = pos, Target = target });
        public void SetAutoCast(IEnumerable<int> ids, int player, bool on) => Units(CommandKind.SetAutoCast, ids, player, default(Vec2), 0, false, on);
        public void Garrison(IEnumerable<int> ids, int player, int building) => Units(CommandKind.Garrison, ids, player, default(Vec2), building);
        public void Evacuate(int building, int player) => Send(new PlayerCommand { Kind = CommandKind.Evacuate, Player = player, Target = building });
        /// <summary>Starts or stops driving a unit in person.</summary>
        public bool Drive(int unit, int player, bool on) => Send(new PlayerCommand { Kind = CommandKind.Drive, Ids = new[] { unit }, Player = player, Flag = on });
        /// <summary>What the driver does now: -1, 0 or 1 forward and to the right, where they aim, and the trigger.</summary>
        public void Steer(int unit, int player, Vec2 aim, int forward, int side, bool fire) =>
            Send(new PlayerCommand { Kind = CommandKind.Steer, Ids = new[] { unit }, Player = player, Pos = aim, Target = (forward + 1) * 3 + side + 1, Flag = fire });
        public bool PickCommander(int player, int choice) => Send(new PlayerCommand { Kind = CommandKind.PickCommander, Player = player, Target = choice });
        public void ChooseKit(int player, int kit) => Send(new PlayerCommand { Kind = CommandKind.ChooseKit, Player = player, Target = kit });

        // These say whether the order is possible right now. Online it is checked again when it is carried out.
        public bool Enqueue(int player, string defId, bool tech = false) =>
            _w.Production.CanEnqueue(player, defId, tech) && Send(new PlayerCommand { Kind = CommandKind.Enqueue, Player = player, DefId = defId, Flag = tech });
        public void Cancel(int player, ProductionQueueType q, string defId) => Send(new PlayerCommand { Kind = CommandKind.Cancel, Player = player, Target = (int)q, DefId = defId });
        public void Hold(int player, ProductionQueueType q) => Send(new PlayerCommand { Kind = CommandKind.Hold, Player = player, Target = (int)q });

        public bool Place(int player, ProductionQueueType q, Int2 origin, bool rotated)
        {
            var c = new PlayerCommand { Kind = CommandKind.Place, Player = player, Target = (int)q, Pos = origin.Center, Flag = rotated };
            if (Outgoing == null) return c.Apply(_w);
            var def = Catalog.Building(_w.GetPlayer(player)?.Ready[(int)q] ?? "");
            return def != null && _w.Production.CanPlace(player, def, origin, rotated) && Send(c);
        }

        public bool LaunchPower(int player, SupportPowerKind kind, Vec2 target)
        {
            var c = new PlayerCommand { Kind = CommandKind.LaunchPower, Player = player, Target = (int)kind, Pos = target };
            if (Outgoing == null) return c.Apply(_w);
            var p = _w.GetPlayer(player);
            return p != null && p.PowerReady[(int)kind] && Send(c);
        }
    }

    /// <summary>What happens to a side when the person playing it leaves an online match.</summary>
    public static class Departure
    {
        /// <summary>
        /// The computer takes over for a lost connection, or when a teammate is still playing. Somebody who quits alone surrenders.
        /// </summary>
        public static void Apply(World w, Player p, bool quit)
        {
            if (w.GameOver || !p.IsHuman) return;
            bool takeOver = !quit || w.Players.Exists(o => o.Id != p.Id && o.IsHuman && !o.Defeated && o.Team == p.Team);
            if (p.Defeated) { p.IsHuman = false; return; }
            if (takeOver) { HandToComputer(w, p); w.Emit(new SimEvent { Type = SimEventType.PlayerLeft, Player = -1, OtherId = p.Id, Text = p.Name, Value = 1 }); return; }
            p.IsHuman = false;
            w.Emit(new SimEvent { Type = SimEventType.PlayerLeft, Player = -1, OtherId = p.Id, Text = p.Name });
            // Destroyed buildings can release survivors, so buildings go first and units after.
            foreach (var b in new List<Building>(w.Buildings)) if (!b.Dead && b.Owner == p.Id) w.Kill(b, 0);
            foreach (var u in new List<Unit>(w.Units)) if (!u.Dead && u.Owner == p.Id) w.Kill(u, 0);
        }

        public static void HandToComputer(World w, Player p)
        {
            if (!p.IsHuman || p.IsNeutral) return;
            p.IsHuman = false; p.IsAI = true;
            p.Difficulty = AIDifficulty.Hard; p.BuildLevel = -1;
            foreach (var u in w.Units) if (u.Owner == p.Id) Commands.Release(u);
            if (!p.Defeated) w.AIs.Add(new SkirmishAI(w, p.Id));
        }
    }

    /// <summary>A number that is the same on two PCs only if their battles are in the same state.</summary>
    public static class StateHash
    {
        public static ulong Of(World w)
        {
            ulong h = 14695981039346656037UL;
            void I(int v) { h = (h ^ (uint)v) * 1099511628211UL; }
            void F(float v) => I(BitConverter.ToInt32(BitConverter.GetBytes(v), 0));
            I(w.Tick); I(w.NextId); I((int)w.Rng.State); I(w.GameOver ? 1 : 0);
            foreach (var p in w.Players)
            {
                F(p.Credits); I(p.PowerProduced); I(p.PowerConsumed); I(p.Researched.Count); I(p.Defeated ? 1 : 0); I(p.IsAI ? 1 : 0);
                F(p.BattleXp); I(p.CommanderPicks.Count); I(p.GrantedPowers.Count); I(p.SoldierUnit);
                foreach (var charge in p.PowerCharge) F(charge);
                foreach (var q in p.Queues) foreach (var it in q) { F(it.Progress); I(it.Count); }
            }
            foreach (var u in w.Units)
            {
                I(u.Id); F(u.Pos.X); F(u.Pos.Y); F(u.Facing); F(u.Hp); F(u.Cargo); I((int)u.CurrentOrder.Type); I(u.TargetId); I((int)u.Stance);
                I(u.Rank); I(u.PathChoice); I(u.Salvage); I(u.CarrierId); I(u.Driven ? 1 : 0); I(u.DugIn ? 1 : 0); F(u.HackTimer); F(u.CopyTimer);
                foreach (var cd in u.ActiveCooldowns) F(cd);
            }
            foreach (var b in w.Buildings) { I(b.Id); I(b.Owner); F(b.Hp); F(b.BuildUp); I(b.TargetId); I(b.Garrison.Count); F(b.FallTimer); F(b.HackTimer); }
            foreach (var m in w.Tricks.Mines) { I(m.Owner); F(m.Pos.X); F(m.Pos.Y); }
            foreach (var s in w.Bridges.States) { F(s.Hp); I(s.Broken ? 1 : 0); }
            var field = w.Field.State;
            I(field.Wrecks.Count); F(field.StormLeft); F(field.NextStorm); I(field.Wave); F(field.NextWave);
            foreach (var p in w.Projectiles) { F(p.Pos.X); F(p.Pos.Y); }
            foreach (var o in w.Map.Ore) I(o);
            return h;
        }
    }
}
