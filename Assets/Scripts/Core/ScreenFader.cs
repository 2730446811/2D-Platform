using System.Collections;
using UnityEngine;

/// <summary>
/// 全屏黑幕。挂在一个满屏的黑色 Image 上（同一物体需要 CanvasGroup）。
/// AreaExit 在传送前调用 FadeOut()，传送完成后调用 FadeIn()。
/// 使用 unscaledDeltaTime，Time.timeScale = 0 时也能正常淡入淡出。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(CanvasGroup))]
public class ScreenFader : MonoBehaviour
{
    [Header("淡入 / 淡出时长（秒）")]
    [Tooltip("0.35 秒比玩家的 0.16 秒冲刺长，能盖住冲刺过程；不建议调到 0.2 以下。")]
    [Min(0.01f)]
    public float fadeDuration = 0.35f;

    private CanvasGroup group;

    private void Awake()
    {
        group = GetComponent<CanvasGroup>();
        group.interactable = false;
        group.blocksRaycasts = false;
        group.alpha = 0f; // 开局完全透明
    }

    /// <summary>从透明渐变到全黑（画面淡出）。</summary>
    public IEnumerator FadeOut()
    {
        yield return FadeTo(1f);
    }

    /// <summary>从全黑渐变到透明（画面淡入）。</summary>
    public IEnumerator FadeIn()
    {
        yield return FadeTo(0f);
    }

    private IEnumerator FadeTo(float targetAlpha)
    {
        if (group == null)
            group = GetComponent<CanvasGroup>();

        float startAlpha = group.alpha;
        float elapsed = 0f;
        float duration = Mathf.Max(0.01f, fadeDuration);

        while (elapsed < duration)
        {
            elapsed += Time.unscaledDeltaTime;
            float t = Mathf.Clamp01(elapsed / duration);
            group.alpha = Mathf.Lerp(startAlpha, targetAlpha, t);
            yield return null;
        }

        group.alpha = targetAlpha;
    }
}
