using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Tilemaps;

/// <summary>
/// 地刺：玩家踩到 / 碰到就掉血、被弹开、喷一口血。
///
/// 为什么伤害写在陷阱身上，而不是 PlayerHealth：
///   PlayerHealth 只负责「我还能挨几下」，它不知道撞自己的是怪、是刺还是子弹。
///   每个伤害源自己决定「伤多少、把人往哪弹」，玩家只负责扣血和无敌帧 ——
///   以后加岩浆、电锯、天花板尖刺，都不用动玩家脚本。
///
/// 挂在哪：
///   直接挂在这个 Spike（Tilemap）物体上即可，碰撞体不用改。
///   现在是实心碰撞体，走 OnCollisionStay2D；哪天你把 TilemapCollider2D 勾成 Trigger
///   （想让玩家穿过刺），OnTriggerStay2D 分支照样生效，不用改代码。
///
/// 和 PlayerHealth 的分工：
///   掉血、无敌帧、受击闪烁、死亡 —— 由 PlayerHealth.TakeDamage 处理；
///   地刺传 popUp:false，不让它在受伤时把玩家顶离地面（否则跳跃会被判成空中跳）。
///   这里只多做两件事：可选地把玩家弹开（默认关，所以玩家能站在刺上跳）、在接触点喷血。
///
/// 调参顺序：damage / bounceUpSpeed → onlyFromAbove → 血效。
/// </summary>
[DisallowMultipleComponent]
public class Spike : MonoBehaviour
{
    // ───────────────────────────── ① 伤害 ─────────────────────────────
    [Header("① 伤害 Damage")]
    [Tooltip("每次扎到扣多少血。你场景里玩家是 100 血（10 格），所以默认 10 = 踩一次掉一格")]
    [Min(1)] public int damage = 10;

    [Tooltip("同一根刺两次伤害的最小间隔（秒）。\n" +
             "玩家自带 0.9 秒无敌帧，这里只是兜底：万一你把无敌时间调成 0，也不会一帧扣一次血把人瞬秒")]
    [Min(0.05f)] public float damageCooldown = 0.4f;

    [Tooltip("扎到后把玩家往上弹的速度。0 = 不弹，玩家可以稳稳站在刺上（每 0.9 秒被扎一次），\n" +
             "想踩到就被弹开、弹离刺阵就填 6 左右")]
    [Min(0f)] public float bounceUpSpeed = 0f;

    // ───────────────────────────── ② 触发条件 ─────────────────────────────
    [Header("② 触发条件 Condition")]
    [Tooltip("只在玩家从上方踩下来时生效。\n" +
             "贴墙的刺、天花板垂下来的刺勾上这个，从侧面蹭过去就不会莫名其妙掉血")]
    public bool onlyFromAbove = false;

    [Tooltip("从上方判定的容差（世界单位）。玩家脚底比接触点高出这个范围内都算「踩在上面」")]
    [Min(0f)] public float aboveTolerance = 0.15f;

    [Tooltip("玩家冲刺时免疫地刺。平台跳跃里通常打开，冲刺穿过刺阵才爽")]
    public bool ignoreWhileDashing = false;

    // ───────────────────────────── ③ 表现 ─────────────────────────────
    [Header("③ 表现 Effect")]
    [Tooltip("扎到人时喷血。玩家受伤原本没有血效，加上这个才有「被扎穿」的反馈")]
    public bool playBlood = true;

    [Tooltip("血效预制体。留空 = 用代码内置的默认血效")]
    public BloodEffect bloodEffectPrefab;

    [Tooltip("血效整体大小倍数")]
    [Min(0f)] public float bloodScale = 1f;

    [Tooltip("血的颜色。偏暗红，脏一点更配地刺")]
    public Color bloodColor = new Color(0.62f, 0.05f, 0.09f, 1f);

    [Tooltip("一次喷几滴。0 = 用默认值（10 滴）")]
    [Min(0)] public int bloodCount = 7;

    // ───────────────────────────── ④ 调试 ─────────────────────────────
    [Header("④ 调试 Debug")]
    [Tooltip("选中本物体时，在 Scene 视图画出每一格刺的范围。确认瓦片没漏、没画歪")]
    public bool showGizmos = true;

    [Tooltip("扎到人时在 Console 打印一行。排查「踩上去不掉血」时打开")]
    public bool debugHits = false;

    // ═════════════════════════════ 运行时 ═════════════════════════════
    private Tilemap tilemap;
    private float nextHitTime;
    private readonly Dictionary<Enemy, float> enemyNextHitTime = new Dictionary<Enemy, float>();

    /// <summary>成功扎到玩家时触发（玩家, 伤害）。音效、镜头震动、成就统计挂这里。</summary>
    public event System.Action<PlayerHealth, int> PlayerHit;

    // ═════════════════════════════ 生命周期 ═════════════════════════════
    private void Awake()
    {
        // 只为了在编辑器里画格子和将来扩展；伤害检测完全不依赖它
        tilemap = GetComponent<Tilemap>();
    }

    // ───────────────────────────── 检测 ─────────────────────────────
    // 四种回调都接：
    //   实心碰撞体（当前配置）→ Collision
    //   以后改成 Trigger（玩家能穿过刺）→ Trigger
    // 反正玩家只有在「没死、没无敌、没在冲刺」时才会真的掉血，
    // 所以即使 CompositeCollider2D 和 TilemapCollider2D 同帧各报一次，也不会扣两下。
    private void OnCollisionEnter2D(Collision2D c) => TryHit(c.collider, ContactPoint(c));
    private void OnCollisionStay2D(Collision2D c) => TryHit(c.collider, ContactPoint(c));
    private void OnTriggerEnter2D(Collider2D other) => TryHit(other, other.bounds.center);
    private void OnTriggerStay2D(Collider2D other) => TryHit(other, other.bounds.center);

    private void TryHit(Collider2D other, Vector2 hitPoint)
    {
        if (!isActiveAndEnabled || damage <= 0) return;

        PlayerHealth player = other.GetComponentInParent<PlayerHealth>();
        if (player != null)
        {
            TryHitPlayer(player, hitPoint);
            return;
        }

        Enemy enemy = other.GetComponentInParent<Enemy>();
        if (enemy != null)
            TryHitEnemy(enemy, hitPoint);
    }

    private void TryHitPlayer(PlayerHealth player, Vector2 hitPoint)
    {
        if (Time.time < nextHitTime) return;

        // 联机时每台机器都会跑自己这份 Spike；房主上的远端玩家只是影子，跳过它，
        // 由被扎的那台机器对自己的 Owner 结算。否则房主的刺会改影子并把它弹起来。
        if (player.IsRemoteNetworkProxy || player.IsDead || player.IsInvincible) return;

        if (ignoreWhileDashing)
        {
            PlayerController pc = player.GetComponent<PlayerController>();
            if (pc != null && pc.IsDashing) return;
        }

        if (onlyFromAbove && !IsAbovePlayer(player, hitPoint)) return;

        // 先记冷却再扣血：TakeDamage 里可能触发死亡、播动画、连开协程，
        // 万一中间抛异常，也不至于下一帧又进来扣一次。
        nextHitTime = Time.time + damageCooldown;
        // 第三个参数 false：别让 PlayerHealth 弹那一下。
        // 地刺是一直贴着的伤害，玩家每 0.9 秒被顶离地面一次的话，
        // 按跳会被判成空中跳（吃掉二段跳），落地前跳不了 —— 就是「待在刺上走不掉」。
        // 想让刺把人弹开，调大 Bounce Up Speed，由下面 Bounce() 自己弹，高度可控。
        player.TakeDamage(damage, transform.position, false);
        GameAudio.PlaySfx(SfxId.SpikeHit, 0.55f);

        // 已经扎死了就别再弹了，尸体该老老实实躺下（Die() 已经把速度清零）
        if (!player.IsDead)
        {
            Bounce(player);
            if (playBlood) SpawnBlood(player, hitPoint);
        }

        if (debugHits)
            Debug.Log($"[Spike] 扎到「{player.name}」，-{damage} HP，剩余 {player.CurrentHp}/{player.MaxHp}", this);

        PlayerHit?.Invoke(player, damage);
    }

    /// <summary>
    /// 怪物和玩家一样会踩在地刺上受伤。伤害结算只在房主/本地 Host 做一次，
    /// 客户端只通过 NetworkEnemy 的受击 RPC 收到表现；每只怪独立冷却，不会互相抢伤害。
    /// </summary>
    private void TryHitEnemy(Enemy enemy, Vector2 hitPoint)
    {
        if (enemy == null || enemy.IsDead) return;

        NetworkManager manager = NetworkManager.Singleton;
        if (manager != null && manager.IsListening && !manager.IsServer) return;

        if (enemyNextHitTime.TryGetValue(enemy, out float nextTime) && Time.time < nextTime) return;
        if (onlyFromAbove && !IsAboveEnemy(enemy, hitPoint)) return;

        enemyNextHitTime[enemy] = Time.time + damageCooldown;

        NetworkEnemy networkEnemy = enemy.GetComponent<NetworkEnemy>();
        if (networkEnemy != null && networkEnemy.IsSpawned)
        {
            if (!networkEnemy.IsServer) return;
            // ulong.MaxValue 表示无击杀者：陷阱击杀不记给任何玩家连杀/掉落，只正常扣血和死亡。
            networkEnemy.ApplyAuthoritativeDamage(
                damage, transform.position, Vector2.zero, ulong.MaxValue, false, DamageSource.Other);
        }
        else
        {
            enemy.TakeDamage(damage, transform.position);
        }

        if (debugHits)
            Debug.Log($"[Spike] 扎到怪物「{enemy.name}」，-{damage} HP，剩余 {enemy.CurrentHp}/{enemy.MaxHp}", this);
    }

    private static Vector2 ContactPoint(Collision2D c)
    {
        // 接触点用来放血效和判断「是不是从上面踩的」；拿不到就用对方碰撞体中心兜底
        return c.contactCount > 0 ? c.GetContact(0).point : (Vector2)c.collider.bounds.center;
    }

    /// <summary>玩家脚底是否在接触点上方（即踩在刺尖上，而不是侧面撞上去）。</summary>
    private bool IsAbovePlayer(PlayerHealth player, Vector2 hitPoint)
    {
        Collider2D body = FindSolidBody(player.GetComponents<Collider2D>());
        float feetY = body != null ? body.bounds.min.y : player.transform.position.y;
        return feetY >= hitPoint.y - aboveTolerance;
    }

    private bool IsAboveEnemy(Enemy enemy, Vector2 hitPoint)
    {
        Collider2D body = FindSolidBody(enemy.GetComponentsInChildren<Collider2D>());
        float feetY = body != null ? body.bounds.min.y : enemy.transform.position.y;
        return feetY >= hitPoint.y - aboveTolerance;
    }

    /// <summary>取「非 Trigger」的碰撞体。攻击判定盒之类的 Trigger 不能拿来量身高。</summary>
    private static Collider2D FindSolidBody(Collider2D[] cols)
    {
        if (cols == null) return null;
        foreach (var c in cols)
            if (c != null && !c.isTrigger) return c;
        return cols.Length > 0 ? cols[0] : null;
    }

    // ───────────────────────────── 表现 ─────────────────────────────
    /// <summary>把玩家往上弹。只动 Y：横向速度每帧会被 PlayerController 的刹车按回去，加了也白加。</summary>
    private void Bounce(PlayerHealth player)
    {
        if (bounceUpSpeed <= 0f) return;

        Rigidbody2D body = player.GetComponent<Rigidbody2D>();
        if (body == null || body.bodyType != RigidbodyType2D.Dynamic) return;

        body.linearVelocity = new Vector2(
            body.linearVelocity.x,
            Mathf.Max(body.linearVelocity.y, bounceUpSpeed));
    }

    private void SpawnBlood(PlayerHealth player, Vector2 hitPoint)
    {
        // 血从接触点往玩家身上喷：踩在刺上时方向朝上，侧面撞时朝斜上
        Vector2 dir = (Vector2)player.transform.position - hitPoint;
        if (dir.sqrMagnitude < 1e-4f) dir = Vector2.up;

        BloodEffect.Spawn(hitPoint, dir, bloodEffectPrefab, bloodScale, bloodColor, bloodCount);
    }

    // ───────────────────────────── 编辑器辅助 ─────────────────────────────
    private void OnDrawGizmosSelected()
    {
        if (!showGizmos) return;

        // Tilemap 上逐格画：比画一个包住整个 tilemap 的大方块有用得多，
        // 能直接看出哪一格的刺漏了、哪一格放偏了。
        Tilemap tm = tilemap != null ? tilemap : GetComponent<Tilemap>();
        if (tm != null && tm.GetUsedTilesCount() > 0)
        {
            Gizmos.color = new Color(1f, 0.35f, 0.2f, 0.55f);

            Vector3 size = new Vector3(tm.cellSize.x * 0.9f, tm.cellSize.y * 0.9f, 0.02f);
            int drawn = 0;

            foreach (Vector3Int cell in tm.cellBounds.allPositionsWithin)
            {
                if (!tm.HasTile(cell)) continue;

                Gizmos.DrawWireCube(tm.GetCellCenterWorld(cell), size);

                // 别为了看个 Gizmo 把编辑器拖死：几百格已经够看清了
                if (++drawn >= 400) break;
            }
            return;
        }

        // 不是 Tilemap（比如自己拼的精灵刺）就画碰撞体的范围
        Gizmos.color = new Color(1f, 0.35f, 0.2f, 0.4f);
        foreach (var c in GetComponentsInChildren<Collider2D>())
            Gizmos.DrawWireCube(c.bounds.center, c.bounds.size);
    }
}
