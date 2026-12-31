using Unity.Netcode;
using UnityEngine;

/// <summary>
/// 任务 HUD 的武器解锁提示。
/// 画面对象都在 Canvas/HUD/WeaponPanel 下：
///   WeaponIcon       两把武器的图标与 1 / 2 键位数字（素材自带）
///   SniperLockCover  狙击枪槽位的黑色遮挡：本地玩家未解锁狙击枪时显示，解锁后隐藏
///
/// 脚本只切换 SniperLockCover 的显隐，不生成、不移动、不改颜色或文字。
/// </summary>
[DisallowMultipleComponent]
public sealed class WeaponHud : MonoBehaviour
{
    [Header("界面引用")]
    [Tooltip("狙击枪槽位的黑色遮挡（SniperLockCover）。未解锁时显示，解锁后隐藏。")]
    [SerializeField] private GameObject sniperLockCover;

    private NetworkPlayer localPlayer;
    private bool appliedState;
    private bool lastSniperUnlocked;

    private void Awake()
    {
        if (sniperLockCover == null)
            Debug.LogError("[WeaponHud] 没有绑定 Sniper Lock Cover，狙击枪解锁后黑色遮挡不会消失。", this);

        // 开局先按未解锁显示；本地玩家生成后会立刻刷新成真实状态。
        ApplyState(false);
    }

    private void OnEnable()
    {
        ApplyState(false);
    }

    private void Update()
    {
        NetworkPlayer player = ResolveLocalPlayer();
        if (player != localPlayer)
        {
            localPlayer = player;
            appliedState = false;
        }

        bool sniperUnlocked = localPlayer != null && localPlayer.SniperUnlocked;
        if (!appliedState || sniperUnlocked != lastSniperUnlocked)
            ApplyState(sniperUnlocked);
    }

    private void ApplyState(bool sniperUnlocked)
    {
        appliedState = true;
        lastSniperUnlocked = sniperUnlocked;

        if (sniperLockCover != null)
            sniperLockCover.SetActive(!sniperUnlocked);
    }

    private NetworkPlayer ResolveLocalPlayer()
    {
        NetworkManager manager = NetworkManager.Singleton;
        if (manager != null && manager.IsListening && manager.LocalClient != null)
        {
            NetworkObject playerObject = manager.LocalClient.PlayerObject;
            if (playerObject != null)
            {
                NetworkPlayer player = playerObject.GetComponent<NetworkPlayer>();
                if (player != null) return player;
            }
        }

        NetworkPlayer[] players = FindObjectsByType<NetworkPlayer>(FindObjectsInactive.Exclude);
        for (int i = 0; i < players.Length; i++)
        {
            if (players[i] != null && players[i].IsOwner)
                return players[i];
        }
        return null;
    }
}