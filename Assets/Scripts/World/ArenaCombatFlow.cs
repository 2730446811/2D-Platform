using UnityEngine;

/// <summary>
/// A 区战斗的本地表现控制：
/// 开战时把镜头限制在竞技场范围并关闭出口门；四小波全部清空后恢复 A 区镜头并打开出口门。
/// 只读取服务器同步的 NetworkWaveDirector 状态，不改波次判定，也不在这里绘制提示。
/// 玩家看到的 A 区提示统一由 MissionOneFlow 驱动场景里的 HintPanel / HintText。
/// </summary>
[DisallowMultipleComponent]
public sealed class ArenaCombatFlow : MonoBehaviour
{
    [Header("引用（A 区战斗范围与出口门）")]
    [Tooltip("A 区波次源，读取 IsSequenceActive / IsCleared。")]
    public NetworkWaveDirector waveDirector;

    [Tooltip("主相机的跟随组件，用于战斗开始/结束时切换镜头边界。")]
    public CameraFollow cameraFollow;

    [Tooltip("战斗镜头范围：开战后镜头限制在这个矩形内。")]
    public BoundsBox combatCameraBounds;

    [Tooltip("A 区常规镜头范围：清场后恢复。")]
    public BoundsBox areaCameraBounds;

    [Tooltip("A 区出口的实体阻挡门（A_ClearGate 上的 BoxCollider2D）。清场前启用，清场后关闭。")]
    public BoxCollider2D exitGate;

    private bool combatBoundsApplied;
    private bool warnedMissingSetup;

    private void Awake()
    {
        if (waveDirector == null) waveDirector = GetComponent<NetworkWaveDirector>();
        if (cameraFollow == null) cameraFollow = FindAnyObjectByType<CameraFollow>();
    }

    private void Update()
    {
        if (waveDirector == null) return;

        // 离线直接进入 Mission 时波次源不会 Spawn；不拦截路线，也不切战斗镜头。
        if (!waveDirector.IsSpawned)
        {
            if (combatBoundsApplied) ApplyCameraBounds(false);
            SetGateBlocked(false);
            return;
        }

        bool inCombat = waveDirector.IsSequenceActive;
        if (inCombat != combatBoundsApplied)
            ApplyCameraBounds(inCombat);

        // 开战前、四小波进行中以及波次间隔都挡门；最后一波清空后放行。
        SetGateBlocked(!waveDirector.IsCleared);
    }

    private void ApplyCameraBounds(bool combat)
    {
        BoundsBox chosen = combat ? combatCameraBounds : areaCameraBounds;
        if (cameraFollow == null || chosen == null)
        {
            if (!warnedMissingSetup)
            {
                warnedMissingSetup = true;
                Debug.LogWarning("[ArenaCombatFlow] 相机或相机范围框缺失，A 区镜头限制没有生效。", this);
            }
            return;
        }

        cameraFollow.useBounds = true;
        cameraFollow.SetBoundsFromBox(chosen);
        cameraFollow.SnapToTarget();
        combatBoundsApplied = combat;
    }

    private void SetGateBlocked(bool blocked)
    {
        if (exitGate == null) return;
        if (exitGate.enabled != blocked)
            exitGate.enabled = blocked;
    }
}