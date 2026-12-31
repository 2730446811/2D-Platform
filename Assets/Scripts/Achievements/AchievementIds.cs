/// <summary>
/// 成就 ID 的唯一来源。ID 一旦发布不要再改，以免本地已解锁记录失效。
/// 展示用的标题和说明统一放在 GameTextConfig（按 All 的顺序一一对应），这里只保留 ID。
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
}
