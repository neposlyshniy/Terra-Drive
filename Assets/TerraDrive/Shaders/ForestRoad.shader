Shader "Terra Drive/Forest Road"
{
    Properties
    {
        _Clay("Wet clay", 2D) = "white" {}
        _ClayBump("Clay normal", 2D) = "bump" {}
        _ClayMask("Clay surface", 2D) = "gray" {}
        _SoilNoise("Soil variation", 2D) = "gray" {}
        _BaseMap("Dry earth", 2D) = "white" {}
        _GravelMap("Gravel", 2D) = "white" {}
        _GrassMap("Grass shoulder", 2D) = "white" {}
        _BumpMap("Earth normal", 2D) = "bump" {}
        _GravelNormal("Gravel normal", 2D) = "bump" {}
        _GrassNormal("Grass shoulder normal", 2D) = "bump" {}
        _BaseColor("Tint", Color) = (1,1,1,1)
        _TextureScale("Repeats per metre", Float) = 0.24
        _GroundOrigin("Terrain origin", Vector) = (-150,-45,0,0)
        _GrassTint("Shoulder tint", Vector) = (.82,.91,.73,1)
        _GrassTextureScale("Shoulder repeats per metre", Float) = 0.2
        _SurfaceMask("Earth packed AO (G), smoothness (A)", 2D) = "white" {}
        _UseSurfaceMask("Use earth mask", Float) = 0
        [Toggle(_FOREST_SURFACES)] _UseForestSurfaces("Use road coverage", Float) = 0
        _CoverageMap("Loose, wet, mud coverage", 2D) = "black" {}
        _CoverageRect("Coverage origin XZ and inverse size", Vector) = (0,0,1,1)
        _MudMap("Mud albedo", 2D) = "white" {}
        _MudData("Mud normal XY and smoothness", 2D) = "gray" {}
        _MudTint("Mud tint", Color) = (1,0.95,0.88,1)
        _MudScale("Mud repeats per metre", Float) = 0.47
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
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #pragma shader_feature_local_fragment _FOREST_SURFACES
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            TEXTURE2D(_GravelMap); SAMPLER(sampler_GravelMap);
            TEXTURE2D(_GrassMap); SAMPLER(sampler_GrassMap);
            TEXTURE2D(_BumpMap); SAMPLER(sampler_BumpMap);
            TEXTURE2D(_GravelNormal); SAMPLER(sampler_GravelNormal);
            TEXTURE2D(_GrassNormal); SAMPLER(sampler_GrassNormal);
            TEXTURE2D(_SurfaceMask); SAMPLER(sampler_SurfaceMask);
            TEXTURE2D(_CoverageMap); SAMPLER(sampler_CoverageMap);
            TEXTURE2D(_MudMap); SAMPLER(sampler_MudMap);
            TEXTURE2D(_MudData); SAMPLER(sampler_MudData);
            #include "Assets/TerraDrive/Shaders/Trail.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _BaseColor;
                float _TextureScale;
                float _GrassTextureScale;
                float4 _GroundOrigin;
                half4 _GrassTint;
                float _UseSurfaceMask;
                float _Cutoff;
                float _Cull;
                float _UseForestSurfaces;
                float4 _CoverageRect;
                half4 _MudTint;
                float _MudScale;
            CBUFFER_END
            struct Attributes { float4 positionOS:POSITION; float3 normalOS:NORMAL; half4 color:COLOR; half4 track:TEXCOORD3; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS:SV_POSITION; float3 positionWS:TEXCOORD0; half3 normalWS:TEXCOORD1; float4 shadowCoord:TEXCOORD2; half4 color:COLOR; half fog:TEXCOORD4; half4 track:TEXCOORD5; UNITY_VERTEX_OUTPUT_STEREO };
            Varyings Vert(Attributes v)
            {
                Varyings o=(Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                VertexPositionInputs p=GetVertexPositionInputs(v.positionOS.xyz);
                VertexNormalInputs n=GetVertexNormalInputs(v.normalOS);
                o.positionCS=p.positionCS; o.positionWS=p.positionWS;
                o.normalWS=n.normalWS;
                o.shadowCoord=GetShadowCoord(p);
                o.color=v.color; o.track=v.track; o.fog=ComputeFogFactor(p.positionCS.z); return o;
            }
            half4 Frag(Varyings i):SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                half3 noise=SoilNoise(i.positionWS.xz);
                float2 uv=i.positionWS.xz*_TextureScale+(noise.xy-.5)*.064;
                half gravel=saturate(i.color.r), grass=saturate(i.color.g);
                half border=grass*(1-grass);
                grass=smoothstep(.016,.86,grass+border*(.84+(noise.g-.5)*1.87+(noise.b-.5)*1.02));
                gravel=saturate(gravel+.22*(noise.r-.5)+.19*(noise.b-.5));
                #if defined(_FOREST_SURFACES)
                    float2 coverageUV=(i.positionWS.xz-_CoverageRect.xy)*_CoverageRect.zw;
                    half3 coverage=SAMPLE_TEXTURE2D(_CoverageMap,sampler_CoverageMap,coverageUV).rgb*(1-grass);
                    gravel=lerp(gravel,.82,coverage.r);
                #endif
                half3 color=lerp(SAMPLE_TEXTURE2D(_BaseMap,sampler_BaseMap,uv).rgb,
                    SAMPLE_TEXTURE2D(_GravelMap,sampler_GravelMap,uv).rgb,gravel);
                float2 grassUV=(i.positionWS.xz-_GroundOrigin.xy)*_GrassTextureScale;
                color=lerp(color,SAMPLE_TEXTURE2D(_GrassMap,sampler_GrassMap,grassUV).rgb*_GrassTint.rgb,grass)*_BaseColor.rgb;
                half weather=.935+.135*noise.r;
                color*=lerp(weather,1,grass)*lerp(1,0.72,saturate(i.color.b));
                half3 normalTS=normalize(lerp(UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap,sampler_BumpMap,uv),0.55),
                    UnpackNormalScale(SAMPLE_TEXTURE2D(_GravelNormal,sampler_GravelNormal,uv),0.6),gravel));
                normalTS=normalize(lerp(normalTS,UnpackNormalScale(SAMPLE_TEXTURE2D(_GrassNormal,sampler_GrassNormal,grassUV),0.60),grass));
                #if defined(_FOREST_SURFACES)
                    float2 mudUV=i.positionWS.xz*_MudScale;
                    half3 mud=SAMPLE_TEXTURE2D(_MudMap,sampler_MudMap,mudUV).rgb*_MudTint.rgb;
                    half3 detail=SAMPLE_TEXTURE2D(_MudData,sampler_MudData,mudUV).rgb;
                    half2 mudXY=(detail.rg*2-1)*.72;
                    half3 mudNormal=half3(mudXY,sqrt(saturate(1-dot(mudXY,mudXY))));
                    half3 dampMud=lerp(color*.80,mud*weather*1.36,.57);
                    color=lerp(color*lerp(1,.83,coverage.g),dampMud,coverage.b*.94);
                    normalTS=normalize(lerp(normalTS,mudNormal,coverage.b*.85));
                #endif
                half4 trail=Trail(i.positionWS.xz,i.track,1-grass,noise,color,normalTS);
                half3 geometricNormal=normalize(i.normalWS);
                half3 projectedTangent=normalize(half3(1,0,0)-geometricNormal*geometricNormal.x);
                half3 projectedBitangent=normalize(cross(projectedTangent,geometricNormal));
                half3 normal=normalize(projectedTangent*normalTS.x+projectedBitangent*normalTS.y+geometricNormal*normalTS.z);
                InputData input=(InputData)0;
                input.positionWS=i.positionWS;
                input.normalWS=normal;
                input.viewDirectionWS=GetWorldSpaceNormalizeViewDir(i.positionWS);
                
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
                #if defined(_FOREST_SURFACES)
                    surface.smoothness=lerp(surface.smoothness,.30,coverage.g*.76);
                    surface.smoothness=lerp(surface.smoothness,lerp(.20,.51,detail.b),coverage.b);
                #endif
                surface.normalTS=normalTS;
                surface.smoothness=Sheen(surface.smoothness,trail);
                half4 lit=UniversalFragmentPBR(input,surface);
                return half4(MixFog(lit.rgb,i.fog),1);
            }
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
        UsePass "Universal Render Pipeline/Lit/DepthOnly"
    }
}
