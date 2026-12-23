using System;
using System.Collections.Generic;

namespace RTS.Sim
{
    /// <summary>
    /// Promotion paths and the abilities used with a button. A unit's abilities are the ones of its type (heroes, special
    /// aurite vehicles) followed by the one of its path, which comes with the second promotion.
    /// </summary>
    public class AbilitySystem
    {
        readonly World _w;
        readonly List<Unit> _near = new List<Unit>();

        public AbilitySystem(World w) { _w = w; }

        // ------------------------------------------------------------------ What a unit has
        public static int CountOf(Unit u) => u.Def.Actives.Count + (PathAbility(u) != null ? 1 : 0);

        static string PathAbility(Unit u) => u.Rank >= 2 ? u.PathDef?.Ability : null;

        public static AbilityDef Get(Unit u, int index)
        {
            if (index < 0) return null;
            if (index < u.Def.Actives.Count) return Catalog.Ability(u.Def.Actives[index]);
            return index == u.Def.Actives.Count ? Catalog.Ability(PathAbility(u)) : null;
        }

        public static int IndexOf(Unit u, string id)
        {
            for (int i = 0; i < CountOf(u); i++) if (Get(u, i)?.Id == id) return i;
            return -1;
        }

        public static bool Ready(Unit u, int index) => u.CopyTimer <= 0 && index >= 0 && index < u.ActiveCooldowns.Length && u.ActiveCooldowns[index] <= 0 && !u.Disabled;

        // ------------------------------------------------------------------ Paths
        public bool ChoosePath(Unit u, int path)
        {
            if (!u.NeedsPath || path < 1 || path > 2) return false;
            u.PathChoice = path;
            _w.Emit(new SimEvent { Type = SimEventType.PathChosen, Player = u.Owner, EntityId = u.Id, Pos = u.Pos, Text = u.PathDef.Name });
            return true;
        }

        /// <summary>Called on a promotion: computer players choose at once, people only if they set a default for this unit type.</summary>
        public void OnPromoted(Unit u)
        {
            var p = _w.GetPlayer(u.Owner);
            if (p == null || !u.NeedsPath) return;
            if (p.DefaultPaths.TryGetValue(u.DefId, out int path)) ChoosePath(u, path);
            else if (!p.IsHuman) ChoosePath(u, _w.Rng.Range(1, 3));
        }

        // ------------------------------------------------------------------ Using an ability
        /// <summary>Uses the ability, or walks into range first. Of a group, the closest unit that is ready does it.</summary>
        public bool Order(int player, IEnumerable<int> ids, string abilityId, Vec2 pos, int targetId)
        {
            var def = Catalog.Ability(abilityId);
            if (def == null) return false;
            var t = _w.Get(targetId);
            if (def.Target == AbilityTarget.Enemy && (t == null || !_w.IsEnemy(player, t.Owner))) return false;
            if (t != null) pos = t.Pos;
            Unit best = null; float bd = float.MaxValue; bool any = false;
            foreach (var id in ids)
            {
                var u = _w.GetUnit(id);
                if (u == null || u.Owner != player || u.IsInside) continue;
                int i = IndexOf(u, abilityId);
                if (i < 0 || !Ready(u, i)) continue;
                // Abilities that only help the unit itself are used by the whole group.
                if (def.Target == AbilityTarget.Self && def.Radius <= 0) { any |= Use(u, i, pos, 0); continue; }
                float d = def.Target == AbilityTarget.Self ? 0 : Vec2.Distance(u.Pos, pos);
                if (d < bd) { bd = d; best = u; }
            }
            if (best == null) return any;
            int index = IndexOf(best, abilityId);
            if (InRange(best, def, pos)) return Use(best, index, pos, targetId);
            if (best.Driven) return false;
            _w.Behavior.SetOrder(best, new Order(OrderType.UseAbility, pos, targetId) { Pos2 = new Vec2(index, 0) }, false);
            return true;
        }

        public static bool InRange(Unit u, AbilityDef def, Vec2 pos) => def.Target == AbilityTarget.Self || Vec2.Distance(u.Pos, pos) <= def.Range;

        public bool Use(Unit u, int index, Vec2 pos, int targetId)
        {
            var def = Get(u, index);
            if (def == null || !Ready(u, index) || !InRange(u, def, pos)) return false;
            int team = _w.TeamOf(u.Owner);
            var target = _w.Get(targetId);
            switch (def.Effect)
            {
                case AbilityEffect.Blast:
                    _w.Combat.FireOnce(u, Catalog.Weapon("abl_" + def.Id), null, pos);
                    break;
                case AbilityEffect.Shot:
                    if (target == null || !_w.IsEnemy(u.Owner, target.Owner) || !_w.Combat.VisibleTo(target, team)) return false;
                    if ((Catalog.Weapon("abl_" + def.Id).Targets & target.Layer) == 0) return false;
                    _w.Combat.FireOnce(u, Catalog.Weapon("abl_" + def.Id), target, target.Pos);
                    break;
                case AbilityEffect.Haste: u.HasteTimer = def.Duration; break;
                case AbilityEffect.RapidFire: u.RapidTimer = def.Duration; break;
                case AbilityEffect.Charge: u.ChargeTimer = def.Duration; break;
                case AbilityEffect.DigIn:
                    if (u.DugIn) PackUp(u);
                    else { _w.Movement.Stop(u); u.DugIn = true; }
                    break;
                case AbilityEffect.Smoke:
                    foreach (var o in Friends(u, def.Radius)) o.SmokeTimer = Math.Max(o.SmokeTimer, def.Duration);
                    u.SmokeTimer = def.Duration;
                    if (!u.Def.Has(UnitAbility.Hero)) u.HasteTimer = def.Duration * 0.5f;
                    break;
                case AbilityEffect.Cloak:
                    foreach (var o in Friends(u, def.Radius)) o.CloakTimer = Math.Max(o.CloakTimer, def.Duration);
                    u.CloakTimer = def.Duration;
                    break;
                case AbilityEffect.Rally:
                    foreach (var o in Friends(u, def.Radius)) { o.RapidTimer = Math.Max(o.RapidTimer, def.Duration); o.SuppressedTimer = 0; }
                    u.RapidTimer = def.Duration;
                    break;
                case AbilityEffect.Heal:
                    foreach (var o in Friends(u, def.Radius)) o.Hp = Math.Min(o.MaxHp, o.Hp + o.MaxHp * def.Damage);
                    u.Hp = Math.Min(u.MaxHp, u.Hp + u.MaxHp * def.Damage);
                    break;
                case AbilityEffect.Reveal:
                    _w.Fog.RevealZones.Add(new RevealZone { Team = team, Pos = pos, Radius = def.Radius, TimeLeft = def.Duration });
                    break;
                case AbilityEffect.Tunnel:
                    if (!Tunnel(u, def, pos, team)) return false;
                    break;
                case AbilityEffect.Mines: if (!_w.Tricks.LayMines(u, pos)) return false; break;
                case AbilityEffect.Copies: _w.Tricks.Project(u, def.Duration); break;
                case AbilityEffect.Hack: if (!_w.Tricks.Hack(target, u.Owner, def.Duration)) return false; break;
            }
            u.ActiveCooldowns[index] = def.Cooldown;
            _w.Emit(new SimEvent { Type = SimEventType.AbilityUsed, Player = u.Owner, EntityId = u.Id, OtherId = targetId, Pos = u.Pos, Pos2 = pos, Text = def.Id, Value = def.Radius });
            return true;
        }

        public static void PackUp(Unit u) { u.DugIn = false; }

        List<Unit> Friends(Unit u, float radius)
        {
            var l = new List<Unit>();
            if (radius <= 0) return l;
            _w.Spatial.UnitsNear(u.Pos, radius, _near);
            foreach (var o in _near) if (o != u && _w.IsAlly(o.Owner, u.Owner)) l.Add(o);
            return l;
        }

        bool Tunnel(Unit u, AbilityDef def, Vec2 pos, int team)
        {
            var c = Int2.Floor(pos);
            if (!_w.Map.InBounds(c.X, c.Y) || (_w.Fog.Enabled && !_w.Fog.IsExplored(team, c))) return false;
            var exit = _w.FindFreeCellNear(pos, MoveClass.Vehicle, 3, team);
            if (!exit.HasValue) return false;
            var group = Friends(u, def.Radius);
            group.RemoveAll(o => o.Owner != u.Owner || o.IsAir || o.MoveClass == MoveClass.Naval || o.Driven || o.Def.Has(UnitAbility.Harvester));
            if (group.Count > 11) group.RemoveRange(11, group.Count - 11);
            group.Add(u);
            for (int i = 0; i < group.Count; i++)
            {
                var o = group[i];
                // Places on a widening spiral, so that the troops do not come up on top of each other.
                var want = exit.Value.Center + Vec2.FromAngle(i * 2.4f) * (0.75f * SMath.Sqrt(i));
                var cell = _w.FindFreeCellNear(want, o.MoveClass, 4, team);
                if (!cell.HasValue) continue;
                _w.Movement.Stop(o);
                o.CurrentOrder = RTS.Sim.Order.None; o.OrderQueue.Clear(); o.TargetId = 0; o.DugIn = false;
                o.Pos = cell.Value.Center; o.PrevPos = o.Pos; o.GuardPos = o.Pos; o.HasGuardPos = true;
            }
            return true;
        }

        // ------------------------------------------------------------------ Using abilities without being told
        public void Tick(Unit u)
        {
            for (int i = 0; i < u.ActiveCooldowns.Length; i++) if (u.ActiveCooldowns[i] > 0) u.ActiveCooldowns[i] -= World.Dt;
            if ((_w.Tick + u.Id) % 15 != 0 || u.Driven || u.Disabled) return;
            if (!u.AutoCast && !(_w.GetPlayer(u.Owner)?.IsHuman == false)) return;
            int n = CountOf(u);
            for (int i = 0; i < n; i++)
                if (Ready(u, i) && AutoUse(u, i)) return;
        }

        bool AutoUse(Unit u, int index)
        {
            var def = Get(u, index);
            var t = _w.Get(u.TargetId);
            if (t != null && (!_w.IsEnemy(u.Owner, t.Owner) || !_w.Combat.VisibleTo(t, _w.TeamOf(u.Owner)))) t = null;
            bool fighting = t != null && _w.Combat.InRange(u, t);
            bool hurt = _w.Time - u.LastDamagedTime < 2f;
            switch (def.Effect)
            {
                case AbilityEffect.Blast:
                    if (t == null || Vec2.Distance(u.Pos, t.Pos) > def.Range || (Catalog.Weapon("abl_" + def.Id).Targets & t.Layer) == 0) return false;
                    return Worth(u, t, def.Radius) >= 500 && Use(u, index, t.Pos, 0);
                case AbilityEffect.Shot:
                    return t is Unit tu && (tu.Def.Cost >= 600 || (u.Def.Category == UnitCategory.Infantry && tu.Def.Category == UnitCategory.Vehicle)) && Use(u, index, t.Pos, t.Id);
                case AbilityEffect.Hack:
                    return t != null && _w.Tricks.CanHack(t) && (t is Building || t.Cost >= 600) && Vec2.Distance(u.Pos, t.Pos) <= def.Range && Use(u, index, t.Pos, t.Id);
                case AbilityEffect.Mines:
                    // Around the base while there is nothing else to do.
                    if (t != null || !u.IsIdle || _w.Tricks.MinesOf(u.Owner) >= TrickSystem.MaxMines) return false;
                    var spot = u.Pos + Vec2.FromAngle(u.Facing) * 1.5f;
                    return !_w.Tricks.Mines.Exists(m => m.Owner == u.Owner && Vec2.Distance(m.Pos, spot) < 4f) && Use(u, index, spot, 0);
                case AbilityEffect.Copies:
                    if (fighting) return Use(u, index, u.Pos, 0);
                    foreach (var o in Friends(u, 7f)) if (o.IsArmed && (o.TargetId != 0 || _w.Time - o.LastDamagedTime < 2f)) return Use(u, index, u.Pos, 0);
                    return false;
                case AbilityEffect.Haste: return hurt && u.HpRatio < 0.5f && u.Moving && Use(u, index, u.Pos, 0);
                case AbilityEffect.Smoke: return hurt && u.HpRatio < 0.8f && Use(u, index, u.Pos, 0);
                case AbilityEffect.RapidFire:
                case AbilityEffect.Rally: return fighting && Use(u, index, u.Pos, 0);
                case AbilityEffect.DigIn:
                    if (u.DugIn) return false;
                    return fighting && !u.Moving && (t is Building || _w.Combat.DistanceTo(u, t) > _w.Combat.MaxRange(u, t.Layer) * 0.7f) && Use(u, index, u.Pos, 0);
                case AbilityEffect.Charge: return t is Unit c && (c.Def.Crushable || c.Def.Armor == ArmorType.Light) && Vec2.Distance(u.Pos, t.Pos) < 5f && Use(u, index, u.Pos, 0);
                case AbilityEffect.Cloak:
                    if (def.Radius <= 0) return hurt && u.HpRatio < 0.6f && Use(u, index, u.Pos, 0);
                    foreach (var o in Friends(u, def.Radius)) if (o.IsArmed && _w.Time - o.LastDamagedTime < 2f) return Use(u, index, u.Pos, 0);
                    return false;
                case AbilityEffect.Heal:
                    int weak = u.HpRatio < 0.6f ? 1 : 0;
                    foreach (var o in Friends(u, def.Radius)) if (o.HpRatio < 0.6f) weak++;
                    return weak >= 2 && Use(u, index, u.Pos, 0);
                case AbilityEffect.Reveal:
                    if (u.CurrentOrder.Type != OrderType.AttackMove) return false;
                    var ahead = u.Pos + (u.CurrentOrder.Pos - u.Pos).ClampLength(def.Range * 0.8f);
                    return !_w.Fog.IsVisible(_w.TeamOf(u.Owner), ahead) && Use(u, index, ahead, 0);
            }
            return false;
        }

        /// <summary>Value of the enemies around a target, so that abilities are not wasted on a single rifleman.</summary>
        float Worth(Unit u, Entity t, float radius)
        {
            if (t is Building b) return b.IsWallLike ? 0 : 600;
            float v = 0;
            _w.Spatial.UnitsNear(t.Pos, radius, _near);
            foreach (var o in _near) if (_w.IsEnemy(u.Owner, o.Owner) && !o.IsAir) v += o.Def.Cost;
            return v;
        }
    }
}
