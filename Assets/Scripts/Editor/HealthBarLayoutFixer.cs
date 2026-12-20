using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

/// 血条适配任意分辨率。
///
/// 换 Game 视图分辨率血条就消失，根因两条：
///   1. 血条锚在屏幕中心 (0.5, 0.5)，位置却是 -1008 / +685 的固定像素偏移。
///      窗口一变，中心点跟着移动，血条就一起跑出屏幕 —— 分辨率越远离首次设置的值越容易看不见。
///   2. CanvasScaler 是 Constant Pixel Size，UI 根本不随分辨率缩放。
///
/// 本工具做四件事：
///   ① 外框锚到屏幕左上角，位置固定 (40, -40)，以后换任何分辨率都贴在同一个角落
///   ② 把填充条和文字收进外框（现在是三个平行兄弟节点，各自独立定位，必然错位）
///   ③ 填充条改成拉伸锚点，外框尺寸变了它也跟得上
///   ④ CanvasScaler 改成按 1920×1080 缩放、高度优先
///
/// 可反复执行（幂等），支持 Ctrl+Z 撤销。
public static class HealthBarLayoutFixer
{
    const string MenuPath = "Tools/UI/血条适配全分辨率";

    [MenuItem(MenuPath)]
    static void Fix()
    {
        if (EditorApplication.isPlaying)
        {
            Debug.LogError("[血条适配] 请先停止 Play 模式，否则改动不会保存到场景。");
            return;
        }

        var ctrl = Object.FindAnyObjectByType<PlayerHealthBar>();
        if (ctrl == null)
        {
            Debug.LogError("[血条适配] 场景里找不到 PlayerHealthBar 组件。先把血条脚本挂到 Canvas（或 HealthBar）上。");
            return;
        }

        if (ctrl.fillImage == null)
        {
            Debug.LogError("[血条适配] PlayerHealthBar 的 Fill Image 是空的，先把它拖进去。");
            return;
        }

        RectTransform bar = FindBarRoot(ctrl, ctrl.fillImage.transform);
        if (bar == null)
        {
            Debug.LogError("[血条适配] 找不到血条外框。请在 Hierarchy 里选中外框（那个 Image，名字是 HealthBar）后再执行。");
            return;
        }

        var fill = (RectTransform)ctrl.fillImage.transform;
        var text = ctrl.valueText != null ? (RectTransform)ctrl.valueText.transform : null;

        // ── 先量几何关系。此刻三者还都在 Canvas 下，可以同一个坐标系里比。
        // 用 CalculateRelativeRectTransformBounds 而不是 GetWorldCorners：前者不受 Canvas 缩放干扰。
        Rect barRect = LocalRect(bar);
        Rect fillRect = LocalRect(fill);
        Rect textRect = text != null ? LocalRect(text) : default;

        float padL = fillRect.xMin - barRect.xMin;
        float padR = barRect.xMax - fillRect.xMax;
        float padB = fillRect.yMin - barRect.yMin;
        float padT = barRect.yMax - fillRect.yMax;

        // 文字现在贴在框左端内部，换算成「距外框左边缘多少」和「相对竖直中心多少」
        float textOffsetX = textRect.center.x - barRect.xMin;
        float textOffsetY = textRect.center.y - barRect.center.y;

        // ── ① 填充条与文字收进外框。必须在外框挪位置之前做，否则它们会被留在原地
        Undo.SetTransformParent(fill, bar, "血条适配");
        fill.SetAsLastSibling();
        if (text != null)
        {
            Undo.SetTransformParent(text, bar, "血条适配");
            text.SetAsLastSibling();        // 文字压在最上层，别被填充条盖住
        }

        // ── ② 填充条改拉伸锚点：左右上下留出和原来一样的内边距
        Undo.RecordObject(fill, "血条适配");
        fill.anchorMin = Vector2.zero;
        fill.anchorMax = Vector2.one;
        fill.pivot = new Vector2(0.5f, 0.5f);
        fill.offsetMin = new Vector2(padL, padB);
        fill.offsetMax = new Vector2(-padR, -padT);

        // ── ③ 文字贴左边缘固定，竖直保持居中
        if (text != null)
        {
            Undo.RecordObject(text, "血条适配");
            text.anchorMin = new Vector2(0f, 0.5f);
            text.anchorMax = new Vector2(0f, 0.5f);
            text.pivot = new Vector2(0.5f, 0.5f);
            text.anchoredPosition = new Vector2(textOffsetX, textOffsetY);
        }

        // ── ④ 外框锚到左上角。锚点与 pivot 都取 (0,1)，anchoredPosition 才是「距左上角多少」
        Undo.RecordObject(bar, "血条适配");
        bar.anchorMin = new Vector2(0f, 1f);
        bar.anchorMax = new Vector2(0f, 1f);
        bar.pivot = new Vector2(0f, 1f);
        bar.anchoredPosition = new Vector2(40f, -40f);

        // ── ⑤ CanvasScaler 改为按分辨率缩放
        var scaler = bar.GetComponentInParent<CanvasScaler>();

        // 6.6 起 FindFirstObjectByType 废弃。这里没用 FindAnyObjectByType 兜底，
        // 是因为场景里有多个 Canvas 时它可能摸到别人的 CanvasScaler：
        // 改错了不会报任何错，只表现为「血条缩放还是不对」，比直接报出来难查得多。
        if (scaler == null)
        {
            var all = Object.FindObjectsByType<CanvasScaler>();
            if (all.Length > 1)
                Debug.LogWarning($"[血条适配] 场景里有 {all.Length} 个 CanvasScaler，这次改的是「{all[0].name}」。" +
                                 "血条如果没跟着缩放，说明改错画布了 —— 先把血条所在的 Canvas 选中再执行一次。");

            if (all.Length > 0) scaler = all[0];
        }

        if (scaler != null)
        {
            Undo.RecordObject(scaler, "血条适配");
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            // 1 = 高度优先：换宽高比（16:9 → 21:9）时血条大小不变，只是左右留白变多
            scaler.matchWidthOrHeight = 1f;
        }
        else
        {
            Debug.LogWarning("[血条适配] 没找到 CanvasScaler，只做了锚点归位。血条不会再跑掉，但不会随分辨率缩放。");
        }

        // ── ⑥ 兜底：Canvas 根节点 Scale 被手动改成 0 时恢复
        var canvas = bar.GetComponentInParent<Canvas>();
        if (canvas != null && canvas.isRootCanvas)
        {
            var crt = (RectTransform)canvas.transform;
            if (crt.localScale == Vector3.zero)
            {
                Undo.RecordObject(crt, "血条适配");
                crt.localScale = Vector3.one;
            }
        }

        EditorUtility.SetDirty(bar);
        if (fill != null) EditorUtility.SetDirty(fill);
        if (text != null) EditorUtility.SetDirty(text);
        if (scaler != null) EditorUtility.SetDirty(scaler);

        Debug.Log($"[血条适配] 完成。外框锚定左上 (40, -40)；填充条内边距 左{padL:F1} 右{padR:F1} 下{padB:F1} 上{padT:F1}；" +
                  $"文字距左 {textOffsetX:F1}。记得 Ctrl+S 保存场景。");
    }

    // ─────────────────────────────────────────────────────────────
    // 去糊：边框图只有 104×8，原先被拉到 542×70（横向 5.2 倍、纵向 8.7 倍），
    // 两个方向倍数还不一样，再加上 Bilinear 采样，位置调得再对也是糊的。
    // 像素图只有两条路：整数倍 + Point 采样，缺一不可。
    // ─────────────────────────────────────────────────────────────
    const int PIXEL_SCALE = 6;      // 每个美术像素放大几倍。想整体缩放血条就改这里，必须是整数

    [MenuItem("Tools/UI/血条像素化（整数倍，去糊）")]
    static void Pixelize()
    {
        if (EditorApplication.isPlaying)
        {
            Debug.LogError("[血条像素化] 请先停止 Play 模式。");
            return;
        }

        var ctrl = Object.FindAnyObjectByType<PlayerHealthBar>();
        if (ctrl == null || ctrl.fillImage == null)
        {
            Debug.LogError("[血条像素化] 找不到 PlayerHealthBar 或它的 Fill Image。");
            return;
        }

        RectTransform bar = FindBarRoot(ctrl, ctrl.fillImage.transform);
        if (bar == null)
        {
            Debug.LogError("[血条像素化] 找不到血条外框，先在 Hierarchy 选中它再执行。");
            return;
        }

        var barImg = bar.GetComponent<Image>();
        var fill = (RectTransform)ctrl.fillImage.transform;
        var text = ctrl.valueText != null ? (RectTransform)ctrl.valueText.transform : null;

        // ── ① 贴图改成 Point 采样
        if (barImg != null) SetPoint(barImg.sprite);
        SetPoint(ctrl.fillImage.sprite);

        // ── ② 尺寸回到原图整数倍
        Vector2 barSize = barImg != null ? SpriteSize(barImg.sprite) : Vector2.zero;
        Vector2 fillSize = SpriteSize(ctrl.fillImage.sprite);

        if (barSize == Vector2.zero)
        {
            Debug.LogWarning("[血条像素化] 外框 Image 没有 Sprite，跳过尺寸调整。");
        }
        else
        {
            float oldW = bar.sizeDelta.x;
            Vector2 newBar = barSize * PIXEL_SCALE;

            // 文字按宽度变化同比例挪，保住它原来在框内的相对位置
            if (text != null && oldW > 0.01f)
            {
                Undo.RecordObject(text, "血条像素化");
                text.anchoredPosition = new Vector2(text.anchoredPosition.x * (newBar.x / oldW),
                                                    text.anchoredPosition.y);
            }

            Undo.RecordObject(bar, "血条像素化");
            bar.sizeDelta = newBar;

            if (fillSize != Vector2.zero)
            {
                Undo.RecordObject(fill, "血条像素化");
                fill.anchorMin = Vector2.zero;
                fill.anchorMax = Vector2.one;
                Vector2 pad = (newBar - fillSize * PIXEL_SCALE) * 0.5f;
                fill.offsetMin = pad;
                fill.offsetMax = -pad;
            }
        }

        // ── ③ 位置取整 + 开 Pixel Perfect（顶点对齐屏幕像素，避免半像素采样）
        Undo.RecordObject(bar, "血条像素化");
        bar.anchoredPosition = new Vector2(Mathf.Round(bar.anchoredPosition.x),
                                           Mathf.Round(bar.anchoredPosition.y));

        var canvas = bar.GetComponentInParent<Canvas>();
        if (canvas != null && !canvas.pixelPerfect)
        {
            Undo.RecordObject(canvas, "血条像素化");
            canvas.pixelPerfect = true;
        }

        EditorUtility.SetDirty(bar);
        if (fill != null) EditorUtility.SetDirty(fill);
        if (text != null) EditorUtility.SetDirty(text);

        Debug.Log($"[血条像素化] 边框 {barSize} → {bar.sizeDelta}（{PIXEL_SCALE} 倍），贴图已改 Point 采样、关 mipmap，Pixel Perfect 已开。Ctrl+S 保存场景。");
    }

    static Vector2 SpriteSize(Sprite s)
    {
        return s == null ? Vector2.zero : new Vector2(s.rect.width, s.rect.height);
    }

    /// <summary>把贴图改成 Point 过滤。像素图被 Bilinear 采样就是「糊」的直接来源。</summary>
    static void SetPoint(Sprite s)
    {
        if (s == null) return;

        string path = AssetDatabase.GetAssetPath(s.texture);
        if (string.IsNullOrEmpty(path)) return;

        var imp = AssetImporter.GetAtPath(path) as TextureImporter;
        if (imp == null) return;
        if (imp.filterMode == FilterMode.Point && !imp.mipmapEnabled) return;

        imp.filterMode = FilterMode.Point;
        imp.mipmapEnabled = false;          // mipmap 会让远处的 UI 变灰
        imp.textureCompression = TextureImporterCompression.Uncompressed;   // 小图压缩会出边缘噪点
        imp.SaveAndReimport();

        Debug.Log($"[血条像素化] {path} 过滤模式 → Point。");
    }

    /// <summary>找血条外框：优先在同一个 Canvas 里按名字找，其次用当前选中的 UI 物体，最后用填充条的父级。</summary>
    static RectTransform FindBarRoot(PlayerHealthBar ctrl, Transform fill)
    {
        var canvas = ctrl.GetComponentInParent<Canvas>();
        if (canvas == null) canvas = fill.GetComponentInParent<Canvas>();

        // 限定在同一个 Canvas 内找，免得以后敌人血条也叫 HealthBar 时抓错
        if (canvas != null)
        {
            foreach (var t in canvas.GetComponentsInChildren<RectTransform>(true))
                if (t.name == "HealthBar" && t != fill) return t;
        }

        var sel = Selection.activeTransform as RectTransform;
        if (sel != null && sel != fill && sel.GetComponent<Graphic>() != null) return sel;

        var parent = fill.parent as RectTransform;
        if (parent != null && parent.GetComponent<Graphic>() != null) return parent;

        return null;
    }

    /// <summary>取 RectTransform 在 Canvas 本地空间里的矩形，不受缩放影响。</summary>
    static Rect LocalRect(RectTransform rt)
    {
        var canvas = rt.GetComponentInParent<Canvas>();
        RectTransform space = canvas != null ? (RectTransform)canvas.transform : rt.parent as RectTransform;
        if (space == null) space = rt;

        Bounds b = RectTransformUtility.CalculateRelativeRectTransformBounds(space, rt);
        return new Rect(b.center - b.extents, b.size);
    }
}
