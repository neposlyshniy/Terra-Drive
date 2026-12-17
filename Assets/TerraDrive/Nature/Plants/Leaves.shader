Shader "Terra/Leaves"
{
    Properties
    {
        [MainTexture] _BaseMap("Leaves", 2D) = "white" {}
        [MainColor] _BaseColor("Tint", Color) = (1,1,1,1)
        _Cutoff("Cutout", Range(0,1)) = 0.41
        _Wind("Breeze", Float) = 0.016
        _Height("Height", Float) = 0.4
        _Canopy("Canopy", Float) = 0
        _Translucency("Translucency", Float) = 1
        _Glow("Shadow", Float) = 1
    }
    SubShader
    {
        Tags { "Queue"="AlphaTest" "RenderType"="TransparentCutout" "RenderPipeline"="UniversalPipeline" }
        Cull Off
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/LODCrossFade.hlsl"

        TEXTURE2D(_BaseMap);
        SAMPLER(sampler_BaseMap);
        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            half4 _BaseColor;
            float _Cutoff, _Wind, _Height, _Canopy, _Translucency, _Glow;
        CBUFFER_END

        struct Plant
        {
            float3 vertex : POSITION;
            float3 normal : NORMAL;
            float2 uv : TEXCOORD0;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };

        struct Leaf
        {
            float4 position : SV_POSITION;
            float2 uv : TEXCOORD0;
            float3 world : TEXCOORD1;
            half4 shade : TEXCOORD2;
            half3 normal : TEXCOORD3;
            half fog : TEXCOORD4;
            UNITY_VERTEX_INPUT_INSTANCE_ID
            UNITY_VERTEX_OUTPUT_STEREO
        };

        Leaf Vert(Plant v)
        {
            Leaf o;
            UNITY_SETUP_INSTANCE_ID(v);
            UNITY_TRANSFER_INSTANCE_ID(v, o);
            UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
            float3 p = TransformObjectToWorld(v.vertex);
            float3 n = TransformObjectToWorldNormal(v.normal);
            float height = saturate(v.vertex.y / _Height);
            float factor = sin(dot(p.xz, float2(0.35,0.12)) + sin(p.z * 0.47));
            float tint = sin(p.z * 1.18 + p.x * 0.75) * 0.4 + factor * 0.6;
            float3 origin = GetObjectToWorldMatrix()._m03_m13_m23;
            float seed = frac(sin(dot(floor(origin.xz * 2.0), float2(.42,.85))) * 82.475);
            float season = saturate(_Canopy) * (seed - .45);
            float wave = dot(p.xz, float2(0.74,0.96)) - _Time.y * 1.25;
            float breeze = sin(wave) + 0.38 * sin(p.z * 1.6 + p.y * 3.2 + _Time.y * 2.95);
            float motion = _Wind * height * (1 + 0.55 * factor) * breeze;
            p.xz += float2(1,0.46) * motion;
            o.uv = TRANSFORM_TEX(v.uv, _BaseMap);
            o.position = TransformWorldToHClip(p);
            o.world = p;
            o.normal = n;
            o.fog = ComputeFogFactor(o.position.z);
            half root = lerp(0.37 + 0.63 * sqrt(height), 0.79 + height * 0.21, saturate(_Canopy));
            o.shade = half4(1 + 0.22 * tint, 1 + 0.09 * tint, 1 - 0.17 * tint, root);
            o.shade.rgb *= half3(1 + .48 * season, 1 + .16 * season, 1 - .30 * season);
            return o;
        }

        half4 Paint(Leaf i)
        {
            half4 leaf = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv);
            clip(leaf.a - _Cutoff);
            #if defined(LOD_FADE_CROSSFADE)
                LODFadeCrossFade(i.position);
            #endif
            return leaf;
        }
        ENDHLSL
        Pass
        {
            Name "Foliage"
            Tags { "LightMode"="UniversalForwardOnly" }
            AlphaToMask On
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #pragma multi_compile_fog
            #pragma multi_compile _ LOD_FADE_CROSSFADE
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP

            half4 Frag(Leaf i, FRONT_FACE_TYPE face : FRONT_FACE_SEMANTIC) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                half4 surface = Paint(i);
                half3 albedo = surface.rgb * i.shade.rgb * _BaseColor.rgb;
                half3 view = GetWorldSpaceNormalizeViewDir(i.world);
                half3 normal = normalize(i.normal) * IS_FRONT_VFACE(face, 1.0, -1.0);
                if (_Canopy < -0.5)
                {
                    normal = normalize(i.normal);
                }
                half3 bent = normalize(normal + half3(0,0.67,0));
                Light sun = GetMainLight(TransformWorldToShadowCoord(i.world));
                half3 ambient = max(0.015, SampleSH(bent));
                half diffuse = saturate(dot(bent, sun.direction) * 0.72 + 0.28);
                half facing = saturate(dot(view, -sun.direction));
                half thin = 0.26 + 0.54 * facing * facing + 1.15 * pow(facing, 11);
                thin *= _Translucency * (0.32 + 0.68 * saturate(-dot(normal, sun.direction)));
                half fresnel = 1 - saturate(dot(normal, view));
                half3 transmission = half3(1.05, 0.98, 0.52) * thin;
                half3 light = sun.color * sun.shadowAttenuation;
                half3 color = albedo * (ambient * _Glow + (diffuse + transmission) * light * 0.54);
                half glint = pow(saturate(dot(normal, normalize(view + sun.direction))), 24);
                half rain = saturate((sun.color.b - sun.color.r) * 2.0);
                half wet = rain * saturate(normal.y * .7 + .3);
                color += ((.009 + .016 * wet) * fresnel * fresnel + (.026 + .054 * wet) * glint) * light;
                color += ambient * (wet * .062) * fresnel * fresnel;
                color *= i.shade.a;
                color = MixFog(color, i.fog);
                return half4(color, saturate((surface.a - _Cutoff) * 3.5 + 0.45));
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
            Leaf Shadow(Plant v)
            {
                Leaf o = Vert(v);
                float3 p = ApplyShadowBias(o.world, o.normal, _LightDirection);
                o.position = ApplyShadowClamping(TransformWorldToHClip(p));
                return o;
            }
            half4 Depth(Leaf i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                Paint(i);
                return 0;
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
            half4 Depth(Leaf i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                Paint(i);
                return i.position.z;
            }
            ENDHLSL
        }
        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode"="DepthNormalsOnly" }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Normals
            #pragma multi_compile_instancing
            #pragma multi_compile _ LOD_FADE_CROSSFADE
            half4 Normals(Leaf i, FRONT_FACE_TYPE face : FRONT_FACE_SEMANTIC) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                Paint(i);
                return half4(normalize(i.normal) * IS_FRONT_VFACE(face, 1.0, -1.0), 0);
            }
            ENDHLSL
        }
    }
}
