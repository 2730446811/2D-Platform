using System;

/// <summary>任务编号。全局目前只有一个任务流程：MissionOne。</summary>
public enum QuestId
{
    None = 0,
    MissionOne = 1,
}

/// <summary>任务目标索引；必须和 QuestDefinition.Objectives 的数组顺序一致。</summary>
public enum QuestObjective
{
    ClearCampA = 0,   // 清场 A 区营地
    InterceptB = 1,   // 完成 B 区拦截
    DestroyCaveC = 2, // 在 C 区洞穴安放 C4（在 EscapeRun 记录）
    Extract = 3,      // 爆炸前全员撤离
}

/// <summary>
/// 任务的静态定义：只描述“这个任务叫什么、去哪、做什么、奖励什么”，不可修改。
/// 运行进度不放在这里，放在 QuestState 里。
/// </summary>
public sealed class QuestDefinition
{
    public readonly QuestId Id;
    public readonly string Title;
    public readonly string Description;
    public readonly string MissionSceneName;
    public readonly string[] Objectives;
    public readonly int RewardGold;

    public QuestDefinition(QuestId id, string title, string description, string missionSceneName,
        string[] objectives, int rewardGold)
    {
        Id = id;
        Title = title;
        Description = description;
        MissionSceneName = missionSceneName;
        Objectives = objectives ?? Array.Empty<string>();
        RewardGold = Math.Max(0, rewardGold);
    }
}

/// <summary>
/// 任务数据表：和 ProfileCatalog 一样的只读表。以后加任务只往 All 里加一条，任务台 UI 不用改结构。
/// </summary>
public static class QuestCatalog
{
    public const QuestId DefaultQuest = QuestId.MissionOne;

    public static readonly QuestDefinition[] All =
    {
        new QuestDefinition(
            QuestId.MissionOne,
            "肃清营地",
            "营地遭到袭击。清场 A 区、在 B 区完成拦截，随后前往 C 区洞穴安放 C4，并在爆炸前带全队撤离。",
            "Mission",
            new[]
            {
                "清场 A 区营地",
                "完成 B 区拦截",
                "在 C 区洞穴安放 C4",
                "爆炸前全员撤离",
            },
            50),
    };

    public static QuestDefinition Get(QuestId id)
    {
        for (int i = 0; i < All.Length; i++)
        {
            if (All[i].Id == id) return All[i];
        }
        return null;
    }

    public static bool TryGet(QuestId id, out QuestDefinition definition)
    {
        definition = Get(id);
        return definition != null;
    }
}