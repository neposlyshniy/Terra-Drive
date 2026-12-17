Shader "Terra/Tracks"
{
    Properties
    {
        _Rubber("Tread", 2D) = "white" {}
        _Dust("Grain", 2D) = "white" {}
        _Force("Depth", Range(0,1.5)) = 1
        _Damp("Rain", Range(0,1)) = 0
    }

    SubShader
    {
        Tags { "Queue"="Transparent-470" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Offset -1, -1
        Blend DstColor Zero
        ZWrite Off
        Cull Off

        Pass
        {
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_Rubber);
            SAMPLER(sampler_Rubber);
            TEXTURE2D(_Dust);
            SAMPLER(sampler_Dust);

            CBUFFER_START(UnityPerMaterial)
                half _Damp, _Force;
            CBUFFER_END

            struct Wheel
            {
                float3 position : POSITION;
                float2 road : TEXCOORD0;
                half2 trim : TEXCOORD1;
                float2 along : TEXCOORD2;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Rut
            {
                float4 position : SV_POSITION;
                float2 road : TEXCOORD0;
                float2 ground : TEXCOORD1;
                half3 trim : TEXCOORD2;
                half2 slope : TEXCOORD3;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Rut Vert(Wheel i)
            {
                Rut o;
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float3 p = TransformObjectToWorld(i.position);
                float d = distance(p, GetCameraPositionWS());
                o.position = TransformWorldToHClip(p);
                o.ground = p.xz;
                o.road = i.road;
                o.trim = half3(i.trim, 1 - smoothstep(13, 30, d));
                o.slope = half2(dot(_MainLightPosition.xz,float2(i.along.y,-i.along.x)),dot(_MainLightPosition.xz,i.along));
                return o;
            }

            half4 Frag(Rut i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float2 p = i.ground;
                half3 dust = SAMPLE_TEXTURE2D(_Dust, sampler_Dust, p * .082).rgb - .5;
                half3 stones = SAMPLE_TEXTURE2D(_Dust, sampler_Dust, p * .414).rgb - .5;
                float x = i.road.x + .089 * dust.g + .023 * stones.r;
                float lateral = abs(x) - 1.117;
                float2 uv = float2(.5 + lateral / .61, i.road.y * 1.055 + dust.r * .079);
                half3 block = SAMPLE_TEXTURE2D(_Rubber, sampler_Rubber, uv).rgb;
                half width = abs(lateral);
                half wall = 1 - smoothstep(.19,.31,width);
                half silt = saturate(.72 + dust.r * 1.68 + stones.g * .63);
                half edge = smoothstep(-.16,.19,i.trim.x + dust.r * .64 + .40 * stones.b);
                half shoulder = edge * (1 - smoothstep(.01,.65,i.trim.x));
                half groove = exp2(-9.8 * width * width);
                half slope = dot((block.gb - .5) * 2, i.slope * half2(sign(x), 1));
                half pattern = (.21 * block.r + slope * .29) * wall * silt;
                half lip = (.096 + stones.r * .18) * exp2(-91 * pow(abs(width - .46), 2));
                half bed = (.16 + _Damp * .14 + dust.b * .21) * groove;
                half3 earth = (bed + pattern - lip) * half3(.88,1.03,1.14);
                half3 loose = shoulder * half3(.92,.56,1) * (.21 + stones.g * .31 + dust.b * .44);
                half3 mark = 1 - (earth + loose) * i.trim.z * i.trim.y * _Force;
                return half4(clamp(mark, .38, 1.22), 1);
            }
            ENDHLSL
        }
    }
}
