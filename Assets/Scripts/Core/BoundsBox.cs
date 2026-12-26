using UnityEngine;

/// <summary>
/// 手动范围框：挂在带 BoxCollider2D（Is Trigger）的空物体上。
/// 它只负责告诉脚本“一块矩形区域在哪里”，不是实体墙，也不会自己触发传送：
///   - AreaExit.targetCameraBounds：传送后，CameraFollow 的视野边界；
///   - 后续波次怪潮：用 WorldRect / Contains 判断玩家是否还在战斗区内。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(BoxCollider2D))]
[AddComponentMenu("关卡工具/范围框 BoundsBox")]
public class BoundsBox : MonoBehaviour
{
    [SerializeField] private BoxCollider2D box;

    [Tooltip("在 Scene 视图里选中该物体时显示的框颜色。")]
    public Color gizmoColor = new Color(1f, 0.82f, 0.28f, 0.25f);

    public BoxCollider2D Box
    {
        get
        {
            if (box == null) box = GetComponent<BoxCollider2D>();
            return box;
        }
    }

    /// <summary>世界坐标下的矩形。父物体有位移或缩放也会正确计入。</summary>
    public Bounds WorldBounds
    {
        get
        {
            BoxCollider2D source = Box;
            return source != null ? source.bounds : new Bounds(transform.position, Vector3.zero);
        }
    }

    /// <summary>给后续波次/战斗区域判断用的世界矩形。</summary>
    public Rect WorldRect
    {
        get
        {
            Bounds b = WorldBounds;
            return Rect.MinMaxRect(b.min.x, b.min.y, b.max.x, b.max.y);
        }
    }

    public bool Contains(Vector2 worldPosition)
    {
        return WorldRect.Contains(worldPosition);
    }

    private void Reset()
    {
        box = GetComponent<BoxCollider2D>();
        if (box != null) box.isTrigger = true;
    }

    private void OnValidate()
    {
        if (box == null) box = GetComponent<BoxCollider2D>();
        // 范围框只做标记：强制成 Trigger，避免它挡住玩家。
        if (box != null) box.isTrigger = true;
    }

    private void Awake()
    {
        if (Box != null) Box.isTrigger = true;
    }

    private void OnDrawGizmosSelected()
    {
        BoxCollider2D source = Box;
        if (source == null || !enabled) return;

        Bounds b = source.bounds;
        Color old = Gizmos.color;
        Gizmos.color = gizmoColor;
        Gizmos.DrawCube(b.center, b.size);
        Gizmos.color = new Color(gizmoColor.r, gizmoColor.g, gizmoColor.b, 1f);
        Gizmos.DrawWireCube(b.center, b.size);
        Gizmos.color = old;
    }
}
