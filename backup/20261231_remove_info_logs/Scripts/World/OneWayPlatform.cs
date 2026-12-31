using Unity.Netcode;
using UnityEngine;

/// <summary>
/// 单向平台：玩家可以从下方跳上来、站在上面，也可以按左右方向穿过平台侧面。
///
/// 注意：本项目正式游戏流程使用 NetworkPlayer（服务器 Host 生成本地玩家），
/// 场景里旧的离线 Player 可能只是被隐藏/禁用。因此这里每一局都要绑定「当前真正操控的本地玩家」，
/// 不能只在 Awake 时随便找第一个 PlayerController，否则会绑定到旧玩家碰撞体上，出现平台左右挡人。
/// </summary>
[RequireComponent(typeof(BoxCollider2D))]
public class OneWayPlatform : MonoBehaviour
{
    [Header("单向平台设置")]
    [Tooltip("玩家脚底最低要比平台顶面高多少，才算『站在平台上』（世界单位）")]
    public float standTolerance = 0.04f;

    [Tooltip("从平台往下穿过时，关掉碰撞多久（秒）。太短可能被弹回来，0.25~0.4 比较稳")]
    public float dropTime = 0.35f;

    [Tooltip("单向平台的顶面角度。180 表示只挡从上方落下来的人，左右和下方都能过")]
    [Range(1f, 180f)] public float surfaceArc = 180f;

    [Tooltip("允许玩家从左右穿过平台侧面。只挡从上方落下，不挡左右走进平台")]
    public bool passThroughSides = true;

    private BoxCollider2D col;
    private PlayerController player;
    private Collider2D playerCol;
    private float ignoreUntil;
    private bool forceIgnore;
    private bool ignoring;
    private float nextResolveTime;

    private void Awake()
    {
        col = GetComponent<BoxCollider2D>();
        ResolveLocalPlayer();
    }

    private void FixedUpdate()
    {
        if (col == null) return;

        // 网络玩家是在进入 Mission 后才生成的，刚进场景时 LocalClient.PlayerObject 可能还是空。
        // 没绑定到有效本地玩家时，每 0.25 秒重试一次。
        if (!HasValidPlayer())
        {
            if (player != null || playerCol != null) BindPlayer(null);
            if (Time.time < nextResolveTime) return;
            nextResolveTime = Time.time + 0.25f;
            ResolveLocalPlayer();
            if (!HasValidPlayer()) return;
        }

        if (forceIgnore)
        {
            if (Time.time >= ignoreUntil)
            {
                forceIgnore = false;
                RestorePlayerLayer();
            }
        }

        ApplyIgnore(forceIgnore || (passThroughSides && !OnTop()));
    }

    private void OnDisable()
    {
        if (col != null && playerCol != null && ignoring)
            Physics2D.IgnoreCollision(col, playerCol, false);
        ignoring = false;
        forceIgnore = false;
        player = null;
        playerCol = null;
    }

    private void ResolveLocalPlayer()
    {
        PlayerController resolved = FindLocalPlayer();
        BindPlayer(resolved);
        if (player != null) player.AddPlatformLayer(gameObject.layer);
    }

    private void BindPlayer(PlayerController resolved)
    {
        Collider2D newCol = resolved != null ? resolved.Body : null;

        if (playerCol != newCol)
        {
            if (col != null && playerCol != null && ignoring)
                Physics2D.IgnoreCollision(col, playerCol, false);
            playerCol = newCol;
            ignoring = false;
            forceIgnore = false;
        }

        player = resolved;
    }

    private bool HasValidPlayer()
    {
        if (player == null || playerCol == null) return false;
        if (!player.isActiveAndEnabled || !player.enabled) return false;
        if (!playerCol.enabled || !playerCol.gameObject.activeInHierarchy) return false;
        if (player.Body != playerCol)
        {
            BindPlayer(player);
            return playerCol != null;
        }
        return true;
    }

    /// <summary>
    /// 找当前真正由本机操控的玩家：
    /// 1. 联机/本地 Host 流程：只认 LocalClient.PlayerObject；
    /// 2. 离线直接 Play 场景：取场景里启用中的 PlayerController。
    /// 联机已启动但玩家还没生成时必须返回空，绝不能退回场景里的旧离线玩家。
    /// </summary>
    private static PlayerController FindLocalPlayer()
    {
        NetworkManager manager = NetworkManager.Singleton;
        if (manager != null && manager.IsListening)
        {
            if (manager.LocalClient == null || manager.LocalClient.PlayerObject == null) return null;
            PlayerController local = manager.LocalClient.PlayerObject.GetComponent<PlayerController>();
            return local != null && local.isActiveAndEnabled && local.enabled ? local : null;
        }

        PlayerController[] candidates = FindObjectsByType<PlayerController>(FindObjectsInactive.Exclude);
        for (int i = 0; i < candidates.Length; i++)
        {
            PlayerController candidate = candidates[i];
            if (candidate != null && candidate.isActiveAndEnabled && candidate.enabled)
                return candidate;
        }
        return null;
    }

    private bool OnTop()
    {
        if (playerCol == null || col == null) return false;
        return playerCol.bounds.min.y >= col.bounds.max.y - standTolerance;
    }

    private void ApplyIgnore(bool ignore)
    {
        if (col == null || playerCol == null) return;
        if (ignoring == ignore) return;

        Physics2D.IgnoreCollision(col, playerCol, ignore);
        if (ignore) RestorePlayerLayer();
        ignoring = ignore;
    }

    private void RestorePlayerLayer()
    {
        if (player != null) player.AddPlatformLayer(gameObject.layer);
    }

    /// <summary>
    /// 让玩家从平台往下掉。由 PlayerController 在按下 + 下方向键时调用。
    /// </summary>
    public void DropThrough(Collider2D body)
    {
        if (body == null || col == null) return;

        if (playerCol != body)
        {
            if (playerCol != null && ignoring) Physics2D.IgnoreCollision(col, playerCol, false);
            playerCol = body;
            if (player == null) player = body.GetComponent<PlayerController>();
            ignoring = false;
        }

        forceIgnore = true;
        ignoreUntil = Time.time + dropTime;
        ApplyIgnore(true);
    }

    private void OnDrawGizmosSelected()
    {
        BoxCollider2D c = col != null ? col : GetComponent<BoxCollider2D>();
        if (c == null) return;

        float top = c.bounds.max.y;
        Gizmos.color = new Color(0.2f, 0.9f, 0.5f, 0.9f);
        Gizmos.DrawLine(new Vector3(c.bounds.min.x, top, 0f), new Vector3(c.bounds.max.x, top, 0f));
    }
}
