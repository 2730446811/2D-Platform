using UnityEngine;

/// <summary>
/// 敌人共用的索敌工具。
///
/// 以前的敌人只在 Awake 里 FindGameObjectWithTag("Player")，会拿到谁全看场景顺序：
/// 联机时有多个玩家时，怪物可能一直追一个已经死掉/隔墙的固定目标，另一个人却被无视。
/// 这里统一从场景里所有 PlayerHealth 中挑最近的活人；房主用同步过来的存活状态判断。
/// </summary>
public static class EnemyTargeting
{
    public static bool IsAlive(PlayerHealth health)
    {
        if (health == null) return false;

        NetworkPlayer networkPlayer = health.GetComponent<NetworkPlayer>();
        if (networkPlayer != null && networkPlayer.IsSpawned)
            return networkPlayer.IsAliveForTargeting;

        return !health.IsDead;
    }

    public static Vector2 CenterOf(PlayerHealth health)
    {
        if (health == null) return Vector2.zero;
        Collider2D col = health.GetComponent<Collider2D>();
        return col != null ? (Vector2)col.bounds.center : (Vector2)health.transform.position;
    }

    /// <summary>在指定范围里找最近的活人，不要求看见。用于受击后的短暂锁定。</summary>
    public static PlayerHealth FindNearestAlive(
        Vector2 origin, float maxDistance, float maxHeightDifference = 0f, PlayerHealth preferred = null)
    {
        PlayerHealth[] players = Object.FindObjectsByType<PlayerHealth>(FindObjectsInactive.Exclude);

        PlayerHealth best = null;
        float bestScore = float.MaxValue;

        for (int i = 0; i < players.Length; i++)
        {
            PlayerHealth p = players[i];
            if (!IsAlive(p)) continue;

            Vector2 delta = CenterOf(p) - origin;
            if (delta.magnitude > maxDistance) continue;
            if (maxHeightDifference > 0f && Mathf.Abs(delta.y) > maxHeightDifference) continue;

            float score = delta.sqrMagnitude;
            if (p == preferred) score *= 0.8f; // 有轻微“拖住当前目标”的惯性，不在两个差不多近的人之间来回切换
            if (score < bestScore)
            {
                bestScore = score;
                best = p;
            }
        }

        return best;
    }

    /// <summary>
    /// 找“看得见”的最近玩家。360 度表示不限制朝向；closeSenseRadius 内无视视野锥
    /// （贴脸/背后很近仍能发现），但仍会被墙挡住。blockers 只放挡视线的层。
    /// </summary>
    public static PlayerHealth FindNearestVisible(
        Vector2 origin,
        float maxDistance,
        float maxHeightDifference,
        float sightAngleDegrees,
        float closeSenseRadius,
        int facingDirection,
        LayerMask blockers,
        Transform ignoreRoot,
        PlayerHealth preferred = null)
    {
        PlayerHealth[] players = Object.FindObjectsByType<PlayerHealth>(FindObjectsInactive.Exclude);

        PlayerHealth best = null;
        float bestScore = float.MaxValue;

        for (int i = 0; i < players.Length; i++)
        {
            PlayerHealth p = players[i];
            if (!IsAlive(p)) continue;

            Vector2 point = CenterOf(p);
            Vector2 to = point - origin;
            float distance = to.magnitude;

            if (distance > maxDistance) continue;
            if (maxHeightDifference > 0f && Mathf.Abs(to.y) > maxHeightDifference) continue;

            bool inCloseSense = distance <= closeSenseRadius;
            if (!inCloseSense && sightAngleDegrees < 359.5f && facingDirection != 0 && distance > 0.05f)
            {
                Vector2 facing = new Vector2(facingDirection, 0f);
                if (Vector2.Angle(facing, to) > sightAngleDegrees * 0.5f) continue;
            }

            if (blockers.value != 0 && !HasLineOfSight(origin, point, blockers, ignoreRoot)) continue;

            float score = to.sqrMagnitude;
            if (p == preferred) score *= 0.8f;
            if (score < bestScore)
            {
                bestScore = score;
                best = p;
            }
        }

        return best;
    }

    public static bool HasLineOfSight(Vector2 origin, Vector2 targetPoint, LayerMask blockers, Transform ignoreRoot)
    {
        if (blockers.value == 0) return true;

        RaycastHit2D hit = Physics2D.Linecast(origin, targetPoint, blockers);
        if (hit.collider == null) return true;
        if (ignoreRoot != null && hit.collider.transform.IsChildOf(ignoreRoot)) return true;
        return false;
    }
}
