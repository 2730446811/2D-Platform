/// <summary>设置的存储位置。现在用 JSON 文件，以后可以换云存档或注册表。</summary>
public interface IGameSettingsStore
{
    bool TryLoad(out GameSettings settings);
    bool Save(GameSettings settings);
}
