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
}
