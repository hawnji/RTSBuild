using System;
using System.Collections.Generic;
using RTS.Sim;
using UnityEngine;

namespace RTS.Client
{
    /// <summary>The map generator, the commander and role choices of a slot, and the War Run screens.</summary>
    public partial class Menus
    {
        // ================================================================== map generator
        RandomMapOptions _gen;
        string _mapCode = "";
        static readonly string[] SizeNames = { "Small", "Medium", "Large" }, WaterNames = { "Dry", "Lakes", "River" }, OreNames = { "Poor", "Normal", "Rich" };

        /// <summary>Makes a new map from a few choices, or from a code somebody shared.</summary>
        void GeneratorPanel(Rect r, MapSpec spec, bool editable, Action<MapSpec> pick)
        {
            var a = new Rect(r.x + 24, r.y + 602, 726, 204);
            GUI.Box(a, GUIContent.none, UIKit.PanelDark);
            bool on = RandomMap.IsRandom(spec.Id);
            if (_gen == null || on && RandomMap.MapId(_gen) != spec.Id) _gen = (on ? RandomMap.Decode(RandomMap.CodeOf(spec.Id)) : null) ?? new RandomMapOptions { Seed = UnityEngine.Random.Range(0, RandomMap.SeedLimit) };
            GUI.Label(new Rect(a.x + 12, a.y + 6, 690, 24), "<b>Map generator</b>  <size=12><color=#a0a0a0>Fair for every side, never the same twice. Share the code to play it with a friend.</color></size>", UIKit.Label);
            bool changed = false;
            bool Opt(int i, string text) { bool hit = UIKit.Btn(new Rect(a.x + 12 + i * 141, a.y + 38, 136, 34), text, UIKit.ButtonSmall, editable); changed |= hit; return hit; }
            if (Opt(0, "Players: " + (_gen.FourPlayers ? "4" : "2"))) _gen.FourPlayers = !_gen.FourPlayers;
            if (Opt(1, "Size: " + SizeNames[_gen.Size])) _gen.Size = (_gen.Size + 1) % 3;
            if (Opt(2, "Land: " + _gen.Theme)) _gen.Theme = (MapTheme)(((int)_gen.Theme + 1) % 4);
            if (Opt(3, "Water: " + WaterNames[_gen.Water])) _gen.Water = (_gen.Water + 1) % 3;
            if (Opt(4, "Ore: " + OreNames[_gen.Ore])) _gen.Ore = (_gen.Ore + 1) % 3;
            if (UIKit.Btn(new Rect(a.x + 12, a.y + 84, 277, 48), on ? "Another map" : "Generate a map", UIKit.Button, editable)) { _gen.Seed = UnityEngine.Random.Range(0, RandomMap.SeedLimit); changed = true; }
            else if (changed && !on) changed = false;       // options alone do not replace a hand-made map
            GUI.Label(new Rect(a.x + 306, a.y + 84, 400, 48), on ? "<size=13>Code</size>  <size=24><b><color=#ffd040>" + RandomMap.CodeOf(spec.Id) + "</color></b></size>" : "<size=13><color=#a0a0a0>The code of a generated map appears here.</color></size>", new GUIStyle(UIKit.Label) { alignment = TextAnchor.MiddleLeft });
            if (on && UIKit.Btn(new Rect(a.xMax - 112, a.y + 90, 100, 36), "Copy", UIKit.ButtonSmall)) { GUIUtility.systemCopyBuffer = RandomMap.CodeOf(spec.Id); Status("Map code copied."); }
            if (editable)
            {
                GUI.Label(new Rect(a.x + 12, a.y + 152, 130, 30), "Got a code?", UIKit.Label);
                _mapCode = GUI.TextField(new Rect(a.x + 136, a.y + 148, 220, 36), _mapCode, 12, UIKit.TextField);
                if (UIKit.Btn(new Rect(a.x + 366, a.y + 148, 120, 36), "Load", UIKit.ButtonSmall, _mapCode.Trim().Length > 0))
                {
                    var o = RandomMap.Decode(_mapCode);
                    if (o == null) Status("That is not a map code. It looks like 3F7K-9QXB.");
                    else { _gen = o; _mapCode = ""; changed = true; }
                }
            }
            if (changed) pick(MapLibrary.Find(RandomMap.MapId(_gen)));
        }

        // ================================================================== slots
        static string CommanderName(SlotConfig s)
        {
            var l = Catalog.CommandersOf(s.Faction);
            return s.Commander >= 0 && s.Commander < l.Count ? l[s.Commander].Name : "Random";
        }

        /// <summary>Cycles through the commanders of the slot's faction. True when it was clicked.</summary>
        bool CommanderButton(Rect b, SlotConfig s, bool enabled)
        {
            var l = Catalog.CommandersOf(s.Faction);
            if (b.Contains(Event.current.mousePosition)) _ruleHelp = s.Commander >= 0 && s.Commander < l.Count ? l[s.Commander].Title + ": " + l[s.Commander].Description : "Commanders bring a bonus, and upgrades to pick during the battle.";
            if (!UIKit.Btn(b, (b.width < 150 ? "<size=10>Commander</size>\n<size=11>" + CommanderName(s) + "</size>" : "Commander: " + CommanderName(s)), UIKit.ButtonSmall, enabled && !s.Soldier)) return false;
            s.Commander = s.Commander + 1 >= l.Count ? -1 : s.Commander + 1;
            return true;
        }

        bool RoleButton(Rect b, SlotConfig s, bool enabled)
        {
            if (b.Contains(Event.current.mousePosition)) _ruleHelp = !enabled && !s.Soldier ? "Soldiers need the rule Control: Hybrid." : "A soldier has no base. They drive one unit in a teammate's army and come back when it is lost.";
            if (!UIKit.Btn(b, s.Soldier ? "<color=#ffd040>Role: Soldier</color>" : "Role: Commander", UIKit.ButtonSmall, enabled)) return false;
            s.Soldier = !s.Soldier;
            return true;
        }

        /// <summary>Why the skirmish cannot start yet, or null.</summary>
        static string SkirmishProblem(SkirmishConfig c, MapSpec spec)
        {
            var on = c.Slots.FindAll(s => s.Enabled);
            bool stand = c.Settings.Mode == GameMode.LastStand;
            if (on.Count > spec.Starts.Count) return "This map has no room for that many players.";
            if (!stand && new HashSet<int>(on.ConvertAll(s => s.Team)).Count < 2) return "Need at least two players on different teams.";
            foreach (var s in on)
                if (s.Soldier && !on.Exists(o => !o.Soldier && (stand || o.Team == s.Team))) return "A soldier needs a teammate with a base.";
            return on.Count == 0 ? "Need at least one player." : null;
        }

        // ================================================================== War Run
        FactionId _runFaction; int _runCommander;

        public void WarRunScreen()
        {
            Backdrop(0.74f);
            var r = Center(1300, 820);
            GUI.Box(r, GUIContent.none, UIKit.Panel);
            GUI.Label(new Rect(r.x + 24, r.y + 16, 600, 40), "WAR RUN", UIKit.Header);
            var run = RunProgress.Current;
            if (run == null) NewRun(r);
            else if (run.Over || run.Complete) RunEnded(r, run);
            else if (run.Offers.Count > 0) RunReward(r, run);
            else RunCamp(r, run);
            if (UIKit.Btn(new Rect(r.x + 24, r.yMax - 70, 200, 48), "Back", UIKit.ButtonBig)) _root.Go(UiScreen.MainMenu);
            DrawStatus();
        }

        void NewRun(Rect r)
        {
            GUI.Label(new Rect(r.x + 26, r.y + 62, r.width - 52, 60), "Seven battles in a row on maps nobody has seen before, each harder than the last. After every win you pick one of three rewards, and up to " + WarRun.MaxVeterans + " of your veterans march on with you. You can make up for one defeat. The second one ends the run.", UIKit.Label);
            for (int i = 0; i < 2; i++)
            {
                var f = (FactionId)i;
                if (UIKit.Btn(new Rect(r.x + 24 + i * 320, r.y + 150, 310, 46), Catalog.Faction(f).Name, _runFaction == f ? UIKit.TabOn : UIKit.Tab)) { _runFaction = f; _runCommander = 0; }
            }
            var list = Catalog.CommandersOf(_runFaction);
            for (int i = 0; i < list.Count; i++)
            {
                var c = list[i];
                var b = new Rect(r.x + 24 + i * 630, r.y + 220, 614, 330);
                if (UIKit.Btn(b, "", _runCommander == i ? UIKit.ListItemOn : UIKit.ListItem)) _runCommander = i;
                string text = "<size=22><b>" + c.Name + "</b></size>   <color=#a0a0a0>" + c.Title + "</color>\n" + c.Description + "\n\n<b>Bonus:</b> " + Catalog.Tech(c.Perk).Description;
                for (int t = 0; t < c.Tiers.Length; t++) text += "\n\n<size=14><color=#ffd060>Point " + (t + 1) + "</color>   " + c.Tiers[t][0].Name + "  or  " + c.Tiers[t][1].Name + "</size>";
                GUI.Label(new Rect(b.x + 20, b.y + 18, b.width - 40, b.height - 30), text, UIKit.Label);
            }
            if (!UIKit.Btn(new Rect(r.xMax - 284, r.yMax - 70, 260, 48), "Begin the Run", UIKit.ButtonBig)) return;
            RunProgress.Current = WarRun.Start(_runFaction, _runCommander, UnityEngine.Random.Range(1, 1 << 24));
            RunProgress.Save();
        }

        /// <summary>The seven battles as a line of steps.</summary>
        static void RunTrack(Rect r, WarRun run)
        {
            float w = (r.width - 40) / (WarRun.Battles - 1);
            UIKit.Fill(new Rect(r.x + 20, r.center.y - 1.5f, r.width - 40, 3), new Color(0.35f, 0.37f, 0.4f));
            UIKit.Fill(new Rect(r.x + 20, r.center.y - 1.5f, w * Mathf.Min(run.Won, WarRun.Battles - 1), 3), UIKit.Accent);
            for (int i = 0; i < WarRun.Battles; i++)
            {
                var b = new Rect(r.x + 20 + i * w - 20, r.center.y - 20, 40, 40);
                GUI.Box(b, GUIContent.none, i < run.Won ? UIKit.TabOn : UIKit.PanelDark);
                if (i == run.Won) { GUI.color = UIKit.Accent; UIKit.Box(b, 2); GUI.color = Color.white; }
                GUI.Label(b, i < run.Won ? "<b>" + (i + 1) + "</b>" : "<color=#a0a0a0>" + (i + 1) + "</color>", UIKit.CenterLabel);
            }
        }

        void RunCamp(Rect r, WarRun run)
        {
            RunTrack(new Rect(r.x + 200, r.y + 70, r.width - 400, 60), run);
            var next = run.NextBattle();
            var spec = MapLibrary.Find(next.MapId);
            if (_previewFor != spec.Id) { if (_skirmishPreview != null) UnityEngine.Object.Destroy(_skirmishPreview); _skirmishPreview = MapPreview(spec, 256); _previewFor = spec.Id; }
            var pv = new Rect(r.x + 24, r.y + 150, 420, 420);
            GUI.Box(pv, GUIContent.none, UIKit.PanelDark);
            if (_skirmishPreview != null) UIKit.MapTexture(new Rect(pv.x + 6, pv.y + 6, pv.width - 12, pv.height - 12), _skirmishPreview, RTSCamera.DefaultYaw);
            var foe = next.Slots[1];
            string twist = next.Settings.Twists == Twist.None ? "none" : TwistName(next.Settings.Twists) + ". " + TwistHelp(next.Settings.Twists);
            GUI.Label(new Rect(pv.x, pv.yMax + 10, pv.width, 150), "<b>Battle " + run.Stage + " of " + WarRun.Battles + "</b>\n<size=14>Enemy: " + foe.Name + ", " + Catalog.Commander(Catalog.CommandersOf(foe.Faction)[foe.Commander].Id).Name + "\nStrength: " + foe.Difficulty + "\nSpecial rule: " + twist + "</size>", UIKit.Label);

            var col = new Rect(r.x + 470, r.y + 150, r.width - 494, 560);
            GUI.Box(col, GUIContent.none, UIKit.PanelDark);
            var c = Catalog.CommandersOf(run.Faction)[run.Commander];
            GUI.Label(new Rect(col.x + 16, col.y + 12, col.width - 32, 50), "<size=20><b>" + c.Name + "</b></size>   <color=#a0a0a0>" + Catalog.Faction(run.Faction).Name + "</color>     " + (run.Retries > 0 ? "<color=#80ff80>One defeat can still be made up for</color>" : "<color=#ff8060>The next defeat ends the run</color>"), UIKit.Label);
            GUI.Label(new Rect(col.x + 16, col.y + 58, 500, 24), "<b>Veterans</b>  <size=12><color=#a0a0a0>The best units that survive a battle come along.</color></size>", UIKit.Label);
            int color = run.Faction == FactionId.Alliance ? 0 : 1;
            for (int i = 0; i < WarRun.MaxVeterans; i++)
            {
                var b = new Rect(col.x + 16 + i * 97, col.y + 88, 92, 92);
                GUI.Box(b, GUIContent.none, UIKit.Cameo);
                if (i >= run.Carried.Units.Count) continue;
                var v = run.Carried.Units[i]; var def = Catalog.Unit(v.DefId);
                var icon = IconCache.Get(v.DefId, color);
                if (icon != null) GUI.DrawTexture(new Rect(b.x + 2, b.y + 2, 88, 88), icon, ScaleMode.ScaleAndCrop);
                GUI.Label(new Rect(b.x + 2, b.yMax - 32, 88, 30), "<size=10><b>" + def.Name + "</b></size>", new GUIStyle(UIKit.LabelSmall) { wordWrap = true, alignment = TextAnchor.LowerCenter });
                GUI.Label(new Rect(b.x, b.y + 2, 88, 18), v.Rank >= 2 ? "<color=#ffd040>Elite</color>" : "Veteran", UIKit.Badge);
            }
            string perks = "", powers = "";
            foreach (var id in run.Carried.Perks) perks += "\n- <b>" + Catalog.Tech(id).Name + "</b>  " + Catalog.Tech(id).Description;
            foreach (int k in run.Carried.Powers) { var p = Catalog.Powers[(SupportPowerKind)k]; powers += "\n- <b>" + p.Name + "</b>  " + p.Description; }
            GUI.Label(new Rect(col.x + 16, col.y + 200, col.width - 32, 340), "<b>Upgrades</b><size=14>" + (perks == "" ? "\n<color=#a0a0a0>None yet.</color>" : perks) + "</size>\n\n<b>Support powers</b><size=14>" + (powers == "" ? "\n<color=#a0a0a0>None yet.</color>" : powers) + "</size>", UIKit.Label);

            if (UIKit.Btn(new Rect(r.x + 240, r.yMax - 70, 200, 48), "Give Up", UIKit.ButtonBig)) { RunProgress.Current = null; RunProgress.Save(); return; }
            if (UIKit.Btn(new Rect(r.xMax - 284, r.yMax - 70, 260, 48), "Start Battle " + run.Stage, UIKit.ButtonBig))
            {
                next.Slots[0].Name = ClientSettings.Current.PlayerName;
                _root.StartSkirmish(next);
            }
        }

        void RunReward(Rect r, WarRun run)
        {
            RunTrack(new Rect(r.x + 200, r.y + 70, r.width - 400, 60), run);
            GUI.Label(new Rect(r.x, r.y + 160, r.width, 36), "<size=22><b>Battle " + run.Won + " won. Take one of these with you.</b></size>", UIKit.CenterLabel);
            string[] kinds = { "Reinforcement", "Upgrade", "Support power" };
            for (int i = 0; i < run.Offers.Count; i++)
            {
                var o = run.Offers[i];
                var b = new Rect(r.x + 60 + i * 400, r.y + 230, 380, 330);
                bool take = UIKit.Btn(b, "", UIKit.Button);
                GUI.Label(new Rect(b.x + 20, b.y + 16, b.width - 40, 24), "<color=#ffd060>" + kinds[(int)o.Kind] + "</color>", UIKit.CenterLabel);
                float y = b.y + 60;
                if (o.Kind == RewardKind.Unit)
                {
                    var icon = IconCache.Get(o.Id, run.Faction == FactionId.Alliance ? 0 : 1);
                    if (icon != null) GUI.DrawTexture(new Rect(b.center.x - 60, y, 120, 120), icon, ScaleMode.ScaleAndCrop);
                    y += 130;
                }
                GUI.Label(new Rect(b.x + 20, y, b.width - 40, 160), "<size=20><b>" + o.Name + "</b></size>\n\n<size=14>" + o.Description + "</size>", new GUIStyle(UIKit.Label) { alignment = TextAnchor.UpperCenter });
                if (!take) continue;
                run.Take(i); RunProgress.Save();
                AudioManager.Play2D("promote", AudioBus.Ui, 0.8f);
                return;
            }
        }

        void RunEnded(Rect r, WarRun run)
        {
            RunTrack(new Rect(r.x + 200, r.y + 70, r.width - 400, 60), run);
            GUI.Label(new Rect(r.x + 100, r.y + 230, r.width - 200, 200), run.Complete
                ? "<size=40><b><color=#80ff80>THE RUN IS WON</color></b></size>\n\nSeven battles, seven victories. Veldmark will remember this column."
                : "<size=40><b><color=#ff7050>THE RUN IS OVER</color></b></size>\n\nYou won " + run.Won + " of " + WarRun.Battles + " battles. The next column will know the way.", UIKit.CenterLabel);
            if (UIKit.Btn(new Rect(r.xMax - 284, r.yMax - 70, 260, 48), "New Run", UIKit.ButtonBig)) { RunProgress.Current = null; RunProgress.Save(); }
        }

        // ================================================================== Field Manual
        const string FieldGuide =
            "<b>Take control.</b> Select an armed unit and press C to drive it from behind: the mouse aims, the left button fires, the right button zooms, WASD moves. A tank takes the most damage from behind. Your army keeps following its orders. C or Esc brings you back. The rule Control: Full RTS turns this off for everyone in the battle.\n\n" +
            "<b>Promotions.</b> A unit that becomes a veteran can take one of two paths, each with its own strength. Pick on the card above the command bar, or let one choice count for the whole type.\n\n" +
            "<b>Abilities.</b> Some units and every hero have abilities: E, F, V and Y, or the buttons. Right-click a button to let the unit use it by itself.\n\n" +
            "<b>Deposits.</b> Volt (blue), Ember (red) and Veil (violet) deposits unlock a special unit and a support power for whoever holds them. Capture them with an engineer.\n\n" +
            "<b>Commanders.</b> A commander gives a bonus from the start. Fighting earns points, and each point buys one of two upgrades.\n\n" +
            "<b>Salvage and houses.</b> Wrecks of heavy vehicles can be picked up by tanks: money for the Alliance, better armor and guns for the Dominion. Infantry can occupy houses, bunkers, towers and ruins with a right click and fire from inside; when it is about to collapse they run out on their own. These cannot be repaired, and everyone gets out when one falls.\n\n" +
            "<b>Bridges.</b> Ctrl and right click makes tanks, artillery and bombers fire at a bridge until it falls. An engineer rebuilds it with a right click. <b>Air patrol:</b> press P and click a place, and aircraft circle there, fight what comes near and rearm by themselves.\n\n" +
            "<b>Last Stand</b> is everyone together against waves from all sides. <b>War Run</b> is seven battles in a row with rewards in between. <b>Soldier</b> is a role in skirmish and multiplayer for someone who would rather fight than build: they drive one unit in a teammate's army.\n\n" +
            "<b>Twists</b> in the rules change a battle: storms, darkness, growing aurite, faster production, faster promotion, heavier fire.";

        // ================================================================== twists
        static readonly Twist[] AllTwists = { Twist.Storms, Twist.LivingAurite, Twist.Darkness, Twist.FastProduction, Twist.QuickPromotion, Twist.HeavyFire };

        static string TwistName(Twist t) => t == Twist.Storms ? "Storms" : t == Twist.LivingAurite ? "Living aurite" : t == Twist.Darkness ? "Darkness"
            : t == Twist.FastProduction ? "Fast production" : t == Twist.QuickPromotion ? "Quick promotion" : t == Twist.HeavyFire ? "Heavy fire" : "None";

        static string TwistHelp(Twist t) => t == Twist.Storms ? "Every few minutes a storm shortens everyone's sight and grounds aircraft."
            : t == Twist.LivingAurite ? "Blue aurite keeps growing and hurts infantry that walk through it."
            : t == Twist.Darkness ? "Nobody sees as far as usual."
            : t == Twist.FastProduction ? "Everything is built much faster."
            : t == Twist.QuickPromotion ? "Units are promoted after fewer kills."
            : "Every weapon does more damage.";
    }
}
