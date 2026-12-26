using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 一键生成一个独立的“2D 水景演示”场景，不改动 Main。
/// 菜单位置：Tools > 水景 2D > 创建演示场景。
/// 左侧是可点击/可落物交互的水；右侧是低扰动、强反射的镜面水。
/// 两个水池共用一条静水线和同一个反射 RIG。
/// </summary>
public static class Water2DDemoMenu
{
    private const string DemoScenePath = "Assets/Scenes/Water2DDemo.unity";
    private const string FillSpritePath = "Assets/Art/Water/WaterFill.png";
    private const string BackdropSpritePath = "Assets/Art/Water/WaterDemo_Backdrop.png";
    private const string InteractiveMaterialPath = "Assets/Art/Water/Materials/Water_Interactive.mat";
    private const string MirrorMaterialPath = "Assets/Art/Water/Materials/Water_Mirror.mat";
    private const string UnlitMaterialPath = "Assets/Art/Water/Materials/WaterDemo_Unlit.mat";

    private const float WaterCenterY = -1.52f;   // localBounds y=-0.5..0.5, surface=0.88, y-scale=4 => surface world Y=0
    private const float WaterHalfWidth = 3.5f;
    private const float WaterScaleY = 4f;

    [MenuItem("Tools/水景 2D/创建演示场景")]
    public static void CreateDemoScene()
    {
        Sprite fill = AssetDatabase.LoadAssetAtPath<Sprite>(FillSpritePath);
        Sprite backdrop = AssetDatabase.LoadAssetAtPath<Sprite>(BackdropSpritePath);
        Material interactiveMat = AssetDatabase.LoadAssetAtPath<Material>(InteractiveMaterialPath);
        Material mirrorMat = AssetDatabase.LoadAssetAtPath<Material>(MirrorMaterialPath);

        if (fill == null || backdrop == null || interactiveMat == null || mirrorMat == null)
        {
            Debug.LogError("[Water2D] 找不到演示素材，请确认 WaterFill.png / WaterDemo_Backdrop.png / 两个 Water 材质都已导入。");
            return;
        }

        if (File.Exists(DemoScenePath) &&
            !EditorUtility.DisplayDialog("覆盖演示场景？", "会重建 " + DemoScenePath + "，你在该场景里做过的修改会被清空。", "覆盖并重建", "取消"))
            return;

        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            return;

        Material unlitMat = EnsureUnlitMaterial();
        if (unlitMat == null)
        {
            Debug.LogError("[Water2D] 找不到可用的 Unlit Sprite 着色器，无法创建演示场景。");
            return;
        }

        Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        // ---- Camera ---------------------------------------------------------------
        GameObject camGo = new GameObject("Main Camera");
        camGo.tag = "MainCamera";
        camGo.transform.position = new Vector3(0f, 2.35f, -10f);
        Camera cam = camGo.AddComponent<Camera>();
        cam.orthographic = true;
        cam.orthographicSize = 5.3f;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.055f, 0.095f, 0.145f, 1f);
        cam.nearClipPlane = 0.1f;
        cam.farClipPlane = 100f;
        cam.depth = 0f;

        // ---- Reflection rig (one rig serves both pools) --------------------------
        GameObject rigGo = new GameObject("Water2D Reflection Rig");
        rigGo.transform.position = Vector3.zero;
        Water2DReflection rig = rigGo.AddComponent<Water2DReflection>();
        rig.mainCamera = cam;
        rig.surfaceY = 0f;
        rig.resolutionScale = 0.75f;
        rig.excludedLayers = 1 << LayerMask.NameToLayer("Water");
        rig.gizmoWidth = WaterHalfWidth * 4f;

        int waterLayer = LayerMask.NameToLayer("Water");
        if (waterLayer < 0)
        {
            Debug.LogError("[Water2D] 找不到 Water 图层。请先在 Tags and Layers 中创建第 4 层 Water。");
            return;
        }

        // ---- Above-water dusk backdrop -------------------------------------------
        GameObject backdropGo = new GameObject("Backdrop (above water, sorting -10)");
        backdropGo.transform.position = new Vector3(0f, 4f, 0f);
        backdropGo.transform.localScale = new Vector3(1.18f, 1f, 1f);
        SpriteRenderer backdropSr = backdropGo.AddComponent<SpriteRenderer>();
        backdropSr.sprite = backdrop;
        backdropSr.sharedMaterial = unlitMat;
        backdropSr.color = Color.white;
        backdropSr.sortingLayerName = "Default";
        backdropSr.sortingOrder = -10;

        // ---- Interactive water (left) --------------------------------------------
        GameObject interactiveGo = CreateWaterPool(
            "Water_Interactive  (click + drop box here)",
            new Vector3(-3.75f, WaterCenterY, 0f), fill, interactiveMat, unlitMat, waterLayer, cam);
        Water2DInteractive interactive = interactiveGo.AddComponent<Water2DInteractive>();
        interactive.waterRenderer = interactiveGo.GetComponent<SpriteRenderer>();
        interactive.inputCamera = cam;

        // ---- Mirror water (right) -------------------------------------------------
        CreateWaterPool(
            "Water_Mirror  (low waves, strong reflection)",
            new Vector3(3.75f, WaterCenterY, 0f), fill, mirrorMat, unlitMat, waterLayer, cam);

        // ---- A small warm arch above the mirror water -----------------------------
        Color lantern = new Color(1f, 0.84f, 0.58f, 1f);
        GameObject arch = new GameObject("Lantern Arch (reflection test)");
        arch.transform.position = new Vector3(3.75f, 0f, 0f);
        CreateTintSprite("Pillar L", arch.transform, new Vector3(-0.88f, 1.32f, 0f), new Vector3(0.32f, 2.64f, 1f), lantern, fill, unlitMat, 20);
        CreateTintSprite("Pillar R", arch.transform, new Vector3(0.88f, 1.32f, 0f), new Vector3(0.32f, 2.64f, 1f), lantern, fill, unlitMat, 20);
        CreateTintSprite("Top Beam", arch.transform, new Vector3(0f, 2.64f, 0f), new Vector3(2.08f, 0.32f, 1f), lantern, fill, unlitMat, 20);
        CreateTintSprite("Lantern", arch.transform, new Vector3(0f, 3.12f, 0f), new Vector3(0.42f, 0.42f, 1f), new Color(1f, 0.93f, 0.72f, 1f), fill, unlitMat, 21);

        // ---- Drop block for the interactive pool ----------------------------------
        GameObject drop = CreateTintSprite("DropBox (falls into the left pool)", null,
            new Vector3(-3.75f, 5.45f, 0f), new Vector3(0.66f, 0.66f, 1f),
            new Color(1f, 0.68f, 0.58f, 1f), fill, unlitMat, 22);
        Rigidbody2D rb = drop.AddComponent<Rigidbody2D>();
        rb.bodyType = RigidbodyType2D.Dynamic;
        rb.gravityScale = 1f;
        rb.mass = 1f;
        rb.constraints = RigidbodyConstraints2D.FreezeRotation;
        rb.interpolation = RigidbodyInterpolation2D.Interpolate;
        rb.collisionDetectionMode = CollisionDetectionMode2D.Continuous;
        BoxCollider2D dropCol = drop.AddComponent<BoxCollider2D>();
        dropCol.size = Vector2.one;

        // Invisible floor so the box stops under the water instead of falling forever.
        GameObject floor = new GameObject("Demo Floor (invisible, catches the drop box)");
        floor.transform.position = new Vector3(0f, -3.95f, 0f);
        BoxCollider2D floorCol = floor.AddComponent<BoxCollider2D>();
        floorCol.size = new Vector2(20f, 1f);

        EditorSceneManager.MarkSceneDirty(scene);
        AssetDatabase.SaveAssets();
        bool saved = EditorSceneManager.SaveScene(scene, DemoScenePath);
        AssetDatabase.Refresh();
        Selection.activeGameObject = rigGo;

        if (saved)
            Debug.Log("[Water2D] 演示场景已创建：" + DemoScenePath +
                      "。按 Play：左键单击左侧水面出水波，右侧可看镜面反射；橙色的方块会落入左池。");
        else
            Debug.LogError("[Water2D] 演示场景保存失败：" + DemoScenePath);
    }

    private static GameObject CreateWaterPool(string name, Vector3 position, Sprite fill, Material waterMat,
        Material unlitMat, int layer, Camera cam)
    {
        GameObject go = new GameObject(name);
        go.layer = layer;
        go.transform.position = position;
        go.transform.localScale = new Vector3(WaterHalfWidth * 2f, WaterScaleY, 1f);

        SpriteRenderer sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = fill;
        sr.sharedMaterial = waterMat;
        sr.color = Color.white;
        sr.sortingLayerName = "Default";
        sr.sortingOrder = 10;
        return go;
    }

    private static GameObject CreateTintSprite(string name, Transform parent, Vector3 localPosition, Vector3 localScale,
        Color color, Sprite fill, Material unlitMat, int sortingOrder)
    {
        GameObject go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPosition;
        go.transform.localScale = localScale;

        SpriteRenderer sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = fill;
        sr.sharedMaterial = unlitMat;
        sr.color = color;
        sr.sortingLayerName = "Default";
        sr.sortingOrder = sortingOrder;
        return go;
    }

    private static Material EnsureUnlitMaterial()
    {
        Material mat = AssetDatabase.LoadAssetAtPath<Material>(UnlitMaterialPath);
        if (mat != null)
            return mat;

        Shader shader = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default");
        if (shader == null)
            shader = Shader.Find("Sprites/Default");
        if (shader == null)
            return null;

        mat = new Material(shader);
        mat.name = "WaterDemo_Unlit";
        AssetDatabase.CreateAsset(mat, UnlitMaterialPath);
        return mat;
    }
}
