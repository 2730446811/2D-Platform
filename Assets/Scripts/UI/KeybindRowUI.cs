using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 按键设置面板里的一行：左边动作名，右边当前按键按钮。
/// 每一行在预制体里都是真实摆好的 UGUI 对象，这里只负责把 GameInput.RebindTargets 里对应下标的文字刷上去，
/// 并把点击事件转给 KeybindPanelController。
/// </summary>
public sealed class KeybindRowUI : MonoBehaviour
{
    [SerializeField] private int targetIndex;
    [SerializeField] private TMP_Text actionLabel;
    [SerializeField] private TMP_Text keyLabel;
    [SerializeField] private Button rebindButton;
    [Tooltip("正在等待玩家按新键时，按键文字换成的高亮颜色。")]
    [SerializeField] private Color listeningTextColor = new Color(1f, 0.86f, 0.42f, 1f);

    private KeybindPanelController owner;
    private bool bound;
    private Color keyBaseColor = Color.white;
    private bool baseColorCaptured;

    public int TargetIndex => targetIndex;

    private void CaptureBaseColor()
    {
        if (baseColorCaptured) return;
        if (keyLabel != null) keyBaseColor = keyLabel.color;
        baseColorCaptured = true;
    }

    public void Bind(KeybindPanelController controller)
    {
        CaptureBaseColor();
        owner = controller;
        if (bound) return;
        if (rebindButton != null)
            rebindButton.onClick.AddListener(HandleClick);
        bound = true;
    }

    public void Refresh(string actionName, string keyText)
    {
        CaptureBaseColor();
        if (actionLabel != null) actionLabel.text = actionName;
        if (keyLabel != null)
        {
            keyLabel.color = keyBaseColor;
            keyLabel.text = keyText;
        }
    }

    public void SetInteractable(bool value)
    {
        if (rebindButton != null)
            rebindButton.interactable = value;
    }

    public void ShowListening(string listeningText)
    {
        CaptureBaseColor();
        if (keyLabel != null)
        {
            keyLabel.color = listeningTextColor;
            keyLabel.text = listeningText ?? string.Empty;
        }
    }

    public void ClearListeningVisual()
    {
        CaptureBaseColor();
        if (keyLabel != null) keyLabel.color = keyBaseColor;
    }

    private void HandleClick()
    {
        if (owner != null)
            owner.BeginRebindForRow(this);
    }
}
