using System.Collections;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// 场景里的金币拾取物（CoinItem），挂到金币物体本身上，做成预制体到处摆。
///
/// 它跟 CoinUI 的分工，一句话：CoinItem 是「世界里的东西」，CoinUI 是「屏幕上那串数字」。
///   CoinItem → 玩家碰到 → CoinUI.Add(value) → HUD 数字滚动 + 图标弹一下
///   CoinItem 自己不存金币总数，所以场景里摆 200 个也不会各算各的，永远不会对不上。
///
/// 物理（Body Type、重力、质量、阻尼、约束、Simulated）全部归 Rigidbody2D 自己管，
/// 脚本一个字都不写。理由很直白：这些只在预制体里配一次、运行时永不改变，
/// 脚本再写一遍就是第二个真相源 —— 上一版「金币没有重力」正是这么来的：
/// 你在 Inspector 里勾成 Dynamic，脚本 Awake 里一句 bodyType = Kinematic 把它覆盖掉。
/// 现在脚本只做两件事：Awake 时校验一遍（不合格就报红并停用），以及磁吸期间临时切刚体。
///
/// 一枚金币要同时成立两件事，所以碰撞体天生得分两份工：
///   落地 = 必须是实体碰撞体（Is Trigger 不勾），否则会直接穿过地面掉进虚空
///   拾取 = 必须是 Is Trigger 的碰撞体，否则会变成一堵看不见的墙
///
/// 摆放方式有两种，走的是同一份预制体：
///   场景里手摆 = 直接拖进场景，Inspector 里改 value
///   代码里生成 = 调 CoinItem.Spawn(prefab, 位置, 初速)，怪物掉落 / 宝箱 / 打碎罐子都走这个
/// </summary>
[RequireComponent(typeof(Rigidbody2D))]
[DisallowMultipleComponent]
public class CoinItem : MonoBehaviour
{
    // ───────────────────────────── ① 拾取 ─────────────────────────────
    [Header("① 拾取 Pickup")]
    [Tooltip("捡一个加多少金币。做大金币、金条时改这个值，别的都不用动")]
    [Min(1)] public int value = 1;

    [Tooltip("只允许玩家拾取。关掉的话敌人、掉落物、任何带碰撞体的东西碰到都会捡走")]
    public bool onlyPlayer = true;

    [Tooltip("玩家死亡时不能拾取（尸体滑过去不该吃金币）")]
    public bool skipWhenPlayerDead = true;

    // ───────────────────────────── ② 磁吸 ─────────────────────────────
    [Header("② 磁吸 Magnet")]
    [Tooltip("靠近就自动飞向玩家。手感上比「必须踩准」友好得多，也是这类游戏的标准做法")]
    public bool magnet = true;

    [Tooltip("进入这个距离开始吸（世界单位，1 = 一格）")]
    [Min(0f)] public float magnetRadius = 1.6f;

    [Tooltip("吸附速度（单位/秒）。太快会像瞬移，8~20 比较自然")]
    [Min(0.1f)] public float magnetSpeed = 16f;

    [Tooltip("出现后多久才开始吸（秒）。手摆的金币填 0；从怪物身上撒出来的金币要留 0.3~0.6，" +
             "否则刚出生就被拽走，玩家只看到一闪，会以为「这只怪什么都不掉」")]
    [Min(0f)] public float magnetDelay = 0f;

    // ───────────────────────────── ③ 表现 ─────────────────────────────
    [Header("③ 表现 Feedback")]
    [Tooltip("拾取动画时长：向上飘 + 缩小 + 淡出。0.15~0.3 干脆")]
    [Min(0f)] public float pickupTime = 0.22f;

    [Tooltip("拾取时向上飘多远（单位）")]
    [Min(0f)] public float riseDistance = 0.7f;

    [Tooltip("动画结束时缩到原来的多少倍。0.2 左右就够了")]
    [Range(0f, 1f)] public float endScale = 0.25f;

    [Tooltip("拾取时淡出。Sprite 的材质要支持透明（Sprite-Default / Sprite-Lit 都支持）")]
    public bool fadeOut = true;

    [Tooltip("拾取音效，留空就不播")]
    public AudioClip pickupClip;

    [Range(0f, 1f)] public float clipVolume = 0.6f;

    // ───────────────────────────── ④ 复用 ─────────────────────────────
    [Header("④ 复用 Reuse")]
    [Tooltip("拾取后销毁。以后做对象池就关掉它，改成 SetActive(false) 复用，省 GC")]
    public bool destroyOnPickup = true;

    // ───────────────────────────── ⑤ 调试 ─────────────────────────────
    [Header("⑤ 调试 Debug")]
    [Tooltip("拾取时在 Console 打一行（数值、剩余总数），排查「碰了没反应」时打开")]
    public bool debugLog;

    // ───────────────────────────── 状态 ─────────────────────────────
    private bool picked;              // 已经捡过了，防止一帧内触发两次
    private bool magnetized;          // 正在被吸（此时刚体是 Kinematic，脚本在手动搬位置）
    private float magnetReadyTime;    // 早于这个时刻不吸（见 magnetDelay）
    private SpriteRenderer sr;
    private Collider2D[] cols;
    private Rigidbody2D rb;
    private PlayerController player;
    private Vector3 baseScale;
    private Color baseColor;
    private Coroutine animRoutine;

    // 磁吸前的刚体配置快照。吸完（或玩家跑掉）要按原样还回去，
    // 而不是「按某个开关重新算一遍」—— 那样就又把 Inspector 的配置覆盖掉了。
    private RigidbodyType2D bodyTypeBeforeMagnet;
    private float gravityBeforeMagnet;

    // ═════════════════════════════ 生命周期 ═════════════════════════════
    private void Awake()
    {
        sr = GetComponent<SpriteRenderer>();
        rb = GetComponent<Rigidbody2D>();

        baseScale = transform.localScale;
        baseColor = sr != null ? sr.color : Color.white;

        if (!ValidateSetup())
        {
            enabled = false;   // 配置不对就别跑了：半残状态比直接停下更难查
            return;
        }

        CapturePhysics();
    }

    private void OnEnable()
    {
        // 复用（对象池 / 反复开关）时回到初始状态，不然第二次出现会是缩小透明的残留
        picked = false;
        magnetized = false;
        magnetReadyTime = Time.time + Mathf.Max(0f, magnetDelay);
        transform.localScale = baseScale;
        if (sr != null) sr.color = baseColor;
        SetCollidersEnabled(true);
        animRoutine = null;

        CapturePhysics();   // 上次可能是被吸走的，重新记一次当前配置
    }

    /// <summary>
    /// 只检查、不修改。有一样不合格就报红并返回 false。
    /// 这里不做任何「自动帮你改成 Dynamic / 自动帮你补一个碰撞体」的事 ——
    /// 那样只会把预制体里的配置错误藏到运行期，复制一份预制体就原样复发。
    /// </summary>
    private bool ValidateSetup()
    {
        bool ok = true;

        if (rb == null)
        {
            Debug.LogError($"[CoinItem] 「{name}」没有 Rigidbody2D。金币要落地、要被磁吸，刚体是必需组件。", this);
            return false;
        }

        // Simulated 没勾时物理引擎完全不碰它：不受重力、Trigger 也不会回调。
        // 表现是「金币既不掉也不会被捡」，但在 Inspector 里看着一切正常。
        if (!rb.simulated)
        {
            Debug.LogError($"[CoinItem] 「{name}」的 Rigidbody2D 没勾 Simulated。物理和 Trigger 全部停摆，" +
                           "金币不会下落也捡不起来。请勾上。", this);
            ok = false;
        }

        cols = GetComponentsInChildren<Collider2D>(true);

        int solidCount = 0;
        bool hasPickup = false;

        foreach (var c in cols)
        {
            if (c == null) continue;
            if (c.isTrigger) hasPickup = true;
            else solidCount++;
        }

        if (!hasPickup)
        {
            Debug.LogError($"[CoinItem] 「{name}」没有 Is Trigger 的碰撞体。金币得有拾取圈，否则碰到也不会被捡走。", this);
            ok = false;
        }

        if (solidCount > 1)
        {
            Debug.LogError($"[CoinItem] 「{name}」有 {solidCount} 个非 Trigger 碰撞体，只应保留一个（落地用）。" +
                           "多出来的会挡住玩家走路，请在预制体里删掉或改成 Trigger。", this);
            ok = false;
        }

        bool dynamic = rb.bodyType == RigidbodyType2D.Dynamic;

        if (dynamic && solidCount == 0)
        {
            Debug.LogError($"[CoinItem] 「{name}」是 Dynamic 刚体，但没有非 Trigger 的碰撞体。" +
                           "只有 Trigger 的话金币会穿过地面一路掉进虚空。请加一个不勾 Is Trigger 的 BoxCollider2D（和精灵差不多大）。", this);
            ok = false;
        }

        if (!dynamic && solidCount > 0)
        {
            Debug.LogWarning($"[CoinItem] 「{name}」不是 Dynamic 刚体，但留着实体碰撞体。" +
                             "它确实不会掉，却仍会挡住玩家走路。", this);
        }

        return ok;
    }

    /// <summary>记下当前刚体配置，磁吸结束后按这个还原。只在 OnEnable / Awake 调。</summary>
    private void CapturePhysics()
    {
        if (rb == null) return;
        bodyTypeBeforeMagnet = rb.bodyType;
        gravityBeforeMagnet = rb.gravityScale;
    }

    /// <summary>
    /// 交给脚本搬位置前必须先把刚体降成 Kinematic。
    /// Dynamic 刚体会把你的 transform 写入当成「作弊」再拽回去，磁吸就会一抖一抖。
    /// 这是运行时状态切换，不是配置改写：吸完会原样还回去。
    /// </summary>
    private void GoKinematic()
    {
        if (rb == null) return;

        if (rb.bodyType == RigidbodyType2D.Kinematic)
        {
            rb.linearVelocity = Vector2.zero;
            return;
        }

        rb.bodyType = RigidbodyType2D.Kinematic;
        rb.gravityScale = 0f;
        rb.linearVelocity = Vector2.zero;
        rb.angularVelocity = 0f;
    }

    private void RestorePhysics()
    {
        if (rb == null) return;

        rb.bodyType = bodyTypeBeforeMagnet;
        rb.gravityScale = gravityBeforeMagnet;
    }

    // ═════════════════════════════ 拾取 ═════════════════════════════
    private void OnTriggerEnter2D(Collider2D other) => TryCollect(other);

    // 金币有实体碰撞体，玩家撞上来走的是 Collision 而不是 Trigger，两条路都要接
    private void OnCollisionEnter2D(Collision2D c) => TryCollect(c.collider);

    /// <summary>碰到的东西算不算「玩家」。只认 PlayerController，不靠 Tag 字符串，改名也不会失效。</summary>
    private PlayerController ResolvePlayer(Collider2D other)
    {
        if (other == null) return null;

        var pc = other.GetComponentInParent<PlayerController>();
        if (pc != null) return IsLocallyControlled(pc) ? pc : null;

        // 碰撞体挂在玩家的子物体上（比如武器、脚底触发器）时，靠 Tag 再找一次父级
        pc = other.CompareTag("Player") ? other.GetComponentInParent<PlayerController>() : null;
        return pc != null && IsLocallyControlled(pc) ? pc : null;
    }

    /// <summary>
    /// 联机金币只生成在击杀者自己的客户端里，但场景里仍有其他玩家的碰撞体/控制器。
    /// 磁吸和拾取都只认本地拥有的 NetworkPlayer，不能随便找一个远端 PlayerController 当磁铁。
    /// 单人模式没有 NetworkPlayer，退回原来的全局查找。
    /// </summary>
    private static bool IsLocallyControlled(PlayerController pc)
    {
        if (pc == null) return false;
        NetworkPlayer networkPlayer = pc.GetComponentInParent<NetworkPlayer>();
        return networkPlayer == null || !networkPlayer.IsSpawned || networkPlayer.IsOwner;
    }

    private static PlayerController FindLocalMagnetPlayer()
    {
        NetworkPlayer[] networkPlayers = FindObjectsByType<NetworkPlayer>(FindObjectsInactive.Exclude);
        if (networkPlayers.Length == 0)
            return FindAnyObjectByType<PlayerController>();

        for (int i = 0; i < networkPlayers.Length; i++)
        {
            NetworkPlayer np = networkPlayers[i];
            if (np != null && np.IsSpawned && np.IsOwner)
                return np.GetComponent<PlayerController>();
        }
        return null;
    }

    private void TryCollect(Collider2D other)
    {
        if (picked) return;

        if (onlyPlayer)
        {
            var pc = ResolvePlayer(other);
            if (pc == null) return;
            if (skipWhenPlayerDead && pc.IsDead) return;
        }

        Collect();
    }

    private void Update()
    {
        if (picked || !magnet) return;

        // 刚生成的那一下先让物理把它抛出去。没有这个等待，金币会在出生的同一帧被拽向玩家，
        // 位置和速度都由磁吸改写，撒币的效果就完全不成立。
        if (Time.time < magnetReadyTime) return;

        if (player == null) player = FindLocalMagnetPlayer();
        if (player == null) return;
        if (skipWhenPlayerDead && player.IsDead) return;

        float dist = Vector2.Distance(transform.position, player.transform.position);

        if (dist > magnetRadius)
        {
            // 吸到一半玩家跑掉了：把物理还给它，金币继续往下掉，别卡在半空
            if (magnetized)
            {
                magnetized = false;
                RestorePhysics();
            }
            return;
        }

        magnetized = true;
        GoKinematic();

        transform.position = Vector2.MoveTowards(
            transform.position, player.transform.position, magnetSpeed * Time.deltaTime);

        // 贴到身上就直接算捡到：碰撞体很小、或者玩家高速掠过时，OnTriggerEnter2D 可能漏掉
        if (dist <= 0.2f) Collect();
    }

    /// <summary>
    /// 真正拾取：加钱 + 播动画 + 收尾。
    /// 加钱走 CoinUI 的静态接口，HUD 不在场景里也不会报错（只是数字没人显示）。
    /// </summary>
    public void Collect()
    {
        if (picked) return;
        picked = true;
        magnetized = false;

        GoKinematic();                 // 下面的动画要直接写 transform

        // 先关碰撞体：一次拾取可能同时命中两个碰撞体，也会在动画期间继续触发
        SetCollidersEnabled(false);

        // 联机金币是每个人的私有货币，只在本地 Owner 的屏幕进入服务器账本。
        // 单机没有 NetworkManager，仍保留原来的 CoinUI 加钱路径。
        NetworkPlayer receiver = NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening
            && NetworkManager.Singleton.LocalClient != null
            && NetworkManager.Singleton.LocalClient.PlayerObject != null
                ? NetworkManager.Singleton.LocalClient.PlayerObject.GetComponent<NetworkPlayer>()
                : null;
        if (receiver != null && receiver.IsSpawned && receiver.IsOwner)
        {
            receiver.RequestAddCoins(value);
        }
        else
        {
            CoinUI.Add(value);
        }

        if (pickupClip != null)
            AudioSource.PlayClipAtPoint(pickupClip, transform.position, clipVolume);
        else
            GameAudio.PlaySfx(SfxId.CoinPickup, 0.62f, 1f);

        if (debugLog)
            Debug.Log($"[CoinItem] 拾取 {value}，当前总数 {CoinUI.TotalCoins}", this);

        if (animRoutine != null) StopCoroutine(animRoutine);
        animRoutine = StartCoroutine(CollectRoutine());
    }

    private IEnumerator CollectRoutine()
    {
        Vector3 start = transform.position;
        float t = 0f;

        while (t < pickupTime)
        {
            t += Time.deltaTime;
            float k = Mathf.Clamp01(t / pickupTime);

            // 先快后慢地往上飘，配合缩小，读起来像「被吸走了」
            transform.position = start + Vector3.up * (riseDistance * Mathf.SmoothStep(0f, 1f, k));
            transform.localScale = Vector3.Lerp(baseScale, baseScale * endScale, k);

            if (fadeOut && sr != null)
            {
                Color c = baseColor;
                c.a = baseColor.a * (1f - k);
                sr.color = c;
            }

            yield return null;
        }

        animRoutine = null;

        if (destroyOnPickup) Destroy(gameObject);
        else gameObject.SetActive(false);
    }

    private void SetCollidersEnabled(bool on)
    {
        if (cols == null) return;
        foreach (var c in cols)
            if (c != null) c.enabled = on;
    }

    // ═════════════════════════════ 生成 ═════════════════════════════
    /// <summary>
    /// 在指定位置生成一枚金币，并把初速交给刚体。怪物掉落、宝箱、打碎罐子都调这里，
    /// 不要各自 Instantiate 再摸 Rigidbody2D —— 那样每加一个来源就要抄一遍。
    ///
    /// 只写速度，不碰 Body Type / 重力 / 阻尼：这些留在预制体里配。
    /// 类型不对时刚体会忽略速度赋值，金币原地落下，这是预制体配置问题，不是这行代码的问题。
    /// </summary>
    public static CoinItem Spawn(CoinItem prefab, Vector2 position, Vector2 velocity)
    {
        if (prefab == null)
        {
            Debug.LogWarning("[CoinItem] Spawn 收到的预制体是空的，这次没有生成任何东西。");
            return null;
        }

        CoinItem coin = Instantiate(prefab, (Vector3)position, prefab.transform.rotation);

        if (coin.rb != null) coin.rb.linearVelocity = velocity;

        return coin;
    }

    // ═════════════════════════════ 编辑器辅助 ═════════════════════════════
    [ContextMenu("测试：直接拾取（不经过玩家）")]
    private void DebugCollect() => Collect();

    private void OnDrawGizmosSelected()
    {
        // 磁吸范围：黄圈。选中金币就能看出「走到哪里开始吸」
        if (magnet && magnetRadius > 0f)
        {
            Gizmos.color = new Color(1f, 0.85f, 0.2f, 0.9f);
            Gizmos.DrawWireSphere(transform.position, magnetRadius);
        }

        // 触发范围：绿框，和实际拾取判定一致（看得到形状就知道为什么「擦边没吸到」）
        Gizmos.color = new Color(0.3f, 1f, 0.4f, 0.9f);
        var list = GetComponentsInChildren<Collider2D>(true);
        foreach (var c in list)
        {
            if (c == null || !c.enabled) continue;
            Bounds b = c.bounds;
            Gizmos.DrawWireCube(b.center, b.size);
        }
    }
}
