using System;
using System.IO;
using UnityEngine;

/// <summary>本地演示用的局外档案数据。正式线上版本应由账号后端提供，见设计文档 7.2。</summary>
[Serializable]
public sealed class PlayerProfileData
{
    public int version = 1;
    public int gold;
    public int[] baseStatLevels = new int[5];
    public int[] skillRanks = new int[2];
}

/// <summary>
/// 每个客户端自己的本地档案。所有花费都会立刻写入 JSON；
/// 这台机器上的每个客户端进程各自读写自己的文件（可选 -dsh-profile-file 指定测试文件）。
/// 本演示只做本地持久化，不宣称是线上反作弊用的服务器档案。
/// </summary>
public static class PlayerProfile
{
    private const string FileName = "player_profile_v1.json";
    private static PlayerProfileData data;
    private static string filePath;
    private static bool loaded;

    public static event Action Changed;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        data = null;
        filePath = null;
        loaded = false;
        Changed = null;
    }

    public static PlayerProfileData Data
    {
        get
        {
            EnsureLoaded();
            return data;
        }
    }

    public static string FilePath
    {
        get
        {
            EnsureLoaded();
            return filePath;
        }
    }

    public static int Gold => Data.gold;

    private static void EnsureLoaded()
    {
        if (loaded) return;
        loaded = true;

        filePath = ResolveFilePath();
        try
        {
            if (File.Exists(filePath))
            {
                string json = File.ReadAllText(filePath);
                data = JsonUtility.FromJson<PlayerProfileData>(json);
            }
        }
        catch (Exception ex)
        {
            Debug.LogWarning("[PlayerProfile] 读取档案失败，使用新档：" + ex.Message);
            data = null;
        }

        if (data == null) data = new PlayerProfileData();
        Sanitize(data);
    }

    private static string ResolveFilePath()
    {
        string[] args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], "-dsh-profile-file", StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(args[i + 1]))
                return Path.GetFullPath(args[i + 1]);
        }
        return Path.Combine(Application.persistentDataPath, FileName);
    }

    private static void Sanitize(PlayerProfileData value)
    {
        value.gold = Mathf.Max(0, value.gold);
        if (value.baseStatLevels == null || value.baseStatLevels.Length != ProfileCatalog.BaseStats.Length)
            value.baseStatLevels = ResizeLevels(value.baseStatLevels, ProfileCatalog.BaseStats.Length);
        if (value.skillRanks == null || value.skillRanks.Length != ProfileCatalog.ActiveSkills.Length)
            value.skillRanks = ResizeLevels(value.skillRanks, ProfileCatalog.ActiveSkills.Length);

        for (int i = 0; i < value.baseStatLevels.Length; i++)
            value.baseStatLevels[i] = Mathf.Clamp(value.baseStatLevels[i], 0, ProfileCatalog.BaseStats[i].MaxLevel);
        for (int i = 0; i < value.skillRanks.Length; i++)
            value.skillRanks[i] = Mathf.Clamp(value.skillRanks[i], 0, ProfileCatalog.ActiveSkills[i].MaxRank);
    }

    private static int[] ResizeLevels(int[] old, int length)
    {
        int[] result = new int[length];
        if (old != null)
            Array.Copy(old, result, Mathf.Min(old.Length, length));
        return result;
    }

    private static void Save()
    {
        try
        {
            string directory = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            File.WriteAllText(filePath, JsonUtility.ToJson(data, true));
        }
        catch (Exception ex)
        {
            Debug.LogWarning("[PlayerProfile] 保存档案失败：" + ex.Message);
        }

        Debug.Log("[PlayerProfile] gold=" + data.gold + " 已保存到 " + filePath);
        Changed?.Invoke();
    }

    public static void AddGold(int amount)
    {
        if (amount <= 0) return;
        Data.gold = Mathf.Max(0, data.gold + amount);
        Save();
    }

    public static bool CanAfford(int cost)
    {
        return cost >= 0 && Gold >= cost;
    }

    public static bool TrySpend(int cost)
    {
        if (cost < 0 || Gold < cost) return false;
        Data.gold -= cost;
        Save();
        return true;
    }

    public static int GetBaseStatLevel(int statIndex)
    {
        if (statIndex < 0 || statIndex >= Data.baseStatLevels.Length) return 0;
        return Data.baseStatLevels[statIndex];
    }

    public static int GetSkillRank(int skillIndex)
    {
        if (skillIndex < 0 || skillIndex >= Data.skillRanks.Length) return 0;
        return Data.skillRanks[skillIndex];
    }

    public static bool TryUpgradeBaseStat(int statIndex)
    {
        if (statIndex < 0 || statIndex >= ProfileCatalog.BaseStats.Length) return false;
        int current = Data.baseStatLevels[statIndex];
        BaseStatDefinition definition = ProfileCatalog.BaseStats[statIndex];
        if (current >= definition.MaxLevel || !CanAfford(definition.CostAtLevel(current))) return false;
        Data.gold -= definition.CostAtLevel(current);
        Data.baseStatLevels[statIndex] = current + 1;
        Save();
        return true;
    }

    public static bool TryUpgradeSkill(int skillIndex)
    {
        if (skillIndex < 0 || skillIndex >= ProfileCatalog.ActiveSkills.Length) return false;
        int current = Data.skillRanks[skillIndex];
        ActiveSkillDefinition definition = ProfileCatalog.ActiveSkills[skillIndex];
        if (current >= definition.MaxRank) return false;
        int cost = definition.CostToReachNextRank(current);
        if (!CanAfford(cost)) return false;
        Data.gold -= cost;
        Data.skillRanks[skillIndex] = current + 1;
        Save();
        return true;
    }
}
