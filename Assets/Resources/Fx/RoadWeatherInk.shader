// Small world-space marks, rain streaks and a sky filament. No scene-color grab or depth prepass.
Shader "RacingProject/WeatherInk"
{
    Properties
    {
        _Mode ("Surface 0 / droplet 1 / sky 2", Float) = 0
        [HideInInspector] _ShelterFlow ("Local upstream flow", Vector) = (0,0,0,0)
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            ZWrite Off Cull Off Blend SrcAlpha One
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float _Mode;
                float4x4 _ShelterWorldToBox;
                float4 _ShelterFlow;
            CBUFFER_END
            struct A { float4 p : POSITION; float2 uv : TEXCOORD0; half4 c : COLOR; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct V { float4 p : SV_POSITION; float2 uv : TEXCOORD0; half4 c : COLOR; half fog : TEXCOORD1; float3 wp : TEXCOORD2; UNITY_VERTEX_OUTPUT_STEREO };
            V Vert(A x)
            {
                V o; UNITY_SETUP_INSTANCE_ID(x); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                VertexPositionInputs v = GetVertexPositionInputs(x.p.xyz);
                o.p=v.positionCS; o.wp=v.positionWS; o.uv=x.uv; o.c=x.c;
                o.fog=ComputeFogFactor(o.p.z); return o;
            }
            half4 Frag(V i):SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float2 q=i.uv*2-1;
                float alpha;
                if (_Mode < .5)
                {
                    float d=length(q);
                    float w=max(.035,min(fwidth(d)*1.25,.16));
                    float r=1-smoothstep(.02,.02+w,abs(d-.74));
                    float echo=(1-smoothstep(.02,.02+w,abs(d-.46)))*.32;
                    // The two arcs have specular breaks rather than white outlined circles.
                    float shine=saturate(.12+.88*abs(dot(q / max(d,.001),float2(.45,.893))));
                    alpha=(r+echo)*shine*shine;
                }
                else if (_Mode < 1.5)
                {
                    float body=saturate(1-q.x*q.x*1.1);
                    float edge=saturate((1-abs(q.y))*4);
                    float glint=exp2(-17*(q.y+.32)*(q.y+.32));
                    alpha=body*body*edge*(.23+.77*glint);
                    // No rain over the driver's face / either eye if drops pass through the cabin.
                    alpha*=smoothstep(2.8,5.2,distance(i.wp,GetCameraPositionWS()));
                    if (_ShelterFlow.w > .5)
                    {
                        float3 p=mul(_ShelterWorldToBox,float4(i.wp,1)).xyz;
                        // If tracing against gravity/wind meets the slab, this droplet never arrived.
                        // Near the windward edge its path can come around the roof instead.
                        float rise=max(0,-1-p.y)/max(.001,_ShelterFlow.y);
                        float2 upstream=p.xz+_ShelterFlow.xz*rise;
                        float lateral=max(abs(upstream.x),abs(upstream.y));
                        float slab=smoothstep(-1.28,-1.03,p.y)*(1-smoothstep(1,1.08,p.y));
                        float covered=1-smoothstep(.86,1.05,lateral);
                        alpha*=1-covered*max(slab,1-smoothstep(-1.16,-.98,p.y));
                    }
                }
                else
                {
                    float crossSection=saturate(1-abs(q.y));
                    alpha=crossSection*crossSection;
                }
                half fog=1;
                #if defined(FOG_LINEAR) || defined(FOG_EXP) || defined(FOG_EXP2)
                    fog=ComputeFogIntensity(i.fog);
                #endif
                return half4(i.c.rgb, saturate(alpha*i.c.a)*(_Mode>1.5?lerp(.45,1.0,fog):fog));
            }
            ENDHLSL
        }
    }
}
