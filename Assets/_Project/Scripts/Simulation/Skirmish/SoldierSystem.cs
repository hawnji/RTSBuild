using System;

namespace RTS.Sim
{
    /// <summary>
    /// A player without a base who fights as one unit in a teammate's army and comes back a few seconds after dying.
    /// The unit keeps its rank through the match.
    /// </summary>
    public class SoldierSystem
    {
        public const float RespawnTime = 8f;
        static readonly string[] AllianceKits = { "ca_sabre", "ca_bulwark", "ca_hornet" };
        static readonly string[] DominionKits = { "id_ravager", "id_ironclad", "id_harrow" };

        readonly World _w;
        public SoldierSystem(World w) { _w = w; }

        public static string[] Kits(FactionId f) => f == FactionId.Alliance ? AllianceKits : DominionKits;

        public Player LeaderOf(Player soldier)
        {
            foreach (var p in _w.Players) if (!p.Soldier && !p.IsNeutral && !p.IsHorde && !p.Defeated && p.Team == soldier.Team) return p;
            return null;
        }

        public void Update()
        {
            foreach (var p in _w.Players)
            {
                if (!p.Soldier || p.Defeated) continue;
                if (_w.GetUnit(p.SoldierUnit) != null) continue;
                if (p.SoldierUnit != 0) { p.SoldierUnit = 0; p.RespawnTimer = RespawnTime; }
                p.RespawnTimer -= World.Dt;
                if (p.RespawnTimer <= 0) Spawn(p);
            }
        }

        public void ChooseKit(Player p, int kit)
        {
            if (p.Soldier && kit >= 0 && kit < Kits(p.Faction).Length) p.SoldierKit = kit;
        }

        void Spawn(Player p)
        {
            var leader = LeaderOf(p);
            if (leader == null) return;
            var at = leader.StartCell.Center;
            foreach (var b in _w.BuildingsOf(leader.Id))
                if (b.Def.Role == BuildingRole.ConstructionYard || b.Def.Role == BuildingRole.Barracks) { at = b.ExitCell.Center; break; }
            var def = Catalog.Unit(Kits(p.Faction)[p.SoldierKit]);
            var mc = def.Category == UnitCategory.Infantry ? MoveClass.Foot : def.Category == UnitCategory.Aircraft ? MoveClass.Air : MoveClass.Vehicle;
            var cell = _w.FindFreeCellNear(at, mc, 8, p.Team);
            if (!cell.HasValue) return;
            var u = _w.SpawnUnit(def.Id, p.Id, cell.Value.Center);
            // What the player has destroyed so far decides the rank they come back with.
            int rank = p.BattleXp >= 6000 ? 2 : p.BattleXp >= 2000 ? 1 : 0;
            u.MaxHp *= 1.5f + 0.15f * rank; u.Hp = u.MaxHp;
            for (int r = 0; r < rank; r++) u.Rank++;
            u.Xp = rank == 2 ? 1e6f : rank * Math.Max(300, def.Cost);
            if (rank > 0) _w.Abilities.OnPromoted(u);
            u.GuardPos = u.Pos; u.HasGuardPos = true;
            p.SoldierUnit = u.Id;
            _w.Emit(new SimEvent { Type = SimEventType.SoldierReady, Player = p.Id, EntityId = u.Id, Pos = u.Pos });
        }
    }
}
