using System;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// 常驻设置面板：从主菜单第一次打开时复制现有主菜单设置界面，之后跨场景保留。
/// 游戏内暂停菜单与主菜单共用它；不依赖场景里某个设置对象还活着。
/// </summary>
[DisallowMultipleComponent]
public sealed class RuntimeSettingsOverlay : MonoBehaviour
{
    // Canvas.sortingOrder 是 16 位有符号值（上限 32767）；60000 会溢出回绕，
    // 结果设置面板反而排到主菜单/会话菜单（30000）下面。这里取 32000，保证始终最上层。
    private const int OverlaySortingOrder = 32000;
    private const string MainMenuSettingsButtonName = "SettingsButton";

    public static RuntimeSettingsOverlay Instance { get; private set; }

    public static bool IsOpen => Instance != null && Instance.isOpen;
    public static bool WasClosedThisFrame =>
        Instance != null && Instance.closedFrame == Time.frameCount;

    private Canvas overlayCanvas;
    private GameObject panel;
    private SettingsPanelController controller;
    private bool isOpen;
    private int closedFrame = -1;
    private Action onClosed;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        SceneManager.sceneLoaded -= HandleSceneLoaded;
        SceneManager.sceneLoaded += HandleSceneLoaded;
        HandleSceneLoaded(SceneManager.GetActiveScene(), LoadSceneMode.Single);
    }

    private static void HandleSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        // 在线联机时场景可能被别人启动；切换场景必须收起设置，不能让常驻弹层挡住新场景。
        if (Instance != null && Instance.isOpen)
            Instance.CloseOverlay(false);

        if (scene.name != "MainMenu")
            return;

        EnsureOverlay(scene);
        BindMainMenuButton(scene);
    }

    private static void EnsureOverlay(Scene scene)
    {
        if (Instance != null)
            return;

        SettingsPanelController template = null;
        SettingsPanelController[] candidates =
            FindObjectsByType<SettingsPanelController>(FindObjectsInactive.Include);
        foreach (SettingsPanelController candidate in candidates)
        {
            if (candidate != null && candidate.gameObject.scene == scene)
            {
                template = candidate;
                break;
            }
        }

        if (template == null || template.panel == null)
        {
            Debug.LogWarning("[RuntimeSettings] 主菜单里没有找到可复制的设置面板，游戏内设置暂不可用。");
            return;
        }

        Canvas sourceCanvas = template.panel.GetComponentInParent<Canvas>();
        CanvasScaler sourceScaler = template.GetComponentInParent<CanvasScaler>();

        GameObject canvasObject = new GameObject("RuntimeSettingsCanvas");
        DontDestroyOnLoad(canvasObject);

        Canvas canvas = canvasObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = OverlaySortingOrder;
        canvas.pixelPerfect = false;

        CanvasScaler scaler = canvasObject.AddComponent<CanvasScaler>();
        if (sourceScaler != null)
        {
            scaler.uiScaleMode = sourceScaler.uiScaleMode;
            scaler.referenceResolution = sourceScaler.referenceResolution;
            scaler.screenMatchMode = sourceScaler.screenMatchMode;
            scaler.matchWidthOrHeight = sourceScaler.matchWidthOrHeight;
            scaler.referencePixelsPerUnit = sourceScaler.referencePixelsPerUnit;
            scaler.scaleFactor = sourceScaler.scaleFactor;
        }
        canvasObject.AddComponent<GraphicRaycaster>();

        // 源面板可能是激活或隐藏状态；复制品先保持隐藏，由自己的控制器管理显隐。
        GameObject panelClone = Instantiate(template.panel, canvasObject.transform, false);
        panelClone.name = "RuntimeSettingsPanel";
        panelClone.SetActive(false);

        Transform window = panelClone.transform.Find("SettingsWindow");
        if (window == null)
        {
            Debug.LogWarning("[RuntimeSettings] 设置面板缺少 SettingsWindow，游戏内设置未创建。");
            Destroy(canvasObject);
            return;
        }

        GameObject host = new GameObject("RuntimeSettingsController");
        host.SetActive(false);
        host.transform.SetParent(canvasObject.transform, false);
        SettingsPanelController runtimeController = host.AddComponent<SettingsPanelController>();
        runtimeController.panel = panelClone;
        runtimeController.masterVolumeSlider = FindIn<Slider>(window, "MasterVolumeSlider");
        runtimeController.masterVolumeValueText = FindIn<TMP_Text>(window, "MasterVolueText");
        runtimeController.fullscreenToggle = FindIn<Toggle>(window, "FullscreenToggle");
        runtimeController.vSyncToggle = FindIn<Toggle>(window, "VsyncToggle");
        runtimeController.musicVolumeSlider = FindIn<Slider>(window, "MusicVolumeSlider");
        runtimeController.sfxVolumeSlider = FindIn<Slider>(window, "SfxVolumeSlider");
        runtimeController.musicVolumeValueText = FindIn<TMP_Text>(window, "MusicVolumeValue");
        runtimeController.sfxVolumeValueText = FindIn<TMP_Text>(window, "SfxVolumeValue");
        runtimeController.closeButton = FindIn<Button>(window, "CloseButton");
        runtimeController.resetButton = FindIn<Button>(window, "ResetButton");
        host.SetActive(true);

        RuntimeSettingsOverlay overlay = canvasObject.AddComponent<RuntimeSettingsOverlay>();
        overlay.overlayCanvas = canvas;
        overlay.panel = panelClone;
        overlay.controller = runtimeController;
        Instance = overlay;

        if (runtimeController.closeButton != null)
            runtimeController.closeButton.onClick.AddListener(overlay.HandleCloseButtonClicked);

        Debug.Log("[RuntimeSettings] 已创建跨场景设置面板（复制自主菜单设置界面）。");
    }

    private static T FindIn<T>(Transform root, string childName) where T : Component
    {
        if (root == null) return null;
        Transform child = root.Find(childName);
        return child != null ? child.GetComponent<T>() : null;
    }

    private static void BindMainMenuButton(Scene scene)
    {
        if (Instance == null)
            return;

        Button[] buttons = FindObjectsByType<Button>(FindObjectsInactive.Include);
        foreach (Button button in buttons)
        {
            if (button == null || button.gameObject.scene != scene ||
                button.name != MainMenuSettingsButtonName)
                continue;

            // 原来的按钮绑定场景里 SettingsPanelController.Open。换成常驻面板的入口，
            // 这样从任务返回主菜单后，不依赖该场景对象的状态也能正常打开设置。
            button.onClick = new Button.ButtonClickedEvent();
            button.onClick.AddListener(Instance.OpenFromMainMenu);
        }
    }

    public void OpenFromMainMenu()
    {
        Open();
    }

    /// <summary>
    /// 打开常驻设置面板。onClosed 在面板真正关闭时调用一次（用于恢复暂停菜单）。
    /// 返回 false 表示设置界面没有准备好。
    /// </summary>
    public bool Open(Action closedCallback = null)
    {
        if (controller == null || panel == null || controller.panel == null)
            return false;
        if (isOpen)
            return true;

        isOpen = true;
        onClosed = closedCallback;
        controller.Open();
        UiAssetSkin.ApplySettingsBackdrop(panel.transform,
            SceneManager.GetActiveScene().name == "MainMenu");
        return true;
    }

    private void HandleCloseButtonClicked()
    {
        if (!isOpen)
            return;
        FinishClose(true);
    }

    private void CloseOverlay(bool invokeCallback)
    {
        if (!isOpen)
            return;
        FinishClose(invokeCallback);
    }

    private void FinishClose(bool invokeCallback)
    {
        isOpen = false;
        closedFrame = Time.frameCount;
        if (controller != null)
            controller.Close();

        Action callback = onClosed;
        onClosed = null;
        if (invokeCallback)
            callback?.Invoke();
    }

    private void Update()
    {
        if (!isOpen)
            return;

        bool escapePressed = Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame;
        bool startPressed = Gamepad.current != null && Gamepad.current.startButton.wasPressedThisFrame;
        if (escapePressed || startPressed)
            FinishClose(true);
    }

    private void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
    }
}
