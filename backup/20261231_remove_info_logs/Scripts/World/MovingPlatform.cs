using UnityEngine;

/// 两点之间往返的移动平台。
///
/// 为什么不用摩擦力带玩家：PlayerController 每帧都在重写水平速度，
/// 摩擦产生的位移会被下一帧抹掉，人站上去会「原地打滑」。
/// 这里改成平台记下自己这一物理步走了多少，玩家在 FixedUpdate 里补同样的位移。
///
/// 挂法：选中平台物体 → Add Component → Moving Platform。
/// 要求 Rigidbody2D 的 Body Type 是 Kinematic（平台不该被玩家推走）。配错时脚本只报错，不替你改。
/// 两端点都不拖的话，平台就按 Fallback Offset 往返，开箱即可看效果。
///
/// 路线是相对平台的偏移量而不是世界坐标，所以可以放心做成预制体，摆多少个都只走自己那一段。
[DefaultExecutionOrder(-50)]   // 先于玩家执行：玩家这一帧读到的 LastDelta 才是本步的
[RequireComponent(typeof(Rigidbody2D))]
public class MovingPlatform : MonoBehaviour
{
    [Header("① 路线")]
    [Tooltip("路线起点。只用来和 B 算差值，不是「平台会瞬移到这里」；留空就按平台当前所在位置算")]
    public Transform pointA;

    [Tooltip("路线终点。真正起作用的是 A→B 这个向量（长度 + 方向），不是世界坐标 —— 预制体拖到任何地方都能用")]
    public Transform pointB;

    [Tooltip("两端都没拖时使用：从起点往这个方向走这么远再回来")]
    public Vector2 fallbackOffset = new Vector2(3f, 0f);

    [Header("② 速度")]
    [Tooltip("单位/秒。1.8 大约一格（1 世界单位）走半秒多，适合当踏板")]
    [Min(0.01f)] public float speed = 1.8f;

    [Tooltip("到端点后停一下再往回走。0 = 不停，来回很急")]
    [Min(0f)] public float waitTime = 0.35f;

    /// <summary>本物理步走了多少。玩家站在上面时读它，跟着补同样的位移。</summary>
    public Vector2 LastDelta { get; private set; }

    private Rigidbody2D rb;
    private Vector2 a, b, current, target;
    private float waitLeft;
    private bool toB = true;

    private void Awake()
    {
        rb = GetComponent<Rigidbody2D>();

        // 平台必须自始至终是 Kinematic：
        //   Dynamic → 玩家站上去会把它推着走，平台越跑越远
        //   Static  → MovePosition 不生效，平台根本不动
        // 这属于预制体上的固定配置，脚本不去改它 ——
        // 改了你在 Inspector 里看到的还是 Dynamic，复制一份预制体又错回去。
        if (rb == null || rb.bodyType != RigidbodyType2D.Kinematic)
        {
            Debug.LogError($"[MovingPlatform] 「{name}」的 Rigidbody2D 不是 Kinematic。" +
                           "请把 Body Type 改成 Kinematic 再运行，否则平台要么被玩家推走、要么根本不动。", this);
            enabled = false;
            return;
        }
        // 用自己维护的 current 而不是每帧读 rb.position：
        // MovePosition 要到物理步进之后才反映到 rb.position，直接读会慢一帧、来回抽。
        current = rb.position;

        // 路线按「相对偏移」算，不记世界坐标 —— 这样同一个预制体拖到关卡任何位置都能直接用，
        // 不用每摆一个就去改两个端点的坐标。
        //   拖了 A、B：偏移 = A→B 的向量（长度和方向就是路线）
        //   只拖了 B ：偏移 = B − 平台起点
        //   都没拖    ：用 fallbackOffset
        Vector2 from = pointA != null ? (Vector2)pointA.position : current;
        Vector2 offset = pointB != null ? (Vector2)pointB.position - from : fallbackOffset;

        a = current;
        b = current + offset;
        target = b;

        // 平台自己把所在层报给玩家，省得你去 Inspector 手动勾「这一层算不算地面」
        // 玩家是唯一对象，取任意一个即可（FindFirstObjectByType 在 6.6 已废弃）
        var pc = FindAnyObjectByType<PlayerController>();
        if (pc != null) pc.AddPlatformLayer(gameObject.layer);
    }

    private void FixedUpdate()
    {
        if (waitLeft > 0f)
        {
            waitLeft -= Time.fixedDeltaTime;
            LastDelta = Vector2.zero;
            return;
        }

        Vector2 prev = current;
        current = Vector2.MoveTowards(current, target, speed * Time.fixedDeltaTime);
        rb.MovePosition(current);
        LastDelta = current - prev;

        if ((current - target).sqrMagnitude < 0.0001f)
        {
            waitLeft = waitTime;
            toB = !toB;
            target = toB ? b : a;
        }
    }

    private void OnDisable()
    {
        // 脚本被关掉时 FixedUpdate 不再跑，LastDelta 会停在最后一次的值。
        // 玩家还在板上就会一直被那个速度推着走 —— 清掉。
        LastDelta = Vector2.zero;
    }

    private void OnDrawGizmosSelected()
    {
        // 和 Awake 同一套算法：画出来的必须就是实际会走的路线
        Vector2 start = transform.position;
        Vector2 from = pointA != null ? (Vector2)pointA.position : start;
        Vector2 end = pointB != null ? start + ((Vector2)pointB.position - from) : start + fallbackOffset;

        Gizmos.color = new Color(0.3f, 0.8f, 1f, 0.9f);
        Gizmos.DrawLine(start, end);
        Gizmos.DrawWireSphere(start, 0.12f);
        Gizmos.DrawWireSphere(end, 0.12f);
    }
}
