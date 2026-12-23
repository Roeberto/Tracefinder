using System.Collections.Generic;
using System.Linq;
using System.Text;
using Tracefinder.Character;
using Tracefinder.Combat;
using Tracefinder.Gameplay;

namespace Tracefinder.UI
{
    // Opisy zaklęć złożone z tych samych danych, z których korzysta walka
    public static class SpellText
    {
        public static string Actions(Spell spell)
        {
            return spell.OtherTime switch
            {
                "reaction" => "reakcja",
                "free" => "darmowa akcja",
                "long" => "długie rzucanie",
                _ when spell.MinActions != spell.MaxActions => $"akcje: {spell.MinActions}-{spell.MaxActions}",
                _ => $"akcje: {spell.Actions}"
            };
        }

        public static string Rank(Spell spell)
        {
            return spell.IsCantrip ? "sztuczka" : spell.IsFocus ? "skupienie" : spell.IsRitual ? $"rytuał {spell.DataRank}" : $"ranga {spell.DataRank}";
        }

        private static string Formula(string formula) => formula.Replace("@item.level", "ranga").Replace("@actor.level", "poziom").Replace("d", "k").Replace("floor", "").Replace("*", "×");

        // Co zaklęcie robi w walce na danej randze, w jednym akapicie
        public static string Summary(Spell spell, int rank, int actions, string choice = null)
        {
            List<string> parts = new() { Actions(spell) };
            int range = spell.RangeAt(rank, actions);
            if (range > 0)
                parts.Add($"zasięg {range} stóp");
            if (spell.AreaAt(rank, actions) is SpellArea area)
                parts.Add($"{ShapeName(area.Shape)} {area.Feet} stóp");
            int targets = spell.TargetsAt(rank, actions);
            if (targets > 1)
                parts.Add($"cele: do {targets}");
            if (spell.Attack > 0)
                parts.Add("atak przeciw AC");
            else if (spell.HasSave)
                parts.Add($"rzut {spell.Save}{(spell.Basic > 0 ? " (podstawowy)" : "")}");
            foreach (SpellDamage damage in spell.DamageAt(rank, actions, null, choice))
            {
                double average = DiceFormula.Average(damage.Formula, rank, rank * 2);
                string what = damage.Healing == 1 ? "leczenie" : damage.Persistent > 0 ? "obrażenia ciągłe" : "obrażenia";
                string type = damage.Healing == 1 ? "" : $" {DamageTypes.DisplayName(damage.Type == "@choice" ? choice ?? "" : damage.Type)}";
                parts.Add($"{what}{type}: średnio {average:0.#}");
            }
            if (spell.IsSustained)
                parts.Add("podtrzymywane");
            else if (spell.RoundsAt(rank) > 0)
                parts.Add($"rundy: {spell.RoundsAt(rank)}");
            return string.Join(", ", parts) + ".";
        }

        private static string ShapeName(string shape)
        {
            return shape switch
            {
                "burst" => "wybuch",
                "emanation" => "emanacja",
                "cone" => "stożek",
                "line" => "linia",
                "wall" => "ściana",
                "cube" => "sześcian",
                _ => "obszar"
            };
        }

        private static string OutcomeText(Spell spell)
        {
            StringBuilder text = new();
            foreach ((string key, string title) in new[] { ("all", "Skutek"), ("cs", "Krytyczny sukces"), ("s", "Sukces"), ("f", "Porażka"), ("cf", "Krytyczna porażka") })
            {
                if (!spell.Outcomes.TryGetValue(key, out SpellOutcome outcome))
                    continue;
                List<string> parts = outcome.Conditions
                    .Select(c => Conditions.Parse(c.Name) is Condition condition ? Conditions.DisplayName(condition) + (Conditions.HasValue(condition) ? $" {System.Math.Max(c.Value, 1)}" : "") : null)
                    .Where(p => p != null).ToList();
                parts.AddRange(outcome.Modifiers.Select(m => Encounter.ModifierText(new EffectModifier(m.Kind, m.Stats, (int)DiceFormula.Average(m.Value, spell.DataRank, spell.DataRank * 2), m.BonusType, m.Type, m.Die))));
                if (outcome.Push > 0)
                    parts.Add($"odepchnięcie {outcome.Push} stóp");
                if (outcome.Pull > 0)
                    parts.Add($"przyciągnięcie {outcome.Pull} stóp");
                if (outcome.NoReactions > 0)
                    parts.Add("bez reakcji");
                if (outcome.Kill > 0)
                    parts.Add("śmierć");
                if (parts.Count > 0)
                    text.Append($"{title}: {string.Join(", ", parts)}\n");
            }
            return text.ToString();
        }

        public static string Describe(Spell spell)
        {
            StringBuilder text = new();
            text.Append("[b]").Append(spell.Name).Append("[/b]  ").Append(Rank(spell)).Append('\n');
            text.Append("[i]").Append(string.Join(", ", spell.Traits)).Append("[/i]\n");
            text.Append($"[color={UiPalette.Heading}]{(spell.WorksInCombat ? "Działa w grze" : "Na razie bez działania w grze")}[/color]\n\n");
            if (spell.WorksInCombat)
                text.Append(Summary(spell, System.Math.Max(spell.DataRank, 1), spell.Actions, spell.Choices.FirstOrDefault()?.Value)).Append('\n').Append(OutcomeText(spell));
            if (!string.IsNullOrEmpty(spell.GameNote))
                text.Append(spell.GameNote).Append('\n');
            text.Append('\n').Append(spell.Text.Replace("[", "[lb]"));
            return text.ToString();
        }

        public static PickEntry EntryFor(Spell spell)
        {
            return new PickEntry(spell.Id, $"{spell.Name}  ({Rank(spell)})", Describe(spell), spell.WorksInCombat ? FeatStatus.Works : FeatStatus.NotInGame);
        }
    }
}
