using UnityEngine;

/// <summary>
/// 资源贴图读取工具。界面与场景对象全部在场景/预制体里手动摆好，
/// 这里不再在运行时生成任何背景、NPC 或 Canvas。
/// </summary>
public static class UiAssetSkin
{
    public static Texture2D LoadTexture(string resourcePath)
    {
        Texture2D texture = Resources.Load<Texture2D>(resourcePath);
        if (texture != null) return texture;

        // 防止 PNG 仍按 Sprite 类型导入时拿不到 Texture2D。
        Sprite sprite = Resources.Load<Sprite>(resourcePath);
        return sprite != null ? sprite.texture : null;
    }
}