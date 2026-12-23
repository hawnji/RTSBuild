using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace RTS.Client
{
    /// <summary>
    /// The one UI Toolkit panel of the game. Its units are the same as those of <see cref="UIKit"/>: a screen that is 1080
    /// high, times the player's UI scale. The look is in Resources/UI/Game.uss.
    /// </summary>
    public static class UiRoot
    {
        static UIDocument _doc;
        static PanelSettings _settings;

        public static VisualElement Root
        {
            get
            {
                if (_doc != null) return _doc.rootVisualElement;
                _settings = Resources.Load<PanelSettings>("UI/Panel");
                // A copy, so that the scale of this session is not written into the project's asset.
                _settings = _settings != null ? UnityEngine.Object.Instantiate(_settings) : ScriptableObject.CreateInstance<PanelSettings>();
                if (_settings.themeStyleSheet == null) _settings.themeStyleSheet = Resources.Load<ThemeStyleSheet>("UI/Theme");
                _settings.scaleMode = PanelScaleMode.ConstantPixelSize;
                _settings.scale = Scale;
                var go = new GameObject("UI");
                UnityEngine.Object.DontDestroyOnLoad(go);
                go.SetActive(false);
                _doc = go.AddComponent<UIDocument>();
                _doc.panelSettings = _settings;
                go.SetActive(true);
                var root = _doc.rootVisualElement;
                root.pickingMode = PickingMode.Ignore;
                root.style.position = Position.Absolute;
                root.style.left = 0; root.style.top = 0; root.style.right = 0; root.style.bottom = 0;
                var sheet = Resources.Load<StyleSheet>("UI/Game");
                if (sheet != null) root.styleSheets.Add(sheet); else Debug.LogError("The style sheet of the interface is missing.");
                return root;
            }
        }

        static float Scale => Mathf.Max(0.5f, UnityEngine.Screen.height / 1080f) * Mathf.Clamp(ClientSettings.Current.UiScale, 0.7f, 1.5f);

        public static float Width => UnityEngine.Screen.width / Scale;
        public static float Height => UnityEngine.Screen.height / Scale;
        /// <summary>The mouse in panel units, from the top left.</summary>
        public static Vector2 Mouse => InputState.MouseGui / Scale;

        /// <summary>Follows the window size and notes whether the mouse is over a panel.</summary>
        public static void Update()
        {
            if (_doc == null) return;
            if (!Mathf.Approximately(_settings.scale, Scale)) _settings.scale = Scale;
            var root = _doc.rootVisualElement;
            var hit = root?.panel?.Pick(Mouse);
            InputState.OverPanel = hit != null && hit != root && hit != root.panel.visualTree && root.Contains(hit);
        }
    }

    /// <summary>Short ways to build and change elements. Changes that change nothing cost nothing.</summary>
    public static class Ui
    {
        static readonly Dictionary<string, Texture2D> _icons = new Dictionary<string, Texture2D>();

        public static VisualElement Box(VisualElement parent, string classes, bool solid = false)
        {
            var e = new VisualElement { pickingMode = solid ? PickingMode.Position : PickingMode.Ignore };
            return Add(parent, e, classes);
        }

        public static T Add<T>(VisualElement parent, T e, string classes) where T : VisualElement
        {
            if (!string.IsNullOrEmpty(classes)) foreach (var c in classes.Split(' ')) e.AddToClassList(c);
            parent?.Add(e);
            return e;
        }

        public static Label Text(VisualElement parent, string classes, string text = "")
            => Add(parent, new Label(text) { pickingMode = PickingMode.Ignore, enableRichText = true }, classes);

        public static Texture2D IconTexture(string name)
        {
            if (!_icons.TryGetValue(name, out var t)) _icons[name] = t = Resources.Load<Texture2D>("UI/Icons/" + name);
            return t;
        }

        public static VisualElement Icon(VisualElement parent, string name, string classes = "")
        {
            var e = Box(parent, "icon " + classes);
            e.style.backgroundImage = IconTexture(name);
            return e;
        }

        public static UiButton Button(VisualElement parent, string classes, Action left, string text = null, string icon = null)
        {
            var b = Add(parent, new UiButton { Left = left }, "btn " + classes);
            if (icon != null) b.Icon = Icon(b, icon);
            if (text != null) b.Label = Text(b, "", text);
            return b;
        }

        public static Meter Meter(VisualElement parent, string classes = "") => Add(parent, new Meter(), "meter " + classes);

        public static ScrollView Scroll(VisualElement parent, string classes)
        {
            var s = new ScrollView(ScrollViewMode.Vertical) { horizontalScrollerVisibility = ScrollerVisibility.Hidden, verticalScrollerVisibility = ScrollerVisibility.Auto, focusable = false };
            return Add(parent, s, "thin " + classes);
        }

        public static void Set(this Label l, string text) { if (l.text != text) l.text = text; }

        public static bool Show(this VisualElement e, bool on)
        {
            var d = on ? DisplayStyle.Flex : DisplayStyle.None;
            if (e.style.display != d) e.style.display = d;
            return on;
        }

        public static void Is(this VisualElement e, string cls, bool on) { if (e.ClassListContains(cls) != on) e.EnableInClassList(cls, on); }

        public static void Pic(this VisualElement e, Texture2D t)
        {
            if (!ReferenceEquals(e.userData, t)) { e.userData = t; e.style.backgroundImage = t != null ? new StyleBackground(t) : new StyleBackground(StyleKeyword.None); }
        }

        public static bool Shown(this VisualElement e)
        {
            if (e.panel == null) return false;
            for (var p = e; p != null; p = p.parent) if (p.style.display == DisplayStyle.None) return false;
            return true;
        }

        /// <summary>Whether the mouse is over the place this element takes, also when something else is on top.</summary>
        public static bool Under(this VisualElement e, Vector2 mouse) => e.Shown() && e.worldBound.Contains(mouse);

        public static Color Health(float f) => f > 0.6f ? new Color(0.44f, 0.83f, 0.45f) : f > 0.3f ? new Color(0.94f, 0.71f, 0.23f) : new Color(1f, 0.35f, 0.27f);

        // ------------------------------------------------------------------ tooltips
        /// <summary>The element under the mouse that has something to explain.</summary>
        public static VisualElement TipOwner;
        public static Func<Tip> TipText;

        public static T WithTip<T>(this T e, Func<Tip> tip) where T : VisualElement
        {
            if (e.pickingMode == PickingMode.Ignore) e.pickingMode = PickingMode.Position;
            e.RegisterCallback<PointerEnterEvent>(_ => { TipOwner = e; TipText = tip; });
            e.RegisterCallback<PointerLeaveEvent>(_ => { if (TipOwner == e) { TipOwner = null; TipText = null; } });
            return e;
        }

        public static T WithTip<T>(this T e, string title, string text) where T : VisualElement => e.WithTip(() => new Tip { Title = title, Text = text });

        // ------------------------------------------------------------------ drawing
        /// <summary>Straight lines, one for every two points.</summary>
        public static void Lines(MeshGenerationContext c, List<Vector2> p, float width, Color col)
        {
            int n = p.Count / 2;
            if (n == 0) return;
            var m = c.Allocate(n * 4, n * 6);
            for (int i = 0; i < n; i++)
            {
                Vector2 a = p[i * 2], b = p[i * 2 + 1], d = (b - a).normalized * (width * 0.5f), s = new Vector2(d.y, -d.x);
                Vert(m, a + s, col); Vert(m, b + s, col); Vert(m, b - s, col); Vert(m, a - s, col);
            }
            for (int i = 0; i < n; i++)
            {
                ushort k = (ushort)(i * 4);
                m.SetNextIndex(k); m.SetNextIndex((ushort)(k + 1)); m.SetNextIndex((ushort)(k + 2));
                m.SetNextIndex(k); m.SetNextIndex((ushort)(k + 2)); m.SetNextIndex((ushort)(k + 3));
            }
        }

        static void Vert(MeshWriteData m, Vector2 p, Color c) => m.SetNextVertex(new Vertex { position = new Vector3(p.x, p.y, Vertex.nearZ), tint = c });

        /// <summary>Covers what is left of a rectangle, clockwise from the top, once the share f is done.</summary>
        public static void Wipe(MeshGenerationContext c, Rect r, float f, Color col)
        {
            const int Steps = 40;
            int first = Mathf.Clamp(Mathf.FloorToInt(f * Steps), 0, Steps), n = Steps - first;
            if (n <= 0 || r.width < 1f) return;
            var m = c.Allocate(n + 2, n * 3);
            Vert(m, r.center, col);
            for (int i = 0; i <= n; i++)
            {
                float a = (i == 0 ? f : (first + i) / (float)Steps) * Mathf.PI * 2f, x = Mathf.Sin(a), y = -Mathf.Cos(a);
                float k = 1f / Mathf.Max(Mathf.Abs(x) / (r.width * 0.5f), Mathf.Abs(y) / (r.height * 0.5f));
                Vert(m, r.center + new Vector2(x, y) * k, col);
            }
            for (int i = 0; i < n; i++) { m.SetNextIndex(0); m.SetNextIndex((ushort)(i + 1)); m.SetNextIndex((ushort)(i + 2)); }
        }
    }

    public struct Tip
    {
        public string Title, Text;
        public Attacks Attacks;
    }

    /// <summary>
    /// A button that acts when it is pressed, with either mouse button. It never takes the keyboard, because Space and the
    /// letters belong to the battle.
    /// </summary>
    public class UiButton : VisualElement
    {
        public Action Left, Right;
        public Label Label;
        public new VisualElement Icon;
        public bool Silent;
        public bool Off { get => ClassListContains("off"); set => this.Is("off", value); }
        public bool On { set => this.Is("on", value); }

        public UiButton()
        {
            focusable = false; pickingMode = PickingMode.Position;
            RegisterCallback<PointerDownEvent>(e =>
            {
                var act = e.button == 0 ? Left : e.button == 1 ? Right : null;
                if (act == null || Off) return;
                e.StopPropagation();
                AddToClassList("pressed");
                schedule.Execute(() => RemoveFromClassList("pressed")).StartingIn(110);
                if (!Silent) AudioManager.Play2D("click", AudioBus.Ui, 0.6f);
                act();
            });
        }
    }

    /// <summary>A bar that shows a share from 0 to 1.</summary>
    public class Meter : VisualElement
    {
        readonly VisualElement _fill;
        float _value = -1f; Color _color;

        public Meter()
        {
            pickingMode = PickingMode.Ignore;
            _fill = Ui.Box(this, "meter-fill");
        }

        public float Value
        {
            set
            {
                float v = Mathf.Round(Mathf.Clamp01(value) * 500f) / 5f;
                if (v == _value) return;
                _value = v; _fill.style.width = Length.Percent(v);
            }
        }

        public Color Color { set { if (_color == value) return; _color = value; _fill.style.backgroundColor = value; } }
    }

    /// <summary>Elements that are made when they are needed for the first time and hidden when they are not.</summary>
    public class Pool<T> where T : VisualElement
    {
        readonly Func<int, T> _make;
        public readonly List<T> Items = new List<T>();
        public Pool(Func<int, T> make) { _make = make; }

        public T this[int i]
        {
            get
            {
                while (Items.Count <= i) Items.Add(_make(Items.Count));
                Items[i].Show(true);
                return Items[i];
            }
        }

        /// <summary>Hides everything after the first n.</summary>
        public void Trim(int n) { for (int i = n; i < Items.Count; i++) Items[i].Show(false); }
    }
}
