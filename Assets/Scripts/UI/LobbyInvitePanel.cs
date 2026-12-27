using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 大厅邀请面板。挂在 InvitePanel 根物件上。
/// 打开时默认选中“单人”。多人标签会先做一次真实的 TCP 可达性检测；
/// 检测通过后查询局域网内正在广播的房间；加入房间与玩家同步稍后接入。
/// </summary>
public class LobbyInvitePanel : MonoBehaviour
{
    [Header("初始显示")]
    [Tooltip("进入大厅先收起面板，按 E 靠近邀请台才打开。")]
    [SerializeField] private bool hideOnAwake = true;

    [Header("UI 引用")]
    [SerializeField] private Button singleTabButton;
    [SerializeField] private Button multiTabButton;
    [SerializeField] private Button closeButton;
    [SerializeField] private TMP_Text bodyText;

    [Header("标签颜色")]
    [SerializeField] private Color selectedTabColor = new Color(0.24f, 0.78f, 1f, 1f);
    [SerializeField] private Color normalTabColor = new Color(0.55f, 0.6f, 0.68f, 1f);

    [Header("网络可达性检测（临时预检）")]
    [Tooltip("这里只做一次 TCP 可达性探测；正式接入房间服务后，换成房间服务的健康检查地址。")]
    [SerializeField] private string probeHost = "www.baidu.com";
    [SerializeField] private int probePort = 443;
    [Min(100)]
    [SerializeField] private int probeTimeoutMilliseconds = 3000;

    [Header("房间查询（当前为局域网发现）")]
    [Tooltip("UDP 房间发现的端口，需要和 LanRoomBeacon 的 Discovery Port 一致。")]
    [SerializeField] private int roomDiscoveryPort = LanRoomDirectory.DefaultDiscoveryPort;
    [Min(100)]
    [SerializeField] private int roomQueryTimeoutMilliseconds = 1200;

    [Header("联机入口（同机直连测试）")]
    [SerializeField] private Button hostButton;
    [SerializeField] private Button joinButton;
    [Tooltip("加入时连接的大厅地址。同一台电脑双开用 127.0.0.1；局域网测试时填房主的 IP。")]
    [SerializeField] private string joinAddress = "127.0.0.1";

    private bool listenersBound;
    private CancellationTokenSource probeCts;
    private int probeVersion;
    private bool multiPlayerReady;
    private bool showingNetworkState;
    private bool networkWasListening;
    private int lastNetworkPlayerCount = -1;

    private void Awake()
    {
        BindListeners();
        if (hideOnAwake)
            gameObject.SetActive(false);
    }

    private void OnEnable()
    {
        BindListeners();
        ShowSingleTab();
    }

    private void OnDisable()
    {
        CancelProbe();
    }

    private void OnDestroy()
    {
        CancelProbe();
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
            ShowSingleTab();
    }

    public void Close()
    {
        gameObject.SetActive(false);
    }

    private void ShowSingleTab()
    {
        CancelProbe();
        multiPlayerReady = false;
        showingNetworkState = false;
        networkWasListening = false;
        SetNetworkButtonsVisible(false);

        if (bodyText != null)
            bodyText.text = "【单人】\n\n邀请面板已经打开。\n单人邀请的按钮和说明会接在这里。";

        ApplyTabVisual(true);
        Debug.Log("[LobbyInvitePanel] 当前标签：单人。", this);
    }

    private void ShowMultiTab()
    {
        CancelProbe();
        multiPlayerReady = false;
        showingNetworkState = false;
        networkWasListening = false;
        SetNetworkButtonsVisible(true);
        SetNetworkButtonsInteractable(false);

        if (bodyText != null)
            bodyText.text = "【多人】\n\n正在检测网络连接……";

        ApplyTabVisual(false);
        Debug.Log("[LobbyInvitePanel] 当前标签：多人，开始联网检测。", this);

        probeCts = new CancellationTokenSource();
        int version = probeVersion;
        _ = ProbeNetworkAsync(version, probeCts.Token);
    }

    private async Task ProbeNetworkAsync(int version, CancellationToken token)
    {
        NetworkReachabilityProbe.Result result;
        try
        {
            result = await NetworkReachabilityProbe.CheckAsync(
                probeHost, probePort, probeTimeoutMilliseconds, token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            result = new NetworkReachabilityProbe.Result(false, ex.Message);
        }

        // 用户可能在等待期间切回单人页、关闭面板或重新点了“多人”。
        if (version != probeVersion || !gameObject.activeInHierarchy)
            return;

        if (!result.Connected)
        {
            multiPlayerReady = false;
            SetNetworkButtonsInteractable(false);
            if (bodyText != null)
                bodyText.text = $"【多人】\n\n无法连接。\n原因：{result.Detail}\n\n请检查网络后，再次点击“多人”重试。\n联网失败时，多人功能不开启。";

            Debug.Log("[LobbyInvitePanel] 联网检测失败：" + result.Detail, this);
            return;
        }

        multiPlayerReady = true;
        SetNetworkButtonsInteractable(true);

        if (bodyText != null)
            bodyText.text = "【多人】\n\n网络连接正常。\n正在查询房间列表……\n\n下方可当房主，或按 Join Address 加入。";

        Debug.Log("[LobbyInvitePanel] 联网检测通过，开始查询房间：" + result.Detail, this);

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

        if (version != probeVersion || !gameObject.activeInHierarchy)
            return;

        ShowRoomQueryResult(query);
    }

    private void ShowRoomQueryResult(LanRoomQueryResult query)
    {
        if (bodyText == null) return;

        if (!query.Succeeded)
        {
            bodyText.text = $"【多人】\n\n网络连接正常，但房间查询失败。\n原因：{query.Error}\n\n请稍后再点“多人”重试。";
            Debug.LogWarning("[LobbyInvitePanel] 房间查询失败：" + query.Error, this);
            return;
        }

        if (query.Rooms.Count == 0)
        {
            bodyText.text = "【多人】\n\n网络连接正常。\n没有发现房间。\n\n先让房主创建房间，或稍后再点“多人”重试。";
            Debug.Log("[LobbyInvitePanel] 房间查询完成：没有发现房间。", this);
            return;
        }

        const int maxShown = 5;
        int shown = Math.Min(query.Rooms.Count, maxShown);
        var sb = new StringBuilder();
        sb.Append("【多人】\n\n网络连接正常，发现 ")
          .Append(query.Rooms.Count)
          .AppendLine(" 个房间：");

        for (int i = 0; i < shown; i++)
        {
            LanRoomInfo room = query.Rooms[i];
            sb.Append(i + 1).Append(". ").Append(room.roomName)
              .Append("   ").Append(room.playerCount).Append('/').Append(room.maxPlayers).AppendLine(" 人");
            sb.Append("   房主：").Append(room.hostName).Append("   任务：").AppendLine(room.missionName);
        }

        if (query.Rooms.Count > shown)
            sb.Append("……还有 ").Append(query.Rooms.Count - shown).AppendLine(" 个房间未显示。");

        sb.Append("\n（局域网发现；加入房间稍后接入）");
        bodyText.text = sb.ToString();

        Debug.Log($"[LobbyInvitePanel] 房间查询完成：发现 {query.Rooms.Count} 个房间。", this);
    }

    /// <summary>按钮“当房主”：把当前大厅交给 NetworkManager，生成本地房主玩家。</summary>
    public void HostGame()
    {
        if (!multiPlayerReady)
            return;

        LobbyNetworkCommands commands = LobbyNetworkCommands.Instance;
        if (commands == null)
        {
            if (bodyText != null)
                bodyText.text = "【多人】\n\n找不到大厅联机组件（NetworkBootstrap/LobbyNetworkCommands）。";
            Debug.LogError("[LobbyInvitePanel] 找不到 LobbyNetworkCommands.Instance。", this);
            return;
        }

        CancelProbe();
        bool started = commands.StartHostLobby("0.0.0.0");
        if (!started)
        {
            if (bodyText != null)
                bodyText.text = "【多人】\n\n开房失败：" + commands.LastMessage;
            return;
        }

        BeginShowingNetworkState();
        // 开房/加入后邀请面板已经完成使命；继续盖在大厅上会让任务台等界面看起来"没反应"。
        Close();
        Debug.Log("[LobbyInvitePanel] 房主已启动，等待其他玩家加入。", this);
    }

    /// <summary>按钮“加入”：作为客户端连接 Inspector 里 Join Address 的大厅。</summary>
    public void JoinGame()
    {
        if (!multiPlayerReady)
            return;

        LobbyNetworkCommands commands = LobbyNetworkCommands.Instance;
        if (commands == null)
        {
            if (bodyText != null)
                bodyText.text = "【多人】\n\n找不到大厅联机组件（NetworkBootstrap/LobbyNetworkCommands）。";
            Debug.LogError("[LobbyInvitePanel] 找不到 LobbyNetworkCommands.Instance。", this);
            return;
        }

        CancelProbe();
        bool started = commands.StartClientLobby(joinAddress);
        if (!started)
        {
            if (bodyText != null)
                bodyText.text = "【多人】\n\n加入失败：" + commands.LastMessage;
            return;
        }

        BeginShowingNetworkState();
        Close();
        Debug.Log("[LobbyInvitePanel] 正在连接房主：" + joinAddress + "。", this);
    }

    private void BeginShowingNetworkState()
    {
        multiPlayerReady = false;
        showingNetworkState = true;
        networkWasListening = false;
        lastNetworkPlayerCount = -1;
        SetNetworkButtonsInteractable(false);
    }

    private void Update()
    {
        if (!showingNetworkState)
            return;

        LobbyNetworkCommands commands = LobbyNetworkCommands.Instance;
        if (commands == null)
            return;

        if (commands.IsListening)
        {
            networkWasListening = true;
            int count = commands.ConnectedClientCount;
            if (bodyText != null && count != lastNetworkPlayerCount)
            {
                lastNetworkPlayerCount = count;
                bodyText.text =
                    $"【多人】\n\n联机大厅运行中。\n已连接玩家：{count} / {LobbyNetworkCommands.MaxPlayers}\n\n" +
                    (count > 1 ? "其他玩家已经加入。" : "等待其他玩家加入……") +
                    $"\n\n加入地址：{joinAddress}";
            }
        }
        else if (networkWasListening)
        {
            showingNetworkState = false;
            networkWasListening = false;
            if (bodyText != null)
                bodyText.text = "【多人】\n\n联机已停止，当前回到单机大厅。\n需要时可以重新选择“多人”再开房/加入。";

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

    private void SetNetworkButtonsInteractable(bool interactable)
    {
        if (hostButton != null)
            hostButton.interactable = interactable;
        if (joinButton != null)
            joinButton.interactable = interactable;
    }

    private void CancelProbe()
    {
        probeVersion++;
        if (probeCts != null)
        {
            probeCts.Cancel();
            probeCts.Dispose();
            probeCts = null;
        }
    }

    private void ApplyTabVisual(bool singleSelected)
    {
        SetButtonColor(singleTabButton, singleSelected ? selectedTabColor : normalTabColor);
        SetButtonColor(multiTabButton, singleSelected ? normalTabColor : selectedTabColor);
    }

    private static void SetButtonColor(Button button, Color color)
    {
        if (button != null && button.targetGraphic != null)
            button.targetGraphic.color = color;
    }
}
