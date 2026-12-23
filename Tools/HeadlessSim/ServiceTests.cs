using System;
using System.Collections.Generic;
using System.Linq;
using RTS.Sim;

namespace RTS.Headless
{
    /// <summary>Checks for repair pads, airfields, engineers, helicopter guns and the third-person rule (suite: service).</summary>
    public static partial class Program
    {
        /// <summary>Steps until the condition holds. Returns the seconds it took, or -1.</summary>
        static float Until(World w, float seconds, Func<bool> done)
        {
            for (int i = 0; i < seconds * World.TicksPerSecond; i++) { if (done()) return i * World.Dt; w.Step(); w.Events.Clear(); }
            return done() ? seconds : -1;
        }

        static void RunService()
        {
            Line("\n## Engineers");
            foreach (var id in new[] { "ca_hq", "ca_factory", "ca_power", "ca_wall", "ca_mgbunker", "ca_hangar", "ca_repair", "ca_advfactory", "ca_barracks" })
            {
                var w = Arena();
                var b = w.SpawnBuilding(id, 0, new Int2(46, 46));
                int n = 0, alive = 0, tries = 0;
                for (int k = 0; k < 8; k++)
                {
                    b.Hp = b.MaxHp * 0.3f; tries++;
                    var e = Put(w, "ca_engineer", 0, 48 + (float)Math.Cos(k * 0.785) * 9f, 48 + (float)Math.Sin(k * 0.785) * 9f);
                    w.Orders.Capture(new[] { e.Id }, 0, b.Id);
                    if (Until(w, 60, () => b.Hp >= b.MaxHp) >= 0) n++;
                    Steps(w, 5);
                    if (!e.Dead) { alive++; w.Kill(e, 0); }
                    Steps(w, 1);
                }
                Check(n == tries && alive == tries, $"{id}: repaired from {n} of {tries} directions, {alive} engineers still there");
            }
            {
                var w = Arena();
                var b = w.SpawnBuilding("ca_power", 0, new Int2(46, 46)); b.Hp = b.MaxHp * 0.5f;
                var e = Put(w, "ca_engineer", 0, 43, 43);
                Check(Until(w, 60, () => b.Hp >= b.MaxHp) >= 0, "an idle engineer starts on a damaged building nearby");
                Steps(w, 3); b.Hp = b.MaxHp * 0.5f; w.Orders.SetStance(new[] { e.Id }, 0, Stance.HoldPosition);
                Steps(w, 150); Check(b.Hp < b.MaxHp * 0.6f, "but not when told to hold position");
                var foe = w.SpawnBuilding("id_power", 1, new Int2(56, 46)); foe.Hp = foe.MaxHp * 0.4f;
                w.Orders.Capture(new[] { e.Id }, 0, foe.Id);
                Check(Until(w, 40, () => foe.Owner == 0) >= 0 && e.Dead, "capturing still uses the engineer up");
            }

            Line("\n## Repair pads");
            {
                var w = Arena();
                w.GetPlayer(0).Credits = 20000;
                var d = w.SpawnBuilding("ca_repair", 0, new Int2(46, 46));
                foreach (var id in new[] { "ca_sabre", "ca_warden", "ca_wasp", Catalog.Faction(FactionId.Alliance).HarvesterUnit, "ca_mhq" })
                {
                    if (Catalog.Unit(id) == null) { Line("  note: no unit " + id); continue; }
                    for (int k = 0; k < 4; k++)
                    {
                        var t = Put(w, id, 0, 47.5f + (float)Math.Cos(k * 1.57 + 0.4) * 8f, 47.5f + (float)Math.Sin(k * 1.57 + 0.4) * 8f);
                        t.Hp = t.MaxHp * 0.5f;
                        float credits = w.GetPlayer(0).Credits;
                        w.Orders.RepairAtDepot(new[] { t.Id }, 0, d.Id);
                        float on = Until(w, 40, () => t.ServiceStep == ServiceSystem.Inside);
                        bool still = Vec2.Distance(t.Pos, d.Center) < 0.1f;
                        float full = Until(w, 30, () => t.Hp >= t.MaxHp);
                        float off = Until(w, 20, () => t.ServiceStep == ServiceSystem.None && !d.Covers((int)t.Pos.X, (int)t.Pos.Y));
                        Steps(w, 60);
                        bool clear = d.DistanceTo(t.Pos) > 1.2f || t.Def.Has(UnitAbility.Harvester);
                        if (on < 0 || !still || full < 0 || off < 0 || !clear || (t.CurrentOrder.Type != OrderType.None) || w.GetPlayer(0).Credits >= credits)
                            Fail($"{id} from side {k}: on pad after {on:F1}, stopped {still}, repaired {full:F1}, off {off:F1}, clear {clear} ({d.DistanceTo(t.Pos):F1}), order {t.CurrentOrder.Type}");
                        else if (k == 0) Line($"  ok: {id} on the pad after {on:F1} s, repaired in {full:F1} s, off again {off:F1} s later");
                        w.Kill(t, 0); w.Field.State.Wrecks.Clear(); Steps(w, 1);
                    }
                }
                var six = Enumerable.Range(0, 6).Select(i => Put(w, "ca_sabre", 0, 40 + i % 3 * 1.3f, 41 + i / 3 * 1.3f)).ToList();
                foreach (var t in six) t.Hp = t.MaxHp * 0.6f;
                w.Orders.RepairAtDepot(six.Select(t => t.Id), 0, d.Id);
                float all = Until(w, 150, () => six.All(t => t.Hp >= t.MaxHp && t.ServiceStep == 0));
                Check(all >= 0, $"six tanks take turns ({all:F0} s for all of them)" + (all < 0 ? " " + string.Join(" ", six.Select(t => $"{t.HpRatio:F1}/{t.ServiceStep}@{t.Pos.X:F1},{t.Pos.Y:F1}")) : ""));
                var q = six[0]; q.Hp = q.MaxHp * 0.3f;
                w.Orders.RepairAtDepot(new[] { q.Id }, 0, d.Id); Until(w, 40, () => q.ServiceStep == ServiceSystem.Inside); Steps(w, 10);
                w.Orders.Move(new[] { q.Id }, 0, new Vec2(60, 60));
                Check(Until(w, 40, () => Vec2.Distance(q.Pos, new Vec2(60, 60)) < 1.5f) >= 0 && q.Hp < q.MaxHp && w.Service.Guest(d) == null, "a tank called away leaves the pad at once");
                w.Orders.RepairAtDepot(new[] { q.Id }, 0, d.Id); Until(w, 40, () => q.ServiceStep == ServiceSystem.Inside);
                w.Kill(d, 0); Steps(w, 2);
                w.Orders.Move(new[] { q.Id }, 0, new Vec2(40, 60));
                Check(Until(w, 40, () => Vec2.Distance(q.Pos, new Vec2(40, 60)) < 1.5f) >= 0, "a tank on a pad that is destroyed can still drive away");
            }
            {
                // At the wheel: drive onto the pad and be repaired there.
                var w = Arena(); w.GetPlayer(0).Credits = 9000;
                var d = w.SpawnBuilding("ca_repair", 0, new Int2(46, 46));
                var t = Put(w, "ca_sabre", 0, 47.5f, 42f); t.Facing = t.TurretFacing = SMath.PI / 2; t.Hp = t.MaxHp * 0.5f;
                w.Orders.Drive(t.Id, 0, true);
                w.Orders.Steer(t.Id, 0, new Vec2(47.5f, 60), 1, 0, false);
                Until(w, 15, () => t.Pos.Y > 47.3f);
                w.Orders.Steer(t.Id, 0, new Vec2(47.5f, 60), 0, 0, false);
                float hp = t.Hp; Steps(w, 45);
                Check(Vec2.Distance(t.Pos, d.Center) < 0.9f && t.Hp > hp, "a tank driven by hand onto the pad is repaired");
                w.Orders.Drive(t.Id, 0, false);
                Check(Until(w, 40, () => t.Hp >= t.MaxHp && !d.Covers((int)t.Pos.X, (int)t.Pos.Y)) >= 0, "once let go it finishes the repair and drives off");
                w.Settings.DirectControl = false;
                Check(!w.Orders.Drive(t.Id, 0, true) && !t.Driven, "nobody can take the wheel in a full strategy game");
            }

            Line("\n## Airfields");
            foreach (var f in new[] { "ca", "id" })
            {
                var w = Arena(); int me = f == "ca" ? 0 : 1;
                var p = w.GetPlayer(me); p.Credits = 90000;
                foreach (var (b, x, y) in new[] { ("power", 58, 32), ("power", 58, 35), ("power", 58, 38), ("factory", 58, 42), ("radar", 58, 47) }) w.SpawnBuilding(f + "_" + b, me, new Int2(x, y));
                string heli = f == "ca" ? "ca_hornet" : "id_harrow", jet = f == "ca" ? "ca_falcon" : "id_vulture";
                Check(!w.Orders.Enqueue(me, heli), f + ": no aircraft without an airfield");
                var a1 = w.SpawnBuilding(f + "_hangar", me, new Int2(42, 44)); Steps(w, 10);
                Check(w.Orders.Enqueue(me, heli) && w.Orders.Enqueue(me, jet) && !w.Orders.Enqueue(me, jet), f + ": one airfield takes two aircraft and no third");
                Until(w, 90, () => w.Service.AircraftOf(me) == 2 && w.Service.Guest(a1) == null);
                var h = w.UnitsOf(me).First(u => u.DefId == heli); var j = w.UnitsOf(me).First(u => u.DefId == jet);
                Check(h.AState == AirState.Docked && j.AState == AirState.Docked && Vec2.Distance(h.Pos, j.Pos) > 1.5f && a1.Covers((int)h.Pos.X, (int)h.Pos.Y) && h.Pos.Y < a1.Origin.Y + 2 && j.Pos.Y < a1.Origin.Y + 2,
                    f + ": both are parked on the runway");
                var a2 = w.SpawnBuilding(f + "_hangar", me, new Int2(42, 51)); Steps(w, 5);
                Check(w.Service.FreeSlots(p) == 2, f + ": a second airfield has room for two more");
                foreach (var u in new[] { h, j })
                {
                    int slot = u.PadIndex; float hp = u.Hp;
                    w.Orders.Move(new[] { u.Id }, me, new Vec2(62, 62));
                    float up = Until(w, 20, () => u.AState == AirState.Flying);
                    Check(up >= 0 && u.PadBuildingId == a1.Id && w.Service.FreeSlot(a1) < 0, $"{u.DefId}: airborne after {up:F1} s, its place stays reserved");
                    Until(w, 20, () => !u.Moving);
                    u.Hp = u.MaxHp * 0.4f; u.Ammo = 0;
                    w.Orders.ReturnToBase(new[] { u.Id }, me);
                    float down = Until(w, 40, () => u.AState == AirState.Docked);
                    bool home = down >= 0 && Vec2.Distance(u.Pos, ServiceSystem.ParkingSpot(a1, slot)) < 0.2f;
                    float inn = Until(w, 15, () => u.InHangar);
                    Check(home && inn >= 0 && !w.Combat.CanTarget(Put(w, me == 0 ? "id_ravager" : "ca_sabre", 1 - me, 35, 35), u), $"{u.DefId}: landed on its own spot after {down:F1} s and rolled into the hangar {inn:F1} s later");
                    float ready = Until(w, 60, () => u.ServiceStep == 0 && u.Hp >= u.MaxHp && u.Ammo >= u.Def.Ammo);
                    Check(ready >= 0 && Vec2.Distance(u.Pos, ServiceSystem.ParkingSpot(a1, slot)) < 0.2f, $"{u.DefId}: repaired, rearmed and back on the runway {ready:F1} s later");
                }
                h.Hp = h.MaxHp * 0.5f; Until(w, 15, () => h.InHangar);
                w.Orders.Move(new[] { h.Id }, me, new Vec2(60, 60));
                Check(Until(w, 30, () => h.AState == AirState.Flying && Vec2.Distance(h.Pos, new Vec2(60, 60)) < 1.5f) >= 0, f + ": called out of the hangar it rolls out and leaves");
                w.Kill(a1, 0); Steps(w, 5);
                Check(!h.Dead && h.AState == AirState.Flying && h.PadBuildingId == 0 && !j.Dead && j.AState != AirState.Docked, f + ": without their airfield both are in the air");
                w.Orders.ReturnToBase(new[] { h.Id, j.Id }, me);
                Check(Until(w, 60, () => h.AState == AirState.Docked && j.AState == AirState.Docked) >= 0 && h.PadBuildingId == a2.Id && j.PadBuildingId == a2.Id, f + ": they move to the other airfield");
                Check(w.Service.FreeSlots(p) == 0 && !w.Orders.Enqueue(me, heli), f + ": which is now full");
                w.ChangeOwner(a2, 1 - me); Steps(w, 30);
                Check(h.PadBuildingId == 0 && h.AState != AirState.Docked && w.Service.Capacity(1 - me) == 2, f + ": a captured airfield throws them out");
            }
            foreach (var d in Catalog.Units.Values.Where(u => u.Category == UnitCategory.Aircraft))
            {
                // Every kind of aircraft can leave and come back, also at the edge of the map.
                var w = Arena();
                for (int y = 1; y < 8; y++) for (int x = 1; x < 12; x++) w.Map.Set(x, y, Terrain.Grass);
                var b = w.SpawnBuilding("ca_hangar", 0, new Int2(1, 2)); Steps(w, 1);
                var u = w.SpawnUnit(d.Id, 0, new Vec2(30, 30)); u.Stance = Stance.HoldFire; u.Hp *= 0.8f;
                w.Orders.ReturnToBase(new[] { u.Id }, 0);
                float home = Until(w, 60, () => u.AState == AirState.Docked), fit = Until(w, 40, () => u.ServiceStep == 0 && u.Hp >= u.MaxHp);
                if (home < 0 || fit < 0) Fail($"{d.Id} does not get home at the map edge ({home}, {fit}) at {u.Pos.X:F1},{u.Pos.Y:F1} {u.AState}");
            }
            Line("  ok: every aircraft was sent home to an airfield at the map edge");

            Line("\n## Helicopters against aircraft");
            foreach (var (a, b) in new[] { ("ca_hornet", "id_harrow"), ("ca_voltdrone", "id_harrow"), ("ca_hornet", "id_gorgon") })
            {
                var w = Arena();
                var x = w.SpawnUnit(a, 0, new Vec2(45, 48)); var y = w.SpawnUnit(b, 1, new Vec2(51, 48));
                float t = Until(w, 90, () => x.Dead || y.Dead);
                Check(t >= 0, $"{a} against {b}: {(x.Dead ? b : a)} wins after {t:F1} s with {(x.Dead ? y : x).HpRatio:P0} left");
            }
            {
                var w = Arena();
                var x = Put(w, "ca_hornet", 0, 45, 48); var y = Put(w, "id_ox", 1, 49, 48);
                w.Orders.Attack(new[] { x.Id }, 0, y.Id); Steps(w, 60);
                Check(y.Hp < y.MaxHp, "ordered to attack a transport helicopter it opens fire");
                w.Orders.Drive(x.Id, 0, true); float hp = y.Hp;
                for (int i = 0; i < 60; i++) { w.Orders.Steer(x.Id, 0, y.Pos, 0, 0, true); Steps(w, 1); }
                Check(y.Hp < hp, "the gun also works when flown by hand");
            }
        }
    }
}
