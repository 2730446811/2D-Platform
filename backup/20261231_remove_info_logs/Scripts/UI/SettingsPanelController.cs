using System;
using System.Collections.Generic;
using TMPro;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// 设置面板控制器：挂在常驻对象（例如 SettingHost）上，把场景里真实摆好的设置面板拖进 panel 字段。
/// 所有滑条、勾选框、下拉框都在场景/预制体里手动摆好并拖进对应字段，控制器只负责显隐、读写设置和关闭。
/// 修改后立即应用并写 settings.json。
/// </summary>
public sealed class SettingsPanelController : MonoBehaviour
{
    public static bool IsAnyOpen { get; private set; }
    public static bool WasClosedThisFrame => Time.frameCount == closedFrame;
    private static int closedFrame = -1;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        IsAnyOpen = false;
        closedFrame = -1;
    }

    [Header("引用")]
    public GameObject panel;
    public Slider masterVolumeSlider;
    public Toggle fullscreenToggle;
    public Toggle vSyncToggle;
    public TMP_Text masterVolumeValueText;
    [Header("音乐 / 音效音量")]
    public Slider musicVolumeSlider;
    public Slider sfxVolumeSlider;
    public TMP_Text musicVolumeValueText;
    public TMP_Text sfxVolumeValueText;
    public Button closeButton;
    public Button resetButton;
    public Button mainMenuButton;

    [Header("分辨率（TMP 下拉框，选项直接在场景/预制体里手改）")]
    public TMP_Dropdown resolutionDropdown;

    [Header("按键（大厅开启后可直接按 ESC 打开设置）")]
    [SerializeField] private bool allowEscapeOpen;

    [Header("任务内暂停")]
    [Tooltip("勾上后：单人任务打开设置时暂停世界（Time.timeScale = 0），联机或客机不暂停。大厅/主菜单保持关闭。")]
    [SerializeField] private bool pauseSinglePlayerWorld;

    private readonly List<Vector2Int> resolutionOptions = new List<Vector2Int>();

    private bool refreshing;
    private bool ownsWorldPause;
    private float timeScaleBeforePause = 1f;
    private KeybindPanelController keybindPanel;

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
        if (musicVolumeSlider != null)
            musicVolumeSlider.onValueChanged.AddListener(OnMusicVolumeChanged);
        if (sfxVolumeSlider != null)
            sfxVolumeSlider.onValueChanged.AddListener(OnSfxVolumeChanged);
        if (fullscreenToggle != null)
            fullscreenToggle.onValueChanged.AddListener(OnFullscreenChanged);
        if (vSyncToggle != null)
            vSyncToggle.onValueChanged.AddListener(OnVSyncChanged);
        if (resolutionDropdown != null)
        {
            BuildResolutionOptions();
            resolutionDropdown.onValueChanged.AddListener(OnResolutionChanged);
        }
        if (closeButton != null)
            closeButton.onClick.AddListener(Close);
        if (resetButton != null)
            resetButton.onClick.AddListener(ResetToDefaults);
        if (mainMenuButton != null)
            mainMenuButton.onClick.AddListener(ReturnToMainMenu);

        keybindPanel = panel.GetComponentInChildren<KeybindPanelController>(true);
        if (keybindPanel != null)
            keybindPanel.CloseSilently();

        panel.SetActive(false);
    }

    private void OnDestroy()
    {
        RestoreWorldPause();
        if (GameSettingsRuntime.Service != null)
            GameSettingsRuntime.Service.Changed -= OnSettingsChanged;
    }

    private void OnDisable()
    {
        RestoreWorldPause();
    }

    private void Update()
    {
        if (panel == null) return;

        bool escapePressed = Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame;
        bool startPressed = Gamepad.current != null && Gamepad.current.startButton.wasPressedThisFrame;

        if (panel.activeInHierarchy)
        {
            // 按键设置页盖在设置页上时，ESC 由按键页负责“取消改键/返回”，不直接关掉整个设置面板。
            if (KeybindPanelController.IsAnyOpen) return;
            if (escapePressed || startPressed) Close();
            return;
        }

        if (allowEscapeOpen && escapePressed && CanOpenFromEscape())
            Open();
    }

    /// <summary>
    /// ESC 打开设置前先看其他面板有没有占用输入：
    /// 地图/背包/对话/大厅面板/会话菜单开着时，由它们自己处理这次 ESC，设置不抢焦点。
    /// </summary>
    private static bool CanOpenFromEscape()
    {
        if (SupplyHud.IsShopOpen) return false;
        if (MissionMapUI.IsOpen || MissionMapUI.WasClosedThisFrame) return false;
        if (BagPanelController.IsOpen || BagPanelController.WasClosedThisFrame) return false;
        if (InteractionManager.IsAnyDialogOpen || InteractionManager.WasDialogClosedThisFrame) return false;
        if (LobbyBoardHud.IsBoardOpen) return false;
        if (LobbyInvitePanel.IsAnyOpen || LobbyInvitePanel.WasClosedThisFrame) return false;
        if (SessionMenuController.Instance != null && SessionMenuController.Instance.IsOpen) return false;
        return true;
    }

    /// <summary>给“设置”按钮的 OnClick 调用。</summary>
    public void Open()
    {
        if (panel == null || panel.activeSelf) return;
        IsAnyOpen = true;
        PauseWorldIfNeeded();
        Refresh();
        panel.SetActive(true);
    }

    public void Close()
    {
        if (keybindPanel != null)
            keybindPanel.CloseSilently();
        if (panel != null && panel.activeSelf)
        {
            closedFrame = Time.frameCount;
            panel.SetActive(false);
        }
        if (IsAnyOpen) IsAnyOpen = false;
        RestoreWorldPause();
    }

    /// <summary>
    /// 设置面板里的“主菜单”按钮：主菜单场景只收起设置；
    /// 大厅/任务场景复用会话菜单的返回流程，清理联机连接、暂停状态和未结算任务后再回主菜单。
    /// </summary>
    public void ReturnToMainMenu()
    {
        Close();
        if (SceneManager.GetActiveScene().name == "MainMenu")
            return;

        if (SessionMenuController.Instance != null)
        {
            SessionMenuController.Instance.ReturnToMainMenuFromButton();
            return;
        }

        Debug.LogWarning("[SettingsPanel] 当前场景没有 SessionMenuController，直接返回主菜单。", this);
        NetworkManager manager = NetworkManager.Singleton;
        if (manager != null && manager.IsListening)
            manager.Shutdown();
        MissionRunTracker.AbortCurrentRun();
        SceneManager.LoadScene("MainMenu");
    }

    /// <summary>只有任务内 Settinghost 勾了暂停、并且是单人 Host/离线时才冻结世界。</summary>
    private void PauseWorldIfNeeded()
    {
        if (!pauseSinglePlayerWorld || ownsWorldPause) return;
        if (!IsSoloWorld()) return;

        timeScaleBeforePause = Time.timeScale;
        Time.timeScale = 0f;
        ownsWorldPause = true;
    }

    private void RestoreWorldPause()
    {
        if (!ownsWorldPause) return;

        Time.timeScale = timeScaleBeforePause;
        ownsWorldPause = false;
    }

    private static bool IsSoloWorld()
    {
        NetworkManager manager = NetworkManager.Singleton;
        if (manager == null || !manager.IsListening) return true; // 离线场景按单人处理
        if (!manager.IsServer) return false; // 联机客机：世界由房主推进
        return manager.ConnectedClientsList == null || manager.ConnectedClientsList.Count <= 1;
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
        if (resolutionDropdown != null)
        {
            int index = resolutionOptions.IndexOf(new Vector2Int(settings.resolutionWidth, settings.resolutionHeight));
            if (index >= 0) resolutionDropdown.SetValueWithoutNotify(index);
        }
        refreshing = false;
    }

    /// <summary>
    /// 读取场景/预制体里的 TMP_Dropdown 选项（文字写成“宽 × 高”，例如 1920 × 1080），不覆盖场景里手摆的选项；
    /// 只有当前存档分辨率不在场景选项里时，才额外追加一项方便显示。
    /// </summary>
    private void BuildResolutionOptions()
    {
        resolutionOptions.Clear();

        List<TMP_Dropdown.OptionData> sceneOptions = resolutionDropdown.options;
        for (int i = 0; i < sceneOptions.Count; i++)
        {
            string label = sceneOptions[i] != null ? sceneOptions[i].text : string.Empty;
            if (TryParseResolution(label, out Vector2Int parsed))
            {
                resolutionOptions.Add(parsed);
            }
            else
            {
                resolutionOptions.Add(Vector2Int.zero);
                Debug.LogWarning("[SettingsPanel] 分辨率下拉选项“" + label + "”格式无法识别，请写成“宽 × 高”，例如 1920 × 1080。", this);
            }
        }

        GameSettings current = GameSettingsRuntime.Service.Current;
        Vector2Int saved = new Vector2Int(current.resolutionWidth, current.resolutionHeight);
        if (!resolutionOptions.Contains(saved))
        {
            resolutionOptions.Add(saved);
            resolutionDropdown.AddOptions(new List<string> { saved.x + " × " + saved.y });
        }
    }

    private static bool TryParseResolution(string label, out Vector2Int size)
    {
        size = Vector2Int.zero;
        if (string.IsNullOrEmpty(label)) return false;

        string[] parts = label.Split(new[] { '×', 'x', 'X' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2) return false;
        if (!int.TryParse(parts[0].Trim(), out int width) || !int.TryParse(parts[1].Trim(), out int height)) return false;
        if (width <= 0 || height <= 0) return false;

        size = new Vector2Int(width, height);
        return true;
    }

    private void OnResolutionChanged(int index)
    {
        if (refreshing) return;
        if (index < 0 || index >= resolutionOptions.Count) return;

        Vector2Int size = resolutionOptions[index];
        if (size.x <= 0 || size.y <= 0) return;
        GameSettings next = GameSettingsRuntime.Service.Current.Clone();
        next.resolutionWidth = size.x;
        next.resolutionHeight = size.y;
        GameSettingsRuntime.Service.Commit(next);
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
}

