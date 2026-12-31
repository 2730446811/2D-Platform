using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// 怪物掉落（EnemyLoot）：挂在敌人身上（和 Enemy 子类同一个 GameObject），死亡瞬间撒金币。
///
/// 为什么单独一个组件，而不是塞进 Enemy 或各子类的 OnDied：
///   1. 「掉几枚、多少概率、撒多远」是配出来的东西，每个敌人各不相同，放 Inspector 比写死代码好调；
///   2. 史莱姆、蝙蝠共用同一份逻辑，改掉落只改一处，不用在两份 OnDied 里同步；
///   3. Enemy.Died 本来就是留给「计分、掉落、任务进度」的入口，比在 OnDied 里跟尸体处理抢顺序干净。
///
/// 分工：
///   Enemy          → 死了就发 Died 事件，不管掉什么
///   EnemyLoot      → 掷概率、算数量、算出生点和初速
///   CoinItem.Spawn → 实例化金币并给初速；落地、重力、磁吸仍归 Rigidbody2D 和 CoinItem 自己管
///
/// 踩过的坑：
///   金币是 Dynamic 刚体，贴着地面生成会在第一帧嵌进地面被物理顶飞，
///   所以出生点要从敌人中心往上抬一截（spawnHeight），不要拿脚底位置当出生点。
/// </summary>
[DisallowMultipleComponent]
public class EnemyLoot : MonoBehaviour
{
    // ───────────────────────────── ① 掉什么 ─────────────────────────────
    [Header("① 掉什么 What")]
    [Tooltip("金币预制体（Assets/Prefabs/Items/CoinItem.prefab）。留空会在 Awake 报红并停用 —— 等于这只怪不掉东西")]
    public CoinItem coinPrefab;

    [Tooltip("最少掉几枚。填 0 到 0 就是完全不掉，那还不如把这个组件删掉")]
    [Min(0)] public int minCoins = 1;

    [Tooltip("最多掉几枚（含）。每次死亡在 min~max 之间随机")]
    [Min(0)] public int maxCoins = 3;

    [Tooltip("整只怪掉落的概率。做精英怪、首领时用它拉开收益差，不用改金币数量")]
    [Range(0f, 1f)] public float dropChance = 1f;

    // ───────────────────────────── ② 从哪出 ─────────────────────────────
    [Header("② 从哪出 Origin")]
    [Tooltip("相对敌人位置往上抬多少（世界单位）。贴地生成会嵌进地面被弹飞，0.2~0.5 就够")]
    [Min(0f)] public float spawnHeight = 0.35f;

    [Tooltip("横向随机宽度。三枚金币全从同一像素出生会叠成一条线，散开一点才看得出是「掉了一堆」")]
    [Min(0f)] public float spawnSpreadX = 0.3f;

    // ───────────────────────────── ③ 往哪飞 ─────────────────────────────
    [Header("③ 往哪飞 Scatter")]
    [Tooltip("向上初速下限（单位/秒）。太小会原地滚，看不出掉落")]
    [Min(0f)] public float minUpSpeed = 3f;

    [Tooltip("向上初速上限。飞太高会掉出屏幕，3~7 之间最像撒币")]
    [Min(0f)] public float maxUpSpeed = 6.5f;

    [Tooltip("横向初速，左右随机。0 = 垂直上抛，全叠在一点")]
    [Min(0f)] public float sideSpeed = 2.5f;

    // ───────────────────────────── ④ 调试 ─────────────────────────────
    [Header("④ 调试 Debug")]
    [Tooltip("掉落时在 Console 打一行（数量、位置）。排查「打死了没掉金币」时打开")]
    public bool debugLog;

    // ───────────────────────────── 状态 ─────────────────────────────
    private Enemy enemy;
    private bool dropped;

    // ═════════════════════════════ 生命周期 ═════════════════════════════
    private void Awake()
    {
        enemy = GetComponent<Enemy>();

        if (enemy == null)
        {
            Debug.LogError($"[EnemyLoot] 「{name}」身上没有 Enemy 组件。掉落靠 Enemy.Died 触发，" +
                           "挂到纯装饰物上永远不会掉任何东西。", this);
            enabled = false;   // 配错了就停，不要留一个什么都不做的组件在那儿
            return;
        }

        if (coinPrefab == null)
        {
            Debug.LogError($"[EnemyLoot] 「{name}」没拖金币预制体，这只怪死了不会掉任何东西。" +
                           "请把 Assets/Prefabs/Items/CoinItem.prefab 拖进 Coin Prefab。", this);
            enabled = false;
        }
    }

    // 订阅放在 OnEnable/OnDisable：对象池反复启用也不会重复订阅，
    // 反过来漏订一次就再也收不到死亡事件，而且不会有任何报错。
    private void OnEnable()
    {
        if (enemy != null) enemy.Died += HandleDied;
    }

    private void OnDisable()
    {
        if (enemy != null) enemy.Died -= HandleDied;
    }

    // ═════════════════════════════ 掉落 ═════════════════════════════
    /// <summary>Died 在 Die() 里同步发出，此刻碰撞体还没关，但同一帧内就会关掉，不会把金币顶飞。</summary>
    private void HandleDied(Enemy who)
    {
        if (dropped) return;   // Died 只会来一次，这里只是防重复订阅之类的意外
        dropped = true;

        // dropChance = 1 直接掉，不走随机（Random.value 有极小的概率正好等于 1）
        if (dropChance < 1f && Random.value >= dropChance)
        {
            if (debugLog) Debug.Log($"[EnemyLoot] 「{name}」这次没掉（概率 {dropChance:0.##}）", this);
            return;
        }

        int low = Mathf.Max(0, Mathf.Min(minCoins, maxCoins));
        int high = Mathf.Max(0, Mathf.Max(minCoins, maxCoins));
        int count = Random.Range(low, high + 1);

        if (count <= 0) return;

        NetworkEnemy networkEnemy = GetComponent<NetworkEnemy>();
        float coinPitch = Random.Range(0.95f, 1.05f);
        if (networkEnemy != null)
            networkEnemy.PlaySfxEverywhere(SfxId.CoinDrop, 0.32f, coinPitch);
        else
            GameAudio.PlaySfx(SfxId.CoinDrop, 0.32f, coinPitch);

        float upMin = Mathf.Min(minUpSpeed, maxUpSpeed);
        float upMax = Mathf.Max(minUpSpeed, maxUpSpeed);

        // 死亡位置取一次快照：尸体淡出协程会改子物体 alpha，位置不再从 transform 反复读更稳妥
        Vector2 origin = (Vector2)transform.position + Vector2.up * spawnHeight;

        var positions = new List<Vector2>(count);
        var velocities = new List<Vector2>(count);

        for (int i = 0; i < count; i++)
        {
            Vector2 pos = new Vector2(
                origin.x + Random.Range(-spawnSpreadX, spawnSpreadX),
                origin.y);

            Vector2 vel = new Vector2(
                Random.Range(-sideSpeed, sideSpeed),
                Random.Range(upMin, upMax));

            positions.Add(pos);
            velocities.Add(vel);
        }

        NetworkManager manager = NetworkManager.Singleton;
        if (manager != null && manager.IsListening && networkEnemy != null && networkEnemy.IsSpawned)
        {
            // 联机时只有房主生成了这次掉落结果；房主把它只发给“最后一刀”的玩家。
            // 其他客户端的 EnemyLoot 收不到 Died，防止每个客户端各掉一遍。
            if (networkEnemy.IsServer)
                networkEnemy.DeliverLootToAttacker(positions.ToArray(), velocities.ToArray());
        }
        else
        {
            for (int i = 0; i < positions.Count; i++)
                CoinItem.Spawn(coinPrefab, positions[i], velocities[i]);
        }

        if (debugLog) Debug.Log($"[EnemyLoot] 「{name}」掉了 {count} 枚金币 @ {origin}", this);
    }

    /// <summary>联机时只在击杀者客户端调用：按房主算好的位置/初速生成本地金币。</summary>
    public void SpawnCoinsAt(Vector2[] positions, Vector2[] velocities)
    {
        if (coinPrefab == null || positions == null || velocities == null) return;

        int count = Mathf.Min(positions.Length, velocities.Length);
        for (int i = 0; i < count; i++)
            CoinItem.Spawn(coinPrefab, positions[i], velocities[i]);
    }

    // ═════════════════════════════ 编辑器辅助 ═════════════════════════════
    private void OnDrawGizmosSelected()
    {
        // 出生带：红色横线 + 抬升点，一眼看出金币从哪儿出来、撒多宽
        Vector3 origin = transform.position + Vector3.up * spawnHeight;

        Gizmos.color = new Color(1f, 0.4f, 0.2f, 0.9f);
        Gizmos.DrawLine(origin + Vector3.left * spawnSpreadX, origin + Vector3.right * spawnSpreadX);
        Gizmos.DrawWireSphere(origin, 0.06f);
    }
}
