using System;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// 任务会话容器（挂在 NetworkBootstrap 上，跨场景常驻）。
/// 职责：
/// 1. 单机大厅 / 联机房主：本地这份 QuestState 就是权威，只有这里的 Server* 方法能修改它；
/// 2. 联机客户端：QuestState 只是只读镜像，由房主通过命名消息同步，客户端点“接受任务”只能发请求；
/// 3. 状态一变就广播给所有客户端，并触发 StateChanged 供任务台 UI 刷新。
/// 不用 NetworkBehaviour 是为了不新增 NetworkObject 预制体并让它跨场景常驻，状态很小（3 个整数）。
/// </summary>
[DisallowMultipleComponent]
public sealed class QuestSession : MonoBehaviour
{
    public static QuestSession Instance { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        Instance = null;
    }

    private const string StateMessage = "Quest.State";
    private const string AcceptRequestMessage = "Quest.AcceptRequest";

    [SerializeField] private string lastLog = "";

    private readonly QuestState authoritativeState = new QuestState();
    private readonly QuestState clientView = new QuestState();
    private NetworkManager manager;
    private bool callbacksRegistered;
    private bool preserveAuthorityStateOnNextServerStart;

    /// <summary>状态变化（接受、推进目标、完成、重置、收到房主同步）时触发。</summary>
    public event Action StateChanged;

    /// <summary>当前应当读取的状态：单机/房主读权威状态，客户端读镜像。</summary>
    public QuestState State => IsAuthority ? authoritativeState : clientView;

    /// <summary>单机大厅或联机房主 —— 只有它们是权威。</summary>
    public bool IsAuthority => manager == null || !manager.IsListening || manager.IsServer;

    /// <summary>只用于调试/日志。</summary>
    public string LastLog => lastLog;

    private void Awake()
    {
        // 与 LobbyNetworkCommands 同步：重复场景里的 QuestSession 不能顶掉常驻实例。
        if (Instance != null && Instance != this)
        {
            enabled = false;
            return;
        }

        Instance = this;
        manager = GetComponent<NetworkManager>();
    }

    private void Start()
    {
        if (manager == null) manager = NetworkManager.Singleton;
        RegisterCallbacks();
    }

    private void OnDestroy()
    {
        UnregisterCallbacks();
        if (Instance == this) Instance = null;
    }

    private void RegisterCallbacks()
    {
        if (callbacksRegistered || manager == null) return;
        callbacksRegistered = true;

        manager.OnServerStarted += HandleServerStarted;
        manager.OnServerStopped += HandleServerStopped;
        manager.OnClientStopped += HandleClientStopped;
        manager.OnClientStarted += HandleClientStarted;
        manager.OnClientConnectedCallback += HandleClientConnected;
        if (manager.CustomMessagingManager != null)
            manager.CustomMessagingManager.RegisterNamedMessageHandler(StateMessage, HandleStateMessage);
    }

    private void HandleClientStarted()
    {
        manager.CustomMessagingManager?.UnregisterNamedMessageHandler(StateMessage);
        manager.CustomMessagingManager?.RegisterNamedMessageHandler(StateMessage, HandleStateMessage);
    }

    private void UnregisterCallbacks()
    {
        if (!callbacksRegistered) return;
        callbacksRegistered = false;

        if (manager != null)
        {
            manager.OnServerStarted -= HandleServerStarted;
            manager.OnServerStopped -= HandleServerStopped;
            manager.OnClientStopped -= HandleClientStopped;
            manager.OnClientStarted -= HandleClientStarted;
            manager.OnClientConnectedCallback -= HandleClientConnected;
            manager.CustomMessagingManager?.UnregisterNamedMessageHandler(StateMessage);
        }
    }

    private void HandleServerStarted()
    {
        // 第一次注册消息处理器时 manager 可能还没开始监听，这里补注册。
        manager.CustomMessagingManager?.RegisterNamedMessageHandler(AcceptRequestMessage, HandleAcceptRequestMessage);
        manager.CustomMessagingManager?.UnregisterNamedMessageHandler(StateMessage);
        manager.CustomMessagingManager?.RegisterNamedMessageHandler(StateMessage, HandleStateMessage);

        if (preserveAuthorityStateOnNextServerStart)
        {
            // 单人模式出发时，本地 Host 是为这一局临时启动的：保留大厅里已经接受的任务。
            preserveAuthorityStateOnNextServerStart = false;
            lastLog = "单人本地 Host 启动：保留大厅已接受的任务状态。";
            Debug.Log("[QuestSession] " + lastLog);
        }
        else
        {
            authoritativeState.Reset();
            lastLog = "房主开局：任务状态已重置为未接受。";
        }

        NotifyChanged();
        BroadcastStateToAll();
    }

    /// <summary>单人出发前调用：下一次本地 StartHost 不清空当前已接受的任务。</summary>
    public void PrepareAuthorityStateForSoloHost()
    {
        preserveAuthorityStateOnNextServerStart = true;
    }

    /// <summary>本地 StartHost 失败时撤销保留标记，避免影响之后的房主开局。</summary>
    public void CancelPreparedSoloHost()
    {
        preserveAuthorityStateOnNextServerStart = false;
    }

    private void HandleServerStopped(bool wasHost)
    {
        manager.CustomMessagingManager?.UnregisterNamedMessageHandler(AcceptRequestMessage);
        authoritativeState.Reset();
        clientView.Reset();
        NotifyChanged();
    }

    private void HandleClientStopped(bool wasConnected)
    {
        clientView.Reset();
        NotifyChanged();
    }

    // 新客户端连进来时，把房主当前的权威状态单独发一份给它，后加入的人也能看到“已接受”。
    private void HandleClientConnected(ulong clientId)
    {
        if (!manager.IsServer || !manager.IsListening) return;
        SendStateTo(clientId);
    }

    private void HandleAcceptRequestMessage(ulong senderClientId, FastBufferReader reader)
    {
        if (!manager.IsServer || !manager.IsListening) return;

        int requested = 0;
        reader.ReadValueSafe(out requested);

        Debug.Log("[QuestSession] 收到客户端 " + senderClientId + " 的接受任务请求：" + (QuestId)requested);
        if (TryAcceptOnAuthority((QuestId)requested))
        {
            SendStateTo(senderClientId);
        }
    }

    private void HandleStateMessage(ulong senderClientId, FastBufferReader reader)
    {
        // 只有客户端的镜像接收房主同步；房主自己的权威状态不被别人覆盖。
        if (manager == null || !manager.IsListening || manager.IsServer) return;

        int questId = 0;
        int phase = 0;
        int mask = 0;
        reader.ReadValueSafe(out questId);
        reader.ReadValueSafe(out phase);
        reader.ReadValueSafe(out mask);

        clientView.ApplySnapshot((QuestId)questId, (QuestPhase)phase, mask);
        lastLog = "收到房主任务状态：" + clientView.GetPhaseText();
        NotifyChanged();
    }

    /// <summary>
    /// 任务台“接受任务”按钮/未来客户端请求入口。
    /// 单机/房主直接改权威状态；客户端只发请求，等房主校验并同步回来。
    /// </summary>
    public bool RequestAccept(QuestId questId)
    {
        if (IsAuthority)
            return TryAcceptOnAuthority(questId);

        if (manager == null || !manager.IsListening || manager.CustomMessagingManager == null)
            return false;

        using (FastBufferWriter writer = new FastBufferWriter(sizeof(int), Allocator.Temp))
        {
            writer.WriteValueSafe((int)questId);
            manager.CustomMessagingManager.SendNamedMessage(
                AcceptRequestMessage, 0UL, writer, NetworkDelivery.ReliableSequenced);
        }
        lastLog = "已向房主发送接受任务请求：等待房主确认。";
        return true;
    }

    private bool TryAcceptOnAuthority(QuestId questId)
    {
        if (!authoritativeState.Accept(questId))
        {
            Debug.Log("[QuestSession] 无法接受任务：" + questId + "，当前状态 " + authoritativeState.GetPhaseText());
            return false;
        }

        lastLog = "房主已接受任务：" + (QuestCatalog.Get(questId)?.Title ?? questId.ToString());
        Debug.Log("[QuestSession] " + lastLog);
        NotifyChanged();
        BroadcastStateToAll();
        return true;
    }

    // ---------- 以下 Server* 方法只允许房主/服务器调用，供后续出发门、任务流程、结算使用 ----------

    public bool ServerReset()
    {
        if (!IsAuthority) return false;
        authoritativeState.Reset();
        lastLog = "任务状态已重置。";
        NotifyChanged();
        BroadcastStateToAll();
        return true;
    }

    public bool ServerBeginRun()
    {
        if (!IsAuthority || !authoritativeState.BeginRun()) return false;
        lastLog = "任务进入进行中。";
        NotifyChanged();
        BroadcastStateToAll();
        return true;
    }

    public bool ServerMarkObjective(QuestObjective objective)
    {
        if (!IsAuthority || !authoritativeState.MarkObjectiveDone(objective)) return false;
        lastLog = "任务目标完成：" + objective + "（" + authoritativeState.CompletedObjectiveCount + "）";
        NotifyChanged();
        BroadcastStateToAll();
        return true;
    }

    public bool ServerComplete()
    {
        if (!IsAuthority || !authoritativeState.Complete()) return false;
        lastLog = "任务已完成。";
        NotifyChanged();
        BroadcastStateToAll();
        return true;
    }

    public bool ServerReturnToAccepted()
    {
        if (!IsAuthority || !authoritativeState.ReturnToAccepted()) return false;
        lastLog = "任务退回已接受。";
        NotifyChanged();
        BroadcastStateToAll();
        return true;
    }

    private void BroadcastStateToAll()
    {
        if (manager == null || !manager.IsListening || !manager.IsServer || manager.CustomMessagingManager == null)
            return;

        using (FastBufferWriter writer = BuildStateWriter())
        {
            manager.CustomMessagingManager.SendNamedMessageToAll(StateMessage, writer, NetworkDelivery.ReliableSequenced);
        }
    }

    private void SendStateTo(ulong clientId)
    {
        if (manager == null || !manager.IsListening || !manager.IsServer || manager.CustomMessagingManager == null)
            return;

        using (FastBufferWriter writer = BuildStateWriter())
        {
            manager.CustomMessagingManager.SendNamedMessage(
                StateMessage, clientId, writer, NetworkDelivery.ReliableSequenced);
        }
    }

    private FastBufferWriter BuildStateWriter()
    {
        FastBufferWriter writer = new FastBufferWriter(sizeof(int) * 3, Allocator.Temp);
        writer.WriteValueSafe((int)authoritativeState.QuestId);
        writer.WriteValueSafe((int)authoritativeState.Phase);
        writer.WriteValueSafe(authoritativeState.CompletedObjectiveMask);
        return writer;
    }

    private void NotifyChanged()
    {
        StateChanged?.Invoke();
    }
}