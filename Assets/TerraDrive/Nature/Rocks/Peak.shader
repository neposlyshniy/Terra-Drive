Shader "Terra/Peak"
{
    Properties
    {
        [NoScaleOffset] _Granite("Granite", 2D) = "white" {}
        [NoScaleOffset] _Snow("Snow", 2D) = "white" {}
        _Haze("Haze", Color) = (0.53,0.68,0.79,1)
    }
    SubShader
    {
        Tags { "Queue"="Geometry+10" "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_Granite);
            SAMPLER(sampler_Granite);
            TEXTURE2D(_Snow);
            CBUFFER_START(UnityPerMaterial)
                half4 _Haze;
            CBUFFER_END

            struct Vertex
            {
                float3 position : POSITION;
                float3 normal : NORMAL;
                half4 tint : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Peak
            {
                float4 position : SV_POSITION;
                float3 world : TEXCOORD0;
                half3 normal : TEXCOORD1;
                half4 data : TEXCOORD2;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Peak Vert(Vertex v)
            {
                Peak o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.world = TransformObjectToWorld(v.position);
                o.position = TransformWorldToHClip(o.world);
                o.normal = TransformObjectToWorldNormal(v.normal);
                o.data = v.tint;
                return o;
            }

            half4 Frag(Peak i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float3 p = i.world;
                half3 n = normalize(i.normal);
                float3 ray = p - GetCameraPositionWS();
                float dist = length(ray);
                half3 sun = normalize(_MainLightPosition.xyz);
                half3 power = _MainLightColor.rgb;
                half3 w = pow(abs(n), 4.0);
                w /= max(0.01, w.x + w.y + w.z);
                float3 uv = p * float3(0.035,0.041,0.039);
                uv.y += 0.21 * uv.z - 0.16 * uv.x;
                half3 stone = SAMPLE_TEXTURE2D(_Granite, sampler_Granite, uv.zy).rgb * w.x;
                stone += SAMPLE_TEXTURE2D(_Granite, sampler_Granite, uv.xz).rgb * w.y;
                stone += SAMPLE_TEXTURE2D(_Granite, sampler_Granite, uv.xy).rgb * w.z;
                half detail = SAMPLE_TEXTURE2D(_Snow, sampler_Granite, (p.xz + p.y * float2(0.36,0.68)) * 0.052).r - 0.5;
                half ice = i.data.b * 0.71 + n.y * 0.53 + 0.46 * detail + (i.data.r - 0.5) * 0.31;
                half snow = smoothstep(0.64,0.838,ice) * smoothstep(0.18,0.48,n.y);
                half3 close = SAMPLE_TEXTURE2D(_Granite, sampler_Granite, (p.xz + p.y * float2(.63,.49)) * .135).rgb;
                stone *= lerp(1,1.7 * close + .67,1-smoothstep(85,240,dist));
                half3 rock = (0.026 + stone * 0.64) * lerp(half3(0.65,0.70,0.81),half3(1.24,1.14,0.99),i.data.r);
                rock *= lerp(half3(.43,.58,.41),half3(.96,.97,1),smoothstep(.0,.4, .94 - n.y + .68*smoothstep(38,128,p.y)));
                half3 surface = lerp(rock, half3(.84,.9,1.0) * (1 + .21 * detail), snow);
                half facing = saturate(dot(n,sun) * 0.90 + detail * 0.42 + 0.06);
                half3 light = half3(0.20,0.30,0.47) * (0.62 + 0.38 * n.y) + power * facing * i.data.a * 0.56;
                half relief = saturate((dot(stone,half3(.33,.51,.16)) - .038) * 4.7);
                half ridge = saturate(dot(n,half3(.61,.67,.40)) * .96 + .08);
                half3 bounce = half3(.39,.46,.54) * (.11 + 1.14 * ridge * ridge + .62 * relief);
                half3 color = surface * (light + bounce * (1 - .84 * snow)) * i.data.g;
                color += .095 * saturate(ridge + relief - .64) * i.data.r;
                half glow = pow(saturate(dot(ray / dist,sun)),6.0);
                half m = smoothstep(82,226,p.y);
                half3 air = _Haze.rgb * (1 - 0.19 * m) + glow * half3(.28,.27,.25);
                half factor = dist * lerp(.00318, .00146, m);
                half fog = 1 - exp(-factor * factor);
                fog += .28 * smoothstep(482,697,dist);
                color = lerp(color,air,saturate(fog * .92 + .005));
                return half4(color,1);
            }
            ENDHLSL
        }
    }
}
