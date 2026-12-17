Shader "Terra Drive/Level02/Mountain Ford"
{
    Properties
    {
        _FlowNormal("Ripple normals", 2D) = "bump" {}
        _Shallows("Shallows", Color) = (.30,.37,.29,1)
        _Channel("Deeper channel", Color) = (.095,.17,.135,1)
        _FlowSpeed("Current (metres per second)", Range(0,1.5)) = .62
        _NormalStrength("Ripple strength", Range(0,1)) = .25
        [NoScaleOffset] _Woods("Banks", CubeArray) = "" {}
        _Depth("Bank distance", Float) = 0
        _StandingWater("Standing water look", Range(0,1)) = 0
        _ReflectionTint("Reflection tint", Color) = (1,1,1,1)
        _ReflectionStrength("Reflection amount", Range(0,1)) = 1
        _WakeTint("Ripple and crest tint", Color) = (.83,.91,.82,1)
        [HideInInspector] _RainImpactStrength("Local rain impacts", Range(0,1)) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Transparent" "Queue"="Transparent-8" }
        Pass
        {
            Name "Ford water"
            Tags { "LightMode"="UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Back

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #pragma multi_compile_fog
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURECUBE_ARRAY(_Woods);
            SAMPLER(sampler_Woods);
            TEXTURE2D(_FlowNormal);
            SAMPLER(sampler_FlowNormal);
            CBUFFER_START(UnityPerMaterial)
                half4 _Shallows, _Channel;
                float _FlowSpeed, _Depth;
                half _NormalStrength;
                half4 _ReflectionTint, _WakeTint;
                half _ReflectionStrength, _StandingWater;
                half _RainImpactStrength;
            CBUFFER_END
            float4 _FordWakes[12];
            float _FordWakeStrength[12];

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 channelUV : TEXCOORD0;
                float4 bank : TEXCOORD2;
                half4 mask : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float2 channelUV : TEXCOORD1;
                half fog : TEXCOORD2;
                float4 shadow : TEXCOORD3;
                float4 bank : TEXCOORD4;
                half4 mask : COLOR;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                VertexPositionInputs position = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = position.positionCS;
                output.positionWS = position.positionWS;
                output.channelUV = input.channelUV;
                output.fog = ComputeFogFactor(position.positionCS.z);
                output.shadow = GetShadowCoord(position);
                output.bank = input.bank;
                output.mask = input.mask;
                return output;
            }

            half2 RainImpacts(float3 positionWS)
            {
                float2 uv = positionWS.xz * 3.6;
                uv.x += frac(floor(uv.y) * .5);
                float2 cell = floor(uv);
                float3 random = frac(cell.xyx * float3(.1031, .11369, .13787));
                random += dot(random, random.yzx + 19.19);
                random = frac((random.xxy + random.yzz) * random.zyx);
                float age = saturate(frac(_Time.y * (.80 + .64 * random.z) + random.y) / .68);
                float2 offset = frac(uv) - lerp(.23, .77, random.xy);
                float radius = length(offset);
                float wave = radius - (.022 + lerp(.11, .19, random.z) * age);
                float aa = min(.024, max(.004, fwidth(radius)));
                float crest = 1.0 - smoothstep(.006, .009 + aa, abs(wave));
                float fade = (1 - age) * smoothstep(0, .09, age);
                float facing = saturate(.52 + .48 * dot(offset / max(radius, .001), float2(.86, .51)));
                float impact = (1.0 - smoothstep(.022, .070, radius)) * (1 - smoothstep(0, .13, age));
                return half2(crest * fade * facing, impact) * step(.15, random.x);
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                half depth = input.mask.r;
                half rockWake = input.mask.g;
                half wet = smoothstep(.008, .16, depth);
                float2 moving = input.channelUV - float2(0, _Time.y * _FlowSpeed);
                float2 aUv = moving * float2(1.53, 1.09);
                float2 bUv = float2(dot(moving,float2(.84,-.57)),dot(moving,float2(.57,.84))) * 2.08
                    + float2(.19, _Time.y * _FlowSpeed * .18);
                half3 a = UnpackNormalScale(SAMPLE_TEXTURE2D(_FlowNormal, sampler_FlowNormal, aUv), _NormalStrength);
                half3 b = UnpackNormalScale(SAMPLE_TEXTURE2D(_FlowNormal, sampler_FlowNormal, bUv), _NormalStrength * .65);
                half ripple = 0;
                [loop] for (int i = 0; i < 12; ++i)
                {
                    float4 wake = _FordWakes[i];
                    if (_FordWakeStrength[i] > .001)
                    {
                        float distanceToWave = abs(length(input.positionWS.xz - wake.xy) - wake.z);
                        ripple += _FordWakeStrength[i] * (1 - smoothstep(.025, .135 + .06 * wake.w, distanceToWave));
                    }
                }
                half2 rain = 0;
                if (_RainImpactStrength > .001)
                {
                    float distanceToViewer = distance(_WorldSpaceCameraPos, input.positionWS);
                    if (distanceToViewer < 19)
                        rain = RainImpacts(input.positionWS) * _RainImpactStrength
                            * (1 - smoothstep(9, 19, distanceToViewer));
                }
                half currentCrests = smoothstep(.57h,.94h,.42h + 2.1h * a.x - 1.4h * b.y);
                half phase = .5h + .5h * sin(input.channelUV.y * 15.4 + b.x * 12 - _Time.y * 7);
                half riffle = saturate(rockWake * phase * (.26h + currentCrests * .74h));
                half3 normalOS = normalize(half3(a.x + b.x + ripple * .28 + rain.x * .13, 1,
                    a.y + b.y + riffle * .28 - rain.x * .10));
                half3 normal = TransformObjectToWorldNormal(normalOS);
                half3 view = GetWorldSpaceNormalizeViewDir(input.positionWS);
                half fresnel = pow(1 - saturate(dot(normal, view)), 3.7);
                #if defined(_MAIN_LIGHT_SHADOWS_SCREEN)
                    Light sun = GetMainLight(input.shadow);
                #else
                    Light sun = GetMainLight(TransformWorldToShadowCoord(input.positionWS));
                #endif
                half3 ray = reflect(-view, normal);
                half3 reflection = GlossyEnvironmentReflection(ray, .22, 1);
                half grey = dot(reflection, half3(.2126, .7152, .0722));
                reflection = lerp(reflection, grey * half3(.92, .96, .86), .8);
                half3 transmission = lerp(_Shallows.rgb, _Channel.rgb, smoothstep(.11, .8, depth));
                half3 color = transmission * (SampleSH(normal) + .19h + sun.color * .32h * sun.shadowAttenuation);
                half reflectionAmount = lerp(.09h + fresnel * .57h,
                    (.16h + fresnel * .68h) * _ReflectionStrength, _StandingWater);
                if (_Depth > 0)
                {
                    float3 offset = input.positionWS - input.bank.xyz;
                    float reach = _Depth + 0.41 * length(offset.xz);
                    float3 lookup = ray * reach + offset;
                    lookup.y = max(0.055 * reach, lookup.y);
                    half detail = 0.38h + 0.7h * (1 - fresnel) + saturate(rain.x + ripple);
                    reflection = SAMPLE_TEXTURECUBE_ARRAY_LOD(_Woods, sampler_Woods, lookup, input.bank.w, detail).rgb;
                    reflection *= 1.28h;
                    reflectionAmount = saturate((.27h + fresnel * .86h) * _ReflectionStrength);
                }
                color = lerp(color, reflection * lerp(half3(1,1,1), _ReflectionTint.rgb, _StandingWater), reflectionAmount);
                half glint = pow(saturate(dot(normal, SafeNormalize(view + sun.direction))), 96)
                    * lerp(.10h, .40h, sun.shadowAttenuation);
                color += sun.color * glint + (currentCrests * .037h + riffle * .13h + ripple * .23h)
                    * lerp(half3(.83,.91,.82), _WakeTint.rgb, _StandingWater);
                color += (rain.x * .035h + rain.y * .075h) * _WakeTint.rgb;
                half alpha = wet * saturate(lerp(.20h, .82h, depth) + fresnel * .25h + riffle * .16h + ripple * .23h
                    + rain.x * .065h);
                half standingAlpha = wet * saturate(.57h + depth * .51h + fresnel * .24h + ripple * .15h + rain.x * .065h);
                alpha = lerp(alpha, standingAlpha, _StandingWater);
                return half4(MixFog(color, input.fog), alpha);
            }
            ENDHLSL
        }
    }
}
