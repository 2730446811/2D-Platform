using System;
using System.IO;
using System.Text;
using UnityEngine;

/// <summary>把 GameSettings 存成 persistentDataPath/settings.json，写入使用 tmp + bak。</summary>
public sealed class JsonFileSettingsStore : IGameSettingsStore
{
    public const string FileName = "settings.json";

    private readonly string filePath;
    private readonly string backupPath;
    private readonly string tempPath;
    private readonly string directory;

    public string FilePath { get { return filePath; } }

    public JsonFileSettingsStore(string directory)
    {
        if (string.IsNullOrEmpty(directory)) throw new ArgumentException("设置目录不能为空。", nameof(directory));

        this.directory = directory;
        Directory.CreateDirectory(directory);
        filePath = Path.Combine(directory, FileName);
        backupPath = filePath + ".bak";
        tempPath = filePath + ".tmp";
    }

    public bool TryLoad(out GameSettings settings)
    {
        if (TryReadFile(filePath, out settings)) return true;

        if (File.Exists(filePath))
            Debug.LogWarning("[GameSettings] settings.json 无法读取，尝试使用 settings.json.bak。");

        if (TryReadFile(backupPath, out settings)) return true;

        settings = null;
        return false;
    }

    public bool Save(GameSettings settings)
    {
        if (settings == null) return false;

        try
        {
            Directory.CreateDirectory(directory);
            string json = JsonUtility.ToJson(settings, true);
            File.WriteAllText(tempPath, json, new UTF8Encoding(false));

            if (File.Exists(filePath)) File.Replace(tempPath, filePath, backupPath);
            else File.Move(tempPath, filePath);

            return true;
        }
        catch (Exception e)
        {
            Debug.LogError("[GameSettings] 写入设置失败：" + e.Message);
            try
            {
                if (File.Exists(tempPath)) File.Delete(tempPath);
            }
            catch (Exception)
            {
            }

            return false;
        }
    }

    private static bool TryReadFile(string path, out GameSettings settings)
    {
        settings = null;
        try
        {
            if (!File.Exists(path)) return false;

            string json = File.ReadAllText(path, Encoding.UTF8);
            if (string.IsNullOrWhiteSpace(json)) return false;

            GameSettings loaded = JsonUtility.FromJson<GameSettings>(json);
            if (loaded == null) return false;

            settings = loaded;
            return true;
        }
        catch (Exception e)
        {
            Debug.LogWarning("[GameSettings] 读取设置文件失败（" + path + "）：" + e.Message);
            return false;
        }
    }
}
