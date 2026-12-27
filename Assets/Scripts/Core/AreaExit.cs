using System.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Rendering.Universal;

/// <summary>
/// 区域集合传送门（当前先跑单人版）：玩家进入集合区 → 读秒 → 读满才传送。
/// 读秒中离开集合区会取消，重新进来要重新读满。
/// 读满后才锁输入 → 淡黑 → 移动到目标出生点、切相机边界和全局光照 → 淡入 → 解锁。
/// 后续多人版会在这里加入“所有玩家都在集合区才读秒”，由流程管理器统一判定与同步。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(BoxCollider2D))]
public class AreaExit : MonoBehaviour
{
    [Header("目标（例如 A → B 时拖 Region_B/Spawn_B）")]
    [Tooltip("读秒结束后玩家出现的位置。拖目标区域下的出生点 Transform，不要拖碰撞体。")]
    public Transform targetSpawn;

    [Header("到达区域的相机边界（可手动拖框）")]
    [Tooltip("推荐：拖一个挂了 BoundsBox 的矩形范围框，传送后镜头就用它的边界。留空才使用下面的旧点值。")]
    public BoundsBox targetCameraBounds;

    [Header("旧版点值边界（没有拖范围框时才使用）")]
    [Tooltip("相机视野的最小世界坐标 = 矩形左下角。")]
    public Vector2 targetMinBounds = new Vector2(482f, -11f);
    [Tooltip("相机视野的最大世界坐标 = 矩形右上角。")]
    public Vector2 targetMaxBounds = new Vector2(590f, 23f);

    [Header("集合读秒")]
    [Tooltip("玩家留在集合区多久才传送。单人模式进入就开始读；多人模式以后要等全员到齐才开始。")]
    [Min(0.1f)]
    public float countdownSeconds = 3f;

    [Header("场景引用（留空则在启动时自动查找）")]
    public ScreenFader fader;
    public CameraFollow cameraFollow;

    [Header("到达区域的全局光照（可选）")]
    [Tooltip("拖场景里的 Global Light 2D。留空 = 传送时保持当前光照。")]
    public Light2D targetGlobalLight;
    [Tooltip("黑屏期间把全局光改成这个颜色。")]
    public Color targetLightColor = new Color(1f, 0.9569f, 0.8392f, 1f);
    [Tooltip("黑屏期间把全局光改成这个强度。")]
    [Range(0f, 4f)]
    public float targetLightIntensity = 1f;

    private bool teleporting;
    private bool used;
    private bool countingDown;
    private float remaining;
    private PlayerController waitingPlayer;
    private Coroutine countdownRoutine;
    private GUIStyle countdownStyle;

    private void Awake()
    {
        if (fader == null)
            fader = FindAnyObjectByType<ScreenFader>();
        if (cameraFollow == null)
            cameraFollow = FindAnyObjectByType<CameraFollow>();
    }

    private void OnDisable()
    {
        CancelCountdown();
    }

    private void OnTriggerEnter2D(Collider2D other)
    {
        // 联机时由房主在 Update 里按“全体 NetworkPlayer 都进区域”统一判定。
        // 旧逻辑只看一个 PlayerController，在多人模式下会让一个人先被传走。
        if (IsNetworkSessionActive())
            return;

        if (used || teleporting || countingDown)
            return;

        // 只认玩家：玩家的 PlayerController 挂在自己的根物体上。
        PlayerController player = other.GetComponentInParent<PlayerController>();
        if (player == null)
            return;

        if (targetSpawn == null || fader == null || cameraFollow == null)
        {
            Debug.LogError(
                "[AreaExit] 还差引用：targetSpawn / ScreenFader / CameraFollow 有未设置的。已取消这次传送。",
                this);
            return;
        }

        remaining = Mathf.Max(0.1f, countdownSeconds);
        waitingPlayer = player;
        countdownRoutine = StartCoroutine(CountdownThenTeleport(player));
    }

    private void OnTriggerExit2D(Collider2D other)
    {
        if (IsNetworkSessionActive())
            return;

        if (!countingDown || teleporting || waitingPlayer == null)
            return;

        PlayerController player = other.GetComponentInParent<PlayerController>();
        if (player == waitingPlayer)
            CancelCountdown();
    }

    private void Update()
    {
        if (!IsNetworkSessionActive())
            return;

        NetworkManager manager = NetworkManager.Singleton;
        if (manager == null || !manager.IsServer || used || teleporting)
            return;

        UpdateNetworkExit();
    }

    private static bool IsNetworkSessionActive()
    {
        NetworkManager manager = NetworkManager.Singleton;
        return manager != null && manager.IsListening;
    }

    // 多人版只让房主判定：全体 NetworkPlayer 的 Transform 都在这块区域里才读秒。
    // 读秒完不直接搬别人：用 ClientRpc 通知每个客户端搬自己的 Owner。
    private void UpdateNetworkExit()
    {
        Collider2D zone = GetComponent<Collider2D>();
        NetworkPlayer[] players = FindObjectsByType<NetworkPlayer>(FindObjectsInactive.Exclude);
        if (zone == null || players.Length == 0)
        {
            if (countingDown)
                CancelCountdown();
            return;
        }

        int arrived = 0;
        foreach (NetworkPlayer player in players)
        {
            if (player == null)
                continue;

            Vector3 position = player.transform.position;
            Vector3 insideTest = new Vector3(position.x, position.y, zone.bounds.center.z);
            if (zone.bounds.Contains(insideTest))
                arrived++;
        }

        if (arrived < players.Length)
        {
            if (countingDown)
                CancelCountdown();
            return;
        }

        if (!countingDown)
        {
            countingDown = true;
            remaining = Mathf.Max(0.1f, countdownSeconds);
            Debug.Log("[AreaExit] 联机全员到齐（" + arrived + "/" + players.Length + "），开始 "
                + remaining.ToString("0.0") + " 秒读秒。", this);
        }

        remaining -= Time.deltaTime;
        if (remaining > 0f)
            return;

        countingDown = false;
        remaining = 0f;

        if (targetSpawn == null)
        {
            Debug.LogError("[AreaExit] 联机状态缺少 targetSpawn，已取消传送。", this);
            return;
        }

        teleporting = true;
        NetworkPlayer.BroadcastTeamTeleport(
            targetSpawn.position,
            targetMinBounds,
            targetMaxBounds,
            targetLightColor,
            targetLightIntensity);
        used = true;
        teleporting = false;
        Debug.Log("[AreaExit] 联机全员到齐，房主已广播全队传送到 " + targetSpawn.position, this);
    }

    /// <summary>玩家在倒计时中离开集合区、死亡或组件被停用时调用。</summary>
    private void CancelCountdown()
    {
        if (countdownRoutine != null)
            StopCoroutine(countdownRoutine);

        countdownRoutine = null;
        waitingPlayer = null;
        countingDown = false;
        remaining = 0f;
    }

    private IEnumerator CountdownThenTeleport(PlayerController player)
    {
        countingDown = true;

        while (remaining > 0f)
        {
            if (player == null || player.IsDead)
            {
                CancelCountdown();
                yield break;
            }

            remaining -= Time.deltaTime;
            yield return null;
        }

        countingDown = false;
        countdownRoutine = null;
        waitingPlayer = null;

        yield return Teleport(player);
    }

    private IEnumerator Teleport(PlayerController player)
    {
        teleporting = true;

        // 淡黑期间玩家不能继续输入。记住原状态，结束后恢复。
        bool wasLocked = player.InputLocked;
        player.InputLocked = true;

        yield return fader.FadeOut();

        // 光照切换也放在黑屏期间，玩家看不到突变。
        // 只有拖了 Global Light 2D 的出口才改；没拖就不动当前光照。
        if (targetGlobalLight != null)
        {
            targetGlobalLight.color = targetLightColor;
            targetGlobalLight.intensity = targetLightIntensity;
        }

        // 传送玩家：先把刚体速度和位置清掉，再同步 Transform。
        Rigidbody2D rb = player.GetComponent<Rigidbody2D>();
        Vector3 spawnPosition = targetSpawn.position;

        if (rb != null)
        {
            rb.linearVelocity = Vector2.zero;
            rb.angularVelocity = 0f;
            rb.position = new Vector2(spawnPosition.x, spawnPosition.y);
        }

        player.transform.position = spawnPosition;

        // 相机也换区：useBounds 一直是 true，只换 min/max，再立刻吸附一次，
        // 否则玩家已经到目标区域了，镜头还可能从旧区域慢慢滑过去。
        cameraFollow.useBounds = true;
        if (targetCameraBounds != null)
        {
            cameraFollow.SetBoundsFromBox(targetCameraBounds);
        }
        else
        {
            cameraFollow.minBounds = targetMinBounds;
            cameraFollow.maxBounds = targetMaxBounds;
        }
        cameraFollow.SnapToTarget();

        // 出生点比地面高一点时，玩家会先下落。让物理系统刷新一次，
        // 等玩家真正落地（最多等 2 秒）后，再把黑幕亮起来。
        yield return new WaitForFixedUpdate();
        float deadline = Time.unscaledTime + 2f;
        while (!player.IsGrounded && Time.unscaledTime < deadline)
            yield return null;

        yield return fader.FadeIn();

        player.InputLocked = wasLocked;
        teleporting = false;
        used = true;
    }

    // 读秒提示先用最简单的屏幕文字，不依赖 HUD 结构；以后再接正式 UI。
    private void OnGUI()
    {
        if (!countingDown || teleporting)
            return;

        if (countdownStyle == null)
        {
            countdownStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontStyle = FontStyle.Bold
            };
            countdownStyle.normal.textColor = Color.white;
            countdownStyle.fontSize = Mathf.Max(18, Mathf.RoundToInt(Screen.height * 0.028f));
        }

        Rect box = new Rect((Screen.width - 360f) * 0.5f, Screen.height * 0.12f, 360f, 56f);
        Color oldBackground = GUI.backgroundColor;
        GUI.backgroundColor = new Color(0f, 0f, 0f, 0.65f);
        GUI.Box(box, GUIContent.none);
        GUI.backgroundColor = oldBackground;
        GUI.Label(box, "传送倒计时  " + Mathf.CeilToInt(Mathf.Max(0f, remaining)), countdownStyle);
    }
}
