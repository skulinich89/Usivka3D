Shader "Sloboda/Lit"
{
    Properties
    {
        _BaseMap("Base", 2D) = "white" {}
        _BaseColor("Color", Color) = (1,1,1,1)
        [NoScaleOffset] _BumpMap("Normal", 2D) = "bump" {}
        _BumpScale("Normal scale", Float) = 1
        _Smoothness("Smoothness", Range(0,1)) = 0.1
        _Metallic("Metallic", Range(0,1)) = 0
        [HDR] _EmissionColor("Emission", Color) = (0,0,0,1)
        _LeafColor("Leaf colour (a = strength)", Color) = (0,0,0,0)
        _NightGlow("Glow only at night", Range(0,1)) = 0
        _Cutoff("Alpha cutoff", Range(0,1)) = 0.4
        _Wind("Wind", Range(0,4)) = 0
        _SeasonAmt("Season tint", Range(0,1)) = 0
        _SnowAmt("Snow", Range(0,1)) = 1
        _Deciduous("Deciduous", Float) = 0
        _UpNormal("Bend normals up", Range(0,1)) = 0
        [Enum(UnityEngine.Rendering.CullMode)] _Cull("Cull", Float) = 2
        [Toggle(_ALPHATEST_ON)] _AlphaTest("Alpha test", Float) = 0
        [Toggle(_NORMALMAP)] _UseNormal("Normal map", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" }
        Cull [_Cull]

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma shader_feature_local _ALPHATEST_ON
            #pragma shader_feature_local _NORMALMAP
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #include "SlobodaCommon.hlsl"

            struct V
            {
                float4 cs : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 ws : TEXCOORD1;
                half3 n : TEXCOORD2;
                half4 t : TEXCOORD3;
                half4 color : COLOR;
                half fog : TEXCOORD4;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            V vert(Attributes i)
            {
                V o;
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_TRANSFER_INSTANCE_ID(i, o);
                float3 ws = TransformObjectToWorld(i.positionOS.xyz);
                if (_Wind > 0) ws = SlobodaWind(ws, _Wind);
                o.ws = ws;
                o.cs = TransformWorldToHClip(ws);
                o.n = SafeNormalize(lerp(TransformObjectToWorldNormal(i.normalOS), half3(0, 1, 0), _UpNormal) + half3(0, .0005, 0));
                o.t = half4(TransformObjectToWorldDir(i.tangentOS.xyz, false), i.tangentOS.w * GetOddNegativeScale());
                o.uv = TRANSFORM_TEX(i.uv, _BaseMap);
                o.color = i.color;
                o.fog = ComputeFogFactor(o.cs.z);
                return o;
            }

            half4 frag(V i, FRONT_FACE_TYPE face : FRONT_FACE_SEMANTIC) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                half4 base = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv) * _BaseColor;
                SlobodaClip(base.a, i.uv * 8);
                base.rgb *= i.color.rgb;
                half3 n = SafeNormalize(i.n);
                half3 flat = n;
                if (_UpNormal < 0.01) n *= IS_FRONT_VFACE(face, 1, -1);
            #ifdef _NORMALMAP
                half3 nt = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, i.uv), _BumpScale);
                half3 t = SafeNormalize(i.t.xyz);
                half3 b = cross(n, t) * i.t.w;
                n = SafeNormalize(nt.x * t + nt.y * b + nt.z * n);
            #endif
                half lum = dot(base.rgb, half3(.35, .55, .1));
                base.rgb = lerp(base.rgb, _LeafColor.rgb * (lum * 2.0 + .08), _LeafColor.a);
                base.rgb = lerp(base.rgb, _SlobodaSeason.rgb * (lum * 2.2 + .05), _SlobodaSeason.a * _SeasonAmt);
                // hue variation per object keeps repeated models from looking cloned
                if (_SeasonAmt > 0)
                {
                    float3 org = float3(UNITY_MATRIX_M._m03, 0, UNITY_MATRIX_M._m23);
                    base.rgb *= 0.86 + 0.28 * Hash21(org.xz * .37 + .1);
                }
                half snow = smoothstep(.3, .75, flat.y + (VNoise(i.ws.xz * 1.7) - .5) * .35) * _SlobodaSnow * _SnowAmt;
                // none on things held up to the eye, nor inside the player's house
                snow *= saturate(distance(i.ws, _WorldSpaceCameraPos) - 1.2);
                if (i.ws.y < 3.2 && all(abs(i.ws.xz - _SlobodaIndoor.xy) < _SlobodaIndoor.zw)) snow = 0;
                base.rgb = lerp(base.rgb, half3(.90, .93, .98), snow);

                InputData d = (InputData)0;
                d.positionWS = i.ws;
                d.positionCS = i.cs;
                d.normalWS = n;
                d.viewDirectionWS = GetWorldSpaceNormalizeViewDir(i.ws);
                d.shadowCoord = TransformWorldToShadowCoord(i.ws);
                d.fogCoord = i.fog;
                d.bakedGI = SampleSH(n);
                d.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(i.cs);
                d.shadowMask = half4(1, 1, 1, 1);

                SurfaceData s = (SurfaceData)0;
                s.albedo = base.rgb;
                s.alpha = 1;
                s.metallic = _Metallic;
                s.smoothness = lerp(_Smoothness, .25, snow);
                s.normalTS = half3(0, 0, 1);
                s.occlusion = 1;
                s.emission = _EmissionColor.rgb * lerp(1, _SlobodaNight, _NightGlow);
                // cheap leaf translucency
                if (_SeasonAmt > 0)
                {
                    Light l = GetMainLight(d.shadowCoord);
                    half tr = saturate(dot(-l.direction, d.viewDirectionWS));
                    s.emission += base.rgb * l.color * l.shadowAttenuation * pow(tr, 3) * .25 * (1 - snow);
                }
                half4 c = UniversalFragmentPBR(d, s);
                // one invalid pixel would bloom into a white flash
                c.rgb = any(isnan(c.rgb)) || any(isinf(c.rgb)) ? base.rgb * .5 : min(c.rgb, 20);
                c.rgb = MixFog(c.rgb, i.fog);
                return half4(c.rgb, 1);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode"="ShadowCaster" }
            ColorMask 0
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma shader_feature_local _ALPHATEST_ON
            #pragma multi_compile_instancing
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #include "SlobodaCommon.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"
            float3 _LightDirection;
            float3 _LightPosition;
            struct V { float4 cs : SV_POSITION; float2 uv : TEXCOORD0; };
            V vert(Attributes i)
            {
                V o;
                UNITY_SETUP_INSTANCE_ID(i);
                float3 ws = TransformObjectToWorld(i.positionOS.xyz);
                if (_Wind > 0) ws = SlobodaWind(ws, _Wind);
                float3 n = TransformObjectToWorldNormal(i.normalOS);
            #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                float3 L = normalize(_LightPosition - ws);
            #else
                float3 L = _LightDirection;
            #endif
                o.cs = ApplyShadowClamping(TransformWorldToHClip(ApplyShadowBias(ws, n, L)));
                o.uv = TRANSFORM_TEX(i.uv, _BaseMap);
                return o;
            }
            half4 frag(V i) : SV_Target
            {
                SlobodaClip(SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv).a, i.uv * 8);
                return 0;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode"="DepthOnly" }
            ColorMask R
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma shader_feature_local _ALPHATEST_ON
            #pragma multi_compile_instancing
            #include "SlobodaCommon.hlsl"
            struct V { float4 cs : SV_POSITION; float2 uv : TEXCOORD0; };
            V vert(Attributes i)
            {
                V o;
                UNITY_SETUP_INSTANCE_ID(i);
                float3 ws = TransformObjectToWorld(i.positionOS.xyz);
                if (_Wind > 0) ws = SlobodaWind(ws, _Wind);
                o.cs = TransformWorldToHClip(ws);
                o.uv = TRANSFORM_TEX(i.uv, _BaseMap);
                return o;
            }
            half4 frag(V i) : SV_Target
            {
                SlobodaClip(SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv).a, i.uv * 8);
                return i.cs.z;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode"="DepthNormals" }
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma shader_feature_local _ALPHATEST_ON
            #pragma multi_compile_instancing
            #include "SlobodaCommon.hlsl"
            struct V { float4 cs : SV_POSITION; float2 uv : TEXCOORD0; half3 n : TEXCOORD1; };
            V vert(Attributes i)
            {
                V o;
                UNITY_SETUP_INSTANCE_ID(i);
                float3 ws = TransformObjectToWorld(i.positionOS.xyz);
                if (_Wind > 0) ws = SlobodaWind(ws, _Wind);
                o.cs = TransformWorldToHClip(ws);
                o.uv = TRANSFORM_TEX(i.uv, _BaseMap);
                o.n = SafeNormalize(lerp(TransformObjectToWorldNormal(i.normalOS), half3(0, 1, 0), _UpNormal) + half3(0, .0005, 0));
                return o;
            }
            half4 frag(V i) : SV_Target
            {
                SlobodaClip(SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv).a, i.uv * 8);
                return half4(SafeNormalize(i.n), 0);
            }
            ENDHLSL
        }
    }
}
