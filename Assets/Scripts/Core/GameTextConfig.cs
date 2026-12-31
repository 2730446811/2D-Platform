using UnityEngine;

/// <summary>
/// 游戏内可编辑文案的统一配置表（ScriptableObject）。
/// 运行时代码只读取这里，不再把提示文案散落在多个组件或代码常量里。
/// 在 Project 窗口打开 Assets/Resources/Config/GameTextConfig.asset 即可在 Inspector 里集中修改；
/// 带 {0}/{1} 的模板会在运行时自动填入波次/倒计时等动态数字。
/// </summary>
[CreateAssetMenu(fileName = "GameTextConfig", menuName = "游戏/文案配置（任务提示）")]
public sealed class GameTextConfig : ScriptableObject
{
    [Header("A 区提示")]
    [Tooltip("A 区出生后、进入波次触发区前")]
    public string aHintAdvance = "向东方（右边）前进，进入战斗区域";
    [Tooltip("A 区波次进行中（包含四小波之间的间隔）；运行时自动追加当前小波与剩余数量")]
    public string aHintAmbush = "遭遇战！";
    [Tooltip("A 区四小波清完后、前往 B 区途中")]
    public string aHintContinue = "继续前进";

    [Header("B 区 / C 区提示")]
    public string bEnterHint = "B 区 · 与队友一起走到安全营地";
    public string bWaveLabel = "B 区";
    public string bHubPrepareHint = "B 区 · 准备迎击敌人";
    public string bHubTalkHint = "B 区 · 去右侧找到引导者（靠近后按 F 对话）";
    public string bHubReturnHint = "B 区 · 返回左侧洞穴门口，进入传送门前往 C 区";
    [Tooltip("{0} 会自动填入第一场的小波数量（读自 C_Wave1Director）")]
    public string cEnterHintFormat = "C 区 · 前往入口警戒区，迎击第一场战斗（{0} 小波）";
    public string cWave1Label = "C 区 · 第一警戒区";
    public string platformHint = "利用悬空平台向右前进，进入第二道警戒区";
    public string cWave2Label = "C 区 · 第二警戒区";
    public string cCaveEnterHint = "C 区 · 全队进入最右侧洞穴，迎击蝙蝠";
    public string cCavePlantHint = "C 区 · 进入最右侧山洞，靠近后长按 F 安放炸弹";

    [Header("C4 撤离与结算")]
    [Tooltip("{0} 会自动填入 C4 剩余秒数")]
    public string c4PlantedHintFormat = "C4 已安放！剩余 {0} 秒，全队向左撤离";
    public string c4ExplodedHint = "C4 已爆炸！任务失败";
    public string escapeCountdownHint = "全员到达！即将撤离";
    public string endingTeleportHint = "正在撤离……";
    public string completedHint = "任务完成 · 正在返回大厅";

    [Header("波次进度模板（数字由代码动态填入）")]
    [Tooltip("{0}=区域名 {1}=当前小波 {2}=总小波 {3}=剩余敌人")]
    public string waveFightingFormat = "{0}  第 {1}/{2} 小波  剩余 {3}";
    [Tooltip("{0}=区域名 {1}=已清空小波 {2}=总小波")]
    public string waveRestingFormat = "{0}  第 {1}/{2} 小波已清空 · 下一波即将到来";
    [Tooltip("{0}=区域名 {1}=剩余敌人；导演未配置小波总数时使用")]
    public string waveRemainingOnlyFormat = "{0}  剩余 {1}";
    public string waveClearedSuffix = " · 已清空";

    [Header("B 区引导者 NPC 对白")]
    [Tooltip("一页一个元素。逐页读到最后才会打开前往 C 区的洞穴门口传送门")]
    [TextArea(2, 4)]
    public string[] bGuideDialoguePages =
    {
        "你们终于来了！刚才怪物冲散了营地，多亏你们守住了这里。",
        "通往 C 区的路已经准备好了——就在我们进来的左侧洞穴门口。",
        "从洞穴门口的传送门过去吧。C 区还有敌情，千万小心！",
    };

    [Header("大厅邀请面板 · 创建房间")]
    [Tooltip("创建房间左栏默认说明。{0}=本机局域网 IP，{1}=端口")]
    [TextArea(2, 5)]
    public string inviteHostIdleFormat =
        "点“当房主”创建房间。\n\n本机局域网 IP：{0}\n端口：{1}\n\n创建后会显示实时人数和加入地址。";

    [Tooltip("房主等待其他玩家加入时的状态句")]
    public string inviteHostWaitingText = "等待其他玩家加入……";

    [Tooltip("有队友加入房间后的状态句")]
    public string inviteHostOtherJoinedText = "其他玩家已加入。";

    [Tooltip("房主在线状态说明。{0}=当前人数，{1}=人数上限，{2}=状态句，{3}=本机局域网 IP，{4}=端口")]
    [TextArea(3, 7)]
    public string inviteHostOnlineFormat =
        "当前房间人数：{0} / {1}\n\n{2}\n\n房主局域网 IP：{3}\n端口：{4}\n\n其他电脑请在同一局域网下，在右侧输入上面的 IP 后点“加入”。同机双开测试填 127.0.0.1。";

    [Tooltip("房主端右侧提示：当前已是房主，无需加入")]
    public string inviteJoinHostSideText = "当前作为房主运行，\n无需加入其他房间。";

    [Tooltip("点击创建房间后、尚未进入联机状态的占位提示")]
    public string inviteHostCreatingText = "正在创建房间……";

    [Tooltip("创建房间失败。{0}=失败原因")]
    public string inviteHostFailedFormat = "创建房间失败：\n{0}";

    [Header("大厅邀请面板 · 加入房间")]
    [Tooltip("多人页刚打开、正在搜索局域网房间时的右侧提示")]
    [TextArea(2, 4)]
    public string inviteJoinSearchingText =
        "正在搜索同一局域网内的房间……\n\n也可以在下方输入房主 IP 后直接点“加入”。";

    [Tooltip("没有搜索到房间。{0}=UDP 房间发现端口，{1}=TCP 联机端口")]
    [TextArea(2, 4)]
    public string inviteJoinNoRoomsFormat =
        "未发现附近房间。\n\n可在下方填写房主 IP 后点“加入”；\n请确认双方在同一局域网、房主已创建房间，且防火墙允许本游戏（UDP {0} / TCP {1}）。";

    [Tooltip("搜索房间失败。{0}=失败原因")]
    [TextArea(2, 4)]
    public string inviteJoinSearchFailedFormat =
        "搜索房间失败。\n原因：{0}\n\n可在下方直接填写房主 IP 加入，或重新点“多人”刷新。";

    [Tooltip("搜索到房间时的标题。{0}=房间数量")]
    public string inviteJoinRoomsHeaderFormat = "检测到 {0} 个房间：";

    [Tooltip("房间列表单条。{0}=序号，{1}=房间名，{2}=当前人数，{3}=人数上限，{4}=房主名，{5}=IP，{6}=任务名")]
    [TextArea(2, 4)]
    public string inviteJoinRoomEntryFormat =
        "{0}. {1}  {2}/{3} 人\n   房主：{4}  IP：{5}\n   任务：{6}";

    [Tooltip("房间列表超出显示上限。{0}=未显示的房间数量")]
    public string inviteJoinRoomsOverflowFormat = "……还有 {0} 个房间未显示。";

    [Tooltip("搜索到房间并自动填入第一个 IP 后的提示")]
    public string inviteJoinAutoFillText = "已自动填入第 1 个房间的 IP，可直接点“加入”。";

    [Tooltip("加入地址格式不正确。{0}=玩家输入的地址")]
    [TextArea(2, 4)]
    public string inviteJoinInvalidAddressFormat =
        "加入地址不正确：{0}\n请输入房主电脑的局域网 IPv4 地址，例如 192.168.1.20。";

    [Tooltip("加入地址输入框为空时显示的占位说明")]
    public string inviteEmptyAddressText = "（空）";

    [Tooltip("加入房间失败。{0}=失败原因")]
    public string inviteJoinFailedFormat = "加入失败：\n{0}";

    [Header("大厅邀请面板 · 联机状态")]
    [Tooltip("客户端视角下的创建房间页提示")]
    public string inviteHostClientSideText = "当前作为客户端加入房间，\n不能同时创建房间。";

    [Tooltip("客户端已连接房主。{0}=当前人数，{1}=人数上限")]
    public string inviteJoinConnectedFormat = "已连接房主。\n当前房间人数：{0} / {1}";

    [Tooltip("客户端正在连接房主。{0}=房主 IP")]
    public string inviteJoinConnectingFormat = "正在连接房主：\n{0}……";

    [Tooltip("联机中断后的提示")]
    public string inviteStoppedText = "联机已停止。\n可重新点击“多人”重试。";

    [Tooltip("大厅场景缺少联机组件时的提示")]
    public string inviteMissingNetworkCommandsText =
        "找不到大厅联机组件（NetworkBootstrap/LobbyNetworkCommands）。";

    [Header("大厅任务台 · 任务页")]
    [Tooltip("任务标题（场景当前手填值：调查怪物潮）")]
    public string lobbyQuestTitle = "调查怪物潮 ";

    [Tooltip("任务说明正文")]
    [TextArea(2, 4)]
    public string lobbyQuestDescription = "前往B区询问当地人怪物潮原因";

    [Tooltip("任务目标列表，按顺序对应 QuestObjective 枚举")]
    public string[] lobbyQuestObjectives =
    {
        "清空A区域",
        "清空B区域",
        "???",
        "安全撤离",
    };

    [Tooltip("任务标题栏。{0}=任务标题，{1}=奖励金币")]
    public string lobbyQuestHeaderFormat = "{0}    奖励 {1} 金币";

    [Tooltip("任务正文。{0}=任务说明，{1}=带勾选框的任务目标列表")]
    [TextArea(3, 8)]
    public string lobbyQuestBodyFormat = "{0}\n\n目标：\n{1}";

    [Tooltip("已完成目标行的格式。{0}=目标文字")]
    public string lobbyQuestObjectiveDoneFormat = "√ {0}";

    [Tooltip("未完成目标行的格式。{0}=目标文字")]
    public string lobbyQuestObjectivePendingFormat = "□ {0}";

    [Tooltip("任务状态栏前缀。{0}=状态文字")]
    public string lobbyQuestStateFormat = "任务状态：{0}";

    public string lobbyQuestNotAcceptedText = "未接受";
    public string lobbyQuestAcceptedText = "已接受 ·";
    [Tooltip("任务进行中。{0}=已完成目标数，{1}=目标总数")]
    public string lobbyQuestInProgressFormat = "进行中 {0}/{1}";
    public string lobbyQuestCompletedText = "已完成";

    [Tooltip("非房主玩家看到的接受任务提示")]
    public string lobbyQuestHostOnlyHint = "等待房主";
    public string lobbyQuestAcceptButtonText = "接受任务";

    [Tooltip("任务台提示：任务系统未就绪")]
    public string lobbyQuestSystemNotReadyNotice = "任务系统尚未就绪。";
    [Tooltip("任务台提示：接受任务成功")]
    public string lobbyQuestAcceptedNotice = "已接受任务，前往右侧撤离舱出发。";
    [Tooltip("任务台提示：已向房主发送请求")]
    public string lobbyQuestRequestSentNotice = "已向房主发送接受任务请求，等待确认。";
    [Tooltip("任务台提示：接受任务失败")]
    public string lobbyQuestAcceptFailedNotice = "无法接受任务，请稍后再试。";

    [Header("大厅任务台 · 成长页")]
    [Tooltip("属性等级。{0}=当前等级，{1}=最大等级")]
    public string lobbyStatLevelFormat = "Lv.{0}/{1}";
    [Tooltip("属性当前加成。{0}=加成数值")]
    public string lobbyStatBonusFormat = "（当前 +{0}）";
    [Tooltip("升级按钮。{0}=所需金币")]
    public string lobbyStatUpgradeButtonFormat = "升级  -{0} 金币";
    public string lobbyStatMaxedButtonText = "已满级";

    [Tooltip("成长页提示：属性已满级。{0}=属性名")]
    public string lobbyStatMaxedNoticeFormat = "{0} 已满级。";
    [Tooltip("成长页提示：金币不足。{0}=所需金币，{1}=当前金币")]
    public string lobbyStatNotEnoughGoldNoticeFormat = "金币不足：需要 {0}，当前 {1}。";
    [Tooltip("成长页提示：联机时升级成功。{0}=属性名，{1}=新等级")]
    public string lobbyStatUpgradedOnlineNoticeFormat = "已升级「{0}」到 Lv.{1}，属性已同步。";
    [Tooltip("成长页提示：离线/单机时升级成功。{0}=属性名，{1}=新等级")]
    public string lobbyStatUpgradedOfflineNoticeFormat = "已升级「{0}」到 Lv.{1}，进入联机任务时生效。";

    [Header("任务内补给 HUD")]
    [Tooltip("生命药水槽位。{0}=当前瓶数")]
    public string supplyHealthPotionSlotFormat = "×{0}  [E]";

    [Tooltip("法力药水槽位。{0}=当前瓶数")]
    public string supplyManaPotionSlotFormat = "×{0}  [G]";

    [Tooltip("底部等级经验条。{0}=等级，{1}=当前经验，{2}=升级所需经验")]
    public string supplyLevelExperienceFormat = "等级 {0}   经验 {1} / {2}";

    [Tooltip("倒地且队友正在救援。{0}=救援进度秒数，{1}=所需秒数")]
    public string supplyStatusBeingRevivedFormat = "你已倒地，队友正在救你：{0} / {1} 秒";

    [Tooltip("自己倒地且暂时无人救援")]
    public string supplyStatusDownedText = "你已倒地：等待队友靠近并按住 F 救起。全部倒地会失败。";

    [Tooltip("附近有倒地队友可救援。{0}=所需秒数")]
    public string supplyStatusReviveCandidateFormat = "附近有倒地的队友：靠近并按住 F 约 {0} 秒。";

    [Header("任务内补给与倒地反馈")]
    public string supplyItemHealthName = "生命药水";
    public string supplyItemManaName = "法力药水";

    public string supplyShopDownedNotice = "倒地中，无法购物。";
    [Tooltip("背包已满。{0}=物品名")]
    public string supplyBackpackFullFormat = "{0}背包已满。";
    [Tooltip("金币不足。{0}=物品名")]
    public string supplyNotEnoughGoldNoticeFormat = "金币不足，买不了{0}。";
    [Tooltip("购买成功。{0}=物品名，{1}=花费金币")]
    public string supplyBuySuccessFormat = "购买了{0}：{1} 金币。";

    public string supplyUsePotionDownedNotice = "倒地中，无法使用药水。";
    [Tooltip("没有对应药水。{0}=物品名")]
    public string supplyNoPotionFormat = "没有{0}。";
    public string supplyHealthFullNotice = "生命值已满，不消耗生命药水。";
    [Tooltip("使用生命药水成功。{0}=实际恢复生命值")]
    public string supplyHealthUsedFormat = "使用了生命药水，恢复了 {0} 点生命。";
    public string supplyManaFullNotice = "法力已满，不消耗法力药水。";
    public string supplyManaUsedNotice = "使用了法力药水。";

    public string supplyDiscardDownedNotice = "倒地中，无法丢弃药水。";
    [Tooltip("丢弃药水。{0}=物品名")]
    public string supplyDiscardFormat = "丢弃了 1 瓶{0}。";
    public string supplyRevivedByTeammateNotice = "你已被队友救起！";
    public string supplyReviveSuccessNotice = "救援成功，队友重新站了起来。";

    [Header("主菜单存档面板")]
    [Tooltip("有存档时的摘要。{0}=阶段名称，{1}=用时，{2}=击杀，{3}=金币，{4}=保存时间")]
    [TextArea(2, 4)]
    public string savePanelSummaryFormat =
        "上次存档：{0}\n用时 {1}  ·  击杀 {2}  ·  金币 {3}\n保存于 {4}";

    [Tooltip("存档时间无法解析或缺失时显示的文字")]
    public string savePanelSavedAtUnknown = "未知";

    [Tooltip("各 MissionStage 的阶段名称，按枚举下标顺序排列；留空时回退英文枚举名")]
    public string[] saveStageLabels =
    {
        "A 区起始",
        "A→B 途中",
        "B 区入口",
        "B 区营地（旧版检查点）",
        "C 区入口",
        "CombatC1",
        "C 区平台区",
        "CombatC2",
        "C 区洞穴",
        "C 区撤离（旧版检查点）",
        "EscapeCountdown",
        "EndingTeleport",
        "EndingCinematic",
        "Completed",
    };

    [Header("任务结算面板")]
    [Tooltip("结算明细。{0}=用时，{1}=击杀，{2}=金币")]
    public string resultDetailFormat = "用时 {0}  ·  击杀 {1}  ·  金币 {2}";

    [Tooltip("成功且有奖励时追加到结算明细末尾。{0}=奖励金币")]
    public string resultDetailRewardSuffixFormat = "  ·  任务奖励 +{0}";

    [Header("改键设置面板")]
    [Tooltip("打开改键面板时的底部提示")]
    public string keybindOpenHint = "点击右侧按键后按下新键；按 ESC 取消本次改键。";
    public string keybindInvalidRowText = "这一项暂时不能改键。";
    [Tooltip("等待按键。{0}=动作名")]
    public string keybindWaitingFormat = "正在等待按键：{0}（按 ESC 取消）";
    [Tooltip("改键成功。{0}=动作名，{1}=新按键")]
    public string keybindBoundFormat = "已绑定：{0} → {1}";
    public string keybindCancelledText = "已取消改键，键位保持不变。";
    public string keybindDefaultsRestoredText = "已恢复默认键位。";
    public string keybindListeningText = "按下新键...";

    [Tooltip("改键面板左侧动作名，顺序对应 GameInput.BuildRebindTargets 的 21 项")]
    public string[] keybindActionLabels =
    {
        "左移",
        "右移",
        "左移（方向键）",
        "右移（方向键）",
        "上（冲刺方向）",
        "下（冲刺方向）",
        "上（方向键）",
        "下（方向键）",
        "跳跃",
        "攻击",
        "冲刺",
        "冲刺（副键）",
        "下穿平台",
        "下穿平台（方向键）",
        "交互",
        "关闭对话",
        "血瓶",
        "蓝瓶",
        "背包",
        "武器 1",
        "武器 2",
    };

    [Header("升级三选一面板")]
    public string upgradeRarityCommonText = "普通";
    public string upgradeRarityRareText = "稀有";
    public string upgradeRarityEpicText = "史诗";
    public string upgradeRarityLegendaryText = "传说";
    [Tooltip("卡牌已有层数。{0}=当前层数，{1}=最大层数")]
    public string upgradeStackFormat = "已有 {0} / {1} 层";

    [Header("联机与房间发现")]
    public string lanDefaultRoomName = "未命名房间";
    public string lanDefaultHostName = "未知房主";
    public string lanDefaultMissionName = "肃清营地";
    [Tooltip("房主默认房间名。{0}=电脑名/房主名")]
    public string lanRoomNameFormat = "{0}的房间";

    public string lanErrorUnknown = "未知错误。";
    public string lanErrorInvalidDiscoveryPort = "房间发现端口无效。";
    public string lanErrorSendQueryFailed = "无法发送房间查询。";
    public string lanErrorCancelled = "已取消。";

    [Tooltip("开房监听状态。{0}=监听地址，{1}=端口")]
    public string lanHostListeningFormat = "开房：监听 {0}:{1}";
    [Tooltip("多人创建房间时默认 UDP 端口被占用。{0}=端口")]
    public string lanHostPortInUseFormat = "UDP 端口 {0} 已被占用，请关闭占用该端口的程序后重试。";
    public string lanHostFailedText = "开房失败，已恢复单机大厅。";
    [Tooltip("连接状态。{0}=房主 IP，{1}=端口")]
    public string lanJoinConnectingFormat = "连接：{0}:{1}";
    public string lanJoinFailedText = "连接失败，已恢复单机大厅。";
    public string lanMissingNetworkComponentsText = "缺少 NetworkManager 或 UnityTransport。";
    public string lanAlreadyInProgressText = "联机已经在进行中。";

    [Header("联机握手")]
    public string handshakeServerNotReadyText = "服务器尚未就绪。";
    [Tooltip("房间已满。{0}=人数上限")]
    public string handshakeRoomFullFormat = "房间已满（最多 {0} 人）。";
    public string handshakeMissingPayloadText = "缺少联机握手数据。";
    public string handshakeParseFailedText = "握手数据无法解析。";
    [Tooltip("握手数据解析异常。{0}=异常类型名")]
    public string handshakeParseFailedDetailFormat = "握手数据无法解析：{0}";
    [Tooltip("协议版本不一致。{0}=服务器协议版本，{1}=客户端协议版本")]
    public string handshakeProtocolMismatchFormat = "协议版本不一致（服务器 {0}，客户端 {1}）。";
    public string handshakeWrongGameText = "不是同一个游戏的客户端。";
    [Tooltip("构建版本不一致。{0}=服务器版本，{1}=客户端版本")]
    public string handshakeBuildMismatchFormat = "构建版本不一致（服务器 {0}，客户端 {1}）。";
    [Tooltip("热更新版本不一致。{0}=服务器签名，{1}=客户端签名")]
    public string handshakeHotUpdateMismatchFormat =
        "热更新配置版本不一致（服务器 {0}，客户端 {1}），请同步 HotUpdate 内容后重试。";

    [Header("成就面板与弹窗")]
    [Tooltip("成就面板每一行。{0}=场景里该行原本的标题和说明，{1}=当前解锁状态")]
    public string achievementRowFormat = "{0}　{1}";
    public string achievementUnlockedText = "[已解锁]";
    public string achievementLockedText = "[未解锁]";
    [Tooltip("按 AchievementIds.All 的顺序填写：第一滴血 / 并肩作战 / 四人同行 / 凯旋而归")]
    public string[] achievementTitles =
    {
        "第一滴血",
        "并肩作战",
        "四人同行",
        "凯旋而归",
    };
    [Tooltip("按 AchievementIds.All 的顺序填写，与 achievementTitles 一一对应")]
    public string[] achievementDescriptions =
    {
        "击杀第一个敌人",
        "与至少一名队友一起完成任务",
        "四人满员一起完成任务",
        "完成一次任务",
    };

    [Header("大厅 NPC 被动提示")]
    [Tooltip("出发门没有传入提示文字时的兜底显示")]
    public string npcDepartureHintFallbackText = "去接受下任务再出发吧。";
}
