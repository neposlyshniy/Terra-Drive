Shader "Terra Drive/Level03/Rain streaks"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent+30" "RenderType"="Transparent" }
        Pass
        {
            Name "Rain"
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4x4 _WorldToBuggy;
                float3 _RainCenter, _RainShelterCenter, _RainShelterSize;
                float _RainStrength;
            CBUFFER_END

            struct Attributes
            {
                float3 cell : POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half2 uv : TEXCOORD1;
                half opacity : TEXCOORD2;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            float Hash(float3 p)
            {
                p = frac(p * float3(.1031, .11369, .13787));
                p += dot(p, p.yzx + 19.19);
                return frac((p.x + p.y) * p.z);
            }

            Varyings Vert(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                const float tile = 1.62;
                const float columnHeight = 9.2;
                float3 cell = input.cell;
                cell.xz += floor(_RainCenter.xz / tile);
                float seed = Hash(cell);
                float speed = lerp(5.8, 8.2, Hash(cell + 11.7));
                float phase = frac(seed - _Time.y * speed / columnHeight - _RainCenter.y / columnHeight);
                float2 wind = float2(.66, -.32);
                float2 jitter = float2(Hash(cell + 37.2), Hash(cell + 9.4));
                float3 center = float3((cell.x + jitter.x) * tile, _RainCenter.y + (phase - .37) * columnHeight,
                                       (cell.z + jitter.y) * tile);
                center.xz += wind * (1.0 - phase);
                float3 rainAxis = normalize(float3(-wind.x, speed, -wind.y));
                float3 sideways = SafeNormalize(cross(rainAxis, _RainCenter - center) + float3(.0001,0,0));
                float lengthMetres = lerp(.19, .43, seed);
                float widthMetres = lerp(.010, .021, jitter.x);
                float3 world = center + sideways * ((input.uv.x - .5) * widthMetres)
                                     + rainAxis * (input.uv.y * lengthMetres);
                float distanceFromHead = distance(center, _RainCenter);
                output.opacity = _RainStrength * lerp(.42, .92, seed)
                    * smoothstep(.85, 2.4, distanceFromHead) * (1 - smoothstep(8.7, 12.2, distanceFromHead))
                    * smoothstep(0, .11, phase) * (1 - smoothstep(.88, 1, phase));
                output.uv = input.uv;
                output.positionWS = world;
                output.positionCS = TransformWorldToHClip(world);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float3 local = mul(_WorldToBuggy, float4(input.positionWS, 1)).xyz - _RainShelterCenter;
                // Suppress the whole falling column below the top of the buggy.
                float room = max(max(abs(local.x) - _RainShelterSize.x, abs(local.z) - _RainShelterSize.z),
                                 local.y - _RainShelterSize.y);
                half exterior = smoothstep(0, .22, room);
                half edge = 1 - smoothstep(.12h, .5h, abs(input.uv.x - .5h));
                half tail = smoothstep(0, .13h, input.uv.y) * (1 - smoothstep(.35h, 1, input.uv.y));
                return half4(.65h, .74h, .77h, edge * tail * exterior * input.opacity * .44h);
            }
            ENDHLSL
        }
    }
}
