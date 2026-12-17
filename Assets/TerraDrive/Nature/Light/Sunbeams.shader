Shader "Terra/Sunbeams"
{
    Properties
    {
        _Sun("Sun", Vector) = (0,0.3,1,1)
        _Tint("Tint", Vector) = (1,0.72,0.35,1)
        [NoScaleOffset] _Valley("Valleys", 2D) = "black" {}
        _Region("Ground", Vector) = (0,0,1,1)
        _Mist("Mist", Vector) = (0,0,0,0)
        _Fog("Air", Color) = (0.82,0.89,0.95,1)
        _Dust("Dust", Vector) = (35,0.008,0.27,0.2)
    }
    SubShader
    {
        Tags { "Queue"="Transparent-450" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Cull Off ZTest Always ZWrite Off
            Blend One OneMinusSrcAlpha, Zero One
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            TEXTURE2D(_Valley);
            SAMPLER(sampler_Valley);

            CBUFFER_START(UnityPerMaterial)
                float4 _Sun, _Tint, _Dust, _Region, _Mist;
                half4 _Fog;
            CBUFFER_END

            struct Vertex
            {
                float3 position : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Screen
            {
                float4 position : SV_POSITION;
                float3 light : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            float Sunlight(float2 uv)
            {
                float lit = 0;
                [loop]
                for (int k = 0; k < 36; k++)
                {
                    float t = float(k) * 2.399963;
                    float2 offset = float2(cos(t), sin(t)) * sqrt((k + 0.5) / 36.0);
                    offset.x *= _ScreenParams.y / _ScreenParams.x;
                    float d = SAMPLE_TEXTURE2D_X_LOD(_CameraDepthTexture, sampler_PointClamp, uv + offset * 0.008, 0).r;
                    lit += abs(d - UNITY_RAW_FAR_CLIP_VALUE) < 0.000002;
                }
                return lit / 36.0;
            }

            Screen Vert(Vertex v)
            {
                Screen o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.position = float4(v.position.xy, UNITY_RAW_FAR_CLIP_VALUE, 1);
                o.light = 0;
                #if !defined(USING_STEREO_MATRICES)
                    float4 sun = ComputeScreenPos(TransformWorldToHClip(GetCameraPositionWS() + _Sun.xyz * 200));
                    if (sun.w > 0.01 && _Sun.w > 0)
                    {
                        o.light.xy = sun.xy / sun.w;
                        float2 edge = 0.5 - abs(o.light.xy - 0.5);
                        float weight = smoothstep(0, 0.06, min(edge.x, edge.y));
                        o.light.z = Sunlight(o.light.xy) * weight * _Sun.w;
                    }
                #endif
                return o;
            }

            half3 Lens(float2 uv, float3 source)
            {
                float2 scale = float2(_ScreenParams.x / _ScreenParams.y, 1);
                float2 toSun = (uv - source.xy) * scale;
                float2 axis = (source.xy - 0.5) * scale;
                float2 ghost = toSun + 1.59 * axis;
                float r = length(toSun);
                half3 glare = _Tint.rgb * (0.15 * exp2(-10 * r) + .43 * exp2(-49 * r));
                float2 star = toSun * float2(.866,.5);
                float2 spikes = abs(star.x + float2(-star.y, star.y));
                glare += _Tint.rgb * .09 * exp2(-min(spikes.x,spikes.y) * 450 - 52 * r);
                glare += _Tint.rgb * 0.086 * exp2(-abs(toSun.y) * 550 - 6 * abs(toSun.x));
                glare += half3(0.047,0.091,0.076) * (1 - smoothstep(0.014, 0.025, length(ghost)));
                glare += half3(0.052,0.026,0.009) * (1 - smoothstep(0.0, 0.017, abs(length(ghost + axis * 0.3) - 0.107)));
                glare += half3(0.025,0.034,0.055) * (1 - smoothstep(0.02, 0.072, length(ghost - axis * 0.51)));
                return glare * source.z;
            }

            float Beam(float3 samplePos)
            {
                #if defined(_MAIN_LIGHT_SHADOWS_CASCADE) || defined(_MAIN_LIGHT_SHADOWS)
                    float3 uv = TransformWorldToShadowCoord(samplePos).xyz;
                    return SAMPLE_TEXTURE2D_SHADOW(_MainLightShadowmapTexture, sampler_LinearClampCompare, uv);
                #else
                    return 0.26;
                #endif
            }

            half Valley(float3 camera, float3 ray, float reach, float jitter)
            {
                float extent = min(reach, _Mist.x) - _Mist.y;
                if (extent <= 0 || _Mist.z <= 0 || ray.y > .48)
                {
                    return 0;
                }
                #if defined(USING_STEREO_MATRICES)
                    const int taps = 3;
                #else
                    const int taps = 6;
                #endif
                float stepSize = extent / taps;
                float3 p = camera + ray * (_Mist.y + (.33 + jitter * .34) * stepSize);
                float2 wind = _Time.y * float2(.23, .046);
                float total = 0;
                [unroll]
                for (int k = 0; k < taps; k++)
                {
                    float2 at = (p.xz - _Region.xy) * _Region.zw;
                    float2 area = SAMPLE_TEXTURE2D_LOD(_Valley, sampler_Valley, at, 0).rg;
                    float2 offset = (p.xz * .79 + p.y * float2(1.38,4.7) - wind) * _Region.zw;
                    float cloud = SAMPLE_TEXTURE2D_LOD(_Valley, sampler_Valley, offset, 0).g;
                    float depth = max(0, p.y - area.r);
                    float layer = saturate(1 - depth * _Mist.w);
                    float density = saturate(1.6 * cloud + .6 * area.g - .75);
                    total += density * layer * layer;
                    p += ray * stepSize;
                }
                return saturate(1 - exp2(-total * (stepSize * _Mist.z)));
            }

            half4 Frag(Screen i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float2 uv = GetNormalizedScreenSpaceUV(i.position);
                float depth = SampleSceneDepth(uv);
                float3 pos = GetCameraPositionWS();
                float3 ray = normalize(ComputeWorldSpacePosition(uv, UNITY_RAW_FAR_CLIP_VALUE, UNITY_MATRIX_I_VP) - pos);
                float facing = saturate(dot(ray, _Sun.xyz));
                float limit = LinearEyeDepth(depth, _ZBufferParams) / max(0.1, dot(ray, -UNITY_MATRIX_V[2].xyz));
                float reach = clamp(limit - 1.3, 0, _Dust.x);
                half3 shine = 0;
                #if defined(USING_STEREO_MATRICES)
                    const int steps = 6;
                #else
                    const int steps = 15;
                    if (i.light.z > 0.001)
                    {
                        shine = Lens(uv, i.light);
                    }
                #endif
                float jitter = frac(52.982 * frac(dot(i.position.xy, float2(0.06711056, 0.00583715))));
                half veil = Valley(pos, ray, limit, jitter);
                shine += _Fog.rgb * veil;
                if (reach < 0.1 || facing < 0.1)
                {
                    return half4(shine, veil);
                }
                float stride = reach / steps;
                float3 stepRay = ray * stride;
                float3 samplePos = pos + ray * (1.3 + stride * jitter);
                float scatter = 0;
                [loop]
                for (int k = 0; k < steps; k++)
                {
                    scatter += Beam(samplePos);
                    samplePos += stepRay;
                }
                float phase = facing * facing;
                phase = phase * phase * (_Dust.z + 0.018 / (1.032 - facing));
                float mist = scatter * stride * _Dust.y * phase;
                return half4(shine + _Tint.rgb * mist, saturate(veil + mist * _Dust.w));
            }
            ENDHLSL
        }
    }
}
