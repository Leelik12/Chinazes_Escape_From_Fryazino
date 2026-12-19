Shader "RacingProject/PursuitCue"
{
    Properties
    {
        [HideInInspector] _CueMode ("Mode", Float) = 0
        [HideInInspector] _Src ("Source blend", Float) = 5
        [HideInInspector] _Dst ("Destination blend", Float) = 1
        [HideInInspector] _CueTint ("Cue tint", Color) = (1,1,1,1)
        [HideInInspector] _Glint0 ("Glint 0", Vector) = (0,0,0,0)
        [HideInInspector] _Glint1 ("Glint 1", Vector) = (0,0,0,0)
        [HideInInspector] _Glint2 ("Glint 2", Vector) = (0,0,0,0)
        [HideInInspector] _Glint3 ("Glint 3", Vector) = (0,0,0,0)
    }
    SubShader
    {
        Tags { "Queue"="Transparent+3" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Name "PursuitCue"
            Tags { "LightMode"="SRPDefaultUnlit" }
            Cull Off
            ZTest LEqual
            ZWrite Off
            Blend [_Src] [_Dst]

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float4 _CueTint;
                float4 _Glint0;
                float4 _Glint1;
                float4 _Glint2;
                float4 _Glint3;
                float _CueMode;
            CBUFFER_END

            struct Attributes
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionCS = TransformObjectToHClip(v.vertex.xyz);
                o.uv = v.uv;
                return o;
            }

            float SoftBox(float2 at, float2 size, float edge)
            {
                return 1.0 - smoothstep(0.0, edge, length(max(0.0,abs(at)-size)));
            }

            float2 Lens(float2 uv, float4 lamp)
            {
                float2 delta=(uv-lamp.xy)/max(.016,lamp.w);
                delta.y *= 1.38;
                float r=dot(delta,delta);
                float body=exp2(-r*1.52);
                float halo=exp2(-r*.16);
                float wick=exp2(-abs(delta.x)*2.1-abs(delta.y)*17.0);
                return lamp.z*float2(body+wick*.17, halo);
            }

            half4 Frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float2 p=(i.uv-.5)*2;
                if (_CueMode < .5)
                {
                    float lens=saturate(1.0-dot(p*float2(.99,1.04),p*float2(.99,1.04)));
                    float lensEdges=smoothstep(.02,.38,lens);
                    float cutoff=smoothstep(-1.04,-.73,p.y)*(1.0-smoothstep(.08+.17*p.x,.94+.08*p.x,p.y));
                    float pair=exp2(-2.01*pow(abs(p.x)-.27,2)-.82*pow(p.y+.1,2));
                    return half4(_CueTint.rgb,_CueTint.a*lensEdges*cutoff*pair);
                }
                if (_CueMode < 1.5)
                {
                    float bonnet=SoftBox(float2(p.x,p.y+.25),float2(.61,.21),.16);
                    float cabin=SoftBox(float2(p.x*1.38+.10*p.y,p.y-.15),float2(.48,.16),.15);
                    float lower=SoftBox(float2(abs(p.x)-.51,p.y+.52),float2(.13,.14),.12);
                    float edge=1.0-smoothstep(.73,1.0,max(abs(p.x),abs(p.y)));
                    return half4(lerp(float3(1.0,1.0,1.0),_CueTint.rgb,saturate(max(max(bonnet*.82,cabin),lower*.70))*_CueTint.a*edge),1);
                }

                float frame=SoftBox(p*float2(1.0,1.10),float2(.72,.65),.23);
                float2 a=Lens(i.uv,_Glint0)+Lens(i.uv,_Glint1);
                float2 b=Lens(i.uv,_Glint2)+Lens(i.uv,_Glint3);
                float shimmer = 1.0+.035*sin(49.0*i.uv.x+17.0*i.uv.y)+.035*sin(115.0*i.uv.y);
                float3 glass=float3(.024,.033,.040)+(a.x*float3(2.02,1.58,1.10)+b.x*float3(1.33,1.37,1.41))*shimmer+
                    (a.y*float3(.26,.17,.10)+b.y*float3(.14,.16,.17))*.70;
                return half4(glass,frame*saturate(.49*(a.y+b.y)+.31*(a.x+b.x)));
            }
            ENDHLSL
        }
    }
    FallBack Off
}
