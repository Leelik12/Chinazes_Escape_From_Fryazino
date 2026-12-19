// Rail-head reflection, rolling water haze and reflection on the physical windscreen.
Shader "RacingProject/RailAtmosphere"
{
    Properties
    {
        _Mode ("Rail / mist / glass", Float) = 0
        _Wash ("Glass wash", Vector) = (0,0,0,0)
    }
    SubShader
    {
        Tags { "Queue"="Transparent+15" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            ZWrite Off ZTest LEqual Cull Off Blend One OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float4 _Wash;
                float _Mode;
            CBUFFER_END
            struct A { float4 p : POSITION; float2 uv : TEXCOORD0; half4 c : COLOR; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct V { float4 p : SV_POSITION; float2 uv : TEXCOORD0; half4 c : COLOR; half fog : TEXCOORD1; float3 wp : TEXCOORD2; UNITY_VERTEX_OUTPUT_STEREO };
            V Vert(A x)
            {
                V o; UNITY_SETUP_INSTANCE_ID(x); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                VertexPositionInputs v = GetVertexPositionInputs(x.p.xyz);
                o.p=v.positionCS; o.wp=v.positionWS; o.uv=x.uv; o.c=x.c; o.fog=ComputeFogFactor(o.p.z); return o;
            }
            half4 Frag(V i):SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float2 q=i.uv*2-1;
                half fog=1;
                #if defined(FOG_LINEAR) || defined(FOG_EXP) || defined(FOG_EXP2)
                    fog=ComputeFogIntensity(i.fog);
                #endif
                if (_Mode < .5)
                {
                    float edge=saturate((1-abs(q.x))*3);
                    float falloff=saturate((1-abs(q.y))*1.65);
                    float filament=.66+.34*exp2(-22*(q.x-.16)*(q.x-.16));
                    return half4(i.c.rgb*i.c.a*edge*falloff*filament*fog,0);
                }
                if (_Mode < 1.5)
                {
                    float core=saturate(1-dot(q,q));
                    float eddies=.72+.20*sin(q.x*13-q.y*6)+.08*cos(dot(q,float2(8,16)));
                    half a=i.c.a*core*core*eddies*fog*smoothstep(2.4,6,distance(i.wp,GetCameraPositionWS()));
                    return half4(i.c.rgb*a,a);
                }
                // Concentrate the broad reflection below the driver's sightline. Never fills the eye buffer.
                float glass=saturate((1-abs(q.x))*5)*saturate((1-abs(q.y))*6);
                float offset=q.x-_Wash.x*.69;
                float spread=exp2(-3.8*offset*offset);
                float streak=exp2(-17*(q.y+.57)*(q.y+.57));
                float bounce=exp2(-8*(q.y+.40)*(q.y+.40));
                half3 tint=lerp(half3(.59,.79,1.0),half3(1,.70,.38),_Wash.z);
                return half4(tint*_Wash.y*glass*(.62*streak+.38*bounce)*spread,0);
            }
            ENDHLSL
        }
    }
}
