using RTS.Sim;
using UnityEngine;
using Terrain = RTS.Sim.Terrain;
using FogMode = RTS.Sim.FogMode;

namespace RTS.Client
{
    /// <summary>
    /// Direct control of one unit from a camera behind it: the mouse turns the view and aims at whatever is in the middle
    /// of the screen, the turret follows as fast as it can, W and S are the throttle, A and D steer. The simulation is only
    /// told the aim point, the keys and the trigger (<see cref="Commands.Steer"/>), so it works the same online.
    /// </summary>
    public class UnitPilot
    {
        const float AimReach = 45f;

        readonly World _w;
        readonly GameSession _s;
        int _id;
        float _yaw, _pitch, _zoom, _lift;
        bool _placed;               // the camera has been behind the unit at least once
        int _sentTick = -10, _sentForward, _sentSide;
        bool _sentFire;
        float _waited;
        Vec2 _sentAim;

        public UnitPilot(World w, GameSession s)
        {
            _w = w; _s = s;
            foreach (var u in w.UnitsOf(s.LocalPlayer)) if (u.Driven) _id = u.Id;       // a loaded game
        }

        /// <summary>The unit under control, or null.</summary>
        public Unit Unit { get; private set; }
        public bool Active => Unit != null;
        /// <summary>In control, or waiting for it: online the order takes a moment to arrive.</summary>
        public bool Engaged => _id != 0;
        /// <summary>Where the middle of the screen points, on the ground or on a target.</summary>
        public Vector3 AimPoint { get; private set; }
        /// <summary>What the middle of the screen points at.</summary>
        public Entity AimedAt { get; private set; }
        public bool Zoomed => _zoom > 0.5f;
        /// <summary>Set when an ability could not be used from here, for the HUD.</summary>
        public float DeniedUntil { get; private set; }

        /// <summary>Plays the controls instead of the mouse and keyboard, for the trailer.</summary>
        public struct Hand { public int Forward, Side; public bool Fire; public Vector2 Turn; }
        public Hand? Script;

        static Keybinds Keys => ClientSettings.Current.Keys;

        // ------------------------------------------------------------------ getting in and out
        public void Take(Unit u)
        {
            if (u == null || !Commands.CanDrive(u) || !_w.Orders.Drive(u.Id, _s.LocalPlayer, true)) return;
            _id = u.Id; _placed = false; _waited = 0;
        }

        public void Leave()
        {
            if (_id == 0) return;
            if (_w.GetUnit(_id) != null) _w.Orders.Drive(_id, _s.LocalPlayer, false);
            End();
        }

        void End()
        {
            var was = Unit;
            _id = 0; Unit = null; AimedAt = null; _placed = false; _zoom = 0;
            Cursor.lockState = CursorLockMode.None; Cursor.visible = true;
            _s.Cam.EndChase();
            _s.Controller.Selection.Clear();
            if (was != null && !was.Dead) _s.Controller.Selection.Add(was.Id);
        }

        // ------------------------------------------------------------------ per frame
        /// <summary>Reads the mouse and keyboard and passes on what changed. Call before the simulation steps.</summary>
        public void Update(float dt, bool allowInput)
        {
            var u = _id != 0 ? _w.GetUnit(_id) : null;
            if (_id != 0 && u == null) End();
            Unit = u != null && u.Driven ? u : null;
            if (_id != 0 && Unit == null && (_waited += dt) > 2f) End();      // the order was refused
            bool input = allowInput && Unit != null && !_s.Paused && !_w.Cinematic;
            if (_id != 0)
            {
                Cursor.lockState = input ? CursorLockMode.Locked : CursorLockMode.None;
                Cursor.visible = !input;
            }
            if (Unit == null) return;
            if (!input) { Send(0, 0, false); return; }

            if (Script is Hand h)
            {
                _yaw += h.Turn.x * dt; _pitch += h.Turn.y * dt;
                Send(h.Forward, h.Side, h.Fire);
                return;
            }
            var set = ClientSettings.Current;
            float turn = 0.11f * set.AimSpeed * Mathf.Lerp(1f, 0.45f, _zoom);
            var look = InputState.Look;
            _yaw += look.x * turn;
            _pitch = Mathf.Clamp(_pitch - look.y * turn * (set.InvertAim ? -1f : 1f), u.IsAir ? -10f : -34f, u.IsAir ? 70f : 42f);
            _zoom = Mathf.MoveTowards(_zoom, InputState.MouseHeld(1) ? 1f : 0f, dt * 5f);

            int forward = Axis(KeyCode.W, KeyCode.S, GameAction.CameraUp, GameAction.CameraDown);
            int side = Axis(KeyCode.D, KeyCode.A, GameAction.CameraRight, GameAction.CameraLeft);
            Send(forward, side, InputState.MouseHeld(0));

            if (u.NeedsPath)
                for (int i = 1; i <= 2; i++)
                    if (InputState.Down(KeyCode.Alpha0 + i)) _w.Orders.ChoosePath(new[] { u.Id }, _s.LocalPlayer, i, false);
            for (int i = 0; i < AbilitySystem.CountOf(u) && i < 4; i++)
                if (Keys.Pressed(GameAction.Ability1 + i)) UseAbility(i);
        }

        static int Axis(KeyCode plus, KeyCode minus, GameAction plusKey, GameAction minusKey)
        {
            int v = 0;
            if (InputState.Held(plus) || Keys.Held(plusKey)) v++;
            if (InputState.Held(minus) || Keys.Held(minusKey)) v--;
            return v;
        }

        /// <summary>Keys and trigger go out at once, a moving aim point at most every second tick: an online turn has room for
        /// a limited number of orders.</summary>
        void Send(int forward, int side, bool fire)
        {
            var aim = Conv.ToSim(AimPoint);
            bool keys = forward != _sentForward || side != _sentSide || fire != _sentFire;
            bool moved = _w.Tick - _sentTick >= 2 && Vec2.Distance(aim, _sentAim) > 0.06f;
            if (!_placed || !(keys || moved)) return;
            _w.Orders.Steer(Unit.Id, _s.LocalPlayer, aim, forward, side, fire);
            _sentTick = _w.Tick; _sentForward = forward; _sentSide = side; _sentFire = fire; _sentAim = aim;
        }

        void UseAbility(int index)
        {
            var def = AbilitySystem.Get(Unit, index);
            if (def == null) return;
            var pos = Conv.ToSim(AimPoint);
            int target = 0;
            if (def.Target == AbilityTarget.Point && Vec2.Distance(Unit.Pos, pos) > def.Range)
                pos = Unit.Pos + (pos - Unit.Pos).Normalized * (def.Range * 0.98f);
            if (def.Target == AbilityTarget.Enemy)
            {
                var e = AimedAt != null && _w.IsEnemy(_s.LocalPlayer, AimedAt.Owner) ? AimedAt : NearestInView(def.Range);
                if (e != null) { target = e.Id; pos = e.Pos; }
            }
            bool ok = AbilitySystem.Ready(Unit, index) && (def.Target != AbilityTarget.Enemy || target != 0) && AbilitySystem.InRange(Unit, def, pos) &&
                      _w.Orders.UseAbility(new[] { Unit.Id }, _s.LocalPlayer, def.Id, pos, target);
            if (ok) return;
            DeniedUntil = Clock.Now + 0.8f;
            AudioManager.Play2D("denied", AudioBus.Ui, 0.6f);
        }

        /// <summary>The enemy closest to the middle of the screen, for abilities that need a target.</summary>
        Entity NearestInView(float range)
        {
            var to = Conv.ToSim(AimPoint) - Unit.Pos;
            Entity best = null; float bestOff = 0.3f;
            foreach (var kv in _s.Views.Views)
            {
                if (!kv.Value.Visible) continue;
                var e = _w.Get(kv.Key);
                if (e == null || !_w.IsEnemy(_s.LocalPlayer, e.Owner) || !_s.Views.IsVisible(e)) continue;
                var d = e.Pos - Unit.Pos;
                if (d.Length > range) continue;
                float off = Mathf.Abs(SMath.WrapAngle(d.Angle - to.Angle));
                if (off < bestOff) { bestOff = off; best = e; }
            }
            return best;
        }

        // ------------------------------------------------------------------ camera
        /// <summary>Puts the camera behind the unit and finds what it looks at. Call after the views have moved.</summary>
        public void PlaceCamera()
        {
            if (Unit == null) return;
            var v = _s.Views.Get(Unit.Id);
            if (v == null) return;
            if (!_placed) { _yaw = v.Turret != null ? v.SmoothTurretYaw : v.SmoothYaw; _pitch = Unit.IsAir ? 24f : 9f; }

            float size = Mathf.Max(0.35f, Unit.Radius), height = Mathf.Max(0.35f, v.Parts.Height);
            bool foot = v.Parts.Infantry;
            var rot = Quaternion.Euler(_pitch, _yaw, 0);
            // On foot the camera looks over the shoulder, otherwise the body would cover the target.
            var pivot = v.SmoothPos + Vector3.up * (height * (foot ? 1.15f : 1.35f) + 0.14f) + rot * Vector3.right * (foot ? 0.24f : 0f);
            float reach = (foot ? 1.5f : 1.3f + size * 3.2f) * Mathf.Lerp(1f, 0.5f, _zoom);
            // With a wall or a slope behind the unit the camera climbs over it instead of moving into the unit.
            // Pressed against a high wall there is no way over it, so the camera goes through that wall.
            float lift = 0f, free = 0f;
            bool through = false;
            for (int pass = 0; pass < 2 && free < reach * 0.4f; pass++)
            {
                through = pass == 1;
                for (float l = 0f; l <= 60f; l += 10f)
                {
                    float f = Reach(pivot, Back(l), reach, through);
                    if (f > free + 0.05f) { free = f; lift = l; }
                    if (free >= reach * 0.8f) break;
                }
            }
            _lift = _placed ? Mathf.MoveTowards(_lift, lift, Clock.Delta * 90f) : lift;
            var pos = pivot + Back(_lift) * Mathf.Max(0.25f, Reach(pivot, Back(_lift), reach, through));
            // It still looks at what is ahead of the unit, but keeps the unit in the picture unless the player looks up.
            if (_lift > 0.1f)
            {
                float ahead = Quaternion.LookRotation(pivot + rot * Vector3.forward * 5f - pos).eulerAngles.x;
                if (ahead > 180f) ahead -= 360f;
                rot = Quaternion.Euler(Mathf.Max(ahead, Mathf.Min(_pitch + _lift, 80f) - 13f - Mathf.Max(0f, 9f - _pitch)), _yaw, 0);
            }
            _s.Views.ClearView(pos, v, size);
            _s.Cam.Chase(v.SmoothPos, pos, rot, Mathf.Lerp(58f, 30f, _zoom));
            _placed = true;
            Aim(pos, rot * Vector3.forward, Vector3.Dot(pivot - pos, rot * Vector3.forward) + size);
        }

        Vector3 Back(float lift) => Quaternion.Euler(Mathf.Min(_pitch + lift, 80f), _yaw, 0) * Vector3.back;

        /// <summary>
        /// How far the camera can move from the pivot before something is in the way. A building the unit touches is passed
        /// if the camera is out of it again at once, or, with <paramref name="through"/>, ignored.
        /// </summary>
        float Reach(Vector3 pivot, Vector3 dir, float max, bool through)
        {
            float free = 0f;
            for (float d = 0.25f; d <= max; d += 0.1f)
            {
                var p = pivot + dir * d;
                if (p.y < Conv.Ground(_w.Map, p.x, p.z) + 0.18f) return free;
                var b = SolidAt(p);
                if (b == null) { free = d; continue; }
                if (!Touches(b)) return free;
                if (through) free = d;
                else if (d > 0.7f) return free;
            }
            return free > max - 0.2f ? max : free;
        }

        bool Touches(Building b)
        {
            float dx = Unit.Pos.X - Mathf.Clamp(Unit.Pos.X, b.Origin.X, b.Origin.X + b.W), dy = Unit.Pos.Y - Mathf.Clamp(Unit.Pos.Y, b.Origin.Y, b.Origin.Y + b.H);
            float r = Unit.Radius + 0.1f;
            return dx * dx + dy * dy < r * r;
        }

        /// <summary>The building a point is inside of.</summary>
        Building SolidAt(Vector3 p)
        {
            var b = _w.BuildingAtCell(Mathf.FloorToInt(p.x), Mathf.FloorToInt(p.z));
            if (b == null) return null;
            var v = _s.Views.Get(b.Id);
            return v != null && v.Visible && p.y < v.Go.transform.position.y + v.Parts.Height * 0.8f ? b : null;
        }

        void Aim(Vector3 from, Vector3 dir, float skip)
        {
            AimedAt = null;
            float hit = AimReach;
            for (float t = skip; t < AimReach; t += t < 15f ? 0.12f : 0.3f)
            {
                var p = from + dir * t;
                var b = SolidAt(p);
                if (b != null) { hit = t; AimedAt = b; break; }
                if (p.y < Conv.Ground(_w.Map, p.x, p.z)) { hit = t; break; }
            }
            // Units in front of whatever the ray hit. Far targets are small, so they get a little help.
            float bestT = hit;
            foreach (var kv in _s.Views.Views)
            {
                var v = kv.Value;
                if (!v.Visible || v.IsBuilding || kv.Key == Unit.Id) continue;
                var c = v.Go.transform.position + Vector3.up * v.Parts.Height * 0.5f;
                float t = Vector3.Dot(c - from, dir);
                if (t < skip || t > bestT + 0.6f) continue;
                var e = _w.Get(kv.Key);
                if (e == null) continue;
                float r = Mathf.Max(e.Radius, v.Parts.Height * 0.5f) + 0.05f + t * 0.012f;
                if ((from + dir * t - c).sqrMagnitude > r * r) continue;
                bestT = t; AimedAt = e;
            }
            var aim = from + dir * bestT;
            if (AimedAt is Unit au) aim = _s.Views.Get(au.Id).Go.transform.position;
            AimPoint = aim;
        }

        // ------------------------------------------------------------------ for the HUD
        /// <summary>The spot the gun points at now. It trails behind the middle of the screen while the turret turns.</summary>
        public Vector3 GunPoint()
        {
            var v = _s.Views.Get(Unit.Id);
            if (v == null) return AimPoint;
            var to = AimPoint - v.SmoothPos; float up = to.y; to.y = 0;
            var p = v.SmoothPos + Quaternion.Euler(0, v.Turret != null ? v.SmoothTurretYaw : 90f - Unit.TurretFacing * Mathf.Rad2Deg, 0) * Vector3.forward * to.magnitude;
            p.y = v.SmoothPos.y + up;
            return p;
        }

        /// <summary>True if one of the weapons can hit the thing in the middle of the screen from here.</summary>
        public bool CanHit()
        {
            if (AimedAt == null || !_w.IsEnemy(_s.LocalPlayer, AimedAt.Owner)) return false;
            float d = Vec2.Distance(Unit.Pos, AimedAt.Pos) - AimedAt.Radius;
            foreach (var ws in Unit.Weapons)
                if (ws.Def != null && (ws.Def.Targets & AimedAt.Layer) != 0 && d <= _w.Combat.RangeOf(Unit, ws.Def) && d + AimedAt.Radius >= ws.Def.MinRange) return true;
            return false;
        }

        /// <summary>True if a shot would go into the weak back of a vehicle.</summary>
        public bool BehindTarget()
        {
            if (!(AimedAt is Unit t) || t.Def.Category != UnitCategory.Vehicle) return false;
            return Mathf.Abs(SMath.WrapAngle(t.Facing - (t.Pos - Unit.Pos).Angle)) < 1.05f;
        }
    }
}
