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
        if (!IsGameScene(SceneManager.GetActiveScene().name)) return;
        // 商店/背包也吃 Esc：它开着时这一下只关商店，不再顺手把暂停菜单也打开。
        if (SupplyHud.IsShopOpen || SupplyHud.WasShopClosedThisFrame) return;

        bool escapePressed = Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame;
        bool startPressed = Gamepad.current != null && Gamepad.current.startButton.wasPressedThisFrame;
        if (!escapePressed && !startPressed) return;

        if (isOpen) CloseMenu();
        else OpenMenu();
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

    private void QuitGame()
    {
        Time.timeScale = 1f;
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }
}
