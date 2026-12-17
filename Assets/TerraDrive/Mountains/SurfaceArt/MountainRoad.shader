Shader "Terra Drive/Level02/Mountain Road"
{
 Properties
 {
        _Clay("Wet clay", 2D) = "white" {}
        _ClayBump("Clay normal", 2D) = "bump" {}
        _ClayMask("Clay surface", 2D) = "gray" {}
        _SoilNoise("Soil variation", 2D) = "gray" {}
  _Earth("Earth",2D)="white"{} _EarthNormal("Earth normal",2D)="bump"{}
  _Gravel("Fine gravel",2D)="white"{} _GravelNormal("Gravel normal",2D)="bump"{}
  _Grain("Gravel surface", 2D) = "white" {}
  _Granules("Scatter", Range(0,1)) = 0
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
  [HideInInspector] _GroundControl("Terrain layer weights",2D)="white"{}
  [HideInInspector] _GroundEarth("Terrain earth",2D)="white"{}
  [HideInInspector] _GroundRock("Terrain rock",2D)="white"{}
  [HideInInspector] _GroundGrass("Terrain grass",2D)="white"{}
  [HideInInspector] _GroundMud("Terrain mud",2D)="white"{}
  [HideInInspector] _GroundRect("Terrain origin and reciprocal size",Vector)=(-500,-500,.001,.001)
  [HideInInspector] _GroundScales("Terrain layer repeats per metre",Vector)=(.2,.05556,.25,.3333)
  [HideInInspector] _GroundGrassTint("Terrain grass tint",Vector)=(1,1,1,1)
  [HideInInspector] _GroundMudTint("Terrain mud tint",Vector)=(.74,.76,.74,1)
  [HideInInspector] _JoinStone("Primary road stone at junctions",2D)="white"{}
  [HideInInspector] _JoinCoverage("Primary road wet coverage at junctions",2D)="black"{}
  [HideInInspector] _JoinScales("Primary road repeats per metre",Vector)=(.42,1.1,.55,.30)
  [HideInInspector] _JoinEarthTint("Primary earth tint",Color)=(.70,.67,.62,1)
  [HideInInspector] _JoinStoneTint("Primary stone tint",Color)=(.90,.92,.92,1)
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
   TEXTURE2D(_Grain);
   TEXTURE2D(_Gravel);TEXTURE2D(_GravelNormal);TEXTURE2D(_Stone);TEXTURE2D(_StoneNormal);
   TEXTURE2D(_Plate);TEXTURE2D(_PlateNormal);TEXTURE2D(_Shoulder);TEXTURE2D(_ShoulderNormal);
   TEXTURE2D(_CoverageMap);SAMPLER(sampler_CoverageMap);
   TEXTURE2D(_GroundControl);SAMPLER(sampler_GroundControl);
   TEXTURE2D(_GroundEarth);TEXTURE2D(_GroundRock);TEXTURE2D(_GroundGrass);TEXTURE2D(_GroundMud);
   TEXTURE2D(_JoinStone);TEXTURE2D(_JoinCoverage);
   #include "Assets/TerraDrive/Shaders/Trail.hlsl"
    CBUFFER_START(UnityPerMaterial)
    half4 _EarthTint,_GravelTint,_StoneTint,_PlateTint;
    float4 _Scales,_CoverageRect;half _NormalStrength, _Granules;
    float4 _GroundControl_TexelSize,_GroundRect,_GroundScales,_JoinScales;
    half4 _GroundGrassTint,_GroundMudTint,_JoinEarthTint,_JoinStoneTint;
   CBUFFER_END
   struct A{float4 positionOS:POSITION;float3 normalOS:NORMAL;half4 color:COLOR;float3 seam:TEXCOORD1;half3 join:TEXCOORD2;half4 track:TEXCOORD3;UNITY_VERTEX_INPUT_INSTANCE_ID};
   struct V{float4 positionCS:SV_POSITION;float3 world:TEXCOORD0;half3 normal:TEXCOORD1;float4 shadow:TEXCOORD2;half fog:TEXCOORD3;half2 seam:TEXCOORD4;half3 join:TEXCOORD5;half4 track:TEXCOORD6;half4 mix:COLOR;UNITY_VERTEX_OUTPUT_STEREO};
   V Vert(A a)
   {
    V o=(V)0;UNITY_SETUP_INSTANCE_ID(a);UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
    VertexPositionInputs p=GetVertexPositionInputs(a.positionOS.xyz);
    o.positionCS=p.positionCS;o.world=p.positionWS;o.normal=TransformObjectToWorldNormal(a.normalOS);
    o.shadow=GetShadowCoord(p);o.fog=ComputeFogFactor(p.positionCS.z);o.mix=a.color;o.join=a.join;o.track=a.track;
    
    o.seam=abs(a.seam.z-.625)<.001?saturate(a.seam.xy):half2(0,0);
    return o;
   }

   half3 AdjacentTerrain(float2 world)
   {
    float2 local=world-_GroundRect.xy;
    float2 controlUV=local*_GroundRect.zw;
    controlUV=controlUV*(1-_GroundControl_TexelSize.xy)+.5*_GroundControl_TexelSize.xy;
    half4 w=SAMPLE_TEXTURE2D(_GroundControl,sampler_GroundControl,controlUV);
    w/=max(.001,dot(w,half4(1,1,1,1)));
    half3 result=0;
    if(w.r>.001)result+=w.r*SAMPLE_TEXTURE2D(_GroundEarth,sampler_Earth,local*_GroundScales.x).rgb;
    if(w.g>.001)result+=w.g*SAMPLE_TEXTURE2D(_GroundRock,sampler_Earth,local*_GroundScales.y).rgb;
    if(w.b>.001)result+=w.b*SAMPLE_TEXTURE2D(_GroundGrass,sampler_Earth,local*_GroundScales.z).rgb*_GroundGrassTint.rgb;
    if(w.a>.001)result+=w.a*SAMPLE_TEXTURE2D(_GroundMud,sampler_Earth,local*_GroundScales.w).rgb*_GroundMudTint.rgb;
    return result;
   }
   half3 Stones(half3 blend, half3 noise, half use)
   {
    half bare = smoothstep(.33, .71, dot(noise, half3(.44, .26, .30)));
    half sand = blend.g * use * (.10 + .54 * bare);
    blend.g -= sand;
    blend.r += sand * .57;
    return blend;
   }
   half4 Frag(V i):SV_Target
   {
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
    float2 p = i.world.xz;
    half3 noise = SoilNoise(p);
    half3 w = saturate(i.mix.rgb);
    w /= max(1, dot(w, half3(1,1,1)));
    w = Stones(w, noise, _Granules);
    half earth = max(0, 1 - dot(w, half3(1,1,1)));
    half3 color = 0;
    half3 nt = 0;
    half2 grain = half2(1,.83);
    if (earth > .001)
    {
     float2 uv = p * _Scales.x;
     color += SAMPLE_TEXTURE2D(_Earth,sampler_Earth,uv).rgb * _EarthTint.rgb * earth;
     nt += UnpackNormalScale(SAMPLE_TEXTURE2D(_EarthNormal,sampler_Earth,uv),_NormalStrength) * earth;
    }
    if (w.r > .001)
    {
     float2 uv = p * _Scales.y;
     color += SAMPLE_TEXTURE2D(_Gravel,sampler_Earth,uv).rgb * _GravelTint.rgb * w.r;
     nt += UnpackNormalScale(SAMPLE_TEXTURE2D(_GravelNormal,sampler_Earth,uv),_NormalStrength) * w.r;
    }
    if (w.g > .001)
    {
     float2 uv = p * _Scales.z;
     color += SAMPLE_TEXTURE2D(_Stone,sampler_Earth,uv).rgb * _StoneTint.rgb * w.g;
     nt += UnpackNormalScale(SAMPLE_TEXTURE2D(_StoneNormal,sampler_Earth,uv),_NormalStrength) * w.g;
     grain = SAMPLE_TEXTURE2D(_Grain,sampler_Earth,uv).rg;
    }
    if (w.b > .001)
    {
     float2 uv = p * _Scales.w;
     color += SAMPLE_TEXTURE2D(_Plate,sampler_Earth,uv).rgb * _PlateTint.rgb * w.b;
     nt += UnpackNormalScale(SAMPLE_TEXTURE2D(_PlateNormal,sampler_Earth,uv),_NormalStrength*.8) * w.b;
    }
    half shoulder=saturate(i.mix.a);
    if(shoulder>.001){color=lerp(color,SAMPLE_TEXTURE2D(_Shoulder,sampler_Earth,p*.38).rgb*.66,shoulder);nt=lerp(nt,UnpackNormalScale(SAMPLE_TEXTURE2D(_ShoulderNormal,sampler_Earth,p*.38),.65),shoulder);}nt=normalize(nt);
    half3 coverage=SAMPLE_TEXTURE2D(_CoverageMap,sampler_CoverageMap,(p-_CoverageRect.xy)*_CoverageRect.zw).rgb;
    color*=lerp(1,.76,coverage.g);color=lerp(color,color*half3(.62,.51,.39),coverage.b*.65);
    if(i.seam.y>.001)
    {
     half3 j=Stones(max(0,i.join),noise,1);half bare=1-saturate(dot(j,half3(1,1,1)));
     half3 main=bare*SAMPLE_TEXTURE2D(_GroundEarth,sampler_Earth,p*_JoinScales.x).rgb*_JoinEarthTint.rgb;
     if(j.r>.001)main+=j.r*SAMPLE_TEXTURE2D(_Gravel,sampler_Earth,p*_JoinScales.y).rgb*_GravelTint.rgb;
     if(j.g>.001)main+=j.g*SAMPLE_TEXTURE2D(_JoinStone,sampler_Earth,p*_JoinScales.z).rgb*_JoinStoneTint.rgb;
     if(j.b>.001)main+=j.b*SAMPLE_TEXTURE2D(_Plate,sampler_Earth,p*_JoinScales.w).rgb*_PlateTint.rgb;
     half3 joinCoverage=SAMPLE_TEXTURE2D(_JoinCoverage,sampler_CoverageMap,(p-_CoverageRect.xy)*_CoverageRect.zw).rgb;
     main*=lerp(1,.76,joinCoverage.g);main=lerp(main,main*half3(.62,.51,.39),joinCoverage.b*.65);
     color=lerp(color,main,i.seam.y);
     nt=normalize(lerp(nt,half3(0,0,1),i.seam.y*.6));
    }
    if(i.seam.x>.001)
    {
     color=lerp(color,AdjacentTerrain(p),i.seam.x);
     nt=normalize(lerp(nt,half3(0,0,1),i.seam.x));
    }
    half4 trail=Trail(p,i.track,(1-i.seam.x)*(1-i.seam.y),noise,color,nt);
    half3 normal=normalize(i.normal),t=normalize(half3(1,0,0)-normal*normal.x),b=normalize(cross(t,normal));normal=normalize(t*nt.x+b*nt.y+normal*nt.z);
    InputData input=(InputData)0;input.positionWS=i.world;input.normalWS=normal;input.viewDirectionWS=GetWorldSpaceNormalizeViewDir(i.world);
    #if defined(_MAIN_LIGHT_SHADOWS_SCREEN)
     input.shadowCoord=i.shadow;
    #else
     input.shadowCoord=TransformWorldToShadowCoord(i.world);
    #endif
    input.bakedGI=SampleSH(normal);input.normalizedScreenSpaceUV=GetNormalizedScreenSpaceUV(i.positionCS);input.shadowMask=half4(1,1,1,1);
    SurfaceData s=(SurfaceData)0;s.albedo=color;s.specular=half3(.04,.04,.04);s.smoothness=.07*earth+dot(w,half3(.055,.10,.16));s.smoothness=lerp(s.smoothness,.27,coverage.g*.7);s.occlusion=1;s.alpha=1;s.normalTS=nt;
    half textureWeight = w.g * _Granules * (1-i.seam.x) * (1-i.seam.y);
    s.occlusion = lerp(1,grain.r,.83*textureWeight);
    s.smoothness = lerp(s.smoothness,.069+.43*(1-grain.g),textureWeight);
    s.smoothness = Sheen(s.smoothness,trail);
    half4 result=UniversalFragmentPBR(input,s);return half4(MixFog(result.rgb,i.fog),1);
   }
   ENDHLSL
  }
  UsePass "Universal Render Pipeline/Lit/ShadowCaster"
  UsePass "Universal Render Pipeline/Lit/DepthOnly"
 }
}
