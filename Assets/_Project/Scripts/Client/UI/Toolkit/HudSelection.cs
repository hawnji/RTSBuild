using System.Collections.Generic;
using RTS.Sim;
using UnityEngine;
using UnityEngine.UIElements;

namespace RTS.Client
{
    /// <summary>
    /// Bottom left: what is selected, its orders, abilities above it, and promotions that wait for a choice. Several units
    /// are shown grouped by type or one by one. Pointing at a group opens a list of its units.
    /// </summary>
    public partial class Hud
    {
        class Tile : UiButton
        {
            public string DefId; public int UnitId;
            public VisualElement Picture; public Label Count; public HitIcons Hits; public Meter Hp; public Chevrons Rank;

            public Tile()
            {
                RemoveFromClassList("btn"); AddToClassList("tile");
                Picture = Ui.Box(this, "pic"); Hits = Ui.Add(this, new HitIcons(), "");
                Count = Ui.Text(this, "count bold"); Rank = Ui.Add(this, new Chevrons(), ""); Hp = Ui.Meter(this);
            }
        }

        /// <summary>One bar for a veteran, two for an elite unit.</summary>
        class Chevrons : VisualElement
        {
            readonly VisualElement[] _bars = new VisualElement[2];
            public Chevrons() { pickingMode = PickingMode.Ignore; AddToClassList("rank"); for (int i = 0; i < 2; i++) _bars[i] = Ui.Box(this, "chevron"); }
            public int Value { set { for (int i = 0; i < 2; i++) _bars[i].Show(i < value); } }
        }

        class UnitRow : UiButton
        {
            public int UnitId;
            public VisualElement Picture; public Label Hp, RankName, State; public Meter Bar;

            public UnitRow()
            {
                RemoveFromClassList("btn"); AddToClassList("unit-row");
                Picture = Ui.Box(this, "pic"); Bar = Ui.Meter(this);
                Hp = Ui.Text(this, "hp semi one"); RankName = Ui.Text(this, "rank-name semi one"); State = Ui.Text(this, "dim one grow");
            }
        }

        class AbilityButton : UiButton { public string Id; public bool Auto; public Label Name, State; public Meter Cooldown; }

        VisualElement _bottom, _sel, _abilities, _promo, _group, _single, _commands, _buildingSide, _roster, _tiles, _runway;
        Label _selTitle, _promoTitle, _singleTitle, _singleHp, _singleInfo, _sideNote, _rosterTitle;
        UiButton _mode, _promoAlways, _drive, _train, _deploy, _repairThis, _sellThis, _evacuate;
        readonly PickButton[] _paths = new PickButton[2];
        readonly UiButton[] _stances = new UiButton[4], _pads = new UiButton[2];
        VisualElement _singlePic; HitIcons _singleHits; Label _singleHitText; Meter _singleBar;
        Pool<Tile> _tilePool; Pool<UnitRow> _rows; Pool<AbilityButton> _abilityPool;
        bool _always;           // "do this for every unit of this type from now on"
        List<int> _promoted = new List<int>(); int _champion;
        List<Unit> _units = new List<Unit>();

        void BuildSelection()
        {
            _bottom = Ui.Box(_command, "bottom");
            _promo = Ui.Box(_bottom, "promo panel", true);
            var head = Ui.Box(_promo, "row");
            _promoTitle = Ui.Text(head, "grow one");
            _promoAlways = Ui.Button(head, "mode", () => _always = !_always, "Always for this type");
            var row = Ui.Box(_promo, "row"); row.style.alignItems = Align.Stretch;
            for (int i = 0; i < 2; i++)
            {
                int k = i;
                _paths[i] = PickOne(row, () => W.Orders.ChoosePath(new List<int>(_promoted), Me.Id, k + 1, _always));
                _paths[i].WithTip(() => PathTip(k));
            }

            _abilities = Ui.Box(_bottom, "abilities");
            _drive = Ui.Button(_abilities, "ability", () => _s.ToggleControl());
            Ui.Text(_drive, "semi one", "Take control"); var driveKey = Ui.Text(_drive, "state one", Key(GameAction.TakeControl));
            _drive.WithTip(() => new Tip { Title = "Take control (" + Key(GameAction.TakeControl) + ")", Text = "Drive this unit yourself from behind it. The mouse aims, W and S drive, A and D steer. Hits in the back of a vehicle do 40% more damage.\nWith several units selected you get the most expensive one." });
            _abilityPool = new Pool<AbilityButton>(_ =>
            {
                var b = Ui.Add(_abilities, new AbilityButton(), "btn ability");
                b.Name = Ui.Text(b, "semi one"); b.State = Ui.Text(b, "state one"); b.Cooldown = Ui.Meter(b);
                b.Left = () => _s.Controller.BeginAbility(b.Id);
                b.Right = () => W.Orders.SetAutoCast(_s.Controller.Selection, Me.Id, !b.Auto);
                b.WithTip(() => { var d = Catalog.Ability(b.Id); return new Tip { Title = d.Name + "  (" + d.Cooldown + " s)", Text = d.Description + "\n\n<color=#93a0ab>Right-click: let units use their abilities by themselves (now " + (b.Auto ? "on" : "off") + ").</color>" }; });
                return b;
            });
            _train = Ui.Button(_abilities, "ability", () => W.Orders.Train(new List<int> { _champion }, Me.Id), "");
            _train.WithTip(() => W.GetUnit(_champion) is Unit c ? new Tip { Title = "Train " + c.Name, Text = "Makes this champion " + (c.Rank == 0 ? "a veteran" : "elite") + " at once: stronger, tougher and faster at shooting. An elite champion also heals in battle.\nOf several champions the cheapest goes first." } : default);

            _sel = Ui.Box(_bottom, "sel panel", true);
            // several units
            _group = Ui.Box(_sel, "sel-main");
            var top = Ui.Box(_group, "row");
            _selTitle = Ui.Text(top, "sel-title bold one grow");
            _mode = Ui.Button(top, "mode", () => { ClientSettings.Current.SplitSelection = !ClientSettings.Current.SplitSelection; ClientSettings.Save(); }, "", "group");
            _mode.WithTip(() => ClientSettings.Current.SplitSelection ? new Tip { Title = "Showing every unit", Text = "Click to group the units by type." } : new Tip { Title = "Showing groups", Text = "Click to show every unit with its own health and rank. You can also point at a group to see its units." });
            var scroll = Ui.Scroll(_group, "sel-scroll");
            _tiles = Ui.Box(scroll, "sel-tiles");
            _tilePool = new Pool<Tile>(_ =>
            {
                var t = Ui.Add(_tiles, new Tile(), "");
                t.Left = () => Pick(t.UnitId, t.DefId);
                t.WithTip(() => TileTip(t));
                return t;
            });
            // the units of a group
            _roster = Ui.Box(_sel, "roster panel", true);
            _roster.style.position = Position.Absolute; _roster.style.left = 0; _roster.style.bottom = Length.Percent(100);
            _rosterTitle = Ui.Text(_roster, "roster-title semi");
            var grid = Ui.Box(Ui.Scroll(_roster, "roster-list"), "roster-grid");
            _rows = new Pool<UnitRow>(_ => { var r = Ui.Add(grid, new UnitRow(), ""); r.Left = () => Pick(r.UnitId, null); return r; });
            _roster.Show(false);
            // one unit or structure
            _single = Ui.Box(_sel, "row"); _single.style.alignItems = Align.FlexStart;
            _singlePic = Ui.Box(Ui.Box(_single, "single-pic"), "pic");
            var info = Ui.Box(_single, "single-info");
            _singleTitle = Ui.Text(info, "sel-title bold one");
            var hp = Ui.Box(info, "row"); _singleBar = Ui.Meter(hp); _singleHp = Ui.Text(hp, "semi one");
            var hit = Ui.Box(info, "row"); _singleHits = Ui.Add(hit, new HitIcons(), ""); _singleHits.style.marginLeft = 0; _singleHitText = Ui.Text(hit, "semi one"); _singleHitText.style.marginLeft = 5;
            _singleInfo = Ui.Text(info, "");
            BuildCommands();
            BuildBuildingSide();
        }

        void BuildCommands()
        {
            _commands = Ui.Box(_sel, "commands");
            UiButton Cmd(string name, string icon, GameAction key, System.Action act, string tip)
            {
                var b = Ui.Button(_commands, "cmd semi", act, name, icon);
                var k = Ui.Text(b, "key one", Key(key));
                b.WithTip(() => { k.Set(Key(key)); return new Tip { Title = b.Label.text + " (" + Key(key) + ")", Text = tip ?? PatrolTip() }; });
                return b;
            }
            var pc = _s.Controller;
            Cmd("Attack move", "attackmove", GameAction.AttackMove, () => pc.Mode = CursorMode.AttackMove, "Go to the place you click and fight everything on the way.");
            Cmd("Guard", "guard", GameAction.Guard, () => W.Orders.GuardHere(pc.Selection, Me.Id), "Stay here and engage enemies that come near.");
            Cmd("Patrol", "patrol", GameAction.Patrol, () => pc.Mode = CursorMode.Patrol, null);
            Cmd("Stop", "stop", GameAction.Stop, () => W.Orders.Stop(pc.Selection, Me.Id), "Forget all orders.");
            Cmd("Scatter", "scatter", GameAction.Scatter, () => W.Orders.Scatter(pc.Selection, Me.Id), "Spread out, for example under artillery fire.");
            _deploy = Cmd("Deploy", "deploy", GameAction.Deploy, () => W.Orders.Deploy(pc.Selection, Me.Id), "Unfold a mobile headquarters, unload passengers, or dive and surface.");
            var st = Ui.Box(_commands, "stances");
            string[] names = { "Aggressive", "Guard", "Hold position", "Hold fire" }, icons = { "aggressive", "shield", "hold", "cease" };
            string[] tips = { "Pursue targets freely.", "Engage nearby targets, then return.", "Fire without moving.", "Never fire unless ordered." };
            for (int i = 0; i < 4; i++)
            {
                int k = i;
                _stances[i] = Ui.Button(st, "stance", () => W.Orders.SetStance(pc.Selection, Me.Id, (Stance)k), null, icons[i]);
                _stances[i].WithTip(names[i], tips[i]);
            }
        }

        string PatrolTip() => _units.Exists(u => u.IsAir) ? "Aircraft circle over the place you click. Fighters shoot down enemy aircraft that come near, others attack ground targets. They fly home for ammunition and repairs and return by themselves." : "Walk between here and the place you click, and fight what comes in the way.";

        void BuildBuildingSide()
        {
            _buildingSide = Ui.Box(_sel, "commands");
            _repairThis = Ui.Button(_buildingSide, "side-btn semi", () => W.Orders.ToggleRepair(First, Me.Id), "Repair", "repair");
            _sellThis = Ui.Button(_buildingSide, "side-btn semi", () => W.Orders.Sell(First, Me.Id), "Sell", "coins");
            _evacuate = Ui.Button(_buildingSide, "side-btn semi", () => W.Orders.Evacuate(First, Me.Id), "Leave the building");
            _sideNote = Ui.Text(_buildingSide, "dim"); _sideNote.style.width = 270;
            _runway = Ui.Box(_buildingSide, "stances");
            for (int i = 0; i < 2; i++)
            {
                int k = i;
                _pads[i] = Ui.Button(_runway, "stance", () => { if (W.GetBuilding(First) is Building b && k < b.Pads.Length && W.GetUnit(b.Pads[k]) is Unit u) SelectOnly(u.Id); }, "");
                _pads[i].style.height = 44;
            }
        }

        int First => _s.Controller.Selection.Count > 0 ? _s.Controller.Selection[0] : 0;
        void SelectOnly(int id) { _s.Controller.Selection.Clear(); _s.Controller.Selection.Add(id); }

        /// <summary>A click selects this unit or type alone. With Shift it leaves the selection.</summary>
        void Pick(int unit, string type)
        {
            var sel = _s.Controller.Selection;
            bool Match(int id) => type != null ? W.GetUnit(id)?.DefId == type : id == unit;
            if (InputState.Shift) sel.RemoveAll(Match); else sel.RemoveAll(id => !Match(id));
        }

        // ------------------------------------------------------------------ every frame
        readonly List<string> _types = new List<string>();
        readonly Dictionary<string, List<Unit>> _byType = new Dictionary<string, List<Unit>>();

        void UpdateSelection(Player me)
        {
            var pc = _s.Controller;
            _units = pc.SelectedUnits();
            var e = pc.Selection.Count > 0 ? W.Get(pc.Selection[0]) : null;
            UpdateAbilities(me);
            UpdatePromotion(me);
            if (!_sel.Show(e != null)) { _rosterType = null; return; }
            bool many = _units.Count > 1;
            _group.Show(many); _single.Show(!many);
            if (many) UpdateGroup(me); else { _rosterType = null; UpdateSingle(me, e); }
            UpdateRoster(me);
            bool mine = _units.Count > 0 && _units[0].Owner == me.Id;
            if (_commands.Show(mine))
            {
                bool hq = _units.Exists(u => u.Def.Has(UnitAbility.DeployToHQ)), load = _units.Exists(u => u.Passengers.Count > 0), sub = _units.Exists(u => u.Def.Locomotor == Locomotor.Submarine);
                _deploy.Off = !hq && !load && !sub;
                _deploy.Label.Set(!hq && load ? "Unload" : !hq && sub ? "Dive" : "Deploy");
                for (int i = 0; i < 4; i++) _stances[i].On = (int)_units[0].Stance == i;
            }
            UpdateBuildingSide(me, many ? null : e as Building);
        }

        void UpdateGroup(Player me)
        {
            _types.Clear();
            foreach (var l in _byType.Values) l.Clear();
            foreach (var u in _units)
            {
                if (!_byType.TryGetValue(u.DefId, out var l)) _byType[u.DefId] = l = new List<Unit>();
                if (l.Count == 0) _types.Add(u.DefId);
                l.Add(u);
            }
            bool split = ClientSettings.Current.SplitSelection;
            _selTitle.Set(_types.Count == 1 ? _units.Count + " " + _units[0].Name : _units.Count + " units");
            _mode.Label.Set(split ? "Individual" : "Grouped"); _mode.Icon.style.backgroundImage = Ui.IconTexture(split ? "single" : "group");
            int n = 0;
            if (split)
                foreach (var type in _types)
                    foreach (var u in _byType[type])
                    {
                        var t = _tilePool[n++];
                        Fill(t, u.Def, me); t.UnitId = u.Id; t.DefId = null;
                        t.Is("small", _units.Count > 6);
                        t.Count.Show(false); t.Rank.Value = u.Rank;
                        t.Hp.Value = u.HpRatio; t.Hp.Color = Ui.Health(u.HpRatio);
                    }
            else
                foreach (var type in _types)
                {
                    var l = _byType[type]; var t = _tilePool[n++];
                    Fill(t, l[0].Def, me); t.UnitId = 0; t.DefId = type;
                    t.Is("small", false);
                    float hp = 0; foreach (var u in l) hp += u.HpRatio / l.Count;
                    if (t.Count.Show(true)) t.Count.Set(l.Count.ToString());
                    t.Rank.Value = 0;
                    t.Hp.Value = hp; t.Hp.Color = Ui.Health(hp);
                }
            _tilePool.Trim(n);

            // Pointing at a group opens its list, which stays open while the mouse is in it or on the way to it.
            var m = UiRoot.Mouse;
            if (!split) foreach (var t in _tilePool.Items) if (t.Under(m)) { _rosterType = t.DefId; _rosterUntil = Time.unscaledTime + 0.3f; }
            if (_rosterType != null && (_roster.Under(m) || _group.Under(m))) _rosterUntil = Time.unscaledTime + 0.3f;
            if (split || Time.unscaledTime > _rosterUntil) _rosterType = null;
        }

        static void Fill(Tile t, UnitDef d, Player me)
        {
            t.Picture.Pic(IconCache.Get(d.Id, me.ColorIndex % 7));
            t.Hits.Value = AttackInfo.Of(d);
        }

        Tip TileTip(Tile t)
        {
            if (t.UnitId == 0) return default;                 // a group shows its list instead
            var u = W.GetUnit(t.UnitId);
            return u == null ? default : new Tip { Title = u.Name, Attacks = AttackInfo.Of(u.Def), Text = Health(u) + "    " + RankText(u) + "\n" + Doing(u) + "\n\n<color=#93a0ab>Click: select only this unit. With Shift: take it out.</color>" };
        }

        string _rosterType; float _rosterUntil;

        void UpdateRoster(Player me)
        {
            if (!_roster.Show(_rosterType != null && _byType.TryGetValue(_rosterType, out var l) && l.Count > 0)) return;
            var units = _byType[_rosterType];
            var hits = AttackInfo.Of(units[0].Def);
            _rosterTitle.Set(units.Count + " " + units[0].Name + "   <color=#93a0ab>" + AttackInfo.Words(hits) + ". Click a unit to select it alone, with Shift to take it out.</color>");
            int n = 0;
            foreach (var u in units)
            {
                var r = _rows[n++];
                r.UnitId = u.Id;
                r.Picture.Pic(IconCache.Get(u.DefId, me.ColorIndex % 7));
                r.Bar.Value = u.HpRatio; r.Bar.Color = Ui.Health(u.HpRatio);
                r.Hp.Set(Health(u)); r.RankName.Set(RankText(u)); r.State.Set(Doing(u));
            }
            _rows.Trim(n);
        }

        static string Health(Entity e) => Mathf.CeilToInt(e.Hp) + " / " + Mathf.CeilToInt(e.MaxHp);
        static string RankText(Entity e) => e.Rank >= 2 ? "Elite" : e.Rank == 1 ? "Veteran" : "<color=#93a0ab>Rookie</color>";

        /// <summary>What a unit is busy with, in a few words.</summary>
        string Doing(Unit u)
        {
            if (u.Disabled) return "<color=#80a0ff>Stalled by EMP</color>";
            if (u.HackTimer > 0) return "<color=#d0a0ff>Hacked, " + Mathf.CeilToInt(u.HackTimer) + " s left</color>";
            if (u.IsAir && u.Def.Category == UnitCategory.Aircraft) return AirStatus(u);
            if (u.HState == HarvestState.Docking && u.UnloadTimer > 0) return "<color=#ffb43c>Waiting for a free ramp</color>";
            if (u.HState == HarvestState.Unloading) return "<color=#7ddc6b>Unloading</color>";
            if (u.HState == HarvestState.Harvesting) return "Gathering ore";
            if (u.ServiceStep == ServiceSystem.Inside) return "<color=#7ddc6b>On the repair pad</color>";
            if (u.DugIn) return "Dug in";
            switch (u.CurrentOrder.Type)
            {
                case OrderType.Attack: case OrderType.ForceFireGround: return "Attacking";
                case OrderType.AttackMove: return "Advancing";
                case OrderType.Patrol: return "Patrolling";
                case OrderType.Guard: return "Guarding";
                case OrderType.Capture: return "Capturing";
                case OrderType.RepairStructure: case OrderType.RepairBridge: return "Repairing";
                case OrderType.RepairAtDepot: return "Going to repairs";
                case OrderType.ReturnCargo: return "Bringing in ore";
                default: return u.Moving ? "Moving" : "Ready";
            }
        }

        string AirStatus(Unit u)
        {
            if (u.InHangar) return "<color=#7ddc6b>In the hangar for repairs</color>";
            if (u.CurrentOrder.Type == OrderType.AirPatrol) return u.AState == AirState.Docked ? "Getting ready, then back on patrol" : "Patrolling";
            if (W.GetBuilding(u.PadBuildingId) == null) return "<color=#ff8060>No airfield</color>";
            return u.AState == AirState.Docked ? "On the runway" : "Away from its airfield";
        }

        void UpdateSingle(Player me, Entity e)
        {
            var owner = W.GetPlayer(e.Owner);
            _singlePic.Pic(IconCache.Get(e.DefId, (owner?.ColorIndex ?? 7) % 7));
            _singleTitle.Set(_s.NameOf(e) + (owner == null || owner.Id == me.Id ? "" : "   <size=16><color=#93a0ab>" + owner.Name + "</color></size>"));
            float max = e is Building fake && _s.LooksAs(fake) != fake.Def ? _s.LooksAs(fake).Health : e.MaxHp;
            _singleBar.Value = e.HpRatio; _singleBar.Color = Ui.Health(e.HpRatio);
            _singleHp.Set(Mathf.CeilToInt(e.HpRatio * max) + " / " + Mathf.CeilToInt(max));
            var hits = Shown(e);
            _singleHits.parent.Show(hits != Attacks.None); _singleHits.Value = hits; _singleHitText.Set(AttackInfo.Words(hits));
            string info, about;
            if (e is Unit u)
            {
                info = "<color=#ffb43c>" + RankText(u) + "</color>    " + (u.Owner == me.Id || W.IsAlly(me.Id, u.Owner) ? Doing(u) : "");
                if (u.PathDef != null) info += "    <color=#8fb8e8>" + u.PathDef.Name + "</color>";
                if (u.Def.Ammo > 0) info += "    Ammo " + u.Ammo + "/" + u.Def.Ammo;
                if (u.Def.Has(UnitAbility.Harvester)) info += "    Load " + Mathf.RoundToInt(u.Cargo) + "/" + u.Def.HarvestCapacity;
                if (u.Def.TransportCapacity > 0) info += "    Passengers " + u.Passengers.Count + "/" + u.Def.TransportCapacity;
                if (u.Salvage > 0) info += "    Salvage " + u.Salvage + "/" + BattlefieldSystem.MaxSalvage;
                if (u.CopyTimer > 0 && W.IsAlly(me.Id, u.Owner)) info += "    <color=#70f0ff>Copy, gone in " + Mathf.CeilToInt(u.CopyTimer) + " s</color>";
                about = u.Def.Description;
            }
            else
            {
                var b = (Building)e; var looks = _s.LooksAs(b);
                info = (b.HackTimer > 0 ? "<color=#d0a0ff>Hacked, " + Mathf.CeilToInt(b.HackTimer) + " s left</color>    " : "") + (looks.Power != 0 ? "Power " + (looks.Power > 0 ? "+" : "") + looks.Power + "    " : "")
                    + (b.Operational ? "" : b.BuildUp < 1 ? "Under construction    " : b.Selling ? "Selling    " : "Offline    ") + (!b.Powered && b.Def.Power < 0 ? "<color=#ff8060>No power</color>" : "");
                about = looks.Description;
            }
            _singleInfo.Set((info.Length > 0 ? info + "\n" : "") + "<size=14><color=#93a0ab>" + about + "</color></size>");
        }

        void UpdateBuildingSide(Player me, Building b)
        {
            bool house = b != null && b.Def.GarrisonSlots > 0, mine = b != null && b.Owner == me.Id;
            if (!_buildingSide.Show(house || mine)) return;
            if (_repairThis.Show(mine && !house)) { _repairThis.Off = b.Hp >= b.MaxHp && !b.Repairing; _repairThis.On = b.Repairing; _repairThis.Label.Set(b.Repairing ? "Repairing" : "Repair"); }
            if (_sellThis.Show(mine && !house)) _sellThis.Label.Set("Sell for " + UIKit.Money(b.Def.Cost * 0.5f * b.HpRatio));
            if (_evacuate.Show(house && mine && b.FallTimer <= 0)) _evacuate.Label.Set("Leave the building (" + b.Garrison.Count + "/" + b.Def.GarrisonSlots + ")");
            if (_runway.Show(mine && b.Pads.Length > 0))
                for (int i = 0; i < 2; i++)
                {
                    if (!_pads[i].Show(i < b.Pads.Length)) continue;
                    var u = W.GetUnit(b.Pads[i]);
                    _pads[i].Off = u == null;
                    _pads[i].Label.Set(u == null ? "Free place" : u.Name + "\n<size=13><color=#93a0ab>" + (u.InHangar ? "repairs" : u.AState == AirState.Docked ? "on the runway" : "away") + "</color></size>");
                }
            bool rally = mine && (b.HasRally || b.Def.Role == BuildingRole.Barracks || b.Def.Role == BuildingRole.Factory || b.Def.Role == BuildingRole.Shipyard);
            _sideNote.Set(house ? (b.FallTimer > 0 ? "<color=#ff8060>About to fall. Everybody is out.</color>" : mine ? "" : "Room for " + b.Def.GarrisonSlots + " infantry. Select them and right-click it.")
                : b.Pads.Length > 0 ? "" : rally ? "Right-click the map to " + (b.HasRally ? "move" : "set") + " the rally point." : "");
        }

        // ------------------------------------------------------------------ abilities and promotions
        void UpdateAbilities(Player me)
        {
            var pc = _s.Controller;
            _drive.Show(W.Settings.DirectControl && _units.Exists(Commands.CanDrive));
            var ids = pc.AbilitiesOf(_units);
            for (int i = 0; i < ids.Count; i++)
            {
                var def = Catalog.Ability(ids[i]); var b = _abilityPool[i];
                float left = float.MaxValue; int ready = 0, have = 0; bool auto = false, dug = false;
                foreach (var u in _units)
                {
                    int k = AbilitySystem.IndexOf(u, def.Id);
                    if (k < 0) continue;
                    have++; auto |= u.AutoCast; dug |= u.DugIn && def.Effect == AbilityEffect.DigIn;
                    left = Mathf.Min(left, u.ActiveCooldowns[k]);
                    if (AbilitySystem.Ready(u, k)) ready++;
                }
                b.Id = def.Id; b.Auto = auto;
                b.On = pc.Mode == CursorMode.Ability && pc.AbilityId == def.Id;
                b.Off = false; b.Name.style.opacity = ready > 0 ? 1f : 0.5f;
                b.Name.Set(def.Name);
                b.State.Set((i < 4 ? Key(GameAction.Ability1 + i) + "    " : "") + (ready > 0 ? (dug ? "<color=#ffb43c>dug in</color>" : have > 1 ? ready + " ready" : "ready") : Mathf.CeilToInt(left) + " s") + (auto ? "    <color=#7ddc6b>auto</color>" : ""));
                if (b.Cooldown.Show(ready == 0)) b.Cooldown.Value = 1f - left / Mathf.Max(0.1f, def.Cooldown);
            }
            _abilityPool.Trim(ids.Count);
            Unit c = null;
            foreach (var u in _units) if (TrickSystem.CanTrain(u) && u.Owner == me.Id && (c == null || TrickSystem.TrainCost(u) < TrickSystem.TrainCost(c))) c = u;
            _train.BringToFront();
            if (!_train.Show(c != null)) return;
            _champion = c.Id; int cost = TrickSystem.TrainCost(c);
            _train.Off = me.Credits < cost;
            _train.Label.Set("Train   <color=" + (me.Credits < cost ? "#ff8060>" : "#ffb43c>") + UIKit.Money(cost) + "</color>\n<size=14><color=#93a0ab>" + c.Name + ": " + (c.Rank == 0 ? "veteran" : "elite") + "</color></size>");
        }

        UnitDef _promoType;

        /// <summary>Promoted units wait here for their path. The choice is made per unit type, and can be kept for the rest of the battle.</summary>
        void UpdatePromotion(Player me)
        {
            UnitDef type = null; int others = 0;
            _promoted.Clear();
            foreach (var u in _units) if (u.NeedsPath && u.Owner == me.Id) { type = u.Def; break; }
            foreach (var u in W.UnitsOf(me.Id))
            {
                if (!u.NeedsPath) continue;
                type ??= u.Def;
                if (u.Def == type) _promoted.Add(u.Id); else others++;
            }
            _promoType = type;
            if (!_promo.Show(type != null && _rosterType == null)) return;
            _promoTitle.Set("<color=#ffb43c><b>PROMOTED</b></color>   " + (_promoted.Count > 1 ? _promoted.Count + " x " : "") + type.Name + (others > 0 ? "   <color=#93a0ab>and " + others + " more waiting</color>" : ""));
            _promoAlways.On = _always;
            var paths = Catalog.PathsOf(type);
            for (int i = 0; i < 2; i++) { _paths[i].Title.Set(paths[i].Name); _paths[i].Text.Set(paths[i].Description); }
        }

        Tip PathTip(int i)
        {
            if (_promoType == null) return default;
            var p = Catalog.PathsOf(_promoType)[i]; var a = Catalog.Ability(p.Ability);
            return new Tip { Title = p.Name, Text = p.Description + (a != null ? "\n\n<b>" + a.Name + "</b>, with the next promotion:\n" + a.Description : "") };
        }
    }
}
