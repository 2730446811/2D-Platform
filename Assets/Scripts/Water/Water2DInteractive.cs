using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// 给一块使用 Crimson48/Water2D 材质的水面加上“可互动的水波”。
/// 脚本在 CPU 上跑一条 1D 水波模拟（约 128 个采样点），把高度写进一张 1 像素高的
/// 临时 Texture2D，再通过 MaterialPropertyBlock 的 _RippleTex 交给着色器。
///
/// 手动装配：
///   1. 水面 SpriteRenderer 的 Material 选 Water_Interactive。
///   2. 挂上本组件。没有碰撞体时，运行时会自动加一个触发用的 BoxCollider2D。
///   3. 进入 Play 后按左键点水面，或者让带 Rigidbody2D 的角色/物体落进去。
/// 镜面水（Water_Mirror）不要挂本组件，它保持近乎静止才有“镜面”的感觉。
/// </summary>
[AddComponentMenu("Water 2D/Water 2D Interactive")]
[DisallowMultipleComponent]
[RequireComponent(typeof(SpriteRenderer))]
public class Water2DInteractive : MonoBehaviour
{
    [Header("引用（留空会在运行时自动获取）")]
    public SpriteRenderer waterRenderer;
    public Camera inputCamera;

    [Header("水波模拟")]
    [Range(32, 256)]
    [Tooltip("横向采样点数量。128 足够；越大越平滑，也越贵。")]
    public int sampleCount = 128;

    [Range(4f, 60f)]
    [Tooltip("波速，单位=采样格/秒。24~36 比较好玩；越小越慢。")]
    public float waveSpeed = 30f;

    [Range(0f, 8f)]
    [Tooltip("每秒衰减速度。0=一直在晃；1.1≈两三秒内安静下来。")]
    public float damping = 1.1f;

    [Header("鼠标 / 触摸点击")]
    public bool rippleOnClick = true;

    [Range(0f, 3f)]
    [Tooltip("点击时给水面的冲量。1 是明显的波纹，2 很大。")]
    public float clickStrength = 1.1f;

    [Range(0.01f, 0.3f)]
    [Tooltip("点击波纹的宽度，单位=水面宽度的比例。")]
    public float clickRadius = 0.055f;

    [Header("物体撞水")]
    public bool rippleOnCollision = true;

    public float collisionBaseStrength = 0.35f;

    [Tooltip("撞水物体的速度越大，冲量越大。")]
    public float collisionStrengthPerSpeed = 0.06f;

    public float collisionMaxStrength = 1.6f;

    [Range(0.01f, 0.3f)]
    public float collisionRadius = 0.075f;

    [Tooltip("水面上没有 Collider2D 时，运行时自动加一个 Is Trigger 的 BoxCollider2D。")]
    public bool addTriggerIfMissing = true;

    private SpriteRenderer spriteRenderer;
    private Texture2D rippleTexture;
    private MaterialPropertyBlock propertyBlock;
    private Color[] pixels;
    private float[] heights;
    private float[] velocities;

    private bool warningLogged;
    private float nextWakeTime;

    private static readonly int RippleTexId = Shader.PropertyToID("_RippleTex");

    private void OnEnable()
    {
        spriteRenderer = waterRenderer != null ? waterRenderer : GetComponent<SpriteRenderer>();
        if (spriteRenderer == null)
            return;

        InitSimulation();
        EnsureTriggerCollider();
    }

    private void OnDisable()
    {
        if (spriteRenderer != null)
            spriteRenderer.SetPropertyBlock(null);

        if (rippleTexture != null)
        {
            Destroy(rippleTexture);
            rippleTexture = null;
        }

        heights = null;
        velocities = null;
        pixels = null;
    }

    private void Update()
    {
        if (spriteRenderer == null)
            return;

        if (heights == null || heights.Length != Mathf.Clamp(sampleCount, 32, 256))
            InitSimulation();

        if (rippleOnClick)
            HandlePointer();

        float dt = Mathf.Min(Time.deltaTime, 0.05f);
        if (dt <= 0f)
            return;

        int steps = Mathf.Clamp(Mathf.CeilToInt(dt / 0.0083333f), 1, 8);
        float stepDt = dt / steps;
        bool active = false;

        for (int s = 0; s < steps; s++)
            active |= Simulate(stepDt);

        if (active)
            UploadRippleTexture();
    }

    private void InitSimulation()
    {
        sampleCount = Mathf.Clamp(sampleCount, 32, 256);

        heights = new float[sampleCount];
        velocities = new float[sampleCount];
        pixels = new Color[sampleCount];

        if (rippleTexture != null)
            Destroy(rippleTexture);

        rippleTexture = new Texture2D(sampleCount, 1, TextureFormat.RGBA32, false, true);
        rippleTexture.name = "Water2D Ripple (runtime)";
        rippleTexture.hideFlags = HideFlags.HideAndDontSave;
        rippleTexture.filterMode = FilterMode.Bilinear;
        rippleTexture.wrapMode = TextureWrapMode.Clamp;
        rippleTexture.anisoLevel = 0;

        if (propertyBlock == null)
            propertyBlock = new MaterialPropertyBlock();
        else
            propertyBlock.Clear();

        propertyBlock.SetTexture(RippleTexId, rippleTexture);
        spriteRenderer.SetPropertyBlock(propertyBlock);

        UploadRippleTexture();
    }

    private bool Simulate(float dt)
    {
        int n = heights.Length;
        float c2 = waveSpeed * waveSpeed;
        float damp = Mathf.Exp(-damping * dt);

        for (int i = 1; i < n - 1; i++)
        {
            float acceleration = c2 * (heights[i - 1] + heights[i + 1] - 2f * heights[i]);
            velocities[i] = (velocities[i] + acceleration * dt) * damp;
        }

        bool active = false;
        for (int i = 1; i < n - 1; i++)
        {
            heights[i] += velocities[i] * dt;

            if (heights[i] > 1f)
            {
                heights[i] = 1f;
                velocities[i] = 0f;
            }
            else if (heights[i] < -1f)
            {
                heights[i] = -1f;
                velocities[i] = 0f;
            }

            if (Mathf.Abs(heights[i]) > 0.0001f || Mathf.Abs(velocities[i]) > 0.0001f)
                active = true;
            else
            {
                heights[i] = 0f;
                velocities[i] = 0f;
            }
        }

        heights[0] = 0f;
        heights[n - 1] = 0f;
        velocities[0] = 0f;
        velocities[n - 1] = 0f;
        return active;
    }

    private void UploadRippleTexture()
    {
        if (rippleTexture == null || heights == null)
            return;

        for (int i = 0; i < heights.Length; i++)
        {
            float e = Mathf.Clamp01(heights[i] * 0.5f + 0.5f);
            pixels[i] = new Color(e, e, e, 1f);
        }

        rippleTexture.SetPixels(pixels);
        rippleTexture.Apply(false, false);
    }

    /// <summary>在归一化的横向位置（0=左边缘，1=右边缘）添加一个水波冲量。</summary>
    public void AddRipple(float normalizedX, float strength, float radius = 0.055f)
    {
        if (spriteRenderer == null)
            spriteRenderer = waterRenderer != null ? waterRenderer : GetComponent<SpriteRenderer>();
        if (spriteRenderer == null)
            return;

        if (heights == null || heights.Length != Mathf.Clamp(sampleCount, 32, 256))
            InitSimulation();

        int n = heights.Length;
        float center = Mathf.Clamp01(normalizedX) * (n - 1);
        float radiusInCells = Mathf.Max(1f, radius * (n - 1));

        for (int i = 1; i < n - 1; i++)
        {
            float d = Mathf.Abs(i - center) / radiusInCells;
            if (d >= 1f)
                continue;

            float w = Mathf.Cos(d * Mathf.PI * 0.5f);
            velocities[i] += strength * w * w;
        }
    }

    /// <summary>用世界坐标的 X 找水面上的归一化位置，并添加水波。</summary>
    public void AddRippleAtWorldX(float worldX, float strength, float radius = 0.055f)
    {
        if (spriteRenderer == null)
            return;

        Vector3 local = transform.InverseTransformPoint(new Vector3(worldX, transform.position.y, transform.position.z));
        Bounds b = spriteRenderer.localBounds;
        float u = Mathf.InverseLerp(b.min.x, b.max.x, local.x);
        AddRipple(u, strength, radius);
    }

    private void HandlePointer()
    {
        Vector2 screenPosition;
#if ENABLE_INPUT_SYSTEM
        if (Mouse.current == null || !Mouse.current.leftButton.wasPressedThisFrame)
            return;
        screenPosition = Mouse.current.position.ReadValue();
#else
        if (!Input.GetMouseButtonDown(0))
            return;
        screenPosition = Input.mousePosition;
#endif

        Camera cam = inputCamera != null ? inputCamera : Camera.main;
        if (cam == null || spriteRenderer == null)
            return;

        float depth = Mathf.Abs(cam.transform.position.z - transform.position.z);
        Vector3 world = cam.ScreenToWorldPoint(new Vector3(screenPosition.x, screenPosition.y, depth));
        Vector3 local = transform.InverseTransformPoint(world);
        Bounds b = spriteRenderer.localBounds;

        if (local.x < b.min.x || local.x > b.max.x)
            return;

        float level = GetSurfaceLevel();
        float surfaceLocalY = Mathf.Lerp(b.min.y, b.max.y, level);
        if (local.y < b.min.y || local.y > surfaceLocalY)
            return;

        float u = Mathf.InverseLerp(b.min.x, b.max.x, local.x);
        AddRipple(u, clickStrength, clickRadius);
    }

    private void EnsureTriggerCollider()
    {
        if (!rippleOnCollision || !addTriggerIfMissing)
            return;

        Collider2D col = GetComponent<Collider2D>();
        if (col == null)
        {
            BoxCollider2D box = gameObject.AddComponent<BoxCollider2D>();
            box.isTrigger = true;
            Bounds b = spriteRenderer.localBounds;
            float surfaceLocalY = Mathf.Lerp(b.min.y, b.max.y, GetSurfaceLevel());
            box.offset = new Vector2(b.center.x, (b.min.y + surfaceLocalY) * 0.5f);
            box.size = new Vector2(b.size.x, surfaceLocalY - b.min.y);
            return;
        }

        if (!col.isTrigger && !warningLogged)
        {
            warningLogged = true;
            Debug.LogWarning("[Water2DInteractive] 水面已有未勾选 Is Trigger 的 Collider2D，" +
                             "它不会触发落水波纹。请勾上 Is Trigger，或删掉它让脚本自动创建。", this);
        }
    }

    private void OnTriggerEnter2D(Collider2D other)
    {
        if (!rippleOnCollision || other == null || other.gameObject == gameObject)
            return;

        if (other.gameObject.layer == gameObject.layer)
            return;

        float speed = 0f;
        Rigidbody2D body = other.attachedRigidbody;
        if (body != null)
            speed = body.linearVelocity.magnitude;

        float strength = Mathf.Clamp(collisionBaseStrength + speed * collisionStrengthPerSpeed,
                                      collisionBaseStrength, collisionMaxStrength);

        AddRippleAtWorldX(other.bounds.center.x, strength, collisionRadius);
    }

    private void OnTriggerStay2D(Collider2D other)
    {
        if (!rippleOnCollision || other == null || other.gameObject.layer == gameObject.layer)
            return;
        if (Time.time < nextWakeTime)
            return;

        Rigidbody2D body = other.attachedRigidbody;
        if (body == null)
            return;

        Vector2 velocity = body.linearVelocity;
        if (Mathf.Abs(velocity.x) < 0.6f)
            return;

        nextWakeTime = Time.time + 0.12f;
        float wakeStrength = Mathf.Clamp(Mathf.Abs(velocity.x) * 0.05f + 0.12f, 0.12f, 0.6f);
        float wakeX = body.position.x - Mathf.Sign(velocity.x) * 0.2f;
        AddRippleAtWorldX(wakeX, wakeStrength, collisionRadius * 1.25f);
    }

    /// <summary>从水面材质上读“静水线在本地包围盒中的归一化高度”。</summary>
    public float GetSurfaceLevel()
    {
        if (spriteRenderer == null)
            spriteRenderer = GetComponent<SpriteRenderer>();
        Material mat = spriteRenderer != null ? spriteRenderer.sharedMaterial : null;
        return mat != null ? mat.GetFloat("_SurfaceLevel") : 0.88f;
    }

    /// <summary>静水线在世界空间里的 Y，配合 Water2DReflection.surfaceY 使用。</summary>
    public float GetSurfaceWorldY()
    {
        if (spriteRenderer == null)
            spriteRenderer = GetComponent<SpriteRenderer>();
        if (spriteRenderer == null)
            return transform.position.y;

        Bounds b = spriteRenderer.localBounds;
        float y = Mathf.Lerp(b.min.y, b.max.y, GetSurfaceLevel());
        return transform.TransformPoint(new Vector3(b.center.x, y, 0f)).y;
    }

    private void OnDrawGizmosSelected()
    {
        SpriteRenderer sr = waterRenderer != null ? waterRenderer : GetComponent<SpriteRenderer>();
        if (sr == null)
            return;

        Bounds b = sr.localBounds;
        float y = Mathf.Lerp(b.min.y, b.max.y, GetSurfaceLevel());
        Vector3 a = transform.TransformPoint(new Vector3(b.min.x, y, 0f));
        Vector3 c = transform.TransformPoint(new Vector3(b.max.x, y, 0f));
        Gizmos.color = Color.cyan;
        Gizmos.DrawLine(a, c);
    }
}
