using System.Collections.Generic;
using RTS.Sim;
using UnityEngine;
using Terrain = RTS.Sim.Terrain;
using FogMode = RTS.Sim.FogMode;

namespace RTS.Client
{
    public class UiMessage
    {
        public string Speaker, Text;
        public float Time, Duration;
        public Color Color = Color.white;
        public bool Subtitle;
    }

    /// <summary>
    /// One running match (skirmish, campaign mission or menu demo battle): owns the World, drives the fixed-rate
    /// simulation with interpolation, and wires rendering, input, effects, audio and messages to it.
    /// </summary>
    public partial class GameSession
    {
        public readonly World W;
        public readonly bool IsMission;
        public readonly MissionDef Mission;
        public readonly AIDifficulty Difficulty;
        public readonly SkirmishConfig Skirmish;
        public readonly bool Demo;
        public int LocalPlayer;
        public bool Spectator;
        /// <summary>Spectator camera that moves to the fighting by itself. Moving the camera by hand turns it off.</summary>
        public bool FollowAction;
        float _followTimer; Vec2 _followTarget;
        public float MaxSpeed => Spectator ? 8f : 2f;
        public void StepSpeed(int dir)
        {
            if (Net == null) Speed = Mathf.Clamp(Speed + dir * (Speed + dir * 0.01f >= 2f ? 1f : 0.25f), 0.5f, MaxSpeed);      // online the lobby sets it
        }

        public readonly GameObject Root;
        public readonly TerrainRenderer TerrainView;
        public readonly ViewManager Views;
        public readonly FxRenderer Fx;
        public readonly OverlayRenderer Overlay;
        public readonly FogTexture Fog;
        public readonly RTSCamera Cam;
        public readonly PlayerController Controller;
        public readonly Minimap Minimap;

        /// <summary>The online game this match belongs to, or null. It then decides when the battle moves on.</summary>
        public NetGame Net;

        /// <summary>The recorded battle that is being watched, or null.</summary>
        public readonly ReplayPlayer Playback;
        /// <summary>Whose eyes a spectator looks through: a player, or -1 to see everything.</summary>
        public int ViewPlayer { get; private set; } = -1;
        bool _divergedTold;

        /// <summary>Switches a spectator to the next side that has a view of its own, and back to seeing everything.</summary>
        public void CycleView()
        {
            do ViewPlayer++; while (ViewPlayer < W.Players.Count && (W.Players[ViewPlayer].IsNeutral || W.Players[ViewPlayer].IsHorde));
            if (ViewPlayer >= W.Players.Count) ViewPlayer = -1;
            LookThrough(ViewPlayer);
            if (ViewPlayer < 0) return;
            // Go where this side can see something.
            var home = W.Players[ViewPlayer].StartCell.Center;
            foreach (var b in W.BuildingsOf(ViewPlayer)) { home = b.Center; break; }
            FollowAction = false; Cam.LookAt(home);
        }

        public void LookThrough(int player)
        {
            ViewPlayer = player;
            Views.LookThrough(player);
            Fog.RevealAll = player < 0;
            if (player >= 0) Fog.Team = W.TeamOf(player);
            Fog.Update(1f, true);
        }

        public bool Paused;
        public float Speed = 1f;
        float _acc;
        public float Alpha;
        public readonly List<UiMessage> Messages = new List<UiMessage>();
        public UiMessage Subtitle;
        readonly Queue<UiMessage> _subtitleQueue = new Queue<UiMessage>();
        public float EndTimer = -1;
        public bool Ended;
        public int Result;         // 1 victory, -1 defeat
        public string ResultText;
        public bool ShowObjectives = true;
        float _attackCooldown, _harvCooldown, _lowPowerCooldown;
        float _camPanTime, _camPanDur; Vec2 _camPanFrom, _camPanTo;
        public float SessionTime;
        public System.Action<string> OnNotice;

        public Player Me => W.GetPlayer(LocalPlayer);

        public GameSession(World w, int localPlayer, bool isMission, MissionDef mission, AIDifficulty diff, SkirmishConfig sk, bool demo, Camera cam, ReplayPlayer playback = null)
        {
            W = w; LocalPlayer = localPlayer; IsMission = isMission; Mission = mission; Difficulty = diff; Skirmish = sk; Demo = demo;
            Playback = playback;
            Spectator = demo || playback != null || (sk != null && sk.Spectator);
            Root = new GameObject(demo ? "DemoSession" : "GameSession");
            SceneLighting.Apply(w.Map.Theme);
            PostFx.Apply(cam, w.Map.Theme);
            TerrainView = new TerrainRenderer(w, Root.transform);
            Views = new ViewManager(w, Root.transform, localPlayer) { RevealAll = Spectator };
            Fog = new FogTexture(w, w.TeamOf(localPlayer)) { RevealAll = Spectator };
            Fx = new FxRenderer(w, Root.transform) { Quality = ClientSettings.Current.QualityLevel == 0 ? 0.5f : 1f };
            Views.Fx = Fx;
            Cam = new RTSCamera(cam, w.Map);
            Controller = new PlayerController(w, Cam, Views, localPlayer) { Enabled = !Spectator };
            Controller.OnOrderSound = OrderSound;
            Overlay = new OverlayRenderer(w, Views, Controller, Root.transform);
            Minimap = new Minimap(w, this);
            Pilot = new UnitPilot(w, this);
            if (AsSoldier) Controller.Enabled = false;
            Speed = Mathf.Clamp(w.Settings.GameSpeed, 0.5f, MaxSpeed);
            FollowAction = Spectator && !demo && !PhotoTour.Running;
            var me = Me;
            if (me != null)
            {
                Vec2 start = me.StartCell.Center;
                foreach (var b in w.BuildingsOf(localPlayer)) { start = b.Center; break; }
                if (me.StartCell == default(Int2)) foreach (var u in w.UnitsOf(localPlayer)) { start = u.Pos; break; }
                Cam.LookAt(start);
            }
            W.Events.Clear();
            Fog.Update(1f, true);
        }

        public void Destroy()
        {
            Cursor.lockState = CursorLockMode.None; Cursor.visible = true;
            Cam.EndChase();
            Views.Clear();
            Fog.Destroy();
            Minimap.Destroy();
            Object.Destroy(Root);
            if (TerrainHeights.Current != null) TerrainHeights.Current = null;
        }

        // ------------------------------------------------------------------ frame
        public void Update(float dt, bool allowInput)
        {
            SessionTime += dt;
            if (Net != null) Paused = Net.Paused;
            bool cinematic = W.Cinematic;
            Cam.Locked = cinematic || _camPanDur > 0;
            if (_camPanDur > 0)
            {
                _camPanTime += dt;
                float t = Mathf.SmoothStep(0, 1, Mathf.Clamp01(_camPanTime / _camPanDur));
                Cam.LookAt(Vec2.Lerp(_camPanFrom, _camPanTo, t), false);
                if (_camPanTime >= _camPanDur) _camPanDur = 0;
            }
            if (allowInput && !cinematic && !Paused && ClientSettings.Current.Keys.Pressed(GameAction.TakeControl)) ToggleControl();
            if (cinematic && Pilot.Engaged) Pilot.Leave();
            UpdateSoldier(dt);
            Pilot.Update(dt, allowInput);
            if (allowInput && !cinematic && !Paused && !Pilot.Engaged) Controller.Update();
            if (FollowAction && !Paused) Follow(dt);
            var focus = Cam.FocusSim;
            Cam.EdgeScroll = !FollowAction;     // a mouse resting at the window edge should not end the follow camera
            Cam.Update(dt, ClientSettings.Current.Keys, allowInput);
            if (FollowAction && allowInput && Vec2.Distance(focus, Cam.FocusSim) > 0.01f) FollowAction = false;

            if (Net != null)
            {
                for (int n = Net.Advance(dt); n > 0 && Net.Phase == NetPhase.Playing; n--)
                {
                    Net.Step();
                    ProcessEvents();
                }
                _acc = Net.Alpha * World.Dt;
            }
            else if (!Paused)
            {
                _acc += dt * Speed;
                int steps = 0;
                while (_acc >= World.Dt && steps < 8)
                {
                    if (Playback == null) W.Step();
                    else if (Playback.AtEnd) { _acc = 0; break; }
                    else Playback.Step();
                    ProcessEvents();
                    _acc -= World.Dt;
                    steps++;
                }
                if (steps == 8) _acc = 0;   // falling behind: drop time rather than spiral
            }
            ProcessEvents();   // events raised by commands between ticks
            Alpha = Mathf.Clamp01(_acc / World.Dt);

            TerrainView.Update();
            Views.Sync(Alpha, dt, Time.time);
            Pilot.PlaceCamera();
            Fog.Update(dt);
            Fx.Update(Paused ? 0 : dt, Cam.Cam, Alpha, Views);
            Overlay.Update(dt, Cam.Cam, Time.time);
            Minimap.Update(dt);
            AudioManager.SetListener(Cam.Focus, Pilot.Active ? 5f : Cam.Zoom);
            UpdateLoops();
            UpdateMessages(dt);
            AmbientEffects(dt);
            FieldEffects(dt);
            CheckHarvesterLine();
            CheckEnd(dt);
        }

        /// <summary>Glides to the busiest fight, or to an army on the move while nobody is shooting.</summary>
        void Follow(float dt)
        {
            _followTimer -= dt;
            if (_followTimer <= 0)
            {
                _followTimer = 5f;
                Vec2? best = null; float bestScore = 0;
                foreach (var a in W.Projectiles)
                {
                    float score = Vec2.Distance(a.Pos, _followTarget) < 10f ? 2.5f : 0f;    // stay with the current fight unless another is clearly bigger
                    foreach (var b in W.Projectiles) if (Vec2.Distance(a.Pos, b.Pos) < 8f) score++;
                    if (score > bestScore) { bestScore = score; best = a.Pos; }
                }
                if (best == null)
                    foreach (var u in W.Units)
                    {
                        if (u.Dead || !u.Moving || !u.IsArmed || u.IsInside) continue;
                        var home = W.GetPlayer(u.Owner);
                        if (home == null || home.IsNeutral) continue;
                        float score = Vec2.Distance(u.Pos, home.StartCell.Center);
                        if (score > bestScore) { bestScore = score; best = u.Pos; }
                    }
                if (best == null)
                {
                    // Quiet opening: look at each base in turn.
                    var alive = W.Players.FindAll(p => !p.IsNeutral && !p.Defeated);
                    if (alive.Count > 0) best = alive[(int)(SessionTime / 12f) % alive.Count].StartCell.Center;
                }
                _followTarget = best ?? Cam.FocusSim;
            }
            Cam.LookAt(Vec2.Lerp(Cam.FocusSim, _followTarget, 1f - Mathf.Exp(-dt * 1.6f)), false);
        }

        void UpdateMessages(float dt)
        {
            float now = SessionTime;
            Messages.RemoveAll(m => now - m.Time > m.Duration);
            if (Subtitle != null && now - Subtitle.Time > Subtitle.Duration) Subtitle = null;
            if (Subtitle == null && _subtitleQueue.Count > 0) { Subtitle = _subtitleQueue.Dequeue(); Subtitle.Time = now; AudioManager.Play2D(Subtitle.Text.Length > 60 ? "radio_long" : "radio", AudioBus.Voice, 0.8f); }
        }

        public void Notify(string text, Color c, float duration = 5f)
        {
            if (Demo) return;
            Messages.Add(new UiMessage { Text = text, Time = SessionTime, Duration = duration, Color = c });
            if (Messages.Count > 7) Messages.RemoveAt(0);
            OnNotice?.Invoke(text);
        }

        void Say(string speaker, string text)
        {
            if (Demo) return;
            var m = new UiMessage { Speaker = speaker, Text = text, Duration = Mathf.Clamp(2.5f + text.Length * 0.055f, 3f, 9f), Subtitle = true, Color = Color.white };
            _subtitleQueue.Enqueue(m);
            Messages.Add(new UiMessage { Speaker = speaker, Text = text, Time = SessionTime, Duration = 12f, Color = new Color(0.85f, 0.9f, 1f) });
            if (Messages.Count > 7) Messages.RemoveAt(0);
        }

        string VoiceStyle => Me != null ? Catalog.Faction(Me.Faction).VoiceStyle ?? "alliance" : "alliance";

        void Announce(string line, float cooldown = 4f) { if (!Demo) AudioManager.Announce(VoiceStyle, line, cooldown); }

        /// <summary>The most expensive selected unit answers for the group.</summary>
        bool Reply(string kind)
        {
            Unit best = null;
            foreach (var id in Controller.Selection)
                if (W.Get(id) is Unit u && u.Owner == LocalPlayer && (best == null || u.Def.Cost > best.Def.Cost)) best = u;
            return best != null && AudioManager.UnitReply(Catalog.Faction(best.Def.Faction).VoiceStyle ?? VoiceStyle, best.Def.Voice, kind);
        }

        // engines, rotors and ambience follow what is on screen
        static readonly string[] LoopKeys = { "loop_track", "loop_wheel", "loop_rotor", "loop_jet", "loop_ship" };
        readonly float[] _loopWeight = new float[5];
        readonly Vector3[] _loopPos = new Vector3[5];

        static int LoopOf(Unit u)
        {
            string m = u.Def.Model ?? "";
            if (u.IsAir) return m.Contains("heli") || m.Contains("transport") ? 2 : 3;
            if (u.Def.Category == UnitCategory.Naval) return 4;
            if (u.Def.Category != UnitCategory.Vehicle) return -1;
            return m == "scout" || m == "apc" || m == "mcv" || m == "mlrs" || m.Contains("truck") || m == "eng_carrier" ? 1 : 0;
        }

        void UpdateLoops()
        {
            for (int i = 0; i < 5; i++) { _loopWeight[i] = 0; _loopPos[i] = Vector3.zero; }
            float reach = 14f + Cam.Zoom * 0.5f;
            if (!Paused)
                foreach (var kv in Views.Views)
                {
                    var v = kv.Value;
                    if (!v.Visible || v.IsBuilding || !(W.Get(kv.Key) is Unit u)) continue;
                    int k = LoopOf(u);
                    if (k < 0 || (k >= 2 && k <= 3 ? v.SmoothPos.y < 0.8f : !u.Moving)) continue;
                    float w = 1f - Vector3.Distance(v.SmoothPos, Cam.Focus) / reach;
                    if (w <= 0) continue;
                    _loopWeight[k] += w; _loopPos[k] += v.SmoothPos * w;
                }
            for (int i = 0; i < 5; i++)
                if (_loopWeight[i] > 0) AudioManager.SetLoop(LoopKeys[i], Mathf.Min(0.34f, 0.13f * Mathf.Sqrt(_loopWeight[i])), _loopPos[i] / _loopWeight[i]);
            if (Demo) return;
            AudioManager.SetLoop("amb_wind", W.Map.Theme == MapTheme.Temperate ? 0.1f : 0.24f);
            if (W.Map.Theme == MapTheme.Temperate) AudioManager.SetLoop("amb_birds", 0.14f);
        }

        void OrderSound(string key, Vector3? pos)
        {
            switch (key)
            {
                case "select": if (!Reply("select")) AudioManager.Play2D("click_soft", AudioBus.Ui, 0.6f); break;
                case "ack": if (!Reply("move")) AudioManager.Play2D("ack", AudioBus.Voice, 0.5f, Random.Range(0.95f, 1.1f)); break;
                case "ack_attack": if (!Reply("attack")) AudioManager.Play2D("ack", AudioBus.Voice, 0.55f, 0.85f); break;
                default:
                    if (pos.HasValue) AudioManager.PlayAt(key, pos.Value, 1f, 1f, 6); else AudioManager.Play2D(key, AudioBus.Ui);
                    break;
            }
        }

        // smoke from damaged buildings and burning vehicles
        float _ambientTimer;
        void AmbientEffects(float dt)
        {
            if (Paused) return;
            _ambientTimer += dt;
            if (_ambientTimer < 0.12f) return;
            _ambientTimer = 0;
            for (int n = 1; n <= W.Bridges.Count; n++)
            {
                var st = W.Bridges.StateOf(n);
                float left = st.Hp / BridgeSystem.MaxHp;
                if (st.Broken || left > 0.75f) continue;
                var deck = W.Bridges.CellsOf(n);
                for (int i = 0; i < (left > 0.5f ? 1 : left > 0.25f ? 3 : 5); i++)
                {
                    var c = deck[(i * 37 + n * 11) % deck.Count];
                    if (!Seen(c.Center)) continue;
                    var at = new Vector3(c.X + 0.5f, W.Map.LevelAt(c.X, c.Y) * Conv.LevelHeight + 0.25f, c.Y + 0.5f);
                    Fx.Fire(at, 0.2f);
                    if (Random.value < 0.6f) Fx.Smoke(at + Vector3.up * 0.2f, 0.26f, new Color(0.1f, 0.095f, 0.09f, 0.6f));
                }
            }
            foreach (var kv in Views.Views)
            {
                var v = kv.Value;
                if (!v.Visible) continue;
                var e = W.Get(kv.Key);
                if (e == null || e.HpRatio > 0.5f) continue;
                if (Random.value > (e.IsBuilding ? 0.6f : 0.3f)) continue;
                var p = v.Go.transform.position + Vector3.up * v.Parts.Height * 0.7f + Random.insideUnitSphere * (e.IsBuilding ? e.Radius * 0.5f : 0.1f);
                Fx.Smoke(p, e.IsBuilding ? 0.3f : 0.15f, new Color(0.15f, 0.14f, 0.13f, 0.55f));
                if (!e.IsBuilding) { if (e.HpRatio < 0.25f) Fx.Fire(p, 0.12f); continue; }
                // Fires stay in one place: one below half health, four when it is about to fall.
                int fires = e.HpRatio > 0.38f ? 1 : e.HpRatio > 0.2f ? 2 : 4;
                var size = (Building)e;
                for (int i = 0; i < fires; i++)
                {
                    float hx = Mathf.Repeat(Mathf.Sin(e.Id * 7.1f + i * 31.7f) * 4375.85f, 1f) - 0.5f, hz = Mathf.Repeat(Mathf.Sin(e.Id * 3.3f + i * 17.9f) * 9631.7f, 1f) - 0.5f;
                    var at = v.Go.transform.position + new Vector3(hx * size.W * 0.6f, v.Parts.Height * (0.25f + 0.4f * Mathf.Abs(hx + hz)), hz * size.H * 0.6f);
                    Fx.Fire(at, 0.2f + 0.1f * i % 0.2f);
                    if (Random.value < 0.5f) Fx.Smoke(at + Vector3.up * 0.25f, 0.26f, new Color(0.1f, 0.095f, 0.09f, 0.6f));
                }
            }
        }

        float _lineTime, _nextLineCheck, _lineToldAt = -1000f;

        /// <summary>Points out, now and then, that harvesters lose time in line in front of the refineries.</summary>
        void CheckHarvesterLine()
        {
            if (Spectator || Playback != null || SessionTime < _nextLineCheck) return;
            _nextLineCheck = SessionTime + 1f;
            _lineTime = Me != null && W.Economy.WaitingHarvesters(Me.Id) >= 2 ? _lineTime + 1f : Mathf.Max(0f, _lineTime - 1f);
            if (_lineTime < 10f || SessionTime - _lineToldAt < 150f) return;
            _lineTime = 0f; _lineToldAt = SessionTime;
            Notify("Harvesters are waiting in line to unload. Another refinery would help.", new Color(1f, 0.8f, 0.3f), 6f);
        }

        void CheckEnd(float dt)
        {
            if (Playback != null && Playback.Diverged && !_divergedTold) { _divergedTold = true; Notify("This recording no longer matches the battle that was played.", new Color(1f, 0.6f, 0.3f), 10f); }
            if (Ended || Demo) return;
            bool over = W.GameOver || (Playback != null && Playback.AtEnd) || (W.Mission != null && W.Mission.Result != 0);
            if (!over) return;
            if (EndTimer < 0)
            {
                EndTimer = 3.5f;
                var me = Me;
                if (W.Mission != null && W.Mission.Result != 0) Result = W.Mission.Result;
                else if (Spectator) Result = 0;
                else Result = me != null && W.WinningTeam == me.Team ? 1 : -1;
                ResultText = W.Mission?.ResultReason;
                AudioManager.PlayMusic(Result > 0 ? "victory" : Result < 0 ? "defeat" : "menu");
                if (Spectator) Notify(WinnerText(), new Color(1f, 0.85f, 0.5f), 6f);
                else Notify(W.Horde.Active ? (Result > 0 ? "You held out. The attack is broken." : "Your last base has fallen.") : Result > 0 ? "Mission accomplished." : Result < 0 ? "Mission failed." : "The battle is over.", Result > 0 ? Color.green : Color.red, 6f);
                if (Result != 0) Announce(Result > 0 ? "victory" : "defeat");
            }
            EndTimer -= dt;
            if (EndTimer <= 0) { Pilot.Leave(); Ended = true; }
        }

        /// <summary>Names the side that won a battle between computers.</summary>
        public string WinnerText()
        {
            if (!W.GameOver) return "The battle was stopped before anyone won.";
            var winners = W.Players.FindAll(p => !p.IsNeutral && p.Team == W.WinningTeam).ConvertAll(p => p.Name);
            return winners.Count == 0 ? "Nobody survived the battle." : string.Join(" and ", winners) + (winners.Count == 1 ? " wins the battle." : " win the battle.");
        }

        // ------------------------------------------------------------------ events → feedback
        bool Mine(SimEvent e) => !Spectator && e.Player == LocalPlayer || e.Player == -1;
        Vector3 WP(Vec2 p, float h = 0.3f) => new Vector3(p.X, Conv.Ground(W.Map, p) + h, p.Y);
        /// <summary>Where a shot ends: on the ground, or at the aircraft it was aimed at (drawn at 0.9 of its height, see ViewManager.Target).</summary>
        static float HitHeight(SimEvent e, float ground) => e.Height > 0.5f ? e.Height * 0.9f : ground;
        bool Seen(Vec2 p) => Spectator ? ViewPlayer < 0 || W.Fog.IsVisible(W.TeamOf(ViewPlayer), p) : W.Fog.IsVisible(W.TeamOf(LocalPlayer), p);

        void ProcessEvents()
        {
            if (W.Events.Count == 0) return;
            foreach (var e in W.Events) Handle(e);
            W.Events.Clear();
        }

        void Handle(SimEvent e)
        {
            int local = Spectator ? -1 : LocalPlayer;      // a spectator owns no side, so no "our base" messages
            switch (e.Type)
            {
                case SimEventType.Fire:
                {
                    if (!Seen(e.Pos) && !Seen(e.Pos2)) break;
                    var wd = Catalog.Weapon(e.Text);
                    if (wd == null) break;
                    var v = Views.Get(e.EntityId);
                    Vector3 muzzle = v != null && v.Visible ? v.Muzzle() : WP(e.Pos, 0.4f + e.Value);
                    var dir = (WP(e.Pos2) - muzzle); dir.y = 0; dir = dir.sqrMagnitude > 0.001f ? dir.normalized : Vector3.forward;
                    float size = Mathf.Clamp(wd.Damage / 120f, 0.12f, 0.6f);
                    switch (wd.Projectile)
                    {
                        case ProjectileKind.Hitscan:
                            Fx.Muzzle(muzzle, dir, size * 0.6f, new Color(1f, 0.85f, 0.4f));
                            Fx.LineFx(muzzle, WP(e.Pos2, HitHeight(e, 0.25f)), 0.06f, 0.025f, new Color(1f, 0.9f, 0.6f, 0.7f));
                            break;
                        case ProjectileKind.Beam:
                        case ProjectileKind.Rail:
                            var bc = wd.Projectile == ProjectileKind.Rail ? new Color(0.5f, 0.75f, 1f, 1f) : new Color(1f, 0.5f, 0.9f, 1f);
                            if (e.Text.Contains("arc")) bc = new Color(0.6f, 0.8f, 1f);
                            Fx.LineFx(muzzle, WP(e.Pos2, HitHeight(e, 0.3f)), 0.25f, 0.08f, bc);
                            Fx.LineFx(muzzle, WP(e.Pos2, HitHeight(e, 0.3f)), 0.15f, 0.25f, bc.WithA(0.35f));
                            Fx.Muzzle(muzzle, dir, 0.25f, bc);
                            break;
                        case ProjectileKind.Flame:
                            for (int i = 0; i < 4; i++) Fx.Emit(muzzle, (dir * 4f + Random.insideUnitSphere) * (0.8f + i * 0.2f), 0.35f, 0.12f, new Color(1f, 0.75f, 0.3f), new Color(0.9f, 0.2f, 0.05f, 0f), true, 0.6f, -1f, 0, FxRenderer.Flame);
                            break;
                        case ProjectileKind.Torpedo:
                            break;
                        default:
                            Fx.Muzzle(muzzle, dir, size, new Color(1f, 0.8f, 0.35f));
                            break;
                    }
                    AudioManager.PlayAt(wd.Sound, muzzle, Mathf.Clamp(0.4f + wd.Damage / 200f, 0.4f, 1f), 1f, wd.Damage > 80 ? 4 : 2);
                    break;
                }
                case SimEventType.Impact:
                {
                    if (!Seen(e.Pos)) break;
                    var wd = Catalog.Weapon(e.Text);
                    bool inAir = e.Height > 0.5f;
                    var p = WP(e.Pos, HitHeight(e, 0.1f));
                    var t = W.Map.Get((int)e.Pos.X, (int)e.Pos.Y);
                    bool water = t == Terrain.Water && !inAir;
                    float splash = Mathf.Max(e.Value, wd != null ? wd.Splash : 0);
                    if (water && (wd == null || wd.Projectile != ProjectileKind.Hitscan)) { Fx.Splash(p, 0.5f + splash * 0.5f); AudioManager.PlayAt("splash", p, 0.6f); break; }
                    if (wd != null && (wd.Projectile == ProjectileKind.Hitscan || wd.Projectile == ProjectileKind.Bullet) && splash < 0.4f)
                    {
                        Fx.Sparks(p, 2, new Color(1f, 0.85f, 0.5f));
                        if (!inAir && Random.value < 0.6f) Fx.DirtKick(p);
                        break;
                    }
                    if (wd != null && wd.EmpSeconds > 0) { Fx.Ring(p, 1.5f, new Color(0.5f, 0.7f, 1f, 0.8f), 0.5f); AudioManager.PlayAt("emp", p, 0.5f); break; }
                    if (wd != null && wd.Projectile == ProjectileKind.Flame) { Fx.Fire(p, 0.3f); break; }
                    Fx.Explosion(p, 0.35f + splash * 0.6f, false);
                    AudioManager.PlayAt(splash > 1.5f ? "explosion_medium" : "explosion_small", p, 0.7f, 1f, 3);
                    if (splash > 1.5f) Cam.Shake(0.05f * splash);
                    break;
                }
                case SimEventType.Explosion:
                {
                    var p = WP(e.Pos, 0.2f);
                    if (!Seen(e.Pos)) break;
                    Fx.Explosion(p, Mathf.Max(0.8f, e.Value));
                    AudioManager.PlayAt(e.Value > 2 ? "explosion_large" : "explosion_medium", p, 0.9f, 1f, 5);
                    Cam.Shake(0.15f);
                    break;
                }
                case SimEventType.UnitDied:
                {
                    Views.MarkKilled(e.EntityId);
                    if (!Seen(e.Pos)) break;
                    var ud = Catalog.Unit(e.Text);
                    var p = WP(e.Pos, 0.2f + e.Value);
                    if (ud != null && ud.Category == UnitCategory.Infantry) { Fx.Emit(p, Vector3.up * 0.2f, 0.4f, 0.1f, new Color(0.5f, 0.1f, 0.08f, 0.6f), new Color(0.3f, 0.05f, 0.05f, 0f), false, 0.1f); break; }
                    float s = ud == null ? 1f : ud.Category == UnitCategory.Naval ? 1.8f : ud.Category == UnitCategory.Aircraft ? 1.2f : 1f;
                    Fx.Explosion(p, s);
                    AudioManager.PlayAt(s > 1.5f ? "explosion_large" : "explosion_medium", p, 1f, 1f, 6);
                    Cam.Shake(0.08f * s);
                    if (e.Player == local && ud != null && ud.Cost >= 700) { Notify(ud.Name + " lost.", new Color(1f, 0.6f, 0.5f), 3f); Announce("unit_lost", 10f); }
                    break;
                }
                case SimEventType.BuildingDestroyed:
                {
                    Views.MarkKilled(e.EntityId);
                    var p = WP(e.Pos, 0.3f);
                    if (Seen(e.Pos) || e.Player == local)
                    {
                        for (int i = 0; i < 2 + (int)e.Value; i++) { var o = Random.insideUnitSphere * e.Value * 0.4f; o.y = Mathf.Abs(o.y) * 0.5f; Fx.Explosion(p + o, 0.7f + e.Value * 0.25f); }
                        Fx.Debris(p + Vector3.up * 0.4f, 8 + (int)e.Value * 5, 1f + e.Value * 0.4f);
                        Fx.Decals.AddScorch(p.x, p.z, e.Value * 0.7f, 0.85f, 120f);
                        AudioManager.PlayAt("building_collapse", p, 1f, 1f, 8);
                        Cam.Shake(0.25f);
                    }
                    if (e.Player == local) { var bd = Catalog.Building(e.Text); Notify((bd?.Name ?? "Structure") + " destroyed.", new Color(1f, 0.5f, 0.4f)); Announce("building_lost", 6f); Controller.AddAlert(e.Pos); }
                    break;
                }
                case SimEventType.ConstructionComplete:
                    if (e.Player == local) { Notify("Construction complete.", new Color(0.6f, 1f, 0.6f), 3f); AudioManager.Play2D("ready", AudioBus.Voice, 0.5f); Announce("construction_complete"); }
                    break;
                case SimEventType.UnitReady:
                    if (e.Player == local) { Notify((Catalog.Unit(e.Text)?.Name ?? "Unit") + " ready.", new Color(0.6f, 1f, 0.6f), 2.5f); AudioManager.Play2D("ready", AudioBus.Voice, 0.4f); Announce("unit_ready", 6f); }
                    break;
                case SimEventType.ResearchComplete:
                    if (e.Player == local) { Notify("Research complete: " + (Catalog.Tech(e.Text)?.Name ?? e.Text) + ".", new Color(0.6f, 0.9f, 1f)); AudioManager.Play2D("promote", AudioBus.Voice, 0.6f); Announce("research_complete"); }
                    break;
                case SimEventType.InsufficientFunds:
                    if (e.Player == local) { Notify("Insufficient funds.", new Color(1f, 0.8f, 0.3f), 3f); AudioManager.Play2D("denied", AudioBus.Voice, 0.6f); Announce("insufficient_funds", 12f); }
                    break;
                case SimEventType.SilosNeeded:
                    if (e.Player == local) { Notify("Storage full: build silos or refineries.", new Color(1f, 0.8f, 0.3f), 4f); Announce("silos_needed", 30f); }
                    break;
                case SimEventType.LowPower:
                    if (e.Player == local && SessionTime - _lowPowerCooldown > 10f) { _lowPowerCooldown = SessionTime; Notify("Low power. Production slowed and defenses offline.", new Color(1f, 0.7f, 0.3f)); AudioManager.Play2D("power_down", AudioBus.Voice, 0.7f); Announce("low_power"); }
                    break;
                case SimEventType.PowerRestored:
                    if (e.Player == local) { Notify("Power restored.", new Color(0.6f, 1f, 0.6f), 3f); AudioManager.Play2D("power_up", AudioBus.Voice, 0.7f); Announce("power_restored"); }
                    break;
                case SimEventType.UnderAttack:
                    if (e.Player == local && SessionTime - _attackCooldown > 15f)
                    {
                        _attackCooldown = SessionTime;
                        Notify("Our base is under attack!", new Color(1f, 0.4f, 0.3f));
                        AudioManager.Play2D("alarm", AudioBus.Voice, 0.5f); Announce("base_attack");
                        Controller.AddAlert(e.Pos);
                        Minimap.Ping(e.Pos, new Color(1f, 0.3f, 0.2f));
                    }
                    break;
                case SimEventType.HarvesterUnderAttack:
                    if (e.Player == local && SessionTime - _harvCooldown > 15f)
                    {
                        _harvCooldown = SessionTime;
                        Notify("Harvester under attack!", new Color(1f, 0.6f, 0.3f)); Announce("harvester_attack");
                        Controller.AddAlert(e.Pos);
                        Minimap.Ping(e.Pos, new Color(1f, 0.6f, 0.2f));
                    }
                    break;
                case SimEventType.SupportPowerReady:
                    if (e.Player == local) { Notify(SupportPowerName(e.Text) + " ready.", new Color(1f, 0.8f, 0.4f)); AudioManager.Play2D("ready", AudioBus.Voice, 0.5f); Announce("power_ready"); }
                    break;
                case SimEventType.SupportPowerLaunched:
                {
                    var name = SupportPowerName(e.Text);
                    bool super = e.Player == -1;
                    if (e.OtherId == local) Notify(name + " launched.", new Color(1f, 0.8f, 0.4f));
                    else if (super) { Notify(Spectator ? (W.GetPlayer(e.OtherId)?.Name ?? "Someone") + " launched " + name + "!" : "Warning: enemy " + name + " launched!", new Color(1f, 0.3f, 0.2f), 6f); AudioManager.Play2D("alarm", AudioBus.Voice, 0.8f); Announce("super_launch"); Minimap.Ping(e.Pos, Color.red); Controller.AddAlert(e.Pos); }
                    if (e.Text == "HammerfallMissile" || e.Text == "OrbitalLance") AudioManager.Play2D("superweapon_charge", AudioBus.Sfx, 0.6f);
                    break;
                }
                case SimEventType.SupportPowerImpact:
                {
                    if (ShowSpecialImpact(e)) break;
                    var p = WP(e.Pos, 0.2f);
                    if (e.Text == "OrbitalLance")
                    {
                        Fx.LineFx(p + Vector3.up * 40f, p, 1.2f, 1.2f, new Color(0.6f, 0.85f, 1f));
                        Fx.LineFx(p + Vector3.up * 40f, p, 0.8f, 3f, new Color(0.6f, 0.85f, 1f, 0.4f));
                        for (int i = 0; i < 6; i++) Fx.Explosion(p + Random.insideUnitSphere * e.Value * 0.5f, 2f);
                        Fx.Ring(p, e.Value * 1.5f, new Color(0.6f, 0.85f, 1f), 0.8f);
                        AudioManager.PlayAt("lance", p, 1f, 1f, 10);
                    }
                    else if (e.Text == "HammerfallMissile")
                    {
                        for (int i = 0; i < 10; i++) Fx.Explosion(p + Random.insideUnitSphere * e.Value * 0.6f, 2.6f);
                        Fx.Ring(p, e.Value * 1.6f, new Color(1f, 0.55f, 0.2f), 1f);
                    }
                    else if (e.Text == "EmpPulse") { Fx.Ring(p, e.Value, new Color(0.5f, 0.7f, 1f), 0.6f); Fx.Ring(p, e.Value * 0.6f, new Color(0.7f, 0.85f, 1f), 0.4f); AudioManager.PlayAt("emp", p, 1f, 1f, 9); break; }
                    else if (e.Text == "SkyeyeReveal") { Fx.Ring(p, e.Value, new Color(0.4f, 1f, 0.6f, 0.6f), 1.2f); break; }
                    AudioManager.PlayAt("explosion_huge", p, 1f, 1f, 10);
                    Cam.Shake(1.0f);
                    break;
                }
                case SimEventType.Intercepted:
                    Notify("Superweapon strike partially intercepted by countermeasures.", new Color(0.6f, 0.9f, 1f));
                    Fx.Ring(WP(e.Pos, 2f), 3f, new Color(0.5f, 0.8f, 1f), 0.6f);
                    break;
                case SimEventType.SuperweaponDetected:
                    if (W.GetPlayer(e.OtherId) is Player op && W.IsEnemy(local, op.Id)) { Notify("Enemy superweapon detected.", new Color(1f, 0.35f, 0.25f), 6f); AudioManager.Play2D("alarm", AudioBus.Voice, 0.6f); Announce("super_detected"); }
                    break;
                case SimEventType.Promoted:
                    if (e.Player == local) { Fx.Sparks(WP(e.Pos, 0.6f), 8, new Color(1f, 0.9f, 0.3f)); AudioManager.PlayAt("promote", WP(e.Pos), 0.6f); }
                    break;
                case SimEventType.Captured:
                {
                    if ((Takeover)(int)e.Value != Takeover.Captured) { ShowTakeover(e, (Takeover)(int)e.Value); break; }
                    if (e.Player == local) { Notify((Catalog.Building(e.Text)?.Name ?? "Structure") + " captured.", new Color(0.5f, 0.9f, 1f)); Announce("captured"); }
                    else if (e.OtherId == local) { Notify("Structure captured by the enemy!", new Color(1f, 0.4f, 0.3f)); Announce("lost_capture"); Controller.AddAlert(e.Pos); }
                    break;
                }
                case SimEventType.Sold:
                    if (e.Player == local) AudioManager.PlayAt("sell", WP(e.Pos), 0.8f);
                    break;
                case SimEventType.BuildingPlaced:
                    if (Seen(e.Pos)) 
                    {
                        var c = WP(e.Pos, 0.1f); var dust = Fx.Dust(c);
                        for (int i = 0; i < 18; i++)
                        {
                            float a = i * Mathf.PI / 9f; var d = new Vector3(Mathf.Cos(a), 0.15f, Mathf.Sin(a));
                            Fx.Emit(c + d * 0.9f, d * 0.9f, 1f + Random.value * 0.5f, 0.22f, dust.WithA(0.45f), dust.WithA(0f), false, 0.4f, 0, 1.5f, FxRenderer.Puff);
                        }
                    }
                    break;
                case SimEventType.Deployed:
                    if (e.Player == local) AudioManager.PlayAt("place", WP(e.Pos), 1f);
                    break;
                case SimEventType.OreDelivered:
                    if (e.Player == local && Seen(e.Pos)) AudioManager.PlayAt("money", WP(e.Pos), 0.4f, 1f, 1);
                    break;
                case SimEventType.Crushed:
                    if (Seen(e.Pos)) { AudioManager.PlayAt("crush", WP(e.Pos), 0.7f); Fx.Emit(WP(e.Pos, 0.05f), Vector3.up * 0.2f, 0.5f, 0.12f, new Color(0.45f, 0.1f, 0.08f, 0.7f), new Color(0.3f, 0.05f, 0.05f, 0f), false); }
                    break;
                case SimEventType.Healed:
                    if (Seen(e.Pos)) Fx.Emit(WP(e.Pos, 0.5f), Vector3.up * 0.6f, 0.6f, 0.08f, new Color(0.4f, 1f, 0.4f), new Color(0.4f, 1f, 0.4f, 0f), true);
                    break;
                case SimEventType.Repairing:
                    if (Seen(e.Pos) && Random.value < 0.4f) Fx.Sparks(WP(e.Pos, 0.6f) + Random.insideUnitSphere * 0.5f, 3, new Color(1f, 0.9f, 0.4f));
                    break;
                case SimEventType.EmpHit:
                    Fx.Sparks(WP(e.Pos, 0.4f), 6, new Color(0.5f, 0.7f, 1f));
                    break;
                case SimEventType.Paradrop:
                    if (e.Text == "tunnel") ShowDigging(e.Pos);
                    if (e.Player == local) Notify(e.Text == "tunnel" ? "Your fighters are out of the tunnel." : "Airborne troops deployed.", new Color(0.6f, 1f, 0.6f));
                    break;
                case SimEventType.Reinforcements:
                    if (e.Player == local) { Notify("Reinforcements have arrived.", new Color(0.6f, 1f, 0.6f)); Announce("reinforcements"); Minimap.Ping(e.Pos, new Color(0.4f, 1f, 0.4f)); Controller.AddAlert(e.Pos); }
                    break;
                case SimEventType.MissionMessage:
                    if (e.Player == -1 || e.Player == local) Say(string.IsNullOrEmpty(e.Text2) ? "" : e.Text2, e.Text);
                    break;
                case SimEventType.Hint:
                    if (e.Text != null && e.Text.StartsWith("AI error")) { Debug.LogWarning(e.Text); break; }
                    if (e.Text != null && e.Text.StartsWith("Trigger ")) { Debug.LogWarning(e.Text); break; }
                    Notify("Tip: " + e.Text, new Color(0.8f, 0.9f, 1f), 8f);
                    break;
                case SimEventType.ObjectiveUpdated:
                {
                    var st = (ObjectiveState)(int)e.Value;
                    if (st == ObjectiveState.Completed) { Notify("Objective complete: " + e.Text2, new Color(0.5f, 1f, 0.5f), 6f); AudioManager.Play2D("promote", AudioBus.Ui, 0.7f); }
                    else if (st == ObjectiveState.Failed) Notify("Objective failed: " + e.Text2, new Color(1f, 0.4f, 0.3f), 6f);
                    else if (st == ObjectiveState.Active) { Notify("New objective: " + e.Text2, new Color(1f, 0.9f, 0.5f), 6f); ShowObjectives = true; AudioManager.Play2D("build_start", AudioBus.Ui, 0.6f); Announce("new_objective", 8f); }
                    break;
                }
                case SimEventType.TimerStarted:
                    Notify("Timer: " + e.Text, new Color(1f, 0.85f, 0.4f), 4f);
                    break;
                case SimEventType.CameraPan:
                    if (Demo) break;
                    if (e.Value <= 0.01f) Cam.LookAt(e.Pos);
                    else { _camPanFrom = Cam.FocusSim; _camPanTo = e.Pos; _camPanDur = e.Value; _camPanTime = 0; }
                    break;
                case SimEventType.CinematicStart:
                    Controller.Selection.Clear(); Controller.Mode = CursorMode.Normal;
                    break;
                case SimEventType.PlayerDefeated:
                    if (!Demo) Notify(e.Text + " has been defeated.", new Color(1f, 0.85f, 0.5f), 6f);
                    break;
                case SimEventType.PlayerLeft:
                    Notify(e.Text + (e.Value > 0 ? " is gone. The computer takes over." : " has left the battle."), new Color(1f, 0.85f, 0.5f), 8f);
                    break;
                case SimEventType.BridgeDestroyed:
                {
                    if (!Spectator && !W.Fog.IsExplored(W.TeamOf(LocalPlayer), Int2.Floor(e.Pos))) break;
                    Notify("A bridge has been destroyed.", new Color(1f, 0.8f, 0.5f)); Minimap.Ping(e.Pos, new Color(1f, 0.6f, 0.2f));
                    if (!Seen(e.Pos)) break;
                    int k = 0;
                    foreach (var c in W.Bridges.CellsOf(e.OtherId))
                    {
                        if (k++ % 3 != 0) continue;
                        var at = new Vector3(c.X + 0.5f, W.Map.LevelAt(c.X, c.Y) * Conv.LevelHeight, c.Y + 0.5f);
                        Fx.Explosion(at + Vector3.up * 0.2f, 0.9f); Fx.Debris(at + Vector3.up * 0.2f, 6, 1.2f); Fx.Splash(at, 1f);
                    }
                    AudioManager.PlayAt("building_collapse", WP(e.Pos), 1f, 1f, 8); Cam.Shake(0.3f);
                    break;
                }
                case SimEventType.BridgeRebuilt:
                    if (!Spectator && !W.Fog.IsExplored(W.TeamOf(LocalPlayer), Int2.Floor(e.Pos))) break;
                    Notify("A bridge has been rebuilt.", new Color(0.6f, 1f, 0.6f)); Minimap.Ping(e.Pos, new Color(0.4f, 1f, 0.4f));
                    if (Seen(e.Pos)) AudioManager.PlayAt("place", WP(e.Pos), 1f);
                    break;
                case SimEventType.TreeDestroyed:
                    if (Seen(e.Pos)) Fx.Smoke(WP(e.Pos, 0.4f), 0.3f, new Color(0.3f, 0.28f, 0.2f, 0.5f));
                    break;
                case SimEventType.CannotPlace:
                    if (e.Player == local) { AudioManager.Play2D("denied", AudioBus.Ui); Announce("cannot_build", 5f); }
                    break;
                case SimEventType.Loaded:
                case SimEventType.Unloaded:
                    if (e.Player == local) AudioManager.Play2D("click_soft", AudioBus.Ui, 0.5f);
                    break;
                default: HandleField(e); break;
            }
        }

        public static string SupportPowerName(string kind)
        {
            if (System.Enum.TryParse<SupportPowerKind>(kind, out var k) && Catalog.Powers.TryGetValue(k, out var d)) return d.Name;
            return kind;
        }

        public WorldSnapshot Snapshot(string label)
        {
            var s = SaveGame.Capture(W, LocalPlayer, Skirmish, Difficulty);
            s.Label = label;
            s.CameraX = Cam.Focus.x; s.CameraY = Cam.Focus.z;
            return s;
        }
    }
}
