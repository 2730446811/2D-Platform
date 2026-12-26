using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Tilemaps;

/// <summary>
/// 给 Tilemap 用的视差层：挂在「纯装饰」的背景瓦片层上。
///
/// 视差系数和项目里的 ParallaxLayer 是同一套含义：
///   0   = 钉在屏幕上（相机怎么走，它在屏幕上完全不动）
///   1   = 钉在世界里（普通场景物体）
///   0~1 = 中间层。相机向右走 10 格，这层向右走 10*(1-系数) 格，
///         所以它在屏幕里会慢慢向左退——系数越大越「近」。
///   > 1 = 前景。例如 1.1：相机走 10，它反向走 1，在屏幕上的相对移动比世界还快。
///
/// 用法：
///   1. 只给没有碰撞体的背景 Tilemap 挂（本场景是 BackGround / BackGround1 /
///      BackGround2 / PlayerBackGround2）；千万别挂 ForeGround、Spike 等场地层，
///      碰撞体跟着瓦片漂移会让角色穿模或被卡住。
///   2. Add Component ▸ Tilemap Parallax Layer，再调 Parallax X。
///      本场景建议先试：远 0.15、中 0.30、近 0.45、前景 1.10；Parallax Y 先保持 0。
///   3. 进入 Play 模式走一走就能看到；松开 Play 后会回到编辑时的摆位。
///   4. 「Wrap Horizontally」是可选开关（默认关闭）：打开后，代码会在运行时
///      自动在左右补只用于显示的副本，并让整层循环接回镜头，镜头走多远都不会
///      露出左右边界（前提：原画的左右边缘能接上）。需要时再手动勾选。
///      副本只在 Play 时存在，不会写进场景，退出 Play 自动消失。
///
/// 代码只移动 Transform，不修改 Tilemap 的瓦片数据；Repeat 的副本也共享同一份
/// Tilemap 数据。Start 时把当前 Transform 位置和相机位置记为基准，所以编辑模式里
/// 摆好的位置就是 0 位移画面。[DefaultExecutionOrder(200)] 让它排在 CameraFollow
/// 之后，同帧跟住相机，不会出现晚一帧的抖动。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(200)]
[RequireComponent(typeof(TilemapRenderer))]
public sealed class TilemapParallaxLayer : MonoBehaviour
{
    [Header("① 视差强度（0 = 钉屏幕，1 = 世界固定，>1 = 前景）")]
    [Tooltip("水平视差：远 0.1~0.2；中 0.25~0.35；近 0.4~0.6；前景 1.05~1.2；0 = 在屏幕上不动；1 = 普通世界物体")]
    [Range(0f, 2f)]
    public float parallaxX = 0.15f;

    [Tooltip("垂直视差：横版通常保持 0；想让抬头、下落时有上下层次可以给 0.02~0.1")]
    [Range(0f, 2f)]
    public float parallaxY = 0f;

    [Header("② 横向循环（可选，默认关闭）")]
    [Tooltip("需要时手动勾选：运行时在左右自动补显示副本，并按本层宽度循环，镜头走远也不会露出左右边界。只有左右边缘能接上的背景才开；如果有明显图案断开，请关掉。")]
    public bool wrapHorizontally = false;

    [Header("③ 相机")]
    [Tooltip("留空 = 自动用场景里带 MainCamera 标签的相机（本场景的 Main Camera）")]
    public Camera targetCamera;

    private Camera cam;
    private Tilemap tilemap;
    private float repeatWidth;
    private bool repeatReady;
    private Vector3 startPosition;
    private Vector3 startCameraPosition;
    private bool hasOrigin;

    private void Start()
    {
        cam = targetCamera != null ? targetCamera : Camera.main;
        if (cam == null)
        {
            Debug.LogError("[TilemapParallaxLayer] 「" + name + "」找不到相机：场景里要有带 MainCamera 标签的相机，" +
                           "或者把相机拖到 Target Camera 字段。这个视差组件已停用。", this);
            enabled = false;
            return;
        }

        WarnIfPhysicsCollider();
        if (wrapHorizontally) TrySetupHorizontalRepeat();
        CaptureOrigin();
    }

    private void LateUpdate()
    {
        if (!hasOrigin) return;

        // 留空时每帧重新取 Camera.main：以后换了主相机也能自动接上。
        // 若相机实例变了，就以当前画面为新基准重新开始，不产生位置跳变。
        Camera current = targetCamera != null ? targetCamera : Camera.main;
        if (current == null) return;
        if (current != cam)
        {
            cam = current;
            CaptureOrigin();
            return;
        }

        // 相机相对起始点走 d，这一层就移动 d*(1-parallax)：
        //   parallax 0 → 移动 d，完全跟着相机，屏幕上不动；
        //   parallax 1 → 移动 0，固定在世界里；
        //   中间值 → 屏幕上以 parallax 的比例向相机反方向退。
        Vector3 cameraDelta = cam.transform.position - startCameraPosition;
        Vector3 pos = startPosition;
        pos.x += cameraDelta.x * (1f - parallaxX);
        pos.y += cameraDelta.y * (1f - parallaxY);

        if (repeatReady)
        {
            // 视差位移会让有限宽度的 Tilemap 相对镜头慢慢漂走。
            // 让整层（本体 + 左右副本）每次跨过整数个 repeatWidth，使相机中心
            // 始终落在「当前这一份」里：pos.x ∈ [相机x - repeatWidth, 相机x]。
            // 副本的间距恰好等于 repeatWidth，所以接回时视觉位置完全不变。
            float shift = Mathf.Floor((cam.transform.position.x - pos.x) / repeatWidth) * repeatWidth;
            pos.x += shift;
        }

        transform.position = pos;
    }

    private void CaptureOrigin()
    {
        startPosition = transform.position;
        startCameraPosition = cam.transform.position;
        hasOrigin = true;
    }

    private void WarnIfPhysicsCollider()
    {
        Collider2D[] colliders = GetComponentsInChildren<Collider2D>();
        if (colliders.Length == 0) return;

        Debug.LogWarning("[TilemapParallaxLayer] 「" + name + "」带有 " + colliders.Length +
                         " 个 2D 碰撞体。让碰撞体跟着瓦片漂移通常会让角色穿模、被卡住或掉下去 —— " +
                         "视差只建议挂在纯装饰的背景瓦片层上；ForeGround、Spike 这类场地层请移除这个组件。", this);
    }

    /// <summary>
    /// 给有限宽度的 Tilemap 建立循环显示所需的本层宽度，并在左右各补 N 份副本。
    /// 副本是本体的子物体，跟着本体移动；它们没有 TilemapParallaxLayer 脚本，
    /// 也不会进入场景文件。Tilemap 数据仍是共享的同一份。
    /// </summary>
    private void TrySetupHorizontalRepeat()
    {
        tilemap = GetComponent<Tilemap>();
        if (tilemap == null)
        {
            Debug.LogWarning("[TilemapParallaxLayer] 「" + name + "」没有 Tilemap 组件，无法做横向循环。", this);
            return;
        }

        if (GetComponentsInChildren<Collider2D>(true).Length > 0)
        {
            Debug.LogWarning("[TilemapParallaxLayer] 「" + name + "」带有 2D 碰撞体，不自动创建循环副本 —— " +
                             "带着碰撞体循环移动会让角色穿模。请只给纯装饰背景开启 Repeat Horizontally。", this);
            return;
        }

        repeatWidth = tilemap.localBounds.size.x;
        if (repeatWidth <= 0.01f)
        {
            Debug.LogWarning("[TilemapParallaxLayer] 「" + name + "」的 Tilemap 里没有瓦片，无法做横向循环。", this);
            wrapHorizontally = false;
            return;
        }

        float halfViewWidth;
        if (cam.orthographic)
            halfViewWidth = cam.orthographicSize * cam.aspect;
        else
            halfViewWidth = Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) *
                            Mathf.Abs(transform.position.z - cam.transform.position.z) * cam.aspect;

        // 相机中心落在中间那一份上；左右至少各一份才能覆盖整个画面。
        // 超宽屏时自动多补几份。
        int copiesEachSide = Mathf.Max(1, Mathf.CeilToInt(halfViewWidth / repeatWidth));
        var copies = new List<Transform>(copiesEachSide * 2);
        var offsets = new List<float>(copiesEachSide * 2);

        for (int i = 1; i <= copiesEachSide; i++)
        {
            float offset = i * repeatWidth;
            copies.Add(CreateRepeatCopy(offset));
            offsets.Add(offset);
            copies.Add(CreateRepeatCopy(-offset));
            offsets.Add(-offset);
        }

        // 关键：所有副本都实例化完，才能挂成子物体，否则后一次 Instantiate 会把
        // 前面已经生成的子副本也一起克隆，副本数量会翻倍。
        for (int i = 0; i < copies.Count; i++)
        {
            copies[i].SetParent(transform, true);
            copies[i].localPosition = new Vector3(offsets[i], 0f, 0f);
        }

        repeatReady = true;
    }

    private Transform CreateRepeatCopy(float localOffsetX)
    {
        // 先以「兄弟」身份实例化；调用方在所有副本都生成完后再统一挂为子物体。
        GameObject copy = Instantiate(gameObject, transform.position, transform.rotation, transform.parent);
        copy.name = name + " (Repeat " + (localOffsetX > 0f ? "+" : "") + localOffsetX.ToString("0.##") + ")";

        // 副本只负责显示：立刻停掉并移除克隆来的视差脚本，避免它再执行 Start / 递归复制。
        TilemapParallaxLayer clonedLayer = copy.GetComponent<TilemapParallaxLayer>();
        if (clonedLayer != null)
        {
            clonedLayer.enabled = false;
            Destroy(clonedLayer);
        }

        return copy.transform;
    }
}
