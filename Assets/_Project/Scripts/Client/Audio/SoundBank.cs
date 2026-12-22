using System.Collections.Generic;
using UnityEngine;

namespace RTS.Client
{
    /// <summary>
    /// Finds audio clips by key. Recorded files live in Resources/Audio (made by Tools/AudioGen): effects are named
    /// key_0, key_1… and one is picked at random without repeating the last. Keys with no file fall back to
    /// SynthLibrary, so the game still has sound without the files.
    /// </summary>
    public static class SoundBank
    {
        static readonly Dictionary<string, List<AudioClip>> _sfx = new Dictionary<string, List<AudioClip>>();
        static readonly Dictionary<string, AudioClip> _voice = new Dictionary<string, AudioClip>();
        static readonly Dictionary<string, AudioClip> _music = new Dictionary<string, AudioClip>();
        static readonly Dictionary<string, int> _last = new Dictionary<string, int>();
        static bool _loaded;

        public static void Load()
        {
            if (_loaded) return;
            _loaded = true;
            foreach (var c in Resources.LoadAll<AudioClip>("Audio/Sfx"))
            {
                int cut = c.name.LastIndexOf('_');
                if (cut <= 0) continue;
                string key = c.name.Substring(0, cut);
                if (!_sfx.TryGetValue(key, out var list)) _sfx[key] = list = new List<AudioClip>();
                list.Add(c);
            }
            foreach (var c in Resources.LoadAll<AudioClip>("Audio/Voice")) _voice[c.name] = c;
            if (_sfx.Count == 0) Debug.LogWarning("No audio files found under Resources/Audio; using synthesized sounds.");
        }

        public static AudioClip Sfx(string key)
        {
            Load();
            if (!_sfx.TryGetValue(key, out var list)) return SynthLibrary.Get(key);
            if (list.Count == 1) return list[0];
            _last.TryGetValue(key, out int last);
            int i = (last + Random.Range(1, list.Count)) % list.Count;
            _last[key] = i;
            return list[i];
        }

        public static AudioClip Voice(string name)
        {
            Load();
            return _voice.TryGetValue(name, out var c) ? c : null;
        }

        public static AudioClip Music(string theme)
        {
            if (_music.TryGetValue(theme, out var c) && c != null) return c;
            c = Resources.Load<AudioClip>("Audio/Music/" + theme);
            if (c == null) c = SynthLibrary.Music(theme);
            _music[theme] = c;
            return c;
        }
    }
}
