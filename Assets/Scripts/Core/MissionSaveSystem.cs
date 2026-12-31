using System;
using System.IO;
using Unity.Netcode;
using UnityEngine;

/// <summary>单人任务的自动检查点。字段都是 public，方便 JsonUtility 直接序列化。</summary>
[Serializable]
public sealed class MissionSaveData
{
    public int version = 1;
    public int stage;
    public float playerX;
    public float playerY;
    public float runElapsedSeconds;
    public int runKills;
    public int runCoins;

    public int sharedLevel = 1;
    public int sharedExperience;
    public bool sniperUnlocked;
    public int activeWeaponSlot = 1;
    public int[] upgradeStacks = Array.Empty<int>();
    public int[] upgradeOffers = new[] { -1, -1, -1 };

    // 升级系统的局内累计状态：旧存档没有这些字段时按 0 / false 处理。
    public int battleGrowthKills;
    public int battleGrowthBonusHp;
    public bool reviveArmorConsumed;
    public float usbCooldownRemaining;
    public bool legendaryGuaranteeUsed;

    public int personalCoins;
    public int healthPotionCount;
    public int manaPotionCount;
    public float mana;
    public long savedAtUnixSeconds;
}

/// <summary>
/// 任务一的单人检查点存档：只给“Host + 单人”使用，存在 persistentDataPath 的本地 JSON。
/// 自动写档只发生在波次任务触发前后（含开场初始档），不在波次/倒计时/演出中途写；
/// 不提供游戏内手动存档，读档入口只在主菜单的“存档”面板。成功/失败清档；中途退出保留最近一个检查点。
/// 与 PlayerProfile 的永久金币/成长数据完全分开，存档不会重复发奖励。
/// </summary>
public static class MissionSaveSystem
{
    private const int CurrentVersion = 1;
    private const string SaveFileName = "mission_save_v1.json";

    private static bool pendingContinue;
    private static bool sessionUsesSave;
    private static bool restoreFailedNotice;

    public static string SavePath => Path.Combine(Application.persistentDataPath, SaveFileName);
    public static bool HasPendingContinue => pendingContinue;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        pendingContinue = false;
        sessionUsesSave = false;
        restoreFailedNotice = false;
    }

    /// <summary>主菜单“存档”面板的 Load 按钮调用。校验通过才保留 pending 标记。</summary>
    public static bool RequestContinue()
    {
        if (!HasResumableSave())
        {
            pendingContinue = false;
            return false;
        }

        pendingContinue = true;
        Debug.Log("[MissionSave] 已请求读取最近的自动存档：" + SavePath);
        return true;
    }

    /// <summary>点击普通“开始游戏”或返回主菜单时清掉意图；不会删除磁盘上的检查点。</summary>
    public static void CancelContinueRequest()
    {
        pendingContinue = false;
    }

    public static bool HasResumableSave()
    {
        return TryGetResumableSave(out _);
    }

    /// <summary>主菜单“存档”面板读取最近一次可用自动存档的信息；不修改文件，也不设置读取标记。</summary>
    public static bool TryGetResumableSave(out MissionSaveData data)
    {
        if (!TryLoad(out data)) return false;
        if (data.version != CurrentVersion ||
            !IsResumeStage((MissionOneFlow.MissionStage)data.stage))
        {
            data = null;
            return false;
        }
        return true;
    }

    /// <summary>读档只恢复这些安全阶段；战斗波次/倒计时/演出中间不写档。</summary>
    public static bool IsResumeStage(MissionOneFlow.MissionStage stage)
    {
        switch (stage)
        {
            case MissionOneFlow.MissionStage.EnteringA:
            case MissionOneFlow.MissionStage.TravelToB:
            case MissionOneFlow.MissionStage.EnteringB:
            case MissionOneFlow.MissionStage.BHub:
            case MissionOneFlow.MissionStage.EnteringC:
            case MissionOneFlow.MissionStage.PlatformRun:
            case MissionOneFlow.MissionStage.CaveApproach:
            case MissionOneFlow.MissionStage.EscapeRun:
                return true;
            default:
                return false;
        }
    }

    /// <summary>少数稳定阶段安排自动存档；不会在 C1/C2 战斗、倒计时、演出中写。</summary>
    public static bool IsAutoSaveStage(MissionOneFlow.MissionStage stage)
    {
        switch (stage)
        {
            case MissionOneFlow.MissionStage.EnteringA:
            case MissionOneFlow.MissionStage.TravelToB:
            case MissionOneFlow.MissionStage.EnteringB:
            case MissionOneFlow.MissionStage.EnteringC:
            case MissionOneFlow.MissionStage.PlatformRun:
            case MissionOneFlow.MissionStage.CaveApproach:
                return true;
            default:
                // BHub / EscapeRun 仅保留旧存档读取兼容，不再作为自动存档点。
                return false;
        }
    }

    /// <summary>
    /// MissionOneFlow 的服务器 OnNetworkSpawn 调用一次。消费 Continue 标记，决定本局是否允许写档，
    /// 新单人局立即清旧档，继续游戏则返回要恢复的数据。
    /// </summary>
    public static MissionSaveData BeginMissionSession(MissionOneFlow flow)
    {
        bool wantsContinue = pendingContinue;
        pendingContinue = false;
        sessionUsesSave = false;

        NetworkManager manager = NetworkManager.Singleton;
        bool soleHost = manager != null && manager.IsServer &&
                         manager.ConnectedClientsList != null &&
                         manager.ConnectedClientsList.Count == 1;

        if (!soleHost)
        {
            if (wantsContinue)
                Debug.LogWarning("[MissionSave] 继续游戏只支持单人 Host；本局按新任务开始，旧检查点保持不动。");
            return null;
        }

        sessionUsesSave = true;
        if (!wantsContinue)
        {
            bool removed = DeleteSaveFile("新单人任务开始");
            Debug.Log("[MissionSave] 单人任务开始，自动检查点已启用" + (removed ? "（旧档已清理）。" : "。"));
            return null;
        }

        if (TryLoad(out MissionSaveData data) && data.version == CurrentVersion &&
            IsResumeStage((MissionOneFlow.MissionStage)data.stage))
        {
            Debug.Log("[MissionSave] 将恢复检查点：stage=" + (MissionOneFlow.MissionStage)data.stage
                + "，位置=(" + data.playerX.ToString("0.0") + "," + data.playerY.ToString("0.0") + ")。");
            return data;
        }

        Debug.LogWarning("[MissionSave] 找不到可用的检查点，改为开始新的单人任务。");
        DeleteSaveFile("无效检查点");
        return null;
    }

    /// <summary>恢复失败或校验不通过时，放弃本次自动存档但让新任务继续跑。</summary>
    public static void AbortCheckpointSession(string reason)
    {
        if (!sessionUsesSave) return;
        sessionUsesSave = false;
        if (!restoreFailedNotice)
        {
            restoreFailedNotice = true;
            Debug.LogWarning("[MissionSave] 检查点恢复中止：" + reason);
        }
    }

    /// <summary>由 MissionOneFlow.SetStageServer 调用。只写入稳定阶段，且必须是单人 Host。</summary>
    public static void TrySaveCheckpoint(MissionOneFlow flow)
    {
        if (flow == null || !flow.IsSpawned || !flow.IsServer) return;
        if (!IsAutoSaveStage(flow.CurrentStage)) return;
        TryWriteCheckpoint(flow);
    }

    private static void TryWriteCheckpoint(MissionOneFlow flow)
    {
        if (flow == null || !flow.IsSpawned || !flow.IsServer) return;
        if (!sessionUsesSave) return;

        if (!MissionRunTracker.IsRunning) return;

        MissionOneFlow.MissionStage stage = flow.CurrentStage;
        if (!IsAutoSaveStage(stage)) return;

        NetworkManager manager = NetworkManager.Singleton;
        if (manager == null || !manager.IsServer) return;

        if (manager.ConnectedClientsList == null || manager.ConnectedClientsList.Count != 1)
            return;

        NetworkObject playerObject = manager.LocalClient != null ? manager.LocalClient.PlayerObject : null;
        NetworkPlayer player = playerObject != null ? playerObject.GetComponent<NetworkPlayer>() : null;
        if (player == null || !player.IsSpawned) return;

        MissionSaveData data = new MissionSaveData
        {
            version = CurrentVersion,
            stage = (int)stage,
            playerX = player.transform.position.x,
            playerY = player.transform.position.y,
            runElapsedSeconds = MissionRunTracker.ElapsedSeconds,
            runKills = MissionRunTracker.Kills,
            runCoins = MissionRunTracker.Coins,
            savedAtUnixSeconds = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
        };
        player.CaptureRunSave(data);

        try
        {
            string folder = Path.GetDirectoryName(SavePath);
            if (!string.IsNullOrEmpty(folder) && !Directory.Exists(folder))
                Directory.CreateDirectory(folder);
            File.WriteAllText(SavePath, JsonUtility.ToJson(data, true));
            Debug.Log("[MissionSave] 已自动存档：" + stage + " → " + SavePath);
        }
        catch (Exception exception)
        {
            Debug.LogError("[MissionSave] 写检查点失败：" + exception.Message);
        }
    }

    public static string StageLabel(MissionOneFlow.MissionStage stage)
    {
        switch (stage)
        {
            case MissionOneFlow.MissionStage.EnteringA: return "A 区起始";
            case MissionOneFlow.MissionStage.TravelToB: return "A→B 途中";
            case MissionOneFlow.MissionStage.EnteringB: return "B 区入口";
            case MissionOneFlow.MissionStage.BHub: return "B 区营地（旧版检查点）";
            case MissionOneFlow.MissionStage.EnteringC: return "C 区入口";
            case MissionOneFlow.MissionStage.PlatformRun: return "C 区平台区";
            case MissionOneFlow.MissionStage.CaveApproach: return "C 区洞穴";
            case MissionOneFlow.MissionStage.EscapeRun: return "C 区撤离（旧版检查点）";
            default: return stage.ToString();
        }
    }

    /// <summary>MissionRunTracker 成功/失败结束时调用。只清理本局由单人 Host 创建的检查点。</summary>
    public static void OnMissionEnded(bool success)
    {
        if (!sessionUsesSave) return;
        sessionUsesSave = false;
        bool removed = DeleteSaveFile(success ? "任务成功" : "任务失败");
        Debug.Log("[MissionSave] 任务结束（" + (success ? "成功" : "失败") + "），"
            + (removed ? "已清除检查点。" : "没有检查点需要清除。"));
    }

    private static bool TryLoad(out MissionSaveData data)
    {
        data = null;
        if (!File.Exists(SavePath)) return false;

        try
        {
            string json = File.ReadAllText(SavePath);
            MissionSaveData loaded = JsonUtility.FromJson<MissionSaveData>(json);
            if (loaded == null || loaded.version != CurrentVersion)
            {
                Debug.LogWarning("[MissionSave] 检查点版本无效，已忽略：" + SavePath);
                return false;
            }

            data = loaded;
            return true;
        }
        catch (Exception exception)
        {
            Debug.LogWarning("[MissionSave] 读取检查点失败：" + exception.Message);
            return false;
        }
    }

    private static bool DeleteSaveFile(string reason)
    {
        try
        {
            if (!File.Exists(SavePath)) return false;
            File.Delete(SavePath);
            Debug.Log("[MissionSave] 删除检查点（" + reason + "）。");
            return true;
        }
        catch (Exception exception)
        {
            Debug.LogWarning("[MissionSave] 删除检查点失败：" + exception.Message);
            return false;
        }
    }
}
