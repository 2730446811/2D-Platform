using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 货币 HUD（金币数量）。只做「数据 + 显示」两端：谁给了金币、金币能买什么，都不归它管。
///
/// 场景里那两个物体各管一段（Main → Canvas 下）：
///   Coin          金币图标，Image（16×16 的 Coin_0，Point 采样）← 脚本只在「进账」时让它弹一下
///   CoinQuantity  数字，TextMeshProUGUI ← 脚本只改 text 内容，默认格式就是纯数字
///
/// 怎么挂（推荐 A，和 PlayerHealthBar 一样）：
///   A. 挂在 Canvas 上：两个引用全部留空，脚本按「名字含 Coin 的 Image」「名字含 Quantity / Coin 的 TMP」自动找
///   B. 挂在 Coin 上：把 CoinQuantity 拖进 Value Text 字段（文字是兄弟节点，自动找找不到）
///
/// 两条边界（都是血条那边踩过的同一个坑）：
///   1. 文字的归属只看 Show Text，它是「谁说了算」，不是「显不显示」：
///        勾上 = 脚本接管：显示 Text Format 拼出来的数量，会盖掉 CoinQuantity 里的内容；
///        取消 = 脚本彻底放手：不写内容、不改透明度、不动组件开关、也不再缩放它。
///      字体、字号、颜色、对齐脚本从不碰，随时在 CoinQuantity 上改。
///   2. 显示值用指数缓动去追真实值（1 - exp(-k·dt)，和帧率无关），
///      不是为了好看，是为了让「加了多少」看得见：一次性跳变只能看到结果，滚动才读得出增量。
///
/// 别的脚本怎么给钱：
///   CoinUI.Add(1);                               // 捡到金币
///   if (CoinUI.Spend(50)) { ... }                // 商店扣钱，不够就返回 false
///   CoinUI.Instance.Changed += OnCoinsChanged;   // 想同步存档 / 刷新商店按钮
/// </summary>
[DisallowMultipleComponent]
public class CoinUI : MonoBehaviour
{
    // ───────────────────────────── ① 目标 ─────────────────────────────
    [Header("① 目标 Target")]
    [Tooltip("金币图标。留空 = 自动在同一个 Canvas 里找名字含 Coin 的 Image")]
    public Image icon;

    [Tooltip("显示数量的文字。留空 = 自动找名字含 Quantity / Coin 的 TMP 文本")]
    public TMP_Text valueText;

    // ───────────────────────────── ② 数值 ─────────────────────────────
    [Header("② 数值 Coins")]
    [Tooltip("开局金币数。运行中改它不会生效，用 Add / Spend / SetCoins")]
    [Min(0)] public int startCoins = 0;

    [Tooltip("格式：{0} = 当前金币。默认只显示数字；想要「金币 12」就写「金币 {0}」")]
    public string textFormat = "{0}";

    [Tooltip("数字滚动追上真实值的速度。8~15 有肉感；60 以上基本等于瞬间切换")]
    [Min(0.1f)] public float followSpeed = 12f;

    [Tooltip("「谁说了算」的开关：勾上 = 脚本写数量；取消 = 脚本彻底放手，CoinQuantity 里写什么就显示什么")]
    public bool showText = true;

    [Tooltip("金币为 0 时把图标和数字一起淡出（首次捡到再淡回来）。想一直显示就关掉")]
    public bool hideWhenZero = false;

    [Tooltip("超过这个数量开始缩写（1200 → 1.2k）。0 = 不缩写，永远显示完整数字")]
    [Min(0)] public int shortenFrom = 0;

    // ───────────────────────────── ③ 反馈 ─────────────────────────────
    [Header("③ 反馈 Feedback")]
    [Tooltip("进账时图标弹一下。扣钱不弹 —— 花钱不该有奖励感")]
    public bool popOnGain = true;

    [Tooltip("弹到多大。1.15~1.25 刚好，1.5 会像在抽筋")]
    [Range(1f, 1.5f)] public float popScale = 1.18f;

    [Tooltip("弹一下多久（秒）。0.15~0.2 干脆")]
    [Min(0.02f)] public float popTime = 0.18f;

    // ───────────────────────────── 公开数据 ─────────────────────────────
    /// <summary>当前金币。</summary>
    public int Coins => coins;

    /// <summary>金币变化时触发（参数是变化后的总数）。别处想同步存档、刷新商店按钮就挂这个。</summary>
    public event System.Action<int> Changed;

    /// <summary>场景里那份 HUD。没有 HUD 的场合（比如纯逻辑测试）静态接口会安全地什么都不做。</summary>
    public static CoinUI Instance { get; private set; }

    /// <summary>不持有引用也能读：CoinUI.TotalCoins</summary>
    public static int TotalCoins => Instance != null ? Instance.coins : 0;

    /// <summary>加金币（捡到、奖励）。数量 ≤ 0 直接忽略。</summary>
    public static void Add(int amount)
    {
        if (Instance != null) Instance.AddCoins(amount);
    }

    /// <summary>扣金币（买东西）。不够返回 false，什么都不改。</summary>
    public static bool Spend(int amount)
    {
        return Instance != null && Instance.TrySpend(amount);
    }

    // ───────────────────────────── 运行时状态 ─────────────────────────────
    private int coins;                // 真实值
    private float display;            // 屏幕上滚动的值，追着 coins 跑
    private float popK;               // 弹一下的进度：1 → 0
    private Vector3 iconBaseScale, textBaseScale;
    private float iconBaseAlpha, textBaseAlpha;

    private bool textOwned;           // 脚本当前是否在接管文字
    private string cachedText;        // 上次写给 TMP 的内容
    private int cachedDisplayCoins = int.MinValue;
    private string cachedTextFormat;
    private int cachedShortenFrom = int.MinValue;
    private string textBeforeOwn;     // 接管前你自己写的字，放手时还给你

    // ═════════════════════════════ 生命周期 ═════════════════════════════
    private void Awake()
    {
        if (Instance == null) Instance = this;
        else if (Instance != this)
            Debug.LogWarning("[CoinUI] 场景里有多个 CoinUI，静态接口只认第一个。多货币请各挂一份并用实例调用。", this);

        AutoFind();

        // 引用没接上时不能装没事：金币加了没人显示，比报错更难查
        if (icon == null)
            Debug.LogError($"[CoinUI] 找不到金币图标（Icon）。请把那个 Image 拖到 Icon 字段，" +
                           "或把组件挂到 Coin 上。金币数量照常累加，只是图标不会弹。", this);

        if (valueText == null && showText)
            Debug.LogError($"[CoinUI] 勾了 Show Text，但找不到显示数量的 TMP 文本（Value Text）。" +
                           "请把 CoinQuantity 拖进来，或取消 Show Text。", this);

        coins = Mathf.Max(0, startCoins);
        display = 0f;                 // 开局从 0 滚到 startCoins，一进游戏就能看出这套 UI 是活的

        if (icon != null)
        {
            iconBaseScale = icon.rectTransform.localScale;
            iconBaseAlpha = icon.color.a;
        }
        if (valueText != null)
        {
            textBaseScale = valueText.rectTransform.localScale;
            textBaseAlpha = valueText.alpha;
        }
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    private void Update()
    {
        // 滚动：指数缓动，手感和帧率无关；差得很小时直接对齐，免得永远差 0.03 收不住
        if (Mathf.Abs(display - coins) > 0.4f)
            display += (coins - display) * (1f - Mathf.Exp(-followSpeed * Time.unscaledDeltaTime));
        else
            display = coins;

        if (popK > 0f) popK = Mathf.Max(0f, popK - Time.unscaledDeltaTime / popTime);

        ApplyVisual();
    }

    // ═════════════════════════════ 对外动作 ═════════════════════════════
    /// <summary>加金币。负数走 TrySpend，这里只认正数。</summary>
    public void AddCoins(int amount)
    {
        if (amount <= 0) return;

        coins += amount;
        if (popOnGain) popK = 1f;

        Changed?.Invoke(coins);
    }

    /// <summary>扣金币。不够就原样返回 false，不会出现负数余额。</summary>
    public bool TrySpend(int amount)
    {
        if (amount <= 0) return true;
        if (coins < amount) return false;

        coins -= amount;
        Changed?.Invoke(coins);
        return true;
    }

    /// <summary>直接设定（读档、重置关卡、调试用）。</summary>
    public void SetCoins(int value, bool pop = false)
    {
        coins = Mathf.Max(0, value);
        if (pop && popOnGain) popK = 1f;

        Changed?.Invoke(coins);
    }

    [ContextMenu("测试：+10 金币")]
    private void DebugAddTen() => AddCoins(10);

    [ContextMenu("测试：-5 金币")]
    private void DebugSpendFive() => TrySpend(5);

    // ═════════════════════════════ 画面 ═════════════════════════════
    private void ApplyVisual()
    {
        // 弹一下：popK 从 1 衰减到 0，SmoothStep 让它先快后慢地收回去
        float s = popK > 0f ? 1f + (popScale - 1f) * Mathf.SmoothStep(0f, 1f, popK) : 1f;

        if (icon != null && popOnGain)
            icon.rectTransform.localScale = iconBaseScale * s;

        // 数字只在「脚本接管」时跟着弹；放手之后连缩放都不碰，外观完全归你
        if (valueText != null && popOnGain && showText)
            valueText.rectTransform.localScale = textBaseScale * s;

        // 0 就藏起来：只在勾了 hideWhenZero 时才动透明度，否则你设的 alpha 一帧都不会被改
        if (hideWhenZero)
        {
            float a = coins <= 0 ? 0f : 1f;
            if (icon != null)
            {
                Color c = icon.color;
                c.a = iconBaseAlpha * a;
                icon.color = c;
            }
            if (valueText != null) valueText.alpha = textBaseAlpha * a;
        }

        if (valueText != null)
        {
            if (showText) OwnText();
            else ReleaseText();
        }
    }

    /// <summary>
    /// 脚本接管文字：写 Text Format 拼出来的数量。
    /// 只有 Show Text 勾着才会走这里，取消勾选后 CoinQuantity 完全归你。
    /// </summary>
    private void OwnText()
    {
        if (!textOwned)
        {
            // 刚接管：先把你原本写的字记下来，放手时还给你
            textBeforeOwn = valueText.text;

            // 清缓存，保证下面一定重写一次，否则你在 CoinQuantity 里手改的字会被「缓存认为没变」留住，
            // 看起来就像开关失灵
            textOwned = true;
            cachedText = null;

            // Show Text 勾着 = 脚本要往这个 TMP 里写内容。
            // 组件被禁用的话写了也画不出来，但「打开组件」不该由脚本代劳 ——
            // 组件的勾选状态是你在用的显隐手段，脚本去改就变成它在替你做决定。
            if (!valueText.enabled)
                Debug.LogWarning($"[CoinUI] Show Text 勾着，但「{valueText.name}」的 TextMeshPro 组件是禁用状态，" +
                                 "数字写进去也看不见。请在 Hierarchy 里勾上它，或取消 Show Text 让这段文字归你自己管。", this);
        }

        if (string.IsNullOrEmpty(textFormat)) return;

        // 显示值、格式和缩写阈值都没变化时不用每帧重新格式化；滚动结束后不再产生字符串分配。
        int shownCoins = Mathf.RoundToInt(display);
        if (cachedText == null || shownCoins != cachedDisplayCoins ||
            textFormat != cachedTextFormat || shortenFrom != cachedShortenFrom)
        {
            cachedDisplayCoins = shownCoins;
            cachedTextFormat = textFormat;
            cachedShortenFrom = shortenFrom;
            string s = string.Format(textFormat, FormatCoins(shownCoins));

            // TMP 每改一次 text 就要重排整段文字，先比对，没变就不塞
            if (s != cachedText)
            {
                valueText.text = s;
                cachedText = s;
            }
        }
    }

    /// <summary>
    /// 脚本放手：不写内容、不改透明度、不动组件开关。
    /// 唯一补一下的是「屏幕上还是脚本写的那串数字」时，把它还原成你接管前写的字。
    /// </summary>
    private void ReleaseText()
    {
        if (!textOwned) return;

        if (valueText != null && !string.IsNullOrEmpty(textBeforeOwn) && valueText.text == cachedText)
            valueText.text = textBeforeOwn;

        textOwned = false;
        cachedText = null;
        cachedDisplayCoins = int.MinValue;
        cachedTextFormat = null;
        cachedShortenFrom = int.MinValue;
    }

    /// <summary>
    /// 数字缩写。只有 shortenFrom &gt; 0 且超过阈值才用，默认不缩 —— 像素游戏里 k/M 反而不好读。
    /// </summary>
    private string FormatCoins(int v)
    {
        if (shortenFrom > 0 && v >= shortenFrom)
        {
            if (v >= 1000000) return (v / 1000000f).ToString("0.#") + "M";
            if (v >= 1000) return (v / 1000f).ToString("0.#") + "k";
        }
        return v.ToString();
    }

    // ═════════════════════════════ 引用自动查找 ═════════════════════════════
    /// <summary>编辑器里挂上组件时自动补引用，省得手动拖。</summary>
    private void Reset()
    {
        AutoFind();
    }

    private void AutoFind()
    {
        Canvas canvas = GetComponentInParent<Canvas>();
        Transform root = canvas != null ? canvas.transform : transform;

        if (icon == null)
        {
            foreach (var img in root.GetComponentsInChildren<Image>(true))
            {
                if (img.name.IndexOf("Coin", System.StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    icon = img;
                    break;
                }
            }
        }

        if (valueText == null)
        {
            var texts = root.GetComponentsInChildren<TMP_Text>(true);

            // 先按名字找，避免抓成 HealthText
            foreach (var t in texts)
            {
                string n = t.name;
                if (n.IndexOf("Quantity", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("Coin", System.StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    valueText = t;
                    break;
                }
            }

            // 名字都不沾边时，整个 Canvas 只有一份文字才敢直接拿
            if (valueText == null && texts.Length == 1) valueText = texts[0];
        }

        if (icon == null || valueText == null)
            Debug.LogWarning($"[CoinUI] 引用没找全（icon={icon != null}, text={valueText != null}）。" +
                             "把 Coin 或 CoinQuantity 拖进 Inspector 对应栏即可。", this);
    }
}
