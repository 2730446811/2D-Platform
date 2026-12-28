using Unity.Netcode;
using UnityEngine;

/// <summary>
/// P5 战斗反馈的统一入口：镜头震动 + 本地屏幕受击/爆炸红边。
///
/// 这里只做「本地表现」：震屏只改本机相机，红边只画在本机屏幕；
/// 不在这里改血量、伤害或任何玩法状态，也不需要走网络。
/// </summary>
public static class CombatFeedback
{
    private const float DamageFlashDuration = 0.38f;
    private const float DamageFlashPeak = 0.42f;
    private const float BlastFlashDuration = 0.50f;
    private const float BlastFlashPeak = 0.55f;
    private const float EnemyShakeRange = 9f;

    private static float damageFlashStartedAt = -100f;
    private static float blastFlashStartedAt = -100f;

    /// <summary>玩家刚受伤时，屏幕边缘红色渐隐的当前透明度。</summary>
    public static float DamageFlashAlpha => FlashAlpha(damageFlashStartedAt, DamageFlashDuration, DamageFlashPeak);

    /// <summary>炸弹引爆时，屏幕边缘暖色渐隐的当前透明度。</summary>
    public static float BlastFlashAlpha => FlashAlpha(blastFlashStartedAt, BlastFlashDuration, BlastFlashPeak);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        damageFlashStartedAt = -100f;
        blastFlashStartedAt = -100f;
    }

    private static float FlashAlpha(float startedAt, float duration, float peak)
    {
        float age = Time.unscaledTime - startedAt;
        if (age < 0f || age >= duration) return 0f;
        float remaining = 1f - age / duration;
        return peak * remaining * remaining;
    }

    /// <summary>把一次镜头震动交给当前相机。strength 0~1，duration 秒。</summary>
    public static void Shake(float strength, float duration)
    {
        CameraFollow follow = FindCameraFollow();
        if (follow != null)
            follow.AddShake(strength, duration);
    }

    /// <summary>重落地：落地越快，震得越明显（普通落地不调用）。</summary>
    public static void NotifyHardLanding(float impactSpeed)
    {
        float strength = Mathf.Lerp(0.18f, 0.38f, Mathf.InverseLerp(14.5f, 28f, impactSpeed));
        Shake(strength, 0.16f);
    }

    /// <summary>只有本地 Owner 在 PlayDamageFeedback 里调用。</summary>
    public static void NotifyPlayerDamaged()
    {
        damageFlashStartedAt = Time.unscaledTime;
        Shake(0.55f, 0.22f);
    }

    /// <summary>只有本地 Owner 的 PlayerController.Die 会调用。</summary>
    public static void NotifyPlayerDied()
    {
        damageFlashStartedAt = Time.unscaledTime;
        Shake(0.8f, 0.38f);
    }

    /// <summary>任何一端本地击杀敌人后调用；离本机玩家越远震感越弱。</summary>
    public static void NotifyEnemyDefeated(Vector3 worldPosition)
    {
        float distance = DistanceFromLocalPlayer(worldPosition);
        if (distance > EnemyShakeRange) return;

        float strength = Mathf.Lerp(0.22f, 0.08f, Mathf.InverseLerp(0f, EnemyShakeRange, distance));
        Shake(strength, 0.12f);
    }

    /// <summary>狙击开火只震本地射手，避免队友开枪把整队镜头带抖。</summary>
    public static void NotifySniperShot()
    {
        Shake(0.18f, 0.08f);
    }

    /// <summary>炸弹成功安放/引爆（C 区进入 EscapeRun 的本地阶段回调）。</summary>
    public static void NotifyBombDetonation()
    {
        blastFlashStartedAt = Time.unscaledTime;
        Shake(1f, 0.55f);
    }

    private static CameraFollow FindCameraFollow()
    {
        Camera cam = Camera.main;
        if (cam != null)
        {
            CameraFollow follow = cam.GetComponent<CameraFollow>();
            if (follow == null) follow = cam.GetComponentInParent<CameraFollow>();
            if (follow != null) return follow;
        }

        return UnityEngine.Object.FindAnyObjectByType<CameraFollow>();
    }

    private static float DistanceFromLocalPlayer(Vector3 worldPosition)
    {
        NetworkManager manager = NetworkManager.Singleton;
        if (manager != null && manager.IsListening && manager.LocalClient != null &&
            manager.LocalClient.PlayerObject != null)
        {
            Vector3 localPosition = manager.LocalClient.PlayerObject.transform.position;
            return Vector2.Distance(new Vector2(localPosition.x, localPosition.y),
                new Vector2(worldPosition.x, worldPosition.y));
        }

        PlayerController player = UnityEngine.Object.FindAnyObjectByType<PlayerController>();
        if (player == null) return float.PositiveInfinity;
        Vector3 position = player.transform.position;
        return Vector2.Distance(new Vector2(position.x, position.y),
            new Vector2(worldPosition.x, worldPosition.y));
    }
}
