using UnityEngine;

/// <summary>开局自动加载设置，之后设置变更会立即应用到音量/显示。</summary>
public static class GameSettingsRuntime
{
    public static GameSettingsService Service { get; private set; }

    public static bool HasSavedSettings { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        Service = null;
        HasSavedSettings = false;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Bootstrap()
    {
        EnsureInitialized();
    }

    public static void EnsureInitialized()
    {
        if (Service != null) return;

        JsonFileSettingsStore store = new JsonFileSettingsStore(Application.persistentDataPath);
        GameSettingsService service = new GameSettingsService(store);
        HasSavedSettings = service.Load();
        service.Changed += OnSettingsChanged;
        Service = service;

        Apply(service.Current);
    }

    public static bool ResetToDefaults()
    {
        EnsureInitialized();
        return Service.ResetToDefaults();
    }

    public static void ApplyCurrent()
    {
        EnsureInitialized();
        Apply(Service.Current);
    }

    private static void OnSettingsChanged(GameSettings settings)
    {
        Apply(settings);
    }

    private static void Apply(GameSettings settings)
    {
        if (settings == null) return;

        AudioListener.volume = Mathf.Clamp01(settings.masterVolume);

        QualitySettings.vSyncCount = settings.vSync ? 1 : 0;
        if (settings.vSync) Application.targetFrameRate = -1;
        else Application.targetFrameRate = settings.frameRateLimit > 0 ? settings.frameRateLimit : -1;

        // 编辑器里不调用 SetResolution：那会改 Game 视图窗口，开发时不方便。
        if (!Application.isEditor &&
            (Screen.width != settings.resolutionWidth ||
             Screen.height != settings.resolutionHeight ||
             Screen.fullScreen != settings.fullscreen))
        {
            Screen.SetResolution(settings.resolutionWidth, settings.resolutionHeight, settings.fullscreen);
        }
    }
}
