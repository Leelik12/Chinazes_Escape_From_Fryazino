Shader "RacingProject/Environment/StandingWaterDecal"
{
    Properties
    {
        [NoScaleOffset] _WetMask ("Wet edge / standing water / roughness", 2D) = "black" {}
        _WetOpacity ("Edge opacity", Range(0,1)) = 0.26
        _PuddleOpacity ("Body opacity", Range(0,1)) = 0.42
        _Reflection ("Sky reflection", Range(0,2)) = 0.78
        _Ripple ("Water ripple", Range(0,.15)) = 0.045
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent-4" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Name "StandingWater"
            Tags { "LightMode"="UniversalForwardOnly" }
            Blend One OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Back
            Offset -1, -1

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_WetMask);
            SAMPLER(sampler_WetMask);

            CBUFFER_START(UnityPerMaterial)
                half _WetOpacity, _PuddleOpacity, _Reflection, _Ripple;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 ws : TEXCOORD1;
                float fog : TEXCOORD2;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                VertexPositionInputs p = GetVertexPositionInputs(v.positionOS.xyz);
                o.positionCS=p.positionCS;
                o.ws=p.positionWS;
                o.uv=v.uv;
                o.fog=ComputeFogFactor(p.positionCS.z);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                half3 mask = SAMPLE_TEXTURE2D(_WetMask,sampler_WetMask,i.uv).rgb;
                half wet=mask.r, water=mask.g;
                float2 pos=i.ws.xz;
                float footprint=max(fwidth(pos.x),fwidth(pos.y));
                float2 grad=float2(.68,.32)*cos(dot(pos,float2(8.1,4.7))-_Time.y*.76)
                          +float2(-.28,.6)*cos(dot(pos,float2(-13.7,9.3))-_Time.y*1.23);
                grad*=(_Ripple*(1-smoothstep(.03,.25,footprint))*water);
                float3 n=normalize(float3(grad.x,1,grad.y));
                float3 v=GetWorldSpaceNormalizeViewDir(i.ws);
                float vd=saturate(dot(n,v));
                float t=1-vd;
                float tt=t*t;
                half fresnel=.0204h+.9796h*tt*tt*t;
                half3 sky=GlossyEnvironmentReflection(reflect(-v,n),lerp(.24h,.092h,mask.b),1.0h);
                // Water pigment is cool and almost neutral. The outer wet layer contributes no beige/opaque fill.
                half a=saturate(wet*_WetOpacity+water*(_PuddleOpacity+fresnel*.14h));
                half3 body=half3(.033,.039,.043)*a*water;
                half3 reflected=clamp(sky,half3(0,0,0),half3(4,4,4))*((fresnel*.95h+.025h)*water*_Reflection);
                half fogFactor=ComputeFogIntensity(i.fog);
                // At the outer shoreline alpha=0 and RGB=0 exactly. Transparent premultiplied composition.
                return half4((body+reflected)*fogFactor, a*fogFactor);
            }
            ENDHLSL
        }
    }
}
