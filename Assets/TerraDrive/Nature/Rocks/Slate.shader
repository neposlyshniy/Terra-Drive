Shader "Terra/Slate"
{
    Properties
    {
        [NoScaleOffset] _Stone("Stone",2D) = "white" {}
        [NoScaleOffset] _BumpMap("Relief",2D) = "bump" {}
        [NoScaleOffset] _Cracks("Fractures",2D) = "white" {}
        [NoScaleOffset] _Moss("Lichen",2D) = "white" {}
        [NoScaleOffset] _Height("Terrain",2D) = "black" {}
        _Region("Map",Vector) = (0,0,1,1)
        _Tone("Tone",Color) = (.88,.94,1,1)
        _Scale("Scale",Float) = .22
        _Strength("Strength",Float) = 1
        [HideInInspector] _Cull("Cull", Float) = 2
    }
    SubShader
    {
        Tags { "Queue"="Geometry" "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Name "Forward"
            Tags { "LightMode"="UniversalForwardOnly" }
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fragment _ LOD_FADE_CROSSFADE
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/LODCrossFade.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _Region;
                half4 _Tone;
                float _Scale;
                half _Strength;
            CBUFFER_END

            TEXTURE2D(_Stone);
            TEXTURE2D(_BumpMap);
            TEXTURE2D(_Cracks);
            TEXTURE2D(_Moss);
            TEXTURE2D(_Height);
            SAMPLER(sampler_Stone);
            SAMPLER(sampler_Height);

            struct Vertex
            {
                float3 pos : POSITION;
                half3 normal : NORMAL;
                half4 tint : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Surface
            {
                float4 pos : SV_POSITION;
                float3 world : TEXCOORD0;
                half3 normal : TEXCOORD1;
                half fog : TEXCOORD2;
                half occlusion : TEXCOORD3;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Surface Vert(Vertex v)
            {
                Surface o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.world = TransformObjectToWorld(v.pos);
                o.pos = TransformWorldToHClip(o.world);
                o.normal = TransformObjectToWorldNormal(v.normal);
                o.fog = ComputeFogFactor(o.pos.z);
                o.occlusion = v.tint.r;
                return o;
            }

            half3 SampleRock(TEXTURE2D_PARAM(tex,smp),float3 uv,half3 w)
            {
                half3 a=SAMPLE_TEXTURE2D(tex,smp,uv.zy).rgb;
                half3 b=SAMPLE_TEXTURE2D(tex,smp,uv.xz).rgb;
                half3 c=SAMPLE_TEXTURE2D(tex,smp,uv.xy).rgb;
                return a*w.x+b*w.y+c*w.z;
            }

            half4 Frag(Surface i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                #ifdef LOD_FADE_CROSSFADE
                    LODFadeCrossFade(i.pos);
                #endif
                float3 p=i.world;
                half3 n=normalize(i.normal);
                half3 w=n*n;
                w*=w;
                w/=max(.001,w.x+w.y+w.z);
                float2 map=(p.xz-_Region.xy)*_Region.zw;
                float2 info=SAMPLE_TEXTURE2D(_Height,sampler_Height,map).rg;
                half high=smoothstep(-.4,1.3,p.y-info.x);
                float3 uv=p*_Scale;
                uv.y+=dot(uv.xz,float2(.107,-.19))+.064*sin(dot(p.xz,float2(.48,.39)));
                uv.x+=.028*sin(p.z*1.25+p.y*1.3);
                half3 stone=SampleRock(TEXTURE2D_ARGS(_Stone,sampler_Stone),uv,w);
                half3 fine=SampleRock(TEXTURE2D_ARGS(_Cracks,sampler_Stone),p*.514,w);
                half3 moss=SampleRock(TEXTURE2D_ARGS(_Moss,sampler_Stone),p*.261+uv*.43,w);
                half2 x=UnpackNormal(SAMPLE_TEXTURE2D(_BumpMap,sampler_Stone,uv.zy)).xy;
                half2 y=UnpackNormal(SAMPLE_TEXTURE2D(_BumpMap,sampler_Stone,uv.xz)).xy;
                half2 z=UnpackNormal(SAMPLE_TEXTURE2D(_BumpMap,sampler_Stone,uv.xy)).xy;
                half3 slope=half3(0,x.y,x.x)*w.x+half3(y.x,0,y.y)*w.y+half3(z,0)*w.z;
                half3 normal=normalize(n+(slope-dot(slope,n)*n)*_Strength);
                half luma=dot(stone,half3(.28,.62,.10));
                half3 chalk=lerp(luma.xxx,stone*half3(.59,1.34,2.38),.33);
                half flecks=dot(fine,half3(.25,.68,.07));
                half low=SAMPLE_TEXTURE2D(_Cracks,sampler_Stone,(p.xz+float2(.47,.67)*p.y)*.038).g;
                half stained=saturate((low-.056)*5.8+.38*(info.y-.42));
                half variance=smoothstep(.04,.175,flecks);
                chalk*=lerp(half3(.78,.87,1.05),half3(1.09,.97,.89),stained)*(.69+.69*variance);
                half band=saturate(.51+.84*n.y+2.18*(moss.g-.144)+.31*(1-high)-.56*stained);
                half wet=smoothstep(.18,.95,band+.15*dot(normal,half3(.44,.55,.69)));
                half3 growth=moss*half3(.78,.95,.69)*(.71+1.72*luma);
                half3 surface=lerp(chalk*_Tone.rgb,growth,.53*wet+.08);
                surface=lerp(surface,surface*half3(.62,.67,.55),stained*(1-high)*.83);
                half occlusion=i.occlusion*(.69+.31*high)*(.78+.22*saturate(luma*8+flecks*2));
                Light sun=GetMainLight(TransformWorldToShadowCoord(p));
                half3 sky=max(.123h,SampleSH(normal))*(.94+.16*n.y);
                half reflected=saturate(.51-.73*n.y);
                sky+=half3(.119,.112,.089)*reflected;
                occlusion=lerp(occlusion,1,.28*reflected);
                half angle=saturate(dot(normal,sun.direction));
                half3 ray=GetWorldSpaceNormalizeViewDir(p);
                half glint=pow(saturate(dot(normal,normalize(sun.direction+ray))),32);
                half3 lit=surface*(sky*occlusion+sun.color*sun.shadowAttenuation*angle);
                lit+=sun.color*glint*.018*sun.shadowAttenuation*angle;
                return half4(MixFog(lit,i.fog),1);
            }
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
        UsePass "Universal Render Pipeline/Lit/DepthOnly"
        UsePass "Universal Render Pipeline/Lit/DepthNormals"
    }
}
