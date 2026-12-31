using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

/// <summary>
/// 一键重建玩家的动画状态机。
///
/// 为什么需要它：
///   Player.controller 是二进制式资产，Unity 在运行时把内存里的版本写回磁盘，
///   从外部改文本经常被整份覆盖（表现为「改完只剩一根箭头」）。
///   这个工具让 Unity 自己来写资产，改完不会被覆盖。
///
/// 怎么用：
///   Unity 菜单 Tools ▸ 玩家动画 ▸ 重建状态机
///   然后把 Console 里输出的「出口条数」对一眼即可。
///
/// 以后要调整动作链，只改下面三张表（SPEED / TRANSITIONS / ANY），再点一次菜单。
/// </summary>
public static class PlayerAnimatorBuilder
{
    internal const string CtrlPath = "Assets/Art/Animations/Player/Player.controller";
    const string ClipDir  = "Assets/Art/Animations/Player";

    // ── 状态摆放位置（只影响 Animator 窗口里的排版，不影响逻辑）
    static readonly (string name, float x, float y)[] LAYOUT =
    {
        ("Dead",   120, 120), ("Idle",   420, 300), ("Run",    650, 300),
        ("Jump",   560, 180), ("Fall",   420, 180), ("Attack", 560,  60),
        ("Hit",    700,  60), ("Climb",  650, 430), ("Dash",   300,  60),
    };

    // ── 播放速度：0 = 定格一帧（待机/起跳），<1 = 慢放（下落），1 = 原速
    static readonly Dictionary<string, float> SPEED = new Dictionary<string, float>
    {
        { "Idle", 0f }, { "Run", 1.5f }, { "Jump", 0f }, { "Fall", 0.4f },
        { "Attack", 1f }, { "Hit", 1f }, { "Dead", 1f }, { "Climb", 1f },
        // 冲刺只有一张图（PlayerSheet_5），速度无所谓，靠 IsDashing 退出
        { "Dash", 1f },
    };

    // ── Animator 参数（名字必须和 PlayerController.cs 里的一致）
    static readonly (string name, AnimatorControllerParameterType type)[] PARAMS =
    {
        ("IsRun",      AnimatorControllerParameterType.Bool),
        ("IsGrounded", AnimatorControllerParameterType.Bool),
        ("IsFalling",  AnimatorControllerParameterType.Bool),
        ("IsClimbing", AnimatorControllerParameterType.Bool),
        ("IsDashing",  AnimatorControllerParameterType.Bool),
        ("Attack",     AnimatorControllerParameterType.Trigger),
        ("Hit",        AnimatorControllerParameterType.Trigger),
        ("Dead",       AnimatorControllerParameterType.Trigger),
        ("Dash",       AnimatorControllerParameterType.Trigger),
    };

    // ── 状态之间的转换。顺序即优先级，先满足的先生效。
    //    条件写法： "IsRun" = 等于 true， "!IsRun" = 等于 false
    //    exit=true 表示等动画播到 exitTime 再切；false 表示条件一满足立刻切
    static readonly (string from, string to, string[] cond, float blend, bool exit, float exitTime)[] TRANSITIONS =
    {
        // 地面待机：按方向键就跑，走空就跳 / 落
        ("Idle",   "Run",    new[] { "IsGrounded",  "IsRun"  },            0.08f, false, 1f),
        ("Idle",   "Fall",   new[] { "!IsGrounded", "IsFalling"  },         0.06f, false, 1f),
        ("Idle",   "Jump",   new[] { "!IsGrounded", "!IsFalling" },         0.06f, false, 1f),

        // 地面奔跑：松手回待机，走空就跳 / 落
        ("Run",    "Idle",   new[] { "IsGrounded",  "!IsRun" },            0.10f, false, 1f),
        ("Run",    "Fall",   new[] { "!IsGrounded", "IsFalling"  },         0.06f, false, 1f),
        ("Run",    "Jump",   new[] { "!IsGrounded", "!IsFalling" },         0.06f, false, 1f),

        // 上升：到最高点转下落；落地按「有没有输入」直接回跑或站
        ("Jump",   "Fall",   new[] { "IsFalling" },                        0.06f, false, 1f),
        ("Jump",   "Run",    new[] { "IsGrounded",  "IsRun"  },            0.08f, false, 1f),
        ("Jump",   "Idle",   new[] { "IsGrounded",  "!IsRun" },            0.08f, false, 1f),

        // 下落：二段跳时重播起跳；落地分流
        ("Fall",   "Jump",   new[] { "!IsGrounded", "!IsFalling" },         0.06f, false, 1f),
        ("Fall",   "Run",    new[] { "IsGrounded",  "IsRun"  },            0.08f, false, 1f),
        ("Fall",   "Idle",   new[] { "IsGrounded",  "!IsRun" },            0.08f, false, 1f),

        // 攻击 / 受击：播到 90% 再按「地面还是空中 + 在跑还是站住」分流
        ("Attack", "Run",    new[] { "IsGrounded",  "IsRun"  },            0.15f, true, 0.9f),
        ("Attack", "Idle",   new[] { "IsGrounded",  "!IsRun" },            0.12f, true, 0.9f),
        ("Attack", "Fall",   new[] { "!IsGrounded", "IsFalling"  },         0.08f, true, 0.9f),
        ("Attack", "Jump",   new[] { "!IsGrounded", "!IsFalling" },         0.08f, true, 0.9f),

        ("Hit",    "Run",    new[] { "IsGrounded",  "IsRun"  },            0.15f, true, 0.9f),
        ("Hit",    "Idle",   new[] { "IsGrounded",  "!IsRun" },            0.12f, true, 0.9f),
        ("Hit",    "Fall",   new[] { "!IsGrounded", "IsFalling"  },         0.08f, true, 0.9f),
        ("Hit",    "Jump",   new[] { "!IsGrounded", "!IsFalling" },         0.08f, true, 0.9f),

        // 死亡：播完回待机。想做「倒地不起」就把这一行删掉，由脚本 Revive() 复位
        ("Dead",   "Idle",   new string[0],                                0.20f, true, 1f),

        // 冲刺：由触发器和布尔驱动，不看 exitTime。
        // IsDashing 一假（冲刺结束），立刻按「地面/空中 + 有没有在跑」分流回正常状态，
        // 所以把 Dash Time 改成 0.1 或 0.4 都不需要动动画。
        ("Dash",   "Run",    new[] { "!IsDashing", "IsGrounded",  "IsRun"  },  0.06f, false, 1f),
        ("Dash",   "Idle",   new[] { "!IsDashing", "IsGrounded",  "!IsRun" },  0.06f, false, 1f),
        ("Dash",   "Fall",   new[] { "!IsDashing", "!IsGrounded", "IsFalling"  }, 0.05f, false, 1f),
        ("Dash",   "Jump",   new[] { "!IsDashing", "!IsGrounded", "!IsFalling" }, 0.05f, false, 1f),
    };

    // ── Any State 转换（由 Trigger 从任意状态打断）
    //    顺序 = 优先级。Dash 放最后：死亡 / 受击 / 攻击都比冲刺优先，
    //    不然冲刺途中死了会继续播冲刺姿势。
    static readonly (string to, string cond)[] ANY =
    {
        ("Attack", "Attack"),
        ("Hit",    "Hit"),
        ("Dead",   "Dead"),
        ("Dash",   "Dash"),
    };

    [MenuItem("Tools/玩家动画/重建状态机")]
    public static void Rebuild()
    {
        var ctrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(CtrlPath);
        if (ctrl == null)
        {
            Debug.LogError($"[动画] 找不到控制器：{CtrlPath}");
            return;
        }
        if (ctrl.layers.Length == 0 || ctrl.layers[0].stateMachine == null)
        {
            Debug.LogError("[动画] 控制器没有 Base Layer，无法重建");
            return;
        }

        var sm = ctrl.layers[0].stateMachine;

        // 0) 冲刺剪辑：缺了就现场生成（单帧 PlayerSheet_5），不用手工建 .anim
        EnsureDashClip();

        // 1) 参数：缺什么补什么，已有的不动
        int addedParams = 0;
        foreach (var (name, type) in PARAMS)
        {
            if (ctrl.parameters.Any(p => p.name == name)) continue;
            ctrl.AddParameter(name, type);
            addedParams++;
        }

        // 2) 清空旧状态与旧 AnyState 转换
        foreach (var child in sm.states.ToArray()) sm.RemoveState(child.state);
        foreach (var tr in sm.anyStateTransitions.ToArray()) sm.RemoveAnyStateTransition(tr);

        // 3) 建状态
        var states = new Dictionary<string, AnimatorState>();
        foreach (var (name, x, y) in LAYOUT)
        {
            var st = sm.AddState(name, new Vector3(x, y, 0f));
            st.speed = SPEED.TryGetValue(name, out float sp) ? sp : 1f;
            st.motion = AssetDatabase.LoadAssetAtPath<AnimationClip>($"{ClipDir}/{name}.anim");
            if (st.motion == null) Debug.LogWarning($"[动画] 缺少剪辑：{ClipDir}/{name}.anim");
            states[name] = st;
        }
        sm.defaultState     = states["Idle"];
        sm.anyStatePosition = new Vector3(420, 470, 0);
        sm.entryPosition    = new Vector3(250, 300, 0);
        sm.exitPosition     = new Vector3(250, 430, 0);

        // 4) 建转换（添加顺序就是优先级）
        int n = 0;
        foreach (var (from, to, cond, blend, exit, exitTime) in TRANSITIONS)
        {
            if (!states.ContainsKey(from) || !states.ContainsKey(to)) continue;
            var tr = states[from].AddTransition(states[to]);
            tr.hasExitTime       = exit;
            tr.exitTime          = exitTime;
            tr.duration          = blend;
            tr.hasFixedDuration  = true;
            tr.canTransitionToSelf = false;
            Apply(tr, cond);
            n++;
        }
        foreach (var (to, cond) in ANY)
        {
            if (!states.ContainsKey(to)) continue;
            var tr = sm.AddAnyStateTransition(states[to]);
            tr.hasExitTime       = false;
            tr.exitTime          = 1f;
            tr.duration          = 0.05f;
            tr.hasFixedDuration  = true;
            tr.canTransitionToSelf = true;
            Apply(tr, new[] { cond });
            n++;
        }

        EditorUtility.SetDirty(ctrl);
        AssetDatabase.SaveAssets();

        // 5) 自检输出：照这个表核对箭头数量
        var sb = new StringBuilder();
        sb.AppendLine($"[动画] 重建完成：{states.Count} 个状态 / {n} 条转换 / 新参数 {addedParams} 个");
        foreach (var kv in states)
            sb.AppendLine($"    {kv.Key,-7} 出口 {kv.Value.transitions.Length} 条   速度 {kv.Value.speed}");
        Debug.Log(sb.ToString());
    }

    // ───────────────────────────── 只补冲刺（增量） ─────────────────────────────
    /// <summary>
    /// 只把 Dash 的状态 / 参数 / 过渡补进现有控制器，不清空其它状态。
    /// 已经手调过 Idle、Run 的过渡时长的话，用这个，别点「重建状态机」。
    /// </summary>
    [MenuItem("Tools/玩家动画/添加冲刺状态（增量）")]
    public static void AddDash()
    {
        var ctrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(CtrlPath);
        if (ctrl == null) { Debug.LogError($"[动画] 找不到控制器：{CtrlPath}"); return; }
        if (ctrl.layers.Length == 0 || ctrl.layers[0].stateMachine == null)
        { Debug.LogError("[动画] 控制器没有 Base Layer，无法添加冲刺"); return; }

        var sm = ctrl.layers[0].stateMachine;

        int addedParams = 0;
        if (EnsureParam(ctrl, "IsDashing", AnimatorControllerParameterType.Bool)) addedParams++;
        if (EnsureParam(ctrl, "Dash", AnimatorControllerParameterType.Trigger)) addedParams++;

        var clip = EnsureDashClip();
        if (clip == null) return;

        AnimatorState dash = null;
        foreach (var child in sm.states)
            if (child.state.name == "Dash") dash = child.state;

        bool addedState = dash == null;
        if (addedState)
        {
            dash = sm.AddState("Dash", new Vector3(300, 60, 0));
            dash.speed = 1f;
        }

        // 只在没挂动画时才塞默认剪辑：你手动给 Dash 换过图，重复点菜单不会被覆盖
        if (dash.motion == null) dash.motion = clip;

        // AnyState → Dash。已经有一条指向 Dash 的就跳过，避免重复点击加出两条。
        bool hasAny = false;
        foreach (var tr in sm.anyStateTransitions)
            if (tr.destinationState == dash) hasAny = true;

        if (!hasAny)
        {
            var tr = sm.AddAnyStateTransition(dash);
            tr.hasExitTime = false;
            tr.exitTime = 1f;
            tr.duration = 0.04f;
            tr.hasFixedDuration = true;
            tr.canTransitionToSelf = false;
            tr.AddCondition(AnimatorConditionMode.If, 0f, "Dash");
        }

        // 出口照主表里 from == "Dash" 的那几行补，已有的不重复加
        int addedTr = 0;
        foreach (var (from, to, cond, blend, exit, exitTime) in TRANSITIONS)
        {
            if (from != "Dash") continue;

            AnimatorState target = null;
            foreach (var child in sm.states)
                if (child.state.name == to) target = child.state;
            if (target == null) continue;

            if (EnsureTransition(dash, target, cond, blend, exit, exitTime)) addedTr++;
        }

        EditorUtility.SetDirty(ctrl);
        AssetDatabase.SaveAssets();

        Debug.Log($"[动画] 冲刺已接好：状态 {(addedState ? "新建" : "已存在")}，出口 +{addedTr} 条，参数 +{addedParams} 个。\n" +
                  "        进 Play 按 Shift 试；冲刺途中死亡 / 受击 / 攻击会优先打断它。");
    }

    [MenuItem("Tools/玩家动画/检查状态机")]
    public static void Verify()
    {
        var ctrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(CtrlPath);
        if (ctrl == null) { Debug.LogError($"[动画] 找不到控制器：{CtrlPath}"); return; }

        var sm = ctrl.layers[0].stateMachine;
        var sb = new StringBuilder();
        sb.AppendLine($"[动画] 当前 {sm.states.Length} 个状态 / {sm.anyStateTransitions.Length} 条 AnyState 转换 " +
                      $"/ 默认状态 {sm.defaultState?.name ?? "无"}");
        foreach (var child in sm.states)
            sb.AppendLine($"    {child.state.name,-7} 出口 {child.state.transitions.Length} 条");
        Debug.Log(sb.ToString());
    }

    static void Apply(AnimatorStateTransition tr, string[] conds)
    {
        foreach (var c in conds)
        {
            bool not  = c.StartsWith("!");
            string nm = not ? c.Substring(1) : c;
            tr.AddCondition(not ? AnimatorConditionMode.IfNot : AnimatorConditionMode.If, 0f, nm);
        }
    }

    /// <summary>参数不存在才加，返回是否真的加了。</summary>
    static bool EnsureParam(AnimatorController ctrl, string name, AnimatorControllerParameterType type)
    {
        foreach (var p in ctrl.parameters)
            if (p.name == name) return false;

        ctrl.AddParameter(name, type);
        return true;
    }

    /// <summary>这条 from→to 的过渡不存在才建，返回是否真的建了。</summary>
    static bool EnsureTransition(AnimatorState from, AnimatorState to, string[] cond,
                                 float blend, bool exit, float exitTime)
    {
        foreach (var tr in from.transitions)
            if (tr.destinationState == to) return false;

        var t = from.AddTransition(to);
        t.hasExitTime      = exit;
        t.exitTime         = exitTime;
        t.duration         = blend;
        t.hasFixedDuration = true;
        t.canTransitionToSelf = false;
        Apply(t, cond);
        return true;
    }

    /// <summary>
    /// 冲刺剪辑：单帧 PlayerSheet_5，由 Unity 自己序列化，不手写 .anim。
    /// 已存在就直接复用，不会覆盖你在 Animation 窗口里改过的东西。
    /// </summary>
    static AnimationClip EnsureDashClip()
    {
        string path = $"{ClipDir}/Dash.anim";
        var exist = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
        if (exist != null) return exist;

        var sprite = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Art/Sprites/Player/PlayerSheet_5.asset");
        if (sprite == null)
        {
            Debug.LogError("[动画] 找不到冲刺用的 Sprite：Assets/Art/Sprites/Player/PlayerSheet_5.asset");
            return null;
        }

        var clip = new AnimationClip { name = "Dash", frameRate = 12f };

        var binding = new EditorCurveBinding
        {
            type         = typeof(SpriteRenderer),
            path         = "",
            propertyName = "m_Sprite",
        };
        AnimationUtility.SetObjectReferenceCurve(clip, binding, new[]
        {
            new ObjectReferenceKeyframe { time = 0f, value = sprite },
        });

        // 0.2 秒：比默认 Dash Time（0.16）略长，冲刺没结束动画不会先播完。
        // 不循环：一张定格图，循环没意义；真正决定何时退出的是 IsDashing。
        var settings = AnimationUtility.GetAnimationClipSettings(clip);
        settings.startTime = 0f;
        settings.stopTime  = 0.2f;
        settings.loopTime  = false;
        AnimationUtility.SetAnimationClipSettings(clip, settings);

        AssetDatabase.CreateAsset(clip, path);
        AssetDatabase.SaveAssets();

        Debug.Log($"[动画] 已生成冲刺剪辑：{path}（单帧 PlayerSheet_5）");
        return clip;
    }
}

/// <summary>
/// 启动自检：每次打开工程 / 重新编译后，检查一次动画状态机是否完整。
/// 一旦发现缺转换（比如被外部文本编辑写坏、或被旧版本覆盖），
/// 直接在 Console 里打印黄字告诉你去点哪个菜单——不依赖任何人记得。
/// 只报警，不自动修改，避免和你手动调的东西打架。
/// </summary>
[InitializeOnLoad]
public static class PlayerAnimatorHealthCheck
{
    static PlayerAnimatorHealthCheck()
    {
        EditorApplication.delayCall += Check;
    }

    // 每个状态「至少应该有几条出口」。数字和上面 TRANSITIONS 表对应，
    // 以后你改动作链时顺手改这里，自检就不会误报。
    static readonly Dictionary<string, int> EXPECT_MIN_EXITS = new Dictionary<string, int>
    {
        { "Idle", 3 }, { "Run", 3 }, { "Jump", 2 }, { "Fall", 2 },
        { "Attack", 4 }, { "Hit", 4 }, { "Dash", 4 },
    };

    static void Check()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;

        var ctrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(PlayerAnimatorBuilder.CtrlPath);
        if (ctrl == null) return;   // 还没建控制器，不打扰

        var sm = ctrl.layers.Length > 0 ? ctrl.layers[0].stateMachine : null;
        if (sm == null) return;

        var broken = new List<string>();
        foreach (var child in sm.states)
        {
            if (EXPECT_MIN_EXITS.TryGetValue(child.state.name, out int min) &&
                child.state.transitions.Length < min)
                broken.Add($"{child.state.name}（{child.state.transitions.Length}/{min} 条出口）");
        }
        if (sm.defaultState == null) broken.Add("默认状态为空");

        if (broken.Count == 0) return;

        Debug.LogWarning(
            "[动画] 状态机不完整：" + string.Join("、", broken) + "\n" +
            "修复：菜单 Tools ▸ 玩家动画 ▸ 重建状态机（点一次就好，会自动保存）。\n" +
            "提醒：不要用文本编辑器改 Player.controller，也不要只按 Ctrl+S —— 那样只会把残缺结构再存一遍。");
    }
}
