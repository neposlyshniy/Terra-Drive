Shader "Terra Drive/Grass"
{
    Properties
    {
        _Tint("Tint", Color) = (1,1,1,1)
        _Wind("Breeze", Range(0,0.2)) = 0.075
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry+4" }
        Pass
        {
            Name "Verge"
            Tags { "LightMode"="UniversalForwardOnly" }
            Cull Off
            ZWrite On
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Tint;
                half _Wind;
            CBUFFER_END

            struct Attributes
            {
                float3 positionOS : POSITION;
                half4 tint : COLOR;
                half4 surface : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half4 ambient : TEXCOORD1;
                half3 sunlight : TEXCOORD2;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                float3 world = TransformObjectToWorld(input.positionOS);
                half height = input.tint.a;
                float phase = dot(world.xz, float2(.76,.38)) - _Time.y * 1.65;
                float gust = sin(phase) + .36 * sin(phase * 2.45 + world.z * 1.6);
                world.xz += float2(1,.38) * (_Wind * gust * height * min(1.0, height * 3.5));
                float3 delta = world - GetCameraPositionWS();
                world.y -= height * smoothstep(480.0, 1700.0, dot(delta,delta)) * 1.15;
                output.positionWS = world;
                output.positionCS = TransformWorldToHClip(world);

                half3 normal = normalize(input.surface.xyz * 2.0h - 1.0h);
                half soft = input.surface.w;
                half3 color = input.tint.rgb;
                #ifndef UNITY_COLORSPACE_GAMMA
                    color = color * color * (.78h + .22h * color);
                #endif
                color *= _Tint.rgb;
                Light sun = GetMainLight();
                half angle = dot(normal, sun.direction);
                half wrap = saturate(.34h + .66h * angle);
                half lighting = lerp(saturate(angle), wrap, soft);
                half rim = saturate(dot(normalize(delta), sun.direction));
                rim *= rim;
                lighting += rim * rim * soft * .2h;
                output.ambient.rgb = max(half3(.048h,.049h,.043h), SampleSH(normal)) * color;
                output.ambient.a = ComputeFogFactor(output.positionCS.z);
                output.sunlight = color * lighting * sun.color;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                #if defined(_MAIN_LIGHT_SHADOWS_SCREEN)
                    float4 shadowCoord = ComputeScreenPos(TransformWorldToHClip(input.positionWS));
                #else
                    float4 shadowCoord = TransformWorldToShadowCoord(input.positionWS);
                #endif
                half shade = MainLightRealtimeShadow(shadowCoord);
                half3 color = input.ambient.rgb + input.sunlight * shade;
                return half4(MixFog(color, input.ambient.a), 1.0h);
            }
            ENDHLSL
        }
    }
}