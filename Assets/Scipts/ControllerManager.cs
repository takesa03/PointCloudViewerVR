using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Comfort;

// 点のサイズ変更、表示 UI の開閉、点群データの選択（VR コントローラーとキーボードの両対応）
public class ControllerManager : MonoBehaviour {

    [SerializeField] PointCloudLoader loader;
    [SerializeField] GameObject panelCanvas; // 文字パネル（ワールド空間の Canvas）
    [SerializeField] Text panelText;
    [SerializeField] string defaultFile = "fsw_export_0.3"; // 起動時の一覧で最初に選んでおくデータ
    [SerializeField] float step = 10f;              // 点の大きさを1回で変える量
    [SerializeField] float holdDelay = 0.4f;        // 長押しとみなすまでの時間（秒）
    [SerializeField] float holdRate = 0.8f;         // 長押し中に1秒で変える割合（大きいほど速く変わる）
    [SerializeField] float panelDistance = 1.0f; // パネルを表示する距離（m）

    // データ選択：起動時と、左グリップ／L で一覧を開く。スティック上下／矢印で選び、左トリガー（または A）／Enter で読み込み、B で閉じる
    private InputAction selectorAction;
    private InputAction navAction;
    private InputAction confirmAction;
    private bool selecting;
    private string[] files = new string[0];
    private int selected;
    private float navRepeatAt;
    private bool wasLoading;
    private bool panelPinned;      // 起動時の一覧の位置を固定したか
    private float trackedTime;
    private int trackedFrames;
    // 情報パネルの FPS 表示（0.5 秒ごとの平均）
    private bool infoShown;
    private int fpsFrames;
    private float fpsTime;
    private float fps;
    private int defaultFontSize;
    private FlyLocomotion locomotion;
    private JumpLocomotion jump;
    const int VisibleRows = 12;
    // 一覧表示中は、文字の枠をパネル全体に広げて大きな文字で表示する
    [SerializeField] Vector2 selectorTextSize = new Vector2(8800, 6000);
    [SerializeField] int selectorFontSize = 260;
    private Vector2 defaultTextSize;
    private TextAnchor defaultAlignment;
    private GameObject selectorBackground; // 一覧の後ろに敷く半透明の背景
    // 情報パネル（B ボタン）：元の背景を少し広げて表示する
    [SerializeField] Vector2 infoPanelSize = new Vector2(300, 196);
    [SerializeField] Vector2 infoTextSize = new Vector2(2900, 1890);
    private RectTransform panelRect;   // 文字の後ろの元の背景（Panel）
    private Image panelImage;
    private Vector2 defaultPanelSize;

    // X/Y：左手コントローラー、B：右手コントローラー
    private InputAction smallerAction;
    private InputAction largerAction;
    private InputAction shapeAction; // 点の形：X と Y の同時押し／C
    private float sizeHoldStart, sizeAtPress, sizeExact;
    private bool sizeLocked;         // 同時押しのあと、両方離すまで大きさを変えない
    private InputAction toggleAction;
    // 終了：左手メニューボタン／Esc（ヘッドセット側で終了しても Windows 側のアプリが残るため）
    private InputAction quitAction;
    // トンネリング（移動中の周辺減光）の ON/OFF：右手 A ボタン／T
    private InputAction vignetteAction;
    private GameObject vignette;
    private bool vignetteToggled;    // いま押している A でトンネリングを切り替えたか
    // 面の向きで付ける明暗（なし→弱→中）：A と B の同時押し／N
    private InputAction lightAction;
    // 表示の比較用：左スティック押し込み／M で MSAA（なし→2x→4x）、右スティック押し込み／P で 1ピクセルあたりの点数（4→6→間引きなし）
    private InputAction msaaAction;
    private InputAction densityAction;
    private InputAction farAction;
    // 点群の種類ごとの表示：右グリップを握ったまま A／1 で元の点群、右グリップ + B／2 で補った壁の点。
    // 右グリップだけを押して離したときは、これまでどおり遠景の間引きを切り替える
    private InputAction originalAction, wallsAction;
    // ジャンプで立ったときの目の高さ：右グリップを握ったまま X／3 で低く、右グリップ + Y／4 で高く（0.1 m ずつ）
    private InputAction eyeLowerAction, eyeHigherAction;
    const float EyeHeightStep = 0.1f;
    private bool farHeld;

    void Awake() {
        smallerAction = new InputAction("Smaller", InputActionType.Button);
        smallerAction.AddBinding("<XRController>{LeftHand}/primaryButton");
        smallerAction.AddBinding("<Keyboard>/x");

        largerAction = new InputAction("Larger", InputActionType.Button);
        largerAction.AddBinding("<XRController>{LeftHand}/secondaryButton");
        largerAction.AddBinding("<Keyboard>/y");

        shapeAction = new InputAction("CycleShape", InputActionType.Button);
        shapeAction.AddBinding("<Keyboard>/c");

        toggleAction = new InputAction("ToggleUI", InputActionType.Button);
        toggleAction.AddBinding("<XRController>{RightHand}/secondaryButton");
        toggleAction.AddBinding("<Keyboard>/b");

        quitAction = new InputAction("Quit", InputActionType.Button);
        quitAction.AddBinding("<XRController>{LeftHand}/menuButton");
        quitAction.AddBinding("<Keyboard>/escape");

        vignetteAction = new InputAction("ToggleVignette", InputActionType.Button);
        vignetteAction.AddBinding("<XRController>{RightHand}/primaryButton");
        vignetteAction.AddBinding("<Keyboard>/t");

        lightAction = new InputAction("CycleLighting", InputActionType.Button);
        lightAction.AddBinding("<Keyboard>/n");

        msaaAction = new InputAction("CycleMsaa", InputActionType.Button);
        msaaAction.AddBinding("<XRController>{LeftHand}/{Primary2DAxisClick}");
        msaaAction.AddBinding("<Keyboard>/m");

        densityAction = new InputAction("CycleDensity", InputActionType.Button);
        densityAction.AddBinding("<XRController>{RightHand}/{Primary2DAxisClick}");
        densityAction.AddBinding("<Keyboard>/p");

        farAction = new InputAction("CycleFarDistance", InputActionType.Button);
        farAction.AddBinding("<XRController>{RightHand}/{GripButton}");
        farAction.AddBinding("<Keyboard>/f");

        originalAction = new InputAction("ToggleOriginal", InputActionType.Button);
        originalAction.AddBinding("<Keyboard>/1");

        wallsAction = new InputAction("ToggleWalls", InputActionType.Button);
        wallsAction.AddBinding("<Keyboard>/2");

        eyeLowerAction = new InputAction("EyeLower", InputActionType.Button);
        eyeLowerAction.AddBinding("<Keyboard>/3");

        eyeHigherAction = new InputAction("EyeHigher", InputActionType.Button);
        eyeHigherAction.AddBinding("<Keyboard>/4");

        selectorAction = new InputAction("OpenSelector", InputActionType.Button);
        selectorAction.AddBinding("<XRController>{LeftHand}/{GripButton}");
        selectorAction.AddBinding("<Keyboard>/l");

        navAction = new InputAction("SelectorNav", InputActionType.Value);
        navAction.AddBinding("<XRController>{RightHand}/{Primary2DAxis}");
        navAction.AddBinding("<XRController>{LeftHand}/{Primary2DAxis}");
        navAction.AddCompositeBinding("2DVector")
            .With("Up", "<Keyboard>/upArrow").With("Down", "<Keyboard>/downArrow");

        confirmAction = new InputAction("SelectorConfirm", InputActionType.Button);
        confirmAction.AddBinding("<XRController>{RightHand}/primaryButton");
        confirmAction.AddBinding("<XRController>{LeftHand}/{TriggerButton}");
        confirmAction.AddBinding("<Keyboard>/enter");
    }

    void Start() {
        defaultFontSize = panelText.fontSize;
        defaultTextSize = panelText.rectTransform.sizeDelta;
        defaultAlignment = panelText.alignment;
        panelRect = panelText.rectTransform.parent as RectTransform;
        panelImage = panelRect ? panelRect.GetComponent<Image>() : null;
        if (panelRect) defaultPanelSize = panelRect.sizeDelta;
        locomotion = FindAnyObjectByType<FlyLocomotion>();
        jump = FindAnyObjectByType<JumpLocomotion>();
        // 起動引数 -pts があればそのファイルを読み込む。なければデータの一覧を出して選んでもらう
        string arg = PointCloudLoader.CommandLineFile();
        if (arg != null) loader.Load(arg);
        else OpenSelector();
    }

    // パネルを、目の高さで見ている方向の少し先に置く（水平方向だけ追従）
    private void PlacePanelInFront() {
        var cam = Camera.main;
        if (!cam || !panelCanvas) return;
        Vector3 fwd = cam.transform.forward;
        fwd.y = 0;
        if (fwd.sqrMagnitude < 1e-4f) fwd = cam.transform.up; // 真下・真上を見ているとき
        fwd.y = 0;
        fwd.Normalize();
        panelCanvas.transform.position = cam.transform.position + fwd * panelDistance;
        panelCanvas.transform.rotation = Quaternion.LookRotation(fwd, Vector3.up);
    }

    void OnEnable() {
        smallerAction.Enable();
        largerAction.Enable();
        shapeAction.Enable();
        toggleAction.Enable();
        quitAction.Enable();
        vignetteAction.Enable();
        lightAction.Enable();
        msaaAction.Enable();
        densityAction.Enable();
        farAction.Enable();
        originalAction.Enable();
        wallsAction.Enable();
        eyeLowerAction.Enable();
        eyeHigherAction.Enable();
        selectorAction.Enable();
        navAction.Enable();
        confirmAction.Enable();
    }

    void OnDisable() {
        smallerAction.Disable();
        largerAction.Disable();
        shapeAction.Disable();
        toggleAction.Disable();
        quitAction.Disable();
        vignetteAction.Disable();
        lightAction.Disable();
        msaaAction.Disable();
        densityAction.Disable();
        farAction.Disable();
        originalAction.Disable();
        wallsAction.Disable();
        eyeLowerAction.Disable();
        eyeHigherAction.Disable();
        selectorAction.Disable();
        navAction.Disable();
        confirmAction.Disable();
    }

    void Update() {
        if (quitAction.WasPressedThisFrame()) {
            Debug.Log("Quit requested");
            Application.Quit();
            return;
        }

        UpdateFps();

        if (selecting) {
            UpdateSelector();
            return;
        }

        // 読み込み中は進み具合を表示し、パネルを頭の向きに追従させる
        if (loader.IsLoading) {
            wasLoading = true;
            var pr = loader.Progress;
            ShowText($"Loading {System.IO.Path.GetFileNameWithoutExtension(loader.CurrentFile)} ...\n{pr.stage}  {pr.value * 100f:F0}%\n(please wait)");
            PlacePanelInFront();
            return;
        }
        if (wasLoading) {
            wasLoading = false;
            if (loader.LastError != null) { OpenSelector(); return; } // 失敗したら一覧に戻る
            panelCanvas.SetActive(false);
        }
        if (!loader.HasData) return;

        if (selectorAction.WasPressedThisFrame()) {
            farHeld = false;
            OpenSelector();
            return;
        }

        // ジャンプ先を狙っている間の A は、着地のしかたの切り替え（JumpLocomotion）に使う
        bool aiming = jump && jump.Aiming;
        bool pressA = vignetteAction.WasPressedThisFrame(), pressB = toggleAction.WasPressedThisFrame();
        if (farAction.WasPressedThisFrame()) farHeld = true;
        bool gripA = false, gripB = false;
        if (!aiming && farAction.IsPressed()) {
            gripA = pressA;
            gripB = pressB;
            pressA = pressB = false;
        }
        if (gripA || originalAction.WasPressedThisFrame()) {
            loader.ToggleOriginal();
            ShowInfoPanel();
        }
        if (gripB || wallsAction.WasPressedThisFrame()) {
            loader.ToggleWalls();
            ShowInfoPanel();
        }
        if (gripA || gripB) farHeld = false; // グリップを離したときに、遠景の間引きを切り替えない
        bool both = !aiming && ((pressA && toggleAction.IsPressed()) || (pressB && vignetteAction.IsPressed()));
        if (both) {
            // 先に押した A でトンネリングが変わっていたら元に戻す
            if (!pressA && vignetteToggled) ToggleVignette();
            vignetteToggled = false;
        } else if (pressA) {
            vignetteToggled = !aiming;
            if (!aiming) ToggleVignette();
        }
        if (both || lightAction.WasPressedThisFrame()) {
            loader.CycleLighting();
            ShowInfoPanel();
        }

        if (msaaAction.WasPressedThisFrame()) {
            loader.CycleMsaa();
            ShowInfoPanel();
        }

        if (densityAction.WasPressedThisFrame()) {
            loader.CyclePointsPerPixel();
            ShowInfoPanel();
        }

        if (farHeld && farAction.WasReleasedThisFrame()) {
            farHeld = false;
            loader.CycleFarDistance();
            ShowInfoPanel();
        }

        if (!UpdateEyeHeight()) UpdatePointSize();

        // 以前は開く処理と閉じる処理が同時に動いていたため、開閉の切り替えにする
        if (pressB && !both) {
            if (panelCanvas.activeSelf) {
                panelCanvas.SetActive(false);
            } else {
                ShowInfoPanel();
            }
        }
    }

    // 目の高さを変える。右グリップと X/Y を組み合わせている間は true（点の大きさは変えない）
    private bool UpdateEyeHeight() {
        if (!jump) return false;
        bool grip = farAction.IsPressed() && !jump.Aiming;
        bool x = smallerAction.IsPressed(), y = largerAction.IsPressed();
        float dir = 0f;
        if (eyeLowerAction.WasPressedThisFrame() || (grip && !y && smallerAction.WasPressedThisFrame())) dir = -1f;
        if (eyeHigherAction.WasPressedThisFrame() || (grip && !x && largerAction.WasPressedThisFrame())) dir = 1f;
        if (dir != 0f) {
            jump.ChangeEyeHeight(dir * EyeHeightStep);
            ShowInfoPanel();
        }
        if (!grip || !(x || y)) return false;
        farHeld = false;   // グリップを離したときに、遠景の間引きを切り替えない
        sizeLocked = true; // 先にグリップを離しても、X/Y を離すまで点の大きさを変えない
        return true;
    }

    // X/Y：押すたびに少しずつ、長押しで連続して点の大きさを変える。同時押しで点の形を切り替える
    private void UpdatePointSize() {
        if (shapeAction.WasPressedThisFrame()) CycleShape();

        bool down = smallerAction.IsPressed(), up = largerAction.IsPressed();
        if (!down && !up) { sizeLocked = false; return; }
        if (sizeLocked) return;
        if (down && up) {
            // 2つ目を押すまでに変わった分を戻してから切り替える
            loader.PointRadius = sizeAtPress;
            sizeLocked = true;
            CycleShape();
            return;
        }

        float dir = up ? 1f : -1f;
        if (smallerAction.WasPressedThisFrame() || largerAction.WasPressedThisFrame()) {
            sizeAtPress = loader.PointRadius;
            sizeHoldStart = Time.unscaledTime;
            sizeExact = SetPointSize(loader.PointRadius + dir * step);
        } else if (Time.unscaledTime - sizeHoldStart >= holdDelay) {
            // 大きいほど速く変え、10 から 5000 まで無理なく届くようにする
            sizeExact += dir * Mathf.Max(100f, sizeExact * holdRate) * Time.unscaledDeltaTime;
            sizeExact = Mathf.Clamp(sizeExact, step, PointCloudLoader.MaxPointRadius);
            SetPointSize(Mathf.Round(sizeExact / step) * step);
        }
    }

    private float SetPointSize(float value) {
        value = Mathf.Clamp(value, step, PointCloudLoader.MaxPointRadius);
        if (value != loader.PointRadius || !infoShown) {
            loader.PointRadius = value;
            ShowInfoPanel();
        }
        return value;
    }

    private void CycleShape() {
        loader.CycleShape();
        ShowInfoPanel();
    }

    private void UpdateFps() {
        fpsFrames++;
        fpsTime += Time.unscaledDeltaTime;
        if (fpsTime < 0.5f) return;
        fps = fpsFrames / fpsTime;
        fpsFrames = 0;
        fpsTime = 0f;
        if (infoShown && panelCanvas.activeSelf) panelText.text = InfoText();
    }

    // ---- データ選択 ----

    private void OpenSelector() {
        files = PointCloudLoader.ListDataFiles();
        // 表示中のファイル、なければ既定のファイルを選んだ状態で開く
        string current = loader.CurrentFile ?? PointCloudLoader.ResolveDataPath(defaultFile);
        selected = Mathf.Max(0, System.Array.FindIndex(files, f =>
            string.Equals(System.IO.Path.GetFullPath(f), System.IO.Path.GetFullPath(current), System.StringComparison.OrdinalIgnoreCase)));
        selecting = true;
        if (locomotion) locomotion.enabled = false; // 選択中はスティックを一覧の操作に使う
        if (jump) jump.Suspended = true;            // トリガーは決定に使う
        navRepeatAt = 0;
        PlacePanelInFront();
        RenderSelector();
    }

    private void CloseSelector() {
        selecting = false;
        if (locomotion) locomotion.enabled = true;
        if (jump) jump.Suspended = false;
        RestoreTextLayout();
        panelCanvas.SetActive(false);
    }

    // 起動直後はヘッドセットの位置がまだ反映されていないため、位置が取れるまで頭に合わせて置き直し、取れたらすぐ固定する
    private void PinStartupPanel() {
        if (panelPinned) return;
        PlacePanelInFront();
        bool ready = !UnityEngine.XR.XRSettings.isDeviceActive;
        if (!ready) {
            var hmd = UnityEngine.XR.InputDevices.GetDeviceAtXRNode(UnityEngine.XR.XRNode.Head);
            ready = hmd.isValid && hmd.TryGetFeatureValue(UnityEngine.XR.CommonUsages.isTracked, out bool tracked) && tracked;
        }
        trackedTime = ready ? trackedTime + Time.unscaledDeltaTime : 0f;
        trackedFrames = ready ? trackedFrames + 1 : 0;
        if ((trackedFrames >= 5 && trackedTime >= 0.2f) || Time.timeSinceLevelLoad >= 3f) {
            panelPinned = true;
            Debug.Log($"Startup panel pinned at {Time.timeSinceLevelLoad:F2}s (tracked={ready})");
        }
    }

    private void UpdateSelector() {
        PinStartupPanel();
        bool canCancel = loader.HasData; // 何も表示していないときは閉じられない
        if (canCancel && (toggleAction.WasPressedThisFrame() || selectorAction.WasPressedThisFrame())) {
            CloseSelector();
            return;
        }
        if (files.Length == 0) return;

        // スティックを倒すと1つ移動、倒し続けると一定間隔で送る
        float y = navAction.ReadValue<Vector2>().y;
        int dir = y > 0.6f ? -1 : y < -0.6f ? 1 : 0;
        if (dir == 0) {
            navRepeatAt = 0;
        } else if (Time.unscaledTime >= navRepeatAt) {
            selected = Mathf.Clamp(selected + dir, 0, files.Length - 1);
            navRepeatAt = Time.unscaledTime + (navRepeatAt == 0 ? 0.4f : 0.15f);
            RenderSelector();
        }

        if (confirmAction.WasPressedThisFrame()) {
            string path = files[selected];
            selecting = false;
            if (locomotion) locomotion.enabled = true;
            if (jump) jump.Suspended = false;
            RestoreTextLayout();
            loader.Load(path);
        }
    }

    private void RenderSelector() {
        panelCanvas.SetActive(true);
        UseLargeLayout();
        var sb = new System.Text.StringBuilder();
        sb.Append($"<b>Select point cloud data</b>   <size={panelText.fontSize * 7 / 10}>PointCloudViewerVR v{Application.version}</size>\n");
        sb.Append("<color=#a0d0ff>Stick up/down : choose\nLeft trigger (or A) : load");
        if (loader.HasData) sb.Append("    B : cancel");
        sb.Append("</color>\n\n");
        if (loader.LastError != null) sb.Append($"<color=#ff8080>{loader.LastError}</color>\n");
        if (files.Length == 0) {
            sb.Append($"No .txt / .pcb files in {PointCloudLoader.DataDirectory}");
        } else {
            int first = Mathf.Clamp(selected - VisibleRows / 2, 0, Mathf.Max(0, files.Length - VisibleRows));
            int last = Mathf.Min(files.Length, first + VisibleRows);
            for (int i = first; i < last; i++) {
                string name = System.IO.Path.GetFileNameWithoutExtension(files[i]);
                long bytes = new System.IO.FileInfo(files[i]).Length;
                string size = bytes >= 1L << 30 ? $"{bytes / (double)(1L << 30):F1} GB" : $"{bytes / (double)(1L << 20):F0} MB";
                bool isCurrent = loader.CurrentFile != null && string.Equals(System.IO.Path.GetFullPath(files[i]), System.IO.Path.GetFullPath(loader.CurrentFile), System.StringComparison.OrdinalIgnoreCase);
                string kind = PcbFile.IsPcb(files[i]) ? "  [bin]" : "";
                string line = $"{(i == selected ? "> " : "   ")}{name}  ({size}){kind}{(isCurrent ? "  *" : "")}";
                sb.Append(i == selected ? $"<color=#ffff60>{line}</color>" : line).Append('\n');
            }
            sb.Append($"\n[{selected + 1}/{files.Length}]  * = current");
        }
        panelText.text = sb.ToString();
    }

    private void ShowSelectorBackground(bool on) {
        if (on && !selectorBackground) {
            // 文字と同じ位置・大きさの黒い板を、文字の手前の兄弟として作る（描画順で文字の後ろになる）
            var t = panelText.rectTransform;
            selectorBackground = new GameObject("SelectorBackground", typeof(RectTransform), typeof(Image));
            var rt = (RectTransform)selectorBackground.transform;
            rt.SetParent(t.parent, false);
            rt.SetSiblingIndex(t.GetSiblingIndex());
            rt.anchorMin = t.anchorMin; rt.anchorMax = t.anchorMax; rt.pivot = t.pivot;
            rt.anchoredPosition = t.anchoredPosition;
            rt.localPosition = t.localPosition + new Vector3(0, 0, 1);
            rt.localRotation = t.localRotation;
            rt.localScale = t.localScale;
            rt.sizeDelta = selectorTextSize + new Vector2(400, 400);
            var img = selectorBackground.GetComponent<Image>();
            img.color = new Color(0, 0, 0, 0.8f);
            img.raycastTarget = false;
        }
        if (selectorBackground) selectorBackground.SetActive(on);
    }

    // 一覧と情報パネル用：文字の枠をパネル全体に広げ、大きな文字と半透明の背景で表示する
    private void UseLargeLayout() {
        RestoreTextLayout();
        if (panelImage) panelImage.enabled = false; // 元の小さい背景は隠す
        panelText.fontSize = selectorFontSize;
        panelText.rectTransform.sizeDelta = selectorTextSize;
        panelText.alignment = TextAnchor.MiddleLeft;
        ShowSelectorBackground(true);
    }

    private void UseInfoLayout() {
        RestoreTextLayout();
        if (panelRect) panelRect.sizeDelta = infoPanelSize;
        panelText.rectTransform.sizeDelta = infoTextSize;
    }

    private void RestoreTextLayout() {
        infoShown = false;
        ShowSelectorBackground(false);
        if (panelImage) panelImage.enabled = true;
        if (panelRect) panelRect.sizeDelta = defaultPanelSize;
        panelText.fontSize = defaultFontSize;
        panelText.rectTransform.sizeDelta = defaultTextSize;
        panelText.alignment = defaultAlignment;
    }

    private void ShowText(string text) {
        panelCanvas.SetActive(true);
        RestoreTextLayout();
        panelText.text = text;
    }

    private void ToggleVignette() {
        if (!vignette) {
            var c = FindAnyObjectByType<TunnelingVignetteController>(FindObjectsInactive.Include);
            if (c) vignette = c.gameObject;
        }
        if (!vignette) return;
        vignette.SetActive(!vignette.activeSelf);
        ShowInfoPanel();
    }

    private void ShowInfoPanel() {
        if (!panelCanvas.activeSelf) PlacePanelInFront();
        panelCanvas.SetActive(true);
        UseInfoLayout();
        infoShown = true;
        panelText.text = InfoText();
    }

    private string InfoText() {
        string tunneling = vignette ? (vignette.activeSelf ? "ON" : "OFF") : "ON";
        string light = loader.Lighting.ToString();
        if (loader.Lighting != PointCloudLoader.LightMode.Off && loader.LightingProgress < 1f) light += $" {loader.LightingProgress * 100f:F0}%";
        string msaa = loader.Msaa <= 1 ? "OFF" : loader.Msaa + "x";
        string data = System.IO.Path.GetFileNameWithoutExtension(loader.CurrentFile);
        return $"FPS: {fps:F0}\nData: {data} (L-Grip)\nPoint Size: {loader.PointRadius} (X / Y)\nShape: {loader.Shape} (X + Y)   Light: {light} (A + B)\nOriginal: {(loader.ShowOriginal ? "ON" : "OFF")} (R-Grip + A)   Walls: {(!loader.HasWalls ? "none" : loader.ShowWalls ? "ON" : "OFF")} (R-Grip + B)\nTunneling: {tunneling} (A)   MSAA: {msaa} (L-Stick click)\nPoints/Pixel: {(loader.PointsPerPixel > 0 ? loader.PointsPerPixel.ToString() : "ALL")} (R-Stick click)\nFar Thinning: {(loader.FarDistance > 0 ? loader.FarDistance + "m" : "OFF")} (R-Grip)\nJump: hold R-Trigger [{(jump ? jump.ModeName : "-")}] (+A)\nJump Back: L-Trigger   Eye: {(jump ? jump.EyeHeight.ToString("F1") : "-")}m (R-Grip + X/Y)\n(Press B to close)   v{Application.version}";
    }
}
