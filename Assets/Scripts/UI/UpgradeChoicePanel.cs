using TMPro;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// P1 升级三选一：只显示本机玩家的 pending offer，并把点击发回给服务器确认。
/// 界面显示时不暂停 Time.timeScale，也不改输入锁，所以玩家仍可移动和冲刺。
/// </summary>
public sealed class UpgradeChoicePanel : MonoBehaviour
{
    [SerializeField] private GameObject window;
    [SerializeField] private Button[] choiceButtons = new Button[3];
    [SerializeField] private Image[] choiceCardBackgrounds = new Image[3];
    [SerializeField] private Sprite[] rarityCardSprites = new Sprite[4];
    [SerializeField] private TextMeshProUGUI[] choiceNames = new TextMeshProUGUI[3];
    [SerializeField] private TextMeshProUGUI[] choiceMetaTexts = new TextMeshProUGUI[3];
    [SerializeField] private TextMeshProUGUI[] choiceDescriptions = new TextMeshProUGUI[3];
    [SerializeField] private TextMeshProUGUI[] choiceStackTexts = new TextMeshProUGUI[3];

    [Header("文案配置")]
    [Tooltip("升级三选一所有玩家可见说明的唯一入口：Project 窗口打开 Assets/Resources/Config/GameTextConfig.asset 修改")]
    [SerializeField] private GameTextConfig textConfig;

    private const string DefaultTextConfigResourcePath = "Config/GameTextConfig";

    private GameTextConfig TextConfig
    {
        get
        {
            if (textConfig == null)
                textConfig = Resources.Load<GameTextConfig>(DefaultTextConfigResourcePath);
            return HotUpdateRuntime.ResolveTextConfig(textConfig);
        }
    }

    private NetworkPlayer boundPlayer;
    private bool choiceRequestInFlight;
    private bool offerWasOpen;

    private void Awake()
    {
        for (int i = 0; i < choiceButtons.Length; i++)
        {
            int optionIndex = i;
            if (choiceButtons[i] != null)
            {
                choiceButtons[i].onClick.AddListener(() => OnClickChoice(optionIndex));
            }
        }

        if (window != null) window.SetActive(false);
        if (TextConfig == null)
            Debug.LogWarning("[UpgradeChoicePanel] 未找到 Assets/Resources/Config/GameTextConfig.asset，升级卡品质与层数文字将不会显示。", this);
    }

    private void OnEnable()
    {
        TryBindLocalPlayer();
    }

    private void OnDisable()
    {
        UnbindPlayer();
    }

    private void Update()
    {
        // 本地 NetworkPlayer 可能比场景 UI 晚一点生成；每帧只在未绑定时做一次查找。
        if (boundPlayer == null)
        {
            TryBindLocalPlayer();
        }
    }

    private void TryBindLocalPlayer()
    {
        NetworkManager manager = NetworkManager.Singleton;
        if (manager == null || !manager.IsListening || manager.LocalClient == null) return;

        NetworkObject playerObject = manager.LocalClient.PlayerObject;
        if (playerObject == null) return;

        NetworkPlayer player = playerObject.GetComponent<NetworkPlayer>();
        if (player == null) return;

        if (boundPlayer == player)
        {
            Refresh(boundPlayer.CurrentUpgradeOfferIds);
            return;
        }

        UnbindPlayer();
        boundPlayer = player;
        boundPlayer.OnUpgradeOfferChanged += HandleUpgradeOfferChanged;
        choiceRequestInFlight = false;
        Refresh(boundPlayer.CurrentUpgradeOfferIds);
    }

    private void UnbindPlayer()
    {
        if (boundPlayer != null)
        {
            boundPlayer.OnUpgradeOfferChanged -= HandleUpgradeOfferChanged;
        }

        boundPlayer = null;
        choiceRequestInFlight = false;
        offerWasOpen = false;
        if (window != null) window.SetActive(false);
    }

    private void HandleUpgradeOfferChanged(int[] offerIds)
    {
        choiceRequestInFlight = false;
        bool hasOffer = offerIds != null && offerIds.Length > 0;
        if (hasOffer && !offerWasOpen)
            GameAudio.PlaySfx(SfxId.UpgradeReady, 0.68f);
        offerWasOpen = hasOffer;
        Refresh(offerIds);
    }

    private void Refresh(int[] offerIds)
    {
        bool hasOffer = boundPlayer != null && offerIds != null && offerIds.Length > 0;
        offerWasOpen = hasOffer;
        if (window != null) window.SetActive(hasOffer);
        if (!hasOffer) return;

        GameTextConfig cfg = TextConfig;
        for (int i = 0; i < choiceButtons.Length; i++)
        {
            bool active = i < offerIds.Length;
            if (choiceButtons[i] != null)
            {
                choiceButtons[i].gameObject.SetActive(active);
                choiceButtons[i].interactable = active && !choiceRequestInFlight;
            }

            if (!active) continue;

            UpgradeDefinition definition = UpgradeCatalog.Find(offerIds[i]);
            if (definition == null) continue;

            ApplyCardVisual(i, definition.Rarity);
            if (choiceNames[i] != null) choiceNames[i].text = definition.Name;
            if (choiceDescriptions[i] != null)
                choiceDescriptions[i].text = boundPlayer != null
                    ? boundPlayer.DescribeUpgrade(definition)
                    : UpgradeCatalog.Describe(definition, default);
            if (choiceMetaTexts[i] != null)
                choiceMetaTexts[i].text = RarityName(definition.Rarity, cfg);
            if (choiceStackTexts[i] != null)
            {
                int stacks = boundPlayer.GetUpgradeStacks(definition.Id);
                choiceStackTexts[i].text = FormatText(cfg?.upgradeStackFormat, stacks, definition.MaxStacks);
            }
        }
    }

    private void ApplyCardVisual(int index, UpgradeRarity rarity)
    {
        if (choiceCardBackgrounds != null && index >= 0 && index < choiceCardBackgrounds.Length && choiceCardBackgrounds[index] != null)
        {
            if (rarityCardSprites != null && rarityCardSprites.Length > 0)
            {
                int spriteIndex = Mathf.Clamp((int)rarity, 0, rarityCardSprites.Length - 1);
                if (rarityCardSprites[spriteIndex] != null)
                    choiceCardBackgrounds[index].sprite = rarityCardSprites[spriteIndex];
            }
        }

        // 四种升级卡底色明暗不同：普通/史诗/传说偏亮用深色字，稀有是深蓝底用浅色字。
        Color nameColor;
        Color descriptionColor;
        Color metaColor;
        Color stackColor;
        switch (rarity)
        {
            case UpgradeRarity.Rare:
                nameColor = new Color(1f, 0.93f, 0.72f, 1f);
                descriptionColor = new Color(0.95f, 0.97f, 1f, 1f);
                metaColor = new Color(1f, 0.85f, 0.45f, 1f);
                stackColor = new Color(0.82f, 0.9f, 1f, 1f);
                break;
            case UpgradeRarity.Epic:
                nameColor = new Color(0.18f, 0.06f, 0.28f, 1f);
                descriptionColor = new Color(0.15f, 0.08f, 0.24f, 1f);
                metaColor = new Color(0.42f, 0.1f, 0.5f, 1f);
                stackColor = new Color(0.25f, 0.12f, 0.34f, 1f);
                break;
            case UpgradeRarity.Legendary:
                nameColor = new Color(0.28f, 0.08f, 0.02f, 1f);
                descriptionColor = new Color(0.22f, 0.08f, 0.04f, 1f);
                metaColor = new Color(0.6f, 0.2f, 0.02f, 1f);
                stackColor = new Color(0.35f, 0.14f, 0.05f, 1f);
                break;
            default:
                nameColor = new Color(0.08f, 0.09f, 0.15f, 1f);
                descriptionColor = new Color(0.12f, 0.13f, 0.2f, 1f);
                metaColor = new Color(0.25f, 0.12f, 0.35f, 1f);
                stackColor = new Color(0.2f, 0.22f, 0.3f, 1f);
                break;
        }

        if (choiceNames[index] != null) choiceNames[index].color = nameColor;
        if (choiceDescriptions[index] != null) choiceDescriptions[index].color = descriptionColor;
        if (choiceMetaTexts[index] != null) choiceMetaTexts[index].color = metaColor;
        if (choiceStackTexts[index] != null) choiceStackTexts[index].color = stackColor;
    }

    private void OnClickChoice(int optionIndex)
    {
        if (boundPlayer == null || choiceRequestInFlight) return;

        int[] offerIds = boundPlayer.CurrentUpgradeOfferIds;
        if (offerIds == null || optionIndex < 0 || optionIndex >= offerIds.Length) return;

        choiceRequestInFlight = true;
        for (int i = 0; i < choiceButtons.Length; i++)
        {
            if (choiceButtons[i] != null) choiceButtons[i].interactable = false;
        }

        GameAudio.PlaySfx(SfxId.UpgradeChosen, 0.68f);
        boundPlayer.RequestUpgradeChoice(offerIds[optionIndex]);
    }

    private static string RarityName(UpgradeRarity rarity, GameTextConfig cfg)
    {
        switch (rarity)
        {
            case UpgradeRarity.Rare: return cfg?.upgradeRarityRareText ?? string.Empty;
            case UpgradeRarity.Epic: return cfg?.upgradeRarityEpicText ?? string.Empty;
            case UpgradeRarity.Legendary: return cfg?.upgradeRarityLegendaryText ?? string.Empty;
            default: return cfg?.upgradeRarityCommonText ?? string.Empty;
        }
    }

    private static string FormatText(string format, params object[] args)
    {
        if (string.IsNullOrEmpty(format)) return string.Empty;
        try
        {
            return string.Format(format, args);
        }
        catch (System.FormatException)
        {
            Debug.LogWarning("[UpgradeChoicePanel] GameTextConfig 文案占位符格式有误：" + format);
            return format;
        }
    }
}
