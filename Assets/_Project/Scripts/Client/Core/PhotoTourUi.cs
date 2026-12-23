using System;
using System.Collections;
using System.Collections.Generic;
using RTS.Sim;
using UnityEngine;
using UnityEngine.UIElements;

namespace RTS.Client
{
    /// <summary>The part of the photo tour for the battle screen and the menus (option -tourUi).</summary>
    public partial class PhotoTour
    {
        static VisualElement Find(string cls, int skip = 0)
        {
            foreach (var e in UiRoot.Root.Query(className: cls).ToList())
                if (e.Shown() && e.worldBound.width > 1f && skip-- == 0) return e;
            return null;
        }

        static void Press(VisualElement e) { if (e is UiButton b) b.Left?.Invoke(); }

        /// <summary>Puts the mouse of the tour on an element, so that its tooltip or list opens.</summary>
        static void PointAt(VisualElement e)
        {
            if (Ui.TipOwner != null) using (var ev = PointerLeaveEvent.GetPooled()) { ev.target = Ui.TipOwner; Ui.TipOwner.SendEvent(ev); }
            if (e == null) { InputState.Pretend = new Vector2(UnityEngine.Screen.width, UnityEngine.Screen.height) * 0.5f; return; }
            InputState.Pretend = e.worldBound.center * UIKit.Scale;
            using (var ev = PointerEnterEvent.GetPooled()) { ev.target = e; e.SendEvent(ev); }
        }

        IEnumerator UiTour()
        {
            bool seen = CampaignProgress.Current.IntroSeen;
            CampaignProgress.Current.IntroSeen = true;      // not saved: the film would hide the campaign menu
            PointAt(null);
            foreach (var screen in new[] { UiScreen.Campaign, UiScreen.Multiplayer, UiScreen.WarRun, UiScreen.Load, UiScreen.Replays, UiScreen.Options, UiScreen.Credits })
            {
                GameRoot.I.Go(screen);
                yield return new WaitForSecondsRealtime(0.6f);
                yield return Shot("ui_menu_" + screen);
            }
            CampaignProgress.Current.IntroSeen = seen;
            GameRoot.I.Go(UiScreen.Encyclopedia);
            for (int i = 0; i < 2; i++)
            {
                GameRoot.I.OpenManual(FactionId.Alliance, i == 0 ? 1 : 5);
                yield return new WaitForSecondsRealtime(0.8f);
                yield return Shot("ui_menu_manual" + i);
            }
            bool split = ClientSettings.Current.SplitSelection;
            var c = new SkirmishConfig { MapId = RandomMap.MapId(new RandomMapOptions { Size = 1, Theme = MapTheme.Temperate, Seed = 99 }) };
            c.Settings.StartBase = StartingBase.SmallBase; c.Settings.StartUnits = StartingUnits.Heavy; c.Settings.StartingCredits = 8000;
            c.Slots.Add(new SlotConfig { Human = true, Faction = FactionId.Alliance, Team = 0, Color = 0, Name = "Commander" });
            c.Slots.Add(new SlotConfig { Faction = FactionId.Dominion, Team = 1, Color = 1, Difficulty = AIDifficulty.Easy, Name = "Dominion AI" });
            GameRoot.I.StartSkirmish(c);
            while (GameRoot.I.Screen != UiScreen.InGame) yield return null;
            var s = GameRoot.I.Session; var w = s.W; var home = BaseOf(s, 0);
            yield return View(s, home, 13f, "ui_a_start");
            var way = (new Vec2(w.Map.Width * 0.5f, w.Map.Height * 0.5f) - home).Normalized;
            Unit Put(string id, int owner, Vec2 at, int rank = 0, float hp = 1f)
            {
                var cell = w.FindFreeCellNear(at, MoveClass.Vehicle, 8);
                var u = w.SpawnUnit(id, owner, cell.HasValue ? cell.Value.Center : at);
                u.Rank = rank; u.Hp = u.MaxHp * hp; return u;
            }
            Building Build(string id)
            {
                var d = Catalog.Building(id);
                for (int r = 5; r < 40; r++)
                    for (int k = 0; k < 24; k++)
                    {
                        var at = home + Vec2.FromAngle(k * 0.2618f) * r; var o = new Int2((int)at.X, (int)at.Y);
                        bool free = true;
                        for (int x = -1; x <= d.Width && free; x++) for (int y = -1; y <= d.Height && free; y++) free = w.Map.PassableStatic(o.X + x, o.Y + y, MoveClass.Vehicle) && w.BuildingAtCell(o.X + x, o.Y + y) == null;
                        if (free) return w.SpawnBuilding(id, 0, o);
                    }
                return null;
            }
            foreach (var id in new[] { "ca_power", "ca_power", "ca_factory", "ca_radar", "ca_hangar" }) if (Catalog.Building(id) != null) Build(id);
            yield return new WaitForSecondsRealtime(0.6f);

            // every tab, with something under construction
            for (int q = 0; q < 7; q++)
            {
                Press(Find("tab", q));
                yield return new WaitForSecondsRealtime(0.5f);
                Press(Find("card", 0));
                yield return new WaitForSecondsRealtime(1.5f);
                yield return Shot("ui_b_tab" + q);
            }
            Press(Find("tab", 3));
            yield return new WaitForSecondsRealtime(0.4f);
            PointAt(Find("card", 1));
            yield return new WaitForSecondsRealtime(0.8f);
            yield return Shot("ui_c_tooltip");
            var locked = Find("locked");
            PointAt(locked);
            yield return new WaitForSecondsRealtime(0.8f);
            yield return Shot("ui_c_tooltip_locked");
            PointAt(null);

            // a mixed army, grouped and one by one
            var army = new List<Unit>(); var spot = home + way * 11f;
            for (int i = 0; i < 6; i++) army.Add(Put("ca_rifleman", 0, spot + new Vec2(i % 3, i / 3), i % 3, 1f - i * 0.14f));
            for (int i = 0; i < 4; i++) army.Add(Put("ca_sabre", 0, spot + new Vec2(-2f - i % 2 * 2f, i / 2 * 2f), i % 3, 1f - i * 0.2f));
            foreach (var id in new[] { "ca_hornet", "ca_falcon", "ca_warden", "ca_hero" }) if (Catalog.Unit(id) != null) army.Add(Put(id, 0, spot + new Vec2(3f, 3f), 1));
            void Select(IEnumerable<Unit> us) { s.Controller.Selection.Clear(); foreach (var u in us) s.Controller.Selection.Add(u.Id); }
            Select(army);
            ClientSettings.Current.SplitSelection = false;
            yield return View(s, spot, 9f, "ui_d_grouped");
            PointAt(Find("tile", 0));
            yield return new WaitForSecondsRealtime(0.8f);
            yield return Shot("ui_d_group_list");
            PointAt(null);
            yield return new WaitForSecondsRealtime(0.6f);
            ClientSettings.Current.SplitSelection = true;
            yield return new WaitForSecondsRealtime(0.6f);
            PointAt(Find("tile", 7));
            yield return new WaitForSecondsRealtime(0.6f);
            yield return Shot("ui_d_individual");
            PointAt(null);
            Select(new[] { army[6] });
            yield return new WaitForSecondsRealtime(0.5f);
            yield return Shot("ui_e_one_unit");
            foreach (var b in w.BuildingsOf(0)) if (b.Def.Role == BuildingRole.Factory || b.Def.Role == BuildingRole.Hangar) { s.Controller.Selection.Clear(); s.Controller.Selection.Add(b.Id); yield return View(s, b.Center, 9f, "ui_e_structure_" + b.Def.Role); }

            // a commander point, a promotion, and the seat of a tank
            s.Me.BattleXp = Catalog.CommanderThresholds[0] + 1;
            Select(army.GetRange(6, 4));
            yield return View(s, spot, 9f, "ui_f_choices");
            var tank = Put("ca_sabre", 0, home + way * 14f); tank.Facing = tank.TurretFacing = way.Angle;
            Put("id_ravager", 1, tank.Pos + way * 6f).Stance = Stance.HoldFire;
            yield return new WaitForSecondsRealtime(0.4f);
            s.Pilot.Take(tank);
            yield return new WaitForSecondsRealtime(1.5f);
            yield return Shot("ui_g_driving");
            s.Pilot.Leave();
            yield return new WaitForSecondsRealtime(0.8f);
            GameRoot.I.Pause();
            yield return new WaitForSecondsRealtime(0.5f);
            yield return Shot("ui_h_pause");
            GameRoot.I.Resume();
            ClientSettings.Current.SplitSelection = split;
            GameRoot.I.QuitToMenu(false);

            c = new SkirmishConfig { MapId = "dust_basin", Spectator = true };
            c.Settings.StartBase = StartingBase.SmallBase;
            c.Slots.Add(new SlotConfig { Faction = FactionId.Militia, Team = 0, Color = 2, Difficulty = AIDifficulty.Hard, Name = "Militia AI" });
            c.Slots.Add(new SlotConfig { Faction = FactionId.Warlords, Team = 1, Color = 1, Difficulty = AIDifficulty.Hard, Name = "Warlords AI" });
            GameRoot.I.StartSkirmish(c);
            while (GameRoot.I.Screen != UiScreen.InGame) yield return null;
            s = GameRoot.I.Session; s.Speed = 8f;
            yield return new WaitForSecondsRealtime(12f);
            s.Speed = 1f;
            yield return View(s, BaseOf(s, 0), 13f, "ui_i_watching");
        }
    }
}
