using System;
using System.Collections.Generic;
using R = RTS.Sim.BuildingRole;

namespace RTS.Sim
{
    public enum AbilityEffect
    {
        Blast,          // explosion at a point
        Shot,           // one heavy hit on an enemy
        Haste,          // faster for a while
        Smoke,          // friends nearby take less damage and are hard to pick out
        RapidFire,      // faster reloading
        DigIn,          // on/off: cannot move, longer range, tougher
        Charge,         // sprint that crushes light vehicles and infantry
        Cloak,          // hides friends nearby
        Rally,          // friends nearby fire faster and shrug off suppression
        Heal,           // repairs and heals friends nearby
        Reveal,         // lifts the fog at a point
        Tunnel,         // moves friends nearby to a point
        Mines,          // lays mines at a point
        Copies,         // projects copies of tanks
        Hack            // an enemy turret or vehicle changes sides for a while
    }

    public enum AbilityTarget { Self, Point, Enemy }

    /// <summary>An ability used with a button: heroes, promoted units and the special aurite vehicles have them.</summary>
    public class AbilityDef
    {
        public string Id, Name, Description;
        public AbilityEffect Effect;
        public AbilityTarget Target;
        public float Cooldown, Range, Radius, Damage, Duration;
    }

    /// <summary>One of the two directions a unit can take at its first promotion. The ability comes with the second.</summary>
    public class PathDef
    {
        public string Name, Description, Ability;
        public float Damage = 1f, Range = 1f, Speed = 1f, Taken = 1f, Sight;
        public bool Detects, CrushesLight, PassengersFire, HealsPassengers;
    }

    public class CommanderChoice
    {
        public string Name, Description;
        public string Perk;                     // a TechDef id, or
        public SupportPowerKind? Power;         // a support power
    }

    public class CommanderDef
    {
        public string Id, Name, Title, Description, Perk;
        public FactionId Faction;
        public CommanderChoice[][] Tiers;       // each tier: pick one of two
    }

    /// <summary>Content for promotions, abilities, heroes, special aurite, commanders and War Run rewards.</summary>
    public static partial class Catalog
    {
        public static readonly Dictionary<string, AbilityDef> Abilities = new Dictionary<string, AbilityDef>();
        public static readonly Dictionary<string, CommanderDef> Commanders = new Dictionary<string, CommanderDef>();
        static readonly Dictionary<string, PathDef[]> _paths = new Dictionary<string, PathDef[]>();

        /// <summary>Kill value a player needs for the first, second and third commander point.</summary>
        public static readonly float[] CommanderThresholds = { 2500, 7000, 14000 };

        public static AbilityDef Ability(string id) { EnsureBuilt(); return id != null && Abilities.TryGetValue(id, out var a) ? a : null; }
        public static CommanderDef Commander(string id) { EnsureBuilt(); return id != null && Commanders.TryGetValue(id, out var c) ? c : null; }

        public static List<CommanderDef> CommandersOf(FactionId f)
        {
            EnsureBuilt();
            var l = new List<CommanderDef>();
            foreach (var c in Commanders.Values) if (c.Faction == f) l.Add(c);
            return l;
        }

        /// <summary>The two promotion paths of a unit, or null if it has none.</summary>
        public static PathDef[] PathsOf(UnitDef u)
        {
            EnsureBuilt();
            if (u == null || u.Weapons.Count == 0 || u.Has(UnitAbility.Harvester) || u.Has(UnitAbility.Hero)) return null;
            if (_paths.TryGetValue((Factions[u.Faction].Precise ? "ca:" : "id:") + u.Model, out var p)) return p;
            if (_paths.TryGetValue(u.Model, out p)) return p;
            return _paths[u.Category.ToString()];
        }

        public static UnitDef HeroOf(FactionId f) { EnsureBuilt(); return Units[Factions[f].Prefix + "hero"]; }

        // ---------------------------------------------------------------- Units and deposits
        static UnitDef Act(this UnitDef u, params string[] abilities) { u.Actives.AddRange(abilities); return u; }

        static void BuildSpecialUnits()
        {
            var CA = FactionId.Alliance; var ID = FactionId.Dominion;
            var V = UnitCategory.Vehicle; var Ai = UnitCategory.Aircraft;

            // ---- Heroes
            Wp("hero_ca", "Aegis Twin Railgun", 78, 7f, 1.9f, ProjectileKind.Shell, "AP", GN, "railgun", speed: 60, burst: 2);
            Wp("hero_ca_aa", "Aegis Interceptors", 28, 7f, 1.6f, ProjectileKind.Missile, "AAMissile", A, "missile_aa", speed: 22, burst: 2);
            Wp("hero_id", "Tyrant 180mm Cannon", 220, 6.6f, 2.4f, ProjectileKind.Shell, "AP", GN, "cannon_huge", speed: 36, splash: 0.7f);
            Wp("hero_id_mg", "Tyrant Chainguns", 11, 5f, 0.25f, ProjectileKind.Hitscan, "HeavyBullet", GNA, "mg_heavy", suppression: 0.8f);
            var h = U("ca_hero", "Major Ilse Varga", CA, V, Locomotor.Tracked, 2200, 32, 1900, ArmorType.Heavy, 2.6f, 9f, R.Factory, 2, "tank_heavy",
                "Hero. Commands the Aegis prototype tank. Only one can be in the field.", "hero_ca", "hero_ca_aa").Ab(UnitAbility.Hero).Req(R.Radar).Prio(1.5f).Act("overcharge", "aegis", "precision");
            h.CanCrush = true;
            h = U("id_hero", "Warlord Korvin Drask", ID, V, Locomotor.Tracked, 2200, 32, 2590, ArmorType.Heavy, 2.2f, 8f, R.Factory, 2, "tank_heavy",
                "Hero. Rides the Tyrant assault tank. Only one can be in the field.", "hero_id", "hero_id_mg").Ab(UnitAbility.Hero).Req(R.Radar).Prio(1.5f).Act("onslaught", "warcry", "scorched");
            h.CanCrush = true;

            // ---- Volt aurite
            Wp("volt_drone", "Pulse Emitter", 30, 5f, 1.6f, ProjectileKind.Beam, "Arc", G, "arc", splash: 0.5f).EmpSeconds = 1.2f;
            Wp("volt_tank", "Chain Lightning Coil", 85, 5.2f, 2.2f, ProjectileKind.Beam, "Arc", GN, "arc").Chain = 3;
            U("ca_voltdrone", "Volt Drone", CA, Ai, Locomotor.Helicopter, 1100, 16, 380, ArmorType.Aircraft, 5f, 8f, R.Hangar, 2, "heli_attack",
                "Hovering drone whose pulses stall vehicles, with a gun against other aircraft. Needs a Volt deposit.", "volt_drone", "heli_ca_gun").Act("emp_burst").Deposit = DepositKind.Volt;
            U("id_volttank", "Voltaic Tank", ID, V, Locomotor.Tracked, 1250, 18, 690, ArmorType.Medium, 2.2f, 7f, R.Factory, 2, "aa_track",
                "Lightning jumps from the target to enemies close to it. Needs a Volt deposit.", "volt_tank").Act("overload").Deposit = DepositKind.Volt;
            // ---- Ember aurite
            Wp("ember_howitzer", "Thermite Shells", 95, 12f, 4.4f, ProjectileKind.Ballistic, "Flame", G, "artillery", splash: 1.5f, speed: 11, inacc: 0.7f, minRange: 3.5f, ff: true).BurnsGround = true;
            Wp("ember_bomb", "Firestorm Canister", 170, 1.5f, 0.7f, ProjectileKind.Bomb, "Flame", G, "bomb", splash: 2f, speed: 6, ff: true).BurnsGround = true;
            Weapons["ember_bomb"].AmmoCost = 1;
            U("ca_emberhowitzer", "Thermite Howitzer", CA, V, Locomotor.Tracked, 1300, 19, 360, ArmorType.Light, 2.0f, 7f, R.Factory, 2, "howitzer",
                "Long-range shells that leave the ground burning. Needs an Ember deposit.", "ember_howitzer").Act("thermite_salvo").Deposit = DepositKind.Ember;
            U("id_firebomber", "Firestorm Bomber", ID, Ai, Locomotor.Air, 1700, 22, 560, ArmorType.Aircraft, 6f, 8f, R.Hangar, 2, "bomber",
                "Lays a carpet of fire along its path. Needs an Ember deposit.", "ember_bomb").Deposit = DepositKind.Ember;
            Units["id_firebomber"].Ammo = 5;
            // ---- Veil aurite
            U("ca_veilcarrier", "Veil Projector", CA, V, Locomotor.Wheeled, 1100, 16, 380, ArmorType.Light, 3f, 7f, R.Factory, 2, "repair_truck",
                "Hides a whole tank group for a short time. Needs a Veil deposit.").Act("veil_field").Deposit = DepositKind.Veil;
            U("id_burrower", "Burrower", ID, V, Locomotor.Tracked, 1100, 16, 605, ArmorType.Medium, 2.4f, 7f, R.Factory, 2, "eng_carrier",
                "Digs a tunnel that takes the troops around it to another place. Needs a Veil deposit.").Act("tunnel").Deposit = DepositKind.Veil;
            Units["ca_voltdrone"].CruiseHeight = 3.5f; Units["id_firebomber"].CruiseHeight = 6f;
            foreach (var id in new[] { "id_volttank", "id_burrower" }) Units[id].CanCrush = true;

            Deposit("deposit_volt", "Volt Deposit", DepositKind.Volt, SupportPowerKind.VoltSurge, "Blue aurite humming with charge. Capture it with an engineer to unlock electric weapons.");
            Deposit("deposit_ember", "Ember Deposit", DepositKind.Ember, SupportPowerKind.EmberStorm, "Smouldering red aurite. Capture it with an engineer to unlock fire weapons.");
            Deposit("deposit_veil", "Veil Deposit", DepositKind.Veil, SupportPowerKind.VeilShroud, "Violet aurite that bends light. Capture it with an engineer to unlock stealth equipment.");

            Buildings["civ_house"].GarrisonSlots = 4; Buildings["civ_barn"].GarrisonSlots = 5; Buildings["civ_chapel"].GarrisonSlots = 6;
            Buildings["shelter_bunker"].GarrisonSlots = 5; Buildings["shelter_tower"].GarrisonSlots = 3; Buildings["shelter_block"].GarrisonSlots = 8;
            foreach (var b in Buildings.Values) if (b.GarrisonSlots > 0) b.Health = ShelterHealth;
        }

        /// <summary>Every building that infantry can fire out of takes the same punishment.</summary>
        public const int ShelterHealth = 900;

        static void Deposit(string id, string name, DepositKind kind, SupportPowerKind power, string desc)
        {
            var b = B(id, name, FactionId.Neutral, R.TechStructure, 0, 0, 1400, 2, 2, 0, 0, desc);
            b.Buildable = false; b.Model = "tech_derrick"; b.Deposit = kind; b.Power_Kind = power;
        }

        static void BuildSpecialPowers()
        {
            void P(SupportPowerKind k, string name, string desc, float charge, float radius, float damage, float warning, string warhead = "HE") =>
                Powers[k] = new SupportPowerDef { Kind = k, Name = name, Description = desc, ChargeTime = charge, Radius = radius, Damage = damage, WarningTime = warning, Warhead = warhead };
            P(SupportPowerKind.VoltSurge, "Volt Surge", "Lightning strikes an area and stalls vehicles for 8 seconds. Needs a Volt deposit.", 200, 4.5f, 140, 1.5f, "Arc");
            P(SupportPowerKind.EmberStorm, "Ember Storm", "Sets a wide area on fire. Needs an Ember deposit.", 220, 4.5f, 160, 2.5f, "Flame");
            P(SupportPowerKind.VeilShroud, "Veil Shroud", "Hides all your units in an area for 20 seconds. Needs a Veil deposit.", 200, 5.5f, 0, 0);
            P(SupportPowerKind.Airstrike, "Airstrike", "Three heavy bombs fall in a line.", 170, 2.4f, 420, 2.5f, "Bomb");
            P(SupportPowerKind.FieldRepair, "Field Repair", "Repairs and heals your units and buildings in an area by half.", 150, 5f, 0, 0);
            P(SupportPowerKind.ArmorDrop, "Armor Drop", "Two main battle tanks land anywhere you have explored.", 240, 2f, 0, 3);
        }

        // ---------------------------------------------------------------- Abilities and promotion paths
        static AbilityDef Abl(string id, string name, AbilityEffect e, AbilityTarget t, float cooldown, string desc, float range = 0, float radius = 0, float damage = 0, float duration = 0, string warhead = "HE")
        {
            var a = new AbilityDef { Id = id, Name = name, Effect = e, Target = t, Cooldown = cooldown, Description = desc, Range = range, Radius = radius, Damage = damage, Duration = duration };
            Abilities[id] = a;
            // Attacks are fired like any other weapon.
            if (e == AbilityEffect.Blast) Wp("abl_" + id, name, damage, range, 1, ProjectileKind.Ballistic, warhead, GN, range > 7 ? "artillery" : "grenade", splash: radius, speed: 14);
            if (e == AbilityEffect.Shot) Wp("abl_" + id, name, damage, range, 1, ProjectileKind.Rail, warhead, GN, "railgun");
            return a;
        }

        static AbilityDef Burns(this AbilityDef a) { Weapons["abl_" + a.Id].BurnsGround = true; return a; }
        static AbilityDef Emp(this AbilityDef a, float seconds) { Weapons["abl_" + a.Id].EmpSeconds = seconds; return a; }

        static void BuildAbilities()
        {
            var S = AbilityTarget.Self; var P = AbilityTarget.Point; var E = AbilityTarget.Enemy;
            // ---- Promoted units
            Abl("grenade", "Grenades", AbilityEffect.Blast, P, 18, "Throws grenades at a spot.", 5.5f, 1.4f, 90);
            Abl("flare", "Flare", AbilityEffect.Reveal, P, 30, "Lights up a distant area and shows hidden units.", 16f, 6f, 0, 12);
            Abl("sprint", "Sprint", AbilityEffect.Haste, S, 22, "Runs 60% faster for 6 seconds.", duration: 6);
            Abl("smoke", "Smoke and Speed", AbilityEffect.Smoke, S, 26, "Smoke halves the damage to friends nearby and gives a burst of speed.", radius: 2.6f, duration: 6);
            Abl("ap_shot", "Piercing Shot", AbilityEffect.Shot, E, 20, "One shot that goes through heavy armor.", 7.5f, 0, 260, 0, "Rail");
            Abl("ap_round", "Piercing Round", AbilityEffect.Shot, E, 18, "One armor-piercing round.", 7f, 0, 150, 0, "Rail");
            Abl("rapid", "Rapid Fire", AbilityEffect.RapidFire, S, 28, "Fires 60% faster for 7 seconds.", duration: 7);
            Abl("dig_in", "Dig In", AbilityEffect.DigIn, S, 3, "Digs in: 30% more range and less damage taken, but no movement. Move to pack up.");
            Abl("charge", "Ram", AbilityEffect.Charge, S, 24, "Charges for 5 seconds and crushes infantry and light vehicles.", duration: 5);
            Abl("cloak", "Vanish", AbilityEffect.Cloak, S, 32, "Turns invisible for 12 seconds, until it fires.", duration: 12);
            Abl("barrage", "Barrage", AbilityEffect.Blast, P, 30, "Saturates an area at long range.", 13f, 2.6f, 170);
            Abl("inferno", "Inferno", AbilityEffect.Blast, P, 24, "Sets an area on fire.", 6f, 2f, 90, 0, "Flame").Burns();
            Abl("emp_burst", "EMP Burst", AbilityEffect.Blast, P, 28, "Stalls vehicles in an area for 5 seconds.", 6f, 2.4f, 30, 0, "Arc").Emp(5f);
            Abl("triage", "Triage", AbilityEffect.Heal, S, 30, "Heals and repairs friends nearby.", radius: 3.5f, damage: 0.35f);
            // ---- Special aurite vehicles
            Abl("overload", "Overload", AbilityEffect.Blast, P, 26, "Discharges the coil into an area and stalls vehicles for 3 seconds.", 6f, 2.4f, 130, 0, "Arc").Emp(3f);
            Abl("thermite_salvo", "Thermite Salvo", AbilityEffect.Blast, P, 30, "A salvo that burns a wide area.", 12f, 3f, 130, 0, "Flame").Burns();
            Abl("veil_field", "Veil Field", AbilityEffect.Cloak, S, 35, "Hides every friendly unit nearby for 16 seconds, until it fires.", radius: 5f, duration: 16);
            Abl("tunnel", "Tunnel", AbilityEffect.Tunnel, P, 45, "Takes up to 12 friendly ground units nearby to a place you have explored.", 40f, 3.5f);
            Abl("mines", "Lay Mines", AbilityEffect.Mines, P, 40, "Lays five hidden mines that go off under enemy troops and vehicles.", 2f, 1.3f);
            Abl("decoys", "Projection", AbilityEffect.Copies, S, 50, "Projects four copies of tanks for 40 seconds. They do no damage, but the enemy cannot tell.", duration: TrickSystem.CopyTime);
            Abl("hack", "Hack", AbilityEffect.Hack, E, 40, "Takes over an enemy turret or vehicle for 20 seconds. Heroes and champions resist.", 6.5f, duration: TrickSystem.HackTime);
            // ---- Heroes
            Abl("overcharge", "Overcharge Shot", AbilityEffect.Shot, E, 15, "Both railguns fire at full power.", 8.5f, 0, 520, 0, "Rail");
            Abl("aegis", "Aegis Screen", AbilityEffect.Smoke, S, 30, "Halves the damage to every friend nearby for 9 seconds.", radius: 4.5f, duration: 9);
            Abl("precision", "Precision Strike", AbilityEffect.Blast, P, 50, "Calls guided shells on a distant spot.", 15f, 2.8f, 420, 0, "Bomb");
            Abl("onslaught", "Onslaught", AbilityEffect.Charge, S, 26, "Charges for 6 seconds and crushes infantry and light vehicles.", duration: 6);
            Abl("warcry", "War Cry", AbilityEffect.Rally, S, 35, "Friends nearby fire 60% faster for 10 seconds.", radius: 5f, duration: 10);
            Abl("scorched", "Scorched Earth", AbilityEffect.Blast, P, 45, "Mortars set a wide area on fire.", 11f, 3.2f, 260, 0, "Flame").Burns();

            PathDef D(string name, string desc, string ability, float dmg = 1f, float range = 1f, float speed = 1f, float taken = 1f, float sight = 0, bool detects = false) =>
                new PathDef { Name = name, Description = desc, Ability = ability, Damage = dmg, Range = range, Speed = speed, Taken = taken, Sight = sight, Detects = detects };
            void Pair(string key, PathDef a, PathDef b) => _paths[key] = new[] { a, b };
            Pair("inf_rifle", D("Grenadier", "+10% damage.", "grenade", dmg: 1.1f), D("Scout", "Sees farther and spots hidden units.", "flare", speed: 1.08f, sight: 3, detects: true));
            Pair("inf_heavy", D("Bastion", "Takes 15% less damage.", "dig_in", taken: 0.85f), D("Suppressor", "+10% range.", "rapid", range: 1.1f));
            Pair("inf_at", D("Tank Hunter", "+12% damage.", "ap_round", dmg: 1.12f), D("Ambusher", "+15% speed.", "smoke", speed: 1.15f));
            Pair("inf_aa", D("Longbow", "+15% range.", "rapid", range: 1.15f), D("Ranger", "Sees farther and moves faster.", "sprint", speed: 1.12f, sight: 2, detects: true));
            Pair("inf_flame", D("Firestarter", "+10% damage.", "inferno", dmg: 1.1f), D("Juggernaut", "Takes 20% less damage.", "sprint", taken: 0.8f));
            Pair("inf_sniper", D("Deadeye", "+10% range.", "ap_round", range: 1.1f), D("Ghost", "+20% speed.", "cloak", speed: 1.2f));
            Pair("inf_elite", D("Raider", "+12% damage.", "grenade", dmg: 1.12f), D("Saboteur", "+15% speed.", "cloak", speed: 1.15f));
            Pair("inf_specialist", D("Striker", "+12% damage.", "emp_burst", dmg: 1.12f), D("Spotter", "Sees much farther and spots hidden units.", "flare", sight: 3, detects: true));
            Pair("scout", D("Raider", "+12% damage.", "sprint", dmg: 1.12f), D("Recon", "Sees farther and spots hidden units.", "flare", sight: 3, detects: true));
            Pair("ca:tank_mbt", D("Hunter", "+10% damage.", "ap_shot", dmg: 1.1f), D("Vanguard", "+12% speed.", "smoke", speed: 1.12f));
            var ram = D("Ram", "Crushes light vehicles, 10% tougher.", "charge", taken: 0.9f); ram.CrushesLight = true;
            Pair("id:tank_mbt", D("Siege", "+8% range.", "dig_in", range: 1.08f), ram);
            Pair("tank_heavy", D("Breaker", "+10% damage.", "ap_shot", dmg: 1.1f), D("Bulwark", "Takes 12% less damage.", "dig_in", taken: 0.88f));
            Pair("td", D("Hunter", "+10% damage.", "ap_shot", dmg: 1.1f), D("Ghost", "+12% speed.", "cloak", speed: 1.12f));
            var arty = new[] { D("Battery", "+10% damage.", "barrage", dmg: 1.1f), D("Longshot", "+8% range.", "dig_in", range: 1.08f) };
            _paths["mlrs"] = arty; _paths["howitzer"] = arty; _paths["siege"] = arty;
            Pair("aa_track", D("Interceptor", "+12% range.", "rapid", range: 1.12f), D("Guardian", "Takes 15% less damage.", "smoke", taken: 0.85f));
            var gun = D("Gun Carrier", "Infantry fire from inside.", "rapid"); gun.PassengersFire = true;
            var med = D("Medevac", "Heals the infantry it carries.", "triage", speed: 1.08f); med.HealsPassengers = true;
            Pair("apc", gun, med);
            Pair("flame_tank", D("Inferno", "+10% damage.", "inferno", dmg: 1.1f), ram);
            Pair("Infantry", D("Assault", "+10% damage.", "grenade", dmg: 1.1f), D("Runner", "+12% speed.", "sprint", speed: 1.12f));
            Pair("Vehicle", D("Gunner", "+10% damage.", "rapid", dmg: 1.1f), D("Guardian", "Takes 12% less damage.", "smoke", taken: 0.88f));
            Pair("Aircraft", D("Ace", "+12% damage.", "rapid", dmg: 1.12f), D("Evader", "Takes 15% less damage.", "sprint", taken: 0.85f, speed: 1.08f));
            Pair("Naval", D("Gunner", "+10% range.", "rapid", range: 1.1f), D("Guardian", "Takes 12% less damage.", "smoke", taken: 0.88f));
        }

        // ---------------------------------------------------------------- Commanders and War Run upgrades
        static TechDef Perk(string id, string name, string desc, params TechEffect[] fx)
        {
            // Perks work like finished research. They belong to no faction, so they never appear in the research tab.
            var t = new TechDef { Id = id, Name = name, Faction = FactionId.Neutral, Description = desc, ResearchedAt = R.TechCenter };
            t.Effects.AddRange(fx);
            Techs[id] = t;
            return t;
        }

        public static readonly string[] RunPerks = { "perk_plating", "perk_shells", "perk_engines", "perk_drill", "perk_barracks", "perk_logistics", "perk_drills", "perk_optics", "perk_wings" };

        static void BuildCommanders()
        {
            var I = UnitCategory.Infantry; var V = UnitCategory.Vehicle; var Ai = UnitCategory.Aircraft;
            Perk("perk_plating", "Extra Plating", "Vehicles have 10% more health.", new TechEffect(TechEffectKind.HealthMult, 1.10f, V));
            Perk("perk_shells", "Better Shells", "Vehicles do 10% more damage.", new TechEffect(TechEffectKind.DamageMult, 1.10f, V));
            Perk("perk_engines", "Tuned Engines", "Vehicles are 12% faster.", new TechEffect(TechEffectKind.SpeedMult, 1.12f, V));
            Perk("perk_drill", "Weapons Drill", "Infantry do 12% more damage.", new TechEffect(TechEffectKind.DamageMult, 1.12f, I));
            Perk("perk_barracks", "Cheap Recruits", "Infantry cost 15% less.", new TechEffect(TechEffectKind.CostMult, 0.85f, I));
            Perk("perk_logistics", "Supply Lines", "Everything is built 12% faster.", new TechEffect(TechEffectKind.ProductionSpeed, 1.12f));
            Perk("perk_drills", "Sharper Drills", "Harvesters work 15% faster.", new TechEffect(TechEffectKind.HarvestRate, 1.15f));
            Perk("perk_optics", "Field Optics", "Infantry have 8% more range and see 15% farther.", new TechEffect(TechEffectKind.RangeMult, 1.08f, I), new TechEffect(TechEffectKind.SightMult, 1.15f, I));
            Perk("perk_wings", "Flight School", "Aircraft do 12% more damage.", new TechEffect(TechEffectKind.DamageMult, 1.12f, Ai));

            CommanderChoice K(string perk) => new CommanderChoice { Name = Techs[perk].Name, Description = Techs[perk].Description, Perk = perk };
            CommanderChoice W(SupportPowerKind p) => new CommanderChoice { Name = Powers[p].Name, Description = Powers[p].Description, Power = p };
            void Cmd(string id, FactionId f, string name, string title, string desc, string perk, params CommanderChoice[] c) =>
                Commanders[id] = new CommanderDef { Id = id, Faction = f, Name = name, Title = title, Description = desc, Perk = perk, Tiers = new[] { new[] { c[0], c[1] }, new[] { c[2], c[3] }, new[] { c[4], c[5] } } };
            Cmd("ca_armor", FactionId.Alliance, "General Holt", "Armor", "Tanks that move fast and hit hard.", "perk_engines",
                K("perk_plating"), K("perk_shells"), W(SupportPowerKind.FieldRepair), W(SupportPowerKind.Airstrike), K("perk_logistics"), W(SupportPowerKind.ArmorDrop));
            Cmd("ca_air", FactionId.Alliance, "Marshal Okoye", "Air and recon", "Sees more and strikes from above.", "perk_wings",
                W(SupportPowerKind.Airstrike), W(SupportPowerKind.SkyeyeReveal), K("perk_optics"), K("perk_drills"), W(SupportPowerKind.EmpPulse), W(SupportPowerKind.Paradrop));
            Cmd("id_steel", FactionId.Dominion, "Marshal Brannik", "Heavy armor", "Slow, thick and hard to stop.", "perk_plating",
                K("perk_shells"), K("perk_engines"), W(SupportPowerKind.FieldRepair), W(SupportPowerKind.Bombardment), K("perk_logistics"), W(SupportPowerKind.ArmorDrop));
            Cmd("id_horde", FactionId.Dominion, "Commissar Yelena Dray", "Massed infantry", "More soldiers than you have bullets.", "perk_barracks",
                K("perk_drill"), K("perk_drills"), W(SupportPowerKind.Paradrop), W(SupportPowerKind.FieldRepair), K("perk_optics"), W(SupportPowerKind.Bombardment));
            Cmd("fm_hills", FactionId.Militia, "Old Tamsin", "Ambush", "Knows every cave in the hills.", "perk_optics",
                K("perk_barracks"), K("perk_drill"), W(SupportPowerKind.Paradrop), W(SupportPowerKind.FieldRepair), K("perk_logistics"), W(SupportPowerKind.EmberStorm));
            Cmd("fm_wheels", FactionId.Militia, "Red Orrin", "Raiders", "If it has wheels, he can use it.", "perk_engines",
                K("perk_shells"), K("perk_drills"), W(SupportPowerKind.Airstrike), W(SupportPowerKind.SkyeyeReveal), K("perk_plating"), W(SupportPowerKind.ArmorDrop));
            Cmd("mc_stage", FactionId.Mirror, "Madame Vesper", "Illusion", "You are looking at the wrong army.", "perk_logistics",
                K("perk_optics"), K("perk_engines"), W(SupportPowerKind.VeilShroud), W(SupportPowerKind.FieldRepair), K("perk_shells"), W(SupportPowerKind.EmpPulse));
            Cmd("mc_cipher", FactionId.Mirror, "Doctor Quill", "Signals", "Your computers already work for him.", "perk_drills",
                K("perk_plating"), K("perk_wings"), W(SupportPowerKind.SkyeyeReveal), W(SupportPowerKind.Airstrike), K("perk_logistics"), W(SupportPowerKind.VoltSurge));
            Cmd("wl_shield", FactionId.Warlords, "Lord Hakon", "The Shield", "His champions come home.", "perk_plating",
                K("perk_drills"), K("perk_logistics"), W(SupportPowerKind.FieldRepair), W(SupportPowerKind.SkyeyeReveal), K("perk_shells"), W(SupportPowerKind.WarBanner));
            Cmd("wl_sword", FactionId.Warlords, "Lady Morrigan", "The Sword", "First in, last out.", "perk_shells",
                K("perk_engines"), K("perk_drill"), W(SupportPowerKind.Airstrike), W(SupportPowerKind.FieldRepair), K("perk_plating"), W(SupportPowerKind.Bombardment));
        }
    }
}
