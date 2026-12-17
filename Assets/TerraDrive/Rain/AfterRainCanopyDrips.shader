Shader "Terra Drive/Level03/Canopy drip rings"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent+6" "RenderType"="Transparent" }
        Pass
        {
            Name "Canopy drips"
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                float2 timing : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half2 uv : TEXCOORD0;
                float2 timing : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.uv = input.uv * 2 - 1;
                output.timing = input.timing;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float age = (_Time.y - input.timing.x) / max(.01, input.timing.y);
                if (age < 0 || age > 1) return 0;
                half radius = length(input.uv);
                float width = min(.083, max(.014, fwidth(radius)));
                half front = .065 + age * .82;
                half band = 1 - smoothstep(.010, .022 + width, abs(radius - front));
                half innerRing = (1 - smoothstep(.007, .018 + width, abs(radius - front + .14)))
                    * smoothstep(.20, .48, age);
                half lightArc = saturate(.58h + .39h * dot(input.uv / max(.01h, radius), half2(.71h, .70h)));
                half envelope = smoothstep(0, .085, age) * (1 - smoothstep(.39, 1, age));
                half bright = (band + innerRing * .36h) * lightArc * envelope;
                half center = (1 - smoothstep(0, .12, radius)) * (1 - smoothstep(.015, .17, age));
                return half4(.56h, .62h, .61h, bright * .44h + center * .26h);
            }
            ENDHLSL
        }
    }
}
