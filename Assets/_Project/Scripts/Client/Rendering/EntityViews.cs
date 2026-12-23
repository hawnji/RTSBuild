using System.Collections.Generic;
using RTS.Sim;
using UnityEngine;
using Terrain = RTS.Sim.Terrain;
using FogMode = RTS.Sim.FogMode;

namespace RTS.Client
{
    /// <summary>Visual representation of one simulation entity.</summary>
    public class EntityView
    {
        public int Id;
        public GameObject Go;
        public Transform Body, Turret, Rotor, Extra;
        public ModelParts Parts;
        public MeshRenderer[] Renderers;
        public bool IsBuilding;
        public bool Visible;
        public bool EverSeen;
        public Vector3 SmoothPos;
        public float SmoothYaw, SmoothTurretYaw;
        public float Flash;          // damage flash timer
        public float Recoil;
        public float LastHp;
        public float Damage;         // how battered a structure looks, as last seen
        public Transform Debris;     // rubble around a battered structure
        public int DebrisStage;
        public float Dying;          // > 0 while playing the death sequence
        public float DeathTime;      // seconds since destruction
        public DeathStyle Death;
        public Vector3 DeathVel, DeathSpin;
        public float NextPuff;
        public float TrackDist, DustDist;   // ground covered since the last track mark and dust puff
        public Vector3 TrackPos, TrailPos;
        public float Bank;
        public float Fill, Tip;      // harvesters: how full the bed looks (0..1) and how far it is tipped, in degrees
        public bool RichFill;        // the load is mostly crystals
        public float NextGrain;
        public float Pitch;          // nose up or down on the ramps of a refinery, in degrees
        public Transform[] AnimT;    // one per ModelParts.Anim entry
        public float Dist;           // ground distance travelled (wheels, treads)
        public float Walk;           // walk cycle phase in radians
        public float Stride;         // 0..1 blend between standing and walking
        public Vector3 LastPos;
        public int ColorKey;
        public string DefId;
        public int Owner;
        public Wreck Wreck;          // the wreck this view shows until it is salvaged or rusts away

        static readonly MaterialPropertyBlock _mpb = new MaterialPropertyBlock();

        /// <summary>Colours the whole model. Damage from 0 to 1 covers it with soot and holes.</summary>
        public void SetTint(Color c, float damage = 0f)
        {
            c.a = 1f - Mathf.Clamp01(damage);
            _mpb.SetColor("_Tint", c);
            foreach (var r in Renderers) if (r != null) r.SetPropertyBlock(_mpb);
        }

        public void SetVisible(bool v)
        {
            if (v == Visible) return;
            Visible = v;
            Go.SetActive(v);
        }

        /// <summary>World-space muzzle position for weapon effects.</summary>
        public Vector3 Muzzle()
        {
            var t = Turret != null ? Turret : Go.transform;
            float yaw = Turret != null ? SmoothTurretYaw : SmoothYaw;
            var fwd = Quaternion.Euler(0, yaw, 0) * Vector3.forward;
            var basePos = Go.transform.position;
            return basePos + fwd * Parts.MuzzleForward + Vector3.up * Parts.MuzzleHeight;
        }
    }

    public enum DeathStyle : byte { Vanish, Fall, Wreck, Crash, Sink, Collapse }

    /// <summary>Creates, updates and destroys entity views to mirror the simulation each frame.</summary>
    public class ViewManager
    {
        readonly World _w;
        readonly Transform _root;
        public int LocalPlayer;
        public int LocalTeam;
        public bool RevealAll;
        public readonly Dictionary<int, EntityView> Views = new Dictionary<int, EntityView>();
        readonly List<EntityView> _dying = new List<EntityView>();
        readonly HashSet<int> _killed = new HashSet<int>();
        /// <summary>Set by the session; used for dust, tracks, wreck fires and collapses.</summary>
        public FxRenderer Fx;

        /// <summary>Marks an entity as destroyed in battle, so its view plays a death sequence. Entities that leave the
        /// world in other ways (deployed, sold, used up) simply disappear.</summary>
        public void MarkKilled(int id) => _killed.Add(id);
        readonly HashSet<int> _alive = new HashSet<int>();
        readonly List<int> _remove = new List<int>();

        public ViewManager(World w, Transform parent, int localPlayer)
        {
            _w = w;
            _root = new GameObject("Entities").transform;
            _root.SetParent(parent, false);
            LocalPlayer = localPlayer;
            LocalTeam = w.TeamOf(localPlayer);
        }

        /// <summary>Shows the battlefield as one side sees it, or everything for -1.</summary>
        public void LookThrough(int player)
        {
            RevealAll = player < 0;
            if (player >= 0) LocalTeam = _w.TeamOf(player);
            foreach (var v in Views.Values) v.EverSeen = _w.Get(v.Id) is Building b && _w.Fog.IsExplored(LocalTeam, b.Origin);
        }

        public EntityView Get(int id) => Views.TryGetValue(id, out var v) ? v : null;

        public bool IsVisible(Entity e)
        {
            if (e == null || e.Dead) return false;
            if (RevealAll) return true;
            if (e is Unit u && u.IsInside) return false;
            return _w.Combat.VisibleTo(e, LocalTeam);
        }

        EntityView Create(Entity e)
        {
            var p = _w.GetPlayer(e.Owner);
            var team = Palette.ForPlayer(p);
            int ck = p == null || p.IsNeutral ? 7 : p.ColorIndex % 7;
            ModelParts parts;
            var v = new EntityView { Id = e.Id, IsBuilding = e.IsBuilding, ColorKey = ck, DefId = e.DefId, Owner = e.Owner, LastHp = e.Hp };
            if (e is Building b) parts = ModelLibrary.ForBuilding(b.Def, team, ck, b.W, b.H);
            else parts = ModelLibrary.ForUnit(((Unit)e).Def, team, ck);
            v.Parts = parts;
            v.Go = new GameObject((e.IsBuilding ? "B_" : "U_") + e.DefId + "_" + e.Id);
            v.Go.transform.SetParent(_root, false);
            var rs = new List<MeshRenderer>();
            v.Body = Part(v.Go.transform, "Body", parts.Body, Vector3.zero, rs);
            if (parts.Turret != null) v.Turret = Part(v.Go.transform, "Turret", parts.Turret, parts.TurretPos, rs);
            if (parts.Rotor != null) v.Rotor = Part(v.Go.transform, "Rotor", parts.Rotor, parts.RotorPos, rs);
            if (parts.Extra != null) v.Extra = Part(v.Go.transform, "Extra", parts.Extra, parts.ExtraPos, rs);
            if (parts.Anim.Count > 0)
            {
                v.AnimT = new Transform[parts.Anim.Count];
                for (int i = 0; i < parts.Anim.Count; i++)
                {
                    var a = parts.Anim[i];
                    var parent = a.Parent == AnimParent.Turret && v.Turret != null ? v.Turret
                        : a.Parent == AnimParent.Rotor && v.Rotor != null ? v.Rotor
                        : a.Parent == AnimParent.Extra && v.Extra != null ? v.Extra : v.Body;
                    var lp = OnBody(v, a.Parent) ? parts.ParentPos(a.Parent) + a.LocalPos : a.LocalPos;
                    v.AnimT[i] = Part(parent, a.Kind.ToString(), a.Mesh, lp, rs);
                }
            }
            v.Renderers = rs.ToArray();
            v.Visible = true;
            float yaw = 90f - e.Facing * Mathf.Rad2Deg;
            v.SmoothYaw = yaw; v.SmoothTurretYaw = 90f - e.TurretFacing * Mathf.Rad2Deg;
            v.SmoothPos = Target(e, 1f);
            v.LastPos = v.SmoothPos; v.TrailPos = v.SmoothPos; v.TrackPos = v.SmoothPos;
            v.Go.transform.position = v.SmoothPos;
            v.SetTint(Color.white);
            return v;
        }

        static Transform Part(Transform parent, string name, Mesh mesh, Vector3 pos, List<MeshRenderer> rs)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = Materials.Unit;
            rs.Add(mr);
            return go.transform;
        }

        Vector3 Target(Entity e, float alpha)
        {
            var m = _w.Map;
            if (e is Building b)
            {
                var c = b.Center;
                float gh = Conv.Ground(m, c.X, c.Y);
                if (b.Def.OnWater) gh = Mathf.Max(gh, m.LevelAt(b.Origin.X, b.Origin.Y) * Conv.LevelHeight - 0.1f);
                return new Vector3(c.X, gh, c.Y);
            }
            var u = (Unit)e;
            var p = Vec2.Lerp(u.PrevPos, u.Pos, alpha);
            float h = Conv.Ground(m, p.X, p.Y);
            if (u.Def.Category == UnitCategory.Naval) h = Mathf.Max(h, m.LevelAt((int)p.X, (int)p.Y) * Conv.LevelHeight - 0.12f);
            if (_w.Map.Get((int)p.X, (int)p.Y) == Terrain.Bridge && !u.IsAir) h = Mathf.Max(h, m.LevelAt((int)p.X, (int)p.Y) * Conv.LevelHeight + 0.16f);
            h += u.IsAir ? u.Height * 0.9f : OnRepairPad(u, p);
            if (u.Def.Locomotor == Locomotor.Submarine && u.Submerged) h -= 0.25f;
            return new Vector3(p.X, h, p.Y);
        }

        /// <summary>How far a repair pad lifts the vehicle that drives across it.</summary>
        float OnRepairPad(Unit u, Vec2 p)
        {
            if (u.Def.Category != UnitCategory.Vehicle) return 0f;
            if (OnRefinery(u) is Building r)
            {
                var ahead = Vec2.FromAngle(u.Facing) * Axle;
                return (RampHeight(r, p + ahead) + RampHeight(r, p - ahead)) * 0.5f;
            }
            var b = _w.BuildingAtCell((int)p.X, (int)p.Y);
            if (b == null || b.Def.Role != BuildingRole.RepairDepot) return 0f;
            return Vec2.Distance(p, b.Center) < 0.9f ? 0.13f : 0.08f;
        }

        const float Axle = 0.4f;

        /// <summary>The refinery that this harvester is driving across.</summary>
        Building OnRefinery(Unit u) => u.ServiceStep != ServiceSystem.None && _w.GetBuilding(u.ServiceId) is Building b && b.Def.Role == BuildingRole.Refinery ? b : null;

        /// <summary>Height of the lane in front of a refinery, as built in Tools/BlenderModels/structures.py.</summary>
        static float RampHeight(Building r, Vec2 p)
        {
            float across = Mathf.Abs(p.X - r.Center.X), y = p.Y - r.Origin.Y;
            float h = across < 0.85f ? 0.24f : across < 1.49f ? Mathf.Lerp(0.24f, 0.08f, (across - 0.85f) / 0.64f) : Mathf.Lerp(0.08f, 0f, (across - 1.49f) / 0.15f);
            return h * Mathf.Clamp01((y + 0.1f) / 0.35f);         // over the front edge when both ends are blocked
        }

        /// <summary>
        /// The load of a harvester: it rises while ore comes in, and on the platform of a refinery the bed tips back and the
        /// load slides out over the tailgate into the pit.
        /// </summary>
        void Haul(EntityView v, Unit u, float time, float dt)
        {
            float fill = Mathf.Clamp01(u.Cargo / Mathf.Max(1f, u.Def.HarvestCapacity));
            v.Fill = Mathf.MoveTowards(v.Fill, fill, dt * 0.8f);
            if (u.Cargo > 0) v.RichFill = u.CargoValue / u.Cargo > 1.5f;
            bool dumping = u.ServiceStep == ServiceSystem.Inside && u.Cargo > 0;
            float before = v.Tip;
            v.Tip = Mathf.MoveTowards(v.Tip, dumping ? 50f : 0f, dt * (dumping ? 85f : 60f));
            if (v.Extra != null) v.Extra.localRotation = Quaternion.Euler(-v.Tip, 0, 0);
            if (!v.Visible) return;
            if (dumping && before < 24f && v.Tip >= 24f) AudioManager.PlayAt("unload", v.Go.transform.position, 0.55f);
            if (Fx == null || time < v.NextGrain) return;
            var ore = v.RichFill ? new Color(0.35f, 0.65f, 1f) : new Color(0.86f, 0.70f, 0.26f);
            var right = v.Go.transform.right; var fwd = v.Go.transform.forward;
            if (dumping && v.Tip > 24f)
            {
                v.NextGrain = time + 0.03f;
                var lip = v.Extra != null ? v.Extra.TransformPoint(new Vector3(0, 0.05f, -0.05f)) : v.Go.transform.TransformPoint(new Vector3(0, 0.3f, -0.55f));
                for (int i = 0; i < 2; i++)
                    Fx.Emit(lip + right * Random.Range(-0.24f, 0.24f) + Vector3.up * Random.Range(0f, 0.08f), -fwd * Random.Range(0.1f, 0.5f) + Vector3.down * Random.Range(0.1f, 0.5f), 0.26f, Random.Range(0.025f, 0.05f), ore.Mul(Random.Range(0.75f, 1.1f)), ore, false, 0, 5f);
                if (Random.value < 0.3f)
                {
                    var dust = new Color(0.72f, 0.62f, 0.45f, 0.28f);
                    Fx.Emit(lip - fwd * 0.12f + right * Random.Range(-0.25f, 0.25f) + Vector3.down * 0.05f, new Vector3(Random.Range(-0.15f, 0.15f), 0.25f, Random.Range(-0.15f, 0.15f)), 1.1f, 0.12f, dust, dust.WithA(0f), false, 0.3f, 0, 0.6f, FxRenderer.Puff);
                }
            }
            else if (u.HState == HarvestState.Harvesting && !u.Moving && u.Cargo < u.Def.HarvestCapacity)
            {
                // from the drum over the cab into the bed
                v.NextGrain = time + 0.07f;
                Fx.Emit(v.Go.transform.TransformPoint(new Vector3(Random.Range(-0.2f, 0.2f), 0.18f, 0.6f)), Vector3.up * Random.Range(2.3f, 2.6f) - fwd * 1.35f, 0.5f, Random.Range(0.022f, 0.04f), ore.Mul(Random.Range(0.75f, 1.1f)), ore, false, 0, 7.5f);
            }
        }

        /// <summary>Aircraft models are centred on their fuselage: on the ground they have to stand on their wheels.</summary>
        static float WheelHeight(EntityView v, Unit u)
        {
            float near = 1f - Mathf.Clamp01(u.Height / 0.6f);
            return near <= 0f ? 0f : (0.1f - v.Parts.Body.bounds.min.y) * near;
        }

        /// <summary>Called once per rendered frame. alpha = fraction of the way to the next simulation tick.</summary>
        public void Sync(float alpha, float dt, float time)
        {
            foreach (var v in _hiddenDying) v.SetVisible(true);
            _alive.Clear();
            foreach (var u in _w.Units) { if (!u.Dead) { _alive.Add(u.Id); SyncEntity(u, alpha, dt, time); } }
            foreach (var b in _w.Buildings) { if (!b.Dead) { _alive.Add(b.Id); SyncEntity(b, alpha, dt, time); } }

            _remove.Clear();
            foreach (var kv in Views) if (!_alive.Contains(kv.Key)) _remove.Add(kv.Key);
            foreach (var id in _remove)
            {
                var v = Views[id];
                Views.Remove(id);
                if (v.Visible && _killed.Contains(id)) StartDeath(v); else Object.Destroy(v.Go);
            }
            _killed.Clear();
            FindWrecks();
            for (int i = _dying.Count - 1; i >= 0; i--)
            {
                var v = _dying[i];
                v.Dying -= dt;
                UpdateDeath(v, dt);
                if (v.Dying <= 0) { Object.Destroy(v.Go); _dying.RemoveAt(i); }
            }
            _hiddenDying.Clear();
        }

        /// <summary>
        /// Hides units and wrecks that cover the unit the camera follows. Call every frame after <see cref="Sync"/>, which
        /// shows them again.
        /// </summary>
        public void ClearView(Vector3 camera, EntityView unit, float radius)
        {
            foreach (var kv in Views)
                if (kv.Value != unit && !kv.Value.IsBuilding && Covers(kv.Value, camera, unit, radius)) kv.Value.SetVisible(false);
            foreach (var v in _dying)
                if (!v.IsBuilding && Covers(v, camera, unit, radius)) { v.SetVisible(false); _hiddenDying.Add(v); }
        }

        readonly List<EntityView> _hiddenDying = new List<EntityView>();

        /// <summary>True if a view is nearer to the camera than the unit and overlaps it on the screen.</summary>
        static bool Covers(EntityView v, Vector3 camera, EntityView unit, float radius)
        {
            if (!v.Visible) return false;
            var to = v.Go.transform.position + Vector3.up * v.Parts.Height * 0.5f - camera;
            var toUnit = unit.SmoothPos + Vector3.up * unit.Parts.Height * 0.5f - camera;
            float d = to.magnitude, du = toUnit.magnitude;
            if (d >= du) return false;
            var ud = Catalog.Unit(v.DefId);
            float r = Mathf.Max(v.Parts.Height * 0.5f, ud != null && ud.Category == UnitCategory.Infantry ? 0.15f : 0.55f);
            if (d < r + 0.3f) return true;
            return Vector3.Angle(to, toUnit) < (Mathf.Atan(r / d) + Mathf.Atan(radius / du) * 0.7f) * Mathf.Rad2Deg;
        }

        // ---------------------------------------------------------------- wrecks
        readonly HashSet<int> _wrecksShown = new HashSet<int>();

        /// <summary>
        /// A destroyed vehicle keeps its burnt-out view as long as the wreck can be salvaged. Wrecks that were left out of
        /// sight, or come from a saved game, get a view when somebody first sees the place.
        /// </summary>
        void FindWrecks()
        {
            var wrecks = _w.Field.State.Wrecks;
            if (wrecks.Count == 0) { _wrecksShown.Clear(); return; }
            _wrecksShown.Clear();
            foreach (var v in _dying) if (v.Wreck != null) _wrecksShown.Add(v.Wreck.Id);
            foreach (var wr in wrecks)
            {
                if (_wrecksShown.Contains(wr.Id)) continue;
                EntityView view = null;
                foreach (var v in _dying)
                    if (v.Wreck == null && v.Death == DeathStyle.Wreck && v.DefId == wr.DefId && Vec2.SqrDistance(Conv.ToSim(v.Go.transform.position), wr.Pos) < 1.5f) { view = v; break; }
                if (view != null) { view.Wreck = wr; continue; }
                if (!RevealAll && !_w.Fog.IsVisible(LocalTeam, wr.Pos)) continue;
                var def = Catalog.Unit(wr.DefId);
                if (def == null) continue;
                view = Create(new Unit { Id = -wr.Id, Owner = -1, DefId = wr.DefId, Def = def, Pos = wr.Pos, PrevPos = wr.Pos, Facing = wr.Facing, TurretFacing = wr.Facing + 0.6f });
                view.Go.transform.rotation = Quaternion.Euler(3f, view.SmoothYaw, -4f);
                if (view.Turret != null) view.Turret.localRotation = Quaternion.Euler(8f, -35f, 6f);
                view.SetTint(new Color(0.16f, 0.14f, 0.13f));
                view.Death = DeathStyle.Wreck; view.Dying = 4f; view.DeathTime = 20f; view.NextPuff = 20f; view.Wreck = wr;
                _dying.Add(view);
            }
        }

        // ---------------------------------------------------------------- destruction

        void StartDeath(EntityView v)
        {
            var ud = v.IsBuilding ? null : Catalog.Unit(v.DefId);
            var fwd = v.Go.transform.forward;
            v.NextPuff = 0;
            v.Death = v.IsBuilding ? DeathStyle.Collapse : ud == null ? DeathStyle.Wreck
                : ud.Category == UnitCategory.Infantry ? DeathStyle.Fall : ud.Category == UnitCategory.Aircraft ? DeathStyle.Crash
                : ud.Category == UnitCategory.Naval ? DeathStyle.Sink : DeathStyle.Wreck;
            switch (v.Death)
            {
                case DeathStyle.Collapse: v.Dying = 2.6f; v.SetTint(new Color(0.75f, 0.7f, 0.66f), 0.9f); break;
                case DeathStyle.Fall: v.Dying = 5f; v.DeathSpin = new Vector3(Random.value < 0.5f ? -86f : 82f, v.SmoothYaw + Random.Range(-25f, 25f), 0); break;
                case DeathStyle.Crash:
                    v.Dying = 6f; v.SetTint(new Color(0.4f, 0.36f, 0.34f));
                    v.DeathVel = fwd * (ud.Locomotor == Locomotor.Helicopter ? 0.8f : 2.6f);
                    v.DeathSpin = new Vector3(18f, Random.value < 0.5f ? -170f : 170f, Random.Range(-60f, 60f));
                    break;
                case DeathStyle.Sink:
                    v.Dying = 5f; v.SetTint(new Color(0.5f, 0.47f, 0.45f));
                    v.DeathSpin = new Vector3(Random.Range(-9f, -5f), 0, Random.value < 0.5f ? -7f : 7f);
                    break;
                default:
                    v.Dying = 9f; v.SetTint(new Color(0.16f, 0.14f, 0.13f));
                    v.Go.transform.rotation *= Quaternion.Euler(Random.Range(-4f, 4f), 0, Random.Range(-6f, 6f));
                    // the turret is knocked off its ring
                    if (v.Turret != null) { v.Turret.localRotation *= Quaternion.Euler(Random.Range(-14f, 14f), Random.Range(-50f, 50f), Random.Range(-16f, 16f)); v.Turret.localPosition += new Vector3(Random.Range(-0.08f, 0.08f), 0.02f, Random.Range(-0.1f, 0.05f)); }
                    break;
            }
            _dying.Add(v);
        }

        void UpdateDeath(EntityView v, float dt)
        {
            var tf = v.Go.transform;
            v.DeathTime += dt;
            if (dt <= 0) return;
            bool puff = Fx != null && v.DeathTime >= v.NextPuff && !_hiddenDying.Contains(v);     // smoke in front of the camera hides as much as the wreck
            switch (v.Death)
            {
                case DeathStyle.Fall:
                    tf.rotation = Quaternion.Slerp(tf.rotation, Quaternion.Euler(v.DeathSpin.x, v.DeathSpin.y, 0), dt * 9f);
                    if (v.Dying < 1.2f) tf.position += Vector3.down * dt * 0.18f;
                    break;

                case DeathStyle.Crash:
                {
                    var p = tf.position;
                    float g = Conv.Ground(_w.Map, p.x, p.z);
                    if (v.DeathSpin != Vector3.zero)
                    {
                        v.DeathVel += Vector3.down * 5.5f * dt;
                        tf.position = p + v.DeathVel * dt;
                        tf.rotation *= Quaternion.Euler(v.DeathSpin * dt);
                        if (puff) { v.NextPuff = v.DeathTime + 0.05f; Fx.Smoke(p, 0.16f, new Color(0.12f, 0.11f, 0.1f, 0.8f)); Fx.Fire(p, 0.14f); }
                        if (tf.position.y <= g + 0.06f)
                        {
                            tf.position = new Vector3(p.x, g + 0.05f, p.z);
                            v.DeathSpin = Vector3.zero;
                            v.Dying = 4.5f;
                            v.SetTint(new Color(0.15f, 0.13f, 0.12f));
                            if (Fx != null)
                            {
                                var t = _w.Map.Get((int)p.x, (int)p.z);
                                if (t == Terrain.Water) { Fx.Splash(tf.position, 1.6f); v.Dying = 1.5f; AudioManager.PlayAt("splash", p, 1f); }
                                else { Fx.Explosion(tf.position + Vector3.up * 0.1f, 1.1f); AudioManager.PlayAt("explosion_medium", p, 0.9f, 1f, 5); }
                            }
                        }
                    }
                    else
                    {
                        if (puff && v.Dying > 1.2f) { v.NextPuff = v.DeathTime + 0.14f; Fx.Smoke(p + Vector3.up * 0.15f, 0.18f, new Color(0.13f, 0.12f, 0.11f, 0.7f)); Fx.Fire(p + Vector3.up * 0.1f, 0.14f); }
                        if (v.Dying < 1.5f) tf.position += Vector3.down * dt * 0.3f;
                    }
                    break;
                }

                case DeathStyle.Sink:
                    tf.rotation *= Quaternion.Euler(v.DeathSpin * dt);
                    tf.position += Vector3.down * dt * (0.05f + v.DeathTime * 0.07f);
                    if (puff)
                    {
                        v.NextPuff = v.DeathTime + 0.1f;
                        var p = tf.position + tf.rotation * new Vector3(Random.Range(-0.2f, 0.2f), 0, Random.Range(-0.6f, 0.6f));
                        if (v.DeathTime < 3f) Fx.Smoke(p + Vector3.up * 0.3f, 0.22f, new Color(0.13f, 0.12f, 0.11f, 0.7f));
                        p.y = _w.Map.LevelAt((int)p.x, (int)p.z) * Conv.LevelHeight;
                        Fx.Emit(p, Vector3.up * 0.1f, 1.2f, 0.12f, new Color(0.9f, 0.95f, 1f, 0.6f), new Color(0.9f, 0.95f, 1f, 0f), false, 0.3f, 0, 0, FxRenderer.Puff);
                    }
                    break;

                case DeathStyle.Collapse:
                {
                    // Drops storey by storey: a shudder, then an accelerating fall behind a wall of dust.
                    float h = Mathf.Max(0.4f, v.Parts.Height), t = Mathf.Clamp01((v.DeathTime - 0.25f) / 1.9f);
                    if (v.DeathSpin == Vector3.zero) { v.DeathSpin = new Vector3(Random.Range(-7f, 7f), 0.01f, Random.Range(-7f, 7f)); v.LastPos = tf.position; }
                    float shake = (1f - t) * 0.035f;
                    tf.position = v.LastPos + new Vector3(Random.Range(-shake, shake), -h * 1.05f * t * t, Random.Range(-shake, shake));
                    tf.rotation = Quaternion.Euler(v.DeathSpin.x * t, 0, v.DeathSpin.z * t);
                    if (puff && v.DeathTime < 2.3f)
                    {
                        v.NextPuff = v.DeathTime + 0.045f;
                        var b = Catalog.Building(v.DefId);
                        float w = (b != null ? b.Width : 2) * 0.5f, l = (b != null ? b.Height : 2) * 0.5f;
                        var o = new Vector3(Random.Range(-w, w), 0.15f, Random.Range(-l, l));
                        if (Random.value < 0.7f) { if (Random.value < 0.5f) o.x = Mathf.Sign(o.x) * w; else o.z = Mathf.Sign(o.z) * l; }
                        var c = new Color(0.52f, 0.48f, 0.43f, 0.7f);
                        Fx.Emit(v.LastPos + o, new Vector3(o.x * 0.7f, 0.5f + Random.value * 0.6f, o.z * 0.7f), 1.7f + Random.value, 0.3f, c, c.WithA(0f), false, 0.55f, -0.1f, 1.2f, FxRenderer.Puff);
                        if (Random.value < 0.14f) Fx.Explosion(v.LastPos + new Vector3(o.x * 0.7f, h * (1f - t) * 0.6f + 0.1f, o.z * 0.7f), 0.55f + Random.value * 0.4f);
                    }
                    break;
                }

                default:
                    if (puff && v.Dying > 2f)
                    {
                        v.NextPuff = v.DeathTime + 0.12f;
                        var p = tf.position + new Vector3(Random.Range(-0.15f, 0.15f), v.Parts.Height * 0.55f, Random.Range(-0.15f, 0.15f));
                        float k = Mathf.Clamp01((v.Dying - 2f) / 5f);
                        Fx.Smoke(p, 0.13f + 0.1f * k, new Color(0.11f, 0.10f, 0.09f, 0.35f + 0.4f * k));
                        if (k > 0.25f) Fx.Fire(p, 0.08f + 0.1f * k);
                    }
                    if (v.Wreck != null)
                    {
                        // Stays until it is gone from the battlefield: salvaged at once, rusted away slowly.
                        if (_w.Field.State.Wrecks.Contains(v.Wreck)) v.Dying = Mathf.Max(v.Dying, 1.9f);
                        else if (v.Wreck.TimeLeft > 0) v.Dying = 0;
                    }
                    if (v.Dying < 1.8f) tf.position += Vector3.down * dt * 0.3f;
                    break;
            }
        }

        /// <summary>Dust, track marks and wakes behind moving units.</summary>
        void Trail(EntityView v, Unit u, float moved)
        {
            if (Fx == null || u.IsAir) return;
            var p = v.Go.transform.position;
            if (u.Def.Category == UnitCategory.Naval)
            {
                v.DustDist += moved;
                if (v.DustDist < 0.16f || (u.Def.Locomotor == Locomotor.Submarine && u.Submerged)) return;
                v.DustDist = 0;
                var right = v.Go.transform.right; var back = v.Go.transform.forward * -(u.Radius * 0.9f);
                var foam = new Color(0.88f, 0.95f, 0.98f, 0.4f);
                float y = _w.Map.LevelAt((int)p.x, (int)p.z) * Conv.LevelHeight - 0.03f;
                for (int s = -1; s <= 1; s += 2)
                    Fx.Emit(new Vector3(p.x, y, p.z) + back + right * s * u.Radius * 0.25f, right * s * 0.22f, 1.8f, 0.07f, foam, foam.WithA(0f), false, 0.14f, 0, 0, FxRenderer.Puff);
                return;
            }
            if (u.Def.Category != UnitCategory.Vehicle) return;
            v.TrackDist += moved; v.DustDist += moved;
            if (v.TrackDist > 0.28f)
            {
                bool tracked = u.Def.Locomotor == Locomotor.Tracked;
                Fx.Decals.AddTracks(v.TrackPos, p, Mathf.Max(0.12f, u.Radius * 0.55f), tracked ? 0.075f : 0.04f);
                v.TrackDist = 0; v.TrackPos = p;
            }
            if (v.DustDist > 0.3f)
            {
                v.DustDist = 0;
                var t = _w.Map.Get((int)p.x, (int)p.z);
                if (t == Terrain.Bridge || t == Terrain.Shallow) return;
                float a = t == Terrain.Road ? 0.12f : t == Terrain.Grass && _w.Map.Theme == MapTheme.Temperate ? 0.2f : 0.38f;
                var c = Fx.Dust(p);
                Fx.Emit(p - v.Go.transform.forward * u.Radius * 0.9f + new Vector3(Random.Range(-0.12f, 0.12f), 0.06f, Random.Range(-0.12f, 0.12f)), new Vector3(0.05f, 0.18f, 0), 1.1f + Random.value * 0.5f, 0.1f, c.WithA(a), c.WithA(0f), false, 0.22f, 0, 0.5f, FxRenderer.Puff);
            }
        }

        /// <summary>Steam and smoke from working power stations, refineries and factories.</summary>
        void Chimney(EntityView v, Building b, float time)
        {
            if (Fx == null || time < v.NextPuff) return;
            v.NextPuff = time + Random.Range(0.35f, 0.6f);
            var role = b.Def.Role;
            Color c; float size = 0.16f;
            if (role == BuildingRole.Power || role == BuildingRole.AdvancedPower) { if (b.Def.Faction != FactionId.Dominion && b.Def.Faction != FactionId.Militia && b.Def.Faction != FactionId.Warlords) return; c = new Color(0.9f, 0.92f, 0.94f, 0.4f); size = 0.24f; }
            else if (role == BuildingRole.Refinery) c = new Color(0.42f, 0.39f, 0.35f, 0.4f);
            else if (role == BuildingRole.Factory || role == BuildingRole.AdvancedFactory) c = new Color(0.4f, 0.4f, 0.41f, 0.3f);
            else return;
            var top = v.Parts.SmokePoint;
            Fx.Emit(v.Go.transform.TransformPoint(top), new Vector3(0.14f, 0.45f, 0.05f), 3.2f, size, c, c.WithA(0f), false, 0.16f, 0, 0.12f, FxRenderer.Puff);
        }

        /// <summary>Soot and holes grow with the damage; below half health rubble gathers around the walls.</summary>
        void Batter(EntityView v, Building b)
        {
            if (!IsVisible(b) || b.IsWallLike) return;
            v.Damage = Mathf.InverseLerp(0.8f, 0.05f, b.HpRatio);
            int stage = b.HpRatio > 0.52f ? 0 : b.HpRatio > 0.27f ? 1 : 2;
            if (v.DebrisStage > 0 && b.HpRatio > 0.52f && b.HpRatio < 0.56f) stage = v.DebrisStage;      // no flicker at the edge
            if (stage == v.DebrisStage) return;
            v.DebrisStage = stage;
            if (v.Debris != null) { Object.Destroy(v.Debris.GetComponent<MeshFilter>().sharedMesh); Object.Destroy(v.Debris.gameObject); v.Debris = null; }
            if (stage == 0) return;
            var mb = new MeshBuilder();
            var centre = v.Go.transform.position;
            for (int i = 0; i < (b.W + b.H) * stage; i++)
            {
                float h = Mathf.Repeat(Mathf.Sin(b.Id * 12.9f + i * 78.2f) * 43758.5f, 1f), k = Mathf.Repeat(h * 57.3f, 1f);
                int side = (int)(k * 3.99f);
                float t = h - 0.5f;
                float x = side < 2 ? t * b.W : (side == 2 ? -0.47f : 0.47f) * b.W, z = side >= 2 ? t * b.H : (side == 0 ? -0.47f : 0.47f) * b.H;
                var at = new Vector3(x, Conv.Ground(_w.Map, centre.x + x, centre.z + z) - centre.y, z);
                if (!b.Def.OnWater) Scenery.Append(mb, "rubble", k, at, h * 360f, Vector3.one * (0.4f + 0.3f * k), Color.gray, Color.gray, 0.7f);
            }
            if (mb.V.Count == 0) return;
            var mesh = new Mesh { name = "debris" };
            mb.Fill(mesh);
            var rs = new List<MeshRenderer>();
            v.Debris = Part(v.Go.transform, "Debris", mesh, Vector3.zero, rs);
        }

        void SyncEntity(Entity e, float alpha, float dt, float time)
        {
            if (!Views.TryGetValue(e.Id, out var v) || v.Owner != e.Owner || v.DefId != e.DefId)
            {
                if (v != null) { if (v.Debris != null) Object.Destroy(v.Debris.GetComponent<MeshFilter>().sharedMesh); Object.Destroy(v.Go); }
                v = Create(e);
                Views[e.Id] = v;
            }
            bool vis = IsVisible(e);
            if (e.IsBuilding)
            {
                if (vis) v.EverSeen = true;
                var b = (Building)e;
                // Structures stay visible (as last seen) once discovered.
                if (!vis && v.EverSeen && _w.Fog.IsExplored(LocalTeam, b.Origin)) vis = true;
            }
            v.SetVisible(vis);
            if (!vis) return;

            if (e.Hp < v.LastHp - 0.5f) v.Flash = 0.12f;
            v.LastHp = e.Hp;
            if (e.SinceFired < 0.05f) v.Recoil = 1f;
            v.Flash -= dt; v.Recoil = Mathf.Max(0, v.Recoil - dt * 6f);

            Color tint = Color.white;
            if (e.Disabled) tint = new Color(0.6f, 0.75f, 1.3f);
            if (v.Flash > 0) tint = new Color(1.5f, 1.45f, 1.4f);
            if (e is Building bb)
            {
                if (!bb.Powered && bb.Def.Power < 0 && bb.Operational) tint *= 0.7f;
                if (bb.Selling) tint = Color.Lerp(tint, new Color(1.2f, 1.0f, 0.4f), 0.4f);
            }
            if (e is Unit su && su.Def.Locomotor == Locomotor.Submarine && su.Submerged) tint *= 0.55f;
            else if (e is Unit st && _w.Combat.IsStealthed(st)) tint = new Color(tint.r * 0.6f, tint.g * 0.7f, tint.b * 0.9f);
            // Projected copies: only their own side sees that they are not real.
            if (e is Unit copy && copy.CopyTimer > 0 && (RevealAll || _w.TeamOf(e.Owner) == LocalTeam)) { float k = 1f + 0.12f * Mathf.Sin(time * 7f + e.Id); tint = new Color(0.55f * k, 1.25f * k, 1.35f * k); }
            else if (e.HackTimer > 0) { float k = 0.5f + 0.5f * Mathf.Sin(time * 9f); tint = Color.Lerp(tint, new Color(1.1f, 0.7f, 1.5f), 0.25f + 0.35f * k); }
            if (e is Building hurt && hurt.BuildUp >= 1f) Batter(v, hurt);
            v.SetTint(tint, v.Damage);

            var tf = v.Go.transform;
            var target = Target(e, alpha);
            if (e is Building b2)
            {
                tf.position = target;
                float s = Mathf.Clamp01(b2.BuildUp);
                float sell = b2.Selling ? 1f - Mathf.Clamp01(b2.SellTimer / 1.2f) : 1f;
                float sy = Mathf.Max(0.04f, Mathf.Min(s, sell));
                tf.localScale = new Vector3(1, sy, 1);
                if (v.Turret != null)
                {
                    float ty = 90f - e.TurretFacing * Mathf.Rad2Deg;
                    v.SmoothTurretYaw = Mathf.MoveTowardsAngle(v.SmoothTurretYaw, ty, dt * 400f);
                    v.Turret.localRotation = Quaternion.Euler(0, v.SmoothTurretYaw, 0);
                    v.Turret.localPosition = v.Parts.TurretPos - (Quaternion.Euler(0, v.SmoothTurretYaw, 0) * Vector3.forward) * v.Recoil * 0.06f;
                }
                if (v.Extra != null)
                {
                    if (b2.Def.Role == BuildingRole.Gate)
                    {
                        float target2 = b2.GateOpen ? -0.75f : 0f;
                        var lp = v.Extra.localPosition;
                        lp.y = Mathf.MoveTowards(lp.y, v.Parts.ExtraPos.y + target2, dt * 1.5f);
                        v.Extra.localPosition = lp;
                    }
                    else if (v.Parts.ExtraSpins)
                    {
                        float speed = b2.Def.Role == BuildingRole.ConstructionYard ? 12f : 60f;
                        // The arm of a repair pad only works while a vehicle stands under it.
                        if (b2.Def.Role == BuildingRole.RepairDepot)
                        {
                            if (b2.Operational && _w.Service.Guest(b2)?.ServiceStep == ServiceSystem.Inside) v.Extra.localRotation *= Quaternion.Euler(0, dt * 70f, 0);
                        }
                        else if (b2.Operational && (b2.Powered || b2.Def.Power >= 0)) v.Extra.localRotation = Quaternion.Euler(0, time * speed + b2.Id * 37f, 0);
                    }
                    else if (b2.Def.Role == BuildingRole.Superweapon)
                    {
                        // Hammerfall missile rises as the weapon charges.
                        var p = _w.GetPlayer(b2.Owner);
                        float frac = 0f;
                        if (p != null && b2.Def.Power_Kind.HasValue) frac = _w.Powers.ChargeFraction(p, b2.Def.Power_Kind.Value);
                        v.Extra.localPosition = v.Parts.ExtraPos + Vector3.up * frac * 1.1f;
                    }
                }
                if (b2.Operational && b2.BuildUp >= 1f && (b2.Powered || b2.Def.Power >= 0)) Chimney(v, b2, time);
                if (v.AnimT != null)
                    Animate(v, 0f, b2.Operational && b2.BuildUp >= 1f && (b2.Powered || b2.Def.Power >= 0), time, dt);
                return;
            }

            var u = (Unit)e;
            // smooth position (interpolation already handles tick spacing; small extra smoothing hides teleports)
            if ((v.SmoothPos - target).sqrMagnitude > 9f) v.SmoothPos = target;
            v.SmoothPos = Vector3.Lerp(v.SmoothPos, target, 1f - Mathf.Exp(-dt * 30f));
            float yaw = 90f - u.Facing * Mathf.Rad2Deg;
            float prevYaw = v.SmoothYaw;
            v.SmoothYaw = Mathf.MoveTowardsAngle(v.SmoothYaw, yaw, dt * 540f);
            float turnRate = Mathf.DeltaAngle(prevYaw, v.SmoothYaw) / Mathf.Max(dt, 0.001f);
            var pos = v.SmoothPos;
            var rot = Quaternion.Euler(0, v.SmoothYaw, 0);
            bool moving = u.Moving && u.Speed > 0.05f;
            if (v.Parts.Infantry)
            {
                if (moving) pos.y += Mathf.Abs(Mathf.Sin(time * 11f + u.Id)) * 0.04f;
                if (u.SuppressedTimer > 0) rot *= Quaternion.Euler(25, 0, 0);
            }
            else if (u.IsAir)
            {
                pos.y += WheelHeight(v, u);
                v.Bank = Mathf.Lerp(v.Bank, Mathf.Clamp(-turnRate * 0.12f, -35f, 35f), dt * 4f);
                if (u.Def.Locomotor == Locomotor.Helicopter)
                {
                    if (u.AState != AirState.Docked) pos.y += Mathf.Sin(time * 2f + u.Id) * 0.03f;
                    rot *= Quaternion.Euler(moving && u.AState != AirState.Docked ? 8f : 0f, 0, v.Bank * 0.4f);
                }
                else rot *= Quaternion.Euler(0, 0, v.Bank);
            }
            else if (u.Def.Category == UnitCategory.Naval)
            {
                pos.y += Mathf.Sin(time * 1.5f + u.Id) * 0.025f;
                rot *= Quaternion.Euler(Mathf.Sin(time * 1.1f + u.Id) * 2f, 0, Mathf.Sin(time * 0.9f + u.Id * 2) * 2.5f);
            }
            else if (moving)
            {
                rot *= Quaternion.Euler(Mathf.Sin(time * 9f + u.Id) * 0.6f, 0, 0);
            }
            if (u.Def.Has(UnitAbility.Harvester))
            {
                float up = 0f;
                if (OnRefinery(u) is Building r)
                {
                    var at = Vec2.Lerp(u.PrevPos, u.Pos, alpha); var ahead = Vec2.FromAngle(u.Facing) * Axle;
                    up = Mathf.Atan2(RampHeight(r, at + ahead) - RampHeight(r, at - ahead), Axle * 2f) * Mathf.Rad2Deg;
                }
                v.Pitch = Mathf.Lerp(v.Pitch, up, 1f - Mathf.Exp(-dt * 14f));
                rot *= Quaternion.Euler(-v.Pitch, 0, 0);
            }
            tf.position = pos;
            tf.rotation = rot;
            var step = v.SmoothPos - v.TrailPos; step.y = 0;
            v.TrailPos = v.SmoothPos;
            float moved = step.magnitude;
            if (moved > 1f) { v.TrackPos = pos; v.TrackDist = 0; }
            else if (moved > 0.0005f) Trail(v, u, moved);

            if (v.Turret != null)
            {
                float ty = 90f - u.TurretFacing * Mathf.Rad2Deg;
                v.SmoothTurretYaw = Mathf.MoveTowardsAngle(v.SmoothTurretYaw, ty, dt * 400f);
                // turret rotation is in world yaw; convert to local relative to the chassis
                v.Turret.localRotation = Quaternion.Euler(0, Mathf.DeltaAngle(v.SmoothYaw, v.SmoothTurretYaw), 0);
                v.Turret.localPosition = v.Parts.TurretPos + Quaternion.Euler(0, Mathf.DeltaAngle(v.SmoothYaw, v.SmoothTurretYaw), 0) * Vector3.back * v.Recoil * 0.06f;
            }
            if (v.Rotor != null)
            {
                float spin = u.AState == AirState.Docked ? 60f : 1400f;
                v.Rotor.localRotation = Quaternion.Euler(0, time * spin + u.Id * 13f, 0);
            }
            if (v.Extra != null && u.Def.Category == UnitCategory.Naval)
                v.Extra.localRotation = Quaternion.Euler(0, 180f + Mathf.DeltaAngle(v.SmoothYaw, v.SmoothTurretYaw) * 0.5f, 0);
            if (u.Def.Has(UnitAbility.Harvester)) Haul(v, u, time, dt);
            if (v.AnimT != null)
            {
                // Signed ground speed along the unit's facing, measured from the drawn position.
                var delta = v.SmoothPos - v.LastPos; delta.y = 0;
                float along = dt > 0 && delta.sqrMagnitude < 4f ? Vector3.Dot(delta, rot * Vector3.forward) : 0f;
                v.LastPos = v.SmoothPos;
                v.Dist += along;
                float spd = dt > 0 ? along / dt : 0f;
                Animate(v, spd, !(u.IsAir && u.AState == AirState.Docked), time, dt);
            }
        }

        /// <summary>Drives imported models' animated pieces. speed is ground speed in cells per second.</summary>
        static void Animate(EntityView v, float speed, bool active, float time, float dt)
        {
            var anim = v.Parts.Anim;
            bool walking = Mathf.Abs(speed) > 0.08f;
            v.Stride = Mathf.MoveTowards(v.Stride, walking ? 1f : 0f, dt * 5f);
            // About one full step cycle per 0.55 cells for infantry.
            v.Walk += Mathf.Abs(speed) * dt * (Mathf.PI * 2f / 0.55f);
            float swing = Mathf.Sin(v.Walk) * v.Stride;
            float breathe = Mathf.Sin(time * 1.7f + v.Id) * (1f - v.Stride);
            for (int i = 0; i < anim.Count; i++)
            {
                var a = anim[i]; var t = v.AnimT[i];
                if (t == null) continue;
                float ph = a.Phase * Mathf.PI * 2f;
                switch (a.Kind)
                {
                    case AnimKind.Wheel:
                        t.localRotation = Quaternion.Euler(v.Dist / Mathf.Max(0.01f, a.Param) * Mathf.Rad2Deg, 0, 0); break;
                    case AnimKind.LegL: t.localRotation = Quaternion.Euler(swing * a.Param, 0, 0); break;
                    case AnimKind.LegR: t.localRotation = Quaternion.Euler(-swing * a.Param, 0, 0); break;
                    case AnimKind.ArmL: t.localRotation = Quaternion.Euler(-swing * a.Param + breathe * 2f, 0, 0); break;
                    case AnimKind.ArmR: t.localRotation = Quaternion.Euler(swing * a.Param + breathe * 2f, 0, 0); break;
                    case AnimKind.Aim:
                        t.localRotation = Quaternion.Euler(-v.Recoil * a.Param + Mathf.Sin(v.Walk * 2f) * 2.5f * v.Stride + breathe * 1.2f, Mathf.Sin(v.Walk) * 3f * v.Stride, 0);
                        break;
                    case AnimKind.Recoil:
                        t.localPosition = RestPos(v, a) + Vector3.back * v.Recoil * a.Param; break;
                    case AnimKind.Spin:
                        if (active) t.localRotation = Quaternion.Euler(0, a.Param * dt, 0) * t.localRotation; break;
                    case AnimKind.SpinX:
                        if (active) t.localRotation = Quaternion.Euler(a.Param * dt, 0, 0) * t.localRotation; break;
                    case AnimKind.Blink:
                        {
                            bool on = active && Mathf.Repeat(time * a.Param + a.Phase, 1f) < 0.5f;
                            if (t.gameObject.activeSelf != on) t.gameObject.SetActive(on);
                            break;
                        }
                    case AnimKind.Rock:
                        if (active) t.localRotation = Quaternion.Euler(Mathf.Sin(time * 2f + ph) * a.Param, 0, 0); break;
                    case AnimKind.Wave:
                        t.localRotation = Quaternion.Euler(0, Mathf.Sin(time * 5f + ph + v.Id) * a.Param + Mathf.Sin(time * 8.3f + ph) * a.Param * 0.4f, 0); break;
                    case AnimKind.TreadBottom:
                        t.localPosition = RestPos(v, a) + Vector3.back * Mathf.Repeat(v.Dist, a.Param); break;
                    case AnimKind.TreadTop:
                        t.localPosition = RestPos(v, a) + Vector3.forward * Mathf.Repeat(v.Dist, a.Param); break;
                    case AnimKind.Load:
                        {
                            bool shown = v.Fill > 0.01f && a.Phase >= 0.25f == v.RichFill;
                            if (t.gameObject.activeSelf != shown) t.gameObject.SetActive(shown);
                            if (!shown) break;
                            // While it is dumped the rest gathers at the tailgate.
                            float slide = Mathf.Clamp01(v.Tip / 50f) * (1f - v.Fill);
                            t.localScale = new Vector3(1f, v.Fill, 1f - 0.5f * slide);
                            t.localPosition = RestPos(v, a) + Vector3.back * 0.15f * slide;
                            break;
                        }
                    case AnimKind.Gate:
                        t.localRotation = Quaternion.Euler(v.Tip * a.Param, 0, 0); break;
                    case AnimKind.Bob:
                        {
                            float amp = active ? 1f : 0f;
                            t.localPosition = RestPos(v, a) + Vector3.up * (Mathf.Sin(time * 3f + ph) * 0.5f + 0.5f) * a.Param * amp;
                            break;
                        }
                }
            }
        }

        static Vector3 RestPos(EntityView v, AnimPart a) => OnBody(v, a.Parent) ? v.Parts.ParentPos(a.Parent) + a.LocalPos : a.LocalPos;

        static bool OnBody(EntityView v, AnimParent p) => p == AnimParent.Body
            || (p == AnimParent.Turret && v.Turret == null) || (p == AnimParent.Rotor && v.Rotor == null) || (p == AnimParent.Extra && v.Extra == null);

        public void Clear()
        {
            foreach (var v in Views.Values) Object.Destroy(v.Go);
            foreach (var v in _dying) Object.Destroy(v.Go);
            Views.Clear(); _dying.Clear();
        }
    }
}
