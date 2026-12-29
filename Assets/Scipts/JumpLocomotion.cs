using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Comfort;

// 指した場所へのジャンプ（広いデータの長距離移動用）
//  右トリガー（J）：押している間、右手の光線が当たった場所に印と距離を出し、離すとそこへ移る
//                   空など点のない所を指して離すと何もしない
//    狙っている間に A（T）：指した場所に立つ／手前の上空へ移る の切り替え
//  左トリガー（K）：ジャンプする前の場所へ戻る（続けて押すとさらに前へ）
// ヘッドセットなしのときは、マウスカーソルの位置を指す
[DefaultExecutionOrder(10)] // PointCloudLoader が原点をずらした後に動かす
public class JumpLocomotion : MonoBehaviour, ITunnelingVignetteProvider {
    [SerializeField] PointCloudLoader loader;
    [SerializeField] FlyLocomotion fly;
    [SerializeField] Transform rig;
    [SerializeField] Transform head;
    [SerializeField] Transform hand;
    [SerializeField] TunnelingVignetteController vignette;
    [SerializeField] Shader overlayShader;

    [SerializeField] float maxDistance = 30000f;
    [SerializeField] float aimSmoothTime = 0.08f; // 手ぶれをならす時間
    [SerializeField] bool standAtTarget = true;   // 指した場所に人が立った位置へ移る。false なら手前の上空へ移る
    [SerializeField] float eyeHeight = 1.5f;      // 立ったときの目の高さ（m）
    // 以下は手前の上空へ移るとき
    [SerializeField] float maxBack = 60f;         // 着地点：指した場所からどれだけ手前か（近いときは短くする）
    [SerializeField] float maxHeight = 40f;       // 着地点：指した場所からの高さ（同上）
    [SerializeField] float clearance = 5f;        // 着地点のまわりの一番高い点より、これだけ上に置く
    [SerializeField] float fadeTime = 0.15f;      // 暗転にかける時間（トンネリング ON のとき）

    // 移動の瞬間は視野を完全に閉じる
    readonly VignetteParameters fadeParameters = new VignetteParameters {
        apertureSize = 0f, featheringEffect = 0f, easeInTime = 0.12f, easeOutTime = 0.25f,
        vignetteColor = Color.black, vignetteColorBlend = Color.black,
    };
    public VignetteParameters vignetteParameters => fadeParameters;

    public bool Suspended { get; set; }        // データ選択中など、操作を受け付けないとき

    const int MaxHistory = 50;
    const int RingSegments = 48;
    const float BeamLength = 20f; // 光線は手元だけ描く（何 km も伸ばすと、視線とほぼ重なって帯のように広がる）

    // 着地のしかた：Ground = 指した場所に立つ、Above = 指した場所の手前上空
    public string ModeName => standAtTarget ? "Ground" : "Above";
    public bool Aiming => aiming;

    // 目の高さ。変えると今の視点もその分だけ上下し、次からの着地（Ground）にも使う。次に起動したときも引き継ぐ
    const string EyeHeightKey = "EyeHeight";
    const float MinEyeHeight = 0.5f, MaxEyeHeight = 3f;
    public float EyeHeight => eyeHeight;
    public void ChangeEyeHeight(float delta) {
        if (pending) return; // 移動の途中
        float value = Mathf.Clamp(Mathf.Round((eyeHeight + delta) * 10f) / 10f, MinEyeHeight, MaxEyeHeight);
        rig.position += Vector3.up * (value - eyeHeight);
        eyeHeight = value;
        PlayerPrefs.SetFloat(EyeHeightKey, value);
        PlayerPrefs.Save();
        Debug.Log($"EyeHeight -> {value:F1} m");
    }

    InputAction jumpAction, backAction, modeAction;
    readonly List<Vector3> history = new List<Vector3>(); // ジャンプ前の頭の位置（点群の座標）
    string historyFile;
    bool aiming, hasTarget, pending;
    Vector3 aimDir, target;
    Vector3 destination; // 点群の座標
    float moveAt;

    LineRenderer beam, ring, pole;
    TextMesh label;
    Material material;

    void Awake() {
        eyeHeight = Mathf.Clamp(PlayerPrefs.GetFloat(EyeHeightKey, eyeHeight), MinEyeHeight, MaxEyeHeight);
        jumpAction = new InputAction("Jump", InputActionType.Button);
        jumpAction.AddBinding("<XRController>{RightHand}/{TriggerButton}");
        jumpAction.AddBinding("<Keyboard>/j");
        backAction = new InputAction("JumpBack", InputActionType.Button);
        backAction.AddBinding("<XRController>{LeftHand}/{TriggerButton}");
        backAction.AddBinding("<Keyboard>/k");
        modeAction = new InputAction("JumpMode", InputActionType.Button);
        modeAction.AddBinding("<XRController>{RightHand}/primaryButton");
        modeAction.AddBinding("<Keyboard>/t");
        BuildMarker();
    }

    void OnEnable() { jumpAction.Enable(); backAction.Enable(); modeAction.Enable(); }

    void OnDisable() {
        jumpAction.Disable();
        backAction.Disable();
        modeAction.Disable();
        Cancel();
    }

    void OnDestroy() { if (material) Destroy(material); }

    void Update() {
        if (Suspended || loader.IsLoading || !loader.HasData) { Cancel(); return; }
        if (historyFile != loader.CurrentFile) { // データを入れ替えたら、前のデータの場所へは戻らない
            historyFile = loader.CurrentFile;
            history.Clear();
        }

        if (pending) {
            if (Time.unscaledTime >= moveAt) Arrive();
            return;
        }

        if (jumpAction.WasPressedThisFrame()) { aiming = true; aimDir = AimRay().direction; }
        if (aiming) {
            // 離したフレームは指の動きで狙いがずれるので、直前に表示していた場所へ飛ぶ
            if (!jumpAction.IsPressed()) {
                aiming = false;
                ShowMarker(false);
                if (hasTarget) {
                    Remember(loader.WorldToCloud(head.position));
                    Go(loader.WorldToCloud(Landing(target)));
                    Debug.Log($"Jump to {loader.WorldToCloud(target)} (distance {Vector3.Distance(head.position, target):F0} m), landing {destination}, mode {ModeName}");
                }
                return;
            }
            if (modeAction.WasPressedThisFrame()) standAtTarget = !standAtTarget;
            Aim();
            return;
        }

        if (backAction.WasPressedThisFrame() && history.Count > 0) {
            Vector3 p = history[history.Count - 1];
            history.RemoveAt(history.Count - 1);
            Go(p);
            Debug.Log($"Jump back to {p}");
        }
    }

    static bool UsingMouse => !UnityEngine.XR.XRSettings.isDeviceActive && Mouse.current != null && Camera.main;

    Ray AimRay() {
        if (UsingMouse)
            return Camera.main.ScreenPointToRay(Mouse.current.position.ReadValue());
        return new Ray(hand.position, hand.forward);
    }

    void Aim() {
        var ray = AimRay();
        aimDir = Vector3.Slerp(aimDir, ray.direction, 1f - Mathf.Exp(-Time.unscaledDeltaTime / aimSmoothTime));
        ray = new Ray(ray.origin, aimDir);
        hasTarget = loader.Raycast(ray, maxDistance, out target);
        DrawMarker(ray);
    }

    // ジャンプ後の目の位置。指した場所に立つか、手前の上空（そのまま前を見れば、指した場所がやや下に見える）
    Vector3 Landing(Vector3 t) {
        // 点は中心から上にもはみ出して見えるので、その分も足して、見えている表面からの高さにする
        if (standAtTarget) return new Vector3(t.x, loader.SurfaceHeight(t) + eyeHeight + loader.PointHalfSize, t.z);
        Vector3 from = head.position;
        float dist = Vector3.Distance(from, t);
        Vector3 dir = (t - from) / Mathf.Max(dist, 1e-3f);
        Vector3 p = t - new Vector3(dir.x, 0, dir.z) * Mathf.Min(maxBack, dist * 0.4f);
        p.y = t.y + Mathf.Clamp(dist * 0.3f, 2f, maxHeight);
        if (loader.HighestAround(p, 10f, out float top)) p.y = Mathf.Max(p.y, top + clearance);
        return p;
    }

    void Remember(Vector3 p) {
        history.Add(p);
        if (history.Count > MaxHistory) history.RemoveAt(0);
    }

    void Go(Vector3 headPosition) {
        destination = headPosition;
        pending = true;
        bool fade = vignette && vignette.isActiveAndEnabled;
        if (fade) vignette.BeginTunnelingVignette(this);
        moveAt = Time.unscaledTime + (fade ? fadeTime : 0f);
    }

    void Arrive() {
        pending = false;
        rig.position += loader.CloudToWorld(destination) - head.position;
        if (fly) fly.Stop();
        if (vignette) vignette.EndTunnelingVignette(this);
    }

    void Cancel() {
        if (pending && vignette) vignette.EndTunnelingVignette(this);
        aiming = hasTarget = pending = false;
        ShowMarker(false);
    }

    // ---- 印（光線・輪・棒・距離） ----

    void BuildMarker() {
        material = new Material(overlayShader);
        beam = NewLine("JumpBeam", 2, false);
        ring = NewLine("JumpRing", RingSegments, true);
        pole = NewLine("JumpPole", 2, false);
        var go = new GameObject("JumpDistance");
        go.transform.SetParent(transform, false);
        label = go.AddComponent<TextMesh>();
        label.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        label.fontSize = 64;
        label.anchor = TextAnchor.LowerCenter;
        label.alignment = TextAlignment.Center;
        label.color = Color.yellow;
        go.GetComponent<MeshRenderer>().sharedMaterial = label.font.material;
        ShowMarker(false);
    }

    LineRenderer NewLine(string name, int points, bool loop) {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        var line = go.AddComponent<LineRenderer>();
        line.sharedMaterial = material;
        line.useWorldSpace = true;
        line.positionCount = points;
        line.loop = loop;
        line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        return line;
    }

    void ShowMarker(bool on) {
        beam.enabled = on && !UsingMouse; // マウスのときは目の位置から出るので描かない
        ring.enabled = pole.enabled = on && hasTarget;
        label.gameObject.SetActive(on && hasTarget);
    }

    void DrawMarker(Ray ray) {
        ShowMarker(true);
        Color c = hasTarget ? Color.yellow : new Color(1f, 0.35f, 0.3f);
        Vector3 toEnd = hasTarget ? target - ray.origin : ray.direction * BeamLength;
        float beamLength = Mathf.Min(BeamLength, toEnd.magnitude);
        beam.startColor = beam.endColor = c;
        beam.startWidth = 0.004f;
        beam.endWidth = 0.004f + beamLength * 0.0015f; // 先のほうでも見える太さにする
        beam.SetPosition(0, ray.origin);
        beam.SetPosition(1, ray.origin + toEnd.normalized * beamLength);
        if (!hasTarget) return;
        float endDist = Vector3.Distance(head.position, target);

        // 印は距離に比例した大きさにして、どの距離でも同じくらいの大きさに見せる
        float r = Mathf.Max(0.5f, endDist * 0.02f), h = r * 3f, w = endDist * 0.003f;
        ring.startColor = ring.endColor = pole.startColor = pole.endColor = c;
        ring.startWidth = ring.endWidth = pole.startWidth = pole.endWidth = w;
        for (int i = 0; i < RingSegments; i++) {
            float a = i * 2f * Mathf.PI / RingSegments;
            ring.SetPosition(i, target + new Vector3(Mathf.Cos(a) * r, 0, Mathf.Sin(a) * r));
        }
        Vector3 topPos = target + Vector3.up * h;
        pole.SetPosition(0, target);
        pole.SetPosition(1, topPos);
        label.text = (endDist >= 1000f ? $"{endDist / 1000f:F1} km" : $"{endDist:F0} m") + $"\n<size=40>{ModeName}{(standAtTarget ? $" {eyeHeight:F1} m" : "")} (A)</size>";
        label.characterSize = endDist * 0.005f;
        label.transform.position = topPos + Vector3.up * (r * 0.3f);
        label.transform.rotation = Quaternion.LookRotation(label.transform.position - head.position, Vector3.up);
    }
}
