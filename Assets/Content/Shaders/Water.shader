// Р’РѕРґР° РѕР·РµСЂР°: РЅРµРїСЂРѕР·СЂР°С‡РЅР°СЏ С‚С‘РјРЅР°СЏ РіР»Р°РґСЊ СЃ Р±РµРіСѓС‰РµР№ СЂСЏР±СЊСЋ (СЃСѓРјРјР° СЃРёРЅСѓСЃРѕРёРґ РІ РјРёСЂРѕРІС‹С… РєРѕРѕСЂРґРёРЅР°С‚Р°С…),
// РѕС‚СЂР°Р¶РµРЅРёРµРј РЅРµР±Р° РїРѕ Р¤СЂРµРЅРµР»СЋ Рё РґР»РёРЅРЅС‹РјРё Р±Р»РёРєР°РјРё РѕС‚ Р»СѓРЅС‹, С„РѕРЅР°СЂРµР№ Рё С„Р°СЂ (РІСЃРµ РёСЃС‚РѕС‡РЅРёРєРё Forward+).
// Р СЏР±СЊ Рє РіРѕСЂРёР·РѕРЅС‚Сѓ СЃРіР»Р°Р¶РёРІР°РµС‚СЃСЏ, С‡С‚РѕР±С‹ РЅРµ СЂСЏР±РёР»Рѕ РІ VR
Shader "RacingProject/Water"
{
    Properties
    {
        [NoScaleOffset] _Bathymetry ("Static lake depth (0-5m)", 2D) = "white" {}
        [NoScaleOffset] _BankAlbedo ("Shallow-water bed", 2D) = "gray" {}
        [NoScaleOffset] [Normal] _BankNormal ("Bed normal", 2D) = "bump" {}
        [NoScaleOffset] _BankPBR ("Bed material", 2D) = "white" {}
        _LakeUv ("Lake XZ min / inverse extent", Vector) = (864,110,0.00166667,0.001)
        _DeepColor ("Deep color", Color) = (0.015, 0.035, 0.04, 1)
        _ShallowColor ("Scatter color", Color) = (0.04, 0.09, 0.08, 1)
        _WaveScale ("Wave scale", Float) = 1
        _WaveStrength ("Wave strength", Range(0, 1)) = 0.35
        _WaveSpeed ("Wave speed", Float) = 1
        _Roughness ("Reflection roughness", Range(0, 1)) = 0.06
        _Reflection ("Reflection strength", Range(0, 2)) = 1
        _SpecPower ("Highlight sharpness", Float) = 400
        _SpecStrength ("Highlight strength", Float) = 4
        _FadeDistance ("Ripple fade distance", Float) = 250
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" "RenderPipeline" = "UniversalPipeline" }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _FORWARD_PLUS
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_Bathymetry); SAMPLER(sampler_Bathymetry);
            TEXTURE2D(_BankAlbedo); SAMPLER(sampler_BankAlbedo);
            TEXTURE2D(_BankNormal); SAMPLER(sampler_BankNormal);
            TEXTURE2D(_BankPBR); SAMPLER(sampler_BankPBR);

            CBUFFER_START(UnityPerMaterial)
                float4 _LakeUv;
                half4 _DeepColor;
                half4 _ShallowColor;
                float _WaveScale;
                float _WaveStrength;
                float _WaveSpeed;
                float _Roughness;
                float _Reflection;
                float _SpecPower;
                float _SpecStrength;
                float _FadeDistance;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float fog : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                VertexPositionInputs p = GetVertexPositionInputs(v.positionOS.xyz);
                o.positionCS = p.positionCS;
                o.positionWS = p.positionWS;
                o.fog = ComputeFogFactor(p.positionCS.z);
                return o;
            }

            // Project each band onto the pixel footprint before taking its phase sample.
            // At distance/grazing angles this rejects only unresolved ripples, not the whole field.
            float2 FilteredRipples(float2 phaseP, float2 k, float2 slope, float tempo,
                                   float2 footprintX, float2 footprintY, float strength)
            {
                float phaseSpan = abs(dot(k, footprintX)) + abs(dot(k, footprintY));
                float antiAlias = 1.0 - smoothstep(0.55, 2.45, phaseSpan);
                return slope * (cos(dot(phaseP, k) - tempo) * (strength * antiAlias));
            }

            float3 WaterNormal(float2 p, float distanceFade)
            {
                float t = _Time.y * _WaveSpeed;
                p /= max(0.01, _WaveScale);

                // Two drifting, nonparallel wind fields bend fronts in different directions.
                // Nearby wave groups gain/lose energy independently instead of repeating in lines.
                float bendA = sin(dot(p, float2(.073, .027)) + .091 * t);
                float bendB = sin(dot(p, float2(-.039, .083)) - .117 * t + 1.17);
                float2 warped = p + float2(2.42 * bendA + 1.18 * bendB, 2.22 * bendB - 1.48 * bendA);
                float2 footprintX = ddx(warped);
                float2 footprintY = ddy(warped);
                float packetA = .96 + .20 * bendA + .078 * bendB;
                float packetB = .98 - .14 * bendA + .12 * bendB;

                float2 g = 0;
                g += FilteredRipples(warped, float2(0.138764224, 0.307988888), float2(0.025468436, 0.056527504), t * 0.371586228, footprintX, footprintY, packetA * lerp(0.31, 1.0, distanceFade));
                g += FilteredRipples(warped, float2(-0.445897900, 0.240683525), float2(-0.053679329, 0.028974638), t * 0.466171813, footprintX, footprintY, packetB * lerp(0.35, 1.0, distanceFade));
                g += FilteredRipples(warped, float2(0.826371760, 0.298900424), float2(0.058303326, 0.021088437), t * 0.667863054, footprintX, footprintY, packetB * lerp(0.10, 1.0, distanceFade));
                g += FilteredRipples(warped, float2(-0.683386063, -1.283893390), float2(-0.025842391, -0.048550704), t * 0.887209036, footprintX, footprintY, packetA * lerp(0.08, 1.0, distanceFade));
                g += FilteredRipples(warped, float2(1.167834989, -3.228720265), float2(0.017006804, -0.047018811), t * 1.304705146, footprintX, footprintY, packetB * distanceFade);
                g += FilteredRipples(warped, float2(-6.380806889, 2.637952632), float2(-0.036041407, 0.014900235), t * 2.071379772, footprintX, footprintY, packetA * distanceFade);
                g *= _WaveStrength;
                return normalize(float3(-g.x, 1.0, -g.y));
            }

            half3 Highlight(Light light, float3 normal, float3 view, half attenuation)
            {
                float3 h = normalize(light.direction + view);
                float spec = pow(saturate(dot(normal, h)), _SpecPower);
                return light.color * (spec * _SpecStrength * attenuation);
            }

            half4 frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float3 toEye = GetCameraPositionWS() - i.positionWS;
                float distance = length(toEye);
                float3 view = toEye / max(distance, 0.001);
                float fade = 1.0 - smoothstep(_FadeDistance * 0.22, max(1.0, _FadeDistance), distance);
                float3 normal = WaterNormal(i.positionWS.xz, fade);
                float2 lakeUV = (i.positionWS.xz - _LakeUv.xy) * _LakeUv.zw;
                half depthM = SAMPLE_TEXTURE2D(_Bathymetry, sampler_Bathymetry, lakeUV).r * 5.0h;
                half bank = 1.0h-smoothstep(0.03h,1.58h,depthM);

                // Р¤СЂРµРЅРµР»СЊ (F0 РІРѕРґС‹ 0,02): Сѓ РЅРѕРі РІРёРґРЅР° С‚С‘РјРЅР°СЏ С‚РѕР»С‰Р°, Рє РіРѕСЂРёР·РѕРЅС‚Сѓ вЂ” РѕС‚СЂР°Р¶РµРЅРёРµ РЅРµР±Р°
                float cosTheta = saturate(dot(normal, view));
                float fresnel = 0.02 + 0.98 * pow(1.0 - cosTheta, 5.0);
                half3 reflection = GlossyEnvironmentReflection(reflect(-view, normal), _Roughness, 1.0) * _Reflection;

                float4 shadowCoord = TransformWorldToShadowCoord(i.positionWS);
                Light mainLight = GetMainLight(shadowCoord);
                half shadow = mainLight.shadowAttenuation;
                half3 body = lerp(_DeepColor.rgb, _ShallowColor.rgb, (1.0h-smoothstep(0.32h,3.8h,depthM)))
                    * (mainLight.color * (0.3 + 0.7 * saturate(mainLight.direction.y)) + SampleSH(normal) * 0.6);
                float2 bedUV=(i.positionWS.xz + normal.xz * min(1.2h,depthM)*0.45h) / 2.1;
                // Compute derivatives before branching so steep shores remain stable in stereo.
                float2 bedDx=ddx(bedUV),bedDy=ddy(bedUV);
                [branch] if (bank > .004h)
                {
                    half3 stone = SAMPLE_TEXTURE2D_GRAD(_BankAlbedo,sampler_BankAlbedo,bedUV,bedDx,bedDy).rgb;
                    half3 bn = UnpackNormal(SAMPLE_TEXTURE2D_GRAD(_BankNormal,sampler_BankNormal,bedUV,bedDx,bedDy));
                    half4 pm = SAMPLE_TEXTURE2D_GRAD(_BankPBR,sampler_BankPBR,bedUV,bedDx,bedDy);
                    half3 bedN = normalize(half3(bn.x,bn.z,bn.y));
                    half3 bedLight = SampleSH(bedN)*.72h + mainLight.color *
                      (saturate(dot(bedN,mainLight.direction)) * (.34h + .66h*shadow));
                    half3 bottom=stone*bedLight*lerp(.81h,1.0h,pm.g)*lerp(1.04h,.93h,pm.a);
                    body=lerp(body,bottom,bank*.79h);
                }
                half3 color = lerp(body, reflection, fresnel);
                color += Highlight(mainLight, normal, view, shadow);

                #if defined(_ADDITIONAL_LIGHTS)
                InputData inputData = (InputData)0;
                inputData.positionWS = i.positionWS;
                inputData.normalWS = normal;
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(i.positionCS);
                uint count = GetAdditionalLightsCount();
                #if USE_FORWARD_PLUS
                for (uint lightIndex = 0; lightIndex < min(URP_FP_DIRECTIONAL_LIGHTS_COUNT, MAX_VISIBLE_LIGHTS); lightIndex++)
                {
                    Light light = GetAdditionalLight(lightIndex, i.positionWS, half4(1, 1, 1, 1));
                    color += Highlight(light, normal, view, light.distanceAttenuation * light.shadowAttenuation);
                }
                #endif
                LIGHT_LOOP_BEGIN(count)
                    Light light = GetAdditionalLight(lightIndex, i.positionWS, half4(1, 1, 1, 1));
                    // Р‘Р»РёРє С„РѕРЅР°СЂСЏ РЅР° СЂСЏР±Рё С‚СЏРЅРµС‚СЃСЏ РґРѕСЂРѕР¶РєРѕР№: РјСЏРіРєР°СЏ С‡Р°СЃС‚СЊ РїРѕС€РёСЂРµ РґРѕР±Р°РІР»СЏРµС‚СЃСЏ Рє РѕСЃС‚СЂРѕР№
                    half att = light.distanceAttenuation * light.shadowAttenuation;
                    color += Highlight(light, normal, view, att);
                    float3 h = normalize(light.direction + view);
                    color += light.color * (pow(saturate(dot(normal, h)), _SpecPower * 0.08) * 0.15 * att);
                LIGHT_LOOP_END
                #endif

                color = MixFog(color, i.fog);
                return half4(color, 1);
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes { float4 positionOS : POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; UNITY_VERTEX_OUTPUT_STEREO };

            Varyings vert(Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                return o;
            }

            half frag(Varyings i) : SV_Target
            {
                return 0;
            }
            ENDHLSL
        }
    }
}
