Shader "RacingProject/VehiclePaintScuff"
{
    SubShader
    {
        Tags { "Queue"="Transparent-50" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Name "Paint damage overlay"
            Tags { "LightMode"="SRPDefaultUnlit" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Back
            Offset -1, -1

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4x4 _CarWorldToLocal;
                float4 _PanelScuffs[12];
                float _PanelScuffCount;
            CBUFFER_END

            struct Attributes { float3 position : POSITION; float3 normal : NORMAL; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings
            {
                float4 position : SV_POSITION;
                float3 localPosition : TEXCOORD0;
                half3 normal : TEXCOORD1;
                half3 localNormal : TEXCOORD2;
                half fog : TEXCOORD3;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                VertexPositionInputs pos = GetVertexPositionInputs(v.position);
                o.position = pos.positionCS;
                o.localPosition = mul(_CarWorldToLocal, float4(pos.positionWS, 1)).xyz;
                o.normal = TransformObjectToWorldNormal(v.normal);
                o.localNormal = normalize(mul((float3x3)_CarWorldToLocal, o.normal));
                o.fog = ComputeFogFactor(pos.positionCS.z);
                return o;
            }

            // In a scuff the rough mud transfer is wider than the interrupted bright primer/metal lines.
            // Small longitudinal value-noise cuts holes rather than rendering a flat marker stripe.
            float Hash(float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453); }
            float Noise(float2 p)
            {
                float2 i = floor(p), f = frac(p);
                f = f * f * (3 - 2 * f);
                return lerp(lerp(Hash(i), Hash(i + float2(1,0)), f.x),
                            lerp(Hash(i + float2(0,1)), Hash(i + 1), f.x), f.y);
            }

            half4 Frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float best = 0, metal = 0, barePrimer = 0;
                [loop] for (int n = 0; n < (int)_PanelScuffCount; ++n)
                {
                    float4 scar = _PanelScuffs[n];
                    float3 d = i.localPosition - scar.xyz;
                    float strength = abs(scar.w);
                    float facing = i.localNormal.x * sign(scar.x);
                    // Deliberately project only on the outward-facing paint, not gaps, wheels or detached pieces.
                    if (abs(d.x) > .67 || abs(d.y) > .19 || abs(d.z) > .99 || facing < .17) continue;
                    float2 uv = float2(d.z * sign(scar.w) + .09, d.y);
                    float length = lerp(.24, .85, strength);
                    float ripple = Noise(float2(uv.x * 14, n * 2.19)) - .5;
                    float row = uv.y + ripple * .027 + uv.x * .023;
                    float edge = saturate((1 - abs(uv.x) / length) * 2.75);
                    float grain = Noise(float2(uv.x * 59 + n * 7.9, row * 84));
                    float ragged = 1 - smoothstep(.015, .07 + strength * .073, abs(row) + grain * .028);
                    float grit = saturate((grain - .14) * 1.65);
                    float thin = max(1 - smoothstep(.003, .010, abs(row - .012)),
                        max(1 - smoothstep(.002, .008, abs(row + .027)),
                            1 - smoothstep(.001, .006, abs(row - .046))));
                    float chips = smoothstep(.29, .69, Noise(float2(uv.x * 99 + n, row * 182)));
                    float alpha = (ragged * (.21 + .30 * grit) + thin * chips * .74) * edge *
                        smoothstep(.17, .72, facing) * (1 - smoothstep(.29, .67, abs(d.x))) * (.59 + strength * .38);
                    if (alpha > best)
                    {
                        best = alpha;
                        metal = thin * chips;
                        barePrimer = grit;
                    }
                }
                clip(best - .009);
                half3 norm = normalize(i.normal);
                Light key = GetMainLight();
                half3 light = max(SampleSH(norm), half3(.115, .127, .145)) +
                    key.color * saturate(dot(norm, key.direction)) * .57h;
                half3 soot = lerp(half3(.09,.074,.061),half3(.225,.179,.124),barePrimer);
                half3 exposed = lerp(soot,half3(.63,.654,.644),saturate(metal * 1.15h));
                return half4(MixFog(exposed * light, i.fog), saturate(best));
            }
            ENDHLSL
        }
    }
}
