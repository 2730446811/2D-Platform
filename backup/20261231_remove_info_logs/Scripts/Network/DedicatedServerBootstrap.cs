using System;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 专用服务器入口。示例：
///   CoopDemo.exe -server -batchmode -nographics -logFile logs\server.log -port 7777
/// 它只在本进程启动服务器、加载 LobbyRoom，并关闭场景中的 Canvas，避免 UI 抢逻辑。
/// 客户端仍然是普通 Build 的 Host/Client；本入口是“线上就绪”的骨架，不代表已有云托管。
/// </summary>
public sealed class DedicatedServerBootstrap : MonoBehaviour
{
    public const string ServerArgument = "-server";
    private NetworkManager manager;
    private int hiddenCanvases;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void AfterSceneLoad()
    {
        if (!HasArgument(ServerArgument))
            return;

        if (FindAnyObjectByType<DedicatedServerBootstrap>() != null)
            return;

        GameObject host = new GameObject("[DedicatedServerBootstrap]");
        DontDestroyOnLoad(host);
        host.AddComponent<DedicatedServerBootstrap>();
    }

    private void OnEnable()
    {
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    private void OnDisable()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
    }

    private void Start()
    {
        manager = FindAnyObjectByType<NetworkManager>();
        if (manager == null)
        {
            Debug.LogError("[DedicatedServer] 当前场景没有 NetworkManager；需要在 MainMenu 场景启动。");
            return;
        }

        UnityTransport transport = manager.GetComponent<UnityTransport>();
        if (transport == null)
        {
            Debug.LogError("[DedicatedServer] NetworkManager 上没有 UnityTransport。");
            return;
        }

        int port = ReadPort(LobbyNetworkCommands.DefaultPort);
        NetworkHandshake.Prepare(manager);
        manager.NetworkConfig.ConnectionData = NetworkHandshake.BuildPayload();
        transport.SetConnectionData("127.0.0.1", (ushort)port, "0.0.0.0");

        if (!manager.StartServer())
        {
            Debug.LogError("[DedicatedServer] StartServer() 返回 false。");
            return;
        }

        Debug.Log($"[DedicatedServer] 已启动，port={port}，protocol={NetworkHandshake.ProtocolVersion}，version={NetworkHandshake.VersionLabel}，mode={(Application.isBatchMode ? "batchmode" : "windowed")}");

        if (manager.SceneManager == null)
        {
            Debug.LogError("[DedicatedServer] 无法加载 LobbyRoom。");
            manager.Shutdown();
            return;
        }

        SceneEventProgressStatus status = manager.SceneManager.LoadScene("LobbyRoom", LoadSceneMode.Single);
        if (status != SceneEventProgressStatus.Started)
        {
            Debug.LogError($"[DedicatedServer] 加载 LobbyRoom 失败：{status}");
            manager.Shutdown();
        }
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (manager == null || !manager.IsServer)
            return;

        // 专用服务器不处理 UI/菜单。只关闭根 Canvas 的 GameObject，不删任何业务对象。
        foreach (Canvas canvas in FindObjectsByType<Canvas>(FindObjectsInactive.Include))
        {
            if (canvas != null && canvas.gameObject.activeSelf && canvas.transform.parent == null)
            {
                canvas.gameObject.SetActive(false);
                hiddenCanvases++;
            }
        }

        Debug.Log($"[DedicatedServer] 场景 {scene.name} 已加载；累计关闭根 Canvas {hiddenCanvases} 个。");
    }

    private static bool HasArgument(string expected)
    {
        foreach (string argument in Environment.GetCommandLineArgs())
        {
            if (string.Equals(argument, expected, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private static int ReadPort(int fallback)
    {
        string[] arguments = Environment.GetCommandLineArgs();
        for (int i = 0; i < arguments.Length - 1; i++)
        {
            if (!string.Equals(arguments[i], "-port", StringComparison.OrdinalIgnoreCase))
                continue;
            if (int.TryParse(arguments[i + 1], out int port) && port > 0 && port <= 65535)
                return port;
            Debug.LogWarning($"[DedicatedServer] 无法解析 -port {arguments[i + 1]}，使用 {fallback}。");
            break;
        }
        return fallback;
    }
}
