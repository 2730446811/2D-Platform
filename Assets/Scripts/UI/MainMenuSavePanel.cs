using System;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// 主菜单的存档面板控制器。面板本身是场景里手工搭好的 UGUI 对象（不再用代码生成界面），
/// 这个脚本只负责：打开/关闭显隐、把存档摘要填进文字、按“有没有可读存档”控制 Load 按钮能不能点。
/// 建议挂在常驻对象上（例如 Canvas，和 AchievementPanelController 放一起），不要挂在会被隐藏的面板自己身上。
/// </summary>
[DisallowMultipleComponent]
public sealed class MainMenuSavePanel : MonoBehaviour
{
    [Header("引用（从 Hierarchy 把对应对象拖进来）")]
    public GameObject rootPanel;      // 存档面板根对象（全屏压暗层 + 窗口），打开时激活、关闭时隐藏
    public Button loadButton;         // “Load”按钮（不可点时的颜色由 Button 自己的 Disabled Color 控制）
    public TMP_Text infoText;         // 中间文字：存档摘要 / 没有存档时的提示（场景里写好的默认提示会保留）
    public Button closeButton;        // “关闭”按钮

    [Header("文案配置")]
    [Tooltip("主菜单存档面板所有玩家可见说明的唯一入口：Project 窗口打开 Assets/Resources/Config/GameTextConfig.asset 修改")]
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

    private MainMenuController controller;
    private string sceneInfoText;
    private bool isOpen;

    private void Awake()
    {
        if (rootPanel == null || rootPanel == gameObject)
        {
            Debug.LogError("[MainMenuSavePanel] 请把存档面板根对象拖到 Root Panel 字段；这个脚本要挂在常驻对象（例如 Canvas）上，不要挂在面板自己身上。", this);
            enabled = false;
            return;
        }

        if (loadButton != null) loadButton.onClick.AddListener(HandleLoadClicked);
        if (closeButton != null) closeButton.onClick.AddListener(Close);
        if (infoText != null) sceneInfoText = infoText.text;
        if (TextConfig == null)
            Debug.LogWarning("[MainMenuSavePanel] 未找到 Assets/Resources/Config/GameTextConfig.asset，存档摘要将不会显示。", this);

        // 运行时默认关闭（编辑器场景里可以保持激活方便摆位置）
        Close();
    }

    public void Open()
    {
        if (rootPanel == null) return;
        if (controller == null)
            controller = FindAnyObjectByType<MainMenuController>();
        isOpen = true;
        RefreshInfo();
        rootPanel.SetActive(true);
    }

    public void Close()
    {
        isOpen = false;
        if (rootPanel != null) rootPanel.SetActive(false);
    }

    private void HandleLoadClicked()
    {
        if (controller == null)
            controller = FindAnyObjectByType<MainMenuController>();
        if (controller == null || !MissionSaveSystem.HasResumableSave())
        {
            RefreshInfo();
            return;
        }

        Close();
        controller.LoadSavedGame();
    }

    private void RefreshInfo()
    {
        if (loadButton == null || infoText == null) return;

        bool hasSave = MissionSaveSystem.TryGetResumableSave(out MissionSaveData data);
        loadButton.interactable = hasSave;

        if (!hasSave)
        {
            infoText.text = sceneInfoText;
            return;
        }

        MissionOneFlow.MissionStage stage = (MissionOneFlow.MissionStage)data.stage;
        int totalSeconds = Mathf.Max(0, Mathf.FloorToInt(data.runElapsedSeconds));
        string elapsed = (totalSeconds / 60).ToString("00") + ":" + (totalSeconds % 60).ToString("00");
        GameTextConfig cfg = TextConfig;
        infoText.text = FormatText(cfg?.savePanelSummaryFormat,
            MissionSaveSystem.StageLabel(stage),
            elapsed,
            data.runKills,
            data.runCoins,
            FormatSavedAt(data.savedAtUnixSeconds, cfg?.savePanelSavedAtUnknown));
    }

    private static string FormatSavedAt(long unixSeconds, string unknownText)
    {
        string unknown = unknownText ?? string.Empty;
        if (unixSeconds <= 0) return unknown;
        try
        {
            return DateTimeOffset.FromUnixTimeSeconds(unixSeconds).ToLocalTime().ToString("yyyy-MM-dd HH:mm");
        }
        catch (ArgumentOutOfRangeException)
        {
            return unknown;
        }
    }

    private static string FormatText(string format, params object[] args)
    {
        if (string.IsNullOrEmpty(format)) return string.Empty;
        try
        {
            return string.Format(format, args);
        }
        catch (FormatException)
        {
            Debug.LogWarning("[MainMenuSavePanel] GameTextConfig 文案占位符格式有误：" + format);
            return format;
        }
    }

    private void Update()
    {
        if (!isOpen) return;
        if (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame)
            Close();
    }
}