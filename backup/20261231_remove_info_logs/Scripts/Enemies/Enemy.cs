using System.Collections;
using UnityEngine;

/// <summary>
/// 所有敌人的公共骨架（抽象基类，不能直接挂到物体上）。
///
/// 这里只放「每个敌人都一样」的东西：生命值、受击闪色、死亡流程、朝向翻转、动画参数安全检查。
/// 「怎么移动」「怎么攻击」属于各不相同的行为，交给子类重写 OnMove() 等方法。
///
/// 子类写法：
///   public class EnemySlime : Enemy
///   {
///       protected override void OnAwake() { ... }   // 初始化自己的数据
///       protected override void OnMove()  { ... }   // 每物理帧怎么走
///   }
///
/// 注意：子类不要去写 Awake / Update / FixedUpdate —— 基类已经写好并按顺序调用钩子了。
/// 这样就不会出现「忘了调用 base.Awake()，结果 rb 是 null」这类最经典的继承 bug。
/// </summary>
[RequireComponent(typeof(Rigidbody2D))]
[DisallowMultipleComponent]
public abstract class Enemy : MonoBehaviour, IDamageable
{
    // ───────────────────────────── ① 生命 ─────────────────────────────
    [Header("① 生命 Health")]
    [Min(1)] public int maxHp = 3;
    [Tooltip("击杀后给全队共享经验。服务器结算，客户端只做显示；默认 1")]
    [Min(0)] public int experienceReward = 1;

    // ───────────────────────────── ② 受击 ─────────────────────────────
    [Header("② 受击 Hurt")]
    [Tooltip("受击僵直时长（秒）：这段时间敌人不移动、不转向，让击退冲量自由生效。每个敌人独立调整")]
    public float hurtLockTime = 0.35f;

    [Tooltip("硬直期间速度的衰减速度。越大停得越快")]
    public float hurtDamping = 25f;

    [Tooltip("受击瞬间的染色。白色乘以白色等于没闪，所以默认偏红")]
    public Color flashColor = new Color(1f, 0.35f, 0.35f, 1f);

    [Tooltip("受击变红持续多久（秒）。想让它红到僵直结束，就填得和 Hurt Lock Time 一样长")]
    public float flashTime = 0.2f;

    [Tooltip("受击是否喷血")]
    public bool playBloodEffect = true;

    [Tooltip("血效预制体。留空 = 用代码内置的默认血效；想让某只怪不一样，就做个挂了 BloodEffect 的 Prefab 拖进来")]
    public BloodEffect bloodEffectPrefab;

    [Tooltip("血效整体大小倍数。配合 Prefab，一只怪小一只怪大")]
    [Min(0f)] public float bloodScale = 1f;

    [Tooltip("勾上才用下面的颜色覆盖预制体自带的颜色。做毒液怪、机械怪时就靠这个")]
    public bool overrideBloodColor;

    [Tooltip("覆盖用的血颜色")]
    public Color bloodColor = new Color(0.72f, 0.06f, 0.12f, 1f);

    [Tooltip("覆盖粒子数量。0 = 用预制体里的设定")]
    [Min(0)] public int bloodCountOverride = 0;

    // ───────────────────────────── ③ 死亡 ─────────────────────────────
    [Header("③ 死亡 Death")]
    [Tooltip("死亡后是否把自己删掉")]
    public bool destroyOnDeath = true;

    [Tooltip("死亡到销毁的间隔（秒），留时间播动画。没有死亡动画的话 0.3 也够")]
    public float corpseTime = 0.6f;

    [Tooltip("死亡瞬间第一段爆血的倍数（相对普通受击）。1.8~2.5 比较有分量")]
    [Min(0f)] public float deathBurstScale = 2.2f;

    [Tooltip("死亡一共爆几段。1 = 只爆死亡瞬间；2 = 隔 0.12 秒再补一段（推荐）；3 = 尸体消失前再补一小段")]
    [Range(1, 3)] public int deathBurstWaves = 2;

    [Tooltip("两段爆血之间的间隔（秒）")]
    [Min(0.02f)] public float deathBurstDelay = 0.12f;

    [Tooltip("尸体淡出时长（秒）。0 = 不淡出、时间到直接删。淡出期间血条等子物体精灵会一起淡掉，视觉上就是「同时消失」")]
    [Min(0f)] public float corpseFade = 0.25f;

    // ───────────────────────────── ④ 接触伤害 ─────────────────────────────
    [Header("④ 接触伤害 Contact Damage")]
    [Tooltip("碰到玩家造成的伤害。0 = 不造成伤害（纯装饰怪）")]
    public int contactDamage = 1;

    [Tooltip("两次接触伤害的最小间隔（秒）。玩家自身有无敌帧时以无敌帧为准")]
    public float contactCooldown = 0.5f;

    // ───────────────────────────── ④b 同类避让 ─────────────────────────────
    [Header("④b 同类避让 Separation")]
    [Tooltip("和同类靠得比这个距离更近时，会往旁边让开。0 = 不避让")]
    public float separationRadius = 1.3f;

    [Tooltip("避让速度上限。太大像互相弹开，2~3 左右只是轻轻错开")]
    [Min(0f)] public float separationStrength = 2.2f;

    // ───────────────────────────── ⑤ 动画 ─────────────────────────────
    [Header("⑤ 动画 Animator")]
    [Tooltip("关掉就完全不碰 Animator。参数不存在时会自动跳过，不会刷报错")]
    public bool useAnimator = true;

    public string paramIsRun = "IsRun";
    public string paramHit = "Hit";
    public string paramDead = "Dead";

    // ───────────────────────────── ⑥ 调试 ─────────────────────────────
    [Header("⑥ 调试 Debug")]
    [Tooltip("选中本物体时，在 Scene 视图画出子类的辅助线")]
    public bool showGizmos = true;

    // ═════════════════════════════ 子类可用的状态 ═════════════════════════════
    protected Rigidbody2D rb;
    protected Animator anim;
    protected SpriteRenderer sr;
    protected Collider2D body;
    protected NetworkEnemy networkEnemy;

    /// <summary>当前朝向：1 = 右，-1 = 左。子类移动时直接用 dir * speed</summary>
    protected int dir = 1;

    /// <summary>受击硬直期间是否也衰减竖直速度（飞行怪设为 true，地面怪保持 false）</summary>
    protected bool dampVerticalWhileHurt;
    private Rect arenaClampRect;
    private bool arenaClampActive;

    protected int hp;
    protected bool dead;
    protected float hurtUntil;
    private float flashUntil;
    private float nextContactTime;
    private Vector2 lastHitFrom;
    private Color baseColor = Color.white;

    private int hRun, hHit, hDead;
    private bool hasRun, hasHit, hasDead;
    // 同类避让查询复用固定缓冲区，避免蝙蝠/史莱姆在物理帧里反复分配碰撞体数组。
    private readonly Collider2D[] separationHits = new Collider2D[16];

    // ═════════════════════════════ 对外只读信息 ═════════════════════════════
    public bool IsDead => dead;
    public bool IsHurt => !dead && Time.time < hurtUntil;
    public int CurrentHp => hp;
    public int MaxHp => maxHp;

    /// <summary>
    /// 服务器：波次生成后、联网同步前由 MonsterSettings 调用，按场景统一配置覆盖这一只怪的数值，并把血量补满。
    /// 客户端不走这里，而是由 NetworkEnemy 同步最大生命后调用 ApplySyncedMaxHp。
    /// </summary>
    public void ApplyServerStats(int newMaxHp, int newExperienceReward, int newContactDamage, float newContactCooldown)
    {
        maxHp = Mathf.Max(1, newMaxHp);
        hp = maxHp;
        experienceReward = Mathf.Max(0, newExperienceReward);
        contactDamage = Mathf.Max(0, newContactDamage);
        contactCooldown = Mathf.Max(0.05f, newContactCooldown);
    }

    /// <summary>客户端：同步房主统一配置后的最大生命，保证受击反馈与飘字上限一致。</summary>
    public void ApplySyncedMaxHp(int syncedMaxHp, bool fillHealth)
    {
        maxHp = Mathf.Max(1, syncedMaxHp);
        if (dead) return;
        hp = fillHealth ? maxHp : Mathf.Clamp(hp, 1, maxHp);
    }

    /// <summary>血量变化时立刻触发（当前血量, 最大血量）。伤害数字、成就统计、音效可以订阅。</summary>
    public event System.Action<int, int> HealthChanged;

    /// <summary>逻辑死亡瞬间触发（早于尸体消失）。计分、掉落、任务进度挂这里，比等销毁更可靠。</summary>
    public event System.Action<Enemy> Died;
    public static event System.Action<Enemy> AnyEnemyDied;
    public int FacingDirection => dir;
    public bool HasAnimator => useAnimator && anim != null;

    // 子类画辅助线时常用（编辑器里 Awake 没跑也能取到碰撞体）
    protected Collider2D Body
    {
        get
        {
            if (body == null) body = FindBody();
            return body;
        }
    }

    protected Vector2 Center => Body != null ? (Vector2)Body.bounds.center : (Vector2)transform.position;
    protected float HalfWidth => Body != null ? Body.bounds.extents.x : 0.5f;
    protected float HalfHeight => Body != null ? Body.bounds.extents.y : 0.5f;

    /// <summary>
    /// 史莱姆与蝙蝠共用 Enemy 层，物理矩阵允许它们彼此相撞；但史莱姆的“踩头”与落地检测只认史莱姆。
    /// 不关掉这对实体的碰撞的话，史莱姆会被蝙蝠的碰撞体托在半空，却一直判定为未落地。
    /// 新生成任意一方时都要和场上另一方补一遍忽略关系（生成顺序任意），只忽略这一对，保留史莱姆互踩。
    /// </summary>
    protected void IgnoreSlimeBatPhysicalCollision()
    {
        if (Body == null) return;

        if (this is EnemySlime)
        {
            foreach (EnemyBat bat in FindObjectsByType<EnemyBat>(FindObjectsInactive.Exclude))
                if (bat != null && bat.Body != null) Physics2D.IgnoreCollision(Body, bat.Body, true);
        }
        else if (this is EnemyBat)
        {
            foreach (EnemySlime slime in FindObjectsByType<EnemySlime>(FindObjectsInactive.Exclude))
                if (slime != null && slime.Body != null) Physics2D.IgnoreCollision(Body, slime.Body, true);
        }
    }

    /// <summary>
    /// 服务器：把这只怪限制在竞技场矩形内。只由波次生成器在生成后设置，
    /// 不改预制体、不依赖场景里的物理墙；客户端不需要调用（AI 不在客机跑）。
    /// </summary>
    public void SetArenaClamp(Rect worldRect)
    {
        arenaClampRect = worldRect;
        arenaClampActive = worldRect.width > 0.1f && worldRect.height > 0.1f;
    }

    /// <summary>给子类寻路用：读取当前服务器下发的活动边界，让绕路网格不要算出界路线。</summary>
    protected bool TryGetArenaClampRect(out Rect worldRect)
    {
        worldRect = arenaClampRect;
        return arenaClampActive;
    }

    /// <summary>
    /// 波次怪全局强行锁敌：开启后无视视野、距离、遮挡、脱战和“暂时放弃”条件，
    /// 始终锁定最近的存活玩家。由 NetworkWaveDirector 在生成时统一开启；
    /// 只由服务器调用（AI 不在客机运行）。
    /// </summary>
    public abstract void SetGlobalAggroLock(bool enabled);

    /// <summary>该方向是否已经顶到竞技场边缘（给史莱姆/蝙蝠的巡逻转向用）。</summary>
    protected bool ArenaBlocks(int testDirection)
    {
        if (!arenaClampActive || Body == null) return false;

        const float edgeMargin = 0.05f;
        Bounds b = Body.bounds;
        return testDirection > 0
            ? b.max.x >= arenaClampRect.xMax - edgeMargin
            : b.min.x <= arenaClampRect.xMin + edgeMargin;
    }

    /// <summary>所有物理帧的移动结束后，把越界的刚体位置夹回去并去掉朝外的速度。</summary>
    private void ClampInsideArena()
    {
        if (!arenaClampActive || rb == null || Body == null) return;

        Bounds b = Body.bounds;
        float dx = 0f;
        float dy = 0f;

        if (b.min.x < arenaClampRect.xMin) dx = arenaClampRect.xMin - b.min.x;
        else if (b.max.x > arenaClampRect.xMax) dx = arenaClampRect.xMax - b.max.x;

        if (b.min.y < arenaClampRect.yMin) dy = arenaClampRect.yMin - b.min.y;
        else if (b.max.y > arenaClampRect.yMax) dy = arenaClampRect.yMax - b.max.y;

        if (Mathf.Abs(dx) <= 0.0001f && Mathf.Abs(dy) <= 0.0001f) return;

        Vector2 position = rb.position;
        position.x += dx;
        position.y += dy;
        rb.position = position;

        Vector2 velocity = rb.linearVelocity;
        if ((dx > 0f && velocity.x < 0f) || (dx < 0f && velocity.x > 0f))
        {
            velocity.x = 0f;
            dir = dx > 0f ? 1 : -1;
        }
        if ((dy > 0f && velocity.y < 0f) || (dy < 0f && velocity.y > 0f))
            velocity.y = 0f;
        rb.linearVelocity = velocity;
    }

    // ═════════════════════════════ 生命周期（子类不要重写） ═════════════════════════════
    protected void Awake()
    {
        rb = GetComponent<Rigidbody2D>();
        anim = GetComponent<Animator>();
        sr = GetComponent<SpriteRenderer>();
        body = FindBody();
        networkEnemy = GetComponent<NetworkEnemy>();

        // 怪物穿过平台（Platform 层 = 10）：除了项目物理层矩阵，这里再兜底关一次，
        // 避免 Unity 编辑器仍缓存旧矩阵时怪物被平台侧面挡住。
        Physics2D.IgnoreLayerCollision(8, 10, true);

        rb.constraints |= RigidbodyConstraints2D.FreezeRotation;   // 角色不该被撞翻

        hp = Mathf.Max(1, maxHp);
        if (sr != null) baseColor = sr.color;

        CacheAnimParams();
        OnAwake();     // ← 子类的初始化入口
    }

    protected void Update()
    {
        if (sr != null)
        {
            if (flashUntil > 0f && Time.time >= flashUntil) RestoreColor();
            if (!dead) sr.flipX = dir < 0;   // 朝向统一在这里处理
        }

        if (hasRun && !dead)
            anim.SetBool(hRun, Mathf.Abs(rb.linearVelocity.x) > 0.05f);

        OnUpdate();    // ← 子类偶尔需要每帧逻辑，用这个
    }

    protected void FixedUpdate()
    {
        if (dead) return;

        // 受击硬直：不主动移动，只让击退速度衰减，否则击退会被移动逻辑当场覆盖掉
        if (Time.time < hurtUntil)
        {
            float dt = Time.fixedDeltaTime;
            float vy = dampVerticalWhileHurt
                ? Mathf.MoveTowards(rb.linearVelocity.y, 0f, hurtDamping * dt)
                : rb.linearVelocity.y;

            rb.linearVelocity = new Vector2(
                Mathf.MoveTowards(rb.linearVelocity.x, 0f, hurtDamping * dt), vy);
            ClampInsideArena();
            return;
        }

        OnMove();      // ← 子类实现怎么移动
        ClampInsideArena();
    }

    // ═════════════════════════════ 接触伤害 ═════════════════════════════
    // 敌人暂时没有攻击动画，先用碰撞体本身算伤害。
    // 以后做了攻击动画：把 contactDamage 设为 0，改由动画事件调用 TryContactDamage(碰撞体) 即可。
    private void OnCollisionEnter2D(Collision2D c) => TryContactDamage(c.collider);
    private void OnCollisionStay2D(Collision2D c) => TryContactDamage(c.collider);
    private void OnTriggerEnter2D(Collider2D other) => TryContactDamage(other);
    private void OnTriggerStay2D(Collider2D other) => TryContactDamage(other);

    protected void TryContactDamage(Collider2D other)
    {
        if (dead || contactDamage <= 0 || Time.time < nextContactTime) return;

        // 只对玩家生效：地面、墙、其他敌人身上没有 PlayerHealth，直接跳过
        PlayerHealth player = other.GetComponentInParent<PlayerHealth>();
        if (player == null) return;

        // 玩家冲刺穿过时不计接触伤害。
        // 碰撞被 excludeLayers 排除后一般不会有回调，但冲刺收尾那一帧两边还叠着，
        // 回调可能正好落在那一帧 —— 少了这行，穿一次就白掉一格血。
        var pc = player.GetComponent<PlayerController>();
        if (pc != null && pc.IsDashing) return;

        nextContactTime = Time.time + contactCooldown;

        // 联机时敌人的碰撞和命中判定都在房主。房主机器上的远端玩家只是影子，
        // 不能拿它的 PlayerHealth 扣血；交给 NetworkPlayer 发给被撞的那个客户端，
        // 让 Owner 在自己的机器上执行受伤、无敌帧和死亡。单机仍走原来的本地调用。
        NetworkPlayer networkPlayer = player.GetComponent<NetworkPlayer>();
        if (networkPlayer != null && networkPlayer.IsSpawned)
            networkPlayer.ApplyServerContactDamage(contactDamage, transform.position);
        else
            player.TakeDamage(contactDamage, transform.position);

        // 撞到玩家之后的「反作用」。基类不做处理，飞行怪重写它做回弹。
        OnHitPlayer(player.transform.position);
    }

    /// <summary>
    /// 被挤开（玩家冲刺结束时压在它身上）：给一个速度，并借用「受击硬直」通道锁住主动移动一小段时间。
    /// 不锁的话，子类的移动逻辑会在下一个物理帧把这个速度覆盖掉 ——
    /// 史莱姆的「落地急停」就是典型，挤开速度会被当场清零，人还压在它身上。
    /// </summary>
    public void PushAway(Vector2 velocity, float lockTime = 0.15f)
    {
        if (dead || rb == null) return;

        rb.linearVelocity = velocity;
        hurtUntil = Mathf.Max(hurtUntil, Time.time + Mathf.Max(0f, lockTime));
    }

    /// <summary>
    /// 同类避让：给移动子类一个「远离附近同类」的方向向量（长度 0~separationStrength）。
    /// 用空间重叠查询而不是物理碰撞去推开彼此：不会和逐帧速度控制打架，也不会卡在墙角。
    /// </summary>
    protected Vector2 SeparationFromAllies()
    {
        if (separationRadius <= 0f || separationStrength <= 0f || dead) return Vector2.zero;

        // 与原 OverlapCircleAll(Center, separationRadius) 相同的过滤条件：默认射线层 + 全局触发器开关。
        ContactFilter2D filter = new ContactFilter2D();
        filter.useTriggers = Physics2D.queriesHitTriggers;
        filter.useLayerMask = true;
        filter.layerMask = Physics2D.DefaultRaycastLayers;
        int nearbyCount = Physics2D.OverlapCircle(Center, separationRadius, filter, separationHits);
        Vector2 sum = Vector2.zero;

        for (int i = 0; i < nearbyCount; i++)
        {
            Collider2D c = separationHits[i];
            if (c == null) continue;

            Enemy other = c.GetComponentInParent<Enemy>();
            if (other == null || other == this || other.dead) continue;

            Vector2 away = Center - other.Center;
            float distance = away.magnitude;
            if (distance < 0.001f)
            {
                // 完全重叠时没有方向可算，用实例 ID 给两边一个固定但错开的水平方向。
                float side = (GetHashCode() & 1) == 0 ? 1f : -1f;
                away = new Vector2(side, 0.2f).normalized;
                distance = 0.001f;
            }

            float weight = 1f - Mathf.Clamp01(distance / separationRadius);
            sum += away / distance * weight;
        }

        if (sum.sqrMagnitude > 1f) sum.Normalize();
        return sum * separationStrength;
    }

    // ═════════════════════════════ 受伤 / 死亡 ═════════════════════════════
    public virtual void TakeDamage(int amount, Vector2 from)
    {
        if (dead) return;

        lastHitFrom = from;
        hp -= Mathf.Max(1, amount);
        hurtUntil = Time.time + hurtLockTime;
        HealthChanged?.Invoke(Mathf.Max(0, hp), maxHp);

        // 注意顺序：受击动画只在「没死」的时候播。
        // 致命一击如果也置 Hit，这一帧 Dead 会把它压下去（AnyState 里 Dead 排第一），
        // 但 Hit 触发器不会被消费，下一帧照样生效，直接把敌人从 Dead 状态抢去播受击——
        // 表现就是「死亡动画闪一两帧然后站着播待机」。
        if (hp <= 0)
        {
            Die();
            return;
        }

        PlayTrigger(hHit, hasHit);
        OnDamaged(from);     // ← 子类的钩子：被打后的仇恨、反击、逃跑
        Flash();
        SpawnBlood(from, 1f);
        GameAudio.PlaySfx(SfxId.EnemyHit, 0.48f, UnityEngine.Random.Range(0.96f, 1.06f));
    }

    protected virtual void Die()
    {
        GameAudio.PlaySfx(SfxId.EnemyDefeat, 0.62f, UnityEngine.Random.Range(0.96f, 1.04f));
        dead = true;
        hp = 0;
        hurtUntil = 0f;
        flashUntil = 0f;      // 关掉受击闪色，否则 Update 会把淡出的 alpha 又拉回 1
        RestoreColor();

        // 逻辑死亡：血条在这一刻就能清空，不必等尸体消失
        Died?.Invoke(this);
        AnyEnemyDied?.Invoke(this);
        CombatFeedback.NotifyEnemyDefeated(transform.position);

        SpawnBlood(lastHitFrom, Mathf.Max(0f, deathBurstScale));   // 第一段：死亡瞬间的大爆发

        foreach (var c in GetComponentsInChildren<Collider2D>()) c.enabled = false;
        rb.linearVelocity = Vector2.zero;
        rb.simulated = false;      // 停物理：尸体不滑走也不穿地

        // 保险：把可能残留的 Hit 触发器清掉再播 Dead。
        // AnyState 过渡只要条件还成立就随时会抢状态，Dead 状态没有出口也挡不住它。
        ClearTrigger(hHit, hasHit);
        PlayTrigger(hDead, hasDead);
        OnDied();

        // 第二段爆血 + 尸体淡出 + 销毁，全部交给协程按顺序做
        if (deathBurstWaves > 1 || (destroyOnDeath && corpseFade > 0f))
            StartCoroutine(DeathSequence());
        else if (destroyOnDeath)
            Destroy(gameObject, Mathf.Max(0.05f, corpseTime));
    }

    /// <summary>
    /// 联机客户端专用：房主已经算完这一刀的结果，这里只把血量和受击表现补在客户端。
    /// 不重新跑伤害、死亡、掉落逻辑——那些只归房主，客户端只负责表现。
    /// </summary>
    public void ApplyRemoteHitFeedback(int remainingHp, Vector2 from, bool killed)
    {
        if (dead) return;

        lastHitFrom = from;

        if (killed)
        {
            // 房主已经跑过 TakeDamage/Die。客户端只是把“已经死了”这个最终状态补齐：
            // 尸体不能继续留着碰撞体，也不能继续被当成活怪（IsDead 仍为 false 会让玩家冲刺重叠时受伤）。
            // 这里不调用 Destroy：场景里摆的 NetworkObject 由 NetworkEnemy.OnNetworkDespawn 统一收尾，
            // 否则客户端会抢在 NGO 的 Despawn 消息前删掉物体。
            hp = 0;
            dead = true;
            hurtUntil = 0f;
            flashUntil = 0f;
            RestoreColor();
            HealthChanged?.Invoke(0, maxHp);
            Died?.Invoke(this);
            AnyEnemyDied?.Invoke(this);
            SpawnBlood(from, Mathf.Max(0f, deathBurstScale));

            foreach (var c in GetComponentsInChildren<Collider2D>()) c.enabled = false;
            if (rb != null)
            {
                rb.linearVelocity = Vector2.zero;
                rb.angularVelocity = 0f;
                rb.simulated = false;
            }

            ClearTrigger(hHit, hasHit);
            PlayTrigger(hDead, hasDead);
            OnDied();
            GameAudio.PlaySfx(SfxId.EnemyDefeat, 0.62f, UnityEngine.Random.Range(0.96f, 1.04f));
            CombatFeedback.NotifyEnemyDefeated(transform.position);

            if (deathBurstWaves > 1 || (destroyOnDeath && corpseFade > 0f))
                StartCoroutine(DeathSequence(false));
            return;
        }

        hp = Mathf.Clamp(remainingHp, 0, maxHp);
        hurtUntil = Time.time + hurtLockTime;
        HealthChanged?.Invoke(hp, maxHp);
        Flash();
        SpawnBlood(from, 1f);
        GameAudio.PlaySfx(SfxId.EnemyHit, 0.48f, UnityEngine.Random.Range(0.96f, 1.06f));
    }

    /// <summary>客户端的 Enemy.Update 被停用，网络受击闪色的褪色计时由 NetworkEnemy 代为收尾。</summary>
    public void ClearRemoteHitFlash()
    {
        RestoreColor();
    }

    // 死亡收尾：补一段爆血 → 尸体（连子物体血条）淡出 → 销毁
    private IEnumerator DeathSequence(bool destroyAtEnd = true)
    {
        int extra = Mathf.Max(0, deathBurstWaves - 1);
        float gap = Mathf.Max(0.02f, deathBurstDelay);

        for (int i = 0; i < extra; i++)
        {
            yield return new WaitForSeconds(gap);
            // 方向朝上：告诉血效「从下面打过来」，血点就会向上散开
            SpawnBlood((Vector2)transform.position - Vector2.up, i == 0 ? 1f : 0.65f);
        }

        if (!destroyOnDeath) yield break;

        float total = Mathf.Max(0.05f, corpseTime);
        float remain = Mathf.Max(0f, total - extra * gap);
        float fade = Mathf.Clamp(corpseFade, 0f, remain);

        if (fade > 0.01f)
        {
            var renderers = GetComponentsInChildren<SpriteRenderer>();
            var baseAlpha = new float[renderers.Length];
            for (int i = 0; i < renderers.Length; i++)
                baseAlpha[i] = renderers[i] != null ? renderers[i].color.a : 1f;

            float hold = remain - fade;
            if (hold > 0.01f) yield return new WaitForSeconds(hold);

            for (float t = 0f; t < fade; t += Time.deltaTime)
            {
                float k = 1f - t / fade;
                for (int i = 0; i < renderers.Length; i++)
                {
                    var r = renderers[i];
                    if (r == null) continue;
                    Color c = r.color;
                    c.a = baseAlpha[i] * k;
                    r.color = c;
                }
                yield return null;
            }
        }
        else if (remain > 0.01f)
        {
            yield return new WaitForSeconds(remain);
        }

        // 客户端也复用这段爆血/淡出，但破坏交给 NGO Despawn；否则 in-scene NetworkObject
        // 的 Despawn 消息到达时本地物体可能已经没了。
        if (destroyAtEnd)
            Destroy(gameObject);
    }

    /// <summary>在敌人身上喷一次血，方向 = 背离攻击者。</summary>
    protected void SpawnBlood(Vector2 from, float countScale)
    {
        if (!playBloodEffect) return;

        Vector2 hitPos = Center;
        Vector2 dir = hitPos - from;
        if (dir.sqrMagnitude < 1e-4f) dir = Vector2.up;   // 攻击者和敌人几乎重合时兜底

        Color? tint = overrideBloodColor ? bloodColor : (Color?)null;

        BloodEffect.Spawn(hitPos, dir, bloodEffectPrefab, bloodScale, tint,
                          bloodCountOverride, countScale);
    }

    // ═════════════════════════════ 子类钩子 ═════════════════════════════
    /// <summary>Awake 末尾调用。在这里读自己的组件、设置 dir、gravityScale 等。</summary>
    protected virtual void OnAwake() { }

    /// <summary>每帧调用（基类处理完朝向和动画之后）。多数敌人不需要。</summary>
    protected virtual void OnUpdate() { }

    /// <summary>每物理帧、且不在死亡/硬直状态时调用。在这里写移动逻辑。</summary>
    protected virtual void OnMove() { }

    /// <summary>死亡时调用（销毁之前）。放掉落、爆炸、音效。</summary>
    protected virtual void OnDied() { }

    /// <summary>
    /// 受到非致命伤害后调用（已扣血、未死亡）。
    /// 做「被打就追」「被打就跑」「受伤加速」这类仇恨逻辑，重写它即可。
    /// </summary>
    protected virtual void OnDamaged(Vector2 from) { }

    /// <summary>
    /// 成功对玩家造成一次接触伤害后调用（已过冷却、已扣玩家血）。
    /// 用来做「撞完自己弹开」「攻击后后退蓄力」这类反作用，参数是玩家位置。
    /// </summary>
    protected virtual void OnHitPlayer(Vector2 playerPos) { }

    /// <summary>只在选中本物体时绘制。子类重写来画自己的辅助线。</summary>
    protected virtual void DrawGizmos() { }

    // ═════════════════════════════ 工具 ═════════════════════════════
    protected void Flash()
    {
        if (sr == null || flashTime <= 0f) return;
        sr.color = flashColor;
        flashUntil = Time.time + flashTime;
    }

    protected void RestoreColor()
    {
        if (sr != null) sr.color = baseColor;
        flashUntil = 0f;
    }

    protected void PlayTrigger(int hash, bool exists)
    {
        if (exists && anim != null) anim.SetTrigger(hash);
    }

    /// <summary>清掉一个还挂着没被消费的触发器。死亡时用来防止 Hit / Attack 抢走 Dead 状态。</summary>
    protected void ClearTrigger(int hash, bool exists)
    {
        if (exists && anim != null) anim.ResetTrigger(hash);
    }

    // Animator 里没有对应参数时跳过，避免 Unity 每帧刷 "Parameter does not exist"。
    // 但「你填了名字、控制器里却没有」是配置错误，会表现成「动画永远不切」，所以要点名报一次。
    private void CacheAnimParams()
    {
        hasRun = hasHit = hasDead = false;
        if (!useAnimator || anim == null || anim.runtimeAnimatorController == null) return;

        hRun = Animator.StringToHash(paramIsRun);
        hHit = Animator.StringToHash(paramHit);
        hDead = Animator.StringToHash(paramDead);

        foreach (var p in anim.parameters)
        {
            if (!string.IsNullOrEmpty(paramIsRun) && p.name == paramIsRun && p.type == AnimatorControllerParameterType.Bool)
                hasRun = true;
            else if (!string.IsNullOrEmpty(paramHit) && p.name == paramHit && p.type == AnimatorControllerParameterType.Trigger)
                hasHit = true;
            else if (!string.IsNullOrEmpty(paramDead) && p.name == paramDead && p.type == AnimatorControllerParameterType.Trigger)
                hasDead = true;
        }

        WarnMissingParam(paramIsRun, hasRun, "Bool");
        WarnMissingParam(paramHit, hasHit, "Trigger");
        WarnMissingParam(paramDead, hasDead, "Trigger");
    }

    protected void WarnMissingParam(string paramName, bool found, string type)
    {
        if (found || string.IsNullOrEmpty(paramName)) return;

        Debug.LogWarning($"[Enemy] 「{name}」填了 Animator 参数「{paramName}」（{type}），但控制器里没有。" +
                         "这个动作不会触发任何动画。要么在 Animator 里加同名参数，要么把字段清空。", this);
    }

    private Collider2D FindBody()
    {
        var cols = GetComponents<Collider2D>();
        foreach (var c in cols)
            if (!c.isTrigger) return c;

        // 敌人只挂了 Trigger 的话，落地/撞墙/悬崖全部判定到错误的形状上，
        // 最常见的结果就是「站不住或者原地乱跳」。只报错，不替你换碰撞体。
        if (Application.isPlaying && cols.Length > 0)
            Debug.LogError($"[Enemy] 「{name}」身上只有 Is Trigger 的碰撞体，没有实体碰撞体。" +
                           "敌人需要一个不勾 Is Trigger 的 BoxCollider2D，否则地形检测全是错的。", this);

        return cols.Length > 0 ? cols[0] : null;
    }

    protected void OnDrawGizmosSelected()
    {
        if (!showGizmos) return;
        DrawGizmos();
    }
}
