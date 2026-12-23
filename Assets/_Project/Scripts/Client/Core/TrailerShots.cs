using System;
using System.Collections;
using System.Collections.Generic;
using RTS.Sim;
using UnityEngine;

namespace RTS.Client
{
    /// <summary>The scenes of the trailer. East is 0 for the simulation and 90 degrees for the camera.</summary>
    public partial class Trailer
    {
        const float East = 0f, West = SMath.PI, North = SMath.PI * 0.5f, South = -SMath.PI * 0.5f;

        struct Scene { public string Name; public Func<IEnumerator> Play; }

        IEnumerable<Scene> Scenes()
        {
            Scene S(string name, Func<IEnumerator> play) => new Scene { Name = name, Play = play };
            yield return S("bases", Bases);
            yield return S("clash", Clash);
            yield return S("sides", Sides);
            yield return S("mirror", MirrorTricks);
            yield return S("militia", MilitiaTricks);
            yield return S("powers", Powers);
            yield return S("air", Air);
            yield return S("winter", Winter);
            yield return S("sea", Sea);
            yield return S("bridge", Bridge);
            yield return S("storm", Storm);
            yield return S("four", Four);
            yield return S("shelter", Shelter);
            yield return S("drive", Drive);
            yield return S("soldier", SoldierShot);
            yield return S("horde", Horde);
            yield return S("screen", BattleScreen);
            yield return S("menus", MenuShots);
        }

        // ------------------------------------------------------------------ quiet: bases and harvesters
        IEnumerator Bases()
        {
            yield return Grown("twin_rivers", FactionId.Alliance, FactionId.Dominion, 0, 1, 7f);
            float a = Inward(0), b = Inward(1);
            yield return Film("base_alliance", 6f, Base(0), new Pose(a - 26, 25, 25, 32), new Pose(a + 2, 20, 19, 32));
            yield return Film("base_dominion", 5f, Base(1), new Pose(b + 24, 23, 21, 32), new Pose(b + 2, 18, 17, 32));

            // One refinery with a line of full harvesters in front of it.
            yield return Load(Setup("twin_rivers", FactionId.Alliance, FactionId.Dominion));
            var at = Ground(12, 8);
            var r = Raise("ca_refinery", 0, at); Raise("ca_silo", 0, at + new Vec2(-4.5f, 1f)); Raise("ca_silo", 0, at + new Vec2(-4.5f, -1.5f)); Raise("ca_power", 0, at + new Vec2(4.8f, 2.6f)); Raise("ca_factory", 0, at + new Vec2(-0.5f, 5.5f));
            var ramp = new Vec2(r.Center.X, r.Origin.Y + ServiceSystem.DockLane);
            for (int i = 0; i < 4; i++)
            {
                var more = Put("ca_prospector", 0, ramp + new Vec2(0.4f + i * 1.9f, -3.2f - i * 0.3f), West);
                more.Cargo = more.Def.HarvestCapacity; more.CargoValue = more.Cargo * (i == 1 ? 2f : 1f);
                _w.Orders.ReturnCargo(new[] { more.Id }, 0, r.Id);
            }
            Unit On(int step) { foreach (var u in _w.UnitsOf(0)) if (u.ServiceId == r.Id && u.ServiceStep == step) return u; return null; }
            yield return Wait(() => On(ServiceSystem.Entering) is Unit e && Mathf.Abs(e.Pos.X - r.Center.X) < 1.8f, 20f);
            yield return Settle(0.2f);
            yield return Film("harvest", 7f, ramp, new Pose(-46, 15, 8.5f, 34, 0.8f, -0.4f), new Pose(-22, 11, 6.4f, 34, 0.4f, -0.1f));
        }

        // ------------------------------------------------------------------ the big fight
        IEnumerator Clash()
        {
            yield return Load(Setup("dust_basin", FactionId.Alliance, FactionId.Dominion));
            var at = Ground(17, 8);

            var left = Block(0, at + new Vec2(-6f, 0), East, 1.7f, 2.1f, 1f, true, "ca_sabre ca_hero ca_sabre", "ca_warden ca_sabre ca_warden", "ca_sabre ca_thunderhead ca_sabre", "ca_warden ca_arbiter ca_warden");
            _w.Orders.Move(Ids(left), 0, at + new Vec2(9f, 0));
            yield return Settle(0.8f);
            yield return Film("march_alliance", 5f, Middle(left), new Pose(-62, 9, 8f, 32, 1.5f, 0f, 0.5f), new Pose(-38, 7, 6.5f, 32, 1.5f, 0f, 0.5f), () => Seen(left));
            yield return Sweep();

            var right = Block(1, at + new Vec2(7f, 0), West, 1.8f, 2.3f, 1f, true, "id_ravager id_hero id_ravager", "id_behemoth id_ravager id_behemoth", "id_ravager id_hailstorm id_ravager", "id_behemoth id_anvil id_behemoth");
            _w.Orders.Move(Ids(right), 1, at + new Vec2(-9f, 0));
            yield return Settle(0.8f);
            yield return Film("march_dominion", 5f, Middle(right), new Pose(68, 8, 8f, 32, -1.5f, 0f, 0.5f), new Pose(48, 6, 6.5f, 32, -1.5f, 0f, 0.5f), () => Seen(right));
            yield return Sweep();

            // Both lines, a moment before the first shot.
            left = Army(0, at + new Vec2(-7f, 0), East, 2.2f); right = Army(1, at + new Vec2(7f, 0), West, 2.2f);
            foreach (var u in left) u.Stance = Stance.HoldFire; foreach (var u in right) u.Stance = Stance.HoldFire;
            _w.Orders.Move(Ids(left), 0, at + new Vec2(-4.5f, 0)); _w.Orders.Move(Ids(right), 1, at + new Vec2(4.5f, 0));
            yield return Film("face_off", 3f, at, new Pose(-14, 10, 17, 42), new Pose(-4, 7, 14, 42));
            foreach (var u in left) u.Stance = Stance.Aggressive; foreach (var u in right) u.Stance = Stance.Aggressive;
            _w.Orders.AttackMove(Ids(left), 0, at + new Vec2(6f, 0)); _w.Orders.AttackMove(Ids(right), 1, at + new Vec2(-6f, 0));
            yield return Settle(0.8f);
            yield return Film("clash_wide", 5f, at, new Pose(-12, 24, 19, 38), new Pose(14, 18, 14, 38));
            yield return Film("clash_low", 4f, at, new Pose(70, 9, 9f, 38, -3f, 0f, 0.6f), new Pose(88, 8, 7.5f, 38, -1f, 0f, 0.6f));
            yield return Film("clash_close", 4f, at, new Pose(-60, 12, 9f, 34, 2f, 1f), new Pose(-80, 10, 7f, 34, 0f, 0f));
            yield return Sweep();

            var guns = Block(0, at + new Vec2(-5f, 0), East, 1.9f, 2.2f, 1f, false, "ca_thunderhead ca_thunderhead ca_thunderhead ca_thunderhead", "ca_arbiter ca_arbiter ca_arbiter");
            var prey = Block(1, at + new Vec2(4.5f, 0), West, 1.6f, 1.8f, 0.7f, true, "id_ravager id_ravager id_ravager id_ravager", "id_jackal id_hailstorm id_jackal");
            _w.Orders.ForceFire(Ids(guns), 0, at + new Vec2(4.5f, 0));
            yield return Settle(0.9f);
            yield return Film("artillery", 4f, at, new Pose(62, 14, 9f, 40, -4f, 0f), new Pose(76, 10, 7.5f, 40, -3f, 0f));
            yield return Sweep();

            // Fire tanks against foot soldiers.
            var burn = Block(1, at + new Vec2(3.4f, 0), West, 1.7f, 2f, 1.4f, false, "id_hellbrand id_hellbrand id_hellbrand", "id_behemoth id_behemoth");
            Block(0, at + new Vec2(-1.6f, 0), East, 0.8f, 0.9f, 2f, false, "ca_rifleman ca_lancer ca_rifleman ca_lancer ca_rifleman ca_lancer", "ca_bulwark ca_bulwark ca_bulwark ca_bulwark ca_bulwark");
            _w.Orders.AttackMove(Ids(burn), 1, at + new Vec2(-4f, 0));
            yield return Settle(1f);
            yield return Film("flames", 4f, at, new Pose(-38, 13, 8f, 34, 1f, 0f), new Pose(-14, 10, 6.5f, 34, 0f, 0f));
            yield return Sweep();

            // The heroes of the two old enemies meet.
            var varga = Put("ca_hero", 0, at + new Vec2(-2.1f, 0), East, 3f); var drask = Put("id_hero", 1, at + new Vec2(2.1f, 0), West, 3f);
            varga.Rank = drask.Rank = 3;
            _w.Orders.Attack(new[] { varga.Id }, 0, drask.Id); _w.Orders.Attack(new[] { drask.Id }, 1, varga.Id);
            yield return Settle(0.5f);
            yield return Film("heroes", 4f, at, new Pose(-34, 9, 7f, 34), new Pose(-6, 7, 5.6f, 34));
        }

        List<Unit> Army(int owner, Vec2 front, float facing, float health) => owner == 0
            ? Block(0, front, facing, 1.75f, 2f, health, false, "ca_sabre ca_warden ca_sabre ca_hero ca_sabre ca_warden ca_sabre", "ca_bulwark ca_lancer ca_warden ca_lancer ca_warden ca_lancer ca_bulwark", "ca_thunderhead ca_sabre ca_arbiter ca_sabre ca_thunderhead")
            : Block(1, front, facing, 1.75f, 2f, health, false, "id_ravager id_behemoth id_ravager id_hero id_ravager id_behemoth id_ravager", "id_ironclad id_breacher id_behemoth id_breacher id_behemoth id_breacher id_ironclad", "id_hailstorm id_ravager id_anvil id_ravager id_hailstorm");

        // ------------------------------------------------------------------ five sides, each on ground of its own
        IEnumerator Sides()
        {
            yield return Side("twin_rivers", FactionId.Alliance, 0, "ca", "factory", new[] { "ca_hero", "ca_sabre ca_sabre", "ca_warden ca_thunderhead ca_warden", "ca_bulwark ca_lancer ca_rifleman ca_lancer ca_bulwark" }, "ca_hornet");
            yield return Side("scorched_plateau", FactionId.Dominion, 1, "id", "factory", new[] { "id_hero", "id_ravager id_ravager", "id_behemoth id_hailstorm id_behemoth", "id_ironclad id_breacher id_levy id_breacher id_ironclad" }, "id_harrow");
            yield return Side("dust_basin", FactionId.Militia, 2, "fm", "factory", new[] { "fm_hero", "fm_technical fm_technical", "fm_patchwork fm_firecracker fm_patchwork", "fm_gunner fm_rocketeer fm_fighter fm_rocketeer fm_gunner" }, "fm_duster");
            yield return Side("glacier_bay", FactionId.Mirror, 5, "mc", "factory", new[] { "mc_hero", "mc_prism mc_prism", "mc_facade mc_shardfall mc_facade", "mc_agent mc_needle mc_glasscoat mc_needle mc_agent" }, "mc_wisp");
            yield return Side("crossroads", FactionId.Warlords, 3, "wl", "factory", new[] { "wl_hero", "wl_baron wl_baron", "wl_conqueror wl_dragon wl_conqueror", "wl_shieldbearer wl_giantslayer wl_executioner wl_giantslayer wl_shieldbearer" }, "wl_wyvern");
        }

        IEnumerator Side(string map, FactionId f, int color, string prefix, string back, string[] rows, string flyer)
        {
            yield return Load(Setup(map, f, f == FactionId.Dominion ? FactionId.Alliance : FactionId.Dominion, color, color == 1 ? 0 : 1));
            var at = Ground(11, 7);
            Raise(prefix + "_" + back, 0, at + new Vec2(-7.5f, 2.8f)); Raise(prefix + "_radar", 0, at + new Vec2(-7.5f, -1.2f)); Raise(prefix + "_power", 0, at + new Vec2(-7.5f, -4.6f));
            yield return Settle(2f);
            // A wedge that drives towards the camera.
            var us = Block(0, at + new Vec2(-0.5f, 0), East, 1.6f, 1.55f, 1f, true, rows);
            _w.Orders.Move(Ids(us), 0, at + new Vec2(9f, 0));
            var over = Put(flyer, 0, at + new Vec2(-17f, 3.4f), East, 1f, true); var other = Put(flyer, 0, at + new Vec2(-17f, -3f), East, 1f, true);
            _w.Orders.Move(new[] { over.Id }, 0, at + new Vec2(14f, 2.2f)); _w.Orders.Move(new[] { other.Id }, 0, at + new Vec2(14f, -2.2f));
            yield return Settle(0.5f);
            yield return Film("side_" + prefix, 3.4f, us[0].Pos, new Pose(-68, 11, 6.2f, 36, -0.7f, 0f, 0.55f), new Pose(-98, 9, 7.2f, 36, -0.7f, 0f, 0.6f), () => Seen(us[0]));
        }

        // ------------------------------------------------------------------ copies and hacking
        IEnumerator MirrorTricks()
        {
            yield return Load(Setup("frostbite_pass", FactionId.Mirror, FactionId.Dominion, 5, 1));
            var at = Ground(11, 7);
            var one = Put("mc_hero", 0, at + new Vec2(-2f, 0), East, 3f, true);
            yield return Settle(0.4f);
            bool cast = false;
            yield return Film("trick_copies", 4.5f, at, new Pose(-52, 14, 6.6f, 34, -2f, 0f), new Pose(-76, 13, 7.4f, 34, -1.7f, 0f), null, 1f, t =>
            {
                if (cast || t < 0.9f) return;
                cast = true; _w.Orders.UseAbility(new[] { one.Id }, 0, "decoys", one.Pos);
            });
            yield return Sweep();

            // A tank column whose own heavy tank changes sides.
            var column = Block(1, at + new Vec2(1.5f, 0), West, 2f, 2f, 1f, true, "id_behemoth", "id_ravager id_ravager", "id_ravager");
            var spies = Block(0, at + new Vec2(-3.2f, 0), East, 1f, 1f, 1f, true, "mc_hacker mc_hacker", "mc_agent");
            yield return Settle(0.4f);
            cast = false; bool turned = false;
            yield return Film("trick_hack", 5f, at, new Pose(52, 14, 7.4f, 36, -1f, 0f), new Pose(28, 11, 6f, 36, 1.4f, 0f), null, 1f, t =>
            {
                if (!cast && t > 0.7f) { cast = true; _w.Orders.UseAbility(new[] { spies[0].Id }, 0, "hack", column[0].Pos, column[0].Id); }
                if (!turned && t > 1.7f) { turned = true; column[0].Stance = Stance.Aggressive; _w.Orders.Attack(new[] { column[0].Id }, 0, column[1].Id); }
            });
        }

        // ------------------------------------------------------------------ tunnels, bombs, theft, and the Warlords' banner
        IEnumerator MilitiaTricks()
        {
            yield return Load(Setup("dust_basin", FactionId.Militia, FactionId.Alliance, 2, 0));
            var at = Ground(15, 8);
            var one = Raise("fm_tunnel", 0, at + new Vec2(-12f, 0)); var two = Raise("fm_tunnel", 0, at + new Vec2(1f, 0));
            var men = Block(0, at + new Vec2(-9.6f, 0), West, 0.7f, 0.8f, 1f, true, "fm_fighter fm_rocketeer fm_fighter fm_rocketeer", "fm_gunner fm_fighter fm_molotov fm_fighter", "fm_technical fm_technical");
            _w.Orders.Tunnel(Ids(men), 0, two.Id);
            yield return Wait(() => { foreach (var u in men) if (Vec2.Distance(u.Pos, two.Center) < 3f && !u.IsInside) return true; return false; }, 25f);
            yield return Film("trick_tunnel", 4.5f, two.Center, new Pose(-34, 16, 6.5f, 34), new Pose(-6, 13, 5.8f, 34));
            yield return Sweep();

            // Car bombs into a gun line.
            var prey = Block(1, at + new Vec2(4f, 0), West, 1.7f, 1.8f, 0.55f, true, "ca_sabre ca_sabre ca_sabre", "ca_thunderhead ca_warden ca_thunderhead");
            var bombs = Block(0, at + new Vec2(-3.5f, 0), East, 1.7f, 1.5f, 3f, false, "fm_carbomb fm_carbomb fm_carbomb");
            for (int i = 0; i < 3; i++) _w.Orders.Attack(new[] { bombs[i].Id }, 0, prey[i].Id);
            yield return Settle(0.2f);
            yield return Film("trick_carbomb", 4.5f, at, new Pose(-22, 14, 9f, 36, 0f, 0f), new Pose(-4, 11, 7.5f, 36, 3f, 0f));
            yield return Sweep();

            // Two thieves and one tank.
            var tank = Put("ca_warden", 1, at + new Vec2(1.5f, 0), West, 1f, true); tank.Facing = tank.TurretFacing = North;
            var thief = Put("fm_hijacker", 0, at + new Vec2(-0.9f, -0.6f), East, 3f, true);
            _w.Orders.Hijack(new[] { thief.Id }, 0, tank.Id);
            bool off = false;
            yield return Settle(0.2f);
            yield return Film("trick_hijack", 4.5f, tank.Pos, new Pose(18, 13, 5.2f, 34, -0.6f, 0f), new Pose(48, 11, 6f, 34, 0f, 0f), null, 1f, t =>
            {
                if (!off && tank.Owner == 0) { off = true; _w.Orders.Move(new[] { tank.Id }, 0, at + new Vec2(1.5f, 9f)); }
            });

            yield return Load(Setup("crossroads", FactionId.Warlords, FactionId.Alliance, 3, 0));
            at = Ground(13, 7);
            var lords = Block(0, at + new Vec2(-2f, 0), East, 1.7f, 1.8f, 2f, false, "wl_baron wl_conqueror wl_baron", "wl_shieldbearer wl_giantslayer wl_executioner wl_shieldbearer", "wl_rainmaker wl_rainmaker");
            Block(1, at + new Vec2(5.2f, 0), West, 1.7f, 1.8f, 1.2f, false, "ca_sabre ca_sabre ca_sabre ca_sabre", "ca_lancer ca_lancer ca_lancer ca_lancer");
            foreach (var u in lords) u.Hp *= 0.6f;
            _w.Orders.AttackMove(Ids(lords), 0, at + new Vec2(6f, 0));
            bool raised = false;
            yield return Settle(0.8f);
            yield return Film("trick_banner", 5f, at, new Pose(58, 17, 9.5f, 36, -1.5f, 0f), new Pose(78, 12, 8f, 36, -0.5f, 0f), null, 1f, t =>
            {
                if (!raised && t > 0.7f) { raised = true; Power(0, SupportPowerKind.WarBanner, at + new Vec2(-1.5f, 0)); }
            });
        }

        // ------------------------------------------------------------------ powers from the sky
        IEnumerator Powers()
        {
            yield return Load(Setup("scorched_plateau", FactionId.Alliance, FactionId.Dominion));
            var at = Ground(12, 8);
            List<Unit> Target(int owner) => Block(owner, at + new Vec2(-1.8f, 0), West, 1.7f, 1.8f, 1f, true,
                owner == 1 ? "id_ravager id_behemoth id_ravager id_behemoth" : "ca_sabre ca_warden ca_sabre ca_warden", owner == 1 ? "id_hailstorm id_ravager id_hailstorm" : "ca_thunderhead ca_sabre ca_thunderhead", owner == 1 ? "id_ironclad id_breacher id_ironclad" : "ca_bulwark ca_lancer ca_bulwark");
            IEnumerator Strike(string name, int by, SupportPowerKind kind, float before, float seconds, Pose a, Pose b)
            {
                Target(1 - by);
                Power(by, kind, at);
                yield return Settle(Mathf.Max(0f, SupportPowerSystem.Def(kind).WarningTime - before));
                yield return Film(name, seconds, at, a, b);
                yield return Sweep();
            }
            yield return Strike("power_volt", 0, SupportPowerKind.VoltSurge, 0.8f, 3.6f, new Pose(-20, 15, 11f, 38), new Pose(-4, 11, 9.5f, 38));
            yield return Strike("power_ember", 1, SupportPowerKind.EmberStorm, 0.8f, 3.6f, new Pose(24, 15, 11f, 38), new Pose(8, 11, 9.5f, 38));
            yield return Strike("power_emp", 0, SupportPowerKind.EmpPulse, 0.6f, 3f, new Pose(-30, 14, 10f, 38), new Pose(-16, 11, 8.5f, 38));
            yield return Strike("power_airstrike", 0, SupportPowerKind.Airstrike, 1.2f, 4.5f, new Pose(20, 13, 11f, 38), new Pose(0, 10, 9.5f, 38));
            yield return Strike("power_barrage", 1, SupportPowerKind.Bombardment, 0.3f, 4.5f, new Pose(10, 13, 11f, 38), new Pose(-10, 10, 9.5f, 38));
            // The two superweapons, on bases.
            Raise("id_factory", 1, at + new Vec2(-4f, 3f)); Raise("id_power", 1, at + new Vec2(3.5f, 3.4f)); Raise("id_radar", 1, at + new Vec2(4.2f, -0.6f)); Raise("id_barracks", 1, at + new Vec2(-4.5f, -1.4f));
            Block(1, at + new Vec2(0.5f, -2.6f), South, 1.6f, 1.7f, 1f, true, "id_ravager id_behemoth id_ravager", "id_ironclad id_breacher id_ironclad");
            Power(0, SupportPowerKind.OrbitalLance, at);
            yield return Settle(SupportPowerSystem.Def(SupportPowerKind.OrbitalLance).WarningTime - 2f);
            yield return Film("super_helios", 7f, at, new Pose(-10, 11, 17, 44, 0, 0, 2.4f), new Pose(8, 9, 14.5f, 44, 0, 0, 2.2f));
            yield return Sweep();
            foreach (var b in _w.BuildingsOf(1)) if (Vec2.Distance(b.Center, at) < 9f) b.Hp = 0.5f * b.MaxHp;

            var hall = Ground(11, 8);
            Raise("ca_superweapon", 0, hall + new Vec2(0, 3f)); Raise("ca_factory", 0, hall + new Vec2(-5f, 0)); Raise("ca_advpower", 0, hall + new Vec2(5f, 0.5f)); Raise("ca_radar", 0, hall + new Vec2(-1f, -3f));
            Block(0, hall + new Vec2(3.4f, -3.4f), South, 1.6f, 1.6f, 1f, true, "ca_sabre ca_warden ca_sabre", "ca_bulwark ca_lancer ca_bulwark");
            Power(1, SupportPowerKind.HammerfallMissile, hall);
            yield return Settle(SupportPowerSystem.Def(SupportPowerKind.HammerfallMissile).WarningTime - 2.6f);
            yield return Film("super_hammerfall", 5f, hall, new Pose(-48, 12, 15, 42, 0, 0, 1.6f), new Pose(-38, 10, 13, 42, 0, 0, 1.4f));
            yield return Film("super_aftermath", 5f, hall, new Pose(-30, 12, 11, 36), new Pose(-10, 9, 9, 36));
        }

        // ------------------------------------------------------------------ in the air
        IEnumerator Air()
        {
            yield return Load(Setup("twin_rivers", FactionId.Alliance, FactionId.Dominion));
            var at = Ground(13, 8);
            var field = Raise("ca_hangar", 0, at + new Vec2(-3f, 0));
            yield return Settle(0.3f);
            var pilots = new List<Unit>();
            for (int i = 0; i < 2; i++) { var u = _w.SpawnUnit("ca_falcon", 0, field.Center + new Vec2(i, 0), East); pilots.Add(u); }
            _w.Orders.ReturnToBase(Ids(pilots), 0);
            yield return Wait(() => pilots.TrueForAll(p => p.AState == AirState.Docked), 40f);
            _w.Orders.Move(Ids(pilots), 0, at + new Vec2(16f, 0));
            yield return Film("air_takeoff", 3f, field.Center, new Pose(-40, 10, 6f, 40, 0, 0, 0.5f), new Pose(-70, -2, 6.5f, 40, 0, 0, 4f), () => Seen(pilots[0]), 0.6f);
            yield return Sweep();

            var ours = Block(0, at + new Vec2(-7f, 0), East, 2.4f, 2.2f, 1.6f, false, "ca_falcon ca_falcon ca_falcon");
            var theirs = Block(1, at + new Vec2(7f, 0.7f), West, 2.4f, 2.2f, 0.9f, false, "id_vulture id_vulture id_vulture");
            for (int i = 0; i < 3; i++) { _w.Orders.Attack(new[] { ours[i].Id }, 0, theirs[i].Id); _w.Orders.Attack(new[] { theirs[i].Id }, 1, ours[i].Id); }
            yield return Film("air_duel", 4f, at, new Pose(-20, 5, 11, 40, 0, 0, 4.4f), new Pose(10, 2, 8.5f, 40, 0, 0, 4.6f), null, 0.55f);
            yield return Sweep();

            var birds = Block(0, at + new Vec2(-4f, 0), East, 2f, 2f, 2f, false, "ca_hornet ca_hornet ca_hornet");
            Block(1, at + new Vec2(3.5f, 0), West, 1.7f, 1.8f, 0.8f, true, "id_ravager id_ravager id_ravager", "id_hailstorm id_jackal id_hailstorm");
            _w.Orders.AttackMove(Ids(birds), 0, at + new Vec2(3.5f, 0));
            yield return Settle(0.5f);
            yield return Film("air_gunships", 4f, at, new Pose(64, 12, 9f, 42, -1f, 0, 2.4f), new Pose(88, 9, 7.5f, 42, 0f, 0, 2.4f));
            yield return Sweep();

            var bombers = Block(1, at + new Vec2(9f, 0), West, 2.8f, 2f, 3f, false, "id_leviathan id_leviathan id_leviathan");
            Raise("ca_factory", 0, at + new Vec2(-3f, 0)); Raise("ca_power", 0, at + new Vec2(-3f, 4f)); Raise("ca_barracks", 0, at + new Vec2(-3f, -4f));
            var marks = new List<Building>(); foreach (var b in _w.BuildingsOf(0)) if (Vec2.Distance(b.Center, at) < 7f && b.Id != field.Id) marks.Add(b);
            for (int i = 0; i < 3; i++) _w.Orders.Attack(new[] { bombers[i].Id }, 1, marks[i % marks.Count].Id);
            yield return Settle(0.4f);
            yield return Film("air_bombers", 5f, at, new Pose(-34, 10, 14, 44, -1f, 0, 2.6f), new Pose(-10, 7, 12, 44, -2f, 0, 2.4f));
        }

        // ------------------------------------------------------------------ other places
        IEnumerator Winter()
        {
            yield return Load(Setup("frostbite_pass", FactionId.Alliance, FactionId.Dominion));
            var at = Ground(13, 8);
            var left = Army(0, at + new Vec2(-5f, 0), East, 2f); var right = Army(1, at + new Vec2(5f, 0), West, 1.4f);
            _w.Orders.AttackMove(Ids(left), 0, at + new Vec2(7f, 0)); _w.Orders.AttackMove(Ids(right), 1, at + new Vec2(-7f, 0));
            yield return Settle(1.2f);
            yield return Film("map_winter", 4f, at, new Pose(30, 22, 17, 38), new Pose(10, 17, 13, 38));
            yield return Grown("scorched_plateau", FactionId.Militia, FactionId.Warlords, 2, 3, 6f);
            yield return Settle(1f);
            yield return Film("map_desert", 4f, Base(1), new Pose(Inward(1) - 20, 23, 21, 34), new Pose(Inward(1) + 6, 18, 17, 34));
            yield return Film("map_desert2", 4f, Base(0), new Pose(Inward(0) + 20, 23, 21, 34), new Pose(Inward(0) - 6, 18, 17, 34));
            yield return Grown("glacier_bay", FactionId.Mirror, FactionId.Dominion, 5, 1, 6f);
            yield return Settle(1f);
            yield return Film("map_glacier", 4f, Base(0), new Pose(-20, 24, 22, 34), new Pose(6, 19, 18, 34));
        }

        IEnumerator Sea()
        {
            yield return Load(Setup("iron_strait", FactionId.Alliance, FactionId.Dominion));
            var at = Ground(9, 7, true);
            var ours = Block(0, at + new Vec2(-4.5f, 0), East, 3f, 3.2f, 1.4f, false, "ca_vigilant ca_sovereign ca_vigilant", "ca_swift ca_tempest ca_swift");
            var theirs = Block(1, at + new Vec2(4.5f, 0), West, 3f, 3.2f, 0.7f, false, "id_bastion id_monarch id_bastion", "id_pike id_scourge id_pike");
            _w.Orders.AttackMove(Ids(ours), 0, at + new Vec2(3f, 0)); _w.Orders.AttackMove(Ids(theirs), 1, at + new Vec2(-3f, 0));
            yield return Settle(1f);
            yield return Film("map_sea", 5f, at, new Pose(-34, 15, 14, 38), new Pose(-12, 10, 11, 38));
            yield return Film("sea_broadside", 4f, at, new Pose(58, 9, 10, 38, -3f, 0), new Pose(74, 7, 8.5f, 38, -2f, 0));
        }

        IEnumerator Bridge()
        {
            yield return Load(Setup("twin_rivers", FactionId.Alliance, FactionId.Dominion));
            if (_w.Bridges.Count == 0) yield break;
            var mid = _w.Bridges.CenterOf(1);
            foreach (var c in _w.Bridges.CellsOf(1))
                if (Mathf.Abs(c.X + 0.5f - mid.X) + Mathf.Abs(c.Y + 0.5f - mid.Y) < 3.5f && (c.X + c.Y) % 3 == 0) Put(c.X % 2 == 0 ? "id_ravager" : "id_jackal", 1, c.Center, West, 1f, true);
            _w.Bridges.Damage(1, BridgeSystem.MaxHp * 0.7f, 0);
            yield return Settle(1f);
            bool down = false;
            yield return Film("bridge", 5f, mid, new Pose(24, 15, 11, 38), new Pose(46, 11, 9, 38), null, 1f, t =>
            {
                if (!down && t > 1.2f) { down = true; _w.Bridges.Damage(1, 99999f, 0); }
            });
        }

        IEnumerator Storm()
        {
            var c = Setup("crossroads", FactionId.Alliance, FactionId.Warlords, 0, 3); c.Settings.Twists = Twist.Storms;
            yield return Load(c);
            var at = Ground(13, 7);
            var left = Army(0, at + new Vec2(-5f, 0), East, 2f);
            var right = Block(1, at + new Vec2(5f, 0), West, 1.8f, 2f, 1.6f, false, "wl_baron wl_conqueror wl_hero wl_conqueror wl_baron", "wl_dragon wl_shieldbearer wl_giantslayer wl_shieldbearer wl_dragon", "wl_rainmaker wl_thunderer wl_rainmaker");
            foreach (var u in left) u.Stance = Stance.HoldFire; foreach (var u in right) u.Stance = Stance.HoldFire;
            _w.Field.State.NextStorm = _w.Time;
            yield return Settle(8f);
            foreach (var u in left) u.Stance = Stance.Aggressive; foreach (var u in right) u.Stance = Stance.Aggressive;
            _w.Orders.AttackMove(Ids(left), 0, at + new Vec2(7f, 0)); _w.Orders.AttackMove(Ids(right), 1, at + new Vec2(-7f, 0));
            yield return Settle(0.9f);
            yield return Film("storm", 8f, at, new Pose(-26, 18, 14, 38), new Pose(12, 11, 10, 38));
        }

        /// <summary>Four armies at one crossroads.</summary>
        IEnumerator Four()
        {
            var c = Setup("crossroads", FactionId.Alliance, FactionId.Dominion);
            c.Slots.Add(new SlotConfig { Human = true, Faction = FactionId.Militia, Team = 2, Color = 2, Name = "Third" });
            c.Slots.Add(new SlotConfig { Human = true, Faction = FactionId.Mirror, Team = 3, Color = 5, Name = "Fourth" });
            yield return Load(c);
            var at = Ground(11, 11);
            void Come(int owner, float from, params string[] rows)
            {
                var us = Block(owner, at + Vec2.FromAngle(from) * 5.5f, from + SMath.PI, 1.6f, 1.8f, 1.8f, false, rows);
                _w.Orders.AttackMove(Ids(us), owner, at - Vec2.FromAngle(from) * 2f);
            }
            Come(0, SMath.PI, "ca_sabre ca_hero ca_sabre", "ca_warden ca_thunderhead ca_warden", "ca_rifleman ca_lancer ca_rifleman");
            Come(1, 0f, "id_ravager id_hero id_ravager", "id_behemoth id_hailstorm id_behemoth", "id_levy id_breacher id_levy");
            Come(2, SMath.PI * 0.5f, "fm_technical fm_hero fm_technical", "fm_patchwork fm_firecracker fm_patchwork", "fm_fighter fm_rocketeer fm_fighter");
            Come(3, -SMath.PI * 0.5f, "mc_prism mc_hero mc_prism", "mc_facade mc_shardfall mc_facade", "mc_agent mc_needle mc_agent");
            yield return Settle(1f);
            yield return Film("four", 5f, at, new Pose(-40, 30, 17, 40), new Pose(-10, 24, 14, 40));
        }

        IEnumerator Shelter()
        {
            yield return Load(Setup("dust_basin", FactionId.Alliance, FactionId.Dominion));
            var at = Ground(11, 7); int nobody = _w.Players.Find(p => p.IsNeutral)?.Id ?? 2;
            var house = _w.SpawnBuilding("shelter_block", nobody, Int2.Floor(at));
            var men = Block(0, at + new Vec2(-2f, 0), East, 0.8f, 0.8f, 1f, true, "ca_rifleman ca_lancer ca_rifleman ca_lancer");
            _w.Orders.Garrison(Ids(men), 0, house.Id);
            yield return Wait(() => house.Garrison.Count >= 4, 12f);
            var foes = Block(1, house.Center + new Vec2(5f, 0), West, 1.6f, 1.6f, 1f, false, "id_ravager id_ravager", "id_levy id_ironclad id_levy id_breacher");
            _w.Orders.Attack(Ids(foes), 1, house.Id);
            yield return Settle(1.2f);
            yield return Film("shelter", 4.5f, house.Center, new Pose(34, 15, 9, 36, 0.8f, 0), new Pose(56, 12, 8f, 36, 1.4f, 0));
        }

        // ------------------------------------------------------------------ in the driver's seat
        IEnumerator Drive()
        {
            var c = Setup("dust_basin", FactionId.Alliance, FactionId.Dominion);
            yield return Load(c, true);
            var at = Ground(17, 7);
            Radar();
            var tank = Put("ca_hero", 0, at + new Vec2(-6f, 0), East, 6f); tank.Rank = 2;
            var foes = Block(1, at + new Vec2(3f, 0), West, 2.4f, 2.4f, 0.6f, false, "id_ravager id_ravager id_ravager", "id_jackal id_hailstorm id_jackal", "id_ravager id_ravager");
                        var wing = Block(0, at + new Vec2(-6.5f, 0), East, 6f, 2f, 5f, false, "ca_sabre ca_sabre");
            for (int i = 0; i < foes.Count; i++) _w.Orders.Attack(new[] { foes[i].Id }, 1, wing[i % 2].Id);
            _w.Orders.AttackMove(Ids(wing), 0, at + new Vec2(4f, 0));
            yield return Settle(0.4f);
            _s.Pilot.Take(tank);
            _s.Pilot.Script = new UnitPilot.Hand { Forward = 1 };
            yield return Settle(0.6f);
            Hud(true);
            yield return Roll("drive_tank", 8f, t =>
            {
                // Turn towards the closest target that still stands.
                Unit best = null; foreach (var f in foes) if (!f.Dead && (best == null || Vec2.Distance(f.Pos, tank.Pos) < Vec2.Distance(best.Pos, tank.Pos))) best = f;
                float turn = 0f;
                if (best != null) turn = Mathf.Clamp(Mathf.DeltaAngle(_s.Cam.Cam.transform.eulerAngles.y, 90f - (best.Pos - tank.Pos).Angle * Mathf.Rad2Deg) * 3f, -45f, 45f);
                _s.Pilot.Script = new UnitPilot.Hand { Forward = t < 0.45f ? 1 : 0, Fire = best != null && t > 0.12f, Turn = new Vector2(turn, 0f) };
            });
            _s.Pilot.Leave();
            Hud(false);

            // The same from a helicopter.
            yield return Sweep();
            var bird = Put("ca_hornet", 0, at + new Vec2(-9f, 0), East, 6f);
            foes = Block(1, at + new Vec2(4f, 0), West, 2f, 2.2f, 0.6f, true, "id_ravager id_hailstorm id_ravager", "id_behemoth id_jackal id_behemoth");
            yield return Settle(0.3f);
            _s.Pilot.Take(bird); _s.Pilot.Script = new UnitPilot.Hand { Forward = 1 };
            yield return Settle(0.6f);
            Hud(true);
            yield return Roll("drive_heli", 6f, t =>
            {
                Unit best = null; foreach (var f in foes) if (!f.Dead && (best == null || Vec2.Distance(f.Pos, bird.Pos) < Vec2.Distance(best.Pos, bird.Pos))) best = f;
                float turn = best == null ? 0f : Mathf.Clamp(Mathf.DeltaAngle(_s.Cam.Cam.transform.eulerAngles.y, 90f - (best.Pos - bird.Pos).Angle * Mathf.Rad2Deg) * 3f, -45f, 45f);
                _s.Pilot.Script = new UnitPilot.Hand { Forward = t < 0.4f ? 1 : 0, Fire = best != null && t > 0.12f, Turn = new Vector2(turn, t < 0.25f ? -7f : 0f) };
            });
            _s.Pilot.Leave();
        }

        /// <summary>A working radar in the own base, so that the map in the corner shows something.</summary>
        void Radar()
        {
            var home = Base(0);
            foreach (var id in new[] { "ca_power", "ca_radar" })
            {
                var cell = _w.FindFreeCellNear(home + new Vec2(6f, id == "ca_radar" ? 4f : -4f), MoveClass.Vehicle, 6);
                if (cell.HasValue) _w.SpawnBuilding(id, 0, cell.Value);
            }
        }

        IEnumerator SoldierShot()
        {
            var c = Setup("twin_rivers", FactionId.Alliance, FactionId.Dominion);
            yield return Load(c, true);
            var at = Ground(13, 7); Radar();
            var me = Put("ca_rifleman", 0, at + new Vec2(-3.6f, -0.4f), East, 12f);
            var squad = Block(0, at + new Vec2(-2.6f, 0.8f), East, 1.1f, 0.9f, 4f, false, "ca_rifleman ca_lancer ca_bulwark ca_rifleman");
            var tanks = Block(0, at + new Vec2(-6.4f, 0), East, 6f, 2f, 3f, false, "ca_sabre ca_sabre");
            var foes = Block(1, at + new Vec2(3.5f, 0), West, 1f, 1f, 1.6f, false, "id_levy id_levy id_ironclad id_levy id_breacher id_levy", "id_levy id_ironclad id_levy id_levy", "id_ravager");
            _w.Orders.AttackMove(Ids(squad), 0, at + new Vec2(6f, 0.8f)); _w.Orders.AttackMove(Ids(tanks), 0, at + new Vec2(5f, 0));
            yield return Settle(0.2f);
            _s.Pilot.Take(me); _s.Pilot.Script = new UnitPilot.Hand { Forward = 1 };
            yield return Settle(0.8f);
            Hud(true);
            yield return Roll("soldier", 6f, t =>
            {
                Unit best = null; foreach (var f in foes) if (!f.Dead && (best == null || Vec2.Distance(f.Pos, me.Pos) < Vec2.Distance(best.Pos, me.Pos))) best = f;
                float turn = best == null ? 0f : Mathf.Clamp(Mathf.DeltaAngle(_s.Cam.Cam.transform.eulerAngles.y, 90f - (best.Pos - me.Pos).Angle * Mathf.Rad2Deg) * 3f, -50f, 50f);
                _s.Pilot.Script = new UnitPilot.Hand { Forward = t < 0.5f ? 1 : 0, Fire = best != null, Turn = new Vector2(turn, 0f) };
            });
            _s.Pilot.Leave();
        }

        // ------------------------------------------------------------------ Last Stand
        IEnumerator Horde()
        {
            var c = Setup("dust_basin", FactionId.Alliance, FactionId.Alliance, 0, 2);
            c.Settings.Mode = GameMode.LastStand; c.Slots[1].Team = 0;
            yield return Load(c);
            var at = Ground(15, 8); int horde = _w.Horde.Attackers().Id;
            for (int i = -3; i <= 3; i++) Raise(i % 2 == 0 ? "ca_avturret" : "ca_mgbunker", 0, at + new Vec2(-4f, i * 2.1f));
            Block(0, at + new Vec2(-6.5f, 0), East, 1.9f, 2f, 2f, false, "ca_sabre ca_warden ca_hero ca_warden ca_sabre", "ca_thunderhead ca_arbiter ca_thunderhead");
            foreach (var b in _w.BuildingsOf(0)) if (Vec2.Distance(b.Center, at) < 12f) { b.MaxHp *= 4f; b.Hp = b.MaxHp; }
            var wave = new List<Unit>();
            for (int i = 0; i < 3; i++)
                wave.AddRange(Block(horde, at + new Vec2(5f + i * 4.2f, 0), West, 1.25f, 1.3f, 1f, false, "id_levy id_ironclad id_levy id_breacher id_levy id_levy id_breacher id_levy id_ironclad id_levy", "id_ravager - id_ravager - id_behemoth - id_ravager - id_ravager", "id_levy id_pyre id_levy id_breacher id_levy id_levy id_pyre id_levy"));
            _w.Orders.AttackMove(Ids(wave), horde, at + new Vec2(-6f, 0));
            yield return Settle(1.4f);
            yield return Film("horde", 6f, at, new Pose(76, 24, 15, 42, -4f, 0), new Pose(92, 17, 12.5f, 42, -3f, 0));
            yield return Film("horde_low", 4f, at, new Pose(-20, 14, 12, 40, 0f, 0), new Pose(4, 10, 10, 40, 0f, 0));
        }

        // ------------------------------------------------------------------ the battle screen and the menus
        IEnumerator BattleScreen()
        {
            var c = Setup("twin_rivers", FactionId.Alliance, FactionId.Dominion); c.Settings.StartUnits = StartingUnits.Heavy;
            yield return Load(c, true);
            var home = Base(0);
            foreach (var id in new[] { "ca_power", "ca_power", "ca_factory", "ca_radar", "ca_hangar", "ca_techcenter" })
            {
                var d = Catalog.Building(id); bool done = false;
                for (int r = 5; r < 30 && !done; r++)
                    for (int k = 0; k < 24 && !done; k++)
                    {
                        var p = home + Vec2.FromAngle(k * 0.2618f) * r; var o = Int2.Floor(p); bool free = true;
                        for (int x = -1; x <= d.Width && free; x++) for (int y = -1; y <= d.Height && free; y++) free = _w.Map.PassableStatic(o.X + x, o.Y + y, MoveClass.Vehicle) && _w.BuildingAtCell(o.X + x, o.Y + y) == null;
                        if (free) { _w.SpawnBuilding(id, 0, o); done = true; }
                    }
            }
            var way = (new Vec2(_w.Map.Width * 0.5f, _w.Map.Height * 0.5f) - home).Normalized; var front = home + way * 9f;
            var ours = Block(0, front, way.Angle, 1.6f, 1.7f, 2f, false, "ca_sabre ca_hero ca_sabre", "ca_warden ca_thunderhead ca_warden", "ca_rifleman ca_lancer ca_bulwark ca_rifleman");
            ours[1].Rank = 3; ours[0].Rank = 1; ours[3].Rank = 2; foreach (var u in ours) if (u.NeedsPath) u.PathChoice = 1;
            foreach (var id in new[] { "ca_sabre", "ca_sabre", "ca_warden", "ca_rifleman", "ca_rifleman", "ca_lancer", "ca_hornet" }) _w.Orders.Enqueue(0, id);
            _s.Cam.LookAt(front); _s.Cam.Zoom = _s.Cam.TargetZoom = 9f;
            yield return Settle(3f);
            _s.Controller.Selection.Clear(); _s.Controller.Selection.AddRange(Ids(ours));
            var foes = Block(1, front + way * 9f, way.Angle + SMath.PI, 1.8f, 1.8f, 1f, false, "id_ravager id_behemoth id_ravager id_ravager id_behemoth", "id_ironclad id_breacher id_levy id_breacher id_ironclad", "id_hailstorm id_ravager id_hailstorm");
            _w.Orders.AttackMove(Ids(foes), 1, front); _w.Orders.AttackMove(Ids(ours), 0, front + way * 5f);
            yield return Settle(0.8f);
            _s.Overlay.Hidden = false; Hud(true);
            yield return Roll("screen", 7f, t => { _s.Cam.LookAt(front + way * (1f + 2f * t), false); });
            Hud(false);
        }

        IEnumerator MenuShots()
        {
            yield return Settle(0.5f);
            GameRoot.I.QuitToMenu();
            Hud(true);
            yield return Settle(1.5f);
            yield return Roll("menu_main", 3f);
            // A player who is some way into the campaign. Nothing of it is saved.
            var progress = CampaignProgress.Current; string player = ClientSettings.Current.PlayerName;
            var shown = new CampaignProgress { IntroSeen = true, AllianceUnlocked = 9, DominionUnlocked = 6 };
            foreach (var m in CampaignDatabase.Alliance) if (m.Index < 9) shown.Completed.Add(m.Id);
            CampaignProgress.Current = shown; ClientSettings.Current.PlayerName = "Commander";
            GameRoot.I.Go(UiScreen.Campaign); yield return Settle(0.8f);
            yield return Roll("menu_campaign", 3f);
            CampaignProgress.Current = progress;
            GameRoot.I.OpenSkirmish(false); yield return Settle(0.8f);
            int last = -1;
            // The map generator: a new map every half second.
            yield return Roll("menu_generator", 5f, t =>
            {
                int k = (int)(t * 9.99f);
                if (k == last) return;
                last = k;
                GameRoot.I.SkirmishMap(RandomMap.MapId(new RandomMapOptions { FourPlayers = k % 3 == 1, Size = 1 + k % 2, Theme = (MapTheme)(k % 4), Water = (k + 1) % 3, Seed = 4000 + k }));
            });
            var kept = RunProgress.Current;
            var run = WarRun.Start(FactionId.Alliance, 0, 11); RunProgress.Current = run;
            run.Won = 3; run.Carried.Perks.Add("perk_plating"); run.Carried.Perks.Add("perk_engines"); run.Carried.Powers.Add((int)SupportPowerKind.Airstrike);
            foreach (var id in new[] { "ca_warden", "ca_sabre", "ca_sabre", "ca_thunderhead", "ca_lancer" }) run.Carried.Units.Add(new Veteran { DefId = id, Rank = id == "ca_warden" ? 3 : 2, Path = 1 });
            GameRoot.I.Go(UiScreen.WarRun); yield return Settle(0.8f);
            yield return Roll("menu_run", 3f);
            RunProgress.Current = kept;
            GameRoot.I.Go(UiScreen.Multiplayer); yield return Settle(0.8f);
            yield return Roll("menu_online", 3f);
            ClientSettings.Current.PlayerName = player;
            GameRoot.I.OpenManual(FactionId.Warlords, 1); yield return Settle(0.8f);
            yield return Roll("menu_manual", 3f);
        }
    }
}
