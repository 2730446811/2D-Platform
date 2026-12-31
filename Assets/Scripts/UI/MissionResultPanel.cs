using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 回到 LobbyRoom 后显示上一局任务的结果。
/// 统一挂在常驻对象 MissionResultHost 上，场景里准备成功板与失败板两个独立界面：
/// 成功只激活 successPanel，失败只激活 failurePanel；两块板子的标题/副标题是场景静态文本，
/// 明细由本组件填入用时、击杀、金币，按钮点击后收起当前板子。
/// 不要把这个组件挂在会被隐藏的结算板自身，否则面板隐藏后 Start 不会执行。
/// </summary>
public sealed class MissionResultPanel : MonoBehaviour
{
    [Header("结算板（成功 / 失败）")]
    public GameObject successPanel;
    public GameObject failurePanel;

    [Header("明细文本")]
    public TMP_Text successDetailText;
    public TMP_Text failureDetailText;

    [Header("继续按钮")]
    public Button successDismissButton;
    public Button failureDismissButton;

    [Header("文案配置")]
    [Tooltip("任务结算面板所有玩家可见说明的唯一入口：Project 窗口打开 Assets/Resources/Config/GameTextConfig.asset 修改")]
    [SerializeField] private GameTextConfig textConfig;

    private const string DefaultTextConfigResourcePath = "Config/GameTextConfig";

    private GameTextConfig TextConfig
    {
        get
        {
            if (textConfig == null)
                textConfig = Resources.Load<GameTextConfig>(DefaultTextConfigResourcePath);
            return HotUpdateRuntime.ResolveTextConfig(textConfig);
        }
    }

    private void Awake()
    {
        if (successDismissButton != null)
            successDismissButton.onClick.AddListener(Dismiss);
        if (failureDismissButton != null)
            failureDismissButton.onClick.AddListener(Dismiss);
        if (TextConfig == null)
            Debug.LogWarning("[MissionResultPanel] 未找到 Assets/Resources/Config/GameTextConfig.asset，结算明细将不会显示。", this);

        if (successPanel != null) successPanel.SetActive(false);
        if (failurePanel != null) failurePanel.SetActive(false);

        if (successPanel == null || failurePanel == null)
            Debug.LogError("[MissionResultPanel] 请把成功结算板与失败结算板分别拖到 Success Panel / Failure Panel；组件本身要挂在常驻对象上。", this);
    }

    private void Start()
    {
        if (!MissionRunTracker.TryConsume(out MissionResult result))
            return;

        int totalSeconds = Mathf.FloorToInt(result.DurationSeconds);
        string time = (totalSeconds / 60).ToString("00") + ":" + (totalSeconds % 60).ToString("00");
        GameTextConfig cfg = TextConfig;
        string detail = FormatText(cfg?.resultDetailFormat, time, result.Kills, result.Coins);
        if (result.Success && result.RewardCoins > 0)
            detail += FormatText(cfg?.resultDetailRewardSuffixFormat, result.RewardCoins);

        if (successPanel != null) successPanel.SetActive(false);
        if (failurePanel != null) failurePanel.SetActive(false);

        if (result.Success)
        {
            if (successDetailText != null) successDetailText.text = detail;
            if (successPanel != null) successPanel.SetActive(true);
        }
        else
        {
            if (failureDetailText != null) failureDetailText.text = detail;
            if (failurePanel != null) failurePanel.SetActive(true);
        }
    }

    private static string FormatText(string format, params object[] args)
    {
        if (string.IsNullOrEmpty(format)) return string.Empty;
        try
        {
            return string.Format(format, args);
        }
        catch (System.FormatException)
        {
            Debug.LogWarning("[MissionResultPanel] GameTextConfig 文案占位符格式有误：" + format);
            return format;
        }
    }

    public void Dismiss()
    {
        if (successPanel != null) successPanel.SetActive(false);
        if (failurePanel != null) failurePanel.SetActive(false);
    }
}
