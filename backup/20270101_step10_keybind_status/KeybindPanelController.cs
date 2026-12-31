using System;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// 按键设置面板控制器：挂在 SettingsPanel 预制体的 SettingsWindow 上（随设置面板常驻），
/// 管理整块“按键设置”面板的显隐、21 行真实 UGUI 对象的刷新、点击改键、恢复默认键位。
/// 组件本体在设置面板激活时启用、隐藏时禁用，所以关闭设置面板会自动取消正在等待的改键。
/// </summary>
public sealed class KeybindPanelController : MonoBehaviour
{
    public static bool IsAnyOpen { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        IsAnyOpen = false;
    }

    [Header("面板与底部按钮（都在 SettingsPanel 预制体里）")]
    [SerializeField] private GameObject panelRoot;
    [SerializeField] private Button closeButton;
    [SerializeField] private Button resetButton;
    [SerializeField] private TMP_Text statusText;

    [Header("21 行按键（真实 UGUI 对象，按 targetIndex 对应 GameInput.RebindTargets）")]
    [SerializeField] private KeybindRowUI[] rows;

    [Header("文案配置")]
    [Tooltip("改键面板所有玩家可见说明与动作名的唯一入口：Project 窗口打开 Assets/Resources/Config/GameTextConfig.asset 修改")]
    [SerializeField] private GameTextConfig textConfig;

    private const string DefaultTextConfigResourcePath = "Config/GameTextConfig";

    private GameTextConfig TextConfig
    {
        get
        {
            if (textConfig == null)
                textConfig = Resources.Load<GameTextConfig>(DefaultTextConfigResourcePath);
            return HotUpdateRuntime.ResolveTextConfig(textConfig);
        }
    }

    private bool initialized;
    private bool listening;
    private KeybindRowUI listeningRow;
    private float suppressEscUntil;
    private bool closing;

    public bool IsOpen => panelRoot != null && panelRoot.activeSelf;

    private void Awake()
    {
        EnsureInitialized();
        if (TextConfig == null)
            Debug.LogWarning("[KeybindPanel] 未找到 Assets/Resources/Config/GameTextConfig.asset，改键面板提示将不会显示。", this);
        if (panelRoot != null) panelRoot.SetActive(false);
        IsAnyOpen = false;
    }

    private void OnDisable()
    {
        CancelListeningSilently();
        IsAnyOpen = false;
    }

    private void EnsureInitialized()
    {
        if (initialized) return;
        initialized = true;

        if (panelRoot == null)
        {
            Debug.LogError("[KeybindPanel] 请把按键设置面板根对象拖到 Panel Root 字段。", this);
            return;
        }

        if (rows == null || rows.Length == 0)
            rows = panelRoot.GetComponentsInChildren<KeybindRowUI>(true);

        Array.Sort(rows, (a, b) =>
        {
            int ia = a != null ? a.TargetIndex : int.MaxValue;
            int ib = b != null ? b.TargetIndex : int.MaxValue;
            return ia.CompareTo(ib);
        });

        for (int i = 0; i < rows.Length; i++)
        {
            if (rows[i] != null)
                rows[i].Bind(this);
        }

        if (closeButton != null)
            closeButton.onClick.AddListener(Close);
        if (resetButton != null)
            resetButton.onClick.AddListener(ResetDefaults);

        RefreshAll();
    }

    /// <summary>设置面板里“按键设置”按钮的 OnClick 调用这里。</summary>
    public void Open()
    {
        EnsureInitialized();
        if (panelRoot == null) return;
        if (listening)
            CancelListeningSilently();

        panelRoot.SetActive(true);
        IsAnyOpen = true;
        suppressEscUntil = Time.unscaledTime + 0.12f;
        RefreshAll();
        SetRowsInteractable(true);
        SetStatus(TextConfig?.keybindOpenHint);
    }

    /// <summary>面板里的“返回”按钮和 ESC 键调用这里。</summary>
    public void Close()
    {
        if (closing) return;
        closing = true;

        CancelListeningSilently();
        IsAnyOpen = false;
        if (panelRoot != null) panelRoot.SetActive(false);

        closing = false;
    }

    /// <summary>给设置面板总控制器用：关闭整个设置面板时顺带收起按键页，不依赖事件顺序。</summary>
    public void CloseSilently()
    {
        CancelListeningSilently();
        IsAnyOpen = false;
        if (panelRoot != null && panelRoot.activeSelf)
            panelRoot.SetActive(false);
    }

    private void CancelListeningSilently()
    {
        bool wasListening = listening;
        listening = false;
        KeybindRowUI row = listeningRow;
        listeningRow = null;

        if (GameInput.IsRebinding)
            GameInput.CancelRebind();

        if (wasListening && row != null)
            row.ClearListeningVisual();
    }

    private void Update()
    {
        if (!IsOpen) return;
        if (GameInput.IsRebinding || listening) return;
        if (Time.unscaledTime < suppressEscUntil) return;

        bool escapePressed = Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame;
        bool gamepadCancel = Gamepad.current != null && Gamepad.current.buttonEast.wasPressedThisFrame;
        if (escapePressed || gamepadCancel)
            Close();
    }

    public void BeginRebindForRow(KeybindRowUI row)
    {
        if (row == null || listening) return;
        EnsureInitialized();

        int index = row.TargetIndex;
        GameTextConfig cfg = TextConfig;
        if (index < 0 || index >= GameInput.RebindTargets.Count)
        {
            Debug.LogWarning($"[KeybindPanel] 行 {row.name} 的 Target Index={index} 超出可改键清单长度。", row);
            SetStatus(cfg?.keybindInvalidRowText);
            return;
        }

        GameInput.RebindTarget target = GameInput.RebindTargets[index];
        listening = true;
        listeningRow = row;
        suppressEscUntil = 0f;

        SetRowsInteractable(false);
        row.ShowListening(cfg?.keybindListeningText);
        SetStatus(FormatText(cfg?.keybindWaitingFormat, target.label));

        GameInput.StartRebind(target.action, target.bindingIndex, success => HandleRebindFinished(row, success));
    }

    private void HandleRebindFinished(KeybindRowUI row, bool success)
    {
        // 面板被关闭/切换时已经主动取消了监听，这里不要再改状态文字或按钮。
        if (!listening || listeningRow != row)
        {
            if (row != null) row.ClearListeningVisual();
            return;
        }

        listening = false;
        listeningRow = null;
        row.ClearListeningVisual();
        // 按 ESC 取消时同帧会收到 System 的取消事件，等一小会儿再允许 ESC 关面板。
        suppressEscUntil = Time.unscaledTime + 0.2f;
        RefreshAll();
        SetRowsInteractable(true);

        GameTextConfig cfg = TextConfig;
        if (success && row.TargetIndex >= 0 && row.TargetIndex < GameInput.RebindTargets.Count)
        {
            GameInput.RebindTarget updated = GameInput.RebindTargets[row.TargetIndex];
            SetStatus(FormatText(cfg?.keybindBoundFormat, updated.label, updated.CurrentKey));
        }
        else
        {
            SetStatus(cfg?.keybindCancelledText);
        }
    }

    private void ResetDefaults()
    {
        if (listening) return;
        EnsureInitialized();
        GameInput.ResetOverrides();
        RefreshAll();
        SetRowsInteractable(true);
        SetStatus(TextConfig?.keybindDefaultsRestoredText);
    }

    private void RefreshAll()
    {
        if (rows == null) return;

        int targetCount = GameInput.RebindTargets.Count;
        for (int i = 0; i < rows.Length; i++)
        {
            KeybindRowUI row = rows[i];
            if (row == null) continue;

            int index = row.TargetIndex;
            bool valid = index >= 0 && index < targetCount;
            if (row.gameObject.activeSelf != valid)
                row.gameObject.SetActive(valid);
            if (!valid) continue;

            GameInput.RebindTarget target = GameInput.RebindTargets[index];
            row.Refresh(target.label, target.CurrentKey);
        }
    }

    private void SetRowsInteractable(bool value)
    {
        if (rows == null) return;
        for (int i = 0; i < rows.Length; i++)
        {
            if (rows[i] != null)
                rows[i].SetInteractable(value);
        }
    }

    private static string FormatText(string format, params object[] args)
    {
        if (string.IsNullOrEmpty(format)) return string.Empty;
        try
        {
            return string.Format(format, args);
        }
        catch (FormatException)
        {
            Debug.LogWarning("[KeybindPanel] GameTextConfig 文案占位符格式有误：" + format);
            return format;
        }
    }

    private void SetStatus(string message)
    {
        if (statusText != null)
            statusText.text = message ?? string.Empty;
    }
}
