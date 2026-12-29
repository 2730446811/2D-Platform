using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

/// <summary>
/// P2 临时验收 UI：B 打开商店/背包，H/G 使用药水，并显示倒地/救援提示。
/// 用 IMGUI 是为了不动场景和预制体；读商店不会暂停、不会锁移动，也不会给无敌。
/// 正式美术 UI 接入时可以直接替换这个组件，服务器逻辑不用改。
/// </summary>
[DisallowMultipleComponent]
public sealed class SupplyHud : MonoBehaviour
{
    private static bool isShopOpen;
    private static int shopClosedFrame = -1;
    private const float CriticalHealthFraction = 0.34f;
    private static Texture2D combatVignetteTexture;
    private const int TabShop = 0;
    private const int TabMap = 1;
    private const int TabSettings = 2;
    private static readonly string[] TabLabels = { "背包 / 商店", "地图", "设置" };

    public static bool IsShopOpen => isShopOpen;
    public static bool WasShopClosedThisFrame => Time.frameCount == shopClosedFrame;

    private NetworkPlayer local;
    private bool isOpen;
    private int activeTab;
    private string notice = "";
    private float noticeUntil;

    private GUIStyle titleStyle;
    private GUIStyle headerStyle;
    private GUIStyle textStyle;
    private GUIStyle hintStyle;
    private GUIStyle buttonStyle;
    private GUIStyle boxStyle;
    private GUIStyle tabStyle;
    private float styleScale = -1f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        isShopOpen = false;
        shopClosedFrame = -1;
    }

    public void Bind(NetworkPlayer owner)
    {
        local = owner;
    }

    public void ShowNotice(string message)
    {
        notice = message ?? "";
        noticeUntil = Time.unscaledTime + 3f;
    }

    private void OnDisable()
    {
        CloseShop(false);
    }

    private void Update()
    {
        NetworkManager manager = NetworkManager.Singleton;
        local = manager != null && manager.IsListening && manager.LocalClient != null
            && manager.LocalClient.PlayerObject != null
                ? manager.LocalClient.PlayerObject.GetComponent<NetworkPlayer>()
                : null;

        string sceneName = SceneManager.GetActiveScene().name;
        bool supportedScene = sceneName == "Mission" || sceneName == "LobbyRoom";
        if (local == null || !local.IsOwner || !supportedScene)
        {
            CloseShop(false);
            return;
        }

        CoinUI coinUi = CoinUI.Instance;
        if (coinUi != null && coinUi.Coins != local.PersonalCoins)
            coinUi.SetCoins(local.PersonalCoins);

        // 大地图开着时由 MissionMapUI 独占输入：不让 ESC 同帧再把旧三标签菜单打开。
        if (MissionMapUI.IsOpen)
        {
            CloseShop(false);
            return;
        }

        bool legacyMenuOpen = SessionMenuController.Instance != null && SessionMenuController.Instance.IsOpen;
        if (local.IsDowned || LobbyInvitePanel.IsAnyOpen || LobbyInvitePanel.WasClosedThisFrame ||
            SettingsPanelController.IsAnyOpen || SettingsPanelController.WasClosedThisFrame || legacyMenuOpen)
        {
            CloseShop(false);
            return;
        }

        // ESC 与 B 都打开同一个三标签菜单；菜单开着时它们也都能关闭。
        bool escapePressed = Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame;
        bool startPressed = Gamepad.current != null && Gamepad.current.startButton.wasPressedThisFrame;
        bool bagPressed = GameInput.ShopBag.WasPressedThisFrame();
        // 大地图在本帧被 ESC 关闭时，屏蔽这次取消键，避免顺手打开商店菜单。
        if (MissionMapUI.WasClosedThisFrame)
        {
            escapePressed = false;
            startPressed = false;
            bagPressed = false;
        }
        if (bagPressed || escapePressed || startPressed)
        {
            if (isOpen) CloseShop(true);
            else OpenShop();
        }

        if (GameInput.PotionHealth.WasPressedThisFrame())
            local.RequestUsePotion(1);
        if (GameInput.PotionMana.WasPressedThisFrame())
            local.RequestUsePotion(2);
    }

    private void OpenShop()
    {
        if (local == null || local.IsDowned) return;
        activeTab = TabShop;
        isOpen = true;
        isShopOpen = true;
        GameAudio.PlaySfx(SfxId.UiMove, 0.45f);
    }

    private void CloseShop(bool rememberEscapeFrame)
    {
        if (isOpen && rememberEscapeFrame)
        {
            shopClosedFrame = Time.frameCount;
            GameAudio.PlaySfx(SfxId.UiCancel, 0.45f);
        }
        isOpen = false;
        isShopOpen = false;
    }

    private void OnGUI()
    {
        string sceneName = SceneManager.GetActiveScene().name;
        bool inMission = sceneName == "Mission";
        bool supportedScene = inMission || sceneName == "LobbyRoom";
        if (local == null || !local.IsOwner || !supportedScene)
            return;
        if (MissionMapUI.IsOpen) return;
        if (!isOpen && !inMission) return;

        float scale = Mathf.Clamp(Screen.height / 1080f, 0.65f, 1.6f);
        if (styleScale != scale)
            BuildStyles(scale);

        Matrix4x4 previousMatrix = GUI.matrix;
        int previousDepth = GUI.depth;
        GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
        GUI.depth = -500;

        float width = Screen.width / scale;
        float height = Screen.height / scale;

        if (inMission) DrawCombatVignette(width, height);
        if (isOpen)
        {
            Texture2D backdrop = LoadMenuBackdrop(activeTab);
            if (backdrop != null)
                GUI.DrawTexture(new Rect(0f, 0f, width, height), backdrop, ScaleMode.StretchToFill, true);
            DrawMenuTabs(width);
            if (activeTab == TabMap) DrawMap(width, height);
            else if (activeTab == TabSettings) DrawSettings(width, height);
            else DrawShop(width, height);
            DrawNotice(width, 76f);
        }
        else
        {
            DrawHud(width);
            DrawExperienceBar(width, height);
            DrawNotice(width, 132f);
        }

        GUI.depth = previousDepth;
        GUI.matrix = previousMatrix;
    }

    private void DrawNotice(float width, float y)
    {
        if (!string.IsNullOrEmpty(notice) && Time.unscaledTime < noticeUntil)
        {
            Color previous = GUI.color;
            GUI.color = new Color(1f, 0.88f, 0.45f, 1f);
            GUI.Label(new Rect(width * 0.5f - 500f, y, 1000f, 42f), notice, hintStyle);
            GUI.color = previous;
        }
    }

    private static Texture2D LoadMenuBackdrop(int tab)
    {
        if (tab == TabMap) return UiAssetSkin.LoadTexture("UI/Backgrounds/map_ui_bg");
        if (tab == TabSettings) return UiAssetSkin.LoadTexture("UI/Backgrounds/ingame_settings_bg");
        return UiAssetSkin.LoadTexture("UI/Backgrounds/shop_backpack_bg");
    }

    private void DrawMenuTabs(float width)
    {
        const float tabWidth = 224f;
        const float tabHeight = 52f;
        const float gap = 10f;
        const float startX = 42f;
        const float startY = 18f;

        Color previousBackground = GUI.backgroundColor;
        Color previousContent = GUI.contentColor;
        for (int i = 0; i < TabLabels.Length; i++)
        {
            bool selected = i == activeTab;
            GUI.backgroundColor = selected ? Color.white : new Color(0.68f, 0.68f, 0.68f, 1f);
            GUI.contentColor = selected
                ? new Color(1f, 0.92f, 0.62f, 1f)
                : new Color(0.86f, 0.82f, 0.72f, 1f);
            Rect rect = new Rect(startX + i * (tabWidth + gap), startY, tabWidth, tabHeight);
            if (GUI.Button(rect, TabLabels[i], tabStyle))
            {
                if (activeTab != i)
                {
                    activeTab = i;
                    GameAudio.PlaySfx(SfxId.UiMove, 0.4f);
                }
            }
            // 当前页签用自己的亮色做底；非当前页签压暗，仍能看清文字。
            if (selected)
            {
                Color previous = GUI.color;
                GUI.color = new Color(1f, 0.83f, 0.36f, 0.65f);
                GUI.DrawTexture(new Rect(rect.x + 8f, rect.y + rect.height - 6f,
                    rect.width - 16f, 3f), Texture2D.whiteTexture);
                GUI.color = previous;
            }
        }
        GUI.backgroundColor = previousBackground;
        GUI.contentColor = previousContent;
    }

    private void DrawHud(float width)
    {
        GUILayout.BeginArea(new Rect(width * 0.5f - 500f, 14f, 1000f, 94f), boxStyle);
        GUILayout.BeginHorizontal();
        GUILayout.Label("金币  " + local.PersonalCoins, headerStyle, GUILayout.Width(120f));
        GUILayout.Label("生命药水 ×" + local.HealthPotionCount + "  [H]", headerStyle, GUILayout.Width(200f));
        GUILayout.Label("法力药水 ×" + local.ManaPotionCount + "  [G]", headerStyle, GUILayout.Width(200f));
        GUILayout.Label("法力", headerStyle, GUILayout.Width(60f));
        Rect manaRect = GUILayoutUtility.GetRect(140f, 26f);
        DrawManaBar(manaRect);
        GUILayout.Label("[B] 商店/背包", headerStyle, GUILayout.Width(170f));
        GUILayout.EndHorizontal();

        string status = "";
        if (local.IsDowned)
        {
            status = local.ReviveRescuerClientId >= 0
                ? "你已倒地，队友正在救你：" + local.ReviveProgress.ToString("0.0") + " / " + local.ReviveRequiredSeconds.ToString("0.0") + " 秒"
                : "你已倒地：等待队友靠近并按住 F 救起。全部倒地会失败。";
        }
        else if (local.LocalReviveCandidateClientId != ulong.MaxValue)
        {
            status = "附近有倒地的队友：靠近并按住 F 约 " + local.ReviveRequiredSeconds.ToString("0.0") + " 秒。";
        }
        if (!string.IsNullOrEmpty(status))
        {
            Color previous = GUI.color;
            GUI.color = new Color(1f, 0.76f, 0.36f, 1f);
            GUILayout.Label(status, hintStyle);
            GUI.color = previous;
        }
        GUILayout.EndArea();
    }

    private void DrawManaBar(Rect rect)
    {
        if (Event.current.type != EventType.Repaint) return;

        float fraction = local.MaxMana > 0f ? Mathf.Clamp01(local.Mana / local.MaxMana) : 0f;
        Color previous = GUI.color;
        GUI.color = new Color(0.03f, 0.05f, 0.1f, 0.92f);
        GUI.DrawTexture(rect, Texture2D.whiteTexture);
        if (fraction > 0f)
        {
            GUI.color = new Color(0.18f, 0.5f, 0.98f, 1f);
            GUI.DrawTexture(new Rect(rect.x + 2f, rect.y + 2f,
                Mathf.Max(0f, (rect.width - 4f) * fraction), rect.height - 4f), Texture2D.whiteTexture);
        }
        GUI.color = previous;
    }

    private void DrawExperienceBar(float width, float height)
    {
        float barWidth = Mathf.Clamp(width - 80f, 360f, 760f);
        const float barHeight = 26f;
        Rect bar = new Rect((width - barWidth) * 0.5f, height - barHeight - 14f, barWidth, barHeight);

        int level = Mathf.Max(1, local.SharedLevel);
        int experience = Mathf.Max(0, local.SharedExperienceInLevel);
        int required = Mathf.Max(1, local.SharedExperienceToNextLevel);
        float fraction = Mathf.Clamp01((float)experience / required);
        string label = "等级 " + level + "   经验 " + experience + " / " + required;

        if (Event.current.type == EventType.Repaint)
        {
            Color previous = GUI.color;
            GUI.color = new Color(0.72f, 0.86f, 1f, 0.78f);
            GUI.DrawTexture(bar, Texture2D.whiteTexture);
            GUI.color = new Color(0.025f, 0.045f, 0.085f, 0.94f);
            GUI.DrawTexture(new Rect(bar.x + 2f, bar.y + 2f, bar.width - 4f, bar.height - 4f),
                Texture2D.whiteTexture);
            if (fraction > 0f)
            {
                GUI.color = new Color(0.98f, 0.75f, 0.22f, 1f);
                GUI.DrawTexture(new Rect(bar.x + 2f, bar.y + 2f,
                    Mathf.Max(0f, (bar.width - 4f) * fraction), bar.height - 4f), Texture2D.whiteTexture);
            }
            GUI.color = previous;
        }

        Color textColor = GUI.color;
        GUI.color = new Color(0f, 0f, 0f, 0.9f);
        GUI.Label(new Rect(bar.x + 1f, bar.y + 1f, bar.width, bar.height), label, hintStyle);
        GUI.color = Color.white;
        GUI.Label(new Rect(bar.x, bar.y, bar.width, bar.height), label, hintStyle);
        GUI.color = textColor;
    }

    /// <summary>
    /// 战斗反馈：受伤/炸弹的红边渐隐，以及低血量时持续脉动的红色边缘。
    /// 只是本地屏幕表现，不读取/修改服务器血量；血量来自本机 NetworkPlayer 的同步值。
    /// </summary>
    private void DrawCombatVignette(float width, float height)
    {
        if (Event.current.type != EventType.Repaint) return;

        float damaged = CombatFeedback.DamageFlashAlpha;
        float blast = CombatFeedback.BlastFlashAlpha;
        float lowHealth = 0f;

        PlayerHealth health = local != null ? local.GetComponent<PlayerHealth>() : null;
        if (health != null && !health.IsDead && health.MaxHp > 0 &&
            (float)health.CurrentHp / health.MaxHp <= CriticalHealthFraction)
        {
            lowHealth = Mathf.Lerp(0.08f, 0.20f, Mathf.PingPong(Time.unscaledTime * 1.8f, 1f));
        }

        float alpha = Mathf.Min(0.58f, Mathf.Max(lowHealth, Mathf.Max(damaged, blast)));
        if (alpha <= 0.002f) return;

        Texture2D vignette = GetCombatVignetteTexture();
        if (vignette == null) return;

        Color tint = blast > damaged && blast >= lowHealth
            ? new Color(1f, 0.70f, 0.28f, 1f)
            : new Color(1f, 0.16f, 0.12f, 1f);
        Color previous = GUI.color;
        GUI.color = new Color(tint.r, tint.g, tint.b, alpha);
        GUI.DrawTexture(new Rect(0f, 0f, width, height), vignette, ScaleMode.StretchToFill, true);
        GUI.color = previous;
    }

    private static Texture2D GetCombatVignetteTexture()
    {
        if (combatVignetteTexture != null) return combatVignetteTexture;

        const int size = 64;
        Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            name = "CombatFeedbackVignette",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
            hideFlags = HideFlags.HideAndDontSave
        };

        Color[] pixels = new Color[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = Mathf.Abs((x + 0.5f) / size * 2f - 1f);
                float dy = Mathf.Abs((y + 0.5f) / size * 2f - 1f);
                float edge = Mathf.Max(dx, dy);
                float alpha = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.52f, 1f, edge));
                alpha *= alpha;
                pixels[y * size + x] = new Color(1f, 1f, 1f, alpha);
            }
        }
        texture.SetPixels(pixels);
        texture.Apply(false, true);
        combatVignetteTexture = texture;
        return texture;
    }

    private void DrawShop(float width, float height)
    {
        // 第一版先铺整屏底图；文字和按钮保留原位叠加，等美术确认后再按底图布局重排。
        GUIStyle areaStyle = UiAssetSkin.LoadTexture("UI/Backgrounds/shop_backpack_bg") != null
            ? GUIStyle.none : boxStyle;
        GUILayout.BeginArea(new Rect(width * 0.5f - 330f, height * 0.5f - 280f, 660f, 560f), areaStyle);
        GUILayout.Label("商店 / 背包", titleStyle);
        GUILayout.Space(10f);
        GUILayout.Label("个人金币：" + local.PersonalCoins, textStyle);
        GUILayout.Label("生命药水 ×" + local.HealthPotionCount + "   法力药水 ×" + local.ManaPotionCount, textStyle);
        GUILayout.Label("生命 " + local.CurrentHealth + " / " + local.MaxHealth + "   法力 " + Mathf.RoundToInt(local.Mana) + " / " + Mathf.RoundToInt(local.MaxMana), textStyle);
        GUILayout.Space(18f);
        GUILayout.Label("在这里购物不会暂停或锁住移动，但世界照常运行。", hintStyle);
        GUILayout.Space(14f);

        bool canBuyHealth = local.PersonalCoins >= local.HealthPotionPrice && local.HealthPotionCount < local.MaxSupplyStack;
        bool previousEnabled = GUI.enabled;
        GUI.enabled = previousEnabled && canBuyHealth;
        if (GUILayout.Button("购买生命药水  -" + local.HealthPotionPrice + " 金币", buttonStyle, GUILayout.Height(58f)))
            local.RequestBuySupply(1);
        GUI.enabled = previousEnabled;

        bool canBuyMana = local.PersonalCoins >= local.ManaPotionPrice && local.ManaPotionCount < local.MaxSupplyStack;
        GUI.enabled = previousEnabled && canBuyMana;
        if (GUILayout.Button("购买法力药水  -" + local.ManaPotionPrice + " 金币", buttonStyle, GUILayout.Height(58f)))
            local.RequestBuySupply(2);
        GUI.enabled = previousEnabled;

        GUILayout.Space(20f);
        GUILayout.Label("背包只能放两种药水：H 使用生命药水（+" + local.HealthPotionHeal + " 生命），G 使用法力药水（+" + Mathf.RoundToInt(local.ManaPotionRestore) + " 法力）。", hintStyle);
        GUILayout.Label("满血/满蓝时不会消耗。B 或 Esc 关闭。", hintStyle);
        GUILayout.EndArea();
    }

    private void DrawMap(float width, float height)
    {
        GUILayout.BeginArea(new Rect(66f, 86f, width - 132f, 48f), GUIStyle.none);
        GUILayout.Label("任务地图  ·  当前阶段：" + GetCurrentMapStage(), headerStyle);
        GUILayout.EndArea();

        float stripWidth = Mathf.Min(width - 120f, 1120f);
        GUILayout.BeginArea(new Rect((width - stripWidth) * 0.5f, height - 138f,
            stripWidth, 86f), boxStyle);
        GUILayout.Label("A 区清场  →  B 区引导  →  C 区双波与炸弹  →  返回 B 区结算", textStyle);
        GUILayout.Label("B 或 Esc 关闭菜单  ·  顶部标签可随时切换页面", hintStyle);
        GUILayout.EndArea();
    }

    private static string GetCurrentMapStage()
    {
        if (SceneManager.GetActiveScene().name == "LobbyRoom")
            return "大厅整备";

        MissionOneFlow flow = FindAnyObjectByType<MissionOneFlow>();
        if (flow == null) return "任务准备中";

        switch (flow.CurrentStage)
        {
            case MissionOneFlow.MissionStage.EnteringA:
            case MissionOneFlow.MissionStage.TravelToB:
                return "A 区清场";
            case MissionOneFlow.MissionStage.EnteringB:
            case MissionOneFlow.MissionStage.BHub:
                return "B 区 · 与引导者对话";
            case MissionOneFlow.MissionStage.EnteringC:
            case MissionOneFlow.MissionStage.CombatC1:
                return "C 区 · 第一波";
            case MissionOneFlow.MissionStage.PlatformRun:
                return "C 区 · 平台跳跃";
            case MissionOneFlow.MissionStage.CombatC2:
                return "C 区 · 第二波";
            case MissionOneFlow.MissionStage.CaveApproach:
                return "C 区 · 右侧炸弹洞窟";
            case MissionOneFlow.MissionStage.EscapeRun:
            case MissionOneFlow.MissionStage.EscapeCountdown:
                return "C 区 · 向左撤离";
            case MissionOneFlow.MissionStage.EndingTeleport:
            case MissionOneFlow.MissionStage.EndingCinematic:
                return "返回 B 区 · 结算演出";
            case MissionOneFlow.MissionStage.Completed:
                return "任务完成";
            default:
                return "任务进行中";
        }
    }

    private void DrawSettings(float width, float height)
    {
        GameSettingsRuntime.EnsureInitialized();
        GameSettingsService service = GameSettingsRuntime.Service;
        if (service == null) return;

        float areaWidth = Mathf.Min(width - 120f, 860f);
        float areaTop = Mathf.Max(128f, height * 0.5f - 390f);
        GUILayout.BeginArea(new Rect((width - areaWidth) * 0.5f, areaTop, areaWidth, 660f),
            GUIStyle.none);

        GUILayout.Label("游戏设置", titleStyle);
        GUILayout.Space(18f);

        float master = DrawVolumeSliderRow("主音量", service.Current.masterVolume);
        if (!Mathf.Approximately(master, service.Current.masterVolume))
        {
            GameSettings next = service.Current.Clone();
            next.masterVolume = master;
            service.Commit(next);
        }

        float music = DrawVolumeSliderRow("音乐音量", service.Current.musicVolume);
        if (!Mathf.Approximately(music, service.Current.musicVolume))
        {
            GameSettings next = service.Current.Clone();
            next.musicVolume = music;
            service.Commit(next);
        }

        float sfx = DrawVolumeSliderRow("音效音量", service.Current.sfxVolume);
        if (!Mathf.Approximately(sfx, service.Current.sfxVolume))
        {
            GameSettings next = service.Current.Clone();
            next.sfxVolume = sfx;
            service.Commit(next);
        }

        GUILayout.Space(8f);
        bool oldFullscreen = service.Current.fullscreen;
        bool oldVSync = service.Current.vSync;
        GUILayout.BeginHorizontal();
        GUILayout.Label("显示选项", textStyle, GUILayout.Width(220f));
        bool fullscreen = GUILayout.Toggle(oldFullscreen, " 全屏", textStyle,
            GUILayout.Width(230f), GUILayout.Height(38f));
        bool vSync = GUILayout.Toggle(oldVSync, " 垂直同步", textStyle,
            GUILayout.Width(230f), GUILayout.Height(38f));
        GUILayout.EndHorizontal();

        if (fullscreen != oldFullscreen)
        {
            GameSettings next = service.Current.Clone();
            next.fullscreen = fullscreen;
            service.Commit(next);
        }
        if (vSync != oldVSync)
        {
            GameSettings next = service.Current.Clone();
            next.vSync = vSync;
            service.Commit(next);
        }

        GUILayout.Space(14f);
        if (GUILayout.Button("恢复默认设置", buttonStyle, GUILayout.Height(50f)))
        {
            GameSettingsRuntime.ResetToDefaults();
            ShowNotice("已恢复默认设置。");
            GameAudio.PlaySfx(SfxId.UiConfirm, 0.45f);
        }

        GUILayout.Space(16f);
        if (GUILayout.Button("关闭菜单  [ESC / B]", buttonStyle, GUILayout.Height(52f)))
            CloseShop(true);

        bool leaveToMainMenu = false;
        bool quitGame = false;
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("返回主菜单", buttonStyle, GUILayout.Height(52f)))
            leaveToMainMenu = true;
        if (GUILayout.Button("退出游戏", buttonStyle, GUILayout.Height(52f)))
            quitGame = true;
        GUILayout.EndHorizontal();
        GUILayout.EndArea();

        if (leaveToMainMenu)
        {
            CloseShop(false);
            GameAudio.PlaySfx(SfxId.UiConfirm, 0.5f);
            if (SessionMenuController.Instance != null)
                SessionMenuController.Instance.ReturnToMainMenuFromButton();
            else
                SceneManager.LoadScene("MainMenu");
        }
        else if (quitGame)
        {
            if (SessionMenuController.Instance != null)
                SessionMenuController.Instance.QuitGame();
            else
                Application.Quit();
        }
    }

    private float DrawVolumeSliderRow(string label, float value)
    {
        GUILayout.BeginHorizontal(GUILayout.Height(46f));
        GUILayout.Label(label, textStyle, GUILayout.Width(220f));
        float next = GUILayout.HorizontalSlider(value, 0f, 1f,
            GUILayout.Width(450f), GUILayout.Height(28f));
        GUILayout.Label(Mathf.RoundToInt(next * 100f) + "%", textStyle, GUILayout.Width(84f));
        GUILayout.EndHorizontal();
        return next;
    }

    private void BuildStyles(float scale)
    {
        styleScale = scale;
        int bodySize = Mathf.RoundToInt(24f * scale);
        int titleSize = Mathf.RoundToInt(40f * scale);
        int hintSize = Mathf.RoundToInt(20f * scale);
        int tabSize = Mathf.RoundToInt(25f * scale);

        boxStyle = new GUIStyle(GUI.skin.box);
        boxStyle.padding = new RectOffset(20, 20, 14, 14);

        titleStyle = new GUIStyle(GUI.skin.label)
        {
            fontSize = titleSize,
            fontStyle = FontStyle.Bold,
            alignment = TextAnchor.MiddleCenter,
            wordWrap = false
        };
        headerStyle = new GUIStyle(GUI.skin.label)
        {
            fontSize = bodySize,
            fontStyle = FontStyle.Bold,
            alignment = TextAnchor.MiddleCenter,
            wordWrap = false
        };
        textStyle = new GUIStyle(GUI.skin.label)
        {
            fontSize = bodySize,
            alignment = TextAnchor.MiddleLeft,
            wordWrap = false
        };
        hintStyle = new GUIStyle(GUI.skin.label)
        {
            fontSize = hintSize,
            alignment = TextAnchor.MiddleCenter,
            wordWrap = true
        };
        buttonStyle = new GUIStyle(GUI.skin.button)
        {
            fontSize = bodySize,
            fontStyle = FontStyle.Bold
        };
        tabStyle = new GUIStyle(GUI.skin.button)
        {
            fontSize = tabSize,
            fontStyle = FontStyle.Bold,
            alignment = TextAnchor.MiddleCenter,
            wordWrap = false
        };

        Texture2D tabTexture = UiAssetSkin.LoadTexture("UI/Frames/hud_tab_bg");
        if (tabTexture != null)
        {
            tabStyle.normal.background = tabTexture;
            tabStyle.hover.background = tabTexture;
            tabStyle.active.background = tabTexture;
            tabStyle.focused.background = tabTexture;
            tabStyle.border = new RectOffset(6, 6, 6, 6);
        }

        // 文字类样式统一换成项目自带像素字体；数字和中文都由 Fusion Pixel 12px 覆盖。
        PixelFont.Apply(titleStyle);
        PixelFont.Apply(headerStyle);
        PixelFont.Apply(textStyle);
        PixelFont.Apply(hintStyle);
        PixelFont.Apply(buttonStyle);
        PixelFont.Apply(tabStyle);
    }
}
