using System;
using System.Collections;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 大厅里的撤离舱门：所有在场的玩家都进入触发区后开始读秒，读完进入任务场景。
/// 有人离开触发区、倒下或失去活动状态就取消并重新计时。等联机接入后，把“在场玩家”
/// 换成房主确认的在线名单即可。
/// </summary>
[DisallowMultipleComponent]
public sealed class LobbyDropPodGate : MonoBehaviour
{
    [Header("进入任务")]
    [SerializeField] private string missionSceneName = "Mission";
    [SerializeField] private string playerTag = "Player";

    [Header("出发读秒")]
    [SerializeField, Min(0.1f)] private float countdownSeconds = 3f;

    [Header("倒计时界面（拖场景里的真实 UI 面板）")]
    [SerializeField] private SceneCountdownView countdownView;

    [Header("未接任务提示（靠近出发点时触发旁边 HRY 的提示）")]
    [Tooltip("LobbyNpcHry 上的 LobbyNpcDialogue；借用它的真实对话面板，不额外生成 UI。")]
    [SerializeField] private LobbyNpcDialogue npcDialogue;
    [Tooltip("未接任务时靠近出发点显示在 HRY 对话面板里的提示文字。")]
    [SerializeField] private string departureHintText = "去接受下任务再出发吧。";

    private const float PlayerScanInterval = 0.25f;
    private bool loading;
    private bool countingDown;
    private readonly HashSet<PlayerController> playersInZone = new HashSet<PlayerController>();
    private float countdownRemaining;
    private PlayerController[] cachedPlayers = Array.Empty<PlayerController>();
    private float nextPlayerScanTime;

    /// <summary>当前是否正在读秒。以后给读秒文字做界面时，直接读这个属性。</summary>
    public bool IsCountingDown => countingDown && !loading;

    /// <summary>读秒还剩多少秒；未读秒时为 0。</summary>
    public float CountdownRemaining => IsCountingDown ? Mathf.Max(0f, countdownRemaining) : 0f;

    /// <summary>完整读秒时长，方便界面显示“3、2、1”。</summary>
    public float CountdownSeconds => countdownSeconds;

    /// <summary>已经到齐的玩家数（不含倒下或失活的玩家）。</summary>
    public int ArrivedCount
    {
        get
        {
            int count = 0;
            foreach (PlayerController player in playersInZone)
            {
                if (player != null && player.gameObject.activeInHierarchy && !player.IsDead)
                    count++;
            }
            return count;
        }
    }

    /// <summary>当前场景里需要到齐的玩家总数。</summary>
    public int TotalPlayerCount
    {
        get
        {
            PlayerController[] players = FindObjectsByType<PlayerController>(FindObjectsInactive.Exclude);
            return players.Length;
        }
    }

    private void OnTriggerEnter2D(Collider2D other)
    {
        if (loading) return;
        if (!other.CompareTag(playerTag)) return;

        PlayerController player = other.GetComponentInParent<PlayerController>();
        if (player == null || player.IsDead) return;

        if (playersInZone.Add(player))
            nextPlayerScanTime = 0f;
    }

    private void OnTriggerExit2D(Collider2D other)
    {
        if (loading) return;

        PlayerController player = other.GetComponentInParent<PlayerController>();
        if (player != null)
        {
            playersInZone.Remove(player);
            nextPlayerScanTime = 0f;
        }
    }

    private void Update()
    {
        if (loading)
        {
            HideDepartureHint();
            return;
        }

        // 必须先在大厅任务台接受任务，才允许读秒出发；避免没接任务进去后没有任何流程。
        QuestSession questSession = QuestSession.Instance;
        if (questSession == null || !questSession.State.CanDepart)
        {
            if (countingDown)
                CancelCountdown("尚未接受任务");
            UpdateDepartureHint();
            return;
        }

        HideDepartureHint();

        // 玩家总数不需要每帧全场扫描：定时刷新缓存，有人进出触发区时立即补扫一次。
        if (Time.unscaledTime >= nextPlayerScanTime)
        {
            nextPlayerScanTime = Time.unscaledTime + PlayerScanInterval;
            cachedPlayers = FindObjectsByType<PlayerController>(FindObjectsInactive.Exclude);
        }

        PlayerController[] allPlayers = cachedPlayers;
        int aliveTotal = 0;
        int arrived = 0;
        bool everyoneReady = allPlayers.Length > 0;

        foreach (PlayerController player in allPlayers)
        {
            if (player == null || !player.gameObject.activeInHierarchy || player.IsDead) continue;
            aliveTotal++;
            if (playersInZone.Contains(player))
                arrived++;
            else
                everyoneReady = false;
        }

        if (aliveTotal == 0) everyoneReady = false;

        if (!everyoneReady)
        {
            if (countingDown)
                CancelCountdown("还没全员到齐（" + arrived + "/" + aliveTotal + "）");
            return;
        }

        if (!countingDown)
        {
            countingDown = true;
            countdownRemaining = Mathf.Max(0.1f, countdownSeconds);
            Debug.Log("[LobbyDropPodGate] 全员到齐（" + arrived + "/" + aliveTotal + "），开始 "
                + countdownRemaining.ToString("0.0") + " 秒读秒。", this);
        }

        countdownRemaining -= Time.deltaTime;
        if (countdownRemaining > 0f) return;

        loading = true;
        countingDown = false;
        playersInZone.Clear();
        countdownRemaining = 0f;

        NetworkManager networkManager = NetworkManager.Singleton;
        if (networkManager != null && networkManager.IsListening)
        {
            // 联机时只有房主能切场景。所有端各自 LoadScene 会各进各的 Mission，
            // 并且 NGO 不知道发生了什么；必须由 NetworkSceneManager 统一加载。
            if (!networkManager.IsServer)
            {
                Debug.Log("[LobbyDropPodGate] 全员到齐、读秒完成；等待房主统一切换任务场景。", this);
                return;
            }

            NetworkSceneManager sceneManager = networkManager.SceneManager;
            if (sceneManager == null)
            {
                loading = false;
                Debug.LogError("[LobbyDropPodGate] NetworkManager.SceneManager 为空，无法联机切换场景。", this);
                return;
            }

            SceneEventProgressStatus status = sceneManager.LoadScene(missionSceneName, LoadSceneMode.Single);
            if (status == SceneEventProgressStatus.Started)
            {
                Debug.Log("[LobbyDropPodGate] 读秒完成，房主发起联机场景切换：" + missionSceneName, this);
                return;
            }

            loading = false;
            countingDown = true;
            countdownRemaining = 0.5f;
            Debug.LogWarning("[LobbyDropPodGate] 联机场景切换暂未开始（" + status + "），稍后重试。", this);
            return;
        }

        Debug.Log("[LobbyDropPodGate] 读秒完成，单人模式自动启动本地 Host 并加载任务场景：" + missionSceneName, this);
        StartCoroutine(StartSoloHostAndLoadMissionRoutine());
    }

    /// <summary>
    /// 单人默认流程：大厅保持普通单机界面，不要求玩家先去邀请台创建房间；
    /// 出发时临时把本局升级为本地 Host，让任务流程、波次和玩家都走同一套标准网络生成链路。
    /// </summary>
    private IEnumerator StartSoloHostAndLoadMissionRoutine()
    {
        NetworkManager manager = NetworkManager.Singleton;
        LobbyNetworkCommands commands = LobbyNetworkCommands.Instance;
        if (manager == null || commands == null)
        {
            Debug.LogError("[LobbyDropPodGate] 单人出发失败：缺少 NetworkManager 或 LobbyNetworkCommands。", this);
            ReturnToGateAfterSoloStartFailure();
            yield break;
        }

        if (!commands.StartSoloHostForMission())
        {
            Debug.LogError("[LobbyDropPodGate] 单人出发失败：本地 Host 启动失败（" + commands.LastMessage + "）。", this);
            ReturnToGateAfterSoloStartFailure();
            yield break;
        }

        // 和主菜单读档一致：等 NGO 完成本地 Host 连接并生成本机 NetworkPlayer 后，再切 Mission。
        float deadline = Time.realtimeSinceStartup + 8f;
        while (Time.realtimeSinceStartup < deadline)
        {
            if (manager.IsListening && manager.IsServer && manager.SceneManager != null &&
                manager.ConnectedClientsList.Count >= 1 &&
                manager.LocalClient != null && manager.LocalClient.PlayerObject != null)
                break;
            yield return null;
        }

        yield return null;
        if (!manager.IsListening || !manager.IsServer || manager.SceneManager == null ||
            manager.LocalClient == null || manager.LocalClient.PlayerObject == null)
        {
            Debug.LogError("[LobbyDropPodGate] 单人出发失败：本地 Host 或本地玩家没有在超时前就绪。", this);
            if (manager.IsListening) manager.Shutdown();
            ReturnToGateAfterSoloStartFailure();
            yield break;
        }

        SceneEventProgressStatus status =
            manager.SceneManager.LoadScene(missionSceneName, LoadSceneMode.Single);
        if (status != SceneEventProgressStatus.Started)
        {
            Debug.LogError("[LobbyDropPodGate] 单人出发失败：无法载入 Mission（" + status + "）。", this);
            if (manager.IsListening) manager.Shutdown();
            ReturnToGateAfterSoloStartFailure();
        }
    }

    private void ReturnToGateAfterSoloStartFailure()
    {
        loading = false;
        countingDown = false;
        countdownRemaining = 0f;
    }

    private void LateUpdate()
    {
        if (countdownView == null) return;

        if (IsCountingDown)
            countdownView.Show(CountdownRemaining);
        else
            countdownView.Hide();
    }

    private void CancelCountdown(string reason)
    {
        if (!countingDown) return;
        countingDown = false;
        countdownRemaining = 0f;
        Debug.Log("[LobbyDropPodGate] 读秒取消：" + reason + "。", this);
    }

    /// <summary>只有本机的玩家站在出发点里，且没有开面板挡着时，才自动弹出旁边 HRY 的提示。</summary>
    private void UpdateDepartureHint()
    {
        if (npcDialogue == null) return;

        bool localPlayerInside = false;
        if (!IsHintBlockedByPanel())
        {
            foreach (PlayerController player in playersInZone)
            {
                if (player == null || !player.gameObject.activeInHierarchy || player.IsDead) continue;
                if (!IsLocalPlayer(player)) continue;
                localPlayerInside = true;
                break;
            }
        }

        if (localPlayerInside)
            npcDialogue.ShowDepartureHint(departureHintText);
        else
            npcDialogue.HideDepartureHint();
    }

    private void HideDepartureHint()
    {
        if (npcDialogue != null)
            npcDialogue.HideDepartureHint();
    }

    private static bool IsLocalPlayer(PlayerController player)
    {
        NetworkPlayer networkPlayer = player.GetComponent<NetworkPlayer>();
        return networkPlayer == null || !networkPlayer.IsSpawned || networkPlayer.IsOwner;
    }

    private static bool IsHintBlockedByPanel()
    {
        if (LobbyInvitePanel.IsAnyOpen || LobbyBoardHud.IsBoardOpen ||
            SettingsPanelController.IsAnyOpen || SupplyHud.IsShopOpen ||
            LobbyNpcDialogue.IsAnyDialogueOpen)
            return true;

        return SessionMenuController.Instance != null && SessionMenuController.Instance.IsOpen;
    }

    private void OnDisable()
    {
        if (!loading)
        {
            countingDown = false;
            countdownRemaining = 0f;
        }
        playersInZone.Clear();
        cachedPlayers = Array.Empty<PlayerController>();
        nextPlayerScanTime = 0f;
        if (countdownView != null) countdownView.Hide();
        HideDepartureHint();
    }

    private void OnValidate()
    {
        if (string.IsNullOrWhiteSpace(missionSceneName))
            missionSceneName = "Mission";
        if (string.IsNullOrWhiteSpace(playerTag))
            playerTag = "Player";
        if (countdownSeconds < 0.1f)
            countdownSeconds = 0.1f;
    }
}
