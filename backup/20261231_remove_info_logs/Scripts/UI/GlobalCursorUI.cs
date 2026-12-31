using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// 全局自定义鼠标：场景里真实的 UGUI Cursor Image 跟随鼠标，隐藏系统指针。
/// 点击变色直接调 Inspector 里的 normalColor / pressedColor；Image 不接收射线，避免挡住下面的按钮和背包拖拽。
/// </summary>
[DisallowMultipleComponent]
public sealed class GlobalCursorUI : MonoBehaviour
{
    public static GlobalCursorUI Instance { get; private set; }

    [Header("场景引用")]
    [SerializeField] private Canvas cursorCanvas;
    [SerializeField] private RectTransform cursorRect;
    [SerializeField] private Image cursorImage;

    [Header("颜色（点击效果在这里调）")]
    [SerializeField] private Color normalColor = Color.white;
    [SerializeField] private Color pressedColor = new Color(1f, 0.72f, 0.72f, 1f);

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        DontDestroyOnLoad(gameObject);
        if (cursorCanvas == null) cursorCanvas = GetComponent<Canvas>();
        if (cursorImage == null) cursorImage = GetComponentInChildren<Image>(true);
        if (cursorRect == null && cursorImage != null) cursorRect = cursorImage.rectTransform;
    }

    private void OnEnable()
    {
        if (Instance != this) return;
        Cursor.visible = false;
        ApplyColor(false);
    }

    private void OnDisable()
    {
        if (Instance == this)
            Cursor.visible = true;
    }

    private void OnDestroy()
    {
        if (Instance == this)
        {
            Instance = null;
            Cursor.visible = true;
        }
    }

    private void OnApplicationFocus(bool hasFocus)
    {
        if (Instance != this) return;
        Cursor.visible = !hasFocus;
    }

    private void LateUpdate()
    {
        if (Instance != this || cursorCanvas == null || cursorRect == null || cursorImage == null)
            return;

        Mouse mouse = Mouse.current;
        Vector2 screenPosition = mouse != null
            ? mouse.position.ReadValue()
            : new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);

        RectTransform canvasRect = cursorCanvas.transform as RectTransform;
        if (canvasRect != null &&
            RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRect, screenPosition, null, out Vector2 localPoint))
        {
            cursorRect.anchoredPosition = localPoint;
        }

        ApplyColor(mouse != null && mouse.leftButton.isPressed);
    }

    private void ApplyColor(bool pressed)
    {
        if (cursorImage == null) return;
        cursorImage.color = pressed ? pressedColor : normalColor;
    }
}
