using UnityEngine;

/// <summary>
/// 2D 平台游戏相机跟随。挂在 Main Camera 上即可，不需要 Cinemachine。
///
/// 设计取舍（都是为了「手感稳定、不出怪 bug」）：
///   1. LateUpdate + SmoothDamp：与帧率无关，30/60/144 帧表现一致。用 Lerp 乘固定系数换帧率就会变速。
///   2. 垂直死区：小幅跳跃 / 上下浮动不会让整个画面跟着抖，只有超出死区才动。
///   3. 水平前瞻：按移动方向把镜头往前推一点，跑起来能看到前方，而不是永远盯着角色后脑勺。
///   4. 开局直接吸附：少了 Start 里的一次归位，开局相机会从原点滑过来，看起来像 bug。
///   5. 只改 x/y，z 保持不动：相机 z 是 -10，写死会把 2D 排序弄乱。
///
/// 调参顺序：offset → deadZoneY / smoothTimeX → lookAheadDistance。
/// </summary>
[DisallowMultipleComponent]
public class CameraFollow : MonoBehaviour
{
    // ───────────────────────────── ① 目标 ─────────────────────────────
    [Header("① 目标 Target")]
    [Tooltip("要跟随的物体。留空会自动找 Tag 为 Player 的物体")]
    public Transform target;

    [Tooltip("target 为空时，自动找 Tag = Player")]
    public bool autoFindPlayer = true;

    [Tooltip("相对目标的偏移。y 给 0.5~1，让角色略低于画面中心，能多看到上方")]
    public Vector2 offset = new Vector2(0f, 0.8f);

    // ───────────────────────────── ② 跟随 ─────────────────────────────
    [Header("② 跟随 Follow")]
    [Tooltip("水平平滑时间（秒）。越大越「黏」，0.1~0.2 最自然")]
    [Min(0f)] public float smoothTimeX = 0.12f;

    [Tooltip("垂直平滑时间（秒）。通常比水平大，避免跳跃时上下甩")]
    [Min(0f)] public float smoothTimeY = 0.25f;

    [Tooltip("最大跟随速度。防止角色瞬移（传送/冲刺）时相机被拽得过大")]
    [Min(0.01f)] public float maxFollowSpeed = 25f;

    // ───────────────────────────── ③ 垂直死区 ─────────────────────────────
    [Header("③ 垂直死区 Dead Zone")]
    [Tooltip("角色在画面中心上下这个范围内移动时，相机完全不动。1~1.5 适合跳高 3 左右的角色")]
    [Min(0f)] public float deadZoneY = 1.2f;

    [Tooltip("勾上 = 跳跃时垂直也跟随（画面上下动）。取消 = 跳跃时锁高度、落地才更新，画面更稳")]
    public bool followWhileAirborne = true;

    // ───────────────────────────── ④ 水平前瞻 ─────────────────────────────
    [Header("④ 水平前瞻 Look Ahead")]
    [Tooltip("镜头朝移动方向提前多少距离。0 = 不前瞻；1~2 适合平台游戏")]
    [Min(0f)] public float lookAheadDistance = 1.5f;

    [Tooltip("前瞻量的平滑时间（秒）。转向时镜头滑过去的速度")]
    [Min(0f)] public float lookAheadSmooth = 0.35f;

    // ───────────────────────────── ⑤ 边界（可选） ─────────────────────────────
    [Header("⑤ 场景边界 Bounds（可选）")]
    [Tooltip("开局就用手动范围框：拖一个挂了 BoundsBox 的物体。留空才使用下面的 Min/Max 点值。")]
    public BoundsBox startBoundsBox;

    [Tooltip("关卡有边界时勾上，相机不会拍到关卡外面。还没做 Tilemap 边界就先别开")]
    public bool useBounds;

    [Tooltip("没有指定范围框时使用：相机视野的左/下边缘（世界坐标），不是相机中心")]
    public Vector2 minBounds = new Vector2(-50f, -50f);

    [Tooltip("没有指定范围框时使用：相机视野的右/上边缘（世界坐标）")]
    public Vector2 maxBounds = new Vector2(50f, 50f);

    // ───────────────────────────── ⑥ 像素对齐 ─────────────────────────────
    // 像素游戏「跑起来发虚/发抖」几乎都出在这里：Sprite 的 PPU 和屏幕像素不是整数倍。
    // 你项目 PPU = 16，1920x1080 + ortho 5 → 每单位 108 屏幕像素，108/16 = 6.75（非整数），
    // 每个美术像素被摊成 6 个或 7 个屏幕像素，移动时大小就在 6/7 之间跳，看起来就是糊。
    [Header("⑥ 像素对齐 Pixel Snap")]
    [Tooltip("把相机位置吸附到 1/PPU 网格。注意：只开这个而不改渲染管线，会得到「相机整像素跳 + 角色仍亚像素」的组合，通常更难受")]
    public bool pixelSnap;

    [Tooltip("每个世界单位多少像素，必须和 Sprite 的 Pixels Per Unit 一致。你项目是 16")]
    [Min(1f)] public float pixelsPerUnit = 16f;

    [Tooltip("自动把正交尺寸调到「每个美术像素 = 整数个屏幕像素」。会改变视野大小，容易让人觉得画面突然变糊/变大")]
    public bool autoFitOrthoSize;

    // ───────────────────────────── ⑦ 震屏 ─────────────────────────────
    [Header("⑦ 震屏 Shake")]
    [Tooltip("强震时的最大位移（世界单位）。0 = 关闭全部镜头震动")]
    [Min(0f)] public float maxShakeOffset = 0.45f;

    [Tooltip("震屏的噪声频率。数值越大，抖动越碎、越快")]
    [Min(0.01f)] public float shakeFrequency = 28f;

    // ═════════════════════════════ 运行时 ═════════════════════════════
    private Camera cam;
    private Rigidbody2D targetRb;
    private PlayerController player;      // 可选：只用来判断是否落地，取不到也能正常运行

    private float velX, velY, velLook;
    private float lookCurrent;
    private int lastDir = 1;
    private int lastScreenHeight;

    // 连续的「逻辑位置」。SmoothDamp 必须基于它算，不能基于 transform.position ——
    // 因为 transform.position 开像素吸附后是量化值，速度状态会被污染，表现就是走两步卡一下。
    private Vector2 logicalPos;
    private bool hasLogicalPos;

    // 震屏只叠加在最后写 transform 的位置上，不污染 logicalPos，也不会累积漂移。
    private float shakeRemaining;
    private float shakeDuration;
    private float shakeStrength;
    private float shakeSeed;

    private void Awake()
    {
        // 两种挂法都支持：
        //   A. 直接挂在 Main Camera 上（推荐，最省事）
        //   B. 挂在空物体 CameraRig 上、相机作为子物体（要做震屏/多相机时用这个）
        cam = GetComponent<Camera>();
        if (cam == null) cam = GetComponentInChildren<Camera>();
    }

    private void Start()
    {
        if (target == null && autoFindPlayer)
        {
            GameObject go = GameObject.FindGameObjectWithTag("Player");
            if (go != null) target = go.transform;
        }

        if (target != null) Bind(target);
        FitOrthoSize();

        // 开局也支持手动范围框。传送后改换边界的逻辑在 AreaExit 里。
        if (startBoundsBox != null)
        {
            useBounds = true;
            SetBoundsFromBox(startBoundsBox);
        }

        lastScreenHeight = Screen.height;
        SnapToTarget();

        // 相机做成子物体时，最隐蔽的错：localPosition 带着 x/y 偏移。
        // 此时「跟随点」和「实际画面中心」不重合，死区和边界都会偏，但画面看着又「差不多对」，很难查。
        if (cam != null && cam.transform != transform)
        {
            Vector3 lp = cam.transform.localPosition;
            if (Mathf.Abs(lp.x) > 0.001f || Mathf.Abs(lp.y) > 0.001f)
                Debug.LogWarning($"[CameraFollow] 相机是子物体，但 Local Position 的 x/y 不为 0（{lp.x:F2}, {lp.y:F2}）。请把 x/y 归零、只保留 z = -10，否则跟随中心会和画面中心错位。", this);
        }
    }

    /// <summary>换跟随目标（重生、过场切换角色时用）。</summary>
    public void SetTarget(Transform newTarget, bool snap = true)
    {
        target = newTarget;
        if (target != null) Bind(target);
        if (snap) SnapToTarget();
    }

    /// <summary>立刻把相机贴到目标位置，不做平滑。传送 / 切场景后调用。</summary>
    public void SnapToTarget()
    {
        if (target == null) return;

        Vector3 p = transform.position;
        p.x = target.position.x + offset.x;
        p.y = target.position.y + offset.y;

        if (useBounds) ApplyBounds(ref p);

        logicalPos = new Vector2(p.x, p.y);
        hasLogicalPos = true;

        if (pixelSnap) p = SnapToPixel(p);

        transform.position = p;
        velX = velY = velLook = 0f;
        lookCurrent = 0f;
        shakeRemaining = 0f;
        shakeDuration = 0f;
        shakeStrength = 0f;
    }

    /// <summary>
    /// 叠加一次镜头震动。strength 0~1，duration 秒；较强的震感会顶掉正在衰减的较弱震感。
    /// 由 CombatFeedback 统一调用，也可在别的本地表现里直接调用。
    /// </summary>
    public void AddShake(float strength, float duration)
    {
        if (strength <= 0f || duration <= 0f || maxShakeOffset <= 0f) return;

        float currentStrength = 0f;
        if (shakeRemaining > 0f && shakeDuration > 0f)
            currentStrength = shakeStrength * Mathf.Clamp01(shakeRemaining / shakeDuration);

        float incoming = Mathf.Clamp01(strength);
        if (incoming <= currentStrength) return;

        shakeStrength = incoming;
        shakeDuration = Mathf.Max(0.01f, duration);
        shakeRemaining = shakeDuration;
        shakeSeed = Random.value * 1000f;
    }

    private void Bind(Transform t)
    {
        targetRb = t.GetComponent<Rigidbody2D>();
        player = t.GetComponent<PlayerController>();
    }

    private void LateUpdate()
    {
        if (target == null) return;

        float dt = Time.deltaTime;
        if (dt <= 0f) return;      // 暂停 / 顿帧时不跟随，避免 timeScale = 0 时算出 NaN

        // 窗口分辨率变了（拖窗口、切全屏）就重新对齐一次，否则像素比又变回非整数
        if (autoFitOrthoSize && Screen.height != lastScreenHeight)
        {
            lastScreenHeight = Screen.height;
            FitOrthoSize();
        }

        Vector3 p = transform.position;
        if (!hasLogicalPos)
        {
            logicalPos = p;
            hasLogicalPos = true;
        }

        // 水平前瞻：按速度方向平滑推进，停下后自己归零
        float vx = targetRb != null ? targetRb.linearVelocity.x : 0f;
        if (Mathf.Abs(vx) > 0.1f) lastDir = vx > 0f ? 1 : -1;
        float wantLook = lastDir * lookAheadDistance;
        lookCurrent = Mathf.SmoothDamp(lookCurrent, wantLook, ref velLook, lookAheadSmooth, 999f, dt);

        float goalX = target.position.x + offset.x + lookCurrent;
        float goalY = target.position.y + offset.y;

        // 垂直死区：基于「逻辑位置」判断，不能基于被吸附过的 transform.position
        float dy = goalY - logicalPos.y;
        if (Mathf.Abs(dy) <= deadZoneY) goalY = logicalPos.y;
        else goalY = logicalPos.y + Mathf.Sign(dy) * (Mathf.Abs(dy) - deadZoneY);

        // 空中锁高度：跳跃过程不跟，落地才更新
        if (!followWhileAirborne && player != null && !player.IsGrounded)
            goalY = logicalPos.y;

        // 平滑永远在连续空间里做；量化只在最后写 transform 的那一下
        logicalPos.x = Mathf.SmoothDamp(logicalPos.x, goalX, ref velX, smoothTimeX, maxFollowSpeed, dt);
        logicalPos.y = Mathf.SmoothDamp(logicalPos.y, goalY, ref velY, smoothTimeY, maxFollowSpeed, dt);

        p.x = logicalPos.x;
        p.y = logicalPos.y;

        if (useBounds)
        {
            ApplyBounds(ref p);
            logicalPos = new Vector2(p.x, p.y);   // 撞到边界后逻辑位置也停下，避免继续积累
        }

        if (pixelSnap) p = SnapToPixel(p);

        // 先做像素吸附再做震屏：震动只在表现层短暂偏离像素网格，逻辑位置和最终相机归位不受影响。
        if (shakeRemaining > 0f && shakeStrength > 0f && maxShakeOffset > 0f)
        {
            shakeRemaining = Mathf.Max(0f, shakeRemaining - dt);
            float fade = shakeDuration > 0f ? shakeRemaining / shakeDuration : 0f;
            if (fade > 0f)
            {
                float noiseTime = Time.unscaledTime * Mathf.Max(0.01f, shakeFrequency) + shakeSeed;
                float nx = Mathf.PerlinNoise(noiseTime, 0.37f) * 2f - 1f;
                float ny = Mathf.PerlinNoise(0.73f, noiseTime) * 2f - 1f;
                Vector2 offset = new Vector2(nx, ny) * (maxShakeOffset * shakeStrength * fade);
                p.x += offset.x;
                p.y += offset.y;

                // 不因震屏把画面甩出关卡边界；贴边时只保留能进入画面内部的那一半抖动。
                if (useBounds) ApplyBounds(ref p);
            }
        }

        transform.position = p;      // z 原样保留
    }

    /// <summary>
    /// 用 BoundsBox 的世界矩形替换当前边界。
    /// 传 null 时什么都不改（需要后备值时由调用方自己处理）。
    /// </summary>
    public void SetBoundsFromBox(BoundsBox box)
    {
        if (box == null) return;
        Bounds b = box.WorldBounds;
        minBounds = new Vector2(b.min.x, b.min.y);
        maxBounds = new Vector2(b.max.x, b.max.y);
    }

    // ═════════════════════════════ 工具 ═════════════════════════════
    private void ApplyBounds(ref Vector3 p)
    {
        if (cam == null || !cam.orthographic) return;

        float halfH = cam.orthographicSize;
        float halfW = halfH * cam.aspect;

        float minX = minBounds.x + halfW;
        float maxX = maxBounds.x - halfW;
        float minY = minBounds.y + halfH;
        float maxY = maxBounds.y - halfH;

        // 范围框比当前视野还窄/矮时（小分辨率、超宽屏或范围框刚被压小），
        // 不能让 min > max 导致整段边界检查被跳过、镜头直接脱离关卡；
        // 这时把镜头固定在范围框中心，保证至少还锁在这个范围内。
        if (minX < maxX) p.x = Mathf.Clamp(p.x, minX, maxX);
        else p.x = (minX + maxX) * 0.5f;
        if (minY < maxY) p.y = Mathf.Clamp(p.y, minY, maxY);
        else p.y = (minY + maxY) * 0.5f;
    }

    private Vector3 SnapToPixel(Vector3 p)
    {
        float ppu = Mathf.Max(1f, pixelsPerUnit);
        p.x = Mathf.Round(p.x * ppu) / ppu;
        p.y = Mathf.Round(p.y * ppu) / ppu;
        return p;
    }

    // 正交尺寸对齐：让「一个美术像素」正好占整数个屏幕像素，缩放不再出现 6/7 交替
    private void FitOrthoSize()
    {
        if (!autoFitOrthoSize || cam == null || !cam.orthographic) return;

        float h = Screen.height;
        if (h <= 1f) return;

        float ppu = Mathf.Max(1f, pixelsPerUnit);
        float size = Mathf.Max(0.01f, cam.orthographicSize);
        float pxPerUnit = h / (2f * size);                                    // 当前每世界单位占多少屏幕像素
        float target = Mathf.Max(1f, Mathf.Round(pxPerUnit / ppu)) * ppu;     // 取最近的整数倍

        cam.orthographicSize = h / (2f * target);
    }

    // 选中相机时画出目标连线、偏移点和垂直死区，方便直接调参
    private void OnDrawGizmosSelected()
    {
        if (target == null) return;

        Gizmos.color = new Color(0.3f, 0.9f, 1f, 0.9f);
        Gizmos.DrawLine(transform.position, target.position);
        Gizmos.DrawWireSphere(target.position, 0.12f);

        Vector3 c = target.position + (Vector3)offset;
        Gizmos.color = new Color(0.3f, 1f, 0.5f, 0.5f);
        Gizmos.DrawWireCube(c, new Vector3(0.25f, deadZoneY * 2f, 0.01f));
    }
}
