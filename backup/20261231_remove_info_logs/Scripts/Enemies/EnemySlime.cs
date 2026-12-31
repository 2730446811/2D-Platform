using UnityEngine;

/// <summary>
/// 史莱姆：落地停顿 → 斜向上跳 → 落地急停，循环。
/// 生命、受击、死亡、朝向仍由基类 Enemy 负责，这里只写移动和索敌。
///
/// 这版特意不再做“扑击冲刺”（lunge）：之前那套会在发现玩家时压低角度加速，
/// 再加上追击时每帧朝玩家强行翻面，容易出现边缘来回折返、和同类扎堆。
/// 现在只在起跳前决定一次方向；目标方向有墙/悬崖时就走安全的一边，
/// 一段时间到不了就暂时放弃，重新巡逻。
/// </summary>
[DisallowMultipleComponent]
public class EnemySlime : Enemy
{
    // ───────────────────────────── 跳跃 ─────────────────────────────
    [Header("史莱姆 · 跳跃 Hop")]
    [Tooltip("落地后停多久再起跳（秒）。越大越慢")]
    public float hopInterval = 0.4f;

    [Tooltip("起跳角度（度）。90 = 原地垂直跳；52 = 标准斜向弹跳；35 = 贴地前扑")]
    [Range(30f, 90f)] public float hopAngle = 52f;

    [Tooltip("起跳初速大小。决定跳多高跳多远：6 = 小跳，7.5 = 标准")]
    public float hopSpeed = 7.5f;

    [Tooltip("初始朝向：1 = 右，-1 = 左")]
    public int startDirection = 1;

    [Tooltip("重力倍数。3 比较扎实，1 会像气球飘半天")]
    public float gravityScale = 3f;

    [Tooltip("空中撞到墙时把水平速度反向，避免贴着墙一直往上蹭")]
    public bool bounceOnWall = true;

    // ───────────────────────────── 巡逻随机 ─────────────────────────────
    [Header("史莱姆 · 巡逻随机 Patrol Random")]
    [Tooltip("出生时随机一套力度/角度，让每只史莱姆弹得不一样，不会一整排同步跳")]
    public bool randomizeOnStart = true;

    [Tooltip("每次起跳间隔的随机幅度。0.3 = 每跳在 ±15% 内浮动，平均值仍然是 Hop Interval")]
    [Range(0f, 0.8f)] public float intervalJitter = 0.3f;

    [Tooltip("起跳初速的随机幅度。0.15 = ±15%")]
    [Range(0f, 0.5f)] public float speedJitter = 0.15f;

    [Tooltip("起跳角度的随机幅度（度）。8 = 有的跳得陡一点、有的平一点")]
    [Range(0f, 30f)] public float angleJitter = 8f;

    [Tooltip("初始朝向也随机，避免同一批怪全朝同一边")]
    public bool randomStartDirection = true;

    [Tooltip("巡逻时每次起跳前有多大概率随机调头，让路线不像机械往复")]
    [Range(0f, 0.6f)] public float turnChancePerHop = 0.12f;

    [Tooltip("多久检查一次有没有真的移动（秒）。0 = 关闭卡住检测")]
    public float stuckTime = 1.5f;

    [Tooltip("一个检查周期内位移小于这个值就算卡住（世界单位）")]
    public float stuckDistance = 0.35f;

    [Tooltip("卡住时改为陡一点的脱困跳")]
    public bool escapeHopOnStuck = true;

    // ───────────────────────────── 索敌 ─────────────────────────────
    [Header("史莱姆 · 索敌 Sight")]
    [Tooltip("发现玩家的半径。0 = 完全不索敌，只按初始方向巡逻")]
    public float sightRadius = 5f;

    [Tooltip("高度差超过这个值就看不见，避免追上一层平台的玩家")]
    public float sightMaxHeightDiff = 1.8f;

    [Tooltip("追击时起跳间隔的倍率。0.55 = 追击时节奏比巡逻快")]
    [Range(0.2f, 1f)] public float chaseIntervalScale = 0.55f;

    [Tooltip("玩家离开视野后还会继续朝最后方向追多久（秒）")]
    public float loseSightTime = 1.5f;

    [Tooltip("被主角打中后无视视野强制追击多久（秒）。0 = 挨打也不锁定")]
    public float provokedTime = 6f;

    [Tooltip("多久重新找一个最近且看得见的玩家（秒）")]
    [Min(0.05f)] public float retargetInterval = 0.35f;

    [Tooltip("方向被地形挡住、持续追不到这个时间后暂时放弃（秒）")]
    [Min(0.2f)] public float chaseUnreachableTime = 2.2f;

    [Tooltip("暂时放弃后再尝试追击的间隔（秒）")]
    [Min(0.1f)] public float chaseRetryDelay = 1.8f;

    // ───────────────────────────── 地形检测 ─────────────────────────────
    [Header("史莱姆 · 地形检测 Detect")]
    [Tooltip("哪些层算地面。项目里 Ground 是第 3 层")]
    public LayerMask groundLayer = 1 << 3;

    [Tooltip("哪些层算墙。项目里 Wall 是第 6 层")]
    public LayerMask wallLayer = 1 << 6;

    [Tooltip("额外算地面的层。项目里陷阱是第 9 层（Spike），怪物可以站在陷阱上并持续受陷阱伤害；平台不再算怪物地面")]
    public LayerMask extraGroundLayers = 1 << 9;

    [Tooltip("可以踩在对方头顶的史莱姆层（Enemy = 8）。只认活着的其他史莱姆，不会把蝙蝠当作台阶")]
    public LayerMask slimeSupportLayer = 1 << 8;

    [Tooltip("撞墙检测的额外距离")]
    public float wallCheckDistance = 0.1f;

    [Tooltip("悬崖检测点离开身体中心的水平距离")]
    [Min(0.05f)] public float ledgeProbeOffset = 0.3f;

    [Tooltip("悬崖检测往下探的深度，要比身体半高略大")]
    public float ledgeCheckDepth = 0.6f;

    [Tooltip("勾上后会在 Console 打每次起跳/转身原因")]
    public bool debugHop;

    [Tooltip("落地检测往下探的距离")]
    public float groundCheckDistance = 0.1f;

    // ───────────────────────────── 动画 ─────────────────────────────
    [Header("史莱姆 · 动画 Animator")]
    [Tooltip("Animator 里表示「站在地面」的 Bool 参数名。控制器里没有这个参数就留空")]
    public string paramGrounded = "Grounded";

    // ───────────────────────────── 运行时 ─────────────────────────────
    private float nextHopTime;
    private float nextTurnTime;
    private bool grounded = true;
    private int hGrounded;
    private bool hasGrounded;

    private PlayerHealth target;
    private bool chasing;
    private float lastSeenTime = -999f;
    private float provokedUntil;
    private float nextTargetTime;
    private float chaseCooldownUntil;
    private float unreachableSince = -1f;
    private bool globalAggroLock;

    private float baseHopSpeed;
    private float baseHopAngle;

    private Vector2 lastStuckPos;
    private float lastStuckCheck;
    private int stuckCount;
    private int blockedCount;

    private float airborneUntil;
    private readonly RaycastHit2D[] hits = new RaycastHit2D[16];
    private readonly Collider2D[] supportHits = new Collider2D[8];

    private const float TurnCooldown = 0.15f;
    private const float FaceDeadZone = 0.25f;
    private const float MinHopAngle = 30f;

    // ═════════════════════════════ 基类钩子 ═════════════════════════════
    /// <summary>服务器：MonsterSettings 在生成后写入跳间隔与起跳速度，并同步首跳计时和随机幅度。</summary>
    public void ApplyServerTuning(float newHopInterval, float newHopSpeed)
    {
        hopInterval = Mathf.Max(0.05f, newHopInterval);
        baseHopSpeed = Mathf.Max(0.1f, newHopSpeed);
        hopSpeed = randomizeOnStart ? Jitter(baseHopSpeed, speedJitter, 0.2f) : baseHopSpeed;
        nextHopTime = Time.time + HopInterval * Random.Range(0.15f, 1f);
    }

    protected override void OnAwake()
    {
        rb.gravityScale = Mathf.Max(0.1f, gravityScale);

        baseHopSpeed = hopSpeed;
        baseHopAngle = Mathf.Clamp(hopAngle, MinHopAngle, 90f);
        hopAngle = baseHopAngle;

        dir = startDirection >= 0 ? 1 : -1;
        if (randomStartDirection && Random.value < 0.5f) dir = -dir;

        if (randomizeOnStart) RandomizePersonality();

        nextHopTime = Time.time + HopInterval * Random.Range(0.15f, 1f);
        grounded = true;
        lastStuckPos = rb.position;
        lastStuckCheck = Time.time;
        nextTargetTime = 0f;

        hasGrounded = HasParam(paramGrounded, AnimatorControllerParameterType.Bool);
        hGrounded = Animator.StringToHash(paramGrounded);
        WarnMissingParam(paramGrounded, hasGrounded, "Bool");
        if (hasGrounded) anim.SetBool(hGrounded, true);

        IgnoreSlimeBatPhysicalCollision();
    }

    protected override void OnUpdate()
    {
        if (hasGrounded) anim.SetBool(hGrounded, grounded);
    }

    protected override void OnMove()
    {
        bool wasGrounded = grounded;
        bool onGround = CheckGrounded();
        grounded = onGround && Time.time >= airborneUntil;

        UpdateSight();

        // 刚落地时先设定“休息多久”，再检查卡住。
        // 否则落地瞬间的 CheckStuck 会把正常落地说成卡住，直接又跳起来。
        if (grounded && !wasGrounded)
            nextHopTime = Time.time + Mathf.Max(0.08f, HopInterval * RandomIntervalScale());

        if (CheckStuck()) return;

        if (grounded)
        {
            if (Mathf.Abs(rb.linearVelocity.x) > 0.01f)
                rb.linearVelocity = new Vector2(0f, rb.linearVelocity.y);

            if (Time.time < nextHopTime) return;

            if (chasing && target != null)
            {
                ChaseHop();
                return;
            }

            if (!chasing && turnChancePerHop > 0f && Random.value < turnChancePerHop)
            {
                nextTurnTime = 0f;
                Turn();
            }

            bool wall = WallAhead();
            bool ledge = !wall && LedgeAhead();
            if (wall || ledge)
            {
                blockedCount++;
                LogHop(wall ? "前方有墙，转身" : "前方是悬崖，转身");
                nextTurnTime = 0f;
                Turn(true);

                if (blockedCount >= 2)
                {
                    blockedCount = 0;
                    Hop();
                }
                else
                {
                    nextHopTime = Time.time + Random.Range(0.12f, 0.35f);
                }
                return;
            }

            blockedCount = 0;
            Hop();
            return;
        }

        if (bounceOnWall && WallAhead())
        {
            if (Mathf.Sign(rb.linearVelocity.x) == dir) Turn(true);
        }
    }

    // ═════════════════════════════ 随机化与脱困 ═════════════════════════════
    private void RandomizePersonality()
    {
        hopSpeed = Jitter(baseHopSpeed, speedJitter, 0.5f);
        float offset = angleJitter > 0f ? Random.Range(-angleJitter, angleJitter) : 0f;
        hopAngle = Mathf.Clamp(baseHopAngle + offset, MinHopAngle, 90f);
    }

    private static float Jitter(float value, float amount, float minAbs)
    {
        if (amount <= 0f) return value;
        float v = value * (1f + Random.Range(-amount, amount));
        return Mathf.Max(minAbs, v);
    }

    private float RandomIntervalScale()
    {
        if (intervalJitter <= 0f) return 1f;
        float half = intervalJitter * 0.5f;
        return Random.Range(1f - half, 1f + half);
    }

    private bool CheckStuck()
    {
        if (stuckTime <= 0f) return false;

        if (!grounded)
        {
            lastStuckPos = rb.position;
            lastStuckCheck = Time.time;
            return false;
        }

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
        nextHopTime = Time.time;
        LogHop($"卡住（位移不足 {stuckDistance}）");

        if (!chasing)
            dir = Random.value < 0.5f ? -1 : 1;

        if (stuckCount >= 2 && escapeHopOnStuck)
        {
            stuckCount = 0;
            EscapeHop(chasing);
            return true;
        }

        return false;
    }

    private void EscapeHop(bool keepDirection = false)
    {
        if (!keepDirection) dir = Random.value < 0.5f ? -1 : 1;

        float speed = hopSpeed * 0.9f;
        rb.linearVelocity = new Vector2(dir * speed * 0.55f, speed);
        airborneUntil = Time.time + 0.05f;
        LogHop("脱困跳");
        PlayJumpAudio();
    }

    // ═════════════════════════════ 索敌 ═════════════════════════════
    private void UpdateSight()
    {
        if (globalAggroLock)
        {
            UpdateGlobalAggroLockSight();
            return;
        }

        if (target != null && !EnemyTargeting.IsAlive(target))
        {
            target = null;
            chasing = false;
            lastSeenTime = -999f;
            unreachableSince = -1f;
        }

        bool provoked = Time.time < provokedUntil;

        if (provoked && target == null)
        {
            target = EnemyTargeting.FindNearestAlive(
                Center, Mathf.Max(6f, sightRadius * 2f), sightMaxHeightDiff, null);
            if (target != null)
            {
                chasing = true;
                lastSeenTime = Time.time;
            }
        }

        if (Time.time < chaseCooldownUntil && !provoked)
        {
            chasing = false;
            return;
        }

        if (Time.time >= nextTargetTime)
        {
            nextTargetTime = Time.time + Mathf.Max(0.05f, retargetInterval);

            int sightMask = groundLayer.value | wallLayer.value;
            PlayerHealth seen = EnemyTargeting.FindNearestVisible(
                Center, sightRadius, sightMaxHeightDiff, 360f, 0f, dir,
                sightMask, transform, target);

            if (seen != null)
            {
                target = seen;
                lastSeenTime = Time.time;
                chasing = true;
            }
        }

        bool canSee = target != null && Time.time >= chaseCooldownUntil && CanSeeTarget(target);
        if (canSee)
        {
            lastSeenTime = Time.time;
            chasing = true;
        }
        else if (chasing && (target == null || Time.time - lastSeenTime > loseSightTime))
        {
            chasing = false;
        }

        if (provoked && target != null && EnemyTargeting.IsAlive(target))
        {
            chasing = true;
            lastSeenTime = Time.time;
        }
    }

    /// <summary>
    /// 波次怪全局强行锁敌：无视视野、距离、高度差、遮挡和脱战计时，始终追最近的存活玩家。
    /// 地形仍然会限制史莱姆能跳到哪里，但它不会因为走不到或看不到而放弃目标。
    /// </summary>
    private void UpdateGlobalAggroLockSight()
    {
        if (target == null || !EnemyTargeting.IsAlive(target) ||
            Time.time >= nextTargetTime)
        {
            nextTargetTime = Time.time + Mathf.Max(0.05f, retargetInterval);
            PlayerHealth nearest = EnemyTargeting.FindNearestAlive(
                Center, 10000f, 0f, target);
            if (nearest != target)
            {
                target = nearest;
                unreachableSince = -1f;
            }
        }

        if (target != null && EnemyTargeting.IsAlive(target))
        {
            chasing = true;
            lastSeenTime = Time.time;
            chaseCooldownUntil = 0f;
            unreachableSince = -1f;
            provokedUntil = Time.time + 9999f;
        }
        else
        {
            target = null;
            chasing = false;
            lastSeenTime = -999f;
        }
    }

    public override void SetGlobalAggroLock(bool enabled)
    {
        if (globalAggroLock == enabled) return;

        globalAggroLock = enabled;
        if (!enabled) return;

        nextTargetTime = 0f;
        unreachableSince = -1f;
        UpdateGlobalAggroLockSight();
    }

    private bool CanSeeTarget(PlayerHealth playerHealth)
    {
        if (playerHealth == null || sightRadius <= 0f || !EnemyTargeting.IsAlive(playerHealth))
            return false;

        Vector2 point = EnemyTargeting.CenterOf(playerHealth);
        Vector2 to = point - Center;

        if (to.magnitude > sightRadius) return false;
        if (Mathf.Abs(to.y) > sightMaxHeightDiff) return false;

        int mask = groundLayer.value | wallLayer.value;
        if (!EnemyTargeting.HasLineOfSight(Center, point, mask, transform)) return false;

        return true;
    }

    protected override void OnDamaged(Vector2 from)
    {
        provokedUntil = Time.time + Mathf.Max(0f, provokedTime);
        lastSeenTime = Time.time;
        chasing = true;
        chaseCooldownUntil = 0f;
        unreachableSince = -1f;

        // 无法从 TakeDamage 直接知道“是哪个玩家打的”，但攻击来自 from。
        // 先找攻击起点附近最近的活人；找不到再找视线内最近的活人。
        PlayerHealth attacker = EnemyTargeting.FindNearestAlive(from, 2.2f, 0f, target);
        if (attacker != null)
        {
            target = attacker;
        }
        else if (target == null || !EnemyTargeting.IsAlive(target))
        {
            target = EnemyTargeting.FindNearestAlive(
                Center, Mathf.Max(6f, sightRadius * 2f), sightMaxHeightDiff, target);
        }

        if (target != null)
        {
            float dx = from.x - Center.x;
            if (Mathf.Abs(dx) > 0.05f) dir = dx > 0f ? 1 : -1;
        }
    }

    private float HopInterval
    {
        get
        {
            float baseInterval = Mathf.Max(0f, hopInterval);
            float v = chasing ? baseInterval * Mathf.Clamp(chaseIntervalScale, 0.1f, 1f) : baseInterval;
            return Mathf.Max(v, 0.08f);
        }
    }

    // ═════════════════════════════ 起跳 ═════════════════════════════
    private void Hop()
    {
        float rad = hopAngle * Mathf.Deg2Rad;
        rb.linearVelocity = new Vector2(dir * Mathf.Cos(rad) * hopSpeed, Mathf.Sin(rad) * hopSpeed);
        airborneUntil = Time.time + 0.05f;
        LogHop($"起跳 角度{hopAngle:F0}° 速度{hopSpeed:F1}");
        PlayJumpAudio();
    }

    private void PlayJumpAudio()
    {
        float pitch = Random.Range(0.94f, 1.06f);
        if (networkEnemy != null)
            networkEnemy.PlaySfxEverywhere(SfxId.EnemySlimeJump, 0.28f, pitch);
        else
            GameAudio.PlaySfx(SfxId.EnemySlimeJump, 0.28f, pitch);
    }

    /// <summary>
    /// 追击时在每次落地起跳前只决定一次方向。
    /// 目标方向被墙/悬崖挡住时先走安全方向，不马上翻回去；
    /// 持续这个时间到不了目标就放弃一段时间，避免在边缘原地左右抽搐。
    /// </summary>
    private void ChaseHop()
    {
        if (target == null || !EnemyTargeting.IsAlive(target))
        {
            chasing = false;
            return;
        }

        Vector2 point = EnemyTargeting.CenterOf(target);
        float dx = point.x - Center.x;
        int want = Mathf.Abs(dx) <= FaceDeadZone ? dir : (dx > 0f ? 1 : -1);

        // 离得很近时先给同类让一下，别一排史莱姆全挤在玩家脚边。
        Vector2 separation = SeparationFromAllies();
        if (Mathf.Abs(dx) < 2.2f && Mathf.Abs(separation.x) > 0.55f)
        {
            int spread = separation.x > 0f ? 1 : -1;
            if (DirectionIsSafe(spread)) want = spread;
        }

        bool canMove = PickWalkableDirection(want);

        if (canMove && dir == want)
        {
            unreachableSince = -1f;
        }
        else
        {
            if (unreachableSince < 0f) unreachableSince = Time.time;

            if (!globalAggroLock && Time.time - unreachableSince >= chaseUnreachableTime)
            {
                LogHop("目标方向走不到，暂时放弃追击");
                chasing = false;
                lastSeenTime = -999f;
                chaseCooldownUntil = Time.time + chaseRetryDelay;
                unreachableSince = -1f;
                blockedCount = 0;
                nextHopTime = Time.time + Mathf.Max(0.2f, hopInterval * 0.5f);
                return;
            }
        }

        if (canMove)
        {
            Hop();
            return;
        }

        // 两边都被挡住（坑底/角落）：用陡跳尝试脱困，但仍不贴墙无限弹。
        if (escapeHopOnStuck)
        {
            EscapeHop(true);
            return;
        }

        nextHopTime = Time.time + 0.3f;
    }

    private bool PickWalkableDirection(int want)
    {
        if (DirectionIsSafe(want))
        {
            dir = want;
            return true;
        }

        if (DirectionIsSafe(-want))
        {
            dir = -want;
            return true;
        }

        if (DirectionIsSafe(-dir))
        {
            dir = -dir;
            return true;
        }

        return false;
    }

    private bool DirectionIsSafe(int testDir) => !WallAhead(testDir) && !LedgeAhead(testDir);

    private void Turn(bool flipVelocity = false)
    {
        if (Time.time < nextTurnTime) return;

        dir = -dir;
        nextTurnTime = Time.time + TurnCooldown;

        if (flipVelocity)
            rb.linearVelocity = new Vector2(-rb.linearVelocity.x, rb.linearVelocity.y);
    }

    // ═════════════════════════════ 检测 ═════════════════════════════
    private bool CheckGrounded()
    {
        if (Body == null) return false;

        Bounds b = Body.bounds;
        float h = Mathf.Max(0.02f, groundCheckDistance);
        Vector2 size = new Vector2(Mathf.Max(0.02f, b.size.x * 0.9f), h);
        Vector2 center = new Vector2(b.center.x, b.min.y - h * 0.5f + 0.01f);

        int mask = groundLayer.value | extraGroundLayers.value;
        if (Physics2D.OverlapBox(center, size, 0f, mask) != null) return true;
        if (slimeSupportLayer.value == 0) return false;

        ContactFilter2D filter = new ContactFilter2D();
        filter.useTriggers = Physics2D.queriesHitTriggers;
        filter.useLayerMask = true;
        filter.layerMask = slimeSupportLayer.value;
        int supportCount = Physics2D.OverlapBox(center, size, 0f, filter, supportHits);
        for (int i = 0; i < supportCount; i++)
        {
            if (IsOtherLivingSlime(supportHits[i])) return true;
        }
        return false;
    }

    private bool WallAhead() => WallAhead(dir);

    private bool WallAhead(int testDir)
    {
        if (ArenaBlocks(testDir)) return true;

        int mask = groundLayer.value | wallLayer.value;
        if (Physics2D.OverlapPoint(Center, mask) != null) return false;
        return SolidAt(Vector2.right * testDir, HalfWidth + wallCheckDistance);
    }

    private bool SolidAt(Vector2 direction, float dist)
    {
        int mask = groundLayer.value | wallLayer.value;

        var filter = new ContactFilter2D();
        filter.useTriggers = false;
        filter.SetLayerMask(mask);

        int n = Physics2D.Raycast(Center, direction, filter, hits, dist);
        for (int i = 0; i < n; i++)
        {
            Collider2D c = hits[i].collider;
            if (c == null || c.isTrigger) continue;
            if (c.transform.IsChildOf(transform)) continue;
            return true;
        }
        return false;
    }

    private bool LedgeAhead() => LedgeAhead(dir);

    private bool LedgeAhead(int testDir)
    {
        if (Body == null) return false;

        int mask = groundLayer.value | extraGroundLayers.value;
        float probe = Mathf.Max(0.05f, ledgeProbeOffset);
        Vector2 origin = new Vector2(Center.x + testDir * probe, Center.y);

        float distance = HalfHeight + ledgeCheckDepth;
        if (Physics2D.Raycast(origin, Vector2.down, distance, mask).collider != null) return false;

        // 允许史莱姆把另一只史莱姆的头顶当作落脚点；否则踩上去后会把脚下当成悬崖，
        // 原地反复转身或直接起跳，看起来就像浮在半空。
        if (slimeSupportLayer.value == 0) return true;

        int slimeHitCount = Physics2D.RaycastNonAlloc(
            origin, Vector2.down, hits, distance, slimeSupportLayer.value);
        for (int i = 0; i < slimeHitCount; i++)
        {
            if (IsOtherLivingSlime(hits[i].collider)) return false;
        }
        return true;
    }

    /// <summary>
    /// 只把“另一只活着的史莱姆”当作可站立平台；自己的子碰撞体、尸体和飞行的蝙蝠都不算。
    /// </summary>
    private bool IsOtherLivingSlime(Collider2D c)
    {
        if (c == null || c.isTrigger || c.transform.IsChildOf(transform)) return false;

        EnemySlime other = c.GetComponentInParent<EnemySlime>();
        return other != null && other != this && !other.IsDead;
    }

    private bool HasParam(string name, AnimatorControllerParameterType type)
    {
        if (anim == null || string.IsNullOrEmpty(name)) return false;

        foreach (var p in anim.parameters)
            if (p.name == name && p.type == type) return true;

        return false;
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

        Gizmos.color = new Color(0.3f, 1f, 0.5f, 0.9f);
        Bounds b = Body != null ? Body.bounds : new Bounds(transform.position, Vector3.one);
        float h = Mathf.Max(0.02f, groundCheckDistance);
        Vector3 boxCenter = new Vector3(b.center.x, b.min.y - h * 0.5f + 0.01f, 0f);
        Gizmos.DrawWireCube(boxCenter, new Vector3(Mathf.Max(0.02f, b.size.x * 0.9f), h, 0.02f));

        Gizmos.color = new Color(1f, 0.6f, 0.2f, 0.9f);
        Vector3 wallStart = new Vector3(c.x, c.y, 0f);
        Gizmos.DrawLine(wallStart, wallStart + new Vector3(d * (HalfWidth + wallCheckDistance), 0f, 0f));

        Gizmos.color = new Color(1f, 0.25f, 0.25f, 0.9f);
        float probe = Mathf.Max(0.05f, ledgeProbeOffset);
        Vector3 ledgeStart = new Vector3(c.x + d * probe, c.y, 0f);
        Gizmos.DrawLine(ledgeStart, ledgeStart + new Vector3(0f, -(HalfHeight + ledgeCheckDepth), 0f));

        if (sightRadius > 0f)
        {
            Gizmos.color = new Color(0.4f, 1f, 1f, 0.25f);
            Gizmos.DrawWireSphere(c, sightRadius);
        }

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
