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
    [SerializeField] private Image[] choiceBackgrounds = new Image[3];
    [SerializeField] private TextMeshProUGUI[] choiceNames = new TextMeshProUGUI[3];
    [SerializeField] private TextMeshProUGUI[] choiceMetaTexts = new TextMeshProUGUI[3];
    [SerializeField] private TextMeshProUGUI[] choiceDescriptions = new TextMeshProUGUI[3];
    [SerializeField] private TextMeshProUGUI[] choiceStackTexts = new TextMeshProUGUI[3];
    [SerializeField] private TextMeshProUGUI hintText;

    private static readonly Color CardBaseColor = new Color(0.075f, 0.12f, 0.18f, 0.98f);
    private static readonly Color CommonColor = new Color(0.77f, 0.86f, 0.92f, 1f);
    private static readonly Color RareColor = new Color(0.34f, 0.72f, 1f, 1f);
    private static readonly Color EpicColor = new Color(0.75f, 0.48f, 1f, 1f);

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
        if (hintText != null)
        {
            hintText.text = "点击一张卡片确认升级 · 世界不会暂停 · 联机时每位玩家独立选择";
        }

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

            if (choiceNames[i] != null) choiceNames[i].text = definition.Name;
            if (choiceDescriptions[i] != null) choiceDescriptions[i].text = definition.Description;
            if (choiceMetaTexts[i] != null)
            {
                choiceMetaTexts[i].text = RarityName(definition.Rarity);
                choiceMetaTexts[i].color = RarityColor(definition.Rarity);
            }
            if (choiceBackgrounds[i] != null)
            {
                Color tint = Color.Lerp(CardBaseColor, RarityColor(definition.Rarity), 0.20f);
                tint.a = CardBaseColor.a;
                choiceBackgrounds[i].color = tint;
            }
            if (choiceStackTexts[i] != null)
            {
                int stacks = boundPlayer.GetUpgradeStacks(definition.Id);
                choiceStackTexts[i].text = "已有 " + stacks + " / " + definition.MaxStacks + " 层";
            }
        }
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

    private static string RarityName(UpgradeRarity rarity)
    {
        switch (rarity)
        {
            case UpgradeRarity.Rare: return "稀有";
            case UpgradeRarity.Epic: return "史诗";
            default: return "普通";
        }
    }

    private static Color RarityColor(UpgradeRarity rarity)
    {
        switch (rarity)
        {
            case UpgradeRarity.Rare: return RareColor;
            case UpgradeRarity.Epic: return EpicColor;
            default: return CommonColor;
        }
    }
}
