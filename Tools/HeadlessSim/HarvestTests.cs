using System;
using System.Collections.Generic;
using System.Linq;
using RTS.Sim;

namespace RTS.Headless
{
    /// <summary>Harvesters drive over the platform of a refinery one after the other (suite: harvest).</summary>
    public static partial class Program
    {
        static World OreField(out Building r, string side = "ca", bool withRefinery = true)
        {
            var w = Arena();
            foreach (var u in w.UnitsOf(0).ToList()) w.Kill(u, 0);
            foreach (var b in w.BuildingsOf(0).Where(b => b.Def.Role == BuildingRole.Refinery).ToList()) w.Kill(b, 0);
            for (int y = 42; y < 54; y++) for (int x = 54; x < 60; x++) w.Map.Ore[w.Map.Index(x, y)] = MapData.MaxOrePerCell;
            r = withRefinery ? w.SpawnBuilding(side + "_refinery", 0, new Int2(44, 46)) : null;
            Steps(w, 2);
            return w;
        }

        static Unit Loaded(World w, float x, float y, string id = "ca_prospector")
        {
            var t = Put(w, id, 0, x, y); t.Cargo = t.Def.HarvestCapacity; t.CargoValue = t.Cargo;
            return t;
        }

        static void RunHarvest()
        {
            Line("\n## Harvesters and refineries");
            foreach (var f in Catalog.Playable)
            {
                var side = Catalog.Faction(f);
                var w = OreField(out var r, side.Prefix.TrimEnd('_'));
                var t = Put(w, side.HarvesterUnit, 0, 50, 48);
                w.Orders.Harvest(new[] { t.Id }, 0, Vec2.Zero);
                float full = Until(w, 60, () => t.Cargo >= t.Def.HarvestCapacity);
                float on = Until(w, 40, () => t.ServiceStep == ServiceSystem.Inside);
                var at = t.Pos - r.Center; w.GetPlayer(0).Credits = 0; float before = w.GetPlayer(0).Stats.CreditsHarvested, load = t.CargoValue;
                float empty = Until(w, 10, () => t.Cargo <= 0);
                float off = Until(w, 15, () => t.ServiceStep == ServiceSystem.None);
                bool clear = r.DistanceTo(t.Pos) > 0.3f;
                float again = Until(w, 40, () => t.HState == HarvestState.Harvesting);
                Check(full >= 0 && on >= 0 && empty > 2 && off >= 0 && clear && again >= 0 && Math.Abs(at.Y + 1.5f - ServiceSystem.DockLane) < 0.1f && Math.Abs(w.GetPlayer(0).Stats.CreditsHarvested - before - load) < 2,
                    $"{side.HarvesterUnit}: full after {full:0} s, on the platform {on:0.0} s later, empty in {empty:0.0} s, off again in {off:0.0} s, back at the ore after {again:0.0} s");
            }
            // Whatever is built around the refinery, one free side is enough.
            foreach (var free in new[] { "left", "right", "front", "both ends", "back only" })
            {
                var w = OreField(out var r);
                void Block(int x, int y) { if (w.BuildingAtCell(x, y) == null) w.SpawnBuilding("ca_wall", 0, new Int2(x, y)); }
                for (int y = -1; y <= 3; y++) { if (free != "left" && free != "both ends") Block(43, 46 + y); if (free != "right" && free != "both ends") Block(47, 46 + y); }
                if (free != "front") for (int x = 0; x < 3; x++) Block(44 + x, 45);
                Steps(w, 5);
                var t = Loaded(w, 51, 40);
                w.Orders.ReturnCargo(new[] { t.Id }, 0);
                float done = Until(w, 60, () => t.Cargo <= 0), off = done < 0 ? -1 : Until(w, 20, () => t.ServiceStep == ServiceSystem.None && r.DistanceTo(t.Pos) > 0.2f);
                float back = off < 0 ? -1 : Until(w, 60, () => t.HState == HarvestState.Harvesting);
                if (free == "back only") Line($"  note: every side with a ramp walled in: unloaded {done:0.0}");
                else Check(done >= 0 && off >= 0 && back >= 0, $"free side {free}: unloaded after {done:0.0} s, off {off:0.0} s, at the ore {back:0.0} s later");
            }
            {
                var w = OreField(out var r);
                var ts = Enumerable.Range(0, 6).Select(i => Loaded(w, 49 + i % 3 * 1.4f, 41 + i / 3 * 1.6f)).ToList();
                w.Orders.ReturnCargo(ts.Select(t => t.Id), 0);
                int most = 0, onCells = 0; var order = new List<int>(); var came = new List<int>();
                float all = Until(w, 150, () =>
                {
                    int n = ts.Count(t => t.ServiceStep != ServiceSystem.None); most = Math.Max(most, n);
                    onCells = Math.Max(onCells, ts.Count(t => r.Covers((int)t.Pos.X, (int)t.Pos.Y)));
                    foreach (var t in ts) { if (t.UnloadTimer > 0 && t.HState == HarvestState.Docking && !came.Contains(t.Id) && !order.Contains(t.Id)) came.Add(t.Id); if (t.ServiceStep == ServiceSystem.Inside && !order.Contains(t.Id)) order.Add(t.Id); }
                    return order.Count == ts.Count && ts.All(t => t.ServiceStep == ServiceSystem.None);
                });
                Check(all >= 0 && most == 1 && onCells == 1, $"six full harvesters take turns at one refinery ({all:0} s for all of them, never more than {onCells} on it)");
                Check(order.Where(came.Contains).SequenceEqual(came), "and go in the order in which they came" + (order.Where(came.Contains).SequenceEqual(came) ? "" : $": came {string.Join(" ", came)}, went {string.Join(" ", order)}"));
            }
            {
                var w = OreField(out var r);
                var r2 = w.SpawnBuilding("ca_refinery", 0, new Int2(44, 53)); Steps(w, 2);
                var ts = Enumerable.Range(0, 6).Select(i => Loaded(w, 49 + i % 3 * 1.4f, 41 + i / 3 * 1.6f)).ToList();
                w.Orders.ReturnCargo(ts.Select(t => t.Id), 0);
                var a = new HashSet<int>(); var b = new HashSet<int>(); var done = new HashSet<int>();
                float all = Until(w, 120, () =>
                {
                    foreach (var t in ts) { if (t.ServiceStep == ServiceSystem.Inside) { (t.ServiceId == r.Id ? a : b).Add(t.Id); done.Add(t.Id); } }
                    return done.Count == ts.Count && ts.All(t => t.ServiceStep == ServiceSystem.None);
                });
                Check(all >= 0 && a.Count >= 2 && b.Count >= 2, $"with a second refinery {a.Count} unload at one and {b.Count} at the other ({all:0} s for all)");
                foreach (var t in ts) w.Kill(t, 0);
                var far = Loaded(w, 50, 47);
                w.Orders.ReturnCargo(new[] { far.Id }, 0, r2.Id);
                Until(w, 60, () => far.ServiceStep == ServiceSystem.Inside);
                Check(far.ServiceId == r2.Id, "a harvester goes to the refinery the player clicked");
            }
            {
                var w = OreField(out var r);
                var t = Loaded(w, 50, 44); var next = Loaded(w, 51, 42);
                w.Orders.ReturnCargo(new[] { t.Id, next.Id }, 0);
                Until(w, 40, () => t.ServiceStep == ServiceSystem.Inside && t.Cargo < t.Def.HarvestCapacity * 0.6f || next.ServiceStep == ServiceSystem.Inside && next.Cargo < next.Def.HarvestCapacity * 0.6f);
                if (next.ServiceStep == ServiceSystem.Inside) { var k = t; t = next; next = k; }
                w.Orders.Move(new[] { t.Id }, 0, new Vec2(40, 60));
                Check(Until(w, 40, () => Vec2.Distance(t.Pos, new Vec2(40, 60)) < 1.5f) >= 0 && t.Cargo > 0, "a harvester called away in the middle keeps the rest of its load");
                Check(Until(w, 40, () => next.ServiceStep == ServiceSystem.Inside) >= 0, "and the next one has its turn");
                w.Kill(r, 0); Steps(w, 3);
                w.Orders.Move(new[] { next.Id }, 0, new Vec2(40, 40));
                Check(next.Cargo > 0 && Until(w, 40, () => Vec2.Distance(next.Pos, new Vec2(40, 40)) < 1.5f) >= 0, "a harvester whose refinery is destroyed under it can drive on");
            }
            {
                var w = OreField(out var r);
                var t = Loaded(w, 50, 44); var next = Loaded(w, 51, 42);
                w.Orders.ReturnCargo(new[] { t.Id, next.Id }, 0);
                Until(w, 40, () => t.ServiceStep == ServiceSystem.Inside || next.ServiceStep == ServiceSystem.Inside);
                w.Kill(t.ServiceStep == ServiceSystem.Inside ? t : next, 0);
                var left = t.Dead ? next : t;
                Check(Until(w, 40, () => left.Cargo <= 0) >= 0, "a harvester destroyed on the platform does not block it");
            }
            {
                var w = OreField(out var r);
                var ts = Enumerable.Range(0, 3).Select(i => Loaded(w, 49 + i * 1.4f, 42)).ToList();
                w.Orders.ReturnCargo(ts.Select(t => t.Id), 0);
                Until(w, 40, () => ts.Any(t => t.ServiceStep == ServiceSystem.Inside)); Steps(w, 12);
                var data = SaveGame.Restore(SaveGame.Deserialize(SaveGame.Serialize(SaveGame.Capture(w, 0, SkirmishConfig.Default1v1(), AIDifficulty.Normal))));
                Steps(w, 600); Steps(data, 600);
                Check(ts.All(t => { var o = data.GetUnit(t.Id); return o != null && o.Pos == t.Pos && o.Cargo == t.Cargo && o.HState == t.HState; }), "the same after saving with one on the platform and two in line");
            }
        }
    }
}
