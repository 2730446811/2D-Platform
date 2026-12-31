using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 主菜单 UGUI 成就面板控制器。
/// 挂在常驻的 Canvas 上（不要挂在 AchievementPanel 自己身上：面板隐藏后，按钮就找不到它了）。
/// 四行的标题、说明和排版都以场景里手动写好的 Row1~Row4 为准；脚本只在后面追加“[已解锁]/[未解锁]”。
/// 只读成就状态：打开时用 AchievementRuntime.Service.IsUnlocked 刷新四行状态，不会解锁、不会写文件。
/// </summary>
public sealed class AchievementPanelController : MonoBehaviour
{
    [Header("引用（从 Hierarchy 拖进来）")]
    public GameObject panel;          // AchievementPanel
    public TMP_Text[] rows;           // Row1 ~ Row4，按界面从上到下顺序
    public Button openButton;         // AchievementButton
    public Button closeButton;        // CloseButton

    [Header("文案配置")]
    [Tooltip("成就面板解锁状态文案的唯一入口：Project 窗口打开 Assets/Resources/Config/GameTextConfig.asset 修改")]
    [SerializeField] private GameTextConfig textConfig;

    private const string DefaultTextConfigResourcePath = "Config/GameTextConfig";

    private string[] sceneRowTexts;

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
        // 中文字体：项目已在 TMP Settings 里配好全局中文回退（SimHei SDF），
        // 新建的 TMP 文字保持默认字体即可正常显示中文，不要在这里调用 PixelFont.Apply。
        if (openButton != null)
            openButton.onClick.AddListener(Open);

        if (closeButton != null)
            closeButton.onClick.AddListener(Close);

        if (panel == null)
        {
            Debug.LogError("[AchievementPanel] 请把 AchievementPanel 拖到控制器对应字段。", this);
            return;
        }

        CacheSceneRowTexts();

        // 运行时默认关闭（编辑器场景里仍然保持可见，方便摆位置）
        Close();
    }

    private void CacheSceneRowTexts()
    {
        if (rows == null)
        {
            sceneRowTexts = null;
            return;
        }

        sceneRowTexts = new string[rows.Length];
        for (int i = 0; i < rows.Length; i++)
            sceneRowTexts[i] = rows[i] != null ? rows[i].text : string.Empty;
    }

    /// <summary>给主菜单“成就”按钮调用：刷新四行状态并显示面板。</summary>
    public void Open()
    {
        if (panel == null) return;

        Refresh();
        panel.SetActive(true);
    }

    /// <summary>给面板里的“关闭”按钮调用：隐藏面板，并且不再挡住主菜单的点击。</summary>
    public void Close()
    {
        if (panel == null) return;

        panel.SetActive(false);
    }

    /// <summary>只读刷新：保留场景里 Row1~Row4 原本的标题和说明，只在末尾补充当前解锁状态。</summary>
    public void Refresh()
    {
        if (rows == null) return;
        if (sceneRowTexts == null || sceneRowTexts.Length != rows.Length)
            CacheSceneRowTexts();

        AchievementRuntime.EnsureInitialized();
        AchievementService service = AchievementRuntime.Service;
        GameTextConfig cfg = TextConfig;

        int count = Mathf.Min(rows.Length, AchievementIds.All.Length);
        for (int i = 0; i < count; i++)
        {
            TMP_Text row = rows[i];
            if (row == null) continue;

            bool unlocked = service != null && service.IsUnlocked(AchievementIds.All[i]);
            string state = unlocked ? cfg?.achievementUnlockedText : cfg?.achievementLockedText;
            row.text = FormatText(cfg?.achievementRowFormat, sceneRowTexts[i], state ?? string.Empty);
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
            Debug.LogWarning("[AchievementPanel] GameTextConfig 文案占位符格式有误：" + format);
            return format;
        }
    }
}