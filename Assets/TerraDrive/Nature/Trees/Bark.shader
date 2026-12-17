Shader "Terra/Bark"
{
    Properties
    {
        [MainTexture] _BaseMap("Bark", 2D) = "white" {}
        [MainColor] _BaseColor("Tint", Color) = (1,1,1,1)
        [Normal] _BumpMap("Normal", 2D) = "bump" {}
        [NoScaleOffset] _Grain("Grain", 2D) = "white" {}
        [Normal] _GrainNormal("Relief", 2D) = "bump" {}
        [NoScaleOffset] _Moss("Lichen", 2D) = "white" {}
        [NoScaleOffset] _Patch("Patch", 2D) = "white" {}
        _Age("Age", Range(0,1)) = .64
    }

    SubShader
    {
        Tags { "Queue"="Geometry" "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" }
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/LODCrossFade.hlsl"

        TEXTURE2D(_BaseMap);
        TEXTURE2D(_BumpMap);
        TEXTURE2D(_Grain);
        TEXTURE2D(_GrainNormal);
        TEXTURE2D(_Moss);
        TEXTURE2D(_Patch);
        SAMPLER(sampler_BaseMap);
        SAMPLER(sampler_Grain);
        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            half4 _BaseColor;
            half _Age;
        CBUFFER_END

        struct Tree
        {
            float3 vertex : POSITION;
            float3 normal : NORMAL;
            float4 tangent : TANGENT;
            float2 uv : TEXCOORD0;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };

        struct Bark
        {
            float4 position : SV_POSITION;
            float3 world : TEXCOORD0;
            half3 normal : TEXCOORD1;
            half4 tangent : TEXCOORD2;
            float2 uv : TEXCOORD3;
            half3 data : TEXCOORD4;
            UNITY_VERTEX_INPUT_INSTANCE_ID
            UNITY_VERTEX_OUTPUT_STEREO
        };

        Bark Vert(Tree v)
        {
            Bark o;
            UNITY_SETUP_INSTANCE_ID(v);
            UNITY_TRANSFER_INSTANCE_ID(v, o);
            UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
            float3 origin = TransformObjectToWorld(float3(0,0,0));
            o.world = TransformObjectToWorld(v.vertex);
            o.position = TransformWorldToHClip(o.world);
            o.normal = TransformObjectToWorldNormal(v.normal);
            o.tangent = half4(TransformObjectToWorldDir(v.tangent.xyz), v.tangent.w * GetOddNegativeScale());
            o.uv = TRANSFORM_TEX(v.uv, _BaseMap);
            o.data.x = o.world.y - origin.y;
            o.data.y = frac(dot(origin.xz, float2(.2377, .5829)));
            o.data.z = ComputeFogFactor(o.position.z);
            return o;
        }

        void Fade(Bark i)
        {
            #if defined(LOD_FADE_CROSSFADE)
                LODFadeCrossFade(i.position);
            #endif
        }

        half4 Depth(Bark i) : SV_Target
        {
            UNITY_SETUP_INSTANCE_ID(i);
            UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
            Fade(i);
            return i.position.z;
        }
        ENDHLSL

        Pass
        {
            Tags { "LightMode"="UniversalForwardOnly" }
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #pragma multi_compile _ LOD_FADE_CROSSFADE
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP

            half4 Frag(Bark i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                Fade(i);
                half3 normal = normalize(i.normal);
                half3 view = GetWorldSpaceNormalizeViewDir(i.world);
                half3 t = i.tangent.xyz;
                half3 b = cross(normal, t) * i.tangent.w;
                half3 base = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv).rgb * _BaseColor.rgb;
                half3 relief = UnpackNormal(SAMPLE_TEXTURE2D(_BumpMap, sampler_BaseMap, i.uv));
                half3 n = normalize(normal + .68 * (t * relief.x + b * relief.y));
                half side = smoothstep(.28, .84, abs(normal.x));
                float2 st = i.world.xy * float2(.52,.38);
                float2 rt = i.world.zy * float2(.52,.38);
                half3 a = SAMPLE_TEXTURE2D(_Grain, sampler_Grain, st).rgb;
                half3 c = SAMPLE_TEXTURE2D(_Grain, sampler_Grain, rt).rgb;
                half3 grain = lerp(a,c,side);
                half2 x = UnpackNormal(SAMPLE_TEXTURE2D(_GrainNormal, sampler_Grain, st)).xy;
                half2 z = UnpackNormal(SAMPLE_TEXTURE2D(_GrainNormal, sampler_Grain, rt)).xy;
                half patchX = SAMPLE_TEXTURE2D(_Patch, sampler_Grain, st * 1.16).b;
                half patchZ = SAMPLE_TEXTURE2D(_Patch, sampler_Grain, rt * 1.16).b;
                half pulse = lerp(patchX,patchZ,side);
                half3 mossX = SAMPLE_TEXTURE2D(_Moss, sampler_Grain, st * 2.13).rgb;
                half3 mossZ = SAMPLE_TEXTURE2D(_Moss, sampler_Grain, rt * 2.13).rgb;
                half3 forest = lerp(mossX,mossZ,side);
                half h = max(i.data.x,0);
                half wet = saturate((_MainLightColor.b - _MainLightColor.r) * 2);
                half root = saturate(1 - h * .41);
                half age = saturate(_Age + i.data.y * .32 - .19);
                half edge = saturate(.52 + .26 * normal.y - .28 * normal.x);
                half coat = smoothstep(.57, .868, .67 * pulse + .19 * edge + .31 * age + .29 * root + .146 * wet - .29);
                coat = coat * (1 - smoothstep(1.05, 4.5, h));
                base *= lerp(half3(.94,.88,.81),half3(.88,.96,1.08),i.data.y);
                half3 fiber = grain * half3(.88,.85,.77);
                base = lerp(base,fiber,.27) * clamp(.57 + grain.g * 3.46,.63,1.81);
                base = lerp(base, forest * half3(.65,1.19,.47), coat);
                base *= lerp(.5,1,smoothstep(0,.98,h)) * (1 - wet * root * .26);
                half3 pores = lerp(half3(x,0),half3(0,z.y,z.x),side);
                n = normalize(n + pores * (.41 - .19 * coat));
                Light sun = GetMainLight(TransformWorldToShadowCoord(i.world));
                half3 light = sun.color * sun.shadowAttenuation;
                half3 sky = max(.013,SampleSH(normalize(n + half3(0,.32,0))));
                half diffuse = saturate(dot(n,sun.direction) * .81 + .19);
                half3 color = base * (sky * 1.24 + light * diffuse * .42);
                half shine = pow(saturate(dot(n,normalize(sun.direction + view))),24);
                half rim = 1 - saturate(dot(n,view));
                color += (1 - coat) * ((.009 + .064 * wet) * shine * light + wet * .039 * sky * rim * rim);
                return half4(MixFog(color,i.data.z),1);
            }
            ENDHLSL
        }
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode"="ShadowCaster" }
            ColorMask 0
            HLSLPROGRAM
            #pragma vertex Shadow
            #pragma fragment Depth
            #pragma multi_compile_instancing
            #pragma multi_compile _ LOD_FADE_CROSSFADE
            float3 _LightDirection;
            Bark Shadow(Tree v)
            {
                Bark o = Vert(v);
                float3 p = ApplyShadowBias(o.world, o.normal, _LightDirection);
                o.position = ApplyShadowClamping(TransformWorldToHClip(p));
                return o;
            }
            ENDHLSL
        }
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode"="DepthOnly" }
            ColorMask R
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Depth
            #pragma multi_compile_instancing
            #pragma multi_compile _ LOD_FADE_CROSSFADE
            ENDHLSL
        }
    }
}
