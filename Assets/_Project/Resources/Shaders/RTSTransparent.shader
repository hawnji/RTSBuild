// Unlit alpha-blended vertex-colour shader for selection rings, health bars, placement previews,
// smoke and other transparent effects. Pipeline-agnostic (works in URP and built-in).
Shader "RTS/Transparent"
{
    Properties
    {
        _Tint ("Tint", Color) = (1,1,1,1)
        _FogAmount ("Fog Of War Amount", Range(0,1)) = 0
        [HideInInspector] _Soft ("Soft Particle Edges", Float) = 0
        [Enum(UnityEngine.Rendering.CompareFunction)] _ZTest ("ZTest", Float) = 4
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent" "IgnoreProjector"="True" }
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        ZTest [_ZTest]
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
            sampler2D _RTSFogTex;
            float4 _RTSFogParams;
            float4 _Tint;
            float _FogAmount;
            float _Soft;
            sampler2D _RTSNoiseTex;
            float4 _RTSLightDir;
            struct appdata { float4 vertex : POSITION; float4 color : COLOR; float2 uv : TEXCOORD0; float2 fx : TEXCOORD1; };
            struct v2f { float4 pos : SV_POSITION; float4 color : COLOR; float3 wpos : TEXCOORD0; float2 uv : TEXCOORD1; float2 fx : TEXCOORD2; };
            v2f vert (appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.wpos = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.color = float4(ToLin(v.color.rgb), v.color.a) * _Tint;
                o.uv = v.uv;
                o.fx = v.fx;
                return o;
            }
            float4 frag (v2f i) : SV_Target
            {
                float4 c = i.color;
                float m = saturate(1 - dot(i.uv, i.uv));
                // fx.x = random seed, fx.y = kind + age: 0 plain round particle, 1 = billowing smoke, 3 = ground stain
                float kind = floor(i.fx.y), age = frac(i.fx.y);
                if (_Soft > 0.5 && kind > 0.5)
                {
                    float2 q = i.uv * (kind > 2.5 ? 0.22 : 0.13) + i.fx.x * float2(5.71, 9.13);
                    float n = tex2D(_RTSNoiseTex, q).r * 0.6 + tex2D(_RTSNoiseTex, q * 2.9 + i.fx.x).g * 0.4;
                    if (kind > 2.5) c.a *= smoothstep(0.1, 1.05, m * 1.1 + (n - 0.5) * 1.0) * saturate(m * 3);
                    else
                    {
                        float body = saturate(m * 1.35 + (n - 0.5) * 1.2 - age * 0.35);
                        c.a *= smoothstep(0.05, 0.6, body) * saturate(m * 3);
                        // puffs are brighter on the sunny side, which gives them volume
                        float2 ld = normalize(mul((float3x3)UNITY_MATRIX_V, _RTSLightDir.xyz).xy + 0.0001);
                        c.rgb *= 0.72 + 0.42 * saturate(dot(i.uv, ld) * 0.6 + 0.45 + (n - 0.5) * 0.9);
                    }
                }
                else c.a *= lerp(1, m * m, _Soft);   // round, soft particles (uv is -1..1)
                if (_RTSFogParams.z > 0.5 && _FogAmount > 0) c.rgb *= lerp(1, tex2D(_RTSFogTex, i.wpos.xz * _RTSFogParams.xy).r, _FogAmount);
                return c;
            }
            ENDCG
        }
    }
    Fallback Off
}
