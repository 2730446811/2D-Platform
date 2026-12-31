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
    [SerializeField] private Button settingsButton;
    [SerializeField] private Button mainMenuButton;
    [SerializeField] private Button quitButton;

    [Header("返回主菜单黑屏")]
    [Tooltip("黑幕淡出 / 淡入时长（秒），使用不受暂停影响的时间。")]
    [SerializeField, Min(0.05f)] private float fadeDuration = 0.25f;
    [Tooltip("SessionMenu 根 Canvas 下的全屏黑幕 CanvasGroup，由预制体绑定。")]
    [SerializeField] private CanvasGroup fadeCanvasGroup;

    private bool isOpen;
    private bool returning;
    private bool ownsTimeScale;
    private float timeScaleBeforePause = 1f;

    private static bool IsGameScene(string sceneName)
    {
        return sceneName == "LobbyRoom" || sceneName == "Mission";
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
        if (settingsButton != null) settingsButton.onClick.AddListener(OpenSettingsFromSessionMenu);
        if (mainMenuButton != null) mainMenuButton.onClick.AddListener(ReturnToMainMenuFromButton);
        if (quitButton != null) quitButton.onClick.AddListener(QuitGame);

        SceneManager.sceneLoaded += HandleSceneLoaded;
        if (panel != null) panel.SetActive(false);
        if (fadeCanvasGroup != null)
        {
            fadeCanvasGroup.alpha = 0f;
            fadeCanvasGroup.interactable = false;
            fadeCanvasGroup.blocksRaycasts = false;
        }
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

    /// <summary>打开当前场景里真实摆好的设置面板（SettingHost / SettingsPanelController）。</summary>
    public void OpenSettingsFromSessionMenu()
    {
        SettingsPanelController controller =
            FindAnyObjectByType<SettingsPanelController>(FindObjectsInactive.Include);
        if (controller == null)
        {
            Debug.LogWarning("[SessionMenu] 当前场景没有真实的设置面板（SettingsPanelController）。");
            return;
        }

        // 设置打开期间先收起暂停菜单；关闭设置后恢复同一张菜单。
        if (panel != null) panel.SetActive(false);
        controller.Open();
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

            // 从游戏内返回主菜单时，黑幕会跨场景保留；主菜单显示后淡入揭示画面。
            if (fadeCanvasGroup != null && fadeCanvasGroup.alpha > 0.001f)
                StartCoroutine(FadeTo(0f));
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

        // 先让菜单按钮的这次点击完全结束，再用黑幕盖住整个画面，避免断线/销毁网络对象时闪回场景。
        yield return null;
        yield return FadeTo(1f);

        NetworkManager manager = NetworkManager.Singleton;
        if (manager != null && manager.IsListening)
        {
            // 房主 Shutdown 会通知所有客户端断开；客户端收到断线回调后也走本流程黑屏回主菜单。
            // 客户端主动返回时只断开自己，房主和其他玩家继续游戏。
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

    /// <summary>全屏黑幕淡出 / 淡入；只改 CanvasGroup 透明度，不生成任何 UI。</summary>
    private IEnumerator FadeTo(float targetAlpha)
    {
        if (fadeCanvasGroup == null) yield break;

        if (targetAlpha > 0.01f)
        {
            fadeCanvasGroup.interactable = false;
            fadeCanvasGroup.blocksRaycasts = true;
        }

        float startAlpha = fadeCanvasGroup.alpha;
        float duration = Mathf.Max(0.05f, fadeDuration);
        float elapsed = 0f;
        while (elapsed < duration)
        {
            elapsed += Time.unscaledDeltaTime;
            float t = Mathf.Clamp01(elapsed / duration);
            fadeCanvasGroup.alpha = Mathf.Lerp(startAlpha, targetAlpha, t);
            yield return null;
        }

        fadeCanvasGroup.alpha = targetAlpha;
        fadeCanvasGroup.interactable = false;
        if (targetAlpha <= 0.01f)
            fadeCanvasGroup.blocksRaycasts = false;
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
