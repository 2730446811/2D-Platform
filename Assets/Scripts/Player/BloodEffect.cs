using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 受击血效：一堆像素方块血点从命中点喷出，受重力下坠、带阻力、逐渐缩小消失，外加一下白闪。
///
/// 为什么不用 ParticleSystem：
///   默认粒子材质是软边圆形 + 加法混合（Additive），在像素风格里会糊成一团白雾，
///   而且要调好必须进 Inspector 改一堆曲线。这里全部用代码算，参数少、可控、不会"看起来像烟"。
///
/// 用法 A（零配置，推荐先试）：
///   BloodEffect.Spawn(命中点, 喷射方向);
///
/// 用法 B（每个怪物一套参数）：
///   新建空物体 → 挂本组件 → 调好参数 → 拖进 Project 做成 Prefab
///   → 拖给 Enemy 组件的 Blood Effect Prefab 字段。之后这只怪就用自己的那套。
/// </summary>
[DisallowMultipleComponent]
public class BloodEffect : MonoBehaviour
{
    // ───────────────────────────── ① 粒子 ─────────────────────────────
    [Header("① 粒子 Droplets")]
    [Tooltip("喷几个血点。8~14 最舒服，超过 20 会糊成一片看不清")]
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
    [Tooltip("血点精灵。留空 = 运行时自动生成一个 1x1 白色像素点")]
    public Sprite dropSprite;

    [Tooltip("血的颜色。偏暗的红最像血，纯鲜红会像颜料")]
    public Color color = new Color(0.72f, 0.06f, 0.12f, 1f);

    [Tooltip("留空 = 用默认精灵材质。URP 2D 暗场景里想让血点跟着光照变暗，在这里指定 Sprite-Lit-Default")]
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

    private readonly List<Drop> drops = new List<Drop>(16);

    private bool playing;
    private Transform flashTf;
    private SpriteRenderer flashSr;
    private float flashAge;

    private string resolvedLayer;   // 缓存的排序层名，避免每个血点都遍历一次

    private static Sprite fallbackSprite;

    // ═════════════════════════════ 对外入口 ═════════════════════════════
    /// <summary>
    /// 在 position 生成一次血效，朝 direction 喷。
    /// prefab 传 null 就用代码内置的默认效果；sizeScale 缩放整体大小；tint 传 null 表示不改颜色。
    /// </summary>
    public static BloodEffect Spawn(Vector2 position, Vector2 direction, BloodEffect prefab = null,
                                    float sizeScale = 1f, Color? tint = null,
                                    int countOverride = 0, float countScale = 1f)
    {
        BloodEffect fx = prefab != null
            ? Instantiate(prefab, position, Quaternion.identity)
            : CreateDefault(position);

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

        if (direction.sqrMagnitude < 1e-4f) direction = Vector2.right;
        direction.Normalize();

        Sprite sprite = dropSprite != null ? dropSprite : GetFallbackSprite();
        float baseAngle = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg + upwardAngle;

        drops.Clear();
        for (int i = 0; i < dropCount; i++)
        {
            var go = new GameObject("drop");
            go.transform.SetParent(transform, false);

            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = sprite;
            if (spriteMaterial != null) sr.sharedMaterial = spriteMaterial;
            sr.color = color;
            ApplySorting(sr, 0);

            float angle = (baseAngle + Random.Range(-spreadAngle, spreadAngle)) * Mathf.Deg2Rad;
            float speed = Random.Range(speedRange.x, speedRange.y);

            var d = new Drop
            {
                tf = go.transform,
                sr = sr,
                vel = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * speed,
                age = 0f,
                life = Random.Range(lifeRange.x, lifeRange.y),
                size = dropSize * Random.Range(0.8f, 1.2f)
            };
            d.tf.localScale = Vector3.one * d.size;
            drops.Add(d);
        }

        if (impactFlash) CreateFlash(sprite);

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

        UpdateFlash(dt);
    }

    // ═════════════════════════════ 白闪 ═════════════════════════════
    private void CreateFlash(Sprite sprite)
    {
        var go = new GameObject("flash");
        go.transform.SetParent(transform, false);

        flashSr = go.AddComponent<SpriteRenderer>();
        flashSr.sprite = sprite;
        if (spriteMaterial != null) flashSr.sharedMaterial = spriteMaterial;
        flashSr.color = flashColor;
        ApplySorting(flashSr, 1);   // 压在所有血点上面
        flashTf = go.transform;

        flashTf.localScale = Vector3.one * (flashSize * 0.4f);   // 从小到大炸开
        flashAge = 0f;
    }

    private void UpdateFlash(float dt)
    {
        if (flashTf == null || flashSr == null) return;

        flashAge += dt;
        float k = Mathf.Clamp01(flashAge / Mathf.Max(0.01f, flashTime));

        if (k >= 1f)
        {
            if (flashSr.enabled) flashSr.enabled = false;
            return;
        }

        flashTf.localScale = Vector3.one * Mathf.Lerp(flashSize * 0.4f, flashSize, k);

        Color c = flashColor;
        c.a = 1f - k;
        flashSr.color = c;
    }

    // ═════════════════════════════ 工具 ═════════════════════════════
    /// <summary>
    /// 给运行时代的 SpriteRenderer 指排序层。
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

    private static BloodEffect CreateDefault(Vector2 position)
    {
        var go = new GameObject("BloodEffect");
        go.transform.position = position;
        return go.AddComponent<BloodEffect>();
    }

    // 运行时生成一个 1x1 白点，Point 过滤 —— 这样不依赖任何贴图资源，也永远不会"糊"
    private static Sprite GetFallbackSprite()
    {
        if (fallbackSprite != null) return fallbackSprite;

        var tex = new Texture2D(1, 1, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp
        };
        tex.SetPixel(0, 0, Color.white);
        tex.Apply();

        fallbackSprite = Sprite.Create(tex, new Rect(0f, 0f, 1f, 1f), new Vector2(0.5f, 0.5f), 1f);
        fallbackSprite.name = "BloodPixel";
        return fallbackSprite;
    }
}
