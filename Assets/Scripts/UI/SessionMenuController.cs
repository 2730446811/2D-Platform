using System.Collections;
using TMPro;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// 游戏内 ESC 会话菜单：继续游戏、返回主菜单、退出游戏。
/// 单机暂停世界；联机由服务器推进世界，只显示菜单，不冻结时间。
/// </summary>
public sealed class SessionMenuController : MonoBehaviour
{
    public static SessionMenuController Instance { get; private set; }
    public static bool IsReturningToMainMenu { get; private set; }
    public bool IsOpen => isOpen;

    [SerializeField] private GameObject panel;
    [SerializeField] private TextMeshProUGUI titleText;
    [SerializeField] private TextMeshProUGUI modeText;
    [SerializeField] private Button resumeButton;
    [SerializeField] private Button mainMenuButton;
    [SerializeField] private Button quitButton;

    private Button settingsButton;
    private bool isOpen;
    private bool returning;
    private bool ownsTimeScale;
    private float timeScaleBeforePause = 1f;

    private static bool IsGameScene(string sceneName)
    {
        return sceneName == "Main" || sceneName == "LobbyRoom" || sceneName == "Mission";
    }

    private bool IsOnlineSession()
    {
        NetworkManager manager = NetworkManager.Singleton;
        return manager != null && manager.IsListening;
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        if (transform.parent == null)
        {
            DontDestroyOnLoad(gameObject);
        }

        if (resumeButton != null) resumeButton.onClick.AddListener(CloseMenu);
        if (mainMenuButton != null) mainMenuButton.onClick.AddListener(ReturnToMainMenuFromButton);
        if (quitButton != null) quitButton.onClick.AddListener(QuitGame);
        EnsureSettingsButton();

        SceneManager.sceneLoaded += HandleSceneLoaded;
        if (panel != null) panel.SetActive(false);
    }

    private void OnDestroy()
    {
        SceneManager.sceneLoaded -= HandleSceneLoaded;
        if (Instance == this)
        {
            Instance = null;
        }
    }

    private void Update()
    {
        if (returning || panel == null) return;
        if (!IsGameScene(SceneManager.GetActiveScene().name))
        {
            // 回到主菜单后如果还残留着暂停面板，主动收掉，避免它盖住主菜单。
            if (isOpen || panel.activeSelf) CloseMenu();
            return;
        }
        // 游戏内 ESC / B 已统一交给 SupplyHud 的三标签菜单；
        // 旧的暂停面板不再由按键打开，避免 ESC 与商店/背包抢输入。
        // 这里只负责把可能残留的旧面板收掉。
        if (isOpen || panel.activeSelf) CloseMenu();
    }

    private void OpenMenu()
    {
        if (panel == null || isOpen) return;

        isOpen = true;
        panel.SetActive(true);

        bool online = IsOnlineSession();
        ownsTimeScale = !online;
        if (ownsTimeScale)
        {
            timeScaleBeforePause = Time.timeScale;
            Time.timeScale = 0f;
        }

        if (titleText != null)
            titleText.text = online ? "游戏菜单（联机）" : "游戏已暂停";
        if (modeText != null)
            modeText.text = online ? "联机进行中：世界不会暂停" : "按 ESC 或点下方按钮继续";
    }

    /// <summary>
    /// 暂停菜单原本只有“继续/返回主菜单/退出”。运行时复制“继续”按钮补一个“设置”，
    /// 避免改四个场景里的 SessionMenu 预制体；设置界面本身由常驻 RuntimeSettingsOverlay 提供。
    /// </summary>
    private void EnsureSettingsButton()
    {
        if (settingsButton != null || resumeButton == null || resumeButton.transform.parent == null)
            return;

        Transform parent = resumeButton.transform.parent;
        Transform existing = parent.Find("SettingsMenuButton");
        if (existing != null)
        {
            settingsButton = existing.GetComponent<Button>();
            return;
        }

        GameObject clone = Instantiate(resumeButton.gameObject, parent, false);
        clone.name = "SettingsMenuButton";
        settingsButton = clone.GetComponent<Button>();
        if (settingsButton != null)
        {
            settingsButton.onClick = new Button.ButtonClickedEvent();
            settingsButton.onClick.AddListener(OpenSettingsFromSessionMenu);
        }

        TMP_Text label = clone.GetComponentInChildren<TMP_Text>(true);
        if (label != null) label.text = "设置";
        else
        {
            Text legacyLabel = clone.GetComponentInChildren<Text>(true);
            if (legacyLabel != null) legacyLabel.text = "设置";
        }

        // 四个按钮均匀排在标题下方，底部页脚仍留在 560 高的窗口内。
        SetAnchoredY(resumeButton.transform, -150f);
        SetAnchoredY(clone.transform, -238f);
        if (mainMenuButton != null) SetAnchoredY(mainMenuButton.transform, -326f);
        if (quitButton != null) SetAnchoredY(quitButton.transform, -414f);
    }

    private static void SetAnchoredY(Transform target, float y)
    {
        RectTransform rect = target as RectTransform;
        if (rect != null)
            rect.anchoredPosition = new Vector2(rect.anchoredPosition.x, y);
    }

    private void OpenSettingsFromSessionMenu()
    {
        // 设置打开期间先收起暂停菜单；关闭设置后恢复同一张菜单，仍保持原来的暂停状态。
        if (panel != null) panel.SetActive(false);

        if (RuntimeSettingsOverlay.Instance == null ||
            !RuntimeSettingsOverlay.Instance.Open(RestorePanelAfterSettings))
        {
            if (panel != null) panel.SetActive(true);
            Debug.LogWarning("[SessionMenu] 常驻设置面板尚未准备好，无法打开设置。");
        }
    }

    private void RestorePanelAfterSettings()
    {
        if (isOpen && panel != null)
            panel.SetActive(true);
    }

    private void CloseMenu()
    {
        if (panel != null) panel.SetActive(false);
        isOpen = false;

        if (ownsTimeScale)
        {
            Time.timeScale = timeScaleBeforePause;
            ownsTimeScale = false;
        }
    }

    private void HandleSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        // 回到主菜单时复位返回状态；换场景（例如联机时房主开始任务）时收起菜单。
        if (scene.name == "MainMenu")
        {
            returning = false;
            IsReturningToMainMenu = false;
        }

        if (isOpen || (panel != null && panel.activeSelf))
        {
            isOpen = false;
            if (panel != null) panel.SetActive(false);
            if (ownsTimeScale)
            {
                Time.timeScale = timeScaleBeforePause;
                ownsTimeScale = false;
            }
        }
    }

    public void ReturnToMainMenuFromButton()
    {
        if (returning) return;
        StartCoroutine(ReturnToMainMenuRoutine());
    }

    public void ReturnToMainMenuAfterDisconnect()
    {
        if (returning) return;
        StartCoroutine(ReturnToMainMenuRoutine());
    }

    private IEnumerator ReturnToMainMenuRoutine()
    {
        returning = true;
        IsReturningToMainMenu = true;
        isOpen = false;
        ownsTimeScale = false;
        Time.timeScale = 1f;
        if (panel != null) panel.SetActive(false);

        // 先让菜单按钮的这次点击完全结束，再 Shutdown 和换场景。
        yield return null;

        NetworkManager manager = NetworkManager.Singleton;
        if (manager != null && manager.IsListening)
        {
            manager.Shutdown();

            // 给连接断开通知与 NetworkSceneManager 一点收尾时间；最多等 3 秒。
            float deadline = Time.realtimeSinceStartup + 3f;
            while (manager != null && manager.IsListening && Time.realtimeSinceStartup < deadline)
                yield return null;
            yield return null;
        }

        manager = NetworkManager.Singleton;
        if (manager != null)
        {
            Destroy(manager.gameObject);
            yield return null;
        }

        // 在 Mission 中途回主菜单时不能留下 running 的任务，否则之后进入
        // LobbyRoom 会被 MissionRunTracker 的 sceneLoaded 当作撤离成功。
        MissionRunTracker.AbortCurrentRun();
        SceneManager.LoadScene("MainMenu");
    }

    /// <summary>供新的游戏内统一菜单的“退出游戏”按钮调用。</summary>
    public void QuitGame()
    {
        Time.timeScale = 1f;
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }
}
