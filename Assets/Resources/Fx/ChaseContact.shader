Shader "RacingProject/ChaseContact"
{
    Properties
    {
        _Atlas("Contact sheet", 2D) = "white" {}
        _Tile("Scale and offset", Vector) = (0.25,0.25,0,0)
        _Gain("Light", Range(0,4)) = 1
        [HideInInspector] _DstBlend("Destination blend", Float) = 10
        [HideInInspector] _Glow("Fog to black", Float) = 0
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" "IgnoreProjector"="True" }
        Pass
        {
            ZWrite Off
            Cull Off
            Blend SrcAlpha [_DstBlend]
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_Atlas); SAMPLER(sampler_Atlas);
            CBUFFER_START(UnityPerMaterial)
                float4 _Tile;
                half _Gain, _Glow, _DstBlend;
            CBUFFER_END
            struct V { float4 pos : POSITION; float2 uv : TEXCOORD0; half4 col : COLOR; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct O { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; half4 col : COLOR; half fog : TEXCOORD1; UNITY_VERTEX_OUTPUT_STEREO };
            O vert(V v)
            {
                O o = (O)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                VertexPositionInputs p = GetVertexPositionInputs(v.pos.xyz);
                o.pos = p.positionCS;
                o.uv = saturate(v.uv) * _Tile.xy + _Tile.zw;
                o.col = v.col;
                o.col.a *= saturate((-p.positionVS.z - 0.12) * 4.3);
                o.fog = ComputeFogFactor(p.positionCS.z);
                return o;
            }
            half4 frag(O i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                half4 a = SAMPLE_TEXTURE2D(_Atlas,sampler_Atlas,i.uv);
                half3 rgb = a.rgb * i.col.rgb * _Gain;
                return half4(MixFogColor(rgb, unity_FogColor.rgb*(1-_Glow),i.fog), a.a * i.col.a);
            }
            ENDHLSL
        }
    }
}
