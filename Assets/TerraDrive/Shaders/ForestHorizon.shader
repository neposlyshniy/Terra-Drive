Shader "Terra Drive/Forest Horizon"
{
    Properties
    {
        _Rock("Mountain Pass rock", 2D) = "gray" {}
        _Moss("Mountain Pass moss", 2D) = "white" {}
        _RockTint("Rock tint", Color) = (.85,.87,.83,1)
        _MossTint("Moss tint", Color) = (.83,.90,.74,1)
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_Rock); SAMPLER(sampler_Rock);
            TEXTURE2D(_Moss); SAMPLER(sampler_Moss);
            CBUFFER_START(UnityPerMaterial)
                half4 _RockTint, _MossTint;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                half4 color : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 world : TEXCOORD0;
                half3 normal : TEXCOORD1;
                half fog : TEXCOORD2;
                half2 surface : TEXCOORD3;
                UNITY_VERTEX_OUTPUT_STEREO
            };
            Varyings Vert(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                VertexPositionInputs p = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = p.positionCS;
                output.world = p.positionWS;
                output.normal = TransformObjectToWorldNormal(input.normalOS);
                output.fog = ComputeFogFactor(p.positionCS.z);
                output.surface = input.color.rg;
                return output;
            }
            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                half3 normal = normalize(input.normal);
                // A small vertical term prevents smearing the rock texture down steep faces.
                float2 p = input.world.xz + input.world.y * float2(.55,.41);
                half3 rock = SAMPLE_TEXTURE2D(_Rock, sampler_Rock, p / 18.0).rgb * _RockTint.rgb;
                half3 moss = SAMPLE_TEXTURE2D(_Moss, sampler_Moss, p / 12.0).rgb * _MossTint.rgb;
                half3 albedo = lerp(moss, rock, input.surface.x) * lerp(.72, 1.13, input.surface.y);
                Light sun = GetMainLight();
                half3 light = SampleSH(normal) * .62 + .16 + sun.color * saturate(dot(normal, sun.direction)) * .72;
                return half4(MixFog(albedo * light, input.fog), 1);
            }
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Lit/DepthOnly"
    }
}
