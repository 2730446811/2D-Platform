using TMPro;
using UnityEngine;

/// <summary>
/// 场景里真实摆好的倒计时面板控制器：挂在倒计时面板根对象上。
/// 面板、背景、标题、单位和布局全部在场景/预制体里手摆；脚本只更新数字并负责显隐。
/// 必须在 Inspector 里把子对象 Number 拖到 numberText 字段。
/// </summary>
[DisallowMultipleComponent]
public sealed class SceneCountdownView : MonoBehaviour
{
    [SerializeField] private TMP_Text numberText;
    private bool showRequested;

    private void OnEnable()
    {
        // 场景里保持面板激活方便摆位置；运行时第一次启用时先隐藏，等各个传送/出发逻辑调用 Show。
        // 如果面板在场景里本来就是关闭的，Show 会先置 showRequested 再激活，不会在这里被误藏。
        if (!showRequested && gameObject.activeSelf)
            gameObject.SetActive(false);
    }

    /// <summary>显示倒计时并更新剩余秒数（向上取整）。</summary>
    public void Show(float remainingSeconds)
    {
        if (numberText != null)
        {
            int seconds = Mathf.Max(0, Mathf.CeilToInt(remainingSeconds));
            string text = seconds.ToString();
            if (numberText.text != text)
                numberText.text = text;
        }

        showRequested = true;
        if (!gameObject.activeSelf)
            gameObject.SetActive(true);
    }

    public void Hide()
    {
        showRequested = false;
        if (gameObject.activeSelf)
            gameObject.SetActive(false);
    }
}