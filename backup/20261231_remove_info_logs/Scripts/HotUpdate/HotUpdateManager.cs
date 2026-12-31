using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.SceneManagement;
using Unity.Netcode;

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
    [Tooltip("开启后强制校验远程清单中每个配置与贴图包的 sha256；缺少 sha256 会直接拒绝本次远程更新")]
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

    private const string MainMenuSceneName = "MainMenu";

    private static HotUpdateManager instance;
    private bool pendingCacheApply;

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

    private void Update()
    {
        if (pendingCacheApply && !IsNetworkSessionActive() &&
            SceneManager.GetActiveScene().name == MainMenuSceneName)
            TryApplyPendingCachedVersion();
    }

    private void HandleSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        bool appliedPending = pendingCacheApply && !IsNetworkSessionActive() &&
                              scene.name == MainMenuSceneName && TryApplyPendingCachedVersion();
        if (applySpriteOverrides && !appliedPending)
            HotUpdateRuntime.ApplySpriteOverridesToLoadedScenes();
    }

    private static bool IsNetworkSessionActive()
    {
        NetworkManager manager = NetworkManager.Singleton;
        return manager != null && (manager.IsListening || manager.IsClient || manager.IsServer || manager.IsHost);
    }

    private bool TryApplyPendingCachedVersion()
    {
        pendingCacheApply = false;
        if (!HotUpdateRuntime.TryApplyCachedVersion()) return false;
        if (applySpriteOverrides)
            HotUpdateRuntime.ApplySpriteOverridesToLoadedScenes();
        Debug.Log("[HotUpdate] 已回到主菜单，现在应用此前下载的缓存热更版本 " + HotUpdateRuntime.ContentSignature);
        return true;
    }

    private IEnumerator CheckRemoteRoutine()
    {
        string manifestUrl = remoteManifestUrl.Trim();
        DownloadResult manifestResult = new DownloadResult();
        yield return Download(manifestUrl, true, manifestResult);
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
        if (!HotUpdateRuntime.IsValidVersion(remoteVersion))
        {
            Debug.LogWarning("[HotUpdate] 远程清单版本号非法，已忽略：" + remoteVersion);
            yield break;
        }
        if (HotUpdateRuntime.CompareVersions(remoteVersion, HotUpdateRuntime.ActiveVersion) <= 0)
        {
            Debug.Log("[HotUpdate] 已是最新内容版本 " + HotUpdateRuntime.ContentSignature);
            yield break;
        }

        if (!ValidateRemoteManifest(manifest, out string manifestError))
        {
            Debug.LogWarning("[HotUpdate] 远程清单无效，保留当前版本 " +
                             HotUpdateRuntime.ContentSignature + "：" + manifestError);
            yield break;
        }

        string cacheRoot = Path.Combine(Application.persistentDataPath, "HotUpdate");
        string targetDirectory = Path.Combine(cacheRoot, HotUpdateRuntime.SanitizeVersion(remoteVersion));
        string stagingDirectory = Path.Combine(cacheRoot, ".staging-" + Guid.NewGuid().ToString("N"));
        string baseUrl = GetDirectoryUrl(manifestUrl);
        string failure = null;

        try
        {
            Directory.CreateDirectory(stagingDirectory);
        }
        catch (Exception exception)
        {
            failure = "创建临时下载目录失败：" + exception.Message;
        }

        if (failure == null && manifest.files != null)
        {
            foreach (HotUpdateFileEntry entry in manifest.files)
            {
                if (entry == null || string.IsNullOrWhiteSpace(entry.path)) continue;
                string relativePath = entry.path.Trim().Replace('\\', '/');
                DownloadResult fileResult = new DownloadResult();
                yield return Download(CombineUrl(baseUrl, relativePath), false, fileResult);
                if (!fileResult.ok)
                {
                    failure = "下载失败 " + relativePath + "：" + fileResult.error;
                    break;
                }
                if (verifySha256 && !HashMatches(fileResult.bytes, entry.sha256))
                {
                    failure = "sha256 校验失败 " + relativePath;
                    break;
                }

                try
                {
                    WriteFileAtomic(Path.Combine(stagingDirectory,
                        relativePath.Replace('/', Path.DirectorySeparatorChar)), fileResult.bytes);
                }
                catch (Exception exception)
                {
                    failure = "写入失败 " + relativePath + "：" + exception.Message;
                    break;
                }
            }
        }

        if (failure == null && !string.IsNullOrWhiteSpace(manifest.spriteBundle))
        {
            string bundlePath = manifest.spriteBundle.Trim().Replace('\\', '/');
            DownloadResult bundleResult = new DownloadResult();
            yield return Download(CombineUrl(baseUrl, bundlePath), false, bundleResult);
            if (!bundleResult.ok)
            {
                failure = "贴图包下载失败：" + bundleResult.error;
            }
            else if (verifySha256 && !HashMatches(bundleResult.bytes, manifest.spriteBundleSha256))
            {
                failure = "贴图包 sha256 校验失败";
            }
            else
            {
                try
                {
                    WriteFileAtomic(Path.Combine(stagingDirectory,
                        bundlePath.Replace('/', Path.DirectorySeparatorChar)), bundleResult.bytes);
                }
                catch (Exception exception)
                {
                    failure = "贴图包写入失败：" + exception.Message;
                }
            }
        }

        if (failure == null)
        {
            try
            {
                byte[] manifestBytes = new UTF8Encoding(false).GetBytes(manifestResult.text);
                WriteFileAtomic(Path.Combine(stagingDirectory, HotUpdateRuntime.ManifestFileName), manifestBytes);
            }
            catch (Exception exception)
            {
                failure = "远程清单写入临时目录失败：" + exception.Message;
            }
        }

        if (failure == null)
        {
            try
            {
                if (Directory.Exists(targetDirectory)) Directory.Delete(targetDirectory, true);
                Directory.Move(stagingDirectory, targetDirectory);
                stagingDirectory = null;
            }
            catch (Exception exception)
            {
                failure = "切换热更目录失败：" + exception.Message;
            }
        }

        if (failure != null)
        {
            DeleteDirectoryQuietly(stagingDirectory);
            Debug.LogWarning("[HotUpdate] 远程更新未完成，继续使用当前版本 " +
                             HotUpdateRuntime.ContentSignature + "：" + failure);
            yield break;
        }

        if (IsNetworkSessionActive())
        {
            if (!HotUpdateRuntime.ValidateDirectory(targetDirectory, manifest, out string validationError))
            {
                DeleteDirectoryQuietly(targetDirectory);
                Debug.LogWarning("[HotUpdate] 联机中下载的热更内容校验失败，继续使用当前版本 " +
                                 HotUpdateRuntime.ContentSignature + "：" + validationError);
                yield break;
            }

            try
            {
                string pointerPath = Path.Combine(cacheRoot, "current.txt");
                WriteFileAtomic(pointerPath, new UTF8Encoding(false).GetBytes(remoteVersion));
                pendingCacheApply = true;
                Debug.Log("[HotUpdate] 检测到联机进行中，新版本 " + remoteVersion +
                          " 已下载并通过校验，将在本局联机结束后或下次启动时生效。");
            }
            catch (Exception exception)
            {
                DeleteDirectoryQuietly(targetDirectory);
                Debug.LogWarning("[HotUpdate] 联机中写入热更缓存失败，继续使用当前版本：" + exception.Message);
            }
            yield break;
        }

        bool applied = HotUpdateRuntime.LoadFromDirectory(targetDirectory, manifest, true);
        if (!applied)
        {
            DeleteDirectoryQuietly(targetDirectory);
            Debug.LogWarning("[HotUpdate] 远程文件已下载但应用失败，继续使用当前版本 " +
                             HotUpdateRuntime.ContentSignature);
            yield break;
        }

        try
        {
            string pointerPath = Path.Combine(cacheRoot, "current.txt");
            WriteFileAtomic(pointerPath, new UTF8Encoding(false).GetBytes(remoteVersion));
        }
        catch (Exception exception)
        {
            Debug.LogWarning("[HotUpdate] 内容已应用，但写入版本指针失败，本次有效，重启后会回退到上一个缓存版本：" +
                             exception.Message);
        }

        if (applySpriteOverrides)
            HotUpdateRuntime.ApplySpriteOverridesToLoadedScenes();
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

    private bool ValidateRemoteManifest(HotUpdateManifest manifest, out string error)
    {
        error = null;
        if (manifest.files != null)
        {
            foreach (HotUpdateFileEntry entry in manifest.files)
            {
                if (entry == null || string.IsNullOrWhiteSpace(entry.path)) continue;
                if (!HotUpdateRuntime.IsSafeRelativePath(entry.path))
                {
                    error = "清单包含非法相对路径：" + entry.path;
                    return false;
                }
                if (verifySha256 && string.IsNullOrWhiteSpace(entry.sha256))
                {
                    error = "清单缺少 sha256：" + entry.path;
                    return false;
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(manifest.spriteBundle))
        {
            if (!HotUpdateRuntime.IsSafeRelativePath(manifest.spriteBundle))
            {
                error = "贴图包路径非法：" + manifest.spriteBundle;
                return false;
            }
            if (verifySha256 && string.IsNullOrWhiteSpace(manifest.spriteBundleSha256))
            {
                error = "清单缺少贴图包 sha256";
                return false;
            }
        }
        return true;
    }

    private static void DeleteDirectoryQuietly(string path)
    {
        if (string.IsNullOrEmpty(path) || !Directory.Exists(path)) return;
        try { Directory.Delete(path, true); }
        catch (Exception) { }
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
