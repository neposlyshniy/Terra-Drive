Shader "Terra/Timber"
{
    Properties
    {
        [MainTexture] _BaseMap("Trees", 2D) = "white" {}
        [Toggle] _Distant("Valley", Float) = 0
        [MainColor] _BaseColor("Tint", Color) = (1,1,1,1)
    }
    SubShader
    {
        Tags { "Queue"="AlphaTest+15" "RenderType"="TransparentCutout" "RenderPipeline"="UniversalPipeline" }
        Cull Off
        Pass
        {
            AlphaToMask On
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                half _Distant;
            CBUFFER_END

            struct Twig
            {
                float3 position : POSITION;
                float2 uv : TEXCOORD0;
                half4 tint : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Fir
            {
                float4 position : SV_POSITION;
                float2 uv : TEXCOORD0;
                half3 light : TEXCOORD1;
                half4 air : TEXCOORD2;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Fir Vert(Twig input)
            {
                Fir o;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float3 p = TransformObjectToWorld(input.position);
                o.position = TransformWorldToHClip(p);
                o.uv = input.uv;
                o.air = half4(0,0,0,ComputeFogFactor(o.position.z));
                half3 sky = half3(.28,.39,.61);
                half shine = saturate(dot(normalize(p - GetCameraPositionWS()), _MainLightPosition.xyz));
                half3 direct = _MainLightColor.rgb * (0.25 + 0.21 * shine * shine);
                o.light = _BaseColor.rgb * input.tint.rgb * (sky + direct * input.tint.a);
                if (_Distant > 0.5)
                {
                    float d = distance(p,GetCameraPositionWS());
                    half f = smoothstep(10,66,p.y);
                    half glow = pow(shine, 6);
                    half beta = d * lerp(.0051,.0029,f);
                    half3 mist = lerp(half3(.26,.316,.32),half3(.103,.203,.254),f) + half3(.38,.283,.164) * glow;
                    half far = 1 - exp(-beta * beta);
                    o.air = half4(mist,saturate(.84 * far + .14 * smoothstep(329,455,d)));
                }
                return o;
            }

            half4 Frag(Fir i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                half4 tree = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv);
                clip(tree.a - (_Distant > .5 ? .385 : .29));
                half3 col = tree.rgb * i.light;
                col = _Distant > .5 ? lerp(col, i.air.rgb, i.air.a) : MixFog(col, i.air.a);
                return half4(col, saturate((tree.a - .16) * 3.3));
            }
            ENDHLSL
        }
    }
}
