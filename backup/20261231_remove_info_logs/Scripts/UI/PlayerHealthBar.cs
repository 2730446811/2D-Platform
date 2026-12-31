using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 玩家 HUD 血条。只做「读血量 → 画条」这一件事，不持有、也不修改任何血量。
/// 想扣血还是走 PlayerHealth.TakeDamage()，这里只是观众。
///
/// 场景里那三个物体各管一段（Main → Canvas 下）：
///   HealthBar    外框，Image Type = Simple，纯装饰，脚本完全不碰
///   Health       填充条，Image Type = Filled / Horizontal / Origin = Left ← 脚本改的是它的 Fill Amount
///   HealthText   左边那行字，TextMeshProUGUI ← 脚本只改 text 内容
///
/// 怎么挂（推荐 A）：
///   A. 挂在 Canvas 上：三个引用全部留空，脚本按「Type = Filled 的 Image」「第一个 TMP 文本」自动找
///   B. 挂在 Health 上：只把 HealthText 拖进 Value Text 字段（文字是它的兄弟节点，自动找找不到）
///   C. 想跟金币、技能条放一组：新建空物体 HealthGroup 塞到 Canvas 下当父级，脚本挂在它身上
///
/// 两条重要的边界（踩过坑）：
///   1. 文字的归属只看 Show Text 这个开关，它是「谁说了算」，不是「显不显示」：
///        勾上   = 脚本接管：显示 Text Format 拼出来的血量，会盖掉 HealthText 里的内容；
///        取消   = 脚本彻底放手：不写内容、不改透明度、不动组件开关，HealthText 里写什么就显示什么。
///      字体、字号、颜色、对齐这些脚本从不碰，随时在 HealthText 上改。
///      把 Text Format 清空也能达到「放手」的效果，但开关更容易一眼看出当前是谁在管。
///   2. 受击抖动抖的是「整个血条组」（外框 + 条 + 文字一起动），不是只抖红条。
///      只抖红条会看起来像条子在框里错位了。
///
/// 为什么显示值要「慢慢追」而不是直接赋 fillAmount：
///   直接赋值是一次性跳变，玩家只看到「少了」，读不出「少了多少」。
///   让显示值用指数缓动去追真实值，掉血时能看见血条「唰」地退一截 —— 这是最便宜也最有效的打击反馈。
///   缓动写成 1 - exp(-k·dt) 而不是 Lerp(a, b, 0.1f)，是为了让手感和帧率无关：改帧率不用重调参数。
/// </summary>
[DisallowMultipleComponent]
public class PlayerHealthBar : MonoBehaviour
{
    // ───────────────────────────── ① 目标 ─────────────────────────────
    [Header("① 目标 Target")]
    [Tooltip("血量数据源。留空 = 运行时按 Tag = Player 自动找 PlayerHealth；找不到会警告一次，找到就接上")]
    public PlayerHealth player;

    [Tooltip("真正被改 Fill Amount 的那个 Image。留空 = 自动在子物体里找 Type = Filled 的 Image（就是场景里的 Health）")]
    public Image fillImage;

    [Tooltip("显示「100/100」的文字。留空 = 自动找子物体里第一个 TextMeshProUGUI（就是场景里的 HealthText）")]
    public TMP_Text valueText;

    // ───────────────────────────── ② 显示 ─────────────────────────────
    [Header("② 显示 Display")]
    [Tooltip("显示值追赶真实值的速度。15~25 有肉感；100 以上基本等于瞬间切换")]
    [Min(0.1f)] public float followSpeed = 18f;

    [Tooltip("血条主色。勾了 Use Gradient 之后这个值会被忽略")]
    public Color barColor = new Color(0.86f, 0.20f, 0.22f, 1f);

    [Tooltip("按血量自动变色：满血 = Full Color，空血 = Empty Color，中间线性过渡")]
    public bool useGradient;

    [Tooltip("满血时的颜色")]
    public Color fullColor = new Color(0.32f, 0.82f, 0.38f, 1f);

    [Tooltip("空血时的颜色")]
    public Color emptyColor = new Color(0.92f, 0.22f, 0.22f, 1f);

    // ───────────────────────────── ③ 受击 ─────────────────────────────
    [Header("③ 受击 Hurt")]
    [Tooltip("扣血时整条闪一下白，是「我确实被打到了」最直接的提示")]
    public bool damageFlash = true;

    public Color flashColor = Color.white;

    [Tooltip("白闪持续多久（秒）。0.06~0.1 最干脆，超过 0.2 会糊成一片")]
    [Min(0.01f)] public float flashTime = 0.08f;

    [Tooltip("受击时整个血条框抖一下（外框、红条、文字一起抖）")]
    public bool shakeOnHit = true;

    [Tooltip("抖动幅度（像素）。像素风 3~6 最舒服，超过 10 会看出「整块 UI 在飞」")]
    [Min(0f)] public float shakeAmount = 5f;

    [Tooltip("抖多久（秒）。0.12~0.2 干脆，0.4 以上像地震")]
    [Min(0.01f)] public float shakeTime = 0.16f;

    [Tooltip("只抖这一个物体。留空 = 自动把和血条同级的 UI（外框 + 文字）一起抖。\n" +
             "以后 Canvas 下塞了金币、技能条之类的东西，记得把血条三个物体放进一个空物体（比如 HealthGroup），再把那个空物体拖进来")]
    public RectTransform shakeRoot;

    [Tooltip("残血时血条明暗呼吸，提醒玩家快死了")]
    public bool lowHpPulse = true;

    [Tooltip("血量低于这个比例算残血，开始呼吸")]
    [Range(0f, 1f)] public float lowRatio = 0.3f;

    [Tooltip("每秒呼吸几次。2~3 比较急，6 会闪得心慌")]
    [Min(0.1f)] public float pulsePerSecond = 2.5f;

    [Tooltip("呼吸时往白色靠多少。0.35 已经很明显，1 = 彻底闪成白的")]
    [Range(0f, 1f)] public float pulseAmount = 0.35f;

    // ───────────────────────────── ④ 血滴 ─────────────────────────────
    [Header("④ 掉血血滴 Blood Drops")]
    [Tooltip("掉血时从血条末端往下掉血滴。血滴使用预先做好的预制体对象池复用，不在运行时造 UI 或贴图")]
    public bool spawnBlood = true;

    [Tooltip("血滴预制体（带 Image 的真实 UI 预制体）；留空时不会生成血滴并有警告")]
    public Image bloodDropPrefab;

    [Tooltip("对象池预生成数量；同屏最多同时存在这么多滴")]
    [Min(1)] public int bloodPoolSize = 16;

    [Tooltip("一次掉血掉几滴")]
    [Range(0, 20)] public int bloodPerHit = 6;

    [Tooltip("血滴颜色。偏暗的红最像血，纯鲜红会像颜料")]
    public Color bloodColor = new Color(0.72f, 0.06f, 0.12f, 1f);

    [Tooltip("血滴尺寸（宽, 高），单位像素")]
    public Vector2 bloodSize = new Vector2(4f, 10f);

    [Tooltip("向下初速度范围（像素/秒）")]
    public Vector2 bloodSpeed = new Vector2(120f, 260f);

    [Tooltip("重力（像素/秒²）。越大掉得越快、飞得越近")]
    public float bloodGravity = 1400f;

    [Tooltip("每滴血存活多久（秒）")]
    public Vector2 bloodLife = new Vector2(0.35f, 0.7f);

    // ───────────────────────────── ⑤ 文本 ─────────────────────────────
    [Header("⑤ 文本 Text")]
    [Tooltip("文字由谁说了算：\n" +
             "勾上  = 脚本接管，显示下面的 Text Format 拼出来的血量（会盖掉 HealthText 里的内容）；\n" +
             "取消  = 脚本彻底不碰文字（不写内容、不改透明度、不动组件开关），HealthText 里写什么就显示什么")]
    public bool showText = true;

    [Tooltip("格式：{0} = 当前血量，{1} = 最大血量。场景里 maxHp = 100，这个框宽 173，写 {0}/{1} 刚好。\n" +
             "清空 = 脚本完全不碰文字，HealthText 里写什么就显示什么")]
    public string textFormat = "{0}/{1}";

    [Tooltip("满血时把文字藏起来、挨打了才出现？很多游戏这么做，画面干净")]
    public bool hideTextWhenFull;

    // ───────────────────────────── ⑥ 死亡 ─────────────────────────────
    [Header("⑥ 死亡 Death")]
    [Tooltip("勾上 = 玩家死了就把填充条藏掉（外框还在）。不勾 = 一直显示 0/100，复活后自动回满")]
    public bool hideOnDeath;

    // ───────────────────────────── ⑦ 调试 ─────────────────────────────
    [Header("⑦ 调试 Debug（仅编辑器生效）")]
    [Tooltip("拖这个条就能预览不同血量下的颜色和文字，不用真进游戏挨打")]
    [Range(0f, 1f)] public float previewRatio = 1f;

    // ═════════════════════════════ 运行时 ═════════════════════════════
    private float shown = 1f;         // 显示值（0~1），慢慢追 target
    private float target = 1f;        // 真实血量比例
    private float flash;              // 1 = 刚闪，0 = 闪完了
    private int lastHp = -1;
    private bool ready;               // 有没有完成首次对齐（首次不给缓动，否则开局血条会从满往回退）
    private float nextPlayerSearch;
    private bool warnedNoPlayer;      // 「找不到玩家」只提醒一次，别每半秒刷一行
    private bool hadPlayer;           // 曾经绑定过玩家；退出 Play 时引用被销毁，不再报“找不到玩家”
    private string cachedText;
    private int cachedTextHp = int.MinValue;
    private int cachedTextMaxHp = int.MinValue;
    private string cachedTextFormat;
    private bool textOwned;           // 脚本当前是否在接管文字（用来检测「刚放手 / 刚接管」的那一帧）
    private string textBeforeOwn;     // 接管之前 HealthText 里原本写的内容，放手时还给你

    // 抖动
    private readonly List<RectTransform> shakeTargets = new List<RectTransform>(4);
    private readonly List<Vector2> shakeBase = new List<Vector2>(4);
    private float shakeLeft;
    private float shakeTick;
    private Vector2 shakeOffset;

    // 血滴对象池
    private class Drop
    {
        public GameObject go;
        public RectTransform rt;
        public Image img;
        public Vector2 pos;      // 父级坐标系里的位置
        public Vector2 vel;
        public float age;
        public float life;
    }

    private readonly List<Drop> drops = new List<Drop>(16);
    private readonly List<Drop> bloodPool = new List<Drop>(16);
    private bool bloodPrefabWarned;

    // ═════════════════════════════ 生命周期 ═════════════════════════════
    private void Awake()
    {
        ResolveRefs();
        hadPlayer = player != null;
        FixFillType();

        // 引用没接上不能装没事：血条永远不动，比报错难查得多
        if (fillImage == null)
            Debug.LogError($"[PlayerHealthBar] 找不到填充条（Fill Image）。请把那个 Filled 的 Image 拖进 Fill Image 字段，" +
                           "否则血条不会跟着血量动。", this);

        if (valueText == null && showText)
            Debug.LogError($"[PlayerHealthBar] 勾了 Show Text，但找不到血量文字（Value Text）。" +
                           "请把 HealthText 拖进来，或取消 Show Text。", this);

        // 组件开关统一交给 OwnText 处理：Show Text 关掉就说明文字归你管，
        // 你手动关掉 TextMeshPro 组件来藏文字是有效的，脚本不会偷偷给你打开。
        CollectShakeTargets();
        BuildBloodPool();
    }

    private void Update()
    {
        float dt = Time.deltaTime;

        // 先更新独立效果：即使玩家还没生成，残留的血滴也得继续掉完
        UpdateDrops(dt);
        UpdateShake(dt);

        if (player == null) TryFindPlayer();
        if (player == null || fillImage == null) return;   // 还没玩家 / 还没引用 → 上面 Awake 已经报过错，这里只管等

        target = player.MaxHp > 0 ? Mathf.Clamp01((float)player.CurrentHp / player.MaxHp) : 0f;

        if (!ready)
        {
            shown = target;      // 第一次直接对齐，避免开局看到血条自己往回缩一下
            ready = true;
            lastHp = player.CurrentHp;
        }

        // 只有掉血才闪 / 抖 / 掉血滴；回血不触发，不然吃个药整条血条亮一下，看着像挨打
        if (player.CurrentHp < lastHp) OnDamaged(lastHp - player.CurrentHp);
        lastHp = player.CurrentHp;

        shown = Mathf.Lerp(shown, target, 1f - Mathf.Exp(-followSpeed * dt));
        if (Mathf.Abs(shown - target) < 0.0005f) shown = target;   // 收敛后直接吸附，避免永远差一点点

        flash = Mathf.Max(0f, flash - dt / Mathf.Max(0.01f, flashTime));

        ApplyVisual(shown, flash, player.CurrentHp, player.MaxHp, player.IsDead);
    }

    private void OnDestroy()
    {
        // 对象池血滴挂在血条的父级下，不是本物体的子物体，退出场景时统一回收
        drops.Clear();
        for (int i = 0; i < bloodPool.Count; i++)
            if (bloodPool[i].go != null) Destroy(bloodPool[i].go);
        bloodPool.Clear();
    }

    /// <summary>
    /// 联机时由本地 Owner 的 NetworkPlayer 调用，强制把血条指向自己的 PlayerHealth。
    /// 默认的 Tag=Player 查找在多人场景里可能先找到别人，不能靠它决定“我的血条”。
    /// </summary>
    public void Bind(PlayerHealth target)
    {
        if (target == null) return;

        player = target;
        hadPlayer = true;
        ready = false;
        lastHp = target.CurrentHp;
        if (fillImage == null) fillImage = FindFillImage();
        if (valueText == null) valueText = GetComponentInChildren<TMP_Text>(true);
    }

    // ═════════════════════════════ 掉血瞬间 ═════════════════════════════
    private void OnDamaged(int lost)
    {
        if (damageFlash) flash = 1f;
        if (shakeOnHit) StartShake();
        if (spawnBlood) SpawnBlood(bloodPerHit);
    }

    // ═════════════════════════════ 绘制 ═════════════════════════════
    private void ApplyVisual(float ratio, float flashK, int hp, int maxHp, bool dead)
    {
        if (fillImage != null)
        {
            fillImage.fillAmount = ratio;

            Color c = BaseColor(ratio);

            // 残血呼吸：往白色靠一点再退回来，明暗起伏就是在喊「快死了」
            // 只在运行时算 —— 编辑器里预览颜色不该跟着时间上下跳，不然调色时看不准
            if (lowHpPulse && Application.isPlaying && !dead && ratio > 0f && ratio <= lowRatio)
            {
                float s = 0.5f + 0.5f * Mathf.Sin(Time.time * pulsePerSecond * Mathf.PI * 2f);
                c = Color.Lerp(c, Color.white, s * pulseAmount);
            }

            if (flashK > 0f) c = Color.Lerp(c, flashColor, flashK);

            // 死亡隐藏用 alpha 而不是 enabled：enabled 会被写进场景，容易跟你手动设置打架
            if (hideOnDeath && dead) c.a = 0f;
            fillImage.color = c;
        }

        if (valueText != null)
        {
            if (showText) OwnText(hp, maxHp, dead);
            else ReleaseText();
        }
    }

    /// <summary>
    /// 脚本接管文字：写 Text Format 拼出来的内容 + 按需控制透明度。
    /// 只有 Show Text 勾着的时候才会走这里，取消勾选后 HealthText 完全归你。
    /// </summary>
    private void OwnText(int hp, int maxHp, bool dead)
    {
        if (!textOwned)
        {
            // 刚接管：先把你原本写的字记下来，放手时还给你
            textBeforeOwn = valueText.text;

            // 清掉缓存，保证下面一定把 Text Format 的内容重新写进去，
            // 否则你在 HealthText 里手改的字会一直被「缓存认为没变」给留着，看起来像开关失灵
            textOwned = true;
            cachedText = null;

            // Show Text 勾着 = 脚本要往这个 TMP 里写内容。
            // 组件被禁用的话写了也画不出来，但「打开组件」不该由脚本代劳 ——
            // 勾选状态是你在用的显隐手段（比如做受击时文字闪一下），脚本去改就是抢你的控制权。
            if (!valueText.enabled)
                Debug.LogWarning($"[PlayerHealthBar] Show Text 勾着，但「{valueText.name}」的 TextMeshPro 组件是禁用状态，" +
                                 "血量文字写进去也看不见。请在 Hierarchy 里勾上它，或取消 Show Text 让这段文字归你自己管。", this);
        }

        bool show = !(hideTextWhenFull && hp >= maxHp) && !(hideOnDeath && dead);

        // 隐显只动 alpha，绝不碰 enabled —— 那会把你在 Inspector 里的勾选状态改掉
        if (Application.isPlaying) valueText.alpha = show ? 1f : 0f;

        if (!show || string.IsNullOrEmpty(textFormat)) return;

        // 血量、上限和格式都没变化时不用每帧重新格式化字符串，只有变化才生成新文本。
        if (cachedText == null || hp != cachedTextHp || maxHp != cachedTextMaxHp || textFormat != cachedTextFormat)
        {
            cachedTextHp = hp;
            cachedTextMaxHp = maxHp;
            cachedTextFormat = textFormat;
            string s = string.Format(textFormat, hp, maxHp);
            // TMP 每改一次 text 就要重排一次整段文字，所以先比一下，没变就不塞
            if (s != cachedText)
            {
                valueText.text = s;
                cachedText = s;
            }
        }
    }

    /// <summary>
    /// 脚本放手：一帧之后什么都不做，HealthText 回到「自己说了算」的状态。
    /// 唯一要补一下的是透明度 —— 之前被脚本压成 0 的话，不还回去文字会永远看不见。
    /// </summary>
    private void ReleaseText()
    {
        if (!textOwned) return;

        // 屏幕上现在这串字如果还是脚本最后写的那串（说明你没手改过），
        // 就把接管前的内容还原回去 —— 关掉开关马上看到自己原来写的字，而不是残留的「100/100」
        if (valueText != null && !string.IsNullOrEmpty(textBeforeOwn) && valueText.text == cachedText)
            valueText.text = textBeforeOwn;

        textOwned = false;
        cachedText = null;
        cachedTextHp = int.MinValue;
        cachedTextMaxHp = int.MinValue;
        cachedTextFormat = null;

        if (Application.isPlaying) valueText.alpha = 1f;
    }

    private Color BaseColor(float ratio)
    {
        if (!useGradient) return barColor;
        return Color.Lerp(emptyColor, fullColor, Mathf.Clamp01(ratio));
    }

    // ═════════════════════════════ 受击抖动 ═════════════════════════════
    /// <summary>
    /// 收集「要一起抖」的物体。血条结构有两种，这里都要能应付：
    ///   A. 三个平行兄弟（外框 / 填充 / 文字直接挂在 Canvas 下）→ 打包抖所有同级；
    ///   B. 填充条和文字收在外框里（Canvas → HealthBar → …）→ 只抖外框一个，
    ///      子级本来就会跟着父级位移，再各自抖一遍等于抖两次，幅度翻倍还会错位。
    /// </summary>
    private void CollectShakeTargets()
    {
        shakeTargets.Clear();
        shakeBase.Clear();

        if (shakeRoot != null)
        {
            shakeTargets.Add(shakeRoot);
            shakeBase.Add(shakeRoot.anchoredPosition);
            return;
        }

        if (fillImage == null) return;

        Transform parent = fillImage.transform.parent;
        if (parent == null)
        {
            shakeTargets.Add(fillImage.rectTransform);
            shakeBase.Add(fillImage.rectTransform.anchoredPosition);
            return;
        }

        // 先看填充条外面有没有套外框：往上爬到 Canvas 的直接子级
        Transform canvasT = fillImage.canvas != null ? fillImage.canvas.transform : null;
        Transform top = fillImage.transform;
        if (canvasT != null)
        {
            while (top.parent != null && top.parent != canvasT) top = top.parent;
        }

        // 有外框就只抖它一个，子级（填充条、文字）跟着父级走
        if (top != fillImage.transform)
        {
            var rootRt = top as RectTransform;
            if (rootRt != null)
            {
                shakeTargets.Add(rootRt);
                shakeBase.Add(rootRt.anchoredPosition);
            }
            return;
        }

        for (int i = 0; i < parent.childCount; i++)
        {
            var rt = parent.GetChild(i) as RectTransform;
            if (rt == null) continue;
            shakeTargets.Add(rt);
            shakeBase.Add(rt.anchoredPosition);
        }
    }

    private void StartShake()
    {
        if (shakeTargets.Count == 0) CollectShakeTargets();
        if (shakeTargets.Count == 0) return;

        CaptureShakeBase();   // 布局可能被改过（改了分辨率、调了锚点），每次抖之前重新记一次基准位置
        shakeLeft = shakeTime;
        shakeTick = 0f;
    }

    private void CaptureShakeBase()
    {
        for (int i = 0; i < shakeTargets.Count; i++)
        {
            RectTransform rt = shakeTargets[i];
            if (rt != null) shakeBase[i] = rt.anchoredPosition;
        }
    }

    private void UpdateShake(float dt)
    {
        if (shakeLeft <= 0f || shakeTargets.Count == 0) return;

        shakeLeft -= dt;
        shakeTick -= dt;

        // 每 1/40 秒换一次偏移，而不是每帧换：位置取整 + 定格感，像素风才不会抖成一片糊
        if (shakeTick <= 0f)
        {
            shakeTick = 1f / 40f;
            float amp = shakeAmount * Mathf.Clamp01(shakeLeft / Mathf.Max(0.01f, shakeTime));
            shakeOffset = new Vector2(Mathf.Round(Random.Range(-amp, amp)),
                                      Mathf.Round(Random.Range(-amp, amp)));
        }

        for (int i = 0; i < shakeTargets.Count; i++)
        {
            RectTransform rt = shakeTargets[i];
            if (rt == null) continue;
            rt.anchoredPosition = shakeBase[i] + shakeOffset;
        }

        if (shakeLeft <= 0f) StopShake();
    }

    private void StopShake()
    {
        for (int i = 0; i < shakeTargets.Count; i++)
        {
            RectTransform rt = shakeTargets[i];
            if (rt != null) rt.anchoredPosition = shakeBase[i];
        }

        shakeOffset = Vector2.zero;
        shakeLeft = 0f;
    }

    // ═════════════════════════════ 血滴 ═════════════════════════════
    private void BuildBloodPool()
    {
        if (!spawnBlood || bloodPool.Count > 0) return;
        if (bloodDropPrefab == null || fillImage == null) return;

        Transform parent = fillImage.transform.parent;
        if (parent == null) return;

        int count = Mathf.Max(1, bloodPoolSize);
        for (int i = 0; i < count; i++)
        {
            Image img = Instantiate(bloodDropPrefab, parent);
            if (img == null) continue;

            img.raycastTarget = false;
            Drop d = new Drop
            {
                go = img.gameObject,
                rt = img.rectTransform,
                img = img
            };
            d.go.SetActive(false);
            bloodPool.Add(d);
        }
    }

    private Drop TakePooledDrop()
    {
        for (int i = 0; i < bloodPool.Count; i++)
        {
            Drop d = bloodPool[i];
            if (d != null && d.go != null && !d.go.activeSelf) return d;
        }
        return null;
    }

    private void SpawnBlood(int count)
    {
        if (!spawnBlood || count <= 0) return;
        if (fillImage == null) return;

        BuildBloodPool();
        if (bloodPool.Count == 0)
        {
            if (bloodDropPrefab == null && !bloodPrefabWarned)
            {
                bloodPrefabWarned = true;
                Debug.LogWarning("[PlayerHealthBar] 勾了 Spawn Blood，但 Blood Drop Prefab 没有绑定；不会在运行时生成血滴。", this);
            }
            return;
        }

        Rect r = fillImage.rectTransform.rect;                               // 填充条的本地矩形
        float endX = r.xMin + r.width * Mathf.Clamp01(fillImage.fillAmount); // 当前血量的末端（本地 x）

        for (int i = 0; i < count; i++)
        {
            Drop d = TakePooledDrop();
            if (d == null) break;   // 池子全在用就跳过本次多余血滴，保持固定池大小

            d.rt.SetParent(fillImage.transform.parent, false);
            d.rt.SetAsLastSibling();     // 压在最上面，别被外框挡住
            d.rt.anchorMin = d.rt.anchorMax = new Vector2(0.5f, 0.5f);   // 跟填充条同一套锚点，位置才好算
            d.img.color = bloodColor;
            d.rt.sizeDelta = new Vector2(bloodSize.x * Random.Range(0.7f, 1.2f),
                                       bloodSize.y * Random.Range(0.7f, 1.3f));

            // 在血条末端随机取一点当出生位置；TransformPoint 会自动处理父级坐标和 Canvas 缩放
            float y = Random.Range(r.yMin + r.height * 0.2f, r.yMax - r.height * 0.2f);
            d.rt.position = fillImage.rectTransform.TransformPoint(new Vector3(endX, y, 0f));
            d.rt.localScale = Vector3.one;

            d.pos = d.rt.anchoredPosition;
            d.vel = new Vector2(Random.Range(-40f, 70f), -Random.Range(bloodSpeed.x, bloodSpeed.y));
            d.age = 0f;
            d.life = Random.Range(bloodLife.x, bloodLife.y);
            d.go.SetActive(true);
            drops.Add(d);
        }
    }

    private void UpdateDrops(float dt)
    {
        if (drops.Count == 0) return;

        for (int i = drops.Count - 1; i >= 0; i--)
        {
            Drop d = drops[i];

            if (d.rt == null || d.go == null)
            {
                drops.RemoveAt(i);
                continue;
            }

            d.age += dt;
            if (d.age >= d.life)
            {
                d.go.SetActive(false);
                d.rt.anchoredPosition = Vector2.zero;
                d.rt.localScale = Vector3.one;
                drops.RemoveAt(i);
                continue;
            }

            d.vel.y -= bloodGravity * dt;
            d.pos += d.vel * dt;
            d.rt.anchoredPosition = new Vector2(Mathf.Round(d.pos.x), Mathf.Round(d.pos.y));   // 取整 = 像素风不糊

            float k = d.age / d.life;
            d.rt.localScale = Vector3.one * Mathf.Lerp(1f, 0.2f, k);

            Color c = bloodColor;
            c.a = 1f - k;
            d.img.color = c;
        }
    }

    // ═════════════════════════════ 查找引用 ═════════════════════════════
    private void ResolveRefs()
    {
        if (player == null)
        {
            GameObject go = GameObject.FindGameObjectWithTag("Player");
            if (go != null) player = go.GetComponent<PlayerHealth>();
        }

        if (fillImage == null) fillImage = FindFillImage();
        if (valueText == null) valueText = GetComponentInChildren<TMP_Text>(true);
    }

    /// <summary>
    /// 找填充条：优先认 Type = Filled 的 Image —— 外框是 Simple、只有血条本体是 Filled，
    /// 这个判据比按名字找稳（改个名就失效了）。
    /// </summary>
    private Image FindFillImage()
    {
        Image first = null;
        var images = GetComponentsInChildren<Image>(true);

        for (int i = 0; i < images.Length; i++)
        {
            if (first == null) first = images[i];
            if (images[i].type == Image.Type.Filled) return images[i];
        }

        return first;   // 一个 Filled 都没有也先退回第一个，交给 FixFillType 报错指路（不替你改 Type）
    }

    private void TryFindPlayer()
    {
        // 玩家可能是延迟生成的，但也没必要每帧 Find。半秒试一次足够，开销可以忽略
        if (Time.unscaledTime < nextPlayerSearch) return;
        nextPlayerSearch = Time.unscaledTime + 0.5f;

        GameObject go = GameObject.FindGameObjectWithTag("Player");
        if (go != null)
        {
            player = go.GetComponent<PlayerHealth>();
            if (player == null)
                Debug.LogError($"[PlayerHealthBar] Tag = Player 的物体「{go.name}」上没有 PlayerHealth 组件，血量条永远读不到数据。", this);
            else
                hadPlayer = true;
            return;
        }

        // 只提醒一次，不刷屏。找不到玩家要么是延迟生成、要么就是真没放玩家
        // 联机时由 NetworkPlayer 在场景加载回调里绑定本地玩家的 PlayerHealth；
        // 它可能比 UI 的第一次 Update 晚一帧。给两秒宽限，避免刚进场景就刷一条假警告。
        if (!warnedNoPlayer && !hadPlayer && Time.timeSinceLevelLoad >= 2f)
        {
            warnedNoPlayer = true;
            Debug.LogWarning("[PlayerHealthBar] 场景里暂时找不到 Tag = Player 的物体，血量条先空着。持续半秒一次地找，找到就接上。", this);
        }
    }

    /// <summary>
    /// Image 不是 Filled 的话 fillAmount 完全不生效，血条会一直满着 —— 这是硬性要求，不是建议。
    /// 但「Type / FillMethod / Origin」属于 UI 资源的配置，脚本去改等于把你在 Inspector 里看到的假象当真，
    /// 下次打开预制体又会变回去。所以只报错、指路，不动它。
    /// </summary>
    private void FixFillType()
    {
        if (fillImage == null || fillImage.type == Image.Type.Filled) return;

        Debug.LogError($"[PlayerHealthBar] 「{fillImage.name}」的 Image Type 不是 Filled，fillAmount 不会生效，血条会一直满着。" +
                       "请在 Inspector 里改成 Type = Filled / Fill Method = Horizontal / Fill Origin = Left。" +
                       "如果这块 Image 其实不是血条本体，请把 Fill Image 字段指向正确的那个。", this);
    }

    // ═════════════════════════════ 编辑器 ═════════════════════════════
    // 一挂上去就自动补引用，省得三个字段一个个拖
    private void Reset()
    {
        player = null;
        fillImage = null;
        valueText = null;
        ResolveRefs();
        CollectShakeTargets();

        previewRatio = 1f;
        int maxHp = player != null ? Mathf.Max(1, player.maxHp) : 5;
        ApplyVisual(1f, 0f, maxHp, maxHp, false);
    }

    // 改右侧数值时直接在 Scene/Game 视图里看到效果，不用反复进 Play 模式
    private void OnValidate()
    {
        if (Application.isPlaying || !isActiveAndEnabled) return;
        if (fillImage == null && valueText == null) return;   // 还没引用就别在编辑器里乱找

        int maxHp = player != null ? Mathf.Max(1, player.maxHp) : 5;
        ApplyVisual(Mathf.Clamp01(previewRatio), 0f, Mathf.RoundToInt(previewRatio * maxHp), maxHp, false);
    }
}
