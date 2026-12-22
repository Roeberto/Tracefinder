using System.Collections.Generic;
using System.Linq;
using Tracefinder.Character;
using Tracefinder.Gameplay;
using Tracefinder.Items;

namespace Tracefinder.UI
{
    public static class UiText
    {
        // Karta potwora do podpowiedzi: poziom, cechy i to, czego można się po nim spodziewać
        public static string MonsterInfo(Statblock monster)
        {
            List<string> lines = [$"Poziom {monster.Level}{(monster.Traits.Count > 0 ? $", {string.Join(", ", monster.Traits)}" : "")}"];
            lines.Add("Ataki: " + string.Join(", ", monster.Strikes.Select(s => s.Name)));
            List<string> abilities = monster.Bursts.Select(b => b.Effect.Name).Concat(monster.Auras.Select(a => $"{a.Name} ({a.Feet} stóp)")).Concat(monster.Spells.Select(s => s.Spell.Name).Distinct()).ToList();
            if (monster.HasReactiveStrike)
                abilities.Add("Reactive Strike");
            if (monster.Frenzy.Count > 0)
                abilities.Add("Draconic Frenzy");
            if (monster.Ferocity)
                abilities.Add("Ferocity");
            if (monster.Constrict.Formula != null)
                abilities.Add("Constrict");
            if (monster.Regeneration > 0)
                abilities.Add($"regeneracja {monster.Regeneration}{(monster.RegenerationStoppedBy.Count > 0 ? $" (przerywa: {string.Join(", ", monster.RegenerationStoppedBy)})" : "")}");
            if (abilities.Count > 0)
                lines.Add("Zdolności: " + string.Join(", ", abilities));
            if (monster.Weaknesses?.Count > 0)
                lines.Add("Słabości: " + string.Join(", ", monster.Weaknesses.Select(w => $"{w.Key} {w.Value}")));
            if (monster.Resistances.Count > 0)
                lines.Add("Odporności: " + string.Join(", ", monster.Resistances.Select(r => $"{r.Type} {r.Value}")));
            if (monster.Immunities.Count > 0)
                lines.Add("Niewrażliwość: " + string.Join(", ", monster.Immunities.Distinct()));
            return string.Join("\n", lines) + "\n";
        }

                public static string Money(int silver)
        {
            int gold = silver / Items.ShopCatalog.SilverPerGold;
            int rest = silver % Items.ShopCatalog.SilverPerGold;
            return rest == 0 ? $"{gold} gp" : gold == 0 ? $"{rest} sp" : $"{gold} gp {rest} sp";
        }

        public static string Signed(int value)
        {
            return value >= 0 ? $"+{value}" : value.ToString();
        }

        public static string RankLetter(ProficiencyRank rank)
        {
            return rank.ToString().Substring(0, 1);
        }

        public static string AbilityShort(AbilityScore ability)
        {
            return ability.ToString().Substring(0, 3).ToUpperInvariant();
        }

        public static string AbilityName(AbilityScore ability)
        {
            switch (ability)
            {
                case AbilityScore.Strength:
                    return "SIŁA";
                case AbilityScore.Dexterity:
                    return "ZRĘCZNOŚĆ";
                case AbilityScore.Constitution:
                    return "KONDYCJA";
                case AbilityScore.Intelligence:
                    return "INTELIGENCJA";
                case AbilityScore.Wisdom:
                    return "MĄDROŚĆ";
                default:
                    return "CHARYZMA";
            }
        }

        public static string SkillName(SkillName skill)
        {
            switch (skill)
            {
                case Character.SkillName.Acrobatics:
                    return "Akrobatyka";
                case Character.SkillName.Arcana:
                    return "Arkana";
                case Character.SkillName.Athletics:
                    return "Atletyka";
                case Character.SkillName.Crafting:
                    return "Rzemiosło";
                case Character.SkillName.Deception:
                    return "Oszustwo";
                case Character.SkillName.Diplomacy:
                    return "Dyplomacja";
                case Character.SkillName.Intimidation:
                    return "Zastraszanie";
                case Character.SkillName.Medicine:
                    return "Medycyna";
                case Character.SkillName.Nature:
                    return "Natura";
                case Character.SkillName.Occultism:
                    return "Okultyzm";
                case Character.SkillName.Performance:
                    return "Występy";
                case Character.SkillName.Religion:
                    return "Religia";
                case Character.SkillName.Society:
                    return "Społeczeństwo";
                case Character.SkillName.Stealth:
                    return "Skradanie";
                case Character.SkillName.Survival:
                    return "Przetrwanie";
                default:
                    return "Złodziejstwo";
            }
        }

        public static string DamageText(Equipment.Weapon weapon, int bonus, int strikingDice = 0)
        {
            string dice = $"{weapon.DiceNumber + strikingDice}{weapon.DamageDice.ToString().ToLowerInvariant()}";
            return bonus == 0 ? dice : dice + Signed(bonus);
        }

        public static string TraitName(WeaponTrait trait)
        {
            switch (trait)
            {
                case DeadlyTrait deadly:
                    return $"Deadly {Die(deadly.Die)}";
                case FatalTrait fatal:
                    return $"Fatal {Die(fatal.Die)}";
                case TwoHandTrait twoHand:
                    return $"Two-Hand {Die(twoHand.Die)}";
                case JoustingTrait jousting:
                    return $"Jousting {Die(jousting.Die)}";
                case AncestralTrait own:
                    return char.ToUpperInvariant(own.Name[0]) + own.Name[1..];
                case VersatileTrait versatile:
                    return $"Versatile {versatile.Damage.ToString().Substring(0, 1)}";
                case VolleyTrait volley:
                    return $"Volley {volley.Range} ft";
                case ThrownTrait thrown:
                    return thrown.Range.HasValue ? $"Thrown {thrown.Range} ft" : "Thrown";
                default:
                    return trait.GetType().Name.Replace("Trait", "");
            }
        }

        private static string Die(Dice.DiceSize die)
        {
            return die.ToString().ToLowerInvariant();
        }

        public static string TraitList(Equipment.Weapon weapon)
        {
            return string.Join(", ", weapon.TraitList.ConvertAll(TraitName));
        }

        public static string Pips(int filled, int total)
        {
            return new string('●', filled) + new string('○', total - filled);
        }
    }
}
