using Unity.Netcode;
using UnityEngine;

/// <summary>
/// A 区战斗的本地表现：开战时把镜头限制在竞技场范围，清场后恢复 A 区镜头并打开出口门。
/// 只读取服务器同步的 NetworkWaveDirector 状态，不改玩法判定，也不向服务器发消息。
/// </summary>
[DisallowMultipleComponent]
public sealed class ArenaCombatFlow : MonoBehaviour
{
    [Header("引用（由一次性设置脚本填写）")]
    public NetworkWaveDirector waveDirector;
    public CameraFollow cameraFollow;
    public BoundsBox combatCameraBounds;
    public BoundsBox areaCameraBounds;
    public BoxCollider2D exitGate;

    [Header("清场提示（OnGUI 占位，之后换正式 UI）")]
    public string clearedPrompt = "A 区已清空 —— 向右前进 →";
    public string blockedPrompt = "A 区尚未清空，先清理全部敌人";
    [Tooltip("本地玩家超过这个 x 才提示门还没开")]
    public float blockedPromptMinX = 72f;
    [Tooltip("本地玩家超过这个 x 后不再显示 A 区提示（进入 B 区后会自动隐藏）")]
    public float areaPromptMaxX = 100f;

    private bool combatBoundsApplied;
    private bool warnedMissingSetup;
    private GUIStyle promptStyle;

    private void Awake()
    {
        if (waveDirector == null) waveDirector = GetComponent<NetworkWaveDirector>();
        if (cameraFollow == null) cameraFollow = FindAnyObjectByType<CameraFollow>();
    }

    private void Update()
    {
        if (waveDirector == null) return;

        // 离线进入 Mission 时波次对象不会 Spawn；此时不要用战斗门挡住单机路线。
        if (!waveDirector.IsSpawned)
        {
            if (combatBoundsApplied) ApplyCameraBounds(false);
            SetGateBlocked(false);
            return;
        }

        bool inCombat = waveDirector.IsSequenceActive;
        if (inCombat != combatBoundsApplied)
            ApplyCameraBounds(inCombat);

        // 开战前、战斗中、波次间隔都关着；最后一波清完才放行。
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

    private bool TryGetLocalPlayerPosition(out Vector3 position)
    {
        NetworkManager manager = NetworkManager.Singleton;
        if (manager != null && manager.IsListening &&
            manager.LocalClient != null && manager.LocalClient.PlayerObject != null)
        {
            position = manager.LocalClient.PlayerObject.transform.position;
            return true;
        }

        if (cameraFollow != null && cameraFollow.target != null)
        {
            position = cameraFollow.target.position;
            return true;
        }

        position = default;
        return false;
    }

    // OnGUI 只作测试期占位；正式界面仍按计划换成 Canvas 上的 TextMeshPro 提示。
    private void OnGUI()
    {
        if (waveDirector == null || !waveDirector.IsSpawned) return;
        if (!TryGetLocalPlayerPosition(out Vector3 localPosition)) return;
        if (localPosition.x > areaPromptMaxX) return;

        bool cleared = waveDirector.IsCleared;
        bool blocked = !cleared && localPosition.x >= blockedPromptMinX;
        if (!cleared && !blocked) return;

        if (promptStyle == null)
        {
            promptStyle = new GUIStyle(GUI.skin.box)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 28,
                fontStyle = FontStyle.Bold,
                wordWrap = false,
            };
            promptStyle.normal.textColor = new Color(1f, 0.94f, 0.68f, 1f);
        }

        Rect rect = new Rect((Screen.width - 760f) * 0.5f, 72f, 760f, 68f);
        GUI.Box(rect, cleared ? clearedPrompt : blockedPrompt, promptStyle);
    }
}
