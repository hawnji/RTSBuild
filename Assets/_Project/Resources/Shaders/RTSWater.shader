// Animated translucent water surface. Vertex colours carry depth tint; waves are a cheap
// procedural ripple in the fragment stage. Fog of war darkens water like terrain.
Shader "RTS/Water"
{
    Properties { _Tint ("Tint", Color) = (1,1,1,0.82) }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Transparent" "Queue"="Transparent-50" }
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fragment _ _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #include "RTSCommon.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float4 _Tint;
            CBUFFER_END
            // uv.x is the water depth in world units, negative under the banks (TerrainRenderer)
            struct appdata { float4 vertex : POSITION; float4 color : COLOR; float2 uv : TEXCOORD0; };
            struct v2f { float4 pos : SV_POSITION; float4 color : COLOR; float3 wpos : TEXCOORD0; float depth : TEXCOORD1; };
            v2f vert (appdata v)
            {
                v2f o;
                float3 wp = TransformObjectToWorld(v.vertex.xyz);
                wp.y += sin(wp.x * 1.3 + _Time.y * 1.4) * 0.012 + cos(wp.z * 1.1 + _Time.y) * 0.012;
                o.wpos = wp;
                o.pos = TransformWorldToHClip(wp);
                o.color = float4(RtsToLinear(v.color.rgb), v.color.a) * _Tint;
                o.depth = v.uv.x;
                return o;
            }

            float Wave(float2 p)
            {
                float t = _Time.y;
                return RtsNoise(p * 0.16 + float2(t * 0.012, t * 0.008)).r * 0.6 + RtsNoise(p * 0.41 - float2(t * 0.02, -t * 0.015)).g * 0.4;
            }

            float4 frag (v2f i) : SV_Target
            {
                float2 p = i.wpos.xz;
                float e = 0.07;
                float h = Wave(p);
                float3 n = normalize(float3(h - Wave(p + float2(e, 0)), 0.16, h - Wave(p + float2(0, e))));
                float3 L = normalize(_RTSLightDir.xyz + float3(0.0001, 0, 0));
                float3 V = RtsViewDir(i.wpos);
                float sun = RtsSunlight(i.wpos);
                float3 c = i.color.rgb * (RtsAmbient(n) + _RTSSunLin.rgb * saturate(dot(n, L)) * sun);
                float fres = 0.05 + 0.75 * pow(1 - saturate(dot(n, V)), 4);
                float3 sky = _RTSSky.rgb * (1.2 + 0.6 * saturate(reflect(-V, n).y));
                c = lerp(c, sky, fres);
                c += _RTSSunLin.rgb * pow(saturate(dot(n, normalize(L + V))), 180) * 2.2 * sun;   // sun glitter
                // foam: a broken line that breathes along the shore, plus thin caps
                float fn = RtsNoise(p * 0.55 + float2(_Time.y * 0.02, 0)).g * 0.6 + RtsNoise(p * 1.7 - _Time.y * 0.015).b * 0.4;
                float depth = i.depth + (fn - 0.5) * 0.09;      // noise bends the waterline away from the cell grid
                float reach = 0.055 + 0.025 * sin(_Time.y * 0.9 + p.x * 0.8 + p.y * 0.6);
                float foam = (1 - smoothstep(0, reach, depth)) * smoothstep(0.35, 0.65, RtsNoise(p * 0.9 + _Time.y * 0.01).g) * 0.6;
                foam += smoothstep(0.74, 0.82, h) * 0.12;
                c = lerp(c, (RtsAmbient(float3(0, 1, 0)) + _RTSSunLin.rgb * 0.6 * sun) * 0.85, saturate(foam) * 0.6);
                float a = saturate(i.color.a * lerp(0.45, 1, saturate(depth * 4)) + foam * 0.4 + fres * 0.3) * smoothstep(-0.02, 0.05, depth);
                return float4(RtsHaze(c * RtsFog(i.wpos), i.wpos), a);
            }
            ENDHLSL
        }
    }
    // Fallback without shadows for the built-in pipeline.
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent-50" "IgnoreProjector"="True" }
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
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
            float4 _RTSSun;
            float4 _Tint;
            struct appdata { float4 vertex : POSITION; float4 color : COLOR; };
            struct v2f { float4 pos : SV_POSITION; float4 color : COLOR; float3 wpos : TEXCOORD0; };
            v2f vert (appdata v)
            {
                v2f o;
                float4 wp = mul(unity_ObjectToWorld, v.vertex);
                wp.y += sin(wp.x * 1.3 + _Time.y * 1.4) * 0.03 + cos(wp.z * 1.1 + _Time.y) * 0.03;
                o.pos = mul(UNITY_MATRIX_VP, wp);
                o.wpos = wp.xyz;
                o.color = float4(ToLin(v.color.rgb), v.color.a) * _Tint;
                return o;
            }
            float4 frag (v2f i) : SV_Target
            {
                float r = sin(i.wpos.x * 3.1 + i.wpos.z * 1.7 + _Time.y * 2.2) * sin(i.wpos.z * 2.3 - _Time.y * 1.6);
                float3 c = i.color.rgb * (0.85 + _RTSSun.rgb * 0.15) + saturate(r - 0.6) * 0.35;
                if (_RTSFogParams.z > 0.5) c *= tex2D(_RTSFogTex, i.wpos.xz * _RTSFogParams.xy).r;
                return float4(c, i.color.a);
            }
            ENDCG
        }
    }
    Fallback Off
}
