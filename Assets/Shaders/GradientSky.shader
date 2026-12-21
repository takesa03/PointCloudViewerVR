// 画像を使わない空。天頂から地平線への色の変化と、地平線より下の暗い地面だけを計算で描く
Shader "Skybox/GradientSky" {
    Properties {
        _ZenithColor ("Zenith Color", Color) = (0.16, 0.33, 0.62, 1)
        _HorizonColor ("Horizon Color", Color) = (0.68, 0.80, 0.92, 1)
        _GroundColor ("Ground Color", Color) = (0.05, 0.05, 0.05, 1)
        _SkyCurve ("Sky Curve", Range(0.1, 2)) = 0.55
        _HorizonBlend ("Horizon Blend", Range(0.001, 0.5)) = 0.05
    }
    SubShader {
        Tags { "Queue"="Background" "RenderType"="Background" "PreviewType"="Skybox" }
        Cull Off
        ZWrite Off

        Pass {
            CGPROGRAM
            #pragma vertex SkyVertex
            #pragma fragment SkyFragment
            #include "UnityCG.cginc"

            half4 _ZenithColor;
            half4 _HorizonColor;
            half4 _GroundColor;
            half _SkyCurve;
            half _HorizonBlend;

            struct SkyInput {
                float4 vertex : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct SkyVarying {
                float4 clip : SV_POSITION;
                float3 view : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            SkyVarying SkyVertex (SkyInput input) {
                SkyVarying output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                output.clip = UnityObjectToClipPos(input.vertex);
                output.view = input.vertex.xyz;
                return output;
            }

            // 広いグラデーションの縞を目立たなくするための、画素ごとのごく小さな揺らぎ
            float Dither (float2 pixel) {
                return frac(52.9829189 * frac(dot(pixel, float2(0.06711056, 0.00583715)))) - 0.5;
            }

            half4 SkyFragment (SkyVarying input) : SV_Target {
                float height = normalize(input.view).y; // 1 = 真上、0 = 地平線、-1 = 真下
                float3 color = lerp(_HorizonColor.rgb, _ZenithColor.rgb, pow(saturate(height), _SkyCurve));
                color = lerp(color, _GroundColor.rgb, saturate(-height / _HorizonBlend));
                return half4(color + Dither(input.clip.xy) / 255.0, 1);
            }
            ENDCG
        }
    }
    Fallback Off
}
