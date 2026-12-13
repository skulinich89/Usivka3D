Shader "Sloboda/Particle"
{
    SubShader
    {
        Tags { "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" "Queue"="Transparent" }
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        Cull Off
        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            struct A { float4 p : POSITION; float2 uv : TEXCOORD0; half4 c : COLOR; };
            struct V { float4 cs : SV_POSITION; float2 uv : TEXCOORD0; half4 c : COLOR; half fade : TEXCOORD2; half fog : TEXCOORD1; };
            V vert(A i)
            {
                V o;
                o.cs = TransformObjectToHClip(i.p.xyz);
                o.uv = i.uv;
                // dim with the daylight
                half3 l = SampleSH(half3(0, 1, 0)) * 1.3 + _MainLightColor.rgb * .25;
                o.c = half4(i.c.rgb * min(l, 1), i.c.a);
                o.fade = saturate((o.cs.w - .5) / 1.2);
                o.fog = ComputeFogFactor(o.cs.z);
                return o;
            }
            half4 frag(V i) : SV_Target
            {
                half d = length(i.uv - .5) * 2;
                return half4(MixFog(i.c.rgb, i.fog), i.c.a * i.fade * smoothstep(1, .35, d));
            }
            ENDHLSL
        }
    }
}
