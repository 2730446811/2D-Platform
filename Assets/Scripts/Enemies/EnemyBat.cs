using UnityEngine;

/// <summary>
/// 蝙蝠 AI：视野锁定 → 追击 → 丢失目标后回巡逻。
/// 全程维持离地高度，并在前方遇到墙 / 建筑时沿表面绕行，始终留出空隙。
///
/// 生命、受击、死亡、朝向翻转、动画仍由基类 Enemy 负责，
/// 这里只写三件事：怎么「看见」、怎么「飞」、怎么「绕」。
///
/// 想加新敌人（史莱姆 / 骷髅）照这个文件抄一份，只改 OnAwake / OnMove。
/// </summary>
[DisallowMultipleComponent]
public class EnemyBat : Enemy
{
    // ───────────────────────────── ① 巡逻 ─────────────────────────────
    [Header("蝙蝠 · 巡逻 Patrol")]
    [Tooltip("巡逻飞行速度（单位/秒）。蝙蝠 1.5~2.5 比较合适")]
    public float moveSpeed = 1.8f;

    [Tooltip("初始朝向：1 = 右，-1 = 左")]
    public int startDirection = 1;

    [Tooltip("以出生点为中心，左右各飞多远就掉头。填 0 = 不限制")]
    public float patrolRange = 3f;

    [Tooltip("关掉就原地悬停（只挨打），方便先测伤害")]
    public bool patrolEnabled = true;

    // ───────────────────────────── 巡逻随机 ─────────────────────────────
    [Header("蝙蝠 · 巡逻随机 Patrol Random")]
    [Tooltip("出生时随机速度/范围/高度，一群蝙蝠才不会像编队飞行")]
    public bool randomizeOnStart = true;

    [Tooltip("飞行速度的随机幅度。0.25 = ±25%")]
    [Range(0f, 0.8f)] public float speedJitter = 0.25f;

    [Tooltip("巡逻范围的随机幅度。0.3 = ±30%，每只飞的距离不一样长")]
    [Range(0f, 0.8f)] public float rangeJitter = 0.3f;

    [Tooltip("离地高度的随机幅度，让它们不在同一水平线上")]
    [Range(0f, 0.5f)] public float hoverHeightJitter = 0.15f;

    [Tooltip("初始朝向也随机")]
    public bool randomStartDirection = true;

    [Tooltip("巡逻时每秒随机掉头的概率。0.2 ≈ 平均 5 秒换一次方向，0 = 只在撞墙或到边界时掉头")]
    [Range(0f, 1f)] public float randomTurnChance = 0.2f;

    [Tooltip("多久没挪动就判定卡住（秒）。被夹在两堵墙中间时会原地悬停，超时后换方向并抬高越障")]
    public float stuckTime = 2f;

    // ───────────────────────────── ② 离地高度 ─────────────────────────────
    [Header("蝙蝠 · 离地高度 Hover（核心）")]
    [Tooltip("目标离地高度：脚底到地面的距离。1.2~2.5 像蝙蝠，小于 0.8 会贴着地面爬")]
    public float hoverHeight = 1.6f;

    [Tooltip("垂直修正的最大速度。越大升降越猛")]
    public float heightSpeed = 2.5f;

    [Tooltip("垂直修正的比例增益。太小会「飘着下不来」，太大会上下弹。4~8 比较稳")]
    public float heightGain = 5f;

    [Tooltip("向下探地面的最远距离。超出就算「探不到地面」，此时保持当前高度不乱掉")]
    public float groundProbeDepth = 6f;

    [Tooltip("悬停上下浮动的幅度（世界单位）。0 = 不浮动")]
    public float hoverAmplitude = 0.12f;

    [Tooltip("浮动频率（每秒几个来回）")]
    public float hoverSpeed = 0.8f;

    // ───────────────────────────── ③ 侦测 ─────────────────────────────
    [Header("蝙蝠 · 侦测玩家 Spot Player")]
    [Tooltip("自动用 Tag = Player 的物体作为目标")]
    public bool autoFindPlayer = true;

    [Tooltip("留空则自动查找。想让它追别的东西，可以手动拖一个进来")]
    public Transform target;

    [Tooltip("视野半径（世界单位）")]
    public float sightRadius = 5f;

    [Tooltip("视野锥的总角度，以当前朝向为中心。360 = 不看朝向、环视")]
    [Range(10f, 360f)] public float sightAngle = 120f;

    [Tooltip("失去视野后还会继续追多久（秒）。给一点记忆时间，避免玩家绕柱子时它来回切状态")]
    public float loseSightTime = 1.2f;

    [Tooltip("被打后即使看不见也会追多久（秒）。0 = 挨打也不追，只靠视野")]
    public float provokedTime = 6f;

    // ───────────────────────────── ④ 追击 ─────────────────────────────
    [Header("蝙蝠 · 追击 Chase")]
    [Tooltip("追击速度。要比巡逻快，否则追不上")]
    public float chaseSpeed = 3.2f;

    [Tooltip("追到离玩家这么近就不再靠近。填 0.5 左右才能真的撞上去造成接触伤害；填 1.5 就只是绕着玩家转")]
    public float stopDistance = 0.5f;

    [Tooltip("追击时比玩家中心高多少。0 = 完全同高，容易被地面和台阶挡住")]
    public float chaseHeightOffset = 0.4f;

    [Tooltip("追击时的最低离地高度，防止它贴着地板飞")]
    public float minChaseHeight = 0.4f;

    // ───────────────────────────── ⑥ 撞人回弹 ─────────────────────────────
    [Header("蝙蝠 · 撞人回弹 Recoil")]
    [Tooltip("撞到玩家后往后退一小段再回来。关掉就是撞完贴着玩家磨血")]
    public bool recoilOnHit = true;

    [Tooltip("回弹持续多久（秒）。要比 Contact Cooldown(0.5) 短，否则会一直退、永远撞不上")]
    public float recoilTime = 0.28f;

    [Tooltip("回弹的横向速度。4~6 比较像被撞开，太大会像被弹弓射出去")]
    public float recoilSpeed = 5f;

    [Tooltip("回弹时的向上分量，退的同时抬高一点，避免它退进地板或墙里")]
    public float recoilLift = 2.2f;

    // ───────────────────────────── ⑤ 避障 ─────────────────────────────
    [Header("蝙蝠 · 避障 Avoid")]
    [Tooltip("哪些层算障碍：墙、建筑。你项目里 Ground 是第 3 层、Wall 是第 6 层，默认都勾上")]
    public LayerMask obstacleLayer = (1 << 3) | (1 << 6);

    [Tooltip("哪些层算地面（只用来测离地高度）。通常只勾 Ground，不要勾 Wall")]
    public LayerMask groundLayer = 1 << 3;

    [Tooltip("与障碍物保持的空隙（世界单位）。0.1~0.2 就够了，太大它会绕着墙远远地飞")]
    public float clearance = 0.12f;

    [Tooltip("按当前速度向前预判多少秒来避障。0.25 左右比较稳；太大显得胆小，太小会擦墙")]
    public float avoidLookAhead = 0.25f;

    [Tooltip("巡逻时前方墙面检测的额外距离（在半径基础上再加）")]
    public float wallCheckDistance = 0.12f;

    // ═════════════════════════════ 运行时状态 ═════════════════════════════
    private Vector2 spawnPos;
    private float nextTurnTime;
    private float lastSeenTime = -999f;
    private float provokedUntil;      // 被打后的强制追击截止时刻
    private bool chasing;
    private bool hasGround;
    private float groundY;

    private float bobPhase;           // 上下浮动的相位，随机后一群蝙蝠不会同步呼吸
    private float escapeUntil;        // 脱困抬高的截止时刻
    private Vector2 lastStuckPos;
    private float lastStuckCheck;

    private float recoilUntil;        // 撞人回弹的截止时刻
    private int recoilDir;            // 回弹方向：+1 向右退，-1 向左退

    // 转身冷却：贴着墙时不加冷却会每帧来回翻向，原地抽搐
    private const float TurnCooldown = 0.12f;

    // ═════════════════════════════ 基类钩子 ═════════════════════════════
    protected override void OnAwake()
    {
        rb.gravityScale = 0f;                 // 飞行怪不受重力
        dampVerticalWhileHurt = true;         // 被击退时上下也别一直飘
        dir = startDirection >= 0 ? 1 : -1;
        spawnPos = rb.position;

        if (randomizeOnStart)
        {
            moveSpeed = Jitter(moveSpeed, speedJitter, 0.2f);
            patrolRange = Jitter(patrolRange, rangeJitter, 0.3f);
            hoverHeight = Jitter(hoverHeight, hoverHeightJitter, 0.2f);

            if (randomStartDirection) dir = Random.value < 0.5f ? -1 : 1;
            bobPhase = Random.Range(0f, Mathf.PI * 2f);
        }

        lastStuckPos = rb.position;
        lastStuckCheck = Time.time;

        if (target == null && autoFindPlayer)
        {
            GameObject go = GameObject.FindGameObjectWithTag("Player");
            if (go != null) target = go.transform;
        }
    }

    protected override void OnMove()
    {
        // 撞完玩家正在后撤：这段时间完全不接管 AI，否则追击逻辑会立刻把它拉回玩家身上，
        // 表现就是「撞一下、抖一下」，看不出回弹。
        if (Time.time < recoilUntil)
        {
            MoveRecoil();
            return;
        }

        UpdateSight();

        float vy = VerticalVelocity();

        if (chasing && target != null) MoveChase(vy);
        else MovePatrol(vy);
    }

    /// <summary>
    /// 撞到玩家：朝反方向退一小段，边退边抬高一点。
    /// 速度随剩余时间线性衰减（k 从 1 到 0），退出去是「弹一下再缓住」的手感，
    /// 而不是匀速后退再突然停。
    /// </summary>
    protected override void OnHitPlayer(Vector2 playerPos)
    {
        if (!recoilOnHit || recoilTime <= 0f) return;

        float dx = Center.x - playerPos.x;
        // 和玩家完全重合时按当前朝向的反方向退，避免 dx=0 时方向随机
        recoilDir = Mathf.Abs(dx) < 0.05f ? -dir : (dx > 0f ? 1 : -1);

        recoilUntil = Time.time + recoilTime;

        // 保持朝向玩家（被撞开但还盯着你），只有位移是往后
        rb.linearVelocity = new Vector2(recoilDir * recoilSpeed, recoilLift);
    }

    private void MoveRecoil()
    {
        float k = Mathf.Clamp01((recoilUntil - Time.time) / Mathf.Max(0.01f, recoilTime));

        rb.linearVelocity = new Vector2(
            recoilDir * recoilSpeed * k,
            recoilLift * k * 0.6f);
    }

    // ═════════════════════════════ 感知 ═════════════════════════════
    private void UpdateSight()
    {
        // 被打过就进入「仇恨」状态：这段时间不看向不看得见，直接追。
        // target 必须一起判：玩家被销毁（换场景 / 死亡后销毁）时 target 会变成
        // 一个「已销毁的引用」，Unity 的 == null 成立，但这里的 old 写法会漏掉，
        // 结果 chasing 还是 true，MoveChase 访问 target.position 直接抛异常。
        bool provoked = Time.time < provokedUntil && target != null;

        if (provoked || CanSeePlayer())
        {
            if (!provoked) lastSeenTime = Time.time;
            chasing = true;
        }
        else
        {
            // 丢失视野后靠「记忆时间」继续追，超时才回巡逻
            chasing = target != null && Time.time - lastSeenTime <= loseSightTime;
        }
    }

    /// <summary>
    /// 被玩家打中：立刻锁定，不管视野。这样「从背后偷袭」也会被它转身追上，
    /// 打完一刀就跑的套路不能无代价地白嫖。
    /// </summary>
    protected override void OnDamaged(Vector2 from)
    {
        if (provokedTime <= 0f || target == null) return;

        provokedUntil = Time.time + provokedTime;
        lastSeenTime = Time.time;
        chasing = true;

        // 立刻转向攻击者，否则会出现「锁定了却背对着原地悬停」的怪状
        float dx = from.x - Center.x;
        if (Mathf.Abs(dx) > 0.15f) dir = dx > 0f ? 1 : -1;
    }

    private bool CanSeePlayer()
    {
        if (target == null) return false;

        Vector2 to = (Vector2)target.position - Center;
        float dist = to.magnitude;
        if (dist > sightRadius) return false;

        // 朝向锥：只在面朝的方向 ±sightAngle/2 内有效
        if (sightAngle < 359f && dist > 0.05f)
        {
            Vector2 facing = new Vector2(dir, 0f);
            if (Vector2.Angle(facing, to) > sightAngle * 0.5f) return false;
        }

        // 视线被墙挡住不算看见（否则会隔墙锁定，最容易被玩家吐槽的一种 bug）
        RaycastHit2D hit = Physics2D.Linecast(Center, target.position, obstacleLayer);
        if (hit.collider != null && hit.collider != Body &&
            !hit.collider.transform.IsChildOf(transform))
        {
            return false;
        }

        return true;
    }

    // ═════════════════════════════ 垂直：维持离地高度 ═════════════════════════════
    private float VerticalVelocity()
    {
        ProbeGround();

        float desiredY;

        if (chasing && target != null)
        {
            // 追击：对准玩家，但不低于最低离地高度，防止贴地板
            desiredY = target.position.y + chaseHeightOffset;
            if (hasGround) desiredY = Mathf.Max(desiredY, groundY + HalfHeight + minChaseHeight);
        }
        else
        {
            // 巡逻：对准「地面 + 半高 + 目标高度」。被击飞后会自动飞回来
            desiredY = hasGround
                ? groundY + HalfHeight + hoverHeight + HoverBob()
                : Center.y;      // 探不到地面就保持当前高度，不往下掉

            // 卡住脱困：临时抬高一截，从障碍上方越过去（横着撞不开就往上走）
            if (Time.time < escapeUntil) desiredY += 0.9f;
        }

        float vy = (desiredY - Center.y) * heightGain;
        return Mathf.Clamp(vy, -heightSpeed, heightSpeed);
    }

    private void ProbeGround()
    {
        RaycastHit2D hit = Physics2D.Raycast(Center, Vector2.down, groundProbeDepth, groundLayer);
        hasGround = hit.collider != null;
        if (hasGround) groundY = hit.point.y;
    }

    // 浮动直接加在「目标高度」上，让高度控制器去追，这样不会和修正速度打架
    private float HoverBob()
    {
        if (hoverAmplitude <= 0f || hoverSpeed <= 0f) return 0f;
        return Mathf.Sin(Time.time * hoverSpeed * Mathf.PI * 2f + bobPhase) * hoverAmplitude;
    }

    // ═════════════════════════════ 巡逻 ═════════════════════════════
    private void MovePatrol(float vy)
    {
        if (patrolEnabled)
        {
            KeepInRange();
            CheckStuck();

            if (Time.time >= nextTurnTime)
            {
                bool wall = WallAhead();

                // 按「每秒概率」随机掉头：路线不再是死板的往返直线，
                // 也不会因为两只蝙蝠用了同一套参数而同步。
                bool randomTurn = randomTurnChance > 0f &&
                                  Random.value < randomTurnChance * Time.fixedDeltaTime;

                if (wall || randomTurn)
                {
                    dir = -dir;
                    nextTurnTime = Time.time + TurnCooldown;
                }
            }
        }

        float vx = patrolEnabled ? dir * moveSpeed : 0f;
        rb.linearVelocity = new Vector2(vx, vy);
    }

    /// <summary>
    /// 一个检查周期内几乎没位移 = 卡住了（典型是被夹在两堵墙之间原地悬停）。
    /// 处理：换方向 + 抬高 1.2 秒，让它从障碍上面越过去。
    /// </summary>
    private void CheckStuck()
    {
        if (stuckTime <= 0f) return;
        if (Time.time < lastStuckCheck + stuckTime) return;

        lastStuckCheck = Time.time;

        float moved = Mathf.Abs(rb.position.x - lastStuckPos.x) + Mathf.Abs(rb.position.y - lastStuckPos.y);
        lastStuckPos = rb.position;

        if (moved >= 0.4f) return;

        nextTurnTime = 0f;
        dir = Random.value < 0.5f ? -1 : 1;
        escapeUntil = Time.time + 1.2f;
    }

    /// <summary>以 value 为基准做 ±amount 的随机，结果不低于 minAbs。</summary>
    private static float Jitter(float value, float amount, float minAbs)
    {
        if (amount <= 0f) return value;

        float v = value * (1f + Random.Range(-amount, amount));
        return Mathf.Max(minAbs, v);
    }

    // 超出巡逻范围时朝回飞，而不是原地翻转（翻转会导致在边界上抽搐）
    private void KeepInRange()
    {
        if (patrolRange <= 0.01f) return;

        float off = rb.position.x - spawnPos.x;
        if (off > patrolRange && dir > 0) dir = -1;
        else if (off < -patrolRange && dir < 0) dir = 1;
    }

    private bool WallAhead()
    {
        if (Body == null) return false;

        float dist = HalfWidth + clearance + wallCheckDistance;
        return Physics2D.Raycast(Center, Vector2.right * dir, dist, obstacleLayer).collider != null;
    }

    // ═════════════════════════════ 追击 ═════════════════════════════
    private void MoveChase(float vy)
    {
        Vector2 to = (Vector2)target.position - Center;
        float dist = to.magnitude;

        // 朝向跟随玩家，留 0.15 的死区，避免正在头顶时来回翻面
        if (Mathf.Abs(to.x) > 0.15f) dir = to.x > 0f ? 1 : -1;

        // 接近 stopDistance 时平滑减速，不会冲过头再往回弹
        float t = Mathf.Clamp01((dist - stopDistance) / 0.5f);
        Vector2 v = t > 0f ? to.normalized * (chaseSpeed * t) : Vector2.zero;

        v = AvoidObstacle(v, chaseSpeed);

        rb.linearVelocity = new Vector2(v.x, vy);
    }

    /// <summary>
    /// 前方有障碍时，把速度投影到墙面上「滑过去」；正对墙时沿切线绕开。
    /// 用 CircleCast + clearance 保证它不会真的贴到墙上。
    /// </summary>
    private Vector2 AvoidObstacle(Vector2 v, float speed)
    {
        if (speed <= 0.01f || v.sqrMagnitude < 0.0001f) return v;

        Vector2 d = v.normalized;
        float look = Mathf.Max(clearance * 2f, speed * avoidLookAhead);
        float radius = HalfWidth * 0.85f + clearance;

        RaycastHit2D hit = Physics2D.CircleCast(Center, radius, d, look, obstacleLayer);
        if (hit.collider == null) return v;

        Vector2 n = hit.normal;

        // 起点就已经和障碍重叠时，Unity 会给零法线，这时按「正对障碍」处理
        if (n.sqrMagnitude < 0.0001f) n = -d;

        // 去掉「朝墙里钻」的分量，剩下的就是沿墙滑行的速度
        float into = Vector2.Dot(v, n);
        if (into < 0f) v -= n * into;

        // 正对墙时滑动会几乎归零，这时改走切线方向绕过去
        if (v.sqrMagnitude < speed * speed * 0.16f)
        {
            Vector2 tangent = new Vector2(-n.y, n.x);
            if (Vector2.Dot(tangent, d) < 0f) tangent = -tangent;
            v = tangent * speed;
        }

        return v;
    }

    // ═════════════════════════════ 调试 ═════════════════════════════
    protected override void DrawGizmos()
    {
        Vector2 c = Center;
        int d = Application.isPlaying ? dir : (startDirection >= 0 ? 1 : -1);

        // 巡逻范围
        if (patrolRange > 0.01f)
        {
            Gizmos.color = new Color(0.3f, 0.9f, 1f, 0.8f);
            Vector2 origin = Application.isPlaying ? spawnPos : (Vector2)transform.position;
            Gizmos.DrawLine(new Vector3(origin.x - patrolRange, origin.y, 0f),
                            new Vector3(origin.x + patrolRange, origin.y, 0f));
        }

        // 视野锥（锁定时变红）
        Gizmos.color = Application.isPlaying && chasing
            ? new Color(1f, 0.28f, 0.2f, 0.95f)
            : new Color(1f, 0.85f, 0.25f, 0.7f);

        float half = sightAngle * 0.5f;
        Vector3 prev = Vector3.zero;
        const int Steps = 16;
        for (int i = 0; i <= Steps; i++)
        {
            float a = Mathf.Lerp(half, -half, i / (float)Steps);
            Vector3 p = c + (Vector2)(Quaternion.Euler(0f, 0f, a) * new Vector3(d, 0f, 0f)) * sightRadius;
            if (i == 0 || i == Steps) Gizmos.DrawLine(c, p);   // 两条边界线
            if (i > 0) Gizmos.DrawLine(prev, p);               // 弧线
            prev = p;
        }

        // 离地高度：横线是目标高度，竖线到地面
        if (Application.isPlaying && hasGround)
        {
            Gizmos.color = new Color(0.4f, 0.95f, 0.7f, 0.9f);
            float targetY = groundY + HalfHeight + hoverHeight;
            Gizmos.DrawLine(new Vector3(c.x - 0.9f, targetY, 0f), new Vector3(c.x + 0.9f, targetY, 0f));
            Gizmos.DrawLine(new Vector3(c.x, c.y, 0f), new Vector3(c.x, groundY, 0f));
        }

        // 前方墙面检测
        Gizmos.color = new Color(1f, 0.6f, 0.2f, 0.9f);
        Vector3 start = new Vector3(c.x, c.y, 0f);
        Gizmos.DrawLine(start, start + new Vector3(d * (HalfWidth + clearance + wallCheckDistance), 0f, 0f));
    }
}
