using TMPro;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;

/// <summary>
/// 本项目的像素字体入口：Fusion Pixel 12px（简体中文）。
/// IMGUI 直接用导入后的 Font；TMP 在运行时按 12px 采样动态生成字体资产，
/// 这样既有的 TextMeshPro 组件和飘字预制体不用手工改字体引用。
/// </summary>
public static class PixelFont
{
    private const string ResourcePath = "Fonts/FusionPixel12";
    private static Font guiFont;
    private static TMP_FontAsset tmpFontAsset;
    private static bool warned;

    public static Font Gui
    {
        get
        {
            if (guiFont == null)
            {
                guiFont = Resources.Load<Font>(ResourcePath);
                if (guiFont == null) WarnMissingOnce();
            }
            return guiFont;
        }
    }

    public static TMP_FontAsset Tmp
    {
        get
        {
            if (tmpFontAsset != null) return tmpFontAsset;

            Font source = Gui;
            if (source == null) return null;

            tmpFontAsset = TMP_FontAsset.CreateFontAsset(
                source, 12, 1, GlyphRenderMode.SDFAA, 1024, 1024,
                AtlasPopulationMode.Dynamic, true);
            if (tmpFontAsset == null)
            {
                WarnMissingOnce();
                return null;
            }

            tmpFontAsset.name = "FusionPixel12 (Runtime SDF)";
            tmpFontAsset.hideFlags = HideFlags.HideAndDontSave;
            return tmpFontAsset;
        }
    }

    public static void Apply(GUIStyle style)
    {
        Font font = Gui;
        if (style != null && font != null) style.font = font;
    }

    public static void Apply(TMP_Text text)
    {
        TMP_FontAsset font = Tmp;
        if (text != null && font != null) text.font = font;
    }

    private static void WarnMissingOnce()
    {
        if (warned) return;
        warned = true;
        Debug.LogWarning("[PixelFont] 像素字体加载失败，将回退到原字体：" + ResourcePath);
    }
}
