using UnityEditor;
using UnityEngine;

namespace RTS.EditorTools
{
    /// <summary>Import settings for Resources/Audio: music streams from disk, short effects and speech stay in memory.</summary>
    public class AudioImport : AssetPostprocessor
    {
        void OnPreprocessAudio()
        {
            if (!assetPath.StartsWith("Assets/_Project/Resources/Audio/")) return;
            var imp = (AudioImporter)assetImporter;
            bool music = assetPath.Contains("/Music/");
            var s = imp.defaultSampleSettings;
            s.compressionFormat = AudioCompressionFormat.Vorbis;
            s.quality = music ? 0.6f : 0.75f;
            s.loadType = music ? AudioClipLoadType.Streaming : AudioClipLoadType.DecompressOnLoad;
            imp.defaultSampleSettings = s;
            imp.forceToMono = !music;
        }
    }
}
