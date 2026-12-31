using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// 背包道具右键小菜单（Canvas/BagUI/BagPanel/Window/ItemContextMenu）。
/// 菜单框和按钮都是场景里真实存在的 UGUI 对象，默认隐藏；
/// 脚本只负责在右键时移动/显示它，并把“使用 / 丢弃”按钮转回 BagPanelController。
/// </summary>
[DisallowMultipleComponent]
public sealed class BagItemContextMenu : MonoBehaviour
{
    [Header("场景里已摆好的引用")]
    [SerializeField] private RectTransform menuRoot;
    [SerializeField] private Button useButton;
    [SerializeField] private Button dropButton;
    [SerializeField] private TMP_Text useLabel;
    [SerializeField] private TMP_Text dropLabel;

    [Header("弹出位置")]
    [SerializeField] private Vector2 pointerOffset = new Vector2(12f, -12f);
    [SerializeField] private float edgePadding = 8f;

    private const string HealthPotionId = "health_potion";

    private BagPanelController owner;
    private InventoryItemView target;
    private RectTransform parentRect;
    private Canvas rootCanvas;

    public bool IsOpen => menuRoot != null && menuRoot.gameObject.activeSelf;
    public InventoryItemView Target => target;

    public void Initialize(BagPanelController controller)
    {
        owner = controller;
        if (menuRoot == null)
            menuRoot = transform as RectTransform;
        parentRect = menuRoot != null ? menuRoot.parent as RectTransform : null;
        rootCanvas = GetComponentInParent<Canvas>(true);

        if (useLabel != null) PixelFont.Apply(useLabel);
        if (dropLabel != null) PixelFont.Apply(dropLabel);

        if (useButton != null)
        {
            useButton.onClick.RemoveListener(HandleUse);
            useButton.onClick.AddListener(HandleUse);
        }
        if (dropButton != null)
        {
            dropButton.onClick.RemoveListener(HandleDrop);
            dropButton.onClick.AddListener(HandleDrop);
        }

        Hide();
    }

    public void Show(InventoryItemView item, Vector2 screenPosition, Camera eventCamera)
    {
        if (menuRoot == null || item == null || item.Count <= 0 || item.ItemId != HealthPotionId)
        {
            Hide();
            return;
        }

        target = item;
        menuRoot.gameObject.SetActive(true);
        menuRoot.SetAsLastSibling();
        PositionNearPointer(screenPosition, eventCamera);
    }

    private void PositionNearPointer(Vector2 screenPosition, Camera eventCamera)
    {
        if (menuRoot == null) return;

        float menuWidth = menuRoot.rect.width > 0.01f ? menuRoot.rect.width : 156f;
        float menuHeight = menuRoot.rect.height > 0.01f ? menuRoot.rect.height : 92f;

        if (parentRect == null || !RectTransformUtility.ScreenPointToLocalPointInRectangle(
                parentRect, screenPosition, eventCamera, out Vector2 localPoint))
        {
            menuRoot.anchoredPosition = screenPosition + pointerOffset;
            return;
        }

        // 菜单锚点/轴心用左下角 + 左上轴心：rect.min 是父矩形左下角，转换后可直接按像素夹取边界。
        float x = localPoint.x - parentRect.rect.xMin + pointerOffset.x;
        float y = localPoint.y - parentRect.rect.yMin + pointerOffset.y;

        float maxX = Mathf.Max(edgePadding, parentRect.rect.width - menuWidth - edgePadding);
        float minY = Mathf.Min(parentRect.rect.height - edgePadding, menuHeight + edgePadding);
        float maxY = Mathf.Max(minY, parentRect.rect.height - edgePadding);

        menuRoot.anchoredPosition = new Vector2(
            Mathf.Clamp(x, edgePadding, maxX),
            Mathf.Clamp(y, minY, maxY));
    }

    public void Hide()
    {
        target = null;
        if (menuRoot != null && menuRoot.gameObject.activeSelf)
            menuRoot.gameObject.SetActive(false);
    }

    private void Update()
    {
        if (!IsOpen || Mouse.current == null || !Mouse.current.leftButton.wasPressedThisFrame)
            return;

        Camera eventCamera = null;
        if (rootCanvas != null && rootCanvas.renderMode != RenderMode.ScreenSpaceOverlay)
            eventCamera = rootCanvas.worldCamera;

        if (!RectTransformUtility.RectangleContainsScreenPoint(
                menuRoot, Mouse.current.position.ReadValue(), eventCamera))
        {
            Hide();
        }
    }

    private void HandleUse()
    {
        InventoryItemView item = target;
        Hide();
        if (owner != null)
            owner.UseHealthPotionFromMenu(item);
    }

    private void HandleDrop()
    {
        InventoryItemView item = target;
        Hide();
        if (owner != null)
            owner.DropHealthPotionFromMenu(item);
    }
}
