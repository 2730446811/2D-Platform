using UnityEngine;

/// <summary>
/// 冲刺残影：由 PlayerController 从 Player_Network/PlayerFx/DashGhostPool 下预先摆好的子对象里取出复用。
/// 只复制角色当前帧的外观、固定在生成时的世界位置然后淡出；结束时隐藏自己，不创建或销毁任何对象。
/// </summary>
[DisallowMultipleComponent]
public class DashGhost : MonoBehaviour
{
    private SpriteRenderer sr;
    private Color color;
    private float life;
    private float age;
    private Vector3 fixedWorldPosition;
    private Quaternion fixedWorldRotation;

    public bool IsPlaying { get; private set; }

    private void Awake()
    {
        if (sr == null) sr = GetComponent<SpriteRenderer>();
    }

    /// <summary>由一个空闲的池对象开始播放一次残影；位置/旋转在残影存活期间保持世界空间固定。</summary>
    public void Play(Vector3 position, Quaternion rotation, Vector3 worldScale, bool flipX,
                     SpriteRenderer source, Color ghostColor, float ghostLife)
    {
        if (sr == null) sr = GetComponent<SpriteRenderer>();
        if (sr == null || source == null) return;

        fixedWorldPosition = position;
        fixedWorldRotation = rotation;

        sr.sprite = source.sprite;
        sr.flipX = flipX;
        sr.sharedMaterial = source.sharedMaterial;
        sr.sortingLayerName = source.sortingLayerName;
        sr.sortingOrder = source.sortingOrder - 1;
        color = ghostColor;
        sr.color = color;

        // 池对象挂在玩家子级下；用本地缩放换算成和角色相同的世界大小。
        Transform parent = transform.parent;
        if (parent != null)
        {
            Vector3 parentScale = parent.lossyScale;
            transform.localScale = new Vector3(
                Mathf.Approximately(parentScale.x, 0f) ? worldScale.x : worldScale.x / parentScale.x,
                Mathf.Approximately(parentScale.y, 0f) ? worldScale.y : worldScale.y / parentScale.y,
                Mathf.Approximately(parentScale.z, 0f) ? worldScale.z : worldScale.z / parentScale.z);
        }
        else
        {
            transform.localScale = worldScale;
        }

        transform.SetPositionAndRotation(position, rotation);
        age = 0f;
        life = Mathf.Max(0.02f, ghostLife);
        IsPlaying = true;
        if (!gameObject.activeSelf)
            gameObject.SetActive(true);
    }

    private void LateUpdate()
    {
        if (!IsPlaying) return;

        // 父级玩家在移动；残影必须留在出生点，所以每帧结束前把世界位置摆回去。
        transform.SetPositionAndRotation(fixedWorldPosition, fixedWorldRotation);

        age += Time.deltaTime;
        float k = age / life;
        if (k >= 1f)
        {
            Stop();
            return;
        }

        if (sr == null) return;
        Color c = color;
        c.a = color.a * (1f - k);
        sr.color = c;
    }

    public void Stop()
    {
        IsPlaying = false;
        if (sr != null)
        {
            Color c = color;
            c.a = 0f;
            sr.color = c;
        }
        if (gameObject.activeSelf)
            gameObject.SetActive(false);
    }
}
