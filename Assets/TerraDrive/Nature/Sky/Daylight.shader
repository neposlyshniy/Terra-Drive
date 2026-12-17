Shader "Terra/Daylight"
{
    Properties
    {
        [NoScaleOffset] _Clouds("Clouds", 2D) = "white" {}
        [NoScaleOffset] _Layer("High clouds", 2D) = "white" {}
        _Drift("Cloud offset", Range(0,1)) = 0.292
        _Cover("Cover", Range(0,1)) = 0
        _Sun("Sun", Vector) = (0,0.3,1,1)
        _View("Sky", Vector) = (0.6,0.33,1,1)
        _Light("Light", Vector) = (1,0.8,0.5,0.01)
        _Haze("Haze", Vector) = (0.42,0.58,0.7,0)
    }
    SubShader
    {
        Tags { "Queue"="Background" "RenderType"="Background" "PreviewType"="Skybox" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Cull Off ZWrite Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_Clouds);
            TEXTURE2D(_Layer);
            SAMPLER(sampler_Clouds);
            CBUFFER_START(UnityPerMaterial)
                float4 _Sun, _View, _Light, _Haze;
                half _Cover, _Drift;
            CBUFFER_END

            struct Vertex
            {
                float3 position : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Sky
            {
                float4 position : SV_POSITION;
                float3 ray : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Sky Vert(Vertex v)
            {
                Sky o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.position = TransformObjectToHClip(v.position);
                o.ray = v.position;
                return o;
            }

            half4 Frag(Sky i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float3 dir = normalize(i.ray);
                float edge = distance(dir, _Sun.xyz);
                float2 polar = float2(atan2(dir.x, dir.z), asin(clamp(dir.y, -1.0, 1.0)));
                polar.y = max(0.007, polar.y);
                polar.y = atan(tan(polar.y) * _View.y);
                float2 uv = polar * float2(0.15915494, 0.31830989) + float2(_View.x, 0.5);
                uv.x += sin(_Time.y * 0.022) * 0.013 * smoothstep(0.10, 0.86, edge);
                float3 sky = SAMPLE_TEXTURE2D_LOD(_Clouds, sampler_Clouds, uv, 0).rgb;
                sky *= _View.z;
                sky = sky / (1 + sky * .47);
                if (_Cover > 0)
                {
                    float top = atan(tan(polar.y) * 1.77);
                    float2 at = float2(uv.x - _Drift + sin(_Time.y * .0035) * .044, top * .31831 + .5);
                    float3 high = SAMPLE_TEXTURE2D_LOD(_Layer, sampler_Clouds, at, 0).rgb;
                    high = high / (1 + 1.04 * high);
                    high = max(0, high * 1.25 - .146);
                    high *= lerp(half3(1.24,.94,.64), half3(.83,.98,1.07), smoothstep(.12,.72,dir.y));
                    sky = lerp(sky, high, _Cover);
                }
                sky = lerp(dot(sky, float3(0.213,0.715,0.072)), sky, _View.w);
                sky = lerp(_Haze.rgb, max(0, sky), smoothstep(-0.02, 0.17, dir.y));
                half air = _Cover * saturate((.84 - dir.y) * 1.15) * smoothstep(.16, .6, edge);
                sky = lerp(sky, half3(.39,.55,.72), air * .61);
                float disc = 1 - smoothstep(_Light.w - 0.0007, _Light.w + 0.0007, edge);
                float halo = 0.00034 / (edge * edge + 0.00054);
                sky += _Light.rgb * _Sun.w * (halo + 23 * disc + 0.23 * exp(-8 * edge));
                return half4(sky, 1);
            }
            ENDHLSL
        }
    }
}
