using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 热更新辅助菜单：
/// - 构建贴图包到 StreamingAssets/HotUpdate/assets/hotupdate_sprites.bundle；
/// - 刷新 version.json 中配置文件与贴图包的 sha256；
/// - 发布新版本时自动把补丁版本号 +1。
/// </summary>
public static class HotUpdateBundleBuilder
{
    private const string SourceFolder = "Assets/HotUpdateSource/Sprites";
    private const string HotUpdateRoot = "Assets/StreamingAssets/HotUpdate";
    private const string BundleBuildName = "hotupdate_sprites";
    private const string BundleRelativePath = "assets/hotupdate_sprites.bundle";
    private const string ManifestPath = HotUpdateRoot + "/version.json";

    [MenuItem("HotUpdate/构建贴图热更包并刷新清单")]
    public static void BuildSpriteBundleAndRefresh()
    {
        if (!EnsureSourceFolder()) return;

        string[] spriteGuids = AssetDatabase.FindAssets("t:Sprite", new[] { SourceFolder });
        List<string> assetNames = new List<string>();
        foreach (string guid in spriteGuids)
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (!string.IsNullOrWhiteSpace(path) && !assetNames.Contains(path))
                assetNames.Add(path);
        }

        if (assetNames.Count == 0)
        {
            Debug.LogWarning("[HotUpdate] " + SourceFolder + " 中没有 Sprite，请先放入替换贴图并把 Texture Type 设为 Sprite (2D and UI)。");
            RefreshManifest(false);
            return;
        }

        string tempDir = Path.Combine(Path.GetTempPath(), "hotupdate_bundle_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            AssetBundleBuild build = new AssetBundleBuild
            {
                assetBundleName = BundleBuildName,
                assetNames = assetNames.ToArray(),
            };
            BuildTarget target = EditorUserBuildSettings.activeBuildTarget;
            AssetBundleManifest built = BuildPipeline.BuildAssetBundles(
                tempDir,
                new[] { build },
                BuildAssetBundleOptions.ChunkBasedCompression | BuildAssetBundleOptions.ForceRebuildAssetBundle,
                target);
            if (built == null)
            {
                Debug.LogError("[HotUpdate] AssetBundle 构建失败，请查看 Console。");
                return;
            }

            string builtPath = Path.Combine(tempDir, BundleBuildName);
            if (!File.Exists(builtPath))
            {
                Debug.LogError("[HotUpdate] 未找到构建产物：" + builtPath);
                return;
            }

            string outputPath = Path.Combine(HotUpdateRoot, BundleRelativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(outputPath));
            File.Copy(builtPath, outputPath, true);
            Debug.Log("[HotUpdate] 已生成贴图包：" + outputPath + "（" + assetNames.Count + " 个资产）");
        }
        finally
        {
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); }
            catch (Exception) { }
        }

        RefreshManifest(true);
        AssetDatabase.Refresh();
    }

    [MenuItem("HotUpdate/刷新清单哈希（不升版本）")]
    public static void RefreshHashesOnly()
    {
        RefreshManifest(false);
        AssetDatabase.Refresh();
    }

    private static bool EnsureSourceFolder()
    {
        if (AssetDatabase.IsValidFolder(SourceFolder)) return true;
        if (!AssetDatabase.IsValidFolder("Assets/HotUpdateSource"))
            AssetDatabase.CreateFolder("Assets", "HotUpdateSource");
        AssetDatabase.CreateFolder("Assets/HotUpdateSource", "Sprites");
        Debug.LogWarning("[HotUpdate] 已创建目录 " + SourceFolder + "，请把替换贴图放进去后重新执行。");
        return false;
    }

    private static void RefreshManifest(bool bumpPatchVersion)
    {
        if (!File.Exists(ManifestPath))
        {
            Debug.LogError("[HotUpdate] 找不到清单：" + ManifestPath);
            return;
        }

        HotUpdateManifest manifest = JsonUtility.FromJson<HotUpdateManifest>(
            File.ReadAllText(ManifestPath, Encoding.UTF8));
        if (manifest == null)
        {
            Debug.LogError("[HotUpdate] 清单格式无效：" + ManifestPath);
            return;
        }

        if (bumpPatchVersion)
            manifest.version = BumpPatch(manifest.version);

        if (manifest.files != null)
        {
            foreach (HotUpdateFileEntry entry in manifest.files)
            {
                if (entry == null || string.IsNullOrWhiteSpace(entry.path)) continue;
                entry.sha256 = HashRelativeFile(entry.path);
            }
        }

        if (!string.IsNullOrWhiteSpace(manifest.spriteBundle))
            manifest.spriteBundleSha256 = HashRelativeFile(manifest.spriteBundle);
        else
            manifest.spriteBundleSha256 = string.Empty;

        File.WriteAllText(ManifestPath, JsonUtility.ToJson(manifest, true), new UTF8Encoding(false));
        Debug.Log("[HotUpdate] 已刷新清单：" + ManifestPath + "，version=" + manifest.version);
    }

    private static string HashRelativeFile(string relativePath)
    {
        string path = Path.Combine(HotUpdateRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(path)) return string.Empty;
        using (SHA256 sha = SHA256.Create())
        {
            byte[] hash = sha.ComputeHash(File.ReadAllBytes(path));
            StringBuilder builder = new StringBuilder(hash.Length * 2);
            foreach (byte b in hash) builder.Append(b.ToString("x2"));
            return builder.ToString();
        }
    }

    private static string BumpPatch(string version)
    {
        Version parsed;
        if (!Version.TryParse((version ?? string.Empty).Trim(), out parsed))
            return "1.0.1";
        int build = Math.Max(0, parsed.Build) + 1;
        return new Version(parsed.Major, Math.Max(0, parsed.Minor), build).ToString();
    }
}
