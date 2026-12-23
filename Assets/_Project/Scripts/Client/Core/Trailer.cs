using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using RTS.Sim;
using UnityEngine;
using UnityEngine.UIElements;

namespace RTS.Client
{
    /// <summary>
    /// Films the shots of the game's trailer: "AuriteFront.exe -trailer &lt;folder&gt; [-trailerFps 60] [-trailerScenes a,b]". Every
    /// shot is staged in a real battle and saved as a row of JPEG pictures in one .mjpeg file, which ffmpeg reads. The game
    /// waits for each picture, so the film is smooth on any PC. Muted, and it never touches saves or settings. The shots
    /// themselves are in TrailerShots.cs.
    /// </summary>
    public partial class Trailer : MonoBehaviour
    {
        string _dir;
        int _fps = 60;
        string[] _scenes;
        GameSession _s;
        World _w;
        StreamWriter _log;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            var args = Environment.GetCommandLineArgs();
            string Arg(string name) { int i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
            var dir = Arg("-trailer");
            if (dir == null) return;
            PhotoTour.Running = true;       // no recordings, no scrolling at the window edge
            var t = new GameObject("Trailer").AddComponent<Trailer>();
            DontDestroyOnLoad(t.gameObject);
            t._dir = dir;
            if (int.TryParse(Arg("-trailerFps"), out int fps)) t._fps = Mathf.Clamp(fps, 5, 120);
            t._scenes = Arg("-trailerScenes")?.Split(',');
        }

        IEnumerator Start()
        {
            Directory.CreateDirectory(_dir);
            _log = new StreamWriter(Path.Combine(_dir, "trailer.log")) { AutoFlush = true };
            Application.runInBackground = true;
            AudioListener.volume = 0f;
            InputState.Pretend = new Vector2(Screen.width, Screen.height) * 0.5f;
            yield return new WaitForSecondsRealtime(3f);
            QualitySettings.vSyncCount = 0; Application.targetFrameRate = -1;
            Time.captureFramerate = _fps; Clock.Filming = true;
            foreach (var scene in Scenes())
            {
                if (_scenes != null && Array.IndexOf(_scenes, scene.Name) < 0) continue;
                UnityEngine.Random.InitState(7);
                yield return Guarded(scene.Name, scene.Play());
            }
            Time.timeScale = 1f; Time.captureFramerate = 0; Clock.Filming = false;
            _log.WriteLine("done"); _log.Dispose();
            Application.Quit();
        }

        /// <summary>Plays a scene to its end. If something in it fails, the next scene is still filmed.</summary>
        IEnumerator Guarded(string name, IEnumerator scene)
        {
            float from = Time.realtimeSinceStartup;
            var stack = new Stack<IEnumerator>();
            stack.Push(scene);
            while (stack.Count > 0)
            {
                object now;
                try
                {
                    var top = stack.Peek();
                    if (!top.MoveNext()) { stack.Pop(); continue; }
                    now = top.Current;
                }
                catch (Exception ex) { _log.WriteLine("FAILED " + name + ": " + ex); Debug.LogError(ex); break; }
                if (now is IEnumerator inner) stack.Push(inner); else yield return now;
            }
            Time.timeScale = 1f;
            _log.WriteLine($"scene {name}: {Time.realtimeSinceStartup - from:F0} s");
        }

        // ------------------------------------------------------------------ the camera
        /// <summary>
        /// Where the camera looks (relative to the subject of the shot, in cells and height), from which side, how steeply down,
        /// from how far, and through what lens.
        /// </summary>
        struct Pose
        {
            public Vec2 At; public float Up, Yaw, Down, Far, Lens;
            public Pose(float yaw, float down, float far, float lens = 34f, float x = 0f, float y = 0f, float up = 0.4f)
            { Yaw = yaw; Down = down; Far = far; Lens = lens; At = new Vec2(x, y); Up = up; }

            public static Pose Mix(Pose a, Pose b, float t) => new Pose
            {
                At = Vec2.Lerp(a.At, b.At, t), Up = Mathf.Lerp(a.Up, b.Up, t), Yaw = Mathf.Lerp(a.Yaw, b.Yaw, t),
                Down = Mathf.Lerp(a.Down, b.Down, t), Far = Mathf.Lerp(a.Far, b.Far, t), Lens = Mathf.Lerp(a.Lens, b.Lens, t)
            };
        }

        void Look(Vec2 subject, Pose p)
        {
            var at = subject + p.At;
            var to = new Vector3(at.X, Conv.Ground(_w.Map, at.X, at.Y) + p.Up, at.Y);
            var rot = Quaternion.Euler(p.Down, p.Yaw, 0f);
            var from = to - rot * Vector3.forward * p.Far;
            // Never under a hill.
            float floor = Conv.Ground(_w.Map, from.x, from.z) + 0.35f;
            if (from.y < floor) { from.y = floor; rot = Quaternion.LookRotation(to - from); }
            _s.Cam.ChaseFar = 170f; _s.Cam.ChaseHaze = 1f / 110f;
            _s.Cam.Chase(to, from, rot, p.Lens);
        }

        /// <summary>Films for some seconds while the camera moves from one pose to the other.</summary>
        IEnumerator Film(string name, float seconds, Vec2 subject, Pose a, Pose b, Func<Vec2> follow = null, float speed = 1f, Action<float> during = null)
        {
            _s.Overlay.Hidden = true; Hud(false);
            Time.timeScale = speed;
            var at = subject; Vec2 Subject() => follow != null ? follow() : subject;
            at = Subject();
            // One frame without a picture, so that the scene is drawn from the new place.
            Look(at, a);
            yield return null;
            yield return Roll(name, seconds, t =>
            {
                at = Subject();
                Look(at, Pose.Mix(a, b, t));
                during?.Invoke(t * seconds);
            });
            Time.timeScale = 1f;
        }

        /// <summary>Saves a picture per frame of the film.</summary>
        IEnumerator Roll(string name, float seconds, Action<float> frame = null)
        {
            int n = Mathf.CeilToInt(seconds * _fps);
            float from = Time.realtimeSinceStartup;
            using (var file = new FileStream(Path.Combine(_dir, name + ".mjpeg"), FileMode.Create))
                for (int i = 0; i < n; i++)
                {
                    frame?.Invoke(i / (float)Mathf.Max(1, n - 1));
                    yield return new WaitForEndOfFrame();
                    var shot = ScreenCapture.CaptureScreenshotAsTexture();
                    var bytes = shot.EncodeToJPG(91);
                    Destroy(shot);
                    file.Write(bytes, 0, bytes.Length);
                    yield return null;
                }
            _log.WriteLine($"{name}: {n} frames in {Time.realtimeSinceStartup - from:F1} s");
        }

        static void Hud(bool on) => UiRoot.Root.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;

        // ------------------------------------------------------------------ the stage
        static SkirmishConfig Setup(string map, FactionId a, FactionId b, int colorA = 0, int colorB = 1)
        {
            var c = new SkirmishConfig { MapId = map };
            c.Settings.StartBase = StartingBase.SmallBase; c.Settings.StartUnits = StartingUnits.MCVOnly; c.Settings.StartingCredits = 25000;
            c.Settings.Fog = RTS.Sim.FogMode.Off; c.Settings.Seed = 77;
            c.Slots.Add(new SlotConfig { Human = true, Faction = a, Team = 0, Color = colorA, Name = "Commander" });
            c.Slots.Add(new SlotConfig { Human = true, Faction = b, Team = 1, Color = colorB, Name = "Enemy" });
            return c;
        }

        /// <summary>Loads a battle in which nobody does anything unless the scene says so.</summary>
        IEnumerator Load(SkirmishConfig c, bool player = false)
        {
            Hud(false); _raised.Clear();
            GameRoot.I.StartSkirmish(c);
            yield return null;
            while (GameRoot.I.Screen != UiScreen.InGame) yield return null;
            _s = GameRoot.I.Session; _w = _s.W;
            if (!player) { _s.Spectator = true; _s.Views.RevealAll = true; _s.Fog.RevealAll = true; _s.FollowAction = false; }
            yield return null;
        }

        /// <summary>Two computers, some minutes into their battle.</summary>
        IEnumerator Grown(string map, FactionId a, FactionId b, int colorA, int colorB, float minutes)
        {
            var c = Setup(map, a, b, colorA, colorB); c.Spectator = true;
            foreach (var slot in c.Slots) { slot.Human = false; slot.Difficulty = AIDifficulty.Hard; }
            yield return Load(c);
            yield return Skip(minutes * 60f);
        }

        /// <summary>Lets the battle go on without showing it.</summary>
        IEnumerator Skip(float seconds)
        {
            int n = Mathf.CeilToInt(seconds * World.TicksPerSecond);
            for (int i = 0; i < n && !_w.GameOver; i++)
            {
                _w.Step(); _w.Events.Clear();
                if (i % 150 == 149) yield return null;
            }
            yield return null;
        }

        IEnumerator Wait(Func<bool> until, float atMost)
        {
            for (float t = 0f; t < atMost && !until(); t += World.Dt) { _w.Step(); if (t < atMost - 2f) _w.Events.Clear(); if (((int)(t * 15f)) % 60 == 59) yield return null; }
            yield return null;
        }

        /// <summary>Lets a few seconds pass with their smoke and fire, but without filming.</summary>
        IEnumerator Settle(float seconds) { for (int i = 0; i < seconds * _fps; i++) yield return null; }

        /// <summary>Takes away what earlier shots left on the stage.</summary>
        IEnumerator Sweep()
        {
            foreach (var u in _w.Units.ToArray()) if (!u.Dead && !u.IsInside) _w.Kill(u, 0);
            foreach (var b in _raised) if (!b.Dead) _w.Kill(b, 0);
            _raised.Clear();
            _w.Projectiles.Clear(); _w.Fires.Clear(); _w.Field.State.Wrecks.Clear(); _w.Powers.Pending.Clear();
            _w.Events.Clear();
            yield return Settle(0.2f);
            _w.Events.Clear();
            yield return Settle(6f);       // until the last smoke is gone
        }

        /// <summary>The most open and even piece of ground of this half width and height.</summary>
        Vec2 Ground(int hw, int hh, bool water = false)
        {
            var best = new Vec2(_w.Map.Width * 0.5f, _w.Map.Height * 0.5f); float most = float.MinValue;
            var mc = water ? MoveClass.Naval : MoveClass.Vehicle;
            for (int y = hh + 4; y < _w.Map.Height - hh - 4; y += 2)
                for (int x = hw + 4; x < _w.Map.Width - hw - 4; x += 2)
                {
                    int level = _w.Map.LevelAt(x, y); float n = 0;
                    for (int j = -hh; j <= hh; j++)
                        for (int i = -hw; i <= hw; i++)
                        {
                            int cx = x + i, cy = y + j;
                            if (_w.Map.PassableStatic(cx, cy, mc) && _w.BuildingAtCell(cx, cy) == null && _w.Map.LevelAt(cx, cy) == level && !(water && _w.Map.PassableStatic(cx, cy, MoveClass.Vehicle))) n++;
                            if (_w.Map.HasOre(cx, cy)) n -= 0.6f;
                        }
                    n -= Vec2.Distance(new Vec2(x, y), new Vec2(_w.Map.Width * 0.5f, _w.Map.Height * 0.5f)) * 0.4f;
                    if (n > most) { most = n; best = new Vec2(x + 0.5f, y + 0.5f); }
                }
            return best;
        }

        Unit Put(string id, int owner, Vec2 at, float facing, float health = 1f, bool hold = false)
        {
            var d = Catalog.Unit(id);
            if (d.Category != UnitCategory.Aircraft)
            {
                var cell = _w.FindFreeCellNear(at, d.Category == UnitCategory.Naval ? MoveClass.Naval : MoveClass.Vehicle, 5);
                if (cell.HasValue && !_w.Map.PassableStatic((int)at.X, (int)at.Y, d.Category == UnitCategory.Naval ? MoveClass.Naval : MoveClass.Vehicle)) at = cell.Value.Center;
            }
            var u = _w.SpawnUnit(id, owner, at, facing);
            u.TurretFacing = facing;
            u.MaxHp *= health; u.Hp = u.MaxHp;
            if (hold) u.Stance = Stance.HoldFire;
            if (u.IsAir) u.AState = AirState.Flying;
            return u;
        }

        /// <summary>
        /// A block of troops. Each row is a list of units separated by spaces; the first row is in front. The block looks along
        /// <paramref name="facing"/> (0 is right on the map, turning left).
        /// </summary>
        List<Unit> Block(int owner, Vec2 front, float facing, float gap, float depth, float health, bool hold, params string[] rows)
        {
            var list = new List<Unit>(); var ahead = Vec2.FromAngle(facing); var side = new Vec2(-ahead.Y, ahead.X);
            for (int r = 0; r < rows.Length; r++)
            {
                var ids = rows[r].Split(' ');
                for (int i = 0; i < ids.Length; i++)
                    if (ids[i] != "-") list.Add(Put(ids[i], owner, front - ahead * (depth * r) + side * ((i - (ids.Length - 1) * 0.5f) * gap), facing, health, hold));
            }
            return list;
        }

        static List<int> Ids(IEnumerable<Unit> us) { var l = new List<int>(); foreach (var u in us) l.Add(u.Id); return l; }
        static Vec2 Middle(List<Unit> us)
        {
            var sum = default(Vec2); int n = 0;
            foreach (var u in us) if (!u.Dead) { sum += u.Pos; n++; }
            return n == 0 ? sum : sum * (1f / n);
        }

        readonly List<Building> _raised = new List<Building>();

        /// <summary>Where a unit is drawn. The battle itself only moves on 15 times a second.</summary>
        Vec2 Seen(Unit u) => _s.Views.Get(u.Id) is EntityView v ? Conv.ToSim(v.Go.transform.position) : u.Pos;

        Vec2 Seen(List<Unit> us)
        {
            var sum = default(Vec2);
            foreach (var u in us) sum += Seen(u);
            return sum / us.Count;
        }

        Building Raise(string id, int owner, Vec2 center)
        {
            var d = Catalog.Building(id);
            var b = _w.SpawnBuilding(id, owner, Int2.Floor(center - new Vec2(d.Width * 0.5f, d.Height * 0.5f)));
            _raised.Add(b);
            return b;
        }

        void Power(int player, SupportPowerKind kind, Vec2 at)
        {
            _w.GetPlayer(player).PowerReady[(int)kind] = true;
            _w.Orders.LaunchPower(player, kind, at);
        }

        Vec2 Base(int player)
        {
            var sum = default(Vec2); int n = 0;
            foreach (var b in _w.BuildingsOf(player)) if (b.Def.Role != BuildingRole.Wall) { sum += b.Center; n++; }
            return n == 0 ? new Vec2(_w.Map.Width * 0.5f, _w.Map.Height * 0.5f) : sum * (1f / n);
        }

        /// <summary>The side from which a base is seen with the middle of the map behind it.</summary>
        float Inward(int player)
        {
            var to = new Vec2(_w.Map.Width * 0.5f, _w.Map.Height * 0.5f) - Base(player);
            return 90f - to.Angle * Mathf.Rad2Deg;
        }

        /// <summary>Where most is being fired right now.</summary>
        Vec2 Fight()
        {
            var best = new Vec2(_w.Map.Width * 0.5f, _w.Map.Height * 0.5f); int most = -1;
            foreach (var a in _w.Units)
            {
                if (a.Dead || a.TargetId == 0) continue;
                int n = 0; foreach (var b in _w.Units) if (!b.Dead && b.TargetId != 0 && Vec2.Distance(a.Pos, b.Pos) < 7f) n++;
                if (n > most) { most = n; best = a.Pos; }
            }
            return best;
        }
    }
}
