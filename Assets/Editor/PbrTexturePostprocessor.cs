using UnityEditor;
using UnityEngine;

namespace BalkanBlock.EditorTools
{
    public sealed class PbrTexturePostprocessor : AssetPostprocessor
    {
        private const string PbrPath = "/Resources/Textures/PBR/";

        private void OnPreprocessTexture()
        {
            string path = assetPath.Replace('\\', '/');
            if (!path.Contains(PbrPath))
            {
                return;
            }

            TextureImporter importer = (TextureImporter)assetImporter;
            bool isNormal = path.Contains("_Normal.");
            bool isLinear = isNormal || path.Contains("_MetallicGloss.");
            importer.textureType = isNormal ? TextureImporterType.NormalMap : TextureImporterType.Default;
            importer.textureShape = TextureImporterShape.Texture2D;
            importer.sRGBTexture = !isLinear;
            importer.alphaIsTransparency = false;
            importer.mipmapEnabled = true;
            importer.isReadable = false;
            importer.textureCompression = TextureImporterCompression.Compressed;
            importer.crunchedCompression = true;
            importer.compressionQuality = 92;
            importer.maxTextureSize = 2048;
            importer.anisoLevel = 4;
        }
    }
}
