// Wheel water film and millimetre glass beads; world space only, no scene-color sampling.
Shader "RacingProject/WheelWaterFilm"
{
    Properties { _Glass ("Glass bead mode", Float) = 0 }
    SubShader
    {
        Tags { "Queue"="Transparent+4" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Name "WaterGlints"
            Tags { "LightMode"="UniversalForwardOnly" }
            Blend One One
            Cull Off ZWrite Off ZTest LEqual Offset -1, -1
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float _Glass;
            CBUFFER_END
            struct A { float4 positionOS:POSITION; float3 normalOS:NORMAL; float2 uv:TEXCOORD0; half4 color:COLOR; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct V { float4 positionCS:SV_POSITION; float3 positionWS:TEXCOORD0; half3 normalWS:TEXCOORD1;
                float2 uv:TEXCOORD2; half fog:TEXCOORD3; half4 color:COLOR; UNITY_VERTEX_OUTPUT_STEREO };

            V Vert(A x)
            {
                V o; UNITY_SETUP_INSTANCE_ID(x); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                VertexPositionInputs v=GetVertexPositionInputs(x.positionOS.xyz);
                o.positionCS=v.positionCS; o.positionWS=v.positionWS; o.normalWS=TransformObjectToWorldNormal(x.normalOS);
                o.uv=x.uv*2-1; o.color=x.color; o.fog=ComputeFogFactor(v.positionCS.z); return o;
            }

            half4 Frag(V i):SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float2 q=i.uv;
                float3 n=normalize(i.normalWS);
                float3 v=GetWorldSpaceNormalizeViewDir(i.positionWS);
                float fresnel=1-abs(dot(n,v)); fresnel*=fresnel;
                half fog=1;
                #if defined(FOG_LINEAR) || defined(FOG_EXP) || defined(FOG_EXP2)
                    fog=ComputeFogIntensity(i.fog);
                #endif
                if (_Glass>.5)
                {
                    float d=length(q*float2(1.0,1.02+.14*q.y));
                    float arc=smoothstep(.57,.72,d)*(1-smoothstep(.80,.98,d));
                    float glint=exp2(-27*dot(q-float2(-.20,.34),q-float2(-.20,.34)));
                    float bottom=exp2(-26*dot(q-float2(.36,-.37),q-float2(.36,-.37)));
                    return half4(i.color.rgb*i.color.a*fog*(arc*(.10+.32*fresnel)+glint*.92+bottom*.33),0);
                }
                float edge=saturate((1-abs(q.x))*3.8)*saturate((1-abs(q.y))*1.7);
                float grooves=lerp(.54,1,smoothstep(.16,.86,abs(q.x+sin(q.y*13)*.11)));
                float stipple=lerp(.38,1,smoothstep(.08,.84,sin(q.y*14.5+abs(q.x)*5)*.5+.5));
                n=normalize(n+float3(sin(i.positionWS.z*26)*.013,0,cos(i.positionWS.x*31)*.014));
                half3 reflection=min(GlossyEnvironmentReflection(reflect(-v,n),.22h,1.0h), (half3)2);
                // Sky/specular term changes with viewpoint; street tint keeps a quiet read at night.
                half3 light=reflection*(.12+.55*fresnel)+i.color.rgb*(.056+.18*fresnel);
                return half4(light*i.color.a*fog*edge*edge*grooves*stipple,0);
            }
            ENDHLSL
        }
    }
}
