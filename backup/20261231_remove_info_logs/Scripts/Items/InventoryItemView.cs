using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// 挂在背包格子里的单件道具上（Canvas/BagUI/BagPanel/Window/Grid/Slot_xx/Item_xxx）。
/// 只负责把鼠标点击 / 拖拽事件交给 BagPanelController；
/// 图标、数量文字、位置都在场景里摆好，脚本不生成 UI、不改颜色。
/// </summary>
[DisallowMultipleComponent]
public sealed class InventoryItemView : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler, IPointerClickHandler
{
    [Header("道具数据")]
    [Tooltip("对应 ItemCatalog 里的 id。")]
    [SerializeField] private string itemId = "";

    [Tooltip("这一格的数量；运行时由背包同步真实药水数量，0 表示用完并隐藏。")]
    [Min(0)]
    [SerializeField] private int count = 1;

    [Header("界面引用")]
    [SerializeField] private Image icon;
    [SerializeField] private TMP_Text countText;
    [SerializeField] private CanvasGroup canvasGroup;

    private BagPanelController owner;
    private ItemCatalog.ItemEntry entry;

    public string ItemId => itemId;
    public int Count => count;
    public RectTransform RectTransform => (RectTransform)transform;
    public ItemCatalog.ItemEntry Entry => entry;

    public void Initialize(BagPanelController controller, ItemCatalog catalog)
    {
        owner = controller;
        if (canvasGroup == null)
            canvasGroup = GetComponent<CanvasGroup>();
        entry = catalog != null ? catalog.Find(itemId) : null;

        if (icon != null)
        {
            icon.sprite = entry != null ? entry.icon : null;
            icon.enabled = icon.sprite != null;
            // 只有场景里已经开了射线才保持；默认图标需要能被点中/拖拽。
            if (icon.enabled)
                icon.raycastTarget = true;
        }

        RefreshCount();
    }

    private void RefreshCount()
    {
        if (countText == null) return;

        int shown = Mathf.Max(0, count);
        countText.text = shown.ToString();
        countText.gameObject.SetActive(shown > 1);
    }

    /// <summary>
    /// 运行时同步真实数量（例如任务开局赠送 3 瓶血瓶、按 E 使用后减 1）。
    /// 用完时隐藏这件道具，格子本身就是它的固定位置，数量补充后会在原格重新显示。
    /// </summary>
    public void SetCount(int newCount)
    {
        newCount = Mathf.Max(0, newCount);
        count = newCount;

        if (count > 0)
        {
            if (!gameObject.activeSelf)
                gameObject.SetActive(true);
            RefreshCount();
        }
        else if (gameObject.activeSelf)
        {
            gameObject.SetActive(false);
        }
    }

    public void SetBlocksRaycasts(bool blocks)
    {
        if (canvasGroup != null)
            canvasGroup.blocksRaycasts = blocks;
    }

    public void OnPointerClick(PointerEventData eventData)
    {
        if (eventData == null || eventData.dragging) return;
        if (eventData.button == PointerEventData.InputButton.Right)
        {
            if (owner != null) owner.OpenContextMenu(this, eventData);
            return;
        }
        if (eventData.button != PointerEventData.InputButton.Left) return;
        if (owner != null) owner.Select(this);
    }

    public void OnBeginDrag(PointerEventData eventData)
    {
        if (eventData == null || eventData.button != PointerEventData.InputButton.Left) return;
        if (owner != null) owner.BeginDrag(this, eventData);
    }

    public void OnDrag(PointerEventData eventData)
    {
        if (owner != null) owner.Drag(this, eventData);
    }

    public void OnEndDrag(PointerEventData eventData)
    {
        if (owner != null) owner.EndDrag(this, eventData);
    }
}