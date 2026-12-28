using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// 第一版素材皮肤：不改场景结构，在运行时把 UI 底图叠到现有界面下面，
/// 并在大厅和 B 区放角色皮肤。后续正式重排 HUD 时可逐个替换。
/// </summary>
public static class UiAssetSkin
{
    private static readonly Vector2 BottomCenter = new Vector2(0.5f, 0f);
    private const float PlayerHeight = 1.37f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        SceneManager.sceneLoaded -= HandleSceneLoaded;
        SceneManager.sceneLoaded += HandleSceneLoaded;
        ApplyScene(SceneManager.GetActiveScene());
    }

    private static void HandleSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        ApplyScene(scene);
    }

    private static void ApplyScene(Scene scene)
    {
        if (scene.name == "MainMenu")
            ApplyMainMenu();
        else if (scene.name == "LobbyRoom")
            ApplyLobbyNpc();
        else if (scene.name == "Mission")
            ApplyMissionNpc();
    }

    public static Texture2D LoadTexture(string resourcePath)
    {
        Texture2D texture = Resources.Load<Texture2D>(resourcePath);
        if (texture != null) return texture;

        // 防止 PNG 仍按 Sprite 类型导入时拿不到 Texture2D。
        Sprite sprite = Resources.Load<Sprite>(resourcePath);
        return sprite != null ? sprite.texture : null;
    }

    private static void ApplyMainMenu()
    {
        Texture2D background = LoadTexture("UI/main_menu_scrolling_bg");
        if (background != null)
            EnsureScrollingBackground(background);

        // 原场景里的设置面板是模板；常驻面板打开时还会再更新一次。
        GameObject template = GameObject.Find("SettingsPanel");
        if (template != null)
            ApplySettingsBackdrop(template.transform, true);
    }

    private static void EnsureScrollingBackground(Texture2D texture)
    {
        GameObject canvasObject = GameObject.Find("Canvas");
        if (canvasObject == null) return;

        Transform canvas = canvasObject.transform;
        Transform existing = canvas.Find("UiSkin_MainMenuBackdrop");
        if (existing != null)
        {
            RawImage oldImage = existing.GetComponent<RawImage>();
            if (oldImage != null) oldImage.texture = texture;
            return;
        }

        GameObject backdrop = new GameObject("UiSkin_MainMenuBackdrop",
            typeof(RectTransform), typeof(RawImage));
        backdrop.layer = canvasObject.layer;
        backdrop.transform.SetParent(canvas, false);

        RectTransform rect = (RectTransform)backdrop.transform;
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;

        RawImage image = backdrop.GetComponent<RawImage>();
        image.texture = texture;
        image.color = Color.white;
        image.raycastTarget = false;

        // 放在 PlayButton 之前：盖住原背景，但仍在按钮和设置面板之下。
        Transform play = canvas.Find("PlayButton");
        int index = play != null ? play.GetSiblingIndex() : 0;
        backdrop.transform.SetSiblingIndex(index);
        backdrop.AddComponent<UiScrollingBackdrop>().Initialize(image, texture);
    }

    /// <summary>供 RuntimeSettingsOverlay 在打开设置时调用，切换主菜单/游戏内两套底图。</summary>
    public static void ApplySettingsBackdrop(Transform panel, bool mainMenu)
    {
        if (panel == null) return;
        Texture2D texture = LoadTexture(mainMenu
            ? "UI/main_menu_settings_bg"
            : "UI/ingame_settings_bg");
        if (texture == null) return;

        const string backdropName = "UiSkin_SettingsBackdrop";
        Transform existing = panel.Find(backdropName);
        RawImage image;
        if (existing != null)
        {
            image = existing.GetComponent<RawImage>();
            if (image != null) image.texture = texture;
            existing.SetAsFirstSibling();
            return;
        }

        GameObject backdrop = new GameObject(backdropName,
            typeof(RectTransform), typeof(RawImage));
        backdrop.layer = panel.gameObject.layer;
        backdrop.transform.SetParent(panel, false);

        RectTransform rect = (RectTransform)backdrop.transform;
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;

        image = backdrop.GetComponent<RawImage>();
        image.texture = texture;
        image.color = Color.white;
        image.raycastTarget = false;
        backdrop.transform.SetAsFirstSibling();
    }

    private static void ApplyLobbyNpc()
    {
        if (GameObject.Find("UiSkin_LobbyNpcHry") != null) return;
        Texture2D texture = LoadTexture("Characters/lobby_npc_hry");
        if (texture == null)
        {
            Debug.LogWarning("[UiSkin] 没找到大厅 NPC 图片 Resources/Characters/lobby_npc_hry。");
            return;
        }

        // HRY 的右边缘贴着出发触发区的左边界，作为“从这里开始出发”的视觉标尺。
        float npcHeight = PlayerHeight * 1.5f;
        float npcWidth = npcHeight * texture.width / Mathf.Max(1, texture.height);
        float npcX = 5.4f;
        LobbyDropPodGate gate = Object.FindAnyObjectByType<LobbyDropPodGate>();
        if (gate != null)
        {
            Collider2D gateCollider = gate.GetComponent<Collider2D>();
            if (gateCollider != null)
                npcX = gateCollider.bounds.min.x - npcWidth * 0.5f - 0.01f;
        }

        float fallbackY = -4f;
        float groundY = FindGroundY(npcX, -1.2f, 12f, fallbackY);
        GameObject npc = CreatePaperNpc("UiSkin_LobbyNpcHry", texture,
            texture.width, texture.height, 1, npcHeight,
            new Vector3(npcX, groundY + 0.02f, 0f), null);
        if (npc != null)
            npc.AddComponent<LobbyNpcDialogue>();
    }

    private static void ApplyMissionNpc()
    {
        GameObject placeholder = GameObject.Find("B_GuideNpcPlaceholder");
        if (placeholder == null) return;
        if (placeholder.transform.Find("UiSkin_BNpcNpc1") != null) return;

        Texture2D texture = LoadTexture("Characters/b_npc_npc1");
        if (texture == null)
        {
            Debug.LogWarning("[UiSkin] 没找到 B 区 NPC 图片 Resources/Characters/b_npc_npc1。");
            return;
        }

        // 原来的告示牌只作为可替换占位，保留对象本身（流程锚点照旧），
        // 只关掉它的可见渲染，再把 32x32 的 11 帧纸片人叠在同一个位置。
        SpriteRenderer[] sprites = placeholder.GetComponentsInChildren<SpriteRenderer>(true);
        for (int i = 0; i < sprites.Length; i++)
            sprites[i].enabled = false;

        float fallbackY = placeholder.transform.position.y - 0.7f;
        float groundY = FindGroundY(placeholder.transform.position.x,
            placeholder.transform.position.y, 20f, fallbackY);
        GameObject npc = CreatePaperNpc("UiSkin_BNpcNpc1", texture,
            32, 32, 11, PlayerHeight * 1.5f,
            new Vector3(placeholder.transform.position.x, groundY + 0.02f,
                placeholder.transform.position.z), placeholder.transform);
        if (npc != null)
            Debug.Log("[UiSkin] B 区 NPC 已替换为 NPC1 的 11 帧动画。");
    }

    private static GameObject CreatePaperNpc(string name, Texture2D texture,
        int frameWidth, int frameHeight, int frameCount, float worldHeight,
        Vector3 worldPosition, Transform parent)
    {
        if (!texture.isReadable)
        {
            Debug.LogWarning("[UiSkin] 角色贴图未开启 Read/Write，无法切片：" + name);
            return null;
        }

        GameObject go = new GameObject(name, typeof(SpriteRenderer));
        go.transform.SetParent(parent, false);
        go.transform.position = worldPosition;

        PaperNpcSprite paper = go.AddComponent<PaperNpcSprite>();
        paper.Initialize(texture, frameWidth, frameHeight, frameCount, worldHeight);
        return go;
    }

    private static float FindGroundY(float x, float startY, float maxDistance, float fallback)
    {
        int mask = LayerMask.GetMask("Ground");
        if (mask == 0) mask = Physics2D.AllLayers;
        RaycastHit2D hit = Physics2D.Raycast(new Vector2(x, startY),
            Vector2.down, maxDistance, mask);
        return hit.collider != null ? hit.point.y : fallback;
    }
}

/// <summary>主菜单横幅：保持高度比例为 1，左右循环滚动。</summary>
public sealed class UiScrollingBackdrop : MonoBehaviour
{
    [SerializeField] private float scrollPixelsPerSecond = 30f;

    private RawImage image;
    private Texture2D texture;

    public void Initialize(RawImage rawImage, Texture2D source)
    {
        image = rawImage;
        texture = source;
        Refresh();
    }

    private void Update()
    {
        if (image == null || texture == null) return;
        Rect current = image.uvRect;
        float viewHeight = Mathf.Max(1f, image.rectTransform.rect.height);
        float viewWidth = Mathf.Max(1f, image.rectTransform.rect.width);
        float aspect = texture.width / (float)Mathf.Max(1, texture.height);
        float drawnWidth = viewHeight * aspect;
        float uvWidth = Mathf.Clamp(viewWidth / Mathf.Max(1f, drawnWidth), 0.02f, 1f);
        current.x -= scrollPixelsPerSecond * Time.unscaledDeltaTime
                     / Mathf.Max(1f, drawnWidth);
        current.width = uvWidth;
        current.y = 0f;
        current.height = 1f;
        image.uvRect = current;
    }

    private void Refresh()
    {
        if (image == null || texture == null) return;
        float viewHeight = Mathf.Max(1f, image.rectTransform.rect.height);
        float viewWidth = Mathf.Max(1f, image.rectTransform.rect.width);
        float aspect = texture.width / (float)Mathf.Max(1, texture.height);
        float drawnWidth = viewHeight * aspect;
        image.uvRect = new Rect(0f, 0f,
            Mathf.Clamp(viewWidth / Mathf.Max(1f, drawnWidth), 0.02f, 1f), 1f);
    }
}

/// <summary>纸片 NPC；NPC1 为 352x32 的 11 帧横向表，HRY 为单张竖图。</summary>
public sealed class PaperNpcSprite : MonoBehaviour
{
    private SpriteRenderer renderer;
    private Sprite[] frames;
    private float frameDuration = 0.12f;
    private float timer;
    private int index;

    public void Initialize(Texture2D texture, int frameWidth, int frameHeight,
        int frameCount, float worldHeight)
    {
        renderer = GetComponent<SpriteRenderer>();
        if (renderer == null) renderer = gameObject.AddComponent<SpriteRenderer>();

        frames = new Sprite[Mathf.Max(1, frameCount)];
        for (int i = 0; i < frames.Length; i++)
        {
            Rect rect = new Rect(i * frameWidth,
                texture.height - frameHeight, frameWidth, frameHeight);
            frames[i] = Sprite.Create(texture, rect, new Vector2(0.5f, 0f), 100f,
                0, SpriteMeshType.FullRect);
        }

        float naturalHeight = frameHeight / 100f;
        transform.localScale = Vector3.one * (worldHeight / Mathf.Max(0.01f, naturalHeight));
        renderer.sprite = frames[0];
        renderer.sortingOrder = 40;
        enabled = frames.Length > 1;
    }

    private void Update()
    {
        if (frames == null || frames.Length <= 1 || renderer == null) return;
        timer += Time.deltaTime;
        if (timer < frameDuration) return;
        int steps = Mathf.FloorToInt(timer / frameDuration);
        timer -= steps * frameDuration;
        index = (index + steps) % frames.Length;
        renderer.sprite = frames[index];
    }
}

/// <summary>大厅 HRY 纸片 NPC 的占位对话：靠近按 F 弹出一句。</summary>
[DisallowMultipleComponent]
public sealed class LobbyNpcDialogue : MonoBehaviour
{
    private const string PlaceholderText =
        "冒险者，欢迎来到营地。准备好以后，就从右侧的出口出发吧。";
    private float showUntil;
    private bool near;
    private GUIStyle promptStyle;
    private GUIStyle bubbleStyle;

    private void Update()
    {
        PlayerController[] players = FindObjectsByType<PlayerController>(
            FindObjectsInactive.Exclude);
        near = false;
        for (int i = 0; i < players.Length; i++)
        {
            if (players[i] == null) continue;
            Vector2 delta = players[i].transform.position - transform.position;
            if (Mathf.Abs(delta.x) <= 2.2f && Mathf.Abs(delta.y) <= 2.8f)
            {
                near = true;
                break;
            }
        }

        if (near && GameInput.Interact.WasPressedThisFrame())
            showUntil = Time.unscaledTime + 4f;
    }

    private void OnGUI()
    {
        if (!near && Time.unscaledTime >= showUntil) return;
        if (promptStyle == null)
        {
            promptStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 18, alignment = TextAnchor.MiddleCenter,
                fontStyle = FontStyle.Bold
            };
            bubbleStyle = new GUIStyle(GUI.skin.box)
            {
                fontSize = 21, alignment = TextAnchor.MiddleCenter,
                wordWrap = true, padding = new RectOffset(18, 18, 14, 14)
            };
        }

        Camera camera = Camera.main;
        if (near && camera != null)
        {
            Vector3 head = camera.WorldToScreenPoint(
                transform.position + Vector3.up * 2.4f);
            GUI.Label(new Rect(head.x - 110f, Screen.height - head.y - 28f, 220f, 30f),
                "接待员  [F] 对话", promptStyle);
        }

        if (Time.unscaledTime < showUntil)
        {
            float width = Mathf.Min(Screen.width * 0.72f, 860f);
            Rect rect = new Rect((Screen.width - width) * 0.5f,
                Screen.height - 170f, width, 96f);
            GUI.Box(rect, GUIContent.none, bubbleStyle);
            GUI.Label(rect, PlaceholderText, bubbleStyle);
        }
    }
}
