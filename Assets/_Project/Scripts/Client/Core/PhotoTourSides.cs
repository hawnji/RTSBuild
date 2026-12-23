using System;
using System.Collections;
using System.Collections.Generic;
using RTS.Sim;
using UnityEngine;

namespace RTS.Client
{
    /// <summary>
    /// The part of the photo tour for the Free Militia, the Mirror Corps and the Warlords (option -tourSides): the field manual, a
    /// parade of units, a grown base of each side, and their tricks.
    /// </summary>
    public partial class PhotoTour
    {
        static readonly FactionId[] Young = { FactionId.Militia, FactionId.Mirror, FactionId.Warlords };

        IEnumerator SidesTour()
        {
            GameRoot.I.Go(UiScreen.Encyclopedia);
            for (int i = 0; i < Young.Length; i++)
            {
                GameRoot.I.OpenManual(Young[i], 0);
                yield return new WaitForSecondsRealtime(0.6f);
                yield return Shot("side_a_manual" + i);
            }
            GameRoot.I.OpenManual(FactionId.Warlords, 1);
            yield return new WaitForSecondsRealtime(0.6f);
            yield return Shot("side_a_manual_units");
            foreach (var f in Young) { yield return Parade(f); yield return GrownBase(f); }
            yield return Tricks();
        }

        static SkirmishConfig Open(FactionId a, FactionId b)
        {
            var c = new SkirmishConfig { MapId = "dust_basin" };
            c.Settings.StartBase = StartingBase.SmallBase; c.Settings.StartUnits = StartingUnits.MCVOnly; c.Settings.StartingCredits = 25000; c.Settings.Fog = RTS.Sim.FogMode.Off;
            c.Slots.Add(new SlotConfig { Human = true, Faction = a, Team = 0, Color = a == FactionId.Militia ? 2 : a == FactionId.Mirror ? 0 : 1, Name = "Commander" });
            c.Slots.Add(new SlotConfig { Faction = b, Team = 1, Color = 3, Difficulty = AIDifficulty.Easy, Name = "Enemy" });
            return c;
        }

        /// <summary>An open place near the middle of the map.</summary>
        static Vec2 Meadow(World w)
        {
            var mid = new Vec2(w.Map.Width * 0.5f, w.Map.Height * 0.5f); Vec2 best = mid; int most = -1;
            for (int y = -20; y <= 20; y += 4)
                for (int x = -20; x <= 20; x += 4)
                {
                    int n = 0; var c = mid + new Vec2(x, y);
                    for (int j = -7; j <= 7; j++) for (int i = -9; i <= 9; i++) if (w.Map.PassableStatic((int)c.X + i, (int)c.Y + j, MoveClass.Vehicle) && w.BuildingAtCell((int)c.X + i, (int)c.Y + j) == null) n++;
                    if (n > most) { most = n; best = c; }
                }
            return best;
        }

        IEnumerator Parade(FactionId f)
        {
            GameRoot.I.StartSkirmish(Open(f, FactionId.Dominion));
            yield return null;
            while (GameRoot.I.Screen != UiScreen.InGame) yield return null;
            var s = GameRoot.I.Session; var w = s.W; var at = Meadow(w);
            int men = 0, cars = 0, air = 0;
            foreach (var id in Catalog.Faction(f).Units)
            {
                var d = Catalog.Unit(id);
                Vec2 p;
                if (d.Category == UnitCategory.Infantry) p = at + new Vec2(-4.5f + men++ * 0.9f, -4f);
                else if (d.Category == UnitCategory.Vehicle) { p = at + new Vec2(-7f + cars % 8 * 2f, -1.5f + cars / 8 * 2.4f); cars++; }
                else if (d.Category == UnitCategory.Aircraft) p = at + new Vec2(-6f + air++ * 2.6f, 6.5f);
                else continue;
                var u = w.SpawnUnit(id, 0, p, -SMath.PI * 0.5f); u.Stance = Stance.HoldFire;
                if (u.IsAir) u.AState = AirState.Flying;
            }
            yield return View(s, at + new Vec2(0, 1f), 11f, "side_b_" + f + "_parade");
            yield return View(s, at + new Vec2(-1.5f, -4f), 4.5f, "side_b_" + f + "_infantry");
            yield return View(s, at + new Vec2(-3f, -0.5f), 6f, "side_b_" + f + "_vehicles");
        }

        IEnumerator GrownBase(FactionId f)
        {
            var c = Open(f, FactionId.Dominion); c.Spectator = true;
            foreach (var slot in c.Slots) { slot.Human = false; slot.Difficulty = AIDifficulty.Hard; }
            GameRoot.I.StartSkirmish(c);
            yield return null;
            while (GameRoot.I.Screen != UiScreen.InGame) yield return null;
            var s = GameRoot.I.Session; s.Speed = 8f;
            float end = Time.realtimeSinceStartup + 75f;
            while (s.W.Time < 420f && !s.W.GameOver && Time.realtimeSinceStartup < end) yield return null;
            s.Speed = 1f;
            yield return View(s, BaseOf(s, 0), 13f, "side_c_" + f + "_base");
            foreach (var b in s.W.BuildingsOf(0)) if (b.Def.Role == BuildingRole.Factory) { yield return View(s, b.Center, 6f, "side_c_" + f + "_close"); break; }
        }

        IEnumerator Tricks()
        {
            var c = Open(FactionId.Mirror, FactionId.Warlords); c.Slots[1].Human = true;
            GameRoot.I.StartSkirmish(c);
            yield return null;
            while (GameRoot.I.Screen != UiScreen.InGame) yield return null;
            var s = GameRoot.I.Session; var w = s.W; var at = Meadow(w);
            void Pick(params Unit[] us) { s.Controller.Selection.Clear(); foreach (var u in us) s.Controller.Selection.Add(u.Id); }

            var proj = w.SpawnUnit("mc_projector", 0, at); var foe = w.SpawnUnit("wl_baron", 1, at + new Vec2(7f, 0)); foe.Stance = Stance.HoldFire;
            var tower = w.SpawnBuilding("wl_mgbunker", 1, Int2.Floor(at + new Vec2(4f, 5f)));
            yield return new WaitForSecondsRealtime(0.5f);
            w.Orders.UseAbility(new[] { proj.Id }, 0, "decoys", proj.Pos); Pick(proj);
            yield return View(s, at + new Vec2(1f, 0), 7f, "side_d_copies");
            var hacker = w.SpawnUnit("mc_hacker", 0, at + new Vec2(1f, 4f)); Pick(hacker);
            yield return new WaitForSecondsRealtime(0.3f);
            w.Orders.UseAbility(new[] { hacker.Id }, 0, "hack", tower.Center, tower.Id);
            yield return View(s, tower.Center, 7f, "side_d_hack");
            s.Controller.Selection.Clear(); s.Controller.Selection.Add(tower.Id);
            yield return View(s, tower.Center, 6f, "side_d_hacked");

            GameRoot.I.StartSkirmish(Open(FactionId.Militia, FactionId.Warlords));
            yield return null;
            while (GameRoot.I.Screen != UiScreen.InGame) yield return null;
            s = GameRoot.I.Session; w = s.W; at = Meadow(w);
            var one = w.SpawnBuilding("fm_tunnel", 0, Int2.Floor(at + new Vec2(-6f, 0))); var two = w.SpawnBuilding("fm_tunnel", 0, Int2.Floor(at + new Vec2(5f, 1f)));
            var men = new List<Unit>(); for (int i = 0; i < 8; i++) men.Add(w.SpawnUnit(i % 2 == 0 ? "fm_fighter" : "fm_rocketeer", 0, at + new Vec2(-7f + i % 4, -3f - i / 4)));
            var sab = w.SpawnUnit("fm_saboteur", 0, at + new Vec2(4f, -4f));
            w.SpawnBuilding("fm_fake_factory", 0, Int2.Floor(at + new Vec2(-2f, 4f)));
            yield return new WaitForSecondsRealtime(0.5f);
            w.Orders.UseAbility(new[] { sab.Id }, 0, "mines", at + new Vec2(2f, -4f));
            Pick(men.ToArray());
            yield return View(s, at, 10f, "side_e_tunnels");
            var ids = new List<int>(); foreach (var u in men) ids.Add(u.Id);
            w.Orders.Tunnel(ids, 0, two.Id);
            float end = Time.realtimeSinceStartup + 12f;
            while (two.DistanceTo(men[0].Pos) > 5f && Time.realtimeSinceStartup < end) yield return null;
            yield return new WaitForSecondsRealtime(1f);
            yield return View(s, two.Center, 6f, "side_e_tunnel_out");
            var prey = w.SpawnUnit("wl_carriage", 1, at + new Vec2(-1f, -1f)); prey.Stance = Stance.HoldFire;
            var thief = w.SpawnUnit("fm_hijacker", 0, at + new Vec2(-4f, -1f)); Pick(thief);
            w.Orders.Hijack(new[] { thief.Id }, 0, prey.Id);
            end = Time.realtimeSinceStartup + 10f;
            while (prey.Owner != 0 && Time.realtimeSinceStartup < end) yield return null;
            yield return View(s, prey.Pos, 6f, "side_e_stolen");

            GameRoot.I.StartSkirmish(Open(FactionId.Warlords, FactionId.Alliance));
            yield return null;
            while (GameRoot.I.Screen != UiScreen.InGame) yield return null;
            s = GameRoot.I.Session; w = s.W; at = Meadow(w);
            var baron = w.SpawnUnit("wl_baron", 0, at); var bearer = w.SpawnUnit("wl_shieldbearer", 0, at + new Vec2(1.5f, 0));
            Pick(baron, bearer);
            yield return View(s, at, 5f, "side_f_train");
            w.Orders.Train(new[] { baron.Id }, 0);
            baron.Hp *= 0.3f; w.GetPlayer(0).PowerReady[(int)SupportPowerKind.WarBanner] = true;
            w.Orders.LaunchPower(0, SupportPowerKind.WarBanner, at);
            yield return new WaitForSecondsRealtime(0.35f);
            yield return Shot("side_f_banner");
        }
    }
}
