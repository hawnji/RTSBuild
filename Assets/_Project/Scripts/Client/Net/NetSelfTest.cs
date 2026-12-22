using System;
using System.Collections;
using System.IO;
using System.Linq;
using RTS.Sim;
using UnityEngine;

namespace RTS.Client
{
    /// <summary>
    /// Developer aid for trying online play with two copies of the game on one PC and nobody at the keyboard:
    ///   AuriteFront.exe -netTest &lt;folder&gt; -netRole host [-netOnline] [-netSeconds 120]
    ///   AuriteFront.exe -netTest &lt;folder&gt; -netRole join [-netOnline -onlineProfile second]
    /// The host writes its join code into the folder, the other copy reads it. Both give simple orders, save screenshots and
    /// write a log with checksums that must agree, play a short second match from the lobby, and quit. Muted.
    /// </summary>
    public class NetSelfTest : MonoBehaviour
    {
        public static bool Running { get; private set; }

        string _dir, _role;
        bool _online;
        float _seconds = 120f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            var args = Environment.GetCommandLineArgs();
            string Arg(string name) { int i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
            if (Arg("-netTest") == null) return;
            Running = true;
            var t = new GameObject("NetSelfTest").AddComponent<NetSelfTest>();
            DontDestroyOnLoad(t.gameObject);
            t._dir = Arg("-netTest"); t._role = Arg("-netRole") ?? "host"; t._online = Array.IndexOf(args, "-netOnline") >= 0;
            if (float.TryParse(Arg("-netSeconds"), out float s)) t._seconds = s;
        }

        void Log(string s) => File.AppendAllText(Path.Combine(_dir, _role + ".log"), DateTime.Now.ToString("HH:mm:ss ") + s + "\n");

        IEnumerator Shot(string name)
        {
            yield return new WaitForEndOfFrame();
            ScreenCapture.CaptureScreenshot(Path.Combine(_dir, _role + "_" + name + ".png"));
            yield return null;
            yield return null;
        }

        IEnumerator Start()
        {
            Directory.CreateDirectory(_dir);
            Application.runInBackground = true;
            AudioListener.volume = 0f;
            Application.logMessageReceived += (text, trace, type) => { if (type == LogType.Error || type == LogType.Exception) Log("ERROR " + text); };
            yield return new WaitForSecondsRealtime(3f);
            string codeFile = Path.Combine(_dir, "code.txt");
            GameRoot.I.Go(UiScreen.Multiplayer);
            yield return Shot("start");
            if (_role == "host")
            {
                GameRoot.I.HostNet(_online ? OnlineLink.Host() : (INetLink)TcpNetLink.Host());
                yield return Wait(40, () => Net == null || Net.JoinCode != null);
                if (Net == null) { Finish("could not host: " + GameRoot.I.NetMessage); yield break; }
                File.WriteAllText(codeFile, Net.JoinCode);
                Log("hosting, code " + Net.JoinCode);
            }
            else
            {
                yield return Wait(60, () => File.Exists(codeFile));
                yield return new WaitForSecondsRealtime(1f);
                string code = File.ReadAllText(codeFile);
                GameRoot.I.OpenNet(_online ? OnlineLink.Join(code) : (INetLink)TcpNetLink.Join(code), null);
                yield return Wait(40, () => Net == null || Net.Phase == NetPhase.Lobby);
                if (Net == null) { Finish("could not join: " + GameRoot.I.NetMessage); yield break; }
                Log("joined");
            }
            for (int round = 1; round <= 2; round++)
            {
                if (_role != "host") { yield return new WaitForSecondsRealtime(1f); var s = Net.Config.Slots[Net.MySeat]; Net.RequestSeat(s.Faction, s.Team, s.Color, s.StartIndex, true); }
                else yield return Wait(60, () => Net == null || Net.NotReady() == null);
                yield return new WaitForSecondsRealtime(2f);
                yield return Shot("lobby" + round);
                if (_role == "host" && Net != null) Net.HostStart(4242 + round);
                yield return Wait(90, () => Net == null || Net.Phase == NetPhase.Playing);
                if (Net == null || Net.Phase != NetPhase.Playing) { Finish("round " + round + " did not start: " + GameRoot.I.NetMessage); yield break; }
                Log("round " + round + " started");
                yield return Battle(round, round == 1 ? _seconds : 20f);
                if (Net == null || Net.Phase == NetPhase.Closed) { Finish("round " + round + " broke off: " + (Net?.CloseReason ?? GameRoot.I.NetMessage)); yield break; }
                if (_role == "host") { yield return new WaitForSecondsRealtime(3f); if (round == 1) Net.HostLobby(); else GameRoot.I.QuitToMenu(); }
                else
                {
                    yield return Wait(30, () => Net == null || Net.Phase != NetPhase.Playing);
                    if (round == 2) { yield return new WaitForSecondsRealtime(1f); yield return Shot("host_left"); }
                }
            }
            Finish("finished");
        }

        static NetGame Net => GameRoot.I.Net;

        static IEnumerator Wait(float seconds, Func<bool> until)
        {
            float end = Time.realtimeSinceStartup + seconds;
            while (Time.realtimeSinceStartup < end && !until()) yield return null;
        }

        void Finish(string result) { Log("RESULT " + result); GameRoot.I.Quit(); }

        IEnumerator Battle(int round, float seconds)
        {
            float start = Time.realtimeSinceStartup, nextOrder = 0; int nextLog = 150, shots = 0, frames = 0; float worst = 0;
            while (Time.realtimeSinceStartup - start < seconds && Net != null && Net.Phase == NetPhase.Playing)
            {
                yield return null;
                frames++; worst = Mathf.Max(worst, Net?.Stalled ?? 0);
                var s = GameRoot.I.Session;
                if (s == null || s.Net == null) continue;
                float t = Time.realtimeSinceStartup - start;
                if (t > nextOrder) { nextOrder = t + 1.5f; Orders(s.W, s.Me); }
                if (s.W.Tick >= nextLog) { if (s.W.Tick == nextLog) Log($"round {round} step {s.W.Tick} checksum {StateHash.Of(s.W):x16} units {s.W.Units.Count}"); nextLog += 150; }
                if (Net != null && Net.IsHost && Net.Waited > 4f)
                {
                    yield return Shot("waiting");
                    Log("went on without " + Net.WaitingFor);
                    Net.HostStopWaiting();
                }
                if (t > (shots + 1) * seconds / 4f && shots < 3) { shots++; yield return Shot("battle" + round + "_" + shots); }
            }
            Log($"round {round}: {frames / Mathf.Max(1f, Time.realtimeSinceStartup - start):F0} frames per second, longest wait {worst:F2} s");
        }

        static void Orders(World w, Player me)
        {
            if (me == null || me.Defeated || w.GameOver) return;
            var mine = w.UnitsOf(me.Id).Where(u => !u.IsInside).ToList();
            w.Orders.Deploy(mine.Where(u => u.Def.Has(UnitAbility.DeployToHQ)).Select(u => u.Id), me.Id);
            var foe = w.Players.Find(p => w.IsEnemy(me.Id, p.Id) && !p.IsNeutral && !p.Defeated);
            if (foe != null) w.Orders.AttackMove(mine.Where(u => u.IsArmed && !u.Moving).Select(u => u.Id), me.Id, foe.StartCell.Center);
            for (int q = 0; q < me.Ready.Length; q++)
            {
                if (me.Ready[q] == null) continue;
                var spot = w.Production.FindPlacement(me.Id, Catalog.Building(me.Ready[q]), me.StartCell.Center, 12, new SimRandom(w.Tick), 1);
                if (spot.HasValue) w.Orders.Place(me.Id, (ProductionQueueType)q, spot.Value, false);
            }
            bool ca = me.Faction == FactionId.Alliance;
            foreach (var id in ca ? new[] { "ca_power", "ca_barracks", "ca_refinery" } : new[] { "id_power", "id_barracks", "id_refinery" })
                if (!w.BuildingsOf(me.Id).Any(b => b.DefId == id) && me.Queues[(int)ProductionQueueType.Structures].Count == 0 && me.Ready[(int)ProductionQueueType.Structures] == null)
                { w.Orders.Enqueue(me.Id, id); break; }
            w.Orders.Enqueue(me.Id, ca ? "ca_rifleman" : "id_levy");
        }
    }
}
