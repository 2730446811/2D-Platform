/// <summary>
/// 成就 ID 与展示文案的唯一来源。ID 一旦发布不要再改，Steam 后台按同一个字符串配置。
/// 这一层是纯 C#，不依赖 UnityEngine，方便用控制台冒烟测试。
/// </summary>
public static class AchievementIds
{
    public const string FirstBlood = "ACH_FIRST_BLOOD";
    public const string TeamPlayer = "ACH_TEAM_PLAYER";
    public const string FourPlayerSquad = "ACH_FOUR_PLAYER_SQUAD";
    public const string MissionComplete = "ACH_MISSION_COMPLETE";

    public static readonly string[] All =
    {
        FirstBlood,
        TeamPlayer,
        FourPlayerSquad,
        MissionComplete
    };

    public static string GetTitle(string id)
    {
        switch (id)
        {
            case FirstBlood: return "初战告捷";
            case TeamPlayer: return "并肩作战";
            case FourPlayerSquad: return "四人同行";
            case MissionComplete: return "凯旋而归";
            default: return id ?? string.Empty;
        }
    }

    public static string GetDescription(string id)
    {
        switch (id)
        {
            case FirstBlood: return "击败一只敌人。";
            case TeamPlayer: return "与至少一名队友一起完成任务。";
            case FourPlayerSquad: return "四人满员一起完成任务。";
            case MissionComplete: return "完成一次任务。";
            default: return string.Empty;
        }
    }
}
