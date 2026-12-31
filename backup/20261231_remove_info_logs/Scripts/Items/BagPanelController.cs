using TMPro;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// 任务背包（B 键开关；ESC 也能关闭）。
/// 场景对象都在 Canvas/BagUI 下：
///   BagUI   常驻控制器（本脚本挂在这里，负责监听 B / ESC）
///   BagPanel  整屏遮罩 + Window 背景（默认运行时关闭）
///   Window 使用 shop_backpack_bg，左侧武器槽锁盖、中间 30 个格子和右侧介绍板都是场景里的真实对象。
///   Grid/Slot_01..30 是格子；Slot_01/02 里初始放有演示道具，可拖到任意格子互相换位。
/// 脚本只做显隐、拖拽换位、锁盖同步和把 ItemCatalog 的文字/图标填到现有 TMP/Image；
/// 不生成 UI、不改背景与颜色，也不覆盖场景里手写的样式。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(-90)]
public sealed class BagPanelController : MonoBehaviour
{
    [Header("界面引用（都在 Canvas/BagUI 下）")]
    [Tooltip("整屏背包面板（Canvas/BagUI/BagPanel），运行时由脚本开关。")]
    [SerializeField] private GameObject rootPanel;

    [Tooltip("中间 6×5 共 30 个道具格（Grid/Slot_01..30），按从左到右、从上到下排列。")]
    [SerializeField] private RectTransform[] slots = new RectTransform[30];

    [Tooltip("拖拽时临时放道具的层（Window/DragLayer），保证拖着的道具显示在最上面。")]
    [SerializeField] private RectTransform dragLayer;

    [Tooltip("选中格子的高亮框（Grid/SlotHighlight），选中时移动到对应格子。")]
    [SerializeField] private RectTransform selectionHighlight;

    [Tooltip("Window 左下角狙击枪槽的黑色遮挡，逻辑与 HUD 武器栏一致：未解锁显示，解锁隐藏。")]
    [SerializeField] private GameObject sniperLockCover;

    [Tooltip("物品配置目录（Assets/Resources/Items/ItemCatalog.asset）。")]
    [SerializeField] private ItemCatalog catalog;

    [Tooltip("右键点击血瓶时弹出的“使用/丢弃”菜单（Window/ItemContextMenu）。")]
    [SerializeField] private BagItemContextMenu contextMenu;

    [Header("右侧介绍板")]
    [SerializeField] private TMP_Text itemNameText;
    [SerializeField] private TMP_Text itemDescriptionText;
    [SerializeField] private Image itemIcon;

    private static int closedFrame = -1;

    private InventoryItemView selectedItem;
    private InventoryItemView draggingItem;
    private InventoryItemView healthPotionItem;
    private InventoryItemView manaPotionItem;
    private InventoryItemView c4Item;
    private RectTransform dragOriginSlot;
    private const string HealthPotionId = "health_potion";
    private const string ManaPotionId = "mana_potion";
    private const string C4ItemId = "c4";
    private string sceneDefaultName = "";
    private string sceneDefaultDescription = "";
    private NetworkPlayer localPlayer;
    private MissionOneFlow missionFlow;
    private bool coverApplied;
    private bool lastSniperUnlocked;

    public static bool IsOpen { get; private set; }
    public static bool WasClosedThisFrame => !IsOpen && closedFrame == Time.frameCount;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        IsOpen = false;
        closedFrame = -1;
    }

    private void Awake()
    {
        if (rootPanel == null)
        {
            Debug.LogError("[BagPanelController] 没有绑定根面板 rootPanel（应为 Canvas/BagUI/BagPanel）。", this);
            enabled = false;
            return;
        }

        // 记住场景里手写的占位文案：Catalog 里还没填介绍时继续使用它，不被运行时清空。
        sceneDefaultName = itemNameText != null ? itemNameText.text : "";
        sceneDefaultDescription = itemDescriptionText != null ? itemDescriptionText.text : "";

        InventoryItemView[] items = rootPanel.GetComponentsInChildren<InventoryItemView>(true);
        InventoryItemView firstItem = null;
        for (int i = 0; i < items.Length; i++)
        {
            items[i].Initialize(this, catalog);
            if (items[i].ItemId == HealthPotionId) healthPotionItem = items[i];
            else if (items[i].ItemId == ManaPotionId) manaPotionItem = items[i];
            else if (items[i].ItemId == C4ItemId) c4Item = items[i];
            if (firstItem == null && !string.IsNullOrEmpty(items[i].ItemId))
                firstItem = items[i];
        }

        // C4 是 C 区临时任务道具：进入 C 区后才显示，安放后消失；开局先在本地隐藏，避免被误选中。
        if (c4Item != null)
            c4Item.SetCount(0);

        if (firstItem != null)
            Select(firstItem);

        if (contextMenu != null)
            contextMenu.Initialize(this);

        ApplySniperLock(false);
        rootPanel.SetActive(false);
        IsOpen = false;
    }

    private void OnEnable()
    {
        IsOpen = false;
        closedFrame = -1;
    }

    private void OnDisable()
    {
        IsOpen = false;
        draggingItem = null;
        dragOriginSlot = null;
        if (contextMenu != null)
            contextMenu.Hide();
    }

    private void Update()
    {
        bool bagPressed = GameInput.ShopBag.WasPressedThisFrame();
        bool cancelPressed = GameInput.Cancel.WasPressedThisFrame();

        if (IsOpen)
        {
            // 右键菜单开着时，ESC/B 先收起菜单，不直接关掉整个背包。
            if (contextMenu != null && contextMenu.IsOpen && (bagPressed || cancelPressed))
            {
                contextMenu.Hide();
                return;
            }

            if (bagPressed || cancelPressed)
            {
                Close();
                return;
            }

            ApplySniperLockFromPlayer();
            RefreshSupplyCounts();
            EnsureSelectionValid();
            return;
        }

        if (!bagPressed || !CanOpen())
            return;

        Open();
    }

    private bool CanOpen()
    {
        if (MissionMapUI.IsOpen) return false;
        if (SupplyHud.IsShopOpen) return false;
        if (LobbyInvitePanel.IsAnyOpen) return false;
        if (SettingsPanelController.IsAnyOpen || SettingsPanelController.WasClosedThisFrame) return false;
        if (SessionMenuController.Instance != null && SessionMenuController.Instance.IsOpen) return false;
        // 背包里的药水数量来自本机 NetworkPlayer；直接 Play Mission 时没有网络玩家，不能打开一个没有数据的背包。
        if (ResolveLocalPlayer() == null)
        {
            Debug.LogWarning("[BagPanelController] 当前没有本机 NetworkPlayer（直接 Play Mission 场景不会生成玩家），背包不打开。请从 MainMenu → LobbyRoom → Mission 开始任务。", this);
            return false;
        }
        return true;
    }

    private void Open()
    {
        if (rootPanel == null) return;

        if (contextMenu != null)
            contextMenu.Hide();
        rootPanel.SetActive(true);
        IsOpen = true;
        ApplySniperLockFromPlayer();
        RefreshSupplyCounts();
        if (selectedItem == null || !selectedItem.gameObject.activeInHierarchy)
            selectedItem = FindFirstItem();
        if (selectedItem != null)
            Select(selectedItem);
        else if (selectionHighlight != null)
            selectionHighlight.gameObject.SetActive(false);
        GameAudio.PlaySfx(SfxId.UiMove, 0.45f);
    }

    private void Close()
    {
        CancelDrag();
        if (contextMenu != null)
            contextMenu.Hide();

        if (rootPanel != null)
            rootPanel.SetActive(false);

        IsOpen = false;
        closedFrame = Time.frameCount;
        GameAudio.PlaySfx(SfxId.UiCancel, 0.45f);
    }

    private InventoryItemView FindFirstItem()
    {
        if (rootPanel == null) return null;
        InventoryItemView[] items = rootPanel.GetComponentsInChildren<InventoryItemView>(true);
        for (int i = 0; i < items.Length; i++)
        {
            if (items[i] != null && items[i].gameObject.activeInHierarchy
                && !string.IsNullOrEmpty(items[i].ItemId) && items[i].Count > 0)
                return items[i];
        }
        return null;
    }

    public void Select(InventoryItemView item)
    {
        if (item == null || !item.gameObject.activeInHierarchy) return;
        if (contextMenu != null)
            contextMenu.Hide();
        selectedItem = item;

        UpdateHighlight(item);
        UpdateDescription(item);
    }

    /// <summary>右键点击血瓶时由 InventoryItemView 调用：先选中，再弹出场景里预先摆好的小菜单。</summary>
    public void OpenContextMenu(InventoryItemView item, PointerEventData eventData)
    {
        if (item == null || eventData == null || draggingItem != null) return;
        if (item.ItemId != HealthPotionId || item.Count <= 0) return;

        Select(item);
        if (contextMenu != null)
            contextMenu.Show(item, eventData.position, eventData.pressEventCamera);
    }

    /// <summary>右键菜单“使用”：走原有的服务器权威喝药逻辑，然后收起背包让治疗特效和提示直接可见。</summary>
    public void UseHealthPotionFromMenu(InventoryItemView item)
    {
        if (item == null || item != healthPotionItem) return;
        ApplySniperLockFromPlayer();
        if (localPlayer == null) return;

        localPlayer.RequestUsePotion(1);
        Close();
    }

    /// <summary>右键菜单“丢弃”：服务器扣掉 1 瓶生命药水，背包数量由同步值自动刷新。</summary>
    public void DropHealthPotionFromMenu(InventoryItemView item)
    {
        if (item == null || item != healthPotionItem) return;
        ApplySniperLockFromPlayer();
        if (localPlayer == null) return;

        localPlayer.RequestDiscardSupply(1);
        RefreshSupplyCounts();
    }

    /// <summary>
    /// 把场景里手摆的血瓶 / 蓝瓶道具数量同步成玩家真实持有数量：
    /// 任务开局赠送 3 瓶时显示 3，按 E 用掉后减 1，用完隐藏并在购买补充后重新显示。
    /// </summary>
    private void RefreshSupplyCounts()
    {
        if (localPlayer == null) return;

        ApplyItemCount(healthPotionItem, localPlayer.HealthPotionCount);
        ApplyItemCount(manaPotionItem, localPlayer.ManaPotionCount);
        ApplyItemCount(c4Item, IsC4Carried() ? 1 : 0);
    }

    /// <summary>C4 是 C 区临时道具：从进入 C 区开始携带，到安放完成（EscapeRun）后消耗。</summary>
    private bool IsC4Carried()
    {
        if (missionFlow == null)
            missionFlow = FindAnyObjectByType<MissionOneFlow>(FindObjectsInactive.Include);
        if (missionFlow == null)
            return false;

        MissionOneFlow.MissionStage stage = missionFlow.CurrentStage;
        return stage >= MissionOneFlow.MissionStage.EnteringC &&
               stage <= MissionOneFlow.MissionStage.CaveApproach;
    }

    private void ApplyItemCount(InventoryItemView item, int count)
    {
        if (item == null) return;
        if (count <= 0 && draggingItem == item)
            CancelDrag();
        if (count <= 0 && contextMenu != null && (contextMenu.Target == null || contextMenu.Target == item))
            contextMenu.Hide();
        item.SetCount(count);
    }

    private void EnsureSelectionValid()
    {
        if (draggingItem != null) return;
        if (selectedItem != null && selectedItem.gameObject.activeInHierarchy) return;

        selectedItem = FindFirstItem();
        if (selectedItem != null)
            Select(selectedItem);
        else if (selectionHighlight != null)
            selectionHighlight.gameObject.SetActive(false);
    }

    private void UpdateHighlight(InventoryItemView item)
    {
        if (selectionHighlight == null || item == null) return;

        // 拖拽中暂不移动高亮，松手后再对齐到落点格子。
        if (draggingItem == item) return;

        RectTransform slotRect = item.transform.parent as RectTransform;
        if (slotRect == null) return;

        selectionHighlight.SetParent(slotRect, false);
        selectionHighlight.anchorMin = Vector2.zero;
        selectionHighlight.anchorMax = Vector2.one;
        selectionHighlight.anchoredPosition = Vector2.zero;
        selectionHighlight.sizeDelta = Vector2.zero;
        selectionHighlight.SetAsFirstSibling();
        selectionHighlight.gameObject.SetActive(true);
    }

    private void UpdateDescription(InventoryItemView item)
    {
        if (item == null) return;

        ItemCatalog.ItemEntry entry = item.Entry;
        if (itemNameText != null)
        {
            string displayName = entry != null ? entry.displayName : "";
            itemNameText.text = string.IsNullOrEmpty(displayName) ? sceneDefaultName : displayName;
        }

        if (itemDescriptionText != null)
        {
            string description = entry != null ? entry.description : "";
            itemDescriptionText.text = string.IsNullOrEmpty(description) ? sceneDefaultDescription : description;
        }

        if (itemIcon != null)
        {
            Sprite icon = entry != null ? entry.icon : null;
            itemIcon.sprite = icon;
            itemIcon.enabled = icon != null;
        }
    }

    public void BeginDrag(InventoryItemView item, PointerEventData eventData)
    {
        if (item == null || draggingItem != null) return;
        if (contextMenu != null)
            contextMenu.Hide();

        draggingItem = item;
        dragOriginSlot = item.transform.parent as RectTransform;
        item.SetBlocksRaycasts(false);

        if (dragLayer != null)
        {
            item.transform.SetParent(dragLayer, false);
            item.RectTransform.anchorMin = new Vector2(0.5f, 0.5f);
            item.RectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            item.RectTransform.pivot = new Vector2(0.5f, 0.5f);
            item.RectTransform.localRotation = Quaternion.identity;
        }

        UpdateDescription(item);
    }

    public void Drag(InventoryItemView item, PointerEventData eventData)
    {
        if (item == null || draggingItem != item || dragLayer == null || eventData == null) return;

        if (RectTransformUtility.ScreenPointToLocalPointInRectangle(
                dragLayer, eventData.position, eventData.pressEventCamera, out Vector2 localPoint))
        {
            item.RectTransform.anchoredPosition = localPoint;
        }
    }

    public void EndDrag(InventoryItemView item, PointerEventData eventData)
    {
        if (item == null || draggingItem != item) return;
        if (eventData == null || eventData.button != PointerEventData.InputButton.Left)
        {
            CancelDrag();
            return;
        }

        RectTransform targetSlot = FindSlotUnderPointer(eventData);
        if (targetSlot == null)
        {
            SnapItemToSlot(item, dragOriginSlot);
        }
        else
        {
            InventoryItemView occupant = FindItemInSlot(targetSlot, item);
            if (occupant != null)
                SnapItemToSlot(occupant, dragOriginSlot);

            SnapItemToSlot(item, targetSlot);
        }

        item.SetBlocksRaycasts(true);
        draggingItem = null;
        dragOriginSlot = null;
        Select(item);
    }

    private void CancelDrag()
    {
        if (draggingItem == null) return;

        InventoryItemView item = draggingItem;
        RectTransform originSlot = dragOriginSlot;
        draggingItem = null;
        dragOriginSlot = null;

        item.SetBlocksRaycasts(true);
        SnapItemToSlot(item, originSlot);
        Select(item);
    }

    private void SnapItemToSlot(InventoryItemView item, RectTransform slot)
    {
        if (item == null || slot == null) return;

        item.transform.SetParent(slot, false);
        item.RectTransform.anchorMin = new Vector2(0.5f, 0.5f);
        item.RectTransform.anchorMax = new Vector2(0.5f, 0.5f);
        item.RectTransform.pivot = new Vector2(0.5f, 0.5f);
        item.RectTransform.anchoredPosition = Vector2.zero;
        item.RectTransform.localRotation = Quaternion.identity;
    }

    private RectTransform FindSlotUnderPointer(PointerEventData eventData)
    {
        if (slots == null) return null;

        for (int i = 0; i < slots.Length; i++)
        {
            RectTransform slot = slots[i];
            if (slot == null) continue;

            if (RectTransformUtility.RectangleContainsScreenPoint(slot, eventData.position, eventData.pressEventCamera))
                return slot;
        }
        return null;
    }

    private static InventoryItemView FindItemInSlot(RectTransform slot, InventoryItemView exclude)
    {
        if (slot == null) return null;

        for (int i = 0; i < slot.childCount; i++)
        {
            InventoryItemView view = slot.GetChild(i).GetComponent<InventoryItemView>();
            if (view != null && view != exclude)
                return view;
        }
        return null;
    }

    private void ApplySniperLockFromPlayer()
    {
        NetworkPlayer player = ResolveLocalPlayer();
        if (player != localPlayer)
        {
            localPlayer = player;
            coverApplied = false;
        }

        bool sniperUnlocked = localPlayer != null && localPlayer.SniperUnlocked;
        if (!coverApplied || sniperUnlocked != lastSniperUnlocked)
            ApplySniperLock(sniperUnlocked);
    }

    private void ApplySniperLock(bool sniperUnlocked)
    {
        coverApplied = true;
        lastSniperUnlocked = sniperUnlocked;

        if (sniperLockCover != null)
            sniperLockCover.SetActive(!sniperUnlocked);
    }

    private NetworkPlayer ResolveLocalPlayer()
    {
        NetworkManager manager = NetworkManager.Singleton;
        if (manager != null && manager.IsListening && manager.LocalClient != null)
        {
            NetworkObject playerObject = manager.LocalClient.PlayerObject;
            if (playerObject != null)
            {
                NetworkPlayer player = playerObject.GetComponent<NetworkPlayer>();
                if (player != null) return player;
            }
        }

        NetworkPlayer[] players = FindObjectsByType<NetworkPlayer>(FindObjectsInactive.Exclude);
        for (int i = 0; i < players.Length; i++)
        {
            if (players[i] != null && players[i].IsOwner)
                return players[i];
        }
        return null;
    }
}