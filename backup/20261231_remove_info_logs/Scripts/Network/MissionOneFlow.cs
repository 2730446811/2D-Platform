using System.Collections;
using TMPro;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// 任务一正式流程（服务器权威）：
/// A 区清场（4 小波）→ 进 B 区（4 小波，清完才能对话）→ 找右侧引导者对话 → 打开左侧洞穴门口的传送门 → 进入传送门到 C 区 →
/// C 第一警戒区（4 小波）→ 平台区 → C 第二警戒区（4 小波）→ 最右洞穴持续出蝙蝠（安放后加速追猎）→
/// 长按 F 安放炸弹 → 全队跑到最左侧 → 3 秒倒计时 → 传送到 B 区引导者面前 → 结束演出 → 成功结算回大厅。
/// 陈旧的原型出口由 MissionExtractGate.allowExtraction 关闭；全灭失败仍由它处理。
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
    [Tooltip("怪物数值统一入口（Mission 场景根对象 MonsterSettings）；最终逃跑阶段洞穴蝙蝠追击速度从它的 escapeBatChaseSpeed 读取。")]
    [SerializeField] private MonsterSettings monsterSettings;

    [Header("区域与锚点")]
    [SerializeField] private Transform aPlayerSpawn;
    [Tooltip("A 区波次触发区（Region_A/A_WaveTrigger），全员进入后由 MissionOneFlow 启动 A 区四小波")]
    [SerializeField] private BoxCollider2D aWaveTrigger;
    [Tooltip("B 区入口/波次触发区（Region_B/B_PlayArea），全员进入后才开始 B 区四小波")]
    [SerializeField] private BoxCollider2D bPlayArea;
    [SerializeField] private BoxCollider2D cWave1Trigger;
    [SerializeField] private BoxCollider2D cWave2Trigger;
    [Tooltip("C 区最右洞穴触发区（Region_C/C_CaveTrigger），C2 清完后全员进入才启动洞穴持续蝙蝠")]
    [SerializeField] private BoxCollider2D cCaveTrigger;
    [SerializeField] private BoxCollider2D cEscapeArea;
    [SerializeField] private Transform cSpawnPoint;
    [SerializeField] private Transform bNpcPoint;
    [SerializeField] private Transform cCavePoint;
    [SerializeField] private Transform bEndingTeleportPoint;

    [Header("B 区引导者 / 洞穴传送门")]
    [Tooltip("对话完成后打开的 B 区左侧洞穴门口传送门视觉对象（Region_B/B_CaveExitGate/PortalVisual）")]
    [SerializeField] private GameObject bCaveExitGate;
    [Tooltip("B 区左侧洞穴门口的传送触发区（Region_B/B_CaveExitGate 上的 BoxCollider2D）；全员进入后一起传送 C 区")]
    [SerializeField] private BoxCollider2D bCaveExitZone;

    [Header("Camera / 灯光（从 AreaExit 的 B、C 目标带入）")]
    [SerializeField] private Vector2 bCameraMin = new Vector2(530f, -11f);
    [SerializeField] private Vector2 bCameraMax = new Vector2(625f, 23f);
    [SerializeField] private Vector2 cCameraMin = new Vector2(1003.32574f, -16f);
    [SerializeField] private Vector2 cCameraMax = new Vector2(1149.56641f, 23f);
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

    [Header("C4 倒计时（服务器权威）")]
    [Tooltip("安放 C4 后到爆炸的倒计时秒数；按素材包提示 01 + 提示 02 + 常规滴答 + 最后 11 秒急促滴答对齐")]
    [Min(5f)]
    [SerializeField] private float c4FuseSeconds = 42f;
    [Tooltip("剩余时间进入该秒数后切换为急促滴答，并持续到撤离读秒/爆炸")]
    [Min(1f)]
    [SerializeField] private float c4FastTickLeadSeconds = 11f;

    [Header("HUD")]
    [SerializeField] private bool showHud = true;
    [SerializeField] private bool showDebugStage;
    [SerializeField] private SceneCountdownView escapeCountdownView;
    [SerializeField] private GameObject hintPanel;
    [SerializeField] private TMP_Text hintText;
    [SerializeField] private GameObject actionPromptPanel;
    [SerializeField] private GameObject actionProgressRoot;
    [SerializeField] private Image actionProgressFill;
    [SerializeField] private GameObject endingCinematicRoot;
    [SerializeField] private CanvasGroup endingCinematicGroup;
    [SerializeField] private TMP_Text debugStageText;

    [Header("文案配置")]
    [Tooltip("任务一所有玩家可见提示文案的唯一入口：Project 窗口打开 Assets/Resources/Config/GameTextConfig.asset 修改")]
    [SerializeField] private GameTextConfig textConfig;

    private const string DefaultTextConfigResourcePath = "Config/GameTextConfig";

    private GameTextConfig TextConfig
    {
        get
        {
            if (textConfig == null)
                textConfig = Resources.Load<GameTextConfig>(DefaultTextConfigResourcePath);
            return HotUpdateRuntime.ResolveTextConfig(textConfig);
        }
    }

    private readonly NetworkVariable<int> stage = new NetworkVariable<int>(
        (int)MissionStage.EnteringA,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Server);

    private readonly NetworkVariable<float> stageTimer = new NetworkVariable<float>(
        0f,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Server);

    private readonly NetworkVariable<bool> bCaveExitUnlocked = new NetworkVariable<bool>(
        false,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Server);

    private bool completionIssued;
    private bool referencesValidated;
    private bool c4Detonated;
    private int lastLocalStage = -1;
    private float localBombHoldSeconds;
    private bool bombRequestPending;
    private float bombRequestPendingUntil;
    private MissionSaveData pendingResumeSave;

    // 左上角提示文字缓存：阶段/波次/倒计时秒数不变时复用上次拼好的字符串，避免每帧产生 GC。
    private GameTextConfig cachedHintConfig;
    private string cachedCEnterHintText;
    private int cachedCEnterWaves = int.MinValue;
    private string cachedC4HintText;
    private int cachedC4Second = int.MinValue;
    private NetworkWaveDirector cachedWaveHintDirector;
    private string cachedWaveHintPrefix;
    private string cachedWaveHintText;
    private bool cachedWaveHintActive;
    private bool cachedWaveHintCleared;
    private NetworkWaveDirector.WavePhase cachedWaveHintPhase;
    private int cachedWaveHintNumber = -1;
    private int cachedWaveHintTotal = -1;
    private int cachedWaveHintRemaining = -1;

    public MissionStage CurrentStage => (MissionStage)stage.Value;
    public float StageTimer => stageTimer.Value;
    public bool IsBCaveExitUnlocked => bCaveExitUnlocked.Value;
    public float C4FuseSeconds => Mathf.Max(1f, c4FuseSeconds);
    public float C4FastTickLeadSeconds => Mathf.Clamp(c4FastTickLeadSeconds, 0.5f, C4FuseSeconds);

    /// <summary>B 区引导者当前是否可对话：B 区四小波已清完、且尚未打开去 C 区的传送门。</summary>
    public bool CanTalkToBGuide =>
        CurrentStage == MissionStage.BHub &&
        bLoopDirector != null && bLoopDirector.IsCleared &&
        !bCaveExitUnlocked.Value;

    /// <summary>任意波次（A、B 洞穴、C1/C2、C 炸弹洞穴）正在出怪/战斗中。</summary>
    public bool HasActiveWave =>
        (aWaveDirector != null && aWaveDirector.IsSequenceActive) ||
        (bLoopDirector != null && bLoopDirector.IsSequenceActive) ||
        (cWave1Director != null && cWave1Director.IsSequenceActive) ||
        (cWave2Director != null && cWave2Director.IsSequenceActive) ||
        (cCaveDirector != null && cCaveDirector.IsSequenceActive);

    private void Awake()
    {
        if (monsterSettings == null)
            monsterSettings = FindAnyObjectByType<MonsterSettings>();
    }

    public override void OnNetworkSpawn()
    {
        base.OnNetworkSpawn();
        stage.OnValueChanged += HandleStageChanged;
        bCaveExitUnlocked.OnValueChanged += HandleBCaveExitUnlockedChanged;

        if (IsServer)
        {
            stage.Value = (int)MissionStage.EnteringA;
            stageTimer.Value = 0f;
            bCaveExitUnlocked.Value = false;
            c4Detonated = false;
            BeginQuestRunOnAuthority();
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
        ApplyBCaveExitGate(bCaveExitUnlocked.Value);
    }

    public override void OnNetworkDespawn()
    {
        stage.OnValueChanged -= HandleStageChanged;
        bCaveExitUnlocked.OnValueChanged -= HandleBCaveExitUnlockedChanged;
        ApplyBCaveExitGate(false);
        NetworkPlayer local = FindLocalPlayer();
        if (local != null) local.SetMissionFlowInputLock(false);
        if (escapeCountdownView != null) escapeCountdownView.Hide();
        UpdateLocalHudView(true);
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
        UpdateLocalCountdownView();
        UpdateLocalHudView();
    }

    private void UpdateLocalCountdownView()
    {
        if (escapeCountdownView == null) return;

        if (IsSpawned && showHud && CurrentStage == MissionStage.EscapeCountdown)
            escapeCountdownView.Show(StageTimer);
        else
            escapeCountdownView.Hide();
    }

    private void UpdateServerFlow()
    {
        MissionStage current = CurrentStage;
        switch (current)
        {
            case MissionStage.EnteringA:
                if (aWaveDirector == null) break;
                if (aWaveDirector.IsCleared)
                {
                    Debug.Log("[MissionOneFlow] A 区已清空，前往 B 区。", this);
                    SetStageServer(MissionStage.TravelToB);
                    break;
                }
                if (aWaveDirector.IsSequenceActive) break;
                if (!AllAlivePlayersIn(aWaveTrigger)) break;
                if (aWaveDirector.TryBeginSequenceServer())
                    Debug.Log("[MissionOneFlow] 全员进入 A 区波次触发区：开始 A 区四小波。", this);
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
                    Debug.Log("[MissionOneFlow] 全队进入 B 区：开始 B 区四小波，清完后再找右侧引导者对话。", this);
                }
                break;

            case MissionStage.BHub:
                // 波次清完后由右侧引导者对话打开洞穴门口传送门；解锁后全员进入传送区才一起去 C 区。
                if (!bCaveExitUnlocked.Value || bCaveExitZone == null) break;
                if (!AllAlivePlayersIn(bCaveExitZone)) break;
                if (cSpawnPoint == null)
                {
                    Debug.LogError("[MissionOneFlow] 缺少 cSpawnPoint，无法从 B 区传送前往 C 区。", this);
                    break;
                }

                NetworkPlayer.BroadcastTeamTeleport(
                    cSpawnPoint.position,
                    cCameraMin,
                    cCameraMax,
                    cLightColor,
                    cLightIntensity);
                bCaveExitUnlocked.Value = false;
                SetStageServer(MissionStage.EnteringC);
                Debug.Log("[MissionOneFlow] 全员进入 B 区洞穴门口传送门：前往 C 区。", this);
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
                    SetStageServer(MissionStage.CaveApproach);
                    Debug.Log("[MissionOneFlow] C 区第二警戒区已清空：全队进入最右侧洞穴后触发蝙蝠。", this);
                }
                break;

            case MissionStage.CaveApproach:
            {
                // 洞穴持续蝙蝠不再随 C2 清场自动开始：必须全员进入最右侧洞穴触发区。
                if (cCaveDirector == null || cCaveDirector.IsSequenceActive || cCaveDirector.IsCleared)
                    break;
                if (!AllAlivePlayersIn(cCaveTrigger)) break;
                if (cCaveDirector.TryBeginSequenceServer())
                    Debug.Log("[MissionOneFlow] 全员进入 C 区最右侧洞穴触发区：开始持续蝙蝠。", this);
                break;
            }

            case MissionStage.EscapeRun:
                if (c4Detonated) break;
                if (AllAlivePlayersIn(cEscapeArea))
                {
                    SetStageServer(MissionStage.EscapeCountdown, Mathf.Max(0.1f, escapeCountdownSeconds));
                    Debug.Log("[MissionOneFlow] 全员到达最左侧，开始撤离读秒。", this);
                }
                else if (TickStageTimer())
                {
                    DetonateC4Server();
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

    /// <summary>
    /// C4 倒计时归零（未及时撤离）：停蝙蝠、清场，并无视无敌/华尔兹/复活甲直接击杀所有存活玩家。
    /// 全员阵亡后由 MissionExtractGate 走统一的清团倒计时并返回大厅失败结算。
    /// </summary>
    private void DetonateC4Server()
    {
        if (!IsServer || c4Detonated) return;
        c4Detonated = true;
        if (cCaveDirector != null)
            cCaveDirector.StopAndClearServer();

        int killed = 0;
        NetworkPlayer[] players = FindObjectsByType<NetworkPlayer>(FindObjectsInactive.Exclude);
        foreach (NetworkPlayer player in players)
        {
            if (player == null || !player.IsAliveForTargeting) continue;
            player.ServerKillByC4();
            killed++;
        }
        Debug.Log($"[MissionOneFlow] C4 倒计时归零：{killed} 名存活玩家未撤离，任务失败。", this);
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
        if (next == MissionStage.EscapeRun && cCaveDirector != null && monsterSettings != null)
            cCaveDirector.SetBatChaseSpeedOverrideServer(monsterSettings.EscapeBatChaseSpeed);
        SyncQuestObjectivesForStage(next);
        if (allowAutoSave && MissionSaveSystem.IsAutoSaveStage(next))
            MissionSaveSystem.TrySaveCheckpoint(this);
    }

    /// <summary>进入任务场景后，把大厅里“已接受”的任务推进到“进行中”。</summary>
    private void BeginQuestRunOnAuthority()
    {
        QuestSession session = QuestSession.Instance;
        if (session == null || !session.IsAuthority) return;

        QuestPhase phase = session.State.Phase;
        if (phase == QuestPhase.Accepted)
            session.ServerBeginRun();
        else if (phase == QuestPhase.NotAccepted)
            Debug.LogWarning("[MissionOneFlow] 进入任务场景时任务尚未接受，目标进度不会写入任务会话。", this);
    }

    /// <summary>阶段到达时同步任务目标：A清场 → B拦截 → C安放C4 → 成功撤离。</summary>
    private void SyncQuestObjectivesForStage(MissionStage reached)
    {
        QuestSession session = QuestSession.Instance;
        if (session == null || !session.IsAuthority) return;

        if (reached >= MissionStage.TravelToB)
            session.ServerMarkObjective(QuestObjective.ClearCampA);
        if (reached >= MissionStage.EnteringC)
            session.ServerMarkObjective(QuestObjective.InterceptB);
        if (reached >= MissionStage.EscapeRun)
            session.ServerMarkObjective(QuestObjective.DestroyCaveC);
        if (reached == MissionStage.Completed)
        {
            session.ServerMarkObjective(QuestObjective.Extract);
            session.ServerComplete();
        }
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
        c4Detonated = false;
        SetStageServer(restored, restored == MissionStage.EscapeRun ? C4FuseSeconds : 0f, false);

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
        else if (restored == MissionStage.EscapeRun && cCaveDirector != null)
        {
            // 读档回到洞穴中段/撤离阶段时，蝙蝠必须立刻继续追；CaveApproach 仍交给位置触发区判断。
            if (cCaveDirector.TryBeginSequenceServer() && monsterSettings != null)
                cCaveDirector.SetBatChaseSpeedOverrideServer(monsterSettings.EscapeBatChaseSpeed);
        }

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

    private void HandleBCaveExitUnlockedChanged(bool previous, bool current)
    {
        ApplyBCaveExitGate(current);
    }

    /// <summary>服务器/客户端共用：打开或收起 B 区洞穴门口的 C 区传送门视觉。</summary>
    private void ApplyBCaveExitGate(bool unlocked)
    {
        if (bCaveExitGate != null && bCaveExitGate.activeSelf != unlocked)
            bCaveExitGate.SetActive(unlocked);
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
        if (current != MissionStage.CaveApproach)
        {
            localBombHoldSeconds = 0f;
            bombRequestPending = false;
            return;
        }

        // 洞穴蝙蝠波尚未开始时（例如 C2 刚清完还没走进洞穴），不允许提前安放炸弹。
        if (cCaveDirector == null || !cCaveDirector.IsSequenceActive)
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

        // B 区引导者的【F】对话已统一交给 InteractionManager（BGuideNpc 继承 Interactable）。
        // 这里只保留 C 区最右洞穴的长按 F 安放炸弹。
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

    /// <summary>B 区引导者对话逐页读完后由 BGuideNpc 调用：请求服务器打开前往 C 区的洞穴门口传送门。</summary>
    public void NotifyBGuideDialogueCompleted()
    {
        if (!CanTalkToBGuide) return;
        RequestUnlockBCaveExitRpc();
    }

    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
    private void RequestUnlockBCaveExitRpc()
    {
        if (!IsSpawned || !IsServer || CurrentStage != MissionStage.BHub) return;
        if (bLoopDirector == null || !bLoopDirector.IsCleared) return;
        if (bNpcPoint == null || !AnyAlivePlayerInRange(bNpcPoint.position, bNpcUseRange)) return;
        if (bCaveExitUnlocked.Value) return;
        if (bCaveExitZone == null)
        {
            Debug.LogError("[MissionOneFlow] 缺少 bCaveExitZone，引导者对话后无法打开 C 区传送门。", this);
            return;
        }

        bCaveExitUnlocked.Value = true;
        Debug.Log("[MissionOneFlow] 已与引导者完成对话：打开 B 区左侧洞穴门口的 C 区传送门。", this);
    }

    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
    private void RequestPlantBombRpc()
    {
        if (!IsSpawned || !IsServer || CurrentStage != MissionStage.CaveApproach) return;
        if (cCaveDirector == null || !cCaveDirector.IsSequenceActive) return;
        if (cCavePoint == null || !AnyAlivePlayerInRange(cCavePoint.position, cCaveUseRange)) return;

        c4Detonated = false;
        SetStageServer(MissionStage.EscapeRun, C4FuseSeconds);
        Debug.Log($"[MissionOneFlow] C4 已安放：倒计时 {C4FuseSeconds:0} 秒，全队向左撤离。", this);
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
        if (bLoopDirector == null) Debug.LogWarning("[MissionOneFlow] 未设置 bLoopDirector，B 区波次不会启动。", this);
        if (cWave1Director == null || cWave2Director == null) Debug.LogWarning("[MissionOneFlow] C 区波次引用不完整。", this);
        if (cCaveDirector == null) Debug.LogWarning("[MissionOneFlow] 未设置 cCaveDirector，C 区最终洞穴不会出蝙蝠。", this);
        if (aPlayerSpawn == null) Debug.LogWarning("[MissionOneFlow] 未设置 aPlayerSpawn，玩家将使用旧的 A 区硬编码出生点。", this);
        if (aWaveTrigger == null || bPlayArea == null || cWave1Trigger == null ||
            cWave2Trigger == null || cCaveTrigger == null || cEscapeArea == null)
            Debug.LogWarning("[MissionOneFlow] 区域触发引用不完整，流程会停住。", this);
        if (cSpawnPoint == null || bNpcPoint == null || cCavePoint == null)
            Debug.LogWarning("[MissionOneFlow] 传送/交互锚点引用不完整。", this);
        if (bCaveExitGate == null || bCaveExitZone == null)
            Debug.LogWarning("[MissionOneFlow] B 区洞穴传送门引用不完整，引导者对话后不会打开/触发前往 C 区的传送。", this);
        if (TextConfig == null)
            Debug.LogWarning("[MissionOneFlow] 未找到 Assets/Resources/Config/GameTextConfig.asset，左上角提示将不会显示。", this);
        if (monsterSettings == null)
            Debug.LogWarning("[MissionOneFlow] 未找到场景根对象 MonsterSettings，最终逃跑阶段不会覆盖洞穴蝙蝠追击速度。", this);
    }

    // ═════════════════════════════ HUD ═════════════════════════════
    private void UpdateLocalHudView(bool forceHidden = false)
    {
        bool visible = !forceHidden && IsSpawned && showHud;
        MissionStage current = CurrentStage;
        bool ending = visible && current == MissionStage.EndingCinematic;

        if (hintPanel != null)
        {
            bool showHint = visible && !ending;
            if (hintPanel.activeSelf != showHint) hintPanel.SetActive(showHint);
            if (showHint && hintText != null)
            {
                string hint = GetHintText(current);
                if (hintText.text != hint) hintText.text = hint;
            }
        }

        if (debugStageText != null)
        {
            bool showDebug = visible && showDebugStage;
            if (debugStageText.gameObject.activeSelf != showDebug)
                debugStageText.gameObject.SetActive(showDebug);
            if (showDebug)
                debugStageText.text = "MissionOneFlow: " + current + "  timer=" + stageTimer.Value.ToString("0.00");
        }

        // 动作提示文字已删除；这里只负责 C 区安放炸弹时的长按进度条。
        float bombProgress = 0f;
        if (visible && !ending && current == MissionStage.CaveApproach &&
            IsLocalNear(cCavePoint, cCaveUseRange))
        {
            bombProgress = Mathf.Clamp01(localBombHoldSeconds / Mathf.Max(0.1f, bombHoldSeconds));
        }

        bool showBombProgress = bombProgress > 0f;
        if (actionPromptPanel != null && actionPromptPanel.activeSelf != showBombProgress)
            actionPromptPanel.SetActive(showBombProgress);
        if (actionProgressRoot != null && actionProgressRoot.activeSelf != showBombProgress)
            actionProgressRoot.SetActive(showBombProgress);
        if (actionProgressFill != null && showBombProgress)
            actionProgressFill.fillAmount = bombProgress;

        if (endingCinematicRoot != null)
        {
            if (endingCinematicRoot.activeSelf != ending)
                endingCinematicRoot.SetActive(ending);
            if (ending && endingCinematicGroup != null)
            {
                float elapsed = Mathf.Max(0f, endingCinematicSeconds - StageTimer);
                endingCinematicGroup.alpha = Mathf.Clamp01(elapsed / 0.55f);
            }
        }
    }

    private string GetHintText(MissionStage current)
    {
        GameTextConfig cfg = TextConfig;
        if (cfg == null) return string.Empty;

        if (cfg != cachedHintConfig)
        {
            cachedHintConfig = cfg;
            cachedCEnterHintText = null;
            cachedCEnterWaves = int.MinValue;
            cachedC4HintText = null;
            cachedC4Second = int.MinValue;
            cachedWaveHintDirector = null;
            cachedWaveHintPrefix = null;
            cachedWaveHintText = null;
        }

        switch (current)
        {
            case MissionStage.EnteringA:
                return GetArenaHint(cfg);
            case MissionStage.TravelToB:
                return cfg.aHintContinue;
            case MissionStage.EnteringB:
                return cfg.bEnterHint;
            case MissionStage.BHub:
                return GetBHubHint(cfg);
            case MissionStage.EnteringC:
                int c1Waves = cWave1Director != null ? Mathf.Max(1, cWave1Director.WaveCount) : 1;
                if (cachedCEnterHintText == null || cachedCEnterWaves != c1Waves)
                {
                    cachedCEnterWaves = c1Waves;
                    cachedCEnterHintText = string.Format(cfg.cEnterHintFormat, c1Waves);
                }
                return cachedCEnterHintText;
            case MissionStage.CombatC1:
                return FormatWaveHint(cfg, cfg.cWave1Label, cWave1Director);
            case MissionStage.PlatformRun:
                return cfg.platformHint;
            case MissionStage.CombatC2:
                return FormatWaveHint(cfg, cfg.cWave2Label, cWave2Director);
            case MissionStage.CaveApproach:
                if (cCaveDirector == null || !cCaveDirector.IsSequenceActive)
                    return cfg.cCaveEnterHint;
                return cfg.cCavePlantHint;
            case MissionStage.EscapeRun:
                if (StageTimer <= 0f)
                    return cfg.c4ExplodedHint;
                int remainingSecond = Mathf.CeilToInt(StageTimer);
                if (cachedC4HintText == null || cachedC4Second != remainingSecond)
                {
                    cachedC4Second = remainingSecond;
                    cachedC4HintText = string.Format(cfg.c4PlantedHintFormat, remainingSecond);
                }
                return cachedC4HintText;
            case MissionStage.EscapeCountdown:
                return cfg.escapeCountdownHint;
            case MissionStage.EndingTeleport:
                return cfg.endingTeleportHint;
            case MissionStage.Completed:
                return cfg.completedHint;
            default:
                return string.Empty;
        }
    }

    /// <summary>A 区左上角提示：出生前进 → 遭遇战（带四小波/剩余数）→ 清完继续前进。</summary>
    private string GetArenaHint(GameTextConfig cfg)
    {
        if (aWaveDirector == null) return cfg.aHintAdvance;
        if (aWaveDirector.IsCleared) return cfg.aHintContinue;
        if (!aWaveDirector.IsSequenceActive) return cfg.aHintAdvance;

        return FormatWaveHint(cfg, cfg.aHintAmbush, aWaveDirector);
    }

    /// <summary>B 区营地提示：清完四小波前显示波次进度，清完后提示找引导者，对话后提示回洞穴门口进传送门。</summary>
    private string GetBHubHint(GameTextConfig cfg)
    {
        if (bLoopDirector == null) return cfg.bHubTalkHint;
        if (bLoopDirector.IsSequenceActive)
            return FormatWaveHint(cfg, cfg.bWaveLabel, bLoopDirector);
        if (!bLoopDirector.IsCleared)
            return cfg.bHubPrepareHint;
        return bCaveExitUnlocked.Value ? cfg.bHubReturnHint : cfg.bHubTalkHint;
    }

    private string FormatWaveHint(GameTextConfig cfg, string prefix, NetworkWaveDirector director)
    {
        if (director == null) return prefix;

        bool active = director.IsSequenceActive;
        bool cleared = director.IsCleared;
        if (!active)
        {
            if (cachedWaveHintDirector == director && cachedWaveHintPrefix == prefix &&
                !cachedWaveHintActive && cachedWaveHintCleared == cleared && cachedWaveHintText != null)
                return cachedWaveHintText;

            cachedWaveHintDirector = director;
            cachedWaveHintPrefix = prefix;
            cachedWaveHintActive = false;
            cachedWaveHintCleared = cleared;
            cachedWaveHintNumber = -1;
            cachedWaveHintTotal = -1;
            cachedWaveHintRemaining = -1;
            cachedWaveHintText = cleared ? prefix + cfg.waveClearedSuffix : prefix;
            return cachedWaveHintText;
        }

        int totalWaves = Mathf.Max(0, director.WaveCount);
        int wave = Mathf.Clamp(director.CurrentWaveNumber, 1, Mathf.Max(1, totalWaves));
        NetworkWaveDirector.WavePhase phase = director.Phase;
        int remaining = director.RemainingEnemyCount;

        if (cachedWaveHintDirector == director && cachedWaveHintPrefix == prefix &&
            cachedWaveHintActive && cachedWaveHintCleared == cleared &&
            cachedWaveHintPhase == phase && cachedWaveHintNumber == wave &&
            cachedWaveHintTotal == totalWaves && cachedWaveHintRemaining == remaining &&
            cachedWaveHintText != null)
            return cachedWaveHintText;

        cachedWaveHintDirector = director;
        cachedWaveHintPrefix = prefix;
        cachedWaveHintActive = true;
        cachedWaveHintCleared = cleared;
        cachedWaveHintPhase = phase;
        cachedWaveHintNumber = wave;
        cachedWaveHintTotal = totalWaves;
        cachedWaveHintRemaining = remaining;

        if (phase == NetworkWaveDirector.WavePhase.Resting && totalWaves > 0)
            cachedWaveHintText = string.Format(cfg.waveRestingFormat, prefix, wave, totalWaves);
        else if (totalWaves > 0)
            cachedWaveHintText = string.Format(cfg.waveFightingFormat, prefix, wave, totalWaves, remaining);
        else
            cachedWaveHintText = string.Format(cfg.waveRemainingOnlyFormat, prefix, remaining);
        return cachedWaveHintText;
    }
}
