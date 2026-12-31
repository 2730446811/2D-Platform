using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// 2D 平台跳跃角色控制器（新 Input System）。
/// 挂到任意带 Rigidbody2D 的角色上即可用，不需要拖拽任何 InputActions 资产。
///
/// 调参顺序：maxSpeed / groundAccel → jumpHeight / riseGravity / fallGravity → coyoteTime / jumpBuffer
///   → dashDistance / dashTime / maxAirDashCount。
///
/// 冲刺的定位：不是「加速跑」，而是一次定速平移 —— 距离和时长都是固定值，
/// 所以参数按「冲多远」来调（dashDistance），不用去猜一个合适的加速度。
/// 冲刺期间竖直速度清零、重力暂停，整个人横着弹出去，这是平台游戏里最干脆的手感。
/// </summary>
[RequireComponent(typeof(Rigidbody2D))]
[DisallowMultipleComponent]
public class PlayerController : MonoBehaviour
{
    // ───────────────────────────── ① 移动 ─────────────────────────────
    [Header("① 移动 Move")]
    [Tooltip("水平最大速度（单位/秒）。像素游戏常用 4~8")]
    public float maxSpeed = 6f;

    [Tooltip("地面加速度：越大越跟手，越小越有重量感")]
    public float groundAccel = 80f;

    [Tooltip("地面减速度：松开方向键后刹车的快慢")]
    public float groundDecel = 90f;

    [Tooltip("空中加速度：空中改变方向的能力，越小越飘")]
    public float airAccel = 40f;

    [Tooltip("空中减速度：越小在空中越难停下")]
    public float airDecel = 12f;

    // ───────────────────────────── ② 跳跃 ─────────────────────────────
    [Header("② 跳跃 Jump")]
    [Tooltip("跳跃最高点的高度（世界单位），比直接填速度更直观")]
    public float jumpHeight = 3.2f;

    [Tooltip("上升段重力倍率。越大上升越快、越短促")]
    public float riseGravity = 3f;

    [Tooltip("下落段重力倍率。建议比 riseGravity 大 1.5~2 倍，落得更干脆")]
    public float fallGravity = 5.5f;

    [Tooltip("最大下落速度，防止高处掉落太快穿模")]
    public float maxFallSpeed = 22f;

    [Tooltip("提前松开跳跃键时保留多少上升速度（0=点按小跳，1=忽略松手）")]
    [Range(0f, 1f)] public float jumpCutMultiplier = 0.4f;

    [Tooltip("土狼时间：走出平台边缘后还能起跳的宽限（秒）。0.08~0.12 最好")]
    public float coyoteTime = 0.1f;

    [Tooltip("跳跃缓冲：落地前提前按跳，落地瞬间自动起跳（秒）。0.1~0.15 最好")]
    public float jumpBuffer = 0.12f;

    [Tooltip("总共可跳次数。2 = 二段跳")]
    [Min(1)] public int maxJumpCount = 2;

    [Tooltip("二段跳的速度倍率。1 = 和前一段同高，0.8 = 明显矮一截")]
    [Range(0.3f, 1.5f)] public float airJumpMultiplier = 0.9f;

    [Tooltip("下落判定阈值（竖直速度绝对值）：超过它才认为在上升/下落，中间保持原状态，避免最高点抖动")]
    public float fallThreshold = 0.1f;

    // ─────────────────────────── ③ 地面检测 ───────────────────────────
    [Header("③ 地面检测 Ground Check")]
    [Tooltip("哪些层算地面，必须和地面物体的 Layer 一致。用 Tilemap 时也要把瓦片所在层勾上")]
    public LayerMask groundLayer = 1;

    [Tooltip("额外算作地面的层。默认含 Spike 层（层 9）：\n" +
             "地刺是实体碰撞体、玩家能站上去，但如果不算地面，grounded 会一直是 false ——\n" +
             "表现就是「站在刺上一直抬脚、无法跳跃」，和当年瓦片地面那个 bug 是同一个根")]
    public LayerMask extraGroundLayers = 1 << 9;

    [Tooltip("平台层（移动平台 / 单向平台）。默认层 10：\n" +
             "平台脚本 Awake 时会把自己的层报给玩家，所以换层也不用回来手勾。\n" +
             "不算进地面检测的话，站上去就是「一直抬脚、不能连跳」——和 Spike 那次一模一样")]
    public LayerMask platformLayers = 1 << 10;

    [Tooltip("落地探测盒的宽度（世界单位）。建议略小于角色宽度，太宽的话贴着墙站时会探到墙")]
    public float groundCheckWidth = 0.6f;

    [Tooltip("往下探多深（世界单位）。0.08~0.12 比较稳，太大容易在平台边缘误判落地")]
    public float groundCheckDistance = 0.1f;

    // ───────────────────────────── ④ 动画 ─────────────────────────────
    [Header("④ 动画 Animator")]
    [Tooltip("关掉则完全不碰 Animator，方便复用到不需要动画的对象上")]
    public bool useAnimator = true;

    public string paramIsRun = "IsRun";
    public string paramIsGrounded = "IsGrounded";
    [Tooltip("下落中，驱动 Fall 状态")]
    public string paramIsFalling = "IsFalling";
    [Tooltip("冲刺中，驱动 Dash 状态。Animator 里没有这个参数时会自动跳过，不会报错")]
    public string paramIsDashing = "IsDashing";
    [Tooltip("预留给爬墙功能，当前不写入")]
    public string paramIsClimbing = "IsClimbing";

    // ───────────────────────────── ⑤ 攻击 ─────────────────────────────
    [Header("⑤ 攻击 Attack（间隔自动跟随 Attack 动画长度）")]
    [Tooltip("攻击过程中允许的最大水平速度。0 = 完全定身，越大越能边打边走")]
    public float attackMoveSpeed = 2f;

    [Tooltip("额外后摇（秒）。0 = 动画播完立刻能再打")]
    public float attackCooldown = 0f;

    [Tooltip("攻击过程中是否允许跳跃")]
    public bool allowJumpWhileAttacking = false;

    [Tooltip("攻击输入缓冲（秒）。冲刺中或攻击刚结束前提前按攻击，条件满足时自动出刀")]
    [Min(0f)] public float attackInputBuffer = 0.15f;

    [Tooltip("攻击限速持续到动画的百分之几，要和 Animator 里 Attack 出口的 Exit Time 一致（默认 0.9）")]
    public float attackLockRatio = 0.9f;

    [Tooltip("Animator 里 Attack 剪辑的名字，用于自动读取长度")]
    public string attackClipName = "Attack";

    // ───────────────────────────── ⑥ 冲刺 ─────────────────────────────
    [Header("⑥ 冲刺 Dash（Shift / 手柄 B）")]
    [Tooltip("总开关。关掉后按 Shift 完全没反应")]
    public bool enableDash = true;

    [Tooltip("一次冲刺飞多远（世界单位）。按距离调最直观，速度会按 Dash Time 自动算出来")]
    [Min(0.1f)] public float dashDistance = 3.2f;

    [Tooltip("冲刺持续多久（秒）。0.12~0.2 干脆；超过 0.3 会像在滑行。\n改这个只影响速度，不影响距离")]
    [Min(0.02f)] public float dashTime = 0.16f;

    [Tooltip("两次冲刺之间的冷却（秒）。0 = 落地就能连着冲")]
    [Min(0f)] public float dashCooldown = 0.3f;

    [Tooltip("空中能连冲几次，落地回满。地面冲刺不看次数，只看冷却")]
    [Min(1)] public int maxAirDashCount = 1;

    [Tooltip("空中能不能冲。关掉后踩不到地就冲不出去")]
    public bool dashInAir = true;

    [Tooltip("冲刺时的残影，像素游戏里这比任何数值都更能让玩家「感到快到」")]
    public bool dashAfterimage = true;

    [Tooltip("残影颜色。半透明的白/浅蓝最常见")]
    public Color dashGhostColor = new Color(0.75f, 0.9f, 1f, 0.45f);

    [Tooltip("残影活多久（秒）。0.15~0.3，太久会糊成一条尾巴")]
    [Min(0.02f)] public float dashGhostLife = 0.22f;

    [Tooltip("每冲一次留几个残影。4~8 比较合适")]
    [Range(1, 12)] public int dashGhostCount = 5;

    [Tooltip("Animator 里冲刺的触发器名。没有这个参数也不会报错，只是不播动画")]
    public string paramDashTrigger = "Dash";

    // ───────────────────────────── ⑦ 冲刺穿怪 ─────────────────────────────
    [Header("⑦ 冲刺 · 穿怪 Pass Through")]
    [Tooltip("冲刺时半透明并直接穿过敌人。关掉后冲刺撞到敌人就是普通碰撞")]
    public bool dashPassThrough = true;

    [Tooltip("敌人的层（项目里是 Enemy，第 8 层）。\n" +
             "按层排除而不是逐个 IgnoreCollision：冲刺途中新刷出来的怪也自动生效，不用维护任何列表")]
    public LayerMask enemyLayers = 1 << 8;

    [Tooltip("冲刺期间的透明度。0.35~0.5 能看清轮廓又不抢视线")]
    [Range(0.05f, 1f)] public float dashAlpha = 0.45f;

    [Tooltip("冲刺结束时还和敌人叠在一起，把敌人推开的速度（单位/秒）。0 = 不推")]
    [Min(0f)] public float overlapPushSpeed = 9f;

    [Tooltip("被挤开的敌人僵直多久（秒）。这段时间它不主动移动，才推得动")]
    [Min(0f)] public float overlapPushLock = 0.15f;

    [Tooltip("冲刺结束重叠时扣玩家多少血。0 = 只挤开不受伤。\n玩家本身有无敌帧，一次压住两只也只会扣一次")]
    [Min(0)] public int overlapDamage = 1;

    [Tooltip("挤开后隔多久恢复碰撞（秒）。\n" +
             "立刻恢复的话，两个还叠着的碰撞体会被解算器强行分离，人会被弹飞一段")]
    [Min(0f)] public float overlapRestoreDelay = 0.1f;

    // ───────────────────────────── ⑧ 攻击 / 调试按键 ─────────────────────────────

    // ───────────────────────────── 运行时 ─────────────────────────────
    private Rigidbody2D rb;
    private Animator anim;
    private SpriteRenderer sr;
    private Collider2D body;

    // 这里不再 new InputAction：键位全部集中在 GameInput 一处定义，
    // 这几个字段只是本地别名，让下面的读键代码短一点。
    private InputAction moveAction, moveYAction, jumpAction, attackAction, hitAction, dashAction, dropAction;

    private int hRun, hGrounded, hFalling, hAttack, hHit, hDead, hDash, hIsDashing;
    private bool hasDashBool;         // Animator 里有没有 IsDashing 这个布尔参数

    private float moveX;          // 水平输入 -1~1
    private float moveY;          // 竖直输入 -1~1（只给冲刺定方向用，角色本身不能上下走）
    private bool grounded;
    private bool falling;
    private bool dead;
    private float coyote;         // 剩余土狼时间
    private float buffer;         // 剩余跳跃缓冲
    private float groundIgnore;   // 起跳后忽略地面检测的剩余时间
    private Collider2D groundCollider;   // 脚下踩着的那个碰撞体：判断是不是移动平台 / 单向平台
    private MovingPlatform ridePlatform; // 脚下踩着的移动平台（没有就是 null）
    private Vector2 platformVelocity;    // 平台这一步的速度（单位/秒），站上去时并进玩家速度
    private bool dropRequested;          // 按了 S / 下方向键（或「下 + 空格」），等 FixedUpdate 处理
    private bool dropJumpBuffered;       // 下穿请求里是否同时按了空格：没站在平台上时要把这一跳还回去
    private readonly RaycastHit2D[] groundHits = new RaycastHit2D[8];   // 落地检测复用，免得每帧分配数组
    private int jumpCount;
    private int facing = 1;

    // 冲刺
    private bool dashing;
    private float dashEndTime;        // 冲刺结束时刻
    private float dashReadyAt;        // 下次可冲刺时刻（冷却）
    private Vector2 dashDir = Vector2.right;   // 本次冲刺方向，单位向量（八方向之一）
    private bool dashAirborne;        // 本次冲刺中途是否离过地：用来判断「向下冲又落地了」
    private CollisionDetectionMode2D cdBeforeDash;   // 冲刺前的连续检测设置，收尾要还原
    private int airDashesLeft;        // 剩余空中冲刺次数，落地回满
    private float nextGhostTime;      // 下一个残影的生成时刻
    private DashGhost[] dashGhostPool; // PlayerFx/DashGhostPool 下预先摆好的残影对象
    private int nextDashGhostIndex;
    private bool warnedMissingDashGhostPool;
    private string[] cachedParams;    // Animator 参数名缓存，用来安全地判断有没有 Dash 触发器

    // 冲刺穿怪
    private bool passingThrough;      // 当前是否处于「已排除敌人碰撞」的状态
    private float baseAlpha = 1f;     // 虚化前的透明度，收尾按它还原
    private PlayerHealth health;      // 冲刺结束结算重叠伤害用
    private readonly Collider2D[] overlapHits = new Collider2D[8];   // 复用，别每次冲刺给 GC 送垃圾
    private ContactFilter2D overlapFilter;

    private float attackLen = 0.3f;   // Attack 剪辑长度（秒）
    private float attackLockEnd;      // 攻击限速结束时刻
    private float attackReadyAt;      // 下次可攻击时刻
    private float attackBufferedUntil; // 提前按下的攻击还等到什么时候
    private float attackFrameRate = 12f;   // Attack 剪辑帧率
    private float attackStartTime;         // 本次攻击开始的时刻
    private float attackIntervalScale = 1f; // 本次攻击的间隔倍率（攻速/拔刀加成后）；1 = 原速
    private bool attackAnimSpeedApplied;
    private NetworkPlayer cachedNetworkPlayer;
    private bool cachedNetworkPlayerChecked;
    private float nextFootstepTime;
    private int footstepCounter;

    public bool IsGrounded => grounded;
    public bool IsDead => dead;
    public bool IsAttacking => Time.time < attackLockEnd;
    public bool IsDashing => dashing;

    /// <summary>
    /// 对话、过场这类「人得站着但别动」的场合由外部置真（InteractionManager 是唯一写入方）。
    /// 只掐输入：重力、落地、动画、平台携带全照常，不然读到一半人挂在空中会很怪。
    /// </summary>
    public bool InputLocked { get; set; }
    public Collider2D Body => body;      // 单向平台要拿它逐帧判断「脚底在不在平台面之上」
    public float AttackClipLength => attackLen;
    public float AttackClipFrameRate => attackFrameRate;
    public float AttackStartTime => attackStartTime;
    public float AttackIntervalScale => attackIntervalScale;

    private bool HasAnimator => useAnimator && anim != null;

    // ═════════════════════════════ 生命周期 ═════════════════════════════
    private void Awake()
    {
        rb = GetComponent<Rigidbody2D>();
        anim = GetComponent<Animator>();
        sr = GetComponent<SpriteRenderer>();
        body = FindBody();

        hRun = Animator.StringToHash(paramIsRun);
        hGrounded = Animator.StringToHash(paramIsGrounded);
        hFalling = Animator.StringToHash(paramIsFalling);
        hAttack = Animator.StringToHash("Attack");
        hHit = Animator.StringToHash("Hit");
        hDead = Animator.StringToHash("Dead");
        hDash = Animator.StringToHash(paramDashTrigger);
        hIsDashing = Animator.StringToHash(paramIsDashing);
        hasDashBool = HasParam(paramIsDashing);

        BuildInput();
        CacheAttackLength();
        airDashesLeft = maxAirDashCount;   // 开局给满，不然第一帧站在地上会"不能冲"

        health = GetComponent<PlayerHealth>();
        baseAlpha = sr != null ? sr.color.a : 1f;

        // 冲刺残影只复用预制体里预先摆好的池对象，不在运行时创建任何 GameObject。
        dashGhostPool = GetComponentsInChildren<DashGhost>(true);
        for (int i = 0; i < dashGhostPool.Length; i++)
        {
            if (dashGhostPool[i] != null && dashGhostPool[i].gameObject.activeSelf)
                dashGhostPool[i].gameObject.SetActive(false);
        }

        // 只扫敌人的实体碰撞体：Trigger（攻击判定、拾取圈）不算「叠在一起」
        overlapFilter = new ContactFilter2D { useLayerMask = true, useTriggers = false };
        overlapFilter.layerMask = enemyLayers;

        if (dashPassThrough && enemyLayers.value == 0)
            Debug.LogError($"[PlayerController] 「{name}」勾了「冲刺穿怪」，但 Enemy Layers 是空的。" +
                           "冲刺会照常虚化，却什么都穿不过去。请在 Inspector 里把 Enemy 层勾上。", this);

        if (dashPassThrough && overlapDamage > 0 && health == null)
            Debug.LogWarning($"[PlayerController] 「{name}」的 Overlap Damage 大于 0，但身上没有 PlayerHealth。" +
                             "冲刺结束叠在敌人身上时只会挤开、不会扣血。", this);
    }

    private void Start()
    {
        // 兜底扫一遍场景里的平台，把它们所在的层并进落地掩码。
        //
        // 平台脚本会在自己的 Awake 里报层，但那要求玩家对象已经存在；
        // 玩家是后生成的、或从别的场景带进来的，那次上报就错过了 ——
        // 表现就是 Bug 16 那种「踩上去一直抬脚、只能跳一次」。
        // 这里从玩家这边反向扫一次，谁先初始化都不影响。
        // 6.6 起 FindObjectsSortMode 整套废弃：不带排序参数的版本就是不排序，跟原来的 None 等价。
        // 默认只扫激活物体，和旧调用一致。
        foreach (var p in FindObjectsByType<MovingPlatform>())
            AddPlatformLayer(p.gameObject.layer);

        foreach (var p in FindObjectsByType<OneWayPlatform>())
            AddPlatformLayer(p.gameObject.layer);
    }

    private void OnDisable()
    {
        // 输入动作归 GameInput 管（静态、跨场景、自己启停），这里只收自己的状态：
        // 失活时必须把状态还回去，否则复活 / 换场景之后人会一直半透明、一直穿怪。
        // 这里不能用协程（对象已经禁用），EndPassThrough 会自己走「立刻还原」那条分支。
        RestoreAttackAnimatorSpeed();
        EndPassThrough();
        RestoreEnemyCollision();
    }

    // ═════════════════════════════ 输入 ═════════════════════════════
    // 键位不在这里定义，只在 GameInput 里定义一次（改键、存档也在那边）。
    // 这里做的事只有一件：把全局动作接成本地别名。想改键位去 GameInput.Build()。
    private void BuildInput()
    {
        moveAction = GameInput.Move;
        moveYAction = GameInput.MoveY;
        jumpAction = GameInput.Jump;
        attackAction = GameInput.Attack;
        hitAction = GameInput.Hit;
        dashAction = GameInput.Dash;
        dropAction = GameInput.Drop;
    }

    // ═════════════════════════════ 每帧 ═════════════════════════════
    private void Update()
    {
        if (attackAnimSpeedApplied && !IsAttacking)
            RestoreAttackAnimatorSpeed();

        if (dead)
        {
            RestoreAttackAnimatorSpeed();
            return;
        }

        // 对话期间整段跳过读键：方向必须清零，只 return 的话上一帧的移动值还在，人会自己往前走。
        // 跳缓冲一起清掉，否则对话结束后人会莫名其妙蹦一下。
        if (InputLocked)
        {
            moveX = 0f;
            moveY = 0f;
            buffer = 0f;
            attackBufferedUntil = 0f;
            dropRequested = false;
            dropJumpBuffered = false;
            SyncAnimator();
            return;
        }

        float raw = moveAction.ReadValue<float>();
        moveX = Mathf.Abs(raw) < 0.15f ? 0f : raw;

        // 摇杆的竖直轴比水平更容易误触（捧着摇杆稍微一歪就有值），死区给大一点
        float rawY = moveYAction.ReadValue<float>();
        moveY = Mathf.Abs(rawY) < 0.35f ? 0f : rawY;

        // 冲刺与近战挥砍中锁朝向：冲到一半按反方向键，人突然翻面看着很怪，等冲完再转。
        // 挥砍中翻面还会让攻击判定盒瞬间甩到身后，造成“刀挥出去却没伤害”的假丢伤害。
        if (Mathf.Abs(moveX) > 0.01f && !dashing && !IsAttacking) facing = moveX > 0 ? 1 : -1;

        // 「S / 下方向键」单独按就能从平台往下掉；「下 + 空格」的旧组合保留。
        // 同时按空格时要记下来：如果脚下不是可下穿平台，就把这一跳还给玩家，
        // 否则在普通地面上按 S+空格会既不跳也不掉，按键像失灵。
        bool jumpPressed = jumpAction.WasPressedThisFrame();
        bool dropPressed = dropAction.WasPressedThisFrame();
        bool dropCombo = dropPressed || (jumpPressed && dropAction.IsPressed());
        if (dropCombo)
        {
            dropRequested = true;
            dropJumpBuffered = jumpPressed;
        }
        else if (jumpPressed)
        {
            buffer = jumpBuffer;
        }

        if (jumpAction.WasReleasedThisFrame()) CutJump();

        if (enableDash && dashAction.WasPressedThisFrame()) TryDash();
        if (dashing && dashAfterimage) TickGhost();

        // 商店/背包/设置面板开着时，鼠标左键是用来点按钮、滑条或拖道具的，不能顺手砍一刀或开狙击。
        // 移动、跳跃、冲刺仍然照常（单人打开设置时由 SettingsPanelController 暂停时间）；
        // 所以这里不能直接 return 或设置 InputLocked。
        bool uiMenuOpen = SupplyHud.IsShopOpen || BagPanelController.IsOpen || SettingsPanelController.IsAnyOpen || SettingsPanelController.WasClosedThisFrame;
        if (uiMenuOpen)
            attackBufferedUntil = 0f;

        if (!uiMenuOpen && attackAction.WasPressedThisFrame())
        {
            NetworkPlayer weaponOwner = GetComponent<NetworkPlayer>();
            if (weaponOwner == null || !weaponOwner.IsSniperModeActive)
            {
                // 冲刺中按攻击不能立刻出刀，但记到冲刺结束再尝试；
                // 攻击后摇快结束时提前按也一样，避免最后几帧的输入被吞掉。
                // 狙击模式由 NetworkPlayer 读左键开火，这里不能把左键缓存成近战。
                attackBufferedUntil = Mathf.Max(Time.time + attackInputBuffer, dashing ? dashEndTime : 0f);
                if (TryAttack()) attackBufferedUntil = 0f;
            }
        }

        if (attackBufferedUntil > 0f)
        {
            if (Time.time > attackBufferedUntil) attackBufferedUntil = 0f;
            else if (!uiMenuOpen && !dashing && TryAttack()) attackBufferedUntil = 0f;
        }

        if (hitAction.WasPressedThisFrame()) { attackLockEnd = 0f; RestoreAttackAnimatorSpeed(); Trigger(hHit); }

        SyncAnimator();
    }

    private void FixedUpdate()
    {
        bool wasGrounded = grounded;
        float impactSpeed = rb != null ? -rb.linearVelocity.y : 0f;

        // 起跳后短暂关闭地面检测，比"看竖直速度"稳：
        // 跑动时竖直速度会抖，用速度判断会把 grounded 误判成 false
        groundIgnore -= Time.fixedDeltaTime;
        grounded = groundIgnore <= 0f && CheckGrounded();

        if (!dead && grounded && !wasGrounded && impactSpeed > 1.5f)
        {
            bool hard = impactSpeed >= 14.5f;
            GameAudio.PlaySfx(
                hard ? SfxId.PlayerLandHard : SfxId.PlayerLand,
                hard ? 0.7f : 0.48f,
                Mathf.Clamp(1.04f - impactSpeed * 0.012f, 0.86f, 1.04f));
            nextFootstepTime = Time.time + 0.18f;
        }

        // 下穿必须赶在下面「落地就重置跳跃次数」之前处理：它会把状态改成离地
        if (dropRequested)
        {
            dropRequested = false;
            bool jumpAlsoPressed = dropJumpBuffered;
            dropJumpBuffered = false;

            // 不在可下穿平台上（普通地面、空中），没有同时按空格就纯粹忽略；
            // 如果同时按了空格，把这一跳还给玩家 —— 否则按下 + 空格在平地上会「既不跳也不掉」
            if (!TryDropThrough() && jumpAlsoPressed) buffer = jumpBuffer;
        }

        // 读脚下平台这一步的速度，供 MoveHorizontally 并进目标速度。
        // 必须在 MoveHorizontally 之前取：这一步已经发生过（平台先执行），读到的是本步的。
        ResolveRidePlatform();

        if (grounded)
        {
            jumpCount = 0;
            coyote = coyoteTime;
            airDashesLeft = maxAirDashCount;  // 落地回满空中冲刺次数
        }
        else
        {
            coyote = Mathf.Max(coyote - Time.fixedDeltaTime, 0f);
            if (jumpCount == 0) jumpCount = 1;   // 走空也算用掉第一段
        }
        buffer = Mathf.Max(buffer - Time.fixedDeltaTime, 0f);

        if (dead)
        {
            // 目标速度取平台速度而不是 0：尸体也该跟着板子走。
            // 取 0 的话，平台会从尸体底下滑走、或者一路把尸体往前顶着走，像被拖拽。
            rb.linearVelocity = new Vector2(
                Mathf.MoveTowards(rb.linearVelocity.x, platformVelocity.x, groundDecel * Time.fixedDeltaTime),
                rb.linearVelocity.y);
            ApplyGravity();
            return;
        }

        // 冲刺期间完全接管水平速度，跳过下面一整套「加速 / 跳跃 / 重力」：
        // 否则 MoveHorizontally 会每帧把我们设的冲刺速度往 maxSpeed 拽，冲刺直接被吃掉。
        if (dashing)
        {
            if (Time.time >= dashEndTime) EndDash();
            else
            {
                if (!grounded) dashAirborne = true;

                // 向下冲途中又落地了：立刻收尾，人站在这里 —— 从上方冲下来的单向平台也是站住。
                // 必须带 dashAirborne：站在地上斜着往下冲，第一帧 grounded 就是 true，
                // 不加这个条件，斜下冲会在原地立刻结束。
                if (dashDir.y < -0.1f && dashAirborne && grounded) EndDash();
                else
                {
                    DashMove();
                    return;
                }
            }
        }

        UpdateFootstepAudio();
        MoveHorizontally();
        TryJump();
        ApplyGravity();
        UpdateFalling();
        CarryWithPlatform();
    }

    private void UpdateFootstepAudio()
    {
        if (!grounded || dead || dashing || IsAttacking)
        {
            nextFootstepTime = Mathf.Max(nextFootstepTime, Time.time + 0.08f);
            return;
        }

        float speed = rb != null ? Mathf.Abs(rb.linearVelocity.x) : 0f;
        if (Mathf.Abs(moveX) < 0.1f || speed < 1.5f)
        {
            nextFootstepTime = Mathf.Max(nextFootstepTime, Time.time + 0.08f);
            return;
        }
        if (Time.time < nextFootstepTime) return;

        SfxId step = footstepCounter == 0 ? SfxId.PlayerFootstep1 :
                     footstepCounter == 1 ? SfxId.PlayerFootstep2 : SfxId.PlayerFootstep3;
        footstepCounter = (footstepCounter + 1) % 3;
        GameAudio.PlaySfx(step, 0.28f, Random.Range(0.94f, 1.06f), (footstepCounter - 1) * 0.06f);
        nextFootstepTime = Time.time + Mathf.Clamp(2.1f / Mathf.Max(1f, speed), 0.25f, 0.48f);
    }

    // ═════════════════════════════ 行为 ═════════════════════════════

    private void MoveHorizontally()
    {
        float cap = IsAttacking ? attackMoveSpeed : maxSpeed;

        // 站在移动平台上时，世界速度 = 自己的输入 + 平台的速度。
        // 不并这一项，玩家就得靠「平台把自己蹭走」来跟随：摩擦力 / 接触挤压给的位移不受控，
        // 时快时慢、还会原地打滑。改成速度对齐后，人和平台没有相对滑动，摩擦不再参与。
        float target = moveX * cap + platformVelocity.x;

        bool accelerating = Mathf.Abs(target) > 0.01f;
        float rate = grounded
            ? (accelerating ? groundAccel : groundDecel)
            : (accelerating ? airAccel : airDecel);

        float vx = Mathf.MoveTowards(rb.linearVelocity.x, target, rate * Time.fixedDeltaTime);

        // 站在平台上又没按方向键时，直接对齐平台速度，不走加速度。
        // 平台掉头是一瞬间的事，靠 groundAccel 追上去要几帧，这几帧的滞后会在
        // 每个来回里攒成肉眼可见的「一挪一挪」，最后人就飘到板子边上了。
        if (grounded && ridePlatform != null && Mathf.Abs(moveX) < 0.01f)
            vx = platformVelocity.x;

        rb.linearVelocity = new Vector2(vx, rb.linearVelocity.y);
    }

    private void TryJump()
    {
        if (buffer <= 0f) return;
        if (IsAttacking && !allowJumpWhileAttacking) return;

        if (coyote > 0f) Jump(false);                        // 地面跳（含土狼时间）
        else if (jumpCount < maxJumpCount) Jump(true);       // 空中再跳一次
    }

    private void Jump(bool airJump)
    {
        float g = Mathf.Abs(Physics2D.gravity.y) * riseGravity;
        float v = Mathf.Sqrt(2f * g * jumpHeight) * (airJump ? airJumpMultiplier : 1f);

        rb.linearVelocity = new Vector2(rb.linearVelocity.x, v);
        jumpCount++;
        buffer = 0f;
        coyote = 0f;
        grounded = false;
        falling = false;
        groundIgnore = 0.08f;
        GameAudio.PlaySfx(SfxId.PlayerJump, airJump ? 0.42f : 0.5f, airJump ? 1.12f : 1f);
    }

    private void CutJump()
    {
        if (rb.linearVelocity.y > 0f)
            rb.linearVelocity = new Vector2(rb.linearVelocity.x, rb.linearVelocity.y * jumpCutMultiplier);
    }

    private void ApplyGravity()
    {
        // 上升轻、下落重，平台游戏手感的常用做法
        rb.gravityScale = rb.linearVelocity.y > 0.01f ? riseGravity : fallGravity;

        if (rb.linearVelocity.y < -maxFallSpeed)
            rb.linearVelocity = new Vector2(rb.linearVelocity.x, -maxFallSpeed);
    }

    private void UpdateFalling()
    {
        // 迟滞：超过阈值才切换，中间保持原值，避免最高点 Jump/Fall 互闪
        if (grounded) falling = false;
        else if (rb.linearVelocity.y < -fallThreshold) falling = true;
        else if (rb.linearVelocity.y > fallThreshold) falling = false;
    }

    // ═════════════════════════════ 冲刺 ═════════════════════════════
    private float DashSpeed => dashDistance / Mathf.Max(0.02f, dashTime);

    /// <summary>
    /// 尝试冲刺，返回是否真的冲出去。冷却中 / 次数用完 / 空中且不允许空中冲都会失败。
    /// 方向：跟着移动输入走，吸附成八方向（左右 + 上下 + 四个斜角）；
    /// 没输入就往当前朝向冲（站着按 Shift 一定是往前冲）。
    /// </summary>
    public bool TryDash()
    {
        if (!enableDash || dead || dashing) return false;
        if (Time.time < dashReadyAt) return false;

        // 空中冲刺有次数；地面冲刺只受冷却限制，不然站在地上用光了次数，人就没法靠冲刺位移了
        if (!grounded)
        {
            if (!dashInAir || airDashesLeft <= 0) return false;
            airDashesLeft--;
        }

        // ── 方向：跟着移动输入走，吸附成八方向 ──
        // 没输入就按当前朝向往前冲（站着按 Shift 一定是往前，不会原地点一下）
        Vector2 input = new Vector2(moveX, moveY);
        dashDir = input.sqrMagnitude > 0.01f ? SnapTo8(input) : new Vector2(facing, 0f);

        dashing = true;
        dashAirborne = !grounded;
        dashEndTime = Time.time + dashTime;
        dashReadyAt = Time.time + dashTime + dashCooldown;
        cdBeforeDash = rb.collisionDetectionMode;

        // 冲刺要能打断攻击：否则攻击限速（attackMoveSpeed）会把冲刺速度又按回去
        attackLockEnd = 0f;
        // 冲刺取消攻击后，必须同时清掉攻击后摇/再次攻击的限制。
        // attackReadyAt 原本按整段攻击时长设置，不清掉的话，哪怕已经
        // 用冲刺取消了攻击，冲刺结束后的短时间内仍会被它拦住。
        attackReadyAt = 0f;
        RestoreAttackAnimatorSpeed();
        attackBufferedUntil = 0f;
        buffer = 0f;

        // ── 和单向平台的规则 ──
        // 向上 / 斜上冲不用特别处理：OneWayPlatform 是按「脚底在不在平台面之上」判定的，
        // 人在下面一律放行，冲上去自然穿得过（以前在这里扫一遍路径、逐个 DropThrough，
        // 人会停在板子里时反而会被放行太久，落回来直接从平台漏下去）。
        if (dashDir.y < -0.1f)
        {
            // ① 站在单向平台上往下 / 斜下冲：先让脚下这块板放行。
            //    复用「下 + 空格」那套，它会把 grounded、土狼时间、跳跃次数一并处理好。
            TryDropThrough();

            // ② 向下冲是要落地的：开连续检测。
            //    冲刺一步走 0.4 个单位，比单向平台本身还厚，离散检测会直接穿过去 ——
            //    表现就是「从上面冲下来，结果掉到平台下面了」。
            rb.collisionDetectionMode = CollisionDetectionMode2D.Continuous;
        }

        rb.linearVelocity = dashDir * DashSpeed;

        // 穿怪从「冲出去的那一帧」就生效，不是等第一次碰到敌人。
        // 中途才打开的话，第一只挡路的怪还是会把冲刺撞停。
        BeginPassThrough();

        if (HasAnimator && HasParam(paramDashTrigger)) anim.SetTrigger(hDash);

        if (dashAfterimage)
        {
            nextGhostTime = 0f;
            TickGhost();     // 起点先留一个，不然冲刺第一帧看起来像"凭空起步"

            // 残影是纯表现。网络只负责通知“我冲刺了”，各客户端用自己画面里
            // 已经插值后的远端 Transform 生成残影，不传播每个残影的旧位置快照。
            NetworkPlayer networkPlayer = GetCachedNetworkPlayer();
            if (networkPlayer != null) networkPlayer.BroadcastDashStart();
        }

        // 升级“闪避射击”：冲刺成功就让服务器登记 1.5 秒强化窗口（没这个升级时服务器会直接忽略）。
        NetworkPlayer dashOwner = GetCachedNetworkPlayer();
        if (dashOwner != null) dashOwner.NotifyLocalDashStarted();

        GameAudio.PlaySfx(SfxId.PlayerDash, 0.58f, 1f);
        return true;
    }

    /// <summary>冲刺中每个物理帧强行设定速度，保证全程匀速，而不是"加速冲出去"。</summary>
    private void DashMove()
    {
        rb.gravityScale = 0f;    // 冲刺期间不受重力：走哪条线完全由 dashDir 决定
        rb.linearVelocity = dashDir * DashSpeed;
    }

    /// <summary>
    /// 收尾。必须把速度压回 maxSpeed：冲刺时速度是 dashDistance/dashTime（通常 20 上下），
    /// 直接放手会带着这个速度滑一段，玩家会觉得角色失控 —— 落地刹不住、撞墙弹开。
    /// </summary>
    private void EndDash()
    {
        dashing = false;
        dashEndTime = 0f;

        // 连续检测是给「向下冲」临时开的，收尾还原，别让它一直挂在身上
        rb.collisionDetectionMode = cdBeforeDash;

        // 两个轴都压回 maxSpeed：原来只压 X，是因为冲刺只有横向。
        // 现在有竖直分量了，不压 Y 的话向下冲会带着 -20 砸进地面（薄平台直接被拍穿），
        // 向上冲会多飘出去一大截。
        float vx = Mathf.Clamp(rb.linearVelocity.x, -maxSpeed, maxSpeed);
        float vy = Mathf.Clamp(rb.linearVelocity.y, -maxSpeed, maxSpeed);

        // 已经落地就别再往下压了，剩下的交给地面接触
        if (grounded && vy < 0f) vy = 0f;

        rb.linearVelocity = new Vector2(vx, vy);

        // 收尾：先结算「身上还压着谁」，再恢复碰撞和透明度
        EndPassThrough();
    }

    // ═════════════════════════════ 冲刺穿怪 ═════════════════════════════
    // 用 Collider2D.excludeLayers 按层排除，而不是 Physics2D.IgnoreCollision 逐个登记。
    // 差别在「敌人是动态的」：冲刺途中可能刷出新怪，旧怪可能死亡销毁。
    // 按层排除是玩家身上的一个开关，刷多少只都自动生效，收尾时也不用去遍历一个可能已经失效的列表。
    //
    // 三个环节缺一不可：
    //   ① 冲刺期间排除敌人层 + 半透明
    //   ② 结束时先扫重叠，把压在身上的敌人挤开、结算一次伤害
    //   ③ 隔一小段时间再恢复碰撞（同一帧恢复会把两个重叠体猛地弹开）
    private void BeginPassThrough()
    {
        if (!dashPassThrough || passingThrough || body == null) return;

        passingThrough = true;

        body.excludeLayers = body.excludeLayers.value | enemyLayers.value;

        if (sr == null) return;
        Color c = sr.color;
        c.a = Mathf.Clamp01(dashAlpha);
        sr.color = c;
    }

    private void EndPassThrough()
    {
        if (!passingThrough) return;
        passingThrough = false;

        // 顺序不能换：恢复碰撞之后再扫，就分不清谁是「穿过去时压在身上的」了。
        // 死亡 / 失活时只还原状态，不结算 —— 尸体不该把怪推开，也不该再掉血。
        if (isActiveAndEnabled && !dead) ResolveOverlap();

        if (overlapRestoreDelay > 0f && isActiveAndEnabled)
            StartCoroutine(RestoreEnemyCollisionAfter(overlapRestoreDelay));
        else
            RestoreEnemyCollision();

        // 只动 alpha，不动 rgb：冲刺期间可能正好受击闪白，
        // 把 rgb 写回初始值会抹掉那一次反馈。
        if (sr != null)
        {
            Color c = sr.color;
            c.a = baseAlpha;
            sr.color = c;
        }
    }

    /// <summary>
    /// 冲刺结束时扫一遍身上压着谁：沿「背离玩家」的方向把敌人推开，玩家吃一次伤害。
    /// 用 OverlapCollider 而不是 OnCollisionEnter —— 碰撞刚被脚本放行过，回调不一定会来。
    /// </summary>
    private void ResolveOverlap()
    {
        if (body == null || enemyLayers.value == 0) return;

        overlapFilter.layerMask = enemyLayers;
        int n = Physics2D.OverlapCollider(body, overlapFilter, overlapHits);

        bool damaged = false;
        Vector2 self = body.bounds.center;

        for (int i = 0; i < n; i++)
        {
            Collider2D c = overlapHits[i];
            if (c == null) continue;

            Enemy enemy = c.GetComponentInParent<Enemy>();
            if (enemy == null || enemy.IsDead) continue;

            if (overlapPushSpeed > 0f)
            {
                Vector2 away = (Vector2)c.bounds.center - self;

                // 完全重合时没有「背离方向」可算，零向量归一化还是零，敌人原地不动、人还压在它身上。
                // 这种情况按冲刺方向推，至少能把人从怪身体里挤出来。
                away = away.sqrMagnitude > 0.0001f ? away.normalized : dashDir;

                // 带一点向上分量：纯水平推会把怪压进地板，地面摩擦吃掉一半速度
                enemy.PushAway(away * overlapPushSpeed + Vector2.up * (overlapPushSpeed * 0.2f),
                               overlapPushLock);
            }

            // 去重交给玩家自己的无敌帧：一次压住两只怪也只扣一次
            if (!damaged && overlapDamage > 0 && health != null)
            {
                damaged = true;
                health.TakeDamage(overlapDamage, c.bounds.center);
            }
        }
    }

    private System.Collections.IEnumerator RestoreEnemyCollisionAfter(float delay)
    {
        yield return new WaitForSeconds(delay);
        RestoreEnemyCollision();
    }

    /// <summary>只清掉敌人层那一位，玩家身上原本配的排除层不动。</summary>
    private void RestoreEnemyCollision()
    {
        if (body == null) return;
        body.excludeLayers = body.excludeLayers.value & ~enemyLayers.value;
    }

    /// <summary>把任意输入方向吸附到最近的 45°，只留八个方向。摇杆歪一点也不会冲成半个角度。</summary>
    private static Vector2 SnapTo8(Vector2 v)
    {
        if (v.sqrMagnitude < 0.0001f) return Vector2.right;

        const float step = Mathf.PI / 4f;                       // 45°
        float ang = Mathf.Round(Mathf.Atan2(v.y, v.x) / step) * step;
        return new Vector2(Mathf.Cos(ang), Mathf.Sin(ang));
    }

    /// <summary>
    /// 残影：冲刺途中每隔一小段留一个半透明复制体，自己淡出。
    /// 不用 TrailRenderer 是因为它是一条连续的带子，像素风里会糊成一条光带；
    /// 离散的「定格复制体」和像素画面更搭，也更像老式动作游戏。
    /// </summary>
    private void TickGhost()
    {
        if (sr == null || Time.time < nextGhostTime) return;

        nextGhostTime = Time.time + Mathf.Max(0.01f, dashTime / Mathf.Max(1, dashGhostCount));

        SpawnDashGhost(transform.position, transform.rotation, transform.lossyScale, sr.flipX);
    }

    private void SpawnDashGhost(Vector3 position, Quaternion rotation, Vector3 scale, bool flipX)
    {
        if (sr == null) return;
        if (dashGhostPool == null || dashGhostPool.Length == 0)
        {
            if (!warnedMissingDashGhostPool)
            {
                warnedMissingDashGhostPool = true;
                Debug.LogWarning($"[PlayerController] 「{name}」缺少冲刺残影池，请检查 Player_Network/PlayerFx/DashGhostPool 下是否有挂了 DashGhost 的子对象。", this);
            }
            return;
        }

        DashGhost ghost = null;
        for (int i = 0; i < dashGhostPool.Length; i++)
        {
            int index = (nextDashGhostIndex + i) % dashGhostPool.Length;
            DashGhost candidate = dashGhostPool[index];
            if (candidate == null || candidate.IsPlaying) continue;
            ghost = candidate;
            nextDashGhostIndex = (index + 1) % dashGhostPool.Length;
            break;
        }

        // 极端情况（例如把 dashGhostCount 调到比池子还大）才复用最旧的残影，仍然不生成新对象。
        if (ghost == null)
        {
            ghost = dashGhostPool[nextDashGhostIndex % dashGhostPool.Length];
            nextDashGhostIndex = (nextDashGhostIndex + 1) % dashGhostPool.Length;
        }
        if (ghost == null) return;

        ghost.Play(position, rotation, scale, flipX, sr, dashGhostColor, dashGhostLife);
    }

    /// <summary>联机时房主/其他客户端也补一份本地残影。只做表现，不改位置和玩法状态。</summary>
    public void SpawnRemoteDashGhost(Vector3 position, Quaternion rotation, Vector3 scale, bool flipX)
    {
        if (!dashAfterimage) return;
        SpawnDashGhost(position, rotation, scale, flipX);
    }

    /// <summary>
    /// Animator 里有没有这个参数。不是每个角色的 Animator 都加了 Dash 触发器，
    /// 直接 SetTrigger 会在 Console 刷 "Parameter 'Dash' does not exist"，所以先查一遍。
    /// </summary>
    private bool HasParam(string name)
    {
        if (anim == null) return false;

        if (cachedParams == null)
        {
            var ps = anim.parameters;
            cachedParams = new string[ps.Length];
            for (int i = 0; i < ps.Length; i++) cachedParams[i] = ps[i].name;
        }

        for (int i = 0; i < cachedParams.Length; i++)
            if (cachedParams[i] == name) return true;

        return false;
    }

    // 落地判定：从身体内部往下打一个盒子（BoxCast），只看「脚下有没有朝上的面」。
    //
    // 为什么不用 Collider2D.Distance()：换成 Tilemap 之后，TilemapCollider2D 的 Distance()
    // 拿不到有效法线，它的 bounds 也是整张地图的范围而不是脚下那块瓦片。
    // 结果就是人站得稳稳的却永远判为空中：只能跳一次、动画卡在起跳帧、落地抖动。
    // BoxCast 与地面用的碰撞体类型无关，瓦片 / Composite / 普通 Box 都一样有效。
    private bool CheckGrounded()
    {
        if (body == null) return false;

        Bounds b = body.bounds;

        // 探测盒：宽度略窄于身体（否则贴墙站会探到墙的侧面），
        // 高度取身体下半截，底边离脚底留 5cm 的皮——落地那一帧即使脚稍微陷进地面，
        // 盒子起点也不会「一开始就重叠」（BoxCast 起始重叠时拿不到法线，会误判成空中）。
        float w = Mathf.Clamp(groundCheckWidth, 0.05f, b.size.x * 0.9f);
        float h = Mathf.Max(b.size.y * 0.5f, 0.05f);
        const float skin = 0.05f;

        Vector2 origin = new Vector2(b.center.x, b.min.y + skin + h * 0.5f);
        float probe = skin + Mathf.Max(0.01f, groundCheckDistance);

        // 地面层 + 额外层（Spike）+ 平台层。拆成三个字段是为了不让你每加一种「能站的东西」
        // 就去改 ground 那一栏：地刺、移动平台、单向平台各归各的层。
        int mask = groundLayer.value | extraGroundLayers.value | platformLayers.value;

        // 用「一次拿全部命中」的版本再逐个筛：下穿中的单向平台必须被跳过，
        // 单次 BoxCast 只会给你最近的那一个，没法排除。
        //
        // 6.6 起 BoxCastNonAlloc 废弃，非分配版本改成「ContactFilter2D + 结果数组」。
        // 掩码每帧现算（三个 LayerMask 都可能被 Inspector 改），Trigger 不参与落地判定。
        // 过滤条件放在 filter 里，就不要再往 BoxCast 里传 layerMask —— 传了会走另一个重载，filter 直接被忽略。
        var filter = new ContactFilter2D();
        filter.useTriggers = false;
        filter.SetLayerMask(mask);

        int n = Physics2D.BoxCast(origin, new Vector2(w, h), 0f, Vector2.down,
                                  filter, groundHits, probe);

        groundCollider = null;
        for (int i = 0; i < n; i++)
        {
            RaycastHit2D hit = groundHits[i];

            // 只认朝上的表面：贴着墙时法线是水平的，不能算落地，
            // 否则 jumpCount 每帧被清零，就是无限连跳。
            if (hit.normal.y <= 0.5f) continue;

            // IgnoreCollision 只影响碰撞解算，不影响 BoxCast。
            // 不排除的话：下穿时人已经和平台不碰了，落地检测却还说「站着」，于是永远掉不下去。
            if (body != null && Physics2D.GetIgnoreCollision(body, hit.collider)) continue;

            groundCollider = hit.collider;
            return true;
        }
        return false;
    }

    /// <summary>按 S / 下方向键（或「下 + 空格」）时调用：正踩在单向平台或移动平台上就让它临时放行。</summary>
    private bool TryDropThrough()
    {
        if (!grounded || groundCollider == null || body == null) return false;

        var oneWay = groundCollider.GetComponentInParent<OneWayPlatform>();
        if (oneWay == null) return false;      // 踩的是真地面，下键不应该有任何效果

        oneWay.DropThrough(body);

        // 立刻转成离地状态，否则这一帧后面「落地就回满跳跃次数」的逻辑会把人按回平台上
        grounded = false;
        coyote = 0f;
        buffer = 0f;                            // 空格那一下的跳跃缓冲要清掉，不然人会先弹一下再掉
        if (jumpCount == 0) jumpCount = 1;      // 掉下去也算用掉了地面这一跳
        groundIgnore = 0.08f;                   // 和起跳一样，短暂关掉落地检测，免得下一帧又判成站着
        return true;
    }

    /// <summary>读出脚下移动平台这一步的速度；踩的不是移动平台就清成 0。</summary>
    private void ResolveRidePlatform()
    {
        ridePlatform = null;
        platformVelocity = Vector2.zero;

        if (!grounded || groundCollider == null) return;

        ridePlatform = groundCollider.GetComponentInParent<MovingPlatform>();
        if (ridePlatform == null) return;

        platformVelocity = ridePlatform.LastDelta / Time.fixedDeltaTime;
    }

    /// <summary>
    /// 站在移动平台上时，只对齐竖直速度（水平已在 MoveHorizontally 里并进目标速度）。
    ///
    /// 这里曾经是 rb.position += delta，结果是人在平台上一直往前飘：
    /// 平台是 Kinematic，且执行顺序更早（-50），它这一步的位移在玩家物理步里已经被
    /// 摩擦力 / 接触解算带过一段；再手动补一份同样的位移就是走了两倍。
    /// 现在水平只走「速度对齐」这一条路，两处都不再手动搬位置。
    /// </summary>
    private void CarryWithPlatform()
    {
        if (!grounded || rb == null || ridePlatform == null) return;

        // 平台只横向移动时不用管竖直，交给重力
        if (Mathf.Abs(platformVelocity.y) <= 0.0001f) return;

        // 竖直方向也走速度而不是位置：平台下行时人不会被「悬空一帧、被重力拽下、再被拉回」抖一下
        rb.linearVelocity = new Vector2(rb.linearVelocity.x, platformVelocity.y);
    }

    /// <summary>平台脚本在 Awake 里调用，把自己的层并入地面检测。以后换层也不用手动回来勾。</summary>
    public void AddPlatformLayer(int layer)
    {
        if (layer < 0 || layer > 31) return;
        platformLayers.value |= 1 << layer;
    }

    private void SyncAnimator()
    {
        if (sr != null) sr.flipX = facing < 0;
        if (!HasAnimator) return;

        // 有输入或还有残余速度就算在跑：避免输入抖动让动画瞬间跌回待机。
        // 要减掉平台速度：站在移动平台上时，人相对世界是在动的，相对平台却是静止的，
        // 不减就会「站着不动也在跑」。
        float ownVx = rb.linearVelocity.x - platformVelocity.x;
        bool running = Mathf.Abs(moveX) > 0.1f || Mathf.Abs(ownVx) > 0.5f;

        anim.SetBool(hGrounded, grounded);
        anim.SetBool(hFalling, falling);
        anim.SetBool(hRun, running);

        // 冲刺状态靠布尔驱动而不是靠 exitTime：
        // dashTime 是可调的，用剪辑长度决定什么时候退出经常会对不上，
        // 由逻辑这边说「冲完了」，动画立刻切回 Run/Idle。
        if (hasDashBool) anim.SetBool(hIsDashing, dashing);
    }

    private void Trigger(int hash)
    {
        if (HasAnimator) anim.SetTrigger(hash);
    }

    // ═════════════════════════════ 攻击 ═════════════════════════════
    /// <summary>尝试攻击，返回是否真的打出去。攻击中或冷却中直接忽略。</summary>
    public bool TryAttack()
    {
        if (dead || dashing || !HasAnimator) return false;
        NetworkPlayer weaponOwner = GetCachedNetworkPlayer();
        if (weaponOwner != null && weaponOwner.IsSniperModeActive) return false;
        if (Time.time < attackReadyAt) return false;

        // 攻速提升/拔刀：压缩近战前后摇，并同步加速本次 Attack 动画；判定窗口由 PlayerAttack 按倍率换算。
        float intervalScale = weaponOwner != null
            ? Mathf.Clamp(weaponOwner.MeleeAttackIntervalMultiplier, UpgradeCatalog.MinMeleeAttackIntervalScale, 1f)
            : 1f;
        attackStartTime = Time.time;
        attackIntervalScale = intervalScale;
        attackLockEnd = Time.time + attackLen * intervalScale * Mathf.Clamp01(attackLockRatio);
        attackReadyAt = Time.time + (attackLen + attackCooldown) * intervalScale;

        if (intervalScale < 0.999f)
        {
            anim.speed = 1f / Mathf.Max(0.05f, intervalScale);
            attackAnimSpeedApplied = true;
        }
        else
        {
            RestoreAttackAnimatorSpeed();
        }

        anim.SetTrigger(hAttack);
        GameAudio.PlaySfx(SfxId.PlayerAttack, 0.55f, 1f);
        return true;
    }

    private NetworkPlayer GetCachedNetworkPlayer()
    {
        if (!cachedNetworkPlayerChecked)
        {
            cachedNetworkPlayerChecked = true;
            cachedNetworkPlayer = GetComponent<NetworkPlayer>();
        }
        return cachedNetworkPlayer;
    }

    private void RestoreAttackAnimatorSpeed()
    {
        if (!attackAnimSpeedApplied)
            return;
        attackAnimSpeedApplied = false;
        if (HasAnimator)
            anim.speed = 1f;
    }

    /// <summary>从 Animator 读 Attack 剪辑长度，改动画后不用回来改数字。</summary>
    private void CacheAttackLength()
    {
        attackLen = 0.3f;
        if (anim == null || anim.runtimeAnimatorController == null) return;

        foreach (var clip in anim.runtimeAnimatorController.animationClips)
        {
            if (clip != null && clip.name == attackClipName)
            {
                attackLen = clip.length;
                attackFrameRate = clip.frameRate > 0.01f ? clip.frameRate : 12f;
                return;
            }
        }
        Debug.LogWarning($"[PlayerController] Animator 里没找到「{attackClipName}」剪辑，攻击间隔按 0.3 秒");
    }

    // ═════════════════════════════ 死亡 / 复活 ═════════════════════════════
    public void Die()
    {
        if (!dead)
        {
            GameAudio.PlaySfx(SfxId.PlayerDeath, 0.72f, 1f);
            CombatFeedback.NotifyPlayerDied();
        }
        dead = true;
        attackLockEnd = 0f;
        attackBufferedUntil = 0f;
        RestoreAttackAnimatorSpeed();
        // 死的时候冲刺必须断掉，否则尸体还会滑一段。
        // 走 EndDash 而不是直接置 false，是为了把「向下冲」临时开的连续检测一并还原回来。
        if (dashing) EndDash();
        dashing = false;
        dashEndTime = 0f;
        rb.linearVelocity = Vector2.zero;

        if (!HasAnimator) return;
        anim.SetBool(hRun, false);

        // 先把还挂着的攻击/受击触发器清掉，再置 Dead。
        // 这两条也是 AnyState 过渡，只要条件还成立就会被消费掉：
        // 死亡那一帧如果正好按了攻击，死亡会被攻击动画顶掉一整段时长。
        anim.ResetTrigger(hAttack);
        anim.ResetTrigger(hHit);
        anim.SetTrigger(hDead);
    }

    public void Revive()
    {
        dead = false;
        attackLockEnd = 0f;
        attackReadyAt = 0f;
        attackBufferedUntil = 0f;
        attackIntervalScale = 1f;
        RestoreAttackAnimatorSpeed();
        moveX = 0f;
        jumpCount = 0;
        falling = false;
        dashing = false;
        dashEndTime = 0f;
        dashReadyAt = 0f;
        airDashesLeft = maxAirDashCount;

        // Dead 状态没有出口连线（否则死亡动画播完会自己爬起来播待机），
        // 所以复活必须手动把状态机复位回默认状态，否则角色会停在死亡帧不动。
        if (HasAnimator)
        {
            anim.Rebind();
            anim.SetBool(hRun, false);
        }
    }

    // ═════════════════════════════ 工具 ═════════════════════════════
    private Collider2D FindBody()
    {
        var cols = GetComponents<Collider2D>();
        foreach (var c in cols)
            if (!c.isTrigger) return c;

        // 只有 Trigger 的话，落地检测、单向平台的位置判定、脚下 BoxCast 全都会拿错碰撞体，
        // 表现是「站不住 / 一直抬脚 / 从平台上掉不下去」。这是硬性配置，只报错不顶替。
        // 只在运行时报：编辑器里画 Gizmos 也会走到这里，别在选中物体时刷屏。
        if (Application.isPlaying && cols.Length > 0)
            Debug.LogError($"[PlayerController] 「{name}」身上只有一个 Is Trigger 的碰撞体，没有实体碰撞体。" +
                           "角色需要一个不勾 Is Trigger 的 BoxCollider2D 当身体，否则所有落地/平台判定都会失准。", this);

        return cols.Length > 0 ? cols[0] : null;
    }

    private void OnDrawGizmosSelected()
    {
        var col = Application.isPlaying ? body : FindBody();
        if (col == null) return;

        Bounds b = col.bounds;
        float w = Mathf.Clamp(groundCheckWidth, 0.05f, b.size.x * 0.9f);
        float h = Mathf.Max(b.size.y * 0.5f, 0.05f);
        const float skin = 0.05f;

        Vector3 origin = new Vector3(b.center.x, b.min.y + skin + h * 0.5f, 0f);

        Gizmos.color = Application.isPlaying && grounded ? Color.green : Color.yellow;
        Gizmos.DrawWireCube(origin, new Vector3(w, h, 0.1f));

        // 下探深度：绿=落地，黄=空中
        Gizmos.DrawLine(new Vector3(b.center.x - w * 0.5f, origin.y - h * 0.5f, 0f),
                        new Vector3(b.center.x - w * 0.5f, b.min.y - groundCheckDistance, 0f));
    }
}
