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

    [Tooltip("没绑定邀请面板时，每次按 E 会在 Console 打一行提示")]
    public bool debugLog = true;

    private PlayerController player;

    private void Update()
    {
        if (player == null)
        {
            player = FindAnyObjectByType<PlayerController>();
            if (player == null) return;
        }

        if (player.IsDead) return;

        float distance = Vector2.Distance(player.transform.position, transform.position);
        if (distance > interactRange) return;

        if (GameInput.Interact.WasPressedThisFrame())
            OpenInvitePanel();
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
