Shader "RacingProject/WheelGravelRock"
{
    SubShader
    {
        Tags { "Queue"="Geometry" "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Name "GravelFaces"
            Tags { "LightMode"="UniversalForwardOnly" }
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            struct A { float4 positionOS:POSITION; float3 normalOS:NORMAL; half4 color:COLOR; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct V { float4 positionCS:SV_POSITION; half3 normalWS:TEXCOORD0; half fog:TEXCOORD1;
                half4 color:COLOR; float3 ws:TEXCOORD2; UNITY_VERTEX_OUTPUT_STEREO };
            V Vert(A x)
            {
                V o; UNITY_SETUP_INSTANCE_ID(x); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                VertexPositionInputs v=GetVertexPositionInputs(x.positionOS.xyz);
                o.positionCS=v.positionCS; o.ws=v.positionWS; o.normalWS=TransformObjectToWorldNormal(x.normalOS);
                o.color=x.color; o.fog=ComputeFogFactor(v.positionCS.z); return o;
            }
            half4 Frag(V i):SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                // Hard faceted stones, softly capped against either eye/camera, never additive.
                half reveal=saturate(i.color.a*1.9h)*smoothstep(.20,.62,distance(i.ws,GetCameraPositionWS()));
                clip(reveal-.24h);
                half3 n=normalize(i.normalWS);
                Light sun=GetMainLight();
                half3 lighting=max(SampleSH(n),half3(.09,.10,.12))+sun.color*saturate(dot(n,sun.direction))*.75h;
                return half4(MixFog(i.color.rgb*lighting,i.fog),1);
            }
            ENDHLSL
        }
    }
}
