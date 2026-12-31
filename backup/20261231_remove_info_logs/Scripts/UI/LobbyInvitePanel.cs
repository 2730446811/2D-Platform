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
        Debug.Log("[LobbyInvitePanel] 当前标签：多人（保持当前联机模式）。", this);
    }

    private void ApplyNetworkStateText(bool isServer, int count)
    {
        if (isServer)
        {
            SetHostText(
                $"当前房间人数：{count} / {LobbyNetworkCommands.MaxPlayers}\n\n" +
                (count > 1 ? "其他玩家已加入。" : "等待其他玩家加入……") +
                $"\n\n房主局域网 IP：{LanNetworkUtility.FormatLocalIPv4List()}" +
                $"\n端口：{LobbyNetworkCommands.DefaultPort}" +
                "\n\n其他电脑请在同一局域网下，在右侧输入上面的 IP 后点“加入”。同机双开测试填 127.0.0.1。");
            SetJoinText("当前作为房主运行，\n无需加入其他房间。");
        }
        else
        {
            string address = string.IsNullOrWhiteSpace(lastJoinAddress) ? "127.0.0.1" : lastJoinAddress;
            SetHostText("当前作为客户端加入房间，\n不能同时创建房间。");
            SetJoinText(count >= 1
                ? $"已连接房主。\n当前房间人数：{count} / {LobbyNetworkCommands.MaxPlayers}"
                : "正在连接房主：\n" + address + "……");
        }
    }

    private static string BuildHostIdleText()
    {
        return "点“当房主”创建房间。\n\n" +
               $"本机局域网 IP：{LanNetworkUtility.FormatLocalIPv4List()}\n" +
               $"端口：{LobbyNetworkCommands.DefaultPort}\n\n" +
               "创建后会显示实时人数和加入地址。";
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
        Debug.Log("[LobbyInvitePanel] 当前标签：单人。", this);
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
        SetHostText(BuildHostIdleText());

        if (bodyText != null)
            bodyText.gameObject.SetActive(false);

        ApplyTabVisual(false);
        Debug.Log("[LobbyInvitePanel] 当前标签：多人，开始搜索局域网房间。", this);

        SetJoinText("正在搜索同一局域网内的房间……\n\n也可以在下方输入房主 IP 后直接点“加入”。");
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

        if (!query.Succeeded)
        {
            SetJoinText("搜索房间失败。\n原因：" + query.Error + "\n\n可在下方直接填写房主 IP 加入，或重新点“多人”刷新。");
            Debug.LogWarning("[LobbyInvitePanel] 房间查询失败：" + query.Error, this);
            return;
        }

        if (query.Rooms.Count == 0)
        {
            SetJoinText("未发现附近房间。\n\n可在下方填写房主 IP 后点“加入”；\n请确认双方在同一局域网、房主已创建房间，且防火墙允许本游戏（UDP 47777 / TCP 7777）。");
            Debug.Log("[LobbyInvitePanel] 房间查询完成：没有发现房间。", this);
            return;
        }

        const int maxShown = 5;
        int shown = Math.Min(query.Rooms.Count, maxShown);
        var sb = new StringBuilder();
        sb.Append("检测到 ").Append(query.Rooms.Count).AppendLine(" 个房间：");

        for (int i = 0; i < shown; i++)
        {
            LanRoomInfo room = query.Rooms[i];
            sb.Append(i + 1).Append(". ").Append(room.roomName)
              .Append("  ").Append(room.playerCount).Append('/').Append(room.maxPlayers).AppendLine(" 人");
            sb.Append("   房主：").Append(room.hostName)
              .Append("  IP：").Append(room.address).AppendLine();
            sb.Append("   任务：").AppendLine(room.missionName);
        }

        if (query.Rooms.Count > shown)
            sb.Append("……还有 ").Append(query.Rooms.Count - shown).AppendLine(" 个房间未显示。");

        // 自动把第一个搜到的房间 IP 填进加入地址，玩家直接点“加入”即可；
        // 也可以手动改输入框换成别的房间 IP。
        SetJoinAddressText(query.Rooms[0].address);
        sb.AppendLine().Append("已自动填入第 1 个房间的 IP，可直接点“加入”。");
        SetJoinText(sb.ToString().TrimEnd());

        Debug.Log($"[LobbyInvitePanel] 房间查询完成：发现 {query.Rooms.Count} 个房间，已填入 {query.Rooms[0].address}。", this);
    }

    /// <summary>按钮“当房主”：把当前大厅交给 NetworkManager，生成本地房主玩家。</summary>
    public void HostGame()
    {
        if (!multiPlayerReady)
            return;

        LobbyNetworkCommands commands = LobbyNetworkCommands.Instance;
        if (commands == null)
        {
            SetHostText("找不到大厅联机组件（NetworkBootstrap/LobbyNetworkCommands）。");
            Debug.LogError("[LobbyInvitePanel] 找不到 LobbyNetworkCommands.Instance。", this);
            return;
        }

        CancelPendingQuery();
        bool started = commands.StartHostLobby("0.0.0.0");
        if (!started)
        {
            SetHostText("创建房间失败：\n" + commands.LastMessage);
            return;
        }

        BeginShowingNetworkState();
        SetHostText("正在创建房间……");
        SetJoinText("当前作为房主运行，\n无需加入其他房间。");
        Debug.Log("[LobbyInvitePanel] 房主已启动，等待其他玩家加入。", this);
        // 创建成功后收起面板，玩家才能看到任务台的交互提示并继续操作；再次打开会直接显示多人页。
        Close();
    }

    /// <summary>按钮“加入”：作为客户端连接 Inspector 里 Join Address 的大厅。</summary>
    public void JoinGame()
    {
        if (!multiPlayerReady)
            return;

        LobbyNetworkCommands commands = LobbyNetworkCommands.Instance;
        if (commands == null)
        {
            SetJoinText("找不到大厅联机组件（NetworkBootstrap/LobbyNetworkCommands）。");
            Debug.LogError("[LobbyInvitePanel] 找不到 LobbyNetworkCommands.Instance。", this);
            return;
        }

        CancelPendingQuery();
        string rawAddress = joinAddressInput != null ? joinAddressInput.text : joinAddress;
        if (!LanNetworkUtility.TryNormalizeIPv4(rawAddress, out string normalizedAddress))
        {
            string shown = string.IsNullOrWhiteSpace(rawAddress) ? "（空）" : rawAddress.Trim();
            SetJoinText("加入地址不正确：" + shown +
                        "\n请输入房主电脑的局域网 IPv4 地址，例如 192.168.1.20。");
            return;
        }

        if (joinAddressInput != null)
            joinAddressInput.SetTextWithoutNotify(normalizedAddress);
        lastJoinAddress = normalizedAddress;

        bool started = commands.StartClientLobby(normalizedAddress);
        if (!started)
        {
            SetJoinText("加入失败：\n" + commands.LastMessage);
            return;
        }

        BeginShowingNetworkState();
        SetHostText("当前作为客户端加入房间，\n不能同时创建房间。");
        SetJoinText("正在连接房主：\n" + normalizedAddress + "……");
        Debug.Log("[LobbyInvitePanel] 正在连接房主：" + normalizedAddress + "。", this);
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
            SetHostText("联机已停止。\n可重新点击“多人”重试。");
            SetJoinText("联机已停止。\n可重新点击“多人”重试。");
            SetNetworkButtonsInteractable(false);

            Debug.Log("[LobbyInvitePanel] 联机已停止。", this);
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
