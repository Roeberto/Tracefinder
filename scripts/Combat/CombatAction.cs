using System;
using System.Collections.Generic;
using Tracefinder.Character;

namespace Tracefinder.Combat
{
    public enum ActionTarget
    {
        None,
        Enemy,
        Ally,
        // Sojusznik obok, także nieprzytomny, albo sam działający
        Patient,
        Cell
    }

    public enum ActionGroup
    {
        Basic,
        Skill,
        Class,
        Stance,
        Item,
        Monster
    }

    // Jakiej broni wymaga Strike wchodzący w skład akcji
    public enum StrikeNeed
    {
        None,
        Any,
        Melee,
        Ranged,
        Unarmed,
        TwoHanded,
        FreeHand,
        OneHanded,
        Precise,
        TwoWeapons,
        Parry,
        Stance
    }

    public sealed class ActionContext
    {
        public Encounter Encounter { get; init; }
        public Combatant Unit { get; init; }
        public PlayerCombatant Player => Unit as PlayerCombatant;
        public Combatant Target { get; init; }
        public GridPos Point { get; init; }
        public StrikeOption Strike { get; init; }
    }

    // Akcja z listy w walce. Koszt, cechy i warunki są wspólne, a skutek opisuje Run.
    public sealed class CombatAction
    {
        public string Name { get; init; } = "";
        public ActionGroup Group { get; init; }
        public int Cost { get; init; } = 1;
        public string Summary { get; init; } = "";
        public ActionTarget Target { get; init; }
        public int RangeFeet { get; init; }
        public StrikeNeed Need { get; init; }
        // Cecha klasy albo feat, który daje akcję; null oznacza akcję dostępną każdemu
        public string Requires
        {
            get;
            init
            {
                field = value;
                Sources = value?.Split('|');
            }
        }
        // Requires rozdzielone na nazwy: wystarczy jedna z nich
        public string[] Sources { get; private init; }
        // Akcja z przedmiotu: widoczna tylko dla tego, kto go ma
        public Func<Combatant, bool> Available { get; init; }
        public bool Flourish { get; init; }
        public bool Press { get; init; }
        public bool Finisher { get; init; }
        public bool RageOnly { get; init; }
        public bool OnPrey { get; init; }
        public bool Concentrate { get; init; }
        public bool Manipulate { get; init; }
        public bool OncePerTurn { get; init; }
        public bool Shapes { get; init; } // spellshape
        // Dodatkowy warunek: null, gdy wszystko w porządku. Cel może być jeszcze nieznany.
        public Func<ActionContext, string> Refusal { get; init; }
        public Func<ActionContext, IEnumerable<GridPos>> Cells { get; init; }
        public Func<ActionContext, ActionResult> Run { get; init; }

        // Widoczna tylko, gdy drużyna wie o jakimś zagrożeniu na mapie
        public bool OnHazard { get; init; }
        // Zdolność potwora sama pobiera akcje i pilnuje reakcji
        public bool PaysItself { get; init; }
        // Zaklęcie albo zionięcie potwora, do opisu
        public Spell Spell { get; init; }
        public int SpellRank { get; init; }
        // Pola objęte działaniem, gdy celem jest wskazane pole
        public Func<Encounter, GridPos, IEnumerable<GridPos>> Preview { get; init; }

        public string CostText => Cost == 0 ? "darmowa" : Cost == 1 ? "1 akcja" : $"{Cost} akcje";
    }
}
