Shader "Custom/PointCloud" {
    SubShader {
        Tags { "RenderType"="Opaque" }

        Pass {
            Cull Off // 描画先（VR の目ごとのテクスチャ）で上下が反転すると裏面扱いになるため、両面描画にする
            CGPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            // PointCloudLoader から渡される値
            StructuredBuffer<float3> _Positions; // 点の位置（Y-up、m）
            StructuredBuffer<float3> _Colors;    // 点の色（0〜255）
            float _HalfWidth;    // 四角形の半幅（ピクセル×距離）。ピクセル半幅 = _HalfWidth / dist
            float3 _CloudOffset; // 点群全体の平行移動
            int _BaseIndex;    // ブロックの先頭の点番号
            float _SizeScale;  // 間引いた分を補う点の拡大率
            float _DrawCount;  // このブロックで描く点数（小数）。末尾の点ほど小さくしてフェードさせる

            struct PointVertex {
                float4 pos : SV_POSITION;
                half4 color : TEXCOORD0;
            };

            // 四角形（三角形2枚）の6頂点の角
            static const float2 kCorners[6] = {
                float2(-1, -1), float2(-1,  1), float2( 1, -1),
                float2( 1, -1), float2(-1,  1), float2( 1,  1)
            };

            // DX11 では PSIZE が効かないため、頂点シェーダーだけで画面に正対した四角形を作る
            // DrawProcedural は 点数×6 頂点で呼ばれる
            PointVertex vert (uint vid : SV_VertexID) {
                PointVertex o;
                uint id = (uint)_BaseIndex + vid / 6;
                float2 corner = kCorners[vid % 6];

                float3 wpos = _Positions[id] + _CloudOffset;
                o.color = half4(_Colors[id] * (1.0 / 255.0), 1);

                float4 c = UnityWorldToClipPos(wpos);
                float dist = length(_WorldSpaceCameraPos - wpos);
                // 間引きの境目：描く範囲の末尾 15% の点は、末尾に近いほど小さくする
                float local = (float)(vid / 6);
                float fade = saturate((_DrawCount - local) / max(_DrawCount * 0.15, 1.0));
                float r = _HalfWidth * _SizeScale / max(dist, 0.001) * fade;
                r = max(r, 0.5); // 最低1ピクセル
                // ロールなし：鉛直上向きが画面上でどちらを向くかを求め、四角形の縦をそれに合わせる
                // （首を傾けても点の四角形は傾かない。真下・真上を見たときは画面の上を使う）
                float4 c2 = UnityWorldToClipPos(wpos + float3(0, 0.01 * dist, 0));
                float2 upPx = (c2.xy / c2.w - c.xy / c.w) * _ScreenParams.xy;
                float len = length(upPx);
                float2 up = len > 1e-4 ? upPx / len : float2(0, 1);
                float2 right = float2(up.y, -up.x);
                float2 offPx = (corner.x * right + corner.y * up) * r;
                c.xy += offPx * 2.0 / _ScreenParams.xy * c.w; // ピクセル → クリップ空間
                o.pos = c;
                return o;
            }

            half4 frag (PointVertex p) : SV_Target { return p.color; }
            ENDCG
        }
    }
}
