using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace RTS.Sim
{
    /// <summary>
    /// A recorded battle. The simulation always does the same with the same orders, so a recording is only how the battle began
    /// and every order people gave, with the step it was given in. It plays back only in the build that made it.
    /// </summary>
    public class Replay
    {
        const uint Magic = 0x50525452;      // "RTRP"
        const int Format = 1;
        /// <summary>How often a checksum is kept, to notice a playback that takes a different course.</summary>
        public const int CheckEvery = 450;

        public string Build = "", Title = "", SavedAt = "";
        public int LocalPlayer, EndTick;
        public SkirmishConfig Config;       // how the battle was set up
        public byte[] Snapshot;             // for a battle that was continued from a save: the save it began with
        public readonly List<KeyValuePair<int, PlayerCommand>> Orders = new List<KeyValuePair<int, PlayerCommand>>();
        public readonly List<ulong> Checks = new List<ulong>();

        public float Seconds => EndTick * World.Dt;

        /// <summary>Starts recording a battle that has just been built from the config or save.</summary>
        public static Replay Record(World w, SkirmishConfig config, byte[] snapshot, int localPlayer, string build, string title)
        {
            var r = new Replay { Build = build ?? "", Title = title ?? "", Config = SimSerializer.Clone(config), Snapshot = snapshot, LocalPlayer = localPlayer, EndTick = w.Tick };
            w.Recorder = r;
            return r;
        }

        internal void Add(int tick, PlayerCommand c) => Orders.Add(new KeyValuePair<int, PlayerCommand>(tick, c));

        internal void Stepped(World w)
        {
            if (w.GameOver && EndTick > 0 && w.Tick > EndTick + World.TicksPerSecond * 10) return;     // nothing happens after the end
            EndTick = w.Tick;
            if (w.Tick % CheckEvery == 0) Checks.Add(StateHash.Of(w));
        }

        // ------------------------------------------------------------------ Files
        public byte[] Write()
        {
            using (var ms = new MemoryStream())
            {
                var bw = new BinaryWriter(ms);
                bw.Write(Magic); bw.Write(Format); bw.Write(Build); bw.Write(Title); bw.Write(SavedAt); bw.Write(EndTick);
                bw.Flush();
                using (var z = new DeflateStream(ms, CompressionLevel.Optimal, true))
                {
                    var w = new BinaryWriter(z);
                    w.Write(LocalPlayer);
                    w.Write(Snapshot != null);
                    if (Snapshot != null) { w.Write(Snapshot.Length); w.Write(Snapshot); }
                    SimSerializer.Write(w, Config, typeof(SkirmishConfig));
                    w.Write(Orders.Count);
                    foreach (var o in Orders) { w.Write(o.Key); o.Value.Write(w); }
                    w.Write(Checks.Count);
                    foreach (var h in Checks) w.Write(h);
                    w.Flush();
                }
                return ms.ToArray();
            }
        }

        /// <summary>Reads a recording. With headerOnly just what a list shows: build, title, date and length.</summary>
        public static Replay Read(Stream s, bool headerOnly = false)
        {
            var br = new BinaryReader(s);
            if (br.ReadUInt32() != Magic) throw new InvalidDataException("Not a recording.");
            if (br.ReadInt32() != Format) throw new InvalidDataException("This recording is from another version of the game.");
            var r = new Replay { Build = br.ReadString(), Title = br.ReadString(), SavedAt = br.ReadString(), EndTick = br.ReadInt32() };
            if (headerOnly) return r;
            using (var z = new DeflateStream(s, CompressionMode.Decompress, true))
            using (var all = new MemoryStream())
            {
                z.CopyTo(all); all.Position = 0;
                var b = new BinaryReader(all);
                r.LocalPlayer = b.ReadInt32();
                if (b.ReadBoolean()) r.Snapshot = b.ReadBytes(b.ReadInt32());
                r.Config = (SkirmishConfig)SimSerializer.Read(b, typeof(SkirmishConfig));
                for (int n = b.ReadInt32(); n > 0; n--) { int tick = b.ReadInt32(); r.Orders.Add(new KeyValuePair<int, PlayerCommand>(tick, PlayerCommand.Read(b))); }
                for (int n = b.ReadInt32(); n > 0; n--) r.Checks.Add(b.ReadUInt64());
            }
            return r;
        }

        /// <summary>The battle as it was when the recording began.</summary>
        public World CreateWorld() => Snapshot != null ? SaveGame.Restore(SaveGame.Deserialize(Snapshot)) : GameSetup.CreateSkirmish(SimSerializer.Clone(Config));
    }

    /// <summary>Runs a recorded battle again, giving every order in the step it was given in.</summary>
    public class ReplayPlayer
    {
        public readonly Replay Replay;
        public readonly World World;
        int _next, _check;

        /// <summary>The battle went differently from the recording, so what follows is not what happened.</summary>
        public bool Diverged { get; private set; }
        public bool AtEnd => World.Tick >= Replay.EndTick;

        public ReplayPlayer(Replay r) { Replay = r; World = r.CreateWorld(); }

        public void Step()
        {
            while (_next < Replay.Orders.Count && Replay.Orders[_next].Key <= World.Tick) Replay.Orders[_next++].Value.Apply(World);
            World.Step();
            if (World.Tick % Replay.CheckEvery != 0 || _check >= Replay.Checks.Count) return;
            if (Replay.Checks[_check++] != StateHash.Of(World)) Diverged = true;
        }
    }
}
