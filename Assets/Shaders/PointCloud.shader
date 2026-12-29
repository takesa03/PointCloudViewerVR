Shader "Custom/PointCloud" {
    Properties {
        [HideInInspector] _AlphaToMask ("Alpha To Mask", Float) = 0 // 円・球の縁を MSAA でなめらかにするとき 1
    }
    SubShader {
        Tags { "RenderType"="Opaque" }

        Pass {
            Cull Off // 描画先（VR の目ごとのテクスチャ）で上下が反転すると裏面扱いになるため、両面描画にする
            AlphaToMask [_AlphaToMask]
            CGPROGRAM
            #pragma target 5.0
            // 点の形：なし = 四角、円、球、キューブ（四角のときに余計な処理が入らないよう、別々にコンパイルする）
            #pragma multi_compile_local _ POINT_CIRCLE POINT_SPHERE POINT_CUBE
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            // PointCloudLoader から渡される値
            StructuredBuffer<float3> _Positions; // 点の位置（Y-up、m）
            StructuredBuffer<float3> _Colors;    // 点の色（0〜255）
            StructuredBuffer<uint> _Normals;     // 点の面の向き（PointNormals.Pack）
            float _LightStrength; // 面の向きで付ける明暗の強さ（0 = なし、1 = 中）
            float _LightReady;    // このブロックの面の向きが計算済みか（0〜1 で徐々に反映）
            float3 _EyeCenter;    // 両目の中央。目ごとに表裏の判定が変わらないようにする
            float _HalfWidth;    // 四角形の半幅（ピクセル×距離）。ピクセル半幅 = _HalfWidth / dist
            float3 _CloudOffset; // 点群全体の平行移動
            int _BaseIndex;    // ブロックの先頭の点番号
            float _SizeScale;  // 間引いた分を補う点の拡大率
            int _VertsPerPoint; // キューブのとき：18 = 見える 3 面、6 = 小さくしか映らないブロックを四角で描く
            float _DrawCount;  // このブロックで描く点数（小数）。末尾の点ほど小さくしてフェードさせる

            struct PointVertex {
            #if defined(POINT_SPHERE)
                // 奥行きを書き出しつつ手前判定も効かせる場合、D3D11 ではこの補間の指定が必要
                linear noperspective centroid float4 pos : SV_POSITION;
            #else
                float4 pos : SV_POSITION;
            #endif
                half4 color : TEXCOORD0;
            #if defined(POINT_CIRCLE) || defined(POINT_SPHERE)
                float3 disc : TEXCOORD1;  // xy = 中心からの位置（縁が 1）、z = ピクセル半径
            #endif
            #if defined(POINT_SPHERE)
                float2 sphere : TEXCOORD2; // x = 中心までの奥行き、y = 球の半径（m）
            #endif
            };

            // 四角形（三角形2枚）の6頂点の角
            static const float2 kCorners[6] = {
                float2(-1, -1), float2(-1,  1), float2( 1, -1),
                float2( 1, -1), float2(-1,  1), float2( 1,  1)
            };

            // 面の向きによる明るさ。水平な面を上から見ると約 1（写真の色のまま）、横向きの面や裏側は暗くなる
            float SurfaceLight (uint id, float3 wpos) {
                float strength = _LightStrength * _LightReady;
                if (strength <= 0) return 1;
                uint bits = _Normals[id];
                float2 xz = float2(bits & 0xffff, bits >> 16) * (2.0 / 65535.0) - 1.0;
                float3 n = normalize(float3(xz.x, 1.0 - abs(xz.x) - abs(xz.y), xz.y));
                // 上向きにそろえてあるので、裏から見ているときは反転する。
                // 地面を浅い角度で見たときに誤って裏返らないよう、水平な面ほど余裕を持たせる
                if (dot(n, normalize(_EyeCenter - wpos)) < -0.25 * n.y) n = -n;
                float light = 0.45 + 0.3 * (n.y * 0.5 + 0.5) + 0.32 * saturate(dot(n, float3(-0.4, 0.8, -0.45)));
                return lerp(1, light, strength);
            }

        #if defined(POINT_CUBE)
            // キューブ：向きは空間に固定（各面が X・Y・Z 軸を向く）。1 つの視点から見えるのは最大 3 面なので、その 3 面だけを作る
            // 辺の長さは、いろいろな向きから見た平均の面積が四角とほぼ同じになるよう 0.8 倍にする
            float3 CubeCorner (float3 center, float halfSize, uint face, float2 corner, out float shade) {
                float3 side = _WorldSpaceCameraPos - center;
                side = float3(side.x < 0 ? -1 : 1, side.y < 0 ? -1 : 1, side.z < 0 ? -1 : 1); // 視点のある側の面
                float3 p;
                if (face == 0)      { p = float3(corner.x, side.y, corner.y); shade = side.y > 0 ? 1.0 : 0.6; } // 上は写真の色のまま
                else if (face == 1) { p = float3(side.x, corner.x, corner.y); shade = side.x > 0 ? 0.8 : 0.9; }
                else                { p = float3(corner.x, corner.y, side.z); shade = side.z > 0 ? 0.76 : 0.94; }
                return center + p * halfSize * 0.8;
            }
        #endif

            // DX11 では PSIZE が効かないため、頂点シェーダーだけで画面に正対した四角形を作る
            // DrawProcedural は 点数×6（キューブは 18）頂点で呼ばれる
            PointVertex vert (uint vid : SV_VertexID) {
                PointVertex o;
            #if defined(POINT_CUBE)
                uint verts = (uint)max(_VertsPerPoint, 6);
                uint face = (vid % verts) / 6;
            #else
                const uint verts = 6; // 四角形 1 枚
            #endif
                uint index = vid / verts;
                uint id = (uint)_BaseIndex + index;
                float2 corner = kCorners[vid % 6];

                float3 wpos = _Positions[id] + _CloudOffset;
                o.color = half4(_Colors[id] * (1.0 / 255.0) * SurfaceLight(id, wpos), 1);

                float4 c = UnityWorldToClipPos(wpos);
                float dist = length(_WorldSpaceCameraPos - wpos);
                // 間引きの境目：描く範囲の末尾 15% の点は、末尾に近いほど小さくする
                float local = (float)index;
                float fade = saturate((_DrawCount - local) / max(_DrawCount * 0.15, 1.0));
                float r = _HalfWidth * _SizeScale / max(dist, 0.001) * fade;
                r = max(r, 0.5); // 最低1ピクセル
            #if defined(POINT_CUBE)
                if (verts > 6 && r >= 1.5) {
                    // ピクセル半径 → m。視線の中心からの角度によらず同じ大きさにする（頭を回しても変わらない）
                    // 視点までの距離を使わずに求める（使うと、計算の誤差で面の高さが頭の動きにつれて揺れる）
                    float halfSize = _HalfWidth * _SizeScale * fade / (abs(UNITY_MATRIX_P._m11) * _ScreenParams.y * 0.5);
                    float shade;
                    o.pos = UnityWorldToClipPos(CubeCorner(wpos, halfSize, face, corner, shade));
                    // 向きがそろっているので、同じ高さの点は面がぴったり重なり、どちらが手前か定まらずにチラつく。
                    // 点ごとに決まった値で、視点までの距離の最大 0.05% だけ手前にあることにして、順番を固定する（形は変わらない）
                    float order = ((id * 2654435769u) >> 8) * (1.0 / 16777216.0);
                    o.pos.z += UNITY_MATRIX_P._m23 * order * 0.0005;
                    o.color.rgb *= lerp(1, shade, saturate((r - 1.5) / 2.5)); // 小さい点は陰影を弱める
                    return o;
                }
                // ごく小さい点は面が欠けて抜けるので、四角のまま描く（残りの 2 面は点につぶして消す）
                if (face > 0) { o.pos = c; return o; }
            #endif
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
            #if defined(POINT_CIRCLE) || defined(POINT_SPHERE)
                // ごく小さい点は丸めると欠けて暗くなるので、四角のまま描く
                o.disc = float3(r < 1.5 ? float2(0, 0) : corner, r);
            #endif
            #if defined(POINT_SPHERE)
                o.sphere = float2(c.w, r * c.w / (abs(UNITY_MATRIX_P._m11) * _ScreenParams.y * 0.5));
            #endif
                return o;
            }

        #if defined(POINT_CIRCLE) || defined(POINT_SPHERE)
            float _AlphaToMask;

            // 円の内側かどうか。MSAA のときは縁の割合を返し、なめらかに抜く
            half DiscAlpha(float3 disc, out float r2) {
                r2 = dot(disc.xy, disc.xy);
                half a = saturate((1 - sqrt(r2)) * disc.z + 0.5);
                clip(a - (_AlphaToMask > 0.5 ? 0.02 : 0.5));
                return a;
            }
        #endif

        #if defined(POINT_SPHERE)
            // 球：手前にふくらんだ分だけ奥行きをずらし、球どうしが重なった所も正しく見せる
            half4 frag (PointVertex p, out float depth : SV_DepthGreaterEqual) : SV_Target {
                float r2;
                half a = DiscAlpha(p.disc, r2);
                float nz = sqrt(saturate(1 - r2));
                float w = max(p.sphere.x - p.sphere.y * nz, p.sphere.x * 0.1);
                depth = p.pos.z + max(0, UNITY_MATRIX_P._m23 * (1 / w - 1 / p.sphere.x));
                // 正面からの光（縁ほど暗い）。球が重なっても元の色の明るさからずれにくい。小さい点は陰影を弱める
                half shade = 0.5 + 0.75 * nz;
                shade = lerp(1, shade, saturate((p.disc.z - 1.5) / 2.5));
                return half4(p.color.rgb * shade, a);
            }
        #elif defined(POINT_CIRCLE)
            half4 frag (PointVertex p) : SV_Target {
                float r2;
                return half4(p.color.rgb, DiscAlpha(p.disc, r2));
            }
        #else
            half4 frag (PointVertex p) : SV_Target { return p.color; }
        #endif
            ENDCG
        }
    }
}
