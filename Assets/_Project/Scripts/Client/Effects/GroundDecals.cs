using System.Collections.Generic;
using RTS.Sim;
using UnityEngine;
using Terrain = RTS.Sim.Terrain;

namespace RTS.Client
{
    /// <summary>
    /// Marks left on the ground: scorch from explosions and vehicle tracks. They follow the terrain, fade with age and
    /// share one mesh that is rebuilt a few times per second at most.
    /// </summary>
    public class GroundDecals
    {
        struct Scorch { public Vector2 P; public float R, Born, Life, Seed, A; public Color C; }
        struct Track { public Vector2 A, B; public float W, Born; }

        const int MaxScorch = 160, MaxTracks = 1400;
        const float TrackLife = 13f;
        readonly List<Scorch> _s = new List<Scorch>();
        readonly Queue<Track> _t = new Queue<Track>();
        readonly MeshBuilder _mb = new MeshBuilder();
        readonly Mesh _mesh;
        readonly MapData _m;
        float _time, _next;
        bool _dirty;

        public GroundDecals(MapData m, Transform parent)
        {
            _m = m;
            _mesh = new Mesh { name = "decals" }; _mesh.MarkDynamic();
            var go = new GameObject("Ground Decals");
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = _mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = Materials.Decal;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        static bool Wet(Terrain t) => t == Terrain.Water || t == Terrain.Shallow || t == Terrain.Bridge;

        public void AddScorch(float x, float z, float radius, float strength = 0.75f, float life = 70f)
        {
            if (Wet(_m.Get(Mathf.FloorToInt(x), Mathf.FloorToInt(z)))) return;
            radius = Mathf.Min(radius, 1.6f);
            // repeated hits renew an existing mark instead of stacking into a solid black patch
            for (int i = 0; i < _s.Count; i++)
                if ((_s[i].P - new Vector2(x, z)).sqrMagnitude < radius * radius * 0.5f && _s[i].R >= radius * 0.9f) { var o = _s[i]; o.Born = Mathf.Max(o.Born, _time - o.Life * 0.3f); _s[i] = o; return; }
            if (_s.Count >= MaxScorch) _s.RemoveAt(0);
            _s.Add(new Scorch { P = new Vector2(x, z), R = radius * 1.25f, Born = _time, Life = life, Seed = Random.value, A = strength * 0.62f, C = new Color(0.11f, 0.095f, 0.08f) });
            _dirty = true;
        }

        /// <summary>One stretch of a pair of wheel or track marks.</summary>
        public void AddTracks(Vector3 from, Vector3 to, float halfGauge, float width)
        {
            var d = new Vector2(to.x - from.x, to.z - from.z);
            if (d.sqrMagnitude < 0.0001f || d.sqrMagnitude > 1f) return;
            var t = _m.Get(Mathf.FloorToInt(to.x), Mathf.FloorToInt(to.z));
            if (Wet(t) || t == Terrain.Road || t == Terrain.Rock) return;
            var side = new Vector2(-d.y, d.x).normalized * halfGauge;
            Vector2 a = new Vector2(from.x, from.z), b = new Vector2(to.x, to.z) + d * 0.08f;
            while (_t.Count >= MaxTracks) _t.Dequeue();
            _t.Enqueue(new Track { A = a + side, B = b + side, W = width, Born = _time });
            _t.Enqueue(new Track { A = a - side, B = b - side, W = width, Born = _time });
            _dirty = true;
        }

        Vector3 G(Vector2 p) => new Vector3(p.x, Conv.Ground(_m, p.x, p.y) + 0.03f, p.y);

        public void Update(float dt)
        {
            _time += dt;
            if (_time < _next || (!_dirty && _s.Count == 0 && _t.Count == 0)) return;
            _next = _time + (_dirty ? 0.1f : 0.5f);
            _dirty = false;
            while (_t.Count > 0 && _time - _t.Peek().Born > TrackLife) _t.Dequeue();
            _s.RemoveAll(s => _time - s.Born > s.Life);
            _mb.Clear();
            foreach (var k in _t)
            {
                float a = 0.2f * Mathf.Clamp01((TrackLife - (_time - k.Born)) / TrackLife * 1.5f);
                var dir = (k.B - k.A).normalized; var n = new Vector2(-dir.y, dir.x) * k.W;
                int i = _mb.V.Count;
                _mb.V.Add(G(k.A - n)); _mb.V.Add(G(k.A + n)); _mb.V.Add(G(k.B + n)); _mb.V.Add(G(k.B - n));
                _mb.UV.Add(new Vector2(0, -1)); _mb.UV.Add(new Vector2(0, 1)); _mb.UV.Add(new Vector2(0, 1)); _mb.UV.Add(new Vector2(0, -1));
                Color32 c = _m.Theme == MapTheme.Winter ? new Color(0.42f, 0.46f, 0.54f, a * 0.9f) : new Color(0.09f, 0.07f, 0.05f, a);
                for (int v = 0; v < 4; v++) { _mb.C.Add(c); _mb.N.Add(Vector3.up); _mb.UV1.Add(Vector2.zero); }
                _mb.T.Add(i); _mb.T.Add(i + 1); _mb.T.Add(i + 2); _mb.T.Add(i); _mb.T.Add(i + 2); _mb.T.Add(i + 3);
            }
            foreach (var s in _s)
            {
                float age = _time - s.Born;
                Color32 c = s.C.WithA(s.A * Mathf.Clamp01((s.Life - age) / (s.Life * 0.4f)));
                int q = s.R > 1.2f ? 6 : 3;
                int i0 = _mb.V.Count;
                for (int y = 0; y <= q; y++)
                    for (int x = 0; x <= q; x++)
                    {
                        var uv = new Vector2(x * 2f / q - 1f, y * 2f / q - 1f);
                        _mb.V.Add(G(s.P + uv * s.R)); _mb.N.Add(Vector3.up); _mb.UV.Add(uv); _mb.UV1.Add(new Vector2(s.Seed, 3f)); _mb.C.Add(c);
                    }
                for (int y = 0; y < q; y++)
                    for (int x = 0; x < q; x++)
                    {
                        int a = i0 + y * (q + 1) + x, b = a + q + 1;
                        _mb.T.Add(a); _mb.T.Add(b); _mb.T.Add(b + 1); _mb.T.Add(a); _mb.T.Add(b + 1); _mb.T.Add(a + 1);
                    }
            }
            _mb.Fill(_mesh);
            _mesh.bounds = new Bounds(new Vector3(_m.Width * 0.5f, 0, _m.Height * 0.5f), new Vector3(_m.Width + 10, 30, _m.Height + 10));
        }
    }
}
