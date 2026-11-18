Shader "Terra Drive/Level02/Shallow Stream"
{
 Properties
 {
  _FlowNormal("Existing stream normal",2D)="bump"{}
  _WaterColor("Water tint",Color)=(.36,.49,.50,.95)
  _FlowSpeed("Flow speed",Range(0,.8))=.19
  _RippleStrength("Ripple strength",Range(0,.5))=.065
  _FlowScale("Ripple scale",Float)=.85
  _SkyReflection("Reflection strength",Range(0,1))=.58
 }
 SubShader
 {
  Tags {"RenderPipeline"="UniversalPipeline" "RenderType"="Transparent" "Queue"="Transparent-10"}
  Pass
  {
   Tags {"LightMode"="UniversalForward"} Blend SrcAlpha OneMinusSrcAlpha ZWrite Off Cull Back
   HLSLPROGRAM
   #pragma target 3.0
   #pragma vertex Vert
   #pragma fragment Frag
   #pragma multi_compile_instancing
   #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
   #pragma multi_compile_fog
   #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
   #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
   #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
   TEXTURE2D(_FlowNormal);SAMPLER(sampler_FlowNormal);
   CBUFFER_START(UnityPerMaterial)
    half4 _WaterColor;float _FlowSpeed,_FlowScale;half _RippleStrength,_SkyReflection;
   CBUFFER_END
   struct A{float4 positionOS:POSITION;float2 uv:TEXCOORD0;half4 color:COLOR;UNITY_VERTEX_INPUT_INSTANCE_ID};
   struct V{float4 positionCS:SV_POSITION;float3 world:TEXCOORD0;float2 uv:TEXCOORD1;half depth:TEXCOORD2;half fog:TEXCOORD3;UNITY_VERTEX_OUTPUT_STEREO};
   V Vert(A a){V o=(V)0;UNITY_SETUP_INSTANCE_ID(a);UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);VertexPositionInputs p=GetVertexPositionInputs(a.positionOS.xyz);o.positionCS=p.positionCS;o.world=p.positionWS;o.uv=a.uv;o.depth=a.color.a;o.fog=ComputeFogFactor(p.positionCS.z);return o;}
   half4 Frag(V i):SV_Target
   {
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
    float2 uv=i.uv*_FlowScale-float2(0,_Time.y*_FlowSpeed);
    half3 a=UnpackNormalScale(SAMPLE_TEXTURE2D(_FlowNormal,sampler_FlowNormal,uv),_RippleStrength);
    half3 b=UnpackNormalScale(SAMPLE_TEXTURE2D(_FlowNormal,sampler_FlowNormal,uv*.61+float2(.37,-_Time.y*_FlowSpeed*.23)),_RippleStrength*.55);
    half3 n=normalize(half3(a.x+b.x,1,a.y+b.y));half3 view=GetWorldSpaceNormalizeViewDir(i.world);half fresnel=pow(1-saturate(dot(n,view)),4);
    Light sun=GetMainLight(TransformWorldToShadowCoord(i.world));half3 reflection=GlossyEnvironmentReflection(reflect(-view,n),.19,1);
    half glint=pow(saturate(dot(n,SafeNormalize(view+sun.direction))),72)*sun.shadowAttenuation;
    half deep=saturate(i.depth);
    half3 color=_WaterColor.rgb*(SampleSH(n)+sun.color*.34*sun.shadowAttenuation)*lerp(1.15,.65,deep);
    half luminance=dot(reflection,half3(.2126,.7152,.0722));
    color=lerp(color,lerp(reflection,luminance*half3(.85,.80,.69),.72),_SkyReflection*(.16+fresnel*.65));
    color+=sun.color*glint*.10;
    half streak=pow(saturate(a.x*4+b.y*3),4)*.022*deep;
    color+=streak;half alpha=smoothstep(0,.17,deep)*lerp(.34,.77,deep) + fresnel*.08*smoothstep(0,.20,deep);
    return half4(MixFog(color,i.fog),alpha*_WaterColor.a);
   }
   ENDHLSL
  }
 }
}
