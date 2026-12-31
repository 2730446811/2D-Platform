using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// 全局声音总管：跨场景常驻，负责 Resources 音频加载、菜单/大厅/任务 BGM、
/// 环境音、音效池，以及把音量实时接到设置页的 Music/Sfx 滑条。
/// 场景里以真实预制体实例存在（Assets/Prefabs/Audio/GameAudio.prefab），
/// 所有 AudioSource 子对象也预先摆在预制体里，由 Inspector 绑定。
/// </summary>
public sealed class GameAudioDirector : MonoBehaviour
{
    public static GameAudioDirector Instance { get; private set; }

    private const int VoiceCount = 12;
    private const string MusicRoot = "Audio/BGM/";
    private const string AmbienceRoot = "Audio/Ambience/";

    private const float MusicBaseGain = 0.5f;
    private const float AmbienceBaseGain = 0.24f;
    private const float CountdownLoopVolume = 0.58f;
    private const float C4RegularLoopVolume = 0.5f;
    private const float C4WarningVolume = 0.9f;
    private const string CountdownLoopResourcePath = "Audio/Sfx/Cues/c4_countdown_fast";
    private const string C4RegularLoopResourcePath = "Audio/Sfx/Cues/c4_tick_regular";

    [Header("音频源（由 GameAudio 预制体预先绑定）")]
    [SerializeField] private AudioSource[] musicSources = new AudioSource[2];
    [SerializeField] private AudioSource ambienceSource;
    [SerializeField] private AudioSource countdownSource;
    [SerializeField] private AudioSource[] sfxSources = new AudioSource[VoiceCount];

    private readonly float[] musicGains = new float[2];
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

    // C4 安放后的倒计时音效序列（提示 01 → 提示 02 → 常规滴答循环 → 急促滴答循环 → 最终爆炸）。
    private float countdownLoopVolume = CountdownLoopVolume;
    private bool countdownLoopIsFast;
    private bool c4EscapeSequenceActive;
    private bool c4WarningTwoPlayed;
    private bool c4RegularLoopStarted;
    private bool c4FastLoopStarted;
    private bool c4TimeoutExplosionPlayed;
    private float c4EscapeElapsed;
    private float c4WarningOneLength = 2.34f;
    private float c4WarningTwoLength = 1.56f;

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
        ResolveSources();
        LoadSfxClips();
        SceneManager.sceneLoaded += HandleSceneLoaded;
        Debug.Log("[GameAudio] 常驻音频总管已就绪。");
    }

    private void Start()
    {
        if (Instance != this) return;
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

    /// <summary>
    /// 读取预制体里预先摆好的 AudioSource；Inspector 引用丢失时按固定子对象名兜底查找，
    /// 绝不在这里新建对象。
    /// </summary>
    private void ResolveSources()
    {
        if (musicSources == null || musicSources.Length != 2)
            musicSources = new AudioSource[2];
        for (int i = 0; i < musicSources.Length; i++)
            if (musicSources[i] == null) musicSources[i] = FindChildSource("Music" + (i + 1));

        if (ambienceSource == null) ambienceSource = FindChildSource("Ambience");
        if (countdownSource == null) countdownSource = FindChildSource("C4CountdownLoop");

        if (sfxSources == null || sfxSources.Length != VoiceCount)
            sfxSources = new AudioSource[VoiceCount];
        for (int i = 0; i < sfxSources.Length; i++)
            if (sfxSources[i] == null) sfxSources[i] = FindChildSource("Sfx" + (i + 1));

        for (int i = 0; i < musicSources.Length; i++)
            ConfigureSource(musicSources[i], true);
        ConfigureSource(ambienceSource, true);
        ConfigureSource(countdownSource, true);
        for (int i = 0; i < sfxSources.Length; i++)
            ConfigureSource(sfxSources[i], false);

        if (musicSources[0] == null || musicSources[1] == null || ambienceSource == null || countdownSource == null)
            Debug.LogError("[GameAudio] GameAudio 预制体缺少 Music1/Music2/Ambience/C4CountdownLoop 音频源子对象。", this);
        for (int i = 0; i < sfxSources.Length; i++)
            if (sfxSources[i] == null)
                Debug.LogError("[GameAudio] GameAudio 预制体缺少 Sfx" + (i + 1) + " 音频源子对象。", this);
    }

    private AudioSource FindChildSource(string childName)
    {
        Transform child = transform.Find(childName);
        return child != null ? child.GetComponent<AudioSource>() : null;
    }

    private static void ConfigureSource(AudioSource source, bool loop)
    {
        if (source == null) return;
        source.playOnAwake = false;
        source.loop = loop;
        source.spatialBlend = 0f;
        source.volume = 0f;
        source.ignoreListenerPause = true;
    }

    private void HandleSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        sceneName = scene.name;
        ResetC4AudioState();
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
        UpdateC4Audio(dt);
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
        if (source == null) return;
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

        if (ambienceSource == null)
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
        {
            // 撤离读秒统一使用急促滴答；如果安放 C4 后最后 11 秒已经在放，就无缝延续而不是重头播。
            if (!countdownLoopIsFast)
                StartCountdownLoop();
        }
        else
        {
            StopCountdownLoop();
        }

        if (next == MissionOneFlow.MissionStage.EnteringC)
            PlaySfx(SfxId.DoorTransition, 0.55f);
        // EscapeRun 的 BombPlanted / C4Warning 由 UpdateC4Audio 在发现阶段切换时统一启动，避免这里和首次扫描重复播放。
        if (next == MissionOneFlow.MissionStage.EndingTeleport)
        {
            PlaySfx(SfxId.Explosion, 0.9f);
            PlaySfx(SfxId.DoorTransition, 0.55f);
        }
        else if (next == MissionOneFlow.MissionStage.EndingCinematic)
            PlaySfx(SfxId.EndingChime, 0.75f);
    }

    private bool StartLoopClip(string resourcePath, bool loop, bool fastLoop, float volume)
    {
        if (countdownSource == null) return false;
        AudioClip clip = Resources.Load<AudioClip>(resourcePath);
        if (clip == null) return false;

        countdownSource.Stop();
        countdownSource.clip = clip;
        countdownSource.loop = loop;
        countdownLoopVolume = volume;
        countdownSource.volume = CurrentSettings.sfxVolume * volume;
        countdownSource.Play();
        countdownLoopIsFast = fastLoop;
        return true;
    }

    private void StartCountdownLoop()
    {
        // 外部急促滴答缺失时返回 false，UpdateCountdownAudio 会退回旧的三次短 beep。
        StartLoopClip(CountdownLoopResourcePath, true, true, CountdownLoopVolume);
    }

    private void StartC4RegularLoop()
    {
        StartLoopClip(C4RegularLoopResourcePath, true, false, C4RegularLoopVolume);
    }

    private void StopCountdownLoop()
    {
        lastCountdownSecond = -1;
        countdownLoopIsFast = false;
        if (countdownSource != null && countdownSource.isPlaying)
            countdownSource.Stop();
    }

    private void ResetC4AudioState()
    {
        StopCountdownLoop();
        c4EscapeSequenceActive = false;
        c4WarningTwoPlayed = false;
        c4RegularLoopStarted = false;
        c4FastLoopStarted = false;
        c4TimeoutExplosionPlayed = false;
        c4EscapeElapsed = 0f;
        countdownLoopVolume = CountdownLoopVolume;
    }

    private void BeginC4EscapeSequence()
    {
        c4EscapeSequenceActive = true;
        c4WarningTwoPlayed = false;
        c4RegularLoopStarted = false;
        c4FastLoopStarted = false;
        c4TimeoutExplosionPlayed = false;
        c4EscapeElapsed = 0f;

        float warningOne = GetSfxLength(SfxId.C4Warning);
        float warningTwo = GetSfxLength(SfxId.C4Warning2);
        c4WarningOneLength = warningOne > 0.05f ? warningOne : 2.34f;
        c4WarningTwoLength = warningTwo > 0.05f ? warningTwo : 1.56f;

        StopCountdownLoop();
        PlaySfx(SfxId.BombPlanted, 0.85f);
        PlaySfx(SfxId.C4Warning, C4WarningVolume);
    }

    /// <summary>
    /// C4 安放后的音频控制器：只读任务阶段和服务器同步的倒计时，不改玩法状态。
    /// 安放瞬间：下包音 + 提示段 01 → 提示段 01 播完接提示段 02 → 接常规滴答 → 剩余时间进入最后 11 秒换急促滴答。
    /// 若倒计时归零：停滴答并播最终爆炸音；全员及时撤离进入 EscapeCountdown：接急促滴答直到 EndingTeleport 的爆炸音。
    /// </summary>
    private void UpdateC4Audio(float dt)
    {
        if (sceneName != "Mission" || missionFlow == null || !missionFlow.IsSpawned)
        {
            if (c4EscapeSequenceActive)
                ResetC4AudioState();
            return;
        }

        MissionOneFlow.MissionStage stage = missionFlow.CurrentStage;
        if (stage == MissionOneFlow.MissionStage.EscapeRun)
        {
            if (!c4EscapeSequenceActive)
                BeginC4EscapeSequence();
            UpdateC4EscapeRunAudio(dt);
            return;
        }

        if (!c4EscapeSequenceActive) return;

        // 离开撤离跑阶段：清掉 C4 序列标记；如果进入撤离读秒，要保证急促滴答已经接上。
        c4EscapeSequenceActive = false;
        c4WarningTwoPlayed = false;
        c4RegularLoopStarted = false;
        c4FastLoopStarted = false;
        if (stage == MissionOneFlow.MissionStage.EscapeCountdown)
        {
            if (!countdownLoopIsFast)
                StartCountdownLoop();
        }
        else if (stage != MissionOneFlow.MissionStage.EndingTeleport)
        {
            StopCountdownLoop();
        }
    }

    private void UpdateC4EscapeRunAudio(float dt)
    {
        c4EscapeElapsed += Mathf.Max(0f, dt);

        if (missionFlow.StageTimer <= 0f)
        {
            // Stage / StageTimer 是两个网络变量，刚进阶段的那一两帧可能先看到 0；给 0.2 秒同步宽限避免误爆炸音。
            if (c4EscapeElapsed < 0.2f) return;
            if (!c4TimeoutExplosionPlayed)
            {
                c4TimeoutExplosionPlayed = true;
                StopCountdownLoop();
                PlaySfx(SfxId.Explosion, 0.95f);
            }
            return;
        }

        if (!c4WarningTwoPlayed && c4EscapeElapsed >= c4WarningOneLength)
        {
            c4WarningTwoPlayed = true;
            PlaySfx(SfxId.C4Warning2, C4WarningVolume);
        }

        if (c4WarningTwoPlayed && !c4RegularLoopStarted &&
            c4EscapeElapsed >= c4WarningOneLength + c4WarningTwoLength)
        {
            c4RegularLoopStarted = true;
            StartC4RegularLoop();
        }

        if (!c4FastLoopStarted && missionFlow.StageTimer <= missionFlow.C4FastTickLeadSeconds)
        {
            c4FastLoopStarted = true;
            StartCountdownLoop();
        }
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

    public float GetSfxLength(SfxId id)
    {
        int index = (int)id;
        if (index < 0 || index >= sfxClips.Length)
            return 0f;
        AudioClip clip = sfxClips[index];
        return clip != null ? Mathf.Max(0f, clip.length) : 0f;
    }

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
        if (voice < 0) return;
        AudioSource source = sfxSources[voice];
        if (source == null) return;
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
        if (sfxSources == null || sfxSources.Length == 0) return -1;

        for (int i = 0; i < sfxSources.Length; i++)
        {
            if (sfxSources[i] != null && !sfxSources[i].isPlaying)
                return i;
        }

        nextSfxVoice = (nextSfxVoice + 1) % sfxSources.Length;
        return nextSfxVoice;
    }

    private void UpdateSfxVolumes()
    {
        float volume = CurrentSettings.sfxVolume;
        if (countdownSource != null)
            countdownSource.volume = volume * countdownLoopVolume;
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
            case SfxId.CountdownTick: return "Audio/Sfx/UI/ui_move";
            case SfxId.Explosion: return "Audio/Sfx/Cues/explosion";
            case SfxId.EndingChime: return "Audio/Sfx/Cues/ending_chime";
            case SfxId.C4Warning: return "Audio/Sfx/Cues/c4_warning_01";
            case SfxId.UpgradeReady: return "Audio/Sfx/Cues/upgrade_ready";
            case SfxId.UpgradeChosen: return "Audio/Sfx/Cues/upgrade_chosen";
            case SfxId.ExperiencePickup1: return "Audio/Sfx/Cues/xp_pickup_01";
            case SfxId.ExperiencePickup2: return "Audio/Sfx/Cues/xp_pickup_02";

            case SfxId.KillStreak1: return "Audio/Sfx/Cues/kill_streak_01";
            case SfxId.KillStreak2: return "Audio/Sfx/Cues/kill_streak_02";
            case SfxId.KillStreak3: return "Audio/Sfx/Cues/kill_streak_03";
            case SfxId.KillStreak4: return "Audio/Sfx/Cues/kill_streak_04";
            case SfxId.KillStreak5: return "Audio/Sfx/Cues/kill_streak_05";
            case SfxId.KillStreak6: return "Audio/Sfx/Cues/kill_streak_06";
            case SfxId.KillHeadshot: return "Audio/Sfx/Cues/kill_headshot";
            case SfxId.KillSuper1: return "Audio/Sfx/Cues/kill_super_01";
            case SfxId.KillSuper2: return "Audio/Sfx/Cues/kill_super_02";
            case SfxId.BombPlanted: return "Audio/Sfx/Cues/bomb_planted";
            case SfxId.C4Warning2: return "Audio/Sfx/Cues/c4_warning_02";

            default: return null;
        }
    }
}