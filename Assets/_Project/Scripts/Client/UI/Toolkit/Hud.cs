using System.Collections.Generic;
using RTS.Sim;
using UnityEngine;
using UnityEngine.UIElements;

namespace RTS.Client
{
    /// <summary>
    /// The battle screen: top bar, commander and support powers on the left, sidebar on the right, selection at the
    /// bottom, news in the middle. The elements are made once and Update writes the state of the battle into them.
    /// The sidebar is in HudSidebar, the selection in HudSelection, spectators and driving a unit in HudField.
    /// </summary>
    public partial class Hud
    {
        readonly GameSession _s;
        public System.Action OnMenu;

        readonly VisualElement _screen, _command, _spectator, _pilotView;
        bool _shown;

        public Hud(GameSession s)
        {
            _s = s; _credits = s.Me?.Credits ?? 0;
            _screen = Ui.Box(UiRoot.Root, "screen");
            _pilotView = Ui.Box(_screen, "sight");
            _command = Ui.Box(_screen, "sight");
            _spectator = Ui.Box(_screen, "spec panel", true);
            BuildTop(); BuildLeft(); BuildNews();
            BuildSidebar(); BuildSelection(); BuildSpectator(); BuildPilot();
            BuildOverlay();
            _screen.Show(false);
        }

        World W => _s.W;
        Player Me => _s.Me;

        public void Destroy() { _screen.RemoveFromHierarchy(); if (Ui.TipOwner != null) { Ui.TipOwner = null; Ui.TipText = null; } }

        static string Key(GameAction a) => Keybinds.KeyName(ClientSettings.Current.Keys.Get(a));

        /// <summary>Called once a frame. Behind a menu it stays in view but does not react.</summary>
        public void Update(bool visible, bool input)
        {
            _screen.Show(visible);
            _shown = visible;
            if (!visible) return;
            var me = Me;
            bool cinema = W.Cinematic, pilot = !cinema && _s.Pilot.Active, soldier = !cinema && !pilot && _s.AsSoldier;
            bool command = !cinema && !pilot && !soldier && !_s.Spectator && me != null;
            _screen.Is("cinema", cinema);
            _barTop.Show(cinema); _barBottom.Show(cinema); _skip.Show(cinema);
            if (_top.Show(!cinema)) UpdateTop(me, command);
            if (_command.Show(command)) { UpdateSidebar(me, input); UpdateSelection(me); }
            if (_left.Show(!cinema)) UpdateLeft(me, command);
            if (_spectator.Show(!cinema && _s.Spectator && !_s.Demo)) UpdateSpectator(input);
            if (_pilotView.Show(pilot || soldier)) UpdatePilot(me, pilot, input);
            if (_news.Show(!cinema)) UpdateNews();
            UpdateOverlay(!cinema && !pilot && input);
        }

        // ------------------------------------------------------------------ top bar
        VisualElement _top, _money, _speed;
        Label _creditsText, _storage, _powerText, _title, _clock, _speedText, _fps;
        Meter _power; VisualElement _powerMark;
        UiButton _objectivesButton, _menuButton;
        float _credits, _fpsAt;

        void BuildTop()
        {
            _top = Ui.Box(_screen, "top panel row", true);
            _money = Ui.Box(_top, "row");
            Ui.Icon(_money, "coins", "accent").style.width = 28;
            _creditsText = Ui.Text(_money, "credits bold");
            _storage = Ui.Text(_money, "storage dim one");
            var p = Ui.Box(_money, "row", true);
            Ui.Icon(p, "power");
            _power = Ui.Meter(p, "power");
            _powerMark = Ui.Box(_power, "meter-mark");
            _powerText = Ui.Text(p, "power-text semi one");
            p.WithTip(() => new Tip { Title = "Power", Text = "Produced " + Me.PowerProduced + ", used " + Me.PowerConsumed + ". The white mark shows what is used.\nToo little power slows production and switches off radar and powered defenses." });
            _title = Ui.Text(_top, "title dim one");
            _clock = Ui.Text(_top, "clock semi one");
            _speed = Ui.Box(_top, "row speed");
            Ui.Button(_speed, "bold", () => _s.StepSpeed(-1), "-");
            _speedText = Ui.Text(_speed, "speed-text dim one");
            Ui.Button(_speed, "bold", () => _s.StepSpeed(1), "+");
            _objectivesButton = Ui.Button(_top, "wide semi", () => _s.ShowObjectives = !_s.ShowObjectives, "Objectives");
            _menuButton = Ui.Button(_top, "wide semi", () => OnMenu?.Invoke(), "Menu");
            _fps = Ui.Text(_top, "clock dim one");
        }

        void UpdateTop(Player me, bool command)
        {
            bool own = me != null && !_s.Spectator;
            if (_money.Show(own))
            {
                _credits = Mathf.MoveTowards(_credits, me.Credits, Mathf.Max(20f, Mathf.Abs(me.Credits - _credits) * 4f) * Time.unscaledDeltaTime);
                bool full = me.StorageCap > 0 && me.Credits >= me.StorageCap - 1;
                _creditsText.Set(Mathf.FloorToInt(_credits).ToString("N0")); _creditsText.Is("full", full);
                _storage.Set(full ? "<color=#ff8040>storage full</color>" : "of " + Mathf.FloorToInt(me.StorageCap).ToString("N0"));
                float max = Mathf.Max(1, Mathf.Max(me.PowerProduced, me.PowerConsumed));
                _power.Value = me.PowerProduced / max;
                _powerMark.style.left = Length.Percent(Mathf.Min(99f, Mathf.Round(me.PowerConsumed / max * 100f)));
                _powerText.Set(me.PowerConsumed + " / " + me.PowerProduced);
                _money.Is("low", me.LowPower);
            }
            _title.Set(!own ? (_s.Playback != null ? "Replay" : "Watching") : _s.Mission != null ? _s.Mission.Title : _s.Skirmish != null ? MapLibrary.Find(_s.Skirmish.MapId)?.Name ?? "Skirmish" : "");
            _clock.Set(UIKit.Time(W.Time));
            if (_speed.Show(_s.Mission == null && !_s.Demo && _s.Net == null && !_s.Spectator)) _speedText.Set(_s.Speed.ToString("0.##") + "x");
            _objectivesButton.Show(_s.Mission != null); _objectivesButton.On = _s.ShowObjectives;
            _menuButton.Show(!command);
            if (_fps.Show(ClientSettings.Current.ShowFps) && Time.unscaledTime > _fpsAt) { _fpsAt = Time.unscaledTime + 0.25f; _fps.Set(Mathf.RoundToInt(1f / Mathf.Max(0.001f, Time.smoothDeltaTime)) + " fps"); }
        }

        // ------------------------------------------------------------------ left: commander, support powers, objectives
        class SupportButton : UiButton
        {
            public SupportPowerKind Kind;
            public Label Name, State; public Meter Charge;
        }

        class PickButton : UiButton { public Label Title, Text; }

        VisualElement _left, _commander, _pick, _objectives;
        Label _commanderText; Meter _commanderXp;
        readonly PickButton[] _picks = new PickButton[2];
        Pool<SupportButton> _supports; Pool<Label> _objectiveLines;

        void BuildLeft()
        {
            _left = Ui.Box(_screen, "left");
            _commander = Ui.Box(_left, "commander panel", true);
            _commanderText = Ui.Text(_commander, "");
            _commanderXp = Ui.Meter(_commander);
            _commander.WithTip(CommanderTip);
            _pick = Ui.Box(_left, "pick panel", true);
            Ui.Text(_pick, "", "<color=#ffb43c><b>COMMANDER POINT</b></color>   Choose one. The other is gone for this battle.");
            var row = Ui.Box(_pick, "row");
            row.style.alignItems = Align.Stretch;
            for (int i = 0; i < 2; i++)
            {
                int k = i;
                _picks[i] = PickOne(row, () => { W.Orders.PickCommander(Me.Id, k); AudioManager.Play2D("promote", AudioBus.Ui, 0.7f); });
            }
            var powers = Ui.Box(_left, "");
            _supports = new Pool<SupportButton>(_ =>
            {
                var b = Ui.Add(powers, new SupportButton(), "btn support panel row");
                b.Icon = Ui.Icon(b, "flag");
                var t = Ui.Box(b, "grow");
                b.Name = Ui.Text(t, "semi one"); b.Name.style.unityTextAlign = TextAnchor.MiddleLeft;
                b.State = Ui.Text(t, "state dim one"); b.State.style.unityTextAlign = TextAnchor.MiddleLeft;
                b.Charge = Ui.Meter(t);
                b.Left = () => { if (Me.PowerReady[(int)b.Kind]) _s.Controller.BeginPower(b.Kind); };
                b.WithTip(() => { var d = SupportPowerSystem.Def(b.Kind); return new Tip { Title = d.Name, Text = d.Description }; });
                return b;
            });
            _objectives = Ui.Box(_left, "objectives panel", true);
            Ui.Text(_objectives, "bold", "OBJECTIVES");
            _objectiveLines = new Pool<Label>(_ => Ui.Text(_objectives, ""));
        }

        static PickButton PickOne(VisualElement parent, System.Action act)
        {
            var b = Ui.Add(parent, new PickButton { Left = act }, "btn pick-btn");
            b.Title = Ui.Text(b, "semi"); b.Text = Ui.Text(b, "dim");
            b.Title.style.unityTextAlign = b.Text.style.unityTextAlign = TextAnchor.UpperLeft;
            return b;
        }

        Tip CommanderTip()
        {
            var c = Catalog.Commander(Me?.Commander);
            if (c == null) return default;
            string text = c.Description + "\n\nBonus: " + (Catalog.Tech(c.Perk)?.Description ?? "none");
            for (int i = 0; i < Me.CommanderPicks.Count; i++) text += "\n- " + c.Tiers[i][Me.CommanderPicks[i]].Name;
            return new Tip { Title = c.Name, Text = text + "\n<color=#93a0ab>Destroy enemies to earn up to three commander points.</color>" };
        }

        static string PowerIcon(SupportPowerKind k)
        {
            string n = k.ToString();
            return n.Contains("Repair") ? "repair" : n.Contains("Paradrop") || n.Contains("Drop") ? "infantry" : n.Contains("Strike") || n.Contains("strike") ? "aircraft"
                : n.Contains("Reveal") || n.Contains("Recon") || n.Contains("Scan") ? "target" : n.Contains("Storm") || n.Contains("Surge") || n.Contains("Emp") ? "storm" : n.Contains("Shroud") || n.Contains("Shield") ? "shield" : "flag";
        }

        void UpdateLeft(Player me, bool command)
        {
            var c = command ? Catalog.Commander(me.Commander) : null;
            if (_commander.Show(c != null))
            {
                int tier = me.CommanderPicks.Count + me.CommanderPoints;
                float from = tier == 0 ? 0 : Catalog.CommanderThresholds[tier - 1];
                _commanderXp.Value = tier >= Catalog.CommanderThresholds.Length ? 1f : Mathf.InverseLerp(from, Catalog.CommanderThresholds[tier], me.BattleXp);
                _commanderText.Set("<b>" + c.Name + "</b>   <color=#93a0ab>" + c.Title + "</color>");
            }
            if (_pick.Show(c != null && me.CommanderPoints > 0 && me.CommanderPicks.Count < c.Tiers.Length))
            {
                var choice = c.Tiers[me.CommanderPicks.Count];
                for (int i = 0; i < 2; i++)
                {
                    _picks[i].Title.Set(choice[i].Name + "  <color=#8fb8e8><size=13>" + (choice[i].Power.HasValue ? "support power" : "upgrade") + "</size></color>");
                    _picks[i].Text.Set(choice[i].Description);
                }
            }
            int n = 0;
            if (command)
                for (int k = 0; k < me.PowerOwned.Length; k++)
                {
                    if (!me.PowerOwned[k]) continue;
                    var b = _supports[n++]; var kind = (SupportPowerKind)k; var def = SupportPowerSystem.Def(kind);
                    if (b.Kind != kind || b.Name.text.Length == 0) { b.Kind = kind; b.Icon.style.backgroundImage = Ui.IconTexture(PowerIcon(kind)); }
                    bool ready = me.PowerReady[k]; float f = W.Powers.ChargeFraction(me, kind);
                    b.Is("ready", ready);
                    b.Name.Set(def.Name); b.State.Set(ready ? "Ready" : UIKit.Time(def.ChargeTime * (1 - f))); b.Charge.Value = f;
                }
            _supports.Trim(n);

            var m = W.Mission; n = 0;
            if (m != null && _s.ShowObjectives)
                foreach (var o in m.Objectives)
                {
                    if (o.State == ObjectiveState.Hidden) continue;
                    string mark = o.State == ObjectiveState.Completed ? "<color=#7ddc6b>Done</color>   " : o.State == ObjectiveState.Failed ? "<color=#ff6050>Failed</color>   " : "<color=#ffb43c>></color>   ";
                    _objectiveLines[n++].Set(mark + (o.Primary ? "" : "<color=#93a0ab>Optional:</color> ") + o.Text);
                }
            _objectiveLines.Trim(n);
            _objectives.Show(n > 0);
        }

        // ------------------------------------------------------------------ middle: countdowns, storms, messages
        VisualElement _news;
        Pool<Label> _pills, _messages;

        void BuildNews()
        {
            _news = Ui.Box(_screen, "news");
            var top = Ui.Box(_news, ""); top.style.alignItems = Align.Center;
            var list = Ui.Box(_news, ""); list.style.alignItems = Align.Center;
            _pills = new Pool<Label>(_ => { var l = Ui.Text(top, "pill panel semi"); l.style.unityTextAlign = TextAnchor.MiddleCenter; return l; });
            _messages = new Pool<Label>(_ => Ui.Text(list, "message"));
        }

        void UpdateNews()
        {
            int n = 0;
            if (W.Mission != null)
                foreach (var c in W.Mission.Countdowns)
                {
                    float left = c.EndTime - W.Time;
                    if (c.Visible && left >= -2) _pills[n++].Set(c.Label + "   <color=" + (left < 30 ? "#ff6050>" : "#ffb43c>") + UIKit.Time(left) + "</color>");
                }
            if (!_s.Demo)
            {
                var st = W.Field.State;
                if (W.Horde.Active)
                {
                    string next = "<color=#ffb43c>" + UIKit.Time(st.NextWave - W.Time) + "</color>";
                    _pills[n++].Set(st.Wave == 0 ? "First wave in   " + next
                        : "Wave " + st.Wave + " of " + W.Settings.Waves + (st.WaveActive ? "   <color=#ff6050>" + st.WaveUnitsLeft + "</color> attackers left" : st.Wave < W.Settings.Waves ? "   next in   " + next : ""));
                }
                if (W.Field.Storm) _pills[n++].Set("<color=#a0c0ff>STORM</color>   sight is short for   " + UIKit.Time(st.StormLeft));
                else if (st.StormWarned) _pills[n++].Set("<color=#a0c0ff>Storm</color> in   " + UIKit.Time(st.NextStorm - W.Time));
            }
            _pills.Trim(n);

            n = 0;
            foreach (var m in _s.Messages)
            {
                var l = _messages[n++];
                float a = Mathf.Clamp01(Mathf.Min(m.Duration - (_s.SessionTime - m.Time), (_s.SessionTime - m.Time) * 6f + 0.2f));
                l.Set(string.IsNullOrEmpty(m.Speaker) ? m.Text : "<b>" + m.Speaker + ":</b> " + m.Text);
                l.style.opacity = a; l.style.color = m.Color; l.style.borderLeftColor = m.Color;
            }
            _messages.Trim(n);
        }

        // ------------------------------------------------------------------ over everything: subtitle, drag box, cursor, tooltip
        VisualElement _barTop, _barBottom, _box, _cursor, _tip, _subtitle;
        Label _skip, _subtitleText, _cursorText, _tipTitle, _tipText, _tipHitText;
        HitIcons _cursorHits, _tipHits; VisualElement _tipHitRow;

        void BuildOverlay()
        {
            _barTop = Ui.Box(_screen, "bar-top"); _barBottom = Ui.Box(_screen, "bar-bottom");
            _skip = Ui.Text(_screen, "skip", "Esc to skip");
            _subtitle = Ui.Box(_screen, "subtitle");
            _subtitleText = Ui.Text(_subtitle, "subtitle-in panel");
            _box = Ui.Box(_screen, "boxsel");
            _cursor = Ui.Box(_screen, "cursor");
            _cursorText = Ui.Text(_cursor, "semi one"); _cursorHits = Ui.Add(_cursor, new HitIcons(), "");
            _tip = Ui.Box(_screen, "tip");
            _tipTitle = Ui.Text(_tip, "tip-title bold");
            _tipHitRow = Ui.Box(_tip, "tip-hits"); _tipHits = Ui.Add(_tipHitRow, new HitIcons(), ""); _tipHitText = Ui.Text(_tipHitRow, "semi");
            _tipText = Ui.Text(_tip, "");
        }

        void UpdateOverlay(bool commanding)
        {
            var s = _s.Subtitle;
            if (_subtitle.Show(s != null && ClientSettings.Current.Subtitles)) _subtitleText.Set((string.IsNullOrEmpty(s.Speaker) ? "" : "<color=#ffb43c><b>" + s.Speaker.ToUpper() + "</b></color>\n") + s.Text);

            var pc = _s.Controller; var m = UiRoot.Mouse;
            bool drag = commanding && pc.Dragging;
            var from = drag ? pc.DragStart / UIKit.Scale : m;
            if (_box.Show(drag && Vector2.Distance(from, m) >= 6f / UIKit.Scale))
            {
                _box.style.left = Mathf.Min(from.x, m.x); _box.style.top = Mathf.Min(from.y, m.y);
                _box.style.width = Mathf.Abs(from.x - m.x); _box.style.height = Mathf.Abs(from.y - m.y);
            }

            // What a click would do, or the name of the unit under the mouse and what it can attack.
            bool label = commanding && !drag && !InputState.OverUI, order = label && !string.IsNullOrEmpty(pc.CursorLabel);
            var over = label ? pc.Hover : null;
            if (over is Building plain && AttackInfo.Of(_s.LooksAs(plain)) == Attacks.None) over = null;
            if (_cursor.Show(order || over != null))
            {
                _cursorText.Set(over == null ? pc.CursorLabel : order ? pc.CursorLabel + "   <color=#e9eef2>" + _s.NameOf(over) + "</color>" : _s.NameOf(over));
                _cursorText.style.color = order ? pc.CursorColor : new Color(0.91f, 0.93f, 0.95f);
                _cursorHits.Value = over == null ? Attacks.None : Shown(over);
                Place(_cursor, m + new Vector2(20, 18), 0);
            }

            var owner = Ui.TipOwner;
            if (owner != null && !owner.Shown()) { Ui.TipOwner = owner = null; Ui.TipText = null; }
            var t = owner != null ? Ui.TipText() : default;
            if (_tip.Show(!string.IsNullOrEmpty(t.Title)))
            {
                _tipTitle.Set(t.Title); _tipText.Set(t.Text ?? "");
                if (_tipHitRow.Show(t.Attacks != Attacks.None)) { _tipHits.Value = t.Attacks; _tipHitText.Set(AttackInfo.Words(t.Attacks)); }
                Place(_tip, m, 16);
                // Beside the sidebar and above the selection, so that it never covers what the mouse is about to press.
                if (_side.Contains(owner)) _tip.style.left = _side.worldBound.xMin - _tip.resolvedStyle.width - 8;
                else if (_bottom.Contains(owner)) _tip.style.top = Mathf.Max(4, (_sel.Contains(owner) ? _sel : owner).worldBound.yMin - _tip.resolvedStyle.height - 8);
            }
        }

        Attacks Shown(Entity e) => e is Building b ? AttackInfo.Of(_s.LooksAs(b)) : AttackInfo.Of(((Unit)e).Def);

        /// <summary>Next to the mouse and inside the screen: to the left of it when gap is given, as the sidebar is on the right.</summary>
        static void Place(VisualElement e, Vector2 at, float gap)
        {
            float w = e.resolvedStyle.width, h = e.resolvedStyle.height;
            if (float.IsNaN(w)) w = 0; if (float.IsNaN(h)) h = 0;
            float x = gap > 0 && at.x > UiRoot.Width * 0.5f ? at.x - w - gap : at.x + gap;
            e.style.left = Mathf.Clamp(x, 4, Mathf.Max(4, UiRoot.Width - w - 4));
            e.style.top = Mathf.Clamp(at.y + (gap > 0 ? 10 : 0), 4, Mathf.Max(4, UiRoot.Height - h - 4));
        }
    }
}
