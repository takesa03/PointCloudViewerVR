# PointCloudViewerVR

<img src="Assets/Icons/AppIcon.png" width="128" alt="PointCloudViewerVR のアイコン">

測量などの点群を VR ヘッドセットで見て回る Windows 用ビューア（Unity 6 / OpenXR）。
数千万点のデータを、100 m 四方のブロック分割と画面上の密度に応じた間引きで描画します。
ヘッドセットをつながずに起動すると、普通のウィンドウで表示します。

LAS 点群からのデータ作成には [PointCloudConverter](https://github.com/takesa03/PointCloudConverter) を使います。

## 主な機能

- **バイナリ形式 `.pcb`**: 8,113 万点の読み込みが、テキストの約 44 秒から約 1.2 秒になります。
  `.txt` を一度読むと、同じ名前の `.pcb` を自動で作ります
- **間引き描画**: 画面上で重なって見えない点を省きます。遠景は切り捨てず、さらに間引いて 30 km 先まで描きます
- **酔いにくい移動**: 滑らかな旋回と、移動中に視野の周辺を暗くするトンネリング
- **データの切り替え**: 起動時と実行中に、一覧から選んで読み込みます。読み込みの進み具合は % で表示します

## 動作環境

- Windows 10 / 11（DirectX 11 以降の GPU）
- PC VR に対応した OpenXR ランタイム。PICO 4 と Virtual Desktop の組み合わせで開発しています
- ビルドには Unity 6000.7.1f1（Windows Build Support (IL2CPP)）

## ビルド

```powershell
& "C:\Program Files\Unity\Hub\Editor\6000.7.1f1\Editor\Unity.exe" -batchmode -projectPath "$PWD" -executeMethod Migration.BuildWindows.Run -logFile "Logs\build.log"
```

`bin\PointCloudViewerVR.exe` ができます。Unity エディターで `Assets/Scenes/ViewerScene.unity` を開いて実行することもできます。

## データの置き場所

点群データはリポジトリに含まれません。次のフォルダに `.pcb` または `.txt` を置きます。

- ビルド版: `bin\PointCloudData`（exe と同じ場所）
- エディター: プロジェクト直下の `PointCloudData`

`.txt` は 1 行に `x y z r g b`（空白区切り、Z が高さ、単位は m、色は 0〜255）を並べたものです。
`.pcb` の仕様は [docs/pcb_format.md](docs/pcb_format.md) にあります。

同じ名前の `.wall` があれば一緒に読み込みます。航空レーザーで抜けた建物の壁を PointCloudConverter が計算で補った点で、
中身は `.pcb` と同じ形式です。元の点群とは別に表示を切り替えられます。
同じ名前の `.water`（レーザーが返らずに抜けた川・池・海の水面を補った点）も同じように読み込み、`.wall` と一緒に切り替えます。

起動時に読むファイルを指定するには `-pts` を付けます。名前だけならデータフォルダから探します。

```powershell
.\bin\PointCloudViewerVR.exe -pts gifu_0.3
```

## 操作

| 操作 | コントローラー | キーボード |
|---|---|---|
| 前進・後退（手の向きへ進み、手の左右で曲がる） | 右スティック 上下 | ↑ / ↓ |
| その場で向きを変える | 左スティック 左右 | Q / E |
| 指した場所へジャンプ（押している間に狙い、離すと移動） | 右トリガー | J（マウスで狙う） |
| ジャンプの着地のしかた（指した場所に立つ / 手前の上空） | 右トリガーで狙っている間に A | J を押している間に T |
| 指した場所に立ったときの目の高さを低く / 高く（0.1 m ずつ、0.5〜3.0 m。初期値 1.5 m） | 右グリップを握ったまま X / Y | 3 / 4 |
| ジャンプ前の場所へ戻る | 左トリガー | K |
| 点を小さく / 大きく（長押しで連続変更） | X / Y | X / Y |
| 点の形の切り替え（四角 → 円 → 球 → キューブ。キューブの向きは空間に固定） | X と Y の同時押し | C |
| 面の向きで付ける明暗（なし / 弱 / 中） | A と B の同時押し | N |
| 情報パネルの表示 | B | B |
| トンネリングの ON / OFF | A | T |
| MSAA の切り替え | 左スティック押し込み | M |
| 1 ピクセルあたりの点数の切り替え | 右スティック押し込み | P |
| 遠景を間引き始める距離の切り替え | 右グリップ（離したとき） | F |
| 元の点群の表示 ON / OFF | 右グリップを握ったまま A | 1 |
| 補った壁・水面の点の表示 ON / OFF（`.wall` / `.water` があるとき） | 右グリップを握ったまま B | 2 |
| データの選択（スティックで選び、左トリガーか A で決定） | 左グリップ | L（矢印と Enter） |
| 終了 | 左メニューボタン | Esc |

## バージョン

番号は `Major.Minor.Build.Revision` です。前の 3 つは `Assets/Editor/Migration/BuildWindows.cs` の `VersionMajorMinorBuild` を手で書き換えます。
Revision はビルドのたびに `revision.txt` が 1 つ増えます。

## 謝辞

このビューアは、jujunjun110 さんの [PointCloudVR](https://github.com/jujunjun110/PointCloudVR) と
[解説記事](https://note.com/jujunjun110/n/nddc6da415ae9)をきっかけに作り始めました。

## ライセンス

MIT License. 詳細は [LICENSE](LICENSE) を参照してください。

次のものは MIT License の対象外です。

- `Assets/Samples/XR Interaction Toolkit/`: Unity の XR Interaction Toolkit に付属するサンプル。
  © Unity Technologies。表記は [licenses/XR Interaction Toolkit](licenses/XR%20Interaction%20Toolkit)、[Unity Companion License](https://unity.com/legal/licenses/unity-companion-license)
- `Packages/manifest.json` に書かれた Unity のパッケージ（リポジトリには含まれず、Unity が取得します）
