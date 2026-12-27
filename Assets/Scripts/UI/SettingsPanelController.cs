using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 主菜单的设置面板。挂在常驻对象（例如 Canvas）上，不要挂在 panel 自己身上。
/// 修改后立即应用并写 settings.json。
/// </summary>
public sealed class SettingsPanelController : MonoBehaviour
{
    [Header("引用")]
    public GameObject panel;
    public Slider masterVolumeSlider;
    public Toggle fullscreenToggle;
    public Toggle vSyncToggle;
    public TMP_Text masterVolumeValueText;
    public Button closeButton;
    public Button resetButton;

    private bool refreshing;

    private void Awake()
    {
        if (panel == null || panel == gameObject)
        {
            Debug.LogError("[SettingsPanel] 请把单独的结果面板拖到 Panel 字段；组件要挂在 Canvas 等常驻物体上。", this);
            enabled = false;
            return;
        }

        GameSettingsRuntime.EnsureInitialized();
        GameSettingsRuntime.Service.Changed += OnSettingsChanged;

        if (masterVolumeSlider != null)
            masterVolumeSlider.onValueChanged.AddListener(OnMasterVolumeChanged);
        if (fullscreenToggle != null)
            fullscreenToggle.onValueChanged.AddListener(OnFullscreenChanged);
        if (vSyncToggle != null)
            vSyncToggle.onValueChanged.AddListener(OnVSyncChanged);
        if (closeButton != null)
            closeButton.onClick.AddListener(Close);
        if (resetButton != null)
            resetButton.onClick.AddListener(ResetToDefaults);

        panel.SetActive(false);
    }

    private void OnDestroy()
    {
        if (GameSettingsRuntime.Service != null)
            GameSettingsRuntime.Service.Changed -= OnSettingsChanged;
    }

    /// <summary>给主菜单的“设置”按钮 OnClick 调用。</summary>
    public void Open()
    {
        if (panel == null) return;
        Refresh();
        panel.SetActive(true);
    }

    public void Close()
    {
        if (panel != null)
            panel.SetActive(false);
    }

    private void Refresh()
    {
        if (GameSettingsRuntime.Service == null) return;
        GameSettings settings = GameSettingsRuntime.Service.Current;

        refreshing = true;
        if (masterVolumeSlider != null) masterVolumeSlider.SetValueWithoutNotify(settings.masterVolume);
        if (fullscreenToggle != null) fullscreenToggle.SetIsOnWithoutNotify(settings.fullscreen);
        if (vSyncToggle != null) vSyncToggle.SetIsOnWithoutNotify(settings.vSync);
        if (masterVolumeValueText != null)
            masterVolumeValueText.text = Mathf.RoundToInt(settings.masterVolume * 100f) + "%";
        refreshing = false;
    }

    private void OnMasterVolumeChanged(float value)
    {
        if (refreshing) return;
        GameSettings next = GameSettingsRuntime.Service.Current.Clone();
        next.masterVolume = value;
        GameSettingsRuntime.Service.Commit(next);
    }

    private void OnFullscreenChanged(bool value)
    {
        if (refreshing) return;
        GameSettings next = GameSettingsRuntime.Service.Current.Clone();
        next.fullscreen = value;
        GameSettingsRuntime.Service.Commit(next);
    }

    private void OnVSyncChanged(bool value)
    {
        if (refreshing) return;
        GameSettings next = GameSettingsRuntime.Service.Current.Clone();
        next.vSync = value;
        GameSettingsRuntime.Service.Commit(next);
    }

    private void OnSettingsChanged(GameSettings settings)
    {
        if (panel != null && panel.activeInHierarchy)
            Refresh();
    }

    private void ResetToDefaults()
    {
        GameSettingsRuntime.ResetToDefaults();
        Refresh();
    }
}
