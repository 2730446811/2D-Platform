using TMPro;
using UnityEngine;

/// <summary>
/// 大厅 NPC 对话控制器：只负责检测玩家、翻页和显隐场景里已经摆好的对话界面。
/// 头顶名字与 F 提示由场景里的 WorldLabelFollower 驱动，这里不生成也不改写任何 UI。
/// </summary>
[DisallowMultipleComponent]
public sealed class LobbyNpcDialogue : MonoBehaviour
{
    public static bool IsAnyDialogueOpen { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        IsAnyDialogueOpen = false;
    }

    [Header("场景里的界面对象")]
    [SerializeField] private GameObject dialogueRoot;
    [SerializeField] private TMP_Text dialogueText;

    [Header("文案配置")]
    [Tooltip("被动提示兜底文案：Project 窗口打开 Assets/Resources/Config/GameTextConfig.asset 修改")]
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

    [Header("对话内容（每项是一页，可直接在 Inspector 修改）")]
    [SerializeField, TextArea(2, 4)]
    private string[] dialoguePages =
    {
        "冒险者，欢迎来到营地。",
        "准备好以后，就从右侧的出口出发吧。"
    };

    [Header("触发与离开范围")]
    [SerializeField] private float nearRadiusX = 2.2f;
    [SerializeField] private float nearRadiusY = 2.8f;
    [SerializeField] private float leaveDistance = 1.5f;

    private bool talking;
    private bool departureHintShowing;
    private int pageIndex;
    private Transform talkingPlayer;

    /// <summary>是否正在显示“未接任务靠近出发点”的被动提示（不是玩家按 F 打开的对话）。</summary>
    public bool IsDepartureHintShowing => departureHintShowing;

    private void Awake()
    {
        if ((dialoguePages == null || dialoguePages.Length == 0) && dialogueText != null)
            dialoguePages = new[] { dialogueText.text };

        SetDialogueVisible(false);
    }

    private void OnDisable()
    {
        CloseDialogue();
    }

    private void Update()
    {
        if (talking)
        {
            if (talkingPlayer == null ||
                Vector2.Distance(talkingPlayer.position, transform.position) > leaveDistance)
            {
                CloseDialogue();
            }
            else if (GameInput.Interact.WasPressedThisFrame())
            {
                AdvancePage();
            }

            SetDialogueVisible(talking);
            return;
        }

        PlayerController nearest = null;
        float bestDistance = float.MaxValue;
        PlayerController[] players = FindObjectsByType<PlayerController>(
            FindObjectsInactive.Exclude);
        for (int i = 0; i < players.Length; i++)
        {
            if (players[i] == null) continue;
            Vector2 delta = players[i].transform.position - transform.position;
            if (Mathf.Abs(delta.x) <= nearRadiusX && Mathf.Abs(delta.y) <= nearRadiusY)
            {
                float distance = delta.sqrMagnitude;
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    nearest = players[i];
                }
            }
        }

        bool near = nearest != null;

        if (near && GameInput.Interact.WasPressedThisFrame())
        {
            StartDialogue(nearest.transform);
            SetDialogueVisible(true);
            return;
        }

        // 被动提示由出发门控制显隐；没有提示时才把对话面板收起。
        if (!departureHintShowing)
            SetDialogueVisible(false);
    }

    /// <summary>
    /// 出发门调用：玩家没接任务却靠近出发点时，借用 HRY 的对话面板显示一句被动提示。
    /// 不进入 talking 状态，所以不会锁住 F 对话、E 翻页或任务台交互。
    /// </summary>
    public void ShowDepartureHint(string message)
    {
        if (talking || dialogueRoot == null) return;
        if (string.IsNullOrEmpty(message)) message = TextConfig?.npcDepartureHintFallbackText ?? string.Empty;

        if (departureHintShowing && dialogueText != null && dialogueText.text == message)
            return;

        departureHintShowing = true;
        if (dialogueText != null)
            dialogueText.text = message;
        SetDialogueVisible(true);
    }

    /// <summary>玩家离开出发点、接取任务或打开阻挡面板时收起被动提示；不会关掉正在进行的 F 对话。</summary>
    public void HideDepartureHint()
    {
        if (!departureHintShowing) return;

        departureHintShowing = false;
        if (talking) return;

        if (dialogueText != null)
            dialogueText.text = string.Empty;
        SetDialogueVisible(false);
    }

    private void StartDialogue(Transform player)
    {
        departureHintShowing = false;
        talking = true;
        talkingPlayer = player;
        pageIndex = 0;
        IsAnyDialogueOpen = true;
        ApplyPage();
    }

    private void AdvancePage()
    {
        if (dialoguePages == null || dialoguePages.Length == 0)
        {
            CloseDialogue();
            return;
        }

        if (pageIndex + 1 < dialoguePages.Length)
        {
            pageIndex++;
            ApplyPage();
        }
        else
        {
            CloseDialogue();
        }
    }

    private void ApplyPage()
    {
        if (dialogueText == null) return;
        if (dialoguePages == null || dialoguePages.Length == 0)
        {
            dialogueText.text = string.Empty;
            return;
        }

        int index = Mathf.Clamp(pageIndex, 0, dialoguePages.Length - 1);
        dialogueText.text = dialoguePages[index] ?? string.Empty;
    }

    private void CloseDialogue()
    {
        talking = false;
        departureHintShowing = false;
        talkingPlayer = null;
        pageIndex = 0;
        IsAnyDialogueOpen = false;
        if (dialogueRoot != null && dialogueRoot.activeSelf)
            dialogueRoot.SetActive(false);
    }

    private void SetDialogueVisible(bool showDialogue)
    {
        if (dialogueRoot != null && dialogueRoot.activeSelf != showDialogue)
            dialogueRoot.SetActive(showDialogue);
    }
}