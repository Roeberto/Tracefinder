using System;
using System.Collections.Generic;
using System.Linq;
using Tracefinder.Character;
using Tracefinder.Gameplay;

namespace Tracefinder.Combat
{
    // Chowaniec w walce: dwa rozkazy raz na dzień i zdolność od patrona wiedźmy przy każdym heksie
    public partial class Encounter
    {
        // Chowaniec trzyma się do 15 stóp od wiedźmy i działa na 15 stóp od siebie
        private const int PatronFeet = 30;
        private const string ScriptName = "Familiar of Flowing Script";

        private static CombatAction[] FamiliarActions() =>
        [
            new CombatAction
            {
                Name = "Familiar Focus", Group = ActionGroup.Class, Concentrate = true, Available = u => HasFamiliar(u, FamiliarAbility.FamiliarFocus),
                Summary = "Rozkaz dla chowańca, raz na dzień: odzyskujesz punkt skupienia.",
                Refusal = c => c.Player.Core.UsedToday("Familiar Focus") > 0 ? "Raz na dzień." : c.Player.Core.FocusSpent == 0 ? "Masz wszystkie punkty skupienia." : null,
                Run = c =>
                {
                    c.Player.Core.UseToday("Familiar Focus");
                    c.Player.Core.FocusSpent--;
                    return c.Encounter.Done($"Chowaniec oddaje swoją moc: {c.Unit.Name} odzyskuje punkt skupienia.");
                }
            },
            new CombatAction
            {
                Name = "Restorative Familiar", Group = ActionGroup.Class, Concentrate = true, Available = u => HasFamiliar(u, FamiliarAbility.RestorativeFamiliar),
                Summary = "Rozkaz dla chowańca, raz na dzień: leczy cię k8 za każde dwa poziomy.",
                Refusal = c => c.Player.Core.UsedToday("Restorative Familiar") > 0 ? "Raz na dzień." : c.Unit.Health.CurrentHp >= c.Unit.Health.MaxHp ? "Masz pełne HP." : null,
                Run = c =>
                {
                    c.Player.Core.UseToday("Restorative Familiar");
                    int healed = c.Encounter.HealUnit(c.Unit, Dice.Roll(Dice.DiceSize.D8, Familiar.HealingDice(c.Player.Core)), false);
                    return c.Encounter.Done($"Chowaniec dzieli się siłą: {c.Unit.Name} odzyskuje {healed} HP.");
                }
            }
        ];

        private static bool HasFamiliar(Combatant unit, FamiliarAbility ability)
        {
            return unit is PlayerCombatant player && Familiar.Has(player.Core, player.ClassStats, ability);
        }

        // Zdolność chowańca od patrona: przy rzuceniu i podtrzymaniu heksu
        private string PatronFamiliar(PlayerCombatant witch, Combatant hexed)
        {
            if (!witch.Knows("Familiar (Witch)") || witch.IsOut)
                return "";
            bool Near(Combatant unit) => !unit.IsOut && BattleGrid.DistanceFeet(unit.Position, witch.Position) <= PatronFeet && Grid.HasLineOfSight(witch.Position, unit.Position);
            Combatant foe = hexed != null && hexed.Side != witch.Side && Near(hexed) ? hexed
                : _order.Where(o => o.Side != witch.Side && Near(o)).OrderBy(o => BattleGrid.DistanceFeet(o.Position, witch.Position)).FirstOrDefault();

            if (witch.Knows("Faith's Flamekeeper"))
            {
                Combatant ally = _order.Where(o => o.Side == witch.Side && Near(o)).OrderBy(o => (double)o.Health.CurrentHp / o.Health.MaxHp).First();
                ActiveEffect warmth = Timed("Familiar of Restored Spirit", witch, EffectEnd.SourceTurnStart);
                warmth.Modifiers.Add(new EffectModifier("temp", [], 2 + witch.Level / 2));
                ally.AddEffect(warmth);
                return $" Chowaniec grzeje: {ally.Name}, tymczasowe HP {2 + witch.Level / 2}.";
            }
            if (witch.Knows("Wilding Steward"))
            {
                Combatant hidden = _order.FirstOrDefault(o => o.Side != witch.Side && !o.IsOut && o.HiddenFrom.Count > 0 && BattleGrid.DistanceFeet(o.Position, witch.Position) <= 60);
                hidden?.HiddenFrom.Clear();
                return hidden == null ? "" : $" Chowaniec wskazuje: {hidden.Name}.";
            }
            if (foe == null)
                return "";
            if (witch.Knows("Spinner of Threads"))
            {
                AddModifier(foe, witch, "Familiar of Balanced Luck", EffectEnd.SourceTurnStart, 1, "ac", -1, "status");
                return $" Zły omen: {foe.Name} ma -1 do AC.";
            }
            if (witch.Knows("The Inscribed One"))
            {
                ActiveEffect script = Timed(ScriptName, witch, EffectEnd.SourceTurnStart);
                script.Modifiers.Add(new EffectModifier("script", [], 1));
                foe.AddEffect(script);
                return $" Chowaniec rozprasza: {foe.Name} jest flankowany.";
            }
            if (witch.Knows("Starless Shadow"))
            {
                // Działa tylko na wroga, który nie widzi chowańca wyraźnie
                bool obscured = foe.Has(Condition.Dazzled) || foe.Has(Condition.Blinded) || witch.IsHiddenFrom(foe) || witch.Has(Condition.Concealed) || foe.Effects.Any(e => e.Spell?.Name == "Shroud of Night");
                if (!obscured || foe.IsImmune("mental"))
                    return "";
                Inflict(foe, Condition.Frightened, 1);
                return $" Coś czai się w mroku: {foe.Name}, strach {foe.ConditionValue(Condition.Frightened)}.";
            }
            if (witch.Knows("The Resentment"))
            {
                List<ActiveEffect> miseries = foe.Effects.Where(e => e.Conditions.Count > 0 && e.End != EffectEnd.Never && !e.FromArea && e.Source?.Side == witch.Side).ToList();
                miseries.ForEach(e => e.Turns++);
                return miseries.Count == 0 ? "" : $" Chowaniec przeklina: stany {foe.Name} trwają o rundę dłużej.";
            }
            if (witch.Knows("Silence in Snow"))
            {
                foreach (ActiveZone old in _zones.Where(z => z.Name == "Familiar of Freezing Rime" && z.Caster == witch).ToList())
                    RemoveZone(old);
                ActiveZone ice = new() { Name = "Familiar of Freezing Rime", Caster = witch, Zone = new SpellZone { Difficult = 1 }, Turns = 1 };
                for (int x = foe.Position.X - 1; x <= foe.Position.X + 1; x++)
                {
                    for (int y = foe.Position.Y - 1; y <= foe.Position.Y + 1; y++)
                    {
                        if (Grid.InBounds(new GridPos(x, y)))
                            ice.Cells.Add(new GridPos(x, y));
                    }
                }
                _zones.Add(ice);
                return $" Lód wokół: {foe.Name}.";
            }
            return "";
        }

        // Nudge Fate: +1, gdy zmienia porażkę w coś lepszego
        private Check.Result NudgeFate(Combatant unit, Check.Result roll, bool onlySuccess = false)
        {
            if (roll.Degree >= DegreeOfSuccess.Success || !unit.HasModifier("nudge"))
                return roll;
            Check.Result better = Check.Evaluate(roll.Natural, roll.Total + 1, roll.Dc);
            if (better.Degree <= roll.Degree || onlySuccess && better.Degree < DegreeOfSuccess.Success)
                return roll;
            RemoveWhere(unit, e => e.Modifiers.Any(m => m.Kind == "nudge"));
            Write($"Los się odwraca: {unit.Name}, {DegreeName(better.Degree)}.");
            return better;
        }

        // Needle of Vengeance: 2 obrażenia psychiczne za rangę przy każdym ataku na wskazaną osobę
        private string PrickAttacker(Combatant attacker, Combatant target)
        {
            string text = "";
            foreach (ActiveEffect needle in attacker.Effects.Where(e => e.Avenges == target).ToList())
            {
                Check.Result save = RollSave(attacker, SaveType.Will, needle.Dc, needle.Spell, needle.Rank);
                int dealt = DealDamage(needle.Source, attacker, (int)(2 * needle.Rank * BasicMultiplier(save.Degree)), "mental");
                text += $" Igła zemsty: {attacker.Name} dostaje {dealt} obrażeń psychicznych.";
            }
            return text;
        }

        private bool ScriptFlanks(Combatant attacker, Combatant target)
        {
            return target.HasModifier("script") && target.Effects.Any(e => e.Name == ScriptName && e.Source.Side == attacker.Side) && BattleGrid.DistanceFeet(attacker.Position, target.Position) <= 5;
        }
    }
}
