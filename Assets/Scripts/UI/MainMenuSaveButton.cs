using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// 主菜单的“存档”入口。运行时复制现有 PlayButton 的样式，不修改 MainMenu.unity；
/// 点击后只打开主菜单存档面板，由 Load 读取最近一次自动存档。
/// </summary>
public static class MainMenuSaveButton
{
    private const string SaveButtonName = "SaveMenuButton";

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        SceneManager.sceneLoaded -= HandleSceneLoaded;
        SceneManager.sceneLoaded += HandleSceneLoaded;
        TryInstall(SceneManager.GetActiveScene());
    }

    private static void HandleSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        // 回到主菜单时清掉旧的读取意图；磁盘上的检查点不动，Load 仍可再次读取。
        if (scene.name == "MainMenu")
            MissionSaveSystem.CancelContinueRequest();

        TryInstall(scene);
    }

    private static void TryInstall(Scene scene)
    {
        if (!scene.IsValid() || scene.name != "MainMenu") return;

        MainMenuController controller = Object.FindAnyObjectByType<MainMenuController>();
        if (controller == null) return;

        Button playButton = FindPlayButton(controller);
        if (playButton == null)
        {
            Debug.LogWarning("[MainMenuSaveButton] 没有找到调用 OpenLobby 的 PlayButton，主菜单存档入口未创建。");
            return;
        }

        MainMenuSavePanel panel = MainMenuSavePanel.EnsureExists(controller, playButton);
        if (panel == null)
        {
            Debug.LogWarning("[MainMenuSaveButton] 存档面板创建失败，主菜单存档入口未创建。");
            return;
        }

        Button saveButton = FindSaveButton(scene);
        if (saveButton == null)
        {
            GameObject clone = Object.Instantiate(playButton.gameObject, playButton.transform.parent);
            clone.name = SaveButtonName;

            saveButton = clone.GetComponent<Button>();
            if (saveButton == null) saveButton = clone.AddComponent<Button>();

            RectTransform playRect = playButton.GetComponent<RectTransform>();
            RectTransform saveRect = clone.GetComponent<RectTransform>();
            if (playRect != null && saveRect != null)
            {
                const float spacing = 10f;
                saveRect.anchoredPosition = playRect.anchoredPosition +
                                            new Vector2(0f, playRect.sizeDelta.y + spacing);
            }

            clone.transform.SetSiblingIndex(playButton.transform.GetSiblingIndex());
            clone.SetActive(true);
        }

        ConfigureButton(saveButton, panel);
        ApplyLeftColumnLayout(scene, playButton, saveButton);
        Debug.Log("[MainMenuSaveButton] 已显示主菜单“存档”入口；面板只提供 Load，读取最近一次自动存档。");
    }

    /// <summary>主菜单的三个入口统一靠左竖排：开始、存档、设置。</summary>
    private static void ApplyLeftColumnLayout(Scene scene, Button playButton, Button saveButton)
    {
        Button settingsButton = FindButton(scene, "SettingsButton");
        const float leftX = 156f;
        PlaceLeft(playButton, leftX, 74f);
        PlaceLeft(saveButton, leftX, -22f);
        PlaceLeft(settingsButton, leftX, -118f);
    }

    private static void PlaceLeft(Button button, float x, float y)
    {
        if (button == null) return;
        RectTransform rect = button.GetComponent<RectTransform>();
        if (rect == null) return;
        rect.anchorMin = new Vector2(0f, 0.5f);
        rect.anchorMax = new Vector2(0f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = new Vector2(x, y);
    }

    private static void ConfigureButton(Button button, MainMenuSavePanel panel)
    {
        if (button == null || panel == null) return;

        // 复制品原来绑定的是持久化的 OpenLobby 回调，先替换成新的空事件再挂存档面板。
        button.onClick = new Button.ButtonClickedEvent();
        button.onClick.AddListener(panel.Open);
        button.interactable = true;

        Text label = button.GetComponentInChildren<Text>(true);
        if (label != null) label.text = "存档";
        TMP_Text tmpLabel = button.GetComponentInChildren<TMP_Text>(true);
        if (tmpLabel != null) tmpLabel.text = "存档";
    }

    private static Button FindSaveButton(Scene scene)
    {
        return FindButton(scene, SaveButtonName);
    }

    private static Button FindButton(Scene scene, string buttonName)
    {
        Button[] buttons = Object.FindObjectsByType<Button>(FindObjectsInactive.Include);
        foreach (Button button in buttons)
        {
            if (button != null && button.gameObject.scene == scene && button.name == buttonName)
                return button;
        }
        return null;
    }

    private static Button FindPlayButton(MainMenuController controller)
    {
        Button[] buttons = Object.FindObjectsByType<Button>(FindObjectsInactive.Include);
        foreach (Button button in buttons)
        {
            if (button == null || button.onClick == null) continue;
            int count = button.onClick.GetPersistentEventCount();
            for (int i = 0; i < count; i++)
            {
                if (button.onClick.GetPersistentTarget(i) == controller &&
                    button.onClick.GetPersistentMethodName(i) == "OpenLobby")
                    return button;
            }
        }
        return null;
    }
}
