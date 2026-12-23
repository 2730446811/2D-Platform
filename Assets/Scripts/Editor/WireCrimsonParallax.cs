using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// 视差层接线（修复拖拽错位）：
///   1. 删除误拖进 Scene 的 4 个图片物体（01_远景_far / 02_中景_mid_透明 / 03_剪影_透明 / 04_近景_near_透明）；
///   2. 给 BG_Far / BG_Mid / BG_Sil / BG_Near 赋 sprite，Sorting Layer = BackGround，Order = 1/2/3/4；
///   3. 重新启用 ParallaxLayer（之前因缺 sprite 被自动停用），速度 0.10/0.35/0.55/0.90，开 repeatX；
///   4. 保存场景。
/// 菜单：Tools ▸ 背景 ▸ 接线视差层
public static class WireCrimsonParallax
{
    const string Folder = "Assets/Art/Sprites/Environment/Crimson48/Backgrounds";

    struct LayerDef
    {
        public string path;
        public string objName;
        public int order;
        public float speed;
        public LayerDef(string p, string n, int o, float s) { path = p; objName = n; order = o; speed = s; }
    }

    static readonly LayerDef[] Layers =
    {
        new LayerDef(Folder + "/01_远景_far.png",       "BG_Far",  1, 0.10f),
        new LayerDef(Folder + "/02_中景_mid_透明.png",  "BG_Mid",  2, 0.35f),
        new LayerDef(Folder + "/03_剪影_透明.png",      "BG_Sil",  3, 0.55f),
        new LayerDef(Folder + "/04_近景_near_透明.png", "BG_Near", 4, 0.90f),
    };

    static readonly string[] DraggedObjects =
    {
        "01_远景_far", "02_中景_mid_透明", "03_剪影_透明", "04_近景_near_透明",
    };

    [MenuItem("Tools/背景/接线视差层", false, 211)]
    private static void Wire()
    {
        if (EditorApplication.isPlaying)
        {
            EditorUtility.DisplayDialog("先停掉 Play", "请退出 Play 模式再操作。", "好");
            return;
        }

        int deleted = 0;
        foreach (var n in DraggedObjects)
        {
            var go = GameObject.Find(n);
            if (go != null) { Object.DestroyImmediate(go); deleted++; }
        }

        int wired = 0;
        foreach (var L in Layers)
        {
            var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(L.path);
            if (sprite == null)
            {
                Debug.LogError("[视差接线] 找不到 sprite：" + L.path + "（确认图片在 Backgrounds 文件夹且已导入完成）");
                continue;
            }
            var go = GameObject.Find(L.objName);
            if (go == null)
            {
                Debug.LogError("[视差接线] 场景里找不到物体：" + L.objName);
                continue;
            }
            var sr = go.GetComponent<SpriteRenderer>();
            if (sr == null) sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = sprite;
            sr.sortingLayerName = "BackGround";
            sr.sortingOrder = L.order;

            var px = go.GetComponent<ParallaxLayer>();
            if (px == null) px = go.AddComponent<ParallaxLayer>();
            px.parallaxX = L.speed;
            px.repeatX = true;
            px.fitToView = true;
            px.enabled = true;
            wired++;
        }

        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        EditorSceneManager.SaveOpenScenes();
        Debug.Log("[视差接线] 完成：删除拖拽物体 " + deleted + " 个，接好 " + wired + " 层（BackGround 排序层 Order 1-4，ParallaxLayer 已启用，场景已保存）。");
    }
}