#if UNITY_EDITOR
using System.Collections.Generic;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;

/// <summary>
/// 中文字体安装器（Editor 工具）：TMP 自带的 LiberationSans 只有拉丁字母，
/// 中文会被整片渲染成方框 —— 那不是编码坏了，是字体里根本没有这些字形。
///
/// 一键做完三件事：
///   ① 把 Assets/Art/Fonts/SimHei.ttf 生成成「动态」TMP 字体资产（用到哪个字才烘哪个字，不用预先圈字表）
///   ② 挂到 LiberationSans SDF 的回退表（缺字时自动去中文里找）
///   ③ 挂到 TMP Settings 的全局回退表（以后新建的 TMP 文本也自动生效）
///
/// 为什么用回退而不是直接替换字体：
///   直接换字体只会修好你手动改过的那几个文本，以后新加的 TMP 又是方框；
///   回退表是「按字查找」，拉丁字母继续用原字体，只有中文往下找，两边都不受影响。
///
/// 注意：SimHei.ttf 是从系统字体里拷来做开发期占位的，正式发布前换成
/// 思源黑体 / 阿里巴巴普惠体这类可商用字体（改名成 SimHei.ttf 或改下面的常量即可）。
/// </summary>
public static class ChineseFontSetup
{
    private const string FontDir = "Assets/Art/Fonts";
    private const string SourceFontPath = FontDir + "/SimHei.ttf";
    private const string FontAssetPath = FontDir + "/SimHei SDF.asset";
    private const string LiberationPath = "Assets/TextMesh Pro/Resources/Fonts & Materials/LiberationSans SDF.asset";
    private const string SettingsPath = "Assets/TextMesh Pro/Resources/TMP Settings.asset";

    [MenuItem("Tools/文字/安装中文字体（生成 + 设回退）", false, 10)]
    public static void Install()
    {
        Font font = AssetDatabase.LoadAssetAtPath<Font>(SourceFontPath);
        if (font == null)
        {
            Debug.LogError($"[中文字体] 找不到 {SourceFontPath}。" +
                           "把任意中文 TTF 命名成 SimHei.ttf 放进 Assets/Art/Fonts，再点一次这个菜单。");
            return;
        }

        TMP_FontAsset zh = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontAssetPath);
        if (zh == null)
        {
            zh = CreateFontAsset(font);
            if (zh == null) return;
            Debug.Log($"[中文字体] 已生成 {FontAssetPath}（动态图集，1024×1024，可自动扩到多张）");
        }
        else
        {
            Debug.Log($"[中文字体] {FontAssetPath} 已存在，跳过生成，只补回退表");
        }

        bool onBase = AddFallbackToFontAsset(LiberationPath, zh);
        bool onSettings = AddFallbackToTmpSettings(zh);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        string report = $"[中文字体] LiberationSans 回退：{(onBase ? "已挂" : "路径没找到")}｜" +
                        $"TMP 全局回退：{(onSettings ? "已挂" : "路径没找到")}";
        if (onBase || onSettings) Debug.Log(report + "。现在随便打开一个 TMP 文本输入中文试试。");
        else Debug.LogError(report + "。两条都没成功，说明 TextMesh Pro 资源目录被挪过位置，检查上面的常量。");
    }

    /// <summary>
    /// 生成动态字体资产并落盘。动态 = 只烘「实际用到的字」，
    /// 3500 常用字也不必预先圈进图集，省掉一圈「Character Set 该选哪个」的坑。
    /// </summary>
    private static TMP_FontAsset CreateFontAsset(Font font)
    {
        // 90 是采样点大小：SDF 只要够描边清晰就行，缩放靠 shader，不是越大越好
        TMP_FontAsset asset = TMP_FontAsset.CreateFontAsset(
            font, 90, 9, GlyphRenderMode.SDFAA, 1024, 1024,
            AtlasPopulationMode.Dynamic, true);

        if (asset == null)
        {
            Debug.LogError("[中文字体] 生成失败。选中 SimHei.ttf，把 Inspector 里 " +
                           "Font Import Settings 的 Include Font Data 勾上，Apply 后重试。");
            return null;
        }

        if (asset.atlasTextures == null || asset.atlasTextures.Length == 0 || asset.atlasTextures[0] == null)
        {
            Debug.LogError("[中文字体] 字体资产没有生成图集纹理，Unity 版本可能变动。改用菜单 " +
                           "Window > TextMeshPro > Font Asset Creator 手动生成。");
            UnityEngine.Object.DestroyImmediate(asset);
            return null;
        }

        asset.name = "SimHei SDF";
        asset.atlasTextures[0].name = "SimHei Atlas";
        if (asset.material != null) asset.material.name = "SimHei Material";

        AssetDatabase.CreateAsset(asset, FontAssetPath);
        AssetDatabase.AddObjectToAsset(asset.atlasTextures[0], asset);
        if (asset.material != null) AssetDatabase.AddObjectToAsset(asset.material, asset);

        return asset;
    }

    private static bool AddFallbackToFontAsset(string path, TMP_FontAsset zh)
    {
        TMP_FontAsset target = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(path);
        if (target == null) return false;

        List<TMP_FontAsset> table = target.fallbackFontAssetTable;
        if (table == null)
        {
            table = new List<TMP_FontAsset>();
            target.fallbackFontAssetTable = table;
        }

        if (!table.Contains(zh)) table.Add(zh);
        EditorUtility.SetDirty(target);
        return true;
    }

    /// <summary>
    /// TMP Settings 里的 m_fallbackFontAssets 是私有序列化字段，没有公开 API，
    /// 只能用 SerializedObject 改 —— 编辑器脚本里这是正规做法，不是取巧。
    /// </summary>
    private static bool AddFallbackToTmpSettings(TMP_FontAsset zh)
    {
        ScriptableObject settings = AssetDatabase.LoadAssetAtPath<ScriptableObject>(SettingsPath);
        if (settings == null) return false;

        SerializedObject so = new SerializedObject(settings);
        SerializedProperty list = so.FindProperty("m_fallbackFontAssets");
        if (list == null) return false;

        for (int i = 0; i < list.arraySize; i++)
        {
            var existing = list.GetArrayElementAtIndex(i).objectReferenceValue;
            if (existing == zh) { so.ApplyModifiedProperties(); return true; }
        }

        list.InsertArrayElementAtIndex(list.arraySize);
        list.GetArrayElementAtIndex(list.arraySize - 1).objectReferenceValue = zh;
        so.ApplyModifiedProperties();
        return true;
    }
}
#endif
