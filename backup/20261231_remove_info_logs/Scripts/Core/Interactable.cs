using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 可交互物基类（Interactable）：告示牌、NPC、宝箱、门都继承它。
///
/// 分工：
///   Interactable        → 声明「我离多近算够得着」「提示挂在哪儿」「按下键那天我要做什么」
///   InteractionManager  → 挑最近的一个、画 [E]、接按键、管面板的翻页和关闭
///   子类（如 Sign）     → 只提供内容，不知道 HUD 长什么样
///
/// 为什么不用「碰撞体 + OnTriggerEnter」判定靠近：
///   1. 项目里 Queries Start In Colliders 是开着的，触发器尺寸和视觉尺寸一旦不一致，
///      就会表现成「贴着牌子没反应」；
///   2. 交互范围是手感数值（0.8 宽的牌子，玩家站 1.5 格内就该能读），
///      用碰撞体表达就得为了手感去改碰撞体，回头又会影响别的判定；
///   3. 注册表 + 距离比较，判定只写在 InteractionManager 一处，不会被碰撞矩阵牵着走。
///
/// 子类不要写 OnEnable / OnDisable —— 基类靠这两个方法维护注册表，写了会把它盖掉。
/// 需要开关交互就调 enabled = false。
/// </summary>
public abstract class Interactable : MonoBehaviour
{
    // ───────────────────────────── ① 交互范围 ─────────────────────────────
    [Header("① 交互范围 Range")]
    [Tooltip("玩家进入这个距离才能交互（世界单位，1 = 一格）。比精灵大一圈比较顺手，" +
             "给太小会出现「贴着牌子还要挪半步才出提示」")]
    [Min(0.1f)] public float range = 1.6f;

    [Tooltip("提示气泡的落点，相对本物体的偏移。牌子是竖长条，往上抬一点才不会被自己的像素盖住")]
    public Vector2 promptOffset = new Vector2(0f, 0.9f);

    // ───────────────────────────── 注册表 ─────────────────────────────
    // 场景里的可交互物只有几十个，Contains 的线性查找比维护字典省事，也不会因为漏删留下僵尸项
    private static readonly List<Interactable> all = new List<Interactable>(8);

    /// <summary>
    /// 当前是否允许显示交互提示并接受交互。
    /// 默认一直可用；需要按任务阶段开放/关闭的交互物（例如清完波次才能对话的 NPC）覆盖它。
    /// </summary>
    public virtual bool CanInteract => true;

    /// <summary>所有启用中的可交互物。管理器每帧只从这里挑，不去扫全场景。</summary>
    public static IReadOnlyList<Interactable> All => all;

    private void OnEnable()
    {
        if (!all.Contains(this)) all.Add(this);
    }

    private void OnDisable()
    {
        all.Remove(this);
    }

    // ───────────────────────────── 对外 ─────────────────────────────
    /// <summary>提示画在哪儿（世界坐标）。管理器拿它做屏幕投影。</summary>
    public Vector3 PromptPosition => transform.position + (Vector3)promptOffset;

    /// <summary>平方距离。管理器要比较远近，开方在外层不需要。</summary>
    public float SqrDistanceTo(Vector3 pos) => (pos - transform.position).sqrMagnitude;

    /// <summary>玩家当前位置算不算够得着。</summary>
    public bool InRange(Vector3 playerPos) => (playerPos - transform.position).sqrMagnitude <= range * range;

    /// <summary>
    /// 被按下交互键时调用。ui 是管理器，交互物只负责说「我要展示什么」，
    /// 不自己去 HUD 上找面板 —— 换一套 UI 时不用改这里。
    /// </summary>
    public abstract void Interact(InteractionManager ui);

    // ───────────────────────────── 编辑器辅助 ─────────────────────────────
    // 选中物体就能看到「站哪儿才出提示」。提示不出来时先看这两个圈，
    // 九成是 Range 太小、或者 Prompt Offset 把提示挪到屏幕外了。
    private void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(0.4f, 1f, 0.9f, 0.9f);
        Gizmos.DrawWireSphere(transform.position, range);

        Gizmos.color = new Color(1f, 0.9f, 0.3f, 0.9f);
        Gizmos.DrawWireSphere(PromptPosition, 0.06f);
        Gizmos.DrawLine(transform.position, PromptPosition);
    }
}
