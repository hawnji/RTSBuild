using System.Collections.Generic;
using System.Linq;

namespace RTS.Sim
{
    /// <summary>
    /// How the computer uses the battlefield: it occupies houses near its base, sends vehicles to salvage wrecks, sends
    /// veiled groups and tunnels along with an attack, and uses the special support powers. Abilities are used by
    /// <see cref="AbilitySystem"/>, commander points are spent by <see cref="CommanderSystem"/>.
    /// </summary>
    public partial class SkirmishAI
    {
        float _nextField;

        void ManageField()
        {
            if (_w.Time < _nextField) return;
            _nextField = _w.Time + 7f * _rng.Range(0.8f, 1.2f);
            if (Profile.Difficulty >= AIDifficulty.Normal) { OccupyHouses(); SalvageWrecks(); }
            MoveSupport();
            TrainChampions();
        }

        /// <summary>Champions are trained when there is money to spare, and more so when no more of them can be hired.</summary>
        void TrainChampions()
        {
            if (Profile.Difficulty == AIDifficulty.Easy) return;
            float keep = _w.Tricks.Champions(PlayerId) >= _w.Tricks.ChampionLimit(PlayerId) ? 1000 : 3000;
            var best = _w.UnitsOf(PlayerId).Where(u => TrickSystem.CanTrain(u) && u.HpRatio > 0.4f).OrderByDescending(u => u.Def.Cost - u.Rank * 400).FirstOrDefault();
            if (best != null && Me.Credits > keep + TrickSystem.TrainCost(best)) _w.Commands.Train(new[] { best.Id }, PlayerId);
        }

        void OccupyHouses()
        {
            if (_w.Mission != null) return;
            var riflemen = UnitsWithRole(Role.Rally).Where(u => u.Def.Category == UnitCategory.Infantry && u.IsIdle && u.Def.Cost < 400).ToList();
            if (riflemen.Count < 4) return;
            int inside = _w.UnitsOf(PlayerId).Count(u => u.IsInside);
            if (inside >= 6) return;
            foreach (var b in _w.Buildings)
            {
                if (b.Dead || b.Def.GarrisonSlots == 0 || b.Garrison.Count >= 3 || Vec2.Distance(b.Center, _baseCenter) > 34f) continue;
                if (!_w.Garrisons.CanEnter(b, riflemen[0]) || !_w.Fog.IsExplored(Me.Team, Int2.Floor(b.Center))) continue;
                _w.Commands.Garrison(riflemen.Take(3 - b.Garrison.Count).Select(u => u.Id).ToList(), PlayerId, b.Id);
                return;
            }
        }

        void SalvageWrecks()
        {
            var free = UnitsWithRole(Role.Rally).Where(u => u.Def.Category == UnitCategory.Vehicle && u.IsIdle && u.TargetId == 0).ToList();
            foreach (var wr in _w.Field.State.Wrecks)
            {
                if (free.Count == 0) return;
                if (Vec2.Distance(wr.Pos, _baseCenter) > 30f || !_w.Fog.IsVisible(Me.Team, wr.Pos)) continue;
                var u = free.OrderBy(f => Vec2.SqrDistance(f.Pos, wr.Pos)).First();
                free.Remove(u);
                _w.Commands.AttackMove(new[] { u.Id }, PlayerId, wr.Pos);
                _w.Commands.AttackMove(new[] { u.Id }, PlayerId, _rally, true);
            }
        }

        /// <summary>Unarmed vehicles with an ability travel with the army.</summary>
        void MoveSupport()
        {
            foreach (var u in _w.UnitsOf(PlayerId))
            {
                bool digs = u.Def.Actives.Contains("tunnel");
                if (u.IsArmed && !digs || u.Def.Actives.Count == 0 || u.IsInside || u.Def.Has(UnitAbility.CaptureRepair) || u.CopyTimer > 0) continue;
                var army = UnitsWithRole(_attackActive ? Role.Attack : Role.Rally).Where(a => !a.IsAir && a.MoveClass != MoveClass.Naval).ToList();
                if (army.Count == 0) { if (u.IsArmed) continue;  if (u.IsIdle && Vec2.Distance(u.Pos, _rally) > 5f) _w.Commands.Move(new[] { u.Id }, PlayerId, _rally); continue; }
                var lead = army.OrderBy(a => Vec2.SqrDistance(a.Pos, u.Pos)).First();
                if (digs && _attackActive && AbilitySystem.Ready(u, 0) && army.Count(a => Vec2.Distance(a.Pos, u.Pos) < 3.5f) >= 4)
                {
                    // Come up beside the target, not on top of its guns.
                    var side = (_attackTarget - u.Pos).Normalized.Perp * (_rng.Chance(0.5f) ? 9f : -9f);
                    var exit = _attackTarget + side;
                    if (Vec2.Distance(u.Pos, exit) > 14f && _w.Abilities.Order(PlayerId, new[] { u.Id }, "tunnel", exit, 0)) continue;
                }
                if (u.IsArmed) continue;           // fights with the others
                if (u.CurrentOrder.Type != OrderType.Follow && u.CurrentOrder.Type != OrderType.UseAbility || _w.GetUnit(u.CurrentOrder.TargetId) == null)
                    _w.Commands.Follow(new[] { u.Id }, PlayerId, lead.Id);
            }
        }

        /// <summary>Support powers that come from deposits, commanders and War Runs.</summary>
        void UseSpecialPower(SupportPowerKind kind, SupportPowerDef def)
        {
            switch (kind)
            {
                case SupportPowerKind.VoltSurge:
                case SupportPowerKind.SystemTakeover:
                case SupportPowerKind.EmberStorm:
                case SupportPowerKind.Airstrike:
                    {
                        Vec2? best = null; float bv = 0;
                        foreach (var e in Intel.VisibleEnemies)
                        {
                            if (e.IsAir) continue;
                            float v = 0;
                            foreach (var o in Intel.VisibleEnemies) if (!o.IsAir && Vec2.Distance(o.Pos, e.Pos) < def.Radius) v += o.Def.Cost;
                            if (v > bv) { bv = v; best = e.Pos; }
                        }
                        if (best.HasValue && bv > 1800) { _w.Commands.LaunchPower(PlayerId, kind, best.Value); return; }
                        if (kind == SupportPowerKind.VoltSurge || kind == SupportPowerKind.SystemTakeover) return;
                        var loc = Intel.BestStrikeLocation(def.Radius, out float value);
                        if (loc.HasValue && value > 1500) _w.Commands.LaunchPower(PlayerId, kind, loc.Value);
                    }
                    break;
                case SupportPowerKind.VeilShroud:
                case SupportPowerKind.WarBanner:
                case SupportPowerKind.FieldRepair:
                    {
                        if (!_attackActive && _lastThreat <= 0) return;
                        foreach (var u in _w.UnitsOf(PlayerId))
                        {
                            if (!u.IsArmed || _w.Time - u.LastDamagedTime > 3f) continue;
                            int n = _w.UnitsOf(PlayerId).Count(o => o.IsArmed && Vec2.Distance(o.Pos, u.Pos) < def.Radius && (kind != SupportPowerKind.FieldRepair || o.HpRatio < 0.65f));
                            if (n >= (kind == SupportPowerKind.WarBanner ? 3 : 4)) { _w.Commands.LaunchPower(PlayerId, kind, u.Pos); return; }
                        }
                    }
                    break;
                case SupportPowerKind.ArmorDrop:
                    if (_w.Commands.LaunchPower(PlayerId, kind, _attackActive && _w.Fog.IsExplored(Me.Team, Int2.Floor(_attackTarget)) ? _attackTarget + (_baseCenter - _attackTarget).Normalized * 9f : _rally)) return;
                    break;
            }
        }
    }
}
