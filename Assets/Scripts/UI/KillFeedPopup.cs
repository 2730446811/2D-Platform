using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 击杀反馈弹窗（Canvas/HUD/KillFeedPopup）：只负责显示场景里预先摆好的 Image 并逐帧切换 Sprite。
/// 所有帧数组都在 Mission 场景的 Inspector 里拖好，脚本不在运行时生成 UI、贴图或音频对象。
/// 触发规则：
///   1. 每次击杀都算连杀，超过 killStreakWindowSeconds 没击杀就从 1 重新计数；
///   2. 普通击杀按 1~6 连杀显示对应图标和音效，超过 6 连杀继续显示 6 连杀并播放超连杀音效；
///   3. 只有暴击击杀才显示爆头/暴击图标并播放爆头音效；
///   4. 爆头音效或普通连杀音效连续出现达到 repeatedFeedbackFallbackCount 次后，改用“一杀音效”防止听感疲劳。
/// </summary>
[DisallowMultipleComponent]
public sealed class KillFeedPopup : MonoBehaviour
{
    [Header("场景对象引用（Canvas/HUD/KillFeedPopup）")]
    [SerializeField] private Image displayImage;
    [SerializeField] private CanvasGroup canvasGroup;

    [Header("连杀计数文字（Canvas/HUD/KillStreakCounter）")]
    [SerializeField] private KillStreakCounterUI streakCounter;
    [Tooltip("音效未加载时，计数文字动画的兜底时长（秒）；正常时直接用音效真实时长。")]
    [SerializeField, Min(0.05f)] private float streakCounterFallbackDuration = 1.3f;

    [Header("逐帧动画：1~6 连杀与暴击")]
    [SerializeField] private Sprite[] streak1Frames;
    [SerializeField] private Sprite[] streak2Frames;
    [SerializeField] private Sprite[] streak3Frames;
    [SerializeField] private Sprite[] streak4Frames;
    [SerializeField] private Sprite[] streak5Frames;
    [SerializeField] private Sprite[] streak6Frames;
    [SerializeField] private Sprite[] criticalFrames;

    [Header("播放规则")]
    [Tooltip("逐帧动画帧率；素材 31 帧约 1.3 秒，对应 24 帧/秒。")]
    [SerializeField, Min(1f)] private float framesPerSecond = 24f;
    [Tooltip("两次击杀间隔不超过这个秒数就累计连杀；超时从 1 重新开始。")]
    [SerializeField, Min(0.1f)] private float killStreakWindowSeconds = 5f;
    [Tooltip("达到该连杀数后改用超连杀音效；图标仍按 6 连杀封顶显示。")]
    [SerializeField, Min(2)] private int superStreakFrom = 7;
    [Tooltip("同一种击杀反馈连续出现达到这个次数后，音效改为“一杀音效”防止审美疲劳。")]
    [SerializeField, Min(1)] private int repeatedFeedbackFallbackCount = 10;
    [Tooltip("连续出现达到阈值后替换使用的音效，默认是一杀音效。")]
    [SerializeField] private SfxId repeatedFeedbackFallbackSfx = SfxId.KillStreak1;
    [SerializeField, Range(0f, 1f)] private float sfxVolume = 0.85f;

    public static KillFeedPopup Instance { get; private set; }

    private Sprite[] activeFrames;
    private int frameIndex;
    private float frameTimer;
    private float lastKillTime = -999f;
    private int killStreak;
    // 分别记录“爆头/暴击反馈”和“普通连杀反馈”的连续出现次数；另一类反馈出现或连杀超时都会把对方清零。
    private int consecutiveCriticalFeedbacks;
    private int consecutiveStreakFeedbacks;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        Instance = null;
    }

    private void Awake()
    {
        Instance = this;
        Hide();
        if (displayImage != null)
            displayImage.raycastTarget = false;
        if (canvasGroup != null)
        {
            canvasGroup.interactable = false;
            canvasGroup.blocksRaycasts = false;
        }
    }

    private void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
    }

    private void OnDisable()
    {
        Hide();
        if (streakCounter != null)
            streakCounter.HideImmediate();
        killStreak = 0;
        lastKillTime = -999f;
        consecutiveCriticalFeedbacks = 0;
        consecutiveStreakFeedbacks = 0;
    }

    /// <summary>只通知本机击杀者客户端；由 NetworkEnemy / PlayerAttack 在确认击杀后调用。</summary>
    public static void NotifyLocalKill(bool criticalHit)
    {
        if (Instance != null)
            Instance.PlayKill(criticalHit);
    }

    private void PlayKill(bool criticalHit)
    {
        float now = Time.unscaledTime;
        if (now - lastKillTime > Mathf.Max(0.1f, killStreakWindowSeconds))
        {
            killStreak = 0;
            consecutiveCriticalFeedbacks = 0;
            consecutiveStreakFeedbacks = 0;
        }

        killStreak++;
        lastKillTime = now;

        int shownStreak = Mathf.Clamp(killStreak, 1, 6);
        int fatigueThreshold = Mathf.Max(1, repeatedFeedbackFallbackCount);
        SfxId fatigueSfx = repeatedFeedbackFallbackSfx;
        Sprite[] frames;
        SfxId sfx;

        if (criticalHit)
        {
            // 只有真正暴击的击杀才走爆头/暴击图标；连续出现达到阈值后改用一杀音效。
            consecutiveCriticalFeedbacks++;
            consecutiveStreakFeedbacks = 0;
            frames = criticalFrames;
            sfx = consecutiveCriticalFeedbacks >= fatigueThreshold ? fatigueSfx : SfxId.KillHeadshot;
        }
        else
        {
            consecutiveStreakFeedbacks++;
            consecutiveCriticalFeedbacks = 0;
            frames = ResolveStreakFrames(shownStreak);
            if (consecutiveStreakFeedbacks >= fatigueThreshold)
                sfx = fatigueSfx;
            else if (killStreak >= Mathf.Max(2, superStreakFrom))
                sfx = Random.value < 0.5f ? SfxId.KillSuper1 : SfxId.KillSuper2;
            else
                sfx = ResolveStreakSfx(shownStreak);
        }

        // 图标、连杀计数文字和音效在同一帧启动；计数动画时长直接取本次音效 clip.length。
        float clipLength = GameAudio.GetSfxLength(sfx);
        GameAudio.PlaySfx(sfx, Mathf.Clamp01(sfxVolume), 1f);
        if (streakCounter != null)
            streakCounter.Play(killStreak, clipLength > 0f ? clipLength : Mathf.Max(0.05f, streakCounterFallbackDuration));
        StartFrames(frames);
    }

    private bool StartFrames(Sprite[] frames)
    {
        if (displayImage == null || frames == null || frames.Length == 0)
            return false;

        activeFrames = frames;
        frameIndex = 0;
        frameTimer = 0f;
        displayImage.sprite = activeFrames[0];
        displayImage.enabled = true;
        if (canvasGroup != null)
            canvasGroup.alpha = 1f;
        return true;
    }

    private void Update()
    {
        if (activeFrames == null || activeFrames.Length == 0 || displayImage == null)
            return;

        frameTimer += Time.unscaledDeltaTime;
        int nextIndex = Mathf.FloorToInt(frameTimer * Mathf.Max(1f, framesPerSecond));
        if (nextIndex >= activeFrames.Length)
        {
            Hide();
            return;
        }
        if (nextIndex == frameIndex)
            return;

        frameIndex = nextIndex;
        displayImage.sprite = activeFrames[frameIndex];
    }

    private void Hide()
    {
        activeFrames = null;
        frameIndex = 0;
        frameTimer = 0f;
        if (displayImage != null)
        {
            displayImage.sprite = null;
            displayImage.enabled = false;
        }
        if (canvasGroup != null)
            canvasGroup.alpha = 0f;
    }

    private Sprite[] ResolveStreakFrames(int streak)
    {
        switch (Mathf.Clamp(streak, 1, 6))
        {
            case 1: return streak1Frames;
            case 2: return streak2Frames;
            case 3: return streak3Frames;
            case 4: return streak4Frames;
            case 5: return streak5Frames;
            default: return streak6Frames;
        }
    }

    private static SfxId ResolveStreakSfx(int streak)
    {
        switch (Mathf.Clamp(streak, 1, 6))
        {
            case 1: return SfxId.KillStreak1;
            case 2: return SfxId.KillStreak2;
            case 3: return SfxId.KillStreak3;
            case 4: return SfxId.KillStreak4;
            case 5: return SfxId.KillStreak5;
            default: return SfxId.KillStreak6;
        }
    }
}
