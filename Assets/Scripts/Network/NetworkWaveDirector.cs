using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// 服务器权威的波次源。P1 只负责“3 波敌人怎么出现、何时算清完”。
/// 不修改相机、不生成 UI、不决定任务奖励；这些由后续接线和 HUD 订阅本组件公开的状态。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(NetworkObject))]
public sealed class NetworkWaveDirector : NetworkBehaviour
{
    public enum WavePhase
    {
        Idle = 0,
        Spawning = 1,
        Fighting = 2,
        Resting = 3,
        Cleared = 4,
        Stopped = 5,
    }

    [Serializable]
    public sealed class EnemySpawnGroup
    {
        public Enemy prefab;
        [Min(1)] public int count = 1;
    }

    [Serializable]
    public sealed class WaveDefinition
    {
        public string label = "";
        public EnemySpawnGroup[] groups = Array.Empty<EnemySpawnGroup>();
    }

    [Header("A 区波次配置（服务器读取；每波至少一组有效敌人）")]
    [SerializeField] private WaveDefinition[] waves = Array.Empty<WaveDefinition>();
    [SerializeField] private Transform[] spawnPoints = Array.Empty<Transform>();

    [Header("范围生成（优先于固定出生点）")]
    [Tooltip("随机选这里的 x，再向下找地面。留空则自动用同一物体 ArenaCombatFlow 的战斗镜头范围框。")]
    [SerializeField] private BoundsBox spawnArea;
    [Tooltip("出生范围四边向内缩进，避免贴着边界刷怪")]
    [Min(0f)]
    [SerializeField] private float spawnAreaPadding = 1.5f;
    [Tooltip("向下探测地面用的层；默认 Ground(3)")]
    [SerializeField] private LayerMask spawnGroundMask = 1 << 3;
    [Min(1)]
    [SerializeField] private int spawnAreaAttempts = 24;
    [Min(0f)]
    [SerializeField] private float spawnGroundOffset = 0.05f;
    [SerializeField] private bool useAreaSpawn = true;

    [Header("战斗范围约束（服务器）")]
    [Tooltip("新生成的怪被限制在这个矩形内，不会跑出镜头。留空同样自动用 ArenaCombatFlow 的战斗镜头范围框。")]
    [SerializeField] private BoundsBox containmentArea;
    [SerializeField] private bool constrainEnemiesToContainment = true;

    [Header("触发（可选）")]
    [Tooltip("服务器发现任意存活玩家与该 Collider2D 重叠时自动开始；不填则只能由代码调用 TryBeginSequenceServer。")]
    [SerializeField] private Collider2D startTrigger;
    [SerializeField] private bool startAutomaticallyOnPlayerEnter = true;

    [Header("节奏与上限（全部可调）")]
    [Min(0.05f)]
    [SerializeField] private float spawnInterval = 0.25f;
    [Min(0f)]
    [SerializeField] private float startDelay = 0.5f;
    [Min(0f)]
    [SerializeField] private float betweenWaveDelay = 2.5f;
    [Range(1, 16)]
    [SerializeField] private int maxAliveEnemies = 12;

    [Header("持续波次（任务一 B 区 / C 区洞穴用）")]
    [Tooltip("开启后不会进入 Cleared；存活数低于上限时自动补下一批，只能由 StopAndClearServer 结束。")]
    [SerializeField] private bool loopForever;
    [Min(0f)]
    [SerializeField] private float loopRefillDelay = 0.2f;
    [Tooltip("生成后立刻锁定最近的存活玩家；适合开局就索敌的洞穴怪。")]
    [SerializeField] private bool aggroOnSpawn;
    [Tooltip("大于 0 时只对蝙蝠生效：覆盖追击速度，并忽略视野/追击半径/丢失与放弃判定，持续追最近的存活玩家。")]
    [Min(0f)]
    [SerializeField] private float relentlessBatChaseSpeed;
    [Tooltip("默认开启：本波次生成的所有敌人永久强行锁定最近的存活玩家，不受视野、距离、遮挡、脱战和放弃判定影响。关闭后才回到普通索敌与上面的“生成后立刻锁定”规则。")]
    [SerializeField] private bool forceGlobalAggro = true;

    private readonly NetworkVariable<int> phase = new NetworkVariable<int>(
        (int)WavePhase.Idle, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
    private readonly NetworkVariable<int> currentWaveIndex = new NetworkVariable<int>(
        -1, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
    private readonly NetworkVariable<int> aliveEnemyCount = new NetworkVariable<int>(
        0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
    private readonly NetworkVariable<int> pendingSpawnCount = new NetworkVariable<int>(
        0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

    private readonly Queue<Enemy> spawnQueue = new Queue<Enemy>();
    private readonly HashSet<Enemy> trackedAlive = new HashSet<Enemy>();
    private int nextSpawnPointIndex;
    private float nextSpawnTime;
    private float nextWaveStartTime;
    private float nextLoopRefillTime;
    private bool invalidConfigurationLogged;
    private bool warnedSpawnAreaFallback;

    /// <summary>服务器：一波开始、清完或全部清完时触发。</summary>
    public event Action<int> WaveStarted;
    public event Action<int> WaveCleared;
    public event Action SequenceCleared;

    /// <summary>客户端与服务器都会收到（NetworkVariable 变化）。HUD 可订阅它后读下面属性。</summary>
    public event Action StateChanged;

    public WavePhase Phase => (WavePhase)phase.Value;
    public int WaveCount => waves != null ? waves.Length : 0;
    public int CurrentWaveIndex => currentWaveIndex.Value;
    public int CurrentWaveNumber => currentWaveIndex.Value >= 0 ? currentWaveIndex.Value + 1 : 0;
    public int AliveEnemyCount => aliveEnemyCount.Value;
    public int PendingSpawnCount => pendingSpawnCount.Value;
    public int RemainingEnemyCount => Mathf.Max(0, aliveEnemyCount.Value) + Mathf.Max(0, pendingSpawnCount.Value);
    public bool IsSequenceActive => Phase == WavePhase.Spawning || Phase == WavePhase.Fighting || Phase == WavePhase.Resting;
    public bool IsCleared => Phase == WavePhase.Cleared;
    public bool LoopsForever => loopForever;

    public string CurrentWaveLabel
    {
        get
        {
            int index = currentWaveIndex.Value;
            if (waves == null || index < 0 || index >= waves.Length || waves[index] == null)
                return "";
            return waves[index].label ?? "";
        }
    }

    private void Reset()
    {
        // 新拖入组件时的编辑器占位：3 波、合计 12 只；敌人预制体仍需手动拖。
        waves = new[]
        {
            new WaveDefinition
            {
                label = "第 1 波",
                groups = new[] { new EnemySpawnGroup { count = 3 } },
            },
            new WaveDefinition
            {
                label = "第 2 波",
                groups = new[] { new EnemySpawnGroup { count = 4 } },
            },
            new WaveDefinition
            {
                label = "第 3 波",
                groups = new[] { new EnemySpawnGroup { count = 5 } },
            },
        };
    }

    public override void OnNetworkSpawn()
    {
        base.OnNetworkSpawn();
        if (IsServer)
            Enemy.AnyEnemyDied += HandleAnyEnemyDied;

        phase.OnValueChanged += HandleNetworkStateChanged;
        currentWaveIndex.OnValueChanged += HandleNetworkStateChanged;
        aliveEnemyCount.OnValueChanged += HandleNetworkStateChanged;
        pendingSpawnCount.OnValueChanged += HandleNetworkStateChanged;
    }

    public override void OnNetworkDespawn()
    {
        if (IsServer)
            Enemy.AnyEnemyDied -= HandleAnyEnemyDied;

        phase.OnValueChanged -= HandleNetworkStateChanged;
        currentWaveIndex.OnValueChanged -= HandleNetworkStateChanged;
        aliveEnemyCount.OnValueChanged -= HandleNetworkStateChanged;
        pendingSpawnCount.OnValueChanged -= HandleNetworkStateChanged;

        trackedAlive.Clear();
        spawnQueue.Clear();
        base.OnNetworkDespawn();
    }

    private void HandleNetworkStateChanged(int previous, int current)
    {
        StateChanged?.Invoke();
    }

    /// <summary>
    /// 服务器开始整段波次。有 startTrigger 时可自动调用；也可由任务/剧情脚本显式调用。
    /// 客户端调用无效，客户端只能读状态或监听 StateChanged。
    /// </summary>
    public bool TryBeginSequenceServer()
    {
        if (!IsSpawned || !IsServer) return false;
        if (Phase != WavePhase.Idle) return false;

        if (!ValidateConfiguration(out string error))
        {
            if (!invalidConfigurationLogged)
            {
                invalidConfigurationLogged = true;
                Debug.LogError($"[Wave] 波次配置不可用：{error}", this);
            }
            return false;
        }

        invalidConfigurationLogged = false;
        warnedSpawnAreaFallback = false;
        trackedAlive.Clear();
        spawnQueue.Clear();
        nextSpawnPointIndex = 0;
        aliveEnemyCount.Value = 0;
        pendingSpawnCount.Value = 0;

        if (MissionFlowDirector.Instance != null)
            MissionFlowDirector.Instance.TrySetStageServer(MissionFlowStage.CombatA);

        StartWaveServer(0);
        return true;
    }

    private void Update()
    {
        if (!IsSpawned || !IsServer) return;

        switch (Phase)
        {
            case WavePhase.Idle:
                TryAutoStartServer();
                break;
            case WavePhase.Spawning:
                UpdateSpawningServer();
                break;
            case WavePhase.Fighting:
                UpdateFightingServer();
                break;
            case WavePhase.Resting:
                if (Time.time >= nextWaveStartTime)
                    StartWaveServer(CurrentWaveIndex + 1);
                break;
            case WavePhase.Stopped:
                break;
        }
    }

    private void TryAutoStartServer()
    {
        if (!startAutomaticallyOnPlayerEnter || startTrigger == null) return;

        NetworkManager manager = NetworkManager.Singleton;
        if (manager == null) return;
        foreach (NetworkClient client in manager.ConnectedClientsList)
        {
            NetworkObject playerObject = client != null ? client.PlayerObject : null;
            NetworkPlayer player = playerObject != null ? playerObject.GetComponent<NetworkPlayer>() : null;
            if (player == null || !player.IsAliveForTargeting) continue;
            if (startTrigger.OverlapPoint(player.transform.position))
            {
                TryBeginSequenceServer();
                return;
            }
        }
    }

    private void StartWaveServer(int waveIndex)
    {
        if (waveIndex < 0 || waveIndex >= WaveCount) return;

        WaveDefinition wave = waves[waveIndex];
        trackedAlive.Clear();
        if (wave != null && wave.groups != null)
        {
            EnqueueWaveServer(waveIndex);
        }

        currentWaveIndex.Value = waveIndex;
        aliveEnemyCount.Value = 0;
        pendingSpawnCount.Value = spawnQueue.Count;
        phase.Value = (int)WavePhase.Spawning;
        nextSpawnTime = Time.time + (waveIndex == 0 ? Mathf.Max(0f, startDelay) : Mathf.Max(0.05f, spawnInterval));

        WaveStarted?.Invoke(waveIndex);
        Debug.Log($"[Wave] wave {waveIndex + 1}/{WaveCount} started, queued={spawnQueue.Count}.", this);
    }

    private void UpdateSpawningServer()
    {
        if (spawnQueue.Count <= 0)
        {
            phase.Value = (int)WavePhase.Fighting;
            return;
        }

        if (Time.time < nextSpawnTime) return;
        if (trackedAlive.Count >= Mathf.Max(1, maxAliveEnemies)) return;

        Enemy prefab = spawnQueue.Dequeue();
        pendingSpawnCount.Value = spawnQueue.Count;
        Transform spawnPoint = GetNextSpawnPoint();
        if (prefab == null || !TryGetSpawnPosition(prefab, spawnPoint, out Vector3 spawnPosition, out Quaternion spawnRotation))
        {
            Debug.LogError("[Wave] 服务器跳过一次无效的敌人生成。", this);
        }
        else
        {
            GameObject spawned = Instantiate(prefab.gameObject, spawnPosition, spawnRotation);
            NetworkObject networkObject = spawned.GetComponent<NetworkObject>();
            Enemy enemy = spawned.GetComponent<Enemy>();
            if (networkObject == null || enemy == null)
            {
                Debug.LogError($"[Wave] 敌人预制体 {prefab.name} 缺少 NetworkObject 或 Enemy，已销毁。", this);
                Destroy(spawned);
            }
            else
            {
                networkObject.Spawn(true);
                if (constrainEnemiesToContainment && TryGetContainmentRect(out Rect containment))
                    enemy.SetArenaClamp(containment);
                if (forceGlobalAggro)
                {
                    // 全部波次（A 三波、B 循环波、C 两波与洞穴）统一走全局强行锁敌。
                    enemy.SetGlobalAggroLock(true);
                }
                else if (aggroOnSpawn)
                {
                    EnemySlime slime = enemy as EnemySlime;
                    if (slime != null) slime.ForceAggro();
                    EnemyBat batAggro = enemy as EnemyBat;
                    if (batAggro != null) batAggro.ForceAggro();
                }
                if (relentlessBatChaseSpeed > 0f)
                {
                    EnemyBat relentlessBat = enemy as EnemyBat;
                    if (relentlessBat != null) relentlessBat.SetRelentlessChase(relentlessBatChaseSpeed);
                }
                trackedAlive.Add(enemy);
                aliveEnemyCount.Value = trackedAlive.Count;
            }
        }

        nextSpawnTime = Time.time + Mathf.Max(0.05f, spawnInterval);
        if (spawnQueue.Count == 0)
        {
            phase.Value = (int)WavePhase.Fighting;
            nextLoopRefillTime = Time.time + Mathf.Max(0f, loopRefillDelay);
        }
    }

    private void UpdateFightingServer()
    {
        // 兜底：若某个敌人被销毁但没有走 Enemy.Die（例如外部清理），不要永远卡在等它。
        if (trackedAlive.Count > 0 && trackedAlive.RemoveWhere(e => e == null) > 0)
            aliveEnemyCount.Value = trackedAlive.Count;

        if (loopForever)
        {
            RefillLoopServer();
            return;
        }

        if (trackedAlive.Count > 0 || aliveEnemyCount.Value > 0) return;
        FinishCurrentWaveServer();
    }

    /// <summary>
    /// 循环波次：只补队列，不清场、不推进波次、不触发 SequenceCleared。
    /// 存活怪达到上限时先等玩家杀到低于上限，再自动补下一批。
    /// </summary>
    private void RefillLoopServer()
    {
        if (spawnQueue.Count > 0)
        {
            if (Phase != WavePhase.Spawning) phase.Value = (int)WavePhase.Spawning;
            return;
        }

        if (trackedAlive.Count >= Mathf.Max(1, maxAliveEnemies)) return;
        if (Time.time < nextLoopRefillTime) return;

        // 第 1 批由 StartWaveServer(0) 开始；之后每次补怪轮换到下一套配置，
        // 这样 B 区循环能依次出三套组合，而 C 洞只有一套时仍永远回到 0。
        int waveIndex = WaveCount > 0
            ? (Mathf.Max(0, CurrentWaveIndex) + 1) % WaveCount
            : 0;
        currentWaveIndex.Value = waveIndex;
        EnqueueWaveServer(waveIndex);
        pendingSpawnCount.Value = spawnQueue.Count;
        aliveEnemyCount.Value = trackedAlive.Count;
        if (spawnQueue.Count <= 0)
        {
            phase.Value = (int)WavePhase.Fighting;
            return;
        }

        phase.Value = (int)WavePhase.Spawning;
        nextSpawnTime = Time.time + Mathf.Max(0.05f, spawnInterval);
        Debug.Log($"[Wave] loop refill wave {waveIndex + 1}, queued={spawnQueue.Count}, alive={trackedAlive.Count}.", this);
    }

    /// <summary>把指定波次的敌人生成项填进队列；不碰存活列表和阶段。</summary>
    private void EnqueueWaveServer(int waveIndex)
    {
        spawnQueue.Clear();
        if (waves == null || waveIndex < 0 || waveIndex >= waves.Length) return;

        WaveDefinition wave = waves[waveIndex];
        if (wave == null || wave.groups == null) return;
        foreach (EnemySpawnGroup group in wave.groups)
        {
            if (group == null || group.prefab == null || group.count <= 0) continue;
            if (group.prefab.GetComponent<NetworkObject>() == null) continue;
            for (int i = 0; i < group.count; i++)
                spawnQueue.Enqueue(group.prefab);
        }
    }

    /// <summary>
    /// 服务器：任务流程要切场时立刻停掉持续波次，清掉本波次源生成的怪与待生成队列。
    /// 不发送任何奖励、不触发 SequenceCleared；可安全地在已停止状态下重复调用。
    /// </summary>
    public void StopAndClearServer()
    {
        if (!IsSpawned || !IsServer) return;

        Enemy[] toClear = new Enemy[trackedAlive.Count];
        trackedAlive.CopyTo(toClear);
        trackedAlive.Clear();
        spawnQueue.Clear();
        aliveEnemyCount.Value = 0;
        pendingSpawnCount.Value = 0;
        phase.Value = (int)WavePhase.Stopped;
        nextSpawnTime = 0f;
        nextWaveStartTime = 0f;

        foreach (Enemy enemy in toClear)
        {
            if (enemy == null) continue;
            NetworkObject networkObject = enemy.GetComponent<NetworkObject>();
            if (networkObject != null && networkObject.IsSpawned)
                networkObject.Despawn(true);
            else
                Destroy(enemy.gameObject);
        }

        Debug.Log($"[Wave] stopped and cleared, removed={toClear.Length}.", this);
    }

    private void HandleAnyEnemyDied(Enemy enemy)
    {
        if (!IsServer || enemy == null) return;
        if (!trackedAlive.Remove(enemy)) return;
        aliveEnemyCount.Value = trackedAlive.Count;
    }

    private void FinishCurrentWaveServer()
    {
        if (!IsServer) return;
        int finishedIndex = currentWaveIndex.Value;
        trackedAlive.Clear();
        aliveEnemyCount.Value = 0;
        pendingSpawnCount.Value = 0;
        WaveCleared?.Invoke(finishedIndex);
        Debug.Log($"[Wave] wave {finishedIndex + 1}/{WaveCount} cleared.", this);

        if (finishedIndex + 1 >= WaveCount)
        {
            phase.Value = (int)WavePhase.Cleared;
            SequenceCleared?.Invoke();
            Debug.Log($"[Wave] all {WaveCount} waves cleared.", this);
            if (MissionFlowDirector.Instance != null)
                MissionFlowDirector.Instance.TrySetStageServer(MissionFlowStage.TravelToB);
            return;
        }

        phase.Value = (int)WavePhase.Resting;
        nextWaveStartTime = Time.time + Mathf.Max(0f, betweenWaveDelay);
    }

    private Transform GetNextSpawnPoint()
    {
        if (spawnPoints == null || spawnPoints.Length == 0) return null;
        for (int offset = 0; offset < spawnPoints.Length; offset++)
        {
            int index = (nextSpawnPointIndex + offset) % spawnPoints.Length;
            Transform point = spawnPoints[index];
            if (point == null) continue;
            nextSpawnPointIndex = (index + 1) % spawnPoints.Length;
            return point;
        }
        return null;
    }

    private bool TryGetSpawnRect(out Rect areaRect)
    {
        BoundsBox source = spawnArea;
        if (source == null)
        {
            ArenaCombatFlow flow = GetComponent<ArenaCombatFlow>();
            if (flow != null) source = flow.combatCameraBounds;
        }
        if (source == null)
        {
            areaRect = default;
            return false;
        }

        areaRect = source.WorldRect;
        float padding = Mathf.Max(0f, spawnAreaPadding);
        areaRect.xMin += padding;
        areaRect.xMax -= padding;
        areaRect.yMin += padding;
        areaRect.yMax -= padding;
        return areaRect.width > 0.5f && areaRect.height > 0.5f;
    }

    private bool TryGetContainmentRect(out Rect containment)
    {
        BoundsBox source = containmentArea;
        if (source == null)
        {
            ArenaCombatFlow flow = GetComponent<ArenaCombatFlow>();
            if (flow != null) source = flow.combatCameraBounds;
        }
        if (source == null)
        {
            containment = default;
            return false;
        }

        containment = source.WorldRect;
        return containment.width > 0.5f && containment.height > 0.5f;
    }

    /// <summary>
    /// 优先在战斗范围内的随机 x 向下找地面生成；找不到时退回旧 spawnPoints，
    /// 但仍会把落点夹进范围，避免再次生成到镜头外。
    /// </summary>
    private bool TryGetSpawnPosition(Enemy prefab, Transform fallbackPoint,
        out Vector3 position, out Quaternion rotation)
    {
        rotation = fallbackPoint != null ? fallbackPoint.rotation : Quaternion.identity;
        position = fallbackPoint != null ? fallbackPoint.position : transform.position;

        if (useAreaSpawn && TryGetSpawnRect(out Rect areaRect))
        {
            Bounds prefabBounds = GetPrefabBounds(prefab);
            float halfWidth = prefabBounds.extents.x;
            float halfHeight = prefabBounds.extents.y;
            float minX = areaRect.xMin + halfWidth;
            float maxX = areaRect.xMax - halfWidth;

            if (maxX > minX)
            {
                int attempts = Mathf.Max(1, spawnAreaAttempts);
                for (int i = 0; i < attempts; i++)
                {
                    float x = UnityEngine.Random.Range(minX, maxX);
                    RaycastHit2D hit = Physics2D.Raycast(
                        new Vector2(x, areaRect.yMax), Vector2.down, areaRect.height, spawnGroundMask);
                    if (hit.collider == null) continue;

                    float y = hit.point.y + halfHeight + Mathf.Max(0f, spawnGroundOffset);
                    if (y > areaRect.yMax || y < areaRect.yMin) continue;

                    float z = fallbackPoint != null ? fallbackPoint.position.z : transform.position.z;
                    position = new Vector3(x, y, z);
                    return true;
                }
            }

            if (!warnedSpawnAreaFallback)
            {
                warnedSpawnAreaFallback = true;
                Debug.LogWarning("[Wave] 范围内没有找到可生成的地面位置，本波回退到固定 spawnPoints（落点会夹进范围）。", this);
            }
        }

        if (fallbackPoint == null) return false;

        position = fallbackPoint.position;
        rotation = fallbackPoint.rotation;
        if (useAreaSpawn && TryGetSpawnRect(out Rect fallbackArea))
        {
            float halfWidth = GetPrefabBounds(prefab).extents.x;
            position.x = Mathf.Clamp(position.x, fallbackArea.xMin + halfWidth, fallbackArea.xMax - halfWidth);
        }
        return true;
    }

    private static Bounds GetPrefabBounds(Enemy prefab)
    {
        Collider2D body = prefab.GetComponentInChildren<Collider2D>();
        if (body != null) return body.bounds;
        return new Bounds(prefab.transform.position, new Vector3(0.6f, 0.6f, 0f));
    }

    private bool ValidateConfiguration(out string error)
    {
        if (waves == null || waves.Length == 0)
        {
            error = "waves 为空";
            return false;
        }

        bool hasSpawnPoint = false;
        if (spawnPoints != null)
        {
            foreach (Transform point in spawnPoints)
            {
                if (point != null)
                {
                    hasSpawnPoint = true;
                    break;
                }
            }
        }
        bool hasSpawnArea = useAreaSpawn && TryGetSpawnRect(out _);
        if (!hasSpawnPoint && !hasSpawnArea)
        {
            error = "spawnPoints 至少要有一个非空 Transform，或提供可用的范围生成框（ArenaCombatFlow 的战斗镜头框）";
            return false;
        }

        for (int i = 0; i < waves.Length; i++)
        {
            WaveDefinition wave = waves[i];
            bool hasEnemy = false;
            if (wave != null && wave.groups != null)
            {
                foreach (EnemySpawnGroup group in wave.groups)
                {
                    if (group == null || group.prefab == null || group.count <= 0) continue;
                    if (group.prefab.GetComponent<NetworkObject>() == null)
                    {
                        Debug.LogError($"[Wave] 第 {i + 1} 波的 {group.prefab.name} 缺少 NetworkObject，已跳过。", group.prefab);
                        continue;
                    }
                    hasEnemy = true;
                }
            }
            if (!hasEnemy)
            {
                error = $"第 {i + 1} 波没有任何带 NetworkObject 的敌人";
                return false;
            }
        }

        error = "";
        return true;
    }
}
