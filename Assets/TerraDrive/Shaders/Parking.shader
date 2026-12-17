Shader "Terra Drive/Parking"
{
    SubShader
    {
        Tags { "Queue" = "Transparent-50" "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            ZWrite Off
            Blend Zero OneMinusSrcAlpha
            Offset -1, -1
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Vertex
            {
                float3 pos : POSITION;
                half4 color : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Screen
            {
                float4 pos : SV_POSITION;
                half shade : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Screen Vert(Vertex i)
            {
                Screen o = (Screen)0;
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = TransformObjectToHClip(i.pos);
                o.shade = i.color.a;
                return o;
            }

            half4 Frag(Screen i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                return half4(0,0,0,i.shade);
            }
            ENDHLSL
        }
    }
}
