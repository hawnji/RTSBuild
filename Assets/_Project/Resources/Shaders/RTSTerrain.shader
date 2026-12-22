// Ground shader. Each cell's terrain type is read from a small point-sampled index texture (_RTSCellTex, one texel
// per cell) and the four nearest cells are blended with a height-based blend, so borders between ground types are
// soft and irregular instead of square. Detail comes from the procedural texture array built by TerrainTextures.cs;
// the colour comes from the map theme (_LayerColors). Lighting and fog of war match RTS/VertexLit.
Shader "RTS/Terrain"
{
    Properties
    {
        _Layers ("Layers", 2DArray) = "" {}
        _TexScale ("Detail Scale", Float) = 0.33
        _BlendDepth ("Blend Depth", Range(0.02, 1)) = 0.22
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #pragma require 2darray
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fragment _ _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #include "RTSCommon.hlsl"

            TEXTURE2D_ARRAY(_Layers); SAMPLER(sampler_Layers);
            TEXTURE2D(_RTSCellTex);
            float4 _RTSCellParams;   // x = 1/width, y = 1/height
            CBUFFER_START(UnityPerMaterial)
                float4 _LayerColors[16]; // sRGB theme colour per terrain type
                float _TexScale;
                float _BlendDepth;
            CBUFFER_END

            struct appdata { float4 vertex : POSITION; float3 normal : NORMAL; float4 color : COLOR; };
            struct v2f { float4 pos : SV_POSITION; float4 color : COLOR; float3 wpos : TEXCOORD0; float3 n : TEXCOORD1; };

            v2f vert (appdata v)
            {
                v2f o;
                o.wpos = TransformObjectToWorld(v.vertex.xyz);
                o.pos = TransformWorldToHClip(o.wpos);
                o.n = TransformObjectToWorldNormal(v.normal);
                o.color = v.color;
                return o;
            }

            int LayerAt(int2 cell)
            {
                int2 size = int2(round(1 / _RTSCellParams.xy));
                return (int)floor(LOAD_TEXTURE2D(_RTSCellTex, clamp(cell, 0, size - 1)).r * 255.0 + 0.5);
            }

            float4 Layer(int layer, float2 uv, float2 dx, float2 dy) { return SAMPLE_TEXTURE2D_ARRAY_GRAD(_Layers, sampler_Layers, uv, layer, dx, dy); }

            float4 frag (v2f i) : SV_Target
            {
                float2 uv = i.wpos.xz * _TexScale;
                float2 dx = ddx(uv), dy = ddy(uv);
                // second copy of each texture, turned and at another size: averaged with the first it hides the repeat
                float2 uvM = float2(uv.x * 0.82 - uv.y * 0.57, uv.y * 0.82 + uv.x * 0.57) * 0.61 + 0.37;
                float2 dxM = float2(dx.x * 0.82 - dx.y * 0.57, dx.y * 0.82 + dx.x * 0.57) * 0.61, dyM = float2(dy.x * 0.82 - dy.y * 0.57, dy.y * 0.82 + dy.x * 0.57) * 0.61;
                float flatten = saturate((max(length(dx), length(dy)) - 0.006) / 0.012) * 0.6;   // calmer when zoomed out

                // Smooth 3x3 weights, with the lookup position bent by noise, turn cell staircases into natural edges.
                float4 warp = RtsNoise(i.wpos.xz * 0.11);
                float4 warp2 = RtsNoise(i.wpos.xz * 0.43 + 0.5);
                float2 p = i.wpos.xz + (warp.rg - 0.5) * 1.3 + (warp2.rg - 0.5) * 0.5;
                int2 c0 = (int2)floor(p);
                float2 f = p - c0;
                float2 w0 = 0.5 * (1 - f) * (1 - f), w2 = 0.5 * f * f, w1 = 1 - w0 - w2;
                float wx[3] = { w0.x, w1.x, w2.x }, wy[3] = { w0.y, w1.y, w2.y };

                // gather the distinct ground types (at most four matter)
                int id[4] = { -1, -1, -1, -1 };
                float wt[4] = { 0, 0, 0, 0 };
                [unroll] for (int y = 0; y < 3; y++)
                    [unroll] for (int x = 0; x < 3; x++)
                    {
                        int l = LayerAt(c0 + int2(x - 1, y - 1));
                        float w = wx[x] * wy[y];
                        bool placed = false;
                        [unroll] for (int k = 0; k < 4; k++)
                            if (!placed && (id[k] == l || id[k] < 0)) { id[k] = l; wt[k] += w; placed = true; }
                    }

                float3 col[4]; float hs[4]; float best = -1; int bi = 0;
                [unroll] for (int k = 0; k < 4; k++)
                {
                    col[k] = 0; hs[k] = -10;
                    [branch] if (id[k] >= 0 && wt[k] > 0.02)
                    {
                        float4 t = Layer(id[k], uv, dx, dy);
                        float3 t2 = Layer(id[k], uvM, dxM, dyM).rgb;
                        col[k] = lerp(lerp(t.rgb, t2, 0.5) * 2.0, 0.92, flatten) * RtsToLinear(_LayerColors[id[k]].rgb);
                        hs[k] = wt[k] * 1.6 + t.a * 0.5;
                        if (hs[k] > best) { best = hs[k]; bi = k; }
                    }
                }
                float3 albedo = 0; float sum = 1e-5;
                [unroll] for (int j = 0; j < 4; j++)
                {
                    float bw = max(hs[j] - (best - _BlendDepth), 0);
                    albedo += col[j] * bw; sum += bw;
                }
                albedo /= sum;

                // small bumps from the winning layer's height
                int top = id[bi];
                float e = 0.012;
                float h0 = Layer(top, uv, dx, dy).a;
                float hx = Layer(top, uv + float2(e, 0), dx, dy).a, hz = Layer(top, uv + float2(0, e), dx, dy).a;
                float3 n = normalize(normalize(i.n) - float3(hx - h0, 0, hz - h0) * 1.1);

                // large patches of lusher and drier ground so big fields do not look like one repeated tile
                // two rotated samples with unrelated periods, so the pattern never lines up with itself
                float2 r1 = float2(i.wpos.x * 0.80 + i.wpos.z * 0.60, i.wpos.z * 0.80 - i.wpos.x * 0.60) * 0.0127;
                float2 r2 = float2(i.wpos.x * 0.34 - i.wpos.z * 0.94, i.wpos.z * 0.34 + i.wpos.x * 0.94) * 0.0311;
                float patches = saturate(RtsNoise(r1 + 0.7).r * 0.6 + RtsNoise(r2).r * 0.55 - 0.08);
                albedo *= lerp(float3(0.84, 0.90, 0.86), float3(1.12, 1.05, 0.97), patches);
                albedo *= 1 + (warp2.b - 0.5) * 0.16 + (RtsNoise(i.wpos.xz * 1.3).g - 0.5) * 0.14;   // close-up grain
                albedo *= i.color.rgb * 2.0;   // per-vertex brightness variation (0.5 = none)
                // steep slopes show bare earth
                float slope = saturate((0.86 - normalize(i.n).y) * 4);
                albedo = lerp(albedo, float3(0.115, 0.085, 0.06) * (0.6 + h0), slope * 0.65);

                float3 L = normalize(_RTSLightDir.xyz + float3(0.0001, 0, 0));
                float lam = saturate(dot(n, L));
                float3 lit = albedo * (RtsAmbient(n) + _RTSSunLin.rgb * lam * RtsSunlight(i.wpos));
                lit *= RtsFog(i.wpos);
                return float4(RtsHaze(lit, i.wpos), 1);
            }
            ENDHLSL
        }
        Pass
        {
            Tags { "LightMode"="ShadowCaster" }
            ZWrite On ZTest LEqual ColorMask 0
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #include "RTSCommon.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float4 _LayerColors[16];
                float _TexScale;
                float _BlendDepth;
            CBUFFER_END
            struct appdata { float4 vertex : POSITION; float3 normal : NORMAL; };
            float4 vert (appdata v) : SV_POSITION { return RtsShadowClip(TransformObjectToWorld(v.vertex.xyz), TransformObjectToWorldNormal(v.normal)); }
            half4 frag () : SV_Target { return 0; }
            ENDHLSL
        }
    }
    // Fallback without shadows for the built-in pipeline.
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #pragma require 2darray
            #include "UnityCG.cginc"

            float3 ToLin(float3 c)
            {
            #if defined(UNITY_COLORSPACE_GAMMA)
                return c;
            #else
                return GammaToLinearSpace(c);
            #endif
            }

            UNITY_DECLARE_TEX2DARRAY(_Layers);
            sampler2D _RTSCellTex;
            float4 _RTSCellParams;   // x = 1/width, y = 1/height
            float4 _LayerColors[16]; // sRGB theme colour per terrain type
            float _TexScale;
            float _BlendDepth;

            sampler2D _RTSFogTex;
            float4 _RTSFogParams;
            float4 _RTSLightDir;
            float4 _RTSAmbient;
            float4 _RTSSun;

            struct appdata { float4 vertex : POSITION; float3 normal : NORMAL; float4 color : COLOR; };
            struct v2f { float4 pos : SV_POSITION; float4 color : COLOR; float3 wpos : TEXCOORD0; float3 n : TEXCOORD1; };

            v2f vert (appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.wpos = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.n = UnityObjectToWorldNormal(v.normal);
                o.color = v.color;
                return o;
            }

            float LayerAt(float2 cell)
            {
                float r = tex2Dlod(_RTSCellTex, float4((cell + 0.5) * _RTSCellParams.xy, 0, 0)).r;
                return floor(r * 255.0 + 0.5);
            }

            float3 Albedo(float layer, float2 uv, float2 uvMacro, out float h)
            {
                float4 t = UNITY_SAMPLE_TEX2DARRAY(_Layers, float3(uv, layer));
                float3 macro = UNITY_SAMPLE_TEX2DARRAY(_Layers, float3(uvMacro, layer)).rgb * 2.0;
                h = t.a;
                int li = (int)layer;
                return t.rgb * 2.0 * lerp(1.0, macro, 0.35) * ToLin(_LayerColors[li].rgb);
            }

            float4 frag (v2f i) : SV_Target
            {
                float2 cell = i.wpos.xz - 0.5;
                float2 b = floor(cell);
                float2 f = cell - b;
                float l00 = LayerAt(b), l10 = LayerAt(b + float2(1, 0)), l01 = LayerAt(b + float2(0, 1)), l11 = LayerAt(b + float2(1, 1));
                float2 uv = i.wpos.xz * _TexScale;
                float2 uvM = i.wpos.xz * _TexScale * 0.17 + 0.37;
                float3 albedo;
                if (l00 == l10 && l00 == l01 && l00 == l11)
                {
                    float h;
                    albedo = Albedo(l00, uv, uvM, h);
                }
                else
                {
                    float h00, h10, h01, h11;
                    float3 a00 = Albedo(l00, uv, uvM, h00), a10 = Albedo(l10, uv, uvM, h10);
                    float3 a01 = Albedo(l01, uv, uvM, h01), a11 = Albedo(l11, uv, uvM, h11);
                    float4 w = float4((1 - f.x) * (1 - f.y), f.x * (1 - f.y), (1 - f.x) * f.y, f.x * f.y);
                    // height blend: the higher (bilinear weight + texture height) wins, with a soft edge
                    float4 s = w + float4(h00, h10, h01, h11) * 0.5;
                    float m = max(max(s.x, s.y), max(s.z, s.w)) - _BlendDepth;
                    float4 bw = max(s - m, 0);
                    albedo = (a00 * bw.x + a10 * bw.y + a01 * bw.z + a11 * bw.w) / (bw.x + bw.y + bw.z + bw.w + 1e-5);
                }
                albedo *= i.color.rgb * 2.0;   // per-vertex brightness variation (0.5 = none)

                float3 n = normalize(i.n);
                float3 L = normalize(_RTSLightDir.xyz + float3(0.0001, 0, 0));
                float lam = saturate(dot(n, L));
                float3 amb = _RTSAmbient.rgb + max(0, n.y) * 0.08;
                float3 lit = albedo * (amb + _RTSSun.rgb * lam);
                if (_RTSFogParams.z > 0.5) lit *= tex2D(_RTSFogTex, i.wpos.xz * _RTSFogParams.xy).r;
                return float4(lit, 1);
            }
            ENDCG
        }
    }
    Fallback Off
}
