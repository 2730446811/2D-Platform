using TMPro;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// 任务内的补给 HUD（金币同步、生命/法力药水、法力条、等级经验条、临近升级提示与战斗暗角）。
/// 全部显示对象都在 Mission / LobbyRoom 场景里预先摆好；脚本只读取本地 NetworkPlayer 的同步值并更新文字、填充条与透明度，不在运行时创建界面或贴图。
/// 场景里找不到本地 NetworkPlayer 时整块隐藏，所以直接 Play Mission（离线基线）不会显示空的补给栏。
/// </summary>
[DisallowMultipleComponent]
public sealed class SupplyHud : MonoBehaviour
{
    private const float CriticalHealthFraction = 0.34f;
    private const float NearLevelUpHintDuration = 2f;

    // 旧三标签菜单已停用。保留只读属性，避免其他面板里的旧互斥判断改漏后报错。
    public static bool IsShopOpen => false;
    public static bool WasShopClosedThisFrame => false;

    /// <summary>当前场景里的补给 HUD；切换场景时由新场景的实例接管。</summary>
    public static SupplyHud Instance { get; private set; }

    [Header("补给条（场景里预先摆好的 UGUI）")]
    [SerializeField] private GameObject hudRoot;
    [SerializeField] private TMP_Text healthPotionText;
    [SerializeField] private TMP_Text manaPotionText;
    [SerializeField] private Image manaFillImage;
    [SerializeField] private TMP_Text manaValueText;

    [Header("等级经验条（底部）")]
    [SerializeField] private GameObject experienceBarRoot;
    [SerializeField] private Image experienceFillImage;
    [SerializeField] private TMP_Text experienceText;

    [Header("临近升级提示（底部经验条上方）")]
    [SerializeField] private GameObject nearLevelUpHintRoot;
    [Tooltip("经验进度达到该比例时显示“即将升级！”，默认 0.8 即 80% 经验。")]
    [SerializeField, Range(0.5f, 0.99f)] private float nearLevelUpProgressThreshold = 0.8f;

    [Header("提示与战斗反馈")]
    [SerializeField] private TMP_Text statusText;
    [SerializeField] private TMP_Text noticeText;
    [SerializeField] private Image vignetteImage;

    [Header("文案配置")]
    [Tooltip("补给 HUD 所有玩家可见说明的唯一入口：Project 窗口打开 Assets/Resources/Config/GameTextConfig.asset 修改")]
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

    private NetworkPlayer local;
    private string notice = "";
    private float noticeUntil;
    private bool nearLevelUpHintShown;
    private float nearLevelUpHintHideTime;

    // HUD 文字缓存：只有显示内容真的变化时才重新拼字符串，避免每帧产生小字符串垃圾。
    private int cachedHealthPotionCount = int.MinValue;
    private int cachedManaPotionCount = int.MinValue;
    private int cachedManaShown = int.MinValue;
    private int cachedMaxManaShown = int.MinValue;
    private int cachedLevel = int.MinValue;
    private int cachedExperience = int.MinValue;
    private int cachedRequiredExperience = int.MinValue;
    private int cachedStatusKind = -1;
    private int cachedStatusTenths = int.MinValue;
    private int cachedStatusRequiredTenths = int.MinValue;

    private void Awake()
    {
        if (Instance == null || Instance == this) Instance = this;
        if (TextConfig == null)
            Debug.LogWarning("[SupplyHud] 未找到 Assets/Resources/Config/GameTextConfig.asset，补给 HUD 文字将不会显示。", this);
        ApplyVisibility(false);
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    public void Bind(NetworkPlayer owner)
    {
        local = owner;
    }

    public void Unbind(NetworkPlayer owner)
    {
        if (local == owner) local = null;
    }

    public void ShowNotice(string message)
    {
        notice = message ?? "";
        noticeUntil = Time.unscaledTime + 3f;
    }

    private void Update()
    {
        NetworkManager manager = NetworkManager.Singleton;
        local = manager != null && manager.IsListening && manager.LocalClient != null
            && manager.LocalClient.PlayerObject != null
                ? manager.LocalClient.PlayerObject.GetComponent<NetworkPlayer>()
                : null;

        string sceneName = SceneManager.GetActiveScene().name;
        bool supportedScene = sceneName == "Mission" || sceneName == "LobbyRoom";
        bool inMission = sceneName == "Mission";
        bool hasOwner = local != null && local.IsOwner;
        ApplyVisibility(hasOwner && inMission);
        if (!supportedScene || !hasOwner) return;

        CoinUI coinUi = CoinUI.Instance;
        if (coinUi != null && coinUi.Coins != local.PersonalCoins)
            coinUi.SetCoins(local.PersonalCoins);

        if (inMission)
            RefreshMissionHud();

        // 地图、背包或设置面板开着时暂停药水快捷键，避免同一帧抢输入或误消耗。
        if (MissionMapUI.IsOpen || BagPanelController.IsOpen)
            return;

        if (local.IsDowned || LobbyInvitePanel.IsAnyOpen || LobbyInvitePanel.WasClosedThisFrame ||
            SettingsPanelController.IsAnyOpen || SettingsPanelController.WasClosedThisFrame ||
            InteractionManager.IsAnyDialogOpen || InteractionManager.WasDialogClosedThisFrame)
            return;

        if (GameInput.PotionHealth.WasPressedThisFrame())
            local.RequestUsePotion(1);
        if (GameInput.PotionMana.WasPressedThisFrame())
            local.RequestUsePotion(2);
    }

    private void ApplyVisibility(bool visible)
    {
        if (hudRoot != null && hudRoot.activeSelf != visible) hudRoot.SetActive(visible);
        if (experienceBarRoot != null && experienceBarRoot.activeSelf != visible) experienceBarRoot.SetActive(visible);
        if (!visible && nearLevelUpHintRoot != null && nearLevelUpHintRoot.activeSelf)
            nearLevelUpHintRoot.SetActive(false);
        if (!visible)
        {
            nearLevelUpHintShown = false;
            nearLevelUpHintHideTime = 0f;
        }
        if (statusText != null && !visible) statusText.alpha = 0f;
        if (noticeText != null && !visible) noticeText.alpha = 0f;
        if (vignetteImage != null && !visible) vignetteImage.enabled = false;
    }

    private void RefreshMissionHud()
    {
        GameTextConfig cfg = TextConfig;
        if (healthPotionText != null && local.HealthPotionCount != cachedHealthPotionCount)
        {
            cachedHealthPotionCount = local.HealthPotionCount;
            healthPotionText.text = FormatText(cfg?.supplyHealthPotionSlotFormat, cachedHealthPotionCount);
        }
        if (manaPotionText != null && local.ManaPotionCount != cachedManaPotionCount)
        {
            cachedManaPotionCount = local.ManaPotionCount;
            manaPotionText.text = FormatText(cfg?.supplyManaPotionSlotFormat, cachedManaPotionCount);
        }

        float manaFraction = local.MaxMana > 0f ? Mathf.Clamp01(local.Mana / local.MaxMana) : 0f;
        if (manaFillImage != null) manaFillImage.fillAmount = manaFraction;
        int manaShown = Mathf.CeilToInt(local.Mana);
        int maxManaShown = Mathf.CeilToInt(local.MaxMana);
        if (manaValueText != null &&
            (manaShown != cachedManaShown || maxManaShown != cachedMaxManaShown))
        {
            cachedManaShown = manaShown;
            cachedMaxManaShown = maxManaShown;
            manaValueText.text = manaShown + "/" + maxManaShown;
        }

        int level = Mathf.Max(1, local.SharedLevel);
        int experience = Mathf.Max(0, local.SharedExperienceInLevel);
        int required = Mathf.Max(1, local.SharedExperienceToNextLevel);
        float experienceFraction = Mathf.Clamp01((float)experience / required);
        if (experienceFillImage != null)
            experienceFillImage.fillAmount = experienceFraction;
        if (experienceText != null &&
            (level != cachedLevel || experience != cachedExperience || required != cachedRequiredExperience))
        {
            cachedLevel = level;
            cachedExperience = experience;
            cachedRequiredExperience = required;
            experienceText.text = FormatText(cfg?.supplyLevelExperienceFormat, level, experience, required);
        }

        RefreshNearLevelUpHint(experienceFraction);
        RefreshStatus(cfg);
        RefreshNotice();
        RefreshCombatVignette();
    }

    /// <summary>
    /// 经验达到阈值且当前没有待选升级时，显示场景里预先摆好的“即将升级！”提示；
    /// 每次触发只显示 2 秒，升级三选一出现或离开条件后立刻收起。
    /// </summary>
    private void RefreshNearLevelUpHint(float experienceFraction)
    {
        if (nearLevelUpHintRoot == null) return;

        float threshold = Mathf.Clamp(nearLevelUpProgressThreshold, 0.5f, 0.99f);
        bool nearLevelUp = local != null && local.IsOwner && !local.IsDowned &&
                           !local.HasPendingUpgradeOffer &&
                           experienceFraction >= threshold &&
                           experienceFraction < 1f;

        if (!nearLevelUp)
        {
            nearLevelUpHintShown = false;
            nearLevelUpHintHideTime = 0f;
            if (nearLevelUpHintRoot.activeSelf)
                nearLevelUpHintRoot.SetActive(false);
            return;
        }

        if (!nearLevelUpHintShown)
        {
            nearLevelUpHintShown = true;
            nearLevelUpHintHideTime = Time.unscaledTime + NearLevelUpHintDuration;
        }

        bool show = Time.unscaledTime < nearLevelUpHintHideTime;
        if (nearLevelUpHintRoot.activeSelf != show)
            nearLevelUpHintRoot.SetActive(show);
    }

    private void RefreshStatus(GameTextConfig cfg)
    {
        if (statusText == null) return;

        bool downed = local.IsDowned;
        bool beingRevived = downed && local.ReviveRescuerClientId >= 0;
        bool reviveCandidate = !downed && local.LocalReviveCandidateClientId != ulong.MaxValue;
        int statusKind = beingRevived ? 2 : (downed ? 1 : (reviveCandidate ? 3 : 0));
        int tenths = statusKind == 0 ? 0 : Mathf.RoundToInt(local.ReviveProgress * 10f);
        int requiredTenths = statusKind == 0 ? 0 : Mathf.RoundToInt(local.ReviveRequiredSeconds * 10f);

        // 倒地/救人提示按 0.1 秒精度刷新，状态和显示精度没变时不重复拼字符串。
        if (statusKind == cachedStatusKind && tenths == cachedStatusTenths &&
            requiredTenths == cachedStatusRequiredTenths)
            return;

        cachedStatusKind = statusKind;
        cachedStatusTenths = tenths;
        cachedStatusRequiredTenths = requiredTenths;

        string status = "";
        if (beingRevived)
        {
            status = FormatText(cfg?.supplyStatusBeingRevivedFormat,
                local.ReviveProgress.ToString("0.0"),
                local.ReviveRequiredSeconds.ToString("0.0"));
        }
        else if (downed)
        {
            status = cfg?.supplyStatusDownedText ?? string.Empty;
        }
        else if (reviveCandidate)
        {
            status = FormatText(cfg?.supplyStatusReviveCandidateFormat,
                local.ReviveRequiredSeconds.ToString("0.0"));
        }

        statusText.text = status;
        statusText.alpha = string.IsNullOrEmpty(status) ? 0f : 1f;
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
            Debug.LogWarning("[SupplyHud] GameTextConfig 文案占位符格式有误：" + format);
            return format;
        }
    }

    private void RefreshNotice()
    {
        if (noticeText == null) return;

        bool show = !string.IsNullOrEmpty(notice) && Time.unscaledTime < noticeUntil;
        if (show) noticeText.text = notice;
        noticeText.alpha = show ? 1f : 0f;
    }

    /// <summary>
    /// 战斗反馈：受伤/炸弹的红边渐隐，以及低血量时持续脉动的红色边缘。
    /// 图片对象在场景里预先摆好，这里只改颜色透明度和启用状态，不创建贴图。
    /// </summary>
    private void RefreshCombatVignette()
    {
        if (vignetteImage == null) return;

        float damaged = CombatFeedback.DamageFlashAlpha;
        float blast = CombatFeedback.BlastFlashAlpha;
        float lowHealth = 0f;

        PlayerHealth health = local.GetComponent<PlayerHealth>();
        if (health != null && !health.IsDead && health.MaxHp > 0 &&
            (float)health.CurrentHp / health.MaxHp <= CriticalHealthFraction)
        {
            lowHealth = Mathf.Lerp(0.08f, 0.20f, Mathf.PingPong(Time.unscaledTime * 1.8f, 1f));
        }

        float alpha = Mathf.Min(0.58f, Mathf.Max(lowHealth, Mathf.Max(damaged, blast)));
        if (alpha <= 0.002f)
        {
            if (vignetteImage.enabled) vignetteImage.enabled = false;
            return;
        }

        Color tint = blast > damaged && blast >= lowHealth
            ? new Color(1f, 0.70f, 0.28f, 1f)
            : new Color(1f, 0.16f, 0.12f, 1f);
        vignetteImage.enabled = true;
        vignetteImage.color = new Color(tint.r, tint.g, tint.b, alpha);
    }
}
