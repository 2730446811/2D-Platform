using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 受击血效：从命中点喷出一堆像素方块血点，受重力下坠、带阻力、逐渐缩小消失，外加一下白闪。
///
/// 所有血滴、白闪、贴图、材质都预先摆在 Assets/Prefabs/Effects/BloodEffect.prefab 里；
/// 脚本只负责复用这些子 SpriteRenderer、设置位置/速度/颜色/尺寸和计时，
/// 不在运行时 new GameObject、创建 SpriteRenderer 或生成贴图。
/// Enemy / Spike 通过各自的 bloodEffectPrefab 字段引用这个预制体，按命中点实例化。
/// </summary>
[DisallowMultipleComponent]
public class BloodEffect : MonoBehaviour
{
    // ───────────────────────────── ① 粒子 ─────────────────────────────
    [Header("① 粒子 Droplets")]
    [Tooltip("喷几个血点。8~14 最舒服；超过预制体里预摆的血滴数量时会被截到池子上限")]
    [Range(0, 40)] public int dropCount = 10;

    [Tooltip("单个血点的尺寸（世界单位）。像素游戏 0.08~0.15 比较合适")]
    [Min(0.001f)] public float dropSize = 0.12f;

    [Tooltip("初速度范围（最小, 最大）")]
    public Vector2 speedRange = new Vector2(2.5f, 6.5f);

    [Tooltip("喷射扇形的张角（左右各偏多少度）")]
    [Range(0f, 180f)] public float spreadAngle = 45f;

    [Tooltip("整体向上抬多少度。0 = 正对水平喷；15~30 会有自然的抛物线")]
    public float upwardAngle = 20f;

    [Tooltip("重力加速度。越大掉得越快、喷得越近")]
    public float gravity = 24f;

    [Tooltip("空气阻力。越大速度衰减越快，血点飞不远")]
    public float drag = 3f;

    [Tooltip("每个血点的存活时间范围（最小, 最大）")]
    public Vector2 lifeRange = new Vector2(0.25f, 0.5f);

    [Tooltip("生命结束时缩到原来的多少倍。像素风靠「缩小消失」比淡出干净得多")]
    [Range(0f, 1f)] public float endScale = 0.15f;

    // ───────────────────────────── ② 外观 ─────────────────────────────
    [Header("② 外观 Look")]
    [Tooltip("血点精灵。留空 = 用预制体里各血滴 SpriteRenderer 已经绑定的精灵；一般不用改")]
    public Sprite dropSprite;

    [Tooltip("血的颜色。偏暗的红最像血，纯鲜红会像颜料")]
    public Color color = new Color(0.72f, 0.06f, 0.12f, 1f);

    [Tooltip("留空 = 用预制体里血滴 SpriteRenderer 自带的材质；要统一换材质时才在这里指定")]
    public Material spriteMaterial;

    [Tooltip("排序层（Sorting Layer）。必须比背景/地面/角色更靠前，否则血点会被瓦片整个挡住。\n" +
             "项目里没有这一层时会自动退回最前面的排序层（一般是 Player），所以留默认值也能用")]
    public string sortingLayerName = "Blood";

    [Tooltip("同一排序层内的深度。比角色大才会盖在身上；跨排序层时这个值不起作用")]
    public int sortingOrder = 100;

    // ───────────────────────────── ③ 白闪 ─────────────────────────────
    [Header("③ 命中白闪 Impact Flash")]
    [Tooltip("命中瞬间的一下白闪，只有 1~2 帧，是「打击感」的主要来源")]
    public bool impactFlash = true;

    [Tooltip("白闪的最大尺寸（世界单位）")]
    public float flashSize = 0.55f;

    [Tooltip("白闪持续多久（秒）。0.05~0.08 最干脆")]
    public float flashTime = 0.06f;

    public Color flashColor = Color.white;

    // ───────────────────────────── ④ 预制体预摆对象 ─────────────────────────────
    [Header("④ 预制体预摆对象（BloodEffect.prefab 子级）")]
    [SerializeField] private Transform dropRoot;
    [SerializeField] private SpriteRenderer[] dropRenderers;
    [SerializeField] private Transform flashRoot;
    [SerializeField] private SpriteRenderer flashRenderer;

    // ═════════════════════════════ 运行时 ═════════════════════════════
    private class Drop
    {
        public Transform tf;
        public SpriteRenderer sr;
        public Vector2 vel;
        public Vector2 local;
        public float age;
        public float life;
        public float size;
    }

    private readonly List<Drop> drops = new List<Drop>(24);

    private bool playing;
    private bool flashActive;
    private float flashAge;

    private string resolvedLayer;   // 缓存的排序层名，避免每个血点都遍历一次

    private void Awake()
    {
        ResolveRendererReferences();
        if (flashRenderer != null)
            flashRenderer.enabled = false;
    }

    private void ResolveRendererReferences()
    {
        if (dropRenderers == null || dropRenderers.Length == 0)
        {
            Transform root = dropRoot != null ? dropRoot : transform;
            var found = new List<SpriteRenderer>(root.childCount);
            for (int i = 0; i < root.childCount; i++)
            {
                SpriteRenderer child = root.GetChild(i).GetComponent<SpriteRenderer>();
                if (child != null) found.Add(child);
            }
            dropRenderers = found.ToArray();
        }

        if (flashRenderer == null && flashRoot != null)
            flashRenderer = flashRoot.GetComponent<SpriteRenderer>();
    }

    // ═════════════════════════════ 对外入口 ═════════════════════════════
    /// <summary>
    /// 在 position 生成一次血效，朝 direction 喷。
    /// prefab 必须是挂了 BloodEffect 的预制体（玩法对象在 Inspector 里拖好，例如 BloodEffect.prefab）；
    /// 没传时直接跳过并提示，不再用代码凭空生成默认血效。
    /// </summary>
    public static BloodEffect Spawn(Vector2 position, Vector2 direction, BloodEffect prefab = null,
                                    float sizeScale = 1f, Color? tint = null,
                                    int countOverride = 0, float countScale = 1f)
    {
        if (prefab == null)
        {
            Debug.LogWarning("[BloodEffect] 没有指定血效预制体，已跳过血效。请把 BloodEffect.prefab 拖到 Enemy / Spike 的 Blood Effect Prefab 字段。");
            return null;
        }

        BloodEffect fx = Instantiate(prefab, position, Quaternion.identity);

        if (sizeScale > 0f && !Mathf.Approximately(sizeScale, 1f))
        {
            fx.dropSize = Mathf.Max(0.001f, fx.dropSize * sizeScale);
            fx.flashSize = Mathf.Max(0.001f, fx.flashSize * sizeScale);
        }

        if (tint.HasValue) fx.color = tint.Value;

        if (countOverride > 0)
            fx.dropCount = countOverride;
        else if (!Mathf.Approximately(countScale, 1f))
            fx.dropCount = Mathf.Max(1, Mathf.RoundToInt(fx.dropCount * countScale));

        fx.Play(direction);
        return fx;
    }

    /// <summary>开始播放。只会播一次，重复调用直接忽略。</summary>
    public void Play(Vector2 direction)
    {
        if (playing) return;
        playing = true;

        ResolveRendererReferences();
        if (dropRenderers == null || dropRenderers.Length == 0)
        {
            Debug.LogWarning("[BloodEffect] 预制体缺少预摆血滴（Drop_01...），已跳过血效。", this);
            Destroy(gameObject, 0.05f);
            return;
        }

        if (direction.sqrMagnitude < 1e-4f) direction = Vector2.right;
        direction.Normalize();

        float baseAngle = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg + upwardAngle;
        int count = Mathf.Clamp(dropCount, 0, dropRenderers.Length);

        drops.Clear();
        for (int i = 0; i < dropRenderers.Length; i++)
        {
            SpriteRenderer sr = dropRenderers[i];
            if (sr == null) continue;

            bool use = i < count;
            if (sr.gameObject.activeSelf != use)
                sr.gameObject.SetActive(use);
            if (!use) continue;

            if (dropSprite != null) sr.sprite = dropSprite;
            if (spriteMaterial != null) sr.sharedMaterial = spriteMaterial;
            sr.enabled = true;
            sr.color = color;
            ApplySorting(sr, 0);

            float angle = (baseAngle + Random.Range(-spreadAngle, spreadAngle)) * Mathf.Deg2Rad;
            float speed = Random.Range(speedRange.x, speedRange.y);

            Transform tf = sr.transform;
            tf.localPosition = Vector3.zero;
            tf.localRotation = Quaternion.identity;

            Drop d = new Drop
            {
                tf = tf,
                sr = sr,
                vel = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * speed,
                local = Vector2.zero,
                age = 0f,
                life = Random.Range(lifeRange.x, lifeRange.y),
                size = dropSize * Random.Range(0.8f, 1.2f)
            };
            tf.localScale = Vector3.one * d.size;
            drops.Add(d);
        }

        if (impactFlash && flashRenderer != null)
        {
            if (flashRoot != null)
            {
                if (!flashRoot.gameObject.activeSelf)
                    flashRoot.gameObject.SetActive(true);
                flashRoot.localPosition = Vector3.zero;
                flashRoot.localRotation = Quaternion.identity;
            }
            if (dropSprite != null) flashRenderer.sprite = dropSprite;
            if (spriteMaterial != null) flashRenderer.sharedMaterial = spriteMaterial;
            flashRenderer.enabled = true;
            flashRenderer.color = flashColor;
            ApplySorting(flashRenderer, 1);
            flashRenderer.transform.localScale = Vector3.one * (flashSize * 0.4f);
            flashAge = 0f;
            flashActive = true;
        }
        else if (flashRenderer != null)
        {
            flashRenderer.enabled = false;
            if (flashRenderer.gameObject != gameObject && flashRenderer.gameObject.activeSelf)
                flashRenderer.gameObject.SetActive(false);
        }

        Destroy(gameObject, MaxLife() + 0.05f);
    }

    // ═════════════════════════════ 每帧 ═════════════════════════════
    private void Update()
    {
        if (!playing) return;

        float dt = Time.deltaTime;
        if (dt <= 0f) return;

        float damp = Mathf.Exp(-drag * dt);   // 速度衰减：与帧率无关，改重力/阻力不用重新调
        for (int i = 0; i < drops.Count; i++)
        {
            Drop d = drops[i];
            d.age += dt;
            if (d.age >= d.life)
            {
                if (d.sr.enabled) d.sr.enabled = false;
                continue;
            }

            d.vel.y -= gravity * dt;
            d.vel *= damp;
            d.local += d.vel * dt;
            d.tf.localPosition = d.local;

            float k = d.age / d.life;
            d.tf.localScale = Vector3.one * Mathf.Lerp(d.size, d.size * endScale, k);
        }

        if (flashActive)
            UpdateFlash(dt);
    }

    // ═════════════════════════════ 白闪 ═════════════════════════════
    private void UpdateFlash(float dt)
    {
        if (flashRenderer == null) return;

        flashAge += dt;
        float k = Mathf.Clamp01(flashAge / Mathf.Max(0.01f, flashTime));
        if (k >= 1f)
        {
            flashActive = false;
            flashRenderer.enabled = false;
            if (flashRenderer.gameObject != gameObject && flashRenderer.gameObject.activeSelf)
                flashRenderer.gameObject.SetActive(false);
            return;
        }

        flashRenderer.transform.localScale = Vector3.one * Mathf.Lerp(flashSize * 0.4f, flashSize, k);

        Color c = flashColor;
        c.a = 1f - k;
        flashRenderer.color = c;
    }

    // ═════════════════════════════ 工具 ═════════════════════════════
    /// <summary>
    /// 给预制体里的 SpriteRenderer 指排序层。
    /// 不设的话默认落在 Default 层，会被 BackGround / Ground 这类更靠前的排序层整个挡掉
    /// （sortingOrder 只在同层内比较，跨层时层顺序优先）。
    /// </summary>
    private void ApplySorting(SpriteRenderer sr, int orderOffset)
    {
        string layer = ResolveSortingLayer();
        if (!string.IsNullOrEmpty(layer)) sr.sortingLayerName = layer;
        sr.sortingOrder = sortingOrder + orderOffset;
    }

    private string ResolveSortingLayer()
    {
        if (resolvedLayer != null) return resolvedLayer;

        // SortingLayer.layers 是从后往前排的（索引 0 最先画 = 最靠后）
        var all = SortingLayer.layers;

        if (!string.IsNullOrEmpty(sortingLayerName))
        {
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i].name == sortingLayerName)
                {
                    resolvedLayer = sortingLayerName;
                    return resolvedLayer;
                }
            }
        }

        // 找不到指定层（比如还没建 Blood 层）→ 退回最前面的那个，否则血点会被地面整片挡住、看着像没出血
        resolvedLayer = all.Length > 0 ? all[all.Length - 1].name : string.Empty;

        Debug.LogWarning($"[BloodEffect] Sorting Layer 里没有「{sortingLayerName}」这一层，血点会落到最前面的层" +
                         $"（{resolvedLayer}）上，很可能被地面/瓦片挡住。请到 Project Settings ▸ Tags and Layers ▸ Sorting Layers 里加一层，名字对上即可。", this);

        return resolvedLayer;
    }

    private float MaxLife()
    {
        float m = Mathf.Max(lifeRange.x, lifeRange.y);
        if (impactFlash) m = Mathf.Max(m, flashTime);
        return Mathf.Max(0.05f, m);
    }
}
