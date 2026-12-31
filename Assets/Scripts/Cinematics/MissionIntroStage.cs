using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Mission 开场演出的“舞台执行层”。
/// 时间、节奏和关键帧全部放在 Timeline 资产（Assets/Art/Cinematics/MissionIntro.playable）里；
/// 本组件只保存 Timeline 动画轨可写的参数，并在每帧把它们应用到真实场景对象：
///   fadeAlpha      → Canvas/IntroCinematic/FadeImage 的透明度
///   letterboxFill  → Canvas/IntroCinematic/TopBar、BottomBar 的黑边高度
///   hudAlpha       → Canvas/HUD 的 CanvasGroup 透明度
///   cameraZoom     → IntroCamera 的正交大小（normalOrthoSize / cameraZoom）
///   actorProgress  → Region_A/IntroPlayerActor 从起点跑到出生点的水平进度
/// 不在运行时生成任何 UI，也不直接改真实玩家或 Main Camera。
/// </summary>
[DisallowMultipleComponent]
public sealed class MissionIntroStage : MonoBehaviour
{
    [Header("场景对象引用（不要删）")]
    [Tooltip("Mission 根 Canvas，用于按画布高度计算黑边高度。")]
    public Canvas canvas;

    [Tooltip("Canvas/IntroCinematic/FadeImage：开场全屏黑幕。")]
    public Image fadeImage;

    [Tooltip("Canvas/IntroCinematic/TopBar：上方电影黑边。")]
    public RectTransform topBar;

    [Tooltip("Canvas/IntroCinematic/BottomBar：下方电影黑边。")]
    public RectTransform bottomBar;

    [Tooltip("Canvas/HUD 上的 CanvasGroup：演出期间隐藏 HUD，结束时淡回。")]
    public CanvasGroup hudCanvasGroup;

    [Tooltip("IntroSequence/IntroCamera 的 Camera 组件：独立演出相机，场景中默认关闭。")]
    public Camera introCamera;

    [Tooltip("Region_A/IntroPlayerActor：演出用本地角色替身，场景中默认关闭。")]
    public MissionIntroActor actor;

    [Header("构图（在 Inspector 调）")]
    [Tooltip("有效画面宽高比。2.35 = 常见宽银幕；黑边高度按当前画布尺寸自动计算。")]
    [Range(1.33f, 3.2f)] public float cinematicAspect = 2.35f;

    [Tooltip("开场第一帧的放大倍数：1.4 = 视野缩小到原来的 1/1.4，角色和场景放大 1.4 倍。")]
    [Range(1f, 2f)] public float introZoomFactor = 1.4f;

    [Tooltip("角色替身从出生点左侧多远的位置开始跑。")]
    [Min(0.2f)] public float runDistance = 3.6f;

    [Header("Timeline 驱动参数（运行时由 Animation Track 写入，不要手填）")]
    [Range(0f, 1f)] public float fadeAlpha = 0f;
    [Range(0f, 1f)] public float letterboxFill = 0f;
    [Range(0f, 1f)] public float hudAlpha = 1f;
    [Range(1f, 2f)] public float cameraZoom = 1f;
    [Range(0f, 1f)] public float actorProgress = 0f;

    private float normalOrthoSize;
    private float actorStartX;
    private float actorTargetX;
    private float actorY;
    private float actorZ;
    private bool runtimePrepared;

    public Camera IntroCamera => introCamera;
    public MissionIntroActor Actor => actor;

    public bool HasRequiredRefs()
    {
        return canvas != null && fadeImage != null && topBar != null && bottomBar != null &&
               hudCanvasGroup != null && introCamera != null && actor != null;
    }

    /// <summary>
    /// 首帧渲染前由控制器调用：先把画面盖成全黑、露出电影黑边并把 HUD 设为透明，
    /// 这样 Timeline 第一帧即使还没采样，也不会闪出一帧正常画面。
    /// </summary>
    public void PrepareOverlayFirstFrame()
    {
        fadeAlpha = 1f;
        letterboxFill = 1f;
        hudAlpha = 0f;
        cameraZoom = Mathf.Max(1f, introZoomFactor);
        actorProgress = 0f;
        runtimePrepared = false;
        normalOrthoSize = 0f;
        ApplyNow();
    }

    /// <summary>
    /// 控制器等本地玩家、主相机就位后调用：记录正常视野大小、出生点与替身起点。
    /// </summary>
    public void ConfigureRuntime(Camera camera, float normalOrthographicSize, Vector3 spawnPosition)
    {
        if (camera != null) introCamera = camera;
        normalOrthoSize = Mathf.Max(0.01f, normalOrthographicSize);
        actorStartX = spawnPosition.x - Mathf.Max(0.2f, runDistance);
        actorTargetX = spawnPosition.x;
        actorY = spawnPosition.y;
        actorZ = spawnPosition.z;
        runtimePrepared = true;
        ApplyNow();
    }

    /// <summary>把当前参数应用到场景对象。控制器准备首帧、收尾和每帧 LateUpdate 都走这里。</summary>
    public void ApplyNow()
    {
        if (fadeImage != null)
        {
            Color color = fadeImage.color;
            color.a = Mathf.Clamp01(fadeAlpha);
            fadeImage.color = color;
        }

        float barHeight = CalculateBarHeight() * Mathf.Clamp01(letterboxFill);
        SetBarHeight(topBar, barHeight);
        SetBarHeight(bottomBar, barHeight);

        if (hudCanvasGroup != null)
            hudCanvasGroup.alpha = Mathf.Clamp01(hudAlpha);

        if (introCamera != null && normalOrthoSize > 0.001f && introCamera.orthographic)
            introCamera.orthographicSize = normalOrthoSize / Mathf.Max(1f, cameraZoom);

        if (runtimePrepared && actor != null)
        {
            float progress = Mathf.Clamp01(actorProgress);
            Vector3 position = actor.transform.position;
            actor.transform.position = new Vector3(Mathf.Lerp(actorStartX, actorTargetX, progress), actorY, actorZ);
            bool running = progress > 0.001f && progress < 0.999f;
            actor.SetRunning(running);
        }
    }

    /// <summary>收尾/失败兜底：把演出参数恢复到正常游玩状态并立刻应用。</summary>
    public void ApplySettled()
    {
        fadeAlpha = 0f;
        letterboxFill = 0f;
        hudAlpha = 1f;
        cameraZoom = 1f;
        actorProgress = 1f;
        ApplyNow();
    }

    private void LateUpdate()
    {
        if (!runtimePrepared || !Application.isPlaying) return;
        ApplyNow();
    }

    private void SetBarHeight(RectTransform bar, float height)
    {
        if (bar == null) return;
        height = Mathf.Max(0f, height);
        Vector2 size = bar.sizeDelta;
        bar.sizeDelta = new Vector2(size.x, height);
    }

    private float CalculateBarHeight()
    {
        RectTransform canvasRect = canvas != null ? canvas.transform as RectTransform : null;
        float canvasHeight = canvasRect != null ? canvasRect.rect.height : 1080f;
        if (canvasHeight <= 1f) canvasHeight = 1080f;

        // 用屏幕真实宽高比算黑边占比：16:9 屏幕配 2.35:1 画幅，上下各约 12.2% 高度。
        // 不直接拿 Canvas 的 rect 宽高相比，避免 CanvasScaler 尚未刷新或分辨率比例不同导致黑边算错。
        float screenAspect = Screen.height > 0 ? (float)Screen.width / Screen.height : 16f / 9f;
        float aspect = Mathf.Max(1.33f, cinematicAspect);
        float visibleFraction = Mathf.Clamp01(screenAspect / aspect);
        return Mathf.Max(0f, canvasHeight * (1f - visibleFraction) * 0.5f);
    }
}