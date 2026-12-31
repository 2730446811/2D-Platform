using System.Collections.Generic;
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

    [Tooltip("首次发现玩家的视野半径（世界单位）。已经盯上玩家后改用更大的 Chase Leash Radius")]
    public float sightRadius = 12f;

    [Tooltip("视野锥的总角度，以当前朝向为中心。360 = 不看朝向、环视")]
    [Range(10f, 360f)] public float sightAngle = 180f;

    [Tooltip("这么近的玩家无视视野锥也能发现（仍然会被墙挡住），避免玩家绕到背后它完全没反应")]
    public float closeSenseRadius = 3f;

    [Tooltip("目标脱离追击半径后还会继续追多久（秒）。给一点宽限，避免玩家刚出圈它立刻掉头")]
    public float loseSightTime = 1.8f;

    [Tooltip("被打后即使看不见也会追多久（秒）。0 = 挨打也不追，只靠视野")]
    public float provokedTime = 6f;

    [Tooltip("多久重新在最近的活人里找目标（秒）。不再写死只看 Tag=Player 找到的第一个")]
    [Min(0.05f)] public float retargetInterval = 0.3f;

    // ───────────────────────────── ④ 追击 ─────────────────────────────
    [Header("蝙蝠 · 追击 Chase")]
    [Tooltip("已经锁定玩家后的追击半径。要比视野半径大；目标在这个范围内就一直追，不再检查正面视野锥，也不会因为跳过头顶/绕到背后而飞回巡逻")]
    public float chaseLeashRadius = 18f;

    [Tooltip("追击速度。要比巡逻快，否则追不上")]
    public float chaseSpeed = 3.2f;

    [Tooltip("追一个目标多久没有明显靠近就暂时放弃（秒）。卡在墙后时不会无限原地抖")]
    [Min(0.3f)] public float chaseGiveUpTime = 2.5f;

    [Tooltip("放弃后多久再尝试追（秒）")]
    [Min(0.1f)] public float chaseRetryDelay = 2f;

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

    // ───────────────────────────── 追击绕障寻路 ─────────────────────────────
    [Header("蝙蝠 · 追击绕障寻路 Pathfinding")]
    [Tooltip("追击时直线被墙/地形挡住，就自动用网格 A* 绕路。只把障碍层（地面/墙）当阻挡，平台层不算，和怪物可穿平台的规则一致")]
    public bool enablePathAvoidance = true;

    [Tooltip("寻路网格边长（世界单位）。0.6~0.9 适合平台跳跃关卡的通道宽度")]
    [Min(0.2f)] public float pathCellSize = 0.75f;

    [Tooltip("寻路时离墙/地面预留的净空半径。默认 0.55 约等于蝙蝠半宽；调太小可能算得出路但身体挤不过去")]
    [Min(0.05f)] public float pathAgentRadius = 0.55f;

    [Tooltip("多久重新算一次追击路径（秒）")]
    [Min(0.05f)] public float pathRepathInterval = 0.35f;

    [Tooltip("起点或目标落在障碍格里时，最多向外找几圈可走的格子")]
    [Min(1)] public int pathSnapRadius = 3;

    [Tooltip("A* 在起点/目标包围盒外再多搜几格，给绕远路留余量")]
    [Min(2)] public int pathSearchPadding = 8;

    [Tooltip("沿着路径飞时，离路点多近就切到下一个路点（世界单位）")]
    [Min(0.05f)] public float pathWaypointTolerance = 0.28f;

    [Tooltip("选中蝙蝠时在 Scene 画出当前追击路径，排查绕路用")]
    public bool drawPathGizmo = false;

    // ═════════════════════════════ 运行时状态 ═════════════════════════════
    private Vector2 spawnPos;
    private float nextTurnTime;
    private float lastSeenTime = -999f;
    private float provokedUntil;      // 被打后的强制追击截止时刻
    private PlayerHealth targetHealth;
    private float nextTargetTime;
    private float chaseCooldownUntil;
    private float chaseProgressTime;
    private float lastChaseDistance = float.MaxValue;
    private bool chasing;
    private bool hasGround;
    private float groundY;

    private float bobPhase;           // 上下浮动的相位，随机后一群蝙蝠不会同步呼吸
    private float escapeUntil;        // 脱困抬高的截止时刻
    private Vector2 lastStuckPos;
    private float lastStuckCheck;

    private float recoilUntil;        // 撞人回弹的截止时刻
    private int recoilDir;            // 回弹方向：+1 向右退，-1 向左退
    private float chaseSpeedOverride; // 波次导演按需覆盖的追击速度；0 = 用预制体自身 chaseSpeed
    private bool globalAggroLock;     // 波次怪全局锁敌：不看视野、不脱战、不放弃
    private float nextGlobalAggroTargetTime;
    private float nextWingSoundTime;

    // 追击绕障：网格 A* 路径 + 按格缓存障碍查询结果（地形不会动，缓存整个生命周期有效）
    private readonly List<Vector2> chasePath = new List<Vector2>();
    private readonly List<Vector2Int> pathCells = new List<Vector2Int>();
    private readonly Dictionary<long, bool> pathBlockedCache = new Dictionary<long, bool>();
    private readonly List<int> pathHeapNodes = new List<int>();
    private readonly List<int> pathHeapCosts = new List<int>();
    private int[] pathGScore = new int[0];
    private int[] pathParent = new int[0];
    private bool[] pathClosed = new bool[0];
    private int pathIndex;
    private float nextPathTime;
    private Vector2 lastPathGoal;
    private bool followingPath;

    // 转身冷却：贴着墙时不加冷却会每帧来回翻向，原地抽搐
    private const float TurnCooldown = 0.12f;

    // ═════════════════════════════ 基类钩子 ═════════════════════════════
    /// <summary>服务器：MonsterSettings 在生成后写入巡逻速度、追击速度与视野半径。</summary>
    public void ApplyServerTuning(float newPatrolSpeed, float newChaseSpeed, float newSightRadius)
    {
        float patrol = Mathf.Max(0.05f, newPatrolSpeed);
        moveSpeed = randomizeOnStart ? Jitter(patrol, speedJitter, 0.2f) : patrol;
        chaseSpeed = Mathf.Max(0.05f, newChaseSpeed);
        sightRadius = Mathf.Max(0.1f, newSightRadius);
    }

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
        nextTargetTime = 0f;
        nextWingSoundTime = Time.time + Random.Range(0f, 0.35f);
        chaseProgressTime = Time.time;
        nextPathTime = 0f;
        ClearChasePath();
        if (target != null) targetHealth = target.GetComponent<PlayerHealth>();

        IgnoreSlimeBatPhysicalCollision();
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

        if (chasing && target != null)
        {
            PlayWingAudio(0.46f);
            MoveChase();
        }
        else
        {
            ClearChasePath();
            float vy = VerticalVelocity();
            PlayWingAudio(0.65f);
            MovePatrol(vy);
        }
    }

    private void PlayWingAudio(float interval)
    {
        if (Time.time < nextWingSoundTime) return;
        nextWingSoundTime = Time.time + interval + Random.Range(-0.04f, 0.04f);
        float pitch = Random.Range(0.94f, 1.08f);
        NetworkEnemy networkEnemy = GetComponent<NetworkEnemy>();
        if (networkEnemy != null)
            networkEnemy.PlaySfxEverywhere(SfxId.EnemyBatFlap, 0.24f, pitch);
        else
            GameAudio.PlaySfx(SfxId.EnemyBatFlap, 0.24f, pitch);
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
        if (globalAggroLock)
        {
            UpdateGlobalAggroLockSight();
            return;
        }

        bool provoked = Time.time < provokedUntil;

        if (target != null && targetHealth != null && !EnemyTargeting.IsAlive(targetHealth))
        {
            target = null;
            targetHealth = null;
            chasing = false;
            lastSeenTime = -999f;
            chaseProgressTime = Time.time;
            lastChaseDistance = float.MaxValue;
        }

        // 被打后的短暂仇恨：优先保留 Attack 传入的最近攻击者，不要求视线。
        if (provoked)
        {
            if (target == null && autoFindPlayer)
            {
                PlayerHealth found = EnemyTargeting.FindNearestAlive(
                    Center, Mathf.Max(8f, sightRadius * 2f), 0f, null);
                if (found != null) SetTarget(found);
            }

            if (target != null)
            {
                chasing = true;
                lastSeenTime = Time.time;
                return;
            }
        }

        // 撞墙/绕不开时已经决定暂时放弃：这段时间不重新锁定，退回去巡逻。
        if (Time.time < chaseCooldownUntil)
        {
            chasing = false;
            return;
        }

        // 已经开始追人后不要每隔 0.3 秒按“最近的人”重选：两个玩家一前一后时，
        // 每帧比较“谁更近”会让它来回掉头，看起来像突然飞走。
        if (autoFindPlayer && (!chasing || target == null) && Time.time >= nextTargetTime)
        {
            nextTargetTime = Time.time + Mathf.Max(0.05f, retargetInterval);

            PlayerHealth seen = EnemyTargeting.FindNearestVisible(
                Center, sightRadius, 0f, sightAngle, closeSenseRadius, dir,
                obstacleLayer, transform, targetHealth);

            if (seen != null)
            {
                if (seen != targetHealth) SetTarget(seen);
                lastSeenTime = Time.time;
                chasing = true;
            }
        }

        if (chasing && target != null && CanStayOnTarget())
        {
            // 已经锁定时放宽判定：不要求目标仍在正面视野锥里，也不限制在“首次发现”
            // 的 sightRadius。只要还在更大的追击半径内就继续追。
            lastSeenTime = Time.time;
        }
        else if (target != null && CanSeeCurrentTarget())
        {
            lastSeenTime = Time.time;
            chasing = true;
        }
        else if (chasing && (target == null || Time.time - lastSeenTime > loseSightTime))
        {
            chasing = false;
        }
    }

    /// <summary>
    /// 波次怪全局锁敌：不受视野、距离、遮挡、脱战和放弃冷却影响，
    /// 始终追最近的存活玩家；保留普通蝙蝠的移速与撞人回弹。
    /// </summary>
    private void UpdateGlobalAggroLockSight()
    {
        if (targetHealth == null || !EnemyTargeting.IsAlive(targetHealth) ||
            Time.time >= nextGlobalAggroTargetTime)
        {
            nextGlobalAggroTargetTime = Time.time + Mathf.Max(0.1f, retargetInterval);
            PlayerHealth nearest = EnemyTargeting.FindNearestAlive(
                Center, 10000f, 0f, targetHealth);
            if (nearest != null && nearest != targetHealth) SetTarget(nearest);
        }

        if (targetHealth != null && EnemyTargeting.IsAlive(targetHealth))
        {
            target = targetHealth.transform;
            chasing = true;
            lastSeenTime = Time.time;
            chaseCooldownUntil = 0f;
            chaseProgressTime = Time.time;
            lastChaseDistance = float.MaxValue;
            provokedUntil = Time.time + 9999f;
        }
        else
        {
            target = null;
            targetHealth = null;
            chasing = false;
            lastSeenTime = -999f;
        }
    }

    /// <summary>
    /// 是否还应该继续追当前目标。只看“活着且在追击半径内”，不要求视线或朝向；
    /// 视线/朝向锥只用于第一次发现目标，避免玩家跳过蝙蝠头顶后它马上丢失目标飞回巡逻。
    /// </summary>
    private bool CanStayOnTarget()
    {
        if (target == null) return false;
        if (targetHealth != null && !EnemyTargeting.IsAlive(targetHealth)) return false;

        Vector2 targetPoint = targetHealth != null
            ? EnemyTargeting.CenterOf(targetHealth)
            : (Vector2)target.position;
        float leash = Mathf.Max(sightRadius, chaseLeashRadius);
        return (targetPoint - Center).sqrMagnitude <= leash * leash;
    }

    /// <summary>
    /// 被玩家打中：立刻锁定，不管视野。这样「从背后偷袭」也会被它转身追上，
    /// 打完一刀就跑的套路不能无代价地白嫖。
    /// </summary>
    protected override void OnDamaged(Vector2 from)
    {
        provokedUntil = Time.time + Mathf.Max(0f, provokedTime);
        lastSeenTime = Time.time;
        chasing = provokedTime > 0f;
        chaseCooldownUntil = 0f;
        chaseProgressTime = Time.time;
        lastChaseDistance = float.MaxValue;

        // 和史莱姆一样，TakeDamage 只带攻击来源坐标；先找来源附近最近的活人。
        PlayerHealth attacker = EnemyTargeting.FindNearestAlive(from, 2.5f, 0f, targetHealth);
        if (attacker != null)
        {
            SetTarget(attacker);
            chasing = provokedTime > 0f;
        }
        else if (autoFindPlayer && target == null)
        {
            PlayerHealth found = EnemyTargeting.FindNearestAlive(
                Center, Mathf.Max(8f, sightRadius * 2f), 0f, targetHealth);
            if (found != null)
            {
                SetTarget(found);
                chasing = provokedTime > 0f;
            }
        }

        if (target != null && provokedTime > 0f)
        {
            // 立刻转向攻击者，否则会出现「锁定了却背对着原地悬停」的怪状
            float dx = from.x - Center.x;
            if (Mathf.Abs(dx) > 0.15f) dir = dx > 0f ? 1 : -1;
        }
    }

    private void SetTarget(PlayerHealth playerHealth)
    {
        targetHealth = playerHealth;
        target = playerHealth != null ? playerHealth.transform : null;
        chaseProgressTime = Time.time;
        lastChaseDistance = float.MaxValue;
        nextPathTime = 0f;
        ClearChasePath();
    }

    /// <summary>
    /// 波次导演按需覆盖追击速度（不改索敌逻辑）：大于 0 时覆盖，0 表示恢复使用预制体自身 chaseSpeed。
    /// </summary>
    public void SetChaseSpeedOverride(float speed)
    {
        chaseSpeedOverride = Mathf.Max(0f, speed);
    }

    public override void SetGlobalAggroLock(bool enabled)
    {
        if (globalAggroLock == enabled) return;

        globalAggroLock = enabled;
        if (!enabled) return;

        nextGlobalAggroTargetTime = 0f;
        UpdateGlobalAggroLockSight();
    }

    private bool CanSeeCurrentTarget()
    {
        if (target == null) return false;

        Vector2 targetPoint = (Vector2)target.position;
        if (targetHealth != null)
        {
            if (!EnemyTargeting.IsAlive(targetHealth)) return false;
            targetPoint = EnemyTargeting.CenterOf(targetHealth);
        }

        Vector2 to = targetPoint - Center;
        float dist = to.magnitude;
        if (dist > sightRadius) return false;

        // 朝向锥：只在面朝的方向 ±sightAngle/2 内有效；
        // 但贴近身前/身后时用全向近感知，避免背后贴脸都发现不了。
        bool inCloseSense = dist <= closeSenseRadius;
        if (!inCloseSense && sightAngle < 359f && dist > 0.05f)
        {
            Vector2 facing = new Vector2(dir, 0f);
            if (Vector2.Angle(facing, to) > sightAngle * 0.5f) return false;
        }

        // 视线被墙挡住不算看见（否则会隔墙锁定，最容易被玩家吐槽的一种 bug）
        RaycastHit2D hit = Physics2D.Linecast(Center, targetPoint, obstacleLayer);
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
        if (patrolEnabled)
        {
            // 巡逻也做一点横向避让，出生点挨得近的几只不会全程重叠成一团。
            Vector2 separation = SeparationFromAllies();
            vx += Mathf.Clamp(separation.x, -moveSpeed, moveSpeed) * 0.8f;
        }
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
        if (ArenaBlocks(dir)) return true;

        float dist = HalfWidth + clearance + wallCheckDistance;
        return Physics2D.Raycast(Center, Vector2.right * dir, dist, obstacleLayer).collider != null;
    }

    // ═════════════════════════════ 追击 ═════════════════════════════
    private void MoveChase()
    {
        ProbeGround();

        Vector2 targetPoint = (Vector2)target.position;
        if (targetHealth != null) targetPoint = EnemyTargeting.CenterOf(targetHealth);

        Vector2 to = targetPoint - Center;
        float dist = to.magnitude;
        float pursuitSpeed = chaseSpeedOverride > 0f ? chaseSpeedOverride : chaseSpeed;
        bool neverGivesUp = globalAggroLock;

        // 直线无遮挡：直接追；被墙/地形挡住：走网格 A* 路径绕过去。
        Vector2 steerPoint = targetPoint;
        followingPath = false;
        if (enablePathAvoidance && !HasClearLine(Center, targetPoint))
        {
            RefreshChasePath(targetPoint);
            if (chasePath.Count > 0)
            {
                float tolerance = Mathf.Max(0.05f, pathWaypointTolerance);
                while (pathIndex < chasePath.Count &&
                       (Center - chasePath[pathIndex]).sqrMagnitude <= tolerance * tolerance)
                {
                    pathIndex++;
                }
                // 下一个路点已经能直线看到就提前切过去，路线更顺滑
                while (pathIndex < chasePath.Count - 1 &&
                       HasClearSweep(Center, chasePath[pathIndex + 1]))
                {
                    pathIndex++;
                }
                if (pathIndex < chasePath.Count)
                {
                    steerPoint = chasePath[pathIndex];
                    followingPath = true;
                }
            }
        }
        else if (chasePath.Count > 0)
        {
            ClearChasePath();
        }

        // 追了这么久还没靠近，通常是被墙/平台隔开。先放弃一小会儿，
        // 不要贴着障碍物永远原地抖动。
        // 正在沿 A* 路径绕路时视为有进展：绕远路本来就可能几秒不缩短直线距离。
        if (!neverGivesUp && followingPath)
        {
            chaseProgressTime = Time.time;
            lastChaseDistance = dist;
        }
        else if (!neverGivesUp && (dist < lastChaseDistance - 0.25f || dist <= stopDistance + 0.15f))
        {
            lastChaseDistance = Mathf.Min(lastChaseDistance, dist);
            chaseProgressTime = Time.time;
        }
        else if (!neverGivesUp && Time.time - chaseProgressTime > chaseGiveUpTime)
        {
            chasing = false;
            lastSeenTime = -999f;
            chaseCooldownUntil = Time.time + chaseRetryDelay;
            chaseProgressTime = Time.time;
            lastChaseDistance = float.MaxValue;
            ClearChasePath();
            return;
        }

        // 朝向跟着实际要飞的方向走（绕路时可能是先往回/往上），留 0.15 死区避免头顶反复翻面
        float faceX = followingPath ? steerPoint.x - Center.x : to.x;
        if (Mathf.Abs(faceX) > 0.15f) dir = faceX > 0f ? 1 : -1;

        // 接近 stopDistance 时平滑减速；绕路途中保持全速，避免隔着墙提前停住
        float t = followingPath ? 1f : Mathf.Clamp01((dist - stopDistance) / 0.5f);
        Vector2 steer = steerPoint - Center;
        Vector2 v = Vector2.zero;
        if (t > 0f && steer.sqrMagnitude > 0.0001f)
            v = steer.normalized * (pursuitSpeed * t);

        v = AvoidObstacle(v, pursuitSpeed);

        // 垂直高度：直线追时对准玩家；绕路时对准路点，才能翻过/绕过挡在中间的台阶与墙体
        float desiredY = targetPoint.y + chaseHeightOffset;
        float verticalLimit = heightSpeed;
        if (followingPath)
        {
            desiredY = steerPoint.y;
            verticalLimit = Mathf.Max(heightSpeed, pursuitSpeed * 0.9f);
        }
        if (hasGround) desiredY = Mathf.Max(desiredY, groundY + HalfHeight + minChaseHeight);
        float vy = Mathf.Clamp((desiredY - Center.y) * heightGain, -verticalLimit, verticalLimit);

        Vector2 separation = SeparationFromAllies();
        float vx = Mathf.Clamp(v.x + separation.x, -pursuitSpeed, pursuitSpeed);
        float vyWithSeparation = Mathf.Clamp(
            vy + Mathf.Clamp(separation.y, -1.2f, 1.2f) * 0.4f, -verticalLimit, verticalLimit);
        rb.linearVelocity = new Vector2(vx, vyWithSeparation);
    }

    // ───────────────────────────── 网格 A* 绕障 ─────────────────────────────
    private float PathClearanceRadius =>
        Mathf.Max(0.05f, Mathf.Max(pathAgentRadius, HalfWidth * 0.9f));

    private void ClearChasePath()
    {
        followingPath = false;
        pathIndex = 0;
        chasePath.Clear();
    }

    private bool HasClearLine(Vector2 from, Vector2 to)
    {
        if ((to - from).sqrMagnitude <= 0.0001f) return true;
        RaycastHit2D hit = Physics2D.Linecast(from, to, obstacleLayer);
        return hit.collider == null || hit.collider.transform.IsChildOf(transform);
    }

    private bool HasClearSweep(Vector2 from, Vector2 to)
    {
        Vector2 delta = to - from;
        float distance = delta.magnitude;
        if (distance <= 0.0001f) return true;
        float radius = Mathf.Max(0.05f, HalfWidth * 0.82f);
        RaycastHit2D hit = Physics2D.CircleCast(from, radius, delta / distance, distance, obstacleLayer);
        return hit.collider == null || hit.collider.transform.IsChildOf(transform);
    }

    private void RefreshChasePath(Vector2 targetPoint)
    {
        float cellSize = Mathf.Max(0.2f, pathCellSize);
        float repath = Mathf.Max(0.05f, pathRepathInterval);
        float moveThresholdSqr = cellSize * cellSize * 0.5625f; // 目标移动超过 0.75 格立刻重算
        bool targetMoved = (targetPoint - lastPathGoal).sqrMagnitude > moveThresholdSqr;
        if (chasePath.Count > 0 && !targetMoved && Time.time < nextPathTime) return;

        lastPathGoal = targetPoint;
        nextPathTime = Time.time + repath;
        pathIndex = 0;
        if (!TryBuildPath(Center, targetPoint))
            chasePath.Clear();
    }

    private bool TryBuildPath(Vector2 from, Vector2 to)
    {
        float cellSize = Mathf.Max(0.2f, pathCellSize);
        int startX = Mathf.FloorToInt(from.x / cellSize);
        int startY = Mathf.FloorToInt(from.y / cellSize);
        int goalX = Mathf.FloorToInt(to.x / cellSize);
        int goalY = Mathf.FloorToInt(to.y / cellSize);

        int snapRadius = Mathf.Max(1, pathSnapRadius);
        if (!FindNearestFreeCell(startX, startY, snapRadius, out startX, out startY)) return false;
        if (!FindNearestFreeCell(goalX, goalY, snapRadius, out goalX, out goalY)) return false;
        if (startX == goalX && startY == goalY) return false;

        int padding = Mathf.Max(2, pathSearchPadding);
        int minX = Mathf.Min(startX, goalX) - padding;
        int maxX = Mathf.Max(startX, goalX) + padding;
        int minY = Mathf.Min(startY, goalY) - padding;
        int maxY = Mathf.Max(startY, goalY) + padding;
        int width = maxX - minX + 1;
        int height = maxY - minY + 1;
        if ((long)width * height > 6000L) return false;   // 安全上限：避免极端远距离一次搜穿全图

        int count = width * height;
        EnsurePathBuffers(count);
        for (int i = 0; i < count; i++)
        {
            pathGScore[i] = int.MaxValue;
            pathParent[i] = -1;
            pathClosed[i] = false;
        }

        int startIndex = (startY - minY) * width + (startX - minX);
        int goalIndex = (goalY - minY) * width + (goalX - minX);
        pathHeapNodes.Clear();
        pathHeapCosts.Clear();
        pathGScore[startIndex] = 0;
        HeapPush(startIndex, PathHeuristic(startX, startY, goalX, goalY));

        bool found = false;
        while (pathHeapNodes.Count > 0)
        {
            int current = HeapPop(out _);
            if (pathClosed[current]) continue;
            pathClosed[current] = true;
            if (current == goalIndex)
            {
                found = true;
                break;
            }

            int cx = minX + current % width;
            int cy = minY + current / width;
            int currentG = pathGScore[current];

            for (int dy = -1; dy <= 1; dy++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dy == 0) continue;
                    int nx = cx + dx;
                    int ny = cy + dy;
                    if (nx < minX || nx > maxX || ny < minY || ny > maxY) continue;
                    if (IsPathCellBlocked(nx, ny)) continue;
                    // 不允许从两个障碍格之间的斜角穿过去，避免算出的路擦着墙角卡住
                    if (dx != 0 && dy != 0 &&
                        (IsPathCellBlocked(cx + dx, cy) || IsPathCellBlocked(cx, cy + dy)))
                        continue;

                    int neighbor = (ny - minY) * width + (nx - minX);
                    if (pathClosed[neighbor]) continue;
                    int step = dx == 0 || dy == 0 ? 10 : 14;
                    int tentative = currentG + step;
                    if (tentative >= pathGScore[neighbor]) continue;

                    pathGScore[neighbor] = tentative;
                    pathParent[neighbor] = current;
                    HeapPush(neighbor, tentative + PathHeuristic(nx, ny, goalX, goalY));
                }
            }
        }
        if (!found) return false;

        pathCells.Clear();
        int trace = goalIndex;
        while (trace >= 0)
        {
            int tx = minX + trace % width;
            int ty = minY + trace / width;
            pathCells.Add(new Vector2Int(tx, ty));
            if (trace == startIndex) break;
            trace = pathParent[trace];
        }
        pathCells.Reverse();
        if (pathCells.Count <= 1) return false;

        // 拉直：能直接飞过去的中间路点就跳过，路线不再是 0.75 格一拐的锯齿。
        chasePath.Clear();
        Vector2 anchor = from;
        int cursor = 0;
        while (cursor < pathCells.Count - 1)
        {
            int furthest = cursor + 1;
            for (int j = pathCells.Count - 1; j > cursor + 1; j--)
            {
                Vector2 candidate = PathCellCenter(pathCells[j].x, pathCells[j].y, cellSize);
                if (HasClearSweep(anchor, candidate))
                {
                    furthest = j;
                    break;
                }
            }
            Vector2 waypoint = PathCellCenter(pathCells[furthest].x, pathCells[furthest].y, cellSize);
            chasePath.Add(waypoint);
            anchor = waypoint;
            cursor = furthest;
        }
        return chasePath.Count > 0;
    }

    private bool FindNearestFreeCell(int cx, int cy, int maxRadius, out int freeX, out int freeY)
    {
        if (!IsPathCellBlocked(cx, cy))
        {
            freeX = cx;
            freeY = cy;
            return true;
        }

        for (int r = 1; r <= maxRadius; r++)
        {
            int bestDx = 0;
            int bestDy = 0;
            int bestDistance = int.MaxValue;
            bool found = false;
            for (int dx = -r; dx <= r; dx++)
            {
                for (int dy = -r; dy <= r; dy++)
                {
                    if (Mathf.Abs(dx) != r && Mathf.Abs(dy) != r) continue;
                    if (IsPathCellBlocked(cx + dx, cy + dy)) continue;
                    int d = dx * dx + dy * dy;
                    if (d >= bestDistance) continue;
                    bestDistance = d;
                    bestDx = dx;
                    bestDy = dy;
                    found = true;
                }
            }
            if (found)
            {
                freeX = cx + bestDx;
                freeY = cy + bestDy;
                return true;
            }
        }

        freeX = cx;
        freeY = cy;
        return false;
    }

    private bool IsPathCellBlocked(int cx, int cy)
    {
        float cellSize = Mathf.Max(0.2f, pathCellSize);
        Vector2 center = PathCellCenter(cx, cy, cellSize);

        // 服务器波次边界是逻辑夹取（没有物理墙），寻路必须把它当成边界，
        // 否则会规划出越界绕路的路线，实际飞的时候被 SetArenaClamp 顶在边界上。
        if (TryGetArenaClampRect(out Rect arena))
        {
            float margin = PathClearanceRadius;
            if (center.x < arena.xMin + margin || center.x > arena.xMax - margin ||
                center.y < arena.yMin + margin || center.y > arena.yMax - margin)
                return true;
        }

        long key = ((long)cx << 32) ^ (uint)cy;
        if (pathBlockedCache.TryGetValue(key, out bool blocked)) return blocked;

        blocked = Physics2D.OverlapCircle(center, PathClearanceRadius, obstacleLayer) != null;
        pathBlockedCache[key] = blocked;
        return blocked;
    }

    private static Vector2 PathCellCenter(int cx, int cy, float cellSize)
    {
        return new Vector2((cx + 0.5f) * cellSize, (cy + 0.5f) * cellSize);
    }

    private static int PathHeuristic(int x, int y, int goalX, int goalY)
    {
        int dx = Mathf.Abs(x - goalX);
        int dy = Mathf.Abs(y - goalY);
        int diagonal = Mathf.Min(dx, dy);
        return (Mathf.Max(dx, dy) - diagonal) * 10 + diagonal * 14;
    }

    private void EnsurePathBuffers(int count)
    {
        if (pathGScore.Length >= count) return;
        int size = Mathf.NextPowerOfTwo(count);
        pathGScore = new int[size];
        pathParent = new int[size];
        pathClosed = new bool[size];
    }

    private void HeapPush(int node, int cost)
    {
        pathHeapNodes.Add(node);
        pathHeapCosts.Add(cost);
        int i = pathHeapNodes.Count - 1;
        while (i > 0)
        {
            int parent = (i - 1) >> 1;
            if (pathHeapCosts[parent] <= pathHeapCosts[i]) break;
            int tmpNode = pathHeapNodes[parent];
            pathHeapNodes[parent] = pathHeapNodes[i];
            pathHeapNodes[i] = tmpNode;
            int tmpCost = pathHeapCosts[parent];
            pathHeapCosts[parent] = pathHeapCosts[i];
            pathHeapCosts[i] = tmpCost;
            i = parent;
        }
    }

    private int HeapPop(out int cost)
    {
        int topNode = pathHeapNodes[0];
        cost = pathHeapCosts[0];
        int last = pathHeapNodes.Count - 1;
        pathHeapNodes[0] = pathHeapNodes[last];
        pathHeapCosts[0] = pathHeapCosts[last];
        pathHeapNodes.RemoveAt(last);
        pathHeapCosts.RemoveAt(last);

        int i = 0;
        while (true)
        {
            int left = i * 2 + 1;
            if (left >= pathHeapNodes.Count) break;
            int right = left + 1;
            int smallest = left;
            if (right < pathHeapNodes.Count && pathHeapCosts[right] < pathHeapCosts[left])
                smallest = right;
            if (pathHeapCosts[i] <= pathHeapCosts[smallest]) break;

            int tmpNode = pathHeapNodes[i];
            pathHeapNodes[i] = pathHeapNodes[smallest];
            pathHeapNodes[smallest] = tmpNode;
            int tmpCost = pathHeapCosts[i];
            pathHeapCosts[i] = pathHeapCosts[smallest];
            pathHeapCosts[smallest] = tmpCost;
            i = smallest;
        }
        return topNode;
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

        // 垂直速度由高度控制器单独给，这里只看水平分量。
        // 之前把 2D 切线速度的 y 算出来后又被 vy 覆盖，正对墙时水平变成 0，
        // 蝙蝠就会贴着墙停住 —— 这是“追着追着不动了”的一个来源。
        if (Mathf.Abs(v.x) < speed * 0.25f)
        {
            Vector2 tangent = new Vector2(-n.y, n.x);
            if (Vector2.Dot(tangent, d) < 0f) tangent = -tangent;
            if (Mathf.Abs(tangent.x) < 0.2f)
            {
                // 墙正好在正前方：横向退开一点，下一帧再重新找路。
                v.x = -Mathf.Sign(d.x) * speed * 0.8f;
            }
            else
            {
                v.x = Mathf.Sign(tangent.x) * speed;
            }
        }

        return new Vector2(v.x, 0f);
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

        // 当前追击绕障路径（只画还没飞过的路点）
        if (drawPathGizmo && Application.isPlaying && chasing && chasePath.Count > 0)
        {
            Gizmos.color = new Color(0.35f, 0.85f, 1f, 0.95f);
            Vector3 pathHead = start;
            for (int i = Mathf.Max(0, pathIndex); i < chasePath.Count; i++)
            {
                Vector3 point = new Vector3(chasePath[i].x, chasePath[i].y, 0f);
                Gizmos.DrawLine(pathHead, point);
                pathHead = point;
            }
            Gizmos.DrawWireSphere(pathHead, 0.12f);
        }
    }
}
