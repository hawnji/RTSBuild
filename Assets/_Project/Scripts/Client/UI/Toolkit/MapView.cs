using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace RTS.Client
{
    /// <summary>Shows the minimap: the map turned with the camera, the view of the camera and alerts.</summary>
    public class MapView : VisualElement
    {
        readonly Minimap _map;
        readonly VisualElement _image, _paint;
        readonly Label _off;
        readonly Vector2[] _corners = new Vector2[4];
        readonly List<Vector2> _lines = new List<Vector2>();

        public MapView(Minimap map)
        {
            _map = map;
            AddToClassList("map");
            pickingMode = PickingMode.Position;
            _image = Ui.Box(this, "map-image");
            _image.style.backgroundImage = new StyleBackground((Texture2D)map.Texture);
            _paint = Ui.Box(this, "map-paint");
            _paint.generateVisualContent += Paint;
            _off = Ui.Text(this, "map-off", "<b>RADAR OFFLINE</b>\nBuild a radar and keep it powered");
        }

        public void Update(bool input)
        {
            bool on = _map.RadarOnline;
            _image.Show(on); _paint.Show(on); _off.Show(!on);
            if (!on || contentRect.width < 1f) return;
            var r = new Rect(0, 0, contentRect.width, contentRect.height);
            float k = _map.ScaleIn(r), w = _map.Texture.width * k, h = _map.Texture.height * k;
            _image.style.width = w; _image.style.height = h;
            _image.style.left = (r.width - w) * 0.5f; _image.style.top = (r.height - h) * 0.5f;
            _image.style.rotate = new Rotate(new Angle(-_map.Yaw, AngleUnit.Degree));
            _paint.MarkDirtyRepaint();
            if (input) _map.Interact(worldBound, UiRoot.Mouse);
        }

        void Paint(MeshGenerationContext c)
        {
            var r = new Rect(0, 0, _paint.contentRect.width, _paint.contentRect.height);
            if (r.width < 1f) return;
            _map.ViewCorners(r, _corners);
            _lines.Clear();
            for (int i = 0; i < 4; i++) { _lines.Add(_corners[i]); _lines.Add(_corners[(i + 1) % 4]); }
            Ui.Lines(c, _lines, 1.6f, new Color(1f, 1f, 1f, 0.9f));
            foreach (var p in _map.Pings)
            {
                var at = _map.ToMini(r, p.p); float s = 6 + (3f - p.t) * 8f % 12f;
                _lines.Clear();
                var a = at + new Vector2(-s, -s); var b = at + new Vector2(s, -s); var d = at + new Vector2(s, s); var e = at + new Vector2(-s, s);
                _lines.Add(a); _lines.Add(b); _lines.Add(b); _lines.Add(d); _lines.Add(d); _lines.Add(e); _lines.Add(e); _lines.Add(a);
                var col = p.c; col.a = Mathf.Clamp01(p.t);
                Ui.Lines(c, _lines, 2f, col);
            }
        }
    }
}
