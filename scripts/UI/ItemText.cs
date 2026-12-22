using System.Collections.Generic;
using System.Linq;
using Tracefinder.Character;
using Tracefinder.Combat;
using Tracefinder.Items;

namespace Tracefinder.UI
{
    // Opisy przedmiotów złożone z tych samych danych, z których korzysta walka
    public static class ItemText
    {
        private static string Escape(string text) => (text ?? "").Replace("[", "[lb]");

        private static string Dice(string formula) => formula.Replace('d', 'k');

        // Co przedmiot robi w grze, w jednym zdaniu
        public static string Summary(Consumable item)
        {
            List<string> parts = new();
            if (item.Bomb is BombData bomb)
            {
                if (bomb.Formula != null)
                    parts.Add($"{Dice(bomb.Formula)} obrażeń ({DamageTypes.DisplayName(bomb.Type)})");
                if (bomb.Splash > 0)
                    parts.Add($"rozbryzg {bomb.Splash}");
                if (bomb.Persistent != null)
                    parts.Add($"ciągłe {Dice(bomb.Persistent[0])} ({DamageTypes.DisplayName(bomb.Persistent[1])})");
                parts.AddRange(bomb.HitConditions.Select(ConditionText));
                if (bomb.SpeedPenalty != null)
                    parts.Add($"-{bomb.SpeedPenalty[0]} stóp szybkości");
                if (bomb.DeafeningDc > 0)
                    parts.Add($"głuchota (Fortitude DC {bomb.DeafeningDc})");
                if (bomb.OnlyUndead > 0)
                    parts.Add("tylko na nieumarłych");
                return $"Bomba, atak {UiText.Signed(bomb.AttackBonus)}: {string.Join(", ", parts)}.";
            }
            if (item.IsPoison)
            {
                IEnumerable<string> stages = item.Stages.Select((s, i) => $"{i + 1}: {string.Join(", ", s.Damage.Select(d => $"{Dice(d[0])} ({DamageTypes.DisplayName(d[1])})").Concat(s.Conditions.Select(ConditionText)))}");
                return $"Trucizna na broń, Fortitude DC {item.Dc}. Etapy {string.Join("; ", stages)}.";
            }
            Spell effect = item.Effect;
            if (item.HealingFormula != null)
                parts.Add($"leczy {Dice(item.HealingFormula)}");
            if (item.SpellId != null)
                parts.Add($"działa jak {effect.Name}");
            else if (effect.Outcomes.GetValueOrDefault("all") is SpellOutcome outcome)
                parts.AddRange(outcome.Modifiers.Where(m => m.Kind != "breath" && int.TryParse(m.Value, out _))
                    .Select(m => Encounter.ModifierText(new EffectModifier(m.Kind, m.Stats, int.Parse(m.Value), m.BonusType, m.Type, m.Die))));
            if (effect.Outcomes.GetValueOrDefault("all")?.Modifiers.Find(m => m.Kind == "breath") is SpellModifier breath)
                parts.Add($"pozwala zionąć: {breath.Value}k6 ({DamageTypes.DisplayName(breath.Type)}), DC {breath.Stats[2]}");
            if (effect.Cures.Count > 0)
                parts.Add($"usuwa: {string.Join(", ", effect.Cures)}");
            parts.AddRange(item.Attacks.Select(a => $"atak {a.Name} {a.DiceNumber}k{(int.Parse(a.DamageDice.ToString()[1..]))}"));
            int rounds = item.Rounds > 0 ? item.Rounds : effect.Duration?.Rounds ?? 0;
            if (rounds > 0 && item.SpellId == null)
                parts.Add(rounds >= 100 ? "do końca walki" : $"rundy: {rounds}");
            return string.Join(", ", parts) + ".";
        }

        private static string ConditionText(object[] condition)
        {
            if (Conditions.Parse(condition[0].ToString()) is not Condition parsed)
                return condition[0].ToString();
            return Conditions.DisplayName(parsed) + (Conditions.HasValue(parsed) ? $" {condition[1]}" : "");
        }

        // Skutki run, których gra nie liczy, są wprost nazwane
        public static string Summary(Rune rune) => rune.Rule switch
        {
            "corrode" => "W grze działa dodatkowe k6 od kwasu; niszczenie pancerza przy krytyku nie.",
            "antimagic" => "W grze działa +1 do rzutów przeciw magii; reakcja rozpraszania nie.",
            _ => null
        };

        public static string Describe(ItemData item, string summary)
        {
            string text = $"[b]{Escape(item.Name)}[/b]  poziom {item.ItemLevel}, {UiText.Money(item.PriceSp)}\n";
            if (item.Traits.Count > 0)
                text += $"[i]{string.Join(", ", item.Traits)}[/i]\n";
            if (!string.IsNullOrEmpty(summary))
                text += $"\n{Escape(summary)}\n";
            return text + "\n" + Escape(item.Text);
        }

        public static string Describe(Equipment.Weapon weapon)
        {
            string hands = weapon.Handedness switch { WeaponHandedness.TwoHanded => "dwuręczna", WeaponHandedness.OneHanded => "jednoręczna", _ => "jedna ręka do noszenia, dwie do strzału" };
            string range = weapon.RangeIncrement.HasValue ? $", zasięg {weapon.RangeIncrement} stóp" : "";
            return $"[b]{Escape(weapon.Name)}[/b]  {UiText.Money(ShopCatalog.WeaponPriceSp(weapon))}\n[i]{weapon.Category}, {weapon.Group}, {hands}{range}[/i]\n"
                + $"Obrażenia {UiText.DamageText(weapon, 0)} ({weapon.DamageType})\nCechy: {UiText.TraitList(weapon)}\n\n{Escape(weapon.Text)}";
        }

        public static string Bonuses(WornItem item)
        {
            List<string> parts = item.Bonuses.Select(b => Encounter.ModifierText(new EffectModifier("mod", [b.Key], b.Value))).ToList();
            if (item.Apex != null)
                parts.Add($"{UiText.AbilityName(item.Apex.Value)}: +1 do modyfikatora, najmniej +4");
            return string.Join(", ", parts) + ".";
        }
    }
}
