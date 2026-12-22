using UnityEngine;

/// <summary>
/// 史莱姆：落地 → 短暂停顿 → 斜上方弹跳 → 落地急停，循环。
/// 生命、受击、死亡、朝向全部继承自基类 Enemy，这里只写「怎么跳」和「怎么找人」。
///
/// 轨迹用「角度 + 初速」描述，比分开填 x/y 速度直观：
///   角度 90° = 原地垂直跳，55° = 明显的斜向弹跳，35° = 贴地前扑。
///   想让它跑得快，优先压低角度（轨迹更平、水平分量更大），而不是一味加初速。
///
/// 和蝙蝠的区别：这个受重力、不会飞，所以必须做悬崖检测，
/// 否则一跳到平台边缘就会直接掉下去。
/// </summary>
[DisallowMultipleComponent]
public class EnemySlime : Enemy
{
    // ───────────────────────────── 跳跃 ─────────────────────────────
    [Header("史莱姆 · 跳跃 Hop")]
    [Tooltip("落地后停多久再起跳（秒）。这是唯一的节奏旋钮：越大越慢。0.4 有明显停顿，0.7 以上很悠闲")]
    public float hopInterval = 0.4f;

    [Tooltip("起跳角度（度）。90 = 原地垂直跳；52 = 标准斜向弹跳；35 = 贴地前扑。想更快就压低角度，但不要低于 30（低于 30 竖直分量太小，看着像贴地滑行）")]
    [Range(30f, 90f)] public float hopAngle = 52f;

    [Tooltip("起跳初速大小。决定跳多高跳多远：6 = 小跳，7.5 = 标准，9 以上 = 蹦得很凶")]
    public float hopSpeed = 7.5f;

    [Tooltip("初始朝向：1 = 右，-1 = 左")]
    public int startDirection = 1;

    [Tooltip("重力倍数。3 比较扎实，1 会像气球飘半天")]
    public float gravityScale = 3f;

    [Tooltip("空中撞到墙时把水平速度反向，避免贴着墙一直往上蹭")]
    public bool bounceOnWall = true;

    // ───────────────────────────── 巡逻随机 ─────────────────────────────
    [Header("史莱姆 · 巡逻随机 Patrol Random")]
    [Tooltip("出生时随机一套力度/角度，让每只史莱姆弹得不一样，不会一整排同步跳。\n" +
             "间隔不参与随机：那个值要保持「填多少就是多少」")]
    public bool randomizeOnStart = true;

    [Tooltip("每次起跳间隔的随机幅度。0.3 = 每跳在 ±15% 内浮动，平均值仍然是 Hop Interval。\n" +
             "只影响「这一次和下一次差多少」，不会把设置值整体拉偏")]
    [Range(0f, 0.8f)] public float intervalJitter = 0.3f;

    [Tooltip("起跳初速的随机幅度。0.15 = ±15%")]
    [Range(0f, 0.5f)] public float speedJitter = 0.15f;

    [Tooltip("起跳角度的随机幅度（度）。8 = 有的跳得陡一点、有的平一点")]
    [Range(0f, 30f)] public float angleJitter = 8f;

    [Tooltip("初始朝向也随机，避免同一批怪全朝同一边")]
    public bool randomStartDirection = true;

    [Tooltip("每次起跳前有多大概率随机调头。0.12 = 偶尔拐一下，巡逻不像机械往复")]
    [Range(0f, 0.6f)] public float turnChancePerHop = 0.12f;

    [Tooltip("多久检查一次有没有真的移动（秒）。0 = 关闭卡住检测")]
    public float stuckTime = 1.5f;

    [Tooltip("一个检查周期内位移小于这个值就算卡住（世界单位）")]
    public float stuckDistance = 0.35f;

    [Tooltip("卡住时改为垂直起跳脱困（两侧都是墙的角落靠这个逃出来）")]
    public bool escapeHopOnStuck = true;

    // ───────────────────────────── 索敌 ─────────────────────────────
    [Header("史莱姆 · 索敌 Sight")]
    [Tooltip("发现玩家的半径。0 = 完全不索敌，只按初始方向巡逻")]
    public float sightRadius = 5f;

    [Tooltip("高度差超过这个值就看不见。玩家在上一层平台时不该被它发现")]
    public float sightMaxHeightDiff = 1.8f;

    [Tooltip("追击时起跳间隔的倍率。0.55 = 追击节奏比巡逻快近一倍，1 = 追不追都一样慢。用倍率而不是独立秒数，是为了让 Hop Interval 永远有效")]
    [Range(0.2f, 1f)] public float chaseIntervalScale = 0.55f;

    [Tooltip("玩家跑出范围后还会朝那个方向追多久（秒）。给一点记忆，避免它在范围边缘来回犹豫")]
    public float loseSightTime = 1.5f;

    [Tooltip("被主角打中后无视视野强制追击多久（秒）。0 = 挨打也不锁定，适合纯巡逻怪")]
    public float provokedTime = 6f;

    // ───────────────────────────── 地形检测 ─────────────────────────────
    [Header("史莱姆 · 地形检测 Detect")]
    [Tooltip("哪些层算地面。你项目里 Ground 是第 3 层")]
    public LayerMask groundLayer = 1 << 3;

    [Tooltip("哪些层算墙。你项目里 Wall 是第 6 层。墙直接放在 Ground 层时这里留空也能用")]
    public LayerMask wallLayer = 1 << 6;

    [Tooltip("额外算地面的层。项目里移动平台 / 单向平台是第 10 层。\n" +
             "不加的话，史莱姆跳上平台会以为自己悬空 —— 不跳、也不转身，就那么干站着")]
    public LayerMask extraGroundLayers = 1 << 10;

    [Tooltip("撞墙检测的额外距离")]
    public float wallCheckDistance = 0.1f;

    [Tooltip("悬崖检测点离开身体中心的水平距离（格）。\n" +
             "别用碰撞体宽度算：碰撞体常常比精灵宽好几倍，站在一格宽的小平台上会被误判成「两侧都是悬崖」，于是原地跳个不停")]
    [Min(0.05f)] public float ledgeProbeOffset = 0.3f;

    [Tooltip("悬崖检测往下探的深度，要比身体半高略大")]
    public float ledgeCheckDepth = 0.6f;

    [Tooltip("勾上后，每次起跳/被挡/卡住都会在 Console 打一行原因。排查「原地跳」时打开，看完记得关")]
    public bool debugHop;

    [Tooltip("落地检测往下探的距离。太小会在斜坡上误判浮空")]
    public float groundCheckDistance = 0.1f;

    // ───────────────────────────── 扑击 ─────────────────────────────
    [Header("史莱姆 · 扑击 Lunge")]
    [Tooltip("发现玩家的距离。玩家在这个距离内、且位于自己的朝向前方时，起跳会改播 Attack 动画并加速")]
    public float lungeRange = 3.5f;

    [Tooltip("扑击时初速的倍数。1 = 不加速，只换动画")]
    public float lungeSpeedScale = 1.12f;

    [Tooltip("扑击时角度压低多少度。压平了才像「扑」，保持原角度就是普通跳")]
    [Range(0f, 45f)] public float lungeAngleDrop = 15f;

    [Tooltip("高度差超过这个值就不扑（玩家在头顶或脚底时忽略）")]
    public float lungeMaxHeightDiff = 1.2f;

    // ───────────────────────────── 动画 ─────────────────────────────
    [Header("史莱姆 · 动画 Animator")]
    [Tooltip("Animator 里表示「站在地面」的 Bool 参数名。控制器里没有这个参数就留空")]
    public string paramGrounded = "Grounded";

    [Tooltip("Animator 里表示「扑击」的 Trigger 参数名。控制器里没有就留空")]
    public string paramAttack = "Attack";

    // ───────────────────────────── 运行时 ─────────────────────────────
    private float nextHopTime;
    private float nextTurnTime;
    private bool grounded = true;      // 开局当成在地面，否则第一帧会切到 Jump 动画
    private int hGrounded;
    private bool hasGrounded;
    private int hAttack;
    private bool hasAttack;
    private Transform player;

    private bool chasing;              // 是否处于追击（看到过玩家，还没超出记忆时间）
    private float lastSeenTime = -999f;
    private float provokedUntil;       // 受击强制追击的截止时刻

    // 随机化用：记录 Inspector 里填的原始值，抖动永远基于它算，
    // 否则每次 Awake 都在上一次的结果上再抖，调参就没参照了。
    // （只保留力度和角度两项：间隔不再参与出生随机，见 RandomizePersonality）
    private float baseHopSpeed;
    private float baseHopAngle;

    // 卡住检测
    private Vector2 lastStuckPos;
    private float lastStuckCheck;
    private int stuckCount;            // 连续判定为卡住的次数
    private int blockedCount;          // 连续被墙/悬崖挡住的次数

    // 起跳后的「地面失明期」。没有它，刚离地那一帧还会被判在地面，
    // 于是「落地急停」把刚给的水平速度清掉，只剩竖直分量 —— 表现就是原地蹦。
    private float airborneUntil;

    // 射线缓冲。数组式查询（非分配）复用这一份，避免每次检测都给 GC 送垃圾
    private readonly RaycastHit2D[] hits = new RaycastHit2D[8];

    // 转身冷却：贴着墙时不加冷却会每帧来回翻向，原地抽搐
    private const float TurnCooldown = 0.15f;

    // 转向玩家的死区：玩家正好在正上方时 dx 会来回抖，留 0.25 的宽容
    private const float FaceDeadZone = 0.25f;

    // 起跳角度的硬下限（度）。竖直初速 = 初速 × sin(角度)：
    // 15° 时 8 的初速只有 2.07，配重力倍数 3 最高只抬 0.07 格（不到身高的 1/9），
    // 表现就是贴着地面滑出去而不是跳起来。30° 能抬约 0.27 格（约 40% 身位），是「看得出在跳」的最低线。
    private const float MinHopAngle = 30f;

    // ═════════════════════════════ 基类钩子 ═════════════════════════════
    protected override void OnAwake()
    {
        rb.gravityScale = Mathf.Max(0.1f, gravityScale);

        baseHopSpeed = hopSpeed;
        // 先夹一次基准角：Inspector 里手填了过小的角度也会被拉回可跳范围
        baseHopAngle = Mathf.Clamp(hopAngle, MinHopAngle, 90f);
        hopAngle = baseHopAngle;

        // 朝向随机跟「性格随机」本来是两件事，过去它被写在 RandomizePersonality 里，
        // 于是关掉 Randomize On Start 时 Random Start Direction 会跟着一起失效，
        // 而且 Console 里没有任何提示。现在拆开，各自独立生效。
        dir = startDirection >= 0 ? 1 : -1;
        if (randomStartDirection && Random.value < 0.5f) dir = -dir;

        if (randomizeOnStart) RandomizePersonality();

        // 首跳也用 hopInterval 算，只做「错开」而不做「提前」。
        // 以前这里写的是 0.2 ~ 0.9 秒的绝对值：Hop Interval 填 2 秒时，
        // 开局第一跳只有 0.5 秒，之后就变成 2 秒 —— 你看到的「间隔和设置对不上」有一半来自这里。
        nextHopTime = Time.time + HopInterval * Random.Range(0.15f, 1f);

        grounded = true;
        lastStuckPos = rb.position;
        lastStuckCheck = Time.time;

        // 参数不存在就跳过，避免刷 "Parameter does not exist"；
        // 但填了名字却不存在的，是配置错，要点名报出来（表现是落地/扑击动画永远不切）
        hasGrounded = HasParam(paramGrounded, AnimatorControllerParameterType.Bool);
        hasAttack = HasParam(paramAttack, AnimatorControllerParameterType.Trigger);
        hGrounded = Animator.StringToHash(paramGrounded);
        hAttack = Animator.StringToHash(paramAttack);
        WarnMissingParam(paramGrounded, hasGrounded, "Bool");
        WarnMissingParam(paramAttack, hasAttack, "Trigger");

        if (hasGrounded) anim.SetBool(hGrounded, true);

        CachePlayer();
    }

    protected override void OnUpdate()
    {
        if (hasGrounded) anim.SetBool(hGrounded, grounded);
    }

    protected override void OnMove()
    {
        UpdateSight();

        bool wasGrounded = grounded;
        bool onGround = CheckGrounded();

        // 起跳后的 50ms 内一律当作空中。
        // 原因：OnMove 是在物理积分之前跑的，起跳这一帧设置完速度后，
        // 下一帧的位置只抬高了 0.13 格，地面检测盒还压在脚底上，grounded 依旧是 true。
        // 于是下面那句「落地急停」把刚给的水平速度清成 0，只留下竖直分量，
        // 表现出来就是「只原地上下弹，从不横着走」。
        grounded = onGround && Time.time >= airborneUntil;

        // 卡住处理可能已经替它起跳了（脱困跳）。这一帧必须收手：
        // 继续往下的「落地急停」会把刚给的水平速度清零，脱困跳就只剩垂直分量 ——
        // 正是「原地上下弹、怎么也不肯走」的直接来源。
        if (CheckStuck()) return;

        if (grounded)
        {
            // 刚落地的这一帧才开始计时。
            // 这样 hopInterval 就是纯粹的「落地后停多久」，不受跳多高、滞空多久影响。
            // 正常节奏只有这一处写 nextHopTime（起跳时不再重复写一遍），
            // 否则「间隔到底从哪一刻算起」就有两个答案，调参时根本对不上。
            // 例外只有两个，都在下面：被墙/悬崖挡住时的短停顿、卡住时的立即起跳。
            if (!wasGrounded)
                nextHopTime = Time.time + Mathf.Max(0.08f, HopInterval * RandomIntervalScale());

            // 落地急停：不清掉水平速度的话，它会带着上一步的惯性滑出去
            if (Mathf.Abs(rb.linearVelocity.x) > 0.01f)
                rb.linearVelocity = new Vector2(0f, rb.linearVelocity.y);

            if (Time.time < nextHopTime) return;

            // 随机调头：让「来回跳」不至于像节拍器。追击时不乱转，否则会追着玩家原地打转
            if (!chasing && turnChancePerHop > 0f && Random.value < turnChancePerHop)
            {
                nextTurnTime = 0f;
                Turn();
            }

            // 前面是墙或者悬崖：先转身，这一次不跳
            bool wall = WallAhead();
            bool ledge = !wall && LedgeAhead();
            if (wall || ledge)
            {
                blockedCount++;
                LogHop(wall ? "前方有墙，转身" : "前方是悬崖，转身");

                // 被挡住时必须能立刻转身，否则冷却会把「转身」吞掉，
                // 表现就是站在墙前一直不动——这就是「卡在角落」的常见形态。
                nextTurnTime = 0f;
                Turn(true);

                if (blockedCount >= 2)
                {
                    // 两边都被挡 = 怎么转身都在原地。
                    // 过去这里走「垂直逃困跳」，可垂直跳不产生任何水平位移，
                    // 一旦地形判定有偏差就是无限原地跳。改成正常起跳：
                    // 真的被墙挡住，物理会让它撞回来；判定是误报，它就能走开。
                    blockedCount = 0;
                    Hop();
                }
                else
                {
                    // 停顿也随机，别每次都是同样的 0.2 秒
                    nextHopTime = Time.time + Random.Range(0.12f, 0.35f);
                }
                return;
            }

            blockedCount = 0;
            Hop();
            return;
        }

        // 空中撞墙：反向弹一下，否则会贴着墙一直往上蹭、永远不落地
        if (bounceOnWall && WallAhead())
        {
            // 只有「正在往墙里飞」才反弹。少了这个判断，贴墙悬停时每过一个转身冷却（0.15s）
            // 就会翻一次水平速度 —— 6~7Hz 的左右抽搐，看着像触电。
            if (Mathf.Sign(rb.linearVelocity.x) == dir) Turn(true);
        }
    }

    // ═════════════════════════════ 随机化与脱困 ═════════════════════════════
    // 每只怪在 Awake 时抽一套自己的参数：力度、角度不同，
    // 这样即使同一个预制体刷了十只，看起来也像十只不同的怪。
    //
    // 间隔故意不在这里抖。这个字段的语义是「Inspector 里填多少，平均就跳多快」，
    // 一旦出生时抖一次、每跳再抖一次，两次叠加的实际范围是 ±49.5%，
    // 填 2 秒会看到 1.0 ~ 3.0 秒，怎么调都对不上手感 —— 这就是「设置和实际冲突」的根。
    private void RandomizePersonality()
    {
        hopSpeed = Jitter(baseHopSpeed, speedJitter, 0.5f);     // speedJitter 是百分比（0.15 = ±15%），走 Jitter 没错

        // 角度抖动是「度」，必须加减，不能走 Jitter()。
        // Jitter 的 amount 是乘数：把 8 传进去算的是 55 × (1 ± 8)，即 -385° ~ +495°，
        // 再被 Clamp 到 [15, 90] —— 结果约 45% 的史莱姆被夹到 15°（贴地滑行、跳不起来），
        // 约 46% 被夹到 90°（原地垂直蹦、不横移），只有不到 9% 落在正常区间。
        // 这就是「有的史莱姆跳不起来 / 只会原地蹦」的根因：出生时抽一次角度就定死了。
        float offset = angleJitter > 0f ? Random.Range(-angleJitter, angleJitter) : 0f;
        hopAngle = Mathf.Clamp(baseHopAngle + offset, MinHopAngle, 90f);
    }

    /// <summary>以 value 为基准做 ±amount 的<strong>比例</strong>随机（0.15 = ±15%），结果不低于 minAbs。角度是绝对度数，不要用它。</summary>
    private static float Jitter(float value, float amount, float minAbs)
    {
        if (amount <= 0f) return value;

        float v = value * (1f + Random.Range(-amount, amount));
        return Mathf.Max(minAbs, v);
    }

    // 每次起跳的间隔再抖一下，避免「一秒跳两次半」这种完全等距的节拍。
    // 只取 intervalJitter 的一半，是因为出生随机已经不碰间隔了 ——
    // 现在全工程只有这一处在抖间隔，平均下来就等于 Hop Interval，调参所见即所得。
    private float RandomIntervalScale()
    {
        if (intervalJitter <= 0f) return 1f;

        float half = intervalJitter * 0.5f;
        return Random.Range(1f - half, 1f + half);
    }

    /// <summary>
    /// 兜底：站在地上、该跳却一个周期内几乎没挪动，就换方向；连续两个周期没动就脱困跳。
    /// 靠「位置」而不是「状态」判断，所以不管是被墙卡住、被悬崖卡住还是被别的东西顶住都能抓到。
    ///
    /// 返回 true 表示「这一帧已经替它起跳了」，调用方要立刻收手 ——
    /// 否则后面的落地分支会把刚给的水平速度当成惯性清掉，脱困跳就退化成垂直原地弹。
    /// </summary>
    private bool CheckStuck()
    {
        if (stuckTime <= 0f) return false;

        // 只在「已经落地、正在数着时间等起跳」的阶段算卡住。
        // 少了这个判断，被天花板或墙挡住的那段滞空也会被当成卡住，
        // 于是它会在半空突然换方向，落地时又朝反方向弹 —— 看起来像乱跳。
        if (!grounded)
        {
            lastStuckPos = rb.position;
            lastStuckCheck = Time.time;
            return false;
        }

        // 还在「落地后的正常停顿」里不算卡住。
        // hopInterval 完全可以比 stuckTime 长（预制体里就是 2 秒），
        // 少了这个判断，每次正常的休息都会被误判成卡住，于是提前起跳 + 乱换方向。
        if (Time.time < nextHopTime)
        {
            lastStuckPos = rb.position;
            lastStuckCheck = Time.time;
            return false;
        }

        if (Time.time < lastStuckCheck + stuckTime) return false;

        lastStuckCheck = Time.time;

        float moved = Mathf.Abs(rb.position.x - lastStuckPos.x) + Mathf.Abs(rb.position.y - lastStuckPos.y);
        lastStuckPos = rb.position;

        if (moved >= Mathf.Max(0.05f, stuckDistance))
        {
            stuckCount = 0;
            return false;
        }

        stuckCount++;
        nextTurnTime = 0f;
        nextHopTime = Time.time;                       // 立刻动起来，别再站着
        LogHop($"卡住（位移不足 {stuckDistance}），换方向");

        // 追击中不随机换边，否则会绕着玩家左右乱甩；只保证它别停在原地
        if (!chasing)
            dir = Random.value < 0.5f ? -1 : 1;        // 随机挑边，两只怪不会同步

        if (stuckCount >= 2 && escapeHopOnStuck)
        {
            stuckCount = 0;
            EscapeHop(chasing);
            return true;
        }

        return false;
    }

    // 脱困跳：比普通跳陡得多，但仍保留一半水平分量。
    // 早先只留 0.25，几乎等于垂直跳 —— 而垂直跳不产生任何水平位移，
    // 连续触发就变成「原地上下弹，怎么也不肯走」。
    // keepDirection：追击时保留当前朝向，不要为了脱困把自己甩到反方向
    private void EscapeHop(bool keepDirection = false)
    {
        if (!keepDirection) dir = Random.value < 0.5f ? -1 : 1;

        float speed = hopSpeed * 0.9f;
        rb.linearVelocity = new Vector2(dir * speed * 0.55f, speed);

        airborneUntil = Time.time + 0.05f;

        LogHop("脱困跳");
    }

    // ═════════════════════════════ 索敌 ═════════════════════════════
    // 三层判断，缺一层就会出现「看得见却不追」或「明明没看见还追」：
    //   1. 视野范围（半径 + 高度差）
    //   2. 记忆时间（跑出范围后还会朝那个方向追一会儿）
    //   3. 受击锁定（被打后无视一切，强制追一段时间）
    private void UpdateSight()
    {
        if (CanSeePlayer())
        {
            lastSeenTime = Time.time;
            chasing = true;
        }
        else if (chasing && Time.time - lastSeenTime > loseSightTime)
        {
            chasing = false;
        }

        // 受击锁定优先级最高：被打过就一定要找到打它的人
        if (Time.time < provokedUntil && player != null)
        {
            chasing = true;
            lastSeenTime = Time.time;
        }

        if (chasing) FaceTarget();
    }

    private bool CanSeePlayer()
    {
        if (player == null || sightRadius <= 0f) return false;

        float dx = player.position.x - Center.x;
        float dy = player.position.y - Center.y;

        return Mathf.Abs(dx) <= sightRadius && Mathf.Abs(dy) <= sightMaxHeightDiff;
    }

    // 朝玩家转身。但目标方向被墙挡住时不转，交给撞墙逻辑去绕，
    // 否则贴墙时会「转身 → 转回 → 转身」每帧抽搐。
    private void FaceTarget()
    {
        if (player == null) return;

        float dx = player.position.x - Center.x;
        if (Mathf.Abs(dx) < FaceDeadZone) return;

        int want = dx > 0f ? 1 : -1;
        if (want == dir) return;

        // 那个方向是墙就别对着墙傻转，交给撞墙逻辑去绕。
        // 这里同样要走「排除自己」的判定，否则会永远以为是墙、永远不纠正朝向。
        float dist = HalfWidth + wallCheckDistance;
        if (SolidAt(Vector2.right * want, dist)) return;

        dir = want;
    }

    // 被打：立刻面向攻击者，并在 provokedTime 内无视视野锁定玩家。
    // 「面向攻击者」顺带解决受击动画的方向问题——flipX 跟着 dir 走，动画才会朝被打的那一侧。
    protected override void OnDamaged(Vector2 from)
    {
        CachePlayer();

        provokedUntil = Time.time + Mathf.Max(0f, provokedTime);
        lastSeenTime = Time.time;
        chasing = true;

        float dx = from.x - Center.x;
        if (Mathf.Abs(dx) > 0.05f)
        {
            dir = dx > 0f ? 1 : -1;
            if (sr != null) sr.flipX = dir < 0;   // 同一帧就翻好，不等下一帧 Update
        }
    }

    private void CachePlayer()
    {
        if (player != null) return;

        var go = GameObject.FindGameObjectWithTag("Player");
        if (go != null) player = go.transform;
    }

    // 死亡时把扑击触发器也清掉。Attack 同样是 AnyState 过渡，
    // 死在「刚起跳/刚扑出去」的那一帧时它会残留，把 Dead 状态抢走。
    protected override void OnDied()
    {
        ClearTrigger(hAttack, hasAttack);
    }

    // 节奏只有一个旋钮（hopInterval），追击时按倍率缩短。
    // 早先用「独立秒数」写，结果只要玩家在视野内就永远走另一套值，
    // 调 Hop Interval 完全没反应——这是「怎么改都没用」的根因。
    //
    // 另外：已经进入扑击距离时不再加速，留出蓄力停顿，玩家才有反应时间；
    // 否则它会贴脸连跳、每半秒撞你一次。
    private float HopInterval
    {
        get
        {
            float baseInterval = Mathf.Max(0f, hopInterval);

            bool rushing = chasing && !CanLunge();
            float v = rushing ? baseInterval * Mathf.Clamp(chaseIntervalScale, 0.1f, 1f) : baseInterval;

            return Mathf.Max(v, 0.08f);    // 再快也留 80ms，低于这个时长落地即弹，看起来像抽搐
        }
    }

    // ═════════════════════════════ 起跳（含扑击） ═════════════════════════════
    // 玩家在自己朝向前方且距离够近时，把这一次「普通跳」升级成「扑击」：
    // 更快 + 更平，也就是更贴地地冲出去。
    private void Hop()
    {
        bool lunge = CanLunge();

        if (lunge && hasAttack) anim.SetTrigger(hAttack);

        // 扑击压平角度，但同样不能跌破 MinHopAngle：否则压低角度 + 加速会变成贴地冲刺，看不出在跳
        float angle = lunge ? Mathf.Max(MinHopAngle, hopAngle - lungeAngleDrop) : hopAngle;
        float speed = lunge ? hopSpeed * lungeSpeedScale : hopSpeed;

        float rad = angle * Mathf.Deg2Rad;
        rb.linearVelocity = new Vector2(dir * Mathf.Cos(rad) * speed, Mathf.Sin(rad) * speed);

        airborneUntil = Time.time + 0.05f;

        LogHop(lunge ? $"扑击 角度{angle:F0}° 速度{speed:F1}" : $"起跳 角度{angle:F0}° 速度{speed:F1}");
    }

    private bool CanLunge()
    {
        if (player == null) return false;

        float dx = player.position.x - Center.x;
        float dy = player.position.y - Center.y;

        if (Mathf.Abs(dx) > lungeRange) return false;
        if (Mathf.Abs(dy) > lungeMaxHeightDiff) return false;
        return Mathf.Sign(dx) == dir;      // 只扑朝向前方的，背后不管
    }

    private bool HasParam(string name, AnimatorControllerParameterType type)
    {
        if (anim == null || string.IsNullOrEmpty(name)) return false;

        foreach (var p in anim.parameters)
            if (p.name == name && p.type == type) return true;

        return false;
    }

    private void Turn(bool flipVelocity = false)
    {
        if (Time.time < nextTurnTime) return;

        dir = -dir;
        nextTurnTime = Time.time + TurnCooldown;

        if (flipVelocity)
            rb.linearVelocity = new Vector2(-rb.linearVelocity.x, rb.linearVelocity.y);
    }

    // ═════════════════════════════ 检测 ═════════════════════════════
    // 用「贴着脚底的扁盒子」而不是射线：射线起点一旦落在地面内部就打不到了，
    // 表现为站在地上却一直以为自己悬空、永远不跳。Overlap 是体积相交，没有这个问题。
    private bool CheckGrounded()
    {
        if (Body == null) return false;

        Bounds b = Body.bounds;
        float h = Mathf.Max(0.02f, groundCheckDistance);
        Vector2 size = new Vector2(Mathf.Max(0.02f, b.size.x * 0.9f), h);

        // 盒子中心放在脚底往下半个厚度，稍微上抬 0.01，让盒顶刚好擦过脚底
        Vector2 center = new Vector2(b.center.x, b.min.y - h * 0.5f + 0.01f);

        // 平台层也要算地面：单向平台对敌人是实心的，史莱姆能跳上去站住。
        // 只查 Ground 层的话，它会站在平台上却以为自己悬空，于是既不跳也不转身。
        int mask = groundLayer.value | extraGroundLayers.value;
        return Physics2D.OverlapBox(center, size, 0f, mask) != null;
    }

    // 撞墙判定：只认实体碰撞体，并且跳过自己身上的（血条、特效、脚底触发器这些子物体会自报「前方是墙」）。
    // 项目里 Queries Start In Colliders 是开着的，射线起点在自己的碰撞体内部，
    // 一旦自己不小心也在检测层上，就会永远判定为「贴着墙」。
    private bool WallAhead() => SolidAt(Vector2.right * dir, HalfWidth + wallCheckDistance);

    private bool SolidAt(Vector2 direction, float dist)
    {
        int mask = groundLayer.value | wallLayer.value;

        // 起点本身就在碰撞体里（拖放时半截插进地形，是最常见的一种），
        // 射线从实心内部出发会立刻命中那一块，于是「前方有墙」永远为真，
        // 转身也永远转不出结果 —— 表现就是站在原地一直弹。
        // 这种时候阻挡判定没有意义，当作前面畅通，让它先跳出去。
        if (Physics2D.OverlapPoint(Center, mask) != null) return false;

        // 6.6 起 RaycastNonAlloc 跟 BoxCastNonAlloc 一起废弃，非分配版本改成「ContactFilter2D + 结果数组」。
        // 旧版非分配查询本来就不查 Trigger，这里显式关掉，行为不变；层掩码仍按两个 LayerMask 现算。
        var filter = new ContactFilter2D();
        filter.useTriggers = false;
        filter.SetLayerMask(mask);

        int n = Physics2D.Raycast(Center, direction, filter, hits, dist);

        for (int i = 0; i < n; i++)
        {
            var c = hits[i].collider;
            if (c == null || c.isTrigger) continue;
            if (c.transform.IsChildOf(transform)) continue;   // 自己
            return true;
        }
        return false;
    }

    // 身前下方没有地面 = 前面是悬崖，该掉头了。
    // 探测点用固定偏移，不跟碰撞体宽度走：碰撞体常是精灵的三倍宽，
    // 拿半宽去探，站在一格宽的小平台上就会两侧都判成悬崖，于是原地跳个不停。
    private bool LedgeAhead()
    {
        if (Body == null) return false;

        // 平台层同样要算：站在平台上时，探测点下方的那块地面就是平台本身。
        // 只查 Ground 层，它会在平台中央就判成「前面是悬崖」，于是原地转身、永远不跳。
        int mask = groundLayer.value | extraGroundLayers.value;

        float probe = Mathf.Max(0.05f, ledgeProbeOffset);
        Vector2 origin = new Vector2(Center.x + dir * probe, Center.y);
        return Physics2D.Raycast(origin, Vector2.down, HalfHeight + ledgeCheckDepth, mask).collider == null;
    }

    private void LogHop(string why)
    {
        if (!debugHop) return;
        Debug.Log($"[Slime] {why}  朝向={(dir > 0 ? "右" : "左")}  位置={rb.position}", this);
    }

    // ═════════════════════════════ 调试 ═════════════════════════════
    protected override void DrawGizmos()
    {
        Vector2 c = Center;
        int d = Application.isPlaying ? dir : (startDirection >= 0 ? 1 : -1);

        // 落地检测扁盒子
        Gizmos.color = new Color(0.3f, 1f, 0.5f, 0.9f);
        Bounds b = Body != null ? Body.bounds : new Bounds(transform.position, Vector3.one);
        float h = Mathf.Max(0.02f, groundCheckDistance);
        Vector3 boxCenter = new Vector3(b.center.x, b.min.y - h * 0.5f + 0.01f, 0f);
        Gizmos.DrawWireCube(boxCenter, new Vector3(Mathf.Max(0.02f, b.size.x * 0.9f), h, 0.02f));

        // 撞墙检测
        Gizmos.color = new Color(1f, 0.6f, 0.2f, 0.9f);
        Vector3 wallStart = new Vector3(c.x, c.y, 0f);
        Gizmos.DrawLine(wallStart, wallStart + new Vector3(d * (HalfWidth + wallCheckDistance), 0f, 0f));

        // 悬崖检测
        Gizmos.color = new Color(1f, 0.25f, 0.25f, 0.9f);
        float probe = Mathf.Max(0.05f, ledgeProbeOffset);
        Vector3 ledgeStart = new Vector3(c.x + d * probe, c.y, 0f);
        Gizmos.DrawLine(ledgeStart, ledgeStart + new Vector3(0f, -(HalfHeight + ledgeCheckDepth), 0f));

        // 索敌半径
        if (sightRadius > 0f)
        {
            Gizmos.color = new Color(0.4f, 1f, 1f, 0.25f);
            Gizmos.DrawWireSphere(c, sightRadius);
        }

        // 跳跃轨迹预览：改角度 / 初速能立刻看到弧线变成什么形状
        Gizmos.color = new Color(0.45f, 0.85f, 1f, 0.9f);
        float g = Mathf.Abs(Physics2D.gravity.y) * Mathf.Max(0.1f, gravityScale);
        float rad = hopAngle * Mathf.Deg2Rad;
        Vector2 v0 = new Vector2(d * Mathf.Cos(rad), Mathf.Sin(rad)) * hopSpeed;
        float tEnd = 2f * v0.y / Mathf.Max(0.01f, g);

        Vector2 prev = c;
        for (int i = 1; i <= 24; i++)
        {
            float t = tEnd * i / 24f;
            Vector2 pnt = c + new Vector2(v0.x * t, v0.y * t - 0.5f * g * t * t);
            Gizmos.DrawLine(prev, pnt);
            prev = pnt;
        }
        Gizmos.DrawWireSphere(prev, 0.07f);
    }
}
