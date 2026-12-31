using UnityEngine;

/// <summary>
/// 只负责按玩家与交互对象的距离，显隐场景里已经摆好的 F 符号。
/// 头顶名字的位置和 F 符号的位置都由场景中的 RectTransform 决定，脚本不再改写位置，也不再在编辑模式里锁住它们。
/// 名字标签和 F 符号都是 Canvas_Lobby 下手动摆好的真实 TMP 对象，不在运行时创建。
/// </summary>
[DisallowMultipleComponent]
public sealed class WorldLabelFollower : MonoBehaviour
{
    [Header("对应交互对象（只用于判断距离）")]
    [SerializeField] private Transform target;

    [Header("靠近时显示的 F 提示（场景里已有的对象）")]
    [SerializeField] private bool showInteractPromptWhenNear = true;
    [SerializeField] private GameObject interactPrompt;
    [SerializeField] private float promptRangeX = 2.4f;
    [SerializeField] private float promptRangeY = 2.6f;

    private PlayerController cachedLocalPlayer;

    private void OnEnable()
    {
        cachedLocalPlayer = null;
        if (Application.isPlaying && interactPrompt != null)
            interactPrompt.SetActive(false);
        UpdateInteractPrompt();
    }

    private void Update()
    {
        UpdateInteractPrompt();
    }

    private void UpdateInteractPrompt()
    {
        if (interactPrompt == null) return;

        bool shouldShow = false;
        if (Application.isPlaying && showInteractPromptWhenNear && target != null && !IsBlockingPanelOpen())
        {
            PlayerController player = ResolveLocalPlayer();
            if (player != null)
            {
                Vector2 delta = player.transform.position - target.position;
                shouldShow = Mathf.Abs(delta.x) <= promptRangeX && Mathf.Abs(delta.y) <= promptRangeY;
            }
        }

        if (interactPrompt.activeSelf != shouldShow)
            interactPrompt.SetActive(shouldShow);
    }

    private static bool IsBlockingPanelOpen()
    {
        if (LobbyInvitePanel.IsAnyOpen || LobbyBoardHud.IsBoardOpen ||
            SettingsPanelController.IsAnyOpen || LobbyNpcDialogue.IsAnyDialogueOpen ||
            SupplyHud.IsShopOpen)
            return true;

        return SessionMenuController.Instance != null && SessionMenuController.Instance.IsOpen;
    }

    private PlayerController ResolveLocalPlayer()
    {
        if (cachedLocalPlayer != null && cachedLocalPlayer.gameObject.activeInHierarchy && cachedLocalPlayer.enabled)
            return cachedLocalPlayer;

        cachedLocalPlayer = null;
        PlayerController[] players = FindObjectsByType<PlayerController>(FindObjectsInactive.Exclude);
        for (int i = 0; i < players.Length; i++)
        {
            PlayerController candidate = players[i];
            if (candidate == null || !candidate.isActiveAndEnabled || candidate.IsDead) continue;

            NetworkPlayer networkPlayer = candidate.GetComponent<NetworkPlayer>();
            if (networkPlayer != null && networkPlayer.IsSpawned && !networkPlayer.IsOwner) continue;

            cachedLocalPlayer = candidate;
            break;
        }
        return cachedLocalPlayer;
    }
}