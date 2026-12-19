Shader "RacingProject/StreetResponse"
{
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Cull Off ZWrite Off Blend One OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            struct A { float4 p:POSITION; float2 uv:TEXCOORD0; half4 c:COLOR; float kind:TEXCOORD1; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct V { float4 p:SV_POSITION; float2 uv:TEXCOORD0; half4 c:COLOR; float kind:TEXCOORD1; half fog:TEXCOORD2; UNITY_VERTEX_OUTPUT_STEREO };
            V Vert(A x)
            {
                V o; UNITY_SETUP_INSTANCE_ID(x); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.p=TransformObjectToHClip(x.p.xyz); o.uv=x.uv*2-1; o.c=x.c; o.kind=x.kind; o.fog=ComputeFogFactor(o.p.z); return o;
            }
            half4 Frag(V i):SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float2 q=i.uv;
                float alpha, detail;
                if(i.kind<.5)
                {
                    float tip=pow(saturate(1-q.y*q.y),.82);
                    float curve=q.x + .13 * (1 - q.y*q.y) * q.y;
                    float teeth=.90+.10*cos(43*q.y+.7*q.x);
                    alpha=smoothstep(-.05,.085,tip*teeth-abs(curve));
                    float vein=exp2(-34*abs(curve))*.36;
                    float ribs=exp2(-7*abs(sin(q.y*32+abs(curve)*15)))*.12;
                    detail=.72+vein+ribs+.10*q.y;
                }
                else
                {
                    float edgeFalloff=saturate(1-abs(q.x)), tail=saturate(1-abs(q.y));
                    alpha=edgeFalloff*edgeFalloff*tail*tail;
                    detail=1.36 + .42*tail;
                }
                half vis=1;
                #if defined(FOG_LINEAR) || defined(FOG_EXP) || defined(FOG_EXP2)
                    vis=ComputeFogIntensity(i.fog);
                #endif
                alpha*=i.c.a*vis;
                return half4(i.c.rgb*detail*alpha, alpha*(i.kind<.5 ? 1 : .16));
            }
            ENDHLSL
        }
    }
}
