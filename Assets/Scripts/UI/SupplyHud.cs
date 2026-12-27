using Unity.Netcode;
using UnityEngine;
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

    public static bool IsShopOpen => isShopOpen;
    public static bool WasShopClosedThisFrame => Time.frameCount == shopClosedFrame;

    private NetworkPlayer local;
    private bool isOpen;
    private string notice = "";
    private float noticeUntil;

    private GUIStyle titleStyle;
    private GUIStyle headerStyle;
    private GUIStyle textStyle;
    private GUIStyle hintStyle;
    private GUIStyle buttonStyle;
    private GUIStyle boxStyle;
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

        if (local == null || !local.IsOwner || SceneManager.GetActiveScene().name != "Mission")
        {
            CloseShop(false);
            return;
        }

        CoinUI coinUi = CoinUI.Instance;
        if (coinUi != null && coinUi.Coins != local.PersonalCoins)
            coinUi.SetCoins(local.PersonalCoins);

        bool menuOpen = SessionMenuController.Instance != null && SessionMenuController.Instance.IsOpen;
        if (local.IsDowned || menuOpen)
        {
            CloseShop(false);
            return;
        }

        if (GameInput.ShopBag.WasPressedThisFrame())
        {
            if (isOpen) CloseShop(true);
            else OpenShop();
        }
        else if (isOpen && GameInput.Cancel.WasPressedThisFrame())
        {
            CloseShop(true);
        }

        if (GameInput.PotionHealth.WasPressedThisFrame())
            local.RequestUsePotion(1);
        if (GameInput.PotionMana.WasPressedThisFrame())
            local.RequestUsePotion(2);
    }

    private void OpenShop()
    {
        if (local == null || local.IsDowned) return;
        isOpen = true;
        isShopOpen = true;
    }

    private void CloseShop(bool rememberEscapeFrame)
    {
        if (isOpen && rememberEscapeFrame)
            shopClosedFrame = Time.frameCount;
        isOpen = false;
        isShopOpen = false;
    }

    private void OnGUI()
    {
        if (local == null || !local.IsOwner || SceneManager.GetActiveScene().name != "Mission")
            return;

        float scale = Mathf.Clamp(Screen.height / 1080f, 0.65f, 1.6f);
        if (styleScale != scale)
            BuildStyles(scale);

        Matrix4x4 previousMatrix = GUI.matrix;
        int previousDepth = GUI.depth;
        GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
        GUI.depth = -500;

        float width = Screen.width / scale;
        float height = Screen.height / scale;

        DrawHud(width);
        if (isOpen)
            DrawShop(width, height);
        if (!string.IsNullOrEmpty(notice) && Time.unscaledTime < noticeUntil)
        {
            Color previous = GUI.color;
            GUI.color = new Color(1f, 0.88f, 0.45f, 1f);
            GUI.Label(new Rect(width * 0.5f - 500f, 132f, 1000f, 42f), notice, hintStyle);
            GUI.color = previous;
        }

        GUI.depth = previousDepth;
        GUI.matrix = previousMatrix;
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

    private void DrawShop(float width, float height)
    {
        GUILayout.BeginArea(new Rect(width * 0.5f - 330f, height * 0.5f - 260f, 660f, 520f), boxStyle);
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

    private void BuildStyles(float scale)
    {
        styleScale = scale;
        int bodySize = Mathf.RoundToInt(24f * scale);
        int titleSize = Mathf.RoundToInt(40f * scale);
        int hintSize = Mathf.RoundToInt(20f * scale);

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
    }
}
