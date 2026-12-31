using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using TMPro;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 大厅邀请面板。挂在 InvitePanel 根物件上。
/// 打开时默认选中“单人”。多人标签会先做一次真实的 TCP 可达性检测；
/// 检测通过后查询局域网内正在广播的房间；加入房间与玩家同步稍后接入。
/// </summary>
public class LobbyInvitePanel : MonoBehaviour
{
    public static bool IsAnyOpen { get; private set; }
    public static bool WasClosedThisFrame => Time.frameCount == closedFrame;
    private static int closedFrame = -1;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        IsAnyOpen = false;
        closedFrame = -1;
    }

    [Header("初始显示")]
    [Tooltip("进入大厅先收起面板，按 E 靠近邀请台才打开。")]
    [SerializeField] private bool hideOnAwake = true;

    [Header("UI 引用")]
    [SerializeField] private Button singleTabButton;
    [SerializeField] private Button multiTabButton;
    [SerializeField] private Button closeButton;
    [SerializeField] private TMP_Text bodyText;

    [Header("多人小页面")]
    [SerializeField] private GameObject hostRoomPage;
    [SerializeField] private TMP_Text hostRoomText;
    [SerializeField] private GameObject joinRoomPage;
    [SerializeField] private TMP_Text joinRoomText;

    [Header("标签选中效果")]
    [Tooltip("未选中的标签在场景原色基础上变暗的倍数；设为 1 表示完全保留场景颜色。")]
    [Range(0.1f, 1f)]
    [SerializeField] private float unselectedTabBrightness = 0.65f;

    [Header("局域网房间发现")]
    [Tooltip("UDP 房间发现的端口，需要和 LanRoomBeacon 的 Discovery Port 一致。")]
    [SerializeField] private int roomDiscoveryPort = LanRoomDirectory.DefaultDiscoveryPort;
    [Min(100)]
    [SerializeField] private int roomQueryTimeoutMilliseconds = 1200;

    [Header("局域网联机入口")]
    [SerializeField] private Button hostButton;
    [SerializeField] private Button joinButton;
    [Tooltip("加入页里玩家可编辑的房主 IP 输入框；选中的房间或搜索到的第一个房间会自动填进来。")]
    [SerializeField] private TMP_InputField joinAddressInput;
    [Tooltip("输入框为空或场景里没接输入框时的兜底地址。同一台电脑双开用 127.0.0.1。")]
    [SerializeField] private string joinAddress = "127.0.0.1";

    [Header("文案配置")]
    [Tooltip("大厅邀请面板所有玩家可见说明的唯一入口：Project 窗口打开 Assets/Resources/Config/GameTextConfig.asset 修改")]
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

    private bool listenersBound;
    private string hostRoomInitialText;
    private string joinRoomInitialText;
    private Color singleTabBaseColor = Color.white;
    private Color multiTabBaseColor = Color.white;
    private CancellationTokenSource queryCts;
    private int queryVersion;
    private bool multiPlayerReady;
    private bool showingNetworkState;
    private bool networkWasListening;
    private bool lastNetworkWasServer;
    private int lastNetworkPlayerCount = -1;
    private string lastJoinAddress = "127.0.0.1";

    private void Awake()
    {
        // 场景里手写的初始文案只记录一次，脚本只负责切换显示和刷新动态状态。
        if (hostRoomText != null)
            hostRoomInitialText = hostRoomText.text;
        if (joinRoomText != null)
            joinRoomInitialText = joinRoomText.text;

        // 标签颜色以场景里手动设置的颜色为基准，脚本只在选中/未选中时调整亮度。
        singleTabBaseColor = GetGraphicColor(singleTabButton);
        multiTabBaseColor = GetGraphicColor(multiTabButton);

        if (joinAddressInput != null)
        {
            joinAddressInput.text = string.IsNullOrWhiteSpace(joinAddress) ? "127.0.0.1" : joinAddress.Trim();
            lastJoinAddress = joinAddressInput.text;
        }

        BindListeners();
        if (TextConfig == null)
            Debug.LogWarning("[LobbyInvitePanel] 未找到 Assets/Resources/Config/GameTextConfig.asset，邀请面板说明文案将使用场景占位文字。", this);
        if (hideOnAwake)
            gameObject.SetActive(false);
    }

    private void OnEnable()
    {
        IsAnyOpen = true;
        BindListeners();
        // 再次打开时按当前真实状态显示：已经开房/加入就停在多人页，未联机才显示单人页。
        ShowCurrentMode();
    }

    private void OnDisable()
    {
        if (IsAnyOpen) IsAnyOpen = false;
        CancelPendingQuery();
    }

    private void OnDestroy()
    {
        CancelPendingQuery();
    }

    private void BindListeners()
    {
        if (listenersBound) return;

        if (singleTabButton != null)
            singleTabButton.onClick.AddListener(ShowSingleTab);
        if (multiTabButton != null)
            multiTabButton.onClick.AddListener(ShowMultiTab);
        if (closeButton != null)
            closeButton.onClick.AddListener(Close);
        if (hostButton != null)
            hostButton.onClick.AddListener(HostGame);
        if (joinButton != null)
            joinButton.onClick.AddListener(JoinGame);

        listenersBound = true;
    }

    public void Open()
    {
        if (!gameObject.activeSelf)
            gameObject.SetActive(true);
        else
            ShowCurrentMode();
    }

    private void ShowCurrentMode()
    {
        LobbyNetworkCommands commands = LobbyNetworkCommands.Instance;
        NetworkManager manager = NetworkManager.Singleton;
        if (commands != null && commands.IsListening && manager != null && manager.IsListening)
        {
            ShowOnlineMode(manager.IsServer);
            return;
        }

        ShowSingleTab();
    }

    private void ShowOnlineMode(bool isServer)
    {
        CancelPendingQuery();
        multiPlayerReady = false;
        showingNetworkState = true;
        networkWasListening = true;
        lastNetworkPlayerCount = -1;
        lastNetworkWasServer = false;

        SetNetworkButtonsVisible(true);
        SetMultiPagesVisible(true);
        SetNetworkButtonsInteractable(false);
        RestoreRoomInitialTexts();

        if (bodyText != null)
            bodyText.gameObject.SetActive(false);

        ApplyTabVisual(false);
        LobbyNetworkCommands commands = LobbyNetworkCommands.Instance;
        ApplyNetworkStateText(isServer, commands != null ? commands.ConnectedClientCount : 0);
    }

    private void ApplyNetworkStateText(bool isServer, int count)
    {
        GameTextConfig cfg = TextConfig;
        if (isServer)
        {
            string statusText = count > 1
                ? HostText(cfg?.inviteHostOtherJoinedText)
                : HostText(cfg?.inviteHostWaitingText);
            LobbyNetworkCommands commands = LobbyNetworkCommands.Instance;
            ushort hostPort = commands != null && commands.IsListening
                ? commands.HostPort
                : LobbyNetworkCommands.DefaultPort;
            SetHostText(HostFormatted(cfg?.inviteHostOnlineFormat,
                count,
                LobbyNetworkCommands.MaxPlayers,
                statusText,
                LanNetworkUtility.FormatLocalIPv4List(),
                hostPort));
            SetJoinText(JoinText(cfg?.inviteJoinHostSideText));
        }
        else
        {
            string address = string.IsNullOrWhiteSpace(lastJoinAddress) ? "127.0.0.1" : lastJoinAddress;
            SetHostText(HostText(cfg?.inviteHostClientSideText));
            SetJoinText(count >= 1
                ? JoinFormatted(cfg?.inviteJoinConnectedFormat, count, LobbyNetworkCommands.MaxPlayers)
                : JoinFormatted(cfg?.inviteJoinConnectingFormat, address));
        }
    }

    public void Close()
    {
        if (!gameObject.activeSelf) return;
        closedFrame = Time.frameCount;
        gameObject.SetActive(false);
    }

    private void ShowSingleTab()
    {
        CancelPendingQuery();
        multiPlayerReady = false;
        showingNetworkState = false;
        networkWasListening = false;
        SetNetworkButtonsVisible(false);
        SetMultiPagesVisible(false);

        if (bodyText != null)
            bodyText.gameObject.SetActive(true);

        ApplyTabVisual(true);
    }

    private void ShowMultiTab()
    {
        CancelPendingQuery();
        multiPlayerReady = true;
        showingNetworkState = false;
        networkWasListening = false;
        SetNetworkButtonsVisible(true);
        SetMultiPagesVisible(true);
        SetNetworkButtonsInteractable(true);
        RestoreRoomInitialTexts();
        GameTextConfig cfg = TextConfig;
        SetHostText(HostFormatted(cfg?.inviteHostIdleFormat,
            LanNetworkUtility.FormatLocalIPv4List(),
            LobbyNetworkCommands.DefaultPort));

        if (bodyText != null)
            bodyText.gameObject.SetActive(false);

        ApplyTabVisual(false);

        SetJoinText(JoinText(cfg?.inviteJoinSearchingText));
        queryCts = new CancellationTokenSource();
        int version = queryVersion;
        _ = QueryRoomsAsync(version, queryCts.Token);
    }

    /// <summary>
    /// 局域网联机不依赖外网连通性：直接发 UDP 房间查询即可，
    /// 避免没有外网的局域网环境下被“外网可达性探测”误拦住。
    /// </summary>
    private async Task QueryRoomsAsync(int version, CancellationToken token)
    {
        LanRoomQueryResult query;
        try
        {
            query = await LanRoomDirectory.QueryAsync(
                roomDiscoveryPort, roomQueryTimeoutMilliseconds, token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            query = LanRoomQueryResult.Failure(ex.Message);
        }

        if (version != queryVersion || !gameObject.activeInHierarchy)
            return;

        ShowRoomQueryResult(query);
    }

    private void ShowRoomQueryResult(LanRoomQueryResult query)
    {
        if (joinRoomText == null) return;
        GameTextConfig cfg = TextConfig;

        if (!query.Succeeded)
        {
            SetJoinText(JoinFormatted(cfg?.inviteJoinSearchFailedFormat, query.Error));
            Debug.LogWarning("[LobbyInvitePanel] 房间查询失败：" + query.Error, this);
            return;
        }

        if (query.Rooms.Count == 0)
        {
            SetJoinText(JoinFormatted(cfg?.inviteJoinNoRoomsFormat,
                roomDiscoveryPort,
                LobbyNetworkCommands.DefaultPort));
            return;
        }

        const int maxShown = 5;
        int shown = Math.Min(query.Rooms.Count, maxShown);
        var sb = new StringBuilder();
        sb.AppendLine(JoinFormatted(cfg?.inviteJoinRoomsHeaderFormat, query.Rooms.Count));

        for (int i = 0; i < shown; i++)
        {
            LanRoomInfo room = query.Rooms[i];
            sb.AppendLine(JoinFormatted(cfg?.inviteJoinRoomEntryFormat,
                i + 1,
                room.roomName,
                room.playerCount,
                room.maxPlayers,
                room.hostName,
                room.address,
                room.missionName));
        }

        if (query.Rooms.Count > shown)
            sb.AppendLine(JoinFormatted(cfg?.inviteJoinRoomsOverflowFormat, query.Rooms.Count - shown));

        // 自动把第一个搜到的房间 IP 填进加入地址，玩家直接点“加入”即可；
        // 也可以手动改输入框换成别的房间 IP。
        SetJoinAddressText(query.Rooms[0].address);
        sb.AppendLine().Append(JoinText(cfg?.inviteJoinAutoFillText));
        SetJoinText(sb.ToString().TrimEnd());

    }

    /// <summary>按钮“当房主”：把当前大厅交给 NetworkManager，生成本地房主玩家。</summary>
    public void HostGame()
    {
        if (!multiPlayerReady)
            return;

        GameTextConfig cfg = TextConfig;
        LobbyNetworkCommands commands = LobbyNetworkCommands.Instance;
        if (commands == null)
        {
            SetHostText(HostText(cfg?.inviteMissingNetworkCommandsText));
            Debug.LogError("[LobbyInvitePanel] 找不到 LobbyNetworkCommands.Instance。", this);
            return;
        }

        CancelPendingQuery();
        bool started = commands.StartHostLobby("0.0.0.0");
        if (!started)
        {
            SetHostText(HostFormatted(cfg?.inviteHostFailedFormat, commands.LastMessage));
            return;
        }

        BeginShowingNetworkState();
        SetHostText(HostText(cfg?.inviteHostCreatingText));
        SetJoinText(JoinText(cfg?.inviteJoinHostSideText));
        // 创建成功后收起面板，玩家才能看到任务台的交互提示并继续操作；再次打开会直接显示多人页。
        Close();
    }

    /// <summary>按钮“加入”：作为客户端连接 Inspector 里 Join Address 的大厅。</summary>
    public void JoinGame()
    {
        if (!multiPlayerReady)
            return;

        GameTextConfig cfg = TextConfig;
        LobbyNetworkCommands commands = LobbyNetworkCommands.Instance;
        if (commands == null)
        {
            SetJoinText(JoinText(cfg?.inviteMissingNetworkCommandsText));
            Debug.LogError("[LobbyInvitePanel] 找不到 LobbyNetworkCommands.Instance。", this);
            return;
        }

        CancelPendingQuery();
        string rawAddress = joinAddressInput != null ? joinAddressInput.text : joinAddress;
        if (!LanNetworkUtility.TryNormalizeIPv4(rawAddress, out string normalizedAddress))
        {
            string shown = string.IsNullOrWhiteSpace(rawAddress)
                ? JoinText(cfg?.inviteEmptyAddressText)
                : rawAddress.Trim();
            SetJoinText(JoinFormatted(cfg?.inviteJoinInvalidAddressFormat, shown));
            return;
        }

        if (joinAddressInput != null)
            joinAddressInput.SetTextWithoutNotify(normalizedAddress);
        lastJoinAddress = normalizedAddress;

        bool started = commands.StartClientLobby(normalizedAddress);
        if (!started)
        {
            SetJoinText(JoinFormatted(cfg?.inviteJoinFailedFormat, commands.LastMessage));
            return;
        }

        BeginShowingNetworkState();
        SetHostText(HostText(cfg?.inviteHostClientSideText));
        SetJoinText(JoinFormatted(cfg?.inviteJoinConnectingFormat, normalizedAddress));
        // 加入流程启动后同样收起面板，避免挡住任务台提示；再次打开会显示当前联机状态。
        Close();
    }

    private void BeginShowingNetworkState()
    {
        multiPlayerReady = false;
        showingNetworkState = true;
        networkWasListening = false;
        lastNetworkPlayerCount = -1;
        lastNetworkWasServer = false;
        SetNetworkButtonsInteractable(false);
    }

    private void Update()
    {
        // 游戏模式面板打开时，ESC 优先关闭面板本身；本帧不再让设置/背包菜单响应同一按 ESC。
        if (GameInput.Cancel.WasPressedThisFrame())
        {
            Close();
            return;
        }

        if (!showingNetworkState)
            return;

        LobbyNetworkCommands commands = LobbyNetworkCommands.Instance;
        if (commands == null)
            return;

        if (commands.IsListening)
        {
            networkWasListening = true;
            NetworkManager manager = NetworkManager.Singleton;
            bool isServer = manager != null && manager.IsServer;
            int count = commands.ConnectedClientCount;
            if (count == lastNetworkPlayerCount && isServer == lastNetworkWasServer)
                return;

            lastNetworkPlayerCount = count;
            lastNetworkWasServer = isServer;
            ApplyNetworkStateText(isServer, count);
        }
        else if (networkWasListening)
        {
            showingNetworkState = false;
            networkWasListening = false;
            multiPlayerReady = false;
            string stoppedText = TextConfig?.inviteStoppedText;
            SetHostText(HostText(stoppedText));
            SetJoinText(JoinText(stoppedText));
            SetNetworkButtonsInteractable(false);

        }
    }

    private void SetNetworkButtonsVisible(bool visible)
    {
        if (hostButton != null)
            hostButton.gameObject.SetActive(visible);
        if (joinButton != null)
            joinButton.gameObject.SetActive(visible);
    }

    private void SetMultiPagesVisible(bool visible)
    {
        if (hostRoomPage != null)
            hostRoomPage.SetActive(visible);
        if (joinRoomPage != null)
            joinRoomPage.SetActive(visible);
    }

    private void RestoreRoomInitialTexts()
    {
        if (hostRoomText != null)
            hostRoomText.text = hostRoomInitialText;
        if (joinRoomText != null)
            joinRoomText.text = joinRoomInitialText;
    }

    private static string FormatText(string format, params object[] args)
    {
        if (string.IsNullOrEmpty(format)) return string.Empty;
        try
        {
            return string.Format(format, args);
        }
        catch (FormatException)
        {
            Debug.LogWarning("[LobbyInvitePanel] GameTextConfig 文案占位符格式有误：" + format);
            return format;
        }
    }

    private string HostFormatted(string format, params object[] args)
    {
        string text = FormatText(format, args);
        return string.IsNullOrEmpty(text) ? (hostRoomInitialText ?? string.Empty) : text;
    }

    private string JoinFormatted(string format, params object[] args)
    {
        string text = FormatText(format, args);
        return string.IsNullOrEmpty(text) ? (joinRoomInitialText ?? string.Empty) : text;
    }

    private string HostText(string value)
    {
        return string.IsNullOrEmpty(value) ? (hostRoomInitialText ?? string.Empty) : value;
    }

    private string JoinText(string value)
    {
        return string.IsNullOrEmpty(value) ? (joinRoomInitialText ?? string.Empty) : value;
    }

    private void SetHostText(string value)
    {
        if (hostRoomText != null)
            hostRoomText.text = value;
    }

    private void SetJoinText(string value)
    {
        if (joinRoomText != null)
            joinRoomText.text = value;
    }

    private void SetJoinAddressText(string address)
    {
        if (joinAddressInput == null || string.IsNullOrWhiteSpace(address)) return;
        joinAddressInput.SetTextWithoutNotify(address.Trim());
    }

    private void SetNetworkButtonsInteractable(bool interactable)
    {
        if (hostButton != null)
            hostButton.interactable = interactable;
        if (joinButton != null)
            joinButton.interactable = interactable;
    }

    private void CancelPendingQuery()
    {
        queryVersion++;
        if (queryCts != null)
        {
            queryCts.Cancel();
            queryCts.Dispose();
            queryCts = null;
        }
    }

    private void ApplyTabVisual(bool singleSelected)
    {
        SetButtonColor(singleTabButton, singleTabBaseColor, singleSelected);
        SetButtonColor(multiTabButton, multiTabBaseColor, !singleSelected);
    }

    private static Color GetGraphicColor(Button button)
    {
        if (button != null && button.targetGraphic != null)
            return button.targetGraphic.color;
        return Color.white;
    }

    private void SetButtonColor(Button button, Color baseColor, bool selected)
    {
        if (button == null || button.targetGraphic == null)
            return;

        float brightness = selected ? 1f : unselectedTabBrightness;
        button.targetGraphic.color = new Color(
            baseColor.r * brightness,
            baseColor.g * brightness,
            baseColor.b * brightness,
            baseColor.a);
    }
}
