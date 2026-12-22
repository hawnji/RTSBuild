// Unlit additive vertex-colour shader for muzzle flashes, explosions, beams and tracers.
Shader "RTS/Additive"
{
    Properties
    {
        _Tint ("Tint", Color) = (1,1,1,1)
        [HideInInspector] _Soft ("Soft Particle Edges", Float) = 0
        _Boost ("Brightness (above 1 blooms)", Float) = 1
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent+10" "IgnoreProjector"="True" }
        Blend One OneMinusSrcAlpha   // colour is multiplied by alpha below; flames also cover what is behind them
        ZWrite Off
        Cull Off
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            float3 ToLin(float3 c)
            {
            #if defined(UNITY_COLORSPACE_GAMMA)
                return c;
            #else
                return GammaToLinearSpace(c);
            #endif
            }
            float4 _Tint;
            float _Soft;
            float _Boost;
            sampler2D _RTSNoiseTex;
            struct appdata { float4 vertex : POSITION; float4 color : COLOR; float2 uv : TEXCOORD0; float2 fx : TEXCOORD1; };
            struct v2f { float4 pos : SV_POSITION; float4 color : COLOR; float2 uv : TEXCOORD0; float2 fx : TEXCOORD1; };
            v2f vert (appdata v) { v2f o; o.pos = UnityObjectToClipPos(v.vertex); o.color = float4(ToLin(v.color.rgb), v.color.a) * _Tint; o.uv = v.uv; o.fx = v.fx; return o; }
            float4 frag (v2f i) : SV_Target
            {
                float4 c = i.color;
                // uv runs from -1 to 1 across a particle; fade towards the rim so quads look round and soft.
                float m = saturate(1 - dot(i.uv, i.uv));
                // fx.x = random seed, fx.y = kind + age: 0 plain glow, 2 = flame, eaten away by noise as it ages.
                float kind = floor(i.fx.y), age = frac(i.fx.y);
                float cover = 0;
                if (_Soft > 0.5 && kind > 1.5)
                {
                    float2 q = i.uv * 0.16 + i.fx.x * float2(7.31, 3.17);
                    float n = tex2D(_RTSNoiseTex, q).r * 0.65 + tex2D(_RTSNoiseTex, q * 2.7 + i.fx.x).g * 0.35;
                    float body = saturate(m * 1.5 + (n - 0.5) * 1.3 - age * 0.9);
                    float hot = saturate(body * 1.5 - 0.35);
                    c.rgb = lerp(c.rgb * float3(0.75, 0.42, 0.3), c.rgb + float3(0.35, 0.28, 0.12), hot);
                    c.a *= smoothstep(0.05, 0.45, body) * (m > 0 ? 1 : 0);
                    cover = 0.85;
                }
                else c.a *= lerp(1, m * m, _Soft);
                c.a = saturate(c.a);
                return float4(c.rgb * _Boost * c.a, c.a * cover);
            }
            ENDCG
        }
    }
    Fallback Off
}
