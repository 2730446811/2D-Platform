using UnityEngine;

/// <summary>
/// 物品配置目录（ScriptableObject）。
/// 每种可放进背包的道具在 Assets/Resources/Items/ItemCatalog.asset 里登记一条：
///   id           代码里使用的稳定编号（不要重复）
///   displayName  右侧介绍板显示的名字
///   description  右侧介绍板显示的介绍文字（留空时显示场景里的占位文字）
///   icon         格子与介绍板显示的图标
///   maxStack     同一格最多堆叠数量（当前演示默认 1~5）
/// 不在场景或运行时读取 Excel；需要批量维护时再写一个 Editor 导入工具生成这个资产。
/// </summary>
[CreateAssetMenu(fileName = "ItemCatalog", menuName = "游戏/物品目录")]
public sealed class ItemCatalog : ScriptableObject
{
    [System.Serializable]
    public sealed class ItemEntry
    {
        [Tooltip("稳定编号：代码、存档、场景里的 ItemId 都使用它，不要重复。")]
        public string id = "";

        [Tooltip("右侧介绍板显示的名字。")]
        public string displayName = "";

        [Tooltip("右侧介绍板显示的介绍文字；留空时保留场景里手写的占位文字。")]
        [TextArea(2, 6)]
        public string description = "";

        [Tooltip("格子图标与右侧介绍板图标。")]
        public Sprite icon;

        [Tooltip("同一格最多堆叠数量。")]
        [Min(1)]
        public int maxStack = 5;
    }

    [SerializeField] private ItemEntry[] items = new ItemEntry[0];

    public ItemEntry Find(string id)
    {
        if (string.IsNullOrEmpty(id) || items == null)
            return null;

        for (int i = 0; i < items.Length; i++)
        {
            ItemEntry entry = items[i];
            if (entry != null && entry.id == id)
                return entry;
        }
        return null;
    }
}