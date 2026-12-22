using UnityEngine;

/// <summary>
/// 伤害飘字生成器（DamageNumberSpawner）：挂在敌人身上（和 Enemy 子类同一个 GameObject），
/// 敌人每次掉血就在它头顶生成一条飘字。
///
/// 为什么单独一个组件，而不是改 Enemy / EnemyBat / EnemySlime：
///   1. Enemy.HealthChanged 这个事件本来就是你留给「伤害数字、成就统计、音效」订阅的；
///   2. 蝙蝠、史莱姆、以后的新怪共用同一份逻辑，挂上组件、拖个预制体就都有了，旧代码一行不用动；
///   3. 「飘多高、偏多少、用什么样式」是配出来的东西，放 Inspector 比写死在 Enemy 里好调。
///
/// 分工（和 EnemyLoot 一个套路）：
///   Enemy.TakeDamage         → 扣血 → HealthChanged(当前血量, 最大血量)；致命一击时当前血量为 0
///   DamageNumberSpawner      → 用「上一次的血量 − 这一次的血量」算出这一下掉了多少 → 决定普通 / 致命
///   DamageNumber.Spawn       → 实例化飘字预制体并播放，播完自己销毁
///
/// 配置步骤：
///   把本组件加到 Assets/Prefabs/Enemies/EnemyBat.prefab 和 Slime.prefab 的根节点上，
///   Prefab 槽拖 Assets/Prefabs/Effects/DamageNumber.prefab 即可，别的什么都不用改。
/// </summary>
[DisallowMultipleComponent]
public class DamageNumberSpawner : MonoBehaviour
{
    // ───────────────────────────── ① 样式 ─────────────────────────────
    [Header("① 样式 Style")]
    [Tooltip("飘字预制体（Assets/Prefabs/Effects/DamageNumber.prefab）。留空会在 Awake 报红并停用——等于这只怪不显示飘字")]
    public DamageNumber prefab;

    // ───────────────────────────── ② 出生位置 ─────────────────────────────
    [Header("② 出生位置 Spawn")]
    [Tooltip("相对敌人 pivot 的偏移。0.5~0.9 一般刚好在头顶上方；觉得矮就改大")]
    public Vector2 offset = new Vector2(0f, 0.6f);

    [Tooltip("水平随机范围。连砍时数字不会叠在同一列；0 = 不随机")]
    [Min(0f)] public float xJitter = 0.12f;

    // ───────────────────────────── ③ 调试 ─────────────────────────────
    [Header("③ 调试 Debug")]
    [Tooltip("每次掉血在 Console 打一行（掉了多少、剩多少）。排查「打不出飘字」时打开")]
    public bool debugLog;

    // ───────────────────────────── 状态 ─────────────────────────────
    private Enemy enemy;
    private int lastHp;
    private bool hpTracked;

    // ═════════════════════════════ 生命周期 ═════════════════════════════
    private void Awake()
    {
        enemy = GetComponent<Enemy>();

        if (enemy == null)
        {
            Debug.LogError($"[DamageNumberSpawner] 「{name}」身上没有 Enemy 组件。飘字靠 Enemy.HealthChanged 触发，" +
                           "挂到别的物体上永远不会显示。", this);
            enabled = false;
            return;
        }

        if (prefab == null)
        {
            Debug.LogError($"[DamageNumberSpawner] 「{name}」没拖飘字预制体，这只怪受击不会显示伤害数字。" +
                           "请把 Assets/Prefabs/Effects/DamageNumber.prefab 拖进 Prefab 槽。", this);
            enabled = false;   // 配错了就停，不留一个什么都不做的组件
        }
    }

    // 订阅放 OnEnable / OnDisable：对象池反复启用不会重复订阅，漏订一次就再也收不到掉血事件。
    private void OnEnable()
    {
        if (enemy == null) return;

        hpTracked = enemy.CurrentHp > 0;   // Enemy.Awake 已经把血量初始化成 maxHp
        lastHp = enemy.CurrentHp;
        enemy.HealthChanged += HandleHealthChanged;
    }

    private void OnDisable()
    {
        if (enemy != null) enemy.HealthChanged -= HandleHealthChanged;
    }

    // ═════════════════════════════ 掉血 ═════════════════════════════
    /// <summary>HealthChanged 在 TakeDamage 里同步发出，参数是（当前血量, 最大血量）。</summary>
    private void HandleHealthChanged(int current, int max)
    {
        // 兜底：万一订阅时 Enemy 还没初始化（血量 0），第一次事件就按「满血开局」算受击前血量
        if (!hpTracked)
        {
            lastHp = max;
            hpTracked = true;
        }

        int delta = lastHp - current;   // 这一下实际掉了多少
        lastHp = current;
        if (delta <= 0) return;         // 被治疗或重复通知，不显示

        bool fatal = current <= 0;      // 打空血的那一下

        Vector2 pos = (Vector2)transform.position + offset;
        if (xJitter > 0f) pos.x += Random.Range(-xJitter, xJitter);

        DamageNumber.Spawn(prefab, pos, delta, fatal);

        if (debugLog)
            Debug.Log($"[DamageNumberSpawner] 「{name}」受击 -{delta}（{lastHp + delta} → {current}）{(fatal ? " 致命" : "")}", this);
    }

    // ═════════════════════════════ 编辑器辅助 ═════════════════════════════
    private void OnDrawGizmosSelected()
    {
        // 出生点 + 水平随机带：选中敌人一眼看出飘字从哪儿冒出来、左右偏多宽
        Vector3 origin = transform.position + (Vector3)offset;
        Gizmos.color = new Color(1f, 0.85f, 0.25f, 0.9f);
        Gizmos.DrawWireSphere(origin, 0.08f);
        Gizmos.DrawLine(origin + Vector3.left * xJitter, origin + Vector3.right * xJitter);
    }
}
