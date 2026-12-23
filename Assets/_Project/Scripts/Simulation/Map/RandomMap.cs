using System;
using System.Collections.Generic;

namespace RTS.Sim
{
    /// <summary>What a person can ask of the map generator.</summary>
    public class RandomMapOptions
    {
        public bool FourPlayers;
        public int Size = 1;        // 0 small, 1 medium, 2 large
        public MapTheme Theme;
        public int Water = 1;       // 0 dry, 1 lakes, 2 a river between the sides
        public int Ore = 1;         // 0 poor, 1 normal, 2 rich
        public int Seed;            // 26 bits
    }

    /// <summary>
    /// Makes fair maps from a short code. The code holds every option, so the same code gives the same map on every PC:
    /// it can be shared with a friend and is all that an online match or a save has to store. One side is laid out at
    /// random and then mirrored, and a layout that does not pass the checks is replaced by the next one.
    /// </summary>
    public static class RandomMap
    {
        const string Prefix = "gen:";
        const string Digits = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";     // no I, L, O or U: they are easy to misread
        public const int SeedLimit = 1 << 26;

        static readonly Dictionary<string, MapSpec> _cache = new Dictionary<string, MapSpec>();

        // ------------------------------------------------------------------ Codes
        public static bool IsRandom(string mapId) => mapId != null && mapId.StartsWith(Prefix, StringComparison.Ordinal);
        public static string MapId(RandomMapOptions o) => Prefix + Encode(o);
        /// <summary>The code to show for a generated map, like 3F7K-9QXB.</summary>
        public static string CodeOf(string mapId) => IsRandom(mapId) && mapId.Length == Prefix.Length + 8 ? mapId.Substring(Prefix.Length, 4) + "-" + mapId.Substring(Prefix.Length + 4) : "";

        static string Encode(RandomMapOptions o)
        {
            long v = o.FourPlayers ? 1 : 0;
            v = v * 4 + SMath.Clamp(o.Size, 0, 2);
            v = v * 4 + (int)o.Theme;
            v = v * 4 + SMath.Clamp(o.Water, 0, 2);
            v = v * 4 + SMath.Clamp(o.Ore, 0, 2);
            v = v * SeedLimit + (o.Seed & (SeedLimit - 1));
            var c = new char[8];
            int sum = 0;
            for (int i = 6; i >= 0; i--) { int d = (int)(v % 32); v /= 32; c[i] = Digits[d]; sum += d * (i + 3); }
            c[7] = Digits[sum % 31];
            return new string(c);
        }

        /// <summary>Reads a code as a person would type it: any case, with or without the dash. Null if it is not a code.</summary>
        public static RandomMapOptions Decode(string text)
        {
            if (text == null) return null;
            var clean = new List<int>();
            foreach (char raw in text)
            {
                char ch = char.ToUpperInvariant(raw);
                if (ch == '-' || ch == ' ') continue;
                if (ch == 'O') ch = '0';
                if (ch == 'I' || ch == 'L') ch = '1';
                int d = Digits.IndexOf(ch);
                if (d < 0) return null;
                clean.Add(d);
            }
            if (clean.Count != 8) return null;
            long v = 0; int sum = 0;
            for (int i = 0; i < 7; i++) { v = v * 32 + clean[i]; sum += clean[i] * (i + 3); }
            if (sum % 31 != clean[7]) return null;
            var o = new RandomMapOptions { Seed = (int)(v % SeedLimit) };
            v /= SeedLimit;
            o.Ore = (int)(v % 4); v /= 4;
            o.Water = (int)(v % 4); v /= 4;
            o.Theme = (MapTheme)(int)(v % 4); v /= 4;
            o.Size = (int)(v % 4); v /= 4;
            o.FourPlayers = v == 1;
            return v > 1 || o.Ore > 2 || o.Water > 2 || o.Size > 2 ? null : o;
        }

        public static MapSpec Find(string mapId)
        {
            if (!IsRandom(mapId)) return null;
            lock (_cache)
            {
                if (_cache.TryGetValue(mapId, out var s)) return s;
                var o = Decode(mapId.Substring(Prefix.Length));
                if (o == null) return null;
                if (_cache.Count > 50) _cache.Clear();
                return _cache[mapId] = Build(o);
            }
        }

        // ------------------------------------------------------------------ Layout
        static MapSpec Build(RandomMapOptions o)
        {
            MapSpec s = null;
            for (int attempt = 0; attempt < 24; attempt++)
            {
                s = new Layout(o, attempt).Spec;
                if (Fair(s, MapGenerator.Generate(s))) break;
            }
            return s;
        }

        /// <summary>Both sides have to be the same, connected by land, and have ore close to the base.</summary>
        public static bool Fair(MapSpec s, MapData m)
        {
            int W = m.Width, H = m.Height;
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    int i = m.Index(x, y);
                    int j = s.Symmetry == Symmetry.Mirror4 ? m.Index(W - 1 - x, y) : m.Index(W - 1 - x, H - 1 - y);
                    int k = s.Symmetry == Symmetry.Mirror4 ? m.Index(x, H - 1 - y) : j;
                    if (m.Cells[i] != m.Cells[j] || m.Cells[i] != m.Cells[k] || m.Ore[i] != m.Ore[j] || m.Ore[i] != m.Ore[k]) return false;
                }
            var start = s.Starts[0];
            int near = 0;
            for (int y = start.Y - 20; y <= start.Y + 20; y++)
                for (int x = start.X - 20; x <= start.X + 20; x++)
                    if (m.InBounds(x, y) && Vec2.Distance(new Vec2(x, y), new Vec2(start.X, start.Y)) <= 20) near += m.Ore[m.Index(x, y)];
            if (near < 9000) return false;
            // Every base, neutral building and ore field has to be reachable for vehicles.
            var seen = new bool[W * H];
            var q = new Queue<Int2>();
            q.Enqueue(start); seen[m.Index(start.X, start.Y)] = true;
            while (q.Count > 0)
            {
                var c = q.Dequeue();
                for (int d = 0; d < 4; d++)
                {
                    int nx = c.X + (d == 0 ? 1 : d == 1 ? -1 : 0), ny = c.Y + (d == 2 ? 1 : d == 3 ? -1 : 0);
                    if (!m.InBounds(nx, ny) || seen[m.Index(nx, ny)] || !m.PassableStatic(nx, ny, MoveClass.Vehicle)) continue;
                    seen[m.Index(nx, ny)] = true; q.Enqueue(new Int2(nx, ny));
                }
            }
            foreach (var p in s.Starts) if (!seen[m.Index(p.X, p.Y)]) return false;
            foreach (var n in s.Neutrals) if (!seen[m.Index(n.Cell.X, n.Cell.Y)]) return false;
            foreach (var v in m.OreVents) if (m.Ore[m.Index(v.X, v.Y)] > 0 && !seen[m.Index(v.X, v.Y)]) return false;
            return true;
        }

        /// <summary>Lays out one side of a map (a half for two players, a quarter for four).</summary>
        class Layout
        {
            static readonly string[] First = { "Broken", "Silent", "Iron", "Hollow", "Burnt", "Long", "Grey", "Lost", "Bitter", "High", "Red", "Old" };
            static readonly string[] Second = { "Ford", "Ridge", "Valley", "Crossing", "Basin", "Marches", "Reach", "Pass", "Fields", "Hollow", "Bend", "Steppe" };

            public readonly MapSpec Spec;
            readonly SimRandom _rng;
            readonly RandomMapOptions _o;
            readonly List<Vec3> _taken = new List<Vec3>();      // centre and radius of what is already there
            readonly List<Vec2> _lines = new List<Vec2>();      // pairs of points: roads and rivers
            readonly Vec2 _start;
            int W => Spec.Width;
            int H => Spec.Height;

            struct Vec3 { public Vec2 P; public float R; }

            public Layout(RandomMapOptions o, int attempt)
            {
                _o = o;
                _rng = new SimRandom(o.Seed * 37 + attempt * 7907 + 11);
                int size = (o.FourPlayers ? 112 : 80) + 16 * o.Size;
                Spec = new MapSpec
                {
                    Id = MapId(o), Width = size, Height = size, Theme = o.Theme, Seed = (o.Seed ^ (attempt * 0x2F1B)) & 0xFFFFFF, MaxPlayers = o.FourPlayers ? 4 : 2,
                    Symmetry = o.FourPlayers ? Symmetry.Mirror4 : Symmetry.Rotational2,
                    ForestDensity = o.Theme == MapTheme.Desert ? 0.02f : o.Theme == MapTheme.Wasteland ? 0.04f : 0.08f, Roughness = _rng.Range(0.02f, 0.05f)
                };
                var names = new SimRandom(o.Seed + 5);
                Spec.Name = names.Pick(First) + " " + names.Pick(Second);
                Spec.Description = "Generated map. Both sides are identical. Share the code to play it again.";
                int sx = _rng.Range(14, 19), sy = _rng.Range(14, 19);
                _start = new Vec2(sx, sy);
                Spec.Starts.Add(new Int2(sx, sy));
                if (o.FourPlayers)
                {
                    Spec.Starts.Add(new Int2(sx, H - 1 - sy)); Spec.Starts.Add(new Int2(W - 1 - sx, sy)); Spec.Starts.Add(new Int2(W - 1 - sx, H - 1 - sy));
                    Spec.TeamA.AddRange(new[] { 0, 1 });
                }
                else Spec.Starts.Add(new Int2(W - 1 - sx, H - 1 - sy));
                _taken.Add(new Vec3 { P = _start, R = 9 });

                var centre = new Vec2(W / 2f, H / 2f);
                // Roads first in the plan, so that everything else keeps clear of them. They are drawn last.
                var roads = new List<MapFeature>();
                var bend = Vec2.Lerp(_start, centre, 0.5f) + new Vec2(_rng.Range(-9f, 9f), _rng.Range(-9f, 9f));
                if (o.FourPlayers)
                {
                    roads.Add(Line(FeatureKind.Road, 2f, _start, bend, centre));
                    roads.Add(Line(FeatureKind.Road, 1.5f, _start, new Vec2(W / 2f, sy)));
                    roads.Add(Line(FeatureKind.Road, 1.5f, _start, new Vec2(sx, H / 2f)));
                }
                else roads.Add(Line(FeatureKind.Road, 2f, _start, bend, centre, Turned(bend), Turned(_start)));

                Water(centre);
                // Ore: two fields by the base, one or two to expand to, aurite near the middle.
                float ore = 3.6f + 0.6f * o.Ore;
                float side = _rng.Chance(0.5f) ? 0 : 1;
                Field(FeatureKind.OreField, ore + 0.4f, _start + Vec2.FromAngle(_rng.Range(0.05f, 0.3f) + side * 1.15f) * 13.5f);
                Field(FeatureKind.OreField, ore, _start + Vec2.FromAngle(_rng.Range(0.05f, 0.3f) + (1 - side) * 1.15f) * 15.5f);
                for (int i = 0; i < 1 + (o.Size + 1) / 2 + o.Ore / 2; i++) if (Spot(ore, 24, out var p)) Field(FeatureKind.OreField, ore, p);
                if (Spot(3.4f, 22, out var c)) Field(FeatureKind.CrystalField, 3f + 0.4f * o.Ore, c);

                Deposits();
                Village();
                // High ground and woods fill what is left.
                for (int i = 0; i < 2 + o.Size; i++)
                    if (Spot(4f, 17, out var p))
                    {
                        if (_rng.Chance(0.5f)) Spec.Add(MapFeature.Make(FeatureKind.Mountain, _rng.Range(2.5f, 3.6f), p));
                        else { var dir = Vec2.FromAngle(_rng.Range(0f, SMath.TwoPI)) * 4f; Spec.Add(new MapFeature { Kind = FeatureKind.Ridge, Width = 2.4f, Points = { p - dir, p + dir } }); }
                        _taken.Add(new Vec3 { P = p, R = 4.5f });
                    }
                if (o.Theme != MapTheme.Desert)
                    for (int i = 0; i < 3 + o.Size; i++) if (Spot(4f, 14, out var p)) { Spec.Add(MapFeature.Make(FeatureKind.Forest, _rng.Range(3f, 5f), p)); _taken.Add(new Vec3 { P = p, R = 4 }); }
                Shelters(centre);
                foreach (var r in roads) Spec.Add(r);
            }

            Vec2 Turned(Vec2 p) => new Vec2(W - p.X, H - p.Y);

            MapFeature Line(FeatureKind k, float width, params Vec2[] pts)
            {
                for (int i = 1; i < pts.Length; i++) { _lines.Add(pts[i - 1]); _lines.Add(pts[i]); }
                return new MapFeature { Kind = k, Width = width, Points = new List<Vec2>(pts) };
            }

            void Water(Vec2 centre)
            {
                if (_o.Water == 0) return;
                if (_o.Water == 2)
                {
                    float width = _rng.Range(3.5f, 5.5f);
                    if (_o.FourPlayers)
                        // The river runs between the teams. The roads cross it on bridges, the fords lie between them.
                        Spec.Add(Line(FeatureKind.River, width, new Vec2(W / 2f, -4), new Vec2(W / 2f, H / 2f), new Vec2(W / 2f, H + 4)));
                    else
                    {
                        var far = new Vec2(W + 4, H * _rng.Range(0.05f, 0.2f));
                        var mid = Vec2.Lerp(centre, far, 0.5f) + new Vec2(_rng.Range(-4f, 4f), _rng.Range(-4f, 4f));
                        Spec.Add(Line(FeatureKind.River, width, far, mid, centre, Turned(mid), Turned(far)));
                        Ford(Vec2.Lerp(centre, mid, 0.85f), width);
                        Ford(Vec2.Lerp(mid, far, 0.6f), width);
                        return;
                    }
                    Ford(new Vec2(W / 2f, H * _rng.Range(0.28f, 0.36f)), width);
                    return;
                }
                for (int i = 0; i < 1 + _o.Size; i++)
                    if (Spot(6f, 21, out var p)) { float r = _rng.Range(4f, 5.5f); Spec.Add(MapFeature.Make(FeatureKind.Lake, r, p)); _taken.Add(new Vec3 { P = p, R = r + 1 }); }
            }

            void Ford(Vec2 p, float width)
            {
                var d = new Vec2(width + 2, 0);
                Spec.Add(new MapFeature { Kind = FeatureKind.Ford, Width = 5, Points = { p - d, p + d } });
                _taken.Add(new Vec3 { P = p, R = 5 });
            }

            void Field(FeatureKind kind, float r, Vec2 p)
            {
                // Pushed off the road, so that the field is not cut in two.
                for (int i = 0; i < 12 && RoadDistance(p) < r + 0.5f; i++) p += (p - _start).Normalized * 0.4f + (p - _start).Normalized.Perp * 0.5f;
                Spec.Add(MapFeature.Make(FeatureKind.Clearing, r + 1.2f, p));
                Spec.Add(MapFeature.Make(kind, r, p));
                _taken.Add(new Vec3 { P = p, R = r + 1.5f });
            }

            float RoadDistance(Vec2 p)
            {
                float d = float.MaxValue;
                for (int i = 0; i + 1 < _lines.Count; i += 2) d = Math.Min(d, MapGenerator.DistToSegment(p, _lines[i], _lines[i + 1]));
                return d;
            }

            /// <summary>A free place on this side of the map.</summary>
            bool Spot(float r, float fromBase, out Vec2 p)
            {
                for (int i = 0; i < 80; i++)
                {
                    p = new Vec2(_rng.Range(r + 3f, _o.FourPlayers ? W / 2f - r - 1 : W - r - 3f), _rng.Range(r + 3f, H / 2f - r - 1));
                    if (Vec2.Distance(p, _start) < fromBase || RoadDistance(p) < r + 2f) continue;
                    bool ok = true;
                    foreach (var t in _taken) if (Vec2.Distance(t.P, p) < t.R + r) { ok = false; break; }
                    if (ok) return true;
                }
                p = Vec2.Zero;
                return false;
            }

            void Deposits()
            {
                var kinds = new List<string> { "deposit_volt", "deposit_ember", "deposit_veil" };
                int n = _o.Size == 2 && !_o.FourPlayers ? 3 : 2;
                for (int i = 0; i < n; i++)
                {
                    if (!Spot(2.6f, 24, out var p)) continue;
                    string kind = kinds[_rng.Range(0, kinds.Count)];
                    kinds.Remove(kind);
                    Place(kind, 2, 2, p);
                    _taken.Add(new Vec3 { P = p, R = 3 });
                }
                if (_rng.Chance(0.6f) && Spot(2.4f, 18, out var t)) { Place(_rng.Chance(0.6f) ? "tech_derrick" : "tech_hospital", 2, 2, t); _taken.Add(new Vec3 { P = t, R = 3 }); }
            }

            /// <summary>Houses that infantry can occupy, close together.</summary>
            void Village()
            {
                if (!Spot(5f, 20, out var p)) return;
                Spec.Add(MapFeature.Make(FeatureKind.Clearing, 5f, p));
                Place("civ_chapel", 2, 2, p);
                Place("civ_house", 2, 2, p + new Vec2(-3.6f, _rng.Range(-1f, 1f)));
                Place(_rng.Chance(0.5f) ? "civ_barn" : "civ_house", 2, 3, p + new Vec2(3.6f, _rng.Range(-1f, 1f)));
                _taken.Add(new Vec3 { P = p, R = 5 });
            }

            /// <summary>
            /// Empty bunkers, towers and ruins to fight over: one watches the main road, the rest stand wherever there is room.
            /// Comes last and rolls its own dice, so that the land of an older map code stays as it was.
            /// </summary>
            void Shelters(Vec2 centre)
            {
                var rng = new SimRandom(_o.Seed * 53 + 301);
                int placed = 0, wanted = 2 + _o.Size + (_o.FourPlayers ? 0 : 1);
                for (int tries = 0; tries < 160 && placed < wanted; tries++)
                {
                    bool watch = placed == 0 && tries < 60;
                    string kind = watch ? "shelter_bunker" : rng.Pick(new[] { "shelter_tower", "shelter_bunker", "shelter_block" });
                    var def = Catalog.Building(kind);
                    float r = def.Width > 2 ? 2.6f : 2f;
                    Vec2 p = watch ? Vec2.Lerp(_lines[2], _lines[3], rng.Range(0.1f, 0.75f)) + (_lines[3] - _lines[2]).Normalized.Perp * (rng.Chance(0.5f) ? 3.4f : -3.4f)
                        : new Vec2(rng.Range(r + 3f, _o.FourPlayers ? W / 2f - r - 1 : W - r - 3f), rng.Range(r + 3f, H / 2f - r - 1));
                    if (p.X < r + 2 || p.Y < r + 2 || p.X > (_o.FourPlayers ? W / 2f - r - 0.5f : W - r - 2) || p.Y > H / 2f - r - 0.5f) continue;
                    if (Vec2.Distance(p, _start) < 16f || RoadDistance(p) < r + 0.8f) continue;
                    if (_taken.Exists(t => Vec2.Distance(t.P, p) < t.R + r)) continue;
                    Place(kind, def.Width, def.Height, p);
                    _taken.Add(new Vec3 { P = p, R = r + 5f });
                    placed++;
                }
            }

            void Place(string def, int w, int h, Vec2 p)
            {
                Spec.Add(MapFeature.Make(FeatureKind.Clearing, 2.6f, p));
                if (def == "civ_house") h = 2;
                int x = (int)p.X - w / 2, y = (int)p.Y - h / 2;
                Spec.Neutrals.Add(new NeutralPlacement(def, x, y));
                if (_o.FourPlayers)
                {
                    Spec.Neutrals.Add(new NeutralPlacement(def, W - x - w, y));
                    Spec.Neutrals.Add(new NeutralPlacement(def, x, H - y - h));
                }
                Spec.Neutrals.Add(new NeutralPlacement(def, W - x - w, H - y - h));
            }
        }
    }
}
