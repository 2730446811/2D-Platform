using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 配置/资源热更新清单。version.json 放在 StreamingAssets/HotUpdate 或服务器同一目录下。
/// </summary>
[Serializable]
public sealed class HotUpdateManifest
{
    public string version;
    public HotUpdateFileEntry[] files;
    public string spriteBundle;
    public string spriteBundleSha256;
}

[Serializable]
public sealed class HotUpdateFileEntry
{
    public string path;
    public string sha256;
}

[Serializable]
public sealed class HotUpdateTextEntry
{
    public string key;
    public string value;
    public string[] values;
}

[Serializable]
public sealed class HotUpdateTextFile
{
    public HotUpdateTextEntry[] entries;
}

[Serializable]
public sealed class HotUpdateUpgradeEntry
{
    public int id;
    public float amount;
    public float secondary;
    public bool hasSecondary;
}

[Serializable]
public sealed class HotUpdateUpgradeFile
{
    public HotUpdateUpgradeEntry[] entries;
}

/// <summary>
/// 热更新运行时：只覆盖 GameTextConfig 文案、UpgradeCatalog 每层数值和可选贴图，不改 C# 逻辑。
/// 本地内置目录为 StreamingAssets/HotUpdate；远程下载成功后缓存到 persistentDataPath/HotUpdate。
/// 没有热更文件时所有接口都回退到原工程数据，不影响正常游玩。
/// </summary>
public static class HotUpdateRuntime
{
    public const string ManifestFileName = "version.json";
    public const string TextOverridesRelativePath = "config/text_overrides.json";
    public const string UpgradeOverridesRelativePath = "config/upgrade_overrides.json";
    public const string DefaultVersion = "1.0.0";

    private static bool localLoaded;
    private static string activeVersion = DefaultVersion;
    private static string contentSignature = DefaultVersion + "-builtin";
    private static string activeRootDirectory = string.Empty;

    private static readonly Dictionary<string, string> TextOverrides =
        new Dictionary<string, string>(StringComparer.Ordinal);
    private static readonly Dictionary<string, string[]> TextArrayOverrides =
        new Dictionary<string, string[]>(StringComparer.Ordinal);
    private static readonly Dictionary<int, HotUpdateUpgradeEntry> UpgradeOverrides =
        new Dictionary<int, HotUpdateUpgradeEntry>();
    private static readonly Dictionary<string, Sprite> SpriteOverrides =
        new Dictionary<string, Sprite>(StringComparer.Ordinal);
    private static readonly Dictionary<string, Texture2D> TextureOverrides =
        new Dictionary<string, Texture2D>(StringComparer.Ordinal);

    private static AssetBundle activeSpriteBundle;
    private static int configVersionStamp;
    private static GameTextConfig textConfigSource;
    private static GameTextConfig textConfigClone;
    private static int textConfigStamp = -1;

    public static string ActiveVersion
    {
        get
        {
            EnsureLocalLoaded();
            return activeVersion;
        }
    }

    /// <summary>版本号 + 当前生效热更文件内容摘要，用于联机握手时校验 Host/客户端热更一致。</summary>
    public static string ContentSignature
    {
        get
        {
            EnsureLocalLoaded();
            return contentSignature;
        }
    }

    public static bool HasTextOverrides => TextOverrides.Count > 0 || TextArrayOverrides.Count > 0;
    public static bool HasUpgradeOverrides => UpgradeOverrides.Count > 0;
    public static bool HasVisualOverrides => SpriteOverrides.Count > 0 || TextureOverrides.Count > 0;

    public static string ActiveRootDirectory
    {
        get
        {
            EnsureLocalLoaded();
            return activeRootDirectory;
        }
    }

    /// <summary>只同步读取内置 StreamingAssets/HotUpdate，适合编辑器直接 Play Mission 或主菜单启动早期。</summary>
    public static void EnsureLocalLoaded()
    {
        if (localLoaded) return;
        localLoaded = true;

        string localRoot = Path.Combine(Application.streamingAssetsPath, "HotUpdate");
        if (Directory.Exists(localRoot))
            LoadFromDirectory(localRoot, null, false);
        else
            ResetRuntimeState();
    }

    /// <summary>如果 persistentDataPath 中有比内置版本更新的缓存，启动时优先加载。</summary>
    public static bool TryApplyCachedVersion()
    {
        EnsureLocalLoaded();
        string cacheRoot = Path.Combine(Application.persistentDataPath, "HotUpdate");
        string pointerPath = Path.Combine(cacheRoot, "current.txt");
        if (!File.Exists(pointerPath)) return false;

        string cachedVersion = File.ReadAllText(pointerPath, Encoding.UTF8).Trim();
        if (!IsValidVersion(cachedVersion))
        {
            Debug.LogWarning("[HotUpdate] 缓存版本指针非法，已忽略：" + cachedVersion);
            return false;
        }
        if (CompareVersions(cachedVersion, activeVersion) <= 0)
            return false;

        string directory = Path.Combine(cacheRoot, cachedVersion);
        if (!Directory.Exists(directory)) return false;

        HotUpdateManifest manifest = ReadManifest(Path.Combine(directory, ManifestFileName));
        if (manifest == null || string.IsNullOrWhiteSpace(manifest.version)) return false;
        if (!string.Equals(manifest.version.Trim(), cachedVersion, StringComparison.Ordinal))
        {
            Debug.LogWarning("[HotUpdate] 缓存版本指针与清单不一致，已忽略：" + cachedVersion +
                             " / " + manifest.version);
            return false;
        }
        if (!LoadFromDirectory(directory, manifest, true)) return false;

        Debug.Log("[HotUpdate] 已加载本地缓存热更版本 " + ContentSignature);
        return true;
    }

    /// <summary>
    /// 只校验目录内容能否成功加载，不修改当前生效的热更状态；用于联机中下载完成后先确认版本可用。
    /// </summary>
    public static bool ValidateDirectory(string rootDirectory, HotUpdateManifest manifest, out string error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(rootDirectory) || !Directory.Exists(rootDirectory))
        {
            error = "热更目录不存在";
            return false;
        }

        if (manifest == null)
            manifest = ReadManifest(Path.Combine(rootDirectory, ManifestFileName));
        if (manifest == null)
        {
            error = "清单无法读取";
            return false;
        }

        string version = string.IsNullOrWhiteSpace(manifest.version) ? DefaultVersion : manifest.version.Trim();
        if (!IsValidVersion(version))
        {
            error = "版本号非法：" + version;
            return false;
        }
        if (!ValidateDeclaredFileHashes(rootDirectory, manifest, out error))
            return false;

        Dictionary<string, string> text = new Dictionary<string, string>(StringComparer.Ordinal);
        Dictionary<string, string[]> textArrays = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (!LoadTextOverrides(rootDirectory, text, textArrays))
        {
            error = "文案配置解析失败";
            return false;
        }

        Dictionary<int, HotUpdateUpgradeEntry> upgrades = new Dictionary<int, HotUpdateUpgradeEntry>();
        if (!LoadUpgradeOverrides(rootDirectory, upgrades))
        {
            error = "升级配置解析失败";
            return false;
        }

        Dictionary<string, Sprite> sprites = new Dictionary<string, Sprite>(StringComparer.Ordinal);
        Dictionary<string, Texture2D> textures = new Dictionary<string, Texture2D>(StringComparer.Ordinal);
        if (!TryLoadSpriteBundle(rootDirectory, manifest, sprites, textures, out AssetBundle bundle))
        {
            error = "贴图包加载失败";
            return false;
        }
        if (bundle != null)
            bundle.Unload(true);
        return true;
    }

    /// <summary>
    /// 从指定目录应用一份热更清单。失败时保留当前状态并返回 false。
    /// </summary>
    public static bool LoadFromDirectory(string rootDirectory, HotUpdateManifest manifest, bool fromCache)
    {
        if (string.IsNullOrWhiteSpace(rootDirectory) || !Directory.Exists(rootDirectory))
            return false;

        string manifestPath = Path.Combine(rootDirectory, ManifestFileName);
        if (manifest == null)
            manifest = ReadManifest(manifestPath);
        if (manifest == null) return false;

        string version = string.IsNullOrWhiteSpace(manifest.version) ? DefaultVersion : manifest.version.Trim();
        if (!IsValidVersion(version))
        {
            Debug.LogWarning("[HotUpdate] 清单版本号非法，已拒绝加载：" + version);
            return false;
        }
        if (!ValidateDeclaredFileHashes(rootDirectory, manifest, out string hashError))
        {
            Debug.LogWarning("[HotUpdate] 清单文件校验失败，保留当前版本 " + activeVersion + "：" + hashError);
            return false;
        }

        Dictionary<string, string> newText = new Dictionary<string, string>(StringComparer.Ordinal);
        Dictionary<string, string[]> newTextArrays = new Dictionary<string, string[]>(StringComparer.Ordinal);
        Dictionary<int, HotUpdateUpgradeEntry> newUpgrades = new Dictionary<int, HotUpdateUpgradeEntry>();
        if (!LoadTextOverrides(rootDirectory, newText, newTextArrays) ||
            !LoadUpgradeOverrides(rootDirectory, newUpgrades))
        {
            Debug.LogWarning("[HotUpdate] 文案或升级配置文件解析失败，保留当前版本 " + activeVersion);
            return false;
        }

        Dictionary<string, Sprite> newSprites = new Dictionary<string, Sprite>(StringComparer.Ordinal);
        Dictionary<string, Texture2D> newTextures = new Dictionary<string, Texture2D>(StringComparer.Ordinal);
        if (!TryLoadSpriteBundle(rootDirectory, manifest, newSprites, newTextures, out AssetBundle loadedBundle))
        {
            Debug.LogWarning("[HotUpdate] 贴图包加载失败，保留当前版本 " + activeVersion);
            return false;
        }

        TextOverrides.Clear();
        TextArrayOverrides.Clear();
        foreach (KeyValuePair<string, string> pair in newText) TextOverrides[pair.Key] = pair.Value;
        foreach (KeyValuePair<string, string[]> pair in newTextArrays) TextArrayOverrides[pair.Key] = pair.Value;

        UpgradeOverrides.Clear();
        foreach (KeyValuePair<int, HotUpdateUpgradeEntry> pair in newUpgrades) UpgradeOverrides[pair.Key] = pair.Value;

        SpriteOverrides.Clear();
        TextureOverrides.Clear();
        foreach (KeyValuePair<string, Sprite> pair in newSprites) SpriteOverrides[pair.Key] = pair.Value;
        foreach (KeyValuePair<string, Texture2D> pair in newTextures) TextureOverrides[pair.Key] = pair.Value;

        activeVersion = version;
        activeRootDirectory = rootDirectory;
        AssetBundle previousBundle = activeSpriteBundle;
        activeSpriteBundle = loadedBundle;
        if (previousBundle != null && previousBundle != loadedBundle)
            previousBundle.Unload(false);
        contentSignature = BuildContentSignature(version, rootDirectory, manifest);
        configVersionStamp++;
        textConfigClone = null;
        textConfigSource = null;
        textConfigStamp = -1;

        if (fromCache)
            Debug.Log("[HotUpdate] 已应用热更目录 " + rootDirectory + "，版本 " + contentSignature);
        return true;
    }

    public static float GetUpgradeAmount(int upgradeId, float fallback)
    {
        EnsureLocalLoaded();
        if (UpgradeOverrides.TryGetValue(upgradeId, out HotUpdateUpgradeEntry entry))
            return Mathf.Max(0f, entry.amount);
        return fallback;
    }

    public static float GetUpgradeSecondary(int upgradeId, float fallback)
    {
        EnsureLocalLoaded();
        if (UpgradeOverrides.TryGetValue(upgradeId, out HotUpdateUpgradeEntry entry) && entry.hasSecondary)
            return Mathf.Max(0f, entry.secondary);
        return fallback;
    }

    /// <summary>
    /// 返回应用了文案热更的运行时副本；没有文本热更时直接返回原资产，不修改磁盘上的 GameTextConfig.asset。
    /// </summary>
    public static GameTextConfig ResolveTextConfig(GameTextConfig baseConfig)
    {
        EnsureLocalLoaded();
        if (baseConfig == null || !HasTextOverrides) return baseConfig;

        if (textConfigSource == baseConfig && textConfigClone != null && textConfigStamp == configVersionStamp)
            return textConfigClone;

        GameTextConfig clone = UnityEngine.Object.Instantiate(baseConfig);
        clone.name = baseConfig.name + " (HotUpdate)";
        clone.hideFlags = HideFlags.DontSave;
        ApplyTextOverrides(clone);

        textConfigSource = baseConfig;
        textConfigClone = clone;
        textConfigStamp = configVersionStamp;
        return clone;
    }

    public static void ApplySpriteOverridesToLoadedScenes()
    {
        EnsureLocalLoaded();
        if (!HasVisualOverrides) return;

        int changed = 0;
        foreach (Image image in UnityEngine.Object.FindObjectsByType<Image>(
                     FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (image == null || image.sprite == null) continue;
            if (SpriteOverrides.TryGetValue(image.sprite.name, out Sprite replacement) &&
                image.sprite != replacement)
            {
                image.sprite = replacement;
                changed++;
            }
        }

        foreach (SpriteRenderer renderer in UnityEngine.Object.FindObjectsByType<SpriteRenderer>(
                     FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (renderer == null || renderer.sprite == null) continue;
            if (SpriteOverrides.TryGetValue(renderer.sprite.name, out Sprite replacement) &&
                renderer.sprite != replacement)
            {
                renderer.sprite = replacement;
                changed++;
            }
        }

        foreach (RawImage rawImage in UnityEngine.Object.FindObjectsByType<RawImage>(
                     FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (rawImage == null || rawImage.texture == null) continue;
            if (TextureOverrides.TryGetValue(rawImage.texture.name, out Texture2D replacement) &&
                rawImage.texture != replacement)
            {
                rawImage.texture = replacement;
                changed++;
            }
        }

        if (changed > 0)
            Debug.Log("[HotUpdate] 已替换 " + changed + " 个场景贴图引用（版本 " + contentSignature + "）");
    }

    public static HotUpdateManifest ReadManifest(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
        try
        {
            string json = File.ReadAllText(path, Encoding.UTF8);
            if (string.IsNullOrWhiteSpace(json)) return null;
            return JsonUtility.FromJson<HotUpdateManifest>(json);
        }
        catch (Exception exception)
        {
            Debug.LogWarning("[HotUpdate] 清单解析失败：" + path + "，" + exception.Message);
            return null;
        }
    }

    public static int CompareVersions(string left, string right)
    {
        if (TryParseVersion(left, out Version leftVersion) && TryParseVersion(right, out Version rightVersion))
            return leftVersion.CompareTo(rightVersion);
        return string.CompareOrdinal(left ?? string.Empty, right ?? string.Empty);
    }

    public static bool IsValidVersion(string version)
    {
        if (string.IsNullOrWhiteSpace(version)) return false;
        string clean = version.Trim();
        if (clean.Length == 0 || clean.Length > 64) return false;
        if (!IsAsciiLetterOrDigit(clean[0]) || !IsAsciiLetterOrDigit(clean[clean.Length - 1]))
            return false;

        char previous = '\0';
        foreach (char c in clean)
        {
            bool allowed = IsAsciiLetterOrDigit(c) || c == '.' || c == '_' || c == '-';
            if (!allowed) return false;
            if (c == '.' && previous == '.') return false;
            previous = c;
        }
        return true;
    }

    public static string SanitizeVersion(string version)
    {
        if (IsValidVersion(version)) return version.Trim();
        return "invalid";
    }

    private static bool IsAsciiLetterOrDigit(char c)
    {
        return (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9');
    }

    public static string ComputeSha256Hex(byte[] data)
    {
        if (data == null) return string.Empty;
        using (SHA256 sha = SHA256.Create())
        {
            byte[] hash = sha.ComputeHash(data);
            StringBuilder builder = new StringBuilder(hash.Length * 2);
            foreach (byte b in hash)
                builder.Append(b.ToString("x2"));
            return builder.ToString();
        }
    }

    /// <summary>
    /// 项目关闭了域重载时，静态字段会跨 Play 会话保留；每次进入 Play 都要清掉上一次的覆盖表和贴图包引用，
    /// 否则第二次 Play 不会重新读取本地清单，甚至继续引用上次已销毁的贴图或文案副本。
    /// </summary>
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStaticsForPlayMode()
    {
        localLoaded = false;
        AssetBundle previousBundle = activeSpriteBundle;
        activeSpriteBundle = null;
        if (previousBundle != null)
            previousBundle.Unload(false);
        configVersionStamp = 0;
        ResetRuntimeState();
    }

    private static void ResetRuntimeState()
    {
        activeVersion = DefaultVersion;
        activeRootDirectory = string.Empty;
        contentSignature = DefaultVersion + "-builtin";
        TextOverrides.Clear();
        TextArrayOverrides.Clear();
        UpgradeOverrides.Clear();
        SpriteOverrides.Clear();
        TextureOverrides.Clear();
        configVersionStamp++;
        textConfigClone = null;
        textConfigSource = null;
        textConfigStamp = -1;
    }

    private static bool LoadTextOverrides(string rootDirectory,
        Dictionary<string, string> textTarget,
        Dictionary<string, string[]> arrayTarget)
    {
        string path = Path.Combine(rootDirectory, TextOverridesRelativePath.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(path)) return true;

        try
        {
            string json = File.ReadAllText(path, Encoding.UTF8);
            if (string.IsNullOrWhiteSpace(json)) return true;
            HotUpdateTextFile file = JsonUtility.FromJson<HotUpdateTextFile>(json);
            if (file == null) return false;
            if (file.entries == null) return true;

            foreach (HotUpdateTextEntry entry in file.entries)
            {
                if (entry == null || string.IsNullOrWhiteSpace(entry.key)) continue;
                if (entry.values != null && entry.values.Length > 0)
                    arrayTarget[entry.key.Trim()] = entry.values;
                else
                    textTarget[entry.key.Trim()] = entry.value ?? string.Empty;
            }
            return true;
        }
        catch (Exception exception)
        {
            Debug.LogWarning("[HotUpdate] 文案热更文件解析失败：" + path + "，" + exception.Message);
            return false;
        }
    }

    private static bool LoadUpgradeOverrides(string rootDirectory, Dictionary<int, HotUpdateUpgradeEntry> target)
    {
        string path = Path.Combine(rootDirectory,
            UpgradeOverridesRelativePath.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(path)) return true;

        try
        {
            string json = File.ReadAllText(path, Encoding.UTF8);
            if (string.IsNullOrWhiteSpace(json)) return true;
            HotUpdateUpgradeFile file = JsonUtility.FromJson<HotUpdateUpgradeFile>(json);
            if (file == null) return false;
            if (file.entries == null) return true;

            foreach (HotUpdateUpgradeEntry entry in file.entries)
            {
                if (entry == null || entry.id <= 0) continue;
                target[entry.id] = entry;
            }
            return true;
        }
        catch (Exception exception)
        {
            Debug.LogWarning("[HotUpdate] 升级数值热更文件解析失败：" + path + "，" + exception.Message);
            return false;
        }
    }

    private static bool TryLoadSpriteBundle(string rootDirectory, HotUpdateManifest manifest,
        Dictionary<string, Sprite> sprites, Dictionary<string, Texture2D> textures, out AssetBundle loadedBundle)
    {
        loadedBundle = null;
        if (manifest == null || string.IsNullOrWhiteSpace(manifest.spriteBundle)) return true;

        string relativePath = manifest.spriteBundle.Trim().Replace('\\', '/');
        if (!IsSafeRelativePath(relativePath))
        {
            Debug.LogWarning("[HotUpdate] 贴图包路径非法：" + manifest.spriteBundle);
            return false;
        }
        string path = Path.Combine(rootDirectory, relativePath.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(path))
        {
            Debug.LogWarning("[HotUpdate] 清单指定了贴图包但文件不存在：" + path);
            return false;
        }

        if (!string.IsNullOrWhiteSpace(manifest.spriteBundleSha256))
        {
            try
            {
                string actualHash = ComputeSha256Hex(File.ReadAllBytes(path));
                if (!string.Equals(actualHash, manifest.spriteBundleSha256.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    Debug.LogWarning("[HotUpdate] 贴图包 sha256 校验失败：" + path);
                    return false;
                }
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[HotUpdate] 贴图包校验失败：" + path + "，" + exception.Message);
                return false;
            }
        }

        AssetBundle bundle = null;
        try
        {
            bundle = AssetBundle.LoadFromFile(path);
            if (bundle == null)
            {
                Debug.LogWarning("[HotUpdate] 贴图包加载失败：" + path);
                return false;
            }

            int addedSprites = 0;
            int addedTextures = 0;
            foreach (Sprite sprite in bundle.LoadAllAssets<Sprite>())
            {
                if (sprite != null && !sprites.ContainsKey(sprite.name))
                {
                    sprites[sprite.name] = sprite;
                    addedSprites++;
                }
            }
            foreach (Texture2D texture in bundle.LoadAllAssets<Texture2D>())
            {
                if (texture != null && !textures.ContainsKey(texture.name))
                {
                    textures[texture.name] = texture;
                    addedTextures++;
                }
            }
            if (addedSprites == 0 && addedTextures == 0)
            {
                Debug.LogWarning("[HotUpdate] 贴图包里没有可用的 Sprite 或 Texture2D：" + path);
                bundle.Unload(true);
                return false;
            }
            loadedBundle = bundle;
            return true;
        }
        catch (Exception exception)
        {
            Debug.LogWarning("[HotUpdate] 贴图包加载异常：" + path + "，" + exception.Message);
            if (bundle != null)
            {
                try { bundle.Unload(true); }
                catch (Exception) { }
            }
            return false;
        }
    }

    private static bool ValidateDeclaredFileHashes(string rootDirectory, HotUpdateManifest manifest, out string error)
    {
        error = null;
        if (manifest == null || manifest.files == null) return true;
        foreach (HotUpdateFileEntry entry in manifest.files)
        {
            if (entry == null || string.IsNullOrWhiteSpace(entry.path)) continue;
            string relativePath = entry.path.Trim().Replace('\\', '/');
            if (!IsSafeRelativePath(relativePath))
            {
                error = "清单包含非法相对路径：" + entry.path;
                return false;
            }
            string path = Path.Combine(rootDirectory, relativePath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(path))
            {
                error = "缺少清单文件：" + entry.path;
                return false;
            }
            if (string.IsNullOrWhiteSpace(entry.sha256)) continue;
            try
            {
                string actualHash = ComputeSha256Hex(File.ReadAllBytes(path));
                if (!string.Equals(actualHash, entry.sha256.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    error = "sha256 不匹配：" + entry.path;
                    return false;
                }
            }
            catch (Exception exception)
            {
                error = "无法读取清单文件：" + entry.path + "，" + exception.Message;
                return false;
            }
        }
        return true;
    }

    public static bool IsSafeRelativePath(string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath)) return false;
        string normalized = relativePath.Trim().Replace('\\', '/');
        if (normalized.StartsWith("/", StringComparison.Ordinal) || normalized.Contains(":")) return false;
        string[] parts = normalized.Split('/');
        foreach (string part in parts)
        {
            if (part == ".." || part == "." || string.IsNullOrEmpty(part)) return false;
        }
        return true;
    }

    private static void ApplyTextOverrides(GameTextConfig clone)
    {
        if (clone == null) return;
        const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance;

        foreach (KeyValuePair<string, string> pair in TextOverrides)
        {
            FieldInfo field = typeof(GameTextConfig).GetField(pair.Key, flags);
            if (field == null || field.FieldType != typeof(string))
            {
                Debug.LogWarning("[HotUpdate] 文案热更键无效或不是 string 字段：" + pair.Key);
                continue;
            }
            field.SetValue(clone, pair.Value);
        }

        foreach (KeyValuePair<string, string[]> pair in TextArrayOverrides)
        {
            FieldInfo field = typeof(GameTextConfig).GetField(pair.Key, flags);
            if (field == null || field.FieldType != typeof(string[]))
            {
                Debug.LogWarning("[HotUpdate] 文案热更键无效或不是 string[] 字段：" + pair.Key);
                continue;
            }
            field.SetValue(clone, pair.Value);
        }
    }

    private static string BuildContentSignature(string version, string rootDirectory, HotUpdateManifest manifest)
    {
        StringBuilder material = new StringBuilder();
        material.Append(version).Append('|');
        AppendFileFingerprint(material, rootDirectory, ManifestFileName);
        AppendFileFingerprint(material, rootDirectory, TextOverridesRelativePath);
        AppendFileFingerprint(material, rootDirectory, UpgradeOverridesRelativePath);
        AppendSpriteBundleFingerprint(material, rootDirectory, manifest);

        byte[] bytes = Encoding.UTF8.GetBytes(material.ToString());
        string hash = ComputeSha256Hex(bytes);
        return version + "-" + (hash.Length >= 8 ? hash.Substring(0, 8) : hash);
    }

    private static void AppendSpriteBundleFingerprint(StringBuilder material, string rootDirectory,
        HotUpdateManifest manifest)
    {
        string relativePath = manifest == null || string.IsNullOrWhiteSpace(manifest.spriteBundle)
            ? string.Empty
            : manifest.spriteBundle.Trim().Replace('\\', '/');
        if (string.IsNullOrEmpty(relativePath))
        {
            material.Append("spriteBundle:none|");
            return;
        }

        if (!IsSafeRelativePath(relativePath))
        {
            material.Append("invalid|");
            return;
        }
        material.Append("spriteBundle:").Append(relativePath).Append(':');
        string path = Path.Combine(rootDirectory, relativePath.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(path))
        {
            material.Append("missing");
            if (!string.IsNullOrWhiteSpace(manifest.spriteBundleSha256))
                material.Append(':').Append(manifest.spriteBundleSha256.Trim());
            material.Append('|');
            return;
        }

        try
        {
            material.Append(ComputeSha256Hex(File.ReadAllBytes(path))).Append('|');
        }
        catch (Exception)
        {
            material.Append("unreadable|");
        }
    }

    private static void AppendFileFingerprint(StringBuilder material, string rootDirectory, string relativePath)
    {
        string path = Path.Combine(rootDirectory, relativePath.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(path))
        {
            material.Append(relativePath).Append(":missing|");
            return;
        }
        try
        {
            material.Append(relativePath).Append(':').Append(ComputeSha256Hex(File.ReadAllBytes(path))).Append('|');
        }
        catch (Exception)
        {
            material.Append(relativePath).Append(":unreadable|");
        }
    }

    private static bool TryParseVersion(string text, out Version version)
    {
        version = null;
        if (string.IsNullOrWhiteSpace(text)) return false;
        string clean = text.Trim();
        int dash = clean.IndexOf('-');
        if (dash >= 0) clean = clean.Substring(0, dash);
        return Version.TryParse(clean, out version);
    }
}
