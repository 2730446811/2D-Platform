using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

/// <summary>
/// 本地文件后端：一行一个已解锁 ID。编辑器、离线演示和未接 Steam 的构建都用它。
/// 只依赖 BCL，方便冒烟测试。
/// </summary>
public sealed class LocalAchievementBackend : IAchievementBackend
{
    private readonly string filePath;
    private readonly object gate = new object();
    private HashSet<string> unlocked;

    public string FilePath => filePath;

    /// <summary>最近一次读取/写入失败的原因，成功写入时清空；方便排查目录权限问题。</summary>
    public string LastError { get; private set; }

    public LocalAchievementBackend(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            throw new ArgumentException("成就文件路径不能为空。", nameof(filePath));
        this.filePath = filePath;
    }

    public bool IsUnlocked(string id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return false;
        lock (gate)
        {
            EnsureLoaded();
            return unlocked.Contains(id);
        }
    }

    public bool Unlock(string id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return false;
        lock (gate)
        {
            EnsureLoaded();
            if (unlocked.Contains(id))
                return false;
            unlocked.Add(id);
            if (!SaveLocked())
            {
                unlocked.Remove(id);
                return false;
            }
            return true;
        }
    }

    private void EnsureLoaded()
    {
        if (unlocked != null)
            return;

        unlocked = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            if (!File.Exists(filePath))
                return;
            foreach (string raw in File.ReadAllLines(filePath))
            {
                string id = raw.Trim();
                if (id.Length > 0 && !id.StartsWith("#", StringComparison.Ordinal))
                    unlocked.Add(id);
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private bool SaveLocked()
    {
        try
        {
            string directory = Path.GetDirectoryName(Path.GetFullPath(filePath));
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            string temp = filePath + ".tmp";
            File.WriteAllLines(temp, unlocked, new UTF8Encoding(false));
            // 目标框架的 BCL 没有三参数 File.Move；先覆盖复制再删临时文件。
            File.Copy(temp, filePath, true);
            File.Delete(temp);
            LastError = null;
            return true;
        }
        catch (IOException exception) { LastError = exception.Message; return false; }
        catch (UnauthorizedAccessException exception) { LastError = exception.Message; return false; }
    }
}
