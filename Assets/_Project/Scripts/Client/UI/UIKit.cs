using System.Collections.Generic;
using RTS.Sim;
using UnityEngine;
using Terrain = RTS.Sim.Terrain;
using FogMode = RTS.Sim.FogMode;

namespace RTS.Client
{
    /// <summary>
    /// The look of the menus (IMGUI): the same font, colours and rounded panels as the battle screen in Resources/UI/Game.uss.
    /// Laid out for a screen 1080 units high and scaled with GUI.matrix.
    /// </summary>
    public static class UIKit
    {
        public static float Scale = 1f;
        public static float VW => Screen.width / Scale;
        public static float VH => Screen.height / Scale;
        static bool _init;
        public static GUIStyle Panel, PanelDark, Button, ButtonBig, ButtonSmall, Tab, TabOn, Label, LabelSmall, LabelBold, Title, Header, CenterLabel, RightLabel, Cameo, Tooltip, TextField, Toggle, Subtitle, ListItem, ListItemOn, ButtonOn, Badge;
        public static Texture2D White, PanelTex, PanelDarkTex, BtnTex, BtnHover, BtnActive, PickedTex, TabTex, TabOnTex, CameoTex, Gradient, SideFade;
        public static Color Accent = new Color(1f, 0.706f, 0.235f);
        public static Color AccentAlliance = new Color(0.35f, 0.6f, 0.95f);
        public static Color AccentDominion = new Color(0.9f, 0.32f, 0.22f);

        /// <summary>A rounded rectangle with a fine edge, made to be stretched from its middle.</summary>
        static Texture2D Tex(Color fill, Color edge, int radius, Color? top = null)
        {
            int size = radius * 2 + 12; float r = radius, half = size * 0.5f;
            var t = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float dx = Mathf.Abs(x + 0.5f - half) - half + r, dy = Mathf.Abs(y + 0.5f - half) - half + r;
                    float d = new Vector2(Mathf.Max(dx, 0), Mathf.Max(dy, 0)).magnitude + Mathf.Min(Mathf.Max(dx, dy), 0) - r;     // below zero inside
                    var c = top.HasValue ? Color.Lerp(fill, top.Value, y / (float)(size - 1)) : fill;
                    float line = Mathf.Clamp01(d + 1.5f) * edge.a;
                    float al = line + c.a * (1f - line);
                    var o = al > 0 ? (edge * line + c * (c.a * (1f - line))) / al : c;
                    o.a = al * Mathf.Clamp01(0.5f - d);
                    px[y * size + x] = o;
                }
            t.SetPixels(px); t.Apply();
            return t;
        }

        /// <summary>The track of a slider: a thin bar in the middle of a picture as high as the knob.</summary>
        static Texture2D Groove()
        {
            var t = new Texture2D(12, 20, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < 20; y++)
                for (int x = 0; x < 12; x++)
                {
                    float d = new Vector2(Mathf.Max(0, Mathf.Abs(x - 5.5f) - 3f), y - 9.5f).magnitude;
                    t.SetPixel(x, y, new Color(1, 1, 1, 0.16f * Mathf.Clamp01(3.5f - d)));
                }
            t.Apply();
            return t;
        }

        static GUIStyle Face(GUIStyle s, Font f) { s.font = f; s.fontStyle = FontStyle.Normal; return s; }

        public static void Init()
        {
            if (_init && PanelTex != null) return;
            _init = true;
            White = Texture2D.whiteTexture;
            Color clear = new Color(1, 1, 1, 0), line = new Color(1, 1, 1, 0.12f);
            PanelTex = Tex(new Color(0.055f, 0.075f, 0.09f, 0.95f), new Color(1, 1, 1, 0.18f), 10, new Color(0.1f, 0.13f, 0.155f, 0.95f));
            PanelDarkTex = Tex(new Color(0.02f, 0.03f, 0.04f, 0.5f), new Color(1, 1, 1, 0.06f), 8);
            BtnTex = Tex(new Color(0.15f, 0.175f, 0.2f, 0.96f), line, 7, new Color(0.19f, 0.22f, 0.25f, 0.96f));
            BtnHover = Tex(new Color(0.23f, 0.265f, 0.3f, 0.98f), new Color(1f, 0.71f, 0.24f, 0.75f), 7, new Color(0.28f, 0.315f, 0.35f, 0.98f));
            BtnActive = Tex(new Color(0.94f, 0.64f, 0.18f), new Color(1f, 0.8f, 0.45f), 7, new Color(1f, 0.73f, 0.3f));
            PickedTex = Tex(new Color(0.27f, 0.2f, 0.08f, 0.96f), Accent, 7, new Color(0.34f, 0.25f, 0.1f, 0.96f));
            TabTex = Tex(new Color(1, 1, 1, 0.05f), clear, 7);
            TabOnTex = BtnActive;
            CameoTex = Tex(new Color(0.07f, 0.09f, 0.11f), line, 7, new Color(0.17f, 0.21f, 0.25f));
            var track = Tex(new Color(1, 1, 1, 0.09f), clear, 3); var groove = Groove(); var thumb = Tex(new Color(1, 1, 1, 0.32f), clear, 3); var knob = Tex(Accent, new Color(1f, 0.85f, 0.55f), 9);
            Gradient = new Texture2D(1, 64) { wrapMode = TextureWrapMode.Clamp };
            for (int i = 0; i < 64; i++) Gradient.SetPixel(0, i, new Color(0, 0, 0, i / 63f));
            Gradient.Apply();
            // Dark on the left, then a smooth fade to clear on the right (main menu backdrop).
            SideFade = new Texture2D(256, 1, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            for (int i = 0; i < 256; i++) SideFade.SetPixel(i, 0, new Color(0, 0, 0, 0.78f * (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.35f, 1f, i / 255f)))));
            SideFade.Apply();

            Font medium = Resources.Load<Font>("UI/Fonts/BarlowCondensed-Medium"), semi = Resources.Load<Font>("UI/Fonts/BarlowCondensed-SemiBold"), bold = Resources.Load<Font>("UI/Fonts/BarlowCondensed-Bold");
            Color ink = new Color(0.09f, 0.07f, 0.04f), text = new Color(0.91f, 0.93f, 0.95f);
            RectOffset Edge(int r) => new RectOffset(r + 1, r + 1, r + 1, r + 1);
            Panel = new GUIStyle { normal = { background = PanelTex }, border = Edge(10), padding = new RectOffset(10, 10, 8, 8) };
            PanelDark = new GUIStyle(Panel) { normal = { background = PanelDarkTex }, border = Edge(8) };
            Button = Face(new GUIStyle
            {
                normal = { background = BtnTex, textColor = text },
                hover = { background = BtnHover, textColor = Color.white },
                active = { background = BtnActive, textColor = ink },
                onNormal = { background = BtnActive, textColor = ink },
                border = Edge(7), alignment = TextAnchor.MiddleCenter, fontSize = 19,
                padding = new RectOffset(8, 8, 3, 5), richText = true
            }, semi);
            ButtonBig = new GUIStyle(Button) { fontSize = 25, padding = new RectOffset(14, 14, 6, 9) };
            ButtonSmall = Face(new GUIStyle(Button) { fontSize = 16, padding = new RectOffset(4, 4, 1, 3) }, medium);
            Tab = new GUIStyle(Button) { normal = { background = TabTex, textColor = new Color(0.72f, 0.77f, 0.81f) }, fontSize = 18 };
            TabOn = new GUIStyle(Tab) { normal = { background = TabOnTex, textColor = ink }, hover = { background = TabOnTex, textColor = ink } };
            Label = Face(new GUIStyle { normal = { textColor = text }, fontSize = 18, wordWrap = true, richText = true }, medium);
            LabelSmall = new GUIStyle(Label) { fontSize = 16 };
            LabelBold = Face(new GUIStyle(Label), semi);
            Title = Face(new GUIStyle(Label) { fontSize = 62, alignment = TextAnchor.MiddleCenter, normal = { textColor = Accent }, wordWrap = false }, bold);
            Header = Face(new GUIStyle(Label) { fontSize = 32, normal = { textColor = text } }, bold);
            CenterLabel = new GUIStyle(Label) { alignment = TextAnchor.MiddleCenter };
            RightLabel = new GUIStyle(Label) { alignment = TextAnchor.MiddleRight };
            Cameo = new GUIStyle { normal = { background = CameoTex }, hover = { background = BtnHover }, border = Edge(7) };
            Tooltip = Face(new GUIStyle(Panel) { normal = { background = PanelTex, textColor = Color.white }, fontSize = 16, wordWrap = true, richText = true }, medium);
            TextField = Face(new GUIStyle(Button) { alignment = TextAnchor.MiddleLeft, padding = new RectOffset(12, 12, 3, 5), normal = { background = CameoTex, textColor = Color.white }, focused = { background = CameoTex, textColor = Color.white }, hover = { background = CameoTex, textColor = Color.white } }, medium);
            Toggle = new GUIStyle(Button) { fontSize = 17 };
            Subtitle = new GUIStyle(Label) { fontSize = 22, alignment = TextAnchor.MiddleCenter, normal = { textColor = Color.white } };
            ListItem = Face(new GUIStyle(Button) { alignment = TextAnchor.MiddleLeft, fontSize = 18, padding = new RectOffset(14, 10, 3, 5), normal = { background = TabTex, textColor = text } }, medium);
            // Dark, because these carry small grey and coloured text too.
            ListItemOn = new GUIStyle(ListItem) { normal = { background = PickedTex, textColor = Color.white }, hover = { background = PickedTex, textColor = Color.white } };
            ButtonOn = new GUIStyle(ButtonSmall) { normal = { background = PickedTex, textColor = Color.white }, hover = { background = PickedTex, textColor = Color.white } };
            Badge = Face(new GUIStyle(Label) { fontSize = 14, alignment = TextAnchor.UpperRight, normal = { textColor = Color.white } }, semi);

            // Sliders and scroll bars come from the skin.
            _skin = Object.Instantiate(GUI.skin);
            GUIStyle Bar(Texture2D t, int r, float w, float h) => new GUIStyle { normal = { background = t }, border = Edge(r), fixedWidth = w, fixedHeight = h };
            _skin.horizontalSlider = new GUIStyle { normal = { background = groove }, border = new RectOffset(4, 4, 0, 0), fixedHeight = 20, margin = new RectOffset(4, 4, 4, 4), padding = new RectOffset(0, 0, 0, 0) };
            _skin.horizontalSliderThumb = new GUIStyle(Bar(knob, 9, 20, 20)) { overflow = new RectOffset(0, 0, 0, 0), contentOffset = Vector2.zero, margin = new RectOffset(0, 0, 0, 0) };
            _skin.horizontalSliderThumb.padding = new RectOffset(10, 10, 0, 0);
            _skin.verticalScrollbar = new GUIStyle(Bar(track, 3, 9, 0)) { margin = new RectOffset(5, 3, 4, 4) };
            _skin.verticalScrollbarThumb = Bar(thumb, 3, 9, 0);
            _skin.verticalScrollbarUpButton = _skin.verticalScrollbarDownButton = GUIStyle.none;
            _skin.settings.selectionColor = new Color(1f, 0.71f, 0.24f, 0.45f);
        }

        static GUISkin _skin;

        /// <summary>Computes the UI scale for the current resolution (virtual height 1080, user multiplier).</summary>
        public static void BeginScaled()
        {
            Scale = Mathf.Max(0.5f, Screen.height / 1080f) * Mathf.Clamp(ClientSettings.Current.UiScale, 0.7f, 1.5f);
            GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(Scale, Scale, 1));
            if (_skin != null) GUI.skin = _skin;
        }

        /// <summary>Registers a scaled-space rect as UI so world clicks under it are ignored.</summary>
        public static void Block(Rect r) => InputState.BlockRect(new Rect(r.x * Scale, r.y * Scale, r.width * Scale, r.height * Scale));

        public static bool Btn(Rect r, string text, GUIStyle style = null, bool enabled = true)
        {
            var old = GUI.enabled; GUI.enabled = enabled && old;
            bool c = GUI.Button(r, text, style ?? Button);
            GUI.enabled = old;
            if (c) AudioManager.Play2D("click", AudioBus.Ui, 0.6f);
            return c;
        }

        public static void Fill(Rect r, Color c) { var o = GUI.color; GUI.color = c; GUI.DrawTexture(r, White); GUI.color = o; }

        public static void Box(Rect r, float t)
        {
            GUI.DrawTexture(new Rect(r.x, r.y, r.width, t), White);
            GUI.DrawTexture(new Rect(r.x, r.yMax - t, r.width, t), White);
            GUI.DrawTexture(new Rect(r.x, r.y, t, r.height), White);
            GUI.DrawTexture(new Rect(r.xMax - t, r.y, t, r.height), White);
        }

        /// <summary>Pixels per map cell at which a w x h map, turned to the camera heading, fits into r.</summary>
        public static float MapScale(Rect r, float w, float h, float yaw)
        {
            float c = Mathf.Abs(Mathf.Cos(yaw * Mathf.Deg2Rad)), s = Mathf.Abs(Mathf.Sin(yaw * Mathf.Deg2Rad));
            return Mathf.Min(r.width / (w * c + h * s), r.height / (w * s + h * c));
        }

        /// <summary>Draws a map texture (row 0 = south) the way a camera with this heading sees the ground: up is away from the viewer.</summary>
        public static void MapTexture(Rect r, Texture t, float yaw)
        {
            float k = MapScale(r, t.width, t.height, yaw), w = t.width * k, h = t.height * k;
            Vector3 p = r.center;
            var old = GUI.matrix;
            GUI.matrix = old * Matrix4x4.Translate(p) * Matrix4x4.Rotate(Quaternion.Euler(0, 0, -yaw)) * Matrix4x4.Translate(-p);
            GUI.DrawTexture(new Rect(p.x - w * 0.5f, p.y - h * 0.5f, w, h), t);
            GUI.matrix = old;
        }

        public static void Line(Vector2 a, Vector2 b, Color c, float w, Rect clip)
        {
            var o = GUI.color; GUI.color = c;
            float len = Vector2.Distance(a, b);
            int n = Mathf.Max(1, (int)(len / 2f));
            for (int i = 0; i <= n; i++)
            {
                var p = Vector2.Lerp(a, b, i / (float)n);
                if (clip.Contains(p)) GUI.DrawTexture(new Rect(p.x - w * 0.5f, p.y - w * 0.5f, w, w), White);
            }
            GUI.color = o;
        }

        public static void ProgressBar(Rect r, float f, Color c)
        {
            Fill(r, new Color(0, 0, 0, 0.6f));
            Fill(new Rect(r.x + 1, r.y + 1, (r.width - 2) * Mathf.Clamp01(f), r.height - 2), c);
        }

        public static void Shadowed(Rect r, string text, GUIStyle s)
        {
            var o = s.normal.textColor;
            s.normal.textColor = new Color(0, 0, 0, 0.8f);
            GUI.Label(new Rect(r.x + 1.5f, r.y + 1.5f, r.width, r.height), text, s);
            s.normal.textColor = o;
            GUI.Label(r, text, s);
        }

        public static string Money(float v) => "$" + Mathf.FloorToInt(v).ToString("N0");

        public static string Time(float seconds)
        {
            int s = Mathf.Max(0, Mathf.FloorToInt(seconds));
            return s >= 3600 ? $"{s / 3600}:{(s / 60) % 60:00}:{s % 60:00}" : $"{s / 60:00}:{s % 60:00}";
        }

        public static Color FactionColor(FactionId f) => f == FactionId.Alliance ? AccentAlliance : f == FactionId.Dominion ? AccentDominion : f == FactionId.Neutral ? Accent : ClientFactionColor(f);
        static Color ClientFactionColor(FactionId f) { var c = Catalog.Faction(f).PrimaryColor; return new Color(c[0], c[1], c[2]); }
    }

    /// <summary>
    /// Renders build-menu cameos from the procedural models using an off-screen camera (layer 31), cached as
    /// textures. Requests are processed a few per frame from Update.
    /// </summary>
    public static class IconCache
    {
        const int Size = 160;
        const int Layer = 31;
        static readonly Dictionary<string, Texture2D> _icons = new Dictionary<string, Texture2D>();
        static readonly Queue<string> _pending = new Queue<string>();
        static readonly HashSet<string> _queued = new HashSet<string>();
        static Camera _cam;
        static RenderTexture _rt;

        public static Texture2D Get(string defId, int colorKey)
        {
            string key = defId + "|" + colorKey;
            if (_icons.TryGetValue(key, out var t)) return t;
            if (_queued.Add(key)) _pending.Enqueue(key);
            return null;
        }

        public static void Process(int budget = 4)
        {
            while (budget-- > 0 && _pending.Count > 0)
            {
                var key = _pending.Dequeue();
                try { _icons[key] = Render(key); }
                catch (System.Exception ex) { Debug.LogWarning("Icon render failed for " + key + ": " + ex.Message); _icons[key] = null; }
            }
        }

        static Texture2D Render(string key)
        {
            var parts = key.Split('|');
            string id = parts[0]; int ck = int.Parse(parts[1]);
            var team = Palette.Team[ck % Palette.Team.Length];
            ModelParts mp; float radius;
            var ud = Catalog.Unit(id);
            var bd = ud == null ? Catalog.Building(id) : null;
            var tech = ud == null && bd == null ? Catalog.Tech(id) : null;
            if (ud != null) { mp = ModelLibrary.ForUnit(ud, team, ck); radius = ud.Category == UnitCategory.Infantry ? 0.35f : ud.Category == UnitCategory.Naval ? 1.4f : 0.8f; }
            else if (bd != null) { mp = ModelLibrary.ForBuilding(bd, team, ck, bd.Width, bd.Height); radius = Mathf.Max(bd.Width, bd.Height) * 0.75f + 0.3f; }
            else if (tech != null) return TechIcon(tech);
            else return null;

            if (_cam == null)
            {
                var go = new GameObject("IconCamera");
                Object.DontDestroyOnLoad(go);
                _cam = go.AddComponent<Camera>();
                _cam.enabled = false; _cam.orthographic = true; _cam.cullingMask = 1 << Layer;
                _cam.clearFlags = CameraClearFlags.SolidColor; _cam.backgroundColor = new Color(0.1f, 0.12f, 0.14f, 0f);
                _cam.nearClipPlane = 0.1f; _cam.farClipPlane = 50f;
                _rt = new RenderTexture(Size, Size, 16, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            }
            var root = new GameObject("IconModel"); root.layer = Layer;
            void Add(Mesh m, Vector3 pos)
            {
                if (m == null) return;
                var g = new GameObject("p") { layer = Layer };
                g.transform.SetParent(root.transform, false); g.transform.localPosition = pos;
                g.AddComponent<MeshFilter>().sharedMesh = m;
                var mr = g.AddComponent<MeshRenderer>(); mr.sharedMaterial = Materials.LitNoFogShared;
            }
            foreach (var piece in mp.RestPieces()) Add(piece.Key, piece.Value);
            root.transform.position = new Vector3(-1000, -1000, -1000);
            root.transform.rotation = Quaternion.Euler(0, ud != null ? 200f : 180f, 0);
            float h = mp.Height * 0.5f;
            _cam.transform.rotation = Quaternion.Euler(32f, 45f, 0);
            _cam.transform.position = root.transform.position + Vector3.up * h - _cam.transform.forward * 20f;
            _cam.orthographicSize = radius * 1.4f;
            _cam.targetTexture = _rt;
            var prevFog = Shader.GetGlobalVector("_RTSFogParams"); var prev = RenderTexture.active;
            Shader.SetGlobalVector("_RTSFogParams", Vector4.zero);
            RenderTexture.active = _rt;
            var tex = new Texture2D(Size, Size, TextureFormat.RGBA32, false) { name = "icon_" + id };
            void Shoot() { _cam.Render(); RenderTexture.active = _rt; tex.ReadPixels(new Rect(0, 0, Size, Size), 0, 0); }
            Shoot();
            // The first picture shows how much room the model takes. The second one fills the frame with it.
            var px = tex.GetPixels32(); int x0 = Size, x1 = -1, y0 = Size, y1 = -1;
            for (int i = 0; i < px.Length; i++)
            {
                if (px[i].a < 40) continue;
                int x = i % Size, y = i / Size;
                x0 = Mathf.Min(x0, x); x1 = Mathf.Max(x1, x); y0 = Mathf.Min(y0, y); y1 = Mathf.Max(y1, y);
            }
            if (x1 > x0 && y1 > y0)
            {
                float unit = 2f * _cam.orthographicSize / Size;
                _cam.transform.position += _cam.transform.right * (((x0 + x1 + 1) * 0.5f - Size * 0.5f) * unit) + _cam.transform.up * (((y0 + y1 + 1) * 0.5f - Size * 0.5f) * unit);
                _cam.orthographicSize = Mathf.Max(x1 - x0 + 1, y1 - y0 + 1) * unit * 0.5f * 1.04f;
                Shoot();
            }
            Shader.SetGlobalVector("_RTSFogParams", prevFog);
            tex.Apply();
            RenderTexture.active = prev;
            _cam.targetTexture = null;
            root.SetActive(false);      // Destroy waits for the end of the frame, and the next icon may be made before that
            Object.Destroy(root);
            return tex;
        }

        static Texture2D TechIcon(TechDef t)
        {
            var tex = new Texture2D(64, 64, TextureFormat.RGBA32, false);
            var col = UIKit.FactionColor(t.Faction);
            int h = t.Id.GetHashCode();
            for (int y = 0; y < 64; y++)
                for (int x = 0; x < 64; x++)
                {
                    float dx = x - 32, dy = y - 32, r = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = Mathf.Atan2(dy, dx);
                    float ring = Mathf.Abs(r - 20) < 3 ? 1 : 0;
                    float spokes = r < 18 && Mathf.Abs(Mathf.Sin(a * (3 + (h & 3)))) > 0.85f ? 0.8f : 0;
                    float core = r < 7 ? 1 : 0;
                    var c = new Color(0.1f, 0.12f, 0.14f) + col * Mathf.Max(ring, Mathf.Max(spokes, core)) * 0.9f;
                    c.a = 1;
                    tex.SetPixel(x, y, c);
                }
            tex.Apply();
            return tex;
        }

        public static void Clear() { _icons.Clear(); _pending.Clear(); _queued.Clear(); }
    }
}
