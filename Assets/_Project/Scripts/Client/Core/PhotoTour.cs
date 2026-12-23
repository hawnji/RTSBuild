using System;
using System.Collections;
using System.IO;
using RTS.Sim;
using UnityEngine;

namespace RTS.Client
{
    /// <summary>
    /// Developer aid: "AuriteFront.exe -photoTour &lt;folder&gt; [-tourMaps a,b] [-tourField | -tourService | -tourHarvest | -tourUi | -tourFrontline]" plays computer-only battles, saves a set of
    /// screenshots from each (bases, fighting, close-ups, overview) with a frame-rate log, and quits. With -tourField it shows
    /// the driven unit, promotions, abilities, storms, Last Stand and the War Run instead. Muted, and it never
    /// touches saves or settings. With -tourService it shows the airfield, the repair pad, engineers and a helicopter duel. With -tourHarvest: harvesters that fill up, wait and unload, for all sides. With -tourFrontline: shelters, a bridge that falls and is rebuilt, an air patrol,
    /// damaged structures and a replay.
    /// </summary>
    public partial class PhotoTour : MonoBehaviour
    {
        /// <summary>True while a tour drives the camera, so a mouse at the window edge must not scroll it.</summary>
        public static bool Running { get; internal set; }

        string _dir;
        bool _field, _harvest, _ui, _service, _frontline, _sides;
        string[] _maps = { "twin_rivers", "dust_basin", "frostbite_pass", "iron_strait" };

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            var args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, "-photoTour");
            if (i < 0 || i + 1 >= args.Length) return;
            Running = true;
            var t = new GameObject("PhotoTour").AddComponent<PhotoTour>();
            DontDestroyOnLoad(t.gameObject);
            t._dir = args[i + 1];
            t._service = Array.IndexOf(args, "-tourService") >= 0;
            t._harvest = Array.IndexOf(args, "-tourHarvest") >= 0;
            t._ui = Array.IndexOf(args, "-tourUi") >= 0;
            t._frontline = Array.IndexOf(args, "-tourFrontline") >= 0;
            t._sides = Array.IndexOf(args, "-tourSides") >= 0;
            t._field = Array.IndexOf(args, "-tourField") >= 0;
            int m = Array.IndexOf(args, "-tourMaps");
            if (m >= 0 && m + 1 < args.Length) t._maps = args[m + 1].Split(',');
        }

        IEnumerator Start()
        {
            Directory.CreateDirectory(_dir);
            Application.runInBackground = true;
            AudioListener.volume = 0f;
            yield return new WaitForSecondsRealtime(3f);
            yield return Shot("menu");
            GameRoot.I.OpenSkirmish(false);
            yield return new WaitForSecondsRealtime(1f);
            yield return Shot("menu_skirmish");
            GameRoot.I.OpenSkirmish(true);
            GameRoot.I.SkirmishPreset(4, true);
            yield return new WaitForSecondsRealtime(1f);
            yield return Shot("menu_watch_ai");
            if (_sides) yield return SidesTour();
            else if (_frontline) yield return FrontlineTour();
            else if (_ui) yield return UiTour();
            else if (_harvest) yield return HarvestTour();
            else if (_service) yield return ServiceTour();
            else if (_field) yield return FieldTour();
            else foreach (var map in _maps) yield return Tour(map);
            Application.Quit();
        }

        // ------------------------------------------------------------------ the spin-off's features
        IEnumerator FieldTour()
        {
            GameRoot.I.OpenSkirmish(false);
            foreach (MapTheme theme in Enum.GetValues(typeof(MapTheme)))
            {
                GameRoot.I.SkirmishMap(RandomMap.MapId(new RandomMapOptions { FourPlayers = (int)theme % 2 == 1, Size = 1, Theme = theme, Water = (int)theme % 3, Seed = 4000 + (int)theme }));
                yield return new WaitForSecondsRealtime(0.8f);
                yield return Shot("field_a_generator" + (int)theme);
            }
            RunProgress.Current = null;
            GameRoot.I.Go(UiScreen.WarRun);
            yield return new WaitForSecondsRealtime(0.5f);
            yield return Shot("field_b_run_new");
            var run = WarRun.Start(FactionId.Alliance, 0, 11);
            RunProgress.Current = run;

            var c = run.NextBattle();
            c.Settings.Twists = Twist.Storms;
            c.Settings.StartBase = StartingBase.SmallBase; c.Settings.StartUnits = StartingUnits.Heavy;
            c.Slots[1].Difficulty = AIDifficulty.Easy;
            GameRoot.I.StartSkirmish(c);
            while (GameRoot.I.Screen != UiScreen.InGame) yield return null;
            var s = GameRoot.I.Session; var w = s.W;
            var home = BaseOf(s, 0);
            var mid = new Vec2(w.Map.Width * 0.5f, w.Map.Height * 0.5f);
            var way = (mid - home).Normalized;
            Unit Put(string id, int owner, Vec2 at, int rank = 0)
            {
                var cell = w.FindFreeCellNear(at, MoveClass.Vehicle, 6);
                var u = w.SpawnUnit(id, owner, cell.HasValue ? cell.Value.Center : at);
                u.Rank = rank;
                return u;
            }
            var sabre = Put("ca_sabre", 0, home + way * 9f, 1);
            var hero = Put("ca_hero", 0, home + way * 10.5f, 2);
            Put("ca_warden", 0, home + way * 8f, 2).PathChoice = 1;
            foreach (var u in new[] { sabre, hero }) { s.Cam.LookAt(u.Pos); yield return Selected(s, u, "field_c_" + u.DefId); }

            // Behind the wheel, with something to shoot at.
            foreach (var id in new[] { "ca_sabre", "ca_hero", "ca_rifleman", "ca_hornet" })
            {
                var u = Put(id, 0, home + way * 11f, id == "ca_sabre" ? 1 : 0);
                u.Facing = u.TurretFacing = way.Angle;
                var foe = Put("id_ravager", 1, u.Pos + way * 6f);
                yield return new WaitForSecondsRealtime(0.5f);
                s.Pilot.Take(u);
                yield return new WaitForSecondsRealtime(1f);
                yield return Shot("field_d_drive_" + id);
                float until = Time.realtimeSinceStartup + 5f;
                while (Time.realtimeSinceStartup < until && !u.Dead && !foe.Dead) { w.Orders.Steer(u.Id, 0, foe.Pos, 0, 0, true); yield return new WaitForSecondsRealtime(0.1f); }
                yield return Shot("field_d_fire_" + id);
                if (id == "ca_sabre")
                {
                    w.Field.State.NextStorm = w.Time;
                    yield return new WaitForSecondsRealtime(5f);
                    yield return Shot("field_e_storm_drive");
                }
                s.Pilot.Leave();
                if (!foe.Dead) w.Kill(foe, u.Id);
                yield return new WaitForSecondsRealtime(1f);
                if (id == "ca_sabre") yield return View(s, u.Pos, 9f, "field_e_storm");
                if (!u.Dead) w.Kill(u, 0);
            }
            w.Field.State.StormLeft = 0.01f;
            for (int i = 0; i < 4; i++) w.Kill(Put(i % 2 == 0 ? "id_behemoth" : "ca_warden", i % 2, home + way * (10f + i * 1.5f)), 0);
            yield return View(s, home + way * 12f, 7f, "field_f_wrecks");
            w.Fog.SetRevealAll(0, true);
            foreach (var b in w.Buildings)
                if (b.Def.Deposit != DepositKind.None) { yield return View(s, b.Center, 7f, "field_g_deposit_" + b.Def.Deposit); }
            foreach (var b in w.Buildings)
            {
                if (b.Def.GarrisonSlots <= 0) continue;
                var ids = new System.Collections.Generic.List<int>();
                for (int i = 0; i < 4; i++) ids.Add(Put("ca_rifleman", 0, b.Center + Vec2.FromAngle(i * 1.5f) * 3f).Id);
                w.Orders.Garrison(ids, 0, b.Id);
                yield return new WaitForSecondsRealtime(5f);
                s.Controller.Selection.Clear(); s.Controller.Selection.Add(b.Id);
                yield return View(s, b.Center, 6f, "field_h_house");
                break;
            }
            run.Finish(w, 0, true);
            GameRoot.I.QuitToMenu(false);
            GameRoot.I.Go(UiScreen.WarRun);
            yield return new WaitForSecondsRealtime(1f);
            yield return Shot("field_i_run_reward");
            run.Take(1); run.Carried.Units.Add(new Veteran { DefId = "ca_sabre", Rank = 2 });
            yield return new WaitForSecondsRealtime(1f);
            yield return Shot("field_i_run_camp");

            // A soldier in a computer's army, against the waves.
            var l = new SkirmishConfig { MapId = RandomMap.MapId(new RandomMapOptions { Size = 1, Theme = MapTheme.Temperate, Seed = 99 }) };
            l.Settings.Mode = GameMode.LastStand; l.Settings.StartBase = StartingBase.SmallBase; l.Settings.StartUnits = StartingUnits.Heavy; l.Settings.StartingCredits = 25000;
            l.Slots.Add(new SlotConfig { Human = true, Soldier = true, Faction = FactionId.Alliance, Color = 2, Name = "Soldier" });
            l.Slots.Add(new SlotConfig { Faction = FactionId.Alliance, Color = 0, Difficulty = AIDifficulty.Hard, Name = "Alliance AI" });
            GameRoot.I.StartSkirmish(l);
            while (GameRoot.I.Screen != UiScreen.InGame) yield return null;
            s = GameRoot.I.Session;
            yield return new WaitForSecondsRealtime(3f);
            yield return Shot("field_j_soldier");
            float end = Time.realtimeSinceStartup + 70f;
            s.Speed = 6f;
            while (s.W.Field.State.Wave < 2 && Time.realtimeSinceStartup < end) yield return null;
            s.Speed = 1f;
            yield return new WaitForSecondsRealtime(8f);
            yield return Shot("field_j_soldier_wave");
        }

        // ------------------------------------------------------------------ harvesters and refineries
        IEnumerator HarvestTour()
        {
            foreach (var f in Catalog.Playable)
            {
                var side = Catalog.Faction(f); string name = "harvest_" + side.Prefix.TrimEnd('_');
                var c = new SkirmishConfig { MapId = RandomMap.MapId(new RandomMapOptions { Size = 1, Theme = MapTheme.Temperate, Seed = 99 }) };
                c.Settings.StartBase = StartingBase.SmallBase; c.Settings.StartingCredits = 5000; c.Settings.Fog = RTS.Sim.FogMode.Off;
                c.Slots.Add(new SlotConfig { Human = true, Faction = f, Team = 0, Color = 0, Name = "Commander" });
                c.Slots.Add(new SlotConfig { Faction = FactionId.Dominion, Team = 1, Color = 1, Difficulty = AIDifficulty.Easy, Name = "Dominion AI" });
                GameRoot.I.StartSkirmish(c);
                while (GameRoot.I.Screen != UiScreen.InGame) yield return null;
                var s = GameRoot.I.Session; var w = s.W;
                IEnumerator Until(Func<bool> done, float seconds)
                {
                    float end = Time.realtimeSinceStartup + seconds;
                    while (!done() && Time.realtimeSinceStartup < end) yield return null;
                }
                Building r = null; Unit t = null;
                foreach (var b in w.BuildingsOf(0)) if (b.Def.Role == BuildingRole.Refinery) r = b;
                foreach (var u in w.UnitsOf(0)) if (u.Def.Has(UnitAbility.Harvester)) t = u;
                if (r == null || t == null) continue;
                var front = new Vec2(r.Center.X, r.Origin.Y + ServiceSystem.DockLane);
                yield return Until(() => t.Cargo > t.Def.HarvestCapacity * 0.25f, 40f);
                yield return View(s, t.Pos, 4f, name + "_a_filling");
                yield return Until(() => t.Cargo > t.Def.HarvestCapacity * 0.85f, 20f);
                yield return View(s, t.Pos, 4f, name + "_b_nearly_full");
                for (int i = 0; i < 3; i++)
                {
                    var cell = w.FindFreeCellNear(front + new Vec2(3f + i * 1.5f, -3f), MoveClass.Vehicle, 5);
                    if (!cell.HasValue) continue;
                    var more = w.SpawnUnit(t.DefId, 0, cell.Value.Center);
                    more.Cargo = more.Def.HarvestCapacity; more.CargoValue = more.Cargo * (i == 1 ? 2f : 1f);
                    w.Orders.ReturnCargo(new[] { more.Id }, 0, r.Id);
                }
                Unit On(int step) { foreach (var u in w.UnitsOf(0)) if (u.ServiceId == r.Id && u.ServiceStep == step) return u; return null; }
                yield return Until(() => On(ServiceSystem.Entering) is Unit e && Mathf.Abs(e.Pos.X - r.Center.X) < 1.3f, 15f);
                yield return View(s, front, 4.5f, name + "_c_up_the_ramp", 0.05f);
                yield return Until(() => On(ServiceSystem.Inside) is Unit e && e.Cargo < e.Def.HarvestCapacity * 0.75f, 10f);
                yield return View(s, front, 4.5f, name + "_d_unloading", 0.05f);
                yield return View(s, front, 9f, name + "_e_line", 0.05f);
                yield return Until(() => On(ServiceSystem.Leaving) != null, 10f);
                yield return View(s, front, 4.5f, name + "_f_driving_off", 0.4f);
                yield return Until(() => On(ServiceSystem.Inside) is Unit e && e.CargoValue > e.Cargo * 1.5f && e.Cargo < e.Def.HarvestCapacity * 0.7f, 30f);
                yield return View(s, front, 4f, name + "_g_crystals", 0.05f);
            }
        }

        // ------------------------------------------------------------------ airfield, repair pad, engineers, helicopters
        IEnumerator ServiceTour()
        {
            var c = new SkirmishConfig { MapId = RandomMap.MapId(new RandomMapOptions { Size = 1, Theme = MapTheme.Temperate, Seed = 99 }) };
            c.Settings.StartBase = StartingBase.SmallBase; c.Settings.StartingCredits = 25000; c.Settings.Fog = RTS.Sim.FogMode.Off;
            c.Settings.DirectControl = false;
            c.Slots.Add(new SlotConfig { Human = true, Faction = FactionId.Alliance, Team = 0, Color = 0, Name = "Commander" });
            c.Slots.Add(new SlotConfig { Faction = FactionId.Dominion, Team = 1, Color = 1, Difficulty = AIDifficulty.Easy, Name = "Dominion AI" });
            GameRoot.I.StartSkirmish(c);
            while (GameRoot.I.Screen != UiScreen.InGame) yield return null;
            var s = GameRoot.I.Session; var w = s.W;
            var home = BaseOf(s, 0);

            // Clear ground near the base for a structure of this size.
            Building Build(string id)
            {
                var d = Catalog.Building(id);
                for (int r = 5; r < 40; r++)
                    for (int k = 0; k < 24; k++)
                    {
                        var at = home + Vec2.FromAngle(k * 0.2618f) * r;
                        var o = new Int2((int)at.X, (int)at.Y);
                        bool free = true;
                        for (int x = -2; x < d.Width + 2 && free; x++)
                            for (int y = -2; y < d.Height + 2 && free; y++)
                                free = w.Map.PassableStatic(o.X + x, o.Y + y, MoveClass.Vehicle) && w.BuildingAtCell(o.X + x, o.Y + y) == null;
                        if (free) return w.SpawnBuilding(id, 0, o);
                    }
                return null;
            }
            Unit Put(string id, int owner, Vec2 at)
            {
                var cell = w.FindFreeCellNear(at, MoveClass.Vehicle, 6);
                return w.SpawnUnit(id, owner, cell.HasValue ? cell.Value.Center : at);
            }
            IEnumerator Wait(Func<bool> done, float seconds)
            {
                float end = Time.realtimeSinceStartup + seconds;
                while (!done() && Time.realtimeSinceStartup < end) yield return null;
            }

            for (int i = 0; i < 4; i++) Build("ca_power");
            var pad = Build("ca_repair"); var field = Build("ca_hangar"); Build("ca_radar");
            if (pad == null || field == null) yield break;
            yield return View(s, field.Center, 8f, "service_a_airfield_empty");
            var hornet = w.SpawnUnit("ca_hornet", 0, field.Center); w.Service.Deliver(hornet, field, 0);
            yield return View(s, field.Center, 6f, "service_a_rolling_out");
            yield return Wait(() => hornet.ServiceStep == ServiceSystem.None, 12f);
            var jet = w.SpawnUnit("ca_falcon", 0, field.Center); w.Service.Deliver(jet, field, 1);
            yield return Wait(() => jet.ServiceStep == ServiceSystem.None, 12f);
            s.Controller.Selection.Clear(); s.Controller.Selection.Add(field.Id);
            yield return View(s, field.Center, 7f, "service_b_two_on_the_runway");
            jet.Hp = jet.MaxHp * 0.4f;
            yield return Wait(() => jet.InHangar, 15f);
            yield return View(s, field.Center, 6f, "service_c_repairs_in_hangar");
            s.Controller.Selection.Clear();
            w.Orders.Move(new[] { jet.Id }, 0, field.Center + (home - field.Center).Normalized * 12f);
            yield return Wait(() => jet.AState == AirState.TakingOff, 15f);
            yield return View(s, field.Center, 9f, "service_d_take_off");
            yield return Wait(() => jet.AState == AirState.Flying, 10f);
            w.Orders.ReturnToBase(new[] { jet.Id }, 0);
            yield return Wait(() => jet.AState == AirState.Landing && Vec2.Distance(jet.Pos, field.Center) < 5f, 40f);
            yield return View(s, field.Center, 9f, "service_d_landing");

            var tank = Put("ca_sabre", 0, pad.Center + new Vec2(0, -5f)); tank.Hp = tank.MaxHp * 0.3f;
            w.Orders.RepairAtDepot(new[] { tank.Id }, 0, pad.Id);
            yield return Wait(() => tank.ServiceStep == ServiceSystem.Inside, 20f);
            s.Controller.Selection.Clear(); s.Controller.Selection.Add(tank.Id);
            yield return View(s, pad.Center, 6f, "service_e_on_the_pad");
            yield return Wait(() => tank.ServiceStep == ServiceSystem.None && tank.Hp >= tank.MaxHp, 30f);
            yield return View(s, pad.Center, 6f, "service_e_repaired");

            pad.Hp = pad.MaxHp * 0.4f;
            var engineer = Put("ca_engineer", 0, pad.Center + new Vec2(4f, -3f));
            w.Orders.Capture(new[] { engineer.Id }, 0, pad.Id);
            yield return Wait(() => pad.Hp > pad.MaxHp * 0.5f, 20f);
            yield return View(s, pad.Center, 5f, "service_f_engineer");

            var foe = w.SpawnUnit("id_harrow", 1, field.Center + new Vec2(-6f, -7f));
            w.Orders.Attack(new[] { hornet.Id }, 0, foe.Id, false);
            yield return Wait(() => hornet.SinceFired < 0.3f && hornet.AState == AirState.Flying, 20f);
            s.Controller.Selection.Clear(); s.Controller.Selection.Add(hornet.Id);
            for (int i = 0; i < 3; i++) yield return View(s, (hornet.Pos + foe.Pos) * 0.5f, 7f, "service_g_duel" + i);
        }

        // ------------------------------------------------------------------ shelters, bridges, air patrols, damage, replays
        IEnumerator FrontlineTour()
        {
            IEnumerator Wait(Func<bool> done, float seconds)
            {
                float end = Time.realtimeSinceStartup + seconds;
                while (!done() && Time.realtimeSinceStartup < end) yield return null;
            }
            SkirmishConfig Rules(FactionId me)
            {
                var c = new SkirmishConfig { MapId = RandomMap.MapId(new RandomMapOptions { Size = 1, Theme = MapTheme.Temperate, Water = 2, Seed = 77 }) };
                c.Settings.StartBase = StartingBase.SmallBase; c.Settings.StartUnits = StartingUnits.Heavy; c.Settings.StartingCredits = 25000;
                c.Slots.Add(new SlotConfig { Human = true, Faction = me, Team = 0, Color = 0, Name = "Commander" });
                c.Slots.Add(new SlotConfig { Faction = FactionId.Dominion, Team = 1, Color = 1, Difficulty = AIDifficulty.Easy, Name = "Dominion AI" });
                return c;
            }
            var rules = Rules(FactionId.Alliance); rules.Settings.Fog = RTS.Sim.FogMode.Off;
            GameRoot.I.StartSkirmish(rules);
            while (GameRoot.I.Screen != UiScreen.InGame) yield return null;
            var s = GameRoot.I.Session; var w = s.W;
            Unit Put(string id, int owner, Vec2 at)
            {
                var cell = w.FindFreeCellNear(at, MoveClass.Vehicle, 8);
                return w.SpawnUnit(id, owner, cell.HasValue ? cell.Value.Center : at);
            }
            var shown = new System.Collections.Generic.HashSet<string>();
            // One of each kind, also of those this map does not have.
            foreach (var kind in new[] { "shelter_bunker", "shelter_tower", "shelter_block" })
            {
                if (w.Buildings.Exists(b => b.DefId == kind)) continue;
                var d = Catalog.Building(kind); int nobody = w.Players.Find(p => p.IsNeutral).Id; bool placed = false;
                for (int r = 12; r < 30 && !placed; r++)
                    for (int k = 0; k < 24 && !placed; k++)
                    {
                        var at = Int2.Floor(BaseOf(s, 0) + Vec2.FromAngle(k * 0.2618f) * r);
                        bool free = true;
                        for (int x = -2; x < d.Width + 2 && free; x++)
                            for (int y = -2; y < d.Height + 2 && free; y++)
                                free = w.Map.PassableStatic(at.X + x, at.Y + y, MoveClass.Vehicle) && !w.Map.HasOre(at.X + x, at.Y + y) && w.BuildingAtCell(at.X + x, at.Y + y) == null;
                        if (free) { w.SpawnBuilding(kind, nobody, at); placed = true; }
                    }
            }
            foreach (var b in w.Buildings.ToArray())
            {
                if (!b.DefId.StartsWith("shelter_") || !shown.Add(b.DefId)) continue;
                yield return View(s, b.Center, 6f, "front_a_" + b.DefId + "_empty");
                var ids = new System.Collections.Generic.List<int>();
                for (int i = 0; i < 4; i++) ids.Add(Put("ca_rifleman", 0, b.Center + Vec2.FromAngle(i * 1.5f) * 3f).Id);
                w.Orders.Garrison(ids, 0, b.Id);
                yield return Wait(() => b.Garrison.Count >= Mathf.Min(4, b.Def.GarrisonSlots), 8f);
                var foe = Put("id_ravager", 1, b.Center + new Vec2(5f, 0f)); foe.MaxHp = foe.Hp = 3000;
                w.Orders.Attack(new[] { foe.Id }, 1, b.Id);
                s.Controller.Selection.Clear(); s.Controller.Selection.Add(b.Id);
                yield return Wait(() => foe.Hp < foe.MaxHp, 6f);
                yield return View(s, b.Center, 7f, "front_a_" + b.DefId + "_firing");
                if (!foe.Dead) w.Kill(foe, 0);
                b.Hp = b.MaxHp * 0.2f;
                yield return View(s, b.Center, 6f, "front_a_" + b.DefId + "_battered");
                w.Combat.Damage(b, 99999f, null, 0, 1, 1f);
                s.Controller.Selection.Clear(); s.Controller.Selection.AddRange(ids);
                yield return new WaitForSecondsRealtime(1.2f);
                yield return Shot("front_a_" + b.DefId + "_running_out");
                yield return new WaitForSecondsRealtime(5f);
                yield return View(s, b.Center, 6f, "front_a_" + b.DefId + "_all_out");
            }
            s.Controller.Selection.Clear();
            foreach (var hp in new[] { 0.7f, 0.45f, 0.15f })
            {
                foreach (var b in w.BuildingsOf(0)) { b.Repairing = false; b.Hp = b.MaxHp * hp; }
                yield return new WaitForSecondsRealtime(2f);
                yield return View(s, BaseOf(s, 0), 9f, "front_b_base_at_" + Mathf.RoundToInt(hp * 100));
            }
            foreach (var b in w.BuildingsOf(0)) b.Hp = b.MaxHp;

            if (w.Bridges.Count > 0)
            {
                var mid = w.Bridges.CenterOf(1);
                yield return View(s, mid, 9f, "front_c_bridge");
                var ids = new System.Collections.Generic.List<int>();
                for (int i = 0; i < 3; i++) ids.Add(Put("ca_sabre", 0, mid + new Vec2(i * 1.5f - 1.5f, -7f)).Id);
                w.Orders.ForceFire(ids, 0, mid);
                yield return Wait(() => w.Bridges.StateOf(1).Hp < BridgeSystem.MaxHp * 0.6f, 25f);
                yield return View(s, mid, 9f, "front_c_bridge_under_fire");
                w.Bridges.Damage(1, 99999f, 0);
                yield return new WaitForSecondsRealtime(0.3f);
                yield return Shot("front_c_bridge_falls");
                yield return new WaitForSecondsRealtime(4f);
                yield return Shot("front_c_bridge_down");
                var e = Put("ca_engineer", 0, mid + new Vec2(0f, -8f));
                w.Orders.RepairBridge(new[] { e.Id }, 0, 1);
                yield return Wait(() => w.Bridges.StateOf(1).Hp > BridgeSystem.MaxHp * 0.4f, 40f);
                s.Controller.Selection.Clear(); s.Controller.Selection.Add(e.Id);
                yield return View(s, mid, 8f, "front_c_bridge_rebuilding");
                yield return Wait(() => !w.Bridges.StateOf(1).Broken, 30f);
                yield return new WaitForSecondsRealtime(1f);
                yield return View(s, mid, 9f, "front_c_bridge_rebuilt");
            }

            var post = BaseOf(s, 0) + (new Vec2(w.Map.Width * 0.5f, w.Map.Height * 0.5f) - BaseOf(s, 0)).Normalized * 10f;
            var jets = new System.Collections.Generic.List<int>();
            for (int i = 0; i < 2; i++) { var j = w.SpawnUnit("ca_falcon", 0, post + new Vec2(i * 4f, 0f)); j.AState = AirState.Flying; jets.Add(j.Id); }
            w.Orders.Patrol(jets, 0, post);
            s.Controller.Selection.Clear(); s.Controller.Selection.AddRange(jets);
            yield return new WaitForSecondsRealtime(4f);
            yield return View(s, post, 13f, "front_d_patrol");
            var raider = w.SpawnUnit("id_firebomber", 1, post + new Vec2(9f, 2f)); raider.AState = AirState.Flying;
            w.Orders.Patrol(new[] { raider.Id }, 1, post);
            yield return Wait(() => raider.Hp < raider.MaxHp, 12f);
            yield return View(s, post, 11f, "front_d_patrol_fight");

            // A short battle without any help from outside, so that its recording is true to it.
            GameRoot.I.StartSkirmish(Rules(FactionId.Alliance));
            yield return null;
            while (GameRoot.I.Screen != UiScreen.InGame) yield return null;
            s = GameRoot.I.Session; w = s.W; s.Speed = 6f;
            var army = new System.Collections.Generic.List<int>();
            foreach (var u in w.UnitsOf(0)) if (u.IsArmed) army.Add(u.Id);
            w.Orders.AttackMove(army, 0, w.GetPlayer(1).StartCell.Center);
            yield return Wait(() => w.Time > 100f || w.GameOver, 60f);
            GameRoot.I.QuitToMenu();
            GameRoot.I.Go(UiScreen.Replays);
            yield return new WaitForSecondsRealtime(0.5f);
            yield return Shot("front_e_replay_list");
            var tape = GameRoot.I.LastRecording;
            if (tape == null) yield break;
            GameRoot.I.Watch(Replay.Read(new MemoryStream(tape.Write())));       // as if it came from a file
            yield return null;
            while (GameRoot.I.Screen != UiScreen.InGame) yield return null;
            s = GameRoot.I.Session; s.Speed = 8f;
            yield return Wait(() => s.W.Time > 60f, 40f);
            yield return Shot("front_e_replay_all");
            for (int i = 0; i < 2; i++) { s.CycleView(); yield return new WaitForSecondsRealtime(0.8f); yield return Shot("front_e_replay_side" + i); }
            yield return Wait(() => GameRoot.I.Screen == UiScreen.Results, 60f);
            yield return Shot("front_e_replay_end");
            File.AppendAllText(Path.Combine(_dir, "replay.txt"), "end tick " + s.W.Tick + " of " + tape.EndTick + ", orders " + tape.Orders.Count + ", differs: " + s.Playback.Diverged + "\n");
        }

        IEnumerator Selected(GameSession s, Unit u, string name)
        {
            s.Controller.Selection.Clear(); s.Controller.Selection.Add(u.Id);
            yield return View(s, u.Pos, 7f, name);
        }

        IEnumerator Shot(string name)
        {
            yield return new WaitForEndOfFrame();
            ScreenCapture.CaptureScreenshot(Path.Combine(_dir, name + ".png"));
            yield return null;
            yield return null;
        }

        IEnumerator Tour(string map)
        {
            var c = new SkirmishConfig { MapId = map, Spectator = true };
            c.Settings.StartBase = StartingBase.SmallBase; c.Settings.StartUnits = StartingUnits.Heavy; c.Settings.StartingCredits = 25000;
            c.Settings.Seed = 77; c.Settings.Fog = RTS.Sim.FogMode.Off;
            c.Slots.Add(new SlotConfig { Human = false, Faction = FactionId.Alliance, Team = 0, Color = 0, Difficulty = AIDifficulty.Hard, Name = "Alliance AI" });
            c.Slots.Add(new SlotConfig { Human = false, Faction = FactionId.Dominion, Team = 1, Color = 1, Difficulty = AIDifficulty.Hard, Name = "Dominion AI" });
            GameRoot.I.StartSkirmish(c);
            while (GameRoot.I.Screen != UiScreen.InGame) yield return null;
            var s = GameRoot.I.Session;
            yield return View(s, BaseOf(s, 0), 9f, map + "_0_start");
            s.Speed = 7f;
            float until = Time.realtimeSinceStartup + 60f;
            while (s.W.Time < 210f && !s.W.GameOver && Time.realtimeSinceStartup < until) yield return null;
            s.Speed = 1f;
            yield return View(s, BaseOf(s, 0), 12f, map + "_1_alliance");
            yield return View(s, BaseOf(s, 1), 12f, map + "_2_dominion");
            // wait for a fight, then stay on it
            for (int n = 0; n < 3; n++)
            {
                until = Time.realtimeSinceStartup + 25f;
                s.Speed = 4f;
                while (s.W.Projectiles.Count < 3 && Time.realtimeSinceStartup < until) yield return null;
                s.Speed = 1f;
                if (s.W.Projectiles.Count > 0) s.Cam.LookAt(s.W.Projectiles[0].Pos);
                yield return View(s, null, n == 0 ? 11f : n == 1 ? 7f : 9f, map + "_3_fight" + n);
                yield return new WaitForSecondsRealtime(2f);
                yield return Shot(map + "_3_fight" + n + "b");
            }
            foreach (var u in s.W.Units)
                if (u.Def.Category == UnitCategory.Vehicle && !u.Def.Has(UnitAbility.Harvester)) { yield return View(s, u.Pos, 5f, map + "_4_close"); break; }
            yield return View(s, new Vec2(s.W.Map.Width * 0.5f, s.W.Map.Height * 0.5f), 24f, map + "_5_wide");
            int f0 = Time.frameCount; float t0 = Time.realtimeSinceStartup;
            yield return new WaitForSecondsRealtime(4f);
            float fps = (Time.frameCount - f0) / (Time.realtimeSinceStartup - t0);
            File.AppendAllText(Path.Combine(_dir, "fps.txt"), $"{map}: {fps:0} fps, {s.W.Units.Count} units, {UnityEngine.Screen.width}x{UnityEngine.Screen.height}, {SystemInfo.graphicsDeviceName}\n");
        }

        IEnumerator View(GameSession s, Vec2? at, float zoom, string name, float wait = -1f)
        {
            if (at.HasValue) s.Cam.LookAt(at.Value);
            s.Cam.TargetZoom = s.Cam.Zoom = zoom;
            yield return new WaitForSecondsRealtime(wait >= 0f ? wait : 1.2f);
            yield return Shot(name);
        }

        static Vec2 BaseOf(GameSession s, int player)
        {
            foreach (var b in s.W.BuildingsOf(player)) if (b.Def.Buildable) return b.Center;
            foreach (var u in s.W.UnitsOf(player)) return u.Pos;
            return new Vec2(s.W.Map.Width * 0.5f, s.W.Map.Height * 0.5f);
        }
    }
}
