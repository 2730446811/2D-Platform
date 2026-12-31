using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 主菜单滚动横幅：直接在场景里挂到带 RawImage 的对象上（Texture 拖 main_menu_scrolling_bg），
/// 保持高度比例、左右循环滚动；不需要代码创建对象或传参。
/// </summary>
public sealed class UiScrollingBackdrop : MonoBehaviour
{
    [SerializeField] private float scrollPixelsPerSecond = 30f;

    private RawImage image;
    private Texture2D texture;

    private void OnEnable()
    {
        if (image == null) image = GetComponent<RawImage>();
        if (texture == null && image != null) texture = image.texture as Texture2D;
        Refresh();
    }

    private void Update()
    {
        if (image == null) return;
        if (texture == null) texture = image.texture as Texture2D;
        if (texture == null) return;
        Rect current = image.uvRect;
        float viewHeight = Mathf.Max(1f, image.rectTransform.rect.height);
        float viewWidth = Mathf.Max(1f, image.rectTransform.rect.width);
        float aspect = texture.width / (float)Mathf.Max(1, texture.height);
        float drawnWidth = viewHeight * aspect;
        float uvWidth = Mathf.Clamp(viewWidth / Mathf.Max(1f, drawnWidth), 0.02f, 1f);
        current.x -= scrollPixelsPerSecond * Time.unscaledDeltaTime
                     / Mathf.Max(1f, drawnWidth);
        current.width = uvWidth;
        current.y = 0f;
        current.height = 1f;
        image.uvRect = current;
    }

    private void Refresh()
    {
        if (image == null || texture == null) return;
        float viewHeight = Mathf.Max(1f, image.rectTransform.rect.height);
        float viewWidth = Mathf.Max(1f, image.rectTransform.rect.width);
        float aspect = texture.width / (float)Mathf.Max(1, texture.height);
        float drawnWidth = viewHeight * aspect;
        image.uvRect = new Rect(0f, 0f,
            Mathf.Clamp(viewWidth / Mathf.Max(1f, drawnWidth), 0.02f, 1f), 1f);
    }
}
