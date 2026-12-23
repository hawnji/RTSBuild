// Opaque vertex-colour shader used for terrain, units and structures.
// Written as a plain CG pass without lighting-mode tags so it renders identically under the
// Universal Render Pipeline (as SRPDefaultUnlit) and the built-in pipeline. Lighting is a simple
// directional lambert term driven by global properties set from LightingRig.cs, and fog of war is
// sampled from a global texture written by FogTexture.cs.
Shader "RTS/VertexLit"
{
    Properties
    {
        _Detail ("Surface Detail", Range(0,1)) = 0
        _Tint ("Tint", Color) = (1,1,1,1)
        _FogAmount ("Fog Of War Amount", Range(0,1)) = 1
        _Emission ("Emission", Range(0,1)) = 0
        _Spec ("Specular", Range(0,1)) = 0
        _Rim ("Rim Light", Range(0,1)) = 0
        _VertexGlow ("Vertex Alpha Glow", Range(0,1)) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #pragma multi_compile_instancing
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fragment _ _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #include "RTSCommon.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float _FogAmount;
                float _Emission;
                float _Spec;
                float _Rim;
                float _VertexGlow;
                float _Detail;
            CBUFFER_END
            UNITY_INSTANCING_BUFFER_START(Props)
                UNITY_DEFINE_INSTANCED_PROP(float4, _Tint)
            UNITY_INSTANCING_BUFFER_END(Props)

            struct appdata { float4 vertex : POSITION; float3 normal : NORMAL; float4 color : COLOR; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct v2f { float4 pos : SV_POSITION; float4 color : COLOR; float3 wpos : TEXCOORD0; float3 n : TEXCOORD1; float3 opos : TEXCOORD2; float3 on : TEXCOORD3; UNITY_VERTEX_INPUT_INSTANCE_ID };

            v2f vert (appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_TRANSFER_INSTANCE_ID(v, o);
                o.wpos = TransformObjectToWorld(v.vertex.xyz);
                o.pos = TransformWorldToHClip(o.wpos);
                o.n = TransformObjectToWorldNormal(v.normal);
                o.color = float4(RtsToLinear(v.color.rgb), v.color.a);
                o.opos = v.vertex.xyz; o.on = v.normal;
                return o;
            }

            float4 frag (v2f i, FRONT_FACE_TYPE facing : FRONT_FACE_SEMANTIC) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                float4 tint = UNITY_ACCESS_INSTANCED_PROP(Props, _Tint);
                float side = IS_FRONT_VFACE(facing, 1.0, -1.0);
                float3 n = normalize(i.n) * side;
                float3 c = i.color.rgb * tint.rgb;
                float gloss = 1;
                if (_Detail > 0)
                {
                    // Surface detail in model space: blotchy wear, fine grain, dust near the ground and panel seams.
                    float3 an = abs(i.on);
                    float2 uv = an.y > max(an.x, an.z) ? i.opos.xz : (an.x > an.z ? i.opos.zy : i.opos.xy);
                    float4 big = RtsNoise(uv * 0.55 + 0.13);
                    float4 fine = RtsNoise(uv * 2.7);
                    float wear = (big.r - 0.5) * 0.55 + (fine.g - 0.5) * 0.35;
                    c *= 1 + wear * _Detail;
                    float lum = dot(c, float3(0.3, 0.55, 0.15));
                    // rain streaks and dust gathering low on vertical faces
                    float low = saturate(1 - i.opos.y * 3.0) * (1 - an.y);
                    c = lerp(c, float3(0.16, 0.12, 0.075) * (0.6 + lum), saturate(low * (0.25 + big.g * 0.5)) * 0.55 * _Detail);
                    float2 g = abs(frac(uv * 3.2 + 0.5) - 0.5) / 3.2;
                    float w = max(fwidth(uv.x), fwidth(uv.y));
                    float seam = saturate(1 - min(g.x, g.y) / (0.005 + w * 0.6)) * saturate(1 - w * 28);
                    c *= 1 - seam * 0.22 * _Detail;
                    gloss = saturate(0.55 + (big.b - 0.5) * 1.4);
                }

                // The tint's alpha tells how whole a structure is: soot spreads and holes open as it goes down.
                float hurt = 1 - tint.a, ember = 0;
                if (hurt > 0.01)
                {
                    float3 bn = abs(i.on);
                    float2 buv = bn.y > max(bn.x, bn.z) ? i.opos.xz : (bn.x > bn.z ? i.opos.zy : i.opos.xy);
                    float4 patchy = RtsNoise(buv * 0.34 + 0.37);
                    float4 rough = RtsNoise(buv * 1.9 + 0.71);
                    float m = patchy.g * 0.62 + rough.r * 0.38;
                    float edge = lerp(0.72, 0.40, saturate(hurt));
                    float soot = smoothstep(edge - 0.10, edge + 0.08, m);
                    float hole = smoothstep(edge + 0.10, edge + 0.125, m) * step(0.3, hurt);
                    float rim = smoothstep(edge + 0.06, edge + 0.095, m) * (1 - hole) * step(0.3, hurt);
                    c *= 1 - 0.22 * hurt;
                    c = lerp(c, float3(0.022, 0.019, 0.017) * (0.6 + rough.b), soot * 0.82);
                    c = lerp(c, float3(0.20, 0.155, 0.115) * (0.6 + rough.g * 0.8), rim * 0.6);
                    c = lerp(c, float3(0.004, 0.0035, 0.003), hole);
                    gloss *= 1 - soot * 0.9;
                    // A few glowing spots deep in the holes, never on the ground slab.
                    float4 coal = RtsNoise(buv * 5.3 + 0.19);
                    ember = hole * smoothstep(0.6, 0.95, hurt) * step(0.12, i.opos.y) * smoothstep(0.62, 0.78, coal.b + 0.05 * sin(_Time.y * 5 + i.wpos.x * 3 + i.wpos.z * 4));
                }

                float3 L = normalize(_RTSLightDir.xyz + float3(0.0001, 0, 0));
                float lam = saturate(dot(n, L));
                float sun = RtsSunlight(i.wpos);
                float3 lit = c * (RtsAmbient(n) + _RTSSunLin.rgb * lam * sun);
                // Vertex alpha below 1 marks self-lit parts (lights, glowing panels) in imported models.
                float glow = (1 - i.color.a) * 6 * _VertexGlow;
                lit += c * (_Emission + glow) + float3(0.55, 0.12, 0.018) * ember;
                if (_Spec > 0 || _Rim > 0)
                {
                    float3 V = RtsViewDir(i.wpos);
                    float3 H = normalize(L + V);
                    float ndv = saturate(dot(n, V));
                    float sharp = lerp(14, 60, gloss);
                    float spec = pow(saturate(dot(n, H)), sharp) * (0.25 + gloss) * _Spec * lam * sun;
                    float fres = pow(1 - ndv, 4);
                    // simple sky reflection so metal and glass pick up the sky on glancing faces
                    float3 refl = lerp(_RTSGround.rgb, _RTSSky.rgb * 1.6, saturate(reflect(-V, n).y * 0.6 + 0.4));
                    lit += _RTSSunLin.rgb * spec * (0.35 + c) + refl * (0.04 + fres * 0.5) * _Rim * gloss;
                }
                lit *= lerp(1, RtsFog(i.wpos), _FogAmount);
                return float4(RtsHaze(lit, i.wpos), 1);
            }
            ENDHLSL
        }
        Pass
        {
            Tags { "LightMode"="ShadowCaster" }
            ZWrite On ZTest LEqual ColorMask 0 Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #pragma multi_compile_instancing
            #include "RTSCommon.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float _FogAmount;
                float _Emission;
                float _Spec;
                float _Rim;
                float _VertexGlow;
                float _Detail;
            CBUFFER_END
            UNITY_INSTANCING_BUFFER_START(Props)
                UNITY_DEFINE_INSTANCED_PROP(float4, _Tint)
            UNITY_INSTANCING_BUFFER_END(Props)
            struct appdata { float4 vertex : POSITION; float3 normal : NORMAL; UNITY_VERTEX_INPUT_INSTANCE_ID };
            float4 vert (appdata v) : SV_POSITION
            {
                UNITY_SETUP_INSTANCE_ID(v);
                return RtsShadowClip(TransformObjectToWorld(v.vertex.xyz), TransformObjectToWorldNormal(v.normal));
            }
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
            Cull Off
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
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
            float4 _RTSFogParams;   // x = 1/width, y = 1/height, z = enabled
            float4 _RTSLightDir;    // towards the light
            float4 _RTSAmbient;
            float4 _RTSSun;
            float _FogAmount;
            float _Emission;
            float _Spec;
            float _Rim;
            float _VertexGlow;

            UNITY_INSTANCING_BUFFER_START(Props)
                UNITY_DEFINE_INSTANCED_PROP(float4, _Tint)
            UNITY_INSTANCING_BUFFER_END(Props)

            struct appdata { float4 vertex : POSITION; float3 normal : NORMAL; float4 color : COLOR; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct v2f { float4 pos : SV_POSITION; float4 color : COLOR; float3 wpos : TEXCOORD0; float3 n : TEXCOORD1; UNITY_VERTEX_INPUT_INSTANCE_ID };

            v2f vert (appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_TRANSFER_INSTANCE_ID(v, o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.wpos = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.n = UnityObjectToWorldNormal(v.normal);
                o.color = float4(ToLin(v.color.rgb), v.color.a);
                return o;
            }

            float4 frag (v2f i, float facing : VFACE) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                float4 tint = UNITY_ACCESS_INSTANCED_PROP(Props, _Tint);
                float3 n = normalize(i.n) * (facing > 0 ? 1 : -1);
                float3 L = normalize(_RTSLightDir.xyz + float3(0.0001, 0, 0));
                float lam = saturate(dot(n, L));
                float3 amb = _RTSAmbient.rgb + max(0, n.y) * 0.08;
                float3 c = i.color.rgb * tint.rgb * lerp(0.45, 1, tint.a);
                // Vertex alpha below 1 marks self-lit parts (lights, glowing panels) in imported models.
                float glow = (1 - i.color.a) * 4 * _VertexGlow;
                float3 lit = c * (amb + _RTSSun.rgb * lam) + c * (_Emission + glow);
                if (_Spec > 0 || _Rim > 0)
                {
                    float3 V = normalize(_WorldSpaceCameraPos.xyz - i.wpos);
                    if (unity_OrthoParams.w > 0.5) V = normalize(UNITY_MATRIX_V[2].xyz);
                    float3 H = normalize(L + V);
                    float spec = pow(saturate(dot(n, H)), 24) * _Spec * saturate(lam * 4);
                    float rim = pow(1 - saturate(dot(n, V)), 3) * _Rim;
                    lit += _RTSSun.rgb * spec + (amb + _RTSSun.rgb * 0.3) * rim * c;
                }
                float fog = 1;
                if (_RTSFogParams.z > 0.5) fog = tex2D(_RTSFogTex, i.wpos.xz * _RTSFogParams.xy).r;
                lit *= lerp(1, fog, _FogAmount);
                return float4(lit, 1);
            }
            ENDCG
        }
    }
    Fallback Off
}
