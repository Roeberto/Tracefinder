using System;
using System.Collections.Generic;
using System.Linq;
using Tracefinder.Character;
using Tracefinder.Gameplay;
using Tracefinder.Items;

namespace Tracefinder.Combat
{
    // Stany z PF2e. Prone, chwyt z Grapple i off-guard z manewrów mają własne pola w Combatant.
    public enum Condition
    {
        Blinded,
        Clumsy,
        Concealed,
        Confused,
        Controlled,
        Dazzled,
        Deafened,
        Doomed,
        Drained,
        Enfeebled,
        Fascinated,
        Fatigued,
        Fleeing,
        Frightened,
        Grabbed,
        Immobilized,
        Invisible,
        OffGuard,
        Paralyzed,
        Petrified,
        Prone,
        Quickened,
        Restrained,
        Sickened,
        Slowed,
        Stunned,
        Stupefied,
        Unconscious,
        Undetected
    }

    // Kiedy efekt się kończy. Rundy liczy się na początku tur tego, kto efekt wywołał.
    public enum EffectEnd
    {
        Never,
        SourceTurnStart,
        SourceTurnEnd,
        TargetTurnStart,
        TargetTurnEnd
    }

    public record EffectModifier(string Kind, IReadOnlyList<string> Stats, int Value, string BonusType = "untyped", string Type = null, int Die = 0);

    public record PersistentDamage(string Type, string Formula);

    public readonly record struct DamagePart(int Amount, string Type, bool IgnoresResistance = false);

    public class ActiveEffect
    {
        public string Name { get; init; } = "";
        public Combatant Source { get; init; }
        public Spell Spell { get; init; }
        public Consumable Item { get; init; } // przedmiot, z którego pochodzi efekt
        public int Rank { get; init; }
        public int Dc { get; init; }
        public SaveType Save { get; init; }
        public EffectEnd End { get; init; }
        public int Turns { get; set; }
        public List<EffectModifier> Modifiers { get; } = new();
        public Dictionary<Condition, int> Conditions { get; } = new();
        public bool RepeatSave { get; init; }
        public bool Petrifies { get; init; }
        public bool NoReactions { get; init; }
        public bool Pacified { get; init; }
        public bool EndsOnHostility { get; init; }
        public bool SingleUse { get; init; }
        public bool Escapable { get; init; }
        public bool KeepsFear { get; init; }
        public bool KeepsAsleep { get; init; }
        // Efekt aury: znika po wyjściu z niej i nie liczy własnego czasu
        public bool FromArea { get; init; }
        // Forma bojowa zastępuje AC, szybkość i ataki
        public FormStats Form { get; init; }
        public Stance Stance { get; set; }
        // Cel jest off-guard tylko wobec tej jednostki (Feint, Tumble Behind)
        public Combatant OffGuardTo { get; init; }
        public bool OffGuardInMeleeOnly { get; init; }
        // Mija po pierwszym ataku tego, kto efekt wywołał
        public bool EndsWhenStruck { get; init; }
        // Igła zemsty: atak na tę osobę rani posiadacza efektu
        public Combatant Avenges { get; init; }
        public bool Extended { get; set; } // pieśń już przedłużona przez Martial Performance
        // Kara do ataków tylko przeciw źródłu efektu (Goading Feint)
        public int AttackPenaltyToSource { get; init; }
        public bool EndsAfterOwnStrike { get; init; }
        // Premia do obrażeń źródła przeciw temu celowi (reakcje championa, Smite)
        public (int Amount, string Type) SourceDamage { get; set; }

        public bool IsEmpty => Modifiers.Count == 0 && Conditions.Count == 0 && !NoReactions && !Pacified && Form == null && Stance == null && OffGuardTo == null && AttackPenaltyToSource == 0 && SourceDamage.Amount == 0 && Avenges == null;

        public string DurationText => End switch
        {
            EffectEnd.Never => "do końca walki",
            _ when FromArea => "w obszarze",
            EffectEnd.SourceTurnStart when Turns > 100 => "do końca walki",
            EffectEnd.SourceTurnStart => $"rundy: {Turns}",
            EffectEnd.SourceTurnEnd => $"do końca tury: {Source?.Name}",
            EffectEnd.TargetTurnStart => "do początku tury",
            _ => "do końca tury"
        };
    }

    public static class Conditions
    {
        private static readonly string[] AllChecks = ["attack", "ac", "saves", "perception", "skill", "spell"];

        // Kary do statystyk wynikające ze stanów; wartość null oznacza karę równą wartości stanu
        private static readonly (Condition Condition, string[] Stats, int? Penalty)[] Penalties =
        [
            (Condition.Frightened, AllChecks, null),
            (Condition.Sickened, AllChecks, null),
            (Condition.Clumsy, ["ac", "reflex", "attack.ranged", "skill.acrobatics", "skill.stealth", "skill.thievery"], null),
            (Condition.Enfeebled, ["attack.melee", "damage.melee", "skill.athletics"], null),
            (Condition.Drained, ["fortitude"], null),
            (Condition.Stupefied, ["will", "spell", "perception"], null),
            (Condition.Fatigued, ["ac", "saves"], 1),
            (Condition.Blinded, ["perception"], 4),
            (Condition.Fascinated, ["perception", "skill"], 2)
        ];

        public static Condition? Parse(string name)
        {
            return Enum.TryParse(name.Replace("-", ""), true, out Condition condition) ? condition : null;
        }

        public static bool HasValue(Condition condition)
        {
            return condition is Condition.Clumsy or Condition.Doomed or Condition.Drained or Condition.Enfeebled or Condition.Frightened
                or Condition.Sickened or Condition.Slowed or Condition.Stunned or Condition.Stupefied;
        }

        // Stany, które trwają, aż coś je zmniejszy, a nie przez czas działania zaklęcia
        public static bool Lingers(Condition condition)
        {
            return condition is Condition.Frightened or Condition.Sickened or Condition.Stunned or Condition.Drained or Condition.Doomed;
        }

        public static int WorstPenalty(Combatant unit, IReadOnlyCollection<string> stats)
        {
            int worst = 0;
            foreach ((Condition condition, string[] affected, int? penalty) in Penalties)
            {
                int value = unit.ConditionValue(condition);
                if (value > 0 && affected.Any(stats.Contains))
                    worst = Math.Max(worst, penalty ?? value);
            }
            return worst;
        }

        public static string DisplayName(Condition condition)
        {
            return condition switch
            {
                Condition.Blinded => "ślepota",
                Condition.Clumsy => "niezdarność",
                Condition.Concealed => "ukrycie częściowe",
                Condition.Confused => "dezorientacja",
                Condition.Controlled => "kontrola",
                Condition.Dazzled => "olśnienie",
                Condition.Deafened => "głuchota",
                Condition.Doomed => "zguba",
                Condition.Drained => "wyczerpanie",
                Condition.Enfeebled => "osłabienie",
                Condition.Fascinated => "zafascynowanie",
                Condition.Fatigued => "zmęczenie",
                Condition.Fleeing => "ucieczka",
                Condition.Frightened => "strach",
                Condition.Grabbed => "pochwycenie",
                Condition.Immobilized => "unieruchomienie",
                Condition.Invisible => "niewidzialność",
                Condition.OffGuard => "off-guard",
                Condition.Paralyzed => "paraliż",
                Condition.Petrified => "skamienienie",
                Condition.Prone => "powalenie",
                Condition.Quickened => "przyspieszenie",
                Condition.Restrained => "skrępowanie",
                Condition.Sickened => "mdłości",
                Condition.Slowed => "spowolnienie",
                Condition.Stunned => "ogłuszenie",
                Condition.Stupefied => "otępienie",
                Condition.Unconscious => "sen",
                _ => "niewykrycie"
            };
        }
    }

    // Typy obrażeń jako nazwy z danych Foundry; potrzebne przy odpornościach i w dzienniku
    public static class DamageTypes
    {
        public static bool IsPhysical(string type) => type is "bludgeoning" or "piercing" or "slashing" or "bleed";

        // Czy odporność albo słabość na dany wpis obejmuje ten typ obrażeń
        public static bool Covers(string entry, string type)
        {
            if (entry == type || entry == "all-damage")
                return true;
            return entry == "physical" && IsPhysical(type);
        }

        public static string DisplayName(string type)
        {
            return type switch
            {
                "acid" => "od kwasu",
                "bleed" => "krwawienie",
                "bludgeoning" => "obuchowe",
                "cold" => "od zimna",
                "electricity" => "elektryczne",
                "fire" => "od ognia",
                "force" => "siłą",
                "mental" => "psychiczne",
                "piercing" => "kłute",
                "poison" => "od trucizny",
                "slashing" => "cięte",
                "sonic" => "dźwiękowe",
                "spirit" => "duchowe",
                "vitality" => "życiowe",
                "void" => "pustki",
                "cold-iron" => "zimne żelazo",
                "silver" => "srebro",
                "adamantine" => "adamantyt",
                "holy" => "święte",
                "unholy" => "nieświęte",
                "ghost-touch" => "ghost touch",
                "physical" => "fizyczne",
                _ => "bez typu"
            };
        }
    }
}
