Shader "RacingProject/Tutorial/CheckpointHologram"
{
    Properties
    {
        [HDR] _BaseColor ("Guide color / intensity", Color) = (0.32, 0.94, 0.62, 0.55)
        _BeamStrength ("Distant beacon", Range(0, 1)) = 0.34
        _RingStrength ("Ground ring", Range(0, 1)) = 0.85
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Name "Checkpoint"
            Tags { "LightMode"="UniversalForwardOnly" }
            Blend One One
            ZWrite Off
            ZTest LEqual
            Cull Back

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                half _BeamStrength;
                half _RingStrength;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 localPos : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                float3 centerWS : TEXCOORD2;
                float2 scaleAndFog : TEXCOORD3;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                VertexPositionInputs pos = GetVertexPositionInputs(v.positionOS.xyz);
                o.positionCS = pos.positionCS;
                o.localPos = v.positionOS.xyz;
                o.positionWS = pos.positionWS;
                o.centerWS = TransformObjectToWorld(float3(0,0,0));
                float4x4 objectToWorld = GetObjectToWorldMatrix();
                o.scaleAndFog = float2(length(float3(objectToWorld[0][1],objectToWorld[1][1],objectToWorld[2][1])), ComputeFogFactor(pos.positionCS.z));
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float2 p = i.localPos.xz;
                float r = length(p);
                float aa = max(fwidth(r) * .75, .004);
                float theta = atan2(p.y,p.x);
                half gain;
                if (i.scaleAndFog.x < .1)
                {
                    half outer = 1 - smoothstep(.016-aa,.016+aa,abs(r-.459));
                    half inner = (1 - smoothstep(.006-aa,.006+aa,abs(r-.394)))*.26;
                    half gaps = smoothstep(-.30, -.03, cos(theta*12.0));
                    half anchor = smoothstep(.779,.946,cos(theta*4.0));
                    half ticks = (1-smoothstep(.018-aa,.018+aa,abs(r-.425)))*anchor*.58;
                    half ripple = pow(saturate(.5+.5*cos(_Time.y*1.65)),2);
                    gain = (outer * gaps * (.83+.17*ripple) + inner + ticks) * _RingStrength;
                }
                else
                {
                    half h = saturate((i.localPos.y+1)*.5);
                    float3 v = normalize(GetCameraPositionWS() - i.positionWS + float3(0, 0.0001, 0));
                    float3 facing = normalize(float3(i.positionWS.x-i.centerWS.x,.0001,i.positionWS.z-i.centerWS.z));
                    half softCore = pow(saturate(dot(v, facing)),1.55);
                    half grain = .82 + .18 * cos(theta*3.0+h*3.6 - _Time.y*.76);
                    half envelopes = smoothstep(0,.06,h) * (1-smoothstep(.22,.96,h));
                    half wave = .72 + .28 * pow(saturate(.5+.5*cos(h*18.0 - _Time.y*1.4)), 4);
                    gain = softCore * grain * envelopes * wave * _BeamStrength;
                }
                half3 emission = _BaseColor.rgb * (_BaseColor.a * gain);
                // Additive particles attenuate to black in fog rather than adding the fog color to the scene.
                emission = MixFogColor(emission, half3(0,0,0), i.scaleAndFog.y);
                return half4(emission, 0);
            }
            ENDHLSL
        }
    }
}
