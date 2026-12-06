#if UNITY_EDITOR
using System.IO;
using UnityEditor;
using UnityEngine;

namespace VRCSnow.Editor
{
    /// <summary>
    /// Automatically configures linear normal-packed, normal-map, and 3D volume texture
    /// import settings for VRCSnowSystem assets so zero manual Import Settings tweaks are needed.
    /// </summary>
    public class VRCSnowTexturePostprocessor : AssetPostprocessor
    {
        public override uint GetVersion() => 2;

        private void OnPreprocessTexture()
        {
            if (string.IsNullOrEmpty(assetPath)) return;
            TextureImporter importer = assetImporter as TextureImporter;
            if (importer == null) return;

            // Strict mathematical lookup tables MUST stay uncompressed linear to avoid breaking raymarch blue-noise & Chermain glints!
            if (assetPath.EndsWith("T_VRCSnow_BlueNoise64.png"))
            {
                importer.textureType = TextureImporterType.Default;
                importer.sRGBTexture = false;
                importer.alphaSource = TextureImporterAlphaSource.FromInput;
                importer.alphaIsTransparency = false;
                importer.mipmapEnabled = false;
                importer.wrapMode = TextureWrapMode.Repeat;
                importer.filterMode = FilterMode.Point;
                importer.maxTextureSize = 64;
                importer.textureCompression = TextureImporterCompression.Uncompressed;
                return;
            }
            if (assetPath.EndsWith("T_VRCSnow_GlintDict.png"))
            {
                importer.textureType = TextureImporterType.Default;
                importer.sRGBTexture = false;
                importer.alphaSource = TextureImporterAlphaSource.FromInput;
                importer.alphaIsTransparency = false;
                importer.mipmapEnabled = false;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.filterMode = FilterMode.Bilinear;
                importer.maxTextureSize = 512;
                importer.textureCompression = TextureImporterCompression.Uncompressed;
                return;
            }

            // For regular art/mask/normal textures, apply smart defaults ONLY on first import so user custom texture sizes are preserved!
            if (!importer.importSettingsMissing) return;

            if (assetPath.EndsWith("T_VRCSnow_FlakeAtlas.png") ||
                assetPath.EndsWith("T_VRCSnow_BokehAtlas.png"))
            {
                importer.textureType = TextureImporterType.Default;
                importer.sRGBTexture = false;
                importer.alphaSource = TextureImporterAlphaSource.FromInput;
                importer.alphaIsTransparency = true;
                importer.mipmapEnabled = true;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.filterMode = FilterMode.Trilinear;
                importer.maxTextureSize = 1024;
                importer.textureCompression = TextureImporterCompression.CompressedHQ;
            }
            else if (assetPath.EndsWith("T_VRCSnow_WindowIce_Masks.png"))
            {
                // 2048px ultra-crisp seamless architectural crystal window-ice masks (Linear RGBA, Repeat, HQ)
                importer.textureType = TextureImporterType.Default;
                importer.sRGBTexture = false;
                importer.alphaSource = TextureImporterAlphaSource.FromInput;
                importer.alphaIsTransparency = false;
                importer.mipmapEnabled = true;
                importer.wrapMode = TextureWrapMode.Repeat;
                importer.filterMode = FilterMode.Trilinear;
                importer.anisoLevel = 8;
                importer.maxTextureSize = 2048;
                importer.textureCompression = TextureImporterCompression.CompressedHQ;
            }
            else if (assetPath.EndsWith("T_VRCSnow_SurfaceMasks.png") ||
                     assetPath.EndsWith("T_VRCSnow_DriftCloud.png") ||
                     assetPath.EndsWith("T_VRCSnow_GroundIce_Masks.png"))
            {
                importer.textureType = TextureImporterType.Default;
                importer.sRGBTexture = false;
                importer.alphaSource = TextureImporterAlphaSource.FromInput;
                importer.alphaIsTransparency = false;
                importer.mipmapEnabled = true;
                importer.wrapMode = TextureWrapMode.Repeat;
                importer.filterMode = FilterMode.Trilinear;
                importer.anisoLevel = 8;
                importer.maxTextureSize = 1024;
                importer.textureCompression = TextureImporterCompression.CompressedHQ;
            }
            else if (assetPath.EndsWith("T_VRCSnow_SurfaceNormal.png") ||
                     assetPath.EndsWith("T_VRCSnow_GroundIce_N.png") ||
                     assetPath.EndsWith("T_VRCSnow_WindowIce_N.png") ||
                     assetPath.EndsWith("T_VRCSnow_PowderMicroN.png") ||
                     (assetPath.Contains("VRCSnowSystem/Presets/PolyHavenCC0/Textures/") && assetPath.EndsWith("_N.jpg")))
            {
                importer.textureType = TextureImporterType.NormalMap;
                importer.sRGBTexture = false;
                importer.mipmapEnabled = true;
                importer.wrapMode = TextureWrapMode.Repeat;
                importer.filterMode = FilterMode.Trilinear;
                importer.anisoLevel = 8;
                importer.maxTextureSize = 2048;
                importer.textureCompression = TextureImporterCompression.CompressedHQ;
            }
        }

        private void OnPreprocessModel()
        {
            if (string.IsNullOrEmpty(assetPath)) return;
            if (!assetPath.Contains("VRCSnowSystem/Models/SM_VRCSnow_")) return;

            ModelImporter mi = assetImporter as ModelImporter;
            if (mi == null) return;
            mi.globalScale = 1f;
            mi.importBlendShapes = false;
            mi.importVisibility = false;
            mi.importCameras = false;
            mi.importLights = false;
            mi.importAnimation = false;
            mi.materialImportMode = ModelImporterMaterialImportMode.None;
            mi.importNormals = ModelImporterNormals.Calculate;
            mi.normalSmoothingAngle = 80f;
            mi.importTangents = ModelImporterTangents.CalculateMikk;
        }

        private static void OnPostprocessAllAssets(
            string[] importedAssets,
            string[] deletedAssets,
            string[] movedAssets,
            string[] movedFromAssetPaths)
        {
            const string bytesRelPath = "Assets/VRCSnowSystem/Textures/T_VRCSnow_VolumetricFog3D.bytes";
            const string volAssetPath = "Assets/VRCSnowSystem/Textures/T_VRCSnow_VolumeNoise3D.asset";

            bool needsBuildVol = false;
            for (int i = 0; i < importedAssets.Length; i++)
            {
                if (importedAssets[i] == bytesRelPath)
                {
                    needsBuildVol = true;
                    break;
                }
            }

            if (needsBuildVol && File.Exists(bytesRelPath))
            {
                RebuildVolumeTexture3DFromBytes(bytesRelPath, volAssetPath);
            }
        }

        public static Texture3D RebuildVolumeTexture3DFromBytes(string bytesRelPath, string volAssetPath)
        {
            if (!File.Exists(bytesRelPath)) return AssetDatabase.LoadAssetAtPath<Texture3D>(volAssetPath);

            byte[] raw = File.ReadAllBytes(bytesRelPath);
            const int dim = 64;
            int expected = dim * dim * dim * 4;
            if (raw.Length != expected)
            {
                Debug.LogWarning("[VRCSnow] Unexpected 3D volume byte size: " + raw.Length + " (expected " + expected + ")");
                return AssetDatabase.LoadAssetAtPath<Texture3D>(volAssetPath);
            }

            Texture3D tex = AssetDatabase.LoadAssetAtPath<Texture3D>(volAssetPath);
            bool isNew = (tex == null);
            if (isNew)
            {
                tex = new Texture3D(dim, dim, dim, TextureFormat.RGBA32, false);
                tex.name = "T_VRCSnow_VolumeNoise3D";
            }

            tex.wrapMode = TextureWrapMode.Repeat;
            tex.filterMode = FilterMode.Bilinear;
            tex.SetPixelData(raw, 0);
            tex.Apply(false, false);

            if (isNew)
            {
                AssetDatabase.CreateAsset(tex, volAssetPath);
            }
            else
            {
                EditorUtility.SetDirty(tex);
            }

            return tex;
        }
    }
}
#endif
