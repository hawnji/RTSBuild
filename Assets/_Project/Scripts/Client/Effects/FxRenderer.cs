using System.Collections.Generic;
using RTS.Sim;
using UnityEngine;
using Terrain = RTS.Sim.Terrain;
using FogMode = RTS.Sim.FogMode;

namespace RTS.Client
{
    /// <summary>
    /// Batched particle and line effects. Every particle, tracer, beam and projectile is written into two dynamic
    /// meshes per frame (alpha-blended and additive), so the whole effects layer costs two draw calls.
    /// </summary>
    public class FxRenderer
    {
        struct Particle
        {
            public Vector3 Pos, Vel;
            public float Life, MaxLife, Size, Grow, Gravity, Drag;
            public Color C0, C1;
            public bool Add, Streak;
            public byte Kind;            // Plain, Puff or Flame
            public float Seed, Delay;
        }

        /// <summary>A tumbling piece of wreckage.</summary>
        struct Chunk
        {
            public Vector3 Pos, Vel, Spin, Rot, Size;
            public float Life;
            public Color C;
            public bool Burning, Landed;
        }

        // particle looks, understood by RTSTransparent.shader and RTSAdditive.shader
        public const byte Plain = 0, Puff = 1, Flame = 2;

        struct Line
        {
            public Vector3 A, B;
            public float Life, MaxLife, Width;
            public Color C;
            public bool Add;
        }

        readonly List<Particle> _p = new List<Particle>(4096);
        readonly List<Line> _l = new List<Line>(512);
        readonly MeshBuilder _alpha = new MeshBuilder(), _add = new MeshBuilder();
        readonly List<Chunk> _chunks = new List<Chunk>(160);
        readonly MeshBuilder _solid = new MeshBuilder();
        readonly Mesh _solidMesh;
        public readonly GroundDecals Decals;
        readonly Mesh _alphaMesh, _addMesh;
        readonly GameObject _alphaGo, _addGo;
        readonly World _w;
        public int MaxParticles = 5000;
        public float Quality = 1f;     // 0.5 = low effects

        public FxRenderer(World w, Transform parent)
        {
            _w = w;
            _alphaMesh = new Mesh { name = "fx_alpha" }; _alphaMesh.MarkDynamic();
            _addMesh = new Mesh { name = "fx_add" }; _addMesh.MarkDynamic();
            _alphaGo = MakeGo("FX Alpha", _alphaMesh, Materials.FxAlpha, parent);
            _addGo = MakeGo("FX Additive", _addMesh, Materials.FxAdditive, parent);
            _solidMesh = new Mesh { name = "fx_solid" }; _solidMesh.MarkDynamic();
            MakeGo("FX Debris", _solidMesh, Materials.Lit, parent).GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            Decals = new GroundDecals(w.Map, parent);
        }

        static GameObject MakeGo(string n, Mesh m, Material mat, Transform parent)
        {
            var go = new GameObject(n);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = m;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return go;
        }

        // ---------------------------------------------------------------- emitters
        public void Emit(Vector3 pos, Vector3 vel, float life, float size, Color c0, Color c1, bool add, float grow = 0, float gravity = 0, float drag = 0, byte kind = Plain, float delay = 0, bool streak = false)
        {
            if (_p.Count >= MaxParticles) return;
            _p.Add(new Particle { Pos = pos, Vel = vel, Life = life, MaxLife = life, Size = size, Grow = grow, C0 = c0, C1 = c1, Add = add, Gravity = gravity, Drag = drag, Kind = kind, Seed = Random.value, Delay = delay, Streak = streak });
        }

        public void LineFx(Vector3 a, Vector3 b, float life, float width, Color c, bool add = true)
        {
            if (_l.Count > 600) return;
            _l.Add(new Line { A = a, B = b, Life = life, MaxLife = life, Width = width, C = c, Add = add });
        }

        int N(int n) => Mathf.Max(1, Mathf.RoundToInt(n * Quality));

        static readonly Color FireHot = new Color(1f, 0.66f, 0.24f, 0.8f), FireCool = new Color(0.85f, 0.2f, 0.04f, 0f);

        /// <summary>Fireball, rolling smoke, sparks, wreckage, a ground flash and a scorch mark, scaled by size.</summary>
        public void Explosion(Vector3 p, float size, bool debris = true)
        {
            size = Mathf.Max(0.3f, size);
            float ground = Conv.Ground(_w.Map, p.x, p.z);
            bool low = p.y - ground < 0.8f;
            // flash
            Emit(p + Vector3.up * 0.15f * size, Vector3.zero, 0.10f, size * 0.55f, new Color(1f, 0.85f, 0.6f, 0.6f), new Color(1f, 0.6f, 0.2f, 0f), true, size * 3f);
            // glow thrown on the surroundings
            Emit(p + Vector3.up * 0.1f, Vector3.zero, 0.45f, size * 1.8f, new Color(1f, 0.5f, 0.18f, 0.07f), new Color(1f, 0.3f, 0.1f, 0f), true, size * 0.6f);
            // fireball
            for (int i = 0; i < N((int)(5 + size * 6)); i++)
            {
                var d = Random.insideUnitSphere; d.y = Mathf.Abs(d.y) * 0.9f + 0.15f;
                Emit(p + d * 0.16f * size, d * (1.1f + size * 1.3f), 0.45f + Random.value * 0.4f + size * 0.06f, 0.24f * size + 0.1f, FireHot, FireCool, true, size * 0.75f, -0.8f, 3.2f, Flame, Random.value * 0.06f);
            }
            // smoke that rises out of the fireball
            for (int i = 0; i < N((int)(4 + size * 5)); i++)
            {
                var d = Random.insideUnitSphere; d.y = Mathf.Abs(d.y) * 0.7f + 0.35f;
                float g = Random.Range(0.10f, 0.22f);
                Emit(p + d * 0.25f * size, d * (0.7f + size * 0.55f), 1.1f + Random.value * 1.1f + Mathf.Min(size, 2f) * 0.2f, 0.2f * Mathf.Min(size, 2f) + 0.12f, new Color(g + 0.05f, g * 0.96f + 0.05f, g * 0.92f + 0.05f, 0.6f), new Color(0.40f, 0.39f, 0.37f, 0f), false, Mathf.Min(size, 1.8f) * 0.3f, -0.35f, 1.4f, Puff, 0.05f + Random.value * 0.15f);
            }
            // sparks
            for (int i = 0; i < N((int)(5 + size * 7)); i++)
            {
                var d = Random.insideUnitSphere; d.y = Mathf.Abs(d.y) + 0.5f;
                Emit(p, d * (3.2f + size * 2.4f), 0.35f + Random.value * 0.5f, 0.035f, new Color(1f, 0.82f, 0.45f), new Color(1f, 0.3f, 0.05f, 0f), true, 0, 9.8f, 0.8f, Plain, 0, true);
            }
            if (low)
            {
                // dust skirt rolling outward along the ground
                int n = N((int)(6 + size * 6));
                for (int i = 0; i < n; i++)
                {
                    float a = (i + Random.value) * Mathf.PI * 2f / n;
                    var d = new Vector3(Mathf.Cos(a), 0.12f, Mathf.Sin(a));
                    Emit(new Vector3(p.x, ground + 0.1f, p.z) + d * 0.2f * size, d * (1.6f + size * 1.5f), 0.7f + Random.value * 0.5f, 0.14f * size + 0.08f, Dust(p).WithA(0.5f), Dust(p).WithA(0f), false, size * 0.5f, 0, 3.5f, Puff);
                }
                if (size > 0.45f) Decals.AddScorch(p.x + Random.Range(-0.1f, 0.1f), p.z + Random.Range(-0.1f, 0.1f), 0.32f + size * 0.42f);
            }
            if (debris && size > 0.7f) Debris(p, N((int)(2 + size * 4)), size);
        }

        /// <summary>Throws tumbling pieces of wreckage; the larger ones trail smoke.</summary>
        public void Debris(Vector3 p, int count, float power)
        {
            for (int i = 0; i < count && _chunks.Count < 150; i++)
            {
                var d = Random.insideUnitSphere; d.y = Mathf.Abs(d.y) + 0.9f;
                float s = Random.Range(0.03f, 0.075f) * Mathf.Clamp(0.7f + power * 0.35f, 0.7f, 1.9f);
                float g = Random.Range(0.08f, 0.24f);
                _chunks.Add(new Chunk
                {
                    Pos = p + d * 0.1f, Vel = d * Random.Range(1.8f, 3.2f + power * 0.7f), Spin = Random.insideUnitSphere * 900f, Rot = Random.insideUnitSphere * 180f,
                    Size = new Vector3(s * Random.Range(0.8f, 2.2f), s * 0.6f, s * Random.Range(0.8f, 1.6f)), Life = Random.Range(2.5f, 4.5f), C = new Color(g, g * 0.95f, g * 0.88f), Burning = i % 3 == 0,
                });
            }
        }

        /// <summary>Colour of dust kicked up at a position.</summary>
        public Color Dust(Vector3 p)
        {
            var t = _w.Map.Get(Mathf.FloorToInt(p.x), Mathf.FloorToInt(p.z));
            if (_w.Map.Theme == MapTheme.Winter || t == Terrain.Snow) return new Color(0.86f, 0.89f, 0.93f);
            if (_w.Map.Theme == MapTheme.Desert || t == Terrain.Sand) return new Color(0.74f, 0.64f, 0.46f);
            return new Color(0.50f, 0.43f, 0.33f);
        }

        public void Smoke(Vector3 p, float size, Color c)
        {
            Emit(p, new Vector3(Random.Range(-0.05f, 0.25f), 0.5f + Random.value * 0.3f, Random.Range(-0.12f, 0.12f)), 1.6f + Random.value, size, c, new Color(c.r + 0.12f, c.g + 0.12f, c.b + 0.12f, 0f), false, size * 0.7f, -0.1f, 0.4f, Puff);
        }

        public void Fire(Vector3 p, float size)
        {
            Emit(p + Random.insideUnitSphere * 0.1f, new Vector3(Random.Range(-0.1f, 0.15f), 0.8f + Random.value * 0.6f, 0), 0.45f + Random.value * 0.3f, size, FireHot, FireCool, true, -size * 0.5f, -0.5f, 0, Flame);
        }

        /// <summary>Muzzle flash: a tongue of flame along the barrel, a short glow and gun smoke for bigger weapons.</summary>
        public void Muzzle(Vector3 p, Vector3 dir, float size, Color c)
        {
            LineFx(p, p + dir * size * 2.6f, 0.07f, size * 0.7f, c);
            LineFx(p, p + dir * size * 1.5f, 0.05f, size * 0.35f, new Color(1f, 1f, 0.92f, 1f));
            Emit(p + dir * size * 0.5f, dir * 0.4f, 0.08f, size * 0.8f, c, c.WithA(0f), true, size * 2f);
            Emit(p, Vector3.zero, 0.12f, size * 2.4f, c.WithA(0.22f), c.WithA(0f), true);
            if (size > 0.28f)
                for (int i = 0; i < N(4); i++)
                    Emit(p + dir * size * i * 0.3f, dir * Random.Range(0.6f, 1.6f) + Random.insideUnitSphere * 0.25f, 0.7f + Random.value * 0.5f, size * 0.3f, new Color(0.62f, 0.6f, 0.56f, 0.45f), new Color(0.7f, 0.7f, 0.7f, 0f), false, size * 0.8f, -0.15f, 2.5f, Puff);
        }

        public void Sparks(Vector3 p, int n, Color c)
        {
            for (int i = 0; i < N(n); i++)
            {
                var d = Random.insideUnitSphere; d.y = Mathf.Abs(d.y) + 0.3f;
                Emit(p, d * 2.8f, 0.2f + Random.value * 0.2f, 0.022f, c, c.WithA(0f), true, 0, 7f, 0, Plain, 0, true);
            }
        }

        /// <summary>Small dirt kick where a bullet lands.</summary>
        public void DirtKick(Vector3 p)
        {
            var c = Dust(p);
            Emit(p, new Vector3(Random.Range(-0.2f, 0.2f), 0.9f + Random.value * 0.5f, Random.Range(-0.2f, 0.2f)), 0.4f, 0.05f, c.WithA(0.6f), c.WithA(0f), false, 0.25f, 1.5f, 1f, Puff);
        }

        public void Ring(Vector3 p, float radius, Color c, float life)
        {
            int seg = 28;
            for (int i = 0; i < seg; i++)
            {
                float a = i * Mathf.PI * 2 / seg;
                var d = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
                Emit(p + Vector3.up * 0.1f, d * radius / life, life, 0.35f, c, c.WithA(0f), true, 0.5f);
            }
        }

        public void Splash(Vector3 p, float size)
        {
            for (int i = 0; i < N(10); i++)
            {
                var d = Random.insideUnitCircle;
                Emit(p, new Vector3(d.x * 0.8f, 2.5f + Random.value * 1.5f, d.y * 0.8f) * size, 0.7f, 0.12f * size + 0.05f, new Color(0.85f, 0.92f, 1f, 0.8f), new Color(0.8f, 0.9f, 1f, 0f), false, 0.3f, 9f);
            }
        }

        // ---------------------------------------------------------------- per-frame
        public void Update(float dt, Camera cam, float alpha, ViewManager views)
        {
            // continuous effects: projectiles
            foreach (var pr in _w.Projectiles)
            {
                if (pr.Done) continue;
                var dir = (pr.Target - pr.Start).Normalized;
                var p2 = pr.Pos + dir * pr.Speed * World.Dt * alpha;
                if (views != null && !views.RevealAll && !_w.Fog.IsVisible(views.LocalTeam, p2)) continue;
                float gh = Conv.Ground(_w.Map, p2);
                var wp = new Vector3(p2.X, gh + 0.3f + pr.Height, p2.Y);
                var back = new Vector3(dir.X, 0, dir.Y);
                switch (pr.Kind)
                {
                    case ProjectileKind.Shell:
                    case ProjectileKind.Bullet:
                        PushLine(_add, cam, wp - back * 0.55f, wp, 0.05f, new Color(1f, 0.8f, 0.42f, 0.95f));
                        PushBillboard(_add, cam, wp, 0.07f, new Color(1f, 0.9f, 0.6f, 0.9f));
                        break;
                    case ProjectileKind.Ballistic:
                    case ProjectileKind.Bomb:
                        PushBillboard(_add, cam, wp, 0.12f, new Color(1f, 0.7f, 0.3f, 0.9f));
                        if (Random.value < 0.5f * Quality) Smoke(wp, 0.12f, new Color(0.5f, 0.5f, 0.5f, 0.35f));
                        break;
                    case ProjectileKind.Missile:
                        PushLine(_alpha, cam, wp - back * 0.3f, wp, 0.06f, new Color(0.85f, 0.85f, 0.85f, 1f));
                        PushBillboard(_add, cam, wp - back * 0.3f, 0.12f, new Color(1f, 0.6f, 0.2f, 1f));
                        if (Random.value < Quality) Emit(wp - back * 0.3f, Vector3.up * 0.1f, 0.8f, 0.08f, new Color(0.82f, 0.82f, 0.82f, 0.7f), new Color(0.7f, 0.7f, 0.7f, 0f), false, 0.22f, 0, 0, Puff);
                        break;
                    case ProjectileKind.Torpedo:
                        wp.y = Conv.Ground(_w.Map, p2) + 0.25f;
                        if (Random.value < 0.6f) Emit(wp, Vector3.up * 0.1f, 0.6f, 0.1f, new Color(0.85f, 0.95f, 1f, 0.6f), new Color(1, 1, 1, 0), false, 0.2f);
                        break;
                    case ProjectileKind.Flame:
                        Fire(wp, 0.18f);
                        break;
                    default:
                        PushBillboard(_add, cam, wp, 0.1f, new Color(1f, 0.9f, 0.6f, 1f));
                        break;
                }
            }

            // fires on the ground
            foreach (var f in _w.Fires)
            {
                if (Random.value < dt * 20f * f.Radius * Quality)
                {
                    var o = Random.insideUnitCircle * f.Radius;
                    var p = new Vector3(f.Pos.X + o.x, 0, f.Pos.Y + o.y);
                    p.y = Conv.Ground(_w.Map, p.x, p.z) + 0.05f;
                    Fire(p, 0.25f);
                    if (Random.value < 0.3f) Smoke(p + Vector3.up * 0.3f, 0.3f, new Color(0.15f, 0.13f, 0.12f, 0.5f));
                }
            }

            // simulate particles
            for (int i = _p.Count - 1; i >= 0; i--)
            {
                var p = _p[i];
                if (p.Delay > 0) { p.Delay -= dt; _p[i] = p; continue; }
                p.Life -= dt;
                if (p.Life <= 0) { _p[i] = _p[_p.Count - 1]; _p.RemoveAt(_p.Count - 1); continue; }
                p.Vel.y -= p.Gravity * dt;
                if (p.Drag > 0) p.Vel *= Mathf.Max(0, 1f - p.Drag * dt);
                p.Pos += p.Vel * dt;
                p.Size = Mathf.Max(0.01f, p.Size + p.Grow * dt);
                _p[i] = p;
                float t = 1f - p.Life / p.MaxLife;
                var col = Color.Lerp(p.C0, p.C1, t);
                if (p.Streak) PushLine(p.Add ? _add : _alpha, cam, p.Pos - p.Vel * 0.035f, p.Pos, p.Size, col);
                else PushBillboard(p.Add ? _add : _alpha, cam, p.Pos, p.Size, col, p.Kind, p.Seed, t);
            }
            for (int i = _l.Count - 1; i >= 0; i--)
            {
                var l = _l[i];
                l.Life -= dt;
                if (l.Life <= 0) { _l.RemoveAt(i); continue; }
                _l[i] = l;
                PushLine(l.Add ? _add : _alpha, cam, l.A, l.B, l.Width, l.C.WithA(l.C.a * (l.Life / l.MaxLife)));
            }
            UpdateDebris(dt);
            Decals.Update(dt);
            _alpha.Fill(_alphaMesh); _alpha.Clear();
            _add.Fill(_addMesh); _add.Clear();
            // Effects can be anywhere on the map; keep bounds large so they are never culled.
            var big = new Bounds(new Vector3(_w.Map.Width * 0.5f, 0, _w.Map.Height * 0.5f), new Vector3(_w.Map.Width + 50, 60, _w.Map.Height + 50));
            _alphaMesh.bounds = big; _addMesh.bounds = big;
        }

        void UpdateDebris(float dt)
        {
            _solid.Clear();
            for (int i = _chunks.Count - 1; i >= 0; i--)
            {
                var c = _chunks[i];
                c.Life -= dt;
                if (c.Life <= 0) { _chunks.RemoveAt(i); continue; }
                if (!c.Landed)
                {
                    c.Vel.y -= 9.8f * dt;
                    c.Pos += c.Vel * dt;
                    c.Rot += c.Spin * dt;
                    float g = Conv.Ground(_w.Map, c.Pos.x, c.Pos.z) + c.Size.y * 0.5f;
                    if (c.Pos.y < g && c.Vel.y < 0)
                    {
                        c.Pos.y = g;
                        if (c.Vel.y > -1.2f) { c.Landed = true; c.Rot = new Vector3(0, c.Rot.y, 0); }
                        else { c.Vel = new Vector3(c.Vel.x * 0.5f, -c.Vel.y * 0.32f, c.Vel.z * 0.5f); c.Spin *= 0.4f; }
                    }
                    if (c.Burning && dt > 0 && Random.value < 0.45f * Quality)
                        Emit(c.Pos, Vector3.up * 0.15f, 0.7f, 0.05f, new Color(0.2f, 0.19f, 0.18f, 0.6f), new Color(0.35f, 0.35f, 0.35f, 0f), false, 0.16f, 0, 0, Puff);
                }
                else if (c.Life < 0.6f) c.Pos.y -= dt * 0.15f;
                _chunks[i] = c;
                _solid.Push(c.Pos, Quaternion.Euler(c.Rot), Vector3.one);
                _solid.Box(Vector3.zero, c.Size, c.C, null, true);
                _solid.Pop();
            }
            if (_chunks.Count == 0 && _solidMesh.vertexCount == 0) return;
            _solid.Fill(_solidMesh);
        }

        // Soft edges hide the outer part of each quad, so quads are drawn larger to keep the intended visible size.
        const float SoftBillboard = 1.4f, SoftLine = 1.7f;

        static void PushBillboard(MeshBuilder mb, Camera cam, Vector3 p, float s, Color c, byte kind = Plain, float seed = 0, float age = 0)
        {
            s *= SoftBillboard;
            p -= cam.transform.forward * Mathf.Min(s * 0.8f, 2.5f);      // towards the camera, so the ground does not slice through the glow
            p.y += s * 0.35f * Mathf.Clamp01(1f + cam.transform.forward.y / 0.7f);       // a view along the ground needs it lifted instead
            var r = cam.transform.right * s; var u = cam.transform.up * s;
            Color32 cc = c;
            int i = mb.V.Count;
            mb.V.Add(p - r - u); mb.V.Add(p - r + u); mb.V.Add(p + r + u); mb.V.Add(p + r - u);
            mb.UV.Add(new Vector2(-1, -1)); mb.UV.Add(new Vector2(-1, 1)); mb.UV.Add(new Vector2(1, 1)); mb.UV.Add(new Vector2(1, -1));
            var fx = new Vector2(seed, kind + Mathf.Clamp(age, 0f, 0.99f) * (kind > 0 ? 1f : 0f));
            mb.UV1.Add(fx); mb.UV1.Add(fx); mb.UV1.Add(fx); mb.UV1.Add(fx);
            var n = -cam.transform.forward;
            mb.N.Add(n); mb.N.Add(n); mb.N.Add(n); mb.N.Add(n);
            mb.C.Add(cc); mb.C.Add(cc); mb.C.Add(cc); mb.C.Add(cc);
            mb.T.Add(i); mb.T.Add(i + 1); mb.T.Add(i + 2); mb.T.Add(i); mb.T.Add(i + 2); mb.T.Add(i + 3);
        }

        static void PushLine(MeshBuilder mb, Camera cam, Vector3 a, Vector3 b, float w, Color c)
        {
            var dir = b - a;
            var side = Vector3.Cross(dir, cam.transform.forward).normalized * w * 0.5f * SoftLine;
            Color32 cc = c;
            int i = mb.V.Count;
            mb.V.Add(a - side); mb.V.Add(a + side); mb.V.Add(b + side); mb.V.Add(b - side);
            mb.UV.Add(new Vector2(0, -1)); mb.UV.Add(new Vector2(0, 1)); mb.UV.Add(new Vector2(0, 1)); mb.UV.Add(new Vector2(0, -1));
            mb.UV1.Add(Vector2.zero); mb.UV1.Add(Vector2.zero); mb.UV1.Add(Vector2.zero); mb.UV1.Add(Vector2.zero);
            var n = -cam.transform.forward;
            mb.N.Add(n); mb.N.Add(n); mb.N.Add(n); mb.N.Add(n);
            mb.C.Add(cc); mb.C.Add(cc); mb.C.Add(cc); mb.C.Add(cc);
            mb.T.Add(i); mb.T.Add(i + 1); mb.T.Add(i + 2); mb.T.Add(i); mb.T.Add(i + 2); mb.T.Add(i + 3);
        }

        public void Clear() { _p.Clear(); _l.Clear(); _chunks.Clear(); }
        public int ParticleCount => _p.Count;
    }
}
