using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Comfort;

// 酔いにくい飛行移動
//  右スティック 上下：前進・後退。進み始めた時の右手の向きへ進み、手を左右に向けると
//  視界と進行方向が一緒に回る（ハンドル操作）。上下は手の傾きで上昇・下降
//  （右スティックの左右は使わない）
//  左スティック 左右：その場で向きを変える
// 向きの変更はすべて滑らか（連続回転）。移動・回転中はトンネリングをかける
public class FlyLocomotion : MonoBehaviour, ITunnelingVignetteProvider
{
    [SerializeField] Transform rig;             // XR Origin
    [SerializeField] Transform head;            // Main Camera（回転の中心）
    [SerializeField] Transform moveHand;        // 移動方向の基準（右手コントローラー）
    [SerializeField] TunnelingVignetteController vignette;

    [SerializeField] float moveSpeed = 30f;     // m/s
    [SerializeField] float turnSpeed = 45f;     // 度/秒
    [SerializeField] float deadZone = 0.15f;
    [SerializeField] float accelTime = 0.3f;    // 速度が目標に近づく時間（急な加減速を避ける）

    // 進行方向に視界を回り込ませる：前進を始めた時のコントローラーの向きを基準に、
    // そこから手を左右に向けた分だけ旋回する（首の向きには影響されない）
    [SerializeField] bool alignViewToHand = true;
    [SerializeField] float alignDeadAngle = 10f;  // これ以内のずれでは回らない（手ぶれ対策）
    [SerializeField] float alignGain = 1.0f;      // ずれ1度あたりの旋回速度（度/秒）
    [SerializeField] float alignMaxSpeed = 45f;   // 回り込みの最大速度（度/秒）

    [SerializeField] VignetteParameters m_VignetteParameters = new VignetteParameters
    {
        apertureSize = 0.6f,
        featheringEffect = 0.5f,   // 縁のぼかしを広めにして、円の外側の境目を目立たなくする
        easeInTime = 0.3f,
        easeOutTime = 0.3f,
        easeInTimeLock = false,
        easeOutDelayTime = 0f,
        vignetteColor = Color.black,
        vignetteColorBlend = Color.black,
        apertureVerticalPosition = 0f,
    };
    public VignetteParameters vignetteParameters => m_VignetteParameters;

    InputAction rightStick;
    InputAction leftStick;
    Vector3 velocity;
    float yawSpeed;
    bool vignetteOn;
    bool steering;
    float steerRefYaw;   // 前進開始時の右手の向き（リグ基準のヨー角）

    void Awake()
    {
        rightStick = new InputAction("RightStick", InputActionType.Value);
        rightStick.AddBinding("<XRController>{RightHand}/{Primary2DAxis}");
        rightStick.AddCompositeBinding("2DVector")
            .With("Up", "<Keyboard>/upArrow").With("Down", "<Keyboard>/downArrow")
            .With("Left", "<Keyboard>/leftArrow").With("Right", "<Keyboard>/rightArrow");

        leftStick = new InputAction("LeftStick", InputActionType.Value);
        leftStick.AddBinding("<XRController>{LeftHand}/{Primary2DAxis}");
        leftStick.AddCompositeBinding("2DVector")
            .With("Left", "<Keyboard>/q").With("Right", "<Keyboard>/e");
    }

    void OnEnable() { rightStick.Enable(); leftStick.Enable(); }

    void OnDisable()
    {
        rightStick.Disable();
        leftStick.Disable();
        SetVignette(false);
    }

    void Update()
    {
        Vector2 r = ApplyDeadZone(rightStick.ReadValue<Vector2>());
        Vector2 l = ApplyDeadZone(leftStick.ReadValue<Vector2>());
        float dt = Time.deltaTime;
        float k = accelTime > 0 ? 1f - Mathf.Exp(-dt / accelTime) : 1f;

        // 向きの変更：左スティック左右（その場）＋進みながら手を左右に向けた分（ハンドル操作）
        float targetYaw = l.x * turnSpeed;
        bool pushing = Mathf.Abs(r.y) > 0f;
        bool steer = alignViewToHand && moveHand;
        if (steer)
        {
            if (pushing && !steering) steerRefYaw = HandLocalYaw();
            steering = pushing;
            if (pushing) targetYaw += AlignYawSpeed() * Mathf.Abs(r.y);
        }

        // 前進・後退
        //  ハンドル操作のときは、進み始めた時の手の水平方向（体に対して固定）へ進む。
        //  手を左右に向けると体ごと回るので、視界と進行方向が一緒に回り、横へずれない。上下は手の傾きに従う
        Transform basis = moveHand ? moveHand : head;
        Vector3 dir = basis.forward;
        if (steer && steering)
        {
            float pitch = Mathf.Asin(Mathf.Clamp(basis.forward.y, -1f, 1f)) * Mathf.Rad2Deg;
            dir = rig.rotation * Quaternion.Euler(-pitch, steerRefYaw, 0f) * Vector3.forward;
        }
        Vector3 targetVel = dir * (r.y * moveSpeed);
        velocity = Vector3.Lerp(velocity, targetVel, k);
        if (velocity.sqrMagnitude > 1e-4f) rig.position += velocity * dt;

        yawSpeed = Mathf.Lerp(yawSpeed, targetYaw, k);
        if (Mathf.Abs(yawSpeed) > 0.05f)
        {
            Vector3 pivot = head ? head.position : rig.position;
            rig.RotateAround(pivot, Vector3.up, yawSpeed * dt);
        }

        bool moving = Mathf.Abs(r.y) > 0f || Mathf.Abs(l.x) > 0f;
        SetVignette(moving);
    }

    // 勢いを消す（ジャンプした直後に流れないように）
    public void Stop()
    {
        velocity = Vector3.zero;
        yawSpeed = 0f;
    }

    // リグ（体）を基準にした右手の水平方向の角度。リグが回転しても変わらない
    float HandLocalYaw()
    {
        Vector3 c = Vector3.ProjectOnPlane(rig.InverseTransformDirection(moveHand.forward), Vector3.up);
        if (c.sqrMagnitude < 1e-4f) return steerRefYaw;
        return Mathf.Atan2(c.x, c.z) * Mathf.Rad2Deg;
    }

    // 前進開始時の向きからの右手のずれで、回り込みの旋回速度を求める
    float AlignYawSpeed()
    {
        float diff = Mathf.DeltaAngle(steerRefYaw, HandLocalYaw());
        float excess = Mathf.Sign(diff) * Mathf.Max(0f, Mathf.Abs(diff) - alignDeadAngle);
        return Mathf.Clamp(excess * alignGain, -alignMaxSpeed, alignMaxSpeed);
    }

    Vector2 ApplyDeadZone(Vector2 v)
    {
        float m = v.magnitude;
        if (m < deadZone) return Vector2.zero;
        return v.normalized * Mathf.InverseLerp(deadZone, 1f, Mathf.Min(m, 1f));
    }

    void SetVignette(bool on)
    {
        if (on == vignetteOn || !vignette) return;
        vignetteOn = on;
        if (on) vignette.BeginTunnelingVignette(this);
        else vignette.EndTunnelingVignette(this);
    }
}
