using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace RTS.EditorTools
{
    /// <summary>Import settings for the pictures in Resources/UI, and the panel settings the battle screen needs in a build.</summary>
    public class UiImport : AssetPostprocessor
    {
        const string Folder = "Assets/_Project/Resources/UI/", PanelPath = Folder + "Panel.asset";

        void OnPreprocessTexture()
        {
            if (!assetPath.StartsWith(Folder)) return;
            var imp = (TextureImporter)assetImporter;
            bool icon = !Path.GetFileName(assetPath).StartsWith("_");
            imp.textureType = TextureImporterType.Default;
            imp.alphaIsTransparency = true;
            imp.npotScale = TextureImporterNPOTScale.None;
            imp.mipmapEnabled = icon;                       // icons are shown at a fifth of their size
            imp.wrapMode = TextureWrapMode.Clamp;
            imp.textureCompression = TextureImporterCompression.Uncompressed;
        }

        /// <summary>The panel settings pull the shaders and the theme of UI Toolkit into the build, so they have to be an asset.</summary>
        public static void EnsurePanel()
        {
            var theme = AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>(Folder + "Theme.tss");
            if (theme == null) { Debug.LogError("[RTS] The interface theme is missing: " + Folder + "Theme.tss"); return; }
            var panel = AssetDatabase.LoadAssetAtPath<PanelSettings>(PanelPath);
            if (panel == null)
            {
                panel = ScriptableObject.CreateInstance<PanelSettings>();
                panel.themeStyleSheet = theme;
                AssetDatabase.CreateAsset(panel, PanelPath);
                Debug.Log("[RTS] Created " + PanelPath);
            }
            else if (panel.themeStyleSheet != theme) { panel.themeStyleSheet = theme; EditorUtility.SetDirty(panel); }
            AssetDatabase.SaveAssets();
        }
    }
}
