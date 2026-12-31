using System.Collections.Generic;
using TMPro;
using UnityEngine;

/// <summary>
/// 右上角成就弹窗。挂在 MainMenu 的常驻根物体 AchievementToast 上；
/// 只负责把 AchievementService.Unlocked 队列化的 ID 显示出来，不参与玩法判定。
/// </summary>
public sealed class AchievementToastUI : MonoBehaviour
{
    public static AchievementToastUI Instance { get; private set; }

    [Header("引用")]
    public CanvasGroup group;
    public RectTransform card;
    public TMP_Text titleText;
    public TMP_Text descriptionText;

    [Header("时间（秒，不受 timeScale 影响）")]
    public float holdSeconds = 2.8f;
    public float fadeInSeconds = 0.2f;
    public float fadeOutSeconds = 0.3f;
    public float slideDistance = 24f;

    [Header("文案配置")]
    [Tooltip("成就弹窗标题与说明的唯一入口：Project 窗口打开 Assets/Resources/Config/GameTextConfig.asset 修改")]
    [SerializeField] private GameTextConfig textConfig;

    private const string DefaultTextConfigResourcePath = "Config/GameTextConfig";

    private readonly Queue<string> pending = new Queue<string>();
    private Vector2 restPosition;
    private float shownAt;
    private bool showing;

    private GameTextConfig TextConfig
    {
        get
        {
            if (textConfig == null)
                textConfig = Resources.Load<GameTextConfig>(DefaultTextConfigResourcePath);
            return HotUpdateRuntime.ResolveTextConfig(textConfig);
        }
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        DontDestroyOnLoad(gameObject);

        if (group == null)
            group = GetComponent<CanvasGroup>();
        if (card == null)
            card = (RectTransform)transform;
        if (group != null)
        {
            restPosition = card.anchoredPosition;
            group.alpha = 0f;
            group.interactable = false;
            group.blocksRaycasts = false;
        }
        else
        {
            Debug.LogError("[AchievementToast] 缺少 CanvasGroup。", this);
            enabled = false;
        }
    }

    private void OnEnable()
    {
        AchievementRuntime.Service.Unlocked += HandleUnlocked;
    }

    private void OnDisable()
    {
        if (AchievementRuntime.Service != null)
            AchievementRuntime.Service.Unlocked -= HandleUnlocked;
    }

    private void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
    }

    private void HandleUnlocked(string id)
    {
        pending.Enqueue(id);
    }

    private void Update()
    {
        if (!showing)
        {
            if (pending.Count > 0)
                BeginShow(pending.Dequeue());
            return;
        }

        float elapsed = Time.unscaledTime - shownAt;
        float fadeIn = Mathf.Max(0.01f, fadeInSeconds);
        float fadeOut = Mathf.Max(0.01f, fadeOutSeconds);
        float total = Mathf.Max(0f, holdSeconds) + fadeOut;

        if (elapsed >= total)
        {
            showing = false;
            group.alpha = 0f;
            card.anchoredPosition = restPosition;
            return;
        }

        if (elapsed < fadeIn)
        {
            float t = Mathf.Clamp01(elapsed / fadeIn);
            group.alpha = t;
            card.anchoredPosition = restPosition + Vector2.down * (slideDistance * (1f - Mathf.SmoothStep(0f, 1f, t)));
        }
        else if (elapsed <= Mathf.Max(0f, holdSeconds))
        {
            group.alpha = 1f;
            card.anchoredPosition = restPosition;
        }
        else
        {
            float t = Mathf.Clamp01((elapsed - Mathf.Max(0f, holdSeconds)) / fadeOut);
            group.alpha = 1f - t;
            card.anchoredPosition = restPosition;
        }
    }

    private void BeginShow(string id)
    {
        GameTextConfig cfg = TextConfig;
        int index = System.Array.IndexOf(AchievementIds.All, id);
        if (titleText != null)
            titleText.text = ResolveEntry(cfg?.achievementTitles, index, id ?? string.Empty);
        if (descriptionText != null)
            descriptionText.text = ResolveEntry(cfg?.achievementDescriptions, index, string.Empty);

        shownAt = Time.unscaledTime;
        showing = true;
        group.alpha = 0f;
        card.anchoredPosition = restPosition + Vector2.down * slideDistance;
    }

    private static string ResolveEntry(string[] entries, int index, string fallback)
    {
        if (entries != null && index >= 0 && index < entries.Length && !string.IsNullOrEmpty(entries[index]))
            return entries[index];
        return fallback;
    }
}
