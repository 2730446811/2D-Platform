using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 第一版波次怪潮：玩家走进 BoundsBox 的矩形范围后，依次刷出配置好的几波敌人。
///
/// 这一版只负责「触发战斗 → 按波次生成敌人 → 全部清完记一个已清空」。
/// 还没有：战斗围墙、失败重来、任务计数、清空后自动开门。
/// 等这些要接的时候，可以读 IsCleared 或订阅 Cleared。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(BoundsBox))]
[AddComponentMenu("关卡工具/波次怪潮 WaveArea")]
public class WaveArea : MonoBehaviour
{
    [System.Serializable]
    public class Wave
    {
        [Tooltip("这一波要刷的敌人预制体。第一版每波一种怪；想混着出，就多加几波。")]
        public Enemy prefab;

        [Min(1)]
        [Tooltip("这一波要刷几只。")]
        public int count = 2;
    }

    // ───────────────────────────── ① 范围与出生点 ─────────────────────────────
    [Header("① 战斗范围与出生点")]
    [Tooltip("战斗区的 BoundsBox。留空会自动使用本物体上的 BoundsBox；玩家身体中心进入矩形时开战。")]
    public BoundsBox battleArea;

    [Tooltip("敌人出生点。至少放 1 个；刷怪时会按顺序循环使用它们。位置必须落在战斗范围内。")]
    public Transform[] spawnPoints;

    // ───────────────────────────── ② 波次 ─────────────────────────────
    [Header("② 波次（从上到下依次刷）")]
    public Wave[] waves;

    [Min(0f)]
    [Tooltip("玩家进入范围后，到第一只怪出现之前的等待秒数。")]
    public float startDelay = 0.4f;

    [Min(0f)]
    [Tooltip("同一波中，每两只怪之间的间隔秒数。想一起出就填 0。")]
    public float spawnInterval = 0.2f;

    [Min(0f)]
    [Tooltip("上一波全部死亡后，到下一波开始之前的等待秒数。")]
    public float betweenWaveDelay = 1.2f;

    // ───────────────────────────── 运行状态 ─────────────────────────────
    private readonly List<Enemy> aliveEnemies = new List<Enemy>();
    private readonly List<Transform> validSpawnPoints = new List<Transform>();
    private PlayerController player;
    private bool validSetup;
    private int spawnPointIndex;

    public bool HasStarted { get; private set; }
    public bool IsCleared { get; private set; }

    /// <summary>最后一波敌人全部死亡时触发一次。任务门、开门、奖励等后续可挂这里。</summary>
    public event System.Action Cleared;

    private void Awake()
    {
        if (battleArea == null) battleArea = GetComponent<BoundsBox>();
    }

    private void Start()
    {
        validSetup = ValidateSetup();
    }

    private void Update()
    {
        if (!validSetup || HasStarted || IsCleared) return;

        if (player == null)
        {
            player = FindAnyObjectByType<PlayerController>();
            if (player == null) return;
        }

        if (player.IsDead) return;

        Vector2 position = player.transform.position;
        if (!battleArea.Contains(position)) return;

        HasStarted = true;
        StartCoroutine(RunWaves());
    }

    private bool ValidateSetup()
    {
        if (battleArea == null)
        {
            Debug.LogError("[WaveArea] 没有找到战斗范围的 BoundsBox。", this);
            return false;
        }

        if (waves == null || waves.Length == 0)
        {
            Debug.LogError("[WaveArea] 没有配置任何波次。", this);
            return false;
        }

        for (int i = 0; i < waves.Length; i++)
        {
            if (waves[i] == null || waves[i].prefab == null || waves[i].count < 1)
            {
                Debug.LogError($"[WaveArea] Waves 第 {i + 1} 项没有拖敌人预制体，或 count 小于 1。", this);
                return false;
            }
        }

        validSpawnPoints.Clear();
        if (spawnPoints != null)
        {
            for (int i = 0; i < spawnPoints.Length; i++)
            {
                Transform point = spawnPoints[i];
                if (point == null) continue;
                if (battleArea.Contains(point.position))
                {
                    validSpawnPoints.Add(point);
                }
                else
                {
                    Debug.LogWarning($"[WaveArea] 出生点 {point.name} 在战斗范围外，已忽略。", point);
                }
            }
        }

        if (validSpawnPoints.Count == 0)
        {
            Debug.LogError("[WaveArea] 没有可用的出生点：至少放一个 Transform 在战斗范围内。", this);
            return false;
        }

        return true;
    }

    private IEnumerator RunWaves()
    {
        yield return new WaitForSeconds(startDelay);

        for (int waveIndex = 0; waveIndex < waves.Length; waveIndex++)
        {
            Wave wave = waves[waveIndex];

            for (int i = 0; i < wave.count; i++)
            {
                Transform spawnPoint = validSpawnPoints[spawnPointIndex % validSpawnPoints.Count];
                spawnPointIndex++;

                Enemy enemy = Instantiate(wave.prefab, spawnPoint.position, Quaternion.identity);
                aliveEnemies.Add(enemy);

                if (spawnInterval > 0f && i < wave.count - 1)
                    yield return new WaitForSeconds(spawnInterval);
            }

            // 死亡逻辑一发生 IsDead 就为 true，所以不用等尸体淡出/销毁。
            while (true)
            {
                aliveEnemies.RemoveAll(enemy => enemy == null || enemy.IsDead);
                if (aliveEnemies.Count == 0) break;
                yield return null;
            }

            if (waveIndex < waves.Length - 1)
                yield return new WaitForSeconds(betweenWaveDelay);
        }

        IsCleared = true;
        Cleared?.Invoke();
        Debug.Log($"[WaveArea] {name} 的全部波次已清空。", this);
    }

    private void OnDrawGizmosSelected()
    {
        if (spawnPoints == null) return;

        Gizmos.color = new Color(1f, 0.4f, 0.1f, 0.85f);
        for (int i = 0; i < spawnPoints.Length; i++)
        {
            Transform point = spawnPoints[i];
            if (point == null) continue;
            Gizmos.DrawWireSphere(point.position, 0.35f);
            Gizmos.DrawLine(point.position, point.position + Vector3.up * 0.7f);
        }
    }
}
