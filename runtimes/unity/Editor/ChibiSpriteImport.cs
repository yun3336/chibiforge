#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

/// <summary>Import atlas as a readable texture; loose sprites stay 1px = 1 unit.</summary>
public class ChibiSpriteImport : AssetPostprocessor
{
    void OnPreprocessTexture()
    {
        var p = assetPath.Replace('\\', '/');
        var isNormalAtlas = System.Text.RegularExpressions.Regex.IsMatch(p, "/Chibi/character(_[0-9]+)?_n\\.png$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        var isAtlas = System.Text.RegularExpressions.Regex.IsMatch(p, "/Chibi/character(_[0-9]+)?\\.png$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        var isLoose = p.IndexOf("/Chibi/sprites/", System.StringComparison.OrdinalIgnoreCase) >= 0;
        if (!isAtlas && !isLoose && !isNormalAtlas) return;
        var imp = (TextureImporter)assetImporter;
        imp.mipmapEnabled = false;
        imp.filterMode = FilterMode.Bilinear;
        if (isNormalAtlas)
        {
            imp.textureType = TextureImporterType.NormalMap;
            imp.npotScale = TextureImporterNPOTScale.None;
            imp.maxTextureSize = 8192;
            imp.sRGBTexture = false;
            return;
        }
        imp.alphaIsTransparency = true;
        if (isAtlas)
        {
            imp.textureType = TextureImporterType.Default;
            imp.npotScale = TextureImporterNPOTScale.None;
            imp.maxTextureSize = 8192;
            imp.isReadable = true;
            return;
        }
        imp.textureType = TextureImporterType.Sprite;
        imp.spriteImportMode = SpriteImportMode.Single;
        imp.spritePixelsPerUnit = 1f;
        var set = new TextureImporterSettings();
        imp.ReadTextureSettings(set);
        set.spriteAlignment = (int)SpriteAlignment.Center;
        imp.SetTextureSettings(set);
    }
}
#endif
