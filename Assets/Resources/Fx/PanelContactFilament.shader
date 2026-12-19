Shader "RacingProject/PanelContactFilament"
{
    SubShader
    {
        Tags { "Queue"="Transparent+15" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Cull Off ZWrite Off Blend One One
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes { float4 positionOS : POSITION; half4 color : COLOR; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half4 color : COLOR;
                float2 uv : TEXCOORD0;
                half fog : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                VertexPositionInputs pos = GetVertexPositionInputs(v.positionOS.xyz);
                o.positionCS = pos.positionCS;
                o.uv = v.uv;
                o.color = v.color;
                // The filament vanishes before it reaches either eye in a tight cockpit/VR view.
                o.color.a *= smoothstep(0.22, 0.70, -pos.positionVS.z);
                o.fog = ComputeFogFactor(pos.positionCS.z);
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float longitudinal = i.uv.y;
                float across = abs(i.uv.x * 2.0 - 1.0);
                float pointy = smoothstep(0.0, 0.30, longitudinal) * (1.0 - smoothstep(0.73, 1.0, longitudinal));
                float core = exp2(-15.0 * across * across) * saturate(1.0 - across);
                float soft = 0.20 * (1.0 - smoothstep(0.16, 1.0, across));
                half3 hot = i.color.rgb * (0.68 + 1.2 * core);
                hot = lerp(hot, half3(2.15, 1.55, 0.86), core * 0.31);
                return half4(MixFogColor(hot * (core + soft) * pointy * i.color.a, half3(0,0,0), i.fog), 0);
            }
            ENDHLSL
        }
    }
}
