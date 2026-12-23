using System;
using System.Collections.Generic;
using R = RTS.Sim.BuildingRole;

namespace RTS.Sim
{
    /// <summary>
    /// The Free Militia, the Mirror Corps and the Warlords. Each starts from the numbers of one of the two older sides and
    /// changes them, so that a balance fix there reaches all of them. What makes them different is in TrickSystem.
    /// </summary>
    public static partial class Catalog
    {
        /// <summary>The sides that can be played, in menu order.</summary>
        public static readonly FactionId[] Playable = { FactionId.Alliance, FactionId.Dominion, FactionId.Militia, FactionId.Mirror, FactionId.Warlords };

        public static bool IsPlayable(FactionId f) => Array.IndexOf(Playable, f) >= 0;

        /// <summary>The side after this one in the menus.</summary>
        public static FactionId NextPlayable(FactionId f, int step = 1) => Playable[(Array.IndexOf(Playable, f) + step + Playable.Length) % Playable.Length];

        // ---------------------------------------------------------------- Copying definitions
        static string WeaponNoun(WeaponDef w)
        {
            switch (w.Projectile)
            {
                case ProjectileKind.Missile: return (w.Targets & ~TargetLayer.Air) == 0 ? "Air Defense Missiles" : "Rockets";
                case ProjectileKind.Bomb: return "Bombs";
                case ProjectileKind.Flame: return "Fire Projector";
                case ProjectileKind.Torpedo: return "Torpedoes";
                case ProjectileKind.Rail: return "Rail Gun";
                case ProjectileKind.Beam: return "Beam Emitter";
                case ProjectileKind.Ballistic: return "Artillery Gun";
                case ProjectileKind.Shell: return "Cannon";
                default: return w.Warhead == "Flak" ? "Flak Gun" : "Gun";
            }
        }

        static string CopyWeapon(string from, string owner, string ownerName, float damage, float range)
        {
            var s = Weapons[from];
            string id = from + "@" + owner;
            Weapons[id] = new WeaponDef
            {
                Id = id, Name = ownerName + " " + WeaponNoun(s), Damage = s.Damage * damage, Range = s.Range * range, MinRange = s.MinRange, Cooldown = s.Cooldown, Clip = s.Clip,
                ReloadTime = s.ReloadTime, Burst = s.Burst, Projectile = s.Projectile, ProjectileSpeed = s.ProjectileSpeed, Splash = s.Splash, Inaccuracy = s.Inaccuracy,
                Warhead = s.Warhead, Targets = s.Targets, FriendlyFire = s.FriendlyFire, Suppression = s.Suppression, BurnsGround = s.BurnsGround, EmpSeconds = s.EmpSeconds,
                Sound = s.Sound, RequiresPower = s.RequiresPower, Turreted = s.Turreted, AmmoCost = s.AmmoCost, Chain = s.Chain
            };
            return id;
        }

        /// <summary>A unit made from another side's unit. Numbers are factors; tech requirements and buttons are not taken over.</summary>
        static UnitDef From(string source, string id, FactionId f, string name, string desc, float cost = 1f, float hp = 1f, float dmg = 1f, float speed = 1f, float range = 1f)
        {
            var s = Units[source];
            // Whole-side adjustments, found by letting the computers play each other (HeadlessSim sides).
            if (s.Category != UnitCategory.Naval && f == FactionId.Militia) { hp *= 1.15f; dmg *= 1.15f; cost *= 0.92f; }
            if (s.Category != UnitCategory.Naval && f == FactionId.Mirror) { hp *= 1.12f; dmg *= 1.1f; cost *= 0.95f; }
            var u = new UnitDef
            {
                Id = id, Name = name, Faction = f, Category = s.Category, Locomotor = s.Locomotor, Description = desc, Cost = (int)(s.Cost * cost / 5f + 0.5f) * 5,
                BuildTime = s.BuildTime * (0.5f + 0.5f * cost), Health = (float)Math.Round(s.Health * hp), Armor = s.Armor, Speed = s.Speed * speed, TurnRate = s.TurnRate, Sight = s.Sight,
                Radius = s.Radius, ProducedAt = s.ProducedAt, Tier = s.Tier, TransportCapacity = s.TransportCapacity, TransportVehicles = s.TransportVehicles, Ammo = s.Ammo,
                HarvestCapacity = s.HarvestCapacity, HarvestRate = s.HarvestRate, HealRate = s.HealRate, TargetPriority = s.TargetPriority, Crushable = s.Crushable, CanCrush = s.CanCrush,
                Model = s.Model, Voice = s.Voice, Hotkey = s.Hotkey, CruiseHeight = s.CruiseHeight, DeploysInto = s.DeploysInto, Deposit = s.Deposit
            };
            u.Prerequisites.AddRange(s.Prerequisites);
            u.Abilities.AddRange(s.Abilities);
            foreach (var w in s.Weapons) u.Weapons.Add(w == "c4" ? w : CopyWeapon(w, id, name, dmg, range));
            Units[id] = u;
            return u;
        }

        static UnitDef No(this UnitDef u, params UnitAbility[] a) { foreach (var x in a) u.Abilities.Remove(x); return u; }
        static UnitDef At(this UnitDef u, R where, int tier, params R[] more)
        {
            u.ProducedAt = where; u.Tier = tier; u.Prerequisites.Clear(); u.Prerequisites.Add(where); u.Prerequisites.AddRange(more);
            return u;
        }

        /// <summary>Copies every building of an older side. Names are given in the order of RoleOrder.</summary>
        static void CopyBuildings(string from, string to, FactionId f, float cost, float hp, float defenseDamage, string[] names)
        {
            var keys = new[] { "hq", "power", "refinery", "silo", "barracks", "factory", "radar", "repair", "hangar", "shipyard", "techcenter", "advbarracks", "advfactory", "advhangar",
                "advshipyard", "advpower", "lab", "comm", "superweapon", "special", "countermeasure", "mgbunker", "aiturret", "avturret", "aadefense", "artillery", "wall", "gate" };
            if (names.Length != keys.Length) throw new InvalidOperationException("Building names of " + f + " do not fit.");
            for (int i = 0; i < keys.Length; i++)
            {
                var s = Buildings[from + keys[i]];
                var b = new BuildingDef
                {
                    Id = to + keys[i], Name = names[i], Faction = f, Role = s.Role, Description = s.Description, Cost = (int)(s.Cost * cost / 10f + 0.5f) * 10, BuildTime = s.BuildTime,
                    Health = (float)Math.Round(s.Health * hp), Armor = s.Armor, Width = s.Width, Height = s.Height, Power = s.Power, Sight = s.Sight, Tier = s.Tier, Storage = s.Storage,
                    OnWater = s.OnWater, Rotatable = s.Rotatable, RequiresPowerToFire = s.RequiresPowerToFire, Model = s.Model, Capturable = s.Capturable, Power_Kind = s.Power_Kind,
                    PowerCharge = s.PowerCharge, DetectRadius = s.DetectRadius, RevealRadius = s.RevealRadius, Docks = s.Docks, Selectable = s.Selectable, Buildable = s.Buildable,
                    AntiSuperweapon = s.AntiSuperweapon, CountermeasureRadius = s.CountermeasureRadius, Hotkey = s.Hotkey
                };
                b.Prerequisites.AddRange(s.Prerequisites);
                foreach (var w in s.Weapons) b.Weapons.Add(CopyWeapon(w, b.Id, b.Name, defenseDamage, 1f));
                Buildings[b.Id] = b;
            }
        }

        static TechDef CopyTech(string from, string id, FactionId f, string name)
        {
            var s = Techs[from];
            var t = T(id, name, f, s.Cost, s.ResearchTime, s.ResearchedAt, s.Tier, s.Description, s.Effects.ToArray());
            t.Prerequisites.Clear(); t.Prerequisites.AddRange(s.Prerequisites);
            return t;
        }

        static void Ships(string from, string to, FactionId f, float cost, float hp, float dmg, params string[] n)
        {
            bool ca = from == "ca_";
            var src = ca ? new[] { "ca_swift", "ca_barracuda", "ca_vigilant", "ca_sovereign", "ca_tempest", "ca_pelican", "ca_haven" }
                         : new[] { "id_pike", "id_hydra", "id_bastion", "id_monarch", "id_scourge", "id_barge", "id_tender" };
            var ids = new[] { "patrol", "sub", "destroyer", "battleship", "cruiser", "lst", "tender" };
            for (int i = 0; i < src.Length; i++) From(src[i], to + ids[i], f, n[i], Units[src[i]].Description, cost, hp, dmg);
        }

        static void BuildNewFactions()
        {
            void P(SupportPowerKind k, string name, string desc, float charge, float radius, float warning) =>
                Powers[k] = new SupportPowerDef { Kind = k, Name = name, Description = desc, ChargeTime = charge, Radius = radius, WarningTime = warning };
            P(SupportPowerKind.TunnelRaid, "Tunnel Raid", "Ten fighters dig their way up anywhere you have explored.", 190, 2f, 2.5f);
            P(SupportPowerKind.SystemTakeover, "System Takeover", "Enemy turrets and vehicles in an area fight for you for 15 seconds. Heroes and champions resist.", 260, 4f, 1.5f);
            P(SupportPowerKind.WarBanner, "War Banner", "Your units in an area are healed by half and fire 60% faster for 15 seconds.", 200, 5.5f, 0);
            BuildMilitia();
            BuildMirror();
            BuildWarlords();
        }

        // ---------------------------------------------------------------- Free Militia: ambush and sabotage
        static void BuildMilitia()
        {
            var F = FactionId.Militia;
            CopyBuildings("id_", "fm_", F, 0.9f, 0.85f, 0.9f, new[] {
                "Town Hall", "Diesel Generators", "Ore Yard", "Hidden Cache", "Meeting House", "Chop Shop", "Radio Mast", "Roadside Garage", "Dirt Airstrip", "Fishing Dock", "Planning Cellar",
                "Hunting Lodge", "Scrap Works", "Barnstormer Field", "Smugglers' Harbor", "Stolen Reactor", "Tinkers' Barn", "Runner Network", "Quarry Rocket", "Hilltop Battery", "Jammer Van Park",
                "Sandbag Nest", "Burner Trap", "Dug-in Gun", "Rooftop Flak", "Mortar Pit", "Scrap Wall", "Farm Gate" });
            Buildings["fm_comm"].Power_Kind = SupportPowerKind.TunnelRaid;
            Buildings["fm_comm"].Description = "Detects cloaked units and enables the Tunnel Raid.";
            var tunnel = B("fm_tunnel", "Tunnel Entrance", F, R.Tunnel, 350, 9, 500, 2, 2, 0, 1, "Right-click one with infantry or light vehicles: they go in at the nearest entrance and come out here. Can be dug anywhere next to your own troops.", R.Barracks);
            tunnel.Model = "tunnel"; tunnel.Capturable = false; tunnel.Hotkey = "T";
            foreach (var (id, real, name) in new[] { ("fm_fake_factory", "fm_factory", "Fake Chop Shop"), ("fm_fake_lab", "fm_lab", "Fake Laboratory") })
            {
                var r = Buildings[real];
                var b = B(id, name, F, R.Decoy, 200, 6, 350, r.Width, r.Height, 0, 1, "An empty shell. To the enemy it looks like the real thing, and it is packed with explosives.", R.Barracks);
                b.Model = r.Model; b.LooksLike = real; b.Capturable = false;
            }

            From("id_levy", "fm_fighter", F, "Fighter", "Cheap volunteer. Hides when standing still, and the first shot from hiding does 50% more damage.", 0.9f, 0.9f).Ab(UnitAbility.Ambush);
            From("id_ironclad", "fm_gunner", F, "Gun Team", "Machine gun crew that waits in hiding.", 0.85f, 0.75f).Ab(UnitAbility.Ambush);
            From("id_breacher", "fm_rocketeer", F, "Rocketeer", "Homemade rockets against vehicles. Most dangerous from hiding.", 0.9f, 0.9f).Ab(UnitAbility.Ambush);
            From("ca_skyguard", "fm_stinger", F, "Sky Watcher", "Stolen launcher against aircraft.", 0.8f, 0.9f, 0.9f).Ab(UnitAbility.Ambush);
            From("id_sapper", "fm_saboteur", F, "Saboteur", "Captures and repairs buildings, rebuilds bridges and lays mines.").Act("mines");
            From("id_surgeon", "fm_medic", F, "Country Doctor", "Heals nearby friendly infantry.", 0.9f);
            From("id_pyre", "fm_molotov", F, "Firebomber", "Throws burning bottles at anything close.", 0.8f, 0.8f, 1f, 1.1f).At(R.Barracks, 2, R.Radar);
            From("id_hunter", "fm_poacher", F, "Poacher", "Patient sniper. Hidden while standing still.", 0.9f, 0.9f);
            var hij = From("id_arc", "fm_hijacker", F, "Hijacker", "Sneaks up on an enemy vehicle and drives it away for good. Hidden until it fires. Heroes and champions cannot be stolen.", 1.1f, 0.75f, 1f, 1.45f)
                .No(UnitAbility.EmpShot).Ab(UnitAbility.Hijack, UnitAbility.Stealth).At(R.Barracks, 2, R.Radar);
            hij.Weapons.Clear(); hij.Weapons.Add("pistol_id"); hij.Hotkey = "J";
            From("id_blackguard", "fm_ghost", F, "Ghost of the Hills", "Legendary raider with demolition charges. Hidden until it fires.", 0.95f, 0.8f, 1f, 1.1f).Ab(UnitAbility.Stealth).Tech("fm_ghost_program");

            From("id_jackal", "fm_technical", F, "Technical", "Pickup truck with a heavy machine gun. Fast and cheap.", 0.85f, 0.75f, 1f, 1.15f);
            From("id_ravager", "fm_patchwork", F, "Patchwork Tank", "Rebuilt from three wrecks. Cheap, and there are many of them.", 0.8f, 0.88f, 0.95f, 1.05f);
            var bomb = From("id_jackal", "fm_carbomb", F, "Car Bomb", "Drives up to its target and blows itself up.", 1.0f, 0.95f, 1f, 1.1f);
            bomb.Model = "convoy_truck"; bomb.Hotkey = null; bomb.Weapons.Clear(); bomb.Weapons.Add("car_bomb"); bomb.Ab(UnitAbility.Kamikaze).At(R.Factory, 2, R.Radar);
            Wp("car_bomb", "Explosives", 420, 1.1f, 1f, ProjectileKind.Hitscan, "HE", GN, "c4", splash: 2.2f);
            var truck = From("id_bulldog", "fm_smuggler", F, "Smuggler Truck", "Carries 8 infantry, who can fire from it.", 0.85f, 0.75f, 1f, 1.1f); truck.TransportCapacity = 8; truck.FiringPorts = true;
            From("id_hailstorm", "fm_firecracker", F, "Firecracker", "Rows of homemade rockets on a truck.", 0.85f, 0.9f, 0.9f);
            From("id_anvil", "fm_barngun", F, "Barn Gun", "Old field gun on tracks.", 0.85f, 0.85f, 0.9f);
            From("id_thresher", "fm_flaktruck", F, "Flak Tractor", "Four flak barrels on farm tracks.", 0.85f, 0.8f, 0.95f);
            From("id_spike", "fm_ambushgun", F, "Ambush Gun", "Low gun carrier that hides when standing still. The first shot from hiding does 50% more damage.", 0.95f, 0.8f).Ab(UnitAbility.Ambush);
            From("id_hellbrand", "fm_burner", F, "Burner", "Fuel tanker with a flame gun.", 0.85f, 0.8f);
            From("id_behemoth", "fm_oldthunder", F, "Old Thunder", "The biggest wreck that still runs.", 0.8f, 0.78f, 0.9f);
            From("id_foundry", "fm_wagon", F, "Settlers' Wagon", "Deploys into a Town Hall.").DeploysInto = "fm_hq";
            From("id_hauler", "fm_hauler", F, "Ore Tractor", "Farm tractor that collects ore.", 0.9f, 0.8f, 1f, 1.1f);
            From("id_wrench", "fm_tinker", F, "Tinker Truck", "Field repair truck.", 0.9f, 0.9f);
            From("id_volttank", "fm_volt", F, "Lightning Cart", "Lightning jumps to enemies close to the target. Needs a Volt deposit.", 0.9f, 0.85f, 0.95f).Act("overload");
            From("ca_emberhowitzer", "fm_ember", F, "Still on Tracks", "Shells full of burning spirits. Needs an Ember deposit.", 0.9f, 0.85f, 0.95f).Act("thermite_salvo");
            From("id_burrower", "fm_veil", F, "Digger", "Digs a tunnel that takes the troops around it to another place. Needs a Veil deposit.", 0.9f, 0.9f).Act("tunnel");

            From("id_vulture", "fm_duster", F, "Crop Duster", "Armed farm plane against air and ground targets.", 0.8f, 0.8f, 0.9f);
            From("id_harrow", "fm_dragonfly", F, "Patched Gunship", "Salvaged helicopter with a chin gun and door guns.", 0.85f, 0.82f, 0.92f);
            From("id_leviathan", "fm_barrel", F, "Barrel Bomber", "Old freighter that rolls bombs out of the back.", 0.85f, 0.82f, 0.95f);
            From("id_raven", "fm_kite", F, "Spotter Plane", "Unarmed scout plane. Detects cloaked units.", 0.85f, 0.9f);
            From("id_ox", "fm_freighter", F, "Bush Freighter", "Carries 8 infantry.", 0.85f, 0.85f);
            Ships("id_", "fm_", F, 0.87f, 0.85f, 0.95f, "Armed Trawler", "Smuggler Sub", "Harbor Raider", "Stolen Battleship", "Rocket Freighter", "River Ferry", "Dock Tender");

            Wp("hero_fm", "Sol's Long Gun", 205, 6.8f, 2.3f, ProjectileKind.Shell, "AP", GN, "cannon_huge", speed: 40, splash: 0.6f);
            Wp("hero_fm_mg", "Sol's Door Guns", 11, 5.2f, 0.25f, ProjectileKind.Hitscan, "HeavyBullet", GNA, "mg_heavy", suppression: 0.8f);
            var h = U("fm_hero", "Captain Rhea Sol", F, UnitCategory.Vehicle, Locomotor.Tracked, 2000, 30, 2500, ArmorType.Heavy, 2.5f, 9f, R.Factory, 2, "hero_fm",
                "Hero. Her digging machine brings a whole squad up behind the enemy. Only one can be in the field.", "hero_fm", "hero_fm_mg").Ab(UnitAbility.Hero).Req(R.Radar).Prio(1.5f).Act("tunnel", "warcry", "mines");
            h.CanCrush = true;

            CopyTech("id_reactive_plating", "fm_scrap_plating", F, "Welded Scrap Plates");
            CopyTech("id_high_explosives", "fm_fertilizer", F, "Fertilizer Bombs");
            CopyTech("id_conscription", "fm_volunteers", F, "Call for Volunteers");
            CopyTech("id_mass_assembly", "fm_night_shifts", F, "Night Shifts");
            CopyTech("id_deep_core_drills", "fm_old_mines", F, "Reopened Mines");
            CopyTech("id_fortified_bunkers", "fm_deep_cellars", F, "Deep Cellars");
            CopyTech("id_incendiary_payloads", "fm_moonshine", F, "Stronger Spirits");
            T("fm_ghost_program", "The Ghost", F, 2000, 70, R.ResearchLab, 4, "Unlocks the Ghost of the Hills.", new TechEffect(TechEffectKind.UnlockUnit, 1, null, "fm_ghost"));
        }

        // ---------------------------------------------------------------- Mirror Corps: decoys, cloaks and hacking
        static void BuildMirror()
        {
            var F = FactionId.Mirror;
            CopyBuildings("ca_", "mc_", F, 1f, 0.95f, 1f, new[] {
                "Mirror Hall", "Prism Generator", "Ore Refractor", "Glass Vault", "Casting Studio", "Illusion Works", "Listening Post", "Tuning Bay", "Phantom Hangar", "Mist Harbor", "Cipher Center",
                "House of Masks", "Prism Works", "Phantom Air Wing", "Deep Mist Yard", "Grand Prism", "Laboratory of Light", "Signal Loom", "Sunspear Control", "Takeover Array", "Refraction Field",
                "Glass Bunker", "Needle Turret", "Beam Turret", "Shard Battery", "Prism Howitzer", "Glass Wall", "Light Gate" });
            var special = Buildings["mc_special"];
            special.Power_Kind = SupportPowerKind.SystemTakeover; special.Description = "Takes over enemy turrets and vehicles in an area for a while.";
            Buildings["mc_radar"].DetectRadius = 8;

            From("ca_rifleman", "mc_agent", F, "Agent", "Well trained line infantry.", 1f, 0.95f, 1.05f);
            From("ca_bulwark", "mc_glasscoat", F, "Glasscoat", "Heavy infantry with a repeater. Can engage aircraft.", 1f, 0.95f, 1.05f);
            From("ca_lancer", "mc_needle", F, "Needle Trooper", "Guided rockets against vehicles and aircraft.", 1f, 0.95f, 1.05f);
            From("ca_skyguard", "mc_starwatch", F, "Starwatcher", "Shoulder-launched missiles against aircraft.");
            From("ca_engineer", "mc_technician", F, "Technician", "Captures and repairs buildings. Can rebuild bridges.");
            From("ca_corpsman", "mc_medic", F, "Mender", "Heals nearby friendly infantry.");
            From("ca_scorcher", "mc_flare", F, "Flare Trooper", "Close-range fire projector.");
            From("ca_marksman", "mc_silent", F, "Silent Eye", "Long-range rifle. Hidden while standing still.");
            var hack = From("ca_pathfinder", "mc_hacker", F, "Hacker", "Takes over an enemy turret or vehicle for 20 seconds. Detects cloaked units and hides when standing still.", 1.25f)
                .At(R.Barracks, 2, R.Radar).Act("hack");
            hack.Hotkey = "J";
            From("ca_phantom", "mc_double", F, "Doppelganger", "Cloaked saboteur with demolition charges.").Tech("mc_double_program");

            From("ca_wasp", "mc_glint", F, "Glint Buggy", "Fast scout with twin guns.");
            From("ca_sabre", "mc_prism", F, "Prism Tank", "Main battle tank. Accurate, but thinly armored.", 1f, 0.96f, 1.08f);
            From("ca_warden", "mc_facade", F, "Facade Heavy Tank", "Twin guns behind mirrored plates.", 1f, 0.95f, 1.05f);
            From("ca_lancet", "mc_mirage", F, "Mirage Tank", "Cloaked rail gun tank. It can only be seen just after it fires.", 1.12f, 0.95f, 1f, 1.05f).Ab(UnitAbility.Stealth);
            From("ca_thunderhead", "mc_shardfall", F, "Shardfall", "Guided rocket artillery.");
            From("ca_arbiter", "mc_lens", F, "Lens Howitzer", "Long-range howitzer.");
            From("ca_sentinel", "mc_starlight", F, "Starlight AA", "Mobile missiles against aircraft.");
            From("ca_stallion", "mc_shuttle", F, "Shuttle APC", "Carries 5 infantry.");
            From("ca_thermite", "mc_burnglass", F, "Burning Glass", "Focused heat that melts infantry and buildings.");
            var proj = From("ca_mender", "mc_projector", F, "Phantom Projector", "Projects four copies of tanks that last 40 seconds. They do no damage, but the enemy cannot tell.", 0.9f, 1.1f)
                .No(UnitAbility.RepairVehicles).At(R.Factory, 2, R.Radar).Act("decoys");
            proj.HealRate = 0; proj.Hotkey = "P"; proj.Model = "eng_carrier";
            From("ca_citadel", "mc_monolith", F, "Monolith", "Mass driver that shatters fortifications from far away.");
            From("ca_mhq", "mc_mhq", F, "Traveling Stage", "Deploys into a Mirror Hall.").DeploysInto = "mc_hq";
            From("ca_prospector", "mc_harvester", F, "Refractor Harvester", "Automated ore harvester.");
            From("ca_mender", "mc_tuner", F, "Tuner", "Repairs nearby vehicles.");
            From("ca_voltdrone", "mc_volt", F, "Static Drone", "Pulses that stall vehicles. Needs a Volt deposit.").Act("emp_burst");
            From("ca_emberhowitzer", "mc_ember", F, "Sunfire Howitzer", "Shells that leave the ground burning. Needs an Ember deposit.").Act("thermite_salvo");
            From("ca_veilcarrier", "mc_veil", F, "Curtain", "Hides a whole tank group for a short time. Needs a Veil deposit.").Act("veil_field");

            From("ca_falcon", "mc_swift", F, "Silver Swift", "Air-superiority jet with strike rockets.");
            From("ca_hornet", "mc_wisp", F, "Wisp Gunship", "Attack helicopter with rockets and a nose gun.");
            From("ca_condor", "mc_comet", F, "Comet Bomber", "Guided bombs for buildings and armor.");
            From("ca_owl", "mc_iris", F, "Iris Recon Jet", "Unarmed scout jet. Detects cloaked units.");
            From("ca_albatross", "mc_carrier", F, "Lantern Transport", "Carries 6 infantry.");
            From("ca_specter", "mc_shade", F, "Shade Striker", "Cloaked strike aircraft.").Tech("mc_shade_program");
            Ships("ca_", "mc_", F, 1f, 0.95f, 1.03f, "Ripple Boat", "Undertow Sub", "Mirage Destroyer", "Grand Illusion", "Prism Cruiser", "Mist Lander", "Tuning Tender");

            Wp("hero_mc", "Vane's Focused Beam", 170, 7.2f, 1.8f, ProjectileKind.Rail, "Rail", GN, "railgun");
            Wp("hero_mc_aa", "Vane's Shards", 28, 7f, 1.6f, ProjectileKind.Missile, "AAMissile", A, "missile_aa", speed: 22, burst: 2);
            U("mc_hero", "The Director", F, UnitCategory.Vehicle, Locomotor.Tracked, 2200, 32, 1950, ArmorType.Heavy, 2.7f, 10f, R.Factory, 2, "hero_mc",
                "Hero. Nobody knows which of the tanks is the real one. Only one can be in the field.", "hero_mc", "hero_mc_aa").Ab(UnitAbility.Hero).Req(R.Radar).Prio(1.5f).Act("decoys", "hack", "veil_field").CanCrush = true;

            CopyTech("ca_composite_armor", "mc_layered_glass", F, "Layered Glass");
            CopyTech("ca_precision_optics", "mc_clear_sight", F, "Clear Sight");
            CopyTech("ca_automated_logistics", "mc_automation", F, "Perfect Copies");
            CopyTech("ca_refined_extraction", "mc_refraction", F, "Ore Refraction");
            CopyTech("ca_advanced_avionics", "mc_light_wings", F, "Light Wings");
            CopyTech("ca_hardened_emplacements", "mc_hard_light", F, "Hard Light");
            CopyTech("ca_smart_munitions", "mc_focus", F, "Perfect Focus");
            T("mc_double_program", "Doppelganger Program", F, 2000, 70, R.ResearchLab, 4, "Unlocks the Doppelganger.", new TechEffect(TechEffectKind.UnlockUnit, 1, null, "mc_double"));
            T("mc_shade_program", "Shade Program", F, 3000, 90, R.ResearchLab, 4, "Unlocks the Shade Striker.", new TechEffect(TechEffectKind.UnlockUnit, 1, null, "mc_shade")).Prerequisites.Add(R.AdvancedHangar);
        }

        // ---------------------------------------------------------------- Warlords: few champions
        /// <summary>Price, health and damage of a champion compared with the unit it is made from.</summary>
        public const float ChampionCost = 2.2f, ChampionHealth = 1.6f, ChampionDamage = 1.42f;

        static UnitDef Champion(string source, string id, string name, string desc, float speed = 1.05f, float cost = 1f, float hp = 1f, float dmg = 1f)
        {
            var u = From(source, id, FactionId.Warlords, name, desc + " Champion: heals out of combat and can be trained for credits.", ChampionCost * cost, ChampionHealth * hp, ChampionDamage * dmg, speed);
            u.Abilities.Add(UnitAbility.Champion);
            u.Crushable = false;
            u.BuildTime = Units[source].BuildTime * 1.75f;
            u.Radius *= u.Category == UnitCategory.Infantry ? 1.2f : 1.05f;
            return u;
        }

        static void BuildWarlords()
        {
            var F = FactionId.Warlords;
            CopyBuildings("id_", "wl_", F, 1f, 1.05f, 1.1f, new[] {
                "Great Hall", "Fire Pits", "Tribute House", "Treasure Vault", "Arena", "War Forge", "Watchfire", "Armorers' Yard", "Eagle's Perch", "Longship Dock", "Hall of Deeds",
                "Champions' Lodge", "Titan Forge", "Storm Aerie", "Dragon Harbor", "Great Furnace", "Rune Laboratory", "War Horn", "Hammer of Kings", "Banner Tower", "Shield Totem",
                "Oath Guard", "Dragon's Breath", "Giant's Bow", "Hawk Tower", "Doom Drum", "Skull Wall", "Portcullis" });
            Buildings["wl_special"].Power_Kind = SupportPowerKind.WarBanner;
            Buildings["wl_special"].Description = "Heals your units in an area and makes them fire faster.";
            Buildings["wl_barracks"].Description = "Trains retainers and champions on foot.";

            From("id_levy", "wl_retainer", F, "Retainer", "Follower who holds the line while the champions fight.");
            Champion("id_ironclad", "wl_shieldbearer", "Shieldbearer", "Walking fortress with a chaingun.");
            Champion("id_breacher", "wl_giantslayer", "Giant Slayer", "Hunts tanks on foot.");
            Champion("id_skyburst", "wl_falconer", "Falconer", "Clears the sky with bursting shells.");
            From("id_sapper", "wl_squire", F, "Squire", "Captures and repairs buildings. Can rebuild bridges.");
            From("id_surgeon", "wl_healer", F, "Healer", "Heals nearby friendly infantry.", 1f, 1.1f).HealRate = 14;
            Champion("id_pyre", "wl_executioner", "Executioner", "Brings fire to every fight.", 1.12f);
            Champion("id_hunter", "wl_longshadow", "Longshadow", "The best shot in the land. Hidden while standing still.");
            Champion("id_arc", "wl_stormcaller", "Stormcaller", "Lightning that stalls vehicles.");
            Champion("id_blackguard", "wl_blademaster", "Blademaster", "Nobody has beaten him twice. Carries demolition charges.", 1.1f, 0.8f, 0.8f, 0.8f).Tech("wl_blademaster_program");

            Champion("id_jackal", "wl_outrider", "Outrider", "Rides ahead of the army.", 1.1f);
            Champion("id_ravager", "wl_baron", "Baron", "A duelist and his tank.");
            Champion("id_behemoth", "wl_conqueror", "Conqueror", "Whole columns turn around when it appears.");
            Champion("id_spike", "wl_lancebearer", "Lancebearer", "One shot, one tank.");
            Champion("id_hailstorm", "wl_rainmaker", "Rainmaker", "Rockets like rain.");
            Champion("id_anvil", "wl_thunderer", "Thunderer", "Its gun is heard two valleys away.");
            Champion("id_thresher", "wl_hawkbane", "Hawkbane", "Shreds aircraft.");
            From("id_bulldog", "wl_carriage", F, "War Carriage", "Carries 6 infantry.", 1.1f, 1.15f, 1.1f);
            Champion("id_hellbrand", "wl_dragon", "Dragon", "Breathes fire from two mouths.");
            Champion("id_earthbreaker", "wl_worldbreaker", "World Breaker", "Walls do not stop it.", 1.1f, 0.85f, 0.85f, 0.85f);
            From("id_foundry", "wl_caravan", F, "Royal Caravan", "Deploys into a Great Hall.").DeploysInto = "wl_hq";
            From("id_hauler", "wl_hauler", F, "Tribute Wagon", "Heavily armored ore hauler.", 1f, 1.1f);
            From("id_wrench", "wl_smith", F, "Field Smith", "Repairs nearby vehicles.", 1f, 1.1f).HealRate = 20;
            Champion("id_volttank", "wl_volt", "Thunder Knight", "Lightning jumps to enemies close to the target. Needs a Volt deposit.").Act("overload");
            Champion("id_firebomber", "wl_ember", "Phoenix", "Lays a carpet of fire. Needs an Ember deposit.");
            From("id_burrower", "wl_veil", F, "Burrow Wyrm", "Digs a tunnel that takes the troops around it to another place. Needs a Veil deposit.", 1.1f, 1.2f).Act("tunnel");

            Champion("id_vulture", "wl_baroness", "Sky Baroness", "Undefeated ace against air and ground targets.");
            Champion("id_harrow", "wl_wyvern", "Wyvern", "Armored gunship.");
            Champion("id_leviathan", "wl_blackcomet", "Black Comet", "Leaves nothing standing below.");
            From("id_raven", "wl_raven", F, "Eye of the Raven", "Unarmed scout plane. Detects cloaked units.", 1f, 1.1f);
            From("id_ox", "wl_roc", F, "Roc", "Carries 8 infantry.", 1f, 1.1f);
            Champion("id_gorgon", "wl_skydragon", "Sky Dragon", "Flying fortress.", 1.05f, 0.85f, 0.85f, 0.85f).Tech("wl_skydragon_program");
            Ships("id_", "wl_", F, 1.3f, 1.3f, 1.25f, "Drakkar", "Kraken", "Sea Wolf", "Leviathan King", "Storm Serpent", "Longship", "Shipwright");

            Wp("hero_wl", "Sigrun's Twin Cannon", 150, 6.6f, 2.4f, ProjectileKind.Shell, "AP", GN, "cannon_huge", speed: 38, splash: 0.7f, burst: 2);
            Wp("hero_wl_mg", "Sigrun's Chainguns", 13, 5.2f, 0.25f, ProjectileKind.Hitscan, "HeavyBullet", GNA, "mg_heavy", suppression: 0.8f);
            U("wl_hero", "High Warlord Sigrun", F, UnitCategory.Vehicle, Locomotor.Tracked, 2800, 38, 3050, ArmorType.Heavy, 2.2f, 9f, R.Factory, 2, "hero_wl",
                "Hero. First among the champions. Only one can be in the field.", "hero_wl", "hero_wl_mg").Ab(UnitAbility.Hero).Req(R.Radar).Prio(1.5f).Act("onslaught", "warcry", "aegis").CanCrush = true;

            CopyTech("id_reactive_plating", "wl_heirloom_armor", F, "Heirloom Armor");
            CopyTech("id_high_explosives", "wl_dragonpowder", F, "Dragon Powder");
            CopyTech("id_conscription", "wl_oaths", F, "Sworn Oaths");
            CopyTech("id_mass_assembly", "wl_master_smiths", F, "Master Smiths");
            CopyTech("id_deep_core_drills", "wl_tribute", F, "Higher Tribute");
            CopyTech("id_fortified_bunkers", "wl_stone_oath", F, "Oath of Stone");
            CopyTech("id_incendiary_payloads", "wl_dragonfire", F, "Dragon Fire");
            T("wl_blademaster_program", "Trial of Blades", F, 2000, 70, R.ResearchLab, 4, "Unlocks the Blademaster.", new TechEffect(TechEffectKind.UnlockUnit, 1, null, "wl_blademaster"));
            T("wl_skydragon_program", "Trial of Storms", F, 3000, 90, R.ResearchLab, 4, "Unlocks the Sky Dragon.", new TechEffect(TechEffectKind.UnlockUnit, 1, null, "wl_skydragon")).Prerequisites.Add(R.AdvancedHangar);
        }

        // ---------------------------------------------------------------- Descriptions of the sides
        static FactionDef Side(FactionId id, string prefix, bool precise, string name, string shortName, string motto, string desc, float[] primary, float[] secondary, string mcv, string harvester, string music, string voice, params SupportPowerKind[] powers)
        {
            var f = new FactionDef
            {
                Id = id, Prefix = prefix, Precise = precise, Name = name, ShortName = shortName, Motto = motto, Description = desc, PrimaryColor = primary, SecondaryColor = secondary,
                StartingVehicle = prefix + mcv, HarvesterUnit = prefix + harvester, MusicTheme = music, VoiceStyle = voice
            };
            f.Powers.AddRange(powers);
            Factions[id] = f;
            return f;
        }

        /// <summary>Which units a side starts with, drops from the air and offers to a player in the soldier role.</summary>
        static void Troops(FactionId id, string[] line, string[] light, string[] heavy, string[] kits, string[] leaders)
        {
            var f = Factions[id];
            string[] P(string[] l) { var r = new string[l.Length]; for (int i = 0; i < l.Length; i++) r[i] = f.Prefix + l[i]; return r; }
            var three = P(line);
            f.Rifle = three[0]; f.AntiTank = three[1]; f.Tank = three[2];
            f.LightStart = P(light); f.HeavyStart = P(heavy); f.Kits = P(kits); f.Leaders = leaders;
        }

        static void BuildFactions()
        {
            Side(FactionId.Alliance, "ca_", true, "Continental Alliance", "Alliance", "Precision. Unity. Resolve.",
                "A technologically advanced coalition fielding precise, expensive high-performance forces, superior aircraft and formidable defenses.",
                new[] { 0.22f, 0.45f, 0.85f }, new[] { 0.85f, 0.88f, 0.92f }, "mhq", "prospector", "alliance", "alliance",
                SupportPowerKind.OrbitalLance, SupportPowerKind.EmpPulse, SupportPowerKind.SkyeyeReveal);
            Side(FactionId.Dominion, "id_", false, "Iron Dominion", "Dominion", "Steel Without End.",
                "An industrial war empire of heavy armor, massed infantry, crushing artillery and destructive siege weapons.",
                new[] { 0.80f, 0.16f, 0.12f }, new[] { 0.35f, 0.33f, 0.28f }, "foundry", "hauler", "dominion", "dominion",
                SupportPowerKind.HammerfallMissile, SupportPowerKind.Bombardment, SupportPowerKind.Paradrop);
            Side(FactionId.Militia, "fm_", false, "Free Militia", "Militia", "Every hill is ours.",
                "Farmers, miners and deserters who fight from hiding. Cheap troops ambush, tunnels link their positions, mines and fake buildings wait for the enemy, and hijackers drive off with his tanks. In an open fight they lose.",
                new[] { 0.45f, 0.62f, 0.24f }, new[] { 0.62f, 0.47f, 0.28f }, "wagon", "hauler", "militia", "militia",
                SupportPowerKind.HammerfallMissile, SupportPowerKind.Bombardment, SupportPowerKind.TunnelRaid);
            Side(FactionId.Mirror, "mc_", true, "Mirror Corps", "Mirror", "Believe nothing you see.",
                "Masters of deception. Projected tank columns, cloaked guns and hackers who turn the enemy's own turrets around. The real army is small and fragile.",
                new[] { 0.10f, 0.72f, 0.74f }, new[] { 0.80f, 0.90f, 0.95f }, "mhq", "harvester", "mirror", "mirror",
                SupportPowerKind.OrbitalLance, SupportPowerKind.SystemTakeover, SupportPowerKind.SkyeyeReveal);
            Side(FactionId.Warlords, "wl_", false, "The Warlords", "Warlords", "One of us is enough.",
                "A handful of champions instead of an army. Every one of them is worth a squad, heals between fights and can be trained for credits. Losing one hurts.",
                new[] { 0.86f, 0.62f, 0.14f }, new[] { 0.22f, 0.18f, 0.20f }, "caravan", "hauler", "warlords", "warlords",
                SupportPowerKind.HammerfallMissile, SupportPowerKind.WarBanner, SupportPowerKind.Paradrop);
            Factions[FactionId.Neutral] = new FactionDef { Id = FactionId.Neutral, Name = "Civilians", ShortName = "Civilian", PrimaryColor = new[] { 0.7f, 0.7f, 0.6f }, SecondaryColor = new[] { 0.5f, 0.5f, 0.5f } };

            Troops(FactionId.Alliance, new[] { "rifleman", "lancer", "sabre" }, new[] { "rifleman", "rifleman", "rifleman", "lancer", "wasp" },
                new[] { "sabre", "sabre", "bulwark", "lancer", "sentinel", "engineer" }, new[] { "sabre", "bulwark", "hornet" },
                new[] { "Alliance General", "Alliance Colonel", "Alliance Major", "Alliance Captain" });
            Troops(FactionId.Dominion, new[] { "levy", "breacher", "ravager" }, new[] { "levy", "levy", "levy", "levy", "breacher", "jackal" },
                new[] { "ravager", "ravager", "ironclad", "breacher", "thresher", "sapper" }, new[] { "ravager", "ironclad", "harrow" },
                new[] { "Iron Marshal", "Iron Warlord", "Iron Commissar", "Iron Baron" });
            Troops(FactionId.Militia, new[] { "fighter", "rocketeer", "patchwork" }, new[] { "fighter", "fighter", "fighter", "fighter", "rocketeer", "technical" },
                new[] { "patchwork", "patchwork", "gunner", "rocketeer", "flaktruck", "saboteur" }, new[] { "patchwork", "gunner", "dragonfly" },
                new[] { "Old Tamsin", "Miller Jute", "Red Orrin", "Widow Harke" });
            Troops(FactionId.Mirror, new[] { "agent", "needle", "prism" }, new[] { "agent", "agent", "agent", "needle", "glint" },
                new[] { "prism", "prism", "glasscoat", "needle", "starlight", "technician" }, new[] { "prism", "glasscoat", "wisp" },
                new[] { "Agent Quill", "Agent Lark", "Agent Mott", "Agent Sable" });
            Troops(FactionId.Warlords, new[] { "retainer", "giantslayer", "baron" }, new[] { "retainer", "retainer", "retainer", "giantslayer" },
                new[] { "baron", "shieldbearer", "hawkbane", "squire" }, new[] { "baron", "shieldbearer", "wyvern" },
                new[] { "Lord Hakon", "Lady Ysolde", "Lord Garrick", "Lady Morrigan" });

            foreach (var u in Units.Values) Factions[u.Faction].Units.Add(u.Id);
            foreach (var b in Buildings.Values) Factions[b.Faction].Buildings.Add(b.Id);
            foreach (var t in Techs.Values) if (t.Faction != FactionId.Neutral) Factions[t.Faction].Techs.Add(t.Id);
        }
    }
}
