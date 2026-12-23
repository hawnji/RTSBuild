using System;
using System.Collections.Generic;

namespace RTS.Sim
{
    /// <summary>A unit that marches from one battle of a War Run to the next.</summary>
    [Serializable]
    public class Veteran
    {
        public string DefId;
        public int Rank, Path, Salvage;
    }

    /// <summary>What a player brings into a battle on top of the normal start.</summary>
    [Serializable]
    public class Loadout
    {
        public List<Veteran> Units = new List<Veteran>();
        public List<string> Perks = new List<string>();
        public List<int> Powers = new List<int>();      // SupportPowerKind
    }

    public enum RewardKind { Unit, Perk, Power }

    [Serializable]
    public class RunReward
    {
        public RewardKind Kind;
        public string Id;               // unit or perk
        public SupportPowerKind Power;

        public string Name => Kind == RewardKind.Unit ? "Veteran " + Catalog.Unit(Id).Name : Kind == RewardKind.Perk ? Catalog.Tech(Id).Name : Catalog.Powers[Power].Name;
        public string Description => Kind == RewardKind.Unit ? "Joins your column. " + Catalog.Unit(Id).Description : Kind == RewardKind.Perk ? Catalog.Tech(Id).Description : Catalog.Powers[Power].Description;
    }

    /// <summary>
    /// War Run: a chain of battles on generated maps that get harder. After each win the player picks one of three rewards
    /// and up to eight veterans march on. One defeat can be made up for; the second ends the run.
    /// </summary>
    [Serializable]
    public class WarRun
    {
        public const int Battles = 7, MaxVeterans = 8;

        public FactionId Faction;
        public int Commander;           // index in Catalog.CommandersOf
        public int Seed;
        public int Won;
        public int Retries = 1;
        public Loadout Carried = new Loadout();
        public List<RunReward> Offers = new List<RunReward>();      // waiting for a choice
        public bool Over;

        public bool Complete => Won >= Battles;
        public int Stage => Math.Min(Won + 1, Battles);

        public static WarRun Start(FactionId faction, int commander, int seed) => new WarRun { Faction = faction, Commander = commander, Seed = seed & 0xFFFFFF };

        SimRandom Rng(int salt) => new SimRandom(Seed + Won * 1009 + Retries * 77 + salt * 31337);

        public SkirmishConfig NextBattle()
        {
            var rng = Rng(1);
            var map = new RandomMapOptions
            {
                Size = Won < 2 ? 0 : Won < 5 ? 1 : 2, Theme = (MapTheme)rng.Range(0, 4), Water = rng.Range(0, 3), Ore = rng.Range(0, 3), Seed = rng.Range(0, RandomMap.SeedLimit)
            };
            var c = new SkirmishConfig { MapId = RandomMap.MapId(map), Loadout = Carried };
            c.Settings.Seed = rng.Range(1, 1 << 24);
            c.Settings.StartBase = StartingBase.ConstructionYard;
            c.Settings.StartingCredits = 9000;
            // From the third battle on, some have a special rule.
            var twists = new[] { Twist.Storms, Twist.LivingAurite, Twist.Darkness, Twist.FastProduction, Twist.QuickPromotion, Twist.HeavyFire };
            if (Won >= 2 && rng.Chance(0.65f)) c.Settings.Twists = rng.Pick(twists);
            var others = new List<FactionId>(Catalog.Playable); others.Remove(Faction);
            var enemy = others[rng.Range(0, others.Count)];
            if (rng.Chance(0.25f)) enemy = Faction;
            c.Slots.Add(new SlotConfig { Human = true, Faction = Faction, Team = 0, Color = Faction == FactionId.Alliance ? 0 : 1, Name = "Commander", Commander = Commander });
            c.Slots.Add(new SlotConfig { Faction = enemy, Team = 1, Color = Faction == FactionId.Alliance ? 1 : 0, Difficulty = (AIDifficulty)Math.Min(3, Won / 2), Commander = rng.Range(0, 2) });
            c.NameComputers();
            return c;
        }

        /// <summary>Call once when a battle has ended. Collects the surviving veterans and lays out the rewards.</summary>
        public void Finish(World w, int player, bool won)
        {
            if (Over || Offers.Count > 0) return;
            if (!won)
            {
                if (Retries > 0) Retries--; else Over = true;
                return;
            }
            var best = new List<Unit>();
            foreach (var u in w.UnitsOf(player))
                if (u.IsArmed && u.Rank > 0 && u.MoveClass != MoveClass.Naval && !u.Def.Has(UnitAbility.Hero)) best.Add(u);
            best.Sort((a, b) => a.Rank != b.Rank ? b.Rank - a.Rank : a.Def.Cost != b.Def.Cost ? b.Def.Cost - a.Def.Cost : a.Id - b.Id);
            Carried.Units.Clear();
            foreach (var u in best)
                if (Carried.Units.Count < MaxVeterans) Carried.Units.Add(new Veteran { DefId = u.DefId, Rank = u.Rank, Path = u.PathChoice, Salvage = u.Salvage });
            Won++;
            if (!Complete) Offer();
        }

        void Offer()
        {
            var rng = Rng(2);
            var units = new List<string>();
            foreach (var id in Catalog.Faction(Faction).Units)
            {
                var u = Catalog.Unit(id);
                if (u.Weapons.Count > 0 && u.Category == UnitCategory.Vehicle && u.Cost >= 800 && u.Tier <= 2 + Won / 2 && !u.Has(UnitAbility.Hero) && !u.Has(UnitAbility.Harvester)) units.Add(id);
            }
            Offers.Add(new RunReward { Kind = RewardKind.Unit, Id = rng.Pick(units) });
            var perks = new List<string>();
            foreach (var id in Catalog.RunPerks) if (!Carried.Perks.Contains(id)) perks.Add(id);
            Offers.Add(new RunReward { Kind = RewardKind.Perk, Id = rng.Pick(perks) });
            var powers = new List<SupportPowerKind>();
            foreach (var k in new[] { SupportPowerKind.Airstrike, SupportPowerKind.FieldRepair, SupportPowerKind.ArmorDrop, SupportPowerKind.Paradrop, SupportPowerKind.SkyeyeReveal, SupportPowerKind.VeilShroud, SupportPowerKind.EmberStorm, SupportPowerKind.VoltSurge })
                if (!Carried.Powers.Contains((int)k)) powers.Add(k);
            Offers.Add(new RunReward { Kind = RewardKind.Power, Power = rng.Pick(powers) });
        }

        public void Take(int offer)
        {
            if (offer < 0 || offer >= Offers.Count) return;
            var r = Offers[offer];
            switch (r.Kind)
            {
                case RewardKind.Unit:
                    if (Carried.Units.Count >= MaxVeterans) Carried.Units.RemoveAt(Carried.Units.Count - 1);
                    Carried.Units.Insert(0, new Veteran { DefId = r.Id, Rank = 1 });
                    break;
                case RewardKind.Perk: Carried.Perks.Add(r.Id); break;
                case RewardKind.Power: Carried.Powers.Add((int)r.Power); break;
            }
            Offers.Clear();
        }

        /// <summary>Gives the player of a new battle what the run has earned so far.</summary>
        public static void Apply(World w, Player p, Loadout l)
        {
            foreach (var perk in l.Perks) w.Commanders.Grant(p, perk);
            foreach (int k in l.Powers) if (k >= 0 && k < (int)SupportPowerKind.Count) w.Commanders.Grant(p, (SupportPowerKind)k);
            int i = 0;
            foreach (var v in l.Units)
            {
                var def = Catalog.Unit(v.DefId);
                if (def == null) continue;
                var mc = def.Category == UnitCategory.Infantry ? MoveClass.Foot : def.Category == UnitCategory.Aircraft ? MoveClass.Air : MoveClass.Vehicle;
                var cell = w.FindFreeCellNear(p.StartCell.Center + Vec2.FromAngle(i++ * 0.8f) * 5.5f, mc, 6);
                if (!cell.HasValue) continue;
                var u = w.SpawnUnit(v.DefId, p.Id, cell.Value.Center);
                p.Stats.UnitsBuilt--;
                Promote(u, v.Rank);
                u.PathChoice = Catalog.PathsOf(def) != null ? SMath.Clamp(v.Path, 0, 2) : 0;
                u.Salvage = SMath.Clamp(v.Salvage, 0, BattlefieldSystem.MaxSalvage);
                u.GuardPos = u.Pos; u.HasGuardPos = true;
            }
        }

        static void Promote(Unit u, int rank)
        {
            u.Rank = SMath.Clamp(rank, 0, 2);
            u.Xp = Math.Max(300, u.Def.Cost) * (u.Rank == 2 ? 2.5f : u.Rank);
            for (int r = 0; r < u.Rank; r++) u.MaxHp *= 1.1f;
            u.Hp = u.MaxHp;
        }
    }
}
