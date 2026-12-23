using System.Collections.Generic;
using RTS.Sim;
using UnityEngine;
using Terrain = RTS.Sim.Terrain;
using FogMode = RTS.Sim.FogMode;

namespace RTS.Client
{
    /// <summary>What a session adds for the battlefield features: direct unit control, abilities, wrecks, storms, deposits, waves.</summary>
    public partial class GameSession
    {
        /// <summary>Direct control of one unit from behind it.</summary>
        public UnitPilot Pilot { get; private set; }
        /// <summary>This player has no base and fights as one unit in a teammate's army.</summary>
        public bool AsSoldier => !Spectator && Me != null && Me.Soldier;
        float _soldierTry;

        static readonly Color Good = new Color(0.6f, 1f, 0.6f), Warn = new Color(1f, 0.75f, 0.35f), Bad = new Color(1f, 0.4f, 0.3f);

        public static Color DepositColor(DepositKind k) =>
            k == DepositKind.Volt ? new Color(0.35f, 0.7f, 1f) : k == DepositKind.Ember ? new Color(1f, 0.42f, 0.12f) : new Color(0.75f, 0.4f, 1f);

        /// <summary>Takes control of the selected unit, or gives it back.</summary>
        public void ToggleControl()
        {
            if (Spectator || W.Cinematic) return;
            if (Pilot.Engaged) { if (!AsSoldier) Pilot.Leave(); return; }
            if (!W.Settings.DirectControl) { Notify("This battle is played as a full RTS: units cannot be driven.", Warn, 3f); AudioManager.Play2D("denied", AudioBus.Ui, 0.6f); return; }
            Unit best = null;
            foreach (var u in Controller.SelectedUnits())
                if (Commands.CanDrive(u) && (best == null || u.Def.Cost > best.Def.Cost)) best = u;
            if (best == null) { Notify("Select an armed ground unit, ship or helicopter to take control of it.", Warn, 3f); AudioManager.Play2D("denied", AudioBus.Ui, 0.6f); return; }
            Pilot.Take(best);
        }

        /// <summary>A soldier is always in their unit; it comes back by itself a few seconds after it was lost.</summary>
        void UpdateSoldier(float dt)
        {
            if (!AsSoldier || Pilot.Engaged || Ended) return;
            Controller.Selection.Clear();
            _soldierTry -= dt;
            var u = W.GetUnit(Me.SoldierUnit);
            if (u == null || _soldierTry > 0) return;
            _soldierTry = 1f;
            Pilot.Take(u);
        }

        // ------------------------------------------------------------------ events
        void HandleField(SimEvent e)
        {
            bool mine = !Spectator && e.Player == LocalPlayer;
            switch (e.Type)
            {
                case SimEventType.CopyFaded:
                    if (Seen(e.Pos))
                    {
                        var at = WP(e.Pos, 0.25f);
                        Fx.Ring(at, 0.8f, new Color(0.4f, 0.95f, 1f, 0.9f), 0.35f);
                        for (int i = 0; i < 14; i++) Fx.Emit(at + Random.insideUnitSphere * 0.35f, Random.insideUnitSphere * 0.7f + Vector3.up * 0.4f, 0.7f, 0.07f, new Color(0.6f, 1f, 1f), new Color(0.3f, 0.8f, 1f, 0f), true);
                        AudioManager.PlayAt("emp", at, 0.35f, 1.8f);
                    }
                    break;
                case SimEventType.Tunneled:
                    if (Seen(e.Pos)) ShowDigging(e.Pos);
                    if (Seen(e.Pos2)) ShowDigging(e.Pos2);
                    break;
                case SimEventType.PathChosen:
                    if (mine) { Fx.Sparks(WP(e.Pos, 0.6f), 12, new Color(0.5f, 0.9f, 1f)); Fx.Ring(WP(e.Pos), 0.9f, new Color(0.5f, 0.9f, 1f, 0.8f), 0.5f); AudioManager.Play2D("promote", AudioBus.Ui, 0.6f); }
                    break;
                case SimEventType.AbilityUsed: ShowAbility(e); break;
                case SimEventType.Salvaged:
                    if (Seen(e.Pos)) { Fx.Sparks(WP(e.Pos, 0.3f), 14, new Color(1f, 0.8f, 0.4f)); Fx.Dust(WP(e.Pos)); }
                    if (!mine) break;
                    AudioManager.PlayAt(e.Value > 0 ? "money" : "promote", WP(e.Pos), 0.6f);
                    Notify(e.Value > 0 ? "Wreck salvaged: " + UIKit.Money(e.Value) + "." : "Wreck salvaged: that gun hits harder now.", Good, 3f);
                    break;
                case SimEventType.Garrisoned:
                    if (mine) AudioManager.Play2D("click_soft", AudioBus.Ui, 0.5f);
                    break;
                case SimEventType.StormWarning: Notify("A storm is coming in " + Mathf.RoundToInt(e.Value) + " seconds. Bring your aircraft home.", Warn, 7f); AudioManager.Play2D("alarm", AudioBus.Voice, 0.35f); break;
                case SimEventType.StormStarted: Notify("The storm is here: nobody sees far, aircraft least of all.", Warn, 6f); break;
                case SimEventType.StormEnded: Notify("The storm has passed.", Good, 4f); break;
                case SimEventType.WaveIncoming:
                    Notify("Wave " + (int)e.Value + " of " + W.Settings.Waves + " is attacking!", Bad, 6f);
                    AudioManager.Play2D("alarm", AudioBus.Voice, 0.5f);
                    break;
                case SimEventType.WaveCleared: Notify("Wave " + (int)e.Value + " beaten.", Good, 5f); AudioManager.Play2D("promote", AudioBus.Voice, 0.6f); break;
                case SimEventType.CommanderPoint:
                    if (mine) { Notify(Pilot.Engaged ? "Commander point earned. Choose an upgrade once you are back in command." : "Commander point earned. Choose an upgrade on the left.", new Color(1f, 0.85f, 0.4f), 6f); AudioManager.Play2D("promote", AudioBus.Voice, 0.7f); }
                    break;
                case SimEventType.DepositChanged:
                {
                    var b = Catalog.Building(e.Text);
                    if (b == null) break;
                    if (mine) { Notify(b.Name + " captured. New units and a support power are available.", DepositColor(b.Deposit), 6f); AudioManager.Play2D("promote", AudioBus.Voice, 0.7f); }
                    else if (!Spectator && e.OtherId == LocalPlayer) { Notify("We lost the " + b.Name + "!", Bad, 6f); Controller.AddAlert(e.Pos); }
                    Minimap.Ping(e.Pos, DepositColor(b.Deposit));
                    break;
                }
                case SimEventType.ChainLightning:
                    if (Seen(e.Pos) || Seen(e.Pos2)) Bolt(WP(e.Pos, 0.35f), WP(e.Pos2, 0.35f), 0.05f, new Color(0.6f, 0.8f, 1f));
                    break;
            }
        }

        /// <summary>A jagged flash between two points.</summary>
        void Bolt(Vector3 a, Vector3 b, float width, Color c)
        {
            int n = Mathf.Clamp((int)(Vector3.Distance(a, b) * 2.5f), 3, 14);
            var prev = a;
            for (int i = 1; i <= n; i++)
            {
                var p = Vector3.Lerp(a, b, i / (float)n);
                if (i < n) p += Random.insideUnitSphere * Vector3.Distance(a, b) * 0.07f;
                Fx.LineFx(prev, p, 0.28f, width, c);
                Fx.LineFx(prev, p, 0.18f, width * 3.5f, c.WithA(0.3f));
                prev = p;
            }
        }

        /// <summary>Earth and dust where somebody goes into or comes out of a tunnel.</summary>
        void ShowDigging(Vec2 pos)
        {
            var at = WP(pos, 0.15f);
            for (int i = 0; i < 5; i++) Fx.Smoke(at + Random.insideUnitSphere * 0.5f, 0.3f, Fx.Dust(at).WithA(0.5f));
            Fx.Debris(at, 4, 0.7f);
        }

        /// <summary>A vehicle or turret changed sides: stolen, hacked, or given back.</summary>
        void ShowTakeover(SimEvent e, Takeover how)
        {
            int local = LocalPlayer;
            bool hack = how == Takeover.Hacked, back = how == Takeover.Returned;
            string name = Catalog.Unit(e.Text)?.Name ?? Catalog.Building(e.Text)?.Name ?? "Unit";
            if (e.Player == local) Notify(back ? name + " is under your control again." : hack ? name + " hacked for a while." : name + " is yours now.", Good, 3f);
            else if (e.OtherId == local && !back) { Notify(hack ? name + " was hacked!" : name + " was stolen!", Warn, 4f); Controller.AddAlert(e.Pos); }
            if (!Seen(e.Pos)) return;
            var at = WP(e.Pos, 0.4f);
            Fx.Ring(at, 1.2f, hack || back ? new Color(0.8f, 0.5f, 1f, 0.9f) : new Color(1f, 0.85f, 0.3f, 0.9f), 0.5f);
            Fx.Sparks(at, 10, hack || back ? new Color(0.8f, 0.6f, 1f) : new Color(1f, 0.9f, 0.4f));
            AudioManager.PlayAt(hack || back ? "emp" : "promote", at, 0.6f, 1.5f);
        }

        /// <summary>What the local player believes a thing is: fake buildings of an enemy carry the name of the real one.</summary>
        public BuildingDef LooksAs(Building b) => b.Def.LooksLike != null && !Spectator && W.IsEnemy(LocalPlayer, b.Owner) ? Catalog.Building(b.Def.LooksLike) : b.Def;
        public string NameOf(Entity e) => e is Building b ? LooksAs(b).Name : e.Name;

        void ShowAbility(SimEvent e)
        {
            var def = Catalog.Ability(e.Text);
            if (def == null || !Seen(e.Pos) && !Seen(e.Pos2)) return;
            var p = WP(e.Pos, 0.15f);
            float r = Mathf.Max(0.8f, def.Radius);
            switch (def.Effect)
            {
                case AbilityEffect.Shot:
                {
                    var v = Views.Get(e.EntityId); var from = v != null && v.Visible ? v.Muzzle() : p; var to = WP(e.Pos2, 0.3f);
                    Fx.LineFx(from, to, 0.45f, 0.1f, new Color(0.7f, 0.9f, 1f)); Fx.LineFx(from, to, 0.3f, 0.35f, new Color(0.4f, 0.7f, 1f, 0.4f));
                    Fx.Muzzle(from, (to - from).normalized, 0.7f, new Color(0.7f, 0.9f, 1f)); Fx.Explosion(to, 0.8f, false);
                    AudioManager.PlayAt("railgun", from, 1f, 0.85f, 6);
                    if (Pilot.Active && Pilot.Unit.Id == e.EntityId) Cam.Shake(0.5f);
                    break;
                }
                case AbilityEffect.Blast: AudioManager.PlayAt("artillery", p, 0.7f, 1f, 5); break;       // the shell brings its own effects
                case AbilityEffect.Smoke:
                    for (int i = 0; i < 16; i++) Fx.Smoke(p + new Vector3(Random.Range(-r, r), 0.2f, Random.Range(-r, r)) * 0.7f, 0.45f, new Color(0.75f, 0.77f, 0.78f, 0.55f));
                    AudioManager.PlayAt("place", p, 0.6f);
                    break;
                case AbilityEffect.Cloak: Fx.Ring(p, r, new Color(0.75f, 0.45f, 1f, 0.8f), 0.8f); AudioManager.PlayAt("emp", p, 0.4f, 1.4f); break;
                case AbilityEffect.Rally: Fx.Ring(p, r, new Color(1f, 0.55f, 0.2f, 0.9f), 0.7f); Fx.Ring(p, r * 0.5f, new Color(1f, 0.75f, 0.3f, 0.9f), 0.5f); AudioManager.PlayAt("promote", p, 0.8f, 0.7f); break;
                case AbilityEffect.Heal: Fx.Ring(p, r, new Color(0.4f, 1f, 0.5f, 0.8f), 0.8f); AudioManager.PlayAt("promote", p, 0.5f, 1.2f); break;
                case AbilityEffect.Reveal:
                {
                    var at = WP(e.Pos2, 3.5f);
                    Fx.Emit(at, Vector3.down * 0.25f, 6f, 0.35f, new Color(1f, 0.95f, 0.75f), new Color(1f, 0.8f, 0.4f, 0f), true);
                    Fx.Ring(WP(e.Pos2), def.Radius, new Color(1f, 0.95f, 0.7f, 0.5f), 1.2f);
                    break;
                }
                case AbilityEffect.Tunnel:
                    foreach (var at in new[] { p, WP(e.Pos2, 0.15f) })
                    {
                        Fx.Debris(at, 14, 1.4f);
                        for (int i = 0; i < 12; i++) Fx.Smoke(at + Random.insideUnitSphere * 1.2f, 0.5f, Fx.Dust(at).WithA(0.6f));
                    }
                    AudioManager.PlayAt("building_collapse", p, 0.7f, 1.2f, 6);
                    break;
                case AbilityEffect.Mines: if (W.TeamOf(e.Player) == W.TeamOf(LocalPlayer)) { Fx.Ring(WP(e.Pos2), 1.5f, new Color(1f, 0.7f, 0.3f, 0.7f), 0.6f); AudioManager.PlayAt("place", WP(e.Pos2), 0.5f, 1.2f); } break;
                case AbilityEffect.Copies: Fx.Ring(p, 2.4f, new Color(0.4f, 0.95f, 1f, 0.9f), 0.7f); Fx.Ring(p, 1.4f, new Color(0.7f, 1f, 1f, 0.9f), 0.5f); AudioManager.PlayAt("emp", p, 0.6f, 1.6f); break;
                case AbilityEffect.Hack:
                {
                    var from = WP(e.Pos, 0.4f); var to = WP(e.Pos2, 0.5f);
                    for (int i = 0; i < 3; i++) Bolt(from, to, 0.05f, new Color(0.8f, 0.5f, 1f));
                    break;
                }
                default: Fx.Ring(p, 0.9f, new Color(1f, 0.85f, 0.4f, 0.8f), 0.4f); AudioManager.PlayAt("power_up", p, 0.4f, 1.3f); break;
            }
        }

        /// <summary>Impacts of the powers that come from deposits, commanders and War Runs. False for the classic ones.</summary>
        bool ShowSpecialImpact(SimEvent e)
        {
            var p = WP(e.Pos, 0.2f);
            switch (e.Text)
            {
                case "VoltSurge":
                    for (int i = 0; i < 9; i++)
                    {
                        var o = Random.insideUnitCircle * e.Value; var at = WP(e.Pos + new Vec2(o.x, o.y), 0.1f);
                        Bolt(at + new Vector3(Random.Range(-2f, 2f), 14f, Random.Range(-2f, 2f)), at, 0.12f, new Color(0.6f, 0.8f, 1f));
                        Fx.Sparks(at, 6, new Color(0.6f, 0.8f, 1f));
                    }
                    Fx.Ring(p, e.Value, DepositColor(DepositKind.Volt), 0.7f);
                    AudioManager.PlayAt("emp", p, 1f, 0.8f, 9); AudioManager.PlayAt("explosion_large", p, 0.7f, 1.2f, 8);
                    Cam.Shake(0.5f);
                    return true;
                case "EmberStorm":
                    for (int i = 0; i < 9; i++) { var o = Random.insideUnitCircle * e.Value * 0.8f; Fx.Explosion(WP(e.Pos + new Vec2(o.x, o.y)), 1.1f, false); }
                    Fx.Ring(p, e.Value, DepositColor(DepositKind.Ember), 0.8f);
                    AudioManager.PlayAt("explosion_huge", p, 0.8f, 1.1f, 9);
                    Cam.Shake(0.5f);
                    return true;
                case "VeilShroud":
                    if (Seen(e.Pos)) { Fx.Ring(p, e.Value, DepositColor(DepositKind.Veil), 1.2f); AudioManager.PlayAt("emp", p, 0.5f, 1.4f); }
                    return true;
                case "SystemTakeover":
                    if (Seen(e.Pos))
                    {
                        Fx.Ring(p, e.Value, new Color(0.8f, 0.5f, 1f, 0.9f), 1f); Fx.Ring(p, e.Value * 0.6f, new Color(0.4f, 0.95f, 1f, 0.9f), 0.7f);
                        for (int i = 0; i < 7; i++) { var o = Random.insideUnitCircle * e.Value; Bolt(p + Vector3.up * 7f, WP(e.Pos + new Vec2(o.x, o.y), 0.2f), 0.06f, new Color(0.75f, 0.6f, 1f)); }
                        AudioManager.PlayAt("emp", p, 1f, 0.7f, 9);
                    }
                    return true;
                case "WarBanner":
                    if (Seen(e.Pos))
                    {
                        // One ring only: a second one inside it would hide the troops it cheers on.
                        Fx.Ring(p, e.Value, new Color(1f, 0.6f, 0.2f, 0.45f), 1.1f);
                        for (int i = 0; i < 24; i++) { var o = Random.insideUnitCircle * e.Value; Fx.Emit(WP(e.Pos + new Vec2(o.x, o.y), 0.2f), Vector3.up * (0.8f + Random.value), 1.1f, 0.05f, new Color(1f, 0.7f, 0.3f, 0.7f), new Color(1f, 0.5f, 0.1f, 0f), true); }
                        AudioManager.PlayAt("promote", p, 1f, 0.6f, 9);
                    }
                    return true;
                case "FieldRepair":
                    if (Seen(e.Pos)) { Fx.Ring(p, e.Value, new Color(0.4f, 1f, 0.5f, 0.9f), 1f); AudioManager.PlayAt("promote", p, 0.8f); }
                    return true;
            }
            return false;
        }

        // ------------------------------------------------------------------ continuous effects
        float _fieldTimer, _nextBolt = 4f;

        void FieldEffects(float dt)
        {
            bool storm = W.Field.Storm;
            float flash = 0f;
            if (storm && !Paused)
            {
                _nextBolt -= dt;
                if (_nextBolt <= 0)
                {
                    _nextBolt = Random.Range(3.5f, 9f); flash = 1f;
                    AudioManager.Play2D("explosion_huge", AudioBus.Sfx, 0.3f, Random.Range(0.45f, 0.6f));
                }
                Rain(dt);
            }
            SceneLighting.Weather(storm ? 1f : 0f, flash, Paused ? 0f : dt);
            if (Paused) return;

            _fieldTimer += dt;
            if (_fieldTimer < 0.1f) return;
            _fieldTimer = 0;
            foreach (var kv in Views.Views)
            {
                var v = kv.Value;
                if (!v.Visible) continue;
                var e = W.Get(kv.Key);
                var at = v.Go.transform.position;
                if (e is Building b)
                {
                    if (b.Def.Deposit != DepositKind.None && Random.value < 0.7f)
                    {
                        var c = DepositColor(b.Def.Deposit);
                        Fx.Emit(at + new Vector3(Random.Range(-0.8f, 0.8f), 0.3f, Random.Range(-0.8f, 0.8f)), Vector3.up * Random.Range(0.4f, 0.9f), 1.6f, 0.09f, c, c.WithA(0f), true, 0.03f);
                    }
                    continue;
                }
                if (!(e is Unit u)) continue;
                var top = at + Vector3.up * v.Parts.Height * 0.6f;
                if (u.SmokeTimer > 0 && Random.value < 0.6f) Fx.Smoke(top + Random.insideUnitSphere * (u.Radius + 0.3f), 0.32f, new Color(0.75f, 0.77f, 0.78f, 0.4f));
                if (u.RapidTimer > 0 && Random.value < 0.5f) Fx.Emit(top, Random.insideUnitSphere * 0.5f + Vector3.up * 0.4f, 0.5f, 0.05f, new Color(1f, 0.6f, 0.2f), new Color(1f, 0.3f, 0.1f, 0f), true);
                if ((u.HasteTimer > 0 || u.ChargeTimer > 0) && u.Moving) Fx.Emit(at - v.Go.transform.forward * u.Radius + Vector3.up * 0.1f, Vector3.up * 0.3f, 0.8f, 0.16f, Fx.Dust(at).WithA(0.5f), Fx.Dust(at).WithA(0f), false, 0.35f, 0, 0.5f, FxRenderer.Puff);
                if (u.Def.Has(UnitAbility.Hero) && Random.value < 0.35f) Fx.Emit(at + Random.insideUnitSphere * u.Radius, Vector3.up * 0.6f, 0.9f, 0.04f, new Color(1f, 0.85f, 0.35f), new Color(1f, 0.7f, 0.2f, 0f), true);
            }
        }

        void Rain(float dt)
        {
            // Rain on green maps, snow in winter, flying sand everywhere else. It falls around what the camera looks at.
            float reach = Pilot.Active ? 7f : Cam.Zoom * 1.7f;
            int n = Mathf.Min(40, Mathf.RoundToInt(dt * (W.Map.Theme == MapTheme.Winter ? 260f : 420f) * Fx.Quality));
            for (int i = 0; i < n; i++)
            {
                var o = Random.insideUnitCircle * reach;
                var p = Cam.Focus + new Vector3(o.x, Random.Range(1f, 5f), o.y);
                switch (W.Map.Theme)
                {
                    case MapTheme.Temperate:
                        Fx.Emit(p + Vector3.up * 2f, new Vector3(-2.5f, -13f, 1f), 0.45f, 0.018f, new Color(0.65f, 0.75f, 0.85f, 0.4f), new Color(0.65f, 0.75f, 0.85f, 0.25f), false, 0, 0, 0, FxRenderer.Plain, 0, true);
                        break;
                    case MapTheme.Winter:
                        Fx.Emit(p, new Vector3(-3f, -1.6f, 1.2f), 1.6f, 0.035f, new Color(0.95f, 0.97f, 1f, 0.75f), new Color(0.95f, 0.97f, 1f, 0f), false);
                        break;
                    default:
                        if (i % 4 == 0) { var c = Fx.Dust(p); Fx.Emit(p + Vector3.down * 0.8f, new Vector3(-5f, 0.1f, 2f), 1.8f, 0.6f, c.WithA(0f), c.WithA(0.22f), false, 0.4f, 0, 0, FxRenderer.Puff); }
                        else Fx.Emit(p, new Vector3(-9f, -0.6f, 3.5f), 0.7f, 0.02f, new Color(0.85f, 0.7f, 0.5f, 0.45f), new Color(0.85f, 0.7f, 0.5f, 0f), false, 0, 0, 0, FxRenderer.Plain, 0, true);
                        break;
                }
            }
        }
    }
}
