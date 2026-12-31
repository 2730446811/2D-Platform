using System;

/// <summary>设置唯一入口：Load → 校验 → 当前值；Commit → 校验 → 写盘 → 通知。</summary>
public sealed class GameSettingsService
{
    private readonly IGameSettingsStore store;

    public GameSettings Current { get; private set; }

    public event Action<GameSettings> Changed;

    public GameSettingsService(IGameSettingsStore store)
    {
        if (store == null) throw new ArgumentNullException(nameof(store));
        this.store = store;
        Current = GameSettings.CreateDefault();
    }

    public bool Load()
    {
        GameSettings loaded;
        if (store.TryLoad(out loaded) &&
            loaded != null &&
            loaded.version == GameSettings.CurrentVersion)
        {
            loaded.Sanitize();
            Current = loaded.Clone();
            return true;
        }

        Current = GameSettings.CreateDefault();
        return false;
    }

    /// <summary>提交新设置。写盘失败时仍会应用并通知，由调用方决定是否提示。</summary>
    public bool Commit(GameSettings candidate)
    {
        if (candidate == null) return false;

        GameSettings next = candidate.Clone();
        next.Sanitize();
        Current = next;

        bool saved = store.Save(next.Clone());
        Action<GameSettings> handler = Changed;
        if (handler != null) handler(next.Clone());
        return saved;
    }

    public bool ResetToDefaults()
    {
        return Commit(GameSettings.CreateDefault());
    }
}
