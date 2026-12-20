using UnityEngine;

/// 单向平台：从下往上能穿过去，站上去能踩住，按「下键 + 空格」能往下掉，侧面也能直接穿过。
///
/// 为什么不能只靠 PlatformEffector2D：
///   effector 的判定是 dot(接触法线, 上) >= cos(surfaceArc / 2)。surfaceArc = 180° 时阈值是 0，
///   而水平侧面的法线点积正好是 0 —— 也满足 >= 0，于是「头顶和平台齐平、人贴着板边」会被挡住，
///   横向走不过去、冲刺直接撞停。这是角度边界问题，调参数调不干净。
///
/// 所以玩家这一侧不走 effector 判定，改成逐帧看「脚底在平台面之上吗」：
///   脚底在面之上 → 允许碰撞（踩得住、从上面落得上去）
///   脚底在面之下 → IgnoreCollision（侧面、下方全部放行）
/// 四条规则因此都是确定的：从下跳穿、侧面穿、从上面站住、下 + 空格掉下去。
/// 其他物体（敌人等）照旧交给 effector。
///
/// 还有个坑要一起处理：IgnoreCollision 只影响碰撞解算，不影响 BoxCast ——
/// 玩家那边的落地检测要主动跳过被忽略的平台，否则人会「粘」在平台上掉不下去。
///
/// 挂法：选中平台物体 → Add Component → One Way Platform。
/// 碰撞体必须勾 Used By Effector，否则 effector 对它完全不起作用 —— 脚本只报错，不代勾。
[RequireComponent(typeof(Collider2D))]
[RequireComponent(typeof(PlatformEffector2D))]
public class OneWayPlatform : MonoBehaviour
{
    [Tooltip("侧面是否允许穿过（推荐开）。关掉就是「四面都挡」的老表现：头顶齐平时会被板边卡住")]
    public bool passThroughSides = true;

    [Tooltip("脚底高出平台面多少才算「站在上面」。太小会被站立时的一点点穿透误判成在下面")]
    [Min(0f)] public float standTolerance = 0.04f;

    [Tooltip("「下 + 空格」放行的兜底时长。正常情况人一落到平台面下面就不再需要它了")]
    [Min(0.05f)] public float dropTime = 0.35f;

    [Tooltip("平台面挡多少度，只作用于玩家以外的物体（玩家走上面的位置判定）。180 = 只挡上方")]
    [Range(90f, 180f)] public float surfaceArc = 180f;

    private Collider2D col;
    private Collider2D playerCol;    // 玩家主碰撞体，所有放行判断都针对它
    private PlayerController player;

    private bool ignoring;           // 当前是否处于放行状态，避免每帧重复调 IgnoreCollision
    private bool forceIgnore;        // 「下 + 空格」/ 向下冲刺要求的放行
    private float forceEnd;
    private float nextFind;          // 玩家是后生成的（预制体 / 换场景）时，隔一会儿再找

    private void Reset()
    {
        // 编辑器里刚挂上时不报错（你还没来得及勾 Used By Effector），只把 effector 参数对齐，
        // 这样你在 Inspector 里一眼就能看到「Use One Way 已勾、Side Friction 已关」。
        Configure(false);
    }

    private void Awake()
    {
        col = GetComponent<Collider2D>();
        Configure(true);
        ResolvePlayer();

        // 把所在层报给玩家，免得手动去勾「算不算地面」
        if (player != null) player.AddPlatformLayer(gameObject.layer);
    }

    /// <summary>
    /// reportProblems = false 只同步 effector 参数（编辑器 Reset 用）；
    /// true 时额外检查配置，缺东西就报红。
    /// </summary>
    private void Configure(bool reportProblems)
    {
        var eff = GetComponent<PlatformEffector2D>();
        if (eff == null)
        {
            if (!reportProblems) return;
            Debug.LogError($"[OneWayPlatform] 「{name}」缺 PlatformEffector2D，平台不会单向。", this);
            enabled = false;
            return;
        }

        // 这三项是这个组件的语义本身，不是「可选项」：
        //   useOneWay      = false → 就是个四边都挡的实心板
        //   useSideFriction= true  → 贴着板边的玩家会被侧摩擦粘住，跳不走
        //   surfaceArc     = 由字段驱动，Inspector 改了这里要同步
        eff.useOneWay = true;
        eff.useSideFriction = false;
        eff.surfaceArc = surfaceArc;

        var c = GetComponent<Collider2D>();
        if (c == null)
        {
            if (!reportProblems) return;
            Debug.LogError($"[OneWayPlatform] 「{name}」缺 Collider2D，平台没有面。", this);
            enabled = false;
            return;
        }

        // Used By Effector 是碰撞体自己的开关：不勾，effector 对这块碰撞体完全不起作用。
        // 这属于预制体配置，脚本不代勾 —— 代勾了你就永远不知道它其实一直没生效。
        if (reportProblems && !c.usedByEffector)
            Debug.LogError($"[OneWayPlatform] 「{name}」的 {c.GetType().Name} 没有勾 Used By Effector，" +
                           "PlatformEffector2D 不会作用于它，敌人会被平台侧面卡住。请在 Inspector 里勾上。", this);
    }

    private void OnDisable()
    {
        // 协程会跟着对象失活一起停掉，但 IgnoreCollision 不会自己还原。
        // 不管的话：重新启用后玩家会永远穿过这块平台，看起来像平台坏了。
        if (ignoring && col != null && playerCol != null)
            Physics2D.IgnoreCollision(col, playerCol, false);

        ignoring = false;
        forceIgnore = false;
    }

    private void FixedUpdate()
    {
        if (col == null) return;

        if (playerCol == null)
        {
            if (Time.time < nextFind) return;
            nextFind = Time.time + 0.5f;
            ResolvePlayer();
            if (playerCol == null) return;
        }

        // 放行任务结束的条件：人已经整个落到平台下面，或兜底超时。
        // 只在「整个落到下面」时收手，是为了上冲 / 下冲都成立 ——
        // 按时间收手的话，人还在平台里就恢复碰撞，会被弹出来。
        if (forceIgnore && (Time.time >= forceEnd || playerCol.bounds.max.y < col.bounds.min.y))
            forceIgnore = false;

        ApplyIgnore(forceIgnore || (passThroughSides && !OnTop()));
    }

    /// <summary>脚底是否在平台面之上。只有这一种情况才允许碰撞。</summary>
    private bool OnTop()
    {
        return playerCol.bounds.min.y >= col.bounds.max.y - standTolerance;
    }

    private void ApplyIgnore(bool ignore)
    {
        if (ignore == ignoring || col == null || playerCol == null) return;

        ignoring = ignore;
        Physics2D.IgnoreCollision(col, playerCol, ignore);
    }

    private void ResolvePlayer()
    {
        // 6.6 起 FindFirstObjectByType 废弃（它按实例 ID 排序，结果依赖创建顺序）。
        // 玩家是唯一对象，取任意一个即可。
        if (player == null) player = FindAnyObjectByType<PlayerController>();
        if (player == null) return;

        playerCol = player.Body;
    }

    /// <summary>让玩家穿过这块平台。按「下 + 空格」和向下冲刺都走这里。</summary>
    public void DropThrough(Collider2D body)
    {
        if (body == null || col == null) return;

        playerCol = body;
        forceIgnore = true;
        forceEnd = Time.time + dropTime;

        ApplyIgnore(true);   // 立刻生效：下 + 空格那一帧就要开始往下掉，不能等下一个物理步
    }
}
