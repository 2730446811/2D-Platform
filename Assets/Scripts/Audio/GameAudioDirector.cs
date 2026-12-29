using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// 全局声音总管：跨场景常驻，负责 Resources 音频加载、菜单/大厅/任务 BGM、
/// 环境音、音效池，以及把音量实时接到设置页的 Music/Sfx 滑条。
/// 由 RuntimeInitializeOnLoadMethod 自动创建，不需要手工拖进场景。
/// </summary>
public sealed class GameAudioDirector : MonoBehaviour
{
    public static GameAudioDirector Instance { get; private set; }

    private const int SampleRate = 44100;
    private const int VoiceCount = 12;
    private const string MusicRoot = "Audio/BGM/";
    private const string AmbienceRoot = "Audio/Ambience/";

    private const float MusicBaseGain = 0.5f;
    private const float AmbienceBaseGain = 0.24f;
    private const float CountdownLoopVolume = 0.58f;
    private const string CountdownLoopResourcePath = "Audio/Sfx/Cues/c4_countdown_fast";

    private readonly AudioSource[] musicSources = new AudioSource[2];
    private readonly float[] musicGains = new float[2];
    private AudioSource ambienceSource;
    private AudioSource countdownSource;
    private readonly AudioSource[] sfxSources = new AudioSource[VoiceCount];
    private readonly float[] sfxVoiceScales = new float[VoiceCount];
    private int nextSfxVoice;

    // SfxId 枚举里可能有空号（例如原 SplashWater 的 21 号已移除），
    // 所以数组长度要按「最大枚举值 + 1」来算，不能用枚举个数，否则末尾音效会越界。
    private static readonly int SfxSlotCount = ComputeSfxSlotCount();

    private static int ComputeSfxSlotCount()
    {
        int max = -1;
        foreach (SfxId id in System.Enum.GetValues(typeof(SfxId)))
        {
            if ((int)id > max) max = (int)id;
        }
        return max + 1;
    }

    private readonly AudioClip[] sfxClips = new AudioClip[SfxSlotCount];
    private readonly float[] nextAllowedSfxTime = new float[SfxSlotCount];
    private readonly Dictionary<string, AudioClip> musicClips = new Dictionary<string, AudioClip>();
    private readonly Dictionary<string, AudioClip> ambienceClips = new Dictionary<string, AudioClip>();

    private string activeMusicKey = "";
    private int activeMusicIndex = -1;
    private float musicFadeSpeed = 1f;

    private string activeAmbienceKey = "";
    private float ambienceGain;
    private float ambienceTargetGain;
    private float ambienceFadeSpeed = 1f;

    private string sceneName = "";
    private readonly Dictionary<NetworkWaveDirector, int> wavePhases = new Dictionary<NetworkWaveDirector, int>();
    private readonly HashSet<Button> boundButtons = new HashSet<Button>();
    private float battleHoldUntil;
    private MissionOneFlow missionFlow;
    private int lastFlowStage = -1;
    private int lastCountdownSecond = -1;
    private float nextScanTime;
    private float nextButtonScanTime;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Bootstrap()
    {
        EnsureExists();
    }

    public static void EnsureExists()
    {
        if (Instance != null) return;

        GameObject existing = GameObject.Find("[GameAudio]");
        if (existing != null)
        {
            if (existing.GetComponent<GameAudioDirector>() == null)
                existing.AddComponent<GameAudioDirector>();
            return;
        }

        GameObject root = new GameObject("[GameAudio]");
        DontDestroyOnLoad(root);
        root.AddComponent<GameAudioDirector>();
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        DontDestroyOnLoad(gameObject);

        GameSettingsRuntime.EnsureInitialized();
        BuildSources();
        LoadSfxClips();
        SceneManager.sceneLoaded += HandleSceneLoaded;
        Debug.Log("[GameAudio] 常驻音频总管已就绪。");
    }

    private void Start()
    {
        HandleSceneLoaded(SceneManager.GetActiveScene(), LoadSceneMode.Single);
    }

    private void OnDestroy()
    {
        if (Instance == this)
        {
            SceneManager.sceneLoaded -= HandleSceneLoaded;
            Instance = null;
        }
    }

    private void BuildSources()
    {
        for (int i = 0; i < musicSources.Length; i++)
            musicSources[i] = CreateSource("Music" + (i + 1), true);

        ambienceSource = CreateSource("Ambience", true);
        ambienceSource.volume = 0f;

        countdownSource = CreateSource("C4CountdownLoop", true);

        for (int i = 0; i < sfxSources.Length; i++)
            sfxSources[i] = CreateSource("Sfx" + (i + 1), false);
    }

    private AudioSource CreateSource(string childName, bool loop)
    {
        GameObject child = new GameObject(childName);
        child.transform.SetParent(transform, false);
        AudioSource source = child.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.loop = loop;
        source.spatialBlend = 0f;
        source.volume = 0f;
        source.ignoreListenerPause = true;
        return source;
    }

    private void HandleSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        sceneName = scene.name;
        StopCountdownLoop();
        wavePhases.Clear();
        boundButtons.Clear();
        battleHoldUntil = 0f;
        missionFlow = null;
        lastFlowStage = -1;
        lastCountdownSecond = -1;
        nextScanTime = 0f;
        nextButtonScanTime = 0f;

        ApplyBaseSceneAudio();
        StartCoroutine(BindButtonsNextFrame());
    }

    private void ApplyBaseSceneAudio()
    {
        if (sceneName == "MainMenu")
        {
            SetMusic("menu", 0.8f);
            SetAmbience("", 0.4f);
        }
        else if (sceneName == "LobbyRoom")
        {
            SetMusic("forest", 0.8f);
            SetAmbience("amb_forest_loop", 0.9f);
        }
        else if (sceneName == "Mission")
        {
            SetMusic("dungeon", 0.8f);
            SetAmbience("amb_waterfall_loop", 1f);
        }
        else
        {
            SetMusic("", 0.5f);
            SetAmbience("", 0.4f);
        }
    }

    private void Update()
    {
        float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
        float now = Time.unscaledTime;

        if (now >= nextScanTime)
        {
            nextScanTime = now + 0.15f;
            ScanMissionState(now);
        }

        if (now >= nextButtonScanTime)
        {
            nextButtonScanTime = now + 1f;
            BindSceneButtons();
        }

        UpdateCountdownAudio();
        UpdateMusicGains(dt);
        UpdateAmbienceGain(dt);
        UpdateSfxVolumes();
    }

    // ---------------------------------------------------------------------
    // 场景音乐 / 环境音
    // ---------------------------------------------------------------------

    private void SetMusic(string key, float fadeSeconds)
    {
        key = key ?? "";
        if (activeMusicKey == key) return;

        activeMusicKey = key;
        musicFadeSpeed = 1f / Mathf.Max(0.05f, fadeSeconds);

        if (key.Length == 0)
        {
            activeMusicIndex = -1;
            return;
        }

        AudioClip clip = LoadMusicClip(key);
        if (clip == null)
        {
            activeMusicIndex = -1;
            return;
        }

        int nextIndex = activeMusicIndex == 0 ? 1 : 0;
        AudioSource source = musicSources[nextIndex];
        source.Stop();
        source.clip = clip;
        source.loop = true;
        source.volume = 0f;
        source.Play();
        activeMusicIndex = nextIndex;
    }

    private void SetAmbience(string key, float fadeSeconds)
    {
        key = key ?? "";
        if (activeAmbienceKey == key) return;

        activeAmbienceKey = key;
        ambienceFadeSpeed = 1f / Mathf.Max(0.05f, fadeSeconds);

        if (key.Length == 0)
        {
            ambienceTargetGain = 0f;
            return;
        }

        AudioClip clip = LoadAmbienceClip(key);
        if (clip == null)
        {
            ambienceTargetGain = 0f;
            return;
        }

        ambienceSource.Stop();
        ambienceSource.clip = clip;
        ambienceSource.loop = true;
        ambienceSource.volume = 0f;
        ambienceSource.Play();
        ambienceTargetGain = 1f;
    }

    private AudioClip LoadMusicClip(string key)
    {
        if (musicClips.TryGetValue(key, out AudioClip cached) && cached != null)
            return cached;

        AudioClip clip = Resources.Load<AudioClip>(MusicRoot + key);
        if (clip == null)
            Debug.LogWarning("[GameAudio] 缺少 BGM 资源: " + MusicRoot + key);
        musicClips[key] = clip;
        return clip;
    }

    private AudioClip LoadAmbienceClip(string key)
    {
        if (ambienceClips.TryGetValue(key, out AudioClip cached) && cached != null)
            return cached;

        AudioClip clip = Resources.Load<AudioClip>(AmbienceRoot + key);
        if (clip == null)
            Debug.LogWarning("[GameAudio] 缺少环境音资源: " + AmbienceRoot + key);
        ambienceClips[key] = clip;
        return clip;
    }

    private GameSettings CurrentSettings
    {
        get
        {
            if (GameSettingsRuntime.Service == null)
                GameSettingsRuntime.EnsureInitialized();
            return GameSettingsRuntime.Service.Current;
        }
    }

    private void UpdateMusicGains(float dt)
    {
        float volume = CurrentSettings.musicVolume * MusicBaseGain;
        float step = musicFadeSpeed * dt;

        for (int i = 0; i < musicSources.Length; i++)
        {
            float target = i == activeMusicIndex ? 1f : 0f;
            musicGains[i] = Mathf.MoveTowards(musicGains[i], target, step);
            AudioSource source = musicSources[i];
            if (source == null) continue;

            source.volume = volume * musicGains[i];
            if (i != activeMusicIndex && musicGains[i] <= 0.0001f && source.isPlaying)
                source.Stop();
        }
    }

    private void UpdateAmbienceGain(float dt)
    {
        ambienceGain = Mathf.MoveTowards(ambienceGain, ambienceTargetGain, ambienceFadeSpeed * dt);
        if (ambienceSource == null) return;

        ambienceSource.volume = CurrentSettings.musicVolume * AmbienceBaseGain * ambienceGain;
        if (ambienceTargetGain <= 0f && ambienceGain <= 0.0001f && ambienceSource.isPlaying)
            ambienceSource.Stop();
    }

    // ---------------------------------------------------------------------
    // 任务阶段 / 波次提示 & 战斗曲
    // ---------------------------------------------------------------------

    private void ScanMissionState(float now)
    {
        if (sceneName != "Mission")
        {
            missionFlow = null;
            lastFlowStage = -1;
            battleHoldUntil = 0f;
            StopCountdownLoop();
            return;
        }

        bool anyActiveWave = false;
        NetworkWaveDirector[] directors = FindObjectsByType<NetworkWaveDirector>(
            FindObjectsInactive.Exclude);

        for (int i = 0; i < directors.Length; i++)
        {
            NetworkWaveDirector director = directors[i];
            if (director == null || !director.isActiveAndEnabled) continue;

            TrackWavePhase(director);
            if (director.IsSequenceActive)
                anyActiveWave = true;
        }

        if (anyActiveWave)
            battleHoldUntil = now + 2.2f;

        bool ending = false;
        missionFlow = FindAnyObjectByType<MissionOneFlow>();
        if (missionFlow != null && missionFlow.IsSpawned)
        {
            MissionOneFlow.MissionStage stage = missionFlow.CurrentStage;
            if (lastFlowStage >= 0 && (int)stage != lastFlowStage)
                OnMissionStageChanged((MissionOneFlow.MissionStage)lastFlowStage, stage);
            lastFlowStage = (int)stage;

            ending = stage == MissionOneFlow.MissionStage.EndingTeleport ||
                     stage == MissionOneFlow.MissionStage.EndingCinematic ||
                     stage == MissionOneFlow.MissionStage.Completed;
        }
        else
        {
            lastFlowStage = -1;
        }

        if (ending)
            SetMusic("menu", 1.2f);
        else if (now < battleHoldUntil)
            SetMusic("battle", 0.55f);
        else
            SetMusic("dungeon", 0.8f);
    }

    private void TrackWavePhase(NetworkWaveDirector director)
    {
        int phase = (int)director.Phase;

        if (!wavePhases.TryGetValue(director, out int previous))
        {
            wavePhases[director] = phase;
            return;
        }

        if (previous == phase) return;
        wavePhases[director] = phase;

        if (phase == (int)NetworkWaveDirector.WavePhase.Spawning &&
            (previous == (int)NetworkWaveDirector.WavePhase.Idle ||
             previous == (int)NetworkWaveDirector.WavePhase.Resting ||
             previous == (int)NetworkWaveDirector.WavePhase.Cleared))
        {
            PlaySfx(SfxId.WaveStart, 0.55f);
        }
        else if (phase == (int)NetworkWaveDirector.WavePhase.Resting ||
                 phase == (int)NetworkWaveDirector.WavePhase.Cleared)
        {
            if (previous == (int)NetworkWaveDirector.WavePhase.Fighting ||
                previous == (int)NetworkWaveDirector.WavePhase.Spawning)
                PlaySfx(SfxId.WaveClear, 0.5f);
        }
    }

    private void OnMissionStageChanged(MissionOneFlow.MissionStage previous, MissionOneFlow.MissionStage next)
    {
        if (next == MissionOneFlow.MissionStage.EscapeCountdown)
            StartCountdownLoop();
        else
            StopCountdownLoop();

        if (next == MissionOneFlow.MissionStage.EnteringC)
            PlaySfx(SfxId.DoorTransition, 0.55f);
        else if (next == MissionOneFlow.MissionStage.EscapeRun)
            PlaySfx(SfxId.C4Warning, 0.8f);
        else if (next == MissionOneFlow.MissionStage.EndingTeleport)
        {
            PlaySfx(SfxId.Explosion, 0.9f);
            PlaySfx(SfxId.DoorTransition, 0.55f);
        }
        else if (next == MissionOneFlow.MissionStage.EndingCinematic)
            PlaySfx(SfxId.EndingChime, 0.75f);
    }

    private void StartCountdownLoop()
    {
        if (countdownSource == null) return;

        AudioClip clip = Resources.Load<AudioClip>(CountdownLoopResourcePath);
        if (clip == null) return; // 外部急促滴答缺失时，UpdateCountdownAudio 会退回旧的三次短 beep。

        countdownSource.Stop();
        countdownSource.clip = clip;
        countdownSource.loop = true;
        countdownSource.volume = CurrentSettings.sfxVolume * CountdownLoopVolume;
        countdownSource.Play();
    }

    private void StopCountdownLoop()
    {
        lastCountdownSecond = -1;
        if (countdownSource != null && countdownSource.isPlaying)
            countdownSource.Stop();
    }

    private void UpdateCountdownAudio()
    {
        if (sceneName != "Mission" || missionFlow == null || !missionFlow.IsSpawned ||
            missionFlow.CurrentStage != MissionOneFlow.MissionStage.EscapeCountdown)
        {
            lastCountdownSecond = -1;
            return;
        }

        if (countdownSource != null && countdownSource.isPlaying)
        {
            lastCountdownSecond = -1;
            return;
        }

        int seconds = Mathf.CeilToInt(missionFlow.StageTimer);
        if (seconds > 0 && seconds != lastCountdownSecond)
        {
            lastCountdownSecond = seconds;
            PlaySfx(SfxId.CountdownTick, 0.75f, seconds <= 1 ? 1.16f : 1f);
        }
    }

    // ---------------------------------------------------------------------
    // 音效
    // ---------------------------------------------------------------------

    public void PlaySfx(SfxId id, float volume = 1f, float pitch = 1f, float pan = 0f)
    {
        int index = (int)id;
        if (index < 0 || index >= sfxClips.Length) return;

        AudioClip clip = sfxClips[index];
        if (clip == null) return;

        float now = Time.unscaledTime;
        if (now < nextAllowedSfxTime[index]) return;
        nextAllowedSfxTime[index] = now + 0.02f;

        int voice = FindFreeVoice();
        AudioSource source = sfxSources[voice];
        source.Stop();
        source.clip = clip;
        source.pitch = Mathf.Clamp(pitch, 0.55f, 1.8f);
        source.panStereo = Mathf.Clamp(pan, -1f, 1f);
        sfxVoiceScales[voice] = Mathf.Clamp01(volume);
        source.volume = CurrentSettings.sfxVolume * sfxVoiceScales[voice];
        source.Play();
    }

    private int FindFreeVoice()
    {
        for (int i = 0; i < sfxSources.Length; i++)
        {
            if (!sfxSources[i].isPlaying)
                return i;
        }

        nextSfxVoice = (nextSfxVoice + 1) % VoiceCount;
        return nextSfxVoice;
    }

    private void UpdateSfxVolumes()
    {
        float volume = CurrentSettings.sfxVolume;
        if (countdownSource != null)
            countdownSource.volume = volume * CountdownLoopVolume;
        for (int i = 0; i < sfxSources.Length; i++)
        {
            if (sfxSources[i] != null)
                sfxSources[i].volume = volume * sfxVoiceScales[i];
        }
    }

    private IEnumerator BindButtonsNextFrame()
    {
        yield return null;
        BindSceneButtons();
    }

    private void BindSceneButtons()
    {
        Button[] buttons = FindObjectsByType<Button>(FindObjectsInactive.Include);
        for (int i = 0; i < buttons.Length; i++)
        {
            Button button = buttons[i];
            if (button == null) continue;
            if (!boundButtons.Add(button)) continue;
            button.onClick.AddListener(OnAnyButtonClicked);
        }
    }

    private void OnAnyButtonClicked()
    {
        PlaySfx(SfxId.UiConfirm, 0.6f, Random.Range(0.97f, 1.03f));
    }

    // ---------------------------------------------------------------------
    // Resources 加载 + 程序合成
    // ---------------------------------------------------------------------

    private void LoadSfxClips()
    {
        foreach (SfxId id in System.Enum.GetValues(typeof(SfxId)))
        {
            string path = SfxPath(id);
            if (!string.IsNullOrEmpty(path))
                sfxClips[(int)id] = Resources.Load<AudioClip>(path);
        }

        // 外部音频优先；只有在 Resources 里找不到对应文件时才用程序音频兜底。
        if (sfxClips[(int)SfxId.SniperShot] == null)
            sfxClips[(int)SfxId.SniperShot] = BuildSniperShot();
        if (sfxClips[(int)SfxId.WaveStart] == null)
            sfxClips[(int)SfxId.WaveStart] = BuildWaveStart();
        if (sfxClips[(int)SfxId.WaveClear] == null)
            sfxClips[(int)SfxId.WaveClear] = BuildWaveClear();
        if (sfxClips[(int)SfxId.CountdownTick] == null)
            sfxClips[(int)SfxId.CountdownTick] = BuildCountdownTick();
        if (sfxClips[(int)SfxId.Explosion] == null)
            sfxClips[(int)SfxId.Explosion] = BuildExplosion();
        if (sfxClips[(int)SfxId.EndingChime] == null)
            sfxClips[(int)SfxId.EndingChime] = BuildEndingChime();

        // 只检查真实存在的枚举值，跳过 21 号这种已移除的空号
        foreach (SfxId id in System.Enum.GetValues(typeof(SfxId)))
        {
            if (sfxClips[(int)id] == null)
                Debug.LogWarning("[GameAudio] 缺少音效资源: " + id);
        }
    }

    private static string SfxPath(SfxId id)
    {
        switch (id)
        {
            case SfxId.UiConfirm: return "Audio/Sfx/UI/ui_confirm";
            case SfxId.UiCancel: return "Audio/Sfx/UI/ui_cancel";
            case SfxId.UiMove: return "Audio/Sfx/UI/ui_move";
            case SfxId.SignRead: return "Audio/Sfx/UI/sign_read";
            case SfxId.DialogPage: return "Audio/Sfx/UI/dlg_page";
            case SfxId.DoorTransition: return "Audio/Sfx/UI/door_transition";

            case SfxId.PlayerJump: return "Audio/Sfx/Player/pl_jump";
            case SfxId.PlayerLand: return "Audio/Sfx/Player/pl_land";
            case SfxId.PlayerLandHard: return "Audio/Sfx/Player/pl_land_hard";
            case SfxId.PlayerDash: return "Audio/Sfx/Player/pl_dash";
            case SfxId.PlayerAttack: return "Audio/Sfx/Player/pl_attack";
            case SfxId.PlayerHurt: return "Audio/Sfx/Player/pl_hurt";
            case SfxId.PlayerHurt2: return "Audio/Sfx/Player/pl_hurt_2";
            case SfxId.PlayerHurt3: return "Audio/Sfx/Player/pl_hurt_3";
            case SfxId.PlayerHurt4: return "Audio/Sfx/Player/pl_hurt_4";
            case SfxId.PlayerDeath: return "Audio/Sfx/Player/pl_death";
            case SfxId.PlayerFootstep1: return "Audio/Sfx/Player/pl_footstep_1";
            case SfxId.PlayerFootstep2: return "Audio/Sfx/Player/pl_footstep_2";
            case SfxId.PlayerFootstep3: return "Audio/Sfx/Player/pl_footstep_3";
            case SfxId.SniperShot: return "Audio/Sfx/Player/sniper_shot_01";
            case SfxId.SniperShot2: return "Audio/Sfx/Player/sniper_shot_02";

            case SfxId.EnemyHit: return "Audio/Sfx/Enemies/en_hit";
            case SfxId.EnemyDefeat: return "Audio/Sfx/Enemies/en_defeat";
            case SfxId.EnemyBatFlap: return "Audio/Sfx/Enemies/en_bat_flap";
            case SfxId.EnemySlimeJump: return "Audio/Sfx/Enemies/en_slime_jump";

            case SfxId.CoinPickup: return "Audio/Sfx/Items/coin_get";
            case SfxId.CoinDrop: return "Audio/Sfx/Items/coin_drop";

            case SfxId.SpikeHit: return "Audio/Sfx/Environment/spike_hit";
            case SfxId.TileBreak: return "Audio/Sfx/Environment/tile_break";
            case SfxId.TorchIgnite: return "Audio/Sfx/Environment/torch_ignite";

            case SfxId.WaveStart: return "Audio/Sfx/Cues/wave_start";
            case SfxId.WaveClear: return "Audio/Sfx/Cues/wave_clear";
            case SfxId.Explosion: return "Audio/Sfx/Cues/explosion";
            case SfxId.EndingChime: return "Audio/Sfx/Cues/ending_chime";
            case SfxId.C4Warning: return "Audio/Sfx/Cues/c4_warning_01";
            case SfxId.UpgradeReady: return "Audio/Sfx/Cues/upgrade_ready";
            case SfxId.UpgradeChosen: return "Audio/Sfx/Cues/upgrade_chosen";
            case SfxId.ExperiencePickup1: return "Audio/Sfx/Cues/xp_pickup_01";
            case SfxId.ExperiencePickup2: return "Audio/Sfx/Cues/xp_pickup_02";

            default: return null;
        }
    }

    private static AudioClip MakeClip(string clipName, float seconds, System.Func<float, float> sample)
    {
        int samples = Mathf.Max(1, Mathf.CeilToInt(seconds * SampleRate));
        float[] data = new float[samples];
        float peak = 0.0001f;
        for (int i = 0; i < samples; i++)
        {
            float t = i / (float)SampleRate;
            data[i] = sample(t);
            float abs = Mathf.Abs(data[i]);
            if (abs > peak) peak = abs;
        }

        float scale = 0.92f / peak;
        for (int i = 0; i < samples; i++)
            data[i] *= scale;

        AudioClip clip = AudioClip.Create(clipName, samples, 1, SampleRate, false);
        clip.SetData(data, 0);
        return clip;
    }

    private static float Envelope(float t, float attack, float decay)
    {
        return Mathf.Min(1f, t / Mathf.Max(0.0001f, attack)) * Mathf.Exp(-t * decay);
    }

    private static AudioClip BuildCountdownTick()
    {
        return MakeClip("CountdownTick", 0.13f, t =>
            Mathf.Sin(2f * Mathf.PI * 1320f * t) * Envelope(t, 0.005f, 45f));
    }

    private static AudioClip BuildSniperShot()
    {
        System.Random random = new System.Random(8137);
        return MakeClip("SniperShot", 0.34f, t =>
        {
            float noise = (float)(random.NextDouble() * 2.0 - 1.0);
            float sweep = Mathf.Sin(2f * Mathf.PI * (1450f * t - 1700f * t * t));
            float crack = Mathf.Sin(2f * Mathf.PI * 92f * t) * 0.45f;
            return (noise * Mathf.Exp(-t * 38f) * 0.55f +
                    sweep * Mathf.Exp(-t * 16f) * 0.3f +
                    crack * Mathf.Exp(-t * 11f)) * Mathf.Min(1f, t * 900f);
        });
    }

    private static AudioClip BuildWaveStart()
    {
        return MakeClip("WaveStart", 0.5f, t =>
        {
            float frequency = t < 0.13f ? 392f : (t < 0.26f ? 523.25f : 659.25f);
            float local = t < 0.13f ? t : (t < 0.26f ? t - 0.13f : t - 0.26f);
            return Mathf.Sin(2f * Mathf.PI * frequency * t) *
                   Mathf.Min(1f, local / 0.01f) * Mathf.Exp(-local * 10f);
        });
    }

    private static AudioClip BuildWaveClear()
    {
        float[] notes = { 523.25f, 659.25f, 783.99f, 1046.5f };
        return MakeClip("WaveClear", 0.65f, t =>
        {
            int index = Mathf.Clamp((int)(t / 0.13f), 0, notes.Length - 1);
            float local = t - index * 0.13f;
            float tone = Mathf.Sin(2f * Mathf.PI * notes[index] * t) +
                         0.22f * Mathf.Sin(2f * Mathf.PI * notes[index] * 2f * t);
            return tone * Mathf.Clamp01(local / 0.012f) * Mathf.Exp(-local * 12f);
        });
    }

    private static AudioClip BuildExplosion()
    {
        System.Random random = new System.Random(4411);
        float lowPass = 0f;
        return MakeClip("Explosion", 1.05f, t =>
        {
            float noise = (float)(random.NextDouble() * 2.0 - 1.0);
            lowPass += (noise - lowPass) * 0.06f;
            float rumble = Mathf.Sin(2f * Mathf.PI * (86f * t - 26f * t * t));
            return lowPass * Mathf.Exp(-t * 4.8f) * 1.5f +
                   rumble * Mathf.Exp(-t * 3.8f) * 0.65f +
                   noise * Mathf.Exp(-t * 22f) * 0.3f;
        });
    }

    private static AudioClip BuildEndingChime()
    {
        float[] notes = { 523.25f, 659.25f, 783.99f, 1046.5f };
        float[] starts = { 0f, 0.16f, 0.32f, 0.55f };
        return MakeClip("EndingChime", 1.5f, t =>
        {
            float sum = 0f;
            for (int i = 0; i < notes.Length; i++)
            {
                if (t < starts[i]) continue;
                float local = t - starts[i];
                sum += Mathf.Sin(2f * Mathf.PI * notes[i] * t) *
                       Mathf.Min(1f, local / 0.015f) * Mathf.Exp(-local * 3.6f);
            }
            return sum * 0.35f;
        });
    }
}
