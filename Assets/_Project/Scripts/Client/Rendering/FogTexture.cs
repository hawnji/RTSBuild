using RTS.Sim;
using UnityEngine;
using Terrain = RTS.Sim.Terrain;
using FogMode = RTS.Sim.FogMode;

namespace RTS.Client
{
    /// <summary>
    /// Writes the local team's fog-of-war state into a small texture (one texel per cell) that every shader samples.
    /// Values fade smoothly: unexplored 0, explored 0.42, visible 1.
    /// </summary>
    public class FogTexture
    {
        readonly World _w;
        readonly Texture2D _tex;
        readonly float[] _cur;
        readonly Color32[] _px;
        public int Team;
        public bool RevealAll;

        public FogTexture(World w, int team)
        {
            _w = w; Team = team;
            int W = w.Map.Width, H = w.Map.Height;
            _tex = new Texture2D(W, H, TextureFormat.RGBA32, false, true) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, name = "FogOfWar" };
            _cur = new float[W * H];
            _px = new Color32[W * H];
            Update(1f, true);
            Shader.SetGlobalTexture("_RTSFogTex", _tex);
        }

        public void Update(float dt, bool snap = false)
        {
            int W = _w.Map.Width, H = _w.Map.Height;
            bool enabled = _w.Fog.Enabled && !RevealAll;
            Shader.SetGlobalVector("_RTSFogParams", new Vector4(1f / W, 1f / H, enabled ? 1 : 0, 0));
            if (!enabled) return;
            float k = snap ? 1f : 1f - Mathf.Exp(-dt * 8f);
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    int i = y * W + x;
                    byte s = _w.Fog.CellState(Team, x, y);
                    float target = s == 2 ? 1f : s == 1 ? 0.42f : 0f;
                    _cur[i] += (target - _cur[i]) * k;
                    byte b = (byte)(Mathf.Clamp01(_cur[i]) * 255);
                    _px[i] = new Color32(b, b, b, 255);
                }
            _tex.SetPixels32(_px);
            _tex.Apply(false);
        }

        public void Destroy() { Object.Destroy(_tex); }
    }

    /// <summary>Sun, sky and cloud settings for the custom shaders, chosen per map theme.</summary>
    public static class SceneLighting
    {
        static Light _sun;
        static Color _skyNow, _groundNow, _sunNow, _hazeNow;
        static float _storm = -1f, _flash;

        public static void Apply(MapTheme theme)
        {
            // From the left of the default view and slightly in front, so shadows fall to the right where they can be seen.
            Vector3 dir = new Vector3(-0.62f, 0.74f, 0.08f).normalized;
            Color sky, ground, sun, haze = new Color(0.60f, 0.68f, 0.76f); float cloud = 0.28f;
            switch (theme)
            {
                case MapTheme.Desert: sky = new Color(0.36f, 0.40f, 0.50f); ground = new Color(0.27f, 0.21f, 0.14f); sun = new Color(1.45f, 1.18f, 0.84f); haze = new Color(0.78f, 0.69f, 0.55f); cloud = 0.12f; break;
                case MapTheme.Winter: sky = new Color(0.40f, 0.47f, 0.62f); ground = new Color(0.26f, 0.28f, 0.33f); sun = new Color(1.02f, 0.96f, 0.92f); haze = new Color(0.74f, 0.79f, 0.86f); cloud = 0.25f; break;
                case MapTheme.Wasteland: sky = new Color(0.33f, 0.31f, 0.35f); ground = new Color(0.20f, 0.14f, 0.10f); sun = new Color(1.32f, 0.92f, 0.60f); haze = new Color(0.52f, 0.43f, 0.40f); cloud = 0.35f; break;
                default: sky = new Color(0.34f, 0.41f, 0.54f); ground = new Color(0.17f, 0.17f, 0.12f); sun = new Color(1.42f, 1.24f, 0.98f); break;
            }
            NoiseTexture.Ensure();
            Shader.SetGlobalVector("_RTSLightDir", dir);
            _skyNow = sky; _groundNow = ground; _sunNow = sun; _hazeNow = haze; _storm = -1f; _flash = 0f;
            Weather(0f, 0f, 0f);
            SetHaze(0f);
            Shader.SetGlobalVector("_RTSCloud", new Vector4(cloud, 0.012f, 0.004f, 0.0025f));
            // used by the fallback shaders on the built-in pipeline
            Shader.SetGlobalVector("_RTSAmbient", new Vector4(0.42f, 0.44f, 0.48f, 1));
            Shader.SetGlobalVector("_RTSSun", new Vector4(0.72f, 0.68f, 0.6f, 1));
            RenderSettings.ambientLight = sky;

            // The light exists for its shadow map; colour and strength come from the values above.
            if (_sun == null)
            {
                var go = new GameObject("Sun");
                Object.DontDestroyOnLoad(go);
                _sun = go.AddComponent<Light>();
                _sun.type = LightType.Directional;
                RenderSettings.sun = _sun;
            }
            _sun.shadows = ClientSettings.Current.QualityLevel == 0 ? LightShadows.Hard : LightShadows.Soft;
            _sun.shadowStrength = 1f;
            _sun.transform.rotation = Quaternion.LookRotation(-dir);
        }

        /// <summary>What the sky looks like at the horizon, for the background of the view behind a unit.</summary>
        public static Color Horizon => Color.Lerp(_hazeNow, _hazeNow.Mul(0.42f), Mathf.Max(0f, _storm)).WithA(1f);

        /// <summary>Density of the air. Only used behind a driven unit, where the horizon can be seen.</summary>
        public static void SetHaze(float density)
        {
            var c = QualitySettings.activeColorSpace == ColorSpace.Linear ? Horizon.linear : Horizon;
            Shader.SetGlobalVector("_RTSHaze", new Vector4(c.r, c.g, c.b, density));
        }

        /// <summary>Darkens the scene for a storm (0 to 1). Lightning lights it up for a moment.</summary>
        public static void Weather(float storm, float flash, float dt)
        {
            float s = _storm < 0f ? storm : Mathf.MoveTowards(_storm, storm, dt * 0.35f);
            float f = Mathf.Max(flash, _flash - dt * 4f);
            if (s == _storm && f == _flash) return;
            _storm = s; _flash = Mathf.Max(0f, f);
            var lightning = new Color(0.75f, 0.85f, 1.1f) * _flash;
            Shader.SetGlobalVector("_RTSSky", _skyNow.Mul(1f - 0.4f * s) + lightning * 0.8f);
            Shader.SetGlobalVector("_RTSGround", _groundNow.Mul(1f - 0.35f * s));
            Shader.SetGlobalVector("_RTSSunLin", _sunNow.Mul(1f - 0.72f * s) + lightning);
        }
    }
}
