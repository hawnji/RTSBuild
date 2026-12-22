using System.Collections.Generic;

namespace RTS.Sim
{
    /// <summary>Commander points, the choices bought with them, and the permanent upgrades won in a War Run.</summary>
    public class CommanderSystem
    {
        readonly World _w;
        public CommanderSystem(World w) { _w = w; }

        public void Assign(Player p, string commanderId)
        {
            var c = Catalog.Commander(commanderId);
            if (c == null || c.Faction != p.Faction || p.Commander != null) return;
            p.Commander = c.Id;
            if (c.Perk != null) Grant(p, c.Perk);
        }

        /// <summary>Gives a perk. It works like finished research.</summary>
        public void Grant(Player p, string perk)
        {
            if (Catalog.Tech(perk) != null) _w.Production.ApplyResearch(p, perk);
        }

        public void Grant(Player p, SupportPowerKind power)
        {
            if (p.GrantedPowers.Contains((int)power)) return;
            p.GrantedPowers.Add((int)power);
            _w.Powers.RefreshOwnership(p.Id);
            // The first use should not take a whole charge away.
            p.PowerCharge[(int)power] = System.Math.Max(p.PowerCharge[(int)power], Catalog.Powers[power].ChargeTime * 0.6f);
        }

        public void AddXp(Player p, Entity destroyed)
        {
            int before = p.CommanderPoints;
            p.BattleXp += destroyed.IsBuilding ? destroyed.Cost * 0.6f : destroyed.Cost;
            if (p.CommanderPoints <= before) return;
            _w.Emit(new SimEvent { Type = SimEventType.CommanderPoint, Player = p.Id });
            if (!p.IsHuman) Pick(p.Id, _w.Rng.Range(0, 2));
        }

        /// <summary>Spends a point on one of the two choices of the next tier. The other one is gone for this battle.</summary>
        public bool Pick(int player, int choice)
        {
            var p = _w.GetPlayer(player);
            var c = p != null ? Catalog.Commander(p.Commander) : null;
            if (c == null || p.CommanderPoints <= 0 || p.CommanderPicks.Count >= c.Tiers.Length || choice < 0 || choice > 1) return false;
            var pick = c.Tiers[p.CommanderPicks.Count][choice];
            p.CommanderPicks.Add(choice);
            if (pick.Perk != null) Grant(p, pick.Perk);
            if (pick.Power.HasValue) Grant(p, pick.Power.Value);
            return true;
        }
    }
}
