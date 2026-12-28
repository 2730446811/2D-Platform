using System.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 任务撤离门：所有人进入撤离区并读满倒计时，才一起回到联机大厅。
/// 单机时沿用旧单人玩家，读秒后直接加载大厅场景。
/// 联机时只有房主判定并调用 NetworkSceneManager，客户端由 NGO 一起切场景。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(BoxCollider2D))]
public sealed class MissionExtractGate : MonoBehaviour
{
    [Header("撤离后返回的场景")]
    public string returnSceneName = "LobbyRoom";

    [Tooltip("旧原型：全员到撤离区就成功回大厅。任务一接入新流程后由 Editor 关掉这个开关；全灭失败读秒仍然保留。")]
    public bool allowExtraction = true;

    [Header("全员到齐后读秒")]
    [Min(0.1f)]
    public float countdownSeconds = 3f;

    [Header("全员阵亡后的失败读秒")]
    [Min(0.1f)]
    public float wipeCountdownSeconds = 3f;

    private bool countingDown;
    private bool transitioning;
    private bool used;
    private float remaining;
    private bool wipeCountingDown;
    private float wipeRemaining;
    private PlayerController waitingPlayer;
    private GUIStyle countdownStyle;
    private GUIStyle wipeStyle;

    private void Start()
    {
        MissionRunTracker.BeginRun();
    }

    private void OnDisable()
    {
        CancelCountdown();
        wipeCountingDown = false;
        wipeRemaining = 0f;
    }

    private void OnTriggerEnter2D(Collider2D other)
    {
        if (!allowExtraction)
            return;

        if (IsNetworkSessionActive())
            return;

        if (used || transitioning || countingDown)
            return;

        PlayerController player = other.GetComponentInParent<PlayerController>();
        if (player == null || player.IsDead)
            return;

        waitingPlayer = player;
        countingDown = true;
        remaining = Mathf.Max(0.1f, countdownSeconds);
        Debug.Log("[MissionExtractGate] 单人进入撤离区，开始读秒。", this);
    }

    private void OnTriggerExit2D(Collider2D other)
    {
        if (IsNetworkSessionActive() || !countingDown || transitioning || waitingPlayer == null)
            return;

        PlayerController player = other.GetComponentInParent<PlayerController>();
        if (player == waitingPlayer)
            CancelCountdown();
    }

    private void Update()
    {
        if (used || transitioning)
            return;

        if (!allowExtraction && countingDown)
            CancelCountdown();

        if (IsNetworkSessionActive())
        {
            UpdateNetworkWipe();
            if (used || transitioning)
                return;

            NetworkManager manager = NetworkManager.Singleton;
            if (manager != null && manager.IsServer && allowExtraction)
                UpdateNetworkExtract();
            return;
        }

        UpdateSingleWipe();
        if (used || transitioning)
            return;

        if (!countingDown)
            return;

        if (waitingPlayer == null || waitingPlayer.IsDead)
        {
            CancelCountdown();
            return;
        }

        remaining -= Time.deltaTime;
        if (remaining > 0f)
            return;

        StartCoroutine(ExtractSingle());
    }

    /// <summary>单机时没有队友可救，玩家倒下后等同于全队阵亡，读秒后失败结算。</summary>
    private void UpdateSingleWipe()
    {
        PlayerController[] players = FindObjectsByType<PlayerController>(FindObjectsInactive.Exclude);
        bool anyPlayer = false;
        bool anyAlive = false;
        foreach (PlayerController player in players)
        {
            if (player == null) continue;
            anyPlayer = true;
            if (!player.IsDead)
            {
                anyAlive = true;
                break;
            }
        }

        if (!anyPlayer || anyAlive)
        {
            if (wipeCountingDown)
            {
                Debug.Log("[MissionExtractGate] 单机玩家恢复存活，取消任务失败读秒。");
                wipeCountingDown = false;
                wipeRemaining = 0f;
            }
            return;
        }

        if (!wipeCountingDown)
        {
            wipeCountingDown = true;
            wipeRemaining = Mathf.Max(0.1f, wipeCountdownSeconds);
            Debug.Log("[MissionExtractGate] 单机玩家倒下，任务失败，开始 "
                + wipeRemaining.ToString("0.0") + " 秒读秒。");
        }

        wipeRemaining -= Time.deltaTime;
        if (wipeRemaining > 0f)
            return;

        used = true;
        transitioning = true;
        wipeCountingDown = false;
        wipeRemaining = 0f;
        MissionRunTracker.CompleteFailure();
        Debug.Log("[MissionExtractGate] 单机任务失败，加载 " + returnSceneName);
        SceneManager.LoadScene(returnSceneName);
    }

    private static bool IsNetworkSessionActive()
    {
        NetworkManager manager = NetworkManager.Singleton;
        return manager != null && manager.IsListening;
    }

    /// <summary>
    /// 联机房主判定全队阵亡，读秒后由 NetworkSceneManager 把整队带回大厅。
    /// 客机也用同步来的存活状态显示同一个失败读秒，但绝不自己加载场景。
    /// </summary>
    private void UpdateNetworkWipe()
    {
        NetworkManager manager = NetworkManager.Singleton;
        if (manager == null || !manager.IsListening)
            return;

        NetworkPlayer[] players = FindObjectsByType<NetworkPlayer>(FindObjectsInactive.Exclude);
        bool anyPlayer = false;
        bool anyAlive = false;

        foreach (NetworkPlayer player in players)
        {
            if (player == null || !player.IsSpawned)
                continue;

            anyPlayer = true;
            if (player.IsAliveForTargeting)
            {
                anyAlive = true;
                break;
            }
        }

        if (!anyPlayer || anyAlive)
        {
            if (wipeCountingDown)
            {
                Debug.Log("[MissionExtractGate] 有玩家恢复存活，取消任务失败读秒。");
                wipeCountingDown = false;
                wipeRemaining = 0f;
            }
            return;
        }

        if (!wipeCountingDown)
        {
            wipeCountingDown = true;
            wipeRemaining = Mathf.Max(0.1f, wipeCountdownSeconds);
            Debug.Log("[MissionExtractGate] 联机全员阵亡，任务失败，开始 "
                + wipeRemaining.ToString("0.0") + " 秒读秒。");
        }

        wipeRemaining -= Time.deltaTime;
        if (wipeRemaining > 0f)
            return;

        // 客机也要在场景切走前记下失败，否则回到大厅时会误判成撤离成功。
        MissionRunTracker.CompleteFailure();

        if (!manager.IsServer)
            return;

        if (manager.SceneManager == null)
        {
            Debug.LogError("[MissionExtractGate] 缺少 NetworkSceneManager，无法在全员阵亡后返回大厅。", this);
            return;
        }

        // 失败要覆盖正在进行的撤离读秒，否则同一帧仍可能被撤离逻辑抢先加载。
        countingDown = false;
        remaining = 0f;
        waitingPlayer = null;

        transitioning = true;
        SceneEventProgressStatus status = manager.SceneManager.LoadScene(returnSceneName, LoadSceneMode.Single);
        if (status != SceneEventProgressStatus.Started)
        {
            transitioning = false;
            wipeRemaining = 1f;
            Debug.LogWarning("[MissionExtractGate] 任务失败后返回大厅加载失败：" + status, this);
            return;
        }

        used = true;
        wipeCountingDown = false;
        wipeRemaining = 0f;
        Debug.Log("[MissionExtractGate] 联机全员阵亡，任务失败，房主已请求加载 " + returnSceneName, this);
    }

    /// <summary>
    /// 联机房主判定：所有还活着的 NetworkPlayer 都在撤离区才读秒；已经倒下的队友由队伍带回。
    /// 到点后让 NetworkSceneManager 把所有客户端一起带回大厅。
    /// </summary>
    private void UpdateNetworkExtract()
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
        int alive = 0;
        foreach (NetworkPlayer player in players)
        {
            if (player == null || !player.IsAliveForTargeting)
                continue;

            alive++;
            Vector3 position = player.transform.position;
            Vector3 insideTest = new Vector3(position.x, position.y, zone.bounds.center.z);
            if (zone.bounds.Contains(insideTest))
                arrived++;
        }

        if (alive == 0)
        {
            if (countingDown)
                CancelCountdown();
            return;
        }

        if (arrived < alive)
        {
            if (countingDown)
                CancelCountdown();
            return;
        }

        if (!countingDown)
        {
            countingDown = true;
            remaining = Mathf.Max(0.1f, countdownSeconds);
            Debug.Log("[MissionExtractGate] 联机存活玩家全部到齐（" + arrived + "/" + alive + "），开始 "
                + remaining.ToString("0.0") + " 秒读秒。", this);
        }

        remaining -= Time.deltaTime;
        if (remaining > 0f)
            return;

        countingDown = false;
        remaining = 0f;

        NetworkManager manager = NetworkManager.Singleton;
        if (manager == null || manager.SceneManager == null)
        {
            Debug.LogError("[MissionExtractGate] 缺少 NetworkManager 或 NetworkSceneManager，已取消撤离。", this);
            return;
        }

        transitioning = true;
        SceneEventProgressStatus status =
            manager.SceneManager.LoadScene(returnSceneName, LoadSceneMode.Single);

        if (status != SceneEventProgressStatus.Started)
        {
            transitioning = false;
            Debug.LogWarning("[MissionExtractGate] 房主请求返回大厅失败：" + status, this);
            return;
        }

        used = true;
        MissionRunTracker.CompleteSuccess();
        Debug.Log("[MissionExtractGate] 联机全员撤离成功，房主已请求加载 " + returnSceneName, this);
    }

    private IEnumerator ExtractSingle()
    {
        transitioning = true;
        bool wasLocked = waitingPlayer != null && waitingPlayer.InputLocked;
        if (waitingPlayer != null)
            waitingPlayer.InputLocked = true;

        yield return null;

        MissionRunTracker.CompleteSuccess();
        Debug.Log("[MissionExtractGate] 单人撤离成功，加载 " + returnSceneName, this);
        SceneManager.LoadScene(returnSceneName);
        waitingPlayer = null;
        transitioning = false;
        countingDown = false;
    }

    private void CancelCountdown()
    {
        countingDown = false;
        remaining = 0f;
        waitingPlayer = null;
    }

    // 读秒提示先沿用 AreaExit 的临时屏幕文字，后续可以替换成正式 UI。
    private void OnGUI()
    {
        if (transitioning)
            return;

        if (wipeCountingDown)
        {
            if (wipeStyle == null)
            {
                wipeStyle = new GUIStyle(GUI.skin.label)
                {
                    alignment = TextAnchor.MiddleCenter,
                    fontStyle = FontStyle.Bold
                };
                wipeStyle.normal.textColor = new Color(1f, 0.32f, 0.28f, 1f);
                wipeStyle.fontSize = Mathf.Max(20, Mathf.RoundToInt(Screen.height * 0.032f));
            }

            Rect wipeBox = new Rect((Screen.width - 460f) * 0.5f, Screen.height * 0.18f, 460f, 72f);
            Color oldWipeBackground = GUI.backgroundColor;
            GUI.backgroundColor = new Color(0f, 0f, 0f, 0.72f);
            GUI.Box(wipeBox, GUIContent.none);
            GUI.backgroundColor = oldWipeBackground;
            GUI.Label(wipeBox, "任务失败 · 全队倒下  " + Mathf.CeilToInt(Mathf.Max(0f, wipeRemaining))
                + " 秒后返回大厅", wipeStyle);
            return;
        }

        if (!countingDown)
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
        GUI.Label(box, "撤离倒计时  " + Mathf.CeilToInt(Mathf.Max(0f, remaining)), countdownStyle);
    }
}
