using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;

/// <summary>
/// 给本场景的背景瓦片层批量挂 TilemapParallaxLayer。
/// 菜单在 Tools ▸ 背景 ▸ 瓦片视差 下。
/// </summary>
public static class WireTilemapParallax
{
    // 只给纯装饰 Tilemap 用的建议起始值（之后在 Inspector 里随便调）。
    private static readonly (string name, float parallaxX)[] SuggestedLayers =
    {
        ("BackGround", 0.15f),
        ("BackGround1", 0.30f),
        ("BackGround2", 0.45f),
        ("PlayerBackGround2", 1.10f),
    };

    [MenuItem("Tools/背景/瓦片视差/自动接线 4 个背景层", false, 211)]
    private static void WireSceneLayers()
    {
        if (!CanEditInEditMode()) return;

        Scene activeScene = SceneManager.GetActiveScene();
        var targets = new List<GameObject>();
        Tilemap[] all = Object.FindObjectsByType<Tilemap>(FindObjectsInactive.Exclude);

        foreach ((string layerName, float _) in SuggestedLayers)
        {
            foreach (Tilemap tm in all)
            {
                if (tm != null && tm.gameObject.scene == activeScene && tm.gameObject.name == layerName)
                {
                    targets.Add(tm.gameObject);
                }
            }
        }

        if (targets.Count == 0)
        {
            EditorUtility.DisplayDialog("瓦片视差接线",
                "当前场景里没找到 BackGround / BackGround1 / BackGround2 / PlayerBackGround2 这几个 Tilemap。\n" +
                "请先选中对应的 Tilemap，再用「接线选中的 Tilemap」。", "好");
            return;
        }

        Wire(targets.ToArray());
    }

    [MenuItem("Tools/背景/瓦片视差/接线选中的 Tilemap", false, 212)]
    private static void WireSelectedTilemaps()
    {
        if (!CanEditInEditMode()) return;

        GameObject[] selected = Selection.gameObjects;
        if (selected == null || selected.Length == 0)
        {
            EditorUtility.DisplayDialog("瓦片视差接线",
                "先在 Hierarchy 里选中要挂视差的背景 Tilemap（例如 BackGround1），再点这个菜单。\n" +
                "不要选 ForeGround / Spike 这类有碰撞的场地层。", "好");
            return;
        }

        Wire(selected);
    }

    private static void Wire(GameObject[] targets)
    {
        var lines = new List<string>();
        int wired = 0;
        int added = 0;

        foreach (GameObject go in targets)
        {
            if (go == null) continue;

            if (!go.scene.IsValid() || !go.scene.isLoaded)
            {
                lines.Add("跳过「" + go.name + "」：不是已打开场景里的物体。");
                continue;
            }

            if (go.GetComponent<Tilemap>() == null)
            {
                lines.Add("跳过「" + go.name + "」：这个物体上没有 Tilemap 组件。");
                continue;
            }

            // 场地层的碰撞体必须留在世界里：不自动挂到 ForeGround / Spike 等层上。
            if (go.GetComponentsInChildren<Collider2D>(true).Length > 0)
            {
                lines.Add("跳过「" + go.name + "」：它是带碰撞体的场地层，视差只给纯装饰背景层。");
                continue;
            }

            TilemapParallaxLayer layer = go.GetComponent<TilemapParallaxLayer>();
            bool isNew = layer == null;
            if (isNew)
            {
                layer = Undo.AddComponent<TilemapParallaxLayer>(go);
                if (layer == null)
                {
                    lines.Add("跳过「" + go.name + "」：添加 TilemapParallaxLayer 失败。");
                    continue;
                }
            }

            // 已经有组件的层不覆盖用户调过的数值。
            if (isNew)
            {
                Undo.RecordObject(layer, "设置瓦片视差建议值");
                foreach ((string layerName, float parallaxX) in SuggestedLayers)
                {
                    if (layerName == go.name)
                    {
                        layer.parallaxX = parallaxX;
                        layer.parallaxY = 0f;
                        break;
                    }
                }
            }

            EditorUtility.SetDirty(layer);
            wired++;
            if (isNew) added++;
            lines.Add((isNew ? "已加" : "已有") + "「" + go.name + "」：parallaxX = " + layer.parallaxX.ToString("0.00"));
        }

        if (wired > 0)
        {
            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
        }

        lines.Add("");
        lines.Add(wired > 0
            ? "完成：" + wired + " 层已接好（新增 " + added + " 个组件）。场景已标脏，Ctrl+S 保存；Ctrl+Z 可撤销。停止 / 进入 Play 后走两步看看效果。"
            : "没有改动任何层。");

        string message = string.Join("\n", lines);
        Debug.Log("[WireTilemapParallax] " + message);
        EditorUtility.DisplayDialog("瓦片视差接线", message, "好");
    }

    private static bool CanEditInEditMode()
    {
        if (!EditorApplication.isPlayingOrWillChangePlaymode) return true;

        EditorUtility.DisplayDialog("先退出 Play 模式",
            "当前正在 Play / 正在进入 Play 模式。\n请先停止 Play，再运行这个菜单——Play 模式下改场景不会保存。", "好");
        return false;
    }
}
