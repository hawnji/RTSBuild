using System;
using System.Collections;
using System.IO;
using RTS.Sim;
using UnityEngine;

namespace RTS.Client
{
    /// <summary>
    /// Developer aid: "AuriteFront.exe -photoTour &lt;folder&gt; [-tourMaps a,b]" plays computer-only battles, saves a set of
    /// screenshots from each (bases, fighting, close-ups, overview) with a frame-rate log, and quits. Muted, and it never
    /// touches saves or settings.
    /// </summary>
    public class PhotoTour : MonoBehaviour
    {
        /// <summary>True while a tour drives the camera, so a mouse at the window edge must not scroll it.</summary>
        public static bool Running { get; private set; }

        string _dir;
        string[] _maps = { "twin_rivers", "dust_basin", "frostbite_pass", "iron_strait" };

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            var args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, "-photoTour");
            if (i < 0 || i + 1 >= args.Length) return;
            Running = true;
            var t = new GameObject("PhotoTour").AddComponent<PhotoTour>();
            DontDestroyOnLoad(t.gameObject);
            t._dir = args[i + 1];
            int m = Array.IndexOf(args, "-tourMaps");
            if (m >= 0 && m + 1 < args.Length) t._maps = args[m + 1].Split(',');
        }

        IEnumerator Start()
        {
            Directory.CreateDirectory(_dir);
            Application.runInBackground = true;
            AudioListener.volume = 0f;
            yield return new WaitForSecondsRealtime(3f);
            yield return Shot("menu");
            GameRoot.I.OpenSkirmish(false);
            yield return new WaitForSecondsRealtime(1f);
            yield return Shot("menu_skirmish");
            GameRoot.I.OpenSkirmish(true);
            GameRoot.I.SkirmishPreset(4, true);
            yield return new WaitForSecondsRealtime(1f);
            yield return Shot("menu_watch_ai");
            foreach (var map in _maps) yield return Tour(map);
            Application.Quit();
        }

        IEnumerator Shot(string name)
        {
            yield return new WaitForEndOfFrame();
            ScreenCapture.CaptureScreenshot(Path.Combine(_dir, name + ".png"));
            yield return null;
            yield return null;
        }

        IEnumerator Tour(string map)
        {
            var c = new SkirmishConfig { MapId = map, Spectator = true };
            c.Settings.StartBase = StartingBase.SmallBase; c.Settings.StartUnits = StartingUnits.Heavy; c.Settings.StartingCredits = 25000;
            c.Settings.Seed = 77; c.Settings.Fog = RTS.Sim.FogMode.Off;
            c.Slots.Add(new SlotConfig { Human = false, Faction = FactionId.Alliance, Team = 0, Color = 0, Difficulty = AIDifficulty.Hard, Name = "Alliance AI" });
            c.Slots.Add(new SlotConfig { Human = false, Faction = FactionId.Dominion, Team = 1, Color = 1, Difficulty = AIDifficulty.Hard, Name = "Dominion AI" });
            GameRoot.I.StartSkirmish(c);
            while (GameRoot.I.Screen != UiScreen.InGame) yield return null;
            var s = GameRoot.I.Session;
            yield return View(s, BaseOf(s, 0), 9f, map + "_0_start");
            s.Speed = 7f;
            float until = Time.realtimeSinceStartup + 60f;
            while (s.W.Time < 210f && !s.W.GameOver && Time.realtimeSinceStartup < until) yield return null;
            s.Speed = 1f;
            yield return View(s, BaseOf(s, 0), 12f, map + "_1_alliance");
            yield return View(s, BaseOf(s, 1), 12f, map + "_2_dominion");
            // wait for a fight, then stay on it
            for (int n = 0; n < 3; n++)
            {
                until = Time.realtimeSinceStartup + 25f;
                s.Speed = 4f;
                while (s.W.Projectiles.Count < 3 && Time.realtimeSinceStartup < until) yield return null;
                s.Speed = 1f;
                if (s.W.Projectiles.Count > 0) s.Cam.LookAt(s.W.Projectiles[0].Pos);
                yield return View(s, null, n == 0 ? 11f : n == 1 ? 7f : 9f, map + "_3_fight" + n);
                yield return new WaitForSecondsRealtime(2f);
                yield return Shot(map + "_3_fight" + n + "b");
            }
            foreach (var u in s.W.Units)
                if (u.Def.Category == UnitCategory.Vehicle && !u.Def.Has(UnitAbility.Harvester)) { yield return View(s, u.Pos, 5f, map + "_4_close"); break; }
            yield return View(s, new Vec2(s.W.Map.Width * 0.5f, s.W.Map.Height * 0.5f), 24f, map + "_5_wide");
            int f0 = Time.frameCount; float t0 = Time.realtimeSinceStartup;
            yield return new WaitForSecondsRealtime(4f);
            float fps = (Time.frameCount - f0) / (Time.realtimeSinceStartup - t0);
            File.AppendAllText(Path.Combine(_dir, "fps.txt"), $"{map}: {fps:0} fps, {s.W.Units.Count} units, {UnityEngine.Screen.width}x{UnityEngine.Screen.height}, {SystemInfo.graphicsDeviceName}\n");
        }

        IEnumerator View(GameSession s, Vec2? at, float zoom, string name)
        {
            if (at.HasValue) s.Cam.LookAt(at.Value);
            s.Cam.TargetZoom = s.Cam.Zoom = zoom;
            yield return new WaitForSecondsRealtime(1.2f);
            yield return Shot(name);
        }

        static Vec2 BaseOf(GameSession s, int player)
        {
            foreach (var b in s.W.BuildingsOf(player)) return b.Center;
            foreach (var u in s.W.UnitsOf(player)) return u.Pos;
            return new Vec2(s.W.Map.Width * 0.5f, s.W.Map.Height * 0.5f);
        }
    }
}
