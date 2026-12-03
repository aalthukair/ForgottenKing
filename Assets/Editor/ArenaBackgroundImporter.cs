using UnityEditor;
using UnityEngine;

/// <summary>
/// Ensures the Arena dungeon backdrop imports at its exact crisp 1024x576 resolution
/// without non-power-of-two downscaling or mipmap softening.
/// </summary>
public class ArenaBackgroundImporter : AssetPostprocessor
{
    void OnPreprocessTexture()
    {
        if (!assetPath.EndsWith("Resources/Backgrounds/ArenaBackground.jpg", System.StringComparison.OrdinalIgnoreCase))
            return;

        var importer = (TextureImporter)assetImporter;
        importer.textureType = TextureImporterType.Default;
        importer.npotScale = TextureImporterNPOTScale.None;
        importer.mipmapEnabled = false;
        importer.wrapMode = TextureWrapMode.Clamp;
        importer.filterMode = FilterMode.Bilinear;
        importer.maxTextureSize = 2048;
        importer.textureCompression = TextureImporterCompression.CompressedHQ;
    }
}
