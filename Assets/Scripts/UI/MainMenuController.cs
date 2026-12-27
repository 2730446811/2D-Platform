using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 主菜单的 Play 按钮调用这里，进入联机大厅场景。
/// 场景名在 Inspector 里填，不写死在代码里。
/// </summary>
public class MainMenuController : MonoBehaviour
{
    [SerializeField] private string lobbySceneName = "LobbyRoom";

    public void OpenLobby()
    {
        if (string.IsNullOrWhiteSpace(lobbySceneName))
        {
            Debug.LogError("请先在 MainMenuController 的 Inspector 里填写 Lobby 场景名。", this);
            return;
        }

        SceneManager.LoadScene(lobbySceneName);
    }
}
