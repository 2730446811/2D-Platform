using System;
using TMPro;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// 大厅任务台 / 成长面板控制器（纯控制器，不生成任何界面）。
/// 面板本体是 LobbyRoom 场景 Canvas_Lobby 下手搭的 MissionBoardPanel（UGUI），
/// 这里只负责：靠近 MissionBoard 按 F 打开、切换「任务 / 成长」页、刷新金币与基础属性、购买升级、F/Esc 关闭。
/// 不暂停、不锁移动。
/// </summary>
[DisallowMultipleComponent]
public sealed class LobbyBoardHud : MonoBehaviour
{
    [Serializable]
    public sealed class StatRow
    {
        [Tooltip("对应 ProfileCatalog.BaseStats 的下标：0体魄/1锋刃/2灵泉/3回响/4疾步/5暴击")]
        public int statIndex;
        [Tooltip("静态名称文本（场景里手写：生命值 / 伤害 / 速度）。代码不会覆盖它。")]
        public TMP_Text nameLevelText;
        [Tooltip("动态等级文本（单独的子 TMP，代码只刷这个：Lv.0/5）。")]
        public TMP_Text levelText;
        [Tooltip("静态说明文本（场景里手写：最大生命 +1）。代码不会覆盖它。")]
        public TMP_Text descText;
        [Tooltip("动态加成文本（单独的子 TMP，代码只刷这个：（当前 +0））。")]
        public TMP_Text bonusText;
        public Button upgradeButton;
        public TMP_Text upgradeLabel;
    }

    public static bool IsBoardOpen { get; private set; }

    [Header("面板引用（从 Hierarchy 拖进来）")]
    public GameObject rootPanel;
    public GameObject questPage;
    public GameObject growthPage;

    [Header("按钮与文字")]
    public Button questTabButton;
    public Button growthTabButton;
    public Button closeButton;
    public TMP_Text goldText;
    public TMP_Text noticeText;

    [Header("任务页（QuestPage）")]
    public TMP_Text questTitleText;
    public TMP_Text questBodyText;
    public TMP_Text questStateText;
    public Button acceptButton;
    public TMP_Text acceptButtonLabel;

    [Header("任务奖励")]
    public int questRewardGold = 50;

    [Header("文案配置")]
    [Tooltip("大厅任务台所有玩家可见说明的唯一入口：Project 窗口打开 Assets/Resources/Config/GameTextConfig.asset 修改")]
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

    [Header("标签选中效果（以场景里标签文字原色为基准）")]
    [Tooltip("未选中标签相对场景原色的亮度系数；设为 1 则完全不改场景颜色。")]
    [Range(0.1f, 1f)] public float unselectedTabBrightness = 0.65f;

    [Header("成长页行映射（只填对应关系；名称/说明写在场景文本里，代码不覆盖）")]
    public StatRow[] rows = new StatRow[0];

    private NetworkPlayer localNetworkPlayer;
    private PlayerController offlineLocal;
    private int boardTab; // 0 = 任务，1 = 成长
    private Transform missionBoard;
    private string notice = "";
    private float noticeUntil;
    private bool noticeWarning;
    private bool listenersBound;
    private Color questTabBaseColor = Color.white;
    private Color growthTabBaseColor = Color.white;
    private string goldTextInitial = "";
    private bool baseVisualsCaptured;

    private static bool LegacySessionMenuOpen =>
        SessionMenuController.Instance != null && SessionMenuController.Instance.IsOpen;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        IsBoardOpen = false;
    }

    private void Awake()
    {
        CaptureSceneVisualBases();
        BindListeners();
        if (TextConfig == null)
            Debug.LogWarning("[LobbyBoardHud] 未找到 Assets/Resources/Config/GameTextConfig.asset，任务台说明文案将不会显示。", this);
        if (rootPanel != null)
            rootPanel.SetActive(false);
    }

    private void CaptureSceneVisualBases()
    {
        if (baseVisualsCaptured) return;
        baseVisualsCaptured = true;

        questTabBaseColor = GetLabelColor(questTabButton, Color.white);
        growthTabBaseColor = GetLabelColor(growthTabButton, Color.white);
        if (goldText != null) goldTextInitial = goldText.text ?? "";
    }

    private static Color GetLabelColor(Button button, Color fallback)
    {
        if (button == null) return fallback;
        TMP_Text label = button.GetComponentInChildren<TMP_Text>(true);
        return label != null ? label.color : fallback;
    }

    private void ApplyTabVisual(Button button, Color baseColor, bool selected)
    {
        if (button == null) return;
        TMP_Text label = button.GetComponentInChildren<TMP_Text>(true);
        if (label == null) return;

        if (selected)
        {
            label.color = baseColor;
            return;
        }

        float brightness = Mathf.Clamp(unselectedTabBrightness, 0.1f, 1f);
        label.color = new Color(baseColor.r * brightness, baseColor.g * brightness,
            baseColor.b * brightness, baseColor.a);
    }

    private void ApplyGoldText()
    {
        if (goldText == null) return;
        if (string.IsNullOrEmpty(goldTextInitial))
        {
            goldText.text = PlayerProfile.Gold.ToString();
            return;
        }

        // 保留场景里手写的“金币  ”前缀，只替换末尾的占位数字。
        int end = goldTextInitial.Length;
        while (end > 0 && char.IsWhiteSpace(goldTextInitial[end - 1])) end--;
        int start = end;
        while (start > 0 && char.IsDigit(goldTextInitial[start - 1])) start--;
        if (start < end)
            goldText.text = goldTextInitial.Substring(0, start) + PlayerProfile.Gold;
        else
            goldText.text = goldTextInitial + "  " + PlayerProfile.Gold;
    }

    private void OnEnable()
    {
        QuestSession session = QuestSession.Instance;
        if (session != null) session.StateChanged += HandleQuestStateChanged;
    }

    private void OnDisable()
    {
        IsBoardOpen = false;
        QuestSession session = QuestSession.Instance;
        if (session != null) session.StateChanged -= HandleQuestStateChanged;
    }

    private void HandleQuestStateChanged()
    {
        if (rootPanel != null && rootPanel.activeInHierarchy)
            Refresh();
    }

    private void BindListeners()
    {
        if (listenersBound) return;
        listenersBound = true;

        if (questTabButton != null) questTabButton.onClick.AddListener(ShowQuestTab);
        if (growthTabButton != null) growthTabButton.onClick.AddListener(ShowGrowthTab);
        if (closeButton != null) closeButton.onClick.AddListener(CloseBoard);
        if (acceptButton != null) acceptButton.onClick.AddListener(OnAcceptClicked);
        if (rows != null)
        {
            for (int i = 0; i < rows.Length; i++)
            {
                StatRow capturedRow = rows[i];
                if (capturedRow == null || capturedRow.upgradeButton == null) continue;
                int statIndex = capturedRow.statIndex;
                capturedRow.upgradeButton.onClick.AddListener(() => BuyBaseStat(statIndex));
            }
        }
    }

    private void Update()
    {
        ResolveLocalPlayer();
        if (!HasLocalPlayer())
        {
            CloseBoard();
            return;
        }

        if (IsBoardOpen)
        {
            UpdateNotice();
            if (SupplyHud.IsShopOpen || LegacySessionMenuOpen || Time.timeScale <= 0f)
            {
                CloseBoard();
                return;
            }

            if (ShouldClosePanelFrom(GameInput.Interact) || ShouldClosePanelFrom(GameInput.Cancel))
                CloseBoard();
            return;
        }

        if (Time.timeScale <= 0f || SupplyHud.IsShopOpen || LegacySessionMenuOpen) return;
        // 游戏模式面板打开（或刚在本帧关闭，避免同一次按键穿透）时不触发任务台。
        if (LobbyInvitePanel.IsAnyOpen || LobbyInvitePanel.WasClosedThisFrame) return;
        if (localNetworkPlayer != null && localNetworkPlayer.IsDowned) return;
        if (!GameInput.Interact.WasPressedThisFrame()) return;
        if (IsPointerOverUi() && GameInput.WasPointerPress(GameInput.Interact)) return;
        if (!IsNearMissionBoard()) return;

        OpenBoard();
    }

    /// <summary>
    /// 面板打开时：键盘主动按交互/取消键照常关闭；
    /// 如果这个动作被玩家改绑到鼠标键，而鼠标正点在任务台 UI 上，这一下应当留给按钮，不关面板。
    /// </summary>
    private static bool ShouldClosePanelFrom(InputAction action)
    {
        if (!action.WasPressedThisFrame()) return false;
        if (!GameInput.WasPointerPress(action)) return true;
        return !IsPointerOverUi();
    }

    private static bool IsPointerOverUi()
    {
        return EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
    }

    private void ResolveLocalPlayer()
    {
        NetworkManager manager = NetworkManager.Singleton;
        if (manager != null && manager.IsListening && manager.LocalClient != null &&
            manager.LocalClient.PlayerObject != null)
        {
            localNetworkPlayer = manager.LocalClient.PlayerObject.GetComponent<NetworkPlayer>();
            offlineLocal = null;
            if (localNetworkPlayer != null && localNetworkPlayer.IsOwner) return;
        }
        else
        {
            localNetworkPlayer = null;
        }

        if (offlineLocal == null || !offlineLocal.gameObject.activeInHierarchy)
        {
            PlayerController[] players = FindObjectsByType<PlayerController>(FindObjectsInactive.Exclude);
            for (int i = 0; i < players.Length; i++)
            {
                if (players[i] == null) continue;
                if (players[i].GetComponent<NetworkPlayer>() != null) continue;
                offlineLocal = players[i];
                break;
            }
        }
    }

    private bool HasLocalPlayer()
    {
        if (localNetworkPlayer != null && localNetworkPlayer.IsSpawned && localNetworkPlayer.IsOwner)
            return true;
        return offlineLocal != null && offlineLocal.gameObject.activeInHierarchy;
    }

    private Vector3 LocalPlayerPosition => localNetworkPlayer != null
        ? localNetworkPlayer.transform.position
        : (offlineLocal != null ? offlineLocal.transform.position : Vector3.zero);

    private bool IsNearMissionBoard()
    {
        if (missionBoard == null)
        {
            GameObject found = GameObject.Find("MissionBoard");
            if (found == null) return false;
            missionBoard = found.transform;
        }

        Vector3 offset = LocalPlayerPosition - missionBoard.position;
        // InviteConsole 与 MissionBoard 相距 2.88，半径取 2.8 避免站在邀请台前按 F 同时开两个窗口。
        return Mathf.Abs(offset.x) <= 2.8f && Mathf.Abs(offset.y) <= 2.4f;
    }

    public void OpenBoard()
    {
        if (rootPanel == null) return;
        boardTab = 1;
        notice = "";
        noticeWarning = false;
        IsBoardOpen = true;
        Refresh();
        rootPanel.SetActive(true);
    }

    public void CloseBoard()
    {
        IsBoardOpen = false;
        if (rootPanel != null && rootPanel.activeSelf)
            rootPanel.SetActive(false);
    }

    private void ShowQuestTab()
    {
        boardTab = 0;
        Refresh();
    }

    private void ShowGrowthTab()
    {
        boardTab = 1;
        Refresh();
    }

    private void Refresh()
    {
        if (questPage != null) questPage.SetActive(boardTab == 0);
        if (growthPage != null) growthPage.SetActive(boardTab == 1);

        if (questTabButton != null)
            ApplyTabVisual(questTabButton, questTabBaseColor, boardTab == 0);
        if (growthTabButton != null)
            ApplyTabVisual(growthTabButton, growthTabBaseColor, boardTab == 1);

        ApplyGoldText();

        RefreshQuestPage();

        GameTextConfig cfg = TextConfig;
        if (rows == null) return;
        for (int i = 0; i < rows.Length; i++)
        {
            StatRow row = rows[i];
            if (row == null) continue;

            int statIndex = row.statIndex;
            if (statIndex < 0 || statIndex >= ProfileCatalog.BaseStats.Length) continue;

            BaseStatDefinition definition = ProfileCatalog.BaseStats[statIndex];
            int level = PlayerProfile.GetBaseStatLevel(statIndex);
            bool maxed = level >= definition.MaxLevel;

            if (row.levelText != null)
                row.levelText.text = FormatText(cfg?.lobbyStatLevelFormat, level, definition.MaxLevel);
            if (row.bonusText != null)
            {
                string valueText = (level * definition.AmountPerLevel).ToString();
                if (definition.IsPercent) valueText += "%";
                row.bonusText.text = FormatText(cfg?.lobbyStatBonusFormat, valueText);
            }
            if (row.upgradeButton != null)
                row.upgradeButton.interactable = !maxed && PlayerProfile.Gold >= definition.CostAtLevel(level);
            if (row.upgradeLabel != null)
                row.upgradeLabel.text = maxed
                    ? (cfg?.lobbyStatMaxedButtonText ?? string.Empty)
                    : FormatText(cfg?.lobbyStatUpgradeButtonFormat, definition.CostAtLevel(level));
        }
    }

    private void RefreshQuestPage()
    {
        QuestSession session = QuestSession.Instance;
        QuestState state = session != null ? session.State : new QuestState();
        GameTextConfig cfg = TextConfig;

        if (questTitleText != null)
            questTitleText.text = FormatText(cfg?.lobbyQuestHeaderFormat, cfg?.lobbyQuestTitle, questRewardGold);

        if (questBodyText != null)
        {
            System.Text.StringBuilder objectivesBuilder = new System.Text.StringBuilder();
            if (cfg?.lobbyQuestObjectives != null)
            {
                for (int i = 0; i < cfg.lobbyQuestObjectives.Length; i++)
                {
                    bool done = state.HasQuest && state.IsObjectiveDone((QuestObjective)i);
                    // 勾选标记必须用中文字体里存在的字形：SimHei 没有 ☐/☑，
                    // 用 □/√ 既清晰又不会触发 TMP 缺字警告。
                    objectivesBuilder.Append(FormatText(done
                        ? cfg.lobbyQuestObjectiveDoneFormat
                        : cfg.lobbyQuestObjectivePendingFormat, cfg.lobbyQuestObjectives[i])).Append('\n');
                }
            }
            questBodyText.text = FormatText(cfg?.lobbyQuestBodyFormat,
                cfg?.lobbyQuestDescription, objectivesBuilder.ToString()).TrimEnd();
        }

        if (questStateText != null)
        {
            string stateText;
            switch (state.Phase)
            {
                case QuestPhase.Accepted:
                    stateText = cfg?.lobbyQuestAcceptedText ?? string.Empty;
                    break;
                case QuestPhase.InProgress:
                    stateText = FormatText(cfg?.lobbyQuestInProgressFormat,
                        state.CompletedObjectiveCount, cfg?.lobbyQuestObjectives?.Length ?? 0);
                    break;
                case QuestPhase.Completed:
                    stateText = cfg?.lobbyQuestCompletedText ?? string.Empty;
                    break;
                default:
                    stateText = cfg?.lobbyQuestNotAcceptedText ?? string.Empty;
                    break;
            }
            questStateText.text = FormatText(cfg?.lobbyQuestStateFormat, stateText);
        }

        if (acceptButton != null)
        {
            bool waiting = state.Phase == QuestPhase.NotAccepted;
            acceptButton.gameObject.SetActive(waiting);
            if (waiting)
            {
                bool authority = session != null && session.IsAuthority;
                acceptButton.interactable = authority;
                if (acceptButtonLabel != null)
                    acceptButtonLabel.text = authority
                        ? (cfg?.lobbyQuestAcceptButtonText ?? string.Empty)
                        : (cfg?.lobbyQuestHostOnlyHint ?? string.Empty);
            }
        }
    }

    private void OnAcceptClicked()
    {
        if (boardTab != 0) return;

        GameTextConfig cfg = TextConfig;
        QuestSession session = QuestSession.Instance;
        if (session == null)
        {
            ShowNotice(cfg?.lobbyQuestSystemNotReadyNotice ?? string.Empty, true);
            return;
        }

        if (session.State.Phase != QuestPhase.NotAccepted) return;

        bool wasAuthority = session.IsAuthority;
        if (session.RequestAccept(QuestCatalog.DefaultQuest))
        {
            ShowNotice(wasAuthority
                ? (cfg?.lobbyQuestAcceptedNotice ?? string.Empty)
                : (cfg?.lobbyQuestRequestSentNotice ?? string.Empty), false);
        }
        else
        {
            ShowNotice(cfg?.lobbyQuestAcceptFailedNotice ?? string.Empty, true);
        }
        Refresh();
    }

    private void BuyBaseStat(int index)
    {
        if (index < 0 || index >= ProfileCatalog.BaseStats.Length) return;
        BaseStatDefinition definition = ProfileCatalog.BaseStats[index];
        string shownName = GetRowDisplayName(index, definition);
        int current = PlayerProfile.GetBaseStatLevel(index);
        int cost = definition.CostAtLevel(current);
        GameTextConfig cfg = TextConfig;

        if (!PlayerProfile.TryUpgradeBaseStat(index))
        {
            ShowNotice(current >= definition.MaxLevel
                ? FormatText(cfg?.lobbyStatMaxedNoticeFormat, shownName)
                : FormatText(cfg?.lobbyStatNotEnoughGoldNoticeFormat, cost, PlayerProfile.Gold), true);
            return;
        }

        if (localNetworkPlayer != null) localNetworkPlayer.PublishProfileState();
        ShowNotice(localNetworkPlayer != null
            ? FormatText(cfg?.lobbyStatUpgradedOnlineNoticeFormat, shownName, PlayerProfile.GetBaseStatLevel(index))
            : FormatText(cfg?.lobbyStatUpgradedOfflineNoticeFormat, shownName, PlayerProfile.GetBaseStatLevel(index)), false);
        Refresh();
    }

    private string GetRowDisplayName(int statIndex, BaseStatDefinition definition)
    {
        if (rows != null)
        {
            for (int i = 0; i < rows.Length; i++)
            {
                StatRow row = rows[i];
                if (row == null || row.statIndex != statIndex || row.nameLevelText == null) continue;
                string text = row.nameLevelText.text;
                if (!string.IsNullOrWhiteSpace(text)) return text.Trim();
            }
        }
        return definition.Name;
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
            Debug.LogWarning("[LobbyBoardHud] GameTextConfig 文案占位符格式有误：" + format);
            return format;
        }
    }

    private void ShowNotice(string message, bool warning)
    {
        notice = message ?? "";
        noticeWarning = warning;
        noticeUntil = Time.unscaledTime + 2.5f;
        UpdateNotice();
    }

    private void UpdateNotice()
    {
        if (noticeText == null) return;
        bool active = !string.IsNullOrEmpty(notice) && Time.unscaledTime < noticeUntil;
        noticeText.text = active ? notice : "";
        if (active)
            noticeText.color = noticeWarning
                ? new Color(1f, 0.72f, 0.52f)
                : new Color(0.78f, 0.96f, 0.9f);
    }
}