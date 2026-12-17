Shader "Terra/Drift"
{
    Properties
    {
        _Atlas("Forms", 2D) = "white" {}
    }
    SubShader
    {
        Tags { "Queue"="AlphaTest+4" "RenderType"="TransparentCutout" "RenderPipeline"="UniversalPipeline" }
        Cull Off
        Pass
        {
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_Atlas);
            SAMPLER(sampler_Atlas);

            struct Vertex
            {
                float3 base : POSITION;
                float2 uv : TEXCOORD0;
                float3 shape : TEXCOORD1;
                float3 motion : TEXCOORD2;
                half4 color : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Surface
            {
                float4 position : SV_POSITION;
                float2 uv : TEXCOORD0;
                half3 tint : TEXCOORD1;
                half fog : TEXCOORD2;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            float2 Turn(float2 p, float angle)
            {
                float s,c;
                sincos(angle,s,c);
                return float2(p.x*c-p.y*s,p.x*s+p.y*c);
            }

            Surface Vert(Vertex v)
            {
                Surface o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float3 p = TransformObjectToWorld(v.base);
                float3 d = v.shape;
                float seed = v.motion.y;
                float time = _Time.y + seed;
                half light = 1;

                if (v.motion.x < .5)
                {
                    p.xz += float2(sin(time*.64),cos(time*.78)) * .019;
                    d.xz = Turn(d.xz,sin(time*.54)*.28);
                    p.y += .0008 * sin(time*2.7);
                }
                else if (v.motion.x < 1.5)
                {
                    float f = frac(time*(.042+.025*frac(seed*.63)));
                    p.y += (1-f)*v.motion.z;
                    p.xz += float2(.48*sin(6.6*f+seed)+.26*sin(time*1.72),.44*cos(8.7*f+seed)+.32*sin(time*1.26));
                    d.yz = Turn(d.yz,.54+.79*sin(2.6*time));
                    d.xz = Turn(d.xz,1.42*time);
                    d *= smoothstep(.01,.08,f) * (1-smoothstep(.72,.86,f));
                    light = .81 + .19*sin(2.6*time);
                }
                else
                {
                    float phase = time*(.83+.28*frac(seed*.74));
                    float flap = .54+.96*sin(time*(44+14*frac(seed*.81)) + 1.58*sin(time*2.6));
                    float side = sign(d.x);
                    d.xy = Turn(d.xy,side * flap * v.motion.z);
                    float2 path = float2(.76*sin(phase)+.19*sin(3.21*phase),.42*sin(2*phase)+.28*cos(phase*.56));
                    float2 dir = float2(.76*cos(phase)+.61*cos(3.21*phase),.84*cos(2*phase)-.157*sin(phase*.56));
                    d.yz = Turn(d.yz,sin(phase*3.1)*.39-.2);
                    d.xz = Turn(d.xz,atan2(-dir.x,dir.y));
                    p.xz += path;
                    p.y += .18*sin(phase*3)+.20*sin(phase*.73+seed)+.041*sin(time*14);
                    light = 1.29 + .24*cos(flap*2.0);
                }

                #if defined(UNITY_STEREO_INSTANCING_ENABLED) || defined(UNITY_STEREO_MULTIVIEW_ENABLED)
                    float3 eye = .5* (unity_StereoWorldSpaceCameraPos[0]+unity_StereoWorldSpaceCameraPos[1]);
                #else
                    float3 eye = GetCameraPositionWS();
                #endif
                d *= 1 - smoothstep(13,25,distance(eye,p));
                float3 w = p + d;
                o.position = TransformWorldToHClip(w);
                o.uv = v.uv;
                Light sun = GetMainLight(TransformWorldToShadowCoord(p));
                half3 ambient = max(SampleSH(half3(0,1,0)),.19h);
                o.tint = light * v.color.rgb * (ambient + .69h*sun.shadowAttenuation*sun.color*saturate(sun.direction.y+.32h));
                o.fog = ComputeFogFactor(o.position.z);
                return o;
            }

            half4 Frag(Surface i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                half4 form = SAMPLE_TEXTURE2D(_Atlas, sampler_Atlas, i.uv);
                clip(form.a - .49h);
                return half4(MixFog(form.rgb*i.tint,i.fog),1);
            }
            ENDHLSL
        }
    }
}
