using System.Collections.Generic;
using UnityEngine;

namespace RTS.Client
{
    public enum AudioBus { Music, Sfx, Voice, Ui }

    /// <summary>
    /// Mixer with four buses (music, effects, voice, interface) under a master volume, a pool of positional sources
    /// with priority-based voice stealing, per-sound concurrency limits and crossfading music. Also runs the engine and
    /// ambience loops, unit replies and the announcer; music dips while someone speaks.
    /// Unity's AudioMixer assets cannot be authored from code, so bus gain is applied per source.
    /// </summary>
    public static class AudioManager
    {
        class Voice
        {
            public AudioSource Src;
            public AudioBus Bus;
            public float BaseVolume;
            public int Priority;
            public float StartTime;
            public string Key;
        }

        static GameObject _root;
        static readonly List<Voice> _pool = new List<Voice>();
        static AudioSource _musicA, _musicB;
        static bool _musicOnA = true;
        static float _musicFade = 1f;
        static string _musicTheme;
        static Transform _listener;
        static readonly Dictionary<string, float> _lastPlayed = new Dictionary<string, float>();
        const int PoolSize = 48;

        class Loop { public AudioSource Src; public AudioBus Bus; public float Target, Volume; public Vector3 Pos; public bool Placed; }
        static readonly Dictionary<string, Loop> _loops = new Dictionary<string, Loop>();

        static AudioSource _unitVoice, _announcer;
        static readonly Queue<AudioClip> _announceQueue = new Queue<AudioClip>();
        static readonly Dictionary<string, float> _announced = new Dictionary<string, float>();
        static readonly Dictionary<string, int> _lastLine = new Dictionary<string, int>();
        static float _announceGap, _duck = 1f, _unitVoiceUntil;

        public static void Init()
        {
            if (_root != null) return;
            _root = new GameObject("Audio");
            Object.DontDestroyOnLoad(_root);
            var lgo = new GameObject("Listener");
            lgo.transform.SetParent(_root.transform);
            lgo.AddComponent<AudioListener>();
            _listener = lgo.transform;
            for (int i = 0; i < PoolSize; i++)
            {
                var go = new GameObject("Voice" + i);
                go.transform.SetParent(_root.transform);
                var s = go.AddComponent<AudioSource>();
                s.playOnAwake = false; s.rolloffMode = AudioRolloffMode.Linear; s.minDistance = 6f; s.maxDistance = 45f; s.dopplerLevel = 0;
                _pool.Add(new Voice { Src = s });
            }
            _musicA = MakeMusic("MusicA"); _musicB = MakeMusic("MusicB");
            _unitVoice = MakeMusic("UnitVoice"); _unitVoice.loop = false;
            _announcer = MakeMusic("Announcer"); _announcer.loop = false;
            SoundBank.Load();
        }

        static AudioSource MakeMusic(string n)
        {
            var go = new GameObject(n); go.transform.SetParent(_root.transform);
            var s = go.AddComponent<AudioSource>(); s.loop = true; s.playOnAwake = false; s.spatialBlend = 0; s.priority = 0;
            return s;
        }

        static float BusGain(AudioBus b)
        {
            var s = ClientSettings.Current;
            float g = b == AudioBus.Music ? s.MusicVolume : b == AudioBus.Sfx ? s.SfxVolume : b == AudioBus.Voice ? s.VoiceVolume : s.UiVolume;
            return g * s.MasterVolume;
        }

        public static void ApplyVolumes()
        {
            if (_root == null) return;
            foreach (var v in _pool) if (v.Src.isPlaying) v.Src.volume = v.BaseVolume * BusGain(v.Bus);
            UpdateMusicVolumes();
        }

        /// <summary>Moves the listener to the camera focus so positional audio matches what is on screen.</summary>
        public static void SetListener(Vector3 pos, float zoom)
        {
            if (_listener == null) return;
            _listener.position = pos + Vector3.up * (4f + zoom * 0.6f);
        }

        /// <summary>Plays a 2D (non-positional) sound on the given bus.</summary>
        public static void Play2D(string key, AudioBus bus = AudioBus.Ui, float volume = 1f, float pitch = 1f, int priority = 5)
            => PlayInternal(key, null, bus, volume, pitch, priority);

        /// <summary>Plays a positional sound effect.</summary>
        public static void PlayAt(string key, Vector3 pos, float volume = 1f, float pitch = 1f, int priority = 3)
            => PlayInternal(key, pos, AudioBus.Sfx, volume, pitch, priority);

        static void PlayInternal(string key, Vector3? pos, AudioBus bus, float volume, float pitch, int priority)
        {
            if (_root == null || string.IsNullOrEmpty(key)) return;
            float now = Time.unscaledTime;
            // rate-limit identical sounds (machine-gun spam, mass explosions)
            float minGap = bus == AudioBus.Sfx ? 0.045f : 0.02f;
            if (_lastPlayed.TryGetValue(key, out var last) && now - last < minGap) return;
            if (pos.HasValue && _listener != null)
            {
                float dist = Vector3.Distance(pos.Value, _listener.position);
                if (dist > 55f) return;
            }
            var clip = SoundBank.Sfx(key);
            if (clip == null) return;
            // a sound already playing many times restarts its oldest copy, whose tail is the least missed
            int maxSame = bus == AudioBus.Sfx ? 6 : 2;
            var v = OldestIfFull(key, maxSame) ?? Acquire(priority);
            if (v == null) return;
            if (bus == AudioBus.Sfx) volume *= SfxTrim;
            _lastPlayed[key] = now;
            v.Key = key; v.Bus = bus; v.BaseVolume = volume; v.Priority = priority; v.StartTime = now;
            var s = v.Src;
            s.clip = clip;
            s.pitch = pitch * Random.Range(0.94f, 1.06f);
            s.volume = volume * BusGain(bus);
            if (pos.HasValue) { s.spatialBlend = 0.85f; s.transform.position = pos.Value; }
            else { s.spatialBlend = 0f; s.transform.position = _listener != null ? _listener.position : Vector3.zero; }
            s.Play();
        }

        /// <summary>Headroom: many full-level explosions add up, so each effect plays below full scale.</summary>
        const float SfxTrim = 0.55f;

        static Voice OldestIfFull(string key, int max)
        {
            int n = 0; Voice oldest = null;
            foreach (var v in _pool)
            {
                if (v.Key != key || !v.Src.isPlaying) continue;
                n++;
                if (oldest == null || v.StartTime < oldest.StartTime) oldest = v;
            }
            return n >= max ? oldest : null;
        }

        // ---------------------------------------------------------------- loops
        /// <summary>Keeps a loop running at this volume; call every frame. Loops that are not refreshed fade out.</summary>
        public static void SetLoop(string key, float volume, Vector3? pos = null, AudioBus bus = AudioBus.Sfx)
        {
            if (_root == null) return;
            if (!_loops.TryGetValue(key, out var l))
            {
                if (volume <= 0.01f) return;
                var go = new GameObject("Loop " + key); go.transform.SetParent(_root.transform);
                var s = go.AddComponent<AudioSource>();
                s.loop = true; s.playOnAwake = false; s.dopplerLevel = 0; s.rolloffMode = AudioRolloffMode.Linear; s.minDistance = 8f; s.maxDistance = 45f;
                s.clip = SoundBank.Sfx(key);
                l = new Loop { Src = s, Bus = bus };
                _loops[key] = l;
            }
            l.Target = volume;
            l.Src.spatialBlend = pos.HasValue ? 0.8f : 0f;
            if (pos.HasValue) l.Pos = pos.Value; else if (_listener != null) l.Pos = _listener.position;
        }

        static void UpdateLoops(float dt)
        {
            foreach (var l in _loops.Values)
            {
                l.Volume = Mathf.MoveTowards(l.Volume, l.Target, dt * 0.9f);
                l.Target = 0f;
                if (l.Volume <= 0.001f) { if (l.Src.isPlaying) l.Src.Stop(); l.Placed = false; continue; }
                l.Src.transform.position = l.Placed ? Vector3.Lerp(l.Src.transform.position, l.Pos, 1f - Mathf.Exp(-4f * dt)) : l.Pos;
                l.Placed = true;
                l.Src.volume = l.Volume * BusGain(l.Bus);
                if (!l.Src.isPlaying && l.Src.clip != null) { l.Src.time = Random.value * l.Src.clip.length * 0.9f; l.Src.Play(); }
            }
        }

        // ---------------------------------------------------------------- speech
        /// <summary>A unit answers its commander. style: faction, voice: infantry/vehicle/pilot/naval, kind: select/move/attack.</summary>
        public static bool UnitReply(string style, string voice, string kind)
        {
            if (_root == null) return false;
            // replies do not talk over each other; rapid clicks keep the current line
            if (_unitVoice.isPlaying && Time.unscaledTime < _unitVoiceUntil) return true;
            string set = style + "_" + voice + "_" + kind;
            _lastLine.TryGetValue(set, out int last);
            int i = (last + Random.Range(1, 4)) % 4;
            var clip = SoundBank.Voice(set + "_" + i);
            if (clip == null) return false;
            _lastLine[set] = i;
            _unitVoice.clip = clip;
            _unitVoice.pitch = Random.Range(0.97f, 1.03f);
            _unitVoice.volume = 0.75f * BusGain(AudioBus.Voice);
            _unitVoice.Play();
            _unitVoiceUntil = Time.unscaledTime + Mathf.Min(0.9f, clip.length);
            return true;
        }

        /// <summary>Queues an announcer line. The same line is not repeated within its cooldown.</summary>
        public static void Announce(string style, string line, float cooldown = 4f)
        {
            if (_root == null) return;
            float now = Time.unscaledTime;
            if (_announced.TryGetValue(line, out var t) && now - t < cooldown) return;
            if (_announceQueue.Count >= 3) return;      // old news is worse than no news
            var clip = SoundBank.Voice(style + "_eva_" + line);
            if (clip == null) return;
            _announced[line] = now;
            _announceQueue.Enqueue(clip);
        }

        static void UpdateSpeech(float dt)
        {
            if (!_announcer.isPlaying)
            {
                _announceGap -= dt;
                if (_announceQueue.Count > 0 && _announceGap <= 0)
                {
                    _announcer.clip = _announceQueue.Dequeue();
                    _announcer.volume = 0.9f * BusGain(AudioBus.Voice);
                    _announcer.Play();
                    _announceGap = 0.25f;
                }
            }
            float duck = _announcer.isPlaying ? 0.5f : _unitVoice.isPlaying ? 0.75f : 1f;
            if (Mathf.Abs(duck - _duck) > 0.001f) { _duck = Mathf.MoveTowards(_duck, duck, dt * 2.5f); UpdateMusicVolumes(); }
        }

        static Voice Acquire(int priority)
        {
            Voice best = null;
            foreach (var v in _pool) if (!v.Src.isPlaying) return v;
            // steal the lowest-priority, oldest voice whose priority does not exceed the request
            foreach (var v in _pool)
            {
                if (v.Priority > priority) continue;
                if (best == null || v.Priority < best.Priority || (v.Priority == best.Priority && v.StartTime < best.StartTime)) best = v;
            }
            if (best != null) best.Src.Stop();
            return best;
        }

        // ---------------------------------------------------------------- music
        public static void PlayMusic(string theme)
        {
            if (_root == null || theme == _musicTheme) return;
            _musicTheme = theme;
            var clip = SoundBank.Music(theme);
            var next = _musicOnA ? _musicB : _musicA;
            next.clip = clip; next.volume = 0; next.Play();
            _musicOnA = !_musicOnA;
            _musicFade = 0f;
        }

        public static void StopMusic() { _musicTheme = null; if (_musicA != null) { _musicA.Stop(); _musicB.Stop(); } }

        public static void Update(float dt)
        {
            if (_root == null) return;
            UpdateLoops(dt);
            UpdateSpeech(dt);
            if (_musicFade < 1f) { _musicFade = Mathf.Min(1f, _musicFade + dt / 2.5f); UpdateMusicVolumes(); }
        }

        static void UpdateMusicVolumes()
        {
            if (_musicA == null) return;
            float g = BusGain(AudioBus.Music) * 0.55f * _duck;
            var cur = _musicOnA ? _musicA : _musicB; var old = _musicOnA ? _musicB : _musicA;
            cur.volume = g * _musicFade; old.volume = g * (1 - _musicFade);
            if (_musicFade >= 1f && old.isPlaying) old.Stop();
        }

        public static void StopAllSfx()
        {
            if (_root == null) return;
            foreach (var v in _pool) v.Src.Stop();
            foreach (var l in _loops.Values) { l.Src.Stop(); l.Volume = l.Target = 0f; }
            _announceQueue.Clear(); _announced.Clear();
            _announcer.Stop(); _unitVoice.Stop();
        }
    }
}
