using UnityEditor;
using UnityEngine;

/// 把场景里已经调好的平台存成预制体，之后拖进关卡就能直接用。
/// 存完场景里那个物体会变成预制体实例：以后改预制体，已摆放的所有平台一起跟着变。
///
/// 破坏性改动之前都会先停手（运行时、已经是实例、已有同名资产），不会悄悄覆盖。
/// 菜单：Tools ▸ 平台 ▸ 存成可复用预制体
public static class PlatformPrefabMaker
{
    const string FOLDER = "Assets/Prefabs/Environment";

    [MenuItem("Tools/平台/存成可复用预制体", false, 200)]
    private static void SaveAll()
    {
        if (EditorApplication.isPlaying)
        {
            EditorUtility.DisplayDialog("先停掉 Play",
                "运行时保存预制体会把运行中的临时改动一起写进资产。先退出 Play 再点。", "好");
            return;
        }

        int count = 0;
        count += SaveOne<MovingPlatform>("MovingPlatform");
        count += SaveOne<OneWayPlatform>("OneWayPlatform");

        if (count == 0)
        {
            Debug.Log("[平台预制体] 没有新存的东西：场景里没找到平台，或者它们已经是预制体实例了。");
            return;
        }

        AssetDatabase.SaveAssets();
        Debug.Log($"[平台预制体] 完成 {count} 个 → {FOLDER}。以后从 Project 拖进关卡即可，" +
                  $"改预制体会同步到所有已摆放的实例。");
    }

    /// <summary>存一种平台。返回 1 = 新存了，0 = 没动。</summary>
    private static int SaveOne<T>(string prefabName) where T : Component
    {
        // 6.6 起 FindObjectsSortMode 废弃：不带排序参数的版本就是不排序，等价于旧 None。
        // 这里必须 Include，否则只有预制体实例、且被禁用的平台会漏掉。
        var found = Object.FindObjectsByType<T>(FindObjectsInactive.Include);
        if (found.Length == 0) return 0;

        GameObject go = found[0].gameObject;

        if (PrefabUtility.IsPartOfPrefabAsset(go))
        {
            Debug.LogWarning($"[平台预制体] {go.name} 是预制体资产里的物体，跳过。");
            return 0;
        }

        // 已经是实例就不用再存一次，改那份预制体即可
        if (PrefabUtility.IsPartOfPrefabInstance(go))
        {
            var src = PrefabUtility.GetCorrespondingObjectFromOriginalSource(go);
            Debug.Log($"[平台预制体] {go.name} 已经是预制体实例（{AssetDatabase.GetAssetPath(src)}），跳过。");
            return 0;
        }

        string path = $"{FOLDER}/{prefabName}.prefab";

        if (AssetDatabase.LoadAssetAtPath<GameObject>(path) != null &&
            !EditorUtility.DisplayDialog("已存在同名预制体",
                $"{path} 已存在。用场景里这个覆盖它吗？", "覆盖", "跳过"))
            return 0;

        EnsureFolder();   // 真要存的时候才建目录，别空跑就留一个空文件夹

        PrefabUtility.SaveAsPrefabAssetAndConnect(go, path, InteractionMode.UserAction);
        var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (asset != null) EditorGUIUtility.PingObject(asset);

        Debug.Log($"[平台预制体] {go.name} → {path}（场景里的这个已成为实例）");
        return 1;
    }

    private static void EnsureFolder()
    {
        if (AssetDatabase.IsValidFolder(FOLDER)) return;

        string parent = System.IO.Path.GetDirectoryName(FOLDER).Replace('\\', '/');
        AssetDatabase.CreateFolder(parent, System.IO.Path.GetFileName(FOLDER));
    }
}
