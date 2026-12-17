Shader "Terra/Canvas"
{
    Properties
    {
        [MainTexture] _BaseMap("Print", 2D) = "white" {}
        _Cutoff("Edges", Float) = .1
        [HideInInspector] _Cull("Side", Float) = 0
    }
    SubShader
    {
        Tags { "Queue"="Geometry" "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" }
        Cull Off
        Pass
        {
            Tags { "LightMode"="UniversalForwardOnly" }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #pragma multi_compile_fog
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);

            struct Vertex
            {
                float3 position : POSITION;
                float3 normal : NORMAL;
                float2 uv : TEXCOORD0;
                half4 cloth : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Panel
            {
                float4 position : SV_POSITION;
                float3 world : TEXCOORD0;
                float2 uv : TEXCOORD1;
                half3 normal : TEXCOORD2;
                half4 info : TEXCOORD3;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Panel Vert(Vertex v)
            {
                Panel o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float3 p = TransformObjectToWorld(v.position);
                half3 normal = TransformObjectToWorldNormal(v.normal);
                float phase = p.z + p.x * 2.5 - _Time.y * 1.65;
                float fold = phase * 3.2 + p.y * 9;
                float wave = sin(phase) * .065 + sin(fold) * .022;
                p += normal * v.cloth.a * wave;
                o.position = TransformWorldToHClip(p);
                o.world = p;
                o.normal = normal + half3(.15 * cos(phase), .14 * cos(fold), 0) * v.cloth.a;
                o.info = half4(v.cloth.xyz, ComputeFogFactor(o.position.z));
                o.uv = v.uv;
                return o;
            }

            half4 Frag(Panel i, FRONT_FACE_TYPE face : FRONT_FACE_SEMANTIC) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                half3 ink = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv).rgb;
                half3 n = normalize(i.normal) * IS_FRONT_VFACE(face, 1, -1);
                Light sun = GetMainLight(TransformWorldToShadowCoord(i.world));
                half3 view = GetWorldSpaceNormalizeViewDir(i.world);
                half light = dot(n, sun.direction);
                half3 day = sun.color * sun.shadowAttenuation;
                half3 sky = max(.08, SampleSH(n) * .89);
                half glint = saturate(dot(n, normalize(sun.direction + view)));
                half shine = pow(glint, 39) * i.info.y;
                half3 color = ink * i.info.r * (sky + i.info.b * .24 + day * (.49 * saturate(light) + .1 * max(0, -light)));
                color += shine * day * .2;
                return half4(MixFog(color,i.info.w),1);
            }
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
        UsePass "Universal Render Pipeline/Lit/DepthOnly"
        UsePass "Universal Render Pipeline/Lit/DepthNormals"
    }
}
