using UnityEngine;
using UnityEngine.Rendering.Universal;

/// <summary>
/// 2D 平面镜反射：在运行期间自动创建一台“镜像相机”，把水面以上的场景渲染到一张
/// RenderTexture，再把这张图交给 Crimson48/Water2D 着色器采样。
///
/// 用法：在场景里建一个空物体（例如 WaterReflection），挂上本组件，
/// 把 Main Camera 拖进来，Surface Y 填“静水面”的世界 Y。所有与它同一条水线的水面共用这一次反射。
/// 水面的 GameObject 请放在 Water 层（第 4 层），默认 Excluded Layers 会把它排除，防止水面照到自己。
/// 镜像相机是运行时创建的临时物体，不会保存进场景，也不会干扰 Camera.main。
/// </summary>
[AddComponentMenu("Water 2D/Water 2D Reflection Rig")]
[DisallowMultipleComponent]
[DefaultExecutionOrder(400)]
public class Water2DReflection : MonoBehaviour
{
    [Header("相机与镜面")]
    [Tooltip("一般不用拖：留空时运行时自动用 Camera.main。")]
    public Camera mainCamera;

    [Tooltip("静水面的世界坐标 Y。左右两个水池放在同一条水线时，共用这一个反射即可。")]
    public float surfaceY = 0f;

    [Header("反射贴图")]
    [Range(0.25f, 1f)]
    [Tooltip("反射贴图相对屏幕的分辨率。0.5 = 半分辨率，最省；1 = 全分辨率。")]
    public float resolutionScale = 0.5f;

    [Tooltip("镜像相机不渲染的层。默认跳过 Water(4)，避免水面反射自己。")]
    public LayerMask excludedLayers = 1 << 4;

    [Header("Scene View 参考线")]
    [Tooltip("只在 Scene 视图选中本物体时画的参考线长度，不影响游戏。")]
    public float gizmoWidth = 16f;

    private const string ReflectionTextureName = "_WaterReflectionTex";

    private Camera reflectionCamera;
    private RenderTexture reflectionTexture;
    private int textureWidth;
    private int textureHeight;

    private void OnEnable()
    {
        ResolveMainCamera();
        EnsureReflectionCamera();
    }

    private void OnDisable()
    {
        if (reflectionCamera != null)
        {
            reflectionCamera.enabled = false;
            reflectionCamera.targetTexture = null;
            Destroy(reflectionCamera.gameObject);
            reflectionCamera = null;
        }

        ReleaseTexture();
        Shader.SetGlobalTexture(ReflectionTextureName, null);
        Shader.SetGlobalFloat("_WaterReflectionAvailable", 0f);
    }

    private void LateUpdate()
    {
        if (reflectionCamera == null || mainCamera == null)
        {
            ResolveMainCamera();
            EnsureReflectionCamera();
        }

        if (reflectionCamera == null)
            return;

        if (mainCamera == null || !mainCamera.isActiveAndEnabled)
        {
            reflectionCamera.enabled = false;
            Shader.SetGlobalFloat("_WaterReflectionAvailable", 0f);
            return;
        }

        UpdateReflection();
    }

    private void ResolveMainCamera()
    {
        if (mainCamera == null)
            mainCamera = Camera.main;
    }

    private void EnsureReflectionCamera()
    {
        if (reflectionCamera != null)
            return;

        var go = new GameObject("Water2D Reflection Camera (runtime)");
        go.hideFlags = HideFlags.HideAndDontSave;
        go.SetActive(false);

        reflectionCamera = go.AddComponent<Camera>();
        reflectionCamera.enabled = false;
        reflectionCamera.depth = -11f;

        var data = reflectionCamera.GetUniversalAdditionalCameraData();
        data.renderType = CameraRenderType.Base;
        data.renderPostProcessing = false;
        data.antialiasing = AntialiasingMode.None;
        data.dithering = false;
        data.stopNaN = false;
        data.renderShadows = false;
        data.requiresDepthOption = CameraOverrideOption.Off;
        data.requiresColorOption = CameraOverrideOption.Off;

        go.SetActive(true);
    }

    private void UpdateReflection()
    {
        if (reflectionCamera == null)
            return;

        ResolveMainCamera();
        if (mainCamera == null)
            return;

        EnsureTexture();
        if (reflectionTexture == null)
            return;

        CopyCameraSettings();

        // 镜像相机位于水平面的另一侧，旋转保持一致；输出到 RT 后由着色器把 screen UV 的 Y 翻转。
        Vector3 p = mainCamera.transform.position;
        reflectionCamera.transform.SetPositionAndRotation(
            new Vector3(p.x, 2f * surfaceY - p.y, p.z),
            mainCamera.transform.rotation);

        reflectionCamera.targetTexture = reflectionTexture;
        reflectionCamera.enabled = true;

        Shader.SetGlobalTexture(ReflectionTextureName, reflectionTexture);
        Shader.SetGlobalFloat("_WaterReflectionAvailable", 1f);
    }

    private void CopyCameraSettings()
    {
        reflectionCamera.orthographic = mainCamera.orthographic;
        reflectionCamera.orthographicSize = mainCamera.orthographicSize;
        reflectionCamera.fieldOfView = mainCamera.fieldOfView;
        reflectionCamera.nearClipPlane = mainCamera.nearClipPlane;
        reflectionCamera.farClipPlane = mainCamera.farClipPlane;
        reflectionCamera.aspect = mainCamera.aspect;
        reflectionCamera.rect = new Rect(0f, 0f, 1f, 1f);
        reflectionCamera.clearFlags = mainCamera.clearFlags;
        reflectionCamera.backgroundColor = mainCamera.backgroundColor;
        reflectionCamera.cullingMask = mainCamera.cullingMask & ~excludedLayers.value;
        reflectionCamera.useOcclusionCulling = false;
        reflectionCamera.allowHDR = false;
        reflectionCamera.allowMSAA = false;
        reflectionCamera.depth = mainCamera.depth - 10f;
    }

    private void EnsureTexture()
    {
        int w = Mathf.Max(1, mainCamera.pixelWidth);
        int h = Mathf.Max(1, mainCamera.pixelHeight);
        if (w <= 1 || h <= 1)
        {
            w = Mathf.Max(1, Screen.width);
            h = Mathf.Max(1, Screen.height);
        }

        int newWidth = Mathf.Max(64, Mathf.RoundToInt(w * Mathf.Clamp(resolutionScale, 0.25f, 1f)));
        int newHeight = Mathf.Max(64, Mathf.RoundToInt(h * Mathf.Clamp(resolutionScale, 0.25f, 1f)));

        if (reflectionTexture != null && textureWidth == newWidth && textureHeight == newHeight)
            return;

        ReleaseTexture();

        reflectionTexture = new RenderTexture(newWidth, newHeight, 24, RenderTextureFormat.Default, RenderTextureReadWrite.Default);
        reflectionTexture.name = "Water2D Reflection RT";
        reflectionTexture.hideFlags = HideFlags.HideAndDontSave;
        reflectionTexture.filterMode = FilterMode.Bilinear;
        reflectionTexture.wrapMode = TextureWrapMode.Clamp;
        reflectionTexture.useMipMap = false;
        reflectionTexture.autoGenerateMips = false;
        reflectionTexture.Create();

        textureWidth = newWidth;
        textureHeight = newHeight;
    }

    private void ReleaseTexture()
    {
        if (reflectionTexture == null)
            return;

        if (reflectionCamera != null)
            reflectionCamera.targetTexture = null;

        reflectionTexture.Release();
        Destroy(reflectionTexture);
        reflectionTexture = null;
        textureWidth = 0;
        textureHeight = 0;
    }

    private void OnValidate()
    {
        resolutionScale = Mathf.Clamp(resolutionScale, 0.25f, 1f);
        gizmoWidth = Mathf.Max(0.1f, gizmoWidth);
    }

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(0.25f, 0.9f, 1f, 0.9f);
        float half = gizmoWidth * 0.5f;
        Gizmos.DrawLine(transform.position + new Vector3(-half, surfaceY - transform.position.y, 0f),
                        transform.position + new Vector3(half, surfaceY - transform.position.y, 0f));
    }
}
