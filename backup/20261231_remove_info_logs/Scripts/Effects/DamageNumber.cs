using TMPro;
using UnityEngine;

/// <summary>
/// 伤害飘字（DamageNumber）：在受击位置冒出「这一下掉了多少血」，上浮 + 先放大再缩小 + 末段淡出，播完自毁。
///
/// 它是「世界里的东西」，跟 UI 上的金币数字、血条没有关系：
///   Enemy.TakeDamage → Enemy.HealthChanged 事件 → DamageNumberSpawner 算出掉了多少
///   → DamageNumber.Spawn(预制体, 位置, 数值) 生成一条 → 自己播完动画后 Destroy 自己
///
/// 做一个预制体（Assets/Prefabs/Effects/DamageNumber.prefab）：
///   1. Hierarchy 右键 ▸ 3D Object ▸ Text - TextMeshPro，改名 DamageNumber，位置归零
///   2. Text Input 随便填 123 方便看样式；Font Asset 选 SimHei SDF（或默认字体，数字都支持）
///   3. Font Size 填 3~5（世界空间字体的字号，和 UI 里的 36 不是一个量级）
///   4. Add Component ▸ DamageNumber，按需要调下面的参数
///   5. 拖进 Project 做成预制体，再拖给敌人身上 DamageNumberSpawner 的 Prefab 槽
///
/// 颜色、排序脚本会在 Play 时统一设置，TMP 组件上的 Color / Sorting Layer 留默认就行。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(TextMeshPro))]
public class DamageNumber : MonoBehaviour
{
    // ───────────────────────────── ① 时间与位移 ─────────────────────────────
    [Header("① 时间与位移 Timing & Motion")]
    [Tooltip("从出现到消失一共多久（秒）。0.6~0.8 干脆，1 以上会拖沓")]
    [Min(0.05f)] public float lifeTime = 0.7f;

    [Tooltip("从出生点上浮多少世界单位。像素角色一两个身高就够，0.8~1.2")]
    [Min(0f)] public float riseHeight = 0.9f;

    [Tooltip("上浮曲线：横轴 0~1 是生命进度，纵轴 0~1 是上浮比例。默认两头慢中间快")]
    public AnimationCurve riseCurve = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);

    [Tooltip("缩放曲线：横轴 0~1 是生命进度，纵轴直接是缩放倍数（1 = 预制体原大小）")]
    public AnimationCurve scaleCurve = new AnimationCurve(
        new Keyframe(0f, 1.20f), new Keyframe(0.22f, 1.00f), new Keyframe(1f, 0.72f));

    [Tooltip("生命进度超过这个比例后开始淡出。0.5~0.65 比较自然")]
    [Range(0f, 1f)] public float fadeStart = 0.55f;

    // ───────────────────────────── ② 颜色与强调 ─────────────────────────────
    [Header("② 颜色与强调 Color")]
    [Tooltip("普通受击的颜色（Play 时会覆盖 TMP 组件上的颜色）")]
    public Color normalColor = new Color(1f, 0.95f, 0.80f, 1f);

    [Tooltip("致命一击（把敌人打空血的那一下）的颜色")]
    public Color fatalColor = new Color(1f, 0.36f, 0.24f, 1f);

    [Tooltip("致命一击整体放大多少倍。1 = 不变，1.25~1.4 有强调感又不突兀")]
    [Min(1f)] public float fatalScale = 1.3f;

    // ───────────────────────────── ③ 排序 ─────────────────────────────
    [Header("③ 排序 Sorting")]
    [Tooltip("排序层名字。留空 = 自动取最前面的排序层（你项目里是 Ground），永远盖在角色和特效上面")]
    public string sortingLayerName = "";

    [Tooltip("同一层内的前后顺序，越大越靠前")]
    public int sortingOrder = 300;

    // ═════════════════════════════ 运行时 ═════════════════════════════
    private TextMeshPro tmp;
    private Renderer rend;
    private Vector3 startPos;
    private Vector3 baseScale;
    private Color baseColor;
    private float extraScale;
    private float age;

    // ═════════════════════════════ 对外入口 ═════════════════════════════
    /// <summary>
    /// 在 position 生成一条伤害飘字。fatal = true 时用致命一击的配色和放大倍数。
    /// 样式全部来自预制体上的本组件参数，Spawn 只负责「生成 + 给数值」。
    /// </summary>
    public static DamageNumber Spawn(DamageNumber prefab, Vector2 position, int value, bool fatal = false)
    {
        if (prefab == null)
        {
            Debug.LogWarning("[DamageNumber] Spawn 收到的预制体是空的，这次没有生成飘字。");
            return null;
        }

        DamageNumber dn = Instantiate(prefab, (Vector3)position, Quaternion.identity);
        dn.Play(value, fatal);
        return dn;
    }

    // ═════════════════════════════ 生命周期 ═════════════════════════════
    private void Awake()
    {
        tmp = GetComponent<TextMeshPro>();
        PixelFont.Apply(tmp);
        rend = GetComponent<Renderer>();

        baseScale = transform.localScale;   // 预制体上缩放过的，动画在它基础上乘
    }

    /// <summary>开始播放。只播一次，重复调用会从头再来。</summary>
    public void Play(int value, bool fatal)
    {
        tmp.text = value.ToString();

        baseColor = fatal ? fatalColor : normalColor;
        extraScale = fatal ? Mathf.Max(1f, fatalScale) : 1f;

        startPos = transform.position;
        age = 0f;

        ApplySorting();
        Apply(0f);
    }

    private void Update()
    {
        age += Time.deltaTime;
        float t = Mathf.Clamp01(age / Mathf.Max(0.05f, lifeTime));
        Apply(t);

        if (t >= 1f) Destroy(gameObject);   // 播完自己清掉，不需要外面再管
    }

    private void Apply(float t)
    {
        transform.position = startPos + Vector3.up * (riseHeight * riseCurve.Evaluate(t));
        transform.localScale = baseScale * (scaleCurve.Evaluate(t) * extraScale);

        Color c = baseColor;
        if (t > fadeStart)
            c.a = baseColor.a * (1f - Mathf.InverseLerp(fadeStart, 1f, t));
        tmp.color = c;
    }

    // ═════════════════════════════ 排序 ═════════════════════════════
    private void ApplySorting()
    {
        if (rend == null) return;

        // SortingLayer.layers 是从后往前排的（索引 0 最先画 = 最靠后），最后一个最靠前。
        // 和 BloodEffect / PlayerAttack 里取「最前层」的写法保持一致。
        var layers = SortingLayer.layers;
        string layer = sortingLayerName;

        if (!string.IsNullOrEmpty(layer))
        {
            bool found = false;
            for (int i = 0; i < layers.Length; i++)
            {
                if (layers[i].name == layer) { found = true; break; }
            }
            if (!found) layer = null;   // 填了一个不存在的层名：退回最前层，别让飘字被挡住
        }

        if (string.IsNullOrEmpty(layer))
            layer = layers.Length > 0 ? layers[layers.Length - 1].name : "Default";

        rend.sortingLayerName = layer;
        rend.sortingOrder = sortingOrder;
    }
}
