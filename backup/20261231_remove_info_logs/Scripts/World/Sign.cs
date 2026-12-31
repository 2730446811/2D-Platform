using UnityEngine;

/// <summary>
/// 告示牌（Sign）：靠近按 E 弹出文字，一次翻一页，最后一页再按一次关掉。
///
/// 它只准备「说什么」。提示、按键、面板开合、翻页全部归 InteractionManager，
/// 所以以后把 HUD 换个样子、或者把对话框改成气泡，这个文件一个字都不用改。
///
/// 曾经的坑：这份文件最早是个空类（public class Sign 没继承 MonoBehaviour），
/// 在 Inspector 里根本挂不上去，牌子上什么都不会发生，也不会有任何报错提示。
/// 继承 Interactable 之后，至少「挂错了、范围配错了」都会被管理器点名。
/// </summary>
public class Sign : Interactable
{
    // ───────────────────────────── 内容 ─────────────────────────────
    // 分组名跟 EnemySlime 一致：子类不接着基类的 ①②③ 往下编，
    // 因为 Unity 会把基类字段排在子类字段下面，编号看着是倒的
    [Header("告示牌 · 内容 Content")]
    [Tooltip("一页一个元素。第一页是按下 E 时立刻显示的，之后每按一次往后翻；3 行以内最好读，" +
             "面板宽度就那么大，长句子会被折成两行")]
    [TextArea(2, 4)]
    public string[] pages =
    {
        "这块牌子还没写字。",
        "在 Sign 组件的 Pages 里一行一行往下加就行。",
    };

    public override void Interact(InteractionManager ui) => ui.ShowPages(pages);
}
