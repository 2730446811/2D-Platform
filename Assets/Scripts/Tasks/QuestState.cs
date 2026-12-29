using System;

/// <summary>任务在大厅 / 任务场景中的运行阶段。</summary>
public enum QuestPhase
{
    NotAccepted = 0, // 任务台可接受
    Accepted = 1,    // 已接受，大厅里等待出发
    InProgress = 2,  // 已进入任务场景，目标推进中
    Completed = 3,   // 已成功撤离，回大厅显示完成 / 可领奖
}

/// <summary>
/// 一份任务的运行状态（纯数据，不发网络、不碰界面）。
/// 改它的方法（Accept / BeginRun / MarkObjectiveDone / Complete / Reset）只应该由房主或服务器调用；
/// 客户端和界面只能读取它，UI 表现跟着这份状态刷新。
/// 目前只有全局一个任务流程，所以一份 QuestState 就够用。
/// </summary>
public sealed class QuestState
{
    private int completedObjectiveMask;

    public QuestId QuestId { get; private set; } = QuestId.None;
    public QuestPhase Phase { get; private set; } = QuestPhase.NotAccepted;

    /// <summary>已打勾目标的位标记；同步给客户端时只传这一个整数。</summary>
    public int CompletedObjectiveMask => completedObjectiveMask;

    /// <summary>已接受/进行中/已完成时都为 true。</summary>
    public bool HasQuest => QuestId != QuestId.None && Phase != QuestPhase.NotAccepted;

    /// <summary>可以出发去任务场景：已接受或进行中都算。</summary>
    public bool CanDepart => HasQuest && (Phase == QuestPhase.Accepted || Phase == QuestPhase.InProgress);

    public bool IsObjectiveDone(QuestObjective objective)
    {
        int index = (int)objective;
        return (completedObjectiveMask & (1 << index)) != 0;
    }

    public int CompletedObjectiveCount
    {
        get
        {
            int count = 0;
            QuestDefinition definition = QuestCatalog.Get(QuestId);
            if (definition == null) return 0;
            for (int i = 0; i < definition.Objectives.Length; i++)
            {
                if ((completedObjectiveMask & (1 << i)) != 0) count++;
            }
            return count;
        }
    }

    /// <summary>清空回“未接受”。退出大厅 / 结算完成后由房主调用。</summary>
    public void Reset()
    {
        QuestId = QuestId.None;
        Phase = QuestPhase.NotAccepted;
        completedObjectiveMask = 0;
    }

    /// <summary>房主在任务台点“接受任务”时调用。</summary>
    public bool Accept(QuestId questId)
    {
        QuestDefinition definition = QuestCatalog.Get(questId);
        if (definition == null) return false;
        if (Phase != QuestPhase.NotAccepted) return false;

        QuestId = questId;
        Phase = QuestPhase.Accepted;
        completedObjectiveMask = 0;
        return true;
    }

    /// <summary>进入任务场景后，由房主/服务器调用，把阶段推进到“进行中”。</summary>
    public bool BeginRun()
    {
        if (!CanDepart) return false;
        Phase = QuestPhase.InProgress;
        return true;
    }

    /// <summary>任务流程完成某个目标时由房主/服务器调用；可重复调用（比如读档恢复）。</summary>
    public bool MarkObjectiveDone(QuestObjective objective)
    {
        if (Phase != QuestPhase.InProgress && Phase != QuestPhase.Accepted) return false;
        QuestDefinition definition = QuestCatalog.Get(QuestId);
        if (definition == null) return false;

        int index = (int)objective;
        if (index < 0 || index >= definition.Objectives.Length) return false;

        int before = completedObjectiveMask;
        completedObjectiveMask |= 1 << index;
        return completedObjectiveMask != before;
    }

    /// <summary>撤离成功时由房主/服务器调用，所有目标必须已完成。</summary>
    public bool Complete()
    {
        if (Phase != QuestPhase.InProgress) return false;
        QuestDefinition definition = QuestCatalog.Get(QuestId);
        if (definition == null) return false;

        for (int i = 0; i < definition.Objectives.Length; i++)
        {
            if ((completedObjectiveMask & (1 << i)) == 0) return false;
        }

        Phase = QuestPhase.Completed;
        return true;
    }

    /// <summary>失败 / 中途返回主菜单时回到“已接受”，保留已完成的阶段目标（方便重来）。</summary>
    public bool ReturnToAccepted()
    {
        if (Phase != QuestPhase.InProgress) return false;
        Phase = QuestPhase.Accepted;
        return true;
    }

    /// <summary>
    /// 客户端接收房主同步时整体覆盖本地状态（只在 QuestSession 收到服务器消息时调用，客户端不要自己改）。
    /// </summary>
    public void ApplySnapshot(QuestId questId, QuestPhase phase, int completedMask)
    {
        QuestDefinition definition = QuestCatalog.Get(questId);
        if (definition == null || phase == QuestPhase.NotAccepted)
        {
            Reset();
            return;
        }

        int validMask = 0;
        for (int i = 0; i < definition.Objectives.Length; i++)
        {
            if ((completedMask & (1 << i)) != 0) validMask |= 1 << i;
        }

        QuestId = questId;
        Phase = phase;
        completedObjectiveMask = validMask;
    }

    /// <summary>给界面读的描述文字：未接受 / 已接受 / 进行中（x/4）/ 已完成。</summary>
    public string GetPhaseText()
    {
        switch (Phase)
        {
            case QuestPhase.Accepted:
                return "已接受 · 前往撤离舱出发";
            case QuestPhase.InProgress:
                return "进行中 " + CompletedObjectiveCount + "/"
                       + (QuestCatalog.Get(QuestId)?.Objectives.Length ?? 0);
            case QuestPhase.Completed:
                return "已完成";
            default:
                return "未接受";
        }
    }
}