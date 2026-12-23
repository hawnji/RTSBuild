using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RTS.Sim;

namespace RTS.Headless
{
    /// <summary>Checks for shelters, destructible bridges, air patrols and recorded battles (suite: frontline).</summary>
    public static partial class Program
    {
        static World BridgeWorld(bool ai = false, int seed = 5)
        {
            var c = SkirmishConfig.Default1v1();
            c.MapId = "twin_rivers"; c.Settings.Seed = seed; c.Settings.Fog = FogMode.Off;
            if (ai) foreach (var s in c.Slots) { s.Human = false; s.Difficulty = AIDifficulty.Hard; }
            return GameSetup.CreateSkirmish(c);
        }

        /// <summary>Puts a unit on free land near a place, but not on a bridge.</summary>
        static Unit Near(World w, string id, Vec2 p, float away)
        {
            for (int k = 0; k < 48; k++)
            {
                var c = p + Vec2.FromAngle(k * 0.4f) * (away + k / 16);
                if (w.Bridges.At(c) != 0 || !w.Passable((int)c.X, (int)c.Y, MoveClass.Foot, 0) || w.Units.Exists(u => Vec2.Distance(u.Pos, c) < 1.2f)) continue;
                return w.SpawnUnit(id, 0, c);
            }
            throw new Exception("no room");
        }

        static void RunFrontline()
        {
            Line("\n## Shelters");
            {
                foreach (var d in Catalog.Buildings.Values.Where(b => b.GarrisonSlots > 0))
                {
                    var w = Arena();
                    var neutral = w.Players.First(q => q.IsNeutral);
                    var b = w.SpawnBuilding(d.Id, neutral.Id, new Int2(46, 46));
                    var squad = Enumerable.Range(0, d.GarrisonSlots).Select(i => Put(w, "ca_rifleman", 0, 42 + i * 0.7f, 43)).ToList();
                    foreach (var s in squad) s.Stance = Stance.Aggressive;
                    w.Orders.Garrison(squad.Select(s => s.Id), 0, b.Id);
                    bool full = Until(w, 15, () => b.Garrison.Count == d.GarrisonSlots) >= 0;
                    var foe = Put(w, "id_ravager", 1, 47, 52); foe.Weapons.Clear();
                    Steps(w, 60); bool fired = foe.Hp < foe.MaxHp; w.Kill(foe, 0);
                    b.Hp = b.MaxHp * 0.5f; float hp = b.Hp;
                    var eng = Put(w, "ca_engineer", 0, 45, 45);
                    w.Orders.ToggleRepair(b.Id, 0); w.Orders.Capture(new[] { eng.Id }, 0, b.Id); w.GetPlayer(0).Credits = 5000;
                    Steps(w, 200);
                    bool stays = b.Hp <= hp;
                    w.Kill(b, 0); Steps(w, 2);
                    Check(d.Health == Catalog.ShelterHealth && full && fired && stays && squad.All(s => !s.Dead && !s.IsInside && s.Hp >= s.MaxHp), $"{d.Id}: {d.GarrisonSlots} get in, fire out, nobody repairs it, all get out when it falls ({full} {fired} {stays})");
                    // They stand next to the ruin with room between them, and nobody is thrown away.
                    Steps(w, 30);
                    float apart = squad.Min(p => squad.Where(q => q != p).Min(q => Vec2.Distance(p.Pos, q.Pos))), far = squad.Max(p => Vec2.Distance(p.Pos, b.Center));
                    Check(apart > 0.25f && far < 5f, $"{d.Id}: they come out side by side (closest {apart:0.00} apart, farthest {far:0.0} away)");
                    // Even from the very same spot.
                    foreach (var p in squad) { p.Pos = p.PrevPos = squad[0].Pos; }
                    var start = squad[0].Pos; Steps(w, 45);
                    apart = squad.Min(p => squad.Where(q => q != p).Min(q => Vec2.Distance(p.Pos, q.Pos))); far = squad.Max(p => Vec2.Distance(p.Pos, start));
                    Check(apart > 0.1f && far < 5f, $"{d.Id}: soldiers on one spot part without being thrown (closest {apart:0.00}, farthest {far:0.0})");
                }
                // They leave before it falls: at a tenth of its health, and also when a single hit would have destroyed it.
                foreach (float hit in new[] { 0.92f, 50f })
                {
                    var w = Arena(); var d = Catalog.Building("shelter_bunker");
                    var b = w.SpawnBuilding(d.Id, w.Players.First(q => q.IsNeutral).Id, new Int2(46, 46)); int home = b.Owner;
                    var squad = Enumerable.Range(0, 5).Select(i => Put(w, "ca_rifleman", 0, 42 + i * 0.7f, 43)).ToList();
                    w.Orders.Garrison(squad.Select(s => s.Id), 0, b.Id); Until(w, 15, () => b.Garrison.Count == 5);
                    var foe = Put(w, "id_ravager", 1, 60, 60); foe.Weapons.Clear();
                    float need = b.MaxHp * hit / Catalog.Warhead("Super").Get(b.Armor);
                    w.Combat.Damage(b, need, null, foe.Id, 1, 1f);
                    bool outFirst = !b.Dead && squad.All(s => !s.Dead && !s.IsInside), refused = !w.Garrisons.CanEnter(b, squad[0]);
                    var copy = SaveGame.Restore(SaveGame.Deserialize(SaveGame.Serialize(SaveGame.Capture(w, 0, new SkirmishConfig { MapId = w.Map.Id, Slots = SkirmishConfig.Default1v1().Slots }, AIDifficulty.Normal)))); Steps(copy, 45);
                    Steps(w, 15); bool stands = !b.Dead; w.Combat.Damage(b, need, null, foe.Id, 1, 1f); stands &= !b.Dead;
                    float near = squad.Min(s => Vec2.Distance(s.Pos, b.Center));
                    Steps(w, 20); bool fell = b.Dead && squad.All(s => !s.Dead && s.Hp >= s.MaxHp);
                    bool saved = copy.Buildings.All(x => x.Id != b.Id || x.Dead);
                    Check(outFirst && refused && stands && fell && saved && b.Owner == home && w.GetPlayer(1).Stats.BuildingsKilled == 1, $"a hit of {hit * 100:0}%: they run out first, the bunker falls two seconds later ({outFirst} {refused} {stands} {fell} {saved}, nearest {near:0.0} away)");
                }
                int maps = 0, few = 0, total = 0;
                for (int i = 0; i < 60; i++)
                {
                    var o = new RandomMapOptions { Seed = 100 + i * 37, Size = i % 3, FourPlayers = i % 2 == 1 };
                    var spec = MapLibrary.Find(RandomMap.MapId(o));
                    int n = spec.Neutrals.Count(x => x.DefId.StartsWith("shelter_"));
                    maps++; total += n; if (n < 4) few++;
                    var w = GameSetup.CreateSkirmish(new SkirmishConfig { MapId = spec.Id, Slots = SkirmishConfig.Default1v1().Slots });
                    int stand = w.Buildings.Count(b => b.DefId.StartsWith("shelter_"));
                    if (stand != n) Fail($"{spec.Id}: {n} shelters planned, {stand} built");
                }
                Check(few == 0, $"every random map has shelters ({(float)total / maps:0.0} on average, {few} of {maps} maps with fewer than 4)");
            }

            Line("\n## Bridges");
            {
                var w = BridgeWorld();
                Check(w.Bridges.Count > 0, w.Bridges.Count + " bridges found");
                var c = w.Bridges.CenterOf(1); var on = w.Bridges.CellsOf(1).OrderBy(x => Vec2.Distance(x.Center, c)).First().Center;
                // A fight on the bridge does not harm it.
                var foe = Put(w, "id_ravager", 1, on.X, on.Y); foe.Weapons.Clear(); foe.MaxHp = foe.Hp = 99999;
                var guns = Enumerable.Range(0, 3).Select(i => Near(w, "ca_sabre", on, 6)).ToList();
                w.Orders.Attack(guns.Select(g => g.Id), 0, foe.Id); Steps(w, 150);
                Check(foe.Hp < 99999 && w.Bridges.StateOf(1).Hp == BridgeSystem.MaxHp, "a fight on a bridge does not harm it");
                w.Orders.ForceFire(guns.Select(g => g.Id), 0, on);
                float t = Until(w, 120, () => w.Bridges.StateOf(1).Broken);
                Check(t > 5 && foe.Dead && w.Map.Get(Int2.Floor(on)) == Terrain.Water, $"three tanks told to fire at it bring it down in {t:0} s, with whoever stands on it");
                Steps(w, 5); Check(guns.All(g => g.CurrentOrder.Type != OrderType.ForceFireGround), "then they stop");
                SaveCheck(w, "with a broken bridge");
                var e = Near(w, "ca_engineer", on, 7);
                w.Orders.RepairBridge(new[] { e.Id }, 0, 1);
                Check(e.CurrentOrder.Type == OrderType.RepairBridge, "an engineer takes the order");
                t = Until(w, 90, () => !w.Bridges.StateOf(1).Broken);
                Check(t > 10 && w.Map.Get(Int2.Floor(on)) == Terrain.Bridge && !e.Dead, $"and has rebuilt it after {t:0} s");
                Steps(w, 5);
                var jet = w.SpawnUnit("id_firebomber", 0, on + new Vec2(0, 14)); jet.AState = AirState.Flying;
                w.Orders.ForceFire(new[] { jet.Id }, 0, on);
                Until(w, 20, () => w.Bridges.StateOf(1).Hp < BridgeSystem.MaxHp);
                Check(w.Bridges.StateOf(1).Hp < BridgeSystem.MaxHp, $"a bomber can attack a bridge ({w.Bridges.StateOf(1).Hp:0} left)");
                w.Bridges.Damage(1, 9999, 0);
                Check(w.Bridges.StateOf(1).Broken, "it can fall again");

                // The computer rebuilds.
                var a = BridgeWorld(true); Steps(a, 60 * World.TicksPerSecond * 4);
                for (int n = 1; n <= a.Bridges.Count; n++) a.Bridges.Damage(n, 99999, 0);
                float back = Until(a, 600, () => a.GameOver || !a.Bridges.AnyBroken);
                Check(a.GameOver || back > 0, $"computer players rebuild all bridges ({back:0} s)");

                var mission = CampaignDatabase.All().Select(x => GameSetup.CreateMission(x, AIDifficulty.Normal)).First(x => x.Bridges.Count > 0);
                mission.Bridges.Damage(1, 99999, 0);
                Check(!mission.Bridges.AnyBroken, "campaign bridges cannot fall");
            }

            Line("\n## Air patrols");
            {
                var w = Arena(); w.GetPlayer(0).Credits = 9000;
                var pad = w.SpawnBuilding("ca_hangar", 0, new Int2(20, 20));
                w.SpawnBuilding("ca_power", 0, new Int2(14, 14)); w.SpawnBuilding("ca_power", 0, new Int2(10, 14));
                Steps(w, 5);
                string fighter = Catalog.Units.Values.First(u => u.Faction == FactionId.Alliance && u.Locomotor == Locomotor.Air && u.Ammo > 0 && u.Weapons.Any(x => (Catalog.Weapon(x).Targets & TargetLayer.Air) != 0)).Id;
                Line("  fighter: " + fighter);
                var f = w.SpawnUnit(fighter, 0, new Vec2(30, 30)); f.AState = AirState.Flying;
                var ctr = new Vec2(50, 50);
                w.Orders.Patrol(new[] { f.Id }, 0, ctr);
                Steps(w, 200);
                float min = 99, max = 0; var sectors = new HashSet<int>();
                for (int i = 0; i < 450; i++) { Steps(w, 1); float d = Vec2.Distance(f.Pos, ctr); min = Math.Min(min, d); max = Math.Max(max, d); sectors.Add((int)Math.Floor((f.Pos - ctr).Angle / (Math.PI / 4))); }
                Check(max < 10 && sectors.Count == 8, $"it circles, {min:0.0} to {max:0.0} cells from the middle");
                var tank = Put(w, "id_ravager", 1, 52, 52); tank.Weapons.Clear(); Steps(w, 200);
                Check(tank.Hp >= tank.MaxHp, "it leaves the ground alone");
                var far = w.SpawnUnit("id_firebomber", 1, new Vec2(85, 85)); far.AState = AirState.Flying; far.Weapons.Clear(); Steps(w, 60);
                Check(far.Hp >= far.MaxHp && Vec2.Distance(f.Pos, ctr) < 10, "and aircraft far away");
                int sorties = 0;
                for (int k = 0; k < 4; k++)
                {
                    var foe = w.SpawnUnit("id_firebomber", 1, new Vec2(58, 50)); foe.AState = AirState.Flying; foe.Weapons.Clear(); foe.MaxHp = foe.Hp = 900; w.Orders.Patrol(new[] { foe.Id }, 1, new Vec2(54, 50));
                    if (Until(w, 90, () => foe.Dead) >= 0) sorties++; else w.Kill(foe, 0);
                }
                Check(sorties == 4 && !f.Dead, $"{sorties} of 4 intruders shot down, rearming in between");
                f.Ammo = 0; Check(Until(w, 60, () => f.AState == AirState.Docked) >= 0, "without ammo it goes home");
                Check(Until(w, 90, () => f.AState == AirState.Flying && Vec2.Distance(f.Pos, ctr) < 10) >= 0 && f.CurrentOrder.Type == OrderType.AirPatrol, "and comes back by itself");
                w.Orders.Stop(new[] { f.Id }, 0); Steps(w, 2); Check(f.CurrentOrder.Type != OrderType.AirPatrol, "an order ends it");
            }

            Line("\n## Recorded battles");
            {
                foreach (bool fromSave in new[] { false, true })
                {
                    var c = SkirmishConfig.Default1v1(); c.Settings.Seed = 77; c.Slots.Add(new SlotConfig { Enabled = false });
                    c.MapId = RandomMap.MapId(new RandomMapOptions { Seed = 4242 });
                    var w = GameSetup.CreateSkirmish(c);
                    byte[] save = null;
                    if (fromSave) { Steps(w, 900); save = SaveGame.Serialize(SaveGame.Capture(w, 0, c, AIDifficulty.Normal)); w = SaveGame.Restore(SaveGame.Deserialize(save)); }
                    var r = Replay.Record(w, c, save, 0, "test", "Test battle");
                    var rng = new Random(3);
                    for (int i = 0; i < 6000; i++)
                    {
                        if (i % 20 == 0)
                        {
                            var ids = w.UnitsOf(0).Select(u => u.Id).ToList();
                            if (ids.Count > 0) w.Orders.AttackMove(ids.Take(3), 0, new Vec2(rng.Next(w.Map.Width), rng.Next(w.Map.Height)));
                            w.Orders.Enqueue(0, "ca_rifleman");
                        }
                        if (i == 4000) new PlayerCommand { Kind = CommandKind.Leave, Player = 0 }.Apply(w);
                        Steps(w, 1);
                    }
                    var bytes = r.Write();
                    var back = Replay.Read(new MemoryStream(bytes));
                    var head = Replay.Read(new MemoryStream(bytes), true);
                    var p = new ReplayPlayer(back);
                    while (!p.AtEnd) { p.Step(); p.World.Events.Clear(); }
                    Check(!p.Diverged && StateHash.Of(p.World) == StateHash.Of(w) && head.Title == "Test battle" && head.EndTick == w.Tick && back.Checks.Count > 10,
                        $"{(fromSave ? "a loaded game" : "a battle")} plays back the same ({back.Orders.Count} orders, {bytes.Length / 1024f:0.0} KB)");
                }
            }
        }
    }
}
