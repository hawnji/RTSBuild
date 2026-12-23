using System;
using System.Collections.Generic;
using System.Linq;
using RTS.Sim;

namespace RTS.Headless
{
    /// <summary>Plays whole online matches between simulated PCs. Everything but the transport is the code the game ships with.</summary>
    public static partial class Program
    {
        /// <summary>A network inside the test, with delay and jitter on a simulated clock. Messages stay in order.</summary>
        class FakeNet
        {
            public double Now;
            public double Delay = 0.05, Jitter = 0.03;
            public readonly Random Rng = new Random(5);
            public FakeLink Host; public readonly List<FakeLink> Joined = new List<FakeLink>();
            public FakeLink Open() => Host = new FakeLink { Net = this, IsHost = true };
            public FakeLink Join()
            {
                var l = new FakeLink { Net = this, Id = Joined.Count + 1 };
                Joined.Add(l);
                Post(l, Host, new NetEvent { Type = NetEventType.Connected, Peer = l.Id });
                Post(Host, l, new NetEvent { Type = NetEventType.Connected, Peer = 0 });
                return l;
            }
            public void Post(FakeLink from, FakeLink to, NetEvent e)
            {
                double at = Math.Max(Now + Delay + Rng.NextDouble() * Jitter, to.Last.TryGetValue(from.Id, out var l) ? l : 0);
                to.Last[from.Id] = at;
                to.Inbox.Add((at, e));
            }
            public void Cut(FakeLink l)
            {
                if (l.Dead) return;
                Post(l, Host, new NetEvent { Type = NetEventType.Disconnected, Peer = l.Id, Reason = "cut" });
                Post(Host, l, new NetEvent { Type = NetEventType.Disconnected, Peer = 0, Reason = "cut" });
                l.Dead = true;
            }
        }

        class FakeLink : INetLink
        {
            public FakeNet Net; public int Id; public bool Dead;
            public bool IsHost { get; set; }
            public string JoinCode => "TEST"; public string Error => null;
            public readonly List<(double at, NetEvent e)> Inbox = new List<(double, NetEvent)>();
            public readonly Dictionary<int, double> Last = new Dictionary<int, double>();
            public int Sent;
            public void Update() { }
            public bool TryRead(out NetEvent e)
            {
                int best = -1;
                for (int i = 0; i < Inbox.Count; i++) if (Inbox[i].at <= Net.Now && (best < 0 || Inbox[i].at < Inbox[best].at)) best = i;
                if (best < 0) { e = default; return false; }
                e = Inbox[best].e; Inbox.RemoveAt(best); return true;
            }
            FakeLink To(int peer) => IsHost ? Net.Joined[peer - 1] : Net.Host;
            public void Send(int peer, byte[] data)
            {
                var t = To(peer);
                if (Dead || t.Dead) return;
                Sent += data.Length;
                Net.Post(this, t, new NetEvent { Type = NetEventType.Data, Peer = Id, Data = data });
            }
            public void Disconnect(int peer) => Net.Cut(To(peer));
            public void Close() { if (IsHost) foreach (var j in Net.Joined) Net.Cut(j); else Net.Cut(this); }
        }

        /// <summary>One PC: a game, its world, and a person who gives orders at random.</summary>
        class Pc
        {
            public string Name; public NetGame Net; public World W; public Random Hand; public FakeLink Link;
            public bool Frozen, Idle; public double LoadAt = -1; public int Orders; public readonly Dictionary<int, ulong> Seen = new Dictionary<int, ulong>();
            public readonly HashSet<CommandKind> Used = new HashSet<CommandKind>();
            public int MaxWait; int _wait;

            public void Frame(double now, float dt)
            {
                if (Frozen) return;
                Net.Update(dt);
                if (Net.Phase == NetPhase.Lobby) { W = null; LoadAt = -1; }
                if (Net.Phase == NetPhase.Loading && W == null)
                {
                    if (LoadAt < 0) LoadAt = now + 0.5 + Hand.NextDouble() * 2;
                    else if (now >= LoadAt) { Seen.Clear(); W = GameSetup.CreateSkirmish(SimSerializer.Clone(Net.Match)); Net.WorldReady(W); }
                }
                if (Net.Phase != NetPhase.Playing || W == null) return;
                int n = Net.Advance(dt);
                if (n > 0) _wait = 0; else MaxWait = Math.Max(MaxWait, ++_wait);
                for (int i = 0; i < n && Net.Phase == NetPhase.Playing; i++)
                {
                    Net.Step(); W.Events.Clear();
                    Seen[W.Tick] = StateHash.Of(W);
                }
                if (n > 0 && !Idle && !W.GameOver) Act();
            }

            void Act()
            {
                var me = W.GetPlayer(Net.LocalPlayer);
                if (me.Defeated || Hand.NextDouble() > 0.35) return;
                var o = W.Orders; int id = me.Id;
                var mine = W.Units.Where(u => !u.Dead && u.Owner == id && !u.IsInside).ToList();
                var ids = mine.Where(_ => Hand.Next(3) == 0).Select(u => u.Id).ToArray();
                var pos = new Vec2((float)Hand.NextDouble() * W.Map.Width, (float)Hand.NextDouble() * W.Map.Height);
                var foe = W.Units.Cast<Entity>().Concat(W.Buildings).Where(e => W.IsEnemy(id, e.Owner)).OrderBy(e => Vec2.Distance(e.Pos, me.StartCell.Center)).FirstOrDefault();
                var own = W.Buildings.Where(b => b.Owner == id && !b.Dead).ToList();
                Building pick = own.Count > 0 ? own[Hand.Next(own.Count)] : null;
                Orders++;
                int k = Hand.Next(26); Used.Add((CommandKind)Math.Min(k, 24));
                switch (k)
                {
                    case 0: o.Move(ids, id, pos, Hand.Next(2) == 0, Hand.Next(2) == 0); break;
                    case 1: o.AttackMove(ids, id, foe != null ? foe.Pos : pos); break;
                    case 2: if (foe != null) o.Attack(ids, id, foe.Id); break;
                    case 3: if (Hand.Next(4) == 0) o.ForceFire(ids, id, pos); break;
                    case 4: if (mine.Count > 0) o.Guard(ids, id, mine[0].Pos, mine[0].Id); break;
                    case 5: o.GuardHere(ids, id); break;
                    case 6: o.Patrol(ids, id, pos); break;
                    case 7: if (Hand.Next(4) == 0) o.Stop(ids, id); break;
                    case 8: o.Scatter(ids, id); break;
                    case 9: o.SetStance(ids, id, (Stance)Hand.Next(4)); break;
                    case 10: o.Deploy(mine.Where(u => u.Def.Has(UnitAbility.DeployToHQ)).Select(u => u.Id), id); break;
                    case 11: { var t = mine.FirstOrDefault(u => mine.Exists(v => v != u && W.Behavior.CanBoard(u, v))); if (t != null) o.Enter(ids, id, t.Id); break; }
                    case 12: { var c = W.Buildings.FirstOrDefault(b => b.Def.Capturable && b.Owner != id); if (c != null) o.Capture(ids, id, c.Id); break; }
                    case 13: o.Harvest(mine.Where(u => u.Def.Has(UnitAbility.Harvester)).Select(u => u.Id), id, Vec2.Zero); break;
                    case 14: { var r = own.FirstOrDefault(b => b.Def.Role == BuildingRole.Refinery); if (r != null) o.ReturnCargo(ids, id, r.Id); break; }
                    case 15: { var r = own.FirstOrDefault(b => b.Def.Role == BuildingRole.RepairDepot); if (r != null) o.RepairAtDepot(ids, id, r.Id); break; }
                    case 16: o.ReturnToBase(ids, id); break;
                    case 17: if (pick != null && Hand.Next(20) == 0) o.Sell(pick.Id, id); break;
                    case 18: if (pick != null) o.ToggleRepair(pick.Id, id); break;
                    case 19: if (pick != null) o.SetRally(pick.Id, id, pos); break;
                    case 21: if (Hand.Next(6) == 0) o.Cancel(id, (ProductionQueueType)Hand.Next(5), "ca_rifleman"); break;
                    case 22: if (Hand.Next(6) == 0) { var q = (ProductionQueueType)Hand.Next(3); o.Hold(id, q); o.Hold(id, q); } break;
                    case 24: for (int p = 0; p < me.PowerReady.Length; p++) if (me.PowerReady[p]) o.LaunchPower(id, (SupportPowerKind)p, foe != null ? foe.Pos : pos); break;
                    default: Build(me, o); break;
                }
            }

            void Build(Player me, PlayerOrders o)
            {
                for (int q = 0; q < me.Ready.Length; q++)
                {
                    if (me.Ready[q] == null) continue;
                    var spot = W.Production.FindPlacement(me.Id, Catalog.Building(me.Ready[q]), me.StartCell.Center, 14, new SimRandom(Hand.Next()), 1);
                    if (spot.HasValue) { o.Place(me.Id, (ProductionQueueType)q, spot.Value, false); return; }
                    o.Cancel(me.Id, (ProductionQueueType)q, me.Ready[q]);
                }
                var ids = Catalog.Buildings.Keys.Concat(Catalog.Units.Keys).ToList();
                for (int i = 0; i < 40; i++) if (o.Enqueue(me.Id, ids[Hand.Next(ids.Count)])) return;
                foreach (var t in Catalog.Techs.Keys) if (Hand.Next(3) == 0 && o.Enqueue(me.Id, t, true)) return;
            }
        }

        class NetTest
        {
            public readonly FakeNet Wire = new FakeNet();
            public readonly List<Pc> Pcs = new List<Pc>();
            public Pc Host => Pcs[0];

            public NetTest(string map, int seats, int people, bool freeForAll, double delay = 0.05, double jitter = 0.03)
            {
                Wire.Delay = delay; Wire.Jitter = jitter;
                var c = new SkirmishConfig { MapId = map };
                c.Settings.StartBase = StartingBase.SmallBase; c.Settings.StartUnits = StartingUnits.Heavy; c.Settings.StartingCredits = 30000;
                for (int i = 0; i < seats; i++) c.Slots.Add(new SlotConfig { Faction = Catalog.Playable[(i + 2 + seats) % Catalog.Playable.Length], Team = freeForAll || seats == 2 ? i : i / 2, Color = i, Difficulty = AIDifficulty.Normal });
                Add(new NetGame(Wire.Open(), "test", "Host"), Wire.Host);
                Host.Net.HostSetup(c);
                for (int i = 1; i < people; i++) Join("Guest " + i);
                for (int i = people; i < seats; i++) Host.Net.HostSeat(i, NetGame.SeatKind.Computer);
                Run(1);
                foreach (var p in Pcs.Skip(1)) { var s = p.Net.Config.Slots[p.Net.MySeat]; p.Net.RequestSeat(s.Faction, s.Team, s.Color, -1, true); }
                Run(1);
            }
            public Pc Join(string name, string build = "test") { var l = Wire.Join(); return Add(new NetGame(l, build, name), l); }
            Pc Add(NetGame g, FakeLink l) { var p = new Pc { Name = Pcs.Count == 0 ? "host" : "guest " + Pcs.Count, Net = g, Link = l, Hand = new Random(100 + Pcs.Count) }; Pcs.Add(p); return p; }
            public void Run(double seconds, Func<bool> until = null)
            {
                double end = Wire.Now + seconds; const float dt = 1f / 30f;
                while (Wire.Now < end && !(until != null && until())) { Wire.Now += dt; foreach (var p in Pcs) p.Frame(Wire.Now, dt); }
            }
            public void Start(string label)
            {
                string no = Host.Net.NotReady();
                if (no != null) Fail(label + ": cannot start: " + no);
                Host.Net.HostStart(77);
                Run(20, () => Pcs.All(p => p.Net.Phase == NetPhase.Playing));
                if (!Pcs.All(p => p.Net.Phase == NetPhase.Playing)) Fail(label + ": did not start: " + string.Join(", ", Pcs.Select(p => p.Net.Phase + " " + p.Net.CloseReason)));
            }
            /// <summary>Compares every step all these PCs have run.</summary>
            public int Check(string label, params Pc[] pcs)
            {
                if (pcs.Length == 0) pcs = Pcs.ToArray();
                int common = 0;
                foreach (var kv in pcs[0].Seen.OrderBy(k => k.Key))
                {
                    if (!pcs.All(p => p.Seen.ContainsKey(kv.Key))) continue;
                    common++;
                    if (pcs.All(p => p.Seen[kv.Key] == kv.Value)) continue;
                    Fail($"{label}: PCs differ from step {kv.Key}"); return common;
                }
                return common;
            }
        }

        static void Expect(bool ok, string what) { if (!ok) Fail(what); }

        static void RunNet(string filter)
        {
            Line("\n## Online matches between simulated PCs");
            var tests = new List<(string, Action<string>)>
            {
                ("1v1, 50 ms", l => NetMatch(l, new NetTest("twin_rivers", 2, 2, false), 420)),
                ("1v1, 200 ms and bad jitter", l => NetMatch(l, new NetTest("dust_basin", 2, 2, false, 0.2, 0.25), 300)),
                ("2v2, four people", l => NetMatch(l, new NetTest("crossroads", 4, 4, false), 300)),
                ("2v2, two people and two computers", l => NetMatch(l, new NetTest("crossroads", 4, 2, false), 420)),
                ("1v1v1v1, four people", l => NetMatch(l, new NetTest("crossroads", 4, 4, true, 0.08, 0.1), 300)),
                ("quit", NetQuit), ("lost connection", NetLost), ("frozen PC", NetFrozen), ("host quits", NetHostQuits),
                ("pause", NetPauses), ("lobby rules", NetLobbyRules), ("cheating and damage", NetCheats), ("different result", NetDesync), ("rematch", NetRematch), ("real sockets", NetSockets)
            };
            MapLibrary.Find("");     // builds the shared map list before the matches run side by side
            tests.RemoveAll(t => filter != null && !t.Item1.Contains(filter));
            System.Threading.Tasks.Parallel.ForEach(tests, t => { try { t.Item2(t.Item1); } catch (Exception ex) { lock (Report) Fail(t.Item1 + " crashed: " + ex); } });
        }

        static void NetMatch(string label, NetTest t, double seconds)
        {
            t.Start(label);
            foreach (var p in t.Pcs) p.MaxWait = 0;
            double from = t.Wire.Now;
            t.Run(seconds, () => t.Host.W.GameOver);
            int steps = t.Check(label);
            var w = t.Host.W;
            Expect(t.Pcs.All(p => p.Net.Phase == NetPhase.Playing), label + ": somebody was disconnected: " + string.Join(", ", t.Pcs.Select(p => p.Net.CloseReason)));
            Expect(steps > (t.Wire.Now - from) * World.TicksPerSecond * 0.9, $"{label}: only {steps} steps in {t.Wire.Now - from:F0} s");
            Expect(w.Players.Sum(p => p.Stats.UnitsLost) > 0, label + ": nobody fought");
            Line($"  {label}: {steps} steps identical on {t.Pcs.Count} PCs, {t.Pcs.Sum(p => p.Orders)} orders, {w.Units.Count} units, longest hitch {t.Pcs.Max(p => p.MaxWait) / 30f:F2} s, guest sends {t.Pcs[1].Link.Sent / (t.Wire.Now - from) / 1024:F1} KB/s, host {t.Host.Link.Sent / (t.Wire.Now - from) / 1024:F1} KB/s{(w.GameOver ? ", finished" : "")}");
        }

        static void NetQuit(string label)
        {
            var duel = new NetTest("twin_rivers", 2, 2, false);
            duel.Start(label); duel.Run(20); duel.Pcs[1].Net.Leave(); duel.Run(5);
            Expect(duel.Host.W.GameOver && duel.Host.W.WinningTeam == 0, label + ": the one who stayed did not win");

            var team = new NetTest("crossroads", 4, 4, false);
            team.Start(label); team.Run(20); team.Pcs[1].Net.Leave(); team.Run(40);
            Expect(team.Host.W.Players[1].IsAI && !team.Host.W.Players[1].Defeated && !team.Host.W.GameOver, label + ": the computer did not take over beside a teammate");
            Expect(team.Host.W.AIs.Count == 1, label + ": wrong number of computers");
            int steps = team.Check(label, team.Pcs[0], team.Pcs[2], team.Pcs[3]);
            Line($"  {label}: duel won by the one who stayed; in 2v2 the computer took over, {steps} steps identical");
        }

        static void NetLost(string label)
        {
            var t = new NetTest("twin_rivers", 2, 2, false);
            t.Start(label); t.Run(20); t.Wire.Cut(t.Pcs[1].Link); t.Run(20);
            Expect(t.Host.W.Players[1].IsAI && !t.Host.W.GameOver && t.Host.Net.Phase == NetPhase.Playing, label + ": the computer did not take over");
            Expect(t.Pcs[1].Net.Phase == NetPhase.Closed, label + ": the guest did not notice");
            Line($"  {label}: computer took over; the guest sees \"{t.Pcs[1].Net.CloseReason}\"");
        }

        static void NetFrozen(string label)
        {
            var t = new NetTest("crossroads", 4, 3, true);
            t.Start(label); t.Run(10);
            t.Pcs[1].Frozen = true; t.Run(10);
            Expect(t.Pcs[2].Net.WaitingFor == "Guest 1" && t.Host.Net.WaitingFor == "Guest 1", label + ": nobody is told who they wait for");
            int held = t.Host.W.Tick; t.Run(5);
            Expect(t.Host.W.Tick - held < 5, label + ": the match ran on without the frozen PC");
            t.Pcs[1].Frozen = false; t.Run(15);
            Expect(t.Host.Net.WaitingFor == "" && t.Host.W.Tick > held + 100, label + ": the match did not go on");
            Expect(t.Pcs[1].W.Tick > t.Host.W.Tick - 15, label + ": the PC did not catch up");
            int steps = t.Check(label);
            t.Pcs[1].Frozen = true; t.Run(70);
            Expect(t.Host.W.Players[1].IsAI && t.Host.W.Tick > held + 200, label + ": a PC that never answers was not dropped");
            t.Check(label, t.Pcs[0], t.Pcs[2]);
            t.Pcs[2].Frozen = true; t.Run(12);
            Expect(t.Host.Net.Waited > 3, label + ": the host is not told how long it has waited");
            held = t.Host.W.Tick; t.Host.Net.HostStopWaiting(); t.Run(5);
            Expect(t.Host.W.Players[2].IsAI && t.Host.W.Tick > held + 50, label + ": the host could not go on at once");
            Line($"  {label}: others waited, it caught up ({steps} steps identical), and was dropped when it never came back");
        }

        static void NetHostQuits(string label)
        {
            var t = new NetTest("crossroads", 4, 3, true);
            t.Start(label); t.Run(15); t.Host.Net.Leave(); t.Run(2);
            var g = t.Pcs[2];
            Expect(g.Net.Phase == NetPhase.Closed && g.Net.CloseReason.Contains("host left"), label + ": the guest was not told");
            g.Net.ContinueOffline();
            Expect(g.W.AIs.Count == 3 && g.W.Orders.Outgoing == null, label + ": cannot go on against the computer");
            for (int i = 0; i < 600; i++) g.W.Step();
            Line($"  {label}: the guest was told and could play on against {g.W.AIs.Count} computers");
        }

        static void NetPauses(string label)
        {
            var t = new NetTest("twin_rivers", 2, 2, false);
            t.Start(label); t.Run(10); t.Pcs[1].Net.SetPaused(true); t.Run(1);
            int at = t.Host.W.Tick; t.Run(60);
            Expect(t.Host.Net.Paused && t.Host.Net.PausedBy == "Guest 1" && t.Host.W.Tick == at && t.Host.Net.WaitingFor == "", label + ": the pause did not hold");
            t.Host.Net.SetPaused(false); t.Run(10);
            Expect(!t.Pcs[1].Net.Paused && t.Host.W.Tick > at + 100, label + ": the match did not go on");
            Line($"  {label}: held for a minute, {t.Check(label)} steps identical");
        }

        static void NetLobbyRules(string label)
        {
            var t = new NetTest("crossroads", 4, 3, true);
            var other = t.Join("Old", "other build"); t.Run(1);
            Expect(other.Net.Phase == NetPhase.Closed && other.Net.CloseReason.Contains("version"), label + ": a different version could join");
            var full = t.Join("Late"); t.Run(1);
            Expect(full.Net.Phase == NetPhase.Closed && full.Net.CloseReason.Contains("full"), label + ": a full game took another player");
            var g = t.Pcs[1].Net;
            g.RequestSeat(FactionId.Neutral, 99, 0, 55, true); t.Run(1);
            var s = t.Host.Net.Config.Slots[1];
            Expect(s.Faction != FactionId.Neutral && s.Team == 1 && s.StartIndex == -1 && s.Color != 0, label + ": a nonsense seat was accepted");
            t.Host.Net.Config.Settings.StartingCredits = 5000; t.Host.Net.HostChanged(true); t.Run(1);
            Expect(g.Config.Settings.StartingCredits == 5000 && t.Host.Net.NotReady() != null, label + ": new rules did not reach the guests");
            t.Host.Net.HostSeat(1, NetGame.SeatKind.Open); t.Run(1);
            Expect(g.Phase == NetPhase.Closed && t.Host.Net.Seats[1].Open, label + ": the host could not free a seat");
            Expect(!t.Host.Net.HostSeatCount(1) && t.Host.Net.HostSeatCount(2) && t.Host.Net.People == 2, label + ": seats and map do not fit");
            t.Host.Net.HostChanged(true); t.Run(1);
            Expect(t.Pcs[2].Net.MySeat == 1, label + ": the guest lost track of its seat");
            t.Pcs[2].Net.Leave(); t.Run(1);
            Expect(t.Host.Net.People == 1 && t.Host.Net.Seats[1].Open, label + ": the seat did not open again");
            Expect(NetGame.CleanName("<b>Bob\n</b>") == "bBob/b" && NetGame.CleanName("  ") == "Player", label + ": names are not cleaned");
            Line($"  {label}: versions, full games, seats, rules and names behave");
        }

        static void NetCheats(string label)
        {
            var t = new NetTest("crossroads", 4, 4, true);
            t.Start(label); t.Run(5);
            t.Pcs[1].W.Orders.Outgoing(new PlayerCommand { Kind = CommandKind.Sell, Player = 0, Target = 1 }); t.Run(2);
            Expect(t.Pcs[1].Net.Phase == NetPhase.Closed && !t.Host.W.Players[0].Defeated, label + ": orders for another army were accepted");
            t.Pcs[2].W.Orders.Outgoing(new PlayerCommand { Kind = CommandKind.Move, Player = 2, Pos = new Vec2(float.NaN, 0) }); t.Run(2);
            Expect(t.Pcs[2].Net.Phase == NetPhase.Closed, label + ": an impossible position was accepted");
            var r = new Random(3);
            for (int i = 0; i < 50; i++) { var d = new byte[r.Next(0, 60)]; r.NextBytes(d); t.Pcs[3].Link.Send(0, d); }
            t.Run(10);
            Expect(t.Host.Net.Phase == NetPhase.Playing && t.Host.W.Tick > 200, label + ": the host did not survive");
            Line($"  {label}: rejected, and the host plays on");
        }

        static void NetDesync(string label)
        {
            var t = new NetTest("crossroads", 4, 3, true);
            t.Start(label); t.Run(10);
            t.Pcs[1].W.Players[0].Credits += 1; t.Run(5);
            Expect(t.Pcs[1].Net.Phase == NetPhase.Closed && t.Pcs[1].Net.CloseReason.Contains("out of step"), label + ": a PC with a different battle was not found");
            t.Run(5);
            Expect(t.Host.W.Players[1].IsAI && t.Pcs[2].Net.Phase == NetPhase.Playing, label + ": the others could not go on");
            Line($"  {label}: found and dropped, the others play on ({t.Check(label, t.Pcs[0], t.Pcs[2])} steps identical)");
        }

        static void NetRematch(string label)
        {
            var t = new NetTest("crossroads", 4, 3, true);
            t.Start(label); t.Run(10); t.Pcs[2].Net.Leave(); t.Run(2);
            t.Host.Net.HostLobby(); t.Run(2);
            Expect(t.Pcs[1].Net.Phase == NetPhase.Lobby && t.Host.Net.Seats[2].Open && t.Host.Net.NotReady() != null, label + ": the lobby is not back as it should be");
            t.Pcs.RemoveAt(2);
            var s = t.Pcs[1].Net.Config.Slots[1]; t.Pcs[1].Net.RequestSeat(s.Faction, s.Team, s.Color, -1, true); t.Run(1);
            t.Start(label); t.Run(30);
            Line($"  {label}: second match, {t.Check(label)} steps identical");
        }

        /// <summary>The direct connection, over real sockets on this machine and in real time.</summary>
        static void NetSockets(string label)
        {
            var hl = TcpNetLink.Host(0);
            Expect(hl.Error == null, label + ": " + hl.Error);
            string port = hl.JoinCode.Substring(hl.JoinCode.LastIndexOf(':'));
            var c = new SkirmishConfig { MapId = "twin_rivers" };
            c.Settings.StartUnits = StartingUnits.Heavy; c.Settings.GameSpeed = 2f;
            c.Slots.Add(new SlotConfig { Team = 0 }); c.Slots.Add(new SlotConfig { Team = 1, Color = 1, Faction = FactionId.Dominion });
            var a = new Pc { Net = new NetGame(hl, "x", "A"), Hand = new Random(1) }; a.Net.HostSetup(c);
            var b = new Pc { Net = new NetGame(TcpNetLink.Join("127.0.0.1" + port), "x", "B"), Hand = new Random(2) };
            var clock = System.Diagnostics.Stopwatch.StartNew(); double last = 0; bool ready = false, started = false;
            void Run(double until)
            {
                while (clock.Elapsed.TotalSeconds < until)
                {
                    System.Threading.Thread.Sleep(10);
                    double now = clock.Elapsed.TotalSeconds; float dt = (float)(now - last); last = now;
                    a.Frame(now, dt); b.Frame(now, dt);
                    if (!ready && b.Net.Phase == NetPhase.Lobby) { ready = true; b.Net.RequestSeat(FactionId.Dominion, 1, 1, -1, true); }
                    if (!started && ready && a.Net.NotReady() == null) { started = true; a.Net.HostStart(5); }
                }
            }
            Run(20);
            int common = a.Seen.Count(k => b.Seen.TryGetValue(k.Key, out var h) && h == k.Value), wrong = a.Seen.Count(k => b.Seen.TryGetValue(k.Key, out var h) && h != k.Value);
            Expect(common > 150 && wrong == 0, $"{label}: {common} equal steps, {wrong} different, {a.Net.CloseReason} {b.Net.CloseReason}");
            b.Net.Leave(); Run(23);
            Expect(a.W.GameOver, label + ": the host did not notice that the guest quit");
            a.Net.Leave();
            var nobody = new NetGame(TcpNetLink.Join("127.0.0.1" + port), "x", "C");
            for (int i = 0; i < 100 && nobody.Phase != NetPhase.Closed; i++) { System.Threading.Thread.Sleep(20); nobody.Update(0.02f); }
            Expect(nobody.Phase == NetPhase.Closed, label + ": joining nobody never ends");
            Line($"  {label}: {common} steps identical over TCP; with no host: \"{nobody.CloseReason}\"");
        }
    }
}
