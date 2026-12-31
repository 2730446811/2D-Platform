using UnityEngine;

/// <summary>
/// 玩家喝下生命药水后播放治疗特效。特效对象是 Player_Network 预制体里的 PlayerFx/HealEffect，
/// 默认隐藏，脚本只负责激活并让 SpriteSheetEffect 从第 0 帧重播。
/// </summary>
[DisallowMultipleComponent]
public sealed class PotionHealVisual : MonoBehaviour
{
    [SerializeField] private GameObject healEffectRoot;
    [SerializeField] private SpriteSheetEffect healEffect;

    public void Play()
    {
        if (healEffect != null)
        {
            healEffect.Play();
            return;
        }

        if (healEffectRoot != null && !healEffectRoot.activeSelf)
            healEffectRoot.SetActive(true);
    }
}
