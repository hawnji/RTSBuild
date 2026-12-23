using System.Collections.Generic;
using RTS.Sim;
using UnityEngine;
using UnityEngine.UIElements;

namespace RTS.Client
{
    /// <summary>The sidebar: minimap, production tabs, the pictures of what can be built, repair, sell and the menu.</summary>
    public partial class Hud
    {
        static readonly string[] TabNames = { "Structures", "Defenses", "Infantry", "Vehicles", "Aircraft", "Ships", "Research" };
        static readonly string[] TabIcons = { "build", "defense", "infantry", "vehicle", "aircraft", "ship", "research" };

        class Card : UiButton
        {
            public string Id; public bool Locked;
            public VisualElement Picture, Lock, Cover;
            public Label Name, Cost, State, Count;
            public HitIcons Hits;
            public float Done = -1f; public Color Shade;

            public Card()
            {
                RemoveFromClassList("btn"); AddToClassList("card");
                Silent = true;
                Picture = Ui.Box(this, "card-pic pic");
                Cover = Ui.Box(this, "card-wipe");
                Cover.generateVisualContent += c => { if (Done >= 0f) Ui.Wipe(c, new Rect(0, 0, Cover.contentRect.width, Cover.contentRect.height), Done, Shade); };
                Lock = Ui.Icon(this, "lock", "card-lock");
                Hits = Ui.Add(this, new HitIcons(), "");
                Cost = Ui.Text(this, "card-cost semi one"); Name = Ui.Text(this, "card-name semi");
                State = Ui.Text(this, "card-state bold"); Count = Ui.Text(this, "card-count bold");
            }

            /// <summary>Darkens the part that is not done yet. Below zero it covers nothing.</summary>
            public void Progress(float f, Color shade)
            {
                f = f < 0 ? -1f : Mathf.Round(f * 200f) / 200f;
                if (f == Done && shade == Shade) return;
                Done = f; Shade = shade; Cover.MarkDirtyRepaint();
            }
        }

        ProductionQueueType _tab = ProductionQueueType.Structures;
        bool _tabChosen;
        VisualElement _side;
        MapView _map;
        readonly UiButton[] _tabs = new UiButton[7];
        readonly VisualElement[] _dots = new VisualElement[7];
        Label _tabTitle, _tabInfo, _empty;
        ScrollView _grid; Pool<Card> _cards;
        UiButton _repair, _sell;

        void BuildSidebar()
        {
            _side = Ui.Box(_command, "side panel", true);
            _map = Ui.Add(_side, new MapView(_s.Minimap), "");
            var tabs = Ui.Box(_side, "tabs");
            for (int i = 0; i < 7; i++)
            {
                int q = i;
                _tabs[i] = Ui.Button(tabs, "tab", () => { _tab = (ProductionQueueType)q; _grid.scrollOffset = Vector2.zero; }, null, TabIcons[i]);
                _tabs[i].WithTip(() => new Tip { Title = TabNames[q], Text = q == (int)ProductionQueueType.Aircraft && W.Service.Capacity(Me.Id) > 0 ? W.Service.AircraftOf(Me.Id) + " of " + W.Service.Capacity(Me.Id) + " places on your airfields are taken." : "" });
                _dots[i] = Ui.Box(_tabs[i], "tab-dot");
            }
            var head = Ui.Box(_side, "head");
            _tabTitle = Ui.Text(head, "head-title bold one"); _tabInfo = Ui.Text(head, "dim one");
            _grid = Ui.Scroll(_side, "grid");
            _empty = Ui.Text(_grid, "empty dim", "Nothing to build here yet.");
            var inner = Ui.Box(_grid, "grid-in");
            _cards = new Pool<Card>(_ =>
            {
                var c = Ui.Add(inner, new Card(), "");
                c.Left = () => { if (c.Locked) AudioManager.Play2D("denied", AudioBus.Ui, 0.5f); else LeftClickItem(c.Id); };
                c.Right = () => { if (!c.Locked) RightClickItem(c.Id); };
                c.WithTip(() => CardTip(c));
                return c;
            });
            var tools = Ui.Box(_side, "tools");
            _repair = Ui.Button(tools, "semi", () => Toggle(CursorMode.Repair), "Repair", "repair");
            _repair.WithTip(() => new Tip { Title = "Repair (" + Key(GameAction.RepairMode) + ")", Text = "Then click one of your structures. Repairs cost credits." });
            _sell = Ui.Button(tools, "semi", () => Toggle(CursorMode.Sell), "Sell", "coins");
            _sell.WithTip(() => new Tip { Title = "Sell (" + Key(GameAction.SellMode) + ")", Text = "Then click one of your structures. You get half of its price back." });
            Ui.Button(tools, "semi", GoToBase, "Base", "base").WithTip(() => new Tip { Title = "Go to base (" + Key(GameAction.GoToBase) + ")", Text = "Moves the camera to your base." });
            Ui.Button(tools, "semi", () => OnMenu?.Invoke(), "Menu", "menu");
        }

        void Toggle(CursorMode m) { var pc = _s.Controller; pc.Mode = pc.Mode == m ? CursorMode.Normal : m; }
        void GoToBase() { foreach (var b in W.BuildingsOf(Me.Id)) { _s.Cam.LookAt(b.Center); break; } }

        readonly List<string>[] _open = new List<string>[7], _closed = new List<string>[7];
        float _listsAt = -1f;

        /// <summary>What can be built in every tab, and what cannot be built yet. Counted a few times a second.</summary>
        void ListItems(Player me)
        {
            if (Time.unscaledTime < _listsAt) return;
            _listsAt = Time.unscaledTime + 0.15f;
            for (int q = 0; q < 7; q++) { (_open[q] ??= new List<string>()).Clear(); (_closed[q] ??= new List<string>()).Clear(); }
            var f = Catalog.Faction(me.Faction);
            if (f == null) return;
            var prod = W.Production;
            bool Queued(int q, string id) { if (me.Ready[q] == id) return true; foreach (var it in me.Queues[q]) if (it.DefId == id) return true; return false; }
            foreach (var id in f.Techs)
            {
                var t = Catalog.Tech(id); const int q = (int)ProductionQueueType.Research;
                if (t == null) continue;
                if (prod.CanResearch(me, t) || Queued(q, id)) _open[q].Add(id);
                else if (!me.HasTech(id) && t.Tier <= me.MaxTechTier) _closed[q].Add(id);
            }
            bool water = prod.MapHasWater();
            foreach (var id in f.Buildings)
            {
                var b = Catalog.Building(id);
                if (b == null || b.Queue != ProductionQueueType.Structures && b.Queue != ProductionQueueType.Defenses) continue;
                if (prod.CanBuildStructure(me, b) || Queued((int)b.Queue, id)) _open[(int)b.Queue].Add(id);
                else if (b.Buildable && b.Tier <= me.MaxTechTier && (!b.OnWater || water) && (W.Settings.Superweapons || b.Role != BuildingRole.Superweapon && b.Role != BuildingRole.SpecialPower)) _closed[(int)b.Queue].Add(id);
            }
            foreach (var id in f.Units)
            {
                var u = Catalog.Unit(id);
                if (u == null) continue;
                int q = (int)Catalog.QueueFor(u);
                if ((prod.CanBuildUnit(me, u) || Queued(q, id)) && HasProducer(me, u)) _open[q].Add(id);
                else if (u.Tier <= me.MaxTechTier && (W.Settings.Heroes || !u.Has(UnitAbility.Hero)) && (u.Category != UnitCategory.Naval || water)) _closed[q].Add(id);
            }
            if (_tabChosen) return;
            _tabChosen = true;
            for (int q = 0; q < 7; q++) if (_open[q].Count > 0) { _tab = (ProductionQueueType)q; break; }
        }

        bool HasProducer(Player me, UnitDef u)
        {
            foreach (var r in ProductionSystem.Family(u.ProducedAt)) if (W.HasRole(me.Id, r, false)) return true;
            return false;
        }

        /// <summary>What is missing before something can be built, in words.</summary>
        string Missing(Player me, string id)
        {
            var f = Catalog.Faction(me.Faction); var prod = W.Production;
            var u = Catalog.Unit(id); var b = u == null ? Catalog.Building(id) : null; var t = u == null && b == null ? Catalog.Tech(id) : null;
            var need = new List<string>();
            void Role(BuildingRole r)
            {
                if (prod.HasPrereqs(me.Id, new List<BuildingRole> { r })) return;
                string name = null;
                foreach (var x in f.Buildings) if (Catalog.Building(x) is BuildingDef bd && bd.Role == r) { name = bd.Name; break; }
                if (name != null && !need.Contains(name)) need.Add(name);
            }
            if (b != null) Role(BuildingRole.ConstructionYard);
            if (u != null) Role(u.ProducedAt);
            foreach (var r in u?.Prerequisites ?? b?.Prerequisites ?? t?.Prerequisites ?? new List<BuildingRole>()) Role(r);
            foreach (var x in u?.RequiredTech ?? b?.RequiredTech ?? t?.RequiredTech ?? new List<string>()) if (!me.HasTech(x)) need.Add(Catalog.Tech(x)?.Name ?? x);
            if (u != null && u.Deposit != DepositKind.None && !prod.HasDeposit(me.Id, u.Deposit)) need.Add("a " + u.Deposit + " deposit");
            if (need.Count > 0) return "Needs: " + string.Join(", ", need);
            return u != null && u.Has(UnitAbility.Hero) ? "There can only be one, and it is already here." : "Not available now.";
        }

        void UpdateSidebar(Player me, bool input)
        {
            _map.Update(input);
            ListItems(me);
            for (int q = 0; q < 7; q++)
            {
                bool busy = me.Queues[q].Count > 0, ready = me.Ready[q] != null;
                _tabs[q].On = q == (int)_tab;
                _tabs[q].Off = !busy && !ready && _open[q].Count + _closed[q].Count == 0;
                _tabs[q].Icon.style.opacity = _open[q].Count > 0 || busy || ready ? 1f : 0.45f;
                if (_dots[q].Show(busy || ready)) _dots[q].Is("ready", ready);
            }
            var queue = me.Queues[(int)_tab];
            _tabTitle.Set(TabNames[(int)_tab]);
            int room = W.Service.Capacity(me.Id);
            _tabInfo.Set(queue.Count > 0 && queue[0].OnHold ? "<color=#ffb43c>On hold, right-click to cancel</color>"
                : _tab == ProductionQueueType.Aircraft && room > 0 ? W.Service.AircraftOf(me.Id) + " of " + room + " runway places"
                : queue.Count > 1 || queue.Count == 1 && queue[0].Count > 1 ? "more in line" : "");
            _repair.On = _s.Controller.Mode == CursorMode.Repair; _sell.On = _s.Controller.Mode == CursorMode.Sell;

            int n = 0;
            foreach (var id in _open[(int)_tab]) UpdateCard(_cards[n++], id, me, false);
            foreach (var id in _closed[(int)_tab]) UpdateCard(_cards[n++], id, me, true);
            _cards.Trim(n);
            _empty.Show(n == 0);
        }

        void UpdateCard(Card c, string id, Player me, bool locked)
        {
            bool tech = _tab == ProductionQueueType.Research;
            var ud = tech ? null : Catalog.Unit(id);
            if (c.Id != id)
            {
                c.Id = id;
                c.Name.Set(ud?.Name ?? (tech ? Catalog.Tech(id)?.Name : Catalog.Building(id)?.Name) ?? id);
                c.Hits.Value = tech ? Attacks.None : ud != null ? AttackInfo.Of(ud) : AttackInfo.Of(Catalog.Building(id));
            }
            c.Locked = locked; c.Is("locked", locked); c.Lock.Show(locked);
            c.Picture.Pic(IconCache.Get(id, me.ColorIndex % 7));
            int cost = W.Production.CostOf(me, id, tech);
            c.Cost.Set(cost.ToString("N0"));

            var q = me.Queues[(int)_tab];
            int count = 0; ProductionItem active = null;
            foreach (var it in q) if (it.DefId == id) { count += it.Count; active ??= it; }
            bool first = q.Count > 0 && q[0].DefId == id, ready = me.Ready[(int)_tab] == id;
            c.Is("active", first && !ready); c.Is("done", ready);
            c.Is("poor", !locked && count == 0 && !ready && (me.Credits < cost || NoRunway(me, ud)));
            if (ready) { c.Progress(-1f, Color.clear); c.State.Set("Ready"); c.State.style.opacity = 0.7f + 0.3f * Mathf.Sin(Time.unscaledTime * 6f); }
            else if (first && active != null)
            {
                float p = Mathf.Clamp01(active.Progress);
                c.Progress(p, new Color(0.03f, 0.045f, 0.055f, 0.74f));
                c.State.Set(active.OnHold ? "Hold" : Mathf.FloorToInt(p * 100f) + "%"); c.State.style.opacity = 1f;
            }
            else { c.Progress(count > 0 ? 0f : -1f, new Color(0.03f, 0.045f, 0.055f, 0.4f)); c.State.Set(""); }
            if (c.Count.Show(count > 1 || count == 1 && !first)) c.Count.Set(count.ToString());
        }

        Tip CardTip(Card c)
        {
            var me = Me; string id = c.Id;
            if (me == null || id == null) return default;
            var ud = Catalog.Unit(id); var bd = ud == null ? Catalog.Building(id) : null; var td = ud == null && bd == null ? Catalog.Tech(id) : null;
            string text = ud?.Description ?? bd?.Description ?? td?.Description ?? "";
            if (ud != null) text += "\n\nHealth " + ud.Health + "    Speed " + ud.Speed.ToString("0.0") + "    Armor " + ud.Armor;
            if (bd != null) text += "\n\nPower " + (bd.Power >= 0 ? "+" : "") + bd.Power + "    Size " + bd.Width + " x " + bd.Height;
            float time = ud?.BuildTime ?? bd?.BuildTime ?? td?.ResearchTime ?? 0;
            text += "\n<color=#ffb43c>" + UIKit.Money(W.Production.CostOf(me, id, td != null)) + "</color>    " + time.ToString("0") + " s";
            if (c.Locked) text += "\n\n<color=#ff9a7a>" + Missing(me, id) + "</color>";
            else
            {
                if (NoRunway(me, ud)) text += "\n\n<color=#ffb43c>No free place on a runway. Every airfield holds two aircraft.</color>";
                text += "\n\n<color=#93a0ab>Left click: build" + (ud != null ? " (with Shift: five)" : "") + ". Right click: hold or cancel.</color>";
            }
            return new Tip { Title = ud?.Name ?? bd?.Name ?? td?.Name ?? id, Text = text, Attacks = ud != null ? AttackInfo.Of(ud) : AttackInfo.Of(bd) };
        }

        bool NoRunway(Player me, UnitDef u) => u != null && u.Category == UnitCategory.Aircraft && W.Service.FreeSlots(me) <= 0;

        void LeftClickItem(string id)
        {
            var me = Me; bool tech = _tab == ProductionQueueType.Research;
            if (me.Ready[(int)_tab] == id) { _s.Controller.BeginPlacement(_tab); AudioManager.Play2D("click", AudioBus.Ui); return; }
            var q = me.Queues[(int)_tab];
            if (q.Count > 0 && q[0].DefId == id && q[0].OnHold) { W.Orders.Hold(me.Id, _tab); AudioManager.Play2D("click", AudioBus.Ui); return; }
            bool structure = _tab == ProductionQueueType.Structures || _tab == ProductionQueueType.Defenses;
            if (structure && (q.Count > 0 || me.Ready[(int)_tab] != null)) { AudioManager.Play2D("denied", AudioBus.Ui); _s.Notify("Construction already in progress.", new Color(1f, 0.8f, 0.4f), 2f); return; }
            if (NoRunway(me, Catalog.Unit(id))) { AudioManager.Play2D("denied", AudioBus.Ui); _s.Notify("No free place on a runway. Build another airfield for two more aircraft.", new Color(1f, 0.8f, 0.4f), 3f); return; }
            int n = InputState.Shift && !structure && !tech ? 5 : 1;
            bool ok = false;
            for (int i = 0; i < n; i++) ok |= W.Orders.Enqueue(me.Id, id, tech);
            AudioManager.Play2D(ok ? "build_start" : "denied", AudioBus.Ui, 0.7f);
        }

        void RightClickItem(string id)
        {
            var me = Me; var q = me.Queues[(int)_tab];
            bool first = q.Count > 0 && q[0].DefId == id;
            if (me.Ready[(int)_tab] != id && first && !q[0].OnHold && q[0].Count <= 1) W.Orders.Hold(me.Id, _tab);
            else W.Orders.Cancel(me.Id, _tab, id);
            AudioManager.Play2D("click", AudioBus.Ui, 0.6f);
        }
    }
}
