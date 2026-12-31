using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// 全局输入表（GameInput）：整个游戏「哪个键干什么」只在这一次定义。
///
/// 为什么集中到一份：
///   之前 PlayerController 建了 8 个 InputAction，InteractionManager 又建了 2 个，
///   键位散在两个文件里，连 Enable / Disable / Dispose 都有两套。等做改键界面时，
///   得先去两个脚本里各捞一遍动作，加一个新键还得再改界面 —— 这是注定会漏的结构。
///   现在动作在这里建、在这里启停、在这里存档，脚本只认 GameInput.Jump 这种名字。
///
/// 生命周期：
///   静态，跨场景存活。BeforeSceneLoad 就建好并启用，所以任何脚本的 Awake 里都能直接用；
///   每个属性的 getter 还会兜一次 EnsureInit，防止有人抢在初始化之前访问。
///
/// 改键（之后做设置界面用的就是这几个）：
///   RebindTargets     可改键位清单（只列键盘/鼠标；手柄不在改键范围里）
///   StartRebind       进监听，收到新键写回绑定并存档
///   WhoUses           查这个键有没有被别的动作占用，用于冲突提示
///   SaveOverrides / LoadOverrides / ResetOverrides  存 PlayerPrefs，重启后还在
///   存的是「绑定覆盖 JSON」，不是键名 —— 键名会在绑定顺序变化后全部错位。
/// </summary>
public static class GameInput
{
    private const string SaveKey = "input.override.";

    // ═════════════════════════════ 动作 ═════════════════════════════
    // 脚本里只认这几个名字。想加新键：在 Build() 里建、在 all 里登记、在文档里补一行
    public static InputAction Move { get { EnsureInit(); return move; } }
    public static InputAction MoveY { get { EnsureInit(); return moveY; } }
    public static InputAction Jump { get { EnsureInit(); return jump; } }
    public static InputAction Attack { get { EnsureInit(); return attack; } }
    public static InputAction Dash { get { EnsureInit(); return dash; } }
    public static InputAction Drop { get { EnsureInit(); return drop; } }
    public static InputAction Interact { get { EnsureInit(); return interact; } }
    public static InputAction Cancel { get { EnsureInit(); return cancel; } }
    public static InputAction PotionHealth { get { EnsureInit(); return potionHealth; } }
    public static InputAction PotionMana { get { EnsureInit(); return potionMana; } }
    public static InputAction ShopBag { get { EnsureInit(); return shopBag; } }
    public static InputAction Weapon1 { get { EnsureInit(); return weapon1; } }
    public static InputAction Weapon2 { get { EnsureInit(); return weapon2; } }
    public static InputAction SwitchBg { get { EnsureInit(); return switchBg; } }   // 切换背景
    public static InputAction Hit { get { EnsureInit(); return hit; } }     // 调试：播受击动画
    public static InputAction Map { get { EnsureInit(); return map; } }     // 任务一：开关地图（暂不进改键清单）

    // ═════════════════════════════ 内部状态 ═════════════════════════════
    private static bool ready;
    private static InputAction move, moveY, jump, attack, dash, drop, interact, cancel, switchBg, hit, map;
    private static InputAction potionHealth, potionMana, shopBag, weapon1, weapon2;

    private static readonly List<InputAction> all = new List<InputAction>(18);
    private static readonly List<RebindTarget> rebindTargets = new List<RebindTarget>(24);
    private static InputActionRebindingExtensions.RebindingOperation activeRebindOperation;

    /// <summary>可改键位清单。做设置界面时直接遍历这个，不用一个个去找动作。</summary>
    public static IReadOnlyList<RebindTarget> RebindTargets { get { EnsureInit(); return rebindTargets; } }

    /// <summary>当前是否正在等玩家按下新键。</summary>
    public static bool IsRebinding => activeRebindOperation != null;

    /// <summary>一条「可以改的键」：显示名 + 属于哪个动作 + 是第几条绑定。</summary>
    public readonly struct RebindTarget
    {
        public readonly string label;
        public readonly InputAction action;
        public readonly int bindingIndex;

        public RebindTarget(string label, InputAction action, int bindingIndex)
        {
            this.label = label;
            this.action = action;
            this.bindingIndex = bindingIndex;
        }

        /// <summary>当前绑定到的键，给人看的形式（比如 "E"、"Left Shift"）。</summary>
        public string CurrentKey => action.bindings[bindingIndex].ToDisplayString();
    }

    // ═════════════════════════════ 初始化 ═════════════════════════════
    // 关掉 Domain Reload 时静态字段会活到下一次 Play，这里先清干净，
    // 否则第二次进游戏会拿到上一次那批已经失效的 InputAction。
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        ready = false;
        move = moveY = jump = attack = dash = drop = interact = cancel = switchBg = hit = map = null;
        potionHealth = potionMana = shopBag = weapon1 = weapon2 = null;
        all.Clear();
        rebindTargets.Clear();
        activeRebindOperation = null;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Bootstrap() => EnsureInit();

    private static void EnsureInit()
    {
        if (ready) return;

        // 顺序不能换：改键清单必须在 LoadOverrides 之前建好。
        // 读档会把 binding 的 overridePath 填上，之后 effectivePath 就不再等于默认路径，
        // 清单里「按默认路径反查下标」会一条都找不到（只会在 Console 打一串警告）。
        ready = true;

        Build();
        BuildRebindTargets();
        SetAllEnabled(true);
        LoadOverrides();
    }

    private static void Build()
    {
        // 水平移动：AD、左右方向键、左摇杆。两套复合键是为了让方向键也能用
        move = new InputAction("Move", InputActionType.Value);
        move.AddCompositeBinding("1DAxis")
            .With("Negative", "<Keyboard>/a").With("Positive", "<Keyboard>/d");
        move.AddCompositeBinding("1DAxis")
            .With("Negative", "<Keyboard>/leftArrow").With("Positive", "<Keyboard>/rightArrow");
        move.AddBinding("<Gamepad>/leftStick/x");

        // 竖直输入：角色不能上下走，它只用来定冲刺方向（八方向）
        moveY = new InputAction("MoveY", InputActionType.Value);
        moveY.AddCompositeBinding("1DAxis")
            .With("Negative", "<Keyboard>/s").With("Positive", "<Keyboard>/w");
        moveY.AddCompositeBinding("1DAxis")
            .With("Negative", "<Keyboard>/downArrow").With("Positive", "<Keyboard>/upArrow");
        moveY.AddBinding("<Gamepad>/leftStick/y");

        jump = new InputAction("Jump", InputActionType.Button, "<Keyboard>/space");
        jump.AddBinding("<Gamepad>/buttonSouth");

        attack = new InputAction("Attack", InputActionType.Button, "<Mouse>/leftButton");
        attack.AddBinding("<Gamepad>/buttonWest");

        // 冲刺：手柄本来在 B（buttonEast），但 B 同时是关面板的取消键 ——
        // 面板开着按 B 会一边冲刺一边关对话。挪到右肩键，两边不打架
        dash = new InputAction("Dash", InputActionType.Button, "<Keyboard>/leftShift");
        dash.AddBinding("<Keyboard>/rightShift");
        dash.AddBinding("<Gamepad>/rightShoulder");

        // 下键：单独按就从脚下平台往下掉（单向平台与移动平台通用）；「下 + 空格」旧组合也保留
        drop = new InputAction("Drop", InputActionType.Button, "<Keyboard>/s");
        drop.AddBinding("<Keyboard>/downArrow");
        drop.AddBinding("<Gamepad>/dpad/down");
        drop.AddBinding("<Gamepad>/leftStick/down");

        // F：所有交互统一键。E 留给生命药水，不再承担交互。
        interact = new InputAction("Interact", InputActionType.Button, "<Keyboard>/f");
        interact.AddBinding("<Gamepad>/buttonNorth");     // Xbox 的 Y / PS 的 △

        cancel = new InputAction("Cancel", InputActionType.Button, "<Keyboard>/escape");
        cancel.AddBinding("<Gamepad>/buttonEast");        // Xbox 的 B / PS 的 ○

        // 新玩法按键（第一版只绑键盘；手柄映射留到 polish 统一处理）。
        potionHealth = new InputAction("PotionHealth", InputActionType.Button, "<Keyboard>/e");
        potionMana = new InputAction("PotionMana", InputActionType.Button, "<Keyboard>/g");
        shopBag = new InputAction("ShopBag", InputActionType.Button, "<Keyboard>/b");
        weapon1 = new InputAction("Weapon1", InputActionType.Button, "<Keyboard>/1");
        weapon2 = new InputAction("Weapon2", InputActionType.Button, "<Keyboard>/2");

        // 切换背景（第30课演示用）。B 已经是商店背包，旧演示键挪到 F8；
        // 仍在 only-有背景列表的旧场景启用，现代关卡不受影响。
        switchBg = new InputAction("SwitchBg", InputActionType.Button, "<Keyboard>/f8");

        // 调试键：不进改键清单。正式版删之前先确认没有别的脚本在读它们
        hit = new InputAction("Hit", InputActionType.Button, "<Keyboard>/f9");

        // 任务一地图：只做开关，暂不加入改键清单，避免撑开设置面板现有固定布局。
        map = new InputAction("Map", InputActionType.Button, "<Keyboard>/m");

        all.Add(move);
        all.Add(moveY);
        all.Add(jump);
        all.Add(attack);
        all.Add(dash);
        all.Add(drop);
        all.Add(interact);
        all.Add(cancel);
        all.Add(potionHealth);
        all.Add(potionMana);
        all.Add(shopBag);
        all.Add(weapon1);
        all.Add(weapon2);
        all.Add(switchBg);
        all.Add(hit);
        all.Add(map);
    }

    // ═════════════════════════════ 改键 ═════════════════════════════
    private static void BuildRebindTargets()
    {
        GameTextConfig config = Resources.Load<GameTextConfig>("Config/GameTextConfig");
        config = HotUpdateRuntime.ResolveTextConfig(config);
        string[] labels = config != null ? config.keybindActionLabels : null;

        // 只列键盘/鼠标：手柄绑定不让玩家改，省掉「同一动作键盘手柄互相覆盖」的一整类问题。
        // 第二个参数是这个绑定当前用的默认路径，用来定位它是第几条（不写死下标，加键后不会错位）。
        Add(GetKeybindLabel(labels, 0), move, "<Keyboard>/a");
        Add(GetKeybindLabel(labels, 1), move, "<Keyboard>/d");
        Add(GetKeybindLabel(labels, 2), move, "<Keyboard>/leftArrow");
        Add(GetKeybindLabel(labels, 3), move, "<Keyboard>/rightArrow");

        Add(GetKeybindLabel(labels, 4), moveY, "<Keyboard>/w");
        Add(GetKeybindLabel(labels, 5), moveY, "<Keyboard>/s");
        Add(GetKeybindLabel(labels, 6), moveY, "<Keyboard>/upArrow");
        Add(GetKeybindLabel(labels, 7), moveY, "<Keyboard>/downArrow");

        Add(GetKeybindLabel(labels, 8), jump, "<Keyboard>/space");
        Add(GetKeybindLabel(labels, 9), attack, "<Mouse>/leftButton");
        Add(GetKeybindLabel(labels, 10), dash, "<Keyboard>/leftShift");
        Add(GetKeybindLabel(labels, 11), dash, "<Keyboard>/rightShift");
        Add(GetKeybindLabel(labels, 12), drop, "<Keyboard>/s");
        Add(GetKeybindLabel(labels, 13), drop, "<Keyboard>/downArrow");
        Add(GetKeybindLabel(labels, 14), interact, "<Keyboard>/f");
        Add(GetKeybindLabel(labels, 15), cancel, "<Keyboard>/escape");
        Add(GetKeybindLabel(labels, 16), potionHealth, "<Keyboard>/e");
        Add(GetKeybindLabel(labels, 17), potionMana, "<Keyboard>/g");
        Add(GetKeybindLabel(labels, 18), shopBag, "<Keyboard>/b");
        Add(GetKeybindLabel(labels, 19), weapon1, "<Keyboard>/1");
        Add(GetKeybindLabel(labels, 20), weapon2, "<Keyboard>/2");
    }

    private static string GetKeybindLabel(string[] labels, int index)
    {
        if (labels != null && index >= 0 && index < labels.Length && !string.IsNullOrEmpty(labels[index]))
            return labels[index];
        return "#" + (index + 1);
    }

    private static void Add(string label, InputAction action, string defaultPath)
    {
        int index = IndexOf(action, defaultPath);
        if (index < 0)
        {
            Debug.LogWarning($"[GameInput] 找不到「{label}」对应的绑定 {defaultPath}，" +
                             "改键清单里会缺这一项。改绑定时记得同步改 Build() 和这里。");
            return;
        }

        rebindTargets.Add(new RebindTarget(label, action, index));
    }

    /// <summary>按默认路径反查绑定下标，避免在清单里写死 0/1/2 这种魔法数字。</summary>
    private static int IndexOf(InputAction action, string path)
    {
        var bindings = action.bindings;
        for (int i = 0; i < bindings.Count; i++)
        {
            InputBinding b = bindings[i];
            if (b.isComposite) continue;                 // 复合键的「壳」不是实际按键
            if (b.effectivePath == path) return i;
        }
        return -1;
    }

    /// <summary>
    /// 让玩家按一个新键。收到后立刻生效并存档；按 ESC 取消。
    /// onFinished(true) = 改成，false = 取消或没收到键。
    /// </summary>
    public static void StartRebind(InputAction action, int bindingIndex, Action<bool> onFinished = null)
    {
        EnsureInit();

        if (action == null || bindingIndex < 0 || bindingIndex >= action.bindings.Count)
        {
            Debug.LogError("[GameInput] StartRebind 拿到了无效的动作或绑定下标。");
            onFinished?.Invoke(false);
            return;
        }

        if (activeRebindOperation != null)
        {
            Debug.LogWarning("[GameInput] 上一次改键监听还没结束，本次请求被忽略。");
            onFinished?.Invoke(false);
            return;
        }

        // 监听期间先把所有动作关掉：否则玩家按空格去绑冲刺，跳跃会在同一帧一起触发。
        // 操作本身不走这些 action，所以关掉不影响收键。
        SetAllEnabled(false);

        // RebindingOperation 是 InputActionRebindingExtensions 里的嵌套类型，
        // 用 var 接住，省掉一长串限定名
        var op = action.PerformInteractiveRebinding(bindingIndex)
            .WithCancelingThrough("<Keyboard>/escape")
            .WithControlsExcluding("<Mouse>/position")
            .WithControlsExcluding("<Mouse>/delta")
            .WithControlsExcluding("<Gamepad>/*")          // 改键盘键时别被手柄抢走
            .OnComplete(o =>
            {
                if (ReferenceEquals(activeRebindOperation, o)) activeRebindOperation = null;
                string conflict = WhoUses(action, bindingIndex, o.selectedControl);
                if (conflict != null)
                {
                    // 只警告不拦：有些游戏就是允许一个键干两件事（比如 S 既是下也是下穿）
                    Debug.LogWarning($"[GameInput] 「{o.selectedControl.displayName}」" +
                                     $"已经被「{conflict}」占用，这次改键会同时触发两个动作。");
                }

                o.Dispose();
                SetAllEnabled(true);
                SaveOverrides();
                onFinished?.Invoke(true);
            })
            .OnCancel(o =>
            {
                if (ReferenceEquals(activeRebindOperation, o)) activeRebindOperation = null;
                o.Dispose();
                SetAllEnabled(true);
                onFinished?.Invoke(false);
            });

        activeRebindOperation = op;
        op.Start();
    }

    /// <summary>外部取消当前改键监听（例如关闭按键设置面板、返回主菜单），不会保存任何改动。</summary>
    public static void CancelRebind()
    {
        InputActionRebindingExtensions.RebindingOperation op = activeRebindOperation;
        activeRebindOperation = null;
        if (op == null) return;

        try
        {
            op.Cancel();
        }
        catch (Exception exception)
        {
            Debug.LogWarning("[GameInput] 取消改键监听时出现异常：" + exception.Message);
            op.Dispose();
            SetAllEnabled(true);
        }
    }

    /// <summary>
    /// 这个键现在被谁占着？返回动作名，没有人用返回 null。
    /// 设置界面拿它做冲突提示，避免玩家把攻击和交互设成同一个键。
    /// </summary>
    public static string WhoUses(InputAction ignoreAction, int ignoreIndex, InputControl control)
    {
        if (control == null) return null;

        for (int i = 0; i < all.Count; i++)
        {
            InputAction a = all[i];
            var bindings = a.bindings;

            for (int j = 0; j < bindings.Count; j++)
            {
                if (a == ignoreAction && j == ignoreIndex) continue;
                if (bindings[j].isComposite) continue;

                string path = bindings[j].effectivePath;
                if (string.IsNullOrEmpty(path)) continue;

                if (InputControlPath.Matches(path, control)) return a.name;
            }
        }

        return null;
    }

    // ═════════════════════════════ 存档 ═════════════════════════════
    /// <summary>批量启停。初始化时开一次；改键监听期间临时全关，避免同一个键顺手触发别的动作。</summary>
    private static void SetAllEnabled(bool on)
    {
        for (int i = 0; i < all.Count; i++)
        {
            if (on) all[i].Enable();
            else all[i].Disable();
        }
    }

    /// <summary>把当前所有绑定覆盖写进 PlayerPrefs。改完键调一次即可。</summary>
    public static void SaveOverrides()
    {
        EnsureInit();

        for (int i = 0; i < all.Count; i++)
            PlayerPrefs.SetString(SaveKey + all[i].name, all[i].SaveBindingOverridesAsJson());

        PlayerPrefs.Save();
    }

    /// <summary>开局读回上次改的键。没存过就什么都不做，用 Build() 里的默认值。</summary>
    public static void LoadOverrides()
    {
        EnsureInit();

        for (int i = 0; i < all.Count; i++)
        {
            string json = PlayerPrefs.GetString(SaveKey + all[i].name, string.Empty);
            if (!string.IsNullOrEmpty(json)) all[i].LoadBindingOverridesFromJson(json);
        }
    }

    /// <summary>恢复默认键位（设置界面的「恢复默认」）。</summary>
    public static void ResetOverrides()
    {
        EnsureInit();

        for (int i = 0; i < all.Count; i++)
        {
            all[i].RemoveAllBindingOverrides();
            PlayerPrefs.DeleteKey(SaveKey + all[i].name);
        }

        PlayerPrefs.Save();
    }
}
