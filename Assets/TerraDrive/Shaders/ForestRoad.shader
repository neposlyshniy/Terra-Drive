Shader "Terra Drive/Forest Road"
{
    Properties
    {
        _BaseMap("Dry earth", 2D) = "white" {}
        _GravelMap("Gravel", 2D) = "white" {}
        _GrassMap("Grass shoulder", 2D) = "white" {}
        _BumpMap("Earth normal", 2D) = "bump" {}
        _GravelNormal("Gravel normal", 2D) = "bump" {}
        _GrassNormal("Grass shoulder normal", 2D) = "bump" {}
        _BaseColor("Tint", Color) = (1,1,1,1)
        _TextureScale("Repeats per metre", Float) = 0.24
        _GrassTextureScale("Shoulder repeats per metre", Float) = 0.2
        _SurfaceMask("Earth packed AO (G), smoothness (A)", 2D) = "white" {}
        _UseSurfaceMask("Use earth mask", Float) = 0
        _Cutoff("Cutoff", Float) = 0.5
        _Cull("Cull", Float) = 2
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            TEXTURE2D(_GravelMap); SAMPLER(sampler_GravelMap);
            TEXTURE2D(_GrassMap); SAMPLER(sampler_GrassMap);
            TEXTURE2D(_BumpMap); SAMPLER(sampler_BumpMap);
            TEXTURE2D(_GravelNormal); SAMPLER(sampler_GravelNormal);
            TEXTURE2D(_GrassNormal); SAMPLER(sampler_GrassNormal);
            TEXTURE2D(_SurfaceMask); SAMPLER(sampler_SurfaceMask);
            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _BaseColor;
                float _TextureScale;
                float _GrassTextureScale;
                float _UseSurfaceMask;
                float _Cutoff;
                float _Cull;
            CBUFFER_END
            struct Attributes { float4 positionOS:POSITION; float3 normalOS:NORMAL; half4 color:COLOR; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS:SV_POSITION; float3 positionWS:TEXCOORD0; half3 normalWS:TEXCOORD1; float4 shadowCoord:TEXCOORD2; half4 color:COLOR; half fog:TEXCOORD4; UNITY_VERTEX_OUTPUT_STEREO };
            Varyings Vert(Attributes v)
            {
                Varyings o=(Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                VertexPositionInputs p=GetVertexPositionInputs(v.positionOS.xyz);
                VertexNormalInputs n=GetVertexNormalInputs(v.normalOS);
                o.positionCS=p.positionCS; o.positionWS=p.positionWS;
                o.normalWS=n.normalWS;
                o.shadowCoord=GetShadowCoord(p);
                o.color=v.color; o.fog=ComputeFogFactor(p.positionCS.z); return o;
            }
            half4 Frag(Varyings i):SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float2 uv=i.positionWS.xz*_TextureScale;
                half gravel=saturate(i.color.r), grass=saturate(i.color.g);
                half3 color=lerp(SAMPLE_TEXTURE2D(_BaseMap,sampler_BaseMap,uv).rgb,
                    SAMPLE_TEXTURE2D(_GravelMap,sampler_GravelMap,uv).rgb,gravel);
                float2 grassUV=i.positionWS.xz*_GrassTextureScale;
                color=lerp(color,SAMPLE_TEXTURE2D(_GrassMap,sampler_GrassMap,grassUV).rgb,grass)*_BaseColor.rgb;
                half weather=1+0.055*sin(i.positionWS.x*0.37+i.positionWS.z*0.23)*sin(i.positionWS.z*0.71);
                color*=lerp(weather,1,grass)*lerp(1,0.72,saturate(i.color.b));
                half3 normalTS=normalize(lerp(UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap,sampler_BumpMap,uv),0.55),
                    UnpackNormalScale(SAMPLE_TEXTURE2D(_GravelNormal,sampler_GravelNormal,uv),0.6),gravel));
                normalTS=normalize(lerp(normalTS,UnpackNormalScale(SAMPLE_TEXTURE2D(_GrassNormal,sampler_GrassNormal,grassUV),0.45),grass));
                // Texture coordinates are projected in world X/Z, so build the matching
                // tangent basis explicitly instead of using a mesh UV tangent basis.
                half3 geometricNormal=normalize(i.normalWS);
                half3 projectedTangent=normalize(half3(1,0,0)-geometricNormal*geometricNormal.x);
                half3 projectedBitangent=normalize(cross(projectedTangent,geometricNormal));
                half3 normal=normalize(projectedTangent*normalTS.x+projectedBitangent*normalTS.y+geometricNormal*normalTS.z);
                InputData input=(InputData)0;
                input.positionWS=i.positionWS;
                input.normalWS=normal;
                input.viewDirectionWS=GetWorldSpaceNormalizeViewDir(i.positionWS);
                // URP screen-space shadows need projected screen coordinates, not light-space UV.
                #if defined(_MAIN_LIGHT_SHADOWS_SCREEN)
                    input.shadowCoord=i.shadowCoord;
                #else
                    input.shadowCoord=TransformWorldToShadowCoord(i.positionWS);
                #endif
                input.bakedGI=SampleSH(normal);
                input.normalizedScreenSpaceUV=GetNormalizedScreenSpaceUV(i.positionCS);
                input.shadowMask=half4(1,1,1,1);
                SurfaceData surface=(SurfaceData)0;
                surface.albedo=color; surface.specular=half3(0.04,0.04,0.04);
                surface.smoothness=0.08; surface.occlusion=1; surface.alpha=1;
                if(_UseSurfaceMask>0.5)
                {
                    half4 mask=SAMPLE_TEXTURE2D(_SurfaceMask,sampler_SurfaceMask,uv);
                    surface.smoothness=lerp(clamp(mask.a,0.02,0.28),0.06,saturate(grass+gravel));
                    surface.occlusion=lerp(mask.g,1,saturate(grass+gravel));
                }
                surface.normalTS=normalTS;
                half4 lit=UniversalFragmentPBR(input,surface);
                return half4(MixFog(lit.rgb,i.fog),1);
            }
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
        UsePass "Universal Render Pipeline/Lit/DepthOnly"
    }
}
