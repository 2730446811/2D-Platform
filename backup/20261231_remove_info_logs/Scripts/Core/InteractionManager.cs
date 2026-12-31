using System;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// 通用交互管理器（InteractionManager）：挂在 HUD 上，替整个项目管一件事 ——
/// 「玩家现在够得着什么、按一下之后发生什么」。
///
/// 分工：
///   Interactable       → 自己声明交互范围、提示落点（告示牌、NPC、宝箱都继承它）
///   InteractionManager → 挑最近的那个、画 [E]、接按键、管面板翻页与关闭
///   Sign               → 只提供文字，不知道 HUD 长什么样
///
/// 为什么挂在 HUD 而不是玩家身上：
///   提示和面板都是 UI，要能活过「玩家死亡 / 重生」，也要能在没有玩家的场景里存在。
///   挂在玩家身上，玩家一销毁，正在显示的对话跟着一起没了。
///
/// 为什么不用「玩家身上加个触发器 + OnTriggerEnter」：
///   交互范围是手感数值，和碰撞体尺寸是两件事；而且项目里 Queries Start In Colliders
///   是开着的，触发器一旦被自己的子物体命中就会误判。所以判定只走 Interactable 的距离比较。
///
/// 那按了 E 之后怎么关：
///   E     → 翻页，翻过最后一页就关（只有一页的牌子，按第二次 E 就是关闭）
///   ESC   → 任何时候直接关（手柄是 B / ○），不用一页页翻到底
///   走远  → 离开 Range 自动关，边走边读不会留一块没人管的面板
///
/// 踩过的坑：
///   Overlay Canvas 带 CanvasScaler 时，RectTransform.position 不是屏幕像素，
///   直接赋值会让提示飘到屏幕外 —— 必须转成父级局部坐标再写 localPosition。
/// </summary>
[DisallowMultipleComponent]
public class InteractionManager : MonoBehaviour
{
    /// <summary>当前是否有对话/告示牌面板打开，供 ESC 设置面板做互斥判断。</summary>
    public static bool IsAnyDialogOpen { get; private set; }
    public static bool WasDialogClosedThisFrame => Time.frameCount == dialogClosedFrame;
    private static int dialogClosedFrame = -1;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetDialogStatics()
    {
        IsAnyDialogOpen = false;
        dialogClosedFrame = -1;
    }

    // ───────────────────────────── ① 引用 ─────────────────────────────
    [Header("① 引用 Refs")]
    [Tooltip("HUD 里那个 [E] 提示（TMP）。管理器负责把它挪到可交互物头顶，不靠近时整块关掉")]
    public TMP_Text promptText;

    [Tooltip("对话面板（HUD 里的 DialogBox）。它在 Awake 里就会被关掉，不用你手动关，也别给它勾 Active")]
    public GameObject dialogPanel;

    [Tooltip("面板里显示正文的 TMP（DialogBox 的子物体）。一页一段文字写到这里，不换行的地方靠面板宽度自动折")]
    public TMP_Text dialogText;

    [Tooltip("世界坐标转屏幕坐标用的相机（Main Camera）。这里不自动找 Camera.main：" +
             "场景里有两个相机时会静默取错，提示就贴在错误的位置，看着像 UI 坏了")]
    public Camera worldCamera;

    // ───────────────────────────── ② 手感 ─────────────────────────────
    [Header("② 手感 Feel")]
    [Tooltip("打开对话时是否锁住玩家输入。默认不锁：可以边走边读，走出 Range 面板自动关。" +
             "只有「必须站定听完」的过场对话再打开")]
    public bool lockInputWhileOpen = false;

    // ───────────────────────────── ③ 调试 ─────────────────────────────
    [Header("③ 调试 Debug")]
    [Tooltip("交互、翻页、关闭时各打一行 Console。排查「按 E 没反应」时打开")]
    public bool debugLog;

    // ───────────────────────────── 状态 ─────────────────────────────
    private InputAction interactAction;
    private InputAction cancelAction;   // ESC：面板开着时直接关，不用翻到底
    private PlayerController player;
    private Interactable current;      // 此刻有提示的那个
    private string[] pages;            // 正在展示的内容
    private int pageIndex;
    private Action dialogCompleted;    // 只有正常翻完最后一页才触发；ESC / 走远中途关闭不触发
    private bool dialogOpen;
    private bool lockApplied;          // 锁是「我加的」才由我解，别把别人的过场锁顺手开了
    private Canvas canvas;
    private string promptKeyShown;     // 提示里当前显示的键，用来判断要不要改字

    // ═════════════════════════════ 生命周期 ═════════════════════════════
    private void Awake()
    {
        canvas = promptText != null ? promptText.canvas : null;

        if (!ValidateSetup())
        {
            enabled = false;   // 缺引用就别跑：半残的 UI 比直接停下更难查
            return;
        }

        // 进游戏第一帧就该是关着的，否则面板和【E】会闪一下，而且面板会挡住鼠标点击
        dialogPanel.SetActive(false);
        promptText.gameObject.SetActive(false);
        PixelFont.Apply(promptText);

        // 键位统一在 GameInput 里定义（含改键和存档），这里只取引用
        interactAction = GameInput.Interact;
        cancelAction = GameInput.Cancel;

        // 【E】里那个字母跟着实际键位走，玩家把交互键改成 F 时提示不能还写 E
        RefreshPromptKey();
    }

    private void OnDisable()
    {
        if (dialogOpen)
        {
            dialogOpen = false;
            dialogCompleted = null;
            IsAnyDialogOpen = false;
            dialogClosedFrame = Time.frameCount;
        }

        // 动作是全局共享的：这里不能 Disable / Dispose，否则一关 HUD 把玩家输入也一起关了。
        // 只收自己造成的那部分状态 —— 输入锁是「我加的」才由我解，
        // 不然玩家会永久不能动，而且这个状态没有任何报错，只能靠「人怎么不动了」去猜。
        if (lockApplied && player != null)
        {
            player.InputLocked = false;
            lockApplied = false;
        }
    }

    /// <summary>只检查、不修改。缺一样就点名说清后果并返回 false。</summary>
    private bool ValidateSetup()
    {
        bool ok = true;

        if (promptText == null)
        {
            Debug.LogError($"[InteractionManager] 「{name}」没拖 Prompt Text（HUD 里的 [E]）。" +
                           "玩家靠近告示牌不会有任何提示，看起来像「这块牌子坏了」。", this);
            ok = false;
        }
        else if (promptText.gameObject == gameObject)
        {
            // 提示要靠 SetActive(false) 隐藏，管理器跟它同体的话，第一次藏提示就把自己关了
            Debug.LogError($"[InteractionManager] 「{name}」把管理器挂在了 [E] 提示本身上。" +
                           "提示一隐藏，管理器会跟着停摆。请把管理器挂到 HUD 上，[E] 作为 HUD 的子物体。", this);
            ok = false;
        }

        if (dialogPanel == null)
        {
            Debug.LogError($"[InteractionManager] 「{name}」没拖 Dialog Panel（HUD 里的 DialogBox）。" +
                           "按 E 只会翻数据，屏幕上什么都不出现。", this);
            ok = false;
        }

        if (dialogText == null)
        {
            Debug.LogError($"[InteractionManager] 「{name}」没拖 Dialog Text（DialogBox 里的 TMP）。" +
                           "面板会弹出来，但里面永远是空的。", this);
            ok = false;
        }

        if (worldCamera == null)
        {
            Debug.LogError($"[InteractionManager] 「{name}」没拖 World Camera（Main Camera）。" +
                           "提示的位置算不出来，[E] 会一直停在你上次摆的地方。", this);
            ok = false;
        }

        return ok;
    }

    // ═════════════════════════════ 每帧 ═════════════════════════════
    private void Update()
    {
        // 大地图、背包或设置面板开着时暂停 F 交互 / 翻页，避免在面板下面触发对话或告示牌。
        if (MissionMapUI.IsOpen || BagPanelController.IsOpen ||
            SettingsPanelController.IsAnyOpen || SettingsPanelController.WasClosedThisFrame) return;

        if (dialogOpen)
        {
            // 面板开着时：ESC 立刻关；E 翻页，翻过最后一页也关；走远自动关。
            // 不换目标、不挪提示 —— 目标在眼皮底下被另一个抢走会很怪
            if (cancelAction.WasPressedThisFrame() && !MissionMapUI.WasClosedThisFrame && !BagPanelController.WasClosedThisFrame)
            {
                GameAudio.PlaySfx(SfxId.UiCancel, 0.4f);
                CloseDialog();
                return;
            }

            if (interactAction.WasPressedThisFrame()) Advance();
            else if (!TargetStillThere()) CloseDialog();
            return;
        }

        UpdateCurrent();
        UpdatePrompt();

        if (current != null && interactAction.WasPressedThisFrame())
            current.Interact(this);
    }

    /// <summary>挑「范围内最近」的那一个。两个都够得着时取近的，玩家不用挑。</summary>
    private void UpdateCurrent()
    {
        if (player == null) player = FindAnyObjectByType<PlayerController>();

        if (player == null || player.IsDead)
        {
            current = null;
            return;
        }

        Vector3 pos = player.transform.position;
        Interactable best = null;
        float bestSqr = float.MaxValue;

        var list = Interactable.All;
        for (int i = 0; i < list.Count; i++)
        {
            Interactable it = list[i];

            // 被关掉的牌子、或当前任务阶段不允许交互的 NPC，不该出提示
            if (it == null || !it.isActiveAndEnabled || !it.CanInteract || !it.InRange(pos)) continue;

            float sqr = it.SqrDistanceTo(pos);
            if (sqr < bestSqr)
            {
                bestSqr = sqr;
                best = it;
            }
        }

        current = best;
    }

    private void UpdatePrompt()
    {
        if (current == null)
        {
            SetPromptVisible(false);
            return;
        }

        RefreshPromptKey();   // 场景里改了键、或者在设置界面改完回来，提示跟着换字

        Vector3 screen = worldCamera.WorldToScreenPoint(current.PromptPosition);

        // z <= 0 = 物体在相机背后，投影是镜像的，画出来会出现在屏幕另一侧
        if (screen.z <= 0f)
        {
            SetPromptVisible(false);
            return;
        }

        SetPromptVisible(true);
        PlacePrompt(screen);
    }

    /// <summary>
    /// 提示跟到物体头顶。Overlay Canvas 带 CanvasScaler 时 RectTransform.position 不是屏幕像素，
    /// 所以先转成父级局部坐标，写 localPosition —— 锚点怎么摆、分辨率怎么变都不会飘。
    /// </summary>
    private void PlacePrompt(Vector3 screen)
    {
        var parent = promptText.rectTransform.parent as RectTransform;
        if (parent == null) return;

        Camera uiCamera = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay
            ? canvas.worldCamera
            : null;

        if (RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, screen, uiCamera, out Vector2 local))
            promptText.rectTransform.localPosition = local;
    }

    /// <summary>
    /// 提示里的键名跟着实际绑定走。交互键被改键成 F 之后，提示还写【E】就是在骗玩家。
    /// 每帧只比一次字符串，没变就什么都不做 —— 直接赋 text 会触发 TMP 重建。
    /// 只取第一条绑定（键盘）；手柄玩家看到的是键盘键位，这是已知取舍。
    /// </summary>
    private void RefreshPromptKey()
    {
        // 正常情况第一条一定是键盘绑定（Build 里先加键盘），这里兜一下，
        // 免得以后有人删了键盘绑定，Update 每帧抛异常把提示和面板一起带崩
        if (GameInput.Interact.bindings.Count == 0) return;

        string key = GameInput.Interact.bindings[0].ToDisplayString();
        if (key == promptKeyShown) return;

        promptKeyShown = key;
        promptText.text = "【" + key + "】";
    }

    private void SetPromptVisible(bool on)
    {
        // 每帧无脑 SetActive 会触发 Canvas 重建，只在该变的时候改
        if (promptText.gameObject.activeSelf == on) return;
        promptText.gameObject.SetActive(on);
    }

    // ═════════════════════════════ 面板 ═════════════════════════════
    /// <summary>
    /// 由交互物调用：把一页一页的文字塞进面板并打开。
    /// 内容为空时只报一条警告、不开面板 —— 一块空面板比没有面板更难判断是哪一步错了。
    /// onCompleted 只在玩家逐页翻完最后一页时触发；按 ESC 或走远中途关闭不会触发。
    /// </summary>
    public void ShowPages(string[] content, Action onCompleted = null)
    {
        if (content == null || content.Length == 0)
        {
            Debug.LogWarning($"[InteractionManager] 「{(current != null ? current.name : "?")}」要用面板显示文字，" +
                             "但 Pages 是空的，面板不会打开。", this);
            return;
        }

        pages = content;
        pageIndex = 0;
        dialogCompleted = onCompleted;
        dialogOpen = true;
        IsAnyDialogOpen = true;

        dialogPanel.SetActive(true);
        SetPromptVisible(false);
        dialogText.text = pages[0];
        GameAudio.PlaySfx(SfxId.SignRead, 0.55f);

        // 锁输入只关「读键」这一层，重力、动画、落地检测照常跑（见 PlayerController.InputLocked）。
        // 默认不锁：玩家可以边走边读，走出 Range 面板自己关
        if (lockInputWhileOpen && player != null)
        {
            player.InputLocked = true;
            lockApplied = true;
        }

        if (debugLog)
            Debug.Log($"[InteractionManager] 打开「{(current != null ? current.name : "?")}」，共 {pages.Length} 页", this);
    }

    private void Advance()
    {
        pageIndex++;

        if (pages == null || pageIndex >= pages.Length)
        {
            Action onCompleted = dialogCompleted;
            CloseDialog();   // 翻过最后一页就关掉，不用再按一次专门的「关闭」
            onCompleted?.Invoke();
            return;
        }

        dialogText.text = pages[pageIndex];
        GameAudio.PlaySfx(SfxId.DialogPage, 0.5f);

        if (debugLog) Debug.Log($"[InteractionManager] 翻到第 {pageIndex + 1} / {pages.Length} 页", this);
    }

    public void CloseDialog()
    {
        if (!dialogOpen) return;

        dialogOpen = false;
        IsAnyDialogOpen = false;
        dialogClosedFrame = Time.frameCount;
        pages = null;
        pageIndex = 0;
        dialogCompleted = null;
        dialogText.text = string.Empty;
        dialogPanel.SetActive(false);

        if (lockApplied && player != null)
        {
            player.InputLocked = false;
            lockApplied = false;
        }

        if (debugLog) Debug.Log("[InteractionManager] 关闭面板", this);
    }

    /// <summary>对话期间目标被删掉、被关掉，或者玩家走远了：面板要跟着关，不能留一块没人管的 UI。</summary>
    private bool TargetStillThere()
    {
        if (current == null || !current.isActiveAndEnabled || !current.CanInteract) return false;
        if (player == null || player.IsDead) return false;
        return current.InRange(player.transform.position);
    }
}
