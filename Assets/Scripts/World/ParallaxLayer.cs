using UnityEngine;

/// <summary>
/// 分层背景的视差层（ParallaxLayer）：挂在远景 / 中景 / 近景任意一层 SpriteRenderer 上，
/// 每层填一个自己的「视差系数」，相机跟着角色移动时这几层就会以不同速度后退，形成远近层次。
///
/// 视差系数的含义（0 = 钉在窗口里，1 = 钉在世界里）：
///   0      → 相机怎么走，这层在屏幕上一动不动（最远的「天」）
///   0.06   → 相机走 10 米，这层在屏幕上只退 0.6 米（远景）
///   0.25   → 退 2.5 米（中景）
///   0.6    → 退 6 米（近景，画面移动感最强）
///   1      → 当普通场景物体，固定在世界坐标里
///
/// 为什么这么写：
///   1. [DefaultExecutionOrder(200)] + LateUpdate：排在 CameraFollow 之后，同帧贴上去，不会比相机慢一帧；
///   2. 按相机视野自动缩放（fitToView）：三层画布比例一致就自动对齐，换分辨率 / 改相机 size 都不散；
///   3. 层不够长时勾 repeatX：用 SpriteRenderer 的 Tiled 模式自动左右平铺，视差滚动可以无限延伸
///      （纹理 Wrap Mode 要设 Repeat、Sprite 的 Mesh Type 要 Full Rect）；
///   4. 层太短又不想平铺：把 fitPadding 调大（最多 2 倍）或把图本身画宽。
///
/// 光照：SpriteRenderer 的 Material 留空（默认）= URP 2D Lit 材质，自动吃场景里的
///       Global Light 2D / Sun Light 2D，和角色、敌人用同一套灯，不需要额外设置。
///       想拉开远近空气感，调每层 SpriteRenderer 的 Color（远景偏淡偏冷、近景正常更饱和）即可。
///
/// 挂法（每层一个组件）：
///   1. 图片导入成 Sprite，三层 PPU 填同一个值，Mesh Type = Full Rect，要平铺的 Wrap Mode = Repeat；
///   2. 同一个 BackGround 父物体下建 BG_Far / BG_Mid / BG_Near，各挂 SpriteRenderer 选好图；
///   3. 每层 Add Component ▸ ParallaxLayer，按手册表填 Parallax X / Offset，需要就勾 Repeat X；
///   4. 位置和缩放不用手动调：脚本每帧对齐相机，Offset 才是调地平线的旋钮。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(200)]   // 必须晚于 CameraFollow（默认 0），否则背景比相机慢一帧，移动时边缘发抖
[RequireComponent(typeof(SpriteRenderer))]
public class ParallaxLayer : MonoBehaviour
{
    // ───────────────────────────── ① 远近 ─────────────────────────────
    [Header("① 远近 Parallax（0 = 钉窗口，1 = 钉世界）")]
    [Tooltip("水平视差。远景 0.05~0.08；中景 0.2~0.3；近景 0.5~0.65；0 = 完全不动；1 = 普通场景物体")]
    [Range(0f, 1f)] public float parallaxX = 0.1f;

    [Tooltip("垂直视差。横版通常保持 0（上下也不动）；想抬头看天有层次，远景给 0.02~0.05")]
    [Range(0f, 1f)] public float parallaxY = 0f;

    // ───────────────────────────── ② 摆位与铺满 ─────────────────────────────
    [Header("② 摆位与铺满 Layout")]
    [Tooltip("相对相机视野中心的偏移（世界单位）。0,0 = 居中；想让这层往下沉、把地平线压低就给 y 负值；想抬高给正值")]
    public Vector2 offset = Vector2.zero;

    [Tooltip("自动按相机视野缩放这一层，保证盖满画面；三层画布比例一致时会自动对齐。关掉则用你 Transform 里的 Scale")]
    public bool fitToView = true;

    [Tooltip("自动铺满时额外放大的倍数，给水平视差移动留余量、避免两边露边。1.15~1.3 常用")]
    [Range(1f, 2f)] public float fitPadding = 1.2f;

    [Tooltip("自动缩放的上限，防止小图被拉糊；0 = 不限制")]
    [Min(0f)] public float maxFitScale = 6f;

    // ───────────────────────────── ③ 横向循环 ─────────────────────────────
    [Header("③ 横向循环 Repeat X")]
    [Tooltip("勾上：一层图不够长就自动左右平铺，视差滚动无限延伸（Wrap Mode = Repeat 普通平铺，图左右边缘需无缝衔接；Wrap Mode = Mirror 镜像平铺，右缘自动接镜像、天然无缝；Sprite Mesh Type = Full Rect）")]
    public bool repeatX = false;

    // ═════════════════════════════ 运行时 ═════════════════════════════
    private SpriteRenderer sr;
    private Camera cam;
    private Vector3 camOrigin;
    private bool camOriginSet;
    private float period;           // repeatX 时的一格宽度（世界单位）
    private float lastViewW = -1f;
    private float lastViewH = -1f;

    // ═════════════════════════════ 生命周期 ═════════════════════════════
    private void Awake()
    {
        sr = GetComponent<SpriteRenderer>();

        if (sr == null || sr.sprite == null)
        {
            Debug.LogError($"[ParallaxLayer] 「{name}」没有 SpriteRenderer 或没指定 Sprite，这层不会显示。脚本已停用。", this);
            enabled = false;
            return;
        }

        if (repeatX)
        {
            // 平铺靠 Tiled 模式；纹理 Wrap Mode 不是 Repeat 时平铺会失败，这里提前提醒
            sr.drawMode = SpriteDrawMode.Tiled;
            sr.tileMode = SpriteTileMode.Continuous;

            if (sr.sprite.texture != null && sr.sprite.texture.wrapMode != TextureWrapMode.Repeat && sr.sprite.texture.wrapMode != TextureWrapMode.Mirror)
            {
                Debug.LogWarning($"[ParallaxLayer] 「{name}」勾了 Repeat X，但图片「{sr.sprite.name}」的 Wrap Mode 不是 Repeat 也不是 Mirror。" +
                                 "选中图片资源，Inspector 里把 Wrap Mode 改成 Repeat（普通平铺）或 Mirror（镜像平铺，右缘自动接镜像、天然无缝）再 Apply，否则平铺不生效或报错。", this);
            }
        }
    }

    private void Start()
    {
        cam = Camera.main;
        Refresh(true);
    }

    private void LateUpdate()
    {
        Refresh(false);
    }

    private void Refresh(bool force)
    {
        if (sr == null || sr.sprite == null) return;
        if (cam == null) cam = Camera.main;
        if (cam == null) return;

        Vector3 camPos = cam.transform.position;
        if (!camOriginSet) { camOrigin = camPos; camOriginSet = true; }   // 视差参考起点：第一次摆上去时相机在哪

        float viewH = cam.orthographicSize * 2f;      // 相机视野高（世界单位）
        float viewW = viewH * cam.aspect;             // 相机视野宽
        bool viewChanged = force || !Mathf.Approximately(viewW, lastViewW) || !Mathf.Approximately(viewH, lastViewH);

        Vector2 native = sr.sprite.bounds.size;       // 原图未缩放的世界尺寸（PPU 已算进去）
        if (native.x < 0.0001f || native.y < 0.0001f) return;

        if (viewChanged)
        {
            // 1) 铺满：按视野和原图尺寸算出「至少几倍能盖满」，乘上留边系数
            if (fitToView)
            {
                float need = Mathf.Max(viewW / native.x, viewH / native.y) * Mathf.Max(1f, fitPadding);
                if (maxFitScale > 0f) need = Mathf.Min(need, maxFitScale);
                transform.localScale = new Vector3(need, need, 1f);
            }

            // 2) repeatX：把 SpriteRenderer 拉成「视野 + 两侧各一格」的平铺条；高度仍是上面铺满后的那一格
            if (repeatX)
            {
                float sx = Mathf.Abs(transform.lossyScale.x);
                if (sx < 0.0001f) return;
                period = native.x * sx;               // 平铺一格的世界宽度
                sr.size = new Vector2(viewW / sx + 2f * native.x, native.y);
            }

            lastViewW = viewW;
            lastViewH = viewH;
        }

        // 3) 视差位移：相机走了 d，这层在屏幕上退 parallax * d
        float driftX = (camPos.x - camOrigin.x) * parallaxX;
        float driftY = (camPos.y - camOrigin.y) * parallaxY;

        // repeatX：把「已退量」按一格取余，图案看起来在无限滚动，实际只移动一格，两边始终有图
        float shiftX = repeatX ? Mathf.Repeat(driftX, Mathf.Max(0.0001f, period)) : driftX;

        Vector3 desired = new Vector3(
            camPos.x + offset.x - shiftX,
            camPos.y + offset.y - driftY,
            transform.position.z);

        // 4) 对齐「实际显示中心」：sr.bounds.center 已包含轴心、缩放和平铺后的整条矩形中心
        Vector3 anchor = sr.bounds.center;
        transform.position += new Vector3(desired.x - anchor.x, desired.y - anchor.y, 0f);
    }
}
