using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.SceneManagement;

/// <summary>
/// 挂在 MainMenu 根对象的配置/资源热更新入口。
/// - 启动时先加载 StreamingAssets/HotUpdate 内置覆盖和 persistentDataPath 中已下载的较新缓存；
/// - 配置了 remoteManifestUrl 时，后台拉取远程 version.json，校验并下载新版本到 persistentDataPath；
/// - 远程失败只记 Warning 并继续使用内置/缓存内容，不阻塞进入游戏。
/// 这里只更新文案、升级数值和贴图；C# 脚本逻辑不在热更范围内。
/// </summary>
public sealed class HotUpdateManager : MonoBehaviour
{
    [Header("配置/资源热更新")]
    [Tooltip("勾选后且填写远程清单地址时，启动后在后台检查远程版本；远程失败会自动回退本地")]
    [SerializeField] private bool enableRemoteCheck = true;
    [Tooltip("远程清单地址，例如 http://192.168.1.10:8080/HotUpdate/version.json；留空只读取本地 StreamingAssets/HotUpdate")]
    [SerializeField] private string remoteManifestUrl = "";
    [Tooltip("单次网络请求超时时间（秒）")]
    [SerializeField] private float requestTimeoutSeconds = 8f;
    [Tooltip("远程文件提供了 sha256 时是否强制校验一致性")]
    [SerializeField] private bool verifySha256 = true;
    [Tooltip("热更贴图包加载成功后，是否按 Sprite / Texture 名称覆盖当前及后续场景的 Image、RawImage、SpriteRenderer")]
    [SerializeField] private bool applySpriteOverrides = true;

    private sealed class DownloadResult
    {
        public bool ok;
        public string error;
        public string text;
        public byte[] bytes;
    }

    private static HotUpdateManager instance;

    private void Awake()
    {
        if (instance != null && instance != this)
        {
            Destroy(gameObject);
            return;
        }
        instance = this;
        DontDestroyOnLoad(gameObject);
        SceneManager.sceneLoaded += HandleSceneLoaded;

        HotUpdateRuntime.EnsureLocalLoaded();
        HotUpdateRuntime.TryApplyCachedVersion();

        Debug.Log("[HotUpdate] 启动：内容版本=" + HotUpdateRuntime.ContentSignature +
                  "，文案覆盖=" + HotUpdateRuntime.HasTextOverrides +
                  "，数值覆盖=" + HotUpdateRuntime.HasUpgradeOverrides +
                  "，贴图覆盖=" + HotUpdateRuntime.HasVisualOverrides +
                  (string.IsNullOrWhiteSpace(remoteManifestUrl) ? "，远程=未配置" : "，远程=" + remoteManifestUrl));

        if (applySpriteOverrides)
            HotUpdateRuntime.ApplySpriteOverridesToLoadedScenes();
    }

    private void Start()
    {
        if (enableRemoteCheck && !string.IsNullOrWhiteSpace(remoteManifestUrl))
            StartCoroutine(CheckRemoteRoutine());
    }

    private void OnDestroy()
    {
        if (instance != this) return;
        SceneManager.sceneLoaded -= HandleSceneLoaded;
        instance = null;
    }

    private void HandleSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (applySpriteOverrides)
            HotUpdateRuntime.ApplySpriteOverridesToLoadedScenes();
    }

    private IEnumerator CheckRemoteRoutine()
    {
        DownloadResult manifestResult = new DownloadResult();
        yield return Download(remoteManifestUrl.Trim(), true, manifestResult);
        if (!manifestResult.ok)
        {
            Debug.LogWarning("[HotUpdate] 远程清单获取失败，保留当前版本 " +
                             HotUpdateRuntime.ContentSignature + "：" + manifestResult.error);
            yield break;
        }

        HotUpdateManifest manifest = null;
        try
        {
            manifest = JsonUtility.FromJson<HotUpdateManifest>(manifestResult.text);
        }
        catch (Exception exception)
        {
            Debug.LogWarning("[HotUpdate] 远程清单不是有效 JSON：" + exception.Message);
        }

        if (manifest == null || string.IsNullOrWhiteSpace(manifest.version))
        {
            Debug.LogWarning("[HotUpdate] 远程清单缺少 version 字段，已忽略。");
            yield break;
        }

        string remoteVersion = manifest.version.Trim();
        if (HotUpdateRuntime.CompareVersions(remoteVersion, HotUpdateRuntime.ActiveVersion) <= 0)
        {
            Debug.Log("[HotUpdate] 已是最新内容版本 " + HotUpdateRuntime.ContentSignature);
            yield break;
        }

        string targetDirectory = Path.Combine(Application.persistentDataPath, "HotUpdate",
            HotUpdateRuntime.SanitizeVersion(remoteVersion));
        string baseUrl = GetDirectoryUrl(remoteManifestUrl.Trim());

        if (!Directory.Exists(targetDirectory)) Directory.CreateDirectory(targetDirectory);

        string failure = null;
        if (manifest.files != null)
        {
            foreach (HotUpdateFileEntry entry in manifest.files)
            {
                if (entry == null || string.IsNullOrWhiteSpace(entry.path)) continue;
                if (!IsSafeRelativePath(entry.path))
                {
                    failure = "清单包含非法相对路径：" + entry.path;
                    break;
                }

                DownloadResult fileResult = new DownloadResult();
                yield return Download(CombineUrl(baseUrl, entry.path), false, fileResult);
                if (!fileResult.ok)
                {
                    failure = "下载失败 " + entry.path + "：" + fileResult.error;
                    break;
                }
                if (verifySha256 && !string.IsNullOrWhiteSpace(entry.sha256) &&
                    !HashMatches(fileResult.bytes, entry.sha256))
                {
                    failure = "sha256 校验失败 " + entry.path;
                    break;
                }

                try
                {
                    WriteFileAtomic(Path.Combine(targetDirectory,
                        entry.path.Replace('/', Path.DirectorySeparatorChar)), fileResult.bytes);
                }
                catch (Exception exception)
                {
                    failure = "写入失败 " + entry.path + "：" + exception.Message;
                    break;
                }
            }
        }

        if (failure == null && !string.IsNullOrWhiteSpace(manifest.spriteBundle))
        {
            if (!IsSafeRelativePath(manifest.spriteBundle))
            {
                failure = "贴图包路径非法：" + manifest.spriteBundle;
            }
            else
            {
                DownloadResult bundleResult = new DownloadResult();
                yield return Download(CombineUrl(baseUrl, manifest.spriteBundle), false, bundleResult);
                if (!bundleResult.ok)
                {
                    failure = "贴图包下载失败：" + bundleResult.error;
                }
                else if (verifySha256 && !string.IsNullOrWhiteSpace(manifest.spriteBundleSha256) &&
                         !HashMatches(bundleResult.bytes, manifest.spriteBundleSha256))
                {
                    failure = "贴图包 sha256 校验失败";
                }
                else
                {
                    try
                    {
                        WriteFileAtomic(Path.Combine(targetDirectory,
                            manifest.spriteBundle.Replace('/', Path.DirectorySeparatorChar)), bundleResult.bytes);
                    }
                    catch (Exception exception)
                    {
                        failure = "贴图包写入失败：" + exception.Message;
                    }
                }
            }
        }

        if (failure != null)
        {
            Debug.LogWarning("[HotUpdate] 远程更新未完成，继续使用当前版本 " +
                             HotUpdateRuntime.ContentSignature + "：" + failure);
            yield break;
        }

        try
        {
            byte[] manifestBytes = new UTF8Encoding(false).GetBytes(manifestResult.text);
            WriteFileAtomic(Path.Combine(targetDirectory, HotUpdateRuntime.ManifestFileName), manifestBytes);
            string pointerPath = Path.Combine(Application.persistentDataPath, "HotUpdate", "current.txt");
            WriteFileAtomic(pointerPath, new UTF8Encoding(false).GetBytes(remoteVersion));
        }
        catch (Exception exception)
        {
            Debug.LogWarning("[HotUpdate] 写入热更缓存失败，继续使用当前版本：" + exception.Message);
            yield break;
        }

        bool applied = HotUpdateRuntime.LoadFromDirectory(targetDirectory, manifest, true);
        if (applied && applySpriteOverrides)
            HotUpdateRuntime.ApplySpriteOverridesToLoadedScenes();
        if (!applied)
        {
            Debug.LogWarning("[HotUpdate] 远程文件已下载但应用失败，继续使用当前版本。");
            yield break;
        }
        Debug.Log("[HotUpdate] 已更新到内容版本 " + HotUpdateRuntime.ContentSignature +
                  "，重启后也会直接读取本地缓存。");
    }

    private IEnumerator Download(string url, bool asText, DownloadResult result)
    {
        using (UnityWebRequest request = UnityWebRequest.Get(url))
        {
            request.timeout = Mathf.Max(1, Mathf.RoundToInt(requestTimeoutSeconds));
            yield return request.SendWebRequest();
            if (request.result != UnityWebRequest.Result.Success)
            {
                result.error = request.error + " (HTTP " + request.responseCode + ")";
                yield break;
            }
            if (asText)
                result.text = request.downloadHandler.text;
            else
                result.bytes = request.downloadHandler.data;
            result.ok = true;
        }
    }

    private static bool HashMatches(byte[] data, string expectedSha256)
    {
        string actual = HotUpdateRuntime.ComputeSha256Hex(data);
        return string.Equals(actual, expectedSha256.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsSafeRelativePath(string relativePath)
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

    private static string GetDirectoryUrl(string url)
    {
        int slash = url.LastIndexOf('/');
        if (slash < 0) return url;
        return url.Substring(0, slash);
    }

    private static string CombineUrl(string baseUrl, string relative)
    {
        string cleanBase = baseUrl.TrimEnd('/');
        string cleanRelative = relative.Trim().Replace('\\', '/').TrimStart('/');
        return cleanBase + "/" + cleanRelative;
    }

    private static void WriteFileAtomic(string path, byte[] data)
    {
        string directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        string tempPath = path + ".tmp";
        File.WriteAllBytes(tempPath, data);
        if (File.Exists(path)) File.Delete(path);
        File.Move(tempPath, path);
    }
}
