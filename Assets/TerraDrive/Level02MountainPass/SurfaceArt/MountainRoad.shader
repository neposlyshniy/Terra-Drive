Shader "Terra Drive/Level02/Mountain Road"
{
 Properties
 {
  _Earth("Earth",2D)="white"{} _EarthNormal("Earth normal",2D)="bump"{}
  _Gravel("Fine gravel",2D)="white"{} _GravelNormal("Gravel normal",2D)="bump"{}
  _Stone("Stony ground",2D)="white"{} _StoneNormal("Stone normal",2D)="bump"{}
  _Plate("Rock plates",2D)="white"{} _PlateNormal("Plate normal",2D)="bump"{}
  _Shoulder("Forest shoulder",2D)="white"{} _ShoulderNormal("Shoulder normal",2D)="bump"{}
  _CoverageMap("Existing loose/wet/mud coverage",2D)="black"{}
  _CoverageRect("Coverage origin XZ, inverse size",Vector)=(-500,-500,.001,.001)
  _EarthTint("Earth tint",Color)=(.70,.67,.62,1)
  _GravelTint("Gravel tint",Color)=(.36,.39,.41,1)
  _StoneTint("Stone tint",Color)=(.90,.92,.92,1)
  _PlateTint("Plate tint",Color)=(.85,.90,.93,1)
  _Scales("Earth/gravel/stone/plate repeats per metre",Vector)=(.42,1.1,.55,.30)
  _NormalStrength("Normal strength",Range(0,2))=.8
 }
 SubShader
 {
  Tags {"RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry"}
  Pass
  {
   Name "ForwardLit" Tags {"LightMode"="UniversalForward"}
   HLSLPROGRAM
   #pragma target 3.5
   #pragma vertex Vert
   #pragma fragment Frag
   #pragma multi_compile_instancing
   #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
   #pragma multi_compile_fog
   #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
   #pragma multi_compile_fragment _ _SHADOWS_SOFT
   #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
   #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
   TEXTURE2D(_Earth);SAMPLER(sampler_Earth);TEXTURE2D(_EarthNormal);
   TEXTURE2D(_Gravel);TEXTURE2D(_GravelNormal);TEXTURE2D(_Stone);TEXTURE2D(_StoneNormal);
   TEXTURE2D(_Plate);TEXTURE2D(_PlateNormal);TEXTURE2D(_Shoulder);TEXTURE2D(_ShoulderNormal);
   TEXTURE2D(_CoverageMap);SAMPLER(sampler_CoverageMap);
   CBUFFER_START(UnityPerMaterial)
    half4 _EarthTint,_GravelTint,_StoneTint,_PlateTint;
    float4 _Scales,_CoverageRect;half _NormalStrength;
   CBUFFER_END
   struct A{float4 positionOS:POSITION;float3 normalOS:NORMAL;half4 color:COLOR;UNITY_VERTEX_INPUT_INSTANCE_ID};
   struct V{float4 positionCS:SV_POSITION;float3 world:TEXCOORD0;half3 normal:TEXCOORD1;float4 shadow:TEXCOORD2;half fog:TEXCOORD3;half4 mix:COLOR;UNITY_VERTEX_OUTPUT_STEREO};
   V Vert(A a){V o=(V)0;UNITY_SETUP_INSTANCE_ID(a);UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);VertexPositionInputs p=GetVertexPositionInputs(a.positionOS.xyz);o.positionCS=p.positionCS;o.world=p.positionWS;o.normal=TransformObjectToWorldNormal(a.normalOS);o.shadow=GetShadowCoord(p);o.fog=ComputeFogFactor(p.positionCS.z);o.mix=a.color;return o;}
   half4 Frag(V i):SV_Target
   {
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
    half3 w=saturate(i.mix.rgb);w/=max(1,dot(w,half3(1,1,1)));half earth=1-dot(w,half3(1,1,1));float2 p=i.world.xz;
    // Most of a band uses one layer. Coherent branches avoid sampling all four PBR pairs.
    half3 color=0,nt=0;
    if(earth>.001){color+=SAMPLE_TEXTURE2D(_Earth,sampler_Earth,p*_Scales.x).rgb*_EarthTint.rgb*earth;nt+=UnpackNormalScale(SAMPLE_TEXTURE2D(_EarthNormal,sampler_Earth,p*_Scales.x),_NormalStrength)*earth;}
    if(w.r>.001){color+=SAMPLE_TEXTURE2D(_Gravel,sampler_Earth,p*_Scales.y).rgb*_GravelTint.rgb*w.r;nt+=UnpackNormalScale(SAMPLE_TEXTURE2D(_GravelNormal,sampler_Earth,p*_Scales.y),_NormalStrength)*w.r;}
    if(w.g>.001){color+=SAMPLE_TEXTURE2D(_Stone,sampler_Earth,p*_Scales.z).rgb*_StoneTint.rgb*w.g;nt+=UnpackNormalScale(SAMPLE_TEXTURE2D(_StoneNormal,sampler_Earth,p*_Scales.z),_NormalStrength)*w.g;}
    if(w.b>.001){color+=SAMPLE_TEXTURE2D(_Plate,sampler_Earth,p*_Scales.w).rgb*_PlateTint.rgb*w.b;nt+=UnpackNormalScale(SAMPLE_TEXTURE2D(_PlateNormal,sampler_Earth,p*_Scales.w),_NormalStrength*.8)*w.b;}
    half shoulder=saturate(i.mix.a);
    if(shoulder>.001){color=lerp(color,SAMPLE_TEXTURE2D(_Shoulder,sampler_Earth,p*.38).rgb*.66,shoulder);nt=lerp(nt,UnpackNormalScale(SAMPLE_TEXTURE2D(_ShoulderNormal,sampler_Earth,p*.38),.65),shoulder);}nt=normalize(nt);
    half3 coverage=SAMPLE_TEXTURE2D(_CoverageMap,sampler_CoverageMap,(p-_CoverageRect.xy)*_CoverageRect.zw).rgb;
    color*=lerp(1,.76,coverage.g);color=lerp(color,color*half3(.62,.51,.39),coverage.b*.65);
    half3 normal=normalize(i.normal),t=normalize(half3(1,0,0)-normal*normal.x),b=normalize(cross(t,normal));normal=normalize(t*nt.x+b*nt.y+normal*nt.z);
    InputData input=(InputData)0;input.positionWS=i.world;input.normalWS=normal;input.viewDirectionWS=GetWorldSpaceNormalizeViewDir(i.world);
    #if defined(_MAIN_LIGHT_SHADOWS_SCREEN)
     input.shadowCoord=i.shadow;
    #else
     input.shadowCoord=TransformWorldToShadowCoord(i.world);
    #endif
    input.bakedGI=SampleSH(normal);input.normalizedScreenSpaceUV=GetNormalizedScreenSpaceUV(i.positionCS);input.shadowMask=half4(1,1,1,1);
    SurfaceData s=(SurfaceData)0;s.albedo=color;s.specular=half3(.04,.04,.04);s.smoothness=.07*earth+dot(w,half3(.055,.10,.16));s.smoothness=lerp(s.smoothness,.27,coverage.g*.7);s.occlusion=1;s.alpha=1;s.normalTS=nt;
    half4 result=UniversalFragmentPBR(input,s);return half4(MixFog(result.rgb,i.fog),1);
   }
   ENDHLSL
  }
  UsePass "Universal Render Pipeline/Lit/ShadowCaster"
  UsePass "Universal Render Pipeline/Lit/DepthOnly"
 }
}
