// Artist-baked flame/smoke extinction. One soft pass per existing emitter; no GrabPass or extra light.
Shader "RacingProject/CityFireInk"
{
    Properties { _MainTex("Atlas",2D)="white"{} _Heat("Flame",Float)=0 _Night("Night",Range(0,1))=0 _Far("Skyline",Float)=0 _Dust("Interior Dust",Float)=0 }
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
            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST; half _Heat; half _Night; half _Far; half _Dust;
            CBUFFER_END
            struct A {float4 p:POSITION;float2 uv:TEXCOORD0;half4 color:COLOR;UNITY_VERTEX_INPUT_INSTANCE_ID};
            struct V {float4 p:SV_POSITION;float2 uv:TEXCOORD0;half4 color:COLOR;half fog:TEXCOORD1;UNITY_VERTEX_OUTPUT_STEREO};
            V Vert(A x)
            {
                V o;UNITY_SETUP_INSTANCE_ID(x);UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.p=TransformObjectToHClip(x.p.xyz);o.uv=x.uv;o.color=x.color;o.fog=ComputeFogFactor(o.p.z);return o;
            }
            half4 Frag(V i):SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                half4 t=SAMPLE_TEXTURE2D(_MainTex,sampler_MainTex,i.uv);
                half a=t.a*i.color.a; half vis=1;
                #if defined(FOG_LINEAR) || defined(FOG_EXP) || defined(FOG_EXP2)
                    vis=ComputeFogIntensity(i.fog);
                #endif
                if(_Dust>.5h)
                {
                    half3 plaster=lerp(half3(.24,.18,.12),half3(.64,.52,.36),saturate(t.r*1.35h));
                    a*=.52h;
                    return half4(plaster*a,a);
                }
                if(_Heat>.5h)
                {
                    half3 e=t.rgb*lerp(half3(1,.85,.67),i.color.rgb,.18)*lerp(2.15h,1.65h,_Night);
                    a*=lerp(vis,max(vis,.28h),_Far);
                    return half4(e*a,.42h*a);
                }
                half lit=lerp(.57h,.21h,_Night);
                half3 smoke=t.rgb*lit*lerp(half3(1,1,1),i.color.rgb,.13h);
                a*=.68h*vis;
                return half4(smoke*a,a);
            }
            ENDHLSL
        }
    }
}
