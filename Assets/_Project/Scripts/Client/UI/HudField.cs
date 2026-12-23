using System.Collections.Generic;
using RTS.Sim;
using UnityEngine;
using Terrain = RTS.Sim.Terrain;
using FogMode = RTS.Sim.FogMode;

namespace RTS.Client
{
    /// <summary>The interface for abilities, promotions, commanders, waves and storms, and the view from behind a driven unit.</summary>
    public partial class Hud
    {
        bool _always;           // "do this for every unit of this type from now on"
        static readonly Color Gold = new Color(1f, 0.82f, 0.35f);

        string Key(GameAction a) => Keybinds.KeyName(ClientSettings.Current.Keys.Get(a));

        // ------------------------------------------------------------------ above the selection panel
        /// <summary>One row over the selection panel: take control, then the abilities of the selected units.</summary>
        void DrawAbilityRow(float vh, Player me)
        {
            var pc = _s.Controller;
            var units = pc.SelectedUnits();
            float y = vh - 176, x = 10;
            if (W.Settings.DirectControl && units.Count > 0 && units.Exists(Commands.CanDrive))
            {
                var r = new Rect(x, y - 42, 150, 38); UIKit.Block(r);
                if (UIKit.Btn(r, "<b>Take control</b> <size=10>(" + Key(GameAction.TakeControl) + ")</size>", UIKit.ButtonSmall)) _s.ToggleControl();
                if (r.Contains(Event.current.mousePosition)) _tooltip = "<b>Take control</b>\nDrive this unit yourself from behind it. The mouse aims, W and S drive, A and D steer. Hits in the back of a vehicle do 40% more damage.\nWith several units selected you get the most expensive one.";
                x += 156;
            }
            var ids = pc.AbilitiesOf(units);
            for (int i = 0; i < ids.Count; i++)
            {
                var def = Catalog.Ability(ids[i]);
                float left = float.MaxValue; int ready = 0, have = 0; bool auto = false, dug = false;
                foreach (var u in units)
                {
                    int k = AbilitySystem.IndexOf(u, def.Id);
                    if (k < 0) continue;
                    have++; auto |= u.AutoCast; dug |= u.DugIn && def.Effect == AbilityEffect.DigIn;
                    left = Mathf.Min(left, u.ActiveCooldowns[k]);
                    if (AbilitySystem.Ready(u, k)) ready++;
                }
                var r = new Rect(x, y - 42, 150, 38); UIKit.Block(r);
                bool aiming = pc.Mode == CursorMode.Ability && pc.AbilityId == def.Id;
                string key = i < 4 ? " <size=10>(" + Key(GameAction.Ability1 + i) + ")</size>" : "";
                string state = ready > 0 ? (dug ? "<color=#ffd040>dug in</color>" : have > 1 ? ready + " ready" : "ready") : Mathf.CeilToInt(left) + " s";
                var e = Event.current;
                if (r.Contains(e.mousePosition))
                {
                    _tooltip = "<b>" + def.Name + "</b>  (" + def.Cooldown + " s)\n" + def.Description + "\n<size=11><color=#a0a0a0>Right-click: let units use their abilities by themselves (" + (auto ? "on" : "off") + ")</color></size>";
                    if (e.type == EventType.MouseDown && e.button == 1)
                    {
                        W.Orders.SetAutoCast(pc.Selection, me.Id, !auto);
                        AudioManager.Play2D("click", AudioBus.Ui, 0.6f);
                        e.Use();
                    }
                }
                if (UIKit.Btn(r, "<b>" + def.Name + "</b>" + key + "\n<size=10>" + state + (auto ? "  <color=#80ff80>AUTO</color>" : "") + "</size>", aiming ? UIKit.TabOn : UIKit.ButtonSmall, ready > 0)) pc.BeginAbility(def.Id);
                if (ready == 0) UIKit.ProgressBar(new Rect(r.x + 3, r.yMax - 5, r.width - 6, 3), 1f - left / Mathf.Max(0.1f, def.Cooldown), new Color(0.4f, 0.6f, 0.9f));
                x += 156;
            }
            var champions = units.FindAll(TrickSystem.CanTrain);
            if (champions.Count > 0)
            {
                // The cheapest step first, one champion for each click.
                champions.Sort((a, b) => TrickSystem.TrainCost(a).CompareTo(TrickSystem.TrainCost(b)));
                var c = champions[0]; int cost = TrickSystem.TrainCost(c);
                var r = new Rect(x, y - 42, 150, 38); UIKit.Block(r);
                bool rich = me.Credits >= cost;
                if (r.Contains(Event.current.mousePosition)) _tooltip = "<b>Train " + c.Name + "</b>\nMakes this champion " + (c.Rank == 0 ? "a veteran" : "elite") + " at once: stronger, tougher and faster at shooting. An elite champion also heals in battle." + (champions.Count > 1 ? "\n<size=11><color=#a0a0a0>" + champions.Count + " of the selected champions can be trained. The cheapest goes first.</color></size>" : "");
                if (UIKit.Btn(r, "<b>Train</b>  " + (rich ? "<color=#ffd040>" : "<color=#ff8060>") + UIKit.Money(cost) + "</color>\n<size=10>" + c.Name + ": " + (c.Rank == 0 ? "veteran" : "elite") + "</size>", UIKit.ButtonSmall, rich)) W.Orders.Train(new List<int> { c.Id }, me.Id);
                x += 156;
            }
            DrawPromotion(new Rect(10, y - (x > 10 ? 48 : 4), 0, 0), me, units);
        }

        /// <summary>
        /// Promoted units wait here for their path. The choice is made per unit type, and can be kept for the rest of the
        /// battle, so that a big army does not turn into paperwork.
        /// </summary>
        void DrawPromotion(Rect above, Player me, List<Unit> selected)
        {
            UnitDef type = null; var waiting = new List<int>(); int others = 0;
            foreach (var u in selected) if (u.NeedsPath) { type = u.Def; break; }
            foreach (var u in W.UnitsOf(me.Id))
            {
                if (!u.NeedsPath) continue;
                if (type == null) type = u.Def;
                if (u.Def == type) waiting.Add(u.Id); else others++;
            }
            if (type == null) return;
            var paths = Catalog.PathsOf(type);
            var r = new Rect(above.x, above.y - 88, 560, 84);
            GUI.Box(r, GUIContent.none, UIKit.PanelDark); UIKit.Block(r);
            GUI.Label(new Rect(r.x + 10, r.y + 5, 380, 22), "<color=#ffd060><b>PROMOTED</b></color>  " + (waiting.Count > 1 ? waiting.Count + " x " : "") + type.Name + (others > 0 ? "  <size=11><color=#a0a0a0>+" + others + " more waiting</color></size>" : ""), UIKit.LabelSmall);
            if (UIKit.Btn(new Rect(r.xMax - 168, r.y + 5, 160, 22), _always ? "<color=#ffd040>Always for this type</color>" : "Just this time", UIKit.ButtonSmall)) _always = !_always;
            for (int i = 0; i < 2; i++)
            {
                var p = paths[i]; var a = Catalog.Ability(p.Ability);
                var b = new Rect(r.x + 8 + i * 274, r.y + 32, 270, 46);
                if (UIKit.Btn(b, "<b>" + p.Name + "</b>\n<size=11>" + p.Description + (a != null ? " Later: " + a.Name : "") + "</size>", UIKit.ButtonSmall))
                {
                    W.Orders.ChoosePath(waiting, me.Id, i + 1, _always);
                    AudioManager.Play2D("click", AudioBus.Ui, 0.6f);
                }
                if (b.Contains(Event.current.mousePosition)) _tooltip = "<b>" + p.Name + "</b>\n" + p.Description + (a != null ? "\n\n<b>" + a.Name + "</b>, with the next promotion:\n" + a.Description : "");
            }
        }

        // ------------------------------------------------------------------ commander
        void DrawCommander(Player me)
        {
            var c = Catalog.Commander(me.Commander);
            if (c == null) return;
            var r = new Rect(10, TopH + 8, 186, 44);
            GUI.Box(r, GUIContent.none, UIKit.Panel); UIKit.Block(r);
            int tier = me.CommanderPicks.Count + me.CommanderPoints;
            float from = tier == 0 ? 0 : Catalog.CommanderThresholds[tier - 1];
            float f = tier >= Catalog.CommanderThresholds.Length ? 1f : Mathf.InverseLerp(from, Catalog.CommanderThresholds[tier], me.BattleXp);
            GUI.Label(new Rect(r.x + 6, r.y + 3, r.width - 10, 32), "<size=12><b>" + c.Name + "</b></size>\n<size=11>" + c.Title + "</size>", UIKit.LabelSmall);
            UIKit.ProgressBar(new Rect(r.x + 6, r.yMax - 9, r.width - 12, 5), f, Gold);
            if (r.Contains(Event.current.mousePosition))
            {
                _tooltip = "<b>" + c.Name + "</b>\n" + c.Description + "\n\nBonus: " + (Catalog.Tech(c.Perk)?.Description ?? "none");
                for (int i = 0; i < me.CommanderPicks.Count; i++) _tooltip += "\n- " + c.Tiers[i][me.CommanderPicks[i]].Name;
                _tooltip += "\n<size=11><color=#a0a0a0>Destroy enemies to earn up to three commander points.</color></size>";
            }
            if (me.CommanderPoints <= 0 || me.CommanderPicks.Count >= c.Tiers.Length) return;
            var choice = c.Tiers[me.CommanderPicks.Count];
            var p = new Rect(170, TopH + 8, 470, 112);
            GUI.Box(p, GUIContent.none, UIKit.PanelDark); UIKit.Block(p);
            GUI.Label(new Rect(p.x + 10, p.y + 6, 450, 22), "<color=#ffd060><b>COMMANDER POINT</b></color>  <size=12>Choose one. The other is gone for this battle.</size>", UIKit.LabelSmall);
            for (int i = 0; i < 2; i++)
            {
                var b = new Rect(p.x + 8 + i * 229, p.y + 32, 225, 72);
                if (UIKit.Btn(b, "<b>" + choice[i].Name + "</b>  <size=10><color=#a0c0e0>" + (choice[i].Power.HasValue ? "support power" : "upgrade") + "</color></size>\n<size=11>" + choice[i].Description + "</size>", new GUIStyle(UIKit.ButtonSmall) { wordWrap = true }))
                {
                    W.Orders.PickCommander(me.Id, i);
                    AudioManager.Play2D("promote", AudioBus.Ui, 0.7f);
                }
            }
        }

        // ------------------------------------------------------------------ waves and storms
        void DrawFieldStatus(float vw)
        {
            var st = W.Field.State;
            float y = TopH + 8;
            if (W.Horde.Active)
            {
                float left = st.NextWave - W.Time;
                string text = st.Wave == 0 ? "First wave in  <b><color=#ffd060>" + UIKit.Time(left) + "</color></b>"
                    : "Wave <b>" + st.Wave + "</b> of " + W.Settings.Waves + (st.WaveActive ? "   <b><color=#ff6050>" + st.WaveUnitsLeft + "</color></b> attackers left" : st.Wave < W.Settings.Waves ? "   next in  <b><color=#ffd060>" + UIKit.Time(left) + "</color></b>" : "");
                Pill(vw, ref y, text);
            }
            if (W.Field.Storm) Pill(vw, ref y, "<color=#a0c0ff><b>STORM</b></color>   sight is short for  <b>" + UIKit.Time(st.StormLeft) + "</b>");
            else if (st.StormWarned) Pill(vw, ref y, "<color=#a0c0ff><b>Storm</b></color> in  <b>" + UIKit.Time(st.NextStorm - W.Time) + "</b>");
        }

        static void Pill(float vw, ref float y, string text)
        {
            var r = new Rect(vw * 0.5f - 190, y, 380, 32);
            GUI.Box(r, GUIContent.none, UIKit.PanelDark);
            GUI.Label(r, text, new GUIStyle(UIKit.CenterLabel) { fontSize = 15 });
            y += 36;
        }

        // ------------------------------------------------------------------ driving a unit
        Vector2 Gui(Vector3 world) => _s.Cam.WorldToGui(world) / UIKit.Scale;

        void DrawPilot(float vw, float vh)
        {
            var pilot = _s.Pilot; var u = pilot.Unit;
            var c = new Vector2(vw * 0.5f, vh * 0.5f);
            bool enemy = pilot.AimedAt != null && W.IsEnemy(u.Owner, pilot.AimedAt.Owner), hit = enemy && pilot.CanHit();
            var col = hit ? new Color(1f, 0.3f, 0.2f) : enemy ? new Color(1f, 0.75f, 0.3f) : new Color(0.85f, 1f, 0.85f, 0.9f);

            // the sight: fixed in the middle, with a gap so the target stays visible
            float gap = pilot.Zoomed ? 5f : 8f, len = pilot.Zoomed ? 34f : 14f;
            Tick(c + Vector2.left * (gap + len * 0.5f), len, 2f, col); Tick(c + Vector2.right * (gap + len * 0.5f), len, 2f, col);
            Tick(c + Vector2.up * (gap + len * 0.5f), 2f, len, col); Tick(c, 2f, 2f, col);
            // where the gun points while the turret is still turning
            var gun = Gui(pilot.GunPoint());
            if (Vector2.Distance(gun, c) > 6f && new Rect(0, 0, vw, vh).Contains(gun)) { GUI.color = new Color(1f, 1f, 1f, 0.8f); UIKit.Box(new Rect(gun.x - 7, gun.y - 7, 14, 14), 1.5f); GUI.color = Color.white; }

            // reload of the main gun, under the sight
            WeaponState main = null;
            foreach (var ws in u.Weapons) if (ws.Def != null && (main == null || ws.Def.Damage * ws.Def.Burst > main.Def.Damage * main.Def.Burst)) main = ws;
            if (main != null)
            {
                float f = main.Def.Clip > 0 && main.ClipLeft <= 0 ? main.Reload / Mathf.Max(0.1f, main.Def.ReloadTime) : 1f - main.Cooldown / Mathf.Max(0.05f, main.Def.Cooldown);
                if (f < 0.99f) UIKit.ProgressBar(new Rect(c.x - 34, c.y + 50, 68, 5), f, new Color(1f, 0.8f, 0.35f));
                float dist = Vec2.Distance(u.Pos, Conv.ToSim(pilot.AimPoint)), range = W.Combat.RangeOf(u, main.Def);
                var small = new GUIStyle(UIKit.CenterLabel) { fontSize = 13, normal = { textColor = dist > range ? new Color(1f, 0.65f, 0.45f) : col } };
                UIKit.Fill(new Rect(c.x + 44, c.y - 11, 92, 22), new Color(0, 0, 0, 0.4f));
                UIKit.Shadowed(new Rect(c.x + 48, c.y - 11, 130, 22), dist > range ? "out of range" : dist.ToString("0.0") + " / " + range.ToString("0.0"), new GUIStyle(small) { alignment = TextAnchor.MiddleLeft });
            }
            if (enemy)
            {
                var t = pilot.AimedAt;
                var tr = new Rect(c.x - 90, c.y - 96, 180, 20);
                UIKit.Shadowed(tr, t.Name + (hit && pilot.BehindTarget() ? "  <color=#ffd040>WEAK SPOT</color>" : ""), new GUIStyle(UIKit.CenterLabel) { fontSize = 13 });
                UIKit.ProgressBar(new Rect(c.x - 60, c.y - 74, 120, 6), t.HpRatio, t.HpRatio > 0.6f ? new Color(0.3f, 0.9f, 0.3f) : t.HpRatio > 0.3f ? Color.yellow : Color.red);
            }

            // the unit
            var p = new Rect(vw * 0.5f - 330, vh - 104, 660, 94);
            GUI.Box(p, GUIContent.none, UIKit.PanelDark);
            GUI.Label(new Rect(p.x + 14, p.y + 8, 250, 24), "<b>" + u.Name + "</b>" + (u.Rank == 2 ? "  <color=#ffd040>Elite</color>" : u.Rank == 1 ? "  Veteran" : "") + (u.PathDef != null ? "  <size=12>" + u.PathDef.Name + "</size>" : ""), UIKit.LabelSmall);
            UIKit.ProgressBar(new Rect(p.x + 14, p.y + 34, 230, 14), u.HpRatio, u.HpRatio > 0.6f ? new Color(0.3f, 0.9f, 0.3f) : u.HpRatio > 0.3f ? Color.yellow : Color.red);
            GUI.Label(new Rect(p.x + 14, p.y + 50, 240, 20), "<size=12>" + Mathf.CeilToInt(u.Hp) + " / " + Mathf.CeilToInt(u.MaxHp) + (u.Def.Ammo > 0 ? "    Ammo " + u.Ammo + "/" + u.Def.Ammo : "") + (u.Salvage > 0 ? "    Salvage " + u.Salvage : "") + (u.DugIn ? "    <color=#ffd040>Dug in</color>" : "") + (u.Disabled ? "    <color=#80a0ff>EMP</color>" : "") + "</size>", UIKit.LabelSmall);
            int n = Mathf.Min(4, AbilitySystem.CountOf(u));
            for (int i = 0; i < n; i++)
            {
                var def = AbilitySystem.Get(u, i);
                var b = new Rect(p.x + 256 + i * 98, p.y + 10, 94, 50);
                bool ready = AbilitySystem.Ready(u, i);
                UIKit.Fill(b, ready ? new Color(0.25f, 0.22f, 0.12f, 0.9f) : new Color(0.1f, 0.1f, 0.1f, 0.9f));
                GUI.Label(b, "<size=11><b>" + def.Name + "</b></size>\n<size=14><color=" + (ready ? "#ffd040>" + Key(GameAction.Ability1 + i) : "#909090>" + Mathf.CeilToInt(u.ActiveCooldowns[i]) + " s") + "</color></size>", UIKit.CenterLabel);
                if (!ready) UIKit.ProgressBar(new Rect(b.x + 3, b.yMax - 6, b.width - 6, 4), 1f - u.ActiveCooldowns[i] / Mathf.Max(0.1f, def.Cooldown), new Color(0.4f, 0.6f, 0.9f));
            }
            bool foot = u.Def.Category == UnitCategory.Infantry || u.IsAir;
            GUI.Label(new Rect(p.x + 14, p.yMax - 24, p.width - 28, 20), "<size=11><color=#a8a8a8>WASD " + (foot ? "move" : "drive and steer") + "    Left mouse fire    Right mouse zoom" + (_s.AsSoldier ? "" : "    " + Key(GameAction.TakeControl) + " or Esc back to command") + "</color></size>", UIKit.LabelSmall);
            if (Time.unscaledTime < pilot.DeniedUntil) UIKit.Shadowed(new Rect(c.x - 150, c.y + 62, 300, 24), "Not possible right now", new GUIStyle(UIKit.CenterLabel) { fontSize = 14, normal = { textColor = new Color(1f, 0.7f, 0.4f) } });
            if (u.NeedsPath) DrawPilotPromotion(new Rect(p.x, p.y - 62, p.width, 54), u);
        }

        /// <summary>The mouse is busy aiming, so the path is chosen with a number key here.</summary>
        void DrawPilotPromotion(Rect r, Unit u)
        {
            var paths = Catalog.PathsOf(u.Def);
            GUI.Box(r, GUIContent.none, UIKit.PanelDark);
            GUI.Label(new Rect(r.x + 12, r.y + 6, 130, 44), "<color=#ffd060><b>PROMOTED</b></color>\n<size=11>Press 1 or 2</size>", UIKit.LabelSmall);
            for (int i = 0; i < 2; i++)
            {
                var a = Catalog.Ability(paths[i].Ability);
                GUI.Label(new Rect(r.x + 140 + i * 260, r.y + 6, 254, 44), "<b><color=#ffd040>" + (i + 1) + "</color>  " + paths[i].Name + "</b>\n<size=11>" + paths[i].Description + (a != null ? " Later: " + a.Name : "") + "</size>", UIKit.LabelSmall);
            }
        }

        static void Tick(Vector2 c, float w, float h, Color col)
        {
            UIKit.Fill(new Rect(c.x - w * 0.5f - 1, c.y - h * 0.5f - 1, w + 2, h + 2), new Color(0, 0, 0, 0.8f));
            UIKit.Fill(new Rect(c.x - w * 0.5f, c.y - h * 0.5f, w, h), col);
        }

        void DrawCornerMap(float vw)
        {
            var r = new Rect(vw - 262, TopH + 10, 252, 252);
            GUI.Box(r, GUIContent.none, UIKit.Panel); UIKit.Block(r);
            _s.Minimap.Draw(new Rect(r.x + 6, r.y + 6, 240, 240), UIKit.Scale);
        }

        /// <summary>A soldier who was lost picks what to come back as.</summary>
        void DrawSoldierWait(float vw, float vh, Player me)
        {
            if (me.Defeated || _s.Ended) return;
            var r = new Rect(vw * 0.5f - 330, vh * 0.5f - 90, 660, 180);
            GUI.Box(r, GUIContent.none, UIKit.Panel); UIKit.Block(r);
            GUI.Label(new Rect(r.x, r.y + 12, r.width, 28), W.GetUnit(me.SoldierUnit) != null ? "<b>Taking control...</b>" : "<b>Back in the fight in " + Mathf.CeilToInt(Mathf.Max(0, me.RespawnTimer)) + " s</b>", UIKit.CenterLabel);
            var kits = SoldierSystem.Kits(me.Faction);
            for (int i = 0; i < kits.Length; i++)
            {
                var k = Catalog.Unit(kits[i]);
                var b = new Rect(r.x + 14 + i * 212, r.y + 50, 208, 114);
                if (UIKit.Btn(b, "", i == me.SoldierKit ? UIKit.TabOn : UIKit.Button)) W.Orders.ChooseKit(me.Id, i);
                var icon = IconCache.Get(k.Id, me.ColorIndex % 7);
                if (icon != null) GUI.DrawTexture(new Rect(b.x + 8, b.y + 8, 64, 64), icon, ScaleMode.ScaleAndCrop);
                GUI.Label(new Rect(b.x + 80, b.y + 8, 124, 64), "<b>" + k.Name + "</b>\n<size=11>Health " + k.Health + "\nSpeed " + k.Speed.ToString("0.0") + "</size>", UIKit.LabelSmall);
                GUI.Label(new Rect(b.x + 8, b.y + 74, 194, 38), "<size=11>" + k.Description + "</size>", UIKit.LabelSmall);
            }
        }
    }
}
