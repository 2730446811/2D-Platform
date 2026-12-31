using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 回到 LobbyRoom 后显示上一局任务的结果。挂在常驻对象（例如 LobbyRoom 的 Canvas）上，
/// 把真正要隐藏/显示的面板拖到 panel，再拖入标题、明细和“继续”按钮。
/// 不要把这个组件挂在 panel 自己身上，否则 Hide 后 Start 不会执行。
/// </summary>
public sealed class MissionResultPanel : MonoBehaviour
{
    [Header("引用")]
    public GameObject panel;
    public TextMeshProUGUI titleText;
    public TextMeshProUGUI detailText;
    public Button dismissButton;

    [Header("文字与颜色")]
    public string successTitle = "任务成功";
    public string failureTitle = "任务失败";
    public Color successColor = new Color(0.72f, 1f, 0.72f, 1f);
    public Color failureColor = new Color(1f, 0.48f, 0.42f, 1f);

    private void Awake()
    {
        if (panel == null)
        {
            Debug.LogError("[MissionResultPanel] 请把结果面板拖到 Panel 字段；不能把组件挂在被隐藏的根物体上。", this);
            enabled = false;
            return;
        }

        if (dismissButton != null)
            dismissButton.onClick.AddListener(Dismiss);
        panel.SetActive(false);
    }

    private void Start()
    {
        if (!MissionRunTracker.TryConsume(out MissionResult result))
            return;

        if (titleText != null)
        {
            titleText.text = result.Success ? successTitle : failureTitle;
            titleText.color = result.Success ? successColor : failureColor;
        }

        if (detailText != null)
        {
            int totalSeconds = Mathf.FloorToInt(result.DurationSeconds);
            string time = (totalSeconds / 60).ToString("00") + ":" + (totalSeconds % 60).ToString("00");
            detailText.text = "用时 " + time + "  ·  击杀 " + result.Kills + "  ·  金币 " + result.Coins;
        }

        panel.SetActive(true);
    }

    public void Dismiss()
    {
        if (panel != null)
            panel.SetActive(false);
    }
}
