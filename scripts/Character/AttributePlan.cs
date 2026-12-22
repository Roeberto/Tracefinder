using System;
using System.Collections.Generic;
using System.Linq;

namespace Tracefinder.Character
{
    // Przyrosty cech na poziomie 1: rodowód, tło, cecha kluczowa klasy i cztery dowolne. Każdy to +2 od wartości 10,
    // a w jednej grupie ta sama cecha może wystąpić tylko raz.
    public class AttributePlan
    {
        public const int FreeCount = 4;

        // Zamiast przyrostów i skazy rodowodu dwa dowolne przyrosty
        public bool AlternateAncestry { get; set; }
        public List<AbilityScore> Ancestry { get; set; } = new(); // tylko dowolne przyrosty rodowodu
        public List<AbilityScore> Background { get; set; } = new(); // pierwszy z listy tła, drugi dowolny
        public List<AbilityScore> Free { get; set; } = new();

        public AttributePlan Copy()
        {
            return new AttributePlan { AlternateAncestry = AlternateAncestry, Ancestry = Ancestry.ToList(), Background = Background.ToList(), Free = Free.ToList() };
        }

        public int AncestryChoices(Ancestry ancestry)
        {
            return ancestry == null ? 0 : AlternateAncestry ? 2 : ancestry.FreeBoosts;
        }

        public static int BackgroundChoices(Background background)
        {
            return background == null ? 0 : background.BoostNames.Count + background.FreeBoosts;
        }

        public bool IsComplete(CharacterCore core)
        {
            return Ancestry.Count == AncestryChoices(core.Ancestry) && Background.Count == BackgroundChoices(core.Background) && Free.Count == FreeCount;
        }

        public bool CanAddAncestry(CharacterCore core, AbilityScore ability)
        {
            if (Ancestry.Count >= AncestryChoices(core.Ancestry) || Ancestry.Contains(ability))
                return false;
            return AlternateAncestry || !core.Ancestry.Boosts.Contains(ability);
        }

        // Tło: przynajmniej jeden przyrost musi być z jego listy
        public bool CanAddBackground(CharacterCore core, AbilityScore ability)
        {
            int limit = BackgroundChoices(core.Background);
            if (Background.Count >= limit || Background.Contains(ability))
                return false;
            List<List<string>> lists = core.Background.BoostNames;
            if (lists.Count == 0 || Background.Count < limit - 1)
                return true;
            return lists.All(l => l.Select(Abilities.Parse).Any(a => a == ability || Background.Contains(a)));
        }

        public bool CanAddFree(AbilityScore ability)
        {
            return Free.Count < FreeCount && !Free.Contains(ability);
        }

        // Zmiana rodowodu albo tła unieważnia ich przyrosty
        public void DropInvalid(CharacterCore core)
        {
            List<AbilityScore> ancestry = Ancestry, background = Background;
            Ancestry = new List<AbilityScore>();
            Background = new List<AbilityScore>();
            foreach (AbilityScore ability in ancestry.Where(a => CanAddAncestry(core, a)))
                Ancestry.Add(ability);
            foreach (AbilityScore ability in background.Where(a => CanAddBackground(core, a)))
                Background.Add(ability);
        }

        public int Score(CharacterCore core, AbilityScore ability)
        {
            int score = 10;
            if (core.Ancestry != null && !AlternateAncestry)
            {
                if (core.Ancestry.Boosts.Contains(ability))
                    score += 2;
                if (core.Ancestry.Flaw == ability)
                    score -= 2;
            }
            if (Ancestry.Contains(ability))
                score += 2;
            if (Background.Contains(ability))
                score += 2;
            if (core.SelectedKeyAbility == ability)
                score += 2;
            if (Free.Contains(ability))
                score += 2;
            return score;
        }

        public void Apply(CharacterCore core)
        {
            foreach (AbilityScore ability in Enum.GetValues<AbilityScore>())
                core.SetScore(ability, Score(core, ability));
        }
    }
}
