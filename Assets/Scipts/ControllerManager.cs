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
    [SerializeField] float step = 10f;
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
    private int defaultFontSize;
    private FlyLocomotion locomotion;
    const int VisibleRows = 12;
    // 一覧表示中は、文字の枠をパネル全体に広げて大きな文字で表示する
    [SerializeField] Vector2 selectorTextSize = new Vector2(8800, 6000);
    [SerializeField] int selectorFontSize = 260;
    private Vector2 defaultTextSize;
    private TextAnchor defaultAlignment;
    private GameObject selectorBackground; // 一覧の後ろに敷く半透明の背景
    // 情報パネル（B ボタン）：元の背景を少し広げて表示する
    [SerializeField] Vector2 infoPanelSize = new Vector2(300, 125);
    [SerializeField] Vector2 infoTextSize = new Vector2(2900, 1200);
    private RectTransform panelRect;   // 文字の後ろの元の背景（Panel）
    private Image panelImage;
    private Vector2 defaultPanelSize;

    // X/Y：左手コントローラー、B：右手コントローラー
    private InputAction smallerAction;
    private InputAction largerAction;
    private InputAction toggleAction;
    // 終了：左手メニューボタン／Esc（ヘッドセット側で終了しても Windows 側のアプリが残るため）
    private InputAction quitAction;
    // トンネリング（移動中の周辺減光）の ON/OFF：右手 A ボタン／T
    private InputAction vignetteAction;
    private GameObject vignette;
    // 表示の比較用：左スティック押し込み／M で MSAA（なし→2x→4x）、右スティック押し込み／P で 1ピクセルあたりの点数（4→6→間引きなし）
    private InputAction msaaAction;
    private InputAction densityAction;
    private InputAction farAction;

    void Awake() {
        smallerAction = new InputAction("Smaller", InputActionType.Button);
        smallerAction.AddBinding("<XRController>{LeftHand}/primaryButton");
        smallerAction.AddBinding("<Keyboard>/x");

        largerAction = new InputAction("Larger", InputActionType.Button);
        largerAction.AddBinding("<XRController>{LeftHand}/secondaryButton");
        largerAction.AddBinding("<Keyboard>/y");

        toggleAction = new InputAction("ToggleUI", InputActionType.Button);
        toggleAction.AddBinding("<XRController>{RightHand}/secondaryButton");
        toggleAction.AddBinding("<Keyboard>/b");

        quitAction = new InputAction("Quit", InputActionType.Button);
        quitAction.AddBinding("<XRController>{LeftHand}/menuButton");
        quitAction.AddBinding("<Keyboard>/escape");

        vignetteAction = new InputAction("ToggleVignette", InputActionType.Button);
        vignetteAction.AddBinding("<XRController>{RightHand}/primaryButton");
        vignetteAction.AddBinding("<Keyboard>/t");

        msaaAction = new InputAction("CycleMsaa", InputActionType.Button);
        msaaAction.AddBinding("<XRController>{LeftHand}/{Primary2DAxisClick}");
        msaaAction.AddBinding("<Keyboard>/m");

        densityAction = new InputAction("CycleDensity", InputActionType.Button);
        densityAction.AddBinding("<XRController>{RightHand}/{Primary2DAxisClick}");
        densityAction.AddBinding("<Keyboard>/p");

        farAction = new InputAction("CycleFarDistance", InputActionType.Button);
        farAction.AddBinding("<XRController>{RightHand}/{GripButton}");
        farAction.AddBinding("<Keyboard>/f");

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
        toggleAction.Enable();
        quitAction.Enable();
        vignetteAction.Enable();
        msaaAction.Enable();
        densityAction.Enable();
        farAction.Enable();
        selectorAction.Enable();
        navAction.Enable();
        confirmAction.Enable();
    }

    void OnDisable() {
        smallerAction.Disable();
        largerAction.Disable();
        toggleAction.Disable();
        quitAction.Disable();
        vignetteAction.Disable();
        msaaAction.Disable();
        densityAction.Disable();
        farAction.Disable();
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
            OpenSelector();
            return;
        }

        if (vignetteAction.WasPressedThisFrame()) {
            ToggleVignette();
        }

        if (msaaAction.WasPressedThisFrame()) {
            loader.CycleMsaa();
            ShowInfoPanel();
        }

        if (densityAction.WasPressedThisFrame()) {
            loader.CyclePointsPerPixel();
            ShowInfoPanel();
        }

        if (farAction.WasPressedThisFrame()) {
            loader.CycleFarDistance();
            ShowInfoPanel();
        }

        if (smallerAction.WasPressedThisFrame()) {
            loader.PointRadius = Mathf.Max(0, loader.PointRadius - step);
            ShowInfoPanel();
        }

        if (largerAction.WasPressedThisFrame()) {
            loader.PointRadius = Mathf.Min(1000, loader.PointRadius + step);
            ShowInfoPanel();
        }

        // 以前は開く処理と閉じる処理が同時に動いていたため、開閉の切り替えにする
        if (toggleAction.WasPressedThisFrame()) {
            if (panelCanvas.activeSelf) {
                panelCanvas.SetActive(false);
            } else {
                ShowInfoPanel();
            }
        }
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
        navRepeatAt = 0;
        PlacePanelInFront();
        RenderSelector();
    }

    private void CloseSelector() {
        selecting = false;
        if (locomotion) locomotion.enabled = true;
        RestoreTextLayout();
        panelCanvas.SetActive(false);
    }

    private void UpdateSelector() {
        // 起動直後はヘッドセットの位置がまだ反映されていないため、しばらく頭の位置に合わせて置き直す
        if (Time.timeSinceLevelLoad < 3f) PlacePanelInFront();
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
        string tunneling = vignette ? (vignette.activeSelf ? "ON" : "OFF") : "ON";
        string msaa = loader.Msaa <= 1 ? "OFF" : loader.Msaa + "x";
        UseInfoLayout();
        string data = System.IO.Path.GetFileNameWithoutExtension(loader.CurrentFile);
        panelText.text = $"Data: {data} (L-Grip)\nPoint Size: {loader.PointRadius}\nTunneling: {tunneling} (A)\nMSAA: {msaa} (L-Stick click)\nPoints/Pixel: {(loader.PointsPerPixel > 0 ? loader.PointsPerPixel.ToString() : "ALL")} (R-Stick click)\nFar Thinning: {(loader.FarDistance > 0 ? loader.FarDistance + "m" : "OFF")} (R-Grip)\n(Press B to close)   v{Application.version}";
    }
}
