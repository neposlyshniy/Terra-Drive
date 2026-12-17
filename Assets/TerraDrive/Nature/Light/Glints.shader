Shader "Terra/Glints"
{
    Properties
    {
        [HDR] _Tint("Light", Color) = (1,.83,.62,1)
        _Lamp("Lamp", Float) = 0
    }

    SubShader
    {
        Tags { "Queue"="Transparent+15" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Cull Off
        ZWrite Off
        Blend One One

        Pass
        {
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Tint;
                half _Lamp;
            CBUFFER_END

            struct Vertex
            {
                float3 center : POSITION;
                float2 corner : TEXCOORD0;
                float2 size : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Glow
            {
                float4 position : SV_POSITION;
                float2 corner : TEXCOORD0;
                half bright : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Glow Vert(Vertex v)
            {
                Glow o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float3 p = TransformObjectToWorld(v.center);
                float3 delta = p - GetCameraPositionWS();
                float d = max(.01, length(delta));
                float size = v.size.x;
                half bright = 1;
                if (_Lamp < -.5)
                {
                    float seed = v.size.y;
                    float time = frac((_Time.y + seed) * (.117 + .073 * frac(seed * .638)));
                    time /= .117 + .073 * frac(seed * .638);
                    half fall = 4.905 * min(time * time,1);
                    bright = saturate((time - .04) * 7) * saturate((4.86 - fall) * 5);
                    float fade = smoothstep(.96, 2.82, d) * (1 - smoothstep(8.7, 17.4, d));
                    bright *= fade * (.23 + .66 * frac(seed * .342));
                    p += float3(.197 * time, -fall, .074 * time);
                    size *= saturate(bright * 15) * (1 + .21 * d);
                    p.y += (time * .052) * v.corner.y;
                }
                else if (_Lamp < .5)
                {
                    float seed = v.size.y;
                    float t = _Time.y * .67 + seed;
                    p += float3(.68 * sin(.54 * t) + .21 * cos(1.38 * t), .21 * cos(1.19 * t + seed) + .37 * sin(.63 * t), .49 * sin(.68 * t + 2.5 * seed));
                    half forward = saturate(dot(_MainLightPosition.xyz, delta / d));
                    half backlit = pow(forward, 4);
                    float fade = smoothstep(1.43, 3.46, d) * (1 - smoothstep(8.7, 17.4, d));
                    float strength = .4 + .6 * sin(t) * sin(t);
                    float shade = MainLightRealtimeShadow(TransformWorldToShadowCoord(p));
                    bright = fade * strength * (.39 + backlit * 2.9) * (shade * .92 + .08);
                    size *= saturate(bright * 12) * (1 + .14 * d);
                }
                else
                {
                    float3 look = normalize(TransformObjectToWorldDir(float3(0,0,1)));
                    bright = smoothstep(.12, .98, dot(-delta/d, look));
                }
                p += (UNITY_MATRIX_I_V._m00_m10_m20 * v.corner.x + UNITY_MATRIX_I_V._m01_m11_m21 * v.corner.y) * size;
                o.position = TransformWorldToHClip(p);
                o.corner = v.corner;
                o.bright = bright;
                return o;
            }

            half4 Frag(Glow i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float r = dot(i.corner,i.corner);
                half falloff = exp2(-r * 7.7) + .18 * saturate(1 - r);
                if (_Lamp > .5)
                {
                    half streak = exp2(-abs(i.corner.y) * 157 - abs(i.corner.x) * 4.7);
                    falloff = .014 * saturate(1 - r) / (.019 + r) + 1.77 * streak + exp2(-r * 174);
                }
                return half4(falloff * i.bright * _Tint.rgb, 0);
            }
            ENDHLSL
        }
    }
}
