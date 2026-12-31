using UnityEngine;

/// <summary>
/// B 区引导者 NPC：B 区四小波清完后才允许交互，靠近按 F 弹出多页对话。
/// 只有逐页读到最后才会通知 MissionOneFlow 打开左侧洞穴门口的 C 区传送门；
/// 中途按 ESC 或走远关闭只关闭面板，不会提前开门。
/// 提示键位、翻页、对话框显隐全部交给 InteractionManager，这里只负责提供对白和完成回调。
/// </summary>
public class BGuideNpc : Interactable
{
    [Header("B 区引导者 · 任务引用")]
    [Tooltip("场景里的 MissionOneFlow（在 Mission 场景的流程控制器上拖入）")]
    public MissionOneFlow missionFlow;

    [Header("B 区引导者 · 对话内容 Content")]
    [Tooltip("一页一个元素。最后一页翻完后打开前往 C 区的洞穴门口传送门；可在 Inspector 里直接改文案")]
    [TextArea(2, 4)]
    public string[] pages =
    {
        "你们终于来了！刚才怪物冲散了营地，多亏你们守住了这里。",
        "通往 C 区的路已经准备好了——就在我们进来的左侧洞穴门口。",
        "从洞穴门口的传送门过去吧。C 区还有敌情，千万小心！",
    };

    public override bool CanInteract => missionFlow != null && missionFlow.CanTalkToBGuide;

    public override void Interact(InteractionManager ui)
    {
        if (ui == null || missionFlow == null || !missionFlow.CanTalkToBGuide) return;
        ui.ShowPages(pages, NotifyDialogueCompleted);
    }

    private void NotifyDialogueCompleted()
    {
        if (missionFlow != null)
            missionFlow.NotifyBGuideDialogueCompleted();
    }
}
