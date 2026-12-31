using UnityEngine;

/// <summary>
/// 波次战斗区域的本地表现控制（A / B / C1 / C2 共用）：
/// 开战时把镜头限制在该区域的战斗镜头范围、启用玩家移动范围墙；四小波全部清空后恢复区域镜头并解除范围墙。
/// 只读取服务器同步的 NetworkWaveDirector 状态，不改波次判定，也不在这里绘制提示。
/// 场景里用真实 BoundsBox 与 BoxCollider2D 表达镜头/移动范围，方便在 Inspector 手调。
/// </summary>
[DisallowMultipleComponent]
public sealed class ArenaCombatFlow : MonoBehaviour
{
    [Header("引用（波次、镜头、战斗范围与出口门）")]
    [Tooltip("本区域波次源，读取 IsSpawned / IsSequenceActive / IsCleared。")]
    public NetworkWaveDirector waveDirector;

    [Tooltip("主相机的跟随组件，用于战斗开始/结束时切换镜头边界。")]
    public CameraFollow cameraFollow;

    [Tooltip("战斗镜头范围：开战后镜头限制在这个矩形内。")]
    public BoundsBox combatCameraBounds;

    [Tooltip("区域常规镜头范围：清场后恢复。")]
    public BoundsBox areaCameraBounds;

    [Tooltip("可选：区域出口实体阻挡门（例如 A_ClearGate 上的 BoxCollider2D）。未清场时启用，清场后关闭。")]
    public BoxCollider2D exitGate;

    [Tooltip("可选：战斗移动范围墙根对象（下面放玩家专属层的 BoxCollider2D）。战斗中启用，清场后失活；天空/边界高度可直接在子物体上调。")]
    public GameObject combatWallsRoot;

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
            SetCombatWalls(false);
            SetGateBlocked(false);
            return;
        }

        bool inCombat = waveDirector.IsSequenceActive;
        if (inCombat != combatBoundsApplied)
            ApplyCameraBounds(inCombat);

        SetCombatWalls(inCombat);

        // 开战前、四小波进行中以及波次间隔都挡门；最后一波清空后放行。
        // 没有配置出口门的区域（B / C1 / C2）由 combatWallsRoot 承担战斗期的移动范围限制。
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
                Debug.LogWarning("[ArenaCombatFlow] 相机或相机范围框缺失，战斗镜头限制没有生效。", this);
            }
            return;
        }

        cameraFollow.useBounds = true;
        cameraFollow.SetBoundsFromBox(chosen);
        cameraFollow.SnapToTarget();
        combatBoundsApplied = combat;
    }

    private void SetCombatWalls(bool blocked)
    {
        if (combatWallsRoot == null) return;
        if (combatWallsRoot.activeSelf != blocked)
            combatWallsRoot.SetActive(blocked);
    }

    private void SetGateBlocked(bool blocked)
    {
        if (exitGate == null) return;
        if (exitGate.enabled != blocked)
            exitGate.enabled = blocked;
    }
}
