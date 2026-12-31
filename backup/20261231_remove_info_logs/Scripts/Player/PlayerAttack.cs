using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// 玩家攻击判定（伤害盒）。挂到 Player 上即可，不需要改 PlayerController。
///
/// 工作方式：读取 PlayerController.IsAttacking，在攻击动画的指定区间里用 OverlapBox 扫描一次，
/// 每次攻击对同一个目标只结算一次伤害，所以不会因为连续多帧检测而重复扣血。
///
/// 敌人脚本实现 IDamageable 就能收到伤害；没实现时可以用 TakeDamage(int) 兜底。
///
/// 调参顺序：boxSize / boxOffset → hitStartFrame / hitEndFrame → damage / knockback。
/// </summary>
[DisallowMultipleComponent]
public class PlayerAttack : MonoBehaviour
{
    // ───────────────────────────── ① 判定盒 ─────────────────────────────
    [Header("① 判定盒 Hit Box")]
    [Tooltip("判定盒大小（宽, 高），按世界单位填")]
    public Vector2 boxSize = new Vector2(1.1f, 0.8f);

    [Tooltip("判定盒中心相对角色的偏移，x 会随朝向自动左右镜像")]
    public Vector2 boxOffset = new Vector2(0.65f, 0.05f);

    [Tooltip("哪些层能被击中。默认全部；以后给敌人单开一层再勾上会更省")]
    public LayerMask hitLayers = ~0;

    // ───────────────────────────── ② 数值 ─────────────────────────────
    [Header("② 数值 Damage")]
    [Min(1)] public int damage = 1;

    [Tooltip("击退初始冲量，0 = 不击退")]
    public float knockback = 6f;

    [Tooltip("击退的向上分量比例，0 = 纯水平，0.35 左右比较自然")]
    [Range(0f, 1f)] public float knockbackUp = 0.35f;

    // ───────────────────────────── ③ 时机 ─────────────────────────────
    [Header("③ 判定时机 Timing")]
    [Tooltip("按帧号判定（推荐）。改动画后不用重算百分比")]
    public bool useFrameWindow = true;

    [Tooltip("从动画第几帧开始判定。第 1 帧 = 动画开头（0 秒）。刀锋在第 3 张图就填 3")]
    [Min(1)] public int hitStartFrame = 3;

    [Tooltip("判定到第几帧结束（这一帧不算）。填 4 = 只判定第 3 张图那一下")]
    [Min(1)] public int hitEndFrame = 4;

    [Tooltip("取消 useFrameWindow 时才用：按动画百分比开始判定")]
    [Range(0f, 1f)] public float hitWindowStart = 0.15f;

    [Tooltip("取消 useFrameWindow 时才用：按动画百分比结束判定")]
    [Range(0f, 1f)] public float hitWindowEnd = 0.65f;

    // ───────────────────────────── ④ 驱动 ─────────────────────────────
    [Header("④ 驱动方式 Drive")]
    [Tooltip("勾上：自动跟随 PlayerController 的攻击动画。取消：只等外部调用 PerformHit()（例如 Animation Event）")]
    public bool autoDrive = true;

    // ───────────────────────────── ⑤ 表现 ─────────────────────────────
    [Header("⑤ 表现 Effect")]
    [Tooltip("命中特效预制体，留空则不生成")]
    public GameObject hitEffectPrefab;

    [Tooltip("命中特效自动销毁时间（秒）")]
    [Min(0.01f)] public float hitEffectLife = 0.5f;

    // ───────────────────────────── ⑥ 调试输出 ─────────────────────────────
    [Header("⑥ 调试输出 Debug Log")]
    [Tooltip("在 Console 打印每次命中的对象和剩余血量；整次攻击一个都没打到时，打印判定盒的位置、大小和层掩码。\n" +
             "排查「打了不掉血」时再打开，默认关闭")]
    public bool debugHits = false;

    // ───────────────────────────── ⑦ 调试 ─────────────────────────────
    [Header("⑦ 调试 Debug")]
    [Tooltip("没选中 Player 时也画一层淡的判定框，调参数好找。默认关闭，选中角色时仍会显示判定框")]
    public bool alwaysShowGizmo = false;

    // ═════════════════════════════ 运行时 ═════════════════════════════
    private PlayerController pc;
    private SpriteRenderer sr;
    private NetworkPlayer attackOwner;

    private readonly List<Collider2D> hits = new List<Collider2D>(8);
    private readonly HashSet<Collider2D> hitOnce = new HashSet<Collider2D>();

    private ContactFilter2D filter;
    private float attackStart;
    private float winStart;
    private float winEnd;
    private bool inAttack;
    private bool windowDone;
    private bool windowScanned;
    private float lastSeenAttackStartTime = -1f;
    private int hitCountThisAttack;   // 本次攻击打中几个目标，用来判断「空挥」
    private int attackSwingId;        // 每次新挥砍递增，服务器用它做同一次挥砍内的目标去重和回血次数上限

    /// <summary>当前朝向：1 = 右，-1 = 左。优先看 SpriteRenderer.flipX。</summary>
    public int Facing
    {
        get
        {
            if (sr != null) return sr.flipX ? -1 : 1;
            return transform.lossyScale.x < 0f ? -1 : 1;
        }
    }

    // ═════════════════════════════ 生命周期 ═════════════════════════════
    private void Awake()
    {
        pc = GetComponent<PlayerController>();
        sr = GetComponent<SpriteRenderer>();
        attackOwner = GetComponentInParent<NetworkPlayer>();

        filter = new ContactFilter2D();
        filter.useLayerMask = true;
        filter.useTriggers = true;   // 敌人的触发器碰撞体也要能打中
        filter.layerMask = hitLayers;

        if (autoDrive && pc == null)
        {
            Debug.LogWarning("[PlayerAttack] 没找到 PlayerController，自动判定不会触发。" +
                             "要么给角色加上它，要么关掉 autoDrive 改用 PerformHit()。", this);
        }
    }

    private void OnDisable()
    {
        ResetWindow();
    }

    // ═════════════════════════════ 每帧 ═════════════════════════════
    private void Update()
    {
        if (!autoDrive || pc == null) return;

        float currentStart = pc.AttackStartTime;
        bool newAttack = currentStart > 0f && currentStart > lastSeenAttackStartTime + 0.00001f;

        if (!pc.IsAttacking)
        {
            if (inAttack)
            {
                FinishPendingScanIfNeeded();
                ResetWindow();
            }

            // 极高攻速时整次攻击可能在一帧内开始并结束（Update 没来得及看到 IsAttacking）。
            // 用控制器记录的攻击起始时刻兜底：补记一次挥砍并立即结算一次判定。
            if (newAttack)
            {
                lastSeenAttackStartTime = currentStart;
                attackStart = currentStart;
                windowDone = false;
                windowScanned = false;
                hitOnce.Clear();
                hitCountThisAttack = 0;
                unchecked { attackSwingId++; }
                ResolveWindow();

                float t = Time.time - attackStart;
                if (t >= winStart)
                {
                    windowScanned = true;
                    Scan();
                    windowDone = true;
                    if (debugHits && hitCountThisAttack == 0) LogWhiff();
                }
            }
            return;
        }

        if (!inAttack || newAttack)
        {
            if (inAttack)
            {
                FinishPendingScanIfNeeded();
                ResetWindow();
            }

            inAttack = true;
            windowDone = false;
            windowScanned = false;
            hitOnce.Clear();
            hitCountThisAttack = 0;
            unchecked { attackSwingId++; }

            lastSeenAttackStartTime = currentStart;
            attackStart = currentStart;
            ResolveWindow();
        }
        if (windowDone) return;

        float elapsed = Time.time - attackStart;
        if (elapsed < winStart) return;

        if (elapsed <= winEnd)
        {
            windowScanned = true;
            Scan();
            return;
        }

        // 攻速极高时判定窗口可能短于一帧：窗口结束时若还没扫过，补一次扫描，避免整刀空挥。
        if (!windowScanned)
        {
            windowScanned = true;
            Scan();
        }
        windowDone = true;
        if (debugHits && hitCountThisAttack == 0) LogWhiff();
    }

    private void FinishPendingScanIfNeeded()
    {
        if (!inAttack || windowScanned || windowDone) return;

        // 冲刺取消攻击时会在判定窗口前把 IsAttacking 清掉，此时 elapsed < winStart，不补扫；
        // 自然结束或被帧率跳过的攻击则会补上最后一次判定。
        float elapsed = Time.time - attackStart;
        if (elapsed < winStart) return;

        windowScanned = true;
        Scan();
        windowDone = true;
        if (debugHits && hitCountThisAttack == 0) LogWhiff();
    }

    /// <summary>
    /// 把「第几帧」换算成「本次攻击里的第几秒」。
    /// 例：12fps 的 Attack，刀锋在第 3 帧 → 0.167s；判定到第 4 帧 → 0.25s。
    /// </summary>
    private void ResolveWindow()
    {
        float len = Mathf.Max(0.01f, pc.AttackClipLength);
        float intervalScale = Mathf.Clamp(
            pc.AttackIntervalScale,
            UpgradeCatalog.MinMeleeAttackIntervalScale,
            1f);

        if (useFrameWindow)
        {
            float fps = pc.AttackClipFrameRate > 0.01f ? pc.AttackClipFrameRate : 12f;
            float step = 1f / fps;

            winStart = (Mathf.Max(1, hitStartFrame) - 1) * step;
            winEnd = (Mathf.Max(1, hitEndFrame) - 1) * step;
            if (winEnd < winStart + step) winEnd = winStart + step;   // 至少判定一帧，填反了也不至于打不到
        }
        else
        {
            winStart = hitWindowStart * len;
            winEnd = hitWindowEnd * len;
        }

        // 攻速提升/拔刀会让 Animator 按 1/intervalScale 加速播放，判定窗口也要同步压缩到真实时间。
        winStart *= intervalScale;
        winEnd *= intervalScale;
        float timelineLength = len * intervalScale;
        winStart = Mathf.Clamp(winStart, 0f, timelineLength);
        winEnd = Mathf.Clamp(winEnd, winStart, timelineLength);
    }

    private void ResetWindow()
    {
        inAttack = false;
        windowDone = false;
        windowScanned = false;
        attackStart = 0f;
        hitOnce.Clear();
        hitCountThisAttack = 0;
    }

    // ═════════════════════════════ 判定 ═════════════════════════════
    private void Scan()
    {
        filter.layerMask = hitLayers;   // 允许运行时改层
        Vector2 center = GetBoxCenter();

        hits.Clear();
        int count = Physics2D.OverlapBox(center, GetScaledBoxSize(), 0f, filter, hits);

        for (int i = 0; i < count; i++)
        {
            Collider2D col = hits[i];
            if (col == null) continue;
            if (col.transform.IsChildOf(transform)) continue;   // 别打到自己和挂点
            if (!hitOnce.Add(col)) continue;                   // 本次攻击已结算过，跳过

            ApplyHit(col);
        }
    }

    private Vector2 GetBoxCenter()
    {
        float rangeScale = CurrentRangeScale;
        return (Vector2)transform.position +
               new Vector2(boxOffset.x * rangeScale * Facing, boxOffset.y);
    }

    private Vector2 GetScaledBoxSize()
    {
        return new Vector2(boxSize.x * CurrentRangeScale, boxSize.y);
    }

    private float CurrentRangeScale
    {
        get
        {
            if (attackOwner == null && Application.isPlaying)
                attackOwner = GetComponentInParent<NetworkPlayer>();
            return attackOwner != null ? Mathf.Max(1f, attackOwner.MeleeRangeScale) : 1f;
        }
    }

    private void ApplyHit(Collider2D col)
    {
        IDamageable target = FindDamageable(col);

        if (target == null)
        {
            // 这里以前是 SendMessage("TakeDamage", damage) 兜底，但那是个「永远不会生效」的分支：
            // Unity 的 SendMessage 只能传一个参数，而敌人脚本的签名是 TakeDamage(int, Vector2)，
            // 参数个数对不上就直接被丢掉，还不报错。所以打不中时是完全静默的。
            if (debugHits)
                Debug.LogWarning($"[攻击] 打到了 {col.name}（{col.GetType().Name}），" +
                                 "但它和它父级上都没有实现 IDamageable 的脚本，这次没造成伤害。", col);
            return;
        }

        NetworkEnemy networkEnemy = col.GetComponentInParent<NetworkEnemy>();
        bool networkManaged = networkEnemy != null && networkEnemy.IsSpawned;
        Vector2 requestImpulse = new Vector2(Facing, knockbackUp).normalized * knockback;
        int finalDamage = damage;
        if (attackOwner != null)
            finalDamage = Mathf.Max(1, finalDamage + attackOwner.MeleeDamageBonus);

        if (networkManaged)
        {
            // 联机敌人的血量、暴击和升级加成只由服务器结算。Owner 只上报“这一刀碰到了谁”，
            // 服务器按自己的升级层数、Buff 和攻击范围校验后再计算伤害。
            if (attackOwner != null && attackOwner.IsSpawned)
            {
                attackOwner.RequestMeleeHit(networkEnemy, transform.position, requestImpulse, attackSwingId);
            }
            else if (networkEnemy.IsServer)
            {
                networkEnemy.ApplyAuthoritativeDamage(
                    finalDamage, transform.position, requestImpulse, NetworkManager.Singleton.LocalClientId,
                    criticalHit: false, source: DamageSource.Melee);
            }
            else if (debugHits)
            {
                Debug.LogWarning("[攻击] 联机敌人只能由拥有 NetworkPlayer 的玩家发起服务器命中请求。", col);
            }
        }
        else
        {
            Enemy localEnemy = target as Enemy;
            bool wasDead = localEnemy != null && localEnemy.IsDead;
            target.TakeDamage(finalDamage, transform.position);
            if (localEnemy != null && !wasDead && localEnemy.IsDead)
                KillFeedPopup.NotifyLocalKill(false);

            // 击退：只有动态刚体能被推动。
            // hitLayers 默认是「全部层」，判定盒会同时框到地面（Static 刚体）和墙，
            // 不加这个判断就会每次挥刀都对地面 AddForce 一次，纯属无效操作。
            Rigidbody2D body = col.attachedRigidbody != null
                ? col.attachedRigidbody
                : col.GetComponentInParent<Rigidbody2D>();

            if (body != null && body.bodyType == RigidbodyType2D.Dynamic && knockback > 0f)
            {
                Vector2 dir = new Vector2(Facing, knockbackUp).normalized;
                body.AddForce(dir * knockback, ForceMode2D.Impulse);
            }
        }

        hitCountThisAttack++;

        if (debugHits)
        {
            if (networkManaged)
            {
                Debug.Log($"[攻击] 命中 {col.name}，已向服务器请求结算（swing={attackSwingId}）", col);
            }
            else if (target is Enemy enemy)
                Debug.Log($"[攻击] 命中 {col.name} → 剩 HP {enemy.CurrentHp}/{enemy.MaxHp}", enemy);
            else
                Debug.Log($"[攻击] 命中 {col.name}（{target.GetType().Name}）", col);
        }

        if (hitEffectPrefab != null)
        {
            GameObject fx = Instantiate(hitEffectPrefab, col.bounds.center, Quaternion.identity);
            Destroy(fx, hitEffectLife);
        }
    }

    /// <summary>
    /// 找目标身上（或父级上）实现 IDamageable 的组件。
    /// 分三步，是因为碰撞体和脚本不一定在同一个物体上：
    ///   ① 同一物体（最常见）
    ///   ② 父级（碰撞体挂在子物体上时）
    ///   ③ 同一物体/父级的所有脚本再筛一遍接口（多个组件挂在同一个物体时，GetComponent 只取第一个）
    /// </summary>
    private static IDamageable FindDamageable(Collider2D col)
    {
        IDamageable target = col.GetComponent<IDamageable>();
        if (target != null) return target;

        target = col.GetComponentInParent<IDamageable>();
        if (target != null) return target;

        foreach (var mb in col.GetComponentsInParent<MonoBehaviour>(true))
            if (mb is IDamageable d) return d;

        return null;
    }

    /// <summary>整次攻击一下都没打到时打印一次，用来区分「判定没生效」和「判定生效但够不着」。</summary>
    private void LogWhiff()
    {
        Vector2 c = GetBoxCenter();
        Vector2 size = GetScaledBoxSize();
        Debug.Log($"[攻击] 本次判定 0 命中。盒子中心 ({c.x:F2}, {c.y:F2})，" +
                  $"尺寸 {size.x:F2}×{size.y:F2}，攻击范围倍率 {CurrentRangeScale:F2}，层掩码 {hitLayers.value}，" +
                  $"判定窗口 {winStart:F3}~{winEnd:F3}s（时长 {(winEnd - winStart):F3}s）", this);
    }

    /// <summary>
    /// 手动立即判定一次（清掉本次去重记录）。
    /// autoDrive 关闭时可把 Attack 剪辑的 Animation Event 指到这个方法。
    /// </summary>
    public void PerformHit()
    {
        hitOnce.Clear();
        unchecked { attackSwingId++; }
        Scan();
    }

    // ═════════════════════════════ 调试可视化 ═════════════════════════════
    // 注意：OnDrawGizmosSelected 只在「Scene 视图 + 选中本物体」时绘制，Game 视图永远不画。
    //       所以额外挂一个 OnDrawGizmos，没选中也能看到淡淡的框，方便调 boxSize / boxOffset。
    private void OnDrawGizmos()
    {
        if (!alwaysShowGizmo) return;
        DrawBox(false);
    }

    private void OnDrawGizmosSelected()
    {
        DrawBox(true);
    }

    private void DrawBox(bool selected)
    {
        float rangeScale = CurrentRangeScale;
        Vector3 center = transform.position + new Vector3(boxOffset.x * rangeScale * Facing, boxOffset.y, 0f);
        Vector3 size = new Vector3(boxSize.x * rangeScale, boxSize.y, 0.02f);

        // 攻击判定生效中变红，其余时候是黄色
        bool hitting = Application.isPlaying && inAttack && !windowDone;
        Color wire = hitting
            ? new Color(1f, 0.2f, 0.15f, 1f)
            : new Color(1f, 0.85f, 0.1f, selected ? 1f : 0.35f);

        Gizmos.color = wire;
        Gizmos.DrawWireCube(center, size);

        if (selected)
        {
            Gizmos.color = new Color(wire.r, wire.g, wire.b, 0.12f);   // 淡填充，比纯线框显眼
            Gizmos.DrawCube(center, size);
        }
    }
}

/// <summary>
/// 可受伤目标实现这个接口。放在同一文件里方便直接用，
/// 想拆成独立文件时把下面这段剪切到 IDamageable.cs 即可（文件名与接口同名）。
/// </summary>
public interface IDamageable
{
    /// <param name="amount">伤害值</param>
    /// <param name="from">攻击来源的世界坐标，用于击退方向或受击特效</param>
    void TakeDamage(int amount, Vector2 from);
}
