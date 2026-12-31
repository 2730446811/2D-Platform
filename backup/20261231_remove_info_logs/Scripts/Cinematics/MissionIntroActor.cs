using UnityEngine;

/// <summary>
/// Mission 开场演出用的本地角色替身（Mission/Region_A/IntroPlayerActor）。
/// 它只复制本地玩家的外观与 Animator 控制器，由 Timeline 驱动位置；
/// 真实玩家、刚体和 NetworkPlayer 在演出期间原地不动，避免联机同步或物理状态被演出污染。
/// </summary>
[DisallowMultipleComponent]
public sealed class MissionIntroActor : MonoBehaviour
{
    [Header("视觉组件（由场景构建工具填写）")]
    public SpriteRenderer spriteRenderer;
    public Animator animator;

    [Header("玩家 Animator 的状态名")]
    public string idleStateName = "Idle";
    public string runStateName = "Run";

    [Header("玩家 Animator 的布尔参数名（用于锁住状态，避免被默认参数切去跳跃）")]
    public string paramIsRun = "IsRun";
    public string paramIsGrounded = "IsGrounded";
    public string paramIsFalling = "IsFalling";

    private bool prepared;
    private bool runningState;
    private bool currentRunVisual;

    private int hashIsRun;
    private int hashIsGrounded;
    private int hashIsFalling;
    private bool hasIsRun;
    private bool hasIsGrounded;
    private bool hasIsFalling;

    private void Awake()
    {
        ResolveRefs();
    }

    private void ResolveRefs()
    {
        if (spriteRenderer == null) spriteRenderer = GetComponent<SpriteRenderer>();
        if (animator == null) animator = GetComponent<Animator>();
    }

    /// <summary>
    /// 演出开始时由 MissionIntroController 调用：复制本地玩家的当前精灵、排序层和 Animator 控制器。
    /// source 可以传本地玩家的 SpriteRenderer（即使它已被临时隐藏也能读取属性）。
    /// </summary>
    public void Prepare(SpriteRenderer source, RuntimeAnimatorController controller)
    {
        ResolveRefs();
        prepared = false;
        runningState = false;
        currentRunVisual = false;

        if (spriteRenderer != null)
        {
            if (source != null)
            {
                spriteRenderer.sprite = source.sprite;
                spriteRenderer.color = source.color;
                spriteRenderer.flipX = false;
                spriteRenderer.flipY = source.flipY;
                spriteRenderer.sortingLayerID = source.sortingLayerID;
                spriteRenderer.sortingOrder = source.sortingOrder;
                spriteRenderer.sharedMaterial = source.sharedMaterial;
            }
            spriteRenderer.enabled = true;
        }

        if (animator != null)
        {
            if (controller != null) animator.runtimeAnimatorController = controller;
            animator.applyRootMotion = false;
            animator.enabled = true;
            CacheParameters();
        }

        prepared = true;
        ApplyLocomotionParameters(false);
        PlayVisual(false, true);
    }

    /// <summary>由 MissionIntroStage 按 Timeline 的 actorProgress 切换待机/跑步动画。</summary>
    public void SetRunning(bool running)
    {
        if (!prepared) return;
        // 每帧都同步布尔参数：替身复用玩家控制器，参数若停在默认值（未落地），
        // 状态机会在下一帧把 Run 切去 Jump，看上去就是跑动卡住或动作乱跳。
        ApplyLocomotionParameters(running);
        if (runningState == running && currentRunVisual == running) return;
        runningState = running;
        PlayVisual(running, false);
    }

    private void PlayVisual(bool run, bool force)
    {
        if (animator == null || animator.runtimeAnimatorController == null) return;
        if (!force && currentRunVisual == run) return;
        currentRunVisual = run;
        string stateName = run ? runStateName : idleStateName;
        if (string.IsNullOrEmpty(stateName)) return;
        ApplyLocomotionParameters(run);
        animator.Play(stateName, 0, 0f);
    }

    private void CacheParameters()
    {
        hasIsRun = false;
        hasIsGrounded = false;
        hasIsFalling = false;
        if (animator == null)
            return;

        AnimatorControllerParameter[] parameters = animator.parameters;
        for (int i = 0; i < parameters.Length; i++)
        {
            AnimatorControllerParameter parameter = parameters[i];
            if (parameter.type != AnimatorControllerParameterType.Bool) continue;
            if (parameter.name == paramIsRun) { hashIsRun = parameter.nameHash; hasIsRun = true; }
            else if (parameter.name == paramIsGrounded) { hashIsGrounded = parameter.nameHash; hasIsGrounded = true; }
            else if (parameter.name == paramIsFalling) { hashIsFalling = parameter.nameHash; hasIsFalling = true; }
        }
    }

    private void ApplyLocomotionParameters(bool run)
    {
        if (animator == null || animator.runtimeAnimatorController == null) return;
        if (hasIsGrounded) animator.SetBool(hashIsGrounded, true);
        if (hasIsFalling) animator.SetBool(hashIsFalling, false);
        if (hasIsRun) animator.SetBool(hashIsRun, run);
    }
}