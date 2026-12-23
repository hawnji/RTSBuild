using System;
using System.Collections.Generic;

namespace RTS.Sim
{
    /// <summary>What changes about a bridge during a battle.</summary>
    [Serializable]
    public class BridgeState
    {
        public float Hp;            // while it is down: how far the rebuilding has got
        public bool Broken;
    }

    /// <summary>
    /// Bridges that can be shot down and rebuilt by engineers. Only fire that is aimed at the ground on a bridge, and support
    /// powers, harm one: a fight that happens to take place there does not. Campaign bridges never fall, the stories need them.
    /// </summary>
    public class BridgeSystem
    {
        public const float MaxHp = 1600f;
        const float WorkRate = 0.04f;           // share of the whole bridge an engineer builds in a second
        const float Reach = 1.8f;

        readonly World _w;
        readonly List<Int2>[] _cells;           // by bridge
        readonly int[] _at;                     // number of the bridge on each cell, 0 = none
        public List<BridgeState> States = new List<BridgeState>();

        public BridgeSystem(World w)
        {
            _w = w;
            var m = w.Map;
            _at = new int[m.Width * m.Height];
            var all = new List<List<Int2>>();
            for (int y = 0; y < m.Height; y++)
                for (int x = 0; x < m.Width; x++)
                {
                    if (m.Get(x, y) != Terrain.Bridge || _at[m.Index(x, y)] != 0) continue;
                    var l = new List<Int2> { new Int2(x, y) };
                    _at[m.Index(x, y)] = all.Count + 1;
                    for (int i = 0; i < l.Count; i++)
                        for (int d = 0; d < 4; d++)
                        {
                            int nx = l[i].X + (d == 0 ? 1 : d == 1 ? -1 : 0), ny = l[i].Y + (d == 2 ? 1 : d == 3 ? -1 : 0);
                            if (m.Get(nx, ny) != Terrain.Bridge || _at[m.Index(nx, ny)] != 0) continue;
                            _at[m.Index(nx, ny)] = all.Count + 1; l.Add(new Int2(nx, ny));
                        }
                    all.Add(l);
                    States.Add(new BridgeState { Hp = MaxHp });
                }
            _cells = all.ToArray();
        }

        public int Count => _cells.Length;
        public bool CanFall => _w.Mission == null;
        public IReadOnlyList<Int2> CellsOf(int number) => _cells[number - 1];
        public BridgeState StateOf(int number) => number > 0 && number <= States.Count ? States[number - 1] : null;
        /// <summary>Number of the bridge that stands or stood on a cell, or 0.</summary>
        public int At(int x, int y) => _w.Map.InBounds(x, y) ? _at[_w.Map.Index(x, y)] : 0;
        public int At(Vec2 p) => At((int)Math.Floor(p.X), (int)Math.Floor(p.Y));
        public bool BrokenAt(int x, int y) => StateOf(At(x, y))?.Broken ?? false;
        public bool BrokenAt(Vec2 p) => StateOf(At(p))?.Broken ?? false;
        public bool AnyBroken { get { foreach (var s in States) if (s.Broken) return true; return false; } }

        public Vec2 CenterOf(int number)
        {
            var sum = Vec2.Zero;
            foreach (var c in _cells[number - 1]) sum += c.Center;
            return sum / _cells[number - 1].Count;
        }

        // ------------------------------------------------------------------ Damage
        /// <summary>A shot aimed at the ground, or an area strike, comes down here.</summary>
        public void Hit(Vec2 pos, float radius, float damage, string warhead, int sourceId)
        {
            if (_cells.Length == 0 || !CanFall) return;
            int r = (int)Math.Ceiling(radius);
            int cx = (int)Math.Floor(pos.X), cy = (int)Math.Floor(pos.Y);
            for (int number = 1; number <= _cells.Length; number++)
            {
                if (States[number - 1].Broken) continue;
                float near = float.MaxValue;
                for (int y = cy - r; y <= cy + r; y++)
                    for (int x = cx - r; x <= cx + r; x++)
                        if (At(x, y) == number) near = Math.Min(near, x == cx && y == cy ? 0f : Vec2.Distance(new Vec2(x + 0.5f, y + 0.5f), pos));
                if (near > 0f && near > radius) continue;
                float fall = near <= 0f ? 1f : SMath.Clamp01(1f - near / (radius + 0.3f)) * 0.6f + 0.2f;
                Damage(number, damage * fall * Catalog.Warhead(warhead).Get(ArmorType.Building), sourceId);
            }
        }

        public void Damage(int number, float amount, int sourceId)
        {
            var s = StateOf(number);
            if (s == null || s.Broken || amount <= 0 || !CanFall) return;
            s.Hp -= amount;
            if (s.Hp <= 0) Break(number, sourceId);
        }

        void Break(int number, int sourceId)
        {
            var s = States[number - 1];
            s.Broken = true; s.Hp = 0;
            foreach (var c in _cells[number - 1]) _w.Map.Set(c.X, c.Y, Terrain.Water);
            _w.Pathfinder.Version++;
            _w.Emit(new SimEvent { Type = SimEventType.BridgeDestroyed, Player = -1, OtherId = number, Pos = CenterOf(number) });
            // Whoever is on it goes down with it.
            foreach (var u in new List<Unit>(_w.Units))
                if (!u.Dead && !u.IsAir && !u.IsInside && u.MoveClass != MoveClass.Naval && At(u.Pos) == number) _w.Kill(u, sourceId);
        }

        // ------------------------------------------------------------------ Repairs
        public bool NeedsWork(int number) { var s = StateOf(number); return s != null && s.Hp < MaxHp; }

        /// <summary>The nearest spot on a bank from which someone starting at this position can work on the bridge.</summary>
        public Int2? WorkSpot(int number, Vec2 from, MoveClass mc, int team)
        {
            var m = _w.Map;
            var start = Int2.Floor(from);
            if (!m.InBounds(start)) return null;
            var seen = new bool[m.Width * m.Height];
            var q = new Queue<Int2>();
            q.Enqueue(start); seen[m.Index(start.X, start.Y)] = true;
            while (q.Count > 0)
            {
                var c = q.Dequeue();
                if (At(c.X, c.Y) != number)
                    for (int d = 0; d < 4; d++)
                        if (At(c.X + (d == 0 ? 1 : d == 1 ? -1 : 0), c.Y + (d == 2 ? 1 : d == 3 ? -1 : 0)) == number) return c;
                for (int d = 0; d < 4; d++)
                {
                    int x = c.X + (d == 0 ? 1 : d == 1 ? -1 : 0), y = c.Y + (d == 2 ? 1 : d == 3 ? -1 : 0);
                    if (!m.InBounds(x, y) || seen[m.Index(x, y)] || !_w.Passable(x, y, mc, team)) continue;
                    seen[m.Index(x, y)] = true; q.Enqueue(new Int2(x, y));
                }
            }
            return null;
        }

        public bool InReach(int number, Vec2 p, out Vec2 nearest)
        {
            nearest = p; float best = float.MaxValue;
            foreach (var c in _cells[number - 1]) { float d = Vec2.Distance(c.Center, p); if (d < best) { best = d; nearest = c.Center; } }
            return best <= Reach;
        }

        /// <summary>One engineer works for one tick. True when the bridge is whole.</summary>
        public bool Work(int number, Unit u, Vec2 at)
        {
            var s = StateOf(number);
            if (s == null || s.Hp >= MaxHp) return true;
            s.Hp = Math.Min(MaxHp, s.Hp + MaxHp * WorkRate * World.Dt);
            if ((_w.Tick + u.Id) % 6 == 0) _w.Emit(new SimEvent { Type = SimEventType.Repairing, Player = u.Owner, Pos = at });
            if (s.Hp < MaxHp) return false;
            if (s.Broken)
            {
                s.Broken = false;
                foreach (var c in _cells[number - 1]) _w.Map.Set(c.X, c.Y, Terrain.Bridge);
                _w.Pathfinder.Version++;
                _w.Emit(new SimEvent { Type = SimEventType.BridgeRebuilt, Player = -1, OtherId = number, Pos = CenterOf(number) });
            }
            return true;
        }

        /// <summary>Puts back what a save says about the bridges. The cells themselves come with the map.</summary>
        public void Restore(List<BridgeState> saved)
        {
            if (saved != null && saved.Count == States.Count) States = saved;
        }
    }
}
