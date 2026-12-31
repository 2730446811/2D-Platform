using System.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 主菜单的 Play 按钮调用这里，进入联机大厅场景。
/// 场景名在 Inspector 里填，不写死在代码里。
/// </summary>
public class MainMenuController : MonoBehaviour
{
    [SerializeField] private string lobbySceneName = "LobbyRoom";
    [SerializeField] private string missionSceneName = "Mission";
    private bool continueInProgress;

    private void Awake()
    {
        // 回到主菜单时清掉旧的读取意图；磁盘上的检查点不动，“存档”面板里的 Load 仍可再次读取。
        MissionSaveSystem.CancelContinueRequest();
    }

    public void OpenLobby()
    {
        if (!CanOpenLobby()) return;
        MissionSaveSystem.CancelContinueRequest();
        SceneManager.LoadScene(lobbySceneName);
    }

    /// <summary>
    /// 主菜单“存档”面板的 Load 按钮：直接启动单人 Host 并由 NetworkSceneManager 载入 Mission。
    /// 不在大厅停下来让玩家再次开房，否则会像普通新局一样重新走一遍流程。
    /// </summary>
    public void LoadSavedGame()
    {
        if (!CanOpenLobby() || continueInProgress) return;
        if (!MissionSaveSystem.RequestContinue())
        {
            Debug.LogWarning("[MainMenuController] 没有可用的单人检查点，读取存档已取消。", this);
            return;
        }

        continueInProgress = true;
        StartCoroutine(ContinueIntoSinglePlayerMissionRoutine());
    }

    private IEnumerator ContinueIntoSinglePlayerMissionRoutine()
    {
        NetworkManager manager = NetworkManager.Singleton;
        LobbyNetworkCommands commands = LobbyNetworkCommands.Instance;
        if (manager == null || commands == null)
        {
            Debug.LogError("[MainMenuController] 读取存档失败：缺少 NetworkManager 或 LobbyNetworkCommands，改从大厅手动进入。", this);
            continueInProgress = false;
            SceneManager.LoadScene(lobbySceneName);
            yield break;
        }

        if (manager.IsListening)
        {
            Debug.LogWarning("[MainMenuController] 读取存档失败：联机会话已经启动，改从大厅手动进入。", this);
            continueInProgress = false;
            SceneManager.LoadScene(lobbySceneName);
            yield break;
        }

        if (!commands.StartHostLobby("0.0.0.0"))
        {
            Debug.LogError("[MainMenuController] 读取存档失败：单人 Host 启动失败，改从大厅手动进入。", this);
            continueInProgress = false;
            SceneManager.LoadScene(lobbySceneName);
            yield break;
        }

        Debug.Log("[MainMenuController] 读取存档：单人 Host 已启动，准备直接进入 Mission。", this);

        // StartHost 返回后等一帧，让 NGO 完成 Host 客户端的连接和玩家生成，再切任务场景。
        float deadline = Time.realtimeSinceStartup + 8f;
        while (Time.realtimeSinceStartup < deadline)
        {
            if (manager.IsListening && manager.IsServer && manager.SceneManager != null &&
                manager.ConnectedClientsList.Count == 1)
                break;
            yield return null;
        }

        yield return null;
        if (!manager.IsListening || !manager.IsServer || manager.SceneManager == null)
        {
            Debug.LogError("[MainMenuController] 读取存档失败：Host 没有在超时前就绪，改从大厅手动进入。", this);
            if (manager.IsListening) manager.Shutdown();
            continueInProgress = false;
            yield return null;
            SceneManager.LoadScene(lobbySceneName);
            yield break;
        }

        SceneEventProgressStatus status =
            manager.SceneManager.LoadScene(missionSceneName, LoadSceneMode.Single);
        if (status != SceneEventProgressStatus.Started)
        {
            Debug.LogError("[MainMenuController] 读取存档失败：无法载入 Mission（" + status + "），改从大厅手动进入。", this);
            manager.Shutdown();
            continueInProgress = false;
            yield return null;
            SceneManager.LoadScene(lobbySceneName);
        }
    }

    /// <summary>主菜单“退出游戏”按钮：编辑器里停止 Play，打包后正常关闭游戏。</summary>
    public void QuitGame()
    {
        Time.timeScale = 1f;
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }

    private bool CanOpenLobby()
    {
        if (!string.IsNullOrWhiteSpace(lobbySceneName)) return true;
        Debug.LogError("请先在 MainMenuController 的 Inspector 里填写 Lobby 场景名。", this);
        return false;
    }
}
