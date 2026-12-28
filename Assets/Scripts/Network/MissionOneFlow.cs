using System.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

/// <summary>
/// 任务一正式流程（服务器权威）：
/// A 区清场 → 进 B 区 → B 洞穴持续出怪 → 找右侧引导者 → 传送到 C 区 →
/// C 第一波 → 平台区 → C 第二波 → 最右洞穴持续出蝙蝠 → 长按 F 安放炸弹 →
/// 全队跑到最左侧 → 3 秒倒计时 → 传送到 B 区引导者面前 → 结束演出 → 成功结算回大厅。
/// 旧的 C 区右侧撤离门原型由 MissionExtractGate.allowExtraction 关闭；全灭失败仍由它处理。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(NetworkObject))]
public sealed class MissionOneFlow : NetworkBehaviour
{
    public enum MissionStage
    {
        EnteringA = 0,
        TravelToB = 1,
        EnteringB = 2,
        BHub = 3,
        EnteringC = 4,
        CombatC1 = 5,
        PlatformRun = 6,
        CombatC2 = 7,
        CaveApproach = 8,
        EscapeRun = 9,
        EscapeCountdown = 10,
        EndingTeleport = 11,
        EndingCinematic = 12,
        Completed = 13,
    }

    [Header("波次")]
    [SerializeField] private NetworkWaveDirector aWaveDirector;
    [SerializeField] private NetworkWaveDirector bLoopDirector;
    [SerializeField] private NetworkWaveDirector cWave1Director;
    [SerializeField] private NetworkWaveDirector cWave2Director;
    [SerializeField] private NetworkWaveDirector cCaveDirector;

    [Header("区域与锚点")]
    [SerializeField] private Transform aPlayerSpawn;
    [SerializeField] private BoxCollider2D bPlayArea;
    [SerializeField] private BoxCollider2D cWave1Trigger;
    [SerializeField] private BoxCollider2D cWave2Trigger;
    [SerializeField] private BoxCollider2D cEscapeArea;
    [SerializeField] private Transform cSpawnPoint;
    [SerializeField] private Transform bNpcPoint;
    [SerializeField] private Transform cCavePoint;
    [SerializeField] private Transform bEndingTeleportPoint;

    [Header("Camera / 灯光（从 AreaExit 的 B、C 目标带入）")]
    [SerializeField] private Vector2 bCameraMin = new Vector2(530f, -11f);
    [SerializeField] private Vector2 bCameraMax = new Vector2(625f, 23f);
    [SerializeField] private Vector2 cCameraMin = new Vector2(1004.73f, -8f);
    [SerializeField] private Vector2 cCameraMax = new Vector2(1150.27f, 11f);
    [SerializeField] private Color bLightColor = new Color(1f, 0.9569f, 0.8392f, 1f);
    [SerializeField] private float bLightIntensity = 1f;
    [SerializeField] private Color cLightColor = new Color(1f, 0.9569f, 0.8392f, 1f);
    [SerializeField] private float cLightIntensity = 1f;

    [Header("交互与演出")]
    [SerializeField] private float bNpcUseRange = 2.8f;
    [SerializeField] private float cCaveUseRange = 2.9f;
    [SerializeField] private float bombHoldSeconds = 1.4f;
    [Min(0.1f)]
    [SerializeField] private float escapeCountdownSeconds = 3f;
    [Min(0.5f)]
    [SerializeField] private float endingTeleportDelay = 2.8f;
    [Min(0.5f)]
    [SerializeField] private float endingCinematicSeconds = 5f;

    [Header("HUD")]
    [SerializeField] private bool showHud = true;
    [SerializeField] private bool showDebugStage;

    private readonly NetworkVariable<int> stage = new NetworkVariable<int>(
        (int)MissionStage.EnteringA,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Server);

    private readonly NetworkVariable<float> stageTimer = new NetworkVariable<float>(
        0f,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Server);

    private bool completionIssued;
    private bool referencesValidated;
    private int lastLocalStage = -1;
    private float localBombHoldSeconds;
    private bool bombRequestPending;
    private float bombRequestPendingUntil;
    private MissionSaveData pendingResumeSave;

    private GUIStyle hintStyle;
    private GUIStyle promptStyle;
    private GUIStyle countdownStyle;
    private GUIStyle endingTitleStyle;
    private GUIStyle endingBodyStyle;
    private GUIStyle debugStyle;

    public MissionStage CurrentStage => (MissionStage)stage.Value;
    public float StageTimer => stageTimer.Value;

    /// <summary>任意波次（A、B 洞穴、C1/C2、C 炸弹洞穴）正在出怪/战斗中。</summary>
    public bool HasActiveWave =>
        (aWaveDirector != null && aWaveDirector.IsSequenceActive) ||
        (bLoopDirector != null && bLoopDirector.IsSequenceActive) ||
        (cWave1Director != null && cWave1Director.IsSequenceActive) ||
        (cWave2Director != null && cWave2Director.IsSequenceActive) ||
        (cCaveDirector != null && cCaveDirector.IsSequenceActive);

    public override void OnNetworkSpawn()
    {
        base.OnNetworkSpawn();
        stage.OnValueChanged += HandleStageChanged;

        if (IsServer)
        {
            stage.Value = (int)MissionStage.EnteringA;
            stageTimer.Value = 0f;
            ValidateReferencesOnce();
            pendingResumeSave = MissionSaveSystem.BeginMissionSession(this);
            if (pendingResumeSave != null)
                StartCoroutine(ResumeCheckpointRoutine(pendingResumeSave));
            else
            {
                Debug.Log("[MissionOneFlow] 新一局任务流程开始（EnteringA）。", this);
                StartCoroutine(SaveNewRunCheckpointRoutine());
            }
        }

        ApplyLocalStage(CurrentStage);
    }

    public override void OnNetworkDespawn()
    {
        stage.OnValueChanged -= HandleStageChanged;
        NetworkPlayer local = FindLocalPlayer();
        if (local != null) local.SetMissionFlowInputLock(false);
        base.OnNetworkDespawn();
    }

    /// <summary>A 区出生锚点；NetworkPlayer 按 4 个座位在锚点左右排开。</summary>
    public bool TryGetPlayerSpawnPoint(int slot, out Vector3 point)
    {
        if (aPlayerSpawn == null)
        {
            point = default;
            return false;
        }

        point = aPlayerSpawn.position + new Vector3((slot - 1.5f) * 1.2f, 0f, 0f);
        return true;
    }

    private void Update()
    {
        if (!IsSpawned) return;

        if (IsServer) UpdateServerFlow();
        UpdateLocalInteraction();
    }

    private void UpdateServerFlow()
    {
        MissionStage current = CurrentStage;
        switch (current)
        {
            case MissionStage.EnteringA:
                if (aWaveDirector != null && aWaveDirector.IsCleared)
                {
                    Debug.Log("[MissionOneFlow] A 区已清空，前往 B 区。", this);
                    SetStageServer(MissionStage.TravelToB);
                }
                break;

            case MissionStage.TravelToB:
                // 从 A 区出口传送后（或玩家自己走到 B 区）在这里接到进入 B 的事件。
                if (AllAlivePlayersIn(bPlayArea))
                    SetStageServer(MissionStage.EnteringB);
                break;

            case MissionStage.EnteringB:
                if (AllAlivePlayersIn(bPlayArea))
                {
                    if (bLoopDirector != null && !bLoopDirector.TryBeginSequenceServer())
                        return;
                    SetStageServer(MissionStage.BHub);
                    Debug.Log("[MissionOneFlow] 全队进入 B 区营地：持续波次开始，找右侧引导者对话。", this);
                }
                break;

            case MissionStage.EnteringC:
                if (cWave1Director != null && AllAlivePlayersIn(cWave1Trigger) &&
                    cWave1Director.TryBeginSequenceServer())
                    SetStageServer(MissionStage.CombatC1);
                break;

            case MissionStage.CombatC1:
                if (cWave1Director != null && cWave1Director.IsCleared)
                    SetStageServer(MissionStage.PlatformRun);
                break;

            case MissionStage.PlatformRun:
                if (cWave2Director != null && AllAlivePlayersIn(cWave2Trigger) &&
                    cWave2Director.TryBeginSequenceServer())
                    SetStageServer(MissionStage.CombatC2);
                break;

            case MissionStage.CombatC2:
                if (cWave2Director != null && cWave2Director.IsCleared)
                {
                    if (cCaveDirector != null && !cCaveDirector.TryBeginSequenceServer())
                        return;
                    SetStageServer(MissionStage.CaveApproach);
                }
                break;

            case MissionStage.EscapeRun:
                if (AllAlivePlayersIn(cEscapeArea))
                {
                    if (bLoopDirector != null) bLoopDirector.StopAndClearServer();
                    SetStageServer(MissionStage.EscapeCountdown, Mathf.Max(0.1f, escapeCountdownSeconds));
                    Debug.Log("[MissionOneFlow] 全员到达最左侧，开始 3 秒撤离倒计时。", this);
                }
                break;

            case MissionStage.EscapeCountdown:
                if (TickStageTimer())
                {
                    TeleportToEndingAndBeginCinematic();
                }
                break;

            case MissionStage.EndingTeleport:
                if (TickStageTimer())
                {
                    SetStageServer(MissionStage.EndingCinematic, Mathf.Max(0.5f, endingCinematicSeconds));
                    Debug.Log("[MissionOneFlow] 引导者结局演出开始。", this);
                }
                break;

            case MissionStage.EndingCinematic:
                if (TickStageTimer())
                    CompleteMissionServer();
                break;
        }
    }

    /// <summary>扣计时；返回 true 表示本帧到期。</summary>
    private bool TickStageTimer()
    {
        float next = stageTimer.Value - Time.deltaTime;
        if (next > 0f)
        {
            stageTimer.Value = next;
            return false;
        }

        stageTimer.Value = 0f;
        return true;
    }

    private void TeleportToEndingAndBeginCinematic()
    {
        Vector3 destination;
        if (bEndingTeleportPoint != null)
            destination = bEndingTeleportPoint.position;
        else if (bNpcPoint != null)
            destination = bNpcPoint.position;
        else
            destination = new Vector3(540f, -4.8f, 0f);

        NetworkPlayer.BroadcastTeamTeleport(
            destination,
            bCameraMin,
            bCameraMax,
            bLightColor,
            bLightIntensity);
        SetStageServer(MissionStage.EndingTeleport, Mathf.Max(0.5f, endingTeleportDelay));
        Debug.Log("[MissionOneFlow] 倒计时结束：全队传送到 B 区引导者面前。", this);
    }

    private void CompleteMissionServer()
    {
        if (completionIssued) return;
        NetworkManager manager = NetworkManager.Singleton;
        if (manager == null || manager.SceneManager == null)
        {
            Debug.LogError("[MissionOneFlow] 缺少 NetworkManager/NetworkSceneManager，无法完成结算回大厅。", this);
            return;
        }

        SceneEventProgressStatus status =
            manager.SceneManager.LoadScene("LobbyRoom", LoadSceneMode.Single);
        if (status != SceneEventProgressStatus.Started)
        {
            Debug.LogError("[MissionOneFlow] 结局演出后加载 LobbyRoom 失败：" + status, this);
            return;
        }

        completionIssued = true;
        SetStageServer(MissionStage.Completed);
        MissionRunTracker.CompleteSuccess();
        Debug.Log("[MissionOneFlow] 任务一完成：已请求 LobbyRoom 并记录成功结算。", this);
    }

    private void SetStageServer(MissionStage next, float timer = 0f)
    {
        SetStageServer(next, timer, true);
    }

    private void SetStageServer(MissionStage next, float timer, bool allowAutoSave)
    {
        if (!IsServer) return;
        stage.Value = (int)next;
        stageTimer.Value = Mathf.Max(0f, timer);
        if (allowAutoSave && MissionSaveSystem.IsAutoSaveStage(next))
            MissionSaveSystem.TrySaveCheckpoint(this);
    }

    /// <summary>
    /// 新单人局在任务统计和玩家都就绪后立即写一份 EnteringA 初始档，
    /// 让玩家一进入 A 区（包括第一波触发前）就有可继续的检查点。
    /// 多人局 sessionUsesSave=false，TrySaveCheckpoint 会自然跳过。
    /// </summary>
    private IEnumerator SaveNewRunCheckpointRoutine()
    {
        float deadline = Time.unscaledTime + 8f;
        while (Time.unscaledTime < deadline)
        {
            if (CurrentStage != MissionStage.EnteringA) yield break;
            if (MissionRunTracker.IsRunning && IsSpawned)
            {
                NetworkPlayer player = FindLocalPlayer();
                if (player != null && player.IsSpawned)
                {
                    MissionSaveSystem.TrySaveCheckpoint(this);
                    yield break;
                }
            }
            yield return null;
        }

        Debug.LogWarning("[MissionOneFlow] 新局初始自动存档未写入：未等到任务统计或本地玩家。", this);
    }

    /// <summary>
    /// 主菜单“继续游戏”进入单人 Host Mission 后，等统计和 NetworkPlayer 生成好再恢复。
    /// 玩家数据先应用，随后重建计时/击杀/金币基线（金币写入不会再次加到永久档案）。
    /// </summary>
    private IEnumerator ResumeCheckpointRoutine(MissionSaveData save)
    {
        float deadline = Time.unscaledTime + 8f;
        NetworkPlayer player = null;
        while (Time.unscaledTime < deadline)
        {
            if (MissionRunTracker.IsRunning)
            {
                player = FindLocalPlayer();
                if (player != null && player.IsSpawned) break;
            }
            yield return null;
        }

        if (player == null || !MissionRunTracker.IsRunning)
        {
            Debug.LogError("[MissionOneFlow] 读取检查点失败：未等到任务统计或本地 NetworkPlayer，按新局开始。", this);
            MissionSaveSystem.AbortCheckpointSession("未等到任务统计或玩家");
            pendingResumeSave = null;
            yield break;
        }

        MissionStage restored = (MissionStage)save.stage;
        if (!MissionSaveSystem.IsResumeStage(restored))
        {
            Debug.LogWarning("[MissionOneFlow] 存档阶段不是可恢复阶段：" + restored + "，按新局开始。", this);
            MissionSaveSystem.AbortCheckpointSession("不可恢复的阶段");
            pendingResumeSave = null;
            yield break;
        }

        Vector3 teleportPosition = Vector3.zero;
        bool skipTeleport = restored == MissionStage.EnteringA;
        bool useBCamera = restored == MissionStage.TravelToB || restored == MissionStage.BHub ||
                          restored == MissionStage.EnteringB;
        if (restored == MissionStage.EnteringA)
        {
            // A 区检查点统一从场景的 A 出生点开始（不用 saved x/y）；玩家此时已在该处，镜头沿用场景初始状态。
            teleportPosition = player.transform.position;
        }
        else if (restored == MissionStage.TravelToB)
        {
            if (bPlayArea == null || bNpcPoint == null)
            {
                Debug.LogError("[MissionOneFlow] 缺少 B 区区域或 NPC 锚点，无法恢复该检查点。", this);
                MissionSaveSystem.AbortCheckpointSession("B 区恢复引用不完整");
                pendingResumeSave = null;
                yield break;
            }
            teleportPosition = new Vector3(bPlayArea.bounds.min.x + 3f, bNpcPoint.position.y, 0f);
        }
        else if (restored == MissionStage.EnteringC)
        {
            if (cSpawnPoint == null)
            {
                Debug.LogError("[MissionOneFlow] 缺少 cSpawnPoint，无法恢复 C 区检查点。", this);
                MissionSaveSystem.AbortCheckpointSession("C 区恢复引用不完整");
                pendingResumeSave = null;
                yield break;
            }
            teleportPosition = cSpawnPoint.position;
        }
        else
        {
            // BHub / PlatformRun / CaveApproach / EscapeRun 保存的是当前实际站位；
            // 继续游戏必须回到那里，不能把玩家留在 Mission 初始的 A 区出生点。
            float minX = useBCamera && bPlayArea != null ? bPlayArea.bounds.min.x : cCameraMin.x;
            float maxX = useBCamera && bPlayArea != null ? bPlayArea.bounds.max.x : cCameraMax.x;
            float minY = useBCamera ? bCameraMin.y : cCameraMin.y;
            float maxY = useBCamera ? bCameraMax.y : cCameraMax.y;
            if (IsUsableCheckpointPosition(save, minX, maxX, minY, maxY, out Vector3 savedPosition))
            {
                teleportPosition = savedPosition;
            }
            else if (useBCamera && bPlayArea != null && bNpcPoint != null)
            {
                teleportPosition = new Vector3(bPlayArea.bounds.min.x + 3f, bNpcPoint.position.y, 0f);
                Debug.LogWarning("[MissionOneFlow] 检查点保存的 B 区站位无效，本次回到 B 区入口。", this);
            }
            else if (!useBCamera && cSpawnPoint != null)
            {
                teleportPosition = cSpawnPoint.position;
                Debug.LogWarning("[MissionOneFlow] 检查点保存的 C 区站位无效，本次回到 C 区出生点。", this);
            }
            else
            {
                Debug.LogError("[MissionOneFlow] 缺少检查点恢复位置及回退锚点，无法恢复该检查点。", this);
                MissionSaveSystem.AbortCheckpointSession("恢复位置引用不完整");
                pendingResumeSave = null;
                yield break;
            }
        }

        if (!player.ServerApplyRunSave(save))
        {
            Debug.LogError("[MissionOneFlow] 应用玩家检查点数据失败，按新局开始。", this);
            MissionSaveSystem.AbortCheckpointSession("玩家数据无法应用");
            pendingResumeSave = null;
            yield break;
        }

        MissionRunTracker.RestoreRunState(save.runElapsedSeconds, save.runKills, save.runCoins);
        SetStageServer(restored, 0f, false);

        if (!skipTeleport)
        {
            if (useBCamera)
                NetworkPlayer.BroadcastTeamTeleport(teleportPosition, bCameraMin, bCameraMax,
                    bLightColor, bLightIntensity);
            else
                NetworkPlayer.BroadcastTeamTeleport(teleportPosition, cCameraMin, cCameraMax,
                    cLightColor, cLightIntensity);
        }

        if (restored == MissionStage.BHub && bLoopDirector != null)
            bLoopDirector.TryBeginSequenceServer();
        else if ((restored == MissionStage.CaveApproach || restored == MissionStage.EscapeRun) &&
                 cCaveDirector != null)
            cCaveDirector.TryBeginSequenceServer();

        Debug.Log("[MissionOneFlow] 已恢复检查点：" + restored + "，位置=("
            + player.transform.position.x.ToString("0.0") + ","
            + player.transform.position.y.ToString("0.0") + ")。", this);
        pendingResumeSave = null;
    }

    private static bool IsUsableCheckpointPosition(
        MissionSaveData save, float minX, float maxX, float minY, float maxY, out Vector3 position)
    {
        position = default;
        if (save == null || !float.IsFinite(save.playerX) || !float.IsFinite(save.playerY))
            return false;
        if (save.playerX < minX || save.playerX > maxX || save.playerY < minY || save.playerY > maxY)
            return false;

        position = new Vector3(save.playerX, save.playerY, 0f);
        return true;
    }

    private void HandleStageChanged(int previous, int current)
    {
        ApplyLocalStage((MissionStage)current);
    }

    private void ApplyLocalStage(MissionStage next)
    {
        NetworkPlayer local = FindLocalPlayer();
        if (local != null)
            local.SetMissionFlowInputLock(next == MissionStage.EscapeCountdown ||
                                         next == MissionStage.EndingTeleport ||
                                         next == MissionStage.EndingCinematic);

        if ((int)next != lastLocalStage)
        {
            if (lastLocalStage == (int)MissionStage.CaveApproach && next == MissionStage.EscapeRun)
                CombatFeedback.NotifyBombDetonation();

            lastLocalStage = (int)next;
            localBombHoldSeconds = 0f;
            bombRequestPending = false;
        }
    }

    private void UpdateLocalInteraction()
    {
        MissionStage current = CurrentStage;
        if (current != MissionStage.BHub && current != MissionStage.CaveApproach)
        {
            localBombHoldSeconds = 0f;
            bombRequestPending = false;
            return;
        }

        if (bombRequestPending)
        {
            if (Time.unscaledTime < bombRequestPendingUntil) return;
            bombRequestPending = false;
        }

        NetworkPlayer local = FindLocalPlayer();
        if (local == null || !local.IsAliveForTargeting)
        {
            localBombHoldSeconds = 0f;
            return;
        }

        if (current == MissionStage.BHub)
        {
            if (IsLocalNear(bNpcPoint, bNpcUseRange) && GameInput.Interact.WasPressedThisFrame())
                RequestTalkToNpcRpc();
            return;
        }

        if (!IsLocalNear(cCavePoint, cCaveUseRange))
        {
            localBombHoldSeconds = 0f;
            return;
        }

        if (GameInput.Interact.IsPressed())
        {
            localBombHoldSeconds += Time.deltaTime;
            if (localBombHoldSeconds >= Mathf.Max(0.1f, bombHoldSeconds))
            {
                bombRequestPending = true;
                bombRequestPendingUntil = Time.unscaledTime + 0.5f;
                RequestPlantBombRpc();
            }
        }
        else
        {
            localBombHoldSeconds = 0f;
        }
    }

    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
    private void RequestTalkToNpcRpc()
    {
        if (!IsSpawned || !IsServer || CurrentStage != MissionStage.BHub) return;
        if (bNpcPoint == null || !AnyAlivePlayerInRange(bNpcPoint.position, bNpcUseRange)) return;

        if (bLoopDirector != null) bLoopDirector.StopAndClearServer();
        if (cSpawnPoint == null)
        {
            Debug.LogError("[MissionOneFlow] 缺少 cSpawnPoint，无法前往 C 区。", this);
            return;
        }

        NetworkPlayer.BroadcastTeamTeleport(
            cSpawnPoint.position,
            cCameraMin,
            cCameraMax,
            cLightColor,
            cLightIntensity);
        SetStageServer(MissionStage.EnteringC);
        Debug.Log("[MissionOneFlow] 已与引导者对话：清掉 B 区洞穴怪，全队前往 C 区。", this);
    }

    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
    private void RequestPlantBombRpc()
    {
        if (!IsSpawned || !IsServer || CurrentStage != MissionStage.CaveApproach) return;
        if (cCavePoint == null || !AnyAlivePlayerInRange(cCavePoint.position, cCaveUseRange)) return;

        SetStageServer(MissionStage.EscapeRun);
        Debug.Log("[MissionOneFlow] 炸弹已安放：洞穴蝙蝠继续追，全队向左撤离。", this);
    }

    private bool AllAlivePlayersIn(BoxCollider2D area)
    {
        if (area == null) return false;
        NetworkPlayer[] players = FindObjectsByType<NetworkPlayer>(FindObjectsInactive.Exclude);
        Bounds bounds = area.bounds;
        int alive = 0;
        foreach (NetworkPlayer player in players)
        {
            if (player == null || !player.IsAliveForTargeting) continue;
            alive++;
            Vector3 position = player.transform.position;
            Vector3 test = new Vector3(position.x, position.y, bounds.center.z);
            if (!bounds.Contains(test)) return false;
        }
        return alive > 0;
    }

    private bool AnyAlivePlayerInRange(Vector3 point, float range)
    {
        float sqr = Mathf.Max(0.01f, range) * Mathf.Max(0.01f, range);
        NetworkPlayer[] players = FindObjectsByType<NetworkPlayer>(FindObjectsInactive.Exclude);
        foreach (NetworkPlayer player in players)
        {
            if (player == null || !player.IsAliveForTargeting) continue;
            Vector2 delta = (Vector2)player.transform.position - (Vector2)point;
            if (delta.sqrMagnitude <= sqr) return true;
        }
        return false;
    }

    private static NetworkPlayer FindLocalPlayer()
    {
        NetworkManager manager = NetworkManager.Singleton;
        if (manager != null && manager.IsListening && manager.LocalClient != null)
        {
            NetworkObject playerObject = manager.LocalClient.PlayerObject;
            if (playerObject != null)
            {
                NetworkPlayer local = playerObject.GetComponent<NetworkPlayer>();
                if (local != null) return local;
            }
        }

        NetworkPlayer[] players = FindObjectsByType<NetworkPlayer>(FindObjectsInactive.Exclude);
        foreach (NetworkPlayer player in players)
            if (player != null && player.IsOwner) return player;
        return null;
    }

    private bool IsLocalNear(Transform anchor, float range)
    {
        if (anchor == null) return false;
        NetworkPlayer local = FindLocalPlayer();
        if (local == null || !local.IsAliveForTargeting) return false;
        float sqr = Mathf.Max(0.01f, range) * Mathf.Max(0.01f, range);
        Vector2 delta = (Vector2)local.transform.position - (Vector2)anchor.position;
        return delta.sqrMagnitude <= sqr;
    }

    private void ValidateReferencesOnce()
    {
        if (referencesValidated) return;
        referencesValidated = true;
        if (aWaveDirector == null) Debug.LogWarning("[MissionOneFlow] 未设置 aWaveDirector，A 区清空不会自动进入 B 区。", this);
        if (bLoopDirector == null) Debug.LogWarning("[MissionOneFlow] 未设置 bLoopDirector，B 区洞穴不会出怪。", this);
        if (cWave1Director == null || cWave2Director == null) Debug.LogWarning("[MissionOneFlow] C 区波次引用不完整。", this);
        if (cCaveDirector == null) Debug.LogWarning("[MissionOneFlow] 未设置 cCaveDirector，C 区最终洞穴不会持续出蝙蝠。", this);
        if (aPlayerSpawn == null) Debug.LogWarning("[MissionOneFlow] 未设置 aPlayerSpawn，玩家将使用旧的 A 区硬编码出生点。", this);
        if (bPlayArea == null || cWave1Trigger == null || cWave2Trigger == null || cEscapeArea == null)
            Debug.LogWarning("[MissionOneFlow] 区域触发引用不完整，流程会停住。", this);
        if (cSpawnPoint == null || bNpcPoint == null || cCavePoint == null)
            Debug.LogWarning("[MissionOneFlow] 传送/交互锚点引用不完整。", this);
    }

    // ═════════════════════════════ HUD ═════════════════════════════
    private void OnGUI()
    {
        if (!showHud || !IsSpawned) return;
        EnsureStyles();

        MissionStage current = CurrentStage;
        if (current == MissionStage.EndingCinematic)
        {
            DrawEndingCinematic();
            return;
        }

        string hint = GetHintText(current);
        if (!string.IsNullOrEmpty(hint))
        {
            float width = Mathf.Min(Screen.width - 40f, 980f);
            Rect panel = new Rect((Screen.width - width) * 0.5f, 18f, width, 46f);
            DrawPanel(panel, new Color(0.03f, 0.04f, 0.07f, 0.72f));
            GUI.Label(panel, hint, hintStyle);
        }

        DrawInteractionPrompt(current);
        if (current == MissionStage.EscapeCountdown)
            DrawCountdown();

        if (showDebugStage)
        {
            GUI.Label(new Rect(16f, 78f, 700f, 28f),
                "MissionOneFlow: " + current + "  timer=" + stageTimer.Value.ToString("0.00"), debugStyle);
        }
    }

    private string GetHintText(MissionStage current)
    {
        switch (current)
        {
            case MissionStage.EnteringA:
                return "A 区 · 清空三波敌人，打开右侧闸门";
            case MissionStage.TravelToB:
                return "A 区已清空 —— 前往右侧出口进入 B 区";
            case MissionStage.EnteringB:
                return "B 区 · 与队友一起走到安全营地";
            case MissionStage.BHub:
                return "B 区 · 去右侧找到引导者（靠近后按 F 对话）";
            case MissionStage.EnteringC:
                return "C 区 · 前往入口警戒区，迎击第一波敌人";
            case MissionStage.CombatC1:
                return "C 区 · 第一波敌人  剩余 " + Remaining(cWave1Director);
            case MissionStage.PlatformRun:
                return "利用悬空平台向右前进，进入第二道警戒区";
            case MissionStage.CombatC2:
                return "C 区 · 第二波敌人  剩余 " + Remaining(cWave2Director);
            case MissionStage.CaveApproach:
                return "C 区 · 进入最右侧山洞，靠近后长按 F 安放炸弹";
            case MissionStage.EscapeRun:
                return "炸弹已安放！全队向左撤离，到最左侧集合";
            case MissionStage.EscapeCountdown:
                return "全员到达！即将撤离";
            case MissionStage.EndingTeleport:
                return "正在撤离……";
            case MissionStage.Completed:
                return "任务完成 · 正在返回大厅";
            default:
                return string.Empty;
        }
    }

    private static int Remaining(NetworkWaveDirector director)
    {
        return director != null ? director.RemainingEnemyCount : 0;
    }

    private void DrawInteractionPrompt(MissionStage current)
    {
        if (current == MissionStage.BHub && IsLocalNear(bNpcPoint, bNpcUseRange))
        {
            DrawPromptPanel("按 F 与引导者对话 → 前往 C 区", 0f);
        }
        else if (current == MissionStage.CaveApproach && IsLocalNear(cCavePoint, cCaveUseRange))
        {
            float progress = Mathf.Clamp01(localBombHoldSeconds / Mathf.Max(0.1f, bombHoldSeconds));
            DrawPromptPanel("长按 F 安放炸弹  " + Mathf.RoundToInt(progress * 100f) + "%", progress);
        }
    }

    private void DrawPromptPanel(string text, float progress)
    {
        const float width = 560f;
        const float height = 68f;
        Rect panel = new Rect((Screen.width - width) * 0.5f, Screen.height - 106f, width, height);
        DrawPanel(panel, new Color(0.03f, 0.04f, 0.07f, 0.8f));
        Rect label = new Rect(panel.x + 12f, panel.y + 6f, width - 24f, 38f);
        GUI.Label(label, text, promptStyle);

        if (progress > 0f)
        {
            Rect outline = new Rect(panel.x + 28f, panel.y + 48f, width - 56f, 12f);
            DrawPanel(outline, new Color(0f, 0f, 0f, 0.72f));
            Rect fill = new Rect(outline.x + 2f, outline.y + 2f, (outline.width - 4f) * progress, outline.height - 4f);
            DrawPanel(fill, new Color(0.98f, 0.76f, 0.24f, 0.95f));
        }
    }

    private void DrawCountdown()
    {
        int seconds = Mathf.CeilToInt(Mathf.Max(0f, StageTimer));
        string text = seconds > 0 ? seconds.ToString() : "GO";
        Rect area = new Rect(0f, Screen.height * 0.28f, Screen.width, 140f);
        DrawPanel(new Rect(Screen.width * 0.5f - 110f, area.y + 8f, 220f, 112f), new Color(0.03f, 0.04f, 0.07f, 0.74f));
        GUI.Label(area, text, countdownStyle);
    }

    private void DrawEndingCinematic()
    {
        float elapsed = Mathf.Max(0f, endingCinematicSeconds - StageTimer);
        float fade = Mathf.Clamp01(elapsed / 0.55f);
        DrawPanel(new Rect(0f, 0f, Screen.width, Screen.height), new Color(0.015f, 0.015f, 0.025f, fade));

        float textAlpha = Mathf.Clamp01((elapsed - 0.4f) / 0.6f);
        if (textAlpha <= 0.01f) return;

        Color oldColor = GUI.color;
        GUI.color = new Color(1f, 1f, 1f, textAlpha);

        float center = Screen.height * 0.38f;
        GUI.Label(new Rect(0f, center, Screen.width, 90f), "任 务 完 成", endingTitleStyle);
        GUI.Label(new Rect(0f, center + 96f, Screen.width, 160f),
            "炸弹安放成功，全员安全撤离！\n\n引导者迎面赶来，这次远征画上了圆满的句号。\n\n—— 感谢游玩 ——",
            endingBodyStyle);

        GUI.color = oldColor;
    }

    private void EnsureStyles()
    {
        if (hintStyle != null) return;

        hintStyle = new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.MiddleCenter,
            fontSize = 20,
            fontStyle = FontStyle.Bold,
            wordWrap = true,
        };
        hintStyle.normal.textColor = new Color(0.96f, 0.95f, 0.88f, 1f);

        promptStyle = new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.MiddleCenter,
            fontSize = 22,
            fontStyle = FontStyle.Bold,
            wordWrap = true,
        };
        promptStyle.normal.textColor = new Color(1f, 0.9f, 0.55f, 1f);

        countdownStyle = new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.MiddleCenter,
            fontSize = 76,
            fontStyle = FontStyle.Bold,
        };
        countdownStyle.normal.textColor = new Color(1f, 0.82f, 0.35f, 1f);

        endingTitleStyle = new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.MiddleCenter,
            fontSize = 56,
            fontStyle = FontStyle.Bold,
        };
        endingTitleStyle.normal.textColor = new Color(1f, 0.82f, 0.38f, 1f);

        endingBodyStyle = new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.UpperCenter,
            fontSize = 24,
            wordWrap = true,
        };
        endingBodyStyle.normal.textColor = Color.white;

        debugStyle = new GUIStyle(GUI.skin.label)
        {
            fontSize = 17,
            fontStyle = FontStyle.Bold,
        };
        debugStyle.normal.textColor = Color.white;
    }

    private static void DrawPanel(Rect rect, Color color)
    {
        Color oldColor = GUI.color;
        GUI.color = color;
        GUI.DrawTexture(rect, Texture2D.whiteTexture);
        GUI.color = oldColor;
    }
}
