// Shared lighting for the game's URP shaders: main-light shadows, sky/ground ambient, drifting cloud shade and fog of
// war. Global values are set by SceneLighting (FogTexture.cs) and NoiseTexture.cs.
#ifndef RTS_COMMON_INCLUDED
#define RTS_COMMON_INCLUDED

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

TEXTURE2D(_RTSFogTex);   SAMPLER(sampler_RTSFogTex);
TEXTURE2D(_RTSNoiseTex); SAMPLER(sampler_RTSNoiseTex);
float4 _RTSFogParams;   // x = 1/width, y = 1/height, z = enabled
float4 _RTSLightDir;    // towards the light
float4 _RTSSky;         // ambient from above (linear)
float4 _RTSGround;      // ambient from below (linear)
float4 _RTSSunLin;      // sunlight (linear, may exceed 1)
float4 _RTSCloud;       // x = strength, y = scale, zw = drift per second
float4 _RTSHaze;        // rgb = colour of the air (linear), w = density (0 in the view from above)

float3 RtsToLinear(float3 c)
{
#if defined(UNITY_COLORSPACE_GAMMA)
    return c;
#else
    return c * (c * (c * 0.305306011 + 0.682171111) + 0.012522878);
#endif
}

float4 RtsNoise(float2 uv) { return SAMPLE_TEXTURE2D(_RTSNoiseTex, sampler_RTSNoiseTex, uv); }

float RtsFog(float3 wpos)
{
    if (_RTSFogParams.z < 0.5) return 1;
    return SAMPLE_TEXTURE2D(_RTSFogTex, sampler_RTSFogTex, wpos.xz * _RTSFogParams.xy).r;
}

/// Direct light reaching a point: shadow map times slow cloud shade.
float RtsSunlight(float3 wpos)
{
    float s = MainLightRealtimeShadow(TransformWorldToShadowCoord(wpos));
    float c = RtsNoise(wpos.xz * _RTSCloud.y + _RTSCloud.zw * _Time.y).r;
    return s * (1 - _RTSCloud.x * smoothstep(0.48, 0.72, c));
}

float3 RtsAmbient(float3 n) { return lerp(_RTSGround.rgb, _RTSSky.rgb, n.y * 0.5 + 0.5); }

float3 RtsViewDir(float3 wpos)
{
    if (unity_OrthoParams.w > 0.5) return normalize(UNITY_MATRIX_V[2].xyz);
    return normalize(_WorldSpaceCameraPos.xyz - wpos);
}

/// Air between the camera and a point, so that the ground fades into the sky when a unit is driven. Unexplored ground is
/// mist here instead of black, which would stand in front of the horizon like a wall.
float3 RtsHaze(float3 lit, float3 wpos)
{
    if (_RTSHaze.w <= 0) return lit;
    float d = distance(_WorldSpaceCameraPos.xyz, wpos) * _RTSHaze.w;
    float known = saturate(RtsFog(wpos) * 3);
    return lerp(_RTSHaze.rgb * (1 - 0.35 * (1 - known) * exp(-d * d)), lit, exp(-d * d) * known);
}

// ---------------------------------------------------------------------------------------------- shadow caster helper
float3 _LightDirection;

float4 RtsShadowClip(float3 wpos, float3 n)
{
    float4 p = TransformWorldToHClip(ApplyShadowBias(wpos, n, _LightDirection));
    return ApplyShadowClamping(p);
}
#endif
