using UnityEngine;
using UnityEngine.Rendering.Universal;

/// <summary>
/// 巴雷特的世界表现：本地玩家瞄准时的红色辅助激光、开火瞬间的枪口焰、枪口 2D 灯光和复用曳光。
/// 这些对象全部是 Player_Network 预制体里的真实子对象（BarrettRig/...），默认隐藏/关闭；
/// 脚本只负责定位、显隐和计时，不在运行时创建对象、材质或贴图。
/// </summary>
[DisallowMultipleComponent]
public sealed class BarrettWeaponVisual : MonoBehaviour
{
    [Header("预制体里预先摆好的引用（Player_Network/BarrettRig/...）")]
    [SerializeField] private Transform gunRoot;
    [SerializeField] private Transform muzzle;
    [SerializeField] private LineRenderer aimLaser;
    [SerializeField] private GameObject tracerRoot;
    [SerializeField] private LineRenderer tracer;
    [SerializeField] private GameObject muzzleFlashRoot;
    [SerializeField] private SpriteSheetEffect muzzleFlashEffect;
    [SerializeField] private Light2D muzzleLight;

    [Header("枪口与激光")]
    [Tooltip("没有绑定 Gun/Muzzle 层级时的兜底枪口局部偏移（相对扳机转轴，x 会按瞄准方向自动左右翻转）。")]
    [SerializeField] private Vector2 muzzleLocalOffset = new Vector2(1.40625f, 0.0625f);
    [SerializeField] private Color laserColor = new Color(1f, 0.16f, 0.12f, 0.78f);
    [SerializeField] private float laserStartWidth = 0.045f;
    [SerializeField] private float laserEndWidth = 0.018f;
    [SerializeField] private float laserMaxDistance = 80f;

    [Header("开火曳光与枪口焰")]
    [Tooltip("枪口焰中心沿开火方向额外前移的世界单位；0 表示正压在枪口点上。")]
    [SerializeField] private float muzzleFlashForwardOffset = 0.35f;
    [SerializeField] private float tracerDuration = 0.09f;
    [SerializeField] private Color tracerStartColor = new Color(0.75f, 0.96f, 1f, 0.95f);
    [SerializeField] private Color tracerEndColor = new Color(0.35f, 0.72f, 1f, 0.15f);
    [SerializeField] private float tracerStartWidth = 0.075f;
    [SerializeField] private float tracerEndWidth = 0.025f;

    [Header("枪口灯光")]
    [SerializeField] private Color muzzleLightColor = new Color(1f, 0.72f, 0.32f, 1f);
    [SerializeField] private float muzzleLightIntensity = 2.4f;
    [SerializeField] private float muzzleLightDuration = 0.08f;

    private float tracerRemaining;
    private float muzzleLightRemaining;
    private SpriteRenderer ownerVisual;
    private Vector3 gunRestLocalPosition;
    // 辅助激光每帧做一次射线检测；复用固定缓冲区，避免每帧分配 RaycastHit2D 数组。
    private readonly RaycastHit2D[] laserHitBuffer = new RaycastHit2D[32];

    private void Awake()
    {
        // Player_Network 本体上的 SpriteRenderer 负责 flipX 朝向；枪的扳机转轴要跟着胸口金扣左右镜像。
        if (ownerVisual == null)
            ownerVisual = GetComponentInParent<SpriteRenderer>();
        if (gunRoot != null)
            gunRestLocalPosition = gunRoot.localPosition;

        SetEquipped(false);
        HideAimLaser();
        HideTracer();
        if (muzzleLight != null)
            muzzleLight.intensity = 0f;
        if (muzzleFlashRoot != null && muzzleFlashRoot.activeSelf)
            muzzleFlashRoot.SetActive(false);
    }

    /// <summary>装备/卸下巴雷特时由 NetworkPlayerProgression 调用：只显隐预制体里已有的枪身子对象。</summary>
    public void SetEquipped(bool equipped)
    {
        if (gunRoot != null && gunRoot.gameObject.activeSelf != equipped)
            gunRoot.gameObject.SetActive(equipped);
    }

    private void Update()
    {
        float delta = Time.unscaledDeltaTime;

        if (tracerRemaining > 0f)
        {
            tracerRemaining -= delta;
            if (tracerRemaining <= 0f)
                HideTracer();
        }

        if (muzzleLightRemaining > 0f)
        {
            muzzleLightRemaining -= delta;
            if (muzzleLight != null)
            {
                float ratio = muzzleLightDuration > 0f ? Mathf.Clamp01(muzzleLightRemaining / muzzleLightDuration) : 0f;
                muzzleLight.intensity = muzzleLightIntensity * ratio;
            }
        }
    }

    /// <summary>
    /// 按鼠标瞄准方向旋转预制体里的 BarrettRig/Gun（Gun 的轴心就是扳机护圈孔，对准角色胸口金扣）。
    /// 向左瞄准时只翻转 Gun 的局部 Y 轴，保持枪身图案不倒置；同时返回枪口世界坐标。
    /// 激光、客户端开火与服务器射线都走这里，保证曳光、枪焰、命中点从同一枪口出发。
    /// </summary>
    public Vector2 ResolveMuzzleWorld(Vector2 aimPoint)
    {
        Vector2 pivot = transform.position;
        if (gunRoot != null)
        {
            // 枪的转轴 = 扳机孔，预设在胸口金扣上；角色翻面时金扣镜像到另一侧，转轴跟着翻过去。
            Vector3 localPos = gunRestLocalPosition;
            float side = ownerVisual != null && ownerVisual.flipX ? -1f : 1f;
            localPos.x = Mathf.Abs(localPos.x) * side;
            gunRoot.localPosition = localPos;
            pivot = gunRoot.position;
        }

        Vector2 delta = aimPoint - pivot;
        if (delta.sqrMagnitude < 0.0001f)
            delta = Vector2.right;

        float angle = Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg;
        float scaleSignY = delta.x < 0f ? -1f : 1f;

        if (gunRoot != null)
        {
            gunRoot.localRotation = Quaternion.Euler(0f, 0f, angle);
            Vector3 scale = gunRoot.localScale;
            scale.y = Mathf.Abs(scale.y) * scaleSignY;
            gunRoot.localScale = scale;
        }

        if (muzzle != null)
            return muzzle.position;

        float aimSide = delta.x >= 0f ? 1f : -1f;
        return pivot + new Vector2(muzzleLocalOffset.x * aimSide, muzzleLocalOffset.y);
    }

    /// <summary>本地玩家每帧调用：从枪口向鼠标指向发射一条细红线，碰到墙/敌人或到达武器射程就停。</summary>
    public void UpdateAimLaser(Vector2 aimPoint, LayerMask blockMask, float maxRange = 0f)
    {
        if (aimLaser == null)
            return;

        Vector2 origin = ResolveMuzzleWorld(aimPoint);
        Vector2 delta = aimPoint - origin;
        float distance = delta.magnitude;
        if (distance < 0.02f)
        {
            HideAimLaser();
            return;
        }

        Vector2 direction = delta / distance;
        float maxDistance = Mathf.Min(distance, Mathf.Max(0.1f, laserMaxDistance));
        if (maxRange > 0f)
            maxDistance = Mathf.Min(maxDistance, Mathf.Max(0.1f, maxRange));
        Vector2 endPoint = origin + direction * maxDistance;

        int hitCount = Physics2D.RaycastNonAlloc(origin, direction, laserHitBuffer, maxDistance, blockMask);
        float nearest = float.MaxValue;
        for (int i = 0; i < hitCount; i++)
        {
            RaycastHit2D hit = laserHitBuffer[i];
            Collider2D col = hit.collider;
            if (col == null || col.isTrigger) continue;
            if (col.transform.IsChildOf(transform)) continue;
            if (hit.distance < nearest)
            {
                nearest = hit.distance;
                endPoint = hit.point;
            }
        }

        ShowAimLaser(origin, endPoint);
    }

    public void HideAimLaser()
    {
        if (aimLaser == null) return;
        aimLaser.enabled = false;
        if (aimLaser.gameObject.activeSelf)
            aimLaser.gameObject.SetActive(false);
    }

    private void ShowAimLaser(Vector2 from, Vector2 to)
    {
        if (!aimLaser.gameObject.activeSelf)
            aimLaser.gameObject.SetActive(true);
        aimLaser.enabled = true;
        aimLaser.positionCount = 2;
        aimLaser.useWorldSpace = true;
        aimLaser.SetPosition(0, new Vector3(from.x, from.y, 0f));
        aimLaser.SetPosition(1, new Vector3(to.x, to.y, 0f));
        aimLaser.startWidth = Mathf.Max(0.001f, laserStartWidth);
        aimLaser.endWidth = Mathf.Max(0.001f, laserEndWidth);
        aimLaser.startColor = laserColor;
        aimLaser.endColor = laserColor;
    }

    /// <summary>客户端收到开火广播时调用：显示一发瞬态曳光、枪口焰并点亮枪口灯光。</summary>
    public void PlayShot(Vector2 from, Vector2 to)
    {
        Vector3 shotPos = new Vector3(from.x, from.y, transform.position.z);
        Vector2 shotDelta = to - from;
        Vector2 shotDirection = shotDelta.sqrMagnitude > 0.0001f ? shotDelta.normalized : Vector2.right;
        Vector3 flashPos = shotPos + (Vector3)(shotDirection * muzzleFlashForwardOffset);

        if (tracerRoot != null && tracer != null)
        {
            if (!tracerRoot.activeSelf)
                tracerRoot.SetActive(true);
            tracer.enabled = true;
            tracer.positionCount = 2;
            tracer.useWorldSpace = true;
            tracer.SetPosition(0, new Vector3(from.x, from.y, 0f));
            tracer.SetPosition(1, new Vector3(to.x, to.y, 0f));
            tracer.startWidth = Mathf.Max(0.001f, tracerStartWidth);
            tracer.endWidth = Mathf.Max(0.001f, tracerEndWidth);
            tracer.startColor = tracerStartColor;
            tracer.endColor = tracerEndColor;
            tracerRemaining = Mathf.Max(0.01f, tracerDuration);
        }

        if (muzzleFlashRoot != null)
        {
            // 焰火 sprite 的可见像素偏左，中心前移后正好从枪口前端喷出，而不是压回枪管贴图。
            muzzleFlashRoot.transform.position = flashPos;
            SpriteRenderer flashRenderer = muzzleFlashRoot.GetComponent<SpriteRenderer>();
            if (flashRenderer != null)
                flashRenderer.flipX = to.x < from.x;

            if (muzzleFlashEffect != null)
                muzzleFlashEffect.Play();
            else if (!muzzleFlashRoot.activeSelf)
                muzzleFlashRoot.SetActive(true);
        }

        if (muzzleLight != null)
        {
            muzzleLight.transform.position = shotPos;
            muzzleLight.color = muzzleLightColor;
            muzzleLight.intensity = muzzleLightIntensity;
            muzzleLightRemaining = Mathf.Max(0.01f, muzzleLightDuration);
        }
    }

    private void HideTracer()
    {
        tracerRemaining = 0f;
        if (tracer != null)
            tracer.enabled = false;
        if (tracerRoot != null && tracerRoot.activeSelf)
            tracerRoot.SetActive(false);
    }
}
