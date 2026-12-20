using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// 玩家生命值：扣血、无敌帧、受击闪烁、死亡。
/// 实现 IDamageable，所以敌人的接触伤害 / 陷阱 / 子弹都可以直接调 TakeDamage。
///
/// 和 PlayerController 的分工：
///   死亡 → 交给它的 Die()（会播 Dead 动画、锁输入）
///   受击 → 用它 Animator 里的 Hit 触发器
///   复活 → 交给它的 Revive()
/// 这样玩家状态只有一套，不会出现「血量满了但人物还是尸体」这种错位。
/// </summary>
[RequireComponent(typeof(PlayerController))]
[DisallowMultipleComponent]
public class PlayerHealth : MonoBehaviour, IDamageable
{
    // ───────────────────────────── ① 生命 ─────────────────────────────
    [Header("① 生命 Health")]
    [Min(1)] public int maxHp = 5;

    // ───────────────────────────── ② 受击 ─────────────────────────────
    [Header("② 受击 Hurt")]
    [Tooltip("受伤后的无敌时间（秒）。期间再被打不掉血，同时角色闪烁")]
    public float invincibleTime = 0.9f;

    [Tooltip("无敌期间每秒闪几次。10 左右比较明显又不刺眼")]
    public float blinkPerSecond = 10f;

    [Tooltip("受击时向上弹的速度。0 = 不弹。横向击退会被控制器的刹车吃掉，所以只做纵向")]
    public float hitPopSpeed = 4f;

    [Tooltip("受击时是否播 Hit 动画（Animator 里有 Hit 触发器才会生效）")]
    public bool playHitAnim = true;

    // ───────────────────────────── ③ 调试 ─────────────────────────────
    [Header("③ 调试 Debug")]
    [Tooltip("勾上后按 H 键自伤 1 点，方便单独测受击和无敌帧")]
    public bool debugKeyHurt = true;

    // ═════════════════════════════ 运行时 ═════════════════════════════
    private PlayerController pc;
    private SpriteRenderer sr;
    private Rigidbody2D rb;
    private Animator anim;

    private int hp;
    private float invincibleUntil;

    private static readonly int HashHit = Animator.StringToHash("Hit");

    public bool IsDead => hp <= 0 || (pc != null && pc.IsDead);
    public bool IsInvincible => Time.time < invincibleUntil;
    public int CurrentHp => hp;
    public int MaxHp => maxHp;

    // ═════════════════════════════ 生命周期 ═════════════════════════════
    private void Awake()
    {
        pc = GetComponent<PlayerController>();
        sr = GetComponent<SpriteRenderer>();
        rb = GetComponent<Rigidbody2D>();
        anim = GetComponent<Animator>();

        hp = Mathf.Max(1, maxHp);
    }

    private void Update()
    {
        if (!debugKeyHurt || IsDead) return;

        var kb = Keyboard.current;
        if (kb != null && kb.hKey.wasPressedThisFrame) TakeDamage(1, transform.position);
    }

    // 用 LateUpdate：等 PlayerController 每帧改完朝向再决定要不要隐藏，避免闪烁被覆盖
    private void LateUpdate()
    {
        if (sr == null) return;

        if (IsDead)
        {
            sr.enabled = true;
            return;
        }

        if (Time.time < invincibleUntil)
            sr.enabled = Mathf.FloorToInt(Time.time * blinkPerSecond) % 2 == 0;
        else if (!sr.enabled)
            sr.enabled = true;
    }

    // ═════════════════════════════ 受伤 ═════════════════════════════
    /// <summary>标准受伤：扣血 + 向上弹一下 + 播 Hit。敌人撞击、子弹走这个。</summary>
    public void TakeDamage(int amount, Vector2 from) => TakeDamage(amount, from, true);

    /// <summary>
    /// popUp = false 时不向上弹。
    ///
    /// 地刺这类「贴着就持续掉血」的伤害源必须传 false：
    /// hitPopSpeed 那一下会把玩家顶离地面，哪怕只有 0.3 米，
    /// 此时按跳会被 PlayerController 当成空中跳 —— 直接吃掉二段跳，
    /// 落地前又跳不了，表现就是「受伤后怎么也跳不起来，一直卡在刺上」。
    /// 想弹开就由伤害源自己设速度（比如 Spike 的 Bounce Up Speed），别用这里。
    /// </summary>
    public void TakeDamage(int amount, Vector2 from, bool popUp)
    {
        if (IsDead || IsInvincible) return;

        hp -= Mathf.Max(1, amount);
        invincibleUntil = Time.time + invincibleTime;

        if (hp <= 0)
        {
            hp = 0;
            pc.Die();
            return;
        }

        // 受击表现：向上弹一下 + 播 Hit 动画
        if (popUp && rb != null && hitPopSpeed > 0f)
            rb.linearVelocity = new Vector2(rb.linearVelocity.x, Mathf.Max(rb.linearVelocity.y, hitPopSpeed));

        if (playHitAnim && anim != null) anim.SetTrigger(HashHit);
    }

    public void Heal(int amount)
    {
        if (IsDead) return;
        hp = Mathf.Min(maxHp, hp + Mathf.Max(1, amount));
    }

    /// <summary>满血复活。复活后先给一段无敌时间，避免一睁眼就被怪贴脸打死。</summary>
    public void Revive()
    {
        hp = Mathf.Max(1, maxHp);
        invincibleUntil = Time.time + invincibleTime;

        if (sr != null) sr.enabled = true;
        if (pc != null) pc.Revive();
    }
}
