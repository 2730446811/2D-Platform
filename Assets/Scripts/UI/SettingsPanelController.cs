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
    [Header("音乐/音效音量（留空则运行时从总音量行复制）")]
    public Slider musicVolumeSlider;
    public Slider sfxVolumeSlider;
    public TMP_Text musicVolumeValueText;
    public TMP_Text sfxVolumeValueText;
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

        EnsureVolumeControls();

        if (masterVolumeSlider != null)
            masterVolumeSlider.onValueChanged.AddListener(OnMasterVolumeChanged);
        if (musicVolumeSlider != null)
            musicVolumeSlider.onValueChanged.AddListener(OnMusicVolumeChanged);
        if (sfxVolumeSlider != null)
            sfxVolumeSlider.onValueChanged.AddListener(OnSfxVolumeChanged);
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
        if (musicVolumeSlider != null) musicVolumeSlider.SetValueWithoutNotify(settings.musicVolume);
        if (sfxVolumeSlider != null) sfxVolumeSlider.SetValueWithoutNotify(settings.sfxVolume);
        if (fullscreenToggle != null) fullscreenToggle.SetIsOnWithoutNotify(settings.fullscreen);
        if (vSyncToggle != null) vSyncToggle.SetIsOnWithoutNotify(settings.vSync);
        if (masterVolumeValueText != null)
            masterVolumeValueText.text = Mathf.RoundToInt(settings.masterVolume * 100f) + "%";
        if (musicVolumeValueText != null)
            musicVolumeValueText.text = Mathf.RoundToInt(settings.musicVolume * 100f) + "%";
        if (sfxVolumeValueText != null)
            sfxVolumeValueText.text = Mathf.RoundToInt(settings.sfxVolume * 100f) + "%";
        refreshing = false;
    }

    private void OnMasterVolumeChanged(float value)
    {
        if (refreshing) return;
        GameSettings next = GameSettingsRuntime.Service.Current.Clone();
        next.masterVolume = value;
        GameSettingsRuntime.Service.Commit(next);
    }

    private void OnMusicVolumeChanged(float value)
    {
        if (refreshing) return;
        GameSettings next = GameSettingsRuntime.Service.Current.Clone();
        next.musicVolume = value;
        GameSettingsRuntime.Service.Commit(next);
    }

    private void OnSfxVolumeChanged(float value)
    {
        if (refreshing) return;
        GameSettings next = GameSettingsRuntime.Service.Current.Clone();
        next.sfxVolume = value;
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

    /// <summary>
    /// 场景里只搭了一行音量滑条。音乐/音效两行沿用同样的视觉样式，
    /// 在运行时从原行复制，场景不用手工再摆两排 UGUI。
    /// </summary>
    private void EnsureVolumeControls()
    {
        if (masterVolumeSlider == null || musicVolumeSlider != null) return;

        Transform window = masterVolumeSlider.transform.parent;
        if (window == null) return;

        Transform labelSource = window.Find("MasterVolumeLabel");
        Transform valueTextSource = masterVolumeValueText != null ? masterVolumeValueText.transform : null;

        if (fullscreenToggle != null)
            ShiftRow(fullscreenToggle.transform, -394f);
        if (vSyncToggle != null)
            ShiftRow(vSyncToggle.transform, -462f);

        musicVolumeSlider = CloneSliderRow(masterVolumeSlider, window, -250f, "MusicVolumeSlider");
        sfxVolumeSlider = CloneSliderRow(masterVolumeSlider, window, -322f, "SfxVolumeSlider");

        if (labelSource != null)
        {
            CloneLabelValue(labelSource, window, -250f, "MusicVolumeLabel", "音乐音量");
            CloneLabelValue(labelSource, window, -322f, "SfxVolumeLabel", "音效音量");
        }

        if (valueTextSource != null)
        {
            musicVolumeValueText = CloneValueText(valueTextSource, window, -250f, "MusicVolumeValue");
            sfxVolumeValueText = CloneValueText(valueTextSource, window, -322f, "SfxVolumeValue");
        }
    }

    private static Slider CloneSliderRow(Slider source, Transform window, float y, string cloneName)
    {
        Slider clone = Instantiate(source, window);
        clone.name = cloneName;
        clone.onValueChanged.RemoveAllListeners();
        SetAnchoredY(clone.transform, y);
        return clone;
    }

    private static TMP_Text CloneLabelValue(Transform source, Transform window, float y, string cloneName, string text)
    {
        Transform clone = Instantiate(source, window);
        clone.name = cloneName;
        SetAnchoredY(clone, y);
        TMP_Text label = clone.GetComponent<TMP_Text>();
        if (label != null) label.text = text;
        return label;
    }

    private static TMP_Text CloneValueText(Transform source, Transform window, float y, string cloneName)
    {
        Transform clone = Instantiate(source, window);
        clone.name = cloneName;
        SetAnchoredY(clone, y);
        return clone.GetComponent<TMP_Text>();
    }

    private static void SetAnchoredY(Transform target, float y)
    {
        RectTransform rect = target as RectTransform;
        if (rect != null)
            rect.anchoredPosition = new Vector2(rect.anchoredPosition.x, y);
    }

    private static void ShiftRow(Transform target, float y)
    {
        SetAnchoredY(target, y);
    }
}
