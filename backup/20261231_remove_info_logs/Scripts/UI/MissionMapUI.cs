using System;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 任务一地图（右上角小地图 + M 打开的大地图）。
/// 只负责把本地玩家位置换算成地图上的红点，并控制大地图开关；界面对象都在 Canvas 里手工摆好。
/// 大地图红点直接锚定在 MapWindow 上；小地图红点锚定在 MinimapMapLayer 上，
/// 两者使用同一套归一化地图坐标，小地图只需要平移 MapLayer 就能让地图和红点一起移动。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(-100)]
public sealed class MissionMapUI : MonoBehaviour
{
    [Serializable]
    public sealed class MapZone
    {
        public string label = "";
        public float worldXMin = 0f;
        public float worldXMax = 100f;
        public float worldYMin = -10f;
        public float worldYMax = 20f;
        public float mapXMin = 0f;
        public float mapXMax = 100f;
        [Tooltip("世界 Y 最高时对应的地图像素 Y（越小越靠上）")]
        public float mapYTop = 50f;
        [Tooltip("世界 Y 最低时对应的地图像素 Y（越大越靠下）")]
        public float mapYBottom = 120f;
    }

    [Header("界面引用（都在 Canvas 下）")]
    [SerializeField] private GameObject bigMapPanel;
    [SerializeField] private GameObject minimapPanel;
    [SerializeField] private RectTransform bigMapMarker;
    [SerializeField] private RectTransform minimapViewport;
    [Tooltip("小地图地图内容层：MinimapMapImage 与 MinimapMarker 都是它的子物体；改它的尺寸可以调整小地图放大倍率")]
    [SerializeField] private RectTransform minimapMapLayer;
    [SerializeField] private RectTransform minimapMarker;

    [Header("地图图片像素坐标")]
    [Tooltip("地图原图像素尺寸（map_ui_bg.png 是 320 × 180）")]
    [SerializeField] private Vector2 mapPixelSize = new Vector2(320f, 180f);
    [Tooltip("地图内部可显示区域的左上角像素（边框内的深色区域）")]
    [SerializeField] private Vector2 mapContentMin = new Vector2(12f, 48f);
    [Tooltip("地图内部可显示区域的右下角像素；小地图平移到边缘时会用它夹住")]
    [SerializeField] private Vector2 mapContentMax = new Vector2(307f, 165f);

    [Header("世界坐标 → 地图位置校准（A/B/C 三段）")]
    [Tooltip("每段把世界矩形映射到地图上的像素矩形；红点按离该段世界中心最近来决定用哪一段")]
    [SerializeField] private MapZone[] zones = new MapZone[]
    {
        new MapZone
        {
            label = "A",
            worldXMin = -10f, worldXMax = 90f, worldYMin = -10f, worldYMax = 20f,
            mapXMin = 38f, mapXMax = 140f, mapYTop = 50.5f, mapYBottom = 122.5f,
        },
        new MapZone
        {
            label = "B",
            worldXMin = 500f, worldXMax = 650f, worldYMin = -10f, worldYMax = 20f,
            mapXMin = 142f, mapXMax = 196f, mapYTop = 50.5f, mapYBottom = 122.5f,
        },
        new MapZone
        {
            label = "C",
            worldXMin = 990f, worldXMax = 1160f, worldYMin = -8f, worldYMax = 11f,
            mapXMin = 200f, mapXMax = 272f, mapYTop = 127.5f, mapYBottom = 134f,
        },
    };

    private static MissionMapUI instance;
    private static int closedFrame = -1;
    private bool isOpen;
    private Transform playerTransform;

    public static bool IsOpen => instance != null && instance.isOpen;
    public static bool WasClosedThisFrame => Time.frameCount == closedFrame;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        instance = null;
        closedFrame = -1;
    }

    private void Awake()
    {
        instance = this;
        isOpen = false;
        if (bigMapPanel != null) bigMapPanel.SetActive(false);
        HideMarkers();
    }

    private void OnDestroy()
    {
        if (instance == this) instance = null;
    }

    private void Update()
    {
        if (bigMapPanel == null) return;

        if (GameInput.Map.WasPressedThisFrame() && (isOpen ||
            (!SupplyHud.IsShopOpen && !BagPanelController.IsOpen &&
             !SettingsPanelController.IsAnyOpen && !SettingsPanelController.WasClosedThisFrame)))
            SetBigMapOpen(!isOpen);

        if (isOpen && GameInput.Cancel.WasPressedThisFrame())
        {
            closedFrame = Time.frameCount;
            SetBigMapOpen(false);
        }

        UpdateMapViews();
    }

    private void SetBigMapOpen(bool open)
    {
        isOpen = open;
        if (bigMapPanel != null) bigMapPanel.SetActive(open);
        // 大地图打开时收起右上角小地图，避免同一张地图在背景里重影。
        if (minimapPanel != null) minimapPanel.SetActive(!open);
        if (open) UpdateMapViews();
    }

    private void UpdateMapViews()
    {
        if (playerTransform == null) playerTransform = ResolveLocalPlayer();
        if (playerTransform == null)
        {
            HideMarkers();
            return;
        }

        Vector2 mapPx = WorldToMapPixel(playerTransform.position);

        // 大地图和小地图红点都由同一组 mapPx 归一化到各自的地图矩形里，保证两张图的位置完全一致。
        ApplyMarkerToMapRect(bigMapMarker, mapPx);
        ApplyMarkerToMapRect(minimapMarker, mapPx);
        UpdateMinimapLayer(mapPx);
    }

    private void ApplyMarkerToMapRect(RectTransform marker, Vector2 mapPx)
    {
        if (marker == null) return;
        marker.gameObject.SetActive(true);
        float mapW = Mathf.Max(1f, mapPixelSize.x);
        float mapH = Mathf.Max(1f, mapPixelSize.y);
        Vector2 uv = new Vector2(
            Mathf.Clamp01(mapPx.x / mapW),
            Mathf.Clamp01(1f - mapPx.y / mapH));
        marker.anchorMin = uv;
        marker.anchorMax = uv;
        marker.anchoredPosition = Vector2.zero;
    }

    private void UpdateMinimapLayer(Vector2 mapPx)
    {
        if (minimapViewport == null || minimapMapLayer == null) return;

        Rect viewRect = minimapViewport.rect;
        Rect layerRect = minimapMapLayer.rect;
        float mapW = Mathf.Max(1f, mapPixelSize.x);
        float mapH = Mathf.Max(1f, mapPixelSize.y);
        if (viewRect.width <= 0.001f || viewRect.height <= 0.001f ||
            layerRect.width <= 0.001f || layerRect.height <= 0.001f) return;

        float zoomX = layerRect.width / mapW;
        float zoomY = layerRect.height / mapH;
        float visibleW = viewRect.width / zoomX;
        float visibleH = viewRect.height / zoomY;

        float contentMinX = Mathf.Min(mapContentMin.x, mapContentMax.x);
        float contentMaxX = Mathf.Max(mapContentMin.x, mapContentMax.x);
        float contentMinY = Mathf.Min(mapContentMin.y, mapContentMax.y);
        float contentMaxY = Mathf.Max(mapContentMin.y, mapContentMax.y);
        float centerX = ClampViewCenter(mapPx.x, contentMinX, contentMaxX, visibleW);
        float centerY = ClampViewCenter(mapPx.y, contentMinY, contentMaxY, visibleH);

        // 地图内容层和红点是父子关系：只平移内容层，红点自然跟着地图走。
        minimapMapLayer.anchoredPosition = new Vector2(
            (mapW * 0.5f - centerX) * zoomX,
            (centerY - mapH * 0.5f) * zoomY);
    }

    private void HideMarkers()
    {
        if (bigMapMarker != null) bigMapMarker.gameObject.SetActive(false);
        if (minimapMarker != null) minimapMarker.gameObject.SetActive(false);
    }

    private Vector2 WorldToMapPixel(Vector3 world)
    {
        if (zones == null || zones.Length == 0) return mapPixelSize * 0.5f;

        MapZone best = null;
        float bestDistance = float.MaxValue;
        for (int i = 0; i < zones.Length; i++)
        {
            MapZone zone = zones[i];
            if (zone == null) continue;
            float centerX = (zone.worldXMin + zone.worldXMax) * 0.5f;
            float distance = Mathf.Abs(world.x - centerX);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = zone;
            }
        }

        if (best == null) return mapPixelSize * 0.5f;
        float tx = Mathf.Clamp01(Mathf.InverseLerp(best.worldXMin, best.worldXMax, world.x));
        float ty = Mathf.Clamp01(Mathf.InverseLerp(best.worldYMin, best.worldYMax, world.y));
        return new Vector2(
            Mathf.Lerp(best.mapXMin, best.mapXMax, tx),
            Mathf.Lerp(best.mapYBottom, best.mapYTop, ty));
    }

    private static float ClampViewCenter(float value, float contentMin, float contentMax, float visibleSpan)
    {
        float contentSize = contentMax - contentMin;
        if (visibleSpan >= contentSize) return (contentMin + contentMax) * 0.5f;
        return Mathf.Clamp(value, contentMin + visibleSpan * 0.5f, contentMax - visibleSpan * 0.5f);
    }

    private Transform ResolveLocalPlayer()
    {
        NetworkManager manager = NetworkManager.Singleton;
        if (manager != null && manager.IsListening && manager.LocalClient != null)
        {
            NetworkObject playerObject = manager.LocalClient.PlayerObject;
            if (playerObject != null) return playerObject.transform;
        }

        NetworkPlayer local = FindAnyObjectByType<NetworkPlayer>();
        if (local != null && local.IsOwner) return local.transform;

        PlayerController controller = FindAnyObjectByType<PlayerController>();
        return controller != null ? controller.transform : null;
    }
}