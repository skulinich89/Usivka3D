Shader "Sloboda/Sky"
{
    Properties
    {
        _Top("Zenith", Color) = (.20,.45,.80,1)
        _Horizon("Horizon", Color) = (.78,.86,.92,1)
        _Ground("Ground", Color) = (.42,.45,.40,1)
        _CloudColor("Cloud light", Color) = (1,.98,.95,1)
        _CloudDark("Cloud shade", Color) = (.62,.68,.78,1)
        _Cover("Cloud cover", Range(0,1)) = .45
        [HDR] _SunColor("Sun", Color) = (2,1.8,1.4,1)
        _Stars("Stars", Range(0,1)) = 0
    }
    SubShader
    {
        Tags { "Queue"="Background" "RenderType"="Background" "PreviewType"="Skybox" }
        Cull Off
        ZWrite Off
        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            CBUFFER_START(UnityPerMaterial)
            half4 _Top, _Horizon, _Ground, _CloudColor, _CloudDark, _SunColor;
            half _Cover, _Stars;
            CBUFFER_END
            struct V { float4 cs : SV_POSITION; float3 d : TEXCOORD0; };
            V vert(float4 p : POSITION) { V o; o.cs = TransformObjectToHClip(p.xyz); o.d = p.xyz; return o; }
            float H(float2 p) { p = frac(p * float2(123.34, 456.21)); p += dot(p, p + 45.32); return frac(p.x * p.y); }
            float N(float2 p)
            {
                float2 i = floor(p), f = frac(p);
                f = f * f * (3 - 2 * f);
                return lerp(lerp(H(i), H(i + float2(1, 0)), f.x), lerp(H(i + float2(0, 1)), H(i + 1), f.x), f.y);
            }
            float F(float2 p) { float a = .5, s = 0; for (int k = 0; k < 5; k++) { s += a * N(p); p = p * 2.03 + 17.1; a *= .5; } return s; }

            half4 frag(V i) : SV_Target
            {
                float3 d = normalize(i.d);
                float3 sun = _MainLightPosition.xyz;
                half3 c = lerp(_Horizon.rgb, _Top.rgb, pow(saturate(d.y), .55));
                c = lerp(c, _Ground.rgb, smoothstep(0, -.12, d.y));
                float s = saturate(dot(d, sun));
                c += _SunColor.rgb * (smoothstep(.9993, .9997, s) * 3 + pow(s, 180) * .25 + pow(s, 12) * .08);
                if (d.y > .01)
                {
                    float2 uv = d.xz / (d.y + .18) * 1.1 + _Time.y * .004;
                    float n = F(uv), n2 = F(uv + sun.xz * .12);
                    float m = smoothstep(1 - _Cover, 1 - _Cover + .28, n + .18) * smoothstep(.01, .14, d.y);
                    half3 cl = lerp(_CloudDark.rgb, _CloudColor.rgb, saturate(.6 + (n - n2) * 4));
                    c = lerp(c, cl, m * .9);
                    float2 g = d.xz / (d.y + .5) * 90;
                    float st = step(.9965, H(floor(g))) * smoothstep(.5, .1, length(frac(g) - .5));
                    c += st * _Stars * (1 - m);
                }
                return half4(c, 1);
            }
            ENDHLSL
        }
    }
}
