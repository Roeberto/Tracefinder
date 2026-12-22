using Tracefinder.Character;

namespace Tracefinder.Combat
{
    // Zwierzęcy towarzysz na polu walki. Działa tylko na rozkaz właściciela, a od etapu dojrzałego także raz sam.
    public sealed class CompanionCombatant : MonsterCombatant
    {
        public AnimalCompanion Companion { get; }
        public PlayerCombatant Owner { get; }
        // Rozkaz wydany w tej turze właściciela; własna akcja już wtedy nie przysługuje
        public bool WasCommanded { get; set; }

        public CompanionCombatant(AnimalCompanion companion, PlayerCombatant owner, GridPos position)
            : base(companion.ToStatblock(owner.ClassDc), position, companion.Type.Name, owner.Side)
        {
            Companion = companion;
            Owner = owner;
            SummonedBy = owner;
        }

        // Zwierzę łowcy korzysta z jego Hunt Prey i Hunter's Edge, a z Masterful Companion także z ulepszenia
        public override bool Knows(string option)
        {
            if (!Owner.Knows("Animal Companion (Ranger)"))
                return false;
            return option is "Flurry" or "Precision" or "Outwit" ? Owner.Knows(option)
                : option.StartsWith("Masterful Hunter (") && Owner.Knows("Masterful Companion") && Owner.Knows(option);
        }
    }
}
