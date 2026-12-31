using Unity.Netcode;
using UnityEngine;

/// <summary>
/// 大厅左侧邀请台的入口。
/// 玩家靠近后按 E，会在这里先给出一次测试日志；邀请面板接入后会由这里打开。
/// </summary>
public class LobbyInviteConsole : MonoBehaviour
{
    [Header("交互范围")]
    [Tooltip("玩家中心到邀请台中心的距离小于这个值才能按 E")]
    public float interactRange = 2.2f;

    [Header("UI 引用")]
    [Tooltip("把 Hierarchy 里的 InvitePanel 拖到这里")]
    [SerializeField] private LobbyInvitePanel invitePanel;

    [Tooltip("没绑定邀请面板时，按 E 在 Console 打一行提示（默认关闭）")]
    public bool debugLog = false;

    private PlayerController player;

    private void Update()
    {
        // 联机开房后，单机基线 Player 会被隐藏，网络玩家会重新生成。
        // 不能永久缓存最初找到的 PlayerController，否则邀请台之后永远按不动。
        if (player == null || !player.gameObject.activeInHierarchy || !player.enabled)
        {
            player = ResolveCurrentPlayer();
            if (player == null) return;
        }

        if (player.IsDead) return;
        // 任务台面板开着时，不让同一次 F 顺手把游戏模式面板也打开。
        if (LobbyBoardHud.IsBoardOpen) return;

        float distance = Vector2.Distance(player.transform.position, transform.position);
        if (distance > interactRange) return;

        if (GameInput.Interact.WasPressedThisFrame())
            OpenInvitePanel();
    }

    private static PlayerController ResolveCurrentPlayer()
    {
        NetworkManager manager = NetworkManager.Singleton;
        if (manager != null && manager.IsListening)
        {
            // 联机时只认本机的网络玩家；远端玩家的 PlayerController 是禁用的。
            if (manager.LocalClient == null || manager.LocalClient.PlayerObject == null)
                return null;

            return manager.LocalClient.PlayerObject.GetComponent<PlayerController>();
        }

        // 单机大厅仍使用场景里的基线 Player。
        return FindAnyObjectByType<PlayerController>();
    }

    /// <summary>按 E 后打开 InvitePanel。</summary>
    public void OpenInvitePanel()
    {
        if (invitePanel != null)
        {
            invitePanel.Open();
            return;
        }

        if (debugLog)
            Debug.Log("[LobbyInviteConsole] 还没绑定 InvitePanel。", this);
    }

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(0.3f, 0.95f, 0.85f, 0.9f);
        Gizmos.DrawWireSphere(transform.position, interactRange);
    }
}
