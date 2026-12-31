using System.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

/// <summary>
/// Mission 开场演出的“导演壳”：
/// 1. 开场前把演出 UI 盖成全黑、找到本地玩家与主相机；
/// 2. 关闭主相机与相机跟随，开启独立 IntroCamera，并把本地角色的外观复制给场景替身；
/// 3. 播放 Timeline 资产（时间、曲线、关键帧全在 MissionIntro.playable 里，可在 Timeline 窗口编辑）；
/// 4. Timeline 结束后切回主相机与真实角色，恢复 HUD、输入与相机跟随。
///
/// 演出期间真实玩家（PlayerController / Rigidbody2D / NetworkPlayer）原地不动，
/// 联机时不会同步任何演出位移；每个客户端只驱动自己的本地替身与独立演出相机。
/// </summary>
[DisallowMultipleComponent]
public sealed class MissionIntroController : MonoBehaviour
{
    private const string MissionSceneName = "Mission";

    [Header("Timeline 引用（不要删）")]
    [Tooltip("Mission/IntroSequence 上的 PlayableDirector，playableAsset 指向 MissionIntro.playable。")]
    public PlayableDirector director;

    [Tooltip("Mission/IntroSequence 上的 MissionIntroStage，负责把 Timeline 参数应用到场景 UI/相机/替身。")]
    public MissionIntroStage stage;

    [Header("运行时等待上限")]
    [Min(1f)] public float findPlayerTimeout = 8f;
    [Min(0f)] public float waitGroundedTimeout = 1.5f;

    private bool started;
    private bool finished;
    private bool timelinePlaybackStarted;

    private PlayerController localPlayer;
    private Camera mainCamera;
    private CameraFollow cameraFollow;
    private bool followWasEnabled;
    private bool mainCameraDisabledByIntro;
    private bool introCameraActivated;

    private SpriteRenderer playerRenderer;
    private PlayerHealth localPlayerHealth;
    private bool playerRendererWasEnabled;
    private ShadowCaster2D[] playerShadows;
    private bool[] playerShadowWasEnabled;

    private void Awake()
    {
        if (!enabled || !HasRequiredRefs())
        {
            FailOpen();
            return;
        }

        // 第一帧渲染前先盖黑，避免闪一帧正常画面。
        stage.PrepareOverlayFirstFrame();
    }

    private void Start()
    {
        if (finished || !enabled) return;
        started = true;
        StartCoroutine(BeginRoutine());
    }

    private bool HasRequiredRefs()
    {
        return director != null && director.playableAsset != null &&
               stage != null && stage.HasRequiredRefs();
    }

    private IEnumerator BeginRoutine()
    {
        // 等本地玩家就位（联机是 Owner 的 NetworkPlayer；离线/直接 Play Mission 是场景里的 Player）。
        PlayerController player = null;
        float findDeadline = Time.unscaledTime + Mathf.Max(1f, findPlayerTimeout);
        while (Time.unscaledTime < findDeadline)
        {
            player = FindLocalPlayer();
            if (player != null && player.gameObject.activeInHierarchy) break;
            yield return null;
        }

        if (player == null)
        {
            FailOpen("等待本地玩家超时");
            yield break;
        }

        // 多等一帧，让 NetworkPlayer 完成出生点摆放、相机绑定以及 CameraFollow.Start 的像素对齐。
        yield return null;

        float groundDeadline = Time.unscaledTime + Mathf.Max(0f, waitGroundedTimeout);
        while (!player.IsGrounded && Time.unscaledTime < groundDeadline)
            yield return null;

        localPlayer = player;
        ResolveMainCamera();
        if (mainCamera == null || !mainCamera.orthographic)
        {
            FailOpen("找不到可用的正交主相机");
            yield break;
        }

        if (stage.IntroCamera == null)
        {
            FailOpen("缺少独立演出相机 IntroCamera");
            yield break;
        }

        // 让相机跟随先对准本地玩家，再记录正常镜头位置/视野，作为演出镜头和结束切换的基准。
        if (cameraFollow != null)
        {
            followWasEnabled = cameraFollow.enabled;
            cameraFollow.SetTarget(player.transform, true);
            cameraFollow.enabled = false;
        }

        float normalOrthoSize = mainCamera.orthographicSize;
        Vector3 cameraPosition = mainCamera.transform.position;
        Quaternion cameraRotation = mainCamera.transform.rotation;

        // 隐藏真实玩家的外观与影子，但不动它的 Transform / Rigidbody2D / 网络状态。
        // PlayerHealth 的 LateUpdate 会在受击/复活时重新打开 SpriteRenderer，所以优先交给它托管可见性。
        playerRenderer = player.GetComponent<SpriteRenderer>();
        localPlayerHealth = player.GetComponent<PlayerHealth>();
        if (playerRenderer != null)
            playerRendererWasEnabled = playerRenderer.enabled;
        if (localPlayerHealth != null)
            localPlayerHealth.SetVisualHiddenByIntro(true);
        else if (playerRenderer != null)
            playerRenderer.enabled = false;
        CaptureAndHideShadows(player);

        // 开启独立演出相机，位置/朝向与主相机对准玩家后的画面一致，仅视野按开场倍数收紧。
        Camera introCamera = stage.IntroCamera;
        introCamera.transform.SetPositionAndRotation(cameraPosition, cameraRotation);
        introCamera.gameObject.SetActive(true);
        introCamera.enabled = true;
        introCameraActivated = true;
        mainCamera.enabled = false;
        mainCameraDisabledByIntro = true;

        // 配置舞台：视野基准、出生点与替身起点。
        stage.ConfigureRuntime(introCamera, normalOrthoSize, player.transform.position);

        // 启动角色替身并复制本地玩家的外观与 Animator 控制器。
        Animator playerAnimator = player.GetComponent<Animator>();
        RuntimeAnimatorController controller = playerAnimator != null ? playerAnimator.runtimeAnimatorController : null;
        stage.Actor.gameObject.SetActive(true);
        stage.Actor.Prepare(playerRenderer, controller);
        stage.ApplyNow();

        player.InputLocked = true;

        // 播放 Timeline。时间按 unscaled 走，不会受设置面板暂停 timeScale 的影响。
        director.timeUpdateMode = DirectorUpdateMode.UnscaledGameTime;
        // 只用一次的开场演出：播到末尾就停止（不要用 Hold，否则会一直停在末尾状态，既不算播完也不触发收尾）。
        director.extrapolationMode = DirectorWrapMode.None;
        director.time = 0d;
        director.Evaluate();
        director.stopped += HandleDirectorStopped;
        timelinePlaybackStarted = true;
        director.Play();

        Debug.Log($"[MissionIntro] Timeline 开始：资源={director.playableAsset.name}，时长={director.duration:0.00}s，" +
                  $"开场放大={Mathf.Max(1f, stage.introZoomFactor):0.00} 倍，出生点 x={player.transform.position.x:0.00}。", this);

        double timeout = director.duration > 0d ? director.duration + 5d : 5d;
        double deadline = Time.unscaledTimeAsDouble + timeout;
        while (!finished && Time.unscaledTimeAsDouble < deadline)
        {
            // 不把收尾完全押在 stopped 事件上：直接看 PlayableDirector 是否已经停止或走到时长终点。
            if (director.state != PlayState.Playing || director.time >= director.duration - 0.0001d)
            {
                FinishIntro("Timeline 播放结束");
                break;
            }
            yield return null;
        }

        if (!finished)
        {
            director.Stop();
            FinishIntro("Timeline 等待超时，已强制收尾");
        }
    }

    private void ResolveMainCamera()
    {
        cameraFollow = FindAnyObjectByType<CameraFollow>();
        mainCamera = cameraFollow != null ? cameraFollow.GetComponent<Camera>() : null;
        if (mainCamera == null)
        {
            Camera found = Camera.main;
            if (found != null) mainCamera = found;
        }
        if (cameraFollow == null && mainCamera != null)
            cameraFollow = mainCamera.GetComponent<CameraFollow>();
    }

    private void CaptureAndHideShadows(PlayerController player)
    {
        playerShadows = player.GetComponentsInChildren<ShadowCaster2D>(true);
        if (playerShadows == null || playerShadows.Length == 0)
        {
            playerShadows = null;
            playerShadowWasEnabled = null;
            return;
        }

        playerShadowWasEnabled = new bool[playerShadows.Length];
        for (int i = 0; i < playerShadows.Length; i++)
        {
            if (playerShadows[i] == null) continue;
            playerShadowWasEnabled[i] = playerShadows[i].enabled;
            playerShadows[i].enabled = false;
        }
    }

    private void HandleDirectorStopped(PlayableDirector _)
    {
        FinishIntro("Timeline 播放结束");
    }

    private void Update()
    {
        // 兜底：如果 director 在外部被 Stop/换资源，保证不会把 HUD 和黑幕留在演出状态。
        // 必须等 BeginRoutine 真正调用 Play 之后再检查，否则开场等待玩家、搭建舞台期间会被误判为“已停止”。
        if (!started || finished || !timelinePlaybackStarted) return;
        if (director == null || director.playableAsset == null || director.state != PlayState.Playing)
        {
            string reason = director != null && director.playableAsset != null &&
                            director.time >= director.duration - 0.001d
                ? "Timeline 播放结束"
                : "Timeline 已停止";
            FinishIntro(reason);
        }
    }

    private void FinishIntro(string reason)
    {
        if (finished) return;
        finished = true;
        if (director != null) director.stopped -= HandleDirectorStopped;

        RestoreSceneState();
        Debug.Log("[MissionIntro] 结束：演出完成，已切回主相机并恢复 HUD/真实角色/操控。（" + reason + "）", this);
    }

    /// <summary>恢复到正常游玩表现。可重复调用；失败兜底也走这里。</summary>
    private void RestoreSceneState()
    {
        if (stage != null)
        {
            // 先用替身镜头、演出 UI 的最终状态对齐，再切回主相机，避免切换瞬间跳一下。
            stage.ApplySettled();
            if (stage.Actor != null)
                stage.Actor.gameObject.SetActive(false);
        }

        if (mainCameraDisabledByIntro && mainCamera != null)
            mainCamera.enabled = true;
        mainCameraDisabledByIntro = false;

        if (introCameraActivated && stage != null && stage.IntroCamera != null)
        {
            stage.IntroCamera.enabled = false;
            stage.IntroCamera.gameObject.SetActive(false);
        }
        introCameraActivated = false;

        if (localPlayerHealth != null)
        {
            localPlayerHealth.SetVisualHiddenByIntro(false);
            if (playerRenderer != null && playerRendererWasEnabled)
                playerRenderer.enabled = true;
            localPlayerHealth = null;
        }
        else if (playerRenderer != null)
        {
            playerRenderer.enabled = playerRendererWasEnabled;
        }
        playerRenderer = null;

        if (playerShadows != null && playerShadowWasEnabled != null)
        {
            for (int i = 0; i < playerShadows.Length && i < playerShadowWasEnabled.Length; i++)
            {
                if (playerShadows[i] != null)
                    playerShadows[i].enabled = playerShadowWasEnabled[i];
            }
        }
        playerShadows = null;
        playerShadowWasEnabled = null;

        if (localPlayer != null)
        {
            // 开场演出会与读档/传送的临时输入锁重叠：对方会先释放自己的锁，如果这里回写演出前捕获到的 true，
            // 就会在演出结束后把本就该恢复操控的玩家再次锁住（读档到 B 区时尤其明显）。这里只释放开场自己的锁。
            localPlayer.InputLocked = false;
            if (cameraFollow != null)
            {
                cameraFollow.SetTarget(localPlayer.transform, true);
                cameraFollow.enabled = followWasEnabled;
            }
        }
        else if (cameraFollow != null)
        {
            cameraFollow.enabled = followWasEnabled;
        }
    }

    private void FailOpen(string reason = null)
    {
        if (!string.IsNullOrEmpty(reason))
            Debug.LogError("[MissionIntro] " + reason + "，已跳过开场并直接恢复常规画面。", this);
        else if (enabled)
            Debug.LogError("[MissionIntro] 缺少必要引用（PlayableDirector / Timeline 资源 / MissionIntroStage / 场景 UI / 独立演出相机 / 角色替身），已跳过开场并直接恢复常规画面。", this);

        if (stage != null) stage.ApplySettled();
        RestoreSceneState();
        enabled = false;
    }

    private void OnDestroy()
    {
        // 场景被提前卸载时不会走到收尾；至少不要把 HUD 留在透明状态。
        if (!finished && stage != null && stage.hudCanvasGroup != null &&
            SceneManager.GetActiveScene().name == MissionSceneName)
        {
            stage.hudCanvasGroup.alpha = 1f;
        }
    }

    /// <summary>
    /// 只找“本机自己的角色”：联机 Owner 的 NetworkPlayer；离线/直接 Play Mission 时找没挂 NetworkPlayer 的场景 Player。
    /// 远端玩家不是本地主人，不能拿来做入场演出。
    /// </summary>
    private static PlayerController FindLocalPlayer()
    {
        NetworkManager manager = NetworkManager.Singleton;
        if (manager != null && manager.IsListening && manager.LocalClient != null &&
            manager.LocalClient.PlayerObject != null)
        {
            NetworkPlayer local = manager.LocalClient.PlayerObject.GetComponent<NetworkPlayer>();
            if (local != null && local.IsOwner)
            {
                PlayerController ownerController = local.GetComponent<PlayerController>();
                if (ownerController != null && ownerController.enabled) return ownerController;
            }
        }

        NetworkPlayer[] networkPlayers = FindObjectsByType<NetworkPlayer>(FindObjectsInactive.Exclude);
        for (int i = 0; i < networkPlayers.Length; i++)
        {
            NetworkPlayer candidate = networkPlayers[i];
            if (candidate == null || !candidate.IsOwner || !candidate.IsSpawned) continue;
            PlayerController candidateController = candidate.GetComponent<PlayerController>();
            if (candidateController != null && candidateController.enabled) return candidateController;
        }

        PlayerController[] offlinePlayers = FindObjectsByType<PlayerController>(FindObjectsInactive.Exclude);
        for (int i = 0; i < offlinePlayers.Length; i++)
        {
            PlayerController candidate = offlinePlayers[i];
            if (candidate == null || !candidate.enabled || !candidate.gameObject.activeInHierarchy) continue;
            if (candidate.GetComponent<NetworkPlayer>() != null) continue;
            return candidate;
        }

        return null;
    }
}