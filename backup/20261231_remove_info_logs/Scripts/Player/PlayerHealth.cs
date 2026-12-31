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
    [Tooltip("勾上后按 F9 自伤 1 点，方便单独测受击和无敌帧（E 已让给血瓶）")]
    public bool debugKeyHurt = true;

    // ═════════════════════════════ 运行时 ═════════════════════════════
    private PlayerController pc;
    private SpriteRenderer sr;
    private Rigidbody2D rb;
    private Animator anim;
    private NetworkPlayer networkPlayer;

    private int hp;
    private float invincibleUntil;
    private int bonusMaxHealth;
    private bool visualHiddenByIntro;

    private static readonly int HashHit = Animator.StringToHash("Hit");

    public bool IsDead => hp <= 0 || (pc != null && pc.IsDead);
    public bool IsInvincible => Time.time < invincibleUntil;
    public int CurrentHp => hp;
    public int MaxHp => Mathf.Max(1, maxHp + bonusMaxHealth);
    /// <summary>
    /// 联机时房主机器上那个“别人的人物”只是远端影子，不能直接在这里扣血；
    /// 真正的伤害要由房主发给 Owner，让拥有者在自己机器上执行。
    /// </summary>
    public bool IsRemoteNetworkProxy =>
        networkPlayer != null && networkPlayer.IsSpawned && !networkPlayer.IsOwner;

    /// <summary>这份 PlayerHealth 是否代表本机真正操控的玩家（单机也算）。</summary>
    private bool IsLocalOwner => networkPlayer == null || !networkPlayer.IsSpawned || networkPlayer.IsOwner;

    /// <summary>
    /// 开场演出期间由 MissionIntroController 调用：临时隐藏真实玩家的精灵。
    /// 不这样做的话，本脚本的 LateUpdate 会在受击闪烁/复活兜底里把 SpriteRenderer 重新打开，
    /// 导致真实玩家和演出替身同时出现在画面里。这里只影响显示，不改血量、碰撞、输入或网络状态。
    /// </summary>
    public void SetVisualHiddenByIntro(bool hidden)
    {
        visualHiddenByIntro = hidden;
        if (sr == null) return;
        if (hidden)
            sr.enabled = false;
        else if (!IsDead && Time.time >= invincibleUntil)
            sr.enabled = true;
    }

    // ═════════════════════════════ 生命周期 ═════════════════════════════
    private void Awake()
    {
        pc = GetComponent<PlayerController>();
        sr = GetComponent<SpriteRenderer>();
        rb = GetComponent<Rigidbody2D>();
        anim = GetComponent<Animator>();
        networkPlayer = GetComponent<NetworkPlayer>();

        hp = MaxHp;
    }

    private void Update()
    {
        if (!debugKeyHurt || IsDead) return;

        var kb = Keyboard.current;
        if (kb != null && kb.f9Key.wasPressedThisFrame) TakeDamage(1, transform.position);
    }

    // 用 LateUpdate：等 PlayerController 每帧改完朝向再决定要不要隐藏，避免闪烁被覆盖
    private void LateUpdate()
    {
        if (sr == null) return;

        // 开场演出期间由 MissionIntroController 托管可见性，不让后面的受击闪烁/复活兜底把它重新打开。
        if (visualHiddenByIntro)
        {
            if (sr.enabled) sr.enabled = false;
            return;
        }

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
        if (IsRemoteNetworkProxy) return;

        // 联机时血量由服务器统一裁决：房主自己直接结算，客户端只发“我受伤了”的请求，
        // 服务器扣血后再广播结果。这样两边不会各自扣一次，或者一边已经无敌另一边还在掉血。
        if (networkPlayer != null && networkPlayer.IsSpawned)
        {
            if (networkPlayer.IsServer)
                networkPlayer.ServerApplyDamage(amount, from, popUp);
            else
                networkPlayer.RequestDamageServerRpc(amount, from, popUp);
            return;
        }

        ApplyLocalDamage(amount, popUp);
    }

    private void ApplyLocalDamage(int amount, bool popUp)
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

        PlayDamageFeedback(popUp);
    }

    private void PlayDamageFeedback(bool popUp)
    {
        // 受击表现：向上弹一下 + 播 Hit 动画
        if (popUp && rb != null && hitPopSpeed > 0f)
            rb.linearVelocity = new Vector2(rb.linearVelocity.x, Mathf.Max(rb.linearVelocity.y, hitPopSpeed));

        if (playHitAnim && anim != null) anim.SetTrigger(HashHit);
        // 四个受击变体随机播放；第一个仍使用旧 PlayerHurt 枚举，避免破坏外部调用。
        SfxId hurtId;
        switch (Random.Range(0, 4))
        {
            case 1: hurtId = SfxId.PlayerHurt2; break;
            case 2: hurtId = SfxId.PlayerHurt3; break;
            case 3: hurtId = SfxId.PlayerHurt4; break;
            default: hurtId = SfxId.PlayerHurt; break;
        }
        GameAudio.PlaySfx(hurtId, 0.62f, 1f);
        CombatFeedback.NotifyPlayerDamaged();
    }

    /// <summary>
    /// 只由服务器调用：检查无敌帧、扣服务器的权威血量，并给房主自己的角色播受击表现。
    /// 对远端玩家的影子只改血量，动画/输入由 Owner 收到 NetworkPlayer.HealthAppliedRpc 后自己播。
    /// </summary>
    internal bool ServerApplyDamage(int amount, bool popUp)
    {
        if (IsDead || IsInvincible) return false;

        hp = Mathf.Max(0, hp - Mathf.Max(1, amount));
        invincibleUntil = Time.time + invincibleTime;

        if (hp <= 0)
        {
            hp = 0;
            if (IsLocalOwner) pc.Die();
        }
        else if (IsLocalOwner)
        {
            PlayDamageFeedback(popUp);
        }

        return true;
    }

    /// <summary>
    /// 服务器不经过无敌帧/华尔兹/复活甲直接写死：只给 C4 未撤离爆炸用。
    /// 客户端仍通过 HealthAppliedRpc 收到 died=true 后正常播放死亡表现。
    /// </summary>
    internal void ServerKillIgnoreSaves()
    {
        hp = 0;
        invincibleUntil = 0f;
        if (IsLocalOwner && pc != null)
            pc.Die();
    }

    /// <summary>服务器广播扣血结果后，每个客户端把自己这份血量镜像到新值；只有 Owner 播表现。</summary>
    internal void ReceiveServerHealth(int newHp, bool popUp, bool died)
    {
        hp = died ? 0 : Mathf.Clamp(newHp, 1, MaxHp);
        invincibleUntil = Time.time + invincibleTime;

        if (!IsLocalOwner) return;

        if (died)
        {
            hp = 0;
            pc.Die();
        }
        else
        {
            PlayDamageFeedback(popUp);
        }
    }

    /// <summary>服务器把全队从任务带回大厅时调用：所有人满血，房主自己的角色立刻恢复操作。</summary>
    internal void ServerReviveFull()
    {
        hp = Mathf.Max(1, MaxHp);
        invincibleUntil = Time.time + invincibleTime;

        if (IsLocalOwner)
            ReviveOwnerView();
    }

    /// <summary>客户端收到服务器的复活通知：更新镜像血量，Owner 自己复位输入和动画。</summary>
    internal void ClientReceiveServerRevive()
    {
        hp = Mathf.Max(1, MaxHp);
        invincibleUntil = Time.time + invincibleTime;

        if (IsLocalOwner)
            ReviveOwnerView();
    }

    /// <summary>服务器给生命药水回血：不复活、不清除无敌帧，只把权威血量加上去。</summary>
    internal int ServerHealBySupply(int amount)
    {
        if (IsDead) return hp;
        hp = Mathf.Min(MaxHp, hp + Mathf.Max(1, amount));
        return hp;
    }

    /// <summary>所有客户端同步服务器的药水回血结果；只有 Owner 需要继续做表现。</summary>
    internal void ClientReceiveSupplyHeal(int newHp)
    {
        hp = Mathf.Clamp(newHp, 1, MaxHp);
        if (IsLocalOwner && sr != null && !visualHiddenByIntro) sr.enabled = true;
    }

    /// <summary>服务器把被救起的队友恢复到指定比例的生命，并给一小段无敌。</summary>
    internal void ServerReviveWithHealth(int newHp, float invincibilitySeconds)
    {
        hp = Mathf.Clamp(newHp, 1, MaxHp);
        invincibleUntil = Time.time + Mathf.Max(0f, invincibilitySeconds);
        if (IsLocalOwner)
            ReviveOwnerView();
    }

    /// <summary>客户端收到救援成功：镜像血量，Owner 自己恢复输入/动画。</summary>
    internal void ClientReceiveRescuedRevive(int newHp, float invincibilitySeconds)
    {
        hp = Mathf.Clamp(newHp, 1, MaxHp);
        invincibleUntil = Time.time + Mathf.Max(0f, invincibilitySeconds);
        if (IsLocalOwner)
            ReviveOwnerView();
    }

    private void ReviveOwnerView()
    {
        if (sr != null && !visualHiddenByIntro) sr.enabled = true;
        if (pc != null) pc.Revive();
    }

    public void Heal(int amount)
    {
        if (IsRemoteNetworkProxy || IsDead) return;
        hp = Mathf.Min(MaxHp, hp + Mathf.Max(1, amount));
    }

    /// <summary>满血复活。复活后先给一段无敌时间，避免一睁眼就被怪贴脸打死。</summary>
    public void Revive()
    {
        if (IsRemoteNetworkProxy) return;
        hp = Mathf.Max(1, MaxHp);
        invincibleUntil = Time.time + invincibleTime;

        if (sr != null && !visualHiddenByIntro) sr.enabled = true;
        if (pc != null) pc.Revive();
    }

    /// <summary>
    /// 服务器/客户端收到最大生命升级时调用，两边都按“上限增加了多少就补多少血”同步。
    /// 只改上限和当前血；升级本身的判定/抽取由 NetworkPlayer 的服务器逻辑负责。
    /// </summary>
    internal void ApplyMaxHealthBonus(int bonus)
    {
        int oldMax = MaxHp;
        bonusMaxHealth = Mathf.Max(0, bonus);
        int newMax = MaxHp;

        if (hp > newMax)
        {
            hp = newMax;
        }
        else if (!IsDead && newMax > oldMax)
        {
            hp = Mathf.Min(newMax, hp + (newMax - oldMax));
        }
    }

    /// <summary>升级三选一的 2 秒无敌；服务器用它拦伤害，Owner 客户端用它播闪烁。</summary>
    internal void GrantTemporaryInvincibility(float seconds)
    {
        invincibleUntil = Mathf.Max(invincibleUntil, Time.time + Mathf.Max(0f, seconds));
    }

    /// <summary>
    /// 服务器“复活甲”触发：直接写入恢复后的生命并给一段无敌，不经过 Die()。
    /// 只有在服务器本地 Owner（房主自己）时才播受击表现；客机 Owner 由 ReviveArmorProcRpc 接管。
    /// </summary>
    internal void ServerSetHealthForUpgrade(int newHp, float invincibleSeconds, bool playFeedback)
    {
        hp = Mathf.Clamp(newHp, 1, MaxHp);
        invincibleUntil = Time.time + Mathf.Max(0f, invincibleSeconds);

        if (!IsLocalOwner) return;
        if (sr != null && !visualHiddenByIntro) sr.enabled = true;
        if (playFeedback) PlayDamageFeedback(false);
    }

    /// <summary>客户端收到服务器“复活甲已触发”：镜像生命/无敌，只有本地 Owner 播表现。</summary>
    internal void ClientReceiveUpgradeFatalSave(int newHp, float invincibleSeconds)
    {
        hp = Mathf.Clamp(newHp, 1, MaxHp);
        invincibleUntil = Time.time + Mathf.Max(0f, invincibleSeconds);

        if (!IsLocalOwner) return;
        if (sr != null && !visualHiddenByIntro) sr.enabled = true;
        PlayDamageFeedback(false);
    }

    /// <summary>华尔兹闪避反馈：不改血量，只由 Owner 播一个轻量音效提示。</summary>
    internal void PlayWaltzDodgeFeedback()
    {
        GameAudio.PlaySfx(SfxId.PlayerDash, 0.5f, 1.2f);
    }
}
