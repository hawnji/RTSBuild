using System.Collections.Generic;
using RTS.Sim;
using UnityEngine;
using Terrain = RTS.Sim.Terrain;
using FogMode = RTS.Sim.FogMode;

namespace RTS.Client
{
    /// <summary>Smooth visual height field derived from the simulation's discrete elevation levels.</summary>
    public class TerrainHeights
    {
        public static TerrainHeights Current;
        public readonly int W, H;
        readonly float[] _v;   // (W+1)*(H+1) vertex heights

        readonly System.Func<int, int, bool> _founded;   // cells with the foundation of a structure

        public TerrainHeights(MapData m, System.Func<int, int, bool> founded)
        {
            W = m.Width; H = m.Height;
            _v = new float[(W + 1) * (H + 1)];
            _founded = founded;
            Rebuild(m);
        }

        static float CellH(MapData m, int x, int y)
        {
            x = Mathf.Clamp(x, 0, m.Width - 1); y = Mathf.Clamp(y, 0, m.Height - 1);
            int i = y * m.Width + x;
            float h = m.Level[i] * Conv.LevelHeight;
            var t = m.Cells[i];
            if (t == Terrain.Water) h -= 0.45f;
            else if (t == Terrain.Shallow) h -= 0.2f;
            else if (t == Terrain.Bridge) h -= 0.45f;
            else if (t == Terrain.Mountain) h += 0.9f;
            return h;
        }

        static bool Is(MapData m, int x, int y) => m.InBounds(x, y) && m.Get(x, y) == Terrain.Bridge;
        static bool Dry(MapData m, int x, int y) => m.InBounds(x, y) && !TerrainRenderer.IsWet(m.Get(x, y));

        /// <summary>Works the heights out again. True when any of them changed.</summary>
        public bool Rebuild(MapData m)
        {
            bool changed = false;
            for (int y = 0; y <= H; y++)
                for (int x = 0; x <= W; x++)
                {
                    float a = CellH(m, x - 1, y - 1), b = CellH(m, x, y - 1), c = CellH(m, x - 1, y), d = CellH(m, x, y);
                    float h = (a + b + c + d) * 0.25f;
                    // The banks stay level where a bridge lands, so its deck meets the road.
                    if ((Is(m, x - 1, y - 1) || Is(m, x, y - 1) || Is(m, x - 1, y) || Is(m, x, y)) && (Dry(m, x - 1, y - 1) || Dry(m, x, y - 1) || Dry(m, x - 1, y) || Dry(m, x, y)))
                        h = Mathf.Max(h, m.LevelAt(Mathf.Clamp(x, 0, W - 1), Mathf.Clamp(y, 0, H - 1)) * Conv.LevelHeight - 0.02f);
                    // Structures stand on level ground: the slope of a ridge or a cliff beside them starts at their edge.
                    float floor = 0; int n = 0;
                    for (int k = 0; k < 4; k++)
                    {
                        int cx = x - 1 + (k & 1), cy = y - 1 + (k >> 1);
                        if (Dry(m, cx, cy) && _founded(cx, cy)) { floor += m.LevelAt(cx, cy) * Conv.LevelHeight; n++; }
                    }
                    if (n > 0) h = floor / n;
                    int i = y * (W + 1) + x;
                    if (_v[i] != h) { _v[i] = h; changed = true; }
                }
            return changed;
        }

        public float Vertex(int x, int y) => _v[Mathf.Clamp(y, 0, H) * (W + 1) + Mathf.Clamp(x, 0, W)];

        public float Sample(float x, float y)
        {
            x = Mathf.Clamp(x, 0, W - 0.001f); y = Mathf.Clamp(y, 0, H - 0.001f);
            int ix = (int)x, iy = (int)y; float fx = x - ix, fy = y - iy;
            float a = Vertex(ix, iy), b = Vertex(ix + 1, iy), c = Vertex(ix, iy + 1), d = Vertex(ix + 1, iy + 1);
            return Mathf.Lerp(Mathf.Lerp(a, b, fx), Mathf.Lerp(c, d, fx), fy);
        }
    }

    /// <summary>Builds and maintains chunked meshes for terrain, water, vegetation, rocks, bridges and ore.</summary>
    public class TerrainRenderer
    {
        const int Chunk = 32;
        readonly World _world;
        readonly MapData _m;
        readonly int[] _buildings;      // building id on each cell, 0 = none
        readonly BridgeSystem _bridges;
        readonly Transform _root;
        readonly TerrainHeights _h;
        readonly int _cw, _ch;
        readonly ChunkData[] _chunks;
        readonly MeshBuilder _mb = new MeshBuilder();
        readonly Material _groundMat;   // textured terrain material, or null for the flat vertex-colour look
        readonly Texture2D _cellTex;
        bool _built;
        int _scan;

        class ChunkData
        {
            public int X0, Y0;
            public MeshFilter Ground, Decor, Ore, Water;
            public int TerrainHash, OreHash, CoverHash;
        }

        public TerrainRenderer(World w, Transform parent)
        {
            var m = w.Map;
            _m = m;
            _buildings = w.BuildingGrid;
            _bridges = w.Bridges;
            _root = new GameObject("Terrain").transform;
            _root.SetParent(parent, false);
            _world = w;
            _h = new TerrainHeights(m, Founded);
            TerrainHeights.Current = _h;
            _groundMat = TerrainTextures.MaterialFor(m.Theme);
            if (_groundMat != null) _cellTex = TerrainTextures.CreateCellTexture(m);
            _cw = (m.Width + Chunk - 1) / Chunk; _ch = (m.Height + Chunk - 1) / Chunk;
            _chunks = new ChunkData[_cw * _ch];
            for (int cy = 0; cy < _ch; cy++)
                for (int cx = 0; cx < _cw; cx++)
                {
                    var c = new ChunkData { X0 = cx * Chunk, Y0 = cy * Chunk };
                    c.Ground = MakeFilter("Ground_" + cx + "_" + cy, _groundMat != null ? _groundMat : Materials.Lit);
                    c.Decor = MakeFilter("Decor_" + cx + "_" + cy, Materials.Decor);
                    c.Ore = MakeFilter("Ore_" + cx + "_" + cy, Materials.Decor);
                    c.Water = MakeFilter("Water_" + cx + "_" + cy, Materials.Water);
                    _chunks[cy * _cw + cx] = c;
                    BuildTerrain(c);
                    BuildOre(c);
                }
            BuildSkirt();
            _built = true;
        }

        MeshFilter MakeFilter(string name, Material mat)
        {
            var go = new GameObject(name);
            go.transform.SetParent(_root, false);
            var mf = go.AddComponent<MeshFilter>();
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            bool solid = mat != Materials.Water && mat != Materials.LitNoFog;
            mr.shadowCastingMode = solid ? UnityEngine.Rendering.ShadowCastingMode.On : UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = true;
            return mf;
        }

        static float Hash(int x, int y, int s = 0)
        {
            uint h = (uint)(x * 374761393 + y * 668265263 + s * 982451653);
            h = (h ^ (h >> 13)) * 1274126177u;
            return ((h ^ (h >> 16)) & 0xFFFF) / 65535f;
        }

        int TerrainHashOf(ChunkData c)
        {
            int h = 17;
            for (int y = c.Y0; y < Mathf.Min(c.Y0 + Chunk, _m.Height); y++)
                for (int x = c.X0; x < Mathf.Min(c.X0 + Chunk, _m.Width); x++)
                    h = h * 31 + (int)_m.Cells[y * _m.Width + x];
            return h;
        }

        int OreHashOf(ChunkData c)
        {
            int h = 17;
            for (int y = c.Y0; y < Mathf.Min(c.Y0 + Chunk, _m.Height); y++)
                for (int x = c.X0; x < Mathf.Min(c.X0 + Chunk, _m.Width); x++)
                    h = h * 31 + OreBucket(_m.Ore[y * _m.Width + x]);
            return h;
        }

        /// <summary>Changes when a structure appears or goes: nothing grows through its foundation.</summary>
        int CoverHashOf(ChunkData c)
        {
            int h = 17;
            for (int y = c.Y0; y < Mathf.Min(c.Y0 + Chunk, _m.Height); y++)
                for (int x = c.X0; x < Mathf.Min(c.X0 + Chunk, _m.Width); x++)
                    h = h * 31 + (Covered(x, y) ? 1 : 0);
            return h;
        }

        /// <summary>Walls and gates follow the ground, everything else needs a level floor.</summary>
        bool Founded(int x, int y)
        {
            int id = _buildings[y * _m.Width + x];
            var b = id != 0 ? _world.GetBuilding(id) : null;
            return b != null && !b.IsWallLike;
        }

        bool Covered(int x, int y) => _buildings[y * _m.Width + x] != 0;

        static int OreBucket(int ore) => ore <= 0 ? 0 : ore < 200 ? 1 : ore < 450 ? 2 : ore < 700 ? 3 : 4;

        /// <summary>Incrementally checks a couple of chunks per frame and rebuilds those whose cells changed.</summary>
        public void Update()
        {
            if (_chunks.Length == 0) return;
            for (int k = 0; k < 2; k++)
            {
                _scan = (_scan + 1) % _chunks.Length;
                var c = _chunks[_scan];
                bool cover = CoverHashOf(c) != c.CoverHash;
                bool ground = TerrainHashOf(c) != c.TerrainHash;
                if (ground || cover) ground |= _h.Rebuild(_m);
                if (ground)
                {
                    // Neighbouring chunks share edge vertices; rebuild them too so seams stay closed.
                    int cx = c.X0 / Chunk, cy = c.Y0 / Chunk;
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int nx = cx + dx, ny = cy + dy;
                            if (nx < 0 || ny < 0 || nx >= _cw || ny >= _ch) continue;
                            BuildTerrain(_chunks[ny * _cw + nx]);
                        }
                }
                if (cover && !ground) BuildDecor(c);
                if (cover || OreHashOf(c) != c.OreHash) BuildOre(c);
            }
        }

        public void ForceRefresh()
        {
            _h.Rebuild(_m);
            foreach (var c in _chunks) { BuildTerrain(c); BuildOre(c); }
        }

        Color CellColor(int x, int y, Terrain t)
        {
            var c = Palette.TerrainColor(t, _m.Theme);
            float n = Hash(x, y) * 0.10f - 0.05f;
            float n2 = Mathf.PerlinNoise(x * 0.11f + _m.Seed * 0.01f, y * 0.11f) * 0.12f - 0.06f;
            c = new Color(c.r + n + n2, c.g + n + n2 * 1.2f, c.b + n * 0.8f + n2 * 0.6f);
            int lvl = _m.LevelAt(x, y);
            c = c.Mul(1f + lvl * 0.04f);
            if (t == Terrain.Road && ((x + y) & 7) == 0) c = c.Mul(1.06f);
            return c;
        }

        void BuildTerrain(ChunkData c)
        {
            c.TerrainHash = TerrainHashOf(c);
            int x1 = Mathf.Min(c.X0 + Chunk, _m.Width), y1 = Mathf.Min(c.Y0 + Chunk, _m.Height);

            // ---- ground
            if (_built && _cellTex != null) TerrainTextures.UpdateCells(_cellTex, _m, c.X0, c.Y0, x1, y1);
            _mb.Clear();
            if (_groundMat != null) BuildGroundTextured(c, x1, y1);
            else BuildGroundFlat(c, x1, y1);
            Assign(c.Ground, "ground");

            // ---- water surface
            _mb.Clear();
            var wcol = Palette.TerrainColor(Terrain.Water, _m.Theme);
            if (_m.Theme == MapTheme.Winter) wcol = new Color(0.25f, 0.40f, 0.52f);
            for (int y = c.Y0; y < y1; y++)
                for (int x = c.X0; x < x1; x++)
                {
                    // The surface reaches one cell under the banks, so the shoreline is where the ground rises through it.
                    int lvl = WaterLevelAt(x, y);
                    if (lvl < 0) continue;
                    float wy = lvl * Conv.LevelHeight - 0.08f;
                    _mb.QuadRaw(new Vector3(x, wy, y), new Vector3(x, wy, y + 1), new Vector3(x + 1, wy, y + 1), new Vector3(x + 1, wy, y),
                        WaterCorner(x, y, wcol), WaterCorner(x, y + 1, wcol), WaterCorner(x + 1, y + 1, wcol), WaterCorner(x + 1, y, wcol));
                    _mb.UV.Add(Depth(x, y, wy)); _mb.UV.Add(Depth(x, y + 1, wy)); _mb.UV.Add(Depth(x + 1, y + 1, wy)); _mb.UV.Add(Depth(x + 1, y, wy));
                }
            Assign(c.Water, "water");

            BuildDecor(c);
        }

        /// <summary>Trees, rocks, mountains, bridges, rubble, cliff faces and grass.</summary>
        void BuildDecor(ChunkData c)
        {
            c.CoverHash = CoverHashOf(c);
            int x1 = Mathf.Min(c.X0 + Chunk, _m.Width), y1 = Mathf.Min(c.Y0 + Chunk, _m.Height);
            _mb.Clear();
            for (int y = c.Y0; y < y1; y++)
                for (int x = c.X0; x < x1; x++)
                {
                    var t = _m.Cells[y * _m.Width + x];
                    float gx = x + 0.5f, gy = y + 0.5f;
                    float gh = _h.Sample(gx, gy);
                    switch (t)
                    {
                        case Terrain.Forest:
                        {
                            int n = 2 + (int)(Hash(x, y, 1) * 2.5f);
                            for (int i = 0; i < n; i++)
                            {
                                float ox = Hash(x, y, 10 + i) * 0.8f + 0.1f, oy = Hash(x, y, 20 + i) * 0.8f + 0.1f;
                                float s = 0.7f + Hash(x, y, 30 + i) * 0.6f;
                                var tp = new Vector3(x + ox, _h.Sample(x + ox, y + oy) - 0.01f, y + oy);
                                float variant = Hash(x, y, 40 + i);
                                if (!SceneryTree(tp, s, variant, Hash(x, y, 45 + i))) Tree(tp, s, variant);
                            }
                            break;
                        }
                        case Terrain.Rock:
                        {
                            var rc = Palette.TerrainColor(Terrain.Rock, _m.Theme);
                            if (Piece(Hash(x, y, 2) > 0.7f ? "boulder_pile" : "rock", Hash(x, y, 50), new Vector3(x + 0.3f + Hash(x, y, 51) * 0.4f, gh - 0.03f, y + 0.3f + Hash(x, y, 52) * 0.4f),
                                Hash(x, y, 53) * 360f, 0.9f + Hash(x, y, 54) * 0.5f, rc, rc, 0.9f + Hash(x, y, 55) * 0.2f)) break;
                            int n = 1 + (int)(Hash(x, y, 2) * 2);
                            for (int i = 0; i < n; i++)
                            {
                                float ox = Hash(x, y, 50 + i) * 0.6f + 0.2f, oy = Hash(x, y, 60 + i) * 0.6f + 0.2f, s = 0.3f + Hash(x, y, 70 + i) * 0.35f;
                                _mb.Push(new Vector3(x + ox, _h.Sample(x + ox, y + oy) - 0.05f, y + oy), Hash(x, y, 80 + i) * 360f);
                                _mb.Taper(Vector3.zero, new Vector3(s * 1.6f, 0, s * 1.3f), new Vector3(s * 0.7f, 0, s * 0.6f), s, rc.Mul(0.9f + Hash(x, y, 90 + i) * 0.2f));
                                _mb.Pop();
                            }
                            break;
                        }
                        case Terrain.Mountain:
                        {
                            var mc = Palette.TerrainColor(Terrain.Mountain, _m.Theme);
                            float s = 0.9f + Hash(x, y, 3) * 0.5f;
                            bool snowy = _m.Theme == MapTheme.Winter || _m.Theme == MapTheme.Temperate && Hash(x, y, 6) > 0.6f;
                            var mrock = snowy ? Color.Lerp(mc, new Color(0.93f, 0.95f, 0.97f), _m.Theme == MapTheme.Winter ? 0.6f : 0.3f) : mc;
                            if (Piece("mountain", Hash(x, y, 4), new Vector3(gx, gh - 0.12f, gy), Hash(x, y, 4) * 360f, s, mrock, mrock, 0.85f + Hash(x, y, 5) * 0.2f)) break;
                            _mb.Push(new Vector3(gx, gh - 0.1f, gy), Hash(x, y, 4) * 360f);
                            _mb.Taper(Vector3.zero, new Vector3(1.2f, 0, 1.2f), new Vector3(0.35f * s, 0, 0.3f * s), 0.9f * s, mc.Mul(0.85f + Hash(x, y, 5) * 0.2f),
                                _m.Theme == MapTheme.Winter || _m.Theme == MapTheme.Temperate && Hash(x, y, 6) > 0.6f ? new Color(0.93f, 0.95f, 0.97f) : (Color?)null);
                            _mb.Pop();
                            break;
                        }
                        case Terrain.Cliff:
                        {
                            var cc = Palette.TerrainColor(Terrain.Cliff, _m.Theme);
                            if (Hash(x, y, 7) > 0.5f && Piece("cliff_rock", Hash(x, y, 8), new Vector3(gx, gh - 0.12f, gy), Hash(x, y, 8) * 360f, 1f, cc, cc, 0.85f)) break;
                            if (Hash(x, y, 7) > 0.5f)
                            {
                                _mb.Push(new Vector3(gx, gh - 0.15f, gy), Hash(x, y, 8) * 360f);
                                _mb.Taper(Vector3.zero, new Vector3(0.9f, 0, 0.8f), new Vector3(0.5f, 0, 0.4f), 0.45f, cc.Mul(0.85f));
                                _mb.Pop();
                            }
                            break;
                        }
                        case Terrain.Bridge:
                        {
                            float deck = Mathf.Max(_m.LevelAt(x, y) * Conv.LevelHeight + 0.1f, gh + 0.05f);
                            var wood = Palette.TerrainColor(Terrain.Bridge, _m.Theme);
                            bool horiz = BridgeAlongX(x, y);
                            if (Piece("bridge_deck", 0, new Vector3(gx, deck + 0.035f, gy), horiz ? 0f : 90f, 1f, wood, wood))
                            {
                                // railings only where the deck ends over water
                                for (int s = 0; s < 4; s++)
                                {
                                    var nb = _m.Get(x + (s == 1 ? 1 : s == 3 ? -1 : 0), y + (s == 0 ? 1 : s == 2 ? -1 : 0));
                                    if (nb == Terrain.Water || nb == Terrain.Shallow) Piece("bridge_rail", 0, new Vector3(gx, deck + 0.035f, gy), s * 90f, 1f, wood, wood);
                                }
                                if (((horiz ? x : y) & 1) == 0) Piece("bridge_pier", 0, new Vector3(gx, deck - 0.03f, gy), horiz ? 0f : 90f, 1f, wood, wood);
                                break;
                            }
                            _mb.Box(new Vector3(gx, deck, gy), new Vector3(1.02f, 0.12f, 1.02f), wood, wood.Mul(1.1f));
                            if (horiz)
                            {
                                _mb.Box(new Vector3(gx, deck + 0.14f, y + 0.05f), new Vector3(1.02f, 0.16f, 0.08f), wood.Mul(0.7f));
                                _mb.Box(new Vector3(gx, deck + 0.14f, y + 0.95f), new Vector3(1.02f, 0.16f, 0.08f), wood.Mul(0.7f));
                                if ((x & 1) == 0) _mb.Box(new Vector3(gx, deck - 0.5f, gy), new Vector3(0.2f, 1f, 0.6f), new Color(0.4f, 0.38f, 0.36f));
                            }
                            else
                            {
                                _mb.Box(new Vector3(x + 0.05f, deck + 0.14f, gy), new Vector3(0.08f, 0.16f, 1.02f), wood.Mul(0.7f));
                                _mb.Box(new Vector3(x + 0.95f, deck + 0.14f, gy), new Vector3(0.08f, 0.16f, 1.02f), wood.Mul(0.7f));
                                if ((y & 1) == 0) _mb.Box(new Vector3(gx, deck - 0.5f, gy), new Vector3(0.6f, 1f, 0.2f), new Color(0.4f, 0.38f, 0.36f));
                            }
                            break;
                        }
                        case Terrain.Water:
                        {
                            // What is left of a bridge that was shot down: the piers, and pieces of the deck in the water.
                            if (!_bridges.BrokenAt(x, y)) break;
                            float deck = _m.LevelAt(x, y) * Conv.LevelHeight + 0.1f;
                            var burnt = Palette.TerrainColor(Terrain.Bridge, _m.Theme).Mul(0.5f);
                            bool along = BridgeAlongX(x, y);
                            float r = Hash(x, y, 160);
                            if (((along ? x : y) & 1) == 0) Piece("bridge_pier", 0, new Vector3(gx, deck - 0.03f - r * 0.12f, gy), along ? 0f : 90f, 1f, burnt, burnt);
                            if (r > 0.45f) Piece("bridge_deck", 0, new Vector3(gx + r * 0.3f - 0.2f, deck - 0.17f - r * 0.05f, gy), (along ? 0f : 90f) + (Hash(x, y, 161) - 0.5f) * 70f, 0.75f, burnt, burnt, 0.6f);
                            break;
                        }
                        case Terrain.Rubble:
                        {
                            if (Piece("rubble", Hash(x, y, 100), new Vector3(gx, gh - 0.01f, gy), Hash(x, y, 101) * 360f, 1f, Color.gray, Color.gray)) break;
                            for (int i = 0; i < 3; i++)
                            {
                                float ox = Hash(x, y, 100 + i) * 0.8f + 0.1f, oy = Hash(x, y, 110 + i) * 0.8f + 0.1f, s = 0.12f + Hash(x, y, 120 + i) * 0.2f;
                                _mb.Push(new Vector3(x + ox, gh, y + oy), Hash(x, y, 130 + i) * 360f);
                                _mb.Box(Vector3.zero, new Vector3(s * 1.5f, s, s), new Color(0.32f, 0.30f, 0.28f).Mul(0.8f + Hash(x, y, 140 + i) * 0.4f));
                                _mb.Pop();
                            }
                            break;
                        }
                        case Terrain.Grass:
                        {
                            if (Covered(x, y) || SceneryGrass(x, y, gh)) break;
                            if (_m.Theme == MapTheme.Temperate && Hash(x, y, 9) > 0.93f)
                            {
                                var bush = new Color(0.22f, 0.40f, 0.16f);
                                _mb.Sphere(new Vector3(x + Hash(x, y, 11), gh + 0.08f, y + Hash(x, y, 12)), 0.18f, bush, 2, 5);
                            }
                            else if (_m.Theme == MapTheme.Desert && Hash(x, y, 9) > 0.96f)
                            {
                                _mb.Cylinder(new Vector3(x + 0.5f, gh, y + 0.5f), 0.06f, 0.5f, 5, new Color(0.35f, 0.5f, 0.25f));
                            }
                            break;
                        }
                    }
                }
            Assign(c.Decor, "decor");
        }

        /// <summary>Water colour at a cell corner: averages the four cells so shallows fade into deep water.</summary>
        Color32 WaterCorner(int x, int y, Color deep)
        {
            var shallow = Color.Lerp(deep, new Color(0.35f, 0.62f, 0.60f), 0.55f);
            float k = 0; int n = 0;
            for (int dy = -1; dy <= 0; dy++)
                for (int dx = -1; dx <= 0; dx++)
                {
                    var t = _m.Get(x + dx, y + dy);
                    k += t == Terrain.Water ? 0f : 1f; n++;
                }
            k /= n;
            return Color.Lerp(deep.WithA(0.9f), shallow.WithA(0.5f), k);
        }

        /// <summary>Depth of the water at a cell corner, negative under the banks.</summary>
        Vector2 Depth(int x, int y, float surface) => new Vector2(surface - _h.Vertex(x, y), 0);

        public static bool IsWet(Terrain t) => t == Terrain.Water || t == Terrain.Shallow || t == Terrain.Bridge;

        /// <summary>Elevation level of the water covering or touching a cell, or -1 if there is none.</summary>
        int WaterLevelAt(int x, int y)
        {
            if (IsWet(_m.Cells[y * _m.Width + x])) return _m.LevelAt(x, y);
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                    if (_m.InBounds(x + dx, y + dy) && IsWet(_m.Get(x + dx, y + dy)) && _m.LevelAt(x + dx, y + dy) <= _m.LevelAt(x, y))
                        return _m.LevelAt(x + dx, y + dy);
            return -1;
        }

        readonly HashSet<int> _bridgeSeen = new HashSet<int>();
        readonly Queue<Int2> _bridgeOpen = new Queue<Int2>();

        /// <summary>Which way traffic crosses the whole bridge this cell belongs to: it meets land at its ends and water
        /// along its sides.</summary>
        bool BridgeAlongX(int x, int y)
        {
            _bridgeSeen.Clear(); _bridgeOpen.Clear();
            _bridgeOpen.Enqueue(new Int2(x, y)); _bridgeSeen.Add(y * _m.Width + x);
            int score = 0;
            while (_bridgeOpen.Count > 0 && _bridgeSeen.Count < 600)
            {
                var c = _bridgeOpen.Dequeue();
                for (int s = 0; s < 4; s++)
                {
                    int nx = c.X + (s == 0 ? 1 : s == 1 ? -1 : 0), ny = c.Y + (s == 2 ? 1 : s == 3 ? -1 : 0);
                    if (!_m.InBounds(nx, ny)) continue;
                    if (IsBridge(nx, ny)) { if (_bridgeSeen.Add(ny * _m.Width + nx)) _bridgeOpen.Enqueue(new Int2(nx, ny)); }
                    else score += (s < 2) == !IsWet(_m.Get(nx, ny)) ? 1 : -1;
                }
            }
            return score >= 0;
        }

        bool IsBridge(int x, int y) => _m.Get(x, y) == Terrain.Bridge || _bridges.At(x, y) != 0;

        /// <summary>Shared-vertex grid with smooth normals; the terrain shader paints and blends the ground types.</summary>
        void BuildGroundTextured(ChunkData c, int x1, int y1)
        {
            int w = x1 - c.X0 + 1;
            for (int y = c.Y0; y <= y1; y++)
                for (int x = c.X0; x <= x1; x++)
                {
                    float h = _h.Vertex(x, y);
                    _mb.V.Add(new Vector3(x, h, y));
                    var n = new Vector3(_h.Vertex(x - 1, y) - _h.Vertex(x + 1, y), 2f, _h.Vertex(x, y - 1) - _h.Vertex(x, y + 1));
                    _mb.N.Add(n.normalized);
                    // Gentle large-scale brightness variation; higher ground reads a little lighter. Stored at half scale.
                    float k = 1f + (Mathf.PerlinNoise(x * 0.07f + _m.Seed * 0.013f, y * 0.07f) - 0.5f) * 0.16f + Mathf.Clamp(h / Conv.LevelHeight, -1f, 4f) * 0.035f;
                    byte b = (byte)Mathf.Clamp(k * 0.5f * 255f, 0, 255);
                    _mb.C.Add(new Color32(b, b, b, 255));
                }
            for (int y = c.Y0; y < y1; y++)
                for (int x = c.X0; x < x1; x++)
                {
                    int a = (y - c.Y0) * w + (x - c.X0), b = a + w, d = a + 1, e = b + 1;
                    // Split the quad along the flatter diagonal to avoid creases.
                    if (Mathf.Abs(_mb.V[a].y - _mb.V[e].y) <= Mathf.Abs(_mb.V[b].y - _mb.V[d].y)) { Idx(a, b, e); Idx(a, e, d); }
                    else { Idx(a, b, d); Idx(b, e, d); }
                }
        }

        void Idx(int a, int b, int c) { _mb.T.Add(a); _mb.T.Add(b); _mb.T.Add(c); }

        /// <summary>The original look: flat-shaded per-cell triangles coloured from the theme palette.</summary>
        void BuildGroundFlat(ChunkData c, int x1, int y1)
        {
            for (int y = c.Y0; y < y1; y++)
                for (int x = c.X0; x < x1; x++)
                {
                    var t = _m.Cells[y * _m.Width + x];
                    var col = CellColor(x, y, t);
                    if (t == Terrain.Water) col = Palette.TerrainColor(Terrain.Water, _m.Theme).Mul(0.55f);
                    Color32 cc = col;
                    var a = new Vector3(x, _h.Vertex(x, y), y);
                    var b = new Vector3(x, _h.Vertex(x, y + 1), y + 1);
                    var d = new Vector3(x + 1, _h.Vertex(x + 1, y), y);
                    var e = new Vector3(x + 1, _h.Vertex(x + 1, y + 1), y + 1);
                    if (Mathf.Abs(a.y - e.y) <= Mathf.Abs(b.y - d.y)) { Tri(a, b, e, cc); Tri(a, e, d, cc); }
                    else { Tri(a, b, d, cc); Tri(b, e, d, cc); }
                }
        }

        Color LeafColor(float variant)
        {
            switch (_m.Theme)
            {
                case MapTheme.Winter: return Color.Lerp(new Color(0.18f, 0.32f, 0.22f), new Color(0.85f, 0.9f, 0.92f), 0.35f + variant * 0.3f);
                case MapTheme.Desert: return Color.Lerp(new Color(0.40f, 0.45f, 0.20f), new Color(0.30f, 0.42f, 0.18f), variant);
                case MapTheme.Wasteland: return Color.Lerp(new Color(0.30f, 0.28f, 0.18f), new Color(0.36f, 0.30f, 0.20f), variant);
                default: return Color.Lerp(new Color(0.14f, 0.34f, 0.12f), new Color(0.26f, 0.44f, 0.16f), variant);
            }
        }

        bool Piece(string name, float pick, Vector3 pos, float yaw, float scale, Color leaf, Color rock, float shade = 1f)
            => Scenery.Append(_mb, name, pick, pos, yaw, Vector3.one * scale, leaf, rock, shade);

        void Tri(Vector3 a, Vector3 b, Vector3 c, Color32 col)
        {
            var n = Vector3.Cross(b - a, c - a).normalized;
            int i = _mb.V.Count;
            _mb.V.Add(a); _mb.V.Add(b); _mb.V.Add(c);
            _mb.N.Add(n); _mb.N.Add(n); _mb.N.Add(n);
            _mb.C.Add(col); _mb.C.Add(col); _mb.C.Add(col);
            _mb.T.Add(i); _mb.T.Add(i + 1); _mb.T.Add(i + 2);
        }

        /// <summary>Blender tree for the theme; false if the scenery pieces are not available.</summary>
        bool SceneryTree(Vector3 p, float s, float variant, float pick)
        {
            string name;
            switch (_m.Theme)
            {
                case MapTheme.Desert: name = variant > 0.35f ? "tree_palm" : "tree_broad"; break;
                case MapTheme.Wasteland: name = variant > 0.5f ? "tree_dead" : "tree_pine"; break;
                case MapTheme.Winter: name = "tree_pine"; break;
                default: name = variant > 0.45f ? "tree_pine" : "tree_broad"; break;
            }
            return Piece(name, pick, p, pick * 360f, s, LeafColor(variant), Palette.TerrainColor(Terrain.Rock, _m.Theme), 0.9f + variant * 0.2f);
        }

        /// <summary>Scattered bushes, grass tufts and cacti on open grass. False if the scenery pieces are not available.</summary>
        bool SceneryGrass(int x, int y, float gh)
        {
            if (!Scenery.Has("grass_tuft")) return false;
            float r = Hash(x, y, 9);
            var leaf = LeafColor(Hash(x, y, 13));
            var p = new Vector3(x + 0.15f + Hash(x, y, 11) * 0.7f, 0, y + 0.15f + Hash(x, y, 12) * 0.7f);
            p.y = _h.Sample(p.x, p.z) - 0.01f;
            float yaw = Hash(x, y, 14) * 360f;
            switch (_m.Theme)
            {
                case MapTheme.Desert:
                    if (r > 0.96f) Piece("cactus", Hash(x, y, 15), p, yaw, 1f, leaf, leaf);
                    else if (r > 0.9f) Piece("grass_tuft", Hash(x, y, 15), p, yaw, 1f, leaf.Mul(1.2f), leaf);
                    break;
                case MapTheme.Winter:
                    if (r > 0.94f) Piece("grass_tuft", Hash(x, y, 15), p, yaw, 1f, leaf, leaf);
                    break;
                default:
                    if (r > 0.93f) Piece("bush", Hash(x, y, 15), p, yaw, 0.9f + Hash(x, y, 16) * 0.4f, leaf, leaf);
                    else if (r > 0.72f) Piece("grass_tuft", Hash(x, y, 15), p, yaw, 0.9f + Hash(x, y, 16) * 0.4f, leaf.Mul(1.15f), leaf);
                    break;
            }
            return true;
        }

        void Tree(Vector3 p, float s, float variant)
        {
            Color leaf, trunk = new Color(0.36f, 0.25f, 0.15f);
            switch (_m.Theme)
            {
                case MapTheme.Winter: leaf = Color.Lerp(new Color(0.18f, 0.32f, 0.22f), new Color(0.85f, 0.9f, 0.92f), 0.35f + variant * 0.3f); break;
                case MapTheme.Desert: leaf = new Color(0.40f, 0.45f, 0.20f); break;
                case MapTheme.Wasteland: leaf = new Color(0.30f, 0.28f, 0.18f); trunk = new Color(0.25f, 0.20f, 0.15f); break;
                default: leaf = Color.Lerp(new Color(0.14f, 0.34f, 0.12f), new Color(0.26f, 0.44f, 0.16f), variant); break;
            }
            _mb.Cylinder(p, 0.05f * s, 0.25f * s, 5, trunk);
            if (_m.Theme == MapTheme.Wasteland && variant > 0.5f)
            {
                _mb.Cylinder(p + Vector3.up * 0.25f * s, 0.04f * s, 0.35f * s, 4, trunk, null, 0.01f);
                return;
            }
            if (variant > 0.45f || _m.Theme == MapTheme.Winter)
            {
                _mb.Cone(p + Vector3.up * 0.18f * s, 0.32f * s, 0.45f * s, 6, leaf);
                _mb.Cone(p + Vector3.up * 0.42f * s, 0.24f * s, 0.4f * s, 6, leaf.Mul(1.08f));
            }
            else
            {
                _mb.Sphere(p + Vector3.up * 0.45f * s, 0.3f * s, leaf, 3, 6);
            }
        }

        void BuildOre(ChunkData c)
        {
            c.OreHash = OreHashOf(c);
            int x1 = Mathf.Min(c.X0 + Chunk, _m.Width), y1 = Mathf.Min(c.Y0 + Chunk, _m.Height);
            _mb.Clear();
            for (int y = c.Y0; y < y1; y++)
                for (int x = c.X0; x < x1; x++)
                {
                    int i = y * _m.Width + x;
                    int b = OreBucket(_m.Ore[i]);
                    if (b == 0 || Covered(x, y)) continue;
                    bool aurite = _m.OreKind[i] == 1;
                    if (Scenery.Has(aurite ? "ore_aurite" : "ore_gold"))
                    {
                        var rk = Palette.TerrainColor(Terrain.Rock, _m.Theme);
                        for (int k = 0; k < b; k++)
                        {
                            float ox = Hash(x, y, 200 + k) * 0.7f + 0.15f, oy = Hash(x, y, 210 + k) * 0.7f + 0.15f;
                            var p = new Vector3(x + ox, _h.Sample(x + ox, y + oy) - 0.02f, y + oy);
                            Piece(aurite ? "ore_aurite" : "ore_gold", Hash(x, y, 220 + k), p, Hash(x, y, 240 + k) * 360f, 0.8f + b * 0.12f + Hash(x, y, 230 + k) * 0.2f, rk, rk);
                        }
                        continue;
                    }
                    var col = aurite ? new Color(0.35f, 0.85f, 0.95f) : new Color(0.80f, 0.62f, 0.22f);
                    for (int k = 0; k < b; k++)
                    {
                        float ox = Hash(x, y, 200 + k) * 0.8f + 0.1f, oy = Hash(x, y, 210 + k) * 0.8f + 0.1f;
                        float s = 0.12f + Hash(x, y, 220 + k) * 0.1f + b * 0.02f;
                        var p = new Vector3(x + ox, _h.Sample(x + ox, y + oy) - 0.02f, y + oy);
                        _mb.Push(p, Quaternion.Euler(Hash(x, y, 230 + k) * 30 - 15, Hash(x, y, 240 + k) * 360, Hash(x, y, 250 + k) * 30 - 15), Vector3.one);
                        if (aurite) { _mb.Cylinder(Vector3.zero, s * 0.6f, s * 2.6f, 5, col.Mul(0.9f + Hash(x, y, 260 + k) * 0.25f), null, 0f, false); }
                        else _mb.Taper(Vector3.zero, new Vector3(s * 1.8f, 0, s * 1.6f), new Vector3(s * 0.6f, 0, s * 0.5f), s * 1.1f, col.Mul(0.85f + Hash(x, y, 260 + k) * 0.3f));
                        _mb.Pop();
                    }
                }
            foreach (var v in _m.OreVents)
            {
                if (v.X < c.X0 || v.Y < c.Y0 || v.X >= x1 || v.Y >= y1 || Covered(v.X, v.Y)) continue;
                var p = new Vector3(v.X + 0.5f, _h.Sample(v.X + 0.5f, v.Y + 0.5f), v.Y + 0.5f);
                if (Piece("ore_vent", 0, p - Vector3.up * 0.02f, (v.X * 37 + v.Y * 11) % 360, 1.2f, Color.gray, Color.gray)) continue;
                _mb.Cylinder(p, 0.35f, 0.25f, 8, new Color(0.3f, 0.28f, 0.26f), new Color(0.15f, 0.12f, 0.1f), 0.22f);
            }
            Assign(c.Ore, "ore");
        }

        void Assign(MeshFilter f, string name)
        {
            if (f.sharedMesh == null) f.sharedMesh = new Mesh { name = name };
            _mb.Fill(f.sharedMesh);
        }

        /// <summary>A dark skirt around the playable area so the map edge reads clearly.</summary>
        void BuildSkirt()
        {
            _mb.Clear();
            var col = new Color(0.05f, 0.05f, 0.06f);
            float W = _m.Width, H = _m.Height, e = 40f, y = -0.6f;
            _mb.Quad(new Vector3(-e, y, -e), new Vector3(-e, y, H + e), new Vector3(0, y, H + e), new Vector3(0, y, -e), col);
            _mb.Quad(new Vector3(W, y, -e), new Vector3(W, y, H + e), new Vector3(W + e, y, H + e), new Vector3(W + e, y, -e), col);
            _mb.Quad(new Vector3(0, y, -e), new Vector3(0, y, 0), new Vector3(W, y, 0), new Vector3(W, y, -e), col);
            _mb.Quad(new Vector3(0, y, H), new Vector3(0, y, H + e), new Vector3(W, y, H + e), new Vector3(W, y, H), col);
            var f = MakeFilter("Skirt", Materials.LitNoFog);
            f.sharedMesh = _mb.ToMesh("skirt");
        }
    }
}
