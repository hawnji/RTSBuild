using UnityEngine;

namespace RTS.Client
{
    /// <summary>
    /// Small tileable noise texture shared by all shaders (_RTSNoiseTex): R soft clouds, G finer clouds, B ridges,
    /// A plain grain. Built once at start-up.
    /// </summary>
    public static class NoiseTexture
    {
        const int Size = 256;
        static Texture2D _tex;

        public static void Ensure()
        {
            if (_tex == null)
            {
                var px = new Color32[Size * Size];
                var r = Channel(4, 5, 11); var g = Channel(9, 4, 37); var b = Channel(5, 5, 71); var a = Channel(64, 2, 101);
                for (int i = 0; i < b.Length; i++) b[i] = 1f - Mathf.Abs(b[i] * 2f - 1f);
                for (int i = 0; i < px.Length; i++) px[i] = new Color(r[i], g[i], b[i], a[i]);
                _tex = new Texture2D(Size, Size, TextureFormat.RGBA32, true, true) { name = "RTS Noise", wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear };
                _tex.SetPixels32(px);
                _tex.Apply(true, true);
            }
            Shader.SetGlobalTexture("_RTSNoiseTex", _tex);
        }

        /// <summary>Tileable fractal value noise stretched to the full 0..1 range.</summary>
        static float[] Channel(int period, int octaves, int seed)
        {
            var d = new float[Size * Size];
            float amp = 1f; int p = period;
            for (int o = 0; o < octaves; o++, amp *= 0.5f, p *= 2)
            {
                var rng = new System.Random(seed + o * 13);
                var grid = new float[p * p];
                for (int i = 0; i < grid.Length; i++) grid[i] = (float)rng.NextDouble();
                for (int y = 0; y < Size; y++)
                {
                    float v = y * p / (float)Size; int y0 = (int)v; float fy = v - y0; fy = fy * fy * (3 - 2 * fy); int y1 = (y0 + 1) % p;
                    for (int x = 0; x < Size; x++)
                    {
                        float u = x * p / (float)Size; int x0 = (int)u; float fx = u - x0; fx = fx * fx * (3 - 2 * fx); int x1 = (x0 + 1) % p;
                        float top = grid[y0 * p + x0] + (grid[y0 * p + x1] - grid[y0 * p + x0]) * fx;
                        float bot = grid[y1 * p + x0] + (grid[y1 * p + x1] - grid[y1 * p + x0]) * fx;
                        d[y * Size + x] += (top + (bot - top) * fy) * amp;
                    }
                }
            }
            float lo = float.MaxValue, hi = float.MinValue;
            foreach (var f in d) { if (f < lo) lo = f; if (f > hi) hi = f; }
            for (int i = 0; i < d.Length; i++) d[i] = (d[i] - lo) / (hi - lo);
            return d;
        }
    }
}
