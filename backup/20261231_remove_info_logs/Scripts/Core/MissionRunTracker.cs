using System;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>一次任务的结算数据。DurationSeconds 是本地从任务开始到撤离/失败的真实经过秒数。</summary>
public readonly struct MissionResult
{
    public bool Success { get; }
    public float DurationSeconds { get; }
    public int Kills { get; }
    public int Coins { get; }
    public int RewardCoins { get; }

    public MissionResult(bool success, float durationSeconds, int kills, int coins, int rewardCoins)
    {
        Success = success;
        DurationSeconds = Mathf.Max(0f, durationSeconds);
        Kills = Mathf.Max(0, kills);
        Coins = Mathf.Max(0, coins);
        RewardCoins = Mathf.Max(0, rewardCoins);
    }
}

/// <summary>
/// 一局任务结束时的统计。只保存本机看到的结果，不参与联机权威逻辑。
/// MissionExtractGate 开始时 BeginRun；成功/失败时 Complete*；
/// MissionResultPanel 在回到 LobbyRoom 后 TryConsume 并显示。
/// 失败会在场景切换前记录；客机撤离成功由 LobbyRoom 的 sceneLoaded 兜底记录。
/// </summary>
public static class MissionRunTracker
{
    /// <summary>一局真正结束时发一次（成功或失败都发）。只用于本地表现/成就等旁路。</summary>
    public static event Action<MissionResult> Completed;

    private static bool running;
    private static bool listening;
    private static float startedAt;
    private static int kills;
    private static int lastCoins;
    private static int runRewardCoins;
    private static CoinUI coinSource;
    private static MissionResult? pendingResult;

    public static bool HasPendingResult => pendingResult.HasValue;
    public static bool IsRunning => running;
    public static float ElapsedSeconds => running ? Mathf.Max(0f, Time.unscaledTime - startedAt) : 0f;
    public static int Kills => running ? kills : 0;
    public static int Coins => running ? lastCoins : 0;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        Unsubscribe();
        running = false;
        startedAt = 0f;
        kills = 0;
        lastCoins = 0;
        runRewardCoins = 0;
        pendingResult = null;
    }

    public static void BeginRun()
    {
        Unsubscribe();

        running = true;
        startedAt = Time.unscaledTime;
        kills = 0;
        coinSource = CoinUI.Instance;
        lastCoins = coinSource != null ? coinSource.Coins : 0;
        runRewardCoins = ResolveCurrentQuestReward();
        pendingResult = null;

        if (coinSource != null)
            coinSource.Changed += HandleCoinsChanged;
        Enemy.AnyEnemyDied += HandleEnemyDied;
        SceneManager.sceneLoaded += HandleSceneLoaded;
        listening = true;

        Debug.Log("[MissionRunTracker] 任务统计开始。");
    }

    /// <summary>
    /// 单人读档时把统计的起点还原成检查点时的数值。先改 lastCoins 再同步 CoinUI，
    /// 这样 SetCoins 触发的 Changed 差值为 0，不会把存档金币再次加进永久钱包。
    /// </summary>
    public static void RestoreRunState(float elapsedSeconds, int savedKills, int savedCoins)
    {
        if (!running)
        {
            Debug.LogWarning("[MissionRunTracker] 任务统计尚未开始，无法恢复计时/击杀/金币。");
            return;
        }

        startedAt = Time.unscaledTime - Mathf.Max(0f, elapsedSeconds);
        kills = Mathf.Max(0, savedKills);
        lastCoins = Mathf.Max(0, savedCoins);
        if (coinSource != null)
            coinSource.SetCoins(lastCoins);

        Debug.Log("[MissionRunTracker] 已恢复检查点统计：用时 " + elapsedSeconds.ToString("0.0")
            + " 秒，击杀 " + kills + "，金币 " + lastCoins + "。");
    }

    public static void CompleteSuccess()
    {
        Complete(true);
    }

    public static void CompleteFailure()
    {
        Complete(false);
    }

    private static void Complete(bool success)
    {
        if (!running)
            return;

        float duration = Mathf.Max(0f, Time.unscaledTime - startedAt);
        int rewardCoins = success ? Mathf.Max(0, runRewardCoins) : 0;
        pendingResult = new MissionResult(success, duration, kills, lastCoins, rewardCoins);
        running = false;
        Unsubscribe();

        // 任务奖励按本地档案各发一次：房主在加载前结算，客机在进入 LobbyRoom 时由 sceneLoaded 兜底结算。
        // 失败、中途返回主菜单不会走到这里，已拾取的金币仍由 CoinUI.Changed 实时入档。
        if (rewardCoins > 0)
        {
            PlayerProfile.AddGold(rewardCoins);
            Debug.Log("[MissionRunTracker] 任务奖励到账：+" + rewardCoins + " 金币。");
        }

        Debug.Log("[MissionRunTracker] 任务结束：" + (success ? "成功" : "失败")
            + "，用时 " + duration.ToString("0.0") + " 秒，击杀 " + kills + "，金币 " + lastCoins
            + "，任务奖励 " + rewardCoins + "。");

        MissionSaveSystem.OnMissionEnded(success);
        Completed?.Invoke(pendingResult.Value);
    }

    private static int ResolveCurrentQuestReward()
    {
        QuestId questId = QuestCatalog.DefaultQuest;
        QuestSession session = QuestSession.Instance;
        if (session != null && session.State.HasQuest)
            questId = session.State.QuestId;

        QuestDefinition definition = QuestCatalog.Get(questId);
        if (definition == null) definition = QuestCatalog.Get(QuestCatalog.DefaultQuest);
        return definition != null ? definition.RewardGold : 0;
    }

    public static bool TryConsume(out MissionResult result)
    {
        if (!pendingResult.HasValue)
        {
            result = default;
            return false;
        }

        result = pendingResult.Value;
        pendingResult = null;
        return true;
    }

    /// <summary>中途返回主菜单时丢弃这一局的结算/击杀/经验，避免下一次进入 LobbyRoom 被误判为任务成功。
    /// 金币在每次变动时已经同步进 PlayerProfile，所以这里不清档案余额。</summary>
    public static void AbortCurrentRun()
    {
        if (!running && !pendingResult.HasValue)
            return;

        running = false;
        startedAt = 0f;
        kills = 0;
        lastCoins = 0;
        runRewardCoins = 0;
        pendingResult = null;
        Unsubscribe();
        Debug.Log("[MissionRunTracker] 返回主菜单，已丢弃尚未结算的任务数据。");
    }

    private static void HandleEnemyDied(Enemy enemy)
    {
        if (running)
            kills++;
    }

    private static void HandleCoinsChanged(int total)
    {
        if (!running)
            return;

        // 金币是账号钱包：拾取立即入档，商店扣款立即从档案扣。这样中途返回、直接退出 Play
        // 或异常结束都不会丢掉本局已经拿到手的钱；结算只负责出统计面板。
        int delta = total - lastCoins;
        if (delta > 0)
            PlayerProfile.AddGold(delta);
        else if (delta < 0)
            PlayerProfile.TrySpend(-delta);

        lastCoins = total;
    }

    private static void HandleSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        // 房主撤离时已在加载前调用 CompleteSuccess；客机靠进入 LobbyRoom 这一步记录成功。
        // 失败已经由 MissionExtractGate 的读秒逻辑提前记录，因此不会被这里误判为成功。
        if (running && scene.name == "LobbyRoom")
            CompleteSuccess();
    }

    private static void Unsubscribe()
    {
        if (!listening)
            return;

        listening = false;
        Enemy.AnyEnemyDied -= HandleEnemyDied;
        SceneManager.sceneLoaded -= HandleSceneLoaded;
        if (coinSource != null)
            coinSource.Changed -= HandleCoinsChanged;
        coinSource = null;
    }
}
