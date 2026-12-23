using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RTS.Sim;

namespace RTS.Headless
{
    /// <summary>
    /// Checks for promotions, abilities, heroes, commanders, special aurite, garrisons, salvage, storms, living aurite,
    /// driving a unit, generated maps, War Run, Last Stand and soldiers (suites: features, mapgen, modes).
    /// </summary>
    public static partial class Program
    {
        static void Check(bool ok, string what) { if (ok) Line("  ok: " + what); else Fail(what); }

        /// <summary>A quiet world with two human players and no fog, so that nothing happens on its own.</summary>
        static World Arena(Twist twists = Twist.None, FogMode fog = FogMode.Off)
        {
            var c = SkirmishConfig.Default1v1();
            c.Settings.Seed = 7; c.Settings.Fog = fog; c.Settings.Twists = twists; c.Settings.StartUnits = StartingUnits.MCVOnly;
            c.Settings.StartBase = StartingBase.SmallBase;
            c.Slots[1].Human = true;
            var w = GameSetup.CreateSkirmish(c);
            // An open field in the middle of the map to fight on.
            for (int y = 30; y < 66; y++) for (int x = 30; x < 66; x++) { w.Map.Set(x, y, Terrain.Grass); w.Map.Level[w.Map.Index(x, y)] = 0; w.Map.Ore[w.Map.Index(x, y)] = 0; }
            foreach (var b in w.Buildings.Where(b => w.GetPlayer(b.Owner).IsNeutral && b.Pos.X > 26 && b.Pos.X < 70 && b.Pos.Y > 26 && b.Pos.Y < 70).ToList()) w.Kill(b, 0);
            for (int y = 30; y < 66; y++) for (int x = 30; x < 66; x++) w.Map.Set(x, y, Terrain.Grass);
            w.Pathfinder.InvalidateArea(new Int2(0, 0), w.Map.Width, w.Map.Height);
            Steps(w, 3);
            return w;
        }

        static void Steps(World w, int n) { for (int i = 0; i < n; i++) { w.Step(); w.Events.Clear(); } }

        static Unit Put(World w, string id, int owner, float x, float y, int rank = 0, int path = 0)
        {
            var u = w.SpawnUnit(id, owner, new Vec2(x, y));
            u.Rank = rank; u.PathChoice = path; u.Stance = Stance.HoldFire;
            return u;
        }

        static void RunFeatures()
        {
            Line("\n## Promotions, abilities and heroes");
            foreach (var u in Catalog.Units.Values)
            {
                var paths = Catalog.PathsOf(u);
                if (paths == null) continue;
                foreach (var p in paths) if (p.Ability != null && Catalog.Ability(p.Ability) == null) Fail($"{u.Id}: path {p.Name} has no ability {p.Ability}");
            }
            foreach (var u in Catalog.Units.Values) foreach (var a in u.Actives) if (Catalog.Ability(a) == null) Fail($"{u.Id} has no ability {a}");
            foreach (var c in Catalog.Commanders.Values) foreach (var tier in c.Tiers) foreach (var k in tier) if (k.Perk != null && Catalog.Tech(k.Perk) == null) Fail($"{c.Id} has no perk {k.Perk}");
            foreach (var f in Catalog.Playable) foreach (var t in Catalog.Faction(f).Techs) if (t.StartsWith("perk")) Fail("perks show up as research");
            {
                var w = Arena();
                var t = Put(w, "ca_sabre", 0, 40, 40);
                w.Combat.GrantXp(t, Put(w, "id_behemoth", 1, 60, 60));
                Check(t.Rank == 1 && t.NeedsPath, "a promoted tank waits for a choice");
                Check(w.Orders.Enqueue(0, "ca_hero") == false, "no hero without the buildings for it");
                w.Orders.ChoosePath(new[] { t.Id }, 0, 1, true);
                Check(t.PathDef?.Name == "Hunter", "the choice is taken");
                w.Orders.ChoosePath(new[] { t.Id }, 0, 2, false);
                Check(t.PathChoice == 1, "a second choice is refused");
                var t2 = Put(w, "ca_sabre", 0, 41, 42);
                w.Combat.GrantXp(t2, Put(w, "id_behemoth", 1, 60, 61));
                Check(t2.PathChoice == 1, "the default path is taken without asking");
                w.Combat.GrantXp(t, Put(w, "id_behemoth", 1, 60, 62));
                w.Combat.GrantXp(t, Put(w, "id_behemoth", 1, 60, 63));
                Check(t.Rank == 2 && AbilitySystem.Get(t, 0)?.Id == "ap_shot", "the ability comes with the second promotion");
                var e = Put(w, "id_ravager", 1, 45, 40);
                float hp = e.Hp;
                w.Orders.UseAbility(new[] { t.Id }, 0, "ap_shot", Vec2.Zero, e.Id);
                Check(e.Hp < hp - 150 && t.ActiveCooldowns[0] > 10, "Piercing Shot hits and starts its cooldown");
                hp = e.Hp;
                w.Orders.UseAbility(new[] { t.Id }, 0, "ap_shot", Vec2.Zero, e.Id);
                Check(e.Hp == hp, "it cannot be used again at once");
                var far = Put(w, "id_ravager", 1, 60, 45); t.ActiveCooldowns[0] = 0; hp = far.Hp;
                w.Orders.UseAbility(new[] { t.Id }, 0, "ap_shot", Vec2.Zero, far.Id);
                Steps(w, 150);
                Check(far.Hp < hp, "out of range the tank drives closer first");
            }
            {
                var w = Arena();
                foreach (var u in Catalog.Abilities.Keys.ToList())
                {
                    // Every ability of every kind of unit can be used once.
                    var def = Catalog.Ability(u);
                    var owner = Catalog.Units.Values.FirstOrDefault(d => d.Faction != FactionId.Neutral && (d.Actives.Contains(u) || (Catalog.PathsOf(d)?.Any(p => p.Ability == u) ?? false)));
                    if (owner == null) { Fail("nobody has the ability " + u); continue; }
                    int me = owner.Faction == FactionId.Alliance ? 0 : 1;
                    var paths = Catalog.PathsOf(owner);
                    int path = paths == null ? 0 : paths[0].Ability == u ? 1 : 2;
                    var a = Put(w, owner.Id, me, 40, 40, 2, path);
                    var e = Put(w, me == 0 ? "id_ravager" : "ca_sabre", 1 - me, 44.5f, 40);
                    float hp = e.Hp;
                    w.Orders.UseAbility(new[] { a.Id }, me, u, e.Pos, def.Target == AbilityTarget.Enemy ? e.Id : 0);
                    Steps(w, 45);
                    int i = AbilitySystem.IndexOf(a, u);
                    if (i < 0 || a.ActiveCooldowns[i] <= 0) Fail($"{owner.Id} did not use {u}");
                    if ((def.Effect == AbilityEffect.Blast || def.Effect == AbilityEffect.Shot) && !e.Dead && e.Hp >= hp) Fail($"{u} did no damage");
                    if (!a.Dead) w.Kill(a, 0); if (!e.Dead) w.Kill(e, 0);
                    w.Field.State.Wrecks.Clear(); w.Fires.Clear();
                    Steps(w, 1);
                }
                Line($"  ok: {Catalog.Abilities.Count} abilities used");
                var dug = Put(w, "id_ravager", 1, 40, 40, 2, 1);
                float r = w.Combat.MaxRangeAny(dug);
                w.Orders.UseAbility(new[] { dug.Id }, 1, "dig_in", Vec2.Zero);
                Check(dug.DugIn && w.Combat.MaxRangeAny(dug) > r * 1.25f, "a dug-in tank shoots farther");
                w.Orders.Move(new[] { dug.Id }, 1, new Vec2(44, 44)); Steps(w, 60);
                Check(!dug.DugIn && Vec2.Distance(dug.Pos, new Vec2(40, 40)) > 2, "moving packs it up");
                var veil = Put(w, "ca_veilcarrier", 0, 50, 50); var hid = Put(w, "ca_sabre", 0, 51, 51); Steps(w, 1);
                w.Orders.UseAbility(new[] { veil.Id }, 0, "veil_field", Vec2.Zero);
                Check(w.Combat.IsStealthed(hid) && !w.Combat.VisibleTo(hid, 1), "the veil hides tanks nearby");
                var dig = Put(w, "id_burrower", 1, 35, 60); var inf = Put(w, "id_levy", 1, 36, 60); Steps(w, 1);
                w.Orders.UseAbility(new[] { dig.Id }, 1, "tunnel", new Vec2(60, 35));
                Check(Vec2.Distance(inf.Pos, new Vec2(60, 35)) < 5, "a tunnel moves troops across the map");
                var charge = Put(w, "id_ravager", 1, 35, 35, 2, 2); var buggy = Put(w, "ca_wasp", 0, 38, 35); var heavy = Put(w, "ca_warden", 0, 38, 33);
                w.Orders.UseAbility(new[] { charge.Id }, 1, "charge", Vec2.Zero); w.Orders.Move(new[] { charge.Id }, 1, new Vec2(42, 35)); Steps(w, 60);
                Check(buggy.Dead && !heavy.Dead, "a ramming tank crushes a buggy, not a heavy tank");
                for (int i = 0; i < 3; i++) Put(w, "id_levy", 1, 55 + i * 1.5f, 60);
                var arc = Put(w, "id_volttank", 1, 60, 56); arc.Stance = Stance.Aggressive;
                var chain = new[] { Put(w, "ca_rifleman", 0, 61, 60.5f), Put(w, "ca_rifleman", 0, 62.4f, 60.8f), Put(w, "ca_rifleman", 0, 63.6f, 61f) };
                w.Orders.Attack(new[] { arc.Id }, 1, chain[0].Id); Steps(w, 40);
                Check(chain.Count(c => c.Hp < c.MaxHp) >= 2, "lightning jumps to more than one soldier");
            }

            Line("\n## Heroes, deposits and commanders");
            {
                var w = Arena();
                var p = w.GetPlayer(0); p.Credits = 50000; p.PowerProduced = 1000;
                int bx = 44, by = 44;
                foreach (var b in new[] { "ca_power", "ca_power", "ca_power", "ca_factory", "ca_radar" }) { w.SpawnBuilding(b, 0, new Int2(bx, by)); bx += 4; if (bx > 56) { bx = 44; by += 5; } }
                Steps(w, 10);
                Check(w.Orders.Enqueue(0, "ca_hero"), "a hero can be ordered");
                Check(!w.Orders.Enqueue(0, "ca_hero"), "only one at a time");
                Steps(w, 15 * 120);
                Check(w.CountUnits(0, "ca_hero") == 1, "the hero arrives");
                Check(!w.Orders.Enqueue(0, "ca_hero"), "no second hero while the first lives");
                Check(!w.Orders.Enqueue(0, "ca_emberhowitzer"), "no Thermite Howitzer without the deposit");
                var neutral = w.Players.First(q => q.IsNeutral);
                var d = w.SpawnBuilding("deposit_ember", neutral.Id, new Int2(36, 50));
                var eng = Put(w, "ca_engineer", 0, 34, 50);
                w.Orders.Capture(new[] { eng.Id }, 0, d.Id); Steps(w, 60);
                Check(d.Owner == 0 && p.PowerOwned[(int)SupportPowerKind.EmberStorm], "an engineer takes the deposit and its power");
                Check(w.Orders.Enqueue(0, "ca_emberhowitzer"), "the special unit can be ordered now");
                Steps(w, 30);
                w.ChangeOwner(d, 1); float credits = p.Credits; Steps(w, 5);
                Check(p.Queues[(int)ProductionQueueType.Vehicles].Count == 0 && p.Credits > credits - 1 && !p.PowerOwned[(int)SupportPowerKind.EmberStorm], "losing the deposit ends production and takes the power away");
                Check(p.Commander != null && p.CommanderPoints == 0, "a commander without points");
                w.Combat.Damage(Put(w, "id_behemoth", 1, 50, 60), 99999, null, w.UnitsOf(0).First(u => u.DefId == "ca_hero").Id, 0, 1);
                w.Combat.Damage(Put(w, "id_behemoth", 1, 50, 61), 99999, null, w.UnitsOf(0).First(u => u.DefId == "ca_hero").Id, 0, 1);
                Check(p.CommanderPoints == 1, "destroying tanks earns a point");
                int perks = p.Researched.Count + p.GrantedPowers.Count;
                Check(w.Orders.PickCommander(0, 1) && p.Researched.Count + p.GrantedPowers.Count == perks + 1, "the point buys something");
                Check(!w.Orders.PickCommander(0, 0), "no second choice without another point");
            }

            Line("\n## Special support powers");
            {
                var w = Arena();
                var p = w.GetPlayer(0);
                for (int k = (int)SupportPowerKind.VoltSurge; k < (int)SupportPowerKind.Count; k++)
                {
                    var kind = (SupportPowerKind)k;
                    w.Commanders.Grant(p, kind);
                    p.PowerReady[k] = true;
                    var e = Put(w, "id_ravager", 1, 50, 50); var mine = Put(w, "ca_sabre", 0, 48.5f, 50); mine.Hp *= 0.3f; Steps(w, 1); float mh = mine.Hp;
                    int units = w.UnitsOf(0).Count();
                    if (!w.Orders.LaunchPower(0, kind, e.Pos)) { Fail($"{kind} cannot be launched"); continue; }
                    Steps(w, 75);
                    bool ok = kind == SupportPowerKind.VeilShroud ? mine.CloakTimer > 0 : kind == SupportPowerKind.FieldRepair || kind == SupportPowerKind.WarBanner ? mine.Hp > mh : kind == SupportPowerKind.SystemTakeover ? e.Owner == 0 : kind == SupportPowerKind.ArmorDrop ? w.UnitsOf(0).Count() == units + 2 : e.Dead || e.Hp < e.MaxHp;
                    Check(ok, kind + " works");
                    foreach (var u in w.Units.Where(u => u.Pos.X > 30 && u.Pos.X < 66 && u.Pos.Y > 30 && u.Pos.Y < 66).ToList()) if (!u.Dead) w.Kill(u, 0);
                    w.Fires.Clear(); w.Field.State.Wrecks.Clear(); Steps(w, 1);
                }
            }

            Line("\n## Houses and salvage");
            {
                var w = Arena();
                var neutral = w.Players.First(q => q.IsNeutral);
                var house = w.SpawnBuilding("civ_house", neutral.Id, new Int2(48, 48));
                var squad = Enumerable.Range(0, 5).Select(i => Put(w, "ca_rifleman", 0, 44 + i * 0.8f, 46)).ToList();
                foreach (var s in squad) s.Stance = Stance.Aggressive;
                w.Orders.Garrison(squad.Select(s => s.Id), 0, house.Id); Steps(w, 120);
                Check(house.Garrison.Count == 4 && house.Owner == 0, "four of five riflemen fit in the house");
                var target = Put(w, "id_levy", 1, 49, 53);
                Steps(w, 60);
                Check(target.Hp < target.MaxHp || target.Dead, "they fire out of it");
                SaveCheck(w, "with a garrison");
                w.Orders.Evacuate(house.Id, 0); Steps(w, 2);
                Check(house.Garrison.Count == 0 && w.GetPlayer(house.Owner).IsNeutral && squad.All(s => !s.IsInside), "they leave again");
                w.Orders.Garrison(squad.Select(s => s.Id), 0, house.Id); Steps(w, 120);
                w.Kill(house, 0); Steps(w, 2);
                Check(squad.Count(s => !s.Dead && !s.IsInside) == 5, "the survivors get out when it falls");

                var apc = Put(w, "ca_stallion", 0, 40, 60, 1, 1); apc.Weapons.Clear();
                var shooter = Put(w, "ca_rifleman", 0, 40.8f, 61); shooter.Stance = Stance.Aggressive;
                w.Orders.Enter(new[] { shooter.Id }, 0, apc.Id); Steps(w, 30);
                var foe = Put(w, "id_levy", 1, 43, 60); Steps(w, 45);
                Check(shooter.IsInside && (foe.Dead || foe.Hp < foe.MaxHp), "infantry fire out of a Gun Carrier");

                var dead = Put(w, "ca_sabre", 0, 60, 40); w.Kill(dead, 0);
                Check(w.Field.State.Wrecks.Count == 1, "a dead tank leaves a wreck");
                var rav = Put(w, "id_ravager", 1, 62, 40); float dm = w.Combat.DamageMultOf(rav, rav.Weapons[0].Def);
                Steps(w, 45); w.Orders.Move(new[] { rav.Id }, 1, new Vec2(60, 40)); Steps(w, 60);
                Check(rav.Salvage == 1 && w.Combat.DamageMultOf(rav, rav.Weapons[0].Def) > dm && w.Field.State.Wrecks.Count == 0, "a Dominion tank improves its gun with it");
                w.Kill(rav, 0); var sab = Put(w, "ca_sabre", 0, 61, 40); float cr = w.GetPlayer(0).Credits;
                Steps(w, 45); w.Orders.Move(new[] { sab.Id }, 0, rav.Pos); Steps(w, 45);
                Check(w.GetPlayer(0).Credits >= cr + 100, "the Alliance gets money for one");
            }

            Line("\n## Storms, living aurite and other twists");
            {
                var w = Arena(Twist.Storms | Twist.LivingAurite | Twist.Darkness, FogMode.Explored);
                w.Field.State.NextStorm = 20;
                bool warned = false, started = false, ended = false; float clear = w.Field.SightFactor(false), dark = 1;
                var inf = Put(w, "ca_rifleman", 0, 40, 40); float hp = inf.Hp;
                int cell = w.Map.Index(40, 40); w.Map.Ore[cell] = 800; w.Map.OreKind[cell] = 1;
                int Covered() { int n = 0; for (int i = 0; i < w.Map.Ore.Length; i++) if (w.Map.OreKind[i] == 1 && w.Map.Ore[i] > 0) n++; return n; }
                int before = Covered();
                for (int i = 0; i < 15 * 70; i++)
                {
                    w.Step();
                    foreach (var e in w.Events) { warned |= e.Type == SimEventType.StormWarning; started |= e.Type == SimEventType.StormStarted; ended |= e.Type == SimEventType.StormEnded; }
                    if (w.Field.Storm) dark = w.Field.SightFactor(false);
                    w.Events.Clear();
                }
                Check(warned && started && ended && dark < clear, "a storm is announced, cuts sight and passes");
                Check(Covered() > before, $"the crystal grows ({before} to {Covered()} cells)");
                Check(inf.Hp < hp, "it hurts infantry");
            }

            Line("\n## Driving a unit");
            {
                var w = Arena();
                var t = Put(w, "ca_sabre", 0, 40, 40); t.Facing = t.TurretFacing = 0;
                var e = Put(w, "id_ravager", 1, 52, 40); e.Facing = 0;
                Check(w.Orders.Drive(t.Id, 0, true) && t.Driven, "a tank can be taken over");
                for (int i = 0; i < 60; i++) { w.Orders.Steer(t.Id, 0, new Vec2(52, 40), 1, 0, false); Steps(w, 1); }
                Check(t.Pos.X > 45 && Math.Abs(t.Pos.Y - 40) < 0.5f, "it drives forward");
                Check(e.Hp == e.MaxHp, "it does not fire on its own");
                float hp = e.Hp;
                for (int i = 0; i < 30; i++) { w.Orders.Steer(t.Id, 0, new Vec2(52, 40), 0, 0, true); Steps(w, 1); }
                Check(e.Hp < hp, "it fires where it aims");
                w.Orders.Move(new[] { t.Id }, 0, new Vec2(40, 60)); Steps(w, 5);
                Check(t.CurrentOrder.Type == OrderType.None, "orders to the army leave it alone");
                float f = t.Facing; for (int i = 0; i < 10; i++) { w.Orders.Steer(t.Id, 0, new Vec2(45, 60), 0, 1, false); Steps(w, 1); }
                Check(SMath.WrapAngle(t.Facing - f) < -0.2f && SMath.Abs(SMath.WrapAngle(t.TurretFacing - (new Vec2(45, 60) - t.Pos).Angle)) < 1.2f, "it turns right while the turret follows the aim");
                SaveCheck(w, "while driving");
                w.Orders.Drive(t.Id, 0, false); w.Orders.Move(new[] { t.Id }, 0, new Vec2(40, 60)); Steps(w, 90);
                Check(!t.Driven && Vec2.Distance(t.Pos, new Vec2(40, 60)) < 12, "after letting go it takes orders again");
                var man = Put(w, "ca_rifleman", 0, 55, 55); w.Orders.Drive(man.Id, 0, true);
                for (int i = 0; i < 30; i++) { w.Orders.Steer(man.Id, 0, new Vec2(55, 65), 0, 1, false); Steps(w, 1); }
                Check(man.Pos.X > 57 && !t.Driven, "a rifleman steps to the right while aiming");
                var heli = Put(w, "ca_hornet", 0, 45, 50); w.Orders.Drive(heli.Id, 0, true);
                for (int i = 0; i < 30; i++) { w.Orders.Steer(heli.Id, 0, new Vec2(60, 50), 1, 0, false); Steps(w, 1); }
                Check(heli.Pos.X > 50, "a helicopter can be flown");
                var jet = Put(w, "ca_falcon", 0, 45, 50);
                Check(!w.Orders.Drive(jet.Id, 0, true) && !jet.Driven, "a jet cannot");
            }
        }

        static void SaveCheck(World w, string label)
        {
            var bytes = SaveGame.Serialize(SaveGame.Capture(w, 0, SkirmishConfig.Default1v1(), AIDifficulty.Normal));
            var a = SaveGame.Restore(SaveGame.Deserialize(bytes));
            ulong saved = StateHash.Of(a);
            Check(saved == StateHash.Of(w), "saving and loading " + label + " changes nothing");
        }

        static void RunMapGen()
        {
            Line("\n## Generated maps");
            int count = 0, unfair = 0;
            var o0 = new RandomMapOptions { Theme = MapTheme.Winter, Water = 2, Ore = 1, Size = 2, FourPlayers = true, Seed = 1234567 };
            string code = RandomMap.CodeOf(RandomMap.MapId(o0));
            var back = RandomMap.Decode(code.ToLowerInvariant());
            Check(back != null && back.Theme == o0.Theme && back.Water == 2 && back.Ore == 1 && back.Size == 2 && back.FourPlayers && back.Seed == o0.Seed, "code " + code + " reads back the same");
            Check(RandomMap.Decode("ABCD-EFGH") == null && RandomMap.Decode("hello") == null && RandomMap.Decode("") == null, "nonsense is not a code");
            foreach (var four in new[] { false, true })
                for (int water = 0; water < 3; water++)
                    for (int size = 0; size < 3; size++)
                        for (int k = 0; k < 12; k++)
                        {
                            var o = new RandomMapOptions { FourPlayers = four, Size = size, Water = water, Ore = k % 3, Theme = (MapTheme)(k % 4), Seed = 991 * k + 77 * size + 13 * water + 5 };
                            var spec = RandomMap.Find(RandomMap.MapId(o));
                            var m = MapGenerator.Generate(spec);
                            count++;
                            bool fair = RandomMap.Fair(spec, m);
                            var w = new World(m, new GameSettings());
                            GameSetup.PlaceNeutrals(w, spec);
                            if (!fair) { unfair++; Fail($"map {RandomMap.CodeOf(spec.Id)} (4p {four}, water {water}, size {size}) is not fair"); }
                            if (w.Buildings.Count != spec.Neutrals.Count) Fail($"map {RandomMap.CodeOf(spec.Id)}: {spec.Neutrals.Count - w.Buildings.Count} buildings did not fit");
                            if (!spec.Neutrals.Any(n => n.DefId.StartsWith("deposit"))) Fail($"map {RandomMap.CodeOf(spec.Id)} has no deposit");
                            if (k == 0) Line($"  {RandomMap.CodeOf(spec.Id)} {spec.Name,-18} {spec.Width}x{spec.Height} 4p {four} water {water}: {string.Join(" ", spec.Neutrals.Select(n => n.DefId).Distinct())}");
                        }
            Line($"  {count} maps, {unfair} unfair");
        }

        static void RunModes()
        {
            Line("\n## Last Stand");
            foreach (var (map, waves) in new[] { ("twin_rivers", 4), (RandomMap.MapId(new RandomMapOptions { Seed = 42, FourPlayers = true }), 5) })
            {
                var c = SkirmishConfig.Default2v2(); c.MapId = map; c.Slots.RemoveRange(2, 2);
                c.Settings.Mode = GameMode.LastStand; c.Settings.Waves = waves; c.Settings.Seed = 5; c.Settings.Horde = AIDifficulty.Easy;
                foreach (var s in c.Slots) { s.Human = false; s.Difficulty = AIDifficulty.Hard; }
                var w = GameSetup.CreateSkirmish(c);
                int incoming = 0;
                var r = Run(w, 40 * 900, x => { return x.GameOver; });
                incoming = w.Field.State.Wave;
                if (r.Error != null) Fail(r.Error);
                foreach (var e in r.AIErrors) Fail(e);
                Check(incoming > 1 && w.GameOver, $"{map}: {incoming} waves came, winner team {w.WinningTeam} after {w.Time / 60:F0} min");
            }
            {
                var c = SkirmishConfig.Default1v1(); c.Slots.RemoveAt(1); c.Settings.Mode = GameMode.LastStand; c.Settings.StartBase = StartingBase.SmallBase;
                var w = GameSetup.CreateSkirmish(c);
                Run(w, 60 * 900, x => x.GameOver);
                Check(w.GameOver && w.WinningTeam != 0, $"an idle player loses in wave {w.Field.State.Wave}");
            }

            Line("\n## Soldier");
            {
                var c = SkirmishConfig.Default2v2(); c.Slots[0].Soldier = true; c.Settings.Seed = 9;
                var w = GameSetup.CreateSkirmish(c);
                var me = w.Players[0];
                Run(w, 200);
                var u = w.GetUnit(me.SoldierUnit);
                Check(u != null && w.BuildingsOf(0).Count() == 0 && !me.Defeated, "a soldier has one unit and no base");
                w.Kill(u, 0); Run(w, 200);
                Check(w.GetUnit(me.SoldierUnit) != null && me.SoldierUnit != u.Id, "it comes back");
                foreach (var b in w.BuildingsOf(1).ToList()) w.Kill(b, 0);
                foreach (var x in w.UnitsOf(1).ToList()) w.Kill(x, 0);
                foreach (var b in w.BuildingsOf(1).ToList()) w.Kill(b, 0);
                Run(w, 60);
                Check(me.Defeated && w.GameOver, "the soldier loses with the army");
            }

            Line("\n## War Run");
            foreach (var faction in Catalog.Playable)
            {
                var run = WarRun.Start(faction, 0, 777);
                while (!run.Complete && !run.Over)
                {
                    var c = run.NextBattle();
                    var w = GameSetup.CreateSkirmish(c);
                    int kept = run.Carried.Units.Count;
                    int have = w.UnitsOf(0).Count(u => u.Rank > 0);
                    if (have != kept) Fail($"battle {run.Stage}: {have} of {kept} veterans arrived");
                    foreach (var p in run.Carried.Powers) if (!w.GetPlayer(0).PowerOwned[p]) Fail($"battle {run.Stage}: power {(SupportPowerKind)p} is missing");
                    Run(w, 60);
                    var v = w.UnitsOf(0).First(u => u.IsArmed && Catalog.PathsOf(u.Def) != null); v.Rank = 2; v.PathChoice = 1;
                    run.Finish(w, 0, true);
                    if (!run.Complete)
                    {
                        if (run.Offers.Count != 3) Fail("no three rewards");
                        Line($"  battle {run.Won}: {c.MapId} {c.Slots[1].Difficulty} {c.Settings.Twists}; rewards {string.Join(", ", run.Offers.Select(x => x.Name))}");
                        run.Take(run.Won % 3);
                    }
                    // The run itself has to survive being written to disk.
                    using (var ms = new MemoryStream())
                    {
                        SimSerializer.Write(new BinaryWriter(ms), run, typeof(WarRun)); ms.Position = 0;
                        run = (WarRun)SimSerializer.Read(new BinaryReader(ms), typeof(WarRun));
                    }
                }
                Check(run.Won == WarRun.Battles, "a whole run can be won");
                run = WarRun.Start(faction, 1, 5); run.Finish(null, 0, false); bool second = !run.Over; run.Finish(null, 0, false);
                Check(second && run.Over, "the second defeat ends a run");
            }
        }

        /// <summary>Whole matches between computers on generated maps with all the optional rules, to see them use everything.</summary>
        static void RunAiFeatures()
        {
            Line("\n## Computer opponents with everything on");
            var used = new Dictionary<string, int>();
            void Count(string k) { used.TryGetValue(k, out int n); used[k] = n + 1; }
            for (int k = 0; k < 6; k++)
            {
                var o = new RandomMapOptions { FourPlayers = k % 3 == 2, Size = k % 2, Water = k % 3, Ore = 1 + k % 2, Theme = (MapTheme)(k % 4), Seed = 5000 + k * 17 };
                var c = o.FourPlayers ? SkirmishConfig.Default2v2() : SkirmishConfig.Default1v1();
                c.MapId = RandomMap.MapId(o); c.Spectator = true; c.Settings.Seed = 31 + k;
                c.Settings.Twists = k < 3 ? Twist.Storms | Twist.LivingAurite : Twist.None;
                foreach (var s in c.Slots) { s.Human = false; s.Difficulty = AIDifficulty.Hard; }
                var w = GameSetup.CreateSkirmish(c);
                string error = null;
                int t = 0;
                try
                {
                    for (; t < 45 * 900 && !w.GameOver; t++)
                    {
                        w.Step();
                        foreach (var e in w.Events)
                        {
                            if (e.Type == SimEventType.Hint && e.Text != null && e.Text.StartsWith("AI error") && error == null) error = e.Text;
                            if (e.Type == SimEventType.AbilityUsed) Count("ability " + e.Text);
                            if (e.Type == SimEventType.SupportPowerLaunched) Count("power " + e.Text);
                            if (e.Type == SimEventType.PathChosen || e.Type == SimEventType.Salvaged || e.Type == SimEventType.Garrisoned || e.Type == SimEventType.CommanderPoint || e.Type == SimEventType.DepositChanged || e.Type == SimEventType.StormStarted) Count(e.Type.ToString());
                            if (e.Type == SimEventType.UnitReady && (Catalog.Unit(e.Text).Deposit != DepositKind.None || Catalog.Unit(e.Text).Has(UnitAbility.Hero))) Count("unit " + e.Text);
                        }
                        w.Events.Clear();
                        if (t % 300 == 0) CheckInvariants(w);
                    }
                }
                catch (Exception ex) { error = ex.ToString(); }
                if (error != null) Fail(error);
                Line($"  {RandomMap.CodeOf(c.MapId)}: {Winner(w)} after {t / 900} min");
                if (!w.GameOver) Line("  note: no winner in 45 min");
            }
            foreach (var kv in used.OrderBy(x => x.Key)) Line($"    {kv.Key,-28} {kv.Value}");
            foreach (var must in new[] { "PathChosen", "Salvaged", "Garrisoned", "CommanderPoint", "DepositChanged", "StormStarted", "unit ca_hero", "unit id_hero" })
                if (!used.ContainsKey(must)) Fail("the computer never did: " + must);
        }
    }
}
