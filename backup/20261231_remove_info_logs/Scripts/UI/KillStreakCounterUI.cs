using TMPro;
using UnityEngine;

/// <summary>
/// 连杀计数文字（Canvas/HUD/KillStreakCounter）。
/// 只控制场景里预先摆好的 TMP 文本内容、颜色和 RectTransform 位置抖动：
///   - 连杀越高，颜色越接近深红；
///   - 连杀越高，UI 像素抖动幅度越大，不修改 localScale（不放大占屏）；
///   - 持续时间由 KillFeedPopup 传入本次连杀音效的真实时长，保证文字效果与音效同时开始、同时结束。
/// </summary>
[DisallowMultipleComponent]
public sealed class KillStreakCounterUI : MonoBehaviour
{
    [Header("场景对象引用（Canvas/HUD/KillStreakCounter）")]
    [SerializeField] private TMP_Text counterText;
    [SerializeField] private RectTransform shakeRoot;

    [Header("文字")]
    [Tooltip("{0} 会替换成当前连杀数。")]
    [SerializeField] private string format = "{0} 连杀";
    [Tooltip("低于这个连杀数不显示计数文字。")]
    [SerializeField, Min(1)] private int minimumVisibleStreak = 1;

    [Header("颜色：白 → 深红")]
    [SerializeField] private Color colorAtOne = Color.white;
    [SerializeField] private Color colorAtMaxStreak = new Color(0.55f, 0.03f, 0.03f, 1f);
    [Tooltip("达到该连杀数时颜色完全变成深红，超过后保持深红。")]
    [SerializeField, Min(1)] private int colorMaxStreak = 8;

    [Header("震动（UI 像素，不缩放）")]
    [SerializeField, Min(0f)] private float shakeMinPixels = 2f;
    [SerializeField, Min(0f)] private float shakeMaxPixels = 10f;
    [Tooltip("达到该连杀数时震动达到最大幅度，超过后保持最大幅度。")]
    [SerializeField, Min(1)] private int shakeMaxStreak = 7;
    [SerializeField, Min(1f)] private float shakeFrequency = 30f;
    [Tooltip("纵向抖动幅度相对横向的比例，0.75 表示纵向略小。")]
    [SerializeField, Range(0f, 1f)] private float verticalShakeScale = 0.75f;

    [Header("收尾")]
    [Tooltip("效果最后多少比例的时间用于渐隐；总时长仍与音效完全一致。")]
    [SerializeField, Range(0f, 0.8f)] private float fadeOutFraction = 0.2f;

    private Vector2 baseAnchoredPosition;
    private bool hasBasePosition;
    private bool isPlaying;
    private float elapsed;
    private float duration;
    private float amplitude;
    private Color baseColor = Color.white;

    private void Awake()
    {
        if (shakeRoot == null)
            shakeRoot = (RectTransform)transform;
        if (counterText == null)
            counterText = GetComponent<TMP_Text>();

        baseAnchoredPosition = shakeRoot.anchoredPosition;
        hasBasePosition = true;
        HideImmediate();
    }

    private void OnDisable()
    {
        HideImmediate();
    }

    /// <summary>由 KillFeedPopup 在击杀确认、音效开始播放的同一帧调用。</summary>
    public void Play(int streak, float effectDuration)
    {
        if (counterText == null)
            return;

        if (streak < Mathf.Max(1, minimumVisibleStreak))
        {
            HideImmediate();
            return;
        }

        if (shakeRoot == null)
            shakeRoot = (RectTransform)transform;
        if (!hasBasePosition)
        {
            baseAnchoredPosition = shakeRoot.anchoredPosition;
            hasBasePosition = true;
        }

        counterText.text = string.Format(format ?? "{0} 连杀", streak);

        float colorT = colorMaxStreak <= 1 ? 1f : Mathf.InverseLerp(1f, colorMaxStreak, streak);
        baseColor = Color.Lerp(colorAtOne, colorAtMaxStreak, Mathf.Clamp01(colorT));

        float shakeT = shakeMaxStreak <= 1 ? 1f : Mathf.InverseLerp(1f, shakeMaxStreak, streak);
        amplitude = Mathf.Lerp(Mathf.Max(0f, shakeMinPixels), Mathf.Max(0f, shakeMaxPixels), Mathf.Clamp01(shakeT));

        duration = Mathf.Max(0.05f, effectDuration);
        elapsed = 0f;
        isPlaying = true;
        ApplyVisual(0f, 1f);
    }

    public void HideImmediate()
    {
        isPlaying = false;
        elapsed = 0f;
        if (counterText != null)
        {
            counterText.text = string.Empty;
            counterText.color = baseColor;
        }
        if (shakeRoot != null && hasBasePosition)
            shakeRoot.anchoredPosition = baseAnchoredPosition;
    }

    private void Update()
    {
        if (!isPlaying || counterText == null)
            return;

        elapsed += Time.unscaledDeltaTime;
        if (elapsed >= duration)
        {
            HideImmediate();
            return;
        }

        float progress = Mathf.Clamp01(elapsed / duration);
        float fade = 1f;
        float fadeFraction = Mathf.Clamp(fadeOutFraction, 0f, 0.8f);
        if (fadeFraction > 0f)
        {
            float fadeStart = 1f - fadeFraction;
            if (progress > fadeStart)
                fade = Mathf.Clamp01((1f - progress) / fadeFraction);
        }

        ApplyVisual(progress, fade);
    }

    private void ApplyVisual(float progress, float fade)
    {
        if (counterText != null)
        {
            Color color = baseColor;
            color.a = fade;
            counterText.color = color;
        }

        if (shakeRoot == null || amplitude <= 0f)
            return;

        // 用平滑噪声做抖动：帧率无关、不改变缩放；最后收尾随渐隐一起减弱。
        float t = Time.unscaledTime * Mathf.Max(1f, shakeFrequency);
        float x = Mathf.PerlinNoise(t, 13.37f) * 2f - 1f;
        float y = (Mathf.PerlinNoise(17.71f, t) * 2f - 1f) * Mathf.Clamp01(verticalShakeScale);
        float envelope = Mathf.Lerp(0.45f, 1f, fade);
        shakeRoot.anchoredPosition = baseAnchoredPosition + new Vector2(x, y) * (amplitude * envelope);
    }
}
