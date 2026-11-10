Shader "Terra Drive/Forest Puddle"
{
    Properties
    {
        _WaterColor("Silt colour", Color) = (0.28,0.24,0.17,1)
        _RippleNormal("Ripple normal", 2D) = "bump" {}
        _RippleScale("Ripple repeats per metre", Float) = 1.4
        _RippleStrength("Ripple strength", Range(0,0.3)) = .065
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Transparent" "Queue"="Transparent-10" }
        Pass
        {
            Name "Water"
            Tags { "LightMode"="UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Back
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_RippleNormal);
            SAMPLER(sampler_RippleNormal);
            CBUFFER_START(UnityPerMaterial)
                half4 _WaterColor;
                float _RippleScale;
                half _RippleStrength;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS:POSITION;
                half4 color:COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Varyings
            {
                float4 positionCS:SV_POSITION;
                float3 positionWS:TEXCOORD0;
                half depth:TEXCOORD1;
                half fog:TEXCOORD2;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.fog = ComputeFogFactor(o.positionCS.z);
                o.depth = v.color.a;
                return o;
            }

            half4 Frag(Varyings i):SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float2 uv = i.positionWS.xz * _RippleScale + _Time.y * float2(.035,-.023);
                half3 ripple = UnpackNormalScale(SAMPLE_TEXTURE2D(_RippleNormal,sampler_RippleNormal,uv),_RippleStrength);
                half3 n = normalize(half3(ripple.x,ripple.z,ripple.y));
                half3 view = GetWorldSpaceNormalizeViewDir(i.positionWS);
                half facing = 1 - saturate(dot(n,view));
                half fresnel = .04 + .96 * facing * facing * facing * facing;
                half3 reflection = GlossyEnvironmentReflection(reflect(-view,n),.19,1);
                Light sun = GetMainLight(TransformWorldToShadowCoord(i.positionWS));
                half3 halfway = SafeNormalize(sun.direction + view);
                half sparkle = pow(saturate(dot(halfway,n)),54) * sun.shadowAttenuation;
                half3 silt = _WaterColor.rgb * (SampleSH(n) + sun.color * (.17 * sun.shadowAttenuation));
                half3 mutedReflection = reflection * half3(.64,.58,.48);
                half3 color = lerp(silt,mutedReflection,saturate(.12 + .70*fresnel)) + sun.color * sparkle * .18;
                half alpha = smoothstep(0,.50,i.depth) * lerp(.48,.84,fresnel);
                return half4(MixFog(color,i.fog),alpha);
            }
            ENDHLSL
        }
    }
}
