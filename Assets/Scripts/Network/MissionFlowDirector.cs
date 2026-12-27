using System;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// 任务一（A → B → C → 爆炸 → 撤离）的流程骨架，P0 只定状态名与服务器权威接口。
/// P1 才把具体触发/波次/剧情节点接上；现在不把它挂到任何场景，也不假装流程已经完成。
/// </summary>
public enum MissionFlowStage
{
    Idle,
    EnteringA,
    CombatA,
    TravelToB,
    EnteringB,
    CombatB,
    NpcB,
    CombatC1,
    CombatC2,
    BombArmed,
    EscapeC,
    ExplosionB,
    Result,
}

[DisallowMultipleComponent]
public sealed class MissionFlowDirector : MonoBehaviour
{
    public static MissionFlowDirector Instance { get; private set; }

    [Header("P0 仅用于 Inspector 调试；联机状态同步在 P1 接入")]
    [SerializeField] private MissionFlowStage editorStage = MissionFlowStage.Idle;

    public MissionFlowStage Stage { get; private set; } = MissionFlowStage.Idle;
    public event Action<MissionFlowStage, MissionFlowStage> StageChanged;

    private void Awake()
    {
        Instance = this;
        Stage = editorStage;
    }

    private void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
    }

    /// <summary>只有服务器（或未联机的本地流程）可以推进任务状态；以后所有阶段切换都走这里。</summary>
    public bool TrySetStageServer(MissionFlowStage next)
    {
        NetworkManager manager = NetworkManager.Singleton;
        bool authority = manager == null || !manager.IsListening || manager.IsServer;
        if (!authority)
        {
            Debug.LogWarning($"[MissionFlow] 非服务器不能切阶段：{Stage} → {next}");
            return false;
        }

        if (Stage == next)
            return false;

        MissionFlowStage previous = Stage;
        Stage = next;
        StageChanged?.Invoke(previous, next);
        Debug.Log($"[MissionFlow] {previous} → {next}");
        return true;
    }
}
