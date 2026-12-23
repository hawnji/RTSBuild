using System;
using System.Collections.Generic;
using RTS.Sim;
using UnityEngine.UIElements;

namespace RTS.Client
{
    /// <summary>What a unit or a defense can shoot at.</summary>
    [Flags]
    public enum Attacks { None = 0, Ground = 1, Air = 2, Ships = 4 }

    public static class AttackInfo
    {
        static Attacks Of(List<string> weapons)
        {
            var a = Attacks.None;
            foreach (var id in weapons) if (Catalog.Weapon(id) is WeaponDef w) a |= Of(w.Targets);
            return a;
        }

        static Attacks Of(TargetLayer t) =>
            ((t & (TargetLayer.Ground | TargetLayer.Structure)) != 0 ? Attacks.Ground : 0) | ((t & TargetLayer.Air) != 0 ? Attacks.Air : 0) | ((t & TargetLayer.Naval) != 0 ? Attacks.Ships : 0);

        public static Attacks Of(UnitDef u) => u == null ? Attacks.None : Of(u.Weapons);
        public static Attacks Of(BuildingDef b) => b == null ? Attacks.None : Of(b.Weapons);

        /// <summary>In words, for example "Attacks ground and air". Units that hit ground targets hit ships as well, unless it says otherwise.</summary>
        public static string Words(Attacks a)
        {
            bool g = (a & Attacks.Ground) != 0, air = (a & Attacks.Air) != 0, sea = (a & Attacks.Ships) != 0;
            if (g) return air ? "Attacks ground and air" : "Attacks ground only";
            if (sea) return air ? "Attacks ships and air" : "Attacks ships only";
            return air ? "Attacks air only" : "Does not attack";
        }
    }

    /// <summary>
    /// A tank for ground targets and a jet for aircraft: bright when the unit can hit them, dark when it cannot. Units that
    /// only sink ships have a ship in place of the tank, and unarmed ones show nothing.
    /// </summary>
    public class HitIcons : VisualElement
    {
        readonly VisualElement _ground, _air;
        Attacks? _shown;

        public HitIcons()
        {
            pickingMode = PickingMode.Ignore;
            AddToClassList("hits");
            _ground = Ui.Box(this, "hit"); _air = Ui.Box(this, "hit");
            _air.style.backgroundImage = Ui.IconTexture("aircraft");
        }

        public Attacks Value
        {
            set
            {
                if (_shown == value) return;
                _shown = value;
                this.Show(value != Attacks.None);
                bool ground = (value & Attacks.Ground) != 0, ships = !ground && (value & Attacks.Ships) != 0;
                _ground.style.backgroundImage = Ui.IconTexture(ships ? "ship" : "vehicle");
                _ground.Is("can", ground || ships);
                _air.Is("can", (value & Attacks.Air) != 0);
            }
        }
    }
}
