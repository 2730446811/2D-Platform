using UnityEngine;

/// <summary>
/// 通用精灵表逐帧播放器：只负责把场景/预制体里已经切好的 Sprite 帧按帧率切换。
/// 不创建图片、不创建材质、不生成对象，播放结束只隐藏自己；可挂在常驻特效对象上反复复用。
/// </summary>
[DisallowMultipleComponent]
public sealed class SpriteSheetEffect : MonoBehaviour
{
    [Header("场景/预制体里预先绑定好的资源")]
    [SerializeField] private SpriteRenderer targetRenderer;
    [SerializeField] private Sprite[] frames;

    [Header("播放参数")]
    [Min(1f)]
    [SerializeField] private float framesPerSecond = 16f;
    [SerializeField] private bool loop;
    [SerializeField] private bool deactivateOnFinish = true;
    [SerializeField] private bool useUnscaledTime = true;

    private int frameIndex;
    private float elapsed;
    private bool playing;

    public bool IsPlaying => playing;

    private void Awake()
    {
        if (targetRenderer == null)
            targetRenderer = GetComponent<SpriteRenderer>();
    }

    private void OnDisable()
    {
        playing = false;
    }

    /// <summary>重置到第 0 帧并开始播放；调用方可以先把对象移动到命中点/枪口。</summary>
    public void Play()
    {
        if (frames == null || frames.Length == 0 || targetRenderer == null)
            return;

        if (!gameObject.activeSelf)
            gameObject.SetActive(true);

        targetRenderer.enabled = true;
        frameIndex = 0;
        elapsed = 0f;
        playing = true;
        ApplyCurrentFrame();
    }

    public void StopAndHide()
    {
        playing = false;
        if (targetRenderer != null)
            targetRenderer.enabled = false;
        if (deactivateOnFinish && gameObject.activeSelf)
            gameObject.SetActive(false);
    }

    private void Update()
    {
        if (!playing || frames == null || frames.Length == 0 || targetRenderer == null)
            return;

        float delta = useUnscaledTime ? Time.unscaledDeltaTime : Time.deltaTime;
        elapsed += Mathf.Max(0f, delta);
        float interval = 1f / Mathf.Max(0.01f, framesPerSecond);

        while (elapsed >= interval)
        {
            elapsed -= interval;
            frameIndex++;
            if (frameIndex >= frames.Length)
            {
                if (loop)
                {
                    frameIndex = 0;
                }
                else
                {
                    Finish();
                    return;
                }
            }
        }

        ApplyCurrentFrame();
    }

    private void ApplyCurrentFrame()
    {
        if (targetRenderer == null || frames == null || frames.Length == 0) return;
        frameIndex = Mathf.Clamp(frameIndex, 0, frames.Length - 1);
        targetRenderer.sprite = frames[frameIndex];
    }

    private void Finish()
    {
        playing = false;
        ApplyCurrentFrame();
        if (deactivateOnFinish)
        {
            targetRenderer.enabled = false;
            if (gameObject.activeSelf)
                gameObject.SetActive(false);
        }
    }
}
