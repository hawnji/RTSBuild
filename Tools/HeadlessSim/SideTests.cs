using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using RTS.Sim;

namespace RTS.Headless
{
    /// <summary>All five sides: their special rules (suite: factions) and who beats whom (tool: sides).</summary>
    static partial class Program
    {
        static readonly object _sideLock = new object();

        static World SideArena(FactionId a, FactionId b)
        {
            var w = Arena();
            w.Players[0].Faction = a; w.Players[1].Faction = b;
            return w;
        }

        static void RunFactions()
        {
            Line("\n## Every side is complete");
            foreach (var f in Catalog.Playable)
            {
                var d = Catalog.Faction(f);
                var ids = new List<string> { d.StartingVehicle, d.HarvesterUnit, d.Rifle, d.AntiTank, d.Tank, d.Prefix + "hero" };
                ids.AddRange(d.LightStart); ids.AddRange(d.HeavyStart); ids.AddRange(d.Kits);
                bool units = ids.All(i => Catalog.Unit(i)?.Faction == f);
                var need = Enum.GetValues(typeof(BuildingRole)).Cast<BuildingRole>().Where(r => r != BuildingRole.Civilian && r != BuildingRole.TechStructure && r != BuildingRole.Tunnel && r != BuildingRole.Decoy);
                bool buildings = need.All(r => Catalog.BuildingForRole(f, r) != null);
                bool made = d.Units.All(i => { var u = Catalog.Unit(i); return u.Prerequisites.All(r => Catalog.BuildingForRole(f, r) != null) && u.RequiredTech.All(t => Catalog.Tech(t)?.Faction == f) && u.Actives.All(x => Catalog.Ability(x) != null) && u.Weapons.All(x => Catalog.Weapon(x) != null); });
                bool names = d.Units.Select(i => Catalog.Unit(i).Name).Concat(d.Buildings.Select(i => Catalog.Building(i).Name)).GroupBy(n => n).All(g => g.Count() == 1);
                bool deploys = Catalog.Building(Catalog.Unit(d.StartingVehicle).DeploysInto)?.Faction == f;
                Check(units && buildings && made && names && deploys && Catalog.CommandersOf(f).Count == 2, $"{d.Name}: {d.Units.Count} units, {d.Buildings.Count} buildings, {d.Techs.Count} research projects ({units} {buildings} {made} {names} {deploys})");
            }

            Line("\n## Free Militia");
            {
                var w = SideArena(FactionId.Militia, FactionId.Dominion);
                var hidden = Put(w, "fm_fighter", 0, 40, 40); hidden.Stance = Stance.HoldFire;
                Steps(w, 60);
                var foe = Put(w, "id_levy", 1, 43, 40); foe.Weapons.Clear(); foe.MaxHp = foe.Hp = 1000; Steps(w, 5);
                bool unseen = !w.Combat.VisibleTo(hidden, 1);
                hidden.Stance = Stance.Aggressive; w.Events.Clear();
                Until(w, 3, () => foe.Hp < foe.MaxHp); float first = foe.MaxHp - foe.Hp, hp = foe.Hp; bool seen = w.Combat.VisibleTo(hidden, 1);
                Until(w, 3, () => foe.Hp < hp); float second = hp - foe.Hp;
                Check(unseen && seen && first > second * 1.2f, $"a fighter who stands still is hidden, and the first shot hits harder ({first:0} then {second:0})");

                w = SideArena(FactionId.Militia, FactionId.Dominion);
                var a = w.SpawnBuilding("fm_tunnel", 0, new Int2(30, 30)); var b = w.SpawnBuilding("fm_tunnel", 0, new Int2(70, 70));
                var men = Enumerable.Range(0, 6).Select(i => Put(w, "fm_fighter", 0, 34 + i * 0.6f, 34)).ToList(); var car = Put(w, "fm_technical", 0, 34, 36); var tank = Put(w, "fm_patchwork", 0, 36, 36);
                w.Orders.Tunnel(men.Select(m => m.Id).Concat(new[] { car.Id, tank.Id }), 0, b.Id);
                float t = Until(w, 15, () => men.All(m => b.DistanceTo(m.Pos) < 6) && b.DistanceTo(car.Pos) < 6);
                Check(t >= 0 && b.DistanceTo(tank.Pos) > 20, $"infantry and light vehicles come out at the other tunnel after {t:0.0} s, tanks walk");
                w.Kill(b, 0); Steps(w, 2); w.Orders.Tunnel(new[] { men[0].Id }, 0, b.Id); Steps(w, 5);
                Check(true, "an order to a tunnel that is gone does no harm");
                var def = Catalog.Building("fm_tunnel");
                var digger = Put(w, "fm_fighter", 0, 36, 60); Steps(w, 1);
                Check(w.Production.CanPlace(0, def, new Int2(37, 61), false) && !w.Production.CanPlace(0, def, new Int2(55, 40), false) && !w.Production.CanPlace(0, Catalog.Building("fm_power"), new Int2(37, 61), false), $"a tunnel can be dug next to a soldier anywhere, other buildings cannot");

                w = SideArena(FactionId.Militia, FactionId.Dominion);
                var sab = Put(w, "fm_saboteur", 0, 40, 40);
                w.Orders.UseAbility(new[] { sab.Id }, 0, "mines", new Vec2(45, 40)); Until(w, 10, () => w.Tricks.Mines.Count > 0);
                int laid = w.Tricks.Mines.Count; Steps(w, 45);
                bool secret = !w.Tricks.MineVisible(w.Tricks.Mines[0], 1);
                var mine = w.Tricks.Mines[0].Pos; var own = Put(w, "fm_technical", 0, mine.X, mine.Y); Steps(w, 10); bool safe = w.Tricks.Mines.Count == laid;
                var victim = Put(w, "id_jackal", 1, mine.X, mine.Y); victim.Weapons.Clear(); Steps(w, 10);
                Check(laid == 5 && secret && safe && w.Tricks.Mines.Count < laid && victim.Hp < victim.MaxHp && own.Hp == own.MaxHp, $"mines are hidden and only hurt the enemy ({laid} laid)");

                w = SideArena(FactionId.Militia, FactionId.Dominion);
                var thief = Put(w, "fm_hijacker", 0, 40, 40); thief.Stance = Stance.Aggressive; var prize = Put(w, "id_ravager", 1, 45, 40); prize.Weapons.Clear();
                var hero = Put(w, "id_hero", 1, 60, 60);
                w.Orders.Hijack(new[] { thief.Id }, 0, hero.Id); bool no = thief.CurrentOrder.Type != OrderType.Hijack;
                t = Until(w, 12, () => prize.Owner == 0); Steps(w, 2);
                Check(t >= 0 && thief.Dead && no && prize.HackTimer <= 0, $"a hijacker steals a tank by itself, but not a hero ({t:0.0} {thief.Dead} {no} {prize.HackTimer} {thief.Stance} {thief.CurrentOrder.Type} {thief.Pos.X} {prize.Pos.X})");

                w = SideArena(FactionId.Militia, FactionId.Dominion);
                var fake = w.SpawnBuilding("fm_fake_factory", 0, new Int2(50, 50));
                var near = Put(w, "id_ravager", 1, 49.2f, 51); near.Weapons.Clear(); var mate = Put(w, "fm_patchwork", 0, 54.5f, 51);
                var spy = new AIIntel(w, 1); spy.Update(); bool fooled = spy.Buildings.Values.Any(k => k.Role == BuildingRole.Factory);
                bool prereq = w.HasRole(0, BuildingRole.Factory);
                Steps(w, 2); w.Kill(fake, near.Id); Steps(w, 1);
                Check(fooled && !prereq && near.Hp < near.MaxHp && mate.Hp == mate.MaxHp, $"a fake factory fools the computer and blows up on the enemy only ({fooled} {prereq} {near.Hp / near.MaxHp} {mate.Hp / mate.MaxHp})");

                w = SideArena(FactionId.Militia, FactionId.Dominion);
                var bomb = Put(w, "fm_carbomb", 0, 40, 40); var mark = Put(w, "id_ravager", 1, 45, 40); mark.Weapons.Clear();
                w.Orders.Attack(new[] { bomb.Id }, 0, mark.Id); Until(w, 10, () => bomb.Dead);
                Check(bomb.Dead && mark.Hp < mark.MaxHp && w.Field.State.Wrecks.Count == 0, $"a car bomb goes off once ({mark.MaxHp - mark.Hp:0} damage to a tank)");
                w.Players[0].PowerReady[(int)SupportPowerKind.TunnelRaid] = true; w.Orders.LaunchPower(0, SupportPowerKind.TunnelRaid, new Vec2(70, 70)); Steps(w, 60);
                Check(w.UnitsOf(0).Count(u => Vec2.Distance(u.Pos, new Vec2(70, 70)) < 8) == 10, "a tunnel raid brings ten fighters");
            }

            Line("\n## Mirror Corps");
            {
                var w = SideArena(FactionId.Mirror, FactionId.Dominion);
                var p = Put(w, "mc_projector", 0, 40, 40); int wrecks = 0;
                w.Orders.UseAbility(new[] { p.Id }, 0, "decoys", p.Pos); Steps(w, 2);
                var copies = w.UnitsOf(0).Where(u => u.CopyTimer > 0).ToList();
                var foe = Put(w, "id_ravager", 1, 44, 40); foe.Weapons.Clear(); Steps(w, 90);
                bool harmless = foe.Hp == foe.MaxHp && copies.Any(c => c.SinceFired < 5);
                w.Kill(copies[0], foe.Id); Steps(w, 1); wrecks = w.Field.State.Wrecks.Count; float xp = foe.Xp;
                Steps(w, 40 * 15); int left = w.UnitsOf(0).Count(u => u.CopyTimer > 0);
                Check(copies.Count == 4 && harmless && wrecks == 0 && xp == 0 && left == 0, $"four copies fire without doing damage, leave no wreck and are gone after 40 s ({copies.Count} {harmless} {wrecks} {xp} {left})");

                w = SideArena(FactionId.Mirror, FactionId.Dominion);
                var h = Put(w, "mc_hacker", 0, 40, 40); h.Stance = Stance.HoldFire;
                var tur = w.SpawnBuilding("id_mgbunker", 1, new Int2(48, 40)); w.Orders.UseAbility(new[] { h.Id }, 0, "hack", tur.Center, tur.Id);
                float t = Until(w, 10, () => tur.Owner == 0); w.Orders.Sell(tur.Id, 0); bool kept = !tur.Selling;
                var bytes = SaveGame.Serialize(SaveGame.Capture(w, 0, new SkirmishConfig { MapId = w.Map.Id, Slots = SkirmishConfig.Default1v1().Slots }, AIDifficulty.Normal));
                var again = SaveGame.Restore(SaveGame.Deserialize(bytes)); Steps(again, 21 * 15);
                float back = Until(w, 25, () => tur.Owner == 1);
                Check(t >= 0 && kept && back > 15 && back < 21 && again.GetBuilding(tur.Id)?.Owner == 1, $"a hacked turret fights for the hacker for {back:0} s, cannot be sold, also after loading a save");
                var champ = Put(w, "wl_baron", 1, 41, 40); Check(!w.Tricks.CanHack(champ), "champions cannot be hacked");
                var m = Put(w, "mc_mirage", 0, 60, 60); Steps(w, 60); Check(!w.Combat.VisibleTo(m, 1), "a Mirage Tank is cloaked");
            }

            Line("\n## Warlords");
            {
                var w = SideArena(FactionId.Warlords, FactionId.Dominion);
                var c = Put(w, "wl_baron", 0, 40, 40); w.Players[0].Credits = 5000; int cost = TrickSystem.TrainCost(c);
                w.Orders.Train(new[] { c.Id }, 0); bool one = c.Rank == 1 && w.Players[0].Credits == 5000 - cost;
                w.Orders.Train(new[] { c.Id }, 0); w.Orders.Train(new[] { c.Id }, 0);
                c.Hp = c.MaxHp * 0.5f; c.LastDamagedTime = w.Time; Steps(w, 15 * 30);
                Check(one && c.Rank == 2 && c.HpRatio > 0.65f, $"a champion is trained twice for credits ({cost} first) and heals out of combat");
                w = SideArena(FactionId.Warlords, FactionId.Dominion);
                foreach (var r in new[] { "wl_hq", "wl_power", "wl_barracks", "wl_refinery", "wl_factory" }) w.SpawnBuilding(r, 0, new Int2(20 + w.Buildings.Count % 5 * 8, 60));
                for (int i = 0; i < w.Tricks.ChampionLimit(0); i++) Put(w, "wl_outrider", 0, 40 + i % 6, 40 + i / 6);
                Check(!w.Production.CanEnqueue(0, "wl_baron") && w.Production.CanEnqueue(0, "wl_retainer"), $"no more than {w.Tricks.ChampionLimit(0)} champions at first, but always retainers");
                var a = Put(w, "wl_baron", 0, 60, 60); a.Hp = 100; Steps(w, 2); w.Players[0].PowerReady[(int)SupportPowerKind.WarBanner] = true; w.Orders.LaunchPower(0, SupportPowerKind.WarBanner, a.Pos); Steps(w, 5);
                Check(a.HpRatio > 0.5f && a.RapidTimer > 10, $"the war banner heals and speeds up fire ({a.HpRatio} {a.RapidTimer})");
            }
        }

        /// <summary>Notes which of the special tricks are in use right now.</summary>
        static void Observe(World w, HashSet<string> did)
        {
            if (w.Tricks.Mines.Count > 0) did.Add("mines");
            foreach (var u in w.Units)
            {
                if (u.CopyTimer > 0) did.Add("copies");
                if (u.HackTimer > 0) did.Add("hacked vehicles");
                if (u.CurrentOrder.Type == OrderType.Tunnel) did.Add("tunnels");
                if (u.CurrentOrder.Type == OrderType.Hijack) did.Add("hijackers");
                if (u.Def.Has(UnitAbility.Champion) && u.Rank > 0) did.Add("promoted champions");
            }
            foreach (var b in w.Buildings) { if (b.HackTimer > 0) did.Add("hacked turrets"); if (b.Def.Role == BuildingRole.Decoy) did.Add("fake buildings"); if (b.Def.Role == BuildingRole.Tunnel) did.Add("tunnel entrances"); }
        }

        /// <summary>Four computers of the younger sides against each other: the same twice, and the same after a save.</summary>
        static void RunFactionBattle()
        {
            Line("\n## Younger sides in one battle");
            World Make()
            {
                var c = new SkirmishConfig { MapId = MapLibrary.Skirmish.First(m => m.MaxPlayers >= 4).Id, Spectator = true };
                c.Settings.Seed = 31; c.Settings.StartBase = StartingBase.SmallBase; c.Settings.StartingCredits = 20000;
                var four = new[] { FactionId.Militia, FactionId.Mirror, FactionId.Warlords, FactionId.Dominion };
                for (int i = 0; i < 4; i++) c.Slots.Add(new SlotConfig { Faction = four[i], Team = i, Color = i, Difficulty = AIDifficulty.Hard, Name = four[i].ToString() });
                return GameSetup.CreateSkirmish(c);
            }
            var worlds = new[] { Make(), Make() }; var results = new RunResult[2];
            var did = new HashSet<string>();
            Parallel.For(0, 2, i => results[i] = Run(worlds[i], 14 * 900, w =>
            {
                if (i == 0) Observe(w, did);
                return false;
            }));
            foreach (var r in results) { if (r.Error != null) Fail(r.Error); foreach (var e in r.AIErrors) Fail(e); }
            Check(Fingerprint(worlds[0]) == Fingerprint(worlds[1]), "14 minutes are the same twice");
            var cfg = new SkirmishConfig { MapId = worlds[0].Map.Id, Slots = SkirmishConfig.Default1v1().Slots };
            var again = SaveGame.Restore(SaveGame.Deserialize(SaveGame.Serialize(SaveGame.Capture(worlds[0], 0, cfg, AIDifficulty.Normal))));
            Check(Fingerprint(worlds[0]) == Fingerprint(again), "nothing is lost in a saved game");
            Line("  the computers used: " + string.Join(", ", did.OrderBy(x => x)));
        }

        /// <summary>
        /// Every pair of sides on several maps, both starting places, Normal and Hard computers. Options: --seed=N, --only=Militia
        /// for the matches of one side, --rounds=N.
        /// </summary>
        static void RunSides(string[] args)
        {
            int seed = 500, rounds = 1; string only = null;
            foreach (var a in args)
            {
                if (a.StartsWith("--seed=")) seed = int.Parse(a.Substring(7));
                if (a.StartsWith("--rounds=")) rounds = int.Parse(a.Substring(9));
                if (a.StartsWith("--only=")) only = a.Substring(7);
            }
            Catalog.EnsureBuilt();
            int ticks = (int)(_minutes * 60 * World.TicksPerSecond);
            _ = MapLibrary.Skirmish.Count;      // made on first use, before the threads start
            var games = new List<(FactionId a, FactionId b, string map, AIDifficulty d, int seed)>();
            var maps = new[] { "twin_rivers", "dust_basin", "iron_strait", "frostbite_pass" };
            var sides = Catalog.Playable;
            for (int r = 0; r < rounds; r++)
                for (int i = 0; i < sides.Length; i++)
                    for (int j = i + 1; j < sides.Length; j++)
                        for (int k = 0; k < 8; k++)
                        {
                            var m = maps[k % 4]; int swap = k / 4; var d = (k + swap + r) % 2 == 0 ? AIDifficulty.Normal : AIDifficulty.Hard;
                                    if (only == null || sides[i].ToString() == only || sides[j].ToString() == only)
                                        games.Add(swap == 0 ? (sides[i], sides[j], m, d, seed + r * 131 + (int)d * 7) : (sides[j], sides[i], m, d, seed + r * 131 + (int)d * 7 + 1));
                        }
            var won = new Dictionary<(FactionId, FactionId), int>();
            var minutes = 0f; var tricks = new Dictionary<string, int>(); var use = new Dictionary<string, (int n, float xp)>();
            Parallel.ForEach(games, new ParallelOptions { MaxDegreeOfParallelism = 4 }, g =>
            {
                var c = new SkirmishConfig { MapId = g.map, Spectator = true };
                c.Settings.Seed = g.seed;
                c.Slots.Add(new SlotConfig { Faction = g.a, Team = 0, Color = 0, Difficulty = g.d, Name = g.a.ToString() });
                c.Slots.Add(new SlotConfig { Faction = g.b, Team = 1, Color = 1, Difficulty = g.d, Name = g.b.ToString() });
                var w = GameSetup.CreateSkirmish(c);
                var did = new HashSet<string>();
                var seen = new Dictionary<int, (string id, int owner, float xp, bool copy)>();
                var r = Run(w, ticks, x =>
                {
                    if (x.Tick % 5 == 0) Observe(x, did);
                    if (x.Tick % 10 == 0) foreach (var u in x.Units) if (u.Owner < 2) seen[u.Id] = (u.DefId, u.Owner, u.Xp, u.CopyTimer > 0);
                    return x.GameOver;
                });
                lock (_sideLock)
                {
                    if (r.Error != null) Fail($"{g.a} against {g.b} on {g.map}: {r.Error}");
                    foreach (var e in r.AIErrors) Fail($"{g.a} against {g.b} on {g.map}: {e}");
                    minutes += r.Ticks / 900f;
                    foreach (var d in did) { tricks.TryGetValue(d, out int k); tricks[d] = k + 1; }
                    foreach (var k in seen.Values.Where(k => !k.copy)) { use.TryGetValue(k.id, out var v); use[k.id] = (v.n + 1, v.xp + k.xp); }
                    if (!w.GameOver) return;
                    Console.Error.Write('.');
                    var winner = w.WinningTeam == 0 ? g.a : g.b; var loser = w.WinningTeam == 0 ? g.b : g.a;
                    won.TryGetValue((winner, loser), out int n); won[(winner, loser)] = n + 1;
                }
            });
            int W(FactionId a, FactionId b) => won.TryGetValue((a, b), out int n) ? n : 0;
            Line($"\n## Every side against every other ({games.Count} matches, {minutes / games.Count:0} minutes on average)");
            Line("             " + string.Join("", sides.Select(s => s.ToString().PadLeft(10))) + "     won    share");
            foreach (var a in sides)
            {
                int w = sides.Sum(b => W(a, b)), l = sides.Sum(b => W(b, a));
                if (w + l == 0) continue;
                Line($"  {a,-10} " + string.Join("", sides.Select(b => (a == b ? "-" : W(a, b) + ":" + W(b, a)).PadLeft(10))) + $"   {w + ":" + l,7}   {100f * w / (w + l):0}%");
            }
            if (!args.Contains("--units")) return;
            Line("  matches in which computers used: " + string.Join(", ", tricks.OrderByDescending(t => t.Value).Select(t => t.Key + " " + t.Value)));
            foreach (var a in sides)
            {
                Line($"  {a}: share of what was spent on units, and worth destroyed for every credit spent");
                var mine = use.Where(k => Catalog.Unit(k.Key).Faction == a).Select(k => (d: Catalog.Unit(k.Key), k.Value.n, k.Value.xp)).ToList();
                float all = mine.Sum(k => (float)k.n * k.d.Cost);
                Line("    " + string.Join("  ", mine.OrderByDescending(k => k.n * k.d.Cost).Take(22).Select(k => $"{k.d.Id.Substring(3)} {100 * k.n * k.d.Cost / all:0}%/{k.xp / (k.n * k.d.Cost):0.00}")));
                Line($"    in all {mine.Sum(k => k.xp) / all:0.00}");
            }
        }
    }
}
