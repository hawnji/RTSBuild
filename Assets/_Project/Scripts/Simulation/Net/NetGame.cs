using System;
using System.Collections.Generic;
using System.IO;

namespace RTS.Sim
{
    public enum NetPhase { Connecting, Lobby, Loading, Playing, Closed }

    /// <summary>Who may use a slot of the lobby. Slots of SkirmishConfig say the rest (faction, team, color, computer level).</summary>
    [Serializable]
    public class NetSeat
    {
        public bool Open;           // waiting for somebody to join
        public int Peer = -1;       // 0 the host, 1 and up everyone who joined, -1 nobody
        public bool Ready;
    }

    /// <summary>
    /// An online game from lobby to result. Every PC runs the whole battle itself and only orders travel. The host collects
    /// orders, puts them into numbered turns (one per simulation step) and sends each turn to everyone, itself included, so
    /// all PCs do the same things in the same step. Checksums sent back to the host show if a PC ever comes to differ.
    /// Contains no engine code, so the headless tests run whole matches through it.
    /// </summary>
    public class NetGame
    {
        const int Protocol = 1;
        const int HashEvery = 30;                       // steps between checksums
        const int HostDelay = 2;                        // steps the host holds its own turns back, so it has no head start
        const int MaxBehind = 75;                       // steps a PC may fall behind before the others wait for it
        const float DropAfter = 45f, LoadLimit = 150f;  // seconds without progress before a PC is dropped
        const int MaxOrdersPerTurn = 200;

        enum Msg : byte { Hello, Refuse, Lobby, Seat, Start, Loaded, Go, Turn, Orders, Ack, Hash, Pause, Waiting, Bye, Dropped }

        class Peer
        {
            public int Id;
            public string Name = "Player";
            public bool Welcome, Loaded, InMatch, Quit;
            public int Player = -1;
            public int Acked;
            public float Silent;
            public int Orders;
        }

        class Turn { public int Tick; public List<PlayerCommand> Commands; }

        readonly INetLink _link;
        readonly string _build, _name;
        readonly List<Peer> _peers = new List<Peer>();                  // host only
        readonly List<PlayerCommand> _pending = new List<PlayerCommand>();   // host only: orders for the next turn
        readonly Queue<Turn> _turns = new Queue<Turn>();
        readonly Dictionary<int, ulong> _hashes = new Dictionary<int, ulong>();
        World _world;
        int _issued;                // host: last turn sent
        float _issueAcc, _playAcc, _loadTime, _stall, _calm, _buffer = 2;
        bool _worldReady;

        public NetPhase Phase { get; private set; } = NetPhase.Connecting;
        public bool IsHost => _link.IsHost;
        public string JoinCode => _link.JoinCode;
        /// <summary>Why the game is Closed, in words for the player.</summary>
        public string CloseReason { get; private set; }
        public SkirmishConfig Config = new SkirmishConfig();
        public List<NetSeat> Seats = new List<NetSeat>();
        public int MySeat { get; private set; } = -1;
        /// <summary>The settled configuration of the match being loaded or played.</summary>
        public SkirmishConfig Match { get; private set; }
        public int LocalPlayer { get; private set; } = -1;
        public bool Paused { get; private set; }
        public string PausedBy { get; private set; } = "";
        /// <summary>Names of the people everyone is waiting for, or empty.</summary>
        public string WaitingFor { get; private set; } = "";
        /// <summary>How far the view is between the last two steps, 0 to 1.</summary>
        public float Alpha => SMath.Clamp01(_playAcc / World.Dt);
        public event Action<string> Notice;

        /// <summary>build must be equal on every PC: two versions of the game do not compute the same battle.</summary>
        public NetGame(INetLink link, string build, string name)
        {
            _link = link; _build = build ?? ""; _name = CleanName(name);
            if (!link.IsHost) return;
            Phase = NetPhase.Lobby;
            MySeat = 0;
        }

        public static string CleanName(string s)
        {
            var sb = new System.Text.StringBuilder();
            foreach (char c in s ?? "") if (!char.IsControl(c) && c != '<' && c != '>' && sb.Length < 24) sb.Append(c);
            var t = sb.ToString().Trim();
            return t.Length == 0 ? "Player" : t;
        }

        // ------------------------------------------------------------------ messages
        static byte[] Pack(Msg m, Action<BinaryWriter> body = null)
        {
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms)) { w.Write((byte)m); body?.Invoke(w); w.Flush(); return ms.ToArray(); }
        }

        void ToHost(byte[] d) => _link.Send(0, d);
        void ToAll(byte[] d, bool matchOnly = false) { foreach (var p in _peers) if (p.Welcome && (!matchOnly || p.InMatch)) _link.Send(p.Id, d); }

        // ------------------------------------------------------------------ frame
        /// <summary>Keeps the connection going. Call every frame, on every screen.</summary>
        public void Update(float dt)
        {
            if (Phase == NetPhase.Closed) return;
            _link.Update();
            while (Phase != NetPhase.Closed && _link.TryRead(out var e))
            {
                try { if (IsHost) HostEvent(e); else ClientEvent(e); }
                catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is ArgumentException || ex is InvalidCastException || ex is NullReferenceException)
                {
                    if (IsHost) Drop(_peers.Find(p => p.Id == e.Peer), "sent something this game does not understand");
                    else Shut("The host sent something this game does not understand.");
                }
            }
            if (Phase == NetPhase.Closed) return;
            if (_link.Error != null) { Shut(_link.Error); return; }
            if (IsHost && Phase == NetPhase.Loading) HostLoading(dt);
            if (IsHost && Phase == NetPhase.Playing) HostTurns(dt);
        }

        void Shut(string reason)
        {
            if (Phase == NetPhase.Closed) return;
            Phase = NetPhase.Closed; CloseReason = reason;
            if (_world != null) _world.Orders.Outgoing = null;
            _link.Close();
        }

        /// <summary>Leaves the game. When the host does this it ends for everybody.</summary>
        public void Leave()
        {
            if (Phase == NetPhase.Closed) return;
            var bye = Pack(Msg.Bye);
            if (IsHost) ToAll(bye); else if (Phase != NetPhase.Connecting) ToHost(bye);
            _link.Update();
            Shut("You left the game.");
        }

        // ------------------------------------------------------------------ lobby, host side
        /// <summary>Sets up as many seats as the map has: the host, then open seats.</summary>
        public void HostSetup(SkirmishConfig c)
        {
            Config = c;
            c.Spectator = false;
            Seats.Clear();
            for (int i = 0; i < c.Slots.Count; i++)
            {
                var s = c.Slots[i];
                s.Human = i == 0; s.Enabled = i == 0;
                Seats.Add(new NetSeat { Peer = i == 0 ? 0 : -1, Open = i > 0, Ready = i == 0 });
            }
            if (c.Slots.Count > 0) c.Slots[0].Name = _name;
        }

        public int People { get { int n = 0; foreach (var s in Seats) if (s.Peer >= 0) n++; return n; } }

        /// <summary>Tells everyone about a change to Config or Seats. New rules ask people to confirm that they are ready again.</summary>
        public void HostChanged(bool rules)
        {
            if (!IsHost || Phase != NetPhase.Lobby) return;
            if (rules) foreach (var s in Seats) if (s.Peer > 0) s.Ready = false;
            foreach (var p in _peers) if (p.Welcome) SendLobby(p);
        }

        void SendLobby(Peer p) => _link.Send(p.Id, Pack(Msg.Lobby, w =>
        {
            SimSerializer.Write(w, Config, typeof(SkirmishConfig));
            w.Write((byte)Seats.Count);
            foreach (var s in Seats) { w.Write(s.Open); w.Write((sbyte)s.Peer); w.Write(s.Ready); }
            w.Write((sbyte)Seats.FindIndex(s => s.Peer == p.Id));
        }));

        public enum SeatKind { Open, Computer, Closed }

        /// <summary>Host: opens or closes a seat, or gives it to the computer. A person sitting there is sent away.</summary>
        public void HostSeat(int i, SeatKind k)
        {
            if (!IsHost || Phase != NetPhase.Lobby || i <= 0 || i >= Seats.Count) return;
            if (Seats[i].Peer > 0) Refuse(_peers.Find(p => p.Id == Seats[i].Peer), "The host gave your seat to someone else.");
            Seats[i].Peer = -1; Seats[i].Ready = false; Seats[i].Open = k == SeatKind.Open;
            Config.Slots[i].Human = false; Config.Slots[i].Enabled = k == SeatKind.Computer;
            HostChanged(false);
        }

        /// <summary>Host: adds or removes seats when the map changes. False if more people are here than the map has room for.</summary>
        public bool HostSeatCount(int n)
        {
            if (People > n) return false;
            while (Seats.Count > n)
            {
                int i = Seats.FindLastIndex(s => s.Peer < 0);
                Seats.RemoveAt(i); Config.Slots.RemoveAt(i);
            }
            while (Seats.Count < n)
            {
                Seats.Add(new NetSeat { Open = true });
                Config.Slots.Add(new SlotConfig { Enabled = false, Faction = Seats.Count % 2 == 0 ? FactionId.Dominion : FactionId.Alliance, Team = Seats.Count - 1, Color = FreeColor(-1, Seats.Count - 1), Name = "" });
            }
            return true;
        }

        int FreeColor(int seat, int wanted)
        {
            for (int k = 0; k < 7; k++)
            {
                int c = (((wanted + k) % 7) + 7) % 7;
                bool taken = false;
                for (int i = 0; i < Config.Slots.Count; i++) if (i != seat && (Config.Slots[i].Enabled || (i < Seats.Count && Seats[i].Open)) && Config.Slots[i].Color == c) taken = true;
                if (!taken) return c;
            }
            return 0;
        }

        /// <summary>Changes the color of a seat to the next one nobody uses.</summary>
        public int NextColor(int seat) => FreeColor(seat, Config.Slots[seat].Color + 1);

        /// <summary>What still has to happen before the host can start, or null.</summary>
        public string NotReady()
        {
            var teams = new HashSet<int>(); int n = 0;
            for (int i = 0; i < Seats.Count; i++)
            {
                if (!Config.Slots[i].Enabled) continue;
                n++; teams.Add(Config.Slots[i].Team);
                if (Seats[i].Peer > 0 && !Seats[i].Ready) return "Waiting for " + Config.Slots[i].Name + " to be ready.";
            }
            if (n < 2) return "Waiting for another player.";
            bool stand = Config.Settings.Mode == GameMode.LastStand;
            foreach (var s in Config.Slots)
                if (s.Enabled && s.Soldier && !Config.Slots.Exists(o => o.Enabled && !o.Soldier && (stand || o.Team == s.Team))) return "A soldier needs a teammate with a base.";
            if (stand) return null;     // everyone fights the attackers
            return teams.Count < 2 ? "Put the players on at least two different teams." : null;
        }

        public void HostStart(int seed)
        {
            if (!IsHost || Phase != NetPhase.Lobby || NotReady() != null) return;
            var match = SimSerializer.Clone(Config);
            match.Settings.Seed = seed;
            match.NameComputers();
            var players = new int[Seats.Count]; int id = 0;
            for (int i = 0; i < Seats.Count; i++) players[i] = Config.Slots[i].Enabled ? id++ : -1;
            match.TeamGame = id > 2;
            match.Slots.RemoveAll(s => !s.Enabled);
            foreach (var p in _peers)
            {
                int seat = p.Welcome ? Seats.FindIndex(s => s.Peer == p.Id) : -1;
                p.InMatch = seat >= 0; p.Loaded = false; p.Acked = 0; p.Silent = 0; p.Orders = 0;
                if (!p.InMatch) { p.Player = -1; continue; }
                p.Player = players[seat];
                _link.Send(p.Id, Pack(Msg.Start, w => { w.Write((byte)p.Player); SimSerializer.Write(w, match, typeof(SkirmishConfig)); }));
            }
            Begin(match, players[0]);
        }

        void Begin(SkirmishConfig match, int player)
        {
            Match = match; LocalPlayer = player;
            _pending.Clear(); _turns.Clear(); _hashes.Clear(); _early.Clear();
            _world = null; _worldReady = false;
            _issued = 0; _issueAcc = _playAcc = _loadTime = _stall = _calm = 0; _buffer = HostDelay;
            Paused = false; PausedBy = ""; WaitingFor = "";
            Phase = NetPhase.Loading;
        }

        /// <summary>Host, after a match: takes everyone back to the lobby for another one.</summary>
        public void HostLobby()
        {
            if (!IsHost || Phase != NetPhase.Playing) return;
            Unhook();
            Phase = NetPhase.Lobby;
            for (int i = 0; i < Seats.Count; i++)
                if (Seats[i].Peer > 0 && !_peers.Exists(p => p.Id == Seats[i].Peer)) Vacate(i);
            foreach (var p in _peers) p.InMatch = false;
            HostChanged(true);
        }

        void Unhook() { if (_world != null) _world.Orders.Outgoing = null; _world = null; WaitingFor = ""; Paused = false; }

        void Vacate(int i)
        {
            Seats[i].Peer = -1; Seats[i].Open = true; Seats[i].Ready = false;
            Config.Slots[i].Human = Config.Slots[i].Enabled = false; Config.Slots[i].Name = "";
        }

        void Refuse(Peer p, string reason)
        {
            if (p == null) return;
            _link.Send(p.Id, Pack(Msg.Refuse, w => w.Write(reason)));
            _link.Disconnect(p.Id);
            _peers.Remove(p);
        }

        /// <summary>Host: ends the connection to one PC. In a match the computer plays on for it.</summary>
        void Drop(Peer p, string why)
        {
            if (p == null) return;
            _link.Send(p.Id, Pack(Msg.Dropped, w => w.Write("Your PC " + why + ", so the host's game went on without it.")));
            _link.Disconnect(p.Id);
            if (p.Welcome) Notice?.Invoke(p.Name + "'s PC " + why + ".");
            Gone(p);
        }

        void Gone(Peer p)
        {
            _peers.Remove(p);
            if (Phase == NetPhase.Lobby)
            {
                int i = Seats.FindIndex(s => s.Peer == p.Id);
                if (i >= 0) { Vacate(i); HostChanged(false); }
            }
            else if (p.InMatch) _pending.Add(new PlayerCommand { Kind = CommandKind.Leave, Player = p.Player, Flag = p.Quit });
        }

        void HostEvent(NetEvent e)
        {
            var p = _peers.Find(x => x.Id == e.Peer);
            if (e.Type == NetEventType.Connected) { if (p == null) _peers.Add(new Peer { Id = e.Peer }); return; }
            if (p == null) return;
            if (e.Type == NetEventType.Disconnected) { Gone(p); return; }
            using (var r = new BinaryReader(new MemoryStream(e.Data)))
            {
                var m = (Msg)r.ReadByte();
                if (!p.Welcome) { if (m == Msg.Hello) Welcome(p, r); else Refuse(p, "Unexpected message."); return; }
                switch (m)
                {
                    case Msg.Seat: ReadSeat(p, r); break;
                    case Msg.Loaded:
                        if (Phase != NetPhase.Loading || !p.InMatch) break;
                        p.Loaded = true; Compare(p, 0, r.ReadUInt64());
                        break;
                    case Msg.Orders:
                    {
                        var c = PlayerCommand.Read(r);
                        if (Phase != NetPhase.Playing || !p.InMatch) break;
                        if (c.Player != p.Player || c.Kind == CommandKind.Leave) { Drop(p, "tried to give orders to someone else's army"); break; }
                        if (++p.Orders <= MaxOrdersPerTurn) _pending.Add(c);
                        break;
                    }
                    case Msg.Ack: { int t = r.ReadInt32(); if (t > p.Acked && t <= _issued) { p.Acked = t; p.Silent = 0; } break; }
                    case Msg.Hash: { int t = r.ReadInt32(); Compare(p, t, r.ReadUInt64()); break; }
                    case Msg.Pause: if (Phase == NetPhase.Playing && p.InMatch) HostPause(r.ReadBoolean(), p.Name); break;
                    case Msg.Bye: p.Quit = true; break;
                }
            }
        }

        void Welcome(Peer p, BinaryReader r)
        {
            int protocol = r.ReadInt32(); string build = r.ReadString();
            p.Name = CleanName(r.ReadString());
            if (protocol != Protocol || build != _build) { Refuse(p, "You and the host have different versions of the game. Both need the same one."); return; }
            if (Phase != NetPhase.Lobby) { Refuse(p, "That match has already started."); return; }
            int i = Seats.FindIndex(s => s.Open);
            if (i < 0) { Refuse(p, "That game is full."); return; }
            string name = p.Name; int n = 2;
            while (Config.Slots.Exists(s => s.Human && s.Name == p.Name)) p.Name = name + " " + n++;
            p.Welcome = true;
            Seats[i].Open = false; Seats[i].Peer = p.Id; Seats[i].Ready = false;
            var slot = Config.Slots[i];
            slot.Human = slot.Enabled = true; slot.Name = p.Name; slot.Color = FreeColor(i, slot.Color);
            Notice?.Invoke(p.Name + " joined.");
            HostChanged(false);
        }

        void ReadSeat(Peer p, BinaryReader r)
        {
            var f = (FactionId)r.ReadInt32(); int team = r.ReadInt32(), color = r.ReadInt32(), start = r.ReadInt32(); bool ready = r.ReadBoolean(); int commander = r.ReadInt32(); bool soldier = r.ReadBoolean();
            int i = Seats.FindIndex(s => s.Peer == p.Id);
            if (Phase != NetPhase.Lobby || i < 0) return;
            var c = Config.Slots[i];
            if (f == FactionId.Alliance || f == FactionId.Dominion) c.Faction = f;
            if (team >= 0 && team < Seats.Count) c.Team = team;
            if (color >= 0 && color < 7) c.Color = FreeColor(i, color);
            if (start >= -1 && start < Seats.Count) c.StartIndex = start;
            if (commander >= -1 && commander < 8) c.Commander = commander;
            c.Soldier = soldier;
            Seats[i].Ready = ready;
            HostChanged(false);
        }

        // ------------------------------------------------------------------ lobby, everyone else
        /// <summary>Asks the host to change this player's own seat.</summary>
        public void RequestSeat(FactionId faction, int team, int color, int start, bool ready, int commander = -1, bool soldier = false)
        {
            if (Phase != NetPhase.Lobby || IsHost) return;
            ToHost(Pack(Msg.Seat, w => { w.Write((int)faction); w.Write(team); w.Write(color); w.Write(start); w.Write(ready); w.Write(commander); w.Write(soldier); }));
        }

        void ClientEvent(NetEvent e)
        {
            if (e.Type == NetEventType.Connected) { ToHost(Pack(Msg.Hello, w => { w.Write(Protocol); w.Write(_build); w.Write(_name); })); return; }
            if (e.Type == NetEventType.Disconnected) { Shut("The connection to the host was lost."); return; }
            using (var r = new BinaryReader(new MemoryStream(e.Data)))
                switch ((Msg)r.ReadByte())
                {
                    case Msg.Refuse: case Msg.Dropped: Shut(r.ReadString()); break;
                    case Msg.Bye: Shut("The host left the game."); break;
                    case Msg.Lobby:
                    {
                        var c = (SkirmishConfig)SimSerializer.Read(r, typeof(SkirmishConfig));
                        var seats = new List<NetSeat>();
                        for (int n = r.ReadByte(); n > 0; n--) seats.Add(new NetSeat { Open = r.ReadBoolean(), Peer = r.ReadSByte(), Ready = r.ReadBoolean() });
                        int mine = r.ReadSByte();
                        if (seats.Count != c.Slots.Count || mine < 0 || mine >= seats.Count) throw new InvalidDataException();
                        Config = c; Seats = seats; MySeat = mine;
                        if (Phase == NetPhase.Playing || Phase == NetPhase.Loading) Unhook();
                        Phase = NetPhase.Lobby;
                        break;
                    }
                    case Msg.Start:
                    {
                        int player = r.ReadByte();
                        var c = (SkirmishConfig)SimSerializer.Read(r, typeof(SkirmishConfig));
                        if (player >= c.Slots.Count) throw new InvalidDataException();
                        Begin(c, player);
                        break;
                    }
                    case Msg.Go: if (Phase == NetPhase.Loading) Phase = NetPhase.Playing; break;
                    case Msg.Turn:
                    {
                        var t = new Turn { Tick = r.ReadInt32(), Commands = new List<PlayerCommand>() };
                        for (int n = r.ReadUInt16(); n > 0; n--) t.Commands.Add(PlayerCommand.Read(r));
                        if (Phase == NetPhase.Playing) _turns.Enqueue(t);
                        break;
                    }
                    case Msg.Pause: Paused = r.ReadBoolean(); PausedBy = r.ReadString(); break;
                    case Msg.Waiting: WaitingFor = r.ReadString(); break;
                }
        }

        // ------------------------------------------------------------------ match
        /// <summary>Call once the world of Match has been built. From here on the player's orders go to everyone.</summary>
        public void WorldReady(World w)
        {
            if (Phase != NetPhase.Loading || _worldReady) return;
            _world = w; _worldReady = true;
            w.Orders.Outgoing = SendOrder;
            ulong h = StateHash.Of(w);
            _hashes[0] = h;
            if (!IsHost) ToHost(Pack(Msg.Loaded, b => b.Write(h)));
        }

        void SendOrder(PlayerCommand c)
        {
            if (Phase != NetPhase.Playing || Paused) return;
            if (IsHost) _pending.Add(c); else ToHost(Pack(Msg.Orders, c.Write));
        }

        void HostLoading(float dt)
        {
            _loadTime += dt;
            if (!_worldReady) return;
            var late = _peers.FindAll(p => p.InMatch && !p.Loaded);
            if (late.Count > 0 && _loadTime < LoadLimit) return;
            foreach (var p in late) Drop(p, "took too long to load");
            // Checksums of the untouched battlefields: a PC that builds a different map must not play.
            Phase = NetPhase.Playing;
            ToAll(Pack(Msg.Go), true);
        }

        readonly Dictionary<int, List<KeyValuePair<Peer, ulong>>> _early = new Dictionary<int, List<KeyValuePair<Peer, ulong>>>();

        /// <summary>Checks a PC's checksum against the host's own, now or as soon as the host gets to that step.</summary>
        void Compare(Peer p, int tick, ulong hash)
        {
            if (_hashes.TryGetValue(tick, out var mine)) { if (mine != hash) Drop(p, "fell out of step with the others"); return; }
            if (_world != null && tick <= _world.Tick && tick > 0) return;      // too old to check
            if (!_early.TryGetValue(tick, out var l)) _early[tick] = l = new List<KeyValuePair<Peer, ulong>>();
            l.Add(new KeyValuePair<Peer, ulong>(p, hash));
        }

        /// <summary>Seconds everyone has been waiting for the same PC, on the host.</summary>
        public float Waited { get { float t = 0; foreach (var p in _peers) if (p.InMatch) t = Math.Max(t, p.Silent); return t; } }

        /// <summary>Host: stops waiting. The computer takes over for everyone who is not answering.</summary>
        public void HostStopWaiting()
        {
            if (!IsHost || Phase != NetPhase.Playing) return;
            foreach (var p in _peers.FindAll(x => x.InMatch && _issued - x.Acked > MaxBehind)) Drop(p, "stopped answering");
        }

        void HostTurns(float dt)
        {
            if (_early.Count > 0)
                foreach (int t in new List<int>(_early.Keys))
                    if (_hashes.ContainsKey(t)) { var l = _early[t]; _early.Remove(t); foreach (var kv in l) if (_peers.Contains(kv.Key)) Compare(kv.Key, t, kv.Value); }

            string waiting = "";
            if (!_world.GameOver)
                foreach (var p in _peers.FindAll(x => x.InMatch))
                {
                    if (_issued - p.Acked <= MaxBehind) { p.Silent = 0; continue; }
                    p.Silent += dt;
                    if (p.Silent > DropAfter) Drop(p, "stopped answering");
                    else waiting += (waiting.Length > 0 ? ", " : "") + p.Name;
                }
            if (waiting != WaitingFor) { WaitingFor = waiting; ToAll(Pack(Msg.Waiting, w => w.Write(waiting)), true); }
            // The host's own PC may be the slow one: never run far ahead of it.
            if (Paused || waiting.Length > 0 || _turns.Count > 15) { _issueAcc = 0; return; }
            _issueAcc = Math.Min(_issueAcc + dt * SMath.Clamp(Match.Settings.GameSpeed, 0.5f, 2f), World.Dt * 8);
            while (_issueAcc >= World.Dt)
            {
                _issueAcc -= World.Dt;
                var t = new Turn { Tick = ++_issued, Commands = new List<PlayerCommand>(_pending) };
                _pending.Clear();
                foreach (var p in _peers) p.Orders = 0;
                ToAll(Pack(Msg.Turn, w => { w.Write(t.Tick); w.Write((ushort)t.Commands.Count); foreach (var c in t.Commands) c.Write(w); }), true);
                _turns.Enqueue(t);
            }
        }

        /// <summary>
        /// Says how many steps the battle should take this frame. Keeps a few turns in hand to hide uneven delivery: more when
        /// the connection is shaky, fewer when it is steady, and speeds up a little to catch up after falling behind.
        /// </summary>
        public int Advance(float dt)
        {
            if (Phase != NetPhase.Playing || _world == null) return 0;
            float speed = SMath.Clamp(Match.Settings.GameSpeed, 0.5f, 2f);
            int ready = _turns.Count;
            if (ready == 0)
            {
                if (_stall == 0 && !IsHost && !Paused && _world.Tick > 0) { _buffer = Math.Min(_buffer + 1, 8); _calm = 0; }
                _stall += dt; _playAcc = Math.Min(_playAcc + dt * speed, World.Dt * 0.99f);
                return 0;
            }
            _stall = 0; _calm += dt;
            if (_calm > 20f && _buffer > 2) { _buffer--; _calm = 0; }
            float rate = ready > 20 ? 4f : SMath.Clamp(1f + (ready - _buffer) * 0.06f, 0.85f, 1.6f);
            _playAcc += dt * speed * rate;
            int steps = Math.Min(Math.Min((int)(_playAcc / World.Dt), ready), 8);
            _playAcc = Math.Min(_playAcc - steps * World.Dt, World.Dt * 0.99f);
            return steps;
        }

        /// <summary>Runs the next step of the battle with the orders that belong to it.</summary>
        public void Step()
        {
            var t = _turns.Dequeue();
            if (t.Tick != _world.Tick + 1) { Shut("The connection to the host lost some data."); return; }
            foreach (var c in t.Commands) c.Apply(_world);
            _world.Step();
            int tick = _world.Tick;
            if (tick % HashEvery == 0)
            {
                ulong h = StateHash.Of(_world);
                if (IsHost) { _hashes[tick] = h; _hashes.Remove(tick - HashEvery * 20); }
                else ToHost(Pack(Msg.Hash, w => { w.Write(tick); w.Write(h); }));
            }
            if (!IsHost && tick % 5 == 0) ToHost(Pack(Msg.Ack, w => w.Write(tick)));
        }

        /// <summary>Seconds without anything to do although the match is not paused.</summary>
        public float Stalled => Paused ? 0 : _stall;

        /// <summary>Anyone can pause, and anyone can go on.</summary>
        public void SetPaused(bool on)
        {
            if (Phase != NetPhase.Playing || Paused == on) return;
            if (IsHost) HostPause(on, _name); else ToHost(Pack(Msg.Pause, w => w.Write(on)));
        }

        void HostPause(bool on, string who)
        {
            if (Paused == on) return;
            Paused = on; PausedBy = who;
            ToAll(Pack(Msg.Pause, w => { w.Write(on); w.Write(who); }), true);
        }

        /// <summary>After the connection is gone: the computer takes the other people's sides, and the battle goes on offline.</summary>
        public void ContinueOffline()
        {
            if (Phase != NetPhase.Closed || _world == null) return;
            foreach (var p in _world.Players) if (p.Id != LocalPlayer && p.IsHuman) new PlayerCommand { Kind = CommandKind.Leave, Player = p.Id }.Apply(_world);
        }
    }
}
