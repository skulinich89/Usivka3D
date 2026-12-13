#ifndef SLOBODA_COMMON
#define SLOBODA_COMMON
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
TEXTURE2D(_BumpMap); SAMPLER(sampler_BumpMap);
CBUFFER_START(UnityPerMaterial)
    float4 _BaseMap_ST;
    half4 _BaseColor;
    half4 _EmissionColor, _LeafColor;
    half _Cutoff, _Smoothness, _Metallic, _BumpScale, _Wind, _SeasonAmt, _SnowAmt, _Deciduous, _UpNormal, _NightGlow;
CBUFFER_END
// Globals driven by the season / weather / time systems.
half4 _SlobodaSeason;   // rgb foliage tint, a strength
half _SlobodaSnow;      // 0..1 snow cover
float4 _SlobodaIndoor;  // xz centre, half sizes of the house one can walk into
half _SlobodaNight;     // 0..1 how dark it is (window glow)
half _SlobodaGust;      // extra wind

struct Attributes
{
    float4 positionOS : POSITION;
    float3 normalOS : NORMAL;
    float4 tangentOS : TANGENT;
    float2 uv : TEXCOORD0;
    half4 color : COLOR;
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

float3 SlobodaWind(float3 ws, half weight)
{
    float3 o = float3(UNITY_MATRIX_M._m03, UNITY_MATRIX_M._m13, UNITY_MATRIX_M._m23);
    float h = max(0, ws.y - o.y);
    float t = _Time.y;
    float g = 1 + _SlobodaGust * 1.5;
    float sway = sin(t * 1.1 + o.x * .35 + o.z * .27 + ws.x * .12) * .6
               + sin(t * 2.7 + ws.x * .9 + ws.z * .7) * .25
               + sin(t * 5.3 + ws.x * 2.7 + ws.z * 3.1) * .1;
    float k = weight * g * h * 0.03;
    ws.x += sway * k;
    ws.z += sway * k * .6;
    return ws;
}

float Hash21(float2 p) { p = frac(p * float2(123.34, 456.21)); p += dot(p, p + 45.32); return frac(p.x * p.y); }
float VNoise(float2 p)
{
    float2 i = floor(p), f = frac(p);
    f = f * f * (3 - 2 * f);
    return lerp(lerp(Hash21(i), Hash21(i + float2(1, 0)), f.x), lerp(Hash21(i + float2(0, 1)), Hash21(i + 1), f.x), f.y);
}

void SlobodaClip(half a, float2 uv)
{
#ifdef _ALPHATEST_ON
    // Broad-leaf trees thin out in winter.
    if (_Deciduous > 0.5 && _SlobodaSnow > 0.01) clip(Hash21(floor(uv * 3.0)) - 0.55 * _SlobodaSnow);
    clip(a - _Cutoff);
#endif
}
#endif
