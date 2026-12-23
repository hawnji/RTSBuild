using System.Collections.Generic;
using RTS.Sim;
using UnityEngine;
using UnityEngine.UIElements;

namespace RTS.Client
{
    /// <summary>The panel for spectators and replays, and the view from behind a driven unit.</summary>
    public partial class Hud
    {
        // ------------------------------------------------------------------ spectators and replays
        struct SideStats { public int Units, Harvesters, Structures; public float Army; }
        readonly Dictionary<int, SideStats> _sides = new Dictionary<int, SideStats>();
        float _sidesAt = -1f;

        MapView _specMap;
        UiButton _specPause, _specFollow, _specView;
        readonly UiButton[] _specSpeeds = new UiButton[4];
        static readonly float[] Speeds = { 1f, 2f, 4f, 8f };
        VisualElement _specReplay; Meter _specTime; Label _specTimeText;
        Pool<UiButton> _specPlayers;
        readonly List<Player> _specList = new List<Player>();

        void BuildSpectator()
        {
            _specMap = Ui.Add(_spectator, new MapView(_s.Minimap), "");
            var r = Ui.Box(_spectator, "spec-row");
            _specPause = Ui.Button(r, "semi", () => _s.Paused = !_s.Paused, "Pause");
            for (int i = 0; i < 4; i++) { float v = Speeds[i]; _specSpeeds[i] = Ui.Button(r, "semi", () => { _s.Speed = v; _s.Paused = false; }, v + "x"); }
            r = Ui.Box(_spectator, "spec-row");
            _specFollow = Ui.Button(r, "semi", () => _s.FollowAction = !_s.FollowAction, "Camera follows the fighting");
            _specReplay = Ui.Box(_spectator, "");
            r = Ui.Box(_specReplay, "spec-row");
            _specView = Ui.Button(r, "semi", () => _s.CycleView(), "");
            _specTime = Ui.Meter(_specReplay); _specTime.style.marginTop = 10;
            _specTimeText = Ui.Text(_specReplay, "dim");
            _specPlayers = new Pool<UiButton>(i =>
            {
                var b = Ui.Add(_spectator, new UiButton { Left = () => { _s.FollowAction = false; _s.Cam.LookAt(BaseCenter(_specList[i])); } }, "player");
                b.Label = Ui.Text(b, "");
                return b.WithTip(() => new Tip { Title = _specList[i].Name, Text = "Click to look at this base." });
            });
        }

        /// <summary>Army and base totals, refreshed twice a second.</summary>
        void CountSides()
        {
            if (Time.unscaledTime - _sidesAt < 0.5f) return;
            _sidesAt = Time.unscaledTime;
            _sides.Clear();
            foreach (var u in W.Units)
            {
                if (u.Dead) continue;
                _sides.TryGetValue(u.Owner, out var s);
                if (u.Def.Has(UnitAbility.Harvester)) s.Harvesters++;
                else { s.Units++; if (u.IsArmed) s.Army += u.Def.Cost; }
                _sides[u.Owner] = s;
            }
            foreach (var b in W.Buildings)
            {
                if (b.Dead || b.IsWallLike) continue;
                _sides.TryGetValue(b.Owner, out var s); s.Structures++; _sides[b.Owner] = s;
            }
        }

        void UpdateSpectator(bool input)
        {
            _specMap.Update(input);
            CountSides();
            _specPause.Label.Set(_s.Paused ? "Resume" : "Pause"); _specPause.On = _s.Paused;
            for (int i = 0; i < 4; i++) _specSpeeds[i].On = !_s.Paused && Mathf.Approximately(_s.Speed, Speeds[i]);
            _specFollow.On = _s.FollowAction;
            var play = _s.Playback;
            if (_specReplay.Show(play != null))
            {
                bool fog = W.Fog.Enabled; var eyes = W.GetPlayer(_s.ViewPlayer);
                _specView.Off = !fog; _specView.On = eyes != null;
                _specView.Label.Set(!fog ? "View: everything (no fog in this battle)" : eyes == null ? "View: everything" : "View: what " + eyes.Name + " saw");
                _specTime.Value = W.Tick / Mathf.Max(1f, play.Replay.EndTick); _specTime.Color = UIKit.Accent;
                _specTimeText.Set(UIKit.Time(W.Time) + " of " + UIKit.Time(play.Replay.Seconds));
            }
            _specList.Clear();
            foreach (var p in W.Players)
            {
                if (p.IsNeutral) continue;
                var b = _specPlayers[_specList.Count]; _specList.Add(p);
                _sides.TryGetValue(p.Id, out var n);
                b.style.borderLeftColor = Palette.ForPlayer(p);
                b.Label.Set("<b>" + p.Name + "</b>   " + (p.Defeated ? "<color=#ff6060>defeated</color>" : "<color=#93a0ab>Team " + (p.Team + 1) + "</color>") + "\n<size=14><color=#93a0ab>"
                    + (p.IsAI ? "Intelligence " + p.Difficulty + ", building " + p.BuildDifficulty : "Commanded by a person") + "</color>\n"
                    + UIKit.Money(p.Credits) + "    Army " + n.Units + " (" + UIKit.Money(n.Army) + ")    Base " + n.Structures + "    Kills " + (p.Stats.UnitsKilled + p.Stats.BuildingsKilled) + "</size>");
            }
            _specPlayers.Trim(_specList.Count);
        }

        Vec2 BaseCenter(Player p)
        {
            foreach (var b in W.BuildingsOf(p.Id)) return b.Center;
            foreach (var u in W.UnitsOf(p.Id)) return u.Pos;
            return p.StartCell.Center;
        }

        // ------------------------------------------------------------------ driving a unit
        class PilotAbility : VisualElement { public Label Text; public Meter Cooldown; }
        class Kit : UiButton { public VisualElement Picture; public Label Text; }

        MapView _corner; VisualElement _drivePanel, _sight, _target, _pilotPromo, _wait;
        Label _range, _targetName, _denied, _pilotName, _pilotInfo, _pilotHelp, _waitTitle;
        Meter _reload, _targetHp, _pilotHp;
        HitIcons _pilotHits;
        readonly Label[] _pilotPaths = new Label[2];
        Pool<PilotAbility> _pilotAbilities; Pool<Kit> _kits;
        Vector2? _gun; Color _sightColor; bool _zoomed;

        void BuildPilot()
        {
            var corner = Ui.Box(_pilotView, "corner panel", true);
            _corner = Ui.Add(corner, new MapView(_s.Minimap), "");
            _drivePanel = Ui.Box(_pilotView, "sight");
            _sight = Ui.Box(_drivePanel, "sight");
            _sight.generateVisualContent += PaintSight;
            _range = Ui.Text(_drivePanel, "sight-range semi one");
            _reload = Ui.Meter(_drivePanel, "sight-reload");
            _target = Ui.Box(_drivePanel, "sight-target");
            _targetName = Ui.Text(_target, "semi one"); _targetHp = Ui.Meter(_target);
            _denied = Ui.Text(_drivePanel, "sight-denied semi", "Not possible right now");

            var p = Ui.Box(_drivePanel, "pilot");
            _pilotPromo = Ui.Box(p, "pilot-promo panel row");
            var t = Ui.Text(_pilotPromo, "", "<color=#ffb43c><b>PROMOTED</b></color>\nPress 1 or 2"); t.style.flexGrow = 0; t.style.flexBasis = 110;
            for (int i = 0; i < 2; i++) _pilotPaths[i] = Ui.Text(_pilotPromo, "");
            var inner = Ui.Box(p, "pilot-in panel");
            var row = Ui.Box(inner, "row");
            var unit = Ui.Box(row, "pilot-unit");
            var name = Ui.Box(unit, "row");
            _pilotName = Ui.Text(name, "head-title bold one"); _pilotHits = Ui.Add(name, new HitIcons(), ""); _pilotHits.style.marginLeft = 10;
            _pilotHp = Ui.Meter(unit); _pilotInfo = Ui.Text(unit, "one");
            _pilotAbilities = new Pool<PilotAbility>(_ =>
            {
                var a = Ui.Add(row, new PilotAbility { pickingMode = PickingMode.Ignore }, "pilot-ability");
                a.Text = Ui.Text(a, ""); a.Cooldown = Ui.Meter(a);
                return a;
            });
            _pilotHelp = Ui.Text(inner, "dim");

            // A soldier who was lost picks what to come back as.
            _wait = Ui.Box(_pilotView, "wait panel", true);
            _waitTitle = Ui.Text(_wait, "head-title bold");
            var kits = Ui.Box(_wait, "row"); kits.style.alignItems = Align.Stretch; kits.style.alignSelf = Align.Stretch;
            _kits = new Pool<Kit>(i =>
            {
                var k = Ui.Add(kits, new Kit { Left = () => W.Orders.ChooseKit(Me.Id, i) }, "btn kit");
                k.Picture = Ui.Box(k, "pic"); k.Text = Ui.Text(k, "");
                return k;
            });
        }

        void UpdatePilot(Player me, bool driving, bool input)
        {
            _corner.Update(input);
            _drivePanel.Show(driving);
            if (driving) { _wait.Show(false); UpdateDriving(); return; }
            if (!_wait.Show(me != null && !me.Defeated && !_s.Ended)) return;
            _waitTitle.Set(W.GetUnit(me.SoldierUnit) != null ? "Taking control..." : "Back in the fight in " + Mathf.CeilToInt(Mathf.Max(0, me.RespawnTimer)) + " s");
            var ids = SoldierSystem.Kits(me.Faction);
            for (int i = 0; i < ids.Length; i++)
            {
                var d = Catalog.Unit(ids[i]); var k = _kits[i];
                k.On = i == me.SoldierKit;
                k.Picture.Pic(IconCache.Get(d.Id, me.ColorIndex % 7));
                k.Text.Set("<b>" + d.Name + "</b>\n" + AttackInfo.Words(AttackInfo.Of(d)) + "\nHealth " + d.Health + "    Speed " + d.Speed.ToString("0.0") + "\n<size=14>" + d.Description + "</size>");
            }
            _kits.Trim(ids.Length);
        }

        void UpdateDriving()
        {
            var pilot = _s.Pilot; var u = pilot.Unit;
            if (u == null) return;
            var c = new Vector2(UiRoot.Width * 0.5f, UiRoot.Height * 0.5f);
            bool enemy = pilot.AimedAt != null && W.IsEnemy(u.Owner, pilot.AimedAt.Owner), hit = enemy && pilot.CanHit();
            _sightColor = hit ? new Color(1f, 0.3f, 0.2f) : enemy ? new Color(1f, 0.75f, 0.3f) : new Color(0.85f, 1f, 0.85f, 0.9f);
            _zoomed = pilot.Zoomed;
            // where the gun points while the turret is still turning
            var gun = _s.Cam.WorldToGui(pilot.GunPoint()) / UIKit.Scale;
            _gun = Vector2.Distance(gun, c) > 6f && new Rect(0, 0, UiRoot.Width, UiRoot.Height).Contains(gun) ? gun : (Vector2?)null;
            _sight.MarkDirtyRepaint();

            WeaponState main = null;
            foreach (var ws in u.Weapons) if (ws.Def != null && (main == null || ws.Def.Damage * ws.Def.Burst > main.Def.Damage * main.Def.Burst)) main = ws;
            float loaded = main == null ? 1f : main.Def.Clip > 0 && main.ClipLeft <= 0 ? main.Reload / Mathf.Max(0.1f, main.Def.ReloadTime) : 1f - main.Cooldown / Mathf.Max(0.05f, main.Def.Cooldown);
            if (_reload.Show(loaded < 0.99f)) _reload.Value = loaded;
            if (_range.Show(main != null))
            {
                float dist = Vec2.Distance(u.Pos, Conv.ToSim(pilot.AimPoint)), range = W.Combat.RangeOf(u, main.Def);
                _range.Set(dist > range ? "out of range" : dist.ToString("0.0") + " / " + range.ToString("0.0"));
                _range.style.color = dist > range ? new Color(1f, 0.65f, 0.45f) : _sightColor;
            }
            if (_target.Show(enemy))
            {
                var t = pilot.AimedAt;
                _targetName.Set(t.Name + (hit && pilot.BehindTarget() ? "   <color=#ffb43c>WEAK SPOT</color>" : ""));
                _targetHp.Value = t.HpRatio; _targetHp.Color = Ui.Health(t.HpRatio);
            }
            _denied.Show(Time.unscaledTime < pilot.DeniedUntil);

            _pilotName.Set(u.Name + (u.Rank > 0 ? "  <size=16><color=#ffb43c>" + RankText(u) + "</color></size>" : ""));
            _pilotHits.Value = AttackInfo.Of(u.Def);
            _pilotHp.Value = u.HpRatio; _pilotHp.Color = Ui.Health(u.HpRatio);
            _pilotInfo.Set(Health(u) + (u.Def.Ammo > 0 ? "    Ammo " + u.Ammo + "/" + u.Def.Ammo : "") + (u.Salvage > 0 ? "    Salvage " + u.Salvage : "") + (u.DugIn ? "    <color=#ffb43c>Dug in</color>" : "") + (u.Disabled ? "    <color=#80a0ff>EMP</color>" : ""));
            int n = Mathf.Min(4, AbilitySystem.CountOf(u));
            for (int i = 0; i < n; i++)
            {
                var def = AbilitySystem.Get(u, i); var a = _pilotAbilities[i];
                bool ready = AbilitySystem.Ready(u, i);
                a.Is("ready", ready);
                a.Text.Set("<size=14>" + def.Name + "</size>\n<b>" + (ready ? "<color=#ffb43c>" + Key(GameAction.Ability1 + i) + "</color>" : Mathf.CeilToInt(u.ActiveCooldowns[i]) + " s") + "</b>");
                if (a.Cooldown.Show(!ready)) a.Cooldown.Value = 1f - u.ActiveCooldowns[i] / Mathf.Max(0.1f, def.Cooldown);
            }
            _pilotAbilities.Trim(n);
            bool foot = u.Def.Category == UnitCategory.Infantry || u.IsAir;
            _pilotHelp.Set("WASD " + (foot ? "move" : "drive and steer") + "      Left mouse: fire      Right mouse: zoom" + (_s.AsSoldier ? "" : "      " + Key(GameAction.TakeControl) + " or Esc: back to command"));
            // The mouse is busy aiming, so the path is chosen with a number key here.
            if (_pilotPromo.Show(u.NeedsPath))
            {
                var paths = Catalog.PathsOf(u.Def);
                for (int i = 0; i < 2; i++) _pilotPaths[i].Set("<b><color=#ffb43c>" + (i + 1) + "</color>  " + paths[i].Name + "</b>\n" + paths[i].Description);
            }
        }

        readonly List<Vector2> _lines = new List<Vector2>();

        /// <summary>The sight: fixed in the middle, with a gap so the target stays visible.</summary>
        void PaintSight(MeshGenerationContext m)
        {
            var c = new Vector2(_sight.contentRect.width * 0.5f, _sight.contentRect.height * 0.5f);
            float gap = _zoomed ? 5f : 8f, len = _zoomed ? 34f : 14f;
            _lines.Clear();
            void Line(Vector2 a, Vector2 b) { _lines.Add(a); _lines.Add(b); }
            Line(c + Vector2.left * gap, c + Vector2.left * (gap + len)); Line(c + Vector2.right * gap, c + Vector2.right * (gap + len));
            Line(c + Vector2.up * gap, c + Vector2.up * (gap + len)); Line(c + Vector2.left, c + Vector2.right);
            Ui.Lines(m, _lines, 4f, new Color(0, 0, 0, 0.75f));
            Ui.Lines(m, _lines, 2f, _sightColor);
            if (!_gun.HasValue) return;
            var g = _gun.Value; const float s = 7f;
            _lines.Clear();
            Line(g + new Vector2(-s, -s), g + new Vector2(s, -s)); Line(g + new Vector2(s, -s), g + new Vector2(s, s)); Line(g + new Vector2(s, s), g + new Vector2(-s, s)); Line(g + new Vector2(-s, s), g + new Vector2(-s, -s));
            Ui.Lines(m, _lines, 1.6f, new Color(1f, 1f, 1f, 0.85f));
        }
    }
}
