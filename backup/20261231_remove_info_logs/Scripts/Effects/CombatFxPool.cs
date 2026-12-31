using UnityEngine;

/// <summary>
/// 巴雷特命中敌人时的打击特效池，挂在 Mission 场景根对象 CombatFx 上。
/// 子节点 HitEffect_01..04 是场景里预先摆好的真实 SpriteRenderer，默认隐藏；
/// 服务端广播命中点后，这里只负责把空闲对象移到命中点并重新播放，不在运行时 new GameObject。
/// </summary>
[DisallowMultipleComponent]
public sealed class CombatFxPool : MonoBehaviour
{
    [SerializeField] private SpriteSheetEffect[] hitEffects;
    [SerializeField] private float effectZ = 0f;

    private int nextIndex;

    public static CombatFxPool Instance { get; private set; }

    private void Awake()
    {
        Instance = this;
    }

    private void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
    }

    public void PlayHit(Vector2 worldPoint)
    {
        if (hitEffects == null || hitEffects.Length == 0) return;

        SpriteSheetEffect chosen = null;
        int count = hitEffects.Length;

        // 优先拿当前隐藏的对象，避免连续穿透命中时把上一发还没播完的特效顶掉。
        for (int i = 0; i < count; i++)
        {
            int index = (nextIndex + i) % count;
            SpriteSheetEffect candidate = hitEffects[index];
            if (candidate == null) continue;
            if (!candidate.gameObject.activeSelf)
            {
                chosen = candidate;
                nextIndex = (index + 1) % count;
                break;
            }
        }

        if (chosen == null)
        {
            chosen = hitEffects[nextIndex % count];
            nextIndex = (nextIndex + 1) % count;
        }
        if (chosen == null) return;

        chosen.transform.position = new Vector3(worldPoint.x, worldPoint.y, effectZ);
        chosen.transform.rotation = Quaternion.identity;
        chosen.Play();
    }
}
