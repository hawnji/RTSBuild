using System.Collections.Generic;
using RTS.Sim;
using UnityEngine;
using Terrain = RTS.Sim.Terrain;
using FogMode = RTS.Sim.FogMode;

namespace RTS.Client
{
    public enum CursorMode { Normal, AttackMove, Patrol, Place, Power, Repair, Sell, ForceMove, Unload, Ability }

    /// <summary>
    /// Translates mouse and keyboard input into simulation commands for the local player: selection (click, box,
    /// shift-add, double-click same type), control groups, context orders, attack-move, patrol, guard, stances,
    /// building placement, repair/sell modes and support power targeting. All orders go through World.Orders.
    /// </summary>
    public class PlayerController
    {
        readonly World _w;
        readonly RTSCamera _cam;
        readonly ViewManager _views;
        public int Player;
        public readonly List<int> Selection = new List<int>();
        readonly List<int>[] _groups = new List<int>[10];
        readonly float[] _groupTapTime = new float[10];
        public CursorMode Mode;
        public ProductionQueueType PlaceQueue;
        public bool PlaceRotated;
        public SupportPowerKind PowerKind;
        public string AbilityId;
        public bool Dragging;
        public Vector2 DragStart;
        public Entity Hover;
        public Vector3? HoverGround;
        /// <summary>Number of the bridge under the mouse, standing or not, or 0.</summary>
        public int HoverBridge;
        public string CursorLabel;
        public Color CursorColor = Color.white;
        public bool ShowAllHealth;
        public readonly List<Vec2> Alerts = new List<Vec2>();
        int _alertIndex;
        public System.Action<string, Vector3?> OnOrderSound;   // voice acknowledgement hook
        public bool Enabled = true;
        int _downClicks;

        public PlayerController(World w, RTSCamera cam, ViewManager views, int player)
        {
            _w = w; _cam = cam; _views = views; Player = player;
            for (int i = 0; i < 10; i++) _groups[i] = new List<int>();
        }

        Player Me => _w.GetPlayer(Player);
        Keybinds Keys => ClientSettings.Current.Keys;

        public List<Unit> SelectedUnits()
        {
            var l = new List<Unit>();
            foreach (var id in Selection) { var u = _w.GetUnit(id); if (u != null && u.Owner == Player && !u.IsInside) l.Add(u); }
            return l;
        }

        public Building SelectedBuilding()
        {
            if (Selection.Count != 1) return null;
            return _w.GetBuilding(Selection[0]);
        }

        public void PruneSelection()
        {
            Selection.RemoveAll(id => { var e = _w.Get(id); return e == null || (e is Unit u && u.IsInside) || (e.Owner != Player && !_views.IsVisible(e)); });
            for (int i = 0; i < 10; i++) _groups[i].RemoveAll(id => { var e = _w.Get(id); return e == null || e.Owner != Player; });
        }

        public void AddAlert(Vec2 p)
        {
            Alerts.Add(p);
            if (Alerts.Count > 8) Alerts.RemoveAt(0);
            _alertIndex = Alerts.Count - 1;
        }

        // ------------------------------------------------------------------ picking
        public Entity PickAt(Vector2 gui)
        {
            Entity best = null; float bestD = 22f * Mathf.Max(1f, 11f / _cam.Zoom);
            foreach (var kv in _views.Views)
            {
                var v = kv.Value;
                if (!v.Visible || v.IsBuilding) continue;
                var e = _w.Get(kv.Key);
                if (e == null) continue;
                var head = v.Go.transform.position + Vector3.up * v.Parts.Height * 0.5f;
                float d = Vector2.Distance(_cam.WorldToGui(head), gui);
                float r = bestD * (((Unit)e).Def.Category == UnitCategory.Infantry ? 0.7f : 1f) + e.Radius * 30f / _cam.Zoom;
                if (d < r && (best == null || d < bestD)) { best = e; bestD = d; }
            }
            // A vehicle on a repair pad or refinery hides it: with damaged vehicles or harvesters selected the structure is what counts.
            if (best is Unit on && on.ServiceStep != ServiceSystem.None && !on.IsAir && !Selection.Contains(on.Id) && SelectedUnits().Exists(u => NeedsPad(u) || u.Def.Has(UnitAbility.Harvester))) best = _w.GetBuilding(on.ServiceId) ?? best;
            if (best != null) return best;
            var g = _cam.ScreenToGround(new Vector3(gui.x, Screen.height - gui.y));
            if (g.HasValue)
            {
                var b = _w.BuildingAtCell(Mathf.FloorToInt(g.Value.x), Mathf.FloorToInt(g.Value.z));
                if (b != null && _views.Get(b.Id) is EntityView bv && bv.Visible) return b;
            }
            return null;
        }

        // ------------------------------------------------------------------ per-frame
        public void Update()
        {
            CursorLabel = null; CursorColor = Color.white;
            var me = Me;
            if (me == null || !Enabled) return;
            PruneSelection();
            var mouse = InputState.MouseGui;
            bool overUI = InputState.OverUI;
            HoverGround = overUI ? null : _cam.ScreenToGround(InputState.MouseScreen);
            Hover = overUI ? null : PickAt(mouse);
            HoverBridge = Hover == null && HoverGround.HasValue && _w.Bridges.CanFall && _w.Fog.IsExplored(me.Team, Int2.Floor(Conv.ToSim(HoverGround.Value))) ? _w.Bridges.At(Conv.ToSim(HoverGround.Value)) : 0;
            var k = Keys;

            // ----- keyboard
            HandleControlGroups();
            if (k.Pressed(GameAction.Stop)) { _w.Orders.Stop(Selection, Player); Ack("ack"); }
            if (k.Pressed(GameAction.Deploy)) { if (SelectedBuilding() is Building house && house.Garrison.Count > 0) _w.Orders.Evacuate(house.Id, Player); else _w.Orders.Deploy(Selection, Player); }
            if (k.Pressed(GameAction.Guard)) { _w.Orders.GuardHere(Selection, Player); Ack("ack"); }
            if (k.Pressed(GameAction.Scatter)) Scatter();
            if (k.Pressed(GameAction.CycleStance)) CycleStance();
            if (k.Pressed(GameAction.AttackMove) && SelectedUnits().Count > 0) Mode = CursorMode.AttackMove;
            if (k.Pressed(GameAction.Patrol) && SelectedUnits().Count > 0) Mode = CursorMode.Patrol;
            HandleAbilityKeys();
            if (k.Pressed(GameAction.RepairMode)) Mode = Mode == CursorMode.Repair ? CursorMode.Normal : CursorMode.Repair;
            if (k.Pressed(GameAction.SellMode)) Mode = Mode == CursorMode.Sell ? CursorMode.Normal : CursorMode.Sell;
            if (k.Pressed(GameAction.SelectAll)) SelectAll(false);
            if (k.Pressed(GameAction.SelectAllCombat)) SelectAll(true);
            if (k.Pressed(GameAction.SelectSameType)) SelectSameTypeOnScreen();
            if (k.Pressed(GameAction.GoToBase)) GoToBase();
            if (k.Pressed(GameAction.JumpToAlert) && Alerts.Count > 0) { _cam.LookAt(Alerts[_alertIndex]); _alertIndex = (_alertIndex - 1 + Alerts.Count) % Alerts.Count; }
            if (k.Pressed(GameAction.ToggleHealthBars)) ShowAllHealth = !ShowAllHealth;
            if (Mode == CursorMode.Place && k.Pressed(GameAction.RotateStructure)) PlaceRotated = !PlaceRotated;

            // ----- validate modes
            if (Mode == CursorMode.Place && me.Ready[(int)PlaceQueue] == null) Mode = CursorMode.Normal;
            if (Mode == CursorMode.Power && !me.PowerReady[(int)PowerKind]) Mode = CursorMode.Normal;
            if (Mode == CursorMode.Ability && !AbilitiesOf(SelectedUnits()).Contains(AbilityId)) Mode = CursorMode.Normal;

            // ----- mouse
            if (overUI) { if (!InputState.MouseHeld(0)) Dragging = false; return; }
            switch (Mode)
            {
                case CursorMode.Place: UpdatePlacement(); return;
                case CursorMode.Power: UpdatePowerTargeting(); return;
                case CursorMode.Ability: UpdateAbilityTargeting(); return;
                case CursorMode.Repair:
                case CursorMode.Sell: UpdateRepairSell(); return;
            }
            UpdateSelectionAndOrders();
        }

        void Ack(string key) => OnOrderSound?.Invoke(key, null);

        void HandleControlGroups()
        {
            for (int i = 0; i <= 9; i++)
            {
                var key = KeyCode.Alpha0 + i;
                if (!InputState.Down(key)) continue;
                if (InputState.Ctrl)
                {
                    _groups[i].Clear();
                    foreach (var id in Selection) { var e = _w.Get(id); if (e != null && e.Owner == Player) _groups[i].Add(id); }
                    foreach (var u in SelectedUnits()) u.GroupId = i;
                }
                else if (InputState.Shift)
                {
                    foreach (var id in _groups[i]) if (!Selection.Contains(id)) Selection.Add(id);
                }
                else
                {
                    if (_groups[i].Count == 0) continue;
                    bool same = Selection.Count == _groups[i].Count && Selection.TrueForAll(_groups[i].Contains);
                    if (same && Time.unscaledTime - _groupTapTime[i] < 0.4f) CenterOnSelection();
                    Selection.Clear(); Selection.AddRange(_groups[i]);
                    _groupTapTime[i] = Time.unscaledTime;
                }
            }
        }

        public void CenterOnSelection()
        {
            if (Selection.Count == 0) return;
            var sum = Vec2.Zero; int n = 0;
            foreach (var id in Selection) { var e = _w.Get(id); if (e != null) { sum += e.Pos; n++; } }
            if (n > 0) _cam.LookAt(sum / n);
        }

        void GoToBase()
        {
            foreach (var b in _w.BuildingsOf(Player)) if (b.Def.Role == BuildingRole.ConstructionYard) { _cam.LookAt(b.Center); return; }
            foreach (var b in _w.BuildingsOf(Player)) { _cam.LookAt(b.Center); return; }
            foreach (var u in _w.UnitsOf(Player)) { _cam.LookAt(u.Pos); return; }
        }

        void Scatter() => _w.Orders.Scatter(Selection, Player);

        void CycleStance()
        {
            var units = SelectedUnits();
            if (units.Count == 0) return;
            var next = (Stance)(((int)units[0].Stance + 1) % 4);
            _w.Orders.SetStance(Selection, Player, next);
            _w.Message("", "Stance: " + next, Player);
        }

        void SelectAll(bool combatOnly)
        {
            Selection.Clear();
            foreach (var u in _w.UnitsOf(Player))
            {
                if (u.IsInside) continue;
                if (combatOnly && (!u.IsArmed || u.Def.Has(UnitAbility.Harvester))) continue;
                Selection.Add(u.Id);
            }
        }

        void SelectSameTypeOnScreen()
        {
            var types = new HashSet<string>();
            foreach (var u in SelectedUnits()) types.Add(u.DefId);
            if (types.Count == 0) return;
            Selection.Clear();
            foreach (var u in _w.UnitsOf(Player))
            {
                if (!types.Contains(u.DefId) || u.IsInside) continue;
                var g = _cam.WorldToGui(Conv.ToWorld(u.Pos));
                if (g.x >= 0 && g.y >= 0 && g.x <= Screen.width && g.y <= Screen.height) Selection.Add(u.Id);
            }
        }

        // ------------------------------------------------------------------ selection + orders
        void UpdateSelectionAndOrders()
        {
            var mouse = InputState.MouseGui;
            var units = SelectedUnits();
            var bsel = SelectedBuilding();
            bool ownBuilding = bsel != null && bsel.Owner == Player;

            // cursor feedback
            if (Mode == CursorMode.AttackMove) { CursorLabel = "Attack-Move"; CursorColor = new Color(1f, 0.5f, 0.3f); }
            else if (Mode == CursorMode.Patrol) { CursorLabel = units.Exists(u => u.IsAir) ? "Patrol over this area" : "Patrol"; CursorColor = new Color(0.6f, 0.8f, 1f); }
            else if (units.Count > 0) DescribeContext(units);
            else if (ownBuilding && bsel.HasRally || ownBuilding && IsProducer(bsel)) { CursorLabel = "Set Rally"; CursorColor = new Color(0.7f, 1f, 0.7f); }

            // left button: select / modes
            if (InputState.MouseDown(0))
            {
                if (Mode == CursorMode.AttackMove || Mode == CursorMode.Patrol)
                {
                    if (HoverGround.HasValue)
                    {
                        var p = Conv.ToSim(HoverGround.Value);
                        if (Mode == CursorMode.AttackMove) { _w.Orders.AttackMove(Selection, Player, p, InputState.Shift); Ack("ack"); }
                        else { _w.Orders.Patrol(Selection, Player, p); Ack("ack"); }
                    }
                    if (!InputState.Shift) Mode = CursorMode.Normal;
                    InputState.EatMouse(0);
                    return;
                }
                Dragging = true; DragStart = mouse; _downClicks = InputState.ClickCount(0);
            }
            if (Dragging && InputState.MouseUp(0))
            {
                Dragging = false;
                if (Vector2.Distance(DragStart, mouse) > 6f) BoxSelect(DragStart, mouse, InputState.Shift);
                else ClickSelect(_downClicks >= 2);
            }
            if (!InputState.MouseHeld(0) && !InputState.MouseUp(0)) Dragging = false;

            // right button: context order / cancel modes
            if (InputState.MouseDown(1))
            {
                if (Mode != CursorMode.Normal) { Mode = CursorMode.Normal; return; }
                if (units.Count > 0) IssueContextOrder(units);
                else if (ownBuilding && HoverGround.HasValue && IsProducer(bsel)) { _w.Orders.SetRally(bsel.Id, Player, Conv.ToSim(HoverGround.Value)); Ack("click_soft"); }
                else Selection.Clear();
            }
        }

        static bool NeedsPad(Unit u) => u.Def.Category == UnitCategory.Vehicle && u.Hp < u.MaxHp;

        /// <summary>Structures whose new units leave for a rally point. Aircraft wait on their runway instead.</summary>
        static bool IsProducer(Building b)
        {
            var r = b.Def.Role;
            return r == BuildingRole.Barracks || r == BuildingRole.AdvancedBarracks || r == BuildingRole.Factory || r == BuildingRole.AdvancedFactory ||
                   r == BuildingRole.Shipyard || r == BuildingRole.AdvancedShipyard;
        }

        void ClickSelect(bool doubleClick)
        {
            var e = Hover;
            if (e == null) { if (!InputState.Shift) Selection.Clear(); return; }
            if (e is Building b && !b.Def.Selectable) return;
            if (doubleClick && e is Unit && e.Owner == Player)
            {
                Selection.Clear();
                var screen = new Rect(0, 0, Screen.width, Screen.height);
                foreach (var u in _w.UnitsOf(Player))
                    if (u.DefId == e.DefId && !u.IsInside && screen.Contains(_cam.WorldToGui(Conv.ToWorld(u.Pos)))) Selection.Add(u.Id);
                return;
            }
            if (InputState.Shift && e.Owner == Player)
            {
                if (Selection.Contains(e.Id)) Selection.Remove(e.Id);
                else
                {
                    // never mix own buildings into a unit selection
                    if (e is Building) Selection.Clear();
                    else Selection.RemoveAll(id => _w.Get(id) is Building || _w.Get(id)?.Owner != Player);
                    Selection.Add(e.Id);
                }
                return;
            }
            Selection.Clear();
            Selection.Add(e.Id);
            if (e.Owner == Player && e is Unit) OnOrderSound?.Invoke("select", null);
        }

        void BoxSelect(Vector2 a, Vector2 b, bool add)
        {
            var r = Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y));
            var found = new List<Unit>();
            foreach (var u in _w.UnitsOf(Player))
            {
                if (u.IsInside) continue;
                var v = _views.Get(u.Id);
                var wp = v != null ? v.Go.transform.position : Conv.ToWorld(u.Pos);
                if (r.Contains(_cam.WorldToGui(wp))) found.Add(u);
            }
            // Prefer combat units: drop harvesters/MCVs if any armed unit is in the box.
            bool anyCombat = found.Exists(u => u.IsArmed && !u.Def.Has(UnitAbility.Harvester));
            if (!add) Selection.Clear();
            else Selection.RemoveAll(id => !(_w.Get(id) is Unit));
            foreach (var u in found)
            {
                if (anyCombat && (u.Def.Has(UnitAbility.Harvester) || u.Def.Has(UnitAbility.DeployToHQ))) continue;
                if (!Selection.Contains(u.Id)) Selection.Add(u.Id);
            }
            if (Selection.Count > 0) OnOrderSound?.Invoke("select", null);
        }

        // Determine what a right-click would do and show it on the cursor.
        void DescribeContext(List<Unit> units)
        {
            var t = Hover;
            bool ctrl = InputState.Ctrl, alt = InputState.Alt;
            if (ctrl) { CursorLabel = HoverBridge != 0 && !_w.Bridges.StateOf(HoverBridge).Broken ? "Destroy bridge" : "Force Fire"; CursorColor = new Color(1f, 0.3f, 0.2f); return; }
            if (alt) { CursorLabel = "Force Move"; CursorColor = new Color(0.6f, 1f, 0.6f); return; }
            if (t != null)
            {
                if (_w.IsEnemy(Player, t.Owner) || (t.Owner >= 0 && _w.GetPlayer(t.Owner)?.IsNeutral == true && t is Unit))
                {
                    if (units.Exists(u => u.Def.Has(UnitAbility.CaptureRepair)) && t is Building tb && tb.Def.Capturable) { CursorLabel = "Capture"; CursorColor = new Color(0.4f, 0.9f, 1f); return; }
                    if (units.Exists(u => _w.Tricks.CanHijack(u, t))) { CursorLabel = "Steal"; CursorColor = new Color(1f, 0.85f, 0.3f); return; }
                    if (units.Exists(u => u.IsArmed)) { CursorLabel = "Attack"; CursorColor = new Color(1f, 0.25f, 0.2f); return; }
                    CursorLabel = "Move"; return;
                }
                if (t is Building b)
                {
                    if (_w.Tricks.IsTunnel(b, Player) && units.Exists(TrickSystem.FitsTunnel)) { CursorLabel = "Go through the tunnel to here"; CursorColor = new Color(0.6f, 1f, 0.6f); return; }
                    if (units.Exists(u => _w.Garrisons.CanEnter(b, u))) { CursorLabel = "Occupy"; CursorColor = new Color(0.6f, 1f, 0.6f); return; }
                    if (b.Owner != Player && _w.GetPlayer(b.Owner)?.IsNeutral == true && b.Def.Capturable && units.Exists(u => u.Def.Has(UnitAbility.CaptureRepair))) { CursorLabel = "Capture"; CursorColor = new Color(0.4f, 0.9f, 1f); return; }
                    if (b.Owner == Player)
                    {
                        if (b.Def.Role == BuildingRole.Refinery && units.Exists(u => u.Def.Has(UnitAbility.Harvester))) { CursorLabel = "Dock"; return; }
                        if (b.Def.Role == BuildingRole.RepairDepot && units.Exists(NeedsPad)) { CursorLabel = "Repair"; CursorColor = new Color(1f, 0.9f, 0.3f); return; }
                        if ((b.Def.Role == BuildingRole.Hangar || b.Def.Role == BuildingRole.AdvancedHangar) && units.Exists(u => u.IsAir)) { CursorLabel = "Rearm"; return; }
                        if (b.Hp < b.MaxHp && units.Exists(u => u.Def.Has(UnitAbility.CaptureRepair))) { CursorLabel = "Repair"; CursorColor = new Color(1f, 0.9f, 0.3f); return; }
                    }
                }
                if (t is Unit tu && tu.Owner == Player)
                {
                    if (units.Exists(u => _w.Behavior.CanBoard(tu, u))) { CursorLabel = "Enter"; CursorColor = new Color(0.6f, 1f, 0.6f); return; }
                    if (units.Count == 1 && units[0].Id == tu.Id && tu.Def.Has(UnitAbility.DeployToHQ)) { CursorLabel = "Deploy"; return; }
                    if (tu.Id != units[0].Id) { CursorLabel = "Guard"; CursorColor = new Color(0.6f, 0.8f, 1f); return; }
                }
            }
            if (HoverBridge != 0)
            {
                if (_w.Bridges.NeedsWork(HoverBridge) && units.Exists(u => u.Def.Has(UnitAbility.CaptureRepair))) { CursorLabel = _w.Bridges.StateOf(HoverBridge).Broken ? "Rebuild bridge" : "Repair bridge"; CursorColor = new Color(1f, 0.9f, 0.3f); return; }
                if (!_w.Bridges.StateOf(HoverBridge).Broken && units.Exists(u => u.IsArmed)) { CursorLabel = "Move   (Ctrl: destroy bridge)"; return; }
                if (_w.Bridges.StateOf(HoverBridge).Broken && !units.Exists(u => u.IsAir)) { CursorLabel = "Destroyed bridge: an engineer can rebuild it"; CursorColor = new Color(0.8f, 0.8f, 0.8f); return; }
            }
            if (HoverGround.HasValue)
            {
                var c = Int2.Floor(Conv.ToSim(HoverGround.Value));
                if (_w.Map.HasOre(c.X, c.Y) && units.Exists(u => u.Def.Has(UnitAbility.Harvester))) { CursorLabel = "Harvest"; CursorColor = new Color(1f, 0.85f, 0.3f); return; }
                if (!_w.Fog.IsExplored(_w.TeamOf(Player), c) || !units.Exists(u => u.IsAir || _w.Map.PassableStatic(c.X, c.Y, u.MoveClass))) { CursorLabel = "Move?"; CursorColor = new Color(0.8f, 0.8f, 0.8f); return; }
            }
            CursorLabel = "Move";
        }

        void IssueContextOrder(List<Unit> units)
        {
            var ids = new List<int>(); foreach (var u in units) ids.Add(u.Id);
            bool queue = InputState.Shift;
            var t = Hover;
            if (InputState.Ctrl)
            {
                if (t != null) _w.Orders.Attack(ids, Player, t.Id, queue);
                else if (HoverGround.HasValue) _w.Orders.ForceFire(ids, Player, Conv.ToSim(HoverGround.Value));
                Ack("ack_attack");
                return;
            }
            if (!InputState.Alt && t != null)
            {
                bool enemy = _w.IsEnemy(Player, t.Owner);
                var tp = _w.GetPlayer(t.Owner);
                bool neutral = tp != null && tp.IsNeutral;
                if (t is Building b)
                {
                    if (_w.Tricks.IsTunnel(b, Player))
                    {
                        var small = units.FindAll(TrickSystem.FitsTunnel); var large = units.FindAll(u => !TrickSystem.FitsTunnel(u));
                        if (small.Count > 0)
                        {
                            _w.Orders.Tunnel(small.ConvertAll(u => u.Id), Player, b.Id);
                            if (large.Count > 0) _w.Orders.Move(large.ConvertAll(u => u.Id), Player, b.Center, queue);
                            Ack("ack"); return;
                        }
                    }
                    var men = units.FindAll(u => _w.Garrisons.CanEnter(b, u));
                    if (men.Count > 0)
                    {
                        int room = b.Def.GarrisonSlots - b.Garrison.Count;
                        if (men.Count > room) men.RemoveRange(room, men.Count - room);
                        _w.Orders.Garrison(men.ConvertAll(u => u.Id), Player, b.Id);
                        Ack("ack"); return;
                    }
                    var engineers = units.FindAll(u => u.Def.Has(UnitAbility.CaptureRepair));
                    if ((enemy || neutral) && b.Def.Capturable && engineers.Count > 0)
                    {
                        _w.Orders.Capture(engineers.ConvertAll(u => u.Id), Player, b.Id);
                        var rest = units.FindAll(u => !u.Def.Has(UnitAbility.CaptureRepair));
                        if (rest.Count > 0 && enemy) _w.Orders.Attack(rest.ConvertAll(u => u.Id), Player, b.Id, queue);
                        Ack("ack"); return;
                    }
                    if (b.Owner == Player)
                    {
                        if (b.Def.Role == BuildingRole.Refinery)
                        {
                            var hv = units.FindAll(u => u.Def.Has(UnitAbility.Harvester));
                            if (hv.Count > 0) { _w.Orders.ReturnCargo(hv.ConvertAll(u => u.Id), Player, b.Id); Ack("ack"); return; }
                        }
                        if (b.Def.Role == BuildingRole.RepairDepot)
                        {
                            var veh = units.FindAll(NeedsPad);
                            if (veh.Count > 0) { _w.Orders.RepairAtDepot(veh.ConvertAll(u => u.Id), Player, b.Id); Ack("ack"); return; }
                        }
                        if (b.Def.Role == BuildingRole.Hangar || b.Def.Role == BuildingRole.AdvancedHangar)
                        {
                            var air = units.FindAll(u => u.IsAir);
                            if (air.Count > 0) { _w.Orders.ReturnToBase(air.ConvertAll(u => u.Id), Player); Ack("ack"); return; }
                        }
                        if (b.Hp < b.MaxHp && engineers.Count > 0) { _w.Orders.Capture(engineers.ConvertAll(u => u.Id), Player, b.Id); Ack("ack"); return; }
                    }
                    if (enemy) { _w.Orders.Attack(ids, Player, b.Id, queue); Ack("ack_attack"); return; }
                }
                else if (t is Unit tu)
                {
                    var thieves = enemy ? units.FindAll(u => _w.Tricks.CanHijack(u, tu)) : null;
                    if (enemy && thieves.Count > 0)
                    {
                        // one is enough for one vehicle: the closest goes, the others keep their orders
                        thieves.Sort((p, q) => Vec2.SqrDistance(p.Pos, tu.Pos).CompareTo(Vec2.SqrDistance(q.Pos, tu.Pos)));
                        _w.Orders.Hijack(new List<int> { thieves[0].Id }, Player, tu.Id);
                        var others = units.FindAll(u => !u.Def.Has(UnitAbility.Hijack));
                        if (others.Count > 0) _w.Orders.Attack(others.ConvertAll(u => u.Id), Player, tu.Id, queue);
                        Ack("ack_attack"); return;
                    }
                    if (enemy || (neutral && _w.NeutralHostile)) { _w.Orders.Attack(ids, Player, tu.Id, queue); Ack("ack_attack"); return; }
                    if (tu.Owner == Player)
                    {
                        var boarders = units.FindAll(u => _w.Behavior.CanBoard(tu, u));
                        if (boarders.Count > 0) { _w.Orders.Enter(boarders.ConvertAll(u => u.Id), Player, tu.Id); Ack("ack"); return; }
                        if (units.Count == 1 && units[0].Id == tu.Id) { _w.Orders.Deploy(ids, Player); return; }
                        var guards = units.FindAll(u => u.Id != tu.Id);
                        _w.Orders.Guard(guards.ConvertAll(u => u.Id), Player, tu.Pos, tu.Id);
                        Ack("ack"); return;
                    }
                }
            }
            if (!HoverGround.HasValue) return;
            var p = Conv.ToSim(HoverGround.Value);
            var cell = Int2.Floor(p);
            if (HoverBridge != 0 && !InputState.Alt && _w.Bridges.NeedsWork(HoverBridge))
            {
                var builders = units.FindAll(u => u.Def.Has(UnitAbility.CaptureRepair));
                if (builders.Count > 0)
                {
                    _w.Orders.RepairBridge(builders.ConvertAll(u => u.Id), Player, HoverBridge);
                    var rest = units.FindAll(u => !u.Def.Has(UnitAbility.CaptureRepair));
                    if (rest.Count > 0) _w.Orders.Move(rest.ConvertAll(u => u.Id), Player, p, queue);
                    Ack("ack"); return;
                }
            }
            if (_w.Map.HasOre(cell.X, cell.Y))
            {
                var hv = units.FindAll(u => u.Def.Has(UnitAbility.Harvester));
                if (hv.Count > 0)
                {
                    _w.Orders.Harvest(hv.ConvertAll(u => u.Id), Player, p);
                    var rest = units.FindAll(u => !u.Def.Has(UnitAbility.Harvester));
                    if (rest.Count > 0) _w.Orders.Move(rest.ConvertAll(u => u.Id), Player, p, queue);
                    Ack("ack"); return;
                }
            }
            // Transports with passengers unload when ordered onto their own position.
            _w.Orders.Move(ids, Player, p, queue, !InputState.Alt);
            OnOrderSound?.Invoke("ack", null);
            OnMoveMarker?.Invoke(HoverGround.Value);
        }

        public System.Action<Vector3> OnMoveMarker;

        // ------------------------------------------------------------------ placement
        public void BeginPlacement(ProductionQueueType q)
        {
            Mode = CursorMode.Place; PlaceQueue = q; PlaceRotated = false;
        }

        public Int2 PlacementOrigin(BuildingDef def)
        {
            if (!HoverGround.HasValue) return new Int2(-100, -100);
            int w = PlaceRotated && def.Rotatable ? def.Height : def.Width, h = PlaceRotated && def.Rotatable ? def.Width : def.Height;
            var g = HoverGround.Value;
            return new Int2(Mathf.RoundToInt(g.x - w * 0.5f), Mathf.RoundToInt(g.z - h * 0.5f));
        }

        void UpdatePlacement()
        {
            var me = Me;
            var defId = me.Ready[(int)PlaceQueue];
            var def = Catalog.Building(defId);
            if (def == null) { Mode = CursorMode.Normal; return; }
            var o = PlacementOrigin(def);
            bool ok = _w.Production.CanPlace(Player, def, o, PlaceRotated && def.Rotatable);
            CursorLabel = ok ? "Place " + def.Name : "Cannot place here";
            CursorColor = ok ? new Color(0.5f, 1f, 0.5f) : new Color(1f, 0.4f, 0.4f);
            if (InputState.MouseDown(0))
            {
                bool turned = PlaceRotated && def.Rotatable;
                if (_w.Orders.Place(Player, PlaceQueue, o, turned))
                {
                    OnOrderSound?.Invoke("place", Conv.ToWorld(new Vec2(o.X + (turned ? def.Height : def.Width) * 0.5f, o.Y + (turned ? def.Width : def.Height) * 0.5f)));
                    // walls: keep placing while more are ready (shift)
                    if (!(InputState.Shift && (def.Role == BuildingRole.Wall))) Mode = CursorMode.Normal;
                }
                else OnOrderSound?.Invoke("denied", null);
                InputState.EatMouse(0);
            }
            if (InputState.MouseDown(1)) Mode = CursorMode.Normal;
        }

        public void BeginPower(SupportPowerKind k) { Mode = CursorMode.Power; PowerKind = k; }

        void UpdatePowerTargeting()
        {
            var def = SupportPowerSystem.Def(PowerKind);
            CursorLabel = def.Name; CursorColor = new Color(1f, 0.6f, 0.2f);
            if (InputState.MouseDown(0) && HoverGround.HasValue)
            {
                if (_w.Orders.LaunchPower(Player, PowerKind, Conv.ToSim(HoverGround.Value))) Mode = CursorMode.Normal;
                else OnOrderSound?.Invoke("denied", null);
                InputState.EatMouse(0);
            }
            if (InputState.MouseDown(1)) Mode = CursorMode.Normal;
        }

        // ------------------------------------------------------------------ abilities
        /// <summary>The different abilities a group has, in a fixed order, so that keys and buttons stay the same.</summary>
        public List<string> AbilitiesOf(List<Unit> units)
        {
            var l = new List<string>();
            foreach (var u in units)
                for (int i = 0; i < AbilitySystem.CountOf(u); i++)
                {
                    var id = AbilitySystem.Get(u, i).Id;
                    if (!l.Contains(id)) l.Add(id);
                }
            if (l.Count > 5) l.RemoveRange(5, l.Count - 5);     // what fits beside the sidebar
            return l;
        }

        void HandleAbilityKeys()
        {
            if (Selection.Count == 0) return;
            List<string> ids = null;
            for (int i = 0; i < 4; i++)
            {
                if (!Keys.Pressed(GameAction.Ability1 + i)) continue;
                if (ids == null) ids = AbilitiesOf(SelectedUnits());
                if (i < ids.Count) BeginAbility(ids[i]);
            }
        }

        /// <summary>Uses an ability at once, or asks for its target first.</summary>
        public void BeginAbility(string id)
        {
            var def = Catalog.Ability(id);
            if (def == null) return;
            if (def.Target != AbilityTarget.Self) { Mode = CursorMode.Ability; AbilityId = id; return; }
            if (!SelectedUnits().Exists(u => AbilitySystem.Ready(u, AbilitySystem.IndexOf(u, id)))) { OnOrderSound?.Invoke("denied", null); return; }
            _w.Orders.UseAbility(Selection, Player, id, Vec2.Zero);
        }

        void UpdateAbilityTargeting()
        {
            var def = Catalog.Ability(AbilityId);
            bool enemy = Hover != null && _w.IsEnemy(Player, Hover.Owner);
            CursorLabel = def.Target == AbilityTarget.Enemy && !enemy ? def.Name + " (pick an enemy)" : def.Name;
            CursorColor = new Color(0.5f, 0.85f, 1f);
            if (InputState.MouseDown(0))
            {
                bool ok = false;
                if (def.Target == AbilityTarget.Enemy) ok = enemy && _w.Orders.UseAbility(Selection, Player, AbilityId, Hover.Pos, Hover.Id);
                else if (HoverGround.HasValue) ok = _w.Orders.UseAbility(Selection, Player, AbilityId, Conv.ToSim(HoverGround.Value));
                if (ok) { Ack("ack_attack"); if (!InputState.Shift) Mode = CursorMode.Normal; }
                else OnOrderSound?.Invoke("denied", null);
                InputState.EatMouse(0);
            }
            if (InputState.MouseDown(1)) Mode = CursorMode.Normal;
        }

        void UpdateRepairSell()
        {
            var b = Hover as Building;
            bool valid = b != null && b.Owner == Player;
            if (Mode == CursorMode.Repair) { CursorLabel = valid ? (b.Repairing ? "Stop Repair" : "Repair") : "Repair (select a structure)"; CursorColor = new Color(1f, 0.9f, 0.3f); }
            else { CursorLabel = valid ? "Sell " + b.Def.Name + " (+" + Mathf.RoundToInt(b.Def.Cost * 0.5f * b.HpRatio) + ")" : "Sell (select a structure)"; CursorColor = new Color(1f, 0.75f, 0.3f); }
            if (InputState.MouseDown(0))
            {
                if (valid)
                {
                    if (Mode == CursorMode.Repair) { _w.Orders.ToggleRepair(b.Id, Player); OnOrderSound?.Invoke("click", null); }
                    else { _w.Orders.Sell(b.Id, Player); OnOrderSound?.Invoke("sell", null); }
                }
                if (!InputState.Shift && Mode == CursorMode.Sell) Mode = CursorMode.Normal;
                InputState.EatMouse(0);
            }
            if (InputState.MouseDown(1)) Mode = CursorMode.Normal;
        }

        /// <summary>Minimap right-click: move or attack-move the selection to a map position.</summary>
        public void OrderToMinimap(Vec2 p, bool attackMove)
        {
            var units = SelectedUnits();
            if (units.Count == 0) return;
            if (attackMove || Mode == CursorMode.AttackMove) _w.Orders.AttackMove(Selection, Player, p, InputState.Shift);
            else _w.Orders.Move(Selection, Player, p, InputState.Shift);
            Mode = CursorMode.Normal;
            Ack("ack");
        }
    }
}
