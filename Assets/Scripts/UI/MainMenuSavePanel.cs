using System;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// 主菜单的存档系统面板。面板只展示最近一次自动存档的摘要和 Load 按钮，
/// 不提供手动存档、删除或覆盖操作；读取后直接进入单人 Host 的 Mission。
/// 运行时用 UGUI 创建，不改 MainMenu.unity。
/// </summary>
[DisallowMultipleComponent]
public sealed class MainMenuSavePanel : MonoBehaviour
{
    private const int PanelSortingOrder = 31000;

    private MainMenuController controller;
    private GameObject rootPanel;
    private Button loadButton;
    private TextMeshProUGUI loadLabel;
    private TextMeshProUGUI infoText;
    private bool isOpen;

    public static MainMenuSavePanel EnsureExists(MainMenuController controller, Button template)
    {
        MainMenuSavePanel existing = FindAnyObjectByType<MainMenuSavePanel>(FindObjectsInactive.Include);
        if (existing != null)
        {
            existing.controller = controller;
            return existing;
        }
        return Create(controller, template);
    }

    private static MainMenuSavePanel Create(MainMenuController controller, Button template)
    {
        GameObject canvasObject = new GameObject("MainMenuSaveCanvas");
        Canvas canvas = canvasObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = PanelSortingOrder;
        canvas.pixelPerfect = false;

        CanvasScaler scaler = canvasObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;
        canvasObject.AddComponent<GraphicRaycaster>();

        MainMenuSavePanel panel = canvasObject.AddComponent<MainMenuSavePanel>();
        panel.controller = controller;
        panel.BuildUi(template);
        return panel;
    }

    private void BuildUi(Button template)
    {
        TMP_FontAsset font = null;
        if (template != null)
        {
            TMP_Text templateLabel = template.GetComponentInChildren<TMP_Text>(true);
            if (templateLabel != null) font = templateLabel.font;
        }
        if (font == null)
            font = UnityEngine.Object.FindAnyObjectByType<TMP_Text>(FindObjectsInactive.Include)?.font;
        if (font == null)
            font = TMP_Settings.defaultFontAsset;

        // 全屏压暗层：同时拦截背后的主菜单按钮点击。
        GameObject rootObject = new GameObject("MainMenuSavePanel", typeof(RectTransform), typeof(Image));
        rootObject.transform.SetParent(transform, false);
        Image dim = rootObject.GetComponent<Image>();
        dim.color = new Color(0f, 0f, 0f, 0.72f);
        dim.raycastTarget = true;
        RectTransform rootRect = rootObject.GetComponent<RectTransform>();
        rootRect.anchorMin = Vector2.zero;
        rootRect.anchorMax = Vector2.one;
        rootRect.offsetMin = Vector2.zero;
        rootRect.offsetMax = Vector2.zero;
        rootPanel = rootObject;

        GameObject windowObject = new GameObject("Window", typeof(RectTransform), typeof(Image));
        windowObject.transform.SetParent(rootObject.transform, false);
        Image windowImage = windowObject.GetComponent<Image>();
        windowImage.color = new Color(0.075f, 0.10f, 0.15f, 0.99f);
        windowImage.raycastTarget = true;
        RectTransform windowRect = windowObject.GetComponent<RectTransform>();
        windowRect.anchorMin = new Vector2(0.5f, 0.5f);
        windowRect.anchorMax = new Vector2(0.5f, 0.5f);
        windowRect.pivot = new Vector2(0.5f, 0.5f);
        windowRect.anchoredPosition = Vector2.zero;
        windowRect.sizeDelta = new Vector2(620f, 460f);
        Outline outline = windowObject.AddComponent<Outline>();
        outline.effectColor = new Color(0.42f, 0.54f, 0.76f, 0.75f);
        outline.effectDistance = new Vector2(2f, -2f);

        TextMeshProUGUI title = CreateText(windowObject.transform, "Title", "存档系统", 42f,
            new Color(0.94f, 0.96f, 1f, 1f), font);
        Center(title.rectTransform, new Vector2(0f, 172f), new Vector2(560f, 52f));

        infoText = CreateText(windowObject.transform, "SaveInfo", "", 26f,
            new Color(0.82f, 0.88f, 0.96f, 1f), font);
        Center(infoText.rectTransform, new Vector2(0f, 68f), new Vector2(560f, 140f));
        infoText.lineSpacing = 6f;

        loadButton = CreateButton(windowObject.transform, "LoadButton", "Load",
            new Vector2(0f, -58f), new Vector2(320f, 68f),
            new Color(0.17f, 0.43f, 0.86f, 1f),
            new Color(0.25f, 0.55f, 0.98f, 1f),
            new Color(0.12f, 0.33f, 0.70f, 1f),
            new Color(0.22f, 0.25f, 0.30f, 1f),
            32f, font, out loadLabel);
        loadButton.onClick.AddListener(HandleLoadClicked);

        Button closeButton = CreateButton(windowObject.transform, "CloseButton", "关闭",
            new Vector2(0f, -144f), new Vector2(190f, 48f),
            new Color(0.24f, 0.29f, 0.36f, 1f),
            new Color(0.32f, 0.38f, 0.47f, 1f),
            new Color(0.18f, 0.22f, 0.28f, 1f),
            new Color(0.18f, 0.21f, 0.25f, 1f),
            24f, font, out _);
        closeButton.onClick.AddListener(Close);

        TextMeshProUGUI hint = CreateText(windowObject.transform, "Hint",
            "Load 会进入上一次保存的进度，不会修改存档。", 20f,
            new Color(0.62f, 0.70f, 0.81f, 1f), font);
        Center(hint.rectTransform, new Vector2(0f, -197f), new Vector2(560f, 28f));

        rootObject.SetActive(false);
    }

    private static TextMeshProUGUI CreateText(Transform parent, string name, string content,
        float fontSize, Color color, TMP_FontAsset font)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        TextMeshProUGUI text = go.AddComponent<TextMeshProUGUI>();
        if (font != null) text.font = font;
        text.text = content;
        text.fontSize = fontSize;
        text.color = color;
        text.alignment = TextAlignmentOptions.Center;
        text.raycastTarget = false;
        return text;
    }

    private static Button CreateButton(Transform parent, string name, string caption,
        Vector2 anchoredPosition, Vector2 size, Color normalColor, Color highlightedColor,
        Color pressedColor, Color disabledColor, float fontSize, TMP_FontAsset font,
        out TextMeshProUGUI label)
    {
        GameObject go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        Center((RectTransform)go.transform, anchoredPosition, size);

        Image background = go.GetComponent<Image>();
        background.color = Color.white;
        Button button = go.AddComponent<Button>();
        button.targetGraphic = background;

        ColorBlock colors = button.colors;
        colors.normalColor = normalColor;
        colors.highlightedColor = highlightedColor;
        colors.pressedColor = pressedColor;
        colors.selectedColor = highlightedColor;
        colors.disabledColor = disabledColor;
        colors.colorMultiplier = 1f;
        colors.fadeDuration = 0.08f;
        button.colors = colors;

        label = CreateText(go.transform, "Label", caption, fontSize, Color.white, font);
        RectTransform labelRect = label.rectTransform;
        labelRect.anchorMin = Vector2.zero;
        labelRect.anchorMax = Vector2.one;
        labelRect.offsetMin = Vector2.zero;
        labelRect.offsetMax = Vector2.zero;
        return button;
    }

    private static void Center(RectTransform rect, Vector2 anchoredPosition, Vector2 size)
    {
        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = anchoredPosition;
        rect.sizeDelta = size;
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
        if (loadLabel != null)
            loadLabel.color = hasSave ? Color.white : new Color(0.78f, 0.82f, 0.88f, 0.6f);

        if (!hasSave)
        {
            infoText.text = "没有可读取的存档。\n开始新的单人任务后，系统会在波次触发前后自动保存。";
            return;
        }

        MissionOneFlow.MissionStage stage = (MissionOneFlow.MissionStage)data.stage;
        int totalSeconds = Mathf.Max(0, Mathf.FloorToInt(data.runElapsedSeconds));
        string elapsed = (totalSeconds / 60).ToString("00") + ":" + (totalSeconds % 60).ToString("00");
        infoText.text = "上次存档：" + MissionSaveSystem.StageLabel(stage)
            + "\n用时 " + elapsed + "  ·  击杀 " + data.runKills + "  ·  金币 " + data.runCoins
            + "\n保存于 " + FormatSavedAt(data.savedAtUnixSeconds);
    }

    private static string FormatSavedAt(long unixSeconds)
    {
        if (unixSeconds <= 0) return "未知";
        try
        {
            return DateTimeOffset.FromUnixTimeSeconds(unixSeconds).ToLocalTime().ToString("yyyy-MM-dd HH:mm");
        }
        catch (ArgumentOutOfRangeException)
        {
            return "未知";
        }
    }

    private void Update()
    {
        if (!isOpen) return;
        if (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame)
            Close();
    }
}
