using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

/// <summary>
/// P3 的临时 IMGUI 验收界面：战斗中按住 V 显示四向技能轮盘，松手/点击释放；
/// 大厅靠近任务台按 F 打开“任务 | 技能”页，技能页花个人金币就能立刻生效并存档。
/// 不暂停、不锁移动；打开轮盘或技能页时只拦鼠标左键攻击。
/// </summary>
public sealed class SkillWheelHud : MonoBehaviour
{
    private const int NoSkill = -1;

    public static bool IsWheelOpen { get; private set; }
    public static bool IsBoardOpen { get; private set; }
    public static bool IsOpen => IsWheelOpen || IsBoardOpen;

    private NetworkPlayer local;
    private PlayerController offlineLocal;
    private int hoveredSlot = -1;
    private int boardTab; // 0 = 任务，1 = 技能
    private bool suppressReleaseCast;
    private Transform missionBoard;
    private string notice = "";
    private float noticeUntil;
    private float noticeKind; // 0 = 普通，1 = 警告

    private GUIStyle boardStyle;
    private GUIStyle titleStyle;
    private GUIStyle sectionStyle;
    private GUIStyle bodyStyle;
    private GUIStyle smallStyle;
    private GUIStyle buttonStyle;
    private GUIStyle tabStyle;
    private GUIStyle tabActiveStyle;
    private GUIStyle slotStyle;
    private GUIStyle slotHoverStyle;
    private GUIStyle slotDimStyle;
    private GUIStyle noticeStyle;
    private float styleScale = -1f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        IsWheelOpen = false;
        IsBoardOpen = false;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void InstallOfflineLobbyHud()
    {
        SceneManager.sceneLoaded -= HandleSceneLoadedForOfflineHud;
        SceneManager.sceneLoaded += HandleSceneLoadedForOfflineHud;
        TryBindOfflineLobbyHud();
    }

    private static void HandleSceneLoadedForOfflineHud(Scene scene, LoadSceneMode mode)
    {
        TryBindOfflineLobbyHud();
    }

    /// <summary>
    /// 单人进入 LobbyRoom（还没开房/加入）时没有 NetworkPlayer，NetworkPlayerSkills 也就不会创建本组件。
    /// 这里只给离线大厅的本地 Player 补一个只用于“任务台”的 HUD；任务板物体本身不需要挂脚本。
    /// </summary>
    private static void TryBindOfflineLobbyHud()
    {
        if (SceneManager.GetActiveScene().name != "LobbyRoom") return;

        PlayerController player = Object.FindAnyObjectByType<PlayerController>();
        if (player == null || player.GetComponent<NetworkPlayer>() != null) return;

        SkillWheelHud hud = player.GetComponent<SkillWheelHud>();
        if (hud == null) hud = player.gameObject.AddComponent<SkillWheelHud>();
        hud.BindOffline(player);
        Debug.Log("[SkillWheelHud] 离线大厅任务台 HUD 已就绪（无需开房）。", player);
    }

    public void Bind(NetworkPlayer owner)
    {
        local = owner;
        offlineLocal = null;
    }

    private void BindOffline(PlayerController controller)
    {
        local = null;
        offlineLocal = controller;
    }

    private bool HasAuthoritativeLocalPlayer()
    {
        if (local != null) return local.IsSpawned && local.IsOwner;
        return offlineLocal != null && offlineLocal.gameObject.activeInHierarchy;
    }

    private bool IsLocalPlayerDowned => local != null && local.IsDowned;

    private Vector3 LocalPlayerPosition => local != null
        ? local.transform.position
        : (offlineLocal != null ? offlineLocal.transform.position : Vector3.zero);

    private void OnDisable()
    {
        if (local != null || offlineLocal != null)
        {
            IsWheelOpen = false;
            IsBoardOpen = false;
        }
    }

    private void Update()
    {
        if (!HasAuthoritativeLocalPlayer()) return;

        if (Time.timeScale <= 0f)
        {
            IsWheelOpen = false;
            IsBoardOpen = false;
            return;
        }

        string scene = SceneManager.GetActiveScene().name;
        if (scene != "Mission") IsWheelOpen = false;
        if (scene != "LobbyRoom") IsBoardOpen = false;

        if (scene == "Mission")
        {
            if (local != null) UpdateWheel();
        }
        else if (scene == "LobbyRoom")
        {
            UpdateBoard();
        }
    }

    private void UpdateWheel()
    {
        PlayerController pc = local.GetComponent<PlayerController>();
        bool blocked = local.IsDowned || pc == null || pc.InputLocked || SupplyHud.IsShopOpen;

        if (IsWheelOpen)
        {
            if (blocked)
            {
                IsWheelOpen = false;
                return;
            }

            hoveredSlot = ReadHoveredSlot();
            if (!GameInput.SkillWheel.IsPressed())
            {
                if (!suppressReleaseCast) CastSlot(hoveredSlot);
                IsWheelOpen = false;
                suppressReleaseCast = false;
            }
            return;
        }

        if (!blocked && GameInput.SkillWheel.WasPressedThisFrame())
        {
            IsWheelOpen = true;
            suppressReleaseCast = false;
            hoveredSlot = -1;
        }
    }

    private void UpdateBoard()
    {
        bool interactPressed = GameInput.Interact.WasPressedThisFrame();

        if (IsBoardOpen)
        {
            if (SupplyHud.IsShopOpen)
            {
                IsBoardOpen = false;
                return;
            }

            if (interactPressed || GameInput.Cancel.WasPressedThisFrame())
                IsBoardOpen = false;
            return;
        }

        if (SupplyHud.IsShopOpen) return;
        if (IsLocalPlayerDowned) return;
        if (!interactPressed) return;

        bool nearBoard = IsNearMissionBoard();
        Debug.Log($"[SkillWheelHud] Lobby F pressed: nearBoard={nearBoard}, pos={LocalPlayerPosition}, "
            + $"board={(missionBoard != null ? missionBoard.position.ToString() : "null")}, "
            + $"downed={IsLocalPlayerDowned}, shopOpen={SupplyHud.IsShopOpen}, "
            + $"spawn={(local != null ? local.IsSpawned.ToString() : "offline")}", this);
        if (!nearBoard) return;

        IsBoardOpen = true;
        boardTab = 1;
        notice = "";
        Debug.Log("[SkillWheelHud] 任务台已打开（技能页）。", this);
    }

    private bool IsNearMissionBoard()
    {
        if (missionBoard == null)
        {
            GameObject found = GameObject.Find("MissionBoard");
            if (found == null) return false;
            missionBoard = found.transform;
        }

        Vector3 offset = LocalPlayerPosition - missionBoard.position;
        // 不能用 3.2：InviteConsole 在 -6.73，MissionBoard 在 -3.85，两者相距 2.88，
        // 放宽到 3.2 会让站在邀请台前按 F 同时打开两个窗口。
        return Mathf.Abs(offset.x) <= 2.8f && Mathf.Abs(offset.y) <= 2.4f;
    }

    private int ReadHoveredSlot()
    {
        Camera cam = Camera.main;
        if (cam == null) return -1;

        Vector2 pointer = Mouse.current != null
            ? Mouse.current.position.ReadValue()
            : (Vector2)Input.mousePosition;
        Vector3 center = cam.WorldToScreenPoint(local.transform.position);
        if (center.z < 0f) return -1;

        Vector2 delta = pointer - new Vector2(center.x, center.y);
        if (delta.sqrMagnitude < 36f * 36f) return -1;

        if (Mathf.Abs(delta.x) >= Mathf.Abs(delta.y))
            return delta.x >= 0f ? 1 : 3;
        return delta.y >= 0f ? 0 : 2;
    }

    private static int SkillForSlot(int slot)
    {
        if (slot == 0) return 0; // 上：裂风斩
        if (slot == 1) return 1; // 右：星火坠
        return NoSkill;          // 下/左暂空
    }

    private void CastSlot(int slot)
    {
        int skillIndex = SkillForSlot(slot);
        if (skillIndex == NoSkill)
        {
            if (slot >= 0) ShowNotice("这个方向还没有技能。", true);
            return;
        }

        TryCastSkill(skillIndex, true);
    }

    private void TryCastSkill(int skillIndex, bool fromWheel)
    {
        ActiveSkillDefinition definition = ProfileCatalog.GetSkill(skillIndex);
        if (definition == null) return;

        if (local.GetSkillRank(skillIndex) <= 0)
        {
            ShowNotice("尚未学习「" + definition.Name + "」。去大厅任务台的技能页学习。", true);
            return;
        }

        float cooldown = local.GetSkillCooldownRemaining(skillIndex);
        if (cooldown > 0f)
        {
            ShowNotice("「" + definition.Name + "」冷却中，还需要 " + Mathf.CeilToInt(cooldown) + " 秒。", true);
            return;
        }

        if (local.Mana + 0.001f < definition.ManaCost)
        {
            ShowNotice("法力不足：需要 " + definition.ManaCost + "，当前 " + Mathf.FloorToInt(local.Mana) + "。", true);
            return;
        }

        Vector2 aim = GetAimWorldPoint();
        local.RequestCastSkill(skillIndex, aim);
        ShowNotice("已请求施放「" + definition.Name + "」。", false);
    }

    private Vector2 GetAimWorldPoint()
    {
        Camera cam = Camera.main;
        if (cam == null || Mouse.current == null)
            return local.transform.position;

        Vector2 screen = Mouse.current.position.ReadValue();
        float depth = Mathf.Abs(cam.transform.position.z - local.transform.position.z);
        Vector3 world = cam.ScreenToWorldPoint(new Vector3(screen.x, screen.y, depth));
        return new Vector2(world.x, world.y);
    }

    private void ShowNotice(string message, bool warning)
    {
        notice = message;
        noticeUntil = Time.unscaledTime + 2.5f;
        noticeKind = warning ? 1f : 0f;
    }

    private void OnGUI()
    {
        if (!HasAuthoritativeLocalPlayer()) return;

        float scale = Mathf.Clamp(Screen.height / 1080f, 0.65f, 1.6f);
        EnsureStyles(scale);
        Matrix4x4 previous = GUI.matrix;
        GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
        int oldDepth = GUI.depth;
        GUI.depth = -400;

        float width = Screen.width / scale;
        float height = Screen.height / scale;
        string scene = SceneManager.GetActiveScene().name;

        if (local != null && scene == "Mission" && IsWheelOpen)
            DrawWheel(width, height);
        else if (local != null && scene == "Mission")
            DrawMissionHint(height);

        if (scene == "LobbyRoom" && IsBoardOpen)
            DrawBoard(width, height);
        else if (scene == "LobbyRoom" && IsNearMissionBoard() && !SupplyHud.IsShopOpen)
            DrawBoardHint(height);

        GUI.depth = oldDepth;
        GUI.matrix = previous;
    }

    private void DrawMissionHint(float height)
    {
        Color old = GUI.color;
        GUI.color = new Color(1f, 1f, 1f, 0.78f);
        GUI.Label(new Rect(26f, height - 56f, 620f, 36f), "V  技能轮盘", smallStyle);
        GUI.color = old;
    }

    private void DrawBoardHint(float height)
    {
        Color old = GUI.color;
        GUI.color = new Color(1f, 1f, 1f, 0.85f);
        GUI.Label(new Rect(26f, height - 56f, 720f, 36f), "F  任务台 / 技能   ·   金币 " + PlayerProfile.Gold, smallStyle);
        GUI.color = old;
    }

    private void DrawWheel(float width, float height)
    {
        // 固定在屏幕正中央：不跟角色、不随镜头移动，鼠标指向哪边就选哪边。
        float cx = width * 0.5f;
        float cy = height * 0.5f;

        GUI.Box(new Rect(cx - 345f, cy - 290f, 690f, 580f), GUIContent.none, boardStyle);
        GUI.Label(new Rect(cx - 250f, cy - 274f, 500f, 42f), "技能轮盘   ·   V", titleStyle);
        GUI.Label(new Rect(cx - 290f, cy - 68f, 580f, 70f),
            "鼠标指向一个方向\n松开 V 释放，或直接点击图标", smallStyle);

        Vector2[] offsets =
        {
            new Vector2(0f, -152f),
            new Vector2(218f, 0f),
            new Vector2(0f, 152f),
            new Vector2(-218f, 0f),
        };

        for (int slot = 0; slot < 4; slot++)
        {
            int skillIndex = SkillForSlot(slot);
            string text;
            bool usable = false;
            ActiveSkillDefinition definition = skillIndex == NoSkill ? null : ProfileCatalog.GetSkill(skillIndex);

            if (definition == null)
            {
                text = "空";
            }
            else
            {
                int rank = local.GetSkillRank(skillIndex);
                if (rank <= 0)
                {
                    text = definition.Name + "\n未学习";
                }
                else if (local.GetSkillCooldownRemaining(skillIndex) > 0f)
                {
                    text = definition.Name + "\n冷却 " + Mathf.CeilToInt(local.GetSkillCooldownRemaining(skillIndex)) + " 秒";
                }
                else if (local.Mana + 0.001f < definition.ManaCost)
                {
                    text = definition.Name + "\n法力不足";
                }
                else
                {
                    text = definition.Name + "\nLv." + rank + "  ·  " + definition.ManaCost + " 法力";
                    usable = true;
                }
            }

            Rect rect = new Rect(cx + offsets[slot].x - 96f, cy + offsets[slot].y - 50f, 192f, 100f);
            GUIStyle style = usable ? (hoveredSlot == slot ? slotHoverStyle : slotStyle) : slotDimStyle;
            Color previousBackground = GUI.backgroundColor;
            if (usable && hoveredSlot == slot)
                GUI.backgroundColor = new Color(1f, 0.89f, 0.7f, 1f);
            else if (!usable)
                GUI.backgroundColor = new Color(1f, 1f, 1f, 0.72f);
            bool clicked = GUI.Button(rect, text, style);
            GUI.backgroundColor = previousBackground;
            if (clicked)
            {
                if (skillIndex == NoSkill)
                {
                    ShowNotice("这个方向还没有技能。", true);
                }
                else
                {
                    suppressReleaseCast = true;
                    IsWheelOpen = false;
                    TryCastSkill(skillIndex, true);
                }
            }
        }

        if (IsWheelOpen && !string.IsNullOrEmpty(notice) && Time.unscaledTime < noticeUntil)
        {
            Color old = GUI.color;
            GUI.color = noticeKind > 0.5f ? new Color(1f, 0.72f, 0.52f) : new Color(0.78f, 0.96f, 0.9f);
            GUI.Label(new Rect(cx - 320f, cy + 230f, 640f, 32f), notice, noticeStyle);
            GUI.color = old;
        }
    }

    private void DrawBoard(float width, float height)
    {
        Rect area = new Rect(width * 0.5f - 520f, height * 0.5f - 470f, 1040f, 940f);
        GUILayout.BeginArea(area, GUIContent.none, boardStyle);

        GUILayout.BeginHorizontal();
        GUILayout.Label("任务台", titleStyle, GUILayout.Height(54f));
        GUILayout.FlexibleSpace();
        if (GUILayout.Button("关闭  [F]", buttonStyle, GUILayout.Width(150f), GUILayout.Height(46f)))
        {
            IsBoardOpen = false;
            GUILayout.EndHorizontal();
            GUILayout.EndArea();
            return;
        }
        GUILayout.EndHorizontal();

        GUILayout.BeginHorizontal();
        if (GUILayout.Button("任务", boardTab == 0 ? tabActiveStyle : tabStyle, GUILayout.Width(200f), GUILayout.Height(48f)))
            boardTab = 0;
        if (GUILayout.Button("技能", boardTab == 1 ? tabActiveStyle : tabStyle, GUILayout.Width(200f), GUILayout.Height(48f)))
            boardTab = 1;
        GUILayout.FlexibleSpace();
        GUILayout.Label("我的金币  " + PlayerProfile.Gold, sectionStyle, GUILayout.Height(48f));
        GUILayout.EndHorizontal();

        GUILayout.Space(8f);
        if (boardTab == 0) DrawQuestTab();
        else DrawSkillTab();

        GUILayout.FlexibleSpace();
        if (!string.IsNullOrEmpty(notice))
        {
            Color old = GUI.color;
            GUI.color = noticeKind > 0.5f && Time.unscaledTime < noticeUntil
                ? new Color(1f, 0.72f, 0.52f)
                : new Color(0.78f, 0.96f, 0.9f);
            GUILayout.Label(notice, noticeStyle);
            GUI.color = old;
        }
        GUILayout.Label("F / Esc 关闭菜单   ·   移动和跳跃不会被冻结", smallStyle);
        GUILayout.EndArea();
    }

    private void DrawQuestTab()
    {
        GUILayout.Label("任务流程（P4 会继续补齐）", sectionStyle);
        GUILayout.Label("第一阶段：A 区营地清场 → B 区拦截 → C 区炸毁洞口 → 返回并结算。\n"
            + "当前演示已接入：A 区波次、B/C 探索、撤离结算、倒地救援、金币与商店、成长与主动技能。\n"
            + "任务选择归主机；技能成长归每个玩家自己的档案。", bodyStyle);
    }

    private void DrawSkillTab()
    {
        GUILayout.Label("所有购买即时生效并保存。升级后服务器会把属性应用到当前角色。", smallStyle);
        GUILayout.Space(4f);
        GUILayout.Label("基础属性", sectionStyle);
        for (int i = 0; i < ProfileCatalog.BaseStats.Length; i++)
        {
            BaseStatDefinition definition = ProfileCatalog.BaseStats[i];
            int level = PlayerProfile.GetBaseStatLevel(i);
            GUILayout.BeginHorizontal(GUILayout.Height(48f));
            GUILayout.Label(definition.Name + "  Lv." + level + "/" + definition.MaxLevel, bodyStyle, GUILayout.Width(190f));
            GUILayout.Label(definition.Description + "（当前 +" + (level * definition.AmountPerLevel) + "）", smallStyle, GUILayout.Width(520f));
            if (level >= definition.MaxLevel)
                GUILayout.Label("已满级", smallStyle, GUILayout.Width(220f));
            else if (GUILayout.Button("升级  -" + definition.CostAtLevel(level) + " 金币", buttonStyle, GUILayout.Width(220f), GUILayout.Height(40f)))
                BuyBaseStat(i);
            GUILayout.EndHorizontal();
        }

        GUILayout.Space(10f);
        GUILayout.Label("主动技能（战斗里按住 V 打开轮盘）", sectionStyle);
        for (int i = 0; i < ProfileCatalog.ActiveSkills.Length; i++)
        {
            ActiveSkillDefinition definition = ProfileCatalog.ActiveSkills[i];
            int rank = PlayerProfile.GetSkillRank(i);
            GUILayout.BeginHorizontal(GUILayout.Height(56f));
            GUILayout.Label(definition.Name + "  Lv." + rank + "/" + definition.MaxRank, bodyStyle, GUILayout.Width(190f));
            GUILayout.Label(definition.Description + "\n伤害 " + (rank > 0 ? definition.DamageAtRank(rank).ToString() : "-")
                + "  ·  法力 " + definition.ManaCost + "  ·  冷却 " + definition.CooldownSeconds + " 秒", smallStyle, GUILayout.Width(520f));
            if (rank >= definition.MaxRank)
                GUILayout.Label("已满级", smallStyle, GUILayout.Width(220f));
            else if (GUILayout.Button((rank == 0 ? "学习  -" : "升级  -") + definition.CostToReachNextRank(rank) + " 金币",
                buttonStyle, GUILayout.Width(220f), GUILayout.Height(42f)))
                BuySkill(i);
            GUILayout.EndHorizontal();
        }
        GUILayout.Label("上：裂风斩（自身范围）  ·  右：星火坠（鼠标落点范围）  ·  下/左：暂未使用", smallStyle);
        GUILayout.Label("轮盘不暂停、不锁移动；打开技能页或轮盘时左键不会顺手攻击。", smallStyle);
    }

    private void BuyBaseStat(int index)
    {
        BaseStatDefinition definition = ProfileCatalog.BaseStats[index];
        int current = PlayerProfile.GetBaseStatLevel(index);
        int cost = definition.CostAtLevel(current);
        if (!PlayerProfile.TryUpgradeBaseStat(index))
        {
            ShowNotice(current >= definition.MaxLevel ? definition.Name + " 已满级。" : "金币不足：需要 " + cost + "，当前 " + PlayerProfile.Gold + "。", true);
            return;
        }

        if (local != null) local.PublishProfileState();
        ShowNotice("已升级「" + definition.Name + "」到 Lv." + PlayerProfile.GetBaseStatLevel(index) + "，"
            + (local != null ? "属性已同步。" : "进入联机任务时生效。"), false);
    }

    private void BuySkill(int index)
    {
        ActiveSkillDefinition definition = ProfileCatalog.ActiveSkills[index];
        int current = PlayerProfile.GetSkillRank(index);
        if (current >= definition.MaxRank)
        {
            ShowNotice(definition.Name + " 已满级。", true);
            return;
        }

        int cost = definition.CostToReachNextRank(current);
        if (!PlayerProfile.TryUpgradeSkill(index))
        {
            ShowNotice("金币不足：学习/升级「" + definition.Name + "」需要 " + cost + "，当前 " + PlayerProfile.Gold + "。", true);
            return;
        }

        if (local != null) local.PublishProfileState();
        ShowNotice((current == 0 ? "已学习「" : "已升级「") + definition.Name + "」到 Lv." + PlayerProfile.GetSkillRank(index) + "。"
            + (local != null ? "" : " 进入联机任务时生效。"), false);
    }

    private void EnsureStyles(float scale)
    {
        if (Mathf.Abs(styleScale - scale) < 0.001f && boardStyle != null) return;
        styleScale = scale;
        int font = Mathf.RoundToInt(24f * scale);
        int smallFont = Mathf.RoundToInt(19f * scale);
        int titleFont = Mathf.RoundToInt(34f * scale);

        boardStyle = new GUIStyle(GUI.skin.box);
        boardStyle.normal.background = MakeTexture(new Color(0.055f, 0.075f, 0.11f, 0.98f));
        boardStyle.border = new RectOffset(0, 0, 0, 0);
        boardStyle.padding = new RectOffset(22, 22, 18, 18);

        titleStyle = new GUIStyle(GUI.skin.label) { fontSize = titleFont, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft };
        titleStyle.normal.textColor = new Color(0.93f, 0.97f, 1f);
        sectionStyle = new GUIStyle(GUI.skin.label) { fontSize = font + 2, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft };
        sectionStyle.normal.textColor = new Color(0.65f, 0.9f, 0.86f);
        bodyStyle = new GUIStyle(GUI.skin.label) { fontSize = font, alignment = TextAnchor.MiddleLeft, wordWrap = true };
        bodyStyle.normal.textColor = new Color(0.92f, 0.95f, 0.98f);
        smallStyle = new GUIStyle(GUI.skin.label) { fontSize = smallFont, alignment = TextAnchor.MiddleLeft, wordWrap = true };
        smallStyle.normal.textColor = new Color(0.69f, 0.76f, 0.83f);
        buttonStyle = new GUIStyle(GUI.skin.button) { fontSize = font - 2, alignment = TextAnchor.MiddleCenter };
        buttonStyle.normal.textColor = new Color(0.93f, 0.97f, 1f);
        buttonStyle.hover.textColor = Color.white;
        tabStyle = new GUIStyle(buttonStyle);
        tabActiveStyle = new GUIStyle(buttonStyle);
        tabActiveStyle.normal.background = MakeTexture(new Color(0.18f, 0.5f, 0.46f, 0.95f));
        tabActiveStyle.hover.background = tabActiveStyle.normal.background;
        slotStyle = new GUIStyle(GUI.skin.button) { fontSize = font, alignment = TextAnchor.MiddleCenter, wordWrap = true };
        slotStyle.normal.textColor = new Color(0.93f, 0.97f, 1f);
        slotHoverStyle = new GUIStyle(slotStyle);
        slotHoverStyle.normal.textColor = new Color(1f, 0.92f, 0.75f);
        slotDimStyle = new GUIStyle(slotStyle) { fontSize = Mathf.Max(16, font - 3) };
        slotDimStyle.normal.textColor = new Color(0.62f, 0.67f, 0.73f);
        noticeStyle = new GUIStyle(smallStyle) { alignment = TextAnchor.MiddleLeft };

        // 四个方向槽都直接使用现有的 UI 框素材（暗底 + 浅棕边），不再画程序纯色块。
        Texture2D frameTexture = UiAssetSkin.LoadTexture("UI/hud_tab_bg");
        if (frameTexture != null)
        {
            UseFrame(boardStyle, frameTexture);
            UseFrame(slotStyle, frameTexture);
            UseFrame(slotHoverStyle, frameTexture);
            UseFrame(slotDimStyle, frameTexture);
        }

        PixelFont.Apply(titleStyle);
        PixelFont.Apply(sectionStyle);
        PixelFont.Apply(bodyStyle);
        PixelFont.Apply(smallStyle);
        PixelFont.Apply(buttonStyle);
        PixelFont.Apply(tabStyle);
        PixelFont.Apply(tabActiveStyle);
        PixelFont.Apply(slotStyle);
        PixelFont.Apply(slotHoverStyle);
        PixelFont.Apply(slotDimStyle);
        PixelFont.Apply(noticeStyle);
    }

    private static void UseFrame(GUIStyle style, Texture2D frame)
    {
        style.normal.background = frame;
        style.hover.background = frame;
        style.active.background = frame;
        style.focused.background = frame;
        style.onNormal.background = frame;
        style.onHover.background = frame;
        style.onActive.background = frame;
        style.onFocused.background = frame;
        style.border = new RectOffset(6, 6, 6, 6);
    }

    private static Texture2D MakeTexture(Color color)
    {
        Texture2D texture = new Texture2D(1, 1, TextureFormat.RGBA32, false);
        texture.SetPixel(0, 0, color);
        texture.Apply();
        return texture;
    }
}
