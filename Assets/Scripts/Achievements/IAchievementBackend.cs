/// <summary>
/// 成就后端边界。玩法层只说“尝试解锁”，不关心是本地文件还是 Steam。
/// </summary>
public interface IAchievementBackend
{
    bool IsUnlocked(string id);

    /// <summary>已解锁或写入失败时返回 false；只有本次真正新解锁并保存成功才返回 true。</summary>
    bool Unlock(string id);
}
