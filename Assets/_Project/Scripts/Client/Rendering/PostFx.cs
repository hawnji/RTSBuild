using RTS.Sim;
using UnityEngine;
#if RTS_URP
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
#endif

namespace RTS.Client
{
    /// <summary>
    /// Bloom, filmic tone mapping, colour grading per map theme and a light vignette, using URP's Volume system.
    /// Compiles to nothing when the Universal Render Pipeline is not installed.
    /// </summary>
    public static class PostFx
    {
#if RTS_URP
        static Volume _volume;
        static Bloom _bloom;
        static ColorAdjustments _grade;
        static WhiteBalance _balance;
        static Vignette _vignette;
#endif

        public static void Apply(Camera cam, MapTheme theme)
        {
#if RTS_URP
            if (cam == null) return;
            bool on = ClientSettings.Current.QualityLevel > 0;
            cam.allowHDR = true;
            var data = cam.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = true;   // tone mapping is always needed: the shaders output HDR values
            data.renderShadows = true;
            data.volumeLayerMask = 1;
            if (_volume == null)
            {
                var go = new GameObject("Post Processing");
                Object.DontDestroyOnLoad(go);
                _volume = go.AddComponent<Volume>();
                _volume.isGlobal = true;
                var p = ScriptableObject.CreateInstance<VolumeProfile>();
                _volume.sharedProfile = p;
                var tone = p.Add<Tonemapping>();
                tone.mode.Override(TonemappingMode.Neutral);
                _bloom = p.Add<Bloom>();
                _bloom.threshold.Override(1.15f);
                _bloom.scatter.Override(0.62f);
                _bloom.tint.Override(new Color(1f, 0.96f, 0.9f));
                _grade = p.Add<ColorAdjustments>();
                _balance = p.Add<WhiteBalance>();
                _vignette = p.Add<Vignette>();
                _vignette.smoothness.Override(0.55f);
            }
            _bloom.intensity.Override(on ? 0.7f : 0f);
            _vignette.intensity.Override(on ? 0.2f : 0f);
            float exposure = 0.12f, contrast = 14f, saturation = 4f, warmth = 6f;
            switch (theme)
            {
                case MapTheme.Desert: exposure = 0.02f; contrast = 12f; saturation = 2f; warmth = 12f; break;
                case MapTheme.Winter: exposure = -0.08f; contrast = 14f; saturation = -2f; warmth = -8f; break;
                case MapTheme.Wasteland: exposure = 0.12f; contrast = 18f; saturation = -8f; warmth = 14f; break;
            }
            _grade.postExposure.Override(exposure);
            _grade.contrast.Override(contrast);
            _grade.saturation.Override(saturation);
            _balance.temperature.Override(warmth);
#endif
        }
    }
}
