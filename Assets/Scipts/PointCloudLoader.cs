using System.Collections.Generic;
using System.IO;
using UnityEngine;

// 点群の読み込みと描画。ブロックに分けた点を GPU に置き、画面上の密度と距離に応じて間引いて描く
public class PointCloudLoader : MonoBehaviour {
    [SerializeField] Transform xrRig;      // 視点を動かす対象（XR Origin）
    [SerializeField] Shader pointShader;
    public const float MaxPointRadius = 5000;
    [Range(0, MaxPointRadius)] public float PointRadius = 400; // 点の半幅（1m 先でのピクセル数）

    // 点の形
    public enum PointShape { Square, Circle, Sphere }
    [SerializeField] PointShape shape = PointShape.Square;
    public PointShape Shape => shape;
    public void CycleShape() {
        shape = (PointShape)(((int)shape + 1) % 3);
        Debug.Log($"PointShape -> {shape}");
    }
    // 面の向きで付ける明暗。写真の色だけだと、地上から見た壁や木まで日なたの明るさになり、白っぽく見えるため
    public enum LightMode { Off, Weak, Medium }
    [SerializeField] LightMode lighting = LightMode.Medium;
    public LightMode Lighting => lighting;
    public void CycleLighting() {
        lighting = (LightMode)(((int)lighting + 1) % 3);
        Debug.Log($"Lighting -> {lighting}");
    }
    // 面の向きの計算の進み具合（0〜1）
    public float LightingProgress => normals == null || normals.blockCount == 0 ? 1f : (float)normals.FinishedBlocks / normals.blockCount;
    static readonly float[] LightStrengths = { 0f, 0.7f, 1f };
    static readonly int NormalsId = Shader.PropertyToID("_Normals");
    static readonly int LightStrengthId = Shader.PropertyToID("_LightStrength");
    static readonly int LightReadyId = Shader.PropertyToID("_LightReady");
    static readonly int EyeCenterId = Shader.PropertyToID("_EyeCenter");
    PointNormals normals;
    float[] lightReadyTime; // ブロックごとの、面の向きを GPU に送った時刻（まだなら負）
    bool normalsLogged;

    static readonly int AlphaToMaskId = Shader.PropertyToID("_AlphaToMask");

    const int Float3Stride = 3 * sizeof(float);
    static readonly int PositionsId = Shader.PropertyToID("_Positions");
    static readonly int ColorsId = Shader.PropertyToID("_Colors");
    static readonly int HalfWidthId = Shader.PropertyToID("_HalfWidth");
    static readonly int CloudOffsetId = Shader.PropertyToID("_CloudOffset");

    PtsReader.Result pts;
    GraphicsBuffer gpuPositions, gpuColors, gpuNormals;
    Material pointMaterial;

    // GPU に載っていて描画できる状態か
    public bool HasData => gpuPositions != null;

    // ブロック分割と、画面上の密度による間引き
    //  遠くのブロックは画面上で小さく写り、1ピクセルに何点も重なる。重なって見えない点は描いても無駄なので、
    //  ブロックが画面上で占めるピクセル数 × pointsPerPixel を上限として、それ以上の点を省く
    [Header("LOD")]
    [SerializeField] float blockSize = 100f;   // ブロックの一辺（m）
    [SerializeField] float lodNearDistance = 100f; // これより近いブロックは常に全点を描く
    [SerializeField] float pointsPerPixel = 6f;    // 1ピクセルあたりに残す点の数（大きいほど密、重い。0 で間引きなし）
    [SerializeField, Range(0.001f, 1f)] float lodMinFraction = 0.05f; // 残す点の最小割合
    [SerializeField, Range(1, 8)] int msaa = 4;  // アンチエイリアス（遠くの小さな点のちらつきを抑える）

    // 実行中の切り替え（比較用）
    static readonly int[] MsaaLevels = { 1, 2, 4 };
    public int Msaa => msaa;
    static readonly float[] PointsPerPixelLevels = { 4f, 6f, 0f }; // 0 = 間引きなし
    public float PointsPerPixel => pointsPerPixel;
    public void CycleMsaa() {
        int i = System.Array.IndexOf(MsaaLevels, msaa);
        msaa = MsaaLevels[(i + 1) % MsaaLevels.Length];
        QualitySettings.antiAliasing = msaa;
        Debug.Log($"MSAA -> {msaa}x");
    }
    // 遠景の間引き：この距離より遠いブロックは切り捨てず、距離に応じてさらに強く間引いて描く（0 = 追加の間引きなし）
    [SerializeField] float farDistance = 2500f;
    [SerializeField, Range(0.0001f, 1f)] float farMinFraction = 0.002f; // 遠景で残す点の最小割合
    [SerializeField] float farMaxSizeScale = 3f; // 遠景で間引いたぶん点を大きくする上限
    const float CameraFarClip = 30000f; // カメラの描画距離（遠景は間引きで表現するので十分遠くまで描く）
    // 手前側の限界。1cm だと奥（数十 km）との比が大きすぎて float の誤差で奥の限界面がずれ、
    // VR で頭の向きによって遠景が欠ける
    const float CameraNearClip = 0.1f;
    static readonly float[] FarDistanceLevels = { 1000f, 2500f, 5000f, 0f }; // 0 = 追加の間引きなし
    public float FarDistance => farDistance;
    public void CycleFarDistance() {
        int i = System.Array.IndexOf(FarDistanceLevels, farDistance);
        farDistance = FarDistanceLevels[(i + 1) % FarDistanceLevels.Length];
        Debug.Log($"FarDistance -> {farDistance}");
    }
    public void CyclePointsPerPixel() {
        int i = System.Array.IndexOf(PointsPerPixelLevels, pointsPerPixel);
        pointsPerPixel = PointsPerPixelLevels[(i + 1) % PointsPerPixelLevels.Length];
        Debug.Log($"PointsPerPixel -> {pointsPerPixel}");
    }
    private PointBlocks blocks;
    private MaterialPropertyBlock[] blockProps;
    public int LastDrawnPoints { get; private set; }

    // 点群ファイルのフォルダ（ビルド版は exe と同じ場所、エディタはプロジェクト直下の PointCloudData）
    public static string DataDirectory =>
        Path.Combine(Path.GetDirectoryName(Application.dataPath), "PointCloudData");

    // 名前（拡張子なし可）から PointCloudData 内のパスを作る
    public static string ResolveDataPath(string name) {
        string file = Path.GetFileName(name);
        string ext = Path.GetExtension(file).ToLowerInvariant();
        if (ext != ".txt" && ext != PcbFile.Extension) {
            // 拡張子なし：バイナリがあればそちらを優先
            string pcb = Path.Combine(DataDirectory, file + PcbFile.Extension);
            if (File.Exists(pcb)) return pcb;
            file += ".txt";
        }
        return Path.Combine(DataDirectory, file);
    }

    // 起動引数 -pts <ファイルパス> の指定（なければ null）
    public static string CommandLineFile() {
        var args = System.Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length - 1; i++) {
            if (args[i] == "-pts") return args[i + 1];
        }
        return null;
    }

    // PointCloudData 内の点群ファイル一覧（名前順）
    public static string[] ListDataFiles() {
        if (!Directory.Exists(DataDirectory)) return new string[0];
        // txt とバイナリ（.pcb）。同名の .pcb がある txt は一覧に出さない（読み込み時に .pcb が使われるため）
        var pcbs = Directory.GetFiles(DataDirectory, "*" + PcbFile.Extension);
        var names = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
        foreach (var p in pcbs) names.Add(Path.GetFileNameWithoutExtension(p));
        var list = new List<string>(pcbs);
        foreach (var t in Directory.GetFiles(DataDirectory, "*.txt"))
            if (!names.Contains(Path.GetFileNameWithoutExtension(t))) list.Add(t);
        var files = list.ToArray();
        System.Array.Sort(files, (a, b) => string.Compare(Path.GetFileNameWithoutExtension(a), Path.GetFileNameWithoutExtension(b), System.StringComparison.OrdinalIgnoreCase));
        return files;
    }

    public string CurrentFile { get; private set; }  // 表示中（または読み込み中）のファイル
    public bool IsLoading { get; private set; }
    public string LastError { get; private set; }

    void OnEnable() {
        if (!pointShader || !xrRig) {
            Debug.LogError($"{name}: pointShader と xrRig を Inspector で設定してください");
            enabled = false;
            return;
        }
        QualitySettings.antiAliasing = msaa;

        // 一度無効にして戻したときは、読み込み済みのデータを GPU に載せ直す
        if (pts != null && blocks != null && !IsLoading) Upload();
    }

    // 点群ファイルを読み込んで表示する。表示中のデータは先に解放する（メモリを二重に使わないため）
    public async void Load(string path) {
        if (IsLoading) return;
        // ファイル名だけの指定（-pts gifu など）は PointCloudData フォルダから探す
        if (!File.Exists(path)) path = ResolveDataPath(path);
        // txt と同名の .pcb があり、txt より新しければそちらを読む（初回の txt 読み込み時に作られる）
        string cache = Path.ChangeExtension(path, PcbFile.Extension);
        if (!PcbFile.IsPcb(path) && File.Exists(cache) && File.Exists(path)
            && File.GetLastWriteTimeUtc(cache) >= File.GetLastWriteTimeUtc(path)) path = cache;
        if (!File.Exists(path)) {
            LastError = "File not found: " + Path.GetFileName(path);
            Debug.LogError("Point cloud file not found: " + path);
            return;
        }
        IsLoading = true;
        LastError = null;
        CurrentFile = path;
        Progress.Set("Reading", 0f);
        try {
            ReleaseBuffers();
            pts = null;
            blocks = null;
            System.GC.Collect();

            Debug.Log("Loading point cloud: " + path);
            var t0 = Time.realtimeSinceStartup;
            var prog = Progress;
            float cell = blockSize;
            PtsReader.Result loaded;
            PointBlocks built = null;
            bool fromText = !PcbFile.IsPcb(path);
            if (fromText) {
                loaded = await PtsReader.Load(path, prog);
            } else {
                var r = await System.Threading.Tasks.Task.Run(() => PcbFile.Load(path, prog));
                loaded = r.pts;
                if (Mathf.Approximately(r.cellSize, cell)) built = r.blocks;
            }
            Debug.Log($"Loaded {loaded.Count} points in {Time.realtimeSinceStartup - t0:F1}s");
            if (!this) return;
            if (loaded.Count == 0) {
                LastError = "No points in " + Path.GetFileName(path);
                return;
            }

            if (built == null) {
                var t1 = Time.realtimeSinceStartup;
                prog.Set("Building blocks", 0f);
                built = await System.Threading.Tasks.Task.Run(() => PointBlocks.Build(loaded, cell, prog));
                Debug.Log($"Built {built.blocks.Length} blocks ({cell}m) in {Time.realtimeSinceStartup - t1:F1}s");
                if (!this) return;
            }

            prog.Set("Uploading to GPU", 1f);
            await System.Threading.Tasks.Task.Yield(); // 表示を更新してから重い転送を行う
            if (!this) return;
            pts = loaded;
            blocks = built;
            if (isActiveAndEnabled) Upload();
            FrameData();
            Debug.Log($"Ready in {Time.realtimeSinceStartup - t0:F1}s");

            // txt から読んだときは、次回すぐ読めるようにバイナリ（.pcb）を裏で保存する
            if (fromText) SaveBinaryInBackground(cache, loaded, built, cell);
        } catch (System.Exception e) {
            LastError = e.Message;
            Debug.LogException(e);
        } finally {
            IsLoading = false;
        }
    }

    public LoadProgress Progress { get; } = new LoadProgress();
    public bool IsSavingBinary { get; private set; }

    async void SaveBinaryInBackground(string path, PtsReader.Result data, PointBlocks b, float cell) {
        IsSavingBinary = true;
        var t0 = Time.realtimeSinceStartup;
        try {
            await System.Threading.Tasks.Task.Run(() => PcbFile.Save(path, data, b, cell));
            Debug.Log($"Saved binary {path} in {Time.realtimeSinceStartup - t0:F1}s");
        } catch (System.Exception e) {
            Debug.LogWarning($"Could not save binary {path}: {e.Message}");
        } finally {
            IsSavingBinary = false;
        }
    }

    // 点群全体の範囲（ローカル座標）
    public Bounds DataBounds() {
        var list = blocks.blocks;
        var b = list[0].bounds;
        for (int i = 1; i < list.Length; i++) b.Encapsulate(list[i].bounds);
        return b;
    }

    // 光線が指している点と、ある場所のまわりで一番高い点の高さ（どちらもワールド座標。ジャンプ用）
    public bool Raycast(Ray ray, float maxDistance, out Vector3 hit) {
        ray.origin -= transform.position;
        bool found = PointPicker.Raycast(pts.positions, blocks, ray, maxDistance, out hit);
        hit += transform.position;
        return found;
    }

    public bool HighestAround(Vector3 center, float radius, out float top) {
        bool found = PointPicker.HighestAround(pts.positions, blocks, center - transform.position, radius, out top);
        top += transform.position.y;
        return found;
    }

    // 読み込んだデータの範囲の中央が正面に見えるよう、データの手前上空へ視点を移す
    void FrameData() {
        var cam = Camera.main;
        if (cam) {
            cam.nearClipPlane = CameraNearClip;
            cam.farClipPlane = Mathf.Max(cam.farClipPlane, CameraFarClip);
        }
        if (!cam || !xrRig || blocks == null || blocks.blocks.Length == 0) return;
        var b = DataBounds();
        b.center += transform.position;
        float extent = Mathf.Max(b.size.x, b.size.z);
        Vector3 eye = cam.transform.position;
        Debug.Log($"Point bounds center={b.center} size={b.size} / camera={eye}");

        // データ範囲の中央の上空に置き、+Z 方向を向く。高さは中央付近（半径 200m）のブロックの最高点 + 100m
        Vector3 target = b.center;
        float top = float.MinValue;
        foreach (var blk in blocks.blocks) {
            var c = blk.bounds.center + transform.position;
            if (new Vector2(c.x - b.center.x, c.z - b.center.z).sqrMagnitude < 200f * 200f)
                top = Mathf.Max(top, blk.bounds.max.y + transform.position.y);
        }
        target.y = (top > float.MinValue ? top : b.max.y) + 100f;
        var rig = xrRig;
        Vector3 toCenter = Vector3.forward;
        float camYaw = Vector3.SignedAngle(Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up), Vector3.forward, Vector3.up);
        float wantYaw = Vector3.SignedAngle(Vector3.forward, toCenter, Vector3.up);
        rig.RotateAround(cam.transform.position, Vector3.up, wantYaw + camYaw);
        rig.position += target - cam.transform.position;
        cam.farClipPlane = Mathf.Max(cam.farClipPlane, extent * 2f);
        Debug.Log($"Moved view to {target} for {Path.GetFileName(CurrentFile)}");
    }

    // 読み込み済みのデータを GPU バッファへ載せる
    void Upload() {
        blockProps = new MaterialPropertyBlock[blocks.blocks.Length];
        for (int i = 0; i < blockProps.Length; i++) blockProps[i] = new MaterialPropertyBlock();

        gpuPositions = ToGpu(pts.positions);
        gpuColors = ToGpu(pts.colors);
        if (!pointMaterial) pointMaterial = new Material(pointShader);
        pointMaterial.SetBuffer(PositionsId, gpuPositions);
        pointMaterial.SetBuffer(ColorsId, gpuColors);

        // 面の向きは時間がかかるので、表示を始めてから裏で計算し、できたブロックから反映する
        gpuNormals = new GraphicsBuffer(GraphicsBuffer.Target.Structured, pts.Count, sizeof(uint));
        pointMaterial.SetBuffer(NormalsId, gpuNormals);
        lightReadyTime = new float[blocks.blocks.Length];
        for (int i = 0; i < lightReadyTime.Length; i++) lightReadyTime[i] = -1f;
        normalsLogged = false;
        normals = null; // 視点を移し終えてから Update で始める
    }

    // 計算が終わったブロックの面の向きを、1 フレームに少しずつ GPU へ送る
    void UpdateNormals() {
        if (normals == null) {
            if (IsLoading || lighting == LightMode.Off || lightReadyTime == null || normalsLogged) return;
            var cam = Camera.main;
            normals = new PointNormals(pts.positions, blocks.blocks, WorldToCloud(cam ? cam.transform.position : xrRig.position));
        }
        int budget = 500000;
        while (budget > 0 && normals.TryTake(out int i)) {
            var b = blocks.blocks[i];
            gpuNormals.SetData(normals.packed, b.start, b.start, b.count);
            lightReadyTime[i] = Time.unscaledTime;
            uploadedNormals++;
            budget -= b.count;
        }
        if (uploadedNormals < normals.blockCount) return;
        Debug.Log($"Normals: {pts.Count} points in {normals.Seconds:F1}s");
        normalsLogged = true;
        normals = null; // 計算用の配列を手放す
        uploadedNormals = 0;
    }
    int uploadedNormals;

    static GraphicsBuffer ToGpu(Vector3[] data) {
        var buffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, data.Length, Float3Stride);
        buffer.SetData(data);
        return buffer;
    }

    void ReleaseBuffers() {
        gpuPositions?.Release();
        gpuColors?.Release();
        gpuNormals?.Release();
        gpuPositions = gpuColors = gpuNormals = null;
        normals?.Cancel();
        normals = null;
        lightReadyTime = null;
        uploadedNormals = 0;
    }

    // 通常の不透明描画の流れで描く（OnRenderObject だと最後に描かれ、UI パネルを上書きしてしまう）
    void Update() {
        if (!HasData) return;
        KeepNearOrigin();
        UpdateNormals();
        DrawBlocks();
    }

    // 視点が原点から離れたら、視点と点群を同じだけ動かして原点付近に戻す（見た目は変わらない）
    //  float は原点から 10km で約 1mm 刻みになり、そこに置いたコントローラーなどの細かい物が震え、形も崩れるため
    const float RecenterDistance = 100f;
    void KeepNearOrigin() {
        Vector3 p = xrRig.position;
        if (p.sqrMagnitude < RecenterDistance * RecenterDistance) return;
        // 整数 m 単位でずらし、繰り返しても誤差がたまらないようにする
        var shift = new Vector3(Mathf.Round(p.x), Mathf.Round(p.y), Mathf.Round(p.z));
        xrRig.position = p - shift;
        transform.position -= shift;
    }

    // ワールド座標と点群の座標の変換（ワールド座標は KeepNearOrigin で変わるので、場所を覚えるときは点群の座標にする）
    public Vector3 WorldToCloud(Vector3 p) => p - transform.position;
    public Vector3 CloudToWorld(Vector3 p) => p + transform.position;

    // ブロックごとに描く。視界外のブロックは Bounds により Unity が省く（VR の両目にも対応）
    // 遠いブロックほど先頭の一部の点だけを描き、そのぶん点を大きくして密度を保つ
    void DrawBlocks() {
        var cam = Camera.main;
        Vector3 eye = cam ? cam.transform.position : transform.position;
        float focal = FocalPixels(cam);
        Vector3 offset = transform.position;
        int drawn = 0;
        pointMaterial.SetFloat(HalfWidthId, PointRadius);
        pointMaterial.SetVector(CloudOffsetId, offset);
        pointMaterial.SetVector(EyeCenterId, eye);
        pointMaterial.SetFloat(LightStrengthId, LightStrengths[(int)lighting]);
        SetKeyword("POINT_CIRCLE", shape == PointShape.Circle);
        SetKeyword("POINT_SPHERE", shape == PointShape.Sphere);
        pointMaterial.SetFloat(AlphaToMaskId, shape != PointShape.Square && msaa > 1 ? 1f : 0f);
        var list = blocks.blocks;
        for (int i = 0; i < list.Length; i++) {
            var b = list[i];
            var wb = new Bounds(b.bounds.center + offset, b.bounds.size);
            float d = Mathf.Sqrt(wb.SqrDistance(eye));
            float f = 1f, sizeScale = 1f;
            bool far = farDistance > 0f && d > farDistance;
            if ((pointsPerPixel > 0f && d > lodNearDistance) || far) {
                // ブロックが画面上で占めるおおよそのピクセル数（地面を斜めに見る分と、高さ方向の分）
                Vector3 sz = wb.size;
                Vector3 dir = (wb.center - eye).normalized;
                float ny = Mathf.Abs(dir.y);
                float worldArea = sz.x * sz.z * ny + sz.y * Mathf.Max(sz.x, sz.z) * Mathf.Sqrt(1f - ny * ny);
                float pixels = worldArea * focal * focal / (d * d);
                if (far) {
                    // 遠景：距離の2乗で密度を下げ、最小割合も小さくする。減らした分は点を大きくして隙間を埋める
                    float ppp = pointsPerPixel > 0f ? pointsPerPixel : PointsPerPixelLevels[1];
                    float k = farDistance / d;
                    float fNear = Mathf.Clamp(pixels * ppp / b.count, lodMinFraction, 1f);
                    f = Mathf.Clamp(pixels * ppp * k * k / b.count, farMinFraction, 1f);
                    sizeScale = Mathf.Clamp(Mathf.Sqrt(fNear / f), 1f, farMaxSizeScale);
                } else {
                    f = Mathf.Clamp(pixels * pointsPerPixel / b.count, lodMinFraction, 1f);
                }
            }
            float exact = b.count * f;
            int count = Mathf.Max(1, Mathf.CeilToInt(exact));
            var mp = blockProps[i];
            mp.SetInteger("_BaseIndex", b.start);
            mp.SetFloat(LightReadyId, lightReadyTime[i] < 0f ? 0f : Mathf.Clamp01(Time.unscaledTime - lightReadyTime[i])); // 1 秒かけて反映
            mp.SetFloat("_SizeScale", sizeScale);
            mp.SetFloat("_DrawCount", f < 1f ? exact : 1e9f); // 間引きの境目の点を徐々に縮めて、増減を目立たなくする
            // 1点 = 三角形2枚（6頂点）の四角形。頂点シェーダーで SV_VertexID から角を計算する
            Graphics.DrawProcedural(pointMaterial, wb, MeshTopology.Triangles, count * 6, 1, null, mp);
            drawn += count;
        }
        LastDrawnPoints = drawn;
        if (Time.unscaledTime >= nextLodLog) {
            nextLodLog = Time.unscaledTime + 10f;
            Debug.Log($"LOD: drawing {drawn} / {pts.Count} points ({100.0 * drawn / pts.Count:F1}%), fps={1f / Mathf.Max(Time.smoothDeltaTime, 1e-4f):F0}");
        }
    }
    // 1ラジアンあたりのピクセル数（焦点距離）
    static float FocalPixels(Camera cam) {
        float pixelH = UnityEngine.XR.XRSettings.enabled && UnityEngine.XR.XRSettings.eyeTextureHeight > 0
            ? UnityEngine.XR.XRSettings.eyeTextureHeight : (cam ? cam.pixelHeight : Screen.height);
        float fov = cam ? cam.fieldOfView : 90f;
        return pixelH / (2f * Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad));
    }

    // 描いている点の半幅（m）。点は中心からこの分だけ上にもはみ出して見える
    public float PointHalfSize => PointRadius / FocalPixels(Camera.main);

    void SetKeyword(string keyword, bool on) {
        if (on) pointMaterial.EnableKeyword(keyword); else pointMaterial.DisableKeyword(keyword);
    }

    float nextLodLog;

    void OnDisable() => ReleaseBuffers();

    void OnDestroy() {
        if (pointMaterial) Destroy(pointMaterial);
    }
}
