Shader "Terra/Forest Floor"
{
    Properties
    {
        [NoScaleOffset] _Grain("Grain", 2D) = "white" {}
        _Wet("Gloss", Range(0,1)) = 0.3
        _Wind("Wind", Range(0,1)) = 0
    }
    SubShader
    {
        Tags { "Queue"="Geometry+58" "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" }
        Cull Off

        Pass
        {
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile _ LOD_FADE_CROSSFADE
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/LODCrossFade.hlsl"

            TEXTURE2D(_Grain);
            SAMPLER(sampler_Grain);
            CBUFFER_START(UnityPerMaterial)
                half _Wet, _Wind;
            CBUFFER_END

            struct Point
            {
                float3 vertex : POSITION;
                half3 normal : NORMAL;
                half4 color : COLOR;
                float2 uv : TEXCOORD0;
                float2 bend : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Piece
            {
                float4 position : SV_POSITION;
                float3 world : TEXCOORD0;
                half3 normal : TEXCOORD1;
                half4 color : TEXCOORD2;
                float2 uv : TEXCOORD3;
                half fog : TEXCOORD4;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Piece Vert(Point v)
            {
                Piece o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_TRANSFER_INSTANCE_ID(v, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.world = TransformObjectToWorld(v.vertex);
                if (_Wind > 0)
                {
                    float t = _Time.y + dot(o.world.xz, float2(.51,.32));
                    float sway = .66 * sin(1.63 * t) + .32 * sin(t * 3.04 + v.bend.y);
                    o.world.xz += float2(.084,.059) * (_Wind * v.bend.x * sway);
                }
                o.position = TransformWorldToHClip(o.world);
                o.color = half4(SRGBToLinear(v.color.rgb), v.color.a);
                o.normal = TransformObjectToWorldNormal(v.normal);
                o.uv = v.uv;
                o.fog = ComputeFogFactor(o.position.z);
                return o;
            }

            half4 Frag(Piece i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                #if defined(LOD_FADE_CROSSFADE)
                    LODFadeCrossFade(i.position);
                #endif
                half3 n = normalize(i.normal);
                half3 view = GetWorldSpaceNormalizeViewDir(i.world);
                float2 uv = (i.world.xz + i.world.y * float2(.51,.27)) * 1.88;
                half3 dirt = SAMPLE_TEXTURE2D(_Grain, sampler_Grain, uv).rgb;
                half age = saturate(dirt.b * 1.5 + dirt.r - .68);
                half3 base = i.color.rgb * lerp(.55,1.31,age);
                if (i.color.a > .8)
                {
                    half vein = abs(frac(i.uv.y * 6 - abs(i.uv.x) * .81 + dirt.b * .27) - .5);
                    half middle = 1 - smoothstep(.019,.066,abs(i.uv.x));
                    half lines = 1 - smoothstep(.01,.115,vein);
                    base *= .75 + .25 * lines + .61 * middle;
                    base += half3(.12,.054,.009) * middle * (1 - i.uv.y) * (1 - _Wind);
                }
                Light sun = GetMainLight(TransformWorldToShadowCoord(i.world));
                half3 sky = max(.01,SampleSH(n));
                half lambert = saturate(dot(n,sun.direction) * .81 + .19);
                half3 light = sun.color * sun.shadowAttenuation;
                half specular = pow(saturate(dot(n,normalize(sun.direction + view))), 18);
                half3 result = base * (sky * 1.14 + light * lambert * .44);
                result += specular * light * .054 * _Wet * dirt.r;
                if (_Wind > 0)
                {
                    half scatter = pow(saturate(-dot(sun.direction,view)), 4.0);
                    half soft = .14 + .57 * scatter;
                    result += base * (light * soft + sky * .21);
                }
                return half4(MixFog(result,i.fog),1);
            }
            ENDHLSL
        }
    }
}
