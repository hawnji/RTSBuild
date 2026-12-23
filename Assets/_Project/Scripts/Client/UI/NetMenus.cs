using System;
using RTS.Sim;
using UnityEngine;

namespace RTS.Client
{
    /// <summary>Multiplayer screens: opening or joining a game, the lobby, and what an online battle adds to the usual menus.</summary>
    public partial class Menus
    {
        bool _netLan;
        string _joinCode = "";
        static readonly string[] LevelNames = { "Easy", "Normal", "Hard", "Brutal" };

        public void Multiplayer()
        {
            if (_root.Net == null) NetStart();
            else if (_root.Net.Phase == NetPhase.Connecting) NetConnecting();
            else NetLobby(_root.Net);
            DrawStatus(); DrawSideHint();
        }

        // ================================================================== host or join
        void NetStart()
        {
            Backdrop(0.72f);
            var r = Center(900, 620);
            GUI.Box(r, GUIContent.none, UIKit.Panel);
            GUI.Label(new Rect(r.x + 24, r.y + 16, 600, 40), "MULTIPLAYER", UIKit.Header);
            GUI.Label(new Rect(r.x + 24, r.y + 60, r.width - 48, 26), "<color=#a0a0a0>1v1, 2v2 or free for all, with people and computers in any mix.</color>", UIKit.LabelSmall);

            GUI.Label(new Rect(r.x + 24, r.y + 104, 160, 30), "Your name", UIKit.Label);
            var set = ClientSettings.Current;
            set.PlayerName = GUI.TextField(new Rect(r.x + 190, r.y + 100, 320, 36), set.PlayerName ?? "", 24, UIKit.TextField);

            GUI.Label(new Rect(r.x + 24, r.y + 160, 160, 30), "Connection", UIKit.Label);
            if (UIKit.Btn(new Rect(r.x + 190, r.y + 156, 156, 36), "Internet", _netLan ? UIKit.Tab : UIKit.TabOn)) _netLan = false;
            if (UIKit.Btn(new Rect(r.x + 354, r.y + 156, 156, 36), "Same network", _netLan ? UIKit.TabOn : UIKit.Tab)) _netLan = true;
            GUI.Label(new Rect(r.x + 526, r.y + 156, 350, 40), "<size=13><color=#a0a0a0>" + (_netLan ? "Both PCs are at home on one network. Needs no online service." : "Friends anywhere join with a short code.") + "</color></size>", UIKit.LabelSmall);

            float w = (r.width - 64) / 2f;
            var host = new Rect(r.x + 24, r.y + 220, w, 230); var join = new Rect(host.xMax + 16, host.y, w, 230);
            GUI.Box(host, GUIContent.none, UIKit.PanelDark); GUI.Box(join, GUIContent.none, UIKit.PanelDark);
            GUI.Label(new Rect(host.x + 16, host.y + 12, w - 32, 110), "<b>Host a game</b>\n\n<size=14>You choose the map and the rules, and get " + (_netLan ? "an address" : "a code") + " to give to your friends.</size>", UIKit.Label);
            if (UIKit.Btn(new Rect(host.x + 16, host.yMax - 64, w - 32, 48), "Host Game", UIKit.ButtonBig)) HostNet(_netLan ? TcpNetLink.Host() : OnlineLink.Host());
            GUI.Label(new Rect(join.x + 16, join.y + 12, w - 32, 80), "<b>Join a game</b>\n\n<size=14>" + (_netLan ? "Type the address on the host's screen." : "Type the code from the host.") + "</size>", UIKit.Label);
            _joinCode = GUI.TextField(new Rect(join.x + 16, join.y + 108, w - 32, 40), _joinCode, 24, UIKit.TextField);
            string code = _joinCode.Trim();
            if (UIKit.Btn(new Rect(join.x + 16, join.yMax - 64, w - 32, 48), "Join Game", UIKit.ButtonBig, code.Length > 0))
                _root.OpenNet(_netLan ? TcpNetLink.Join(code) : OnlineLink.Join(code.ToUpperInvariant()), null);

            if (!string.IsNullOrEmpty(_root.NetMessage)) GUI.Label(new Rect(r.x + 24, r.y + 466, r.width - 48, 60), "<color=#ff9070>" + _root.NetMessage + "</color>", UIKit.CenterLabel);
            if (UIKit.Btn(new Rect(r.x + 24, r.yMax - 70, 200, 48), "Back", UIKit.ButtonBig)) { ClientSettings.Save(); _root.NetMessage = null; _root.Go(UiScreen.MainMenu); }
        }

        /// <summary>Opens a lobby with the skirmish screen's last map and rules.</summary>
        public void HostNet(INetLink link)
        {
            ClientSettings.Save();
            var c = new SkirmishConfig { MapId = Skirmish.MapId, Settings = SimSerializer.Clone(Skirmish.Settings) };
            var spec = MapLibrary.Find(c.MapId) ?? MapLibrary.Skirmish[0];
            for (int i = 0; i < Mathf.Max(2, spec.MaxPlayers); i++)
                c.Slots.Add(new SlotConfig { Faction = Catalog.Playable[i % Catalog.Playable.Length], Team = i, Color = i, Name = "" });
            _root.OpenNet(link, c);
        }

        void NetConnecting()
        {
            Backdrop(0.72f);
            var r = Center(560, 240);
            GUI.Box(r, GUIContent.none, UIKit.Panel);
            GUI.Label(new Rect(r.x + 20, r.y + 40, r.width - 40, 60), "<size=20>Connecting" + new string('.', 1 + (int)(Time.unscaledTime * 2) % 3) + "</size>", UIKit.CenterLabel);
            if (UIKit.Btn(new Rect(r.x + 180, r.yMax - 74, 200, 48), "Cancel", UIKit.ButtonBig)) _root.CloseNet();
        }

        // ================================================================== lobby
        void NetLobby(NetGame net)
        {
            Backdrop(0.72f);
            var r = Center(1500, 900);
            GUI.Box(r, GUIContent.none, UIKit.Panel);
            var c = net.Config; bool host = net.IsHost;
            GUI.Label(new Rect(r.x + 24, r.y + 16, 400, 40), "MULTIPLAYER LOBBY", UIKit.Header);
            if (host)
            {
                string code = net.JoinCode;
                GUI.Label(new Rect(r.x + 770, r.y + 16, 480, 44), code == null ? "<size=18>Getting a code from the online service...</size>" : "<size=18>Friends join with  </size><size=28><color=#ffd040><b>" + code + "</b></color></size>", UIKit.Label);
                if (code != null && UIKit.Btn(new Rect(r.xMax - 174, r.y + 20, 150, 38), "Copy", UIKit.Button)) { GUIUtility.systemCopyBuffer = code; ShowStatus("Copied. Send it to your friends."); }
            }
            else GUI.Label(new Rect(r.x + 770, r.y + 22, 600, 30), "<size=16>The host chooses the map and the rules.</size>", UIKit.Label);

            var spec = MapLibrary.Find(c.MapId) ?? MapLibrary.Skirmish[0];
            MapPicker(r, spec, host, s => PickNetMap(net, s));
            GeneratorPanel(r, spec, host, s => PickNetMap(net, s));
            NetSeats(r, net, spec);
            if (RulesPanel(r, c.Settings, host, false))
            {
                if (!c.Settings.DirectControl) foreach (var s in c.Slots) s.Soldier = false;
                net.HostChanged(true);
            }

            if (UIKit.Btn(new Rect(r.x + 24, r.yMax - 70, 200, 48), "Leave", UIKit.ButtonBig)) { _root.CloseNet(); return; }
            if (host)
            {
                if (c.Slots.Count >= 4)
                {
                    if (UIKit.Btn(new Rect(r.x + 240, r.yMax - 70, 110, 48), "2v2", UIKit.ButtonBig)) NetTeams(net, 2);
                    if (UIKit.Btn(new Rect(r.x + 356, r.yMax - 70, 190, 48), "Free for all", UIKit.ButtonBig)) NetTeams(net, 1);
                }
                string wait = net.NotReady();
                if (wait != null) GUI.Label(new Rect(r.xMax - 800, r.yMax - 60, 500, 30), "<color=#ffb060>" + wait + "</color>", UIKit.RightLabel);
                if (UIKit.Btn(new Rect(r.xMax - 284, r.yMax - 70, 260, 48), "Start Battle", UIKit.ButtonBig, wait == null)) net.HostStart(UnityEngine.Random.Range(1, 99999));
            }
            else
            {
                bool ready = net.Seats[net.MySeat].Ready;
                GUI.Label(new Rect(r.xMax - 800, r.yMax - 60, 500, 30), ready ? "Waiting for the host to start." : "<color=#ffb060>Press Ready when you like the setup.</color>", UIKit.RightLabel);
                if (UIKit.Btn(new Rect(r.xMax - 284, r.yMax - 70, 260, 48), ready ? "Not Ready" : "Ready", UIKit.ButtonBig)) SendSeat(net, c.Slots[net.MySeat], !ready);
            }
        }

        void PickNetMap(NetGame net, MapSpec s)
        {
            if (!net.HostSeatCount(Mathf.Max(2, s.MaxPlayers))) { ShowStatus("More people are here than that map has room for."); return; }
            net.Config.MapId = s.Id;
            foreach (var x in net.Config.Slots) { if (x.StartIndex >= s.Starts.Count) x.StartIndex = -1; x.Team = Mathf.Min(x.Team, net.Config.Slots.Count - 1); }
            net.HostChanged(true);
        }

        static void NetTeams(NetGame net, int perTeam)
        {
            for (int i = 0; i < net.Config.Slots.Count; i++) net.Config.Slots[i].Team = i / perTeam;
            net.HostChanged(true);
        }

        static void SendSeat(NetGame net, SlotConfig s, bool ready) => net.RequestSeat(s.Faction, s.Team, s.Color, s.StartIndex, ready, s.Commander, s.Soldier);

        void NetSeats(Rect r, NetGame net, MapSpec spec)
        {
            var c = net.Config; bool host = net.IsHost;
            var pl = new Rect(r.x + 770, r.y + 70, r.width - 794, 360);
            GUI.Box(pl, GUIContent.none, UIKit.PanelDark);
            GUI.Label(new Rect(pl.x + 10, pl.y + 4, 690, 24), "<b>Players</b>  <size=12><color=#a0a0a0>" + (host ? "Click a seat to open it, close it or give it to the computer." : "You can change your own row.") + "</color></size>", UIKit.Label);
            float y = pl.y + 34;
            for (int i = 0; i < c.Slots.Count; i++, y += 80)
            {
                var s = c.Slots[i]; var seat = net.Seats[i];
                bool mine = i == net.MySeat, person = seat.Peer >= 0;
                float x = pl.x + 10;
                string who = person ? (s.Name + (mine ? " (you)" : "")) : seat.Open ? "Open" : s.Enabled ? "Computer" : "Closed";
                if (UIKit.Btn(new Rect(x, y, 200, 34), who, UIKit.ButtonSmall, host && !person))
                    net.HostSeat(i, seat.Open ? NetGame.SeatKind.Computer : s.Enabled ? NetGame.SeatKind.Closed : NetGame.SeatKind.Open);
                if (person && !mine && host && UIKit.Btn(new Rect(x, y + 38, 96, 30), "Remove", UIKit.ButtonSmall)) { net.HostSeat(i, NetGame.SeatKind.Open); continue; }
                if (person) GUI.Label(new Rect(x + 104, y + 42, 200, 26), i == 0 ? "<size=13><color=#a0a0a0>Host</color></size>" : seat.Ready ? "<size=13><color=#70ff70>Ready</color></size>" : "<size=13><color=#ffb060>Not ready</color></size>", UIKit.LabelSmall);
                x += 206;
                if (!s.Enabled) continue;
                bool edit = mine || (host && !person);
                bool changed = false;
                if (UIKit.Btn(new Rect(x, y, 170, 34), Catalog.Faction(s.Faction).Name, UIKit.ButtonSmall, edit)) { s.Faction = Catalog.NextPlayable(s.Faction, InputState.Shift ? -1 : 1); s.Commander = -1; changed = true; }
                SideTooltip(new Rect(x, y, 170, 34), s.Faction);
                x += 176;
                if (UIKit.Btn(new Rect(x, y, 80, 34), "Team " + (s.Team + 1), UIKit.ButtonSmall, edit || host)) { s.Team = (s.Team + 1) % c.Slots.Count; changed = true; }
                x += 86;
                UIKit.Fill(new Rect(x, y + 4, 26, 26), Palette.Team[s.Color % 7]);
                if (UIKit.Btn(new Rect(x + 30, y, 76, 34), Palette.TeamNames[s.Color % 7], UIKit.ButtonSmall, edit)) { s.Color = net.NextColor(i); changed = true; }
                x += 112;
                if (UIKit.Btn(new Rect(x, y, 96, 34), s.StartIndex < 0 ? "Start: Any" : "Start " + (s.StartIndex + 1), UIKit.ButtonSmall, edit)) { s.StartIndex = s.StartIndex + 1 >= spec.Starts.Count ? -1 : s.StartIndex + 1; changed = true; }
                if (person)
                {
                    changed |= CommanderButton(new Rect(pl.x + 216, y + 38, 200, 30), s, mine && c.Settings.Commanders);
                    changed |= RoleButton(new Rect(pl.x + 422, y + 38, 200, 30), s, mine && c.Settings.DirectControl);
                }
                else
                {
                    if (UIKit.Btn(new Rect(pl.x + 216, y + 38, 200, 30), "Intelligence: " + LevelNames[(int)s.Difficulty], UIKit.ButtonSmall, host)) { int b = (int)s.BuildDifficulty; s.Difficulty = (AIDifficulty)(((int)s.Difficulty + 1) % 4); s.BuildLevel = b; changed = true; }
                    if (UIKit.Btn(new Rect(pl.x + 422, y + 38, 200, 30), "Building: " + LevelNames[(int)s.BuildDifficulty], UIKit.ButtonSmall, host)) { s.BuildLevel = ((int)s.BuildDifficulty + 1) % 4; changed = true; }
                }
                if (!changed) continue;
                if (host) net.HostChanged(false); else SendSeat(net, s, seat.Ready);
            }
        }

        // ================================================================== during and after an online battle
        /// <summary>Drawn over the battle: who is being waited for, the pause, and a lost connection.</summary>
        public void NetOverlay(GameSession s)
        {
            var net = s.Net;
            if (net.Phase == NetPhase.Closed)
            {
                if (s.W.GameOver) return;
                Backdrop(0.5f);
                var r = Center(640, 300);
                GUI.Box(r, GUIContent.none, UIKit.Panel); UIKit.Block(r);
                GUI.Label(new Rect(r.x + 30, r.y + 24, r.width - 60, 110), "<size=20><b>The online battle has ended</b></size>\n\n" + net.CloseReason, UIKit.CenterLabel);
                if (UIKit.Btn(new Rect(r.x + 30, r.yMax - 130, r.width - 60, 48), "Play On Against the Computer", UIKit.ButtonBig)) _root.ContinueOffline();
                if (UIKit.Btn(new Rect(r.x + 30, r.yMax - 72, r.width - 60, 48), "Main Menu", UIKit.ButtonBig)) _root.QuitToMenu();
                return;
            }
            string text = net.Phase == NetPhase.Loading ? "Waiting for the other players to load..."
                : net.Paused ? net.PausedBy + " paused the battle."
                : net.WaitingFor.Length > 0 ? "Waiting for " + net.WaitingFor + "..."
                : net.Stalled > 1.5f ? "Waiting for the host..." : null;
            if (text == null) return;
            bool drop = net.IsHost && !net.Paused && net.WaitingFor.Length > 0 && net.Waited > 3f;     // short hiccups pass by themselves
            var b = new Rect(UIKit.VW * 0.5f - 260, 90, 520, net.Paused || drop ? 104 : 52);
            GUI.Box(b, GUIContent.none, UIKit.Panel); UIKit.Block(b);
            GUI.Label(new Rect(b.x, b.y + 8, b.width, 36), "<size=17>" + text + "</size>", UIKit.CenterLabel);
            if (net.Paused && UIKit.Btn(new Rect(b.x + 160, b.y + 52, 200, 40), "Continue", UIKit.Button)) net.SetPaused(false);
            if (drop && UIKit.Btn(new Rect(b.x + 110, b.y + 52, 300, 40), "Continue Without Them", UIKit.Button)) net.HostStopWaiting();
        }

        void NetPause(GameSession s)
        {
            var net = s.Net;
            if (net.Phase == NetPhase.Closed) { _root.Resume(); return; }
            Backdrop(0.45f);
            var r = Center(460, 430);
            GUI.Box(r, GUIContent.none, UIKit.Panel);
            GUI.Label(new Rect(r.x, r.y + 16, r.width, 40), "ONLINE BATTLE", new GUIStyle(UIKit.Header) { alignment = TextAnchor.MiddleCenter });
            float y = r.y + 76, w = r.width - 60, x = r.x + 30;
            if (UIKit.Btn(new Rect(x, y, w, 48), "Back to Battle", UIKit.ButtonBig)) _root.Resume(); y += 58;
            if (UIKit.Btn(new Rect(x, y, w, 48), net.Paused ? "Continue for Everyone" : "Pause for Everyone", UIKit.ButtonBig)) { net.SetPaused(!net.Paused); _root.Resume(); } y += 58;
            if (UIKit.Btn(new Rect(x, y, w, 48), "Options", UIKit.ButtonBig)) { ReturnFromOptions = UiScreen.Paused; _root.Go(UiScreen.Options); } y += 58;
            if (UIKit.Btn(new Rect(x, y, w, 48), "Leave Battle", UIKit.ButtonBig)) _root.QuitToMenu(); y += 58;
            GUI.Label(new Rect(x, y, w, 60), "<size=13><color=#c0a080>" + (s.W.GameOver ? "" : net.IsHost ? "You are the host. If you leave, the online battle ends for everyone." : "If you leave, the computer takes over beside a teammate. Without one, you surrender.") + "</color></size>", UIKit.CenterLabel);
            DrawStatus();
        }

        void NetResults(GameSession s, Rect button)
        {
            var net = s.Net;
            if (net.Phase == NetPhase.Closed) return;
            if (net.IsHost) { if (UIKit.Btn(button, "Back to Lobby", UIKit.ButtonBig)) net.HostLobby(); }
            else GUI.Label(button, "<size=14>The host can take everyone back to the lobby.</size>", UIKit.CenterLabel);
        }
    }
}
