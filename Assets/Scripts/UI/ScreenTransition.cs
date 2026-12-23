using System.Collections;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 白幕过渡（ScreenTransition）：不切场景，全屏渐白 → 在全白的那一瞬间可切换背景 → 再渐回透明。
/// 两种用法，看 Backgrounds 怎么填：
///   A. 只当白幕过渡（分层视差背景用这种）：Backgrounds 留空 / 不足 2 张 → 只保留 FadeImage 的渐白渐透明，
///      不碰任何背景、不报错；B 键切换不启用。远景/中景/近景交给每层身上的 ParallaxLayer 管。
///   B. 经典两张平面背景轮换（第30课最初那版）：Backgrounds 拖满 2 张以上 → 按 B 在它们之间循环切换，
///      并顺带把这几张背景钉在窗口上 + 自动铺满（pinToWindow / fitToCamera 只在这个模式下生效）。
///
/// 和视频原版（ScreenChange + 三个 Animator 动画 + Invoke）的区别：
///   - 不建 Animator：渐白 / 渐透明就是改 Image.color.a 的补间，两段时长在 Inspector 里各一个数字；
///   - 不写 Invoke("ChangeImage", time)：协程走完「渐白」才切图，换图时机和动画天然对齐，不会错位；
///   - 按键走你项目的 GameInput：新增一个 SwitchBg 动作（默认 B 键）；
///   - busy 防连按：过渡途中再按直接忽略，不会叠出两段渐变把透明度弄乱。
///
/// 背景为什么需要「钉住」：
///   相机挂了 CameraFollow 会跟着角色在地图上跑，而背景是放在世界里的 Sprite，
///   不处理的话角色一往前走、背景就留在原地被甩出屏幕。
///   这里在 LateUpdate 里把背景中心对齐到相机中心（pinToWindow），
///   并默认按相机视野自动放大到刚好盖满（fitToCamera），Game 窗口换宽高比也不露边。
///
/// 场景里怎么摆（以 Main 为例）：
///   1. 两张背景图放场景（排序层 BackGround），位置随便摆，脚本会接管它们的位置和缩放；
///   2. Canvas 下右键 ▸ UI ▸ Image，命名 FadeImage，Rect Transform 拉成全屏，颜色白色，
///      把 Raycast Target 取消勾选（不然它会挡住鼠标点击）；
///   3. 在 Canvas 下新建空物体 ScreenTransition，挂本脚本：
///        Fade Image   → 拖 FadeImage
///        Backgrounds  → 数组长度 2，依次拖 背景一、背景二
///   4. 运行按 B：渐白 → 换背景 → 渐透明；过渡结束后再按可切回第一张。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(200)]   // 必须晚于 CameraFollow（默认执行顺序 0）的 LateUpdate，否则背景会比相机慢一帧，移动时边缘发抖
public class ScreenTransition : MonoBehaviour
{
    // ───────────────────────────── ① 引用 ─────────────────────────────
    [Header("① 引用 Refs")]
    [Tooltip("全屏白色遮罩（Canvas 下的 UI Image）。留空会在 Awake 报红并停用")]
    public Image fadeImage;

    [Tooltip("参与轮换的背景物体，按顺序循环：0 → 1 → 2 → 0 …。至少放 2 个")]
    public GameObject[] backgrounds;

    // ───────────────────────────── ② 时长 ─────────────────────────────
    [Header("② 时长 Timing")]
    [Tooltip("透明 → 全白用时（秒）。0.3~0.5 干脆")]
    [Min(0.01f)] public float fadeOutTime = 0.4f;

    [Tooltip("全白 → 透明用时（秒）。比渐白长一点更舒服，0.6~1.0")]
    [Min(0.01f)] public float fadeInTime = 0.8f;

    // ───────────────────────────── ③ 固定在窗口 ─────────────────────────────
    [Header("③ 固定在游戏窗口 Pin To Window")]
    [Tooltip("勾上：背景中心每帧对齐相机中心，像壁纸一样固定在窗口上，角色跑多远都不会跑出画面")]
    public bool pinToWindow = true;

    [Tooltip("窗口内的偏移。0,0 = 正中。背景想偏下一点给上方留视野，可以填 (0, 0.5) 之类")]
    public Vector2 windowOffset = Vector2.zero;

    [Tooltip("视差系数（X / Y 分开）。0 = 完全固定像壁纸；0.1~0.3 = 相机移动时背景滞后一点，有远近层次；1 = 像普通场景物体一样固定在世界上")]
    public Vector2 parallax = Vector2.zero;

    [Tooltip("自动把背景缩放到刚好盖满摄像机视野。Game 窗口改成任意宽高比都不露边；勾上后 Transform 的 Scale 由脚本接管")]
    public bool fitToCamera = true;

    [Tooltip("自动铺满时最多放大到原图的多少倍，防止图太小被拉糊。0 = 不限制")]
    [Min(0f)] public float maxFitScale = 4f;

    // ───────────────────────────── 状态 ─────────────────────────────
    private int index;
    private bool busy;
    private bool canSwitch;    // Backgrounds 配满 2 张才启用「按 B 切背景 + 钉窗口」；留空就只当白幕

    private Camera cam;
    private SpriteRenderer[] bgRenderers;
    private Vector3 camOrigin;
    private bool camOriginSet;
    private float lastViewW = -1f;
    private float lastViewH = -1f;

    // ═════════════════════════════ 生命周期 ═════════════════════════════
    private void Awake()
    {
        if (fadeImage == null)
        {
            Debug.LogError($"[ScreenTransition] 「{name}」没拖 Fade Image（Canvas 下的全屏白色 Image），脚本已停用。", this);
            enabled = false;
            return;
        }

        // Backgrounds 配满 2 张（第 0、1 个不能空）才启用「按 B 切背景 + 钉窗口」；
        // 留空或只配了 1 张 = 只做白幕过渡，不碰任何背景、不报错（分层视差背景用这个模式）。
        canSwitch = backgrounds != null && backgrounds.Length >= 2 && backgrounds[0] != null && backgrounds[1] != null;

        if (canSwitch)
        {
            // 初始状态：只显示第一张、遮罩全透明。放 Awake 里，没进 Play 时 Scene 视图也是对的。
            for (int i = 0; i < backgrounds.Length; i++)
                if (backgrounds[i] != null) backgrounds[i].SetActive(i == index);
        }

        SetAlpha(0f);
    }

    private void Start()
    {
        if (!canSwitch) return;   // 只当白幕用：分层背景归 ParallaxLayer 管，这里不碰

        // 背景的 SpriteRenderer 先缓存好：后面每帧要对齐它的实际显示中心（轴心不在中心 / 缩放时也准）
        bgRenderers = new SpriteRenderer[backgrounds.Length];
        for (int i = 0; i < backgrounds.Length; i++)
            if (backgrounds[i] != null) bgRenderers[i] = backgrounds[i].GetComponent<SpriteRenderer>();

        cam = Camera.main;
        PinAndFit();   // 开局先摆好，避免第一帧还停在原始位置
    }

    private void Update()
    {
        if (busy || !canSwitch) return;

        // 走项目统一的 GameInput，不在脚本里直接读键盘（以后改键、手柄都只改 GameInput 一处）
        if (GameInput.SwitchBg.WasPressedThisFrame())
            StartCoroutine(SwitchRoutine());
    }

    // 相机在 CameraFollow 的 LateUpdate 里才移动；本脚本按 DefaultExecutionOrder(200) 排在它后面，
    // 同一帧把背景贴上去，不会出现「背景比相机慢一帧」的边缘抖动。
    private void LateUpdate()
    {
        if (canSwitch) PinAndFit();   // 只有经典两图模式才需要把背景钉窗口；分层视差由 ParallaxLayer 负责
    }

    // ═════════════════════════════ 切换 ═════════════════════════════
    private IEnumerator SwitchRoutine()
    {
        busy = true;

        yield return Fade(0f, 1f, fadeOutTime);    // ① 透明 → 全白
        SwitchBackground();                        // ② 全白这一瞬间换图，玩家看不到跳变
        yield return Fade(1f, 0f, fadeInTime);     // ③ 全白 → 透明

        busy = false;
    }

    /// <summary>切到下一张背景（循环）。以后想改成「走到某个区域自动切」，在触发区里直接调这个方法就行。</summary>
    public void SwitchBackground()
    {
        if (!canSwitch) return;

        if (backgrounds[index] != null) backgrounds[index].SetActive(false);
        index = (index + 1) % backgrounds.Length;
        if (backgrounds[index] != null) backgrounds[index].SetActive(true);
    }

    private IEnumerator Fade(float from, float to, float duration)
    {
        float t = 0f;
        while (t < duration)
        {
            t += Time.deltaTime;
            SetAlpha(Mathf.Lerp(from, to, t / duration));
            yield return null;
        }
        SetAlpha(to);
    }

    private void SetAlpha(float a)
    {
        Color c = fadeImage.color;
        c.a = a;
        fadeImage.color = c;
    }

    // ═════════════════════════════ 固定在窗口 + 自动铺满 ═════════════════════════════
    private void PinAndFit()
    {
        if (cam == null) cam = Camera.main;
        if (cam == null || bgRenderers == null) return;

        Vector3 camPos = cam.transform.position;
        if (!camOriginSet) { camOrigin = camPos; camOriginSet = true; }   // 视差参考起点：第一次贴上去时相机在哪

        float viewH = cam.orthographicSize * 2f;           // 相机视野高（世界单位）
        float viewW = viewH * cam.aspect;                  // 相机视野宽
        bool viewChanged = !Mathf.Approximately(viewW, lastViewW) || !Mathf.Approximately(viewH, lastViewH);

        // 相机移动量 × 视差系数：0 = 背景完全跟住相机；越大背景越「跟不上」，看起来离得越远
        Vector3 drift = Vector3.Scale(camPos - camOrigin, new Vector3(parallax.x, parallax.y, 0f));

        for (int i = 0; i < backgrounds.Length; i++)
        {
            GameObject bg = backgrounds[i];
            if (bg == null) continue;

            SpriteRenderer sr = bgRenderers[i];
            if (sr == null) sr = bgRenderers[i] = bg.GetComponent<SpriteRenderer>();

            // 1) 铺满：按原图未缩放的尺寸算出「至少放大几倍能盖住视野」，取宽高里更费劲的那个。
            //    只在视野大小变了才重算（初始化 / 改 Game 窗口比例 / 改相机 size）。
            if (fitToCamera && viewChanged && sr != null && sr.sprite != null)
            {
                Vector2 native = sr.sprite.bounds.size;    // 精灵原始世界尺寸（PPU 已算进去，和当前 Scale 无关）
                if (native.x > 0.001f && native.y > 0.001f)
                {
                    float need = Mathf.Max(viewW / native.x, viewH / native.y);
                    if (maxFitScale > 0f) need = Mathf.Min(need, maxFitScale);
                    bg.transform.localScale = new Vector3(need, need, 1f);
                }
            }

            // 2) 固定：把背景的「实际显示中心」挪到相机视野中心（+ 窗口偏移 − 视差滞后）。
            //    用精灵自己的 bounds 中心换算世界坐标（VisualCenter）：图片轴心不在中心也对得准，
            //    而且隐藏中的背景（Renderer 未启用）也能算对，切过去的第一帧就是对齐的。
            //    只改 x/y，z 保持不动，背景的前后关系不受影响。
            if (pinToWindow)
            {
                Vector3 anchor = VisualCenter(sr, bg.transform);
                Vector3 desired = camPos + new Vector3(windowOffset.x, windowOffset.y, 0f) - drift;
                Vector3 p = bg.transform.position;
                p.x += desired.x - anchor.x;
                p.y += desired.y - anchor.y;
                bg.transform.position = p;
            }
        }

        lastViewW = viewW;
        lastViewH = viewH;
    }

    /// <summary>
    /// 精灵在世界里的「显示中心」：把 Sprite 自身 bounds 的中心从本地坐标换算到世界坐标。
    /// 不用 Renderer.bounds：背景隐藏（Renderer 未启用）时那个值不可靠，而隐藏的那张也要提前摆对位置。
    /// </summary>
    private static Vector3 VisualCenter(SpriteRenderer sr, Transform tf)
    {
        if (sr == null || sr.sprite == null) return tf.position;

        Vector3 local = sr.sprite.bounds.center;
        if (sr.flipX) local.x = -local.x;
        if (sr.flipY) local.y = -local.y;
        return tf.TransformPoint(local);
    }
}
