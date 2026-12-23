using System;
using System.Collections.Generic;

namespace RTS.Sim
{
    public interface IAIController
    {
        int PlayerId { get; }
        void Update();
    }

    /// <summary>Evaluates defeat per player and team victory for skirmish rules. Missions add their own conditions.</summary>
    public class VictorySystem
    {
        readonly World _w;
        public VictorySystem(World w) { _w = w; }

        public bool HasLost(Player p)
        {
            if (p.IsNeutral || p.IsHorde) return false;
            if (p.Soldier) return _w.Soldiers.LeaderOf(p) == null;
            var cond = _w.Mission != null ? VictoryCondition.DestroyStructures : _w.Settings.Victory;
            bool anyBuilding = false, anyYard = false, anyUnit = false, anyMcv = false;
            foreach (var b in _w.Buildings)
            {
                if (b.Dead || b.Owner != p.Id) continue;
                if (b.IsWallLike || b.Def.Role == BuildingRole.Civilian || b.Def.Role == BuildingRole.Tunnel || b.Def.Role == BuildingRole.Decoy) continue;     // a garrison is no base
                anyBuilding = true;
                if (b.Def.Role == BuildingRole.ConstructionYard) anyYard = true;
            }
            foreach (var u in _w.Units)
            {
                if (u.Dead || u.Owner != p.Id || u.CopyTimer > 0) continue;
                anyUnit = true;
                if (u.Def.Has(UnitAbility.DeployToHQ)) anyMcv = true;
            }
            switch (cond)
            {
                case VictoryCondition.Annihilation: return !anyBuilding && !anyUnit;
                case VictoryCondition.Commander: return !anyYard && !anyMcv;
                default: return !anyBuilding && !anyMcv;
            }
        }

        public void Update()
        {
            if (_w.GameOver || _w.Tick % World.TicksPerSecond != 0) return;
            if (_w.Time < 3f) return;
            foreach (var p in _w.Players)
            {
                if (p.Defeated || p.IsNeutral) continue;
                if (_w.Mission != null && !_w.Mission.UsesSkirmishDefeat(p)) continue;
                if (HasLost(p))
                {
                    p.Defeated = true;
                    foreach (var q in p.Queues) q.Clear();
                    _w.Emit(new SimEvent { Type = SimEventType.PlayerDefeated, Player = -1, OtherId = p.Id, Text = p.Name });
                }
            }
            if (_w.Mission != null) return; // missions decide the outcome
            if (_w.Horde.Active)
            {
                var horde = _w.Horde.Attackers();
                bool anyLeft = false; int team = 0;
                foreach (var p in _w.Players) if (!p.IsNeutral && !p.IsHorde) { team = p.Team; if (!p.Defeated) anyLeft = true; }
                if (anyLeft && !_w.Horde.Survived) return;
                _w.GameOver = true;
                _w.WinningTeam = anyLeft ? team : horde?.Team ?? -1;
                _w.Emit(new SimEvent { Type = SimEventType.GameOver, Player = -1, Value = _w.WinningTeam });
                return;
            }
            var aliveTeams = new HashSet<int>();
            foreach (var p in _w.Players) if (!p.Defeated && !p.IsNeutral) aliveTeams.Add(p.Team);
            if (aliveTeams.Count <= 1)
            {
                _w.GameOver = true;
                foreach (var t in aliveTeams) _w.WinningTeam = t;
                _w.Emit(new SimEvent { Type = SimEventType.GameOver, Player = -1, Value = _w.WinningTeam });
            }
        }
    }
}
