using UnityEngine;

/// <summary>
/// B 区引导者 NPC：B 区四小波清完后才允许交互，靠近按 F 弹出多页对话。
/// 只有逐页读到最后才会通知 MissionOneFlow 打开左侧洞穴门口的 C 区传送门；
/// 中途按 ESC 或走远关闭只关闭面板，不会提前开门。
/// 对白统一放在 Assets/Resources/Config/GameTextConfig.asset 的 bGuideDialoguePages，
/// 这个组件只负责提供对白和完成回调，不再保存第二份文案。
/// </summary>
public class BGuideNpc : Interactable
{
    [Header("B 区引导者 · 任务引用")]
    [Tooltip("场景里的 MissionOneFlow（在 Mission 场景的流程控制器上拖入）")]
    public MissionOneFlow missionFlow;

    [Header("B 区引导者 · 文案配置")]
    [Tooltip("统一文案配置表；留空时自动读取 Assets/Resources/Config/GameTextConfig.asset")]
    public GameTextConfig textConfig;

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

    private string[] Pages
    {
        get
        {
            GameTextConfig cfg = TextConfig;
            return cfg != null && cfg.bGuideDialoguePages != null
                ? cfg.bGuideDialoguePages
                : System.Array.Empty<string>();
        }
    }

    public override bool CanInteract => missionFlow != null && missionFlow.CanTalkToBGuide;

    public override void Interact(InteractionManager ui)
    {
        if (ui == null || missionFlow == null || !missionFlow.CanTalkToBGuide) return;
        ui.ShowPages(Pages, NotifyDialogueCompleted);
    }

    private void NotifyDialogueCompleted()
    {
        if (missionFlow != null)
            missionFlow.NotifyBGuideDialogueCompleted();
    }
}
