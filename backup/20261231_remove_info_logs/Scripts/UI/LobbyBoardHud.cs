using System;
using TMPro;
using Unity.Netcode;
using UnityEngine;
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

    [Header("任务内容（直接在 Inspector 改，不用动代码）")]
    public string questTitle = "肃清营地";
    [TextArea(2, 4)] public string questDescription = "营地遭到袭击。清场 A 区、在 B 区完成拦截、炸毁 C 区洞穴，并带全队撤离。";
    public string[] questObjectives =
    {
        "清场 A 区营地",
        "完成 B 区拦截",
        "炸毁 C 区洞穴",
        "全员成功撤离",
    };
    public int questRewardGold = 50;

    [Header("任务状态文字（可直接改）")]
    public string notAcceptedText = "未接受";
    public string acceptedText = "已接受 · 前往右侧撤离舱出发";
    public string inProgressFormat = "进行中 {0}/{1}";
    public string completedText = "已完成";
    public string hostOnlyHint = "等待房主接受";

    [Header("标签选中效果（以场景里标签文字原色为基准）")]
    [Tooltip("未选中标签相对场景原色的亮度系数；设为 1 则完全不改场景颜色。")]
    [Range(0.1f, 1f)] public float unselectedTabBrightness = 0.65f;

    [Header("成长页行映射（只填对应关系；名称/说明写在场景文本里，代码不覆盖）")]
    public StatRow[] rows = new StatRow[0];

    [Header("成长页动态文字模板（只填数值部分）")]
    public string statLevelFormat = "Lv.{0}/{1}";
    public string statBonusFormat = "（当前 +{0}）";
    public string upgradeButtonFormat = "升级  -{0} 金币";
    public string maxLevelButtonText = "已满级";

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

            if (GameInput.Interact.WasPressedThisFrame() || GameInput.Cancel.WasPressedThisFrame())
                CloseBoard();
            return;
        }

        if (Time.timeScale <= 0f || SupplyHud.IsShopOpen || LegacySessionMenuOpen) return;
        // 游戏模式面板打开（或刚在本帧关闭，避免同一次按键穿透）时不触发任务台。
        if (LobbyInvitePanel.IsAnyOpen || LobbyInvitePanel.WasClosedThisFrame) return;
        if (localNetworkPlayer != null && localNetworkPlayer.IsDowned) return;
        if (!GameInput.Interact.WasPressedThisFrame()) return;
        if (!IsNearMissionBoard()) return;

        OpenBoard();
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
                row.levelText.text = string.Format(statLevelFormat, level, definition.MaxLevel);
            if (row.bonusText != null)
            {
                string valueText = (level * definition.AmountPerLevel).ToString();
                if (definition.IsPercent) valueText += "%";
                row.bonusText.text = statBonusFormat.Replace("{0}", valueText);
            }
            if (row.upgradeButton != null)
                row.upgradeButton.interactable = !maxed && PlayerProfile.Gold >= definition.CostAtLevel(level);
            if (row.upgradeLabel != null)
                row.upgradeLabel.text = maxed
                    ? maxLevelButtonText
                    : string.Format(upgradeButtonFormat, definition.CostAtLevel(level));
        }
    }

    private void RefreshQuestPage()
    {
        QuestSession session = QuestSession.Instance;
        QuestState state = session != null ? session.State : new QuestState();

        if (questTitleText != null)
            questTitleText.text = questTitle + "    奖励 " + questRewardGold + " 金币";

        if (questBodyText != null)
        {
            System.Text.StringBuilder builder = new System.Text.StringBuilder();
            builder.Append(questDescription).Append("\n\n目标：\n");
            if (questObjectives != null)
            {
                for (int i = 0; i < questObjectives.Length; i++)
                {
                    bool done = state.HasQuest && state.IsObjectiveDone((QuestObjective)i);
                    // 勾选标记必须用中文字体里存在的字形：SimHei 没有 ☐/☑，
                    // 用 □/√ 既清晰又不会触发 TMP 缺字警告。
                    builder.Append(done ? "√ " : "□ ").Append(questObjectives[i]).Append('\n');
                }
            }
            questBodyText.text = builder.ToString().TrimEnd();
        }

        if (questStateText != null)
        {
            switch (state.Phase)
            {
                case QuestPhase.Accepted:
                    questStateText.text = "任务状态：" + acceptedText;
                    break;
                case QuestPhase.InProgress:
                    questStateText.text = "任务状态：" + string.Format(inProgressFormat,
                        state.CompletedObjectiveCount, questObjectives != null ? questObjectives.Length : 0);
                    break;
                case QuestPhase.Completed:
                    questStateText.text = "任务状态：" + completedText;
                    break;
                default:
                    questStateText.text = "任务状态：" + notAcceptedText;
                    break;
            }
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
                    acceptButtonLabel.text = authority ? "接受任务" : hostOnlyHint;
            }
        }
    }

    private void OnAcceptClicked()
    {
        if (boardTab != 0) return;

        QuestSession session = QuestSession.Instance;
        if (session == null)
        {
            ShowNotice("任务系统尚未就绪。", true);
            return;
        }

        if (session.State.Phase != QuestPhase.NotAccepted) return;

        bool wasAuthority = session.IsAuthority;
        if (session.RequestAccept(QuestCatalog.DefaultQuest))
        {
            ShowNotice(wasAuthority
                ? "已接受任务，前往右侧撤离舱出发。"
                : "已向房主发送接受任务请求，等待确认。", false);
        }
        else
        {
            ShowNotice("无法接受任务，请稍后再试。", true);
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

        if (!PlayerProfile.TryUpgradeBaseStat(index))
        {
            ShowNotice(current >= definition.MaxLevel
                ? shownName + " 已满级。"
                : "金币不足：需要 " + cost + "，当前 " + PlayerProfile.Gold + "。", true);
            return;
        }

        if (localNetworkPlayer != null) localNetworkPlayer.PublishProfileState();
        ShowNotice("已升级「" + shownName + "」到 Lv." + PlayerProfile.GetBaseStatLevel(index) + "，"
            + (localNetworkPlayer != null ? "属性已同步。" : "进入联机任务时生效。"), false);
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