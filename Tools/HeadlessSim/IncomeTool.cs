using System;
using System.Linq;
using RTS.Sim;

namespace RTS.Headless
{
    /// <summary>What harvesters earn in ten minutes, by number of harvesters and refineries (tool: income).</summary>
    public static partial class Program
    {
        static void RunIncome()
        {
            Line("\n## Income in ten minutes");
            foreach (int distance in new[] { 6, 12 })
                foreach (int refineries in new[] { 1, 2, 3 })
                {
                    string line = $"  ore {distance,2} cells away, {refineries} refineries:";
                    foreach (int trucks in new[] { 1, 2, 3, 4, 6, 8 })
                    {
                        var w = Arena();
                        for (int y = 0; y < w.Map.Height; y++) for (int x = 0; x < w.Map.Width; x++) w.Map.Ore[w.Map.Index(x, y)] = 0;
                        for (int y = 40; y < 56; y++) for (int x = 44 + distance; x < 50 + distance; x++) w.Map.Ore[w.Map.Index(x, y)] = MapData.MaxOrePerCell;
                        foreach (var u in w.UnitsOf(0).ToList()) w.Kill(u, 0);
                        foreach (var b in w.BuildingsOf(0).Where(b => b.Def.Role == BuildingRole.Refinery).ToList()) w.Kill(b, 0);
                        for (int i = 0; i < refineries; i++) w.SpawnBuilding("ca_refinery", 0, new Int2(40, 46 + (i == 1 ? 6 : i == 2 ? -6 : 0)));
                        for (int i = 0; i < trucks; i++) { var t = Put(w, "ca_prospector", 0, 46 + i % 2, 42 + i * 1.4f); w.Orders.Harvest(new[] { t.Id }, 0, Vec2.Zero); }
                        for (int k = 0; k < 600 * World.TicksPerSecond; k++) { w.GetPlayer(0).Credits = 0; w.Step(); w.Events.Clear(); }
                        line += $"  {trucks}: {w.GetPlayer(0).Stats.CreditsHarvested,6:0}";
                    }
                    Line(line);
                }
        }
    }
}
