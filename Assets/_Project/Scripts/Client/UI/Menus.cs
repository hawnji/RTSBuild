using System;
using System.Collections.Generic;
using RTS.Sim;
using UnityEngine;
using Terrain = RTS.Sim.Terrain;
using FogMode = RTS.Sim.FogMode;

namespace RTS.Client
{
    public enum UiScreen { MainMenu, Campaign, Briefing, Skirmish, Load, Save, Options, Credits, InGame, Paused, Results, Loading, Encyclopedia, Multiplayer, WarRun, Replays }

    /// <summary>All front-end and overlay menus (IMGUI). Navigation state lives in GameRoot.</summary>
    public partial class Menus
    {
        readonly GameRoot _root;
        public Menus(GameRoot root) { _root = root; }

        // shared state
        FactionId _campaignFaction = FactionId.Alliance;
        MissionDef _briefing;
        float _briefingStart;
        Texture2D _briefingMap;
        AIDifficulty _difficulty = AIDifficulty.Normal;
        Vector2 _scroll, _scroll2;
        int _optTab;
        string _saveName = "";
        string _status;
        float _statusTime;
        int _encSide; int _encTab; string _encSel;
        public SkirmishConfig Skirmish = SkirmishConfig.Default1v1();
        Texture2D _skirmishPreview; string _previewFor;
        public UiScreen ReturnFromOptions = UiScreen.MainMenu;
        public UiScreen ReturnFromLoad = UiScreen.MainMenu;

        void Status(string s) { _status = s; _statusTime = Time.unscaledTime; }

        static Rect Center(float w, float h) => new Rect((UIKit.VW - w) * 0.5f, (UIKit.VH - h) * 0.5f, w, h);

        void Backdrop(float alpha = 0.55f) => UIKit.Fill(new Rect(0, 0, UIKit.VW, UIKit.VH), new Color(0, 0, 0, alpha));

        void DrawStatus()
        {
            if (_status == null || Time.unscaledTime - _statusTime > 4f) return;
            var r = new Rect(UIKit.VW * 0.5f - 300, UIKit.VH - 60, 600, 36);
            GUI.Box(r, GUIContent.none, UIKit.PanelDark);
            GUI.Label(r, _status, UIKit.CenterLabel);
        }

        // ================================================================== main menu
        public void MainMenu()
        {
            float vw = UIKit.VW, vh = UIKit.VH;
            GUI.DrawTexture(new Rect(0, 0, vw * 0.55f, vh), UIKit.SideFade, ScaleMode.StretchToFill);
            var titleStyle = new GUIStyle(UIKit.Title) { alignment = TextAnchor.MiddleLeft, fontSize = 67 };
            UIKit.Shadowed(new Rect(70, 90, 800, 80), "AURITE FRONT", titleStyle);
            GUI.Label(new Rect(76, 165, 600, 30), "<size=20><color=#c0c4c8>War for Veldmark</color></size>", UIKit.Label);
            float y = 260, w = 380, gap = 12, h = Mathf.Min(52f, (vh - y - 50) / 11f - gap);
            if (UIKit.Btn(new Rect(70, y, w, h), "Campaign", UIKit.ButtonBig)) _root.Go(UiScreen.Campaign); y += h + gap;
            if (UIKit.Btn(new Rect(70, y, w, h), "War Run", UIKit.ButtonBig)) _root.Go(UiScreen.WarRun); y += h + gap;
            if (UIKit.Btn(new Rect(70, y, w, h), "Skirmish", UIKit.ButtonBig)) OpenSkirmish(false); y += h + gap;
            if (UIKit.Btn(new Rect(70, y, w, h), "Multiplayer", UIKit.ButtonBig)) _root.Go(UiScreen.Multiplayer); y += h + gap;
            if (UIKit.Btn(new Rect(70, y, w, h), "Watch AI Battle", UIKit.ButtonBig)) OpenSkirmish(true); y += h + gap;
            if (UIKit.Btn(new Rect(70, y, w, h), "Load Game", UIKit.ButtonBig)) { ReturnFromLoad = UiScreen.MainMenu; _root.Go(UiScreen.Load); } y += h + gap;
            if (UIKit.Btn(new Rect(70, y, w, h), "Replays", UIKit.ButtonBig)) { _replays = null; _root.Go(UiScreen.Replays); } y += h + gap;
            if (UIKit.Btn(new Rect(70, y, w, h), "Field Manual", UIKit.ButtonBig)) _root.Go(UiScreen.Encyclopedia); y += h + gap;
            if (UIKit.Btn(new Rect(70, y, w, h), "Options", UIKit.ButtonBig)) { ReturnFromOptions = UiScreen.MainMenu; _root.Go(UiScreen.Options); } y += h + gap;
            if (UIKit.Btn(new Rect(70, y, w, h), "Credits", UIKit.ButtonBig)) _root.Go(UiScreen.Credits); y += h + gap;
            if (UIKit.Btn(new Rect(70, y, w, h), "Quit", UIKit.ButtonBig)) _root.Quit();
            GUI.Label(new Rect(70, vh - 40, 600, 24), "<size=15><color=#808080>Version " + Application.version + "  -  Background: live AI demonstration battle</color></size>", UIKit.LabelSmall);
            DrawStatus();
        }

        // ================================================================== campaign
        public void Campaign()
        {
            Backdrop(0.7f);
            var r = Center(1300, 820);
            GUI.Box(r, GUIContent.none, UIKit.Panel);
            GUI.Label(new Rect(r.x + 24, r.y + 16, 600, 40), "CAMPAIGN", UIKit.Header);
            if (UIKit.Btn(new Rect(r.xMax - 360, r.y + 18, 160, 34), "Watch Intro", UIKit.Button)) _root.StartIntro();
            if (UIKit.Btn(new Rect(r.xMax - 190, r.y + 18, 170, 34), "Back", UIKit.Button)) _root.Go(UiScreen.MainMenu);

            // faction tabs
            var fa = new Rect(r.x + 24, r.y + 70, 300, 44); var fd = new Rect(r.x + 334, r.y + 70, 300, 44);
            if (UIKit.Btn(fa, "Continental Alliance", _campaignFaction == FactionId.Alliance ? UIKit.TabOn : UIKit.Tab)) _campaignFaction = FactionId.Alliance;
            if (UIKit.Btn(fd, "Iron Dominion", _campaignFaction == FactionId.Dominion ? UIKit.TabOn : UIKit.Tab)) _campaignFaction = FactionId.Dominion;
            var fdef = Catalog.Faction(_campaignFaction);
            GUI.Label(new Rect(r.x + 660, r.y + 66, r.width - 690, 60), "<i>\"" + fdef.Motto + "\"</i>\n<size=16>" + fdef.Description + "</size>", UIKit.LabelSmall);

            // mission list
            var list = CampaignDatabase.For(_campaignFaction);
            int unlocked = CampaignProgress.Current.Unlocked(_campaignFaction);
            var la = new Rect(r.x + 24, r.y + 140, 610, r.height - 160);
            GUI.Box(la, GUIContent.none, UIKit.PanelDark);
            float y = la.y + 8;
            foreach (var m in list)
            {
                bool open = m.Index <= unlocked;
                bool done = CampaignProgress.Current.IsComplete(m.Id);
                var row = new Rect(la.x + 8, y, la.width - 16, 50);
                string label = $"<b>{m.Index:00}. {m.Title}</b>  <size=15><color=#a0a0a0>{m.Location}</color></size>" + (done ? "  <color=#70ff70>[complete]</color>" : "");
                if (!open) label = $"<color=#606060>{m.Index:00}. Locked</color>";
                if (UIKit.Btn(row, label, _briefing == m ? UIKit.ListItemOn : UIKit.ListItem, open)) { OpenBriefing(m); }
                y += 54;
            }
            // side info
            var info = new Rect(r.x + 654, r.y + 140, r.width - 678, r.height - 160);
            GUI.Box(info, GUIContent.none, UIKit.PanelDark);
            GUI.Label(new Rect(info.x + 16, info.y + 12, info.width - 32, info.height - 24),
                "<b>THE AURITE WAR</b>\n\n<size=16>" + CampaignDatabase.Prologue + "</size>\n\n<size=16><color=#a0a0a0>Select a mission to read its briefing. Completing a mission unlocks the next one. Progress is saved automatically.</color></size>", UIKit.Label);
        }

        public void OpenBriefing(MissionDef m)
        {
            _briefing = m; _briefingStart = Time.unscaledTime;
            _difficulty = (AIDifficulty)Mathf.Clamp(ClientSettings.Current.LastDifficulty, 0, 3);
            if (_briefingMap != null) UnityEngine.Object.Destroy(_briefingMap);
            _briefingMap = MapPreview(m.Map, 256);
            _root.Go(UiScreen.Briefing);
        }

        public static Texture2D MapPreview(MapSpec spec, int size)
        {
            try
            {
                var map = MapGenerator.Generate(spec);
                var t = new Texture2D(map.Width, map.Height, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear };
                var px = new Color32[map.Width * map.Height];
                for (int i = 0; i < px.Length; i++)
                {
                    var c = Palette.Minimap(map.Cells[i], map.Theme).Mul(1f + map.Level[i] * 0.07f);
                    if (map.Ore[i] > 0) c = map.OreKind[i] == 1 ? new Color(0.35f, 0.8f, 0.9f) : new Color(0.8f, 0.62f, 0.25f);
                    px[i] = c;
                }
                foreach (var s in map.StartPositions)
                    for (int dy = -3; dy <= 3; dy++) for (int dx = -3; dx <= 3; dx++)     // white with a dark edge, for the snow maps
                        if (map.InBounds(s.X + dx, s.Y + dy)) px[(s.Y + dy) * map.Width + s.X + dx] = Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dy)) == 3 ? new Color32(20, 20, 24, 255) : new Color32(255, 255, 255, 255);
                foreach (var n in spec.Neutrals)
                {
                    var b = Catalog.Building(n.DefId);
                    if (b == null || b.Deposit == DepositKind.None) continue;
                    for (int dy = -1; dy <= 2; dy++) for (int dx = -1; dx <= 2; dx++)
                        if (map.InBounds(n.Cell.X + dx, n.Cell.Y + dy)) px[(n.Cell.Y + dy) * map.Width + n.Cell.X + dx] = GameSession.DepositColor(b.Deposit);
                }
                t.SetPixels32(px); t.Apply();
                return t;
            }
            catch (Exception ex) { Debug.LogWarning("Map preview failed: " + ex.Message); return null; }
        }

        public void Briefing()
        {
            var m = _briefing;
            if (m == null) { _root.Go(UiScreen.Campaign); return; }
            Backdrop(0.75f);
            var r = Center(1300, 820);
            GUI.Box(r, GUIContent.none, UIKit.Panel);
            var accent = UIKit.FactionColor(m.Faction);
            UIKit.Fill(new Rect(r.x, r.y, r.width, 4), accent);
            GUI.Label(new Rect(r.x + 24, r.y + 16, 900, 40), $"MISSION {m.Index}: {m.Title.ToUpper()}", UIKit.Header);
            GUI.Label(new Rect(r.x + 26, r.y + 56, 900, 24), $"<color=#a0a0a0>{m.Location}  -  {m.Date}</color>", UIKit.LabelSmall);
            // briefing text with teletype reveal
            int chars = Mathf.Min(m.Briefing.Length, (int)((Time.unscaledTime - _briefingStart) * 90f));
            var ta = new Rect(r.x + 24, r.y + 96, 760, r.height - 190);
            GUI.Box(ta, GUIContent.none, UIKit.PanelDark);
            GUI.Label(new Rect(ta.x + 16, ta.y + 14, ta.width - 32, ta.height - 28), "<size=19>" + m.Briefing.Substring(0, chars) + (chars < m.Briefing.Length ? "_" : "") + "</size>", UIKit.Label);
            if (chars < m.Briefing.Length && Event.current.type == EventType.MouseDown && ta.Contains(Event.current.mousePosition)) _briefingStart = -1000;
            // map + tags
            var mr = new Rect(r.x + 806, r.y + 96, 470, 470);
            GUI.Box(mr, GUIContent.none, UIKit.PanelDark);
            if (_briefingMap != null) UIKit.MapTexture(new Rect(mr.x + 8, mr.y + 8, mr.width - 16, mr.height - 16), _briefingMap, RTSCamera.DefaultYaw);
            string tags = m.Tags.Count > 0 ? string.Join(", ", m.Tags) : "";
            GUI.Label(new Rect(mr.x, mr.yMax + 8, mr.width, 50), $"<size=16>Operation type: <b>{tags}</b>\nTheatre: {m.Map.Theme}  -  Map {m.Map.Width}x{m.Map.Height}</size>", UIKit.LabelSmall);
            // difficulty
            GUI.Label(new Rect(mr.x, mr.yMax + 64, 200, 24), "<b>Difficulty</b>", UIKit.Label);
            string[] dn = { "Easy", "Normal", "Hard", "Brutal" };
            for (int i = 0; i < 4; i++)
                if (UIKit.Btn(new Rect(mr.x + i * 118, mr.yMax + 92, 112, 34), dn[i], _difficulty == (AIDifficulty)i ? UIKit.TabOn : UIKit.Tab)) _difficulty = (AIDifficulty)i;
            if (UIKit.Btn(new Rect(r.x + 24, r.yMax - 70, 200, 48), "Back", UIKit.ButtonBig)) _root.Go(UiScreen.Campaign);
            if (UIKit.Btn(new Rect(r.xMax - 284, r.yMax - 70, 260, 48), "Begin Mission", UIKit.ButtonBig))
            {
                ClientSettings.Current.LastDifficulty = (int)_difficulty; ClientSettings.Save();
                _root.StartMission(m, _difficulty);
            }
        }

        // ================================================================== skirmish setup
        public void SkirmishSetup()
        {
            Backdrop(0.72f);
            var r = Center(1500, 900);
            GUI.Box(r, GUIContent.none, UIKit.Panel);
            var c = Skirmish;
            GUI.Label(new Rect(r.x + 24, r.y + 16, 400, 40), c.Spectator ? "WATCH AI BATTLE" : "SKIRMISH", UIKit.Header);
            if (UIKit.Btn(new Rect(r.x + 770, r.y + 20, 180, 38), "Play", c.Spectator ? UIKit.Tab : UIKit.TabOn)) SetWatch(false);
            if (UIKit.Btn(new Rect(r.x + 956, r.y + 20, 180, 38), "Watch AI vs AI", c.Spectator ? UIKit.TabOn : UIKit.Tab)) SetWatch(true);
            var spec = MapLibrary.Find(c.MapId) ?? MapLibrary.Skirmish[0];
            _ruleHelp = null;
            MapPicker(r, spec, true, SelectMap);
            GeneratorPanel(r, spec, true, SelectMap);
            bool stand = c.Settings.Mode == GameMode.LastStand;

            // players
            var pl = new Rect(r.x + 770, r.y + 70, r.width - 794, 360);
            GUI.Box(pl, GUIContent.none, UIKit.PanelDark);
            GUI.Label(new Rect(pl.x + 10, pl.y + 4, 690, 24), "<b>Players</b>  <size=15><color=#a0a0a0>Click a field to change it. Intelligence: how well the AI fights. Building: how fast it grows.</color></size>", UIKit.Label);
            float y = pl.y + 34;
            int maxSlots = Mathf.Max(2, spec.MaxPlayers);
            while (c.Slots.Count < maxSlots) c.Slots.Add(new SlotConfig { Enabled = false, Faction = FactionId.Dominion, Team = c.Slots.Count % 2, Color = c.Slots.Count });
            for (int i = 0; i < maxSlots; i++)
            {
                var s = c.Slots[i];
                float x = pl.x + 10;
                string type = !s.Enabled ? "Closed" : s.Human ? "You" : "Computer";
                if (UIKit.Btn(new Rect(x, y, 150, 34), type, UIKit.ButtonSmall, i >= (stand ? 1 : 2))) s.Enabled = !s.Enabled;
                x += 156;
                if (UIKit.Btn(new Rect(x, y, 200, 34), Catalog.Faction(s.Faction).Name, UIKit.ButtonSmall, s.Enabled)) { s.Faction = Catalog.NextPlayable(s.Faction, InputState.Shift ? -1 : 1); s.Commander = -1; }
                SideTooltip(new Rect(x, y, 200, 34), s.Faction);
                x += 206;
                if (UIKit.Btn(new Rect(x, y, 90, 34), "Team " + (s.Team + 1), UIKit.ButtonSmall, s.Enabled)) s.Team = (s.Team + 1) % Mathf.Max(2, maxSlots);
                x += 96;
                UIKit.Fill(new Rect(x, y + 4, 26, 26), Palette.Team[s.Color % 7]);
                if (UIKit.Btn(new Rect(x + 30, y, 80, 34), Palette.TeamNames[s.Color % 7], UIKit.ButtonSmall, s.Enabled)) s.Color = (s.Color + 1) % 7;
                x += 116;
                if (UIKit.Btn(new Rect(x, y, 100, 34), s.StartIndex < 0 ? "Start: Any" : "Start " + (s.StartIndex + 1), UIKit.ButtonSmall, s.Enabled)) s.StartIndex = s.StartIndex + 1 >= spec.Starts.Count ? -1 : s.StartIndex + 1;
                if (s.Enabled && !s.Human)
                {
                    if (UIKit.Btn(new Rect(pl.x + 166, y + 38, 200, 30), "Intelligence: " + s.Difficulty, UIKit.ButtonSmall)) { int b = (int)s.BuildDifficulty; s.Difficulty = (AIDifficulty)(((int)s.Difficulty + 1) % 4); s.BuildLevel = b; }
                    if (UIKit.Btn(new Rect(pl.x + 372, y + 38, 200, 30), "Building: " + s.BuildDifficulty, UIKit.ButtonSmall)) s.BuildLevel = ((int)s.BuildDifficulty + 1) % 4;
                    CommanderButton(new Rect(pl.x + 578, y + 38, 120, 30), s, c.Settings.Commanders);
                }
                else if (s.Enabled)
                {
                    CommanderButton(new Rect(pl.x + 166, y + 38, 200, 30), s, c.Settings.Commanders);
                    RoleButton(new Rect(pl.x + 372, y + 38, 200, 30), s, c.Settings.DirectControl);
                }
                y += 80;
            }

            RulesPanel(r, c.Settings, true, true);
            if (!c.Settings.DirectControl) foreach (var s in c.Slots) s.Soldier = false;
            if (c.Settings.Mode != GameMode.LastStand) c.Slots[0].Enabled = c.Slots[1].Enabled = true;

            if (UIKit.Btn(new Rect(r.x + 24, r.yMax - 70, 200, 48), "Back", UIKit.ButtonBig)) _root.Go(UiScreen.MainMenu);
            if (UIKit.Btn(new Rect(r.x + 240, r.yMax - 70, 110, 48), "1v1", UIKit.ButtonBig)) Preset(2, false);
            if (UIKit.Btn(new Rect(r.x + 356, r.yMax - 70, 110, 48), "2v2", UIKit.ButtonBig)) Preset(4, false);
            if (UIKit.Btn(new Rect(r.x + 472, r.yMax - 70, 190, 48), "Free for all", UIKit.ButtonBig)) Preset(4, true);
            int enabled = c.Slots.FindAll(s => s.Enabled).Count;
            string problem = SkirmishProblem(c, spec);
            bool valid = problem == null;
            if (!valid) GUI.Label(new Rect(r.xMax - 700, r.yMax - 60, 400, 30), "<color=#ff8060>" + problem + "</color>", UIKit.RightLabel);
            if (UIKit.Btn(new Rect(r.xMax - 284, r.yMax - 70, 260, 48), "Start Battle", UIKit.ButtonBig, valid))
            {
                foreach (var s in c.Slots) if (s.Human) s.Name = ClientSettings.Current.PlayerName;
                c.NameComputers();
                c.TeamGame = enabled > 2;
                _root.StartSkirmish(c);
            }
        }

        /// <summary>Map list, preview and description, shared by the skirmish and multiplayer screens.</summary>
        void MapPicker(Rect r, MapSpec spec, bool editable, Action<MapSpec> pick)
        {
            if (_previewFor != spec.Id) { if (_skirmishPreview != null) UnityEngine.Object.Destroy(_skirmishPreview); _skirmishPreview = MapPreview(spec, 256); _previewFor = spec.Id; }

            // maps
            var ml = new Rect(r.x + 24, r.y + 70, 330, 520);
            GUI.Box(ml, GUIContent.none, UIKit.PanelDark);
            float y = ml.y + 8;
            foreach (var s in MapLibrary.Skirmish)
            {
                var row = new Rect(ml.x + 8, y, ml.width - 16, 60);
                string label = $"<b>{s.Name}</b>\n<size=14><color=#a0a0a0>{s.MaxPlayers} players  {s.Theme}  {s.Width}x{s.Height}</color></size>";
                if (UIKit.Btn(row, label, s.Id == spec.Id ? UIKit.ListItemOn : UIKit.ListItem, editable || s.Id == spec.Id) && editable) pick(s);
                y += 64;
            }
            // preview
            var pv = new Rect(r.x + 370, r.y + 70, 380, 380);
            GUI.Box(pv, GUIContent.none, UIKit.PanelDark);
            if (_skirmishPreview != null) UIKit.MapTexture(new Rect(pv.x + 6, pv.y + 6, pv.width - 12, pv.height - 12), _skirmishPreview, RTSCamera.DefaultYaw);
            GUI.Label(new Rect(pv.x, pv.yMax + 6, pv.width, 140), "<size=16>" + spec.Description + "</size>", UIKit.LabelSmall);
        }

        string _ruleHelp;       // what the button under the mouse does

        /// <summary>The rules of a battle. Returns true when one was changed.</summary>
        bool RulesPanel(Rect r, GameSettings g, bool editable, bool seed)
        {
            var st = new Rect(r.x + 770, r.y + 446, r.width - 794, 360);
            GUI.Box(st, GUIContent.none, UIKit.PanelDark);
            const int Columns = 3;
            float sx = st.x + 10, sy = st.y + 36, cw = (st.width - 20 - (Columns - 1) * 6) / Columns;
            int row2 = 0;
            Rect Cell() { var cr = new Rect(sx + (row2 % Columns) * (cw + 6), sy + (row2 / Columns) * 38, cw, 33); row2++; return cr; }
            bool changed = false;
            bool Rule(string text, string help = null, bool on = false, bool usable = true)
            {
                var cell = Cell();
                if (help != null && cell.Contains(Event.current.mousePosition)) _ruleHelp = help;
                bool hit = UIKit.Btn(cell, text, on ? UIKit.ButtonOn : UIKit.ButtonSmall, editable && usable);
                changed |= hit; return hit;
            }
            bool stand = g.Mode == GameMode.LastStand;
            if (Rule("Mode: " + (stand ? "Last Stand" : "Battle"), "Last Stand: everyone together against wave after wave from all sides.", stand)) { g.Mode = stand ? GameMode.Skirmish : GameMode.LastStand; if (!stand && g.StartBase == StartingBase.MCV) g.StartBase = StartingBase.SmallBase; }
            if (Rule("Waves: " + g.Waves, "Last Stand: how many waves you have to survive.", false, stand)) g.Waves = g.Waves >= 20 ? 8 : g.Waves + 4;
            if (Rule("Attackers: " + g.Horde, "Last Stand: how strong the waves are.", false, stand)) g.Horde = (AIDifficulty)(((int)g.Horde + 1) % 4);
            if (Rule("Control: " + (g.DirectControl ? "Hybrid" : "Full RTS"), g.DirectControl ? "Hybrid: command from above, or take control of a unit in third person." : "Full RTS: everyone commands from above. No third person, no soldiers.")) g.DirectControl = !g.DirectControl;
            if (Rule("Heroes: " + (g.Heroes ? "On" : "Off"), "One hero for each side, built at the factory once you have radar.")) g.Heroes = !g.Heroes;
            if (Rule("Commanders: " + (g.Commanders ? "On" : "Off"), "A bonus from the start and up to three upgrades during the battle.")) g.Commanders = !g.Commanders;
            int[] credits = { 2500, 5000, 10000, 20000, 50000 };
            if (Rule("Starting credits: " + UIKit.Money(g.StartingCredits))) g.StartingCredits = credits[(Array.IndexOf(credits, g.StartingCredits) + 1) % credits.Length];
            if (Rule("Fog of war: " + g.Fog)) g.Fog = (FogMode)(((int)g.Fog + 1) % 3);
            if (Rule("Superweapons: " + (g.Superweapons ? "On" : "Off"))) g.Superweapons = !g.Superweapons;
            if (Rule("Victory: " + VictoryName(g.Victory))) g.Victory = (VictoryCondition)(((int)g.Victory + 1) % 3);
            if (Rule("Starting units: " + g.StartUnits)) g.StartUnits = (StartingUnits)(((int)g.StartUnits + 1) % 3);
            if (Rule("Starting base: " + BaseName(g.StartBase))) g.StartBase = (StartingBase)(((int)g.StartBase + 1) % 3);
            if (Rule("Game speed: " + g.GameSpeed.ToString("0.##") + "x")) g.GameSpeed = g.GameSpeed >= 2f ? 0.5f : g.GameSpeed + 0.25f;
            if (Rule("Ore regrowth: " + (g.OreRegrowth ? "On" : "Off"))) g.OreRegrowth = !g.OreRegrowth;
            if (seed && Rule("Random seed: " + g.Seed)) g.Seed = UnityEngine.Random.Range(1, 99999);
            foreach (var t in AllTwists) if (Rule(TwistName(t) + ": " + (g.Has(t) ? "On" : "Off"), TwistHelp(t), g.Has(t))) g.Twists ^= t;
            GUI.Label(new Rect(st.x + 10, st.y + 6, st.width - 20, 24), "<b>Rules</b>   <size=15><color=#c0b080>" + (_ruleHelp ?? "Lit buttons are twists: small changes that make a battle different.") + "</color></size>", UIKit.Label);
            return changed;
        }

        public void OpenSkirmish(bool watch) { SetWatch(watch); _root.Go(UiScreen.Skirmish); }

        /// <summary>Switches between playing slot 1 yourself and handing every slot to the computer.</summary>
        void SetWatch(bool watch)
        {
            Skirmish.Spectator = watch;
            Skirmish.Slots[0].Human = !watch;
            if (watch) Skirmish.Slots[0].Soldier = false;
            Skirmish.Slots[0].Enabled = Skirmish.Slots[1].Enabled = true;
        }

        /// <summary>Lays out 1v1, 2v2 or free for all, keeping the chosen AI levels and rules.</summary>
        public void Preset(int players, bool freeForAll)
        {
            var old = Skirmish.Slots;
            var slots = new List<SlotConfig>();
            for (int i = 0; i < players; i++)
            {
                var o = i < old.Count ? old[i] : old[old.Count - 1];
                slots.Add(new SlotConfig
                {
                    Human = i == 0 && !Skirmish.Spectator, Color = i, Team = players == 2 || freeForAll ? i : i / 2,
                    Faction = i < old.Count && o.Enabled ? o.Faction : Catalog.Playable[i % Catalog.Playable.Length],
                    Difficulty = o.Difficulty, BuildLevel = o.BuildLevel
                });
            }
            Skirmish.Slots = slots;
            if ((MapLibrary.Find(Skirmish.MapId)?.MaxPlayers ?? 2) < players) Skirmish.MapId = "crossroads";
        }

        public void SelectMap(MapSpec s)
        {
            bool wasSmall = (MapLibrary.Find(Skirmish.MapId)?.MaxPlayers ?? 2) < 4;
            Skirmish.MapId = s.Id;
            int enabled = Skirmish.Slots.FindAll(x => x.Enabled).Count;
            if (s.MaxPlayers < enabled) Preset(s.MaxPlayers, false);
            else if (s.MaxPlayers >= 4 && wasSmall && enabled == 2) Preset(4, false);
            foreach (var x in Skirmish.Slots) if (x.StartIndex >= s.Starts.Count) x.StartIndex = -1;
        }

        static string VictoryName(VictoryCondition v) => v == VictoryCondition.DestroyStructures ? "Destroy structures" : v == VictoryCondition.Annihilation ? "Annihilation" : "Commander (yard/MCV)";
        static string BaseName(StartingBase b) => b == StartingBase.MCV ? "MCV" : b == StartingBase.ConstructionYard ? "Construction yard" : "Small base";

        // ================================================================== load / save
        public void LoadScreen()
        {
            Backdrop(0.72f);
            var r = Center(900, 700);
            GUI.Box(r, GUIContent.none, UIKit.Panel);
            GUI.Label(new Rect(r.x + 24, r.y + 16, 600, 40), "LOAD GAME", UIKit.Header);
            var list = SaveManager.List();
            var la = new Rect(r.x + 24, r.y + 70, r.width - 48, r.height - 160);
            GUI.Box(la, GUIContent.none, UIKit.PanelDark);
            _scroll = GUI.BeginScrollView(la, _scroll, new Rect(0, 0, la.width - 20, Mathf.Max(la.height, list.Count * 64 + 10)));
            float y = 6;
            if (list.Count == 0) GUI.Label(new Rect(10, 10, 500, 30), "No saved games.", UIKit.Label);
            foreach (var m in list)
            {
                var row = new Rect(6, y, la.width - 150, 58);
                if (UIKit.Btn(row, $"<b>{m.Label}</b>\n<size=15><color=#a0a0a0>{m.SavedAt}   {m.Description}   game time {UIKit.Time(m.GameTime)}</color></size>", UIKit.ListItem)) _root.LoadSlot(m.Slot);
                if (UIKit.Btn(new Rect(row.xMax + 6, y + 12, 100, 34), "Delete", UIKit.ButtonSmall)) { SaveManager.Delete(m.Slot); Status("Save deleted."); }
                y += 64;
            }
            GUI.EndScrollView();
            if (UIKit.Btn(new Rect(r.x + 24, r.yMax - 70, 200, 48), "Back", UIKit.ButtonBig)) _root.Go(ReturnFromLoad);
            DrawStatus();
            DrawSideHint();
        }

        List<KeyValuePair<string, Replay>> _replays;

        /// <summary>The battles that were recorded, newest first.</summary>
        public void ReplayScreen()
        {
            Backdrop(0.72f);
            var r = Center(1000, 740);
            GUI.Box(r, GUIContent.none, UIKit.Panel);
            GUI.Label(new Rect(r.x + 24, r.y + 16, 600, 40), "REPLAYS", UIKit.Header);
            GUI.Label(new Rect(r.x + 26, r.y + 58, r.width - 50, 24), "<size=16><color=#a0a0a0>Every skirmish, online battle and War Run battle is recorded by itself. The last twenty are kept.</color></size>", UIKit.LabelSmall);
            if (_replays == null) _replays = ReplayStore.List();
            var la = new Rect(r.x + 24, r.y + 90, r.width - 48, r.height - 180);
            GUI.Box(la, GUIContent.none, UIKit.PanelDark);
            _scroll = GUI.BeginScrollView(la, _scroll, new Rect(0, 0, la.width - 20, Mathf.Max(la.height, _replays.Count * 64 + 10)));
            if (_replays.Count == 0) GUI.Label(new Rect(10, 10, 600, 30), "No battles recorded yet.", UIKit.Label);
            float y = 6; string gone = null;
            foreach (var kv in _replays)
            {
                var m = kv.Value;
                bool fits = m.Build == GameRoot.BuildId;
                var row = new Rect(6, y, la.width - 150, 58);
                string note = fits ? "" : "   <color=#ff9060>from another version of the game, cannot be played</color>";
                if (UIKit.Btn(row, $"<b>{m.Title}</b>\n<size=15><color=#a0a0a0>{m.SavedAt}   length {UIKit.Time(m.Seconds)}{note}</color></size>", UIKit.ListItem, fits)) _root.WatchFile(kv.Key);
                if (UIKit.Btn(new Rect(row.xMax + 6, y + 12, 100, 34), "Delete", UIKit.ButtonSmall)) gone = kv.Key;
                y += 64;
            }
            GUI.EndScrollView();
            if (gone != null) { ReplayStore.Delete(gone); _replays = null; Status("Replay deleted."); }
            if (UIKit.Btn(new Rect(r.x + 24, r.yMax - 70, 200, 48), "Back", UIKit.ButtonBig)) _root.Go(UiScreen.MainMenu);
            DrawStatus();
        }

        public void SaveScreen()
        {
            Backdrop(0.72f);
            var r = Center(900, 700);
            GUI.Box(r, GUIContent.none, UIKit.Panel);
            GUI.Label(new Rect(r.x + 24, r.y + 16, 600, 40), "SAVE GAME", UIKit.Header);
            GUI.Label(new Rect(r.x + 24, r.y + 74, 120, 30), "Name:", UIKit.Label);
            _saveName = GUI.TextField(new Rect(r.x + 100, r.y + 70, 520, 36), _saveName, 40, UIKit.TextField);
            if (UIKit.Btn(new Rect(r.x + 640, r.y + 70, 236, 36), "Save New", UIKit.Button))
            {
                var slot = "save_" + DateTime.Now.ToString("yyyyMMdd_HHmmss");
                _root.SaveTo(slot, string.IsNullOrWhiteSpace(_saveName) ? null : _saveName);
                Status("Game saved.");
            }
            var list = SaveManager.List();
            var la = new Rect(r.x + 24, r.y + 120, r.width - 48, r.height - 210);
            GUI.Box(la, GUIContent.none, UIKit.PanelDark);
            _scroll = GUI.BeginScrollView(la, _scroll, new Rect(0, 0, la.width - 20, Mathf.Max(la.height, list.Count * 64 + 10)));
            float y = 6;
            foreach (var m in list)
            {
                var row = new Rect(6, y, la.width - 150, 58);
                GUI.Label(new Rect(row.x + 8, row.y + 4, row.width, row.height), $"<b>{m.Label}</b>\n<size=15><color=#a0a0a0>{m.SavedAt}   {m.Description}</color></size>", UIKit.Label);
                if (UIKit.Btn(new Rect(row.xMax + 6, y + 12, 100, 34), "Overwrite", UIKit.ButtonSmall)) { _root.SaveTo(m.Slot, m.Label); Status("Game saved."); }
                y += 64;
            }
            GUI.EndScrollView();
            if (UIKit.Btn(new Rect(r.x + 24, r.yMax - 70, 200, 48), "Back", UIKit.ButtonBig)) _root.Go(UiScreen.Paused);
            DrawStatus();
        }

        // ================================================================== options
        public void Options()
        {
            Backdrop(0.72f);
            var r = Center(1100, 800);
            GUI.Box(r, GUIContent.none, UIKit.Panel);
            GUI.Label(new Rect(r.x + 24, r.y + 16, 600, 40), "OPTIONS", UIKit.Header);
            string[] tabs = { "Audio", "Graphics", "Gameplay", "Controls" };
            for (int i = 0; i < tabs.Length; i++) if (UIKit.Btn(new Rect(r.x + 24 + i * 170, r.y + 66, 160, 38), tabs[i], _optTab == i ? UIKit.TabOn : UIKit.Tab)) _optTab = i;
            var a = new Rect(r.x + 24, r.y + 116, r.width - 48, r.height - 200);
            GUI.Box(a, GUIContent.none, UIKit.PanelDark);
            var s = ClientSettings.Current;
            float y = a.y + 20, lx = a.x + 24, cx = a.x + 330, cw = 420;
            bool changed = false;
            float Slider(string label, float v)
            {
                GUI.Label(new Rect(lx, y, 300, 30), label, UIKit.Label);
                float nv = GUI.HorizontalSlider(new Rect(cx, y + 8, cw, 20), v, 0f, 1f);
                GUI.Label(new Rect(cx + cw + 16, y, 80, 30), Mathf.RoundToInt(nv * 100) + "%", UIKit.Label);
                y += 44; if (Mathf.Abs(nv - v) > 0.0001f) changed = true;
                return nv;
            }
            bool Toggle(string label, bool v)
            {
                GUI.Label(new Rect(lx, y, 300, 30), label, UIKit.Label);
                bool nv = UIKit.Btn(new Rect(cx, y - 2, 140, 32), v ? "On" : "Off", v ? UIKit.TabOn : UIKit.Tab) ? !v : v;
                y += 44; if (nv != v) changed = true;
                return nv;
            }
            switch (_optTab)
            {
                case 0:
                    s.MasterVolume = Slider("Master volume", s.MasterVolume);
                    s.MusicVolume = Slider("Music", s.MusicVolume);
                    s.SfxVolume = Slider("Effects", s.SfxVolume);
                    s.VoiceVolume = Slider("Voice and radio", s.VoiceVolume);
                    s.UiVolume = Slider("Interface", s.UiVolume);
                    if (changed) AudioManager.ApplyVolumes();
                    if (UIKit.Btn(new Rect(cx, y, 200, 34), "Test sound", UIKit.ButtonSmall)) AudioManager.Play2D("explosion_medium", AudioBus.Sfx);
                    break;
                case 1:
                {
                    GUI.Label(new Rect(lx, y, 300, 30), "Quality", UIKit.Label);
                    string[] q = { "Low", "Medium", "High" };
                    for (int i = 0; i < 3; i++) if (UIKit.Btn(new Rect(cx + i * 140, y - 2, 134, 32), q[i], s.QualityLevel == i ? UIKit.TabOn : UIKit.Tab)) { s.QualityLevel = i; changed = true; }
                    y += 44;
                    s.Fullscreen = Toggle("Fullscreen", s.Fullscreen);
                    var res = Screen.resolutions;
                    GUI.Label(new Rect(lx, y, 300, 30), "Resolution", UIKit.Label);
                    string cur = s.ResolutionIndex >= 0 && s.ResolutionIndex < res.Length ? res[s.ResolutionIndex].width + "x" + res[s.ResolutionIndex].height : "Current (" + Screen.width + "x" + Screen.height + ")";
                    if (UIKit.Btn(new Rect(cx, y - 2, 300, 32), cur, UIKit.ButtonSmall, res.Length > 0)) { s.ResolutionIndex = s.ResolutionIndex + 1 >= res.Length ? -1 : s.ResolutionIndex + 1; changed = true; }
                    y += 44;
                    s.VSync = Toggle("Vertical sync", s.VSync);
                    GUI.Label(new Rect(lx, y, 300, 30), "Interface scale", UIKit.Label);
                    float us = GUI.HorizontalSlider(new Rect(cx, y + 8, cw, 20), s.UiScale, 0.7f, 1.5f);
                    if (Event.current.type == EventType.MouseUp || Mathf.Abs(us - s.UiScale) > 0.001f) { s.UiScale = Mathf.Round(us * 20f) / 20f; }
                    GUI.Label(new Rect(cx + cw + 16, y, 80, 30), Mathf.RoundToInt(s.UiScale * 100) + "%", UIKit.Label);
                    y += 44;
                    s.ShowFps = Toggle("Show frame rate", s.ShowFps);
                    if (changed) ClientSettings.Apply();
                    break;
                }
                case 2:
                {
                    GUI.Label(new Rect(lx, y, 300, 30), "Scroll speed", UIKit.Label);
                    s.ScrollSpeed = GUI.HorizontalSlider(new Rect(cx, y + 8, cw, 20), s.ScrollSpeed, 0.3f, 2.5f);
                    GUI.Label(new Rect(cx + cw + 16, y, 80, 30), s.ScrollSpeed.ToString("0.0") + "x", UIKit.Label);
                    y += 44;
                    s.EdgeScroll = Toggle("Edge scrolling", s.EdgeScroll);
                    s.InvertZoom = Toggle("Invert mouse wheel zoom", s.InvertZoom);
                    GUI.Label(new Rect(lx, y, 300, 30), "Aiming speed when driving", UIKit.Label);
                    s.AimSpeed = GUI.HorizontalSlider(new Rect(cx, y + 8, cw, 20), s.AimSpeed, 0.2f, 3f);
                    GUI.Label(new Rect(cx + cw + 16, y, 80, 30), s.AimSpeed.ToString("0.0") + "x", UIKit.Label);
                    y += 44;
                    s.InvertAim = Toggle("Invert up and down when driving", s.InvertAim);
                    s.AlwaysShowHealth = Toggle("Always show health bars", s.AlwaysShowHealth);
                    s.Subtitles = Toggle("Radio subtitles", s.Subtitles);
                    GUI.Label(new Rect(lx, y, 300, 30), "Commander name", UIKit.Label);
                    s.PlayerName = GUI.TextField(new Rect(cx, y - 2, 300, 32), s.PlayerName ?? "", 24, UIKit.TextField);
                    y += 44;
                    break;
                }
                case 3:
                {
                    _scroll2 = GUI.BeginScrollView(new Rect(a.x + 10, a.y + 10, a.width - 20, a.height - 20), _scroll2, new Rect(0, 0, a.width - 50, s.Keys.Bindings.Count * 36 + 120));
                    float yy = 4;
                    GUI.Label(new Rect(10, yy, 900, 50), "<size=16>Left-click selects, right-click issues orders, middle-drag pans. Ctrl+right-click forces fire, Alt+right-click forces a move, Shift queues waypoints. Ctrl+0-9 assigns a control group, 0-9 recalls it (double-tap to centre).</size>", UIKit.LabelSmall);
                    yy += 56;
                    foreach (GameAction act in Enum.GetValues(typeof(GameAction)))
                    {
                        var b = s.Keys.Get(act);
                        GUI.Label(new Rect(10, yy, 300, 30), Keybinds.Pretty(act), UIKit.Label);
                        bool capturing = _capturing == act && InputState.CaptureNextKey != null;
                        if (UIKit.Btn(new Rect(320, yy - 2, 200, 30), capturing ? "<color=#ffd040>Press a key...</color>" : Keybinds.KeyName(b), UIKit.ButtonSmall))
                        {
                            _capturing = act;
                            var captured = b;
                            InputState.CaptureNextKey = key => { captured.Key = key; captured.Ctrl = InputState.Ctrl; ClientSettings.Save(); };
                        }
                        if (UIKit.Btn(new Rect(530, yy - 2, 90, 30), "Clear", UIKit.ButtonSmall)) b.Key = KeyCode.None;
                        yy += 36;
                    }
                    GUI.EndScrollView();
                    break;
                }
            }
            if (_optTab == 3 && UIKit.Btn(new Rect(r.x + 240, r.yMax - 70, 260, 48), "Reset key bindings", UIKit.ButtonBig)) { s.Keys = Keybinds.Default(); Status("Key bindings reset."); }
            if (UIKit.Btn(new Rect(r.x + 24, r.yMax - 70, 200, 48), "Back", UIKit.ButtonBig)) { ClientSettings.Save(); ClientSettings.Apply(); _root.Go(ReturnFromOptions); }
            DrawStatus();
        }
        GameAction _capturing;

        // ================================================================== credits / field manual
        public void Credits()
        {
            Backdrop(0.75f);
            var r = Center(900, 700);
            GUI.Box(r, GUIContent.none, UIKit.Panel);
            GUI.Label(new Rect(r.x + 24, r.y + 16, 600, 40), "CREDITS", UIKit.Header);
            GUI.Label(new Rect(r.x + 30, r.y + 80, r.width - 60, r.height - 170),
                "<b>AURITE FRONT: War for Veldmark</b>\nAn original real-time strategy game.\n\n" +
                "<b>Design, programming, procedural art, synthesized audio and music</b>\nGenerated with Claude Code for Hawnji.\n\n" +
                "<b>Technology</b>\nUnity 6 (Universal Render Pipeline). Engine-independent deterministic simulation in C#.\n" +
                "Meshes, textures, sounds and music are made for this game with its own tools.\n\n" +
                "<b>Interface</b>\nIcons from game-icons.net by Lorc, Delapouite, Sbed, Skoll, Guard13007, Lord Berandas, Cathelineau and Quoting, licensed CC BY 3.0 (creativecommons.org/licenses/by/3.0), recoloured.\nFont Barlow Condensed by Jeremy Tribby, SIL Open Font License 1.1.\n\n" +
                "<b>Inspiration</b>\nClassic 1990s base-building real-time strategy games. All factions, units, names, maps, story and assets in this game are original.\n\n" +
                "<size=16><color=#a0a0a0>Thank you for playing.</color></size>", UIKit.Label);
            if (UIKit.Btn(new Rect(r.x + 24, r.yMax - 70, 200, 48), "Back", UIKit.ButtonBig)) _root.Go(UiScreen.MainMenu);
        }

        public void ShowManual(FactionId side, int tab) { _encSide = System.Array.IndexOf(Catalog.Playable, side); _encTab = tab; _encSel = null; }

        public void Encyclopedia()
        {
            Backdrop(0.75f);
            var r = Center(1400, 860);
            GUI.Box(r, GUIContent.none, UIKit.Panel);
            GUI.Label(new Rect(r.x + 24, r.y + 16, 600, 40), "FIELD MANUAL", UIKit.Header);
            // The side on the right of the title, what to read about it below.
            for (int i = 0; i < Catalog.Playable.Length; i++)
                if (UIKit.Btn(new Rect(r.x + 330 + i * 209, r.y + 18, 204, 36), Catalog.Faction(Catalog.Playable[i]).Name, _encSide == i ? UIKit.TabOn : UIKit.Tab)) { _encSide = i; _encSel = null; _scroll = Vector2.zero; if (_encTab > 3) _encTab = 0; }
            var side = Catalog.Faction(Catalog.Playable[_encSide]);
            string[] tabs = { "Overview", "Units", "Structures", "Research", "Support powers", "How to play", "New here" };
            for (int i = 0; i < tabs.Length; i++) if (UIKit.Btn(new Rect(r.x + 24 + i * 193, r.y + 66, 189, 36), tabs[i], _encTab == i ? UIKit.TabOn : UIKit.Tab)) { _encTab = i; _encSel = null; _scroll = Vector2.zero; }
            var la = new Rect(r.x + 24, r.y + 114, 360, r.height - 200);
            var da = new Rect(r.x + 400, r.y + 114, r.width - 424, r.height - 200);
            GUI.Box(la, GUIContent.none, UIKit.PanelDark); GUI.Box(da, GUIContent.none, UIKit.PanelDark);
            var ids = new List<string>();
            if (_encTab == 1) ids.AddRange(side.Units);
            else if (_encTab == 2) ids.AddRange(side.Buildings);
            else if (_encTab == 3) ids.AddRange(side.Techs);
            if (_encTab == 0)
            {
                GUI.Label(new Rect(da.x + 16, da.y + 14, da.width - 32, da.height - 28), "<size=24><b>" + side.Name + "</b></size>\n" + SideGuide(side.Id), UIKit.Label);
                var hero = IconCache.Get(side.Prefix + "hero", IconColor(side.Id));
                if (hero != null) GUI.DrawTexture(new Rect(la.x + 20, la.y + 20, la.width - 40, la.width - 40), hero, ScaleMode.ScaleAndCrop);
                GUI.Label(new Rect(la.x + 12, la.y + la.width - 6, la.width - 24, 120), "<b>" + Catalog.Unit(side.Prefix + "hero").Name + "</b>\n<size=16>" + Catalog.Unit(side.Prefix + "hero").Description + "</size>", UIKit.LabelSmall);
            }
            else if (_encTab == 4)
            {
                int n = 0; float cw = (da.width - 48) / 2f;
                foreach (var p in Catalog.Powers.Values)
                {
                    GUI.Label(new Rect(da.x + 16 + n % 2 * (cw + 16), da.y + 10 + n / 2 * 82, cw, 80), $"<b>{p.Name}</b>{(p.IsSuperweapon ? "  <color=#ff8060>[superweapon]</color>" : "")}\n<size=16>{p.Description}  Charge {UIKit.Time(p.ChargeTime)}, radius {p.Radius}, warning {p.WarningTime}s.</size>", UIKit.Label);
                    n++;
                }
                GUI.Label(new Rect(la.x + 12, la.y + 12, la.width - 24, la.height - 24), "<size=16>Superweapons are announced to every player when built and when launched. Countermeasure structures (Aegis / Bastion) reduce the damage of strikes landing within their radius.</size>", UIKit.LabelSmall);
            }
            else if (_encTab >= 5)
            {
                GUI.Label(new Rect(da.x + 16, da.y + 14, da.width - 32, da.height - 28),
                    _encTab == 6 ? "<size=16>" + FieldGuide + "</size>" :
                    "<b>Economy.</b> Deploy your mobile HQ to found a base. Refineries come with a harvester; harvesters gather ore (gold) and aurite crystals (blue, double value). Credits above your storage cap are lost: build silos. One harvester at a time drives over the ramps of a refinery to unload, the others wait: keep both ends free, and build more refineries when a line forms.\n\n" +
                    "<b>Power.</b> Most structures consume power. If consumption exceeds production, production slows, radar goes offline and powered defenses stop firing.\n\n" +
                    "<b>Building.</b> Choose a structure on the sidebar; when it is READY click it again and place it near your existing buildings. Press Tab to rotate walls and gates. Right-click an item to put it on hold, again to cancel (full refund of money spent).\n\n" +
                    "<b>What can it hit?</b> Every picture of a unit has a small tank and a small jet in its corner. A lit tank means it attacks ground targets, a lit jet means it attacks aircraft, both lit means both. A ship instead means it only attacks ships.\n\n" +
                    "<b>Combat.</b> Every weapon has a warhead with different effectiveness against infantry, light, medium and heavy armor, aircraft, ships and structures. Units gain veterancy (veteran, elite) from kills. Splash damage can hurt your own units.\n\n" +
                    "<b>Aircraft</b> live on airfields, two on each. They return to their runway to rearm, and roll into the hangar for repairs when they are damaged. Build more airfields for a larger air force. Helicopters carry a gun against other aircraft.\n\n" +
                    "<b>Engineers</b> capture damaged enemy and neutral structures. They also repair your own: right-click a damaged structure, or leave them near your base and they find the work themselves. Damaged vehicles drive onto a repair pad when you right-click it. Tech structures (derricks, hospitals, relays) grant bonuses when captured.\n\n" +
                    "<b>Controls.</b> Left-click select, drag to box-select, right-click to order. A = attack-move, G = guard, S = stop, P = patrol, D = deploy/unload, T = cycle stance, X = scatter, H = home base, Space = last alert, Ctrl+number = assign group, R = repair mode, Z = sell mode, F6 quick save, F9 quick load, Esc = menu. All keys can be rebound in Options.", UIKit.Label);
            }
            else
            {
                if (_encSel == null && ids.Count > 0) _encSel = ids[0];      // never an empty page
                _scroll = GUI.BeginScrollView(la, _scroll, new Rect(0, 0, la.width - 20, ids.Count * 40 + 10));
                float yy = 6;
                foreach (var id in ids)
                {
                    string nm = Catalog.Unit(id)?.Name ?? Catalog.Building(id)?.Name ?? Catalog.Tech(id)?.Name ?? id;
                    if (Catalog.Building(id) != null && !Catalog.Building(id).Buildable) continue;
                    if (UIKit.Btn(new Rect(6, yy, la.width - 32, 36), nm, _encSel == id ? UIKit.ListItemOn : UIKit.ListItem)) _encSel = id;
                    yy += 40;
                }
                GUI.EndScrollView();
                if (_encSel != null) DrawEntry(da, _encSel);
            }
            if (UIKit.Btn(new Rect(r.x + 24, r.yMax - 70, 200, 48), "Back", UIKit.ButtonBig)) _root.Go(UiScreen.MainMenu);
        }

        void DrawEntry(Rect da, string id)
        {
            var icon = IconCache.Get(id, IconColor(Catalog.Unit(id)?.Faction ?? Catalog.Building(id)?.Faction ?? FactionId.Alliance));
            var ir = new Rect(da.x + 16, da.y + 16, 220, 220);
            GUI.Box(ir, GUIContent.none, UIKit.Cameo);
            if (icon != null) GUI.DrawTexture(new Rect(ir.x + 2, ir.y + 2, ir.width - 4, ir.height - 4), icon, ScaleMode.ScaleAndCrop);
            string text;
            var u = Catalog.Unit(id); var b = Catalog.Building(id); var t = Catalog.Tech(id);
            if (u != null)
            {
                text = $"<b>{u.Name}</b>  ({u.Category}, tier {u.Tier})\n<size=16>{u.Description}</size>\n\nCost {UIKit.Money(u.Cost)}   Build time {u.BuildTime:0}s\nHealth {u.Health}   Armor {u.Armor}   Speed {u.Speed:0.0}   Sight {u.Sight:0}\nProduced at: {u.ProducedAt}" +
                       (u.Prerequisites.Count > 0 ? "\nRequires: " + string.Join(", ", u.Prerequisites) : "") + (u.RequiredTech.Count > 0 ? "\nResearch: " + string.Join(", ", u.RequiredTech.ConvertAll(x => Catalog.Tech(x)?.Name ?? x)) : "");
                foreach (var w in u.Weapons)
                {
                    var wd = Catalog.Weapon(w); if (wd == null) continue;
                    text += $"\n\n<b>{wd.Name}</b>: {wd.Damage} dmg ({wd.Warhead}), range {wd.Range}, {wd.Burst}x every {wd.Cooldown:0.##}s{(wd.Splash > 0 ? ", splash " + wd.Splash : "")}. Targets: {wd.Targets}";
                }
                if (u.Ammo > 0) text += $"\nAmmunition: {u.Ammo} (rearms at an airfield)";
                if (u.TransportCapacity > 0) text += $"\nTransport capacity: {u.TransportCapacity}";
                if (u.Abilities.Count > 0) text += "\nAbilities: " + string.Join(", ", u.Abilities);
            }
            else if (b != null)
            {
                text = $"<b>{b.Name}</b>  (tier {b.Tier})\n<size=16>{b.Description}</size>\n\nCost {UIKit.Money(b.Cost)}   Build time {b.BuildTime:0}s\nHealth {b.Health}   Size {b.Width}x{b.Height}   Power {(b.Power >= 0 ? "+" : "")}{b.Power}" +
                       (b.Storage > 0 ? "\nStorage +" + b.Storage : "") + (b.Prerequisites.Count > 0 ? "\nRequires: " + string.Join(", ", b.Prerequisites) : "");
                foreach (var w in b.Weapons) { var wd = Catalog.Weapon(w); if (wd != null) text += $"\n\n<b>{wd.Name}</b>: {wd.Damage} dmg ({wd.Warhead}), range {wd.Range}"; }
                if (b.Power_Kind.HasValue) text += "\n\nSupport power: " + SupportPowerSystem.Def(b.Power_Kind.Value).Name;
            }
            else if (t != null)
            {
                text = $"<b>{t.Name}</b>  ({t.Faction})\n<size=16>{t.Description}</size>\n\nCost {UIKit.Money(t.Cost)}   Research time {t.ResearchTime:0}s\nResearched at: {t.ResearchedAt}";
                foreach (var fx in t.Effects) text += $"\n- {fx.Kind} x{fx.Value:0.##}" + (fx.Category.HasValue ? " (" + fx.Category + ")" : "") + (fx.Target != null ? " [" + fx.Target + "]" : "");
            }
            else text = id;
            GUI.Label(new Rect(da.x + 256, da.y + 16, da.width - 272, da.height - 32), text, UIKit.Label);
        }

        // ================================================================== in-game overlays
        public void Pause(GameSession s)
        {
            if (s.Net != null) { NetPause(s); return; }
            Backdrop(0.6f);
            var r = Center(420, 520);
            GUI.Box(r, GUIContent.none, UIKit.Panel);
            GUI.Label(new Rect(r.x, r.y + 16, r.width, 40), "PAUSED", new GUIStyle(UIKit.Header) { alignment = TextAnchor.MiddleCenter });
            float y = r.y + 76, w = r.width - 60, x = r.x + 30;
            if (UIKit.Btn(new Rect(x, y, w, 48), "Resume", UIKit.ButtonBig)) _root.Resume(); y += 58;
            bool canSave = !s.W.Cinematic && !s.Ended && s.Playback == null;
            if (UIKit.Btn(new Rect(x, y, w, 48), "Save Game", UIKit.ButtonBig, canSave)) { _saveName = s.Mission != null ? s.Mission.Title : "Skirmish"; _root.Go(UiScreen.Save); } y += 58;
            if (UIKit.Btn(new Rect(x, y, w, 48), "Load Game", UIKit.ButtonBig)) { ReturnFromLoad = UiScreen.Paused; _root.Go(UiScreen.Load); } y += 58;
            if (UIKit.Btn(new Rect(x, y, w, 48), "Options", UIKit.ButtonBig)) { ReturnFromOptions = UiScreen.Paused; _root.Go(UiScreen.Options); } y += 58;
            if (UIKit.Btn(new Rect(x, y, w, 48), "Restart", UIKit.ButtonBig, _root.CanRestart)) _root.Restart(); y += 58;
            if (UIKit.Btn(new Rect(x, y, w, 48), "Quit to Main Menu", UIKit.ButtonBig)) _root.QuitToMenu(); y += 58;
            if (UIKit.Btn(new Rect(x, y, w, 48), "Exit Game", UIKit.ButtonBig)) _root.Quit();
            DrawStatus();
        }

        public void Results(GameSession s)
        {
            Backdrop(0.7f);
            var r = Center(1100, 760);
            GUI.Box(r, GUIContent.none, UIKit.Panel);
            bool win = s.Result > 0;
            string title = s.Playback != null ? "END OF REPLAY" : s.Spectator ? "BATTLE OVER" : win ? "VICTORY" : "DEFEAT";
            GUI.Label(new Rect(r.x, r.y + 20, r.width, 70), title, new GUIStyle(UIKit.Title) { normal = { textColor = s.Spectator ? UIKit.Accent : win ? new Color(0.5f, 1f, 0.5f) : new Color(1f, 0.4f, 0.3f) } });
            string text = s.Mission != null ? (win ? s.Mission.VictoryText : (s.ResultText ?? s.Mission.DefeatText)) : s.Spectator ? s.WinnerText() : s.W.Horde.Active ? (win ? "You held out against all " + s.W.Settings.Waves + " waves." : "You fell in wave " + s.W.Field.State.Wave + " of " + s.W.Settings.Waves + ".") : (win ? "The enemy has been defeated." : "Your forces have been destroyed.");
            GUI.Label(new Rect(r.x + 40, r.y + 100, r.width - 80, 80), "<size=19>" + text + "</size>", UIKit.CenterLabel);
            // stats table
            var t = new Rect(r.x + 40, r.y + 200, r.width - 80, 360);
            GUI.Box(t, GUIContent.none, UIKit.PanelDark);
            string[] cols = { "Player", "Units built", "Units lost", "Units killed", "Structures built", "Lost", "Destroyed", "Harvested" };
            float[] cx = { 16, 300, 410, 520, 640, 760, 840, 940 };
            for (int i = 0; i < cols.Length; i++) GUI.Label(new Rect(t.x + cx[i], t.y + 10, 140, 24), "<b><size=16>" + cols[i] + "</size></b>", UIKit.LabelSmall);
            float y = t.y + 40;
            foreach (var p in s.W.Players)
            {
                if (p.IsNeutral) continue;
                var st = p.Stats;
                UIKit.Fill(new Rect(t.x + 4, y + 6, 8, 14), Palette.ForPlayer(p));
                string[] vals = { p.Name + (p.Defeated ? " <color=#ff6050>(defeated)</color>" : ""), st.UnitsBuilt.ToString(), st.UnitsLost.ToString(), st.UnitsKilled.ToString(), st.BuildingsBuilt.ToString(), st.BuildingsLost.ToString(), st.BuildingsKilled.ToString(), UIKit.Money(st.CreditsHarvested) };
                for (int i = 0; i < vals.Length; i++) GUI.Label(new Rect(t.x + cx[i], y, 280, 26), "<size=16>" + vals[i] + "</size>", UIKit.LabelSmall);
                y += 30;
            }
            GUI.Label(new Rect(t.x + 16, t.yMax - 34, 400, 24), "<size=16>Battle time " + UIKit.Time(s.W.Time) + "</size>", UIKit.LabelSmall);

            float by = r.yMax - 74;
            if (s.Mission != null)
            {
                if (win)
                {
                    var list = CampaignDatabase.For(s.Mission.Faction);
                    var next = list.Find(m => m.Index == s.Mission.Index + 1);
                    if (next != null && UIKit.Btn(new Rect(r.xMax - 300, by, 260, 50), "Next Mission", UIKit.ButtonBig)) { _root.QuitToMenu(false); OpenBriefing(next); }
                    if (next == null && UIKit.Btn(new Rect(r.xMax - 300, by, 260, 50), "Campaign Complete", UIKit.ButtonBig)) { _root.QuitToMenu(false); _root.Go(UiScreen.Campaign); }
                }
                else if (UIKit.Btn(new Rect(r.xMax - 300, by, 260, 50), "Retry", UIKit.ButtonBig)) _root.Restart();
                if (UIKit.Btn(new Rect(r.x + 40, by, 240, 50), "Campaign Menu", UIKit.ButtonBig)) { _root.QuitToMenu(false); _root.Go(UiScreen.Campaign); }
            }
            else
            {
                if (s.Net != null) NetResults(s, new Rect(r.xMax - 300, by, 260, 50));
                else if (_root.InRun) { if (UIKit.Btn(new Rect(r.xMax - 300, by, 260, 50), "Continue War Run", UIKit.ButtonBig)) { _root.QuitToMenu(false); _root.Go(UiScreen.WarRun); } }
                else if (_root.CanRestart && UIKit.Btn(new Rect(r.xMax - 300, by, 260, 50), s.Playback != null ? "Watch Again" : "Play Again", UIKit.ButtonBig)) _root.Restart();
                if (UIKit.Btn(new Rect(r.x + 40, by, 240, 50), "Main Menu", UIKit.ButtonBig)) _root.QuitToMenu();
            }
            if (s.Net == null && s.Playback == null && s.Mission == null && _root.LastRecording != null && UIKit.Btn(new Rect(r.x + 560, by, 220, 50), "Watch Replay", UIKit.ButtonBig)) _root.Watch(_root.LastRecording);
            if (UIKit.Btn(new Rect(r.x + 300, by, 240, 50), "View Battlefield", UIKit.ButtonBig)) _root.ViewBattlefield();
        }

        public void Loading(string what)
        {
            UIKit.Fill(new Rect(0, 0, UIKit.VW, UIKit.VH), new Color(0.03f, 0.03f, 0.04f, 1f));
            GUI.Label(Center(800, 100), "<size=28><b>" + (what ?? "Loading") + "</b></size>\n<size=16><color=#a0a0a0>Generating terrain and deploying forces...</color></size>", UIKit.CenterLabel);
        }

        public void ShowStatus(string s) => Status(s);
    }
}
