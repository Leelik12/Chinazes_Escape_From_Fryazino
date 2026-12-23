Shader "RacingProject/Sky/DayNightCubemap"
{
    Properties
    {
        [NoScaleOffset] _Tex ("Night sky (HDR)", Cube) = "grey" {}
        [NoScaleOffset] _DayTex ("Day sky (HDR)", Cube) = "grey" {}
        _Tint ("Tint", Color) = (.5,.5,.5,.5)
        [Gamma] _Exposure ("Exposure", Range(0,8)) = 1
        _Rotation ("Night yaw", Range(0,360)) = 0
        _DayRotation ("Day yaw", Range(-180,180)) = 0
        _DayGain ("Day HDR normalization", Range(0,1)) = .24
        _NightMix ("Night blend", Range(0,1)) = 0
    }
    SubShader
    {
        Tags { "Queue"="Background" "RenderType"="Background" "PreviewType"="Skybox" }
        Cull Off ZWrite Off
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            samplerCUBE_half _Tex, _DayTex;
            half4 _Tex_HDR, _DayTex_HDR, _Tint;
            half _Exposure, _DayGain, _NightMix;
            float _Rotation, _DayRotation;
            struct appdata { float4 vertex : POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct v2f
            {
                float4 vertex : SV_POSITION;
                float3 dayRay : TEXCOORD0;
                float3 nightRay : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };
            // Unity's legacy cubemap sky rotates the cube geometry; rotate our lookup in the opposite direction.
            float3 lookup(float3 d, float yaw)
            {
                float s,c; sincos(-yaw * (UNITY_PI/180.0),s,c);
                return float3(c*d.x-s*d.z,d.y,s*d.x+c*d.z);
            }
            v2f vert(appdata v)
            {
                v2f o; UNITY_SETUP_INSTANCE_ID(v); UNITY_INITIALIZE_OUTPUT(v2f,o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.vertex=UnityObjectToClipPos(v.vertex);
                o.dayRay=lookup(v.vertex.xyz,_DayRotation);
                o.nightRay=lookup(v.vertex.xyz,_Rotation);
                return o;
            }
            half4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                half3 day=0, night=0;
                UNITY_BRANCH if(_NightMix < 1)
                {
                    float3 d=i.dayRay;
                    // Sample just above the photographed beach whenever the camera sees the world horizon.
                    d.y *= 1.510;
                    d.y=max(d.y, .08*max(length(d.xz),.001));
                    day=DecodeHDR(texCUBE(_DayTex,d),_DayTex_HDR)*_DayGain;
                }
                UNITY_BRANCH if(_NightMix > 0) night=DecodeHDR(texCUBE(_Tex,i.nightRay),_Tex_HDR);
                half3 c=lerp(day,night,_NightMix)*_Tint.rgb*unity_ColorSpaceDouble.rgb*_Exposure;
                return half4(c,1);
            }
            ENDCG
        }
    }
    Fallback Off
}