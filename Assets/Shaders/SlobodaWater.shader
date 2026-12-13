Shader "Sloboda/Water"
{
    Properties
    {
        _Shallow("Shallow", Color) = (.20,.40,.36,1)
        _Deep("Deep", Color) = (.04,.14,.20,1)
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" "Queue"="Transparent-10" }
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            CBUFFER_START(UnityPerMaterial)
                half4 _Shallow, _Deep;
            CBUFFER_END
            half _SlobodaSnow, _SlobodaGust;
            struct A { float4 p : POSITION; };
            struct V { float4 cs : SV_POSITION; float3 ws : TEXCOORD0; float4 sp : TEXCOORD1; half fog : TEXCOORD2; };
            float H(float2 p) { p = frac(p * float2(123.34, 456.21)); p += dot(p, p + 45.32); return frac(p.x * p.y); }
            float N(float2 p)
            {
                float2 i = floor(p), f = frac(p);
                f = f * f * (3 - 2 * f);
                return lerp(lerp(H(i), H(i + float2(1, 0)), f.x), lerp(H(i + float2(0, 1)), H(i + 1), f.x), f.y);
            }
            float Wave(float2 p)
            {
                float t = _Time.y;
                // each octave turned, so the noise grid never lines up
                const float2x2 r = float2x2(.8, .6, -.6, .8);
                float s = 0, a = .55;
                p = mul(r, p) * .45 + float2(t * .22, t * .08);
                for (int i = 0; i < 4; i++)
                {
                    s += a * N(p);
                    p = mul(r, p) * 2.1 + float2(t * .3, -t * .2) * (i % 2 ? 1 : -1);
                    a *= .48;
                }
                return s;
            }
            V vert(A i)
            {
                V o;
                o.ws = TransformObjectToWorld(i.p.xyz);
                o.cs = TransformWorldToHClip(o.ws);
                o.sp = ComputeScreenPos(o.cs);
                o.fog = ComputeFogFactor(o.cs.z);
                return o;
            }
            half4 frag(V i) : SV_Target
            {
                float2 p = i.ws.xz;
                float e = .18, w = Wave(p);
                float k = (.16 + .16 * _SlobodaGust) * (1 - _SlobodaSnow);
                half3 n = normalize(half3((w - Wave(p + float2(e, 0))) * k / e, 1, (w - Wave(p + float2(0, e))) * k / e));
                half3 v = GetWorldSpaceNormalizeViewDir(i.ws);
                float bed = LinearEyeDepth(SampleSceneDepth(i.sp.xy / i.sp.w), _ZBufferParams);
                float depth = max(0, bed - i.sp.w) * saturate(v.y + .15);
                float thick = 1 - exp(-depth * 1.1);
                Light l = GetMainLight(TransformWorldToShadowCoord(i.ws));
                half lit = saturate(l.direction.y * .7 + .3);
                half3 amb = SampleSH(half3(0, 1, 0));
                half3 c = lerp(_Shallow.rgb, _Deep.rgb, thick) * (amb + l.color * lit * .5 * l.shadowAttenuation);
                half f = .02 + .75 * pow(1 - saturate(dot(n, v)), 4);
                c = lerp(c, unity_FogColor.rgb * .95, f);
                half3 h = normalize(l.direction + v);
                c += l.color * pow(saturate(dot(n, h)), 180) * .9 * l.shadowAttenuation;
                // foam along the banks
                float foam = saturate(1 - depth * 2.6) * smoothstep(.35, .65, N(p * 2.3 + _Time.y * .3) + .15);
                c = lerp(c, (amb + l.color * lit * .5) * .8, foam * .5);
                half a = saturate(thick * 1.1 + f + foam * .4) * saturate(depth * 12);
                // ice
                float crack = smoothstep(.035, 0, abs(N(mul(float2x2(.8, .6, -.6, .8), p) * .35) - .5)) + smoothstep(.025, 0, abs(N(p * .9 + 7) - .5)) * .5;
                half3 ice = lerp(half3(.62, .74, .82), half3(.9, .95, 1), saturate(N(p * .8) * .7 + crack * .5)) * (amb + l.color * lit * .7 * l.shadowAttenuation);
                c = lerp(c, ice, _SlobodaSnow);
                a = lerp(a, .97, _SlobodaSnow);
                return half4(MixFog(c, i.fog), a);
            }
            ENDHLSL
        }
    }
}
