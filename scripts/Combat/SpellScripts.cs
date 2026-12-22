using System;
using System.Collections.Generic;
using System.Linq;
using Tracefinder.Character;
using Tracefinder.Gameplay;
using Tracefinder.Items;

namespace Tracefinder.Combat
{
    // Zaklęcia, których nie da się zapisać samymi danymi
    public partial class Encounter
    {
        // Null oznacza, że skrypt tylko coś przygotował i dalej działa zwykła ścieżka z danych
        private string ResolveScript(Cast cast, Combatant target)
        {
            PlayerCombatant caster = cast.Hero;
            List<string> texts = new();
            switch (cast.Spell.Script)
            {
                case "stabilize":
                    if (target.Health.Dying == 0)
                        return $"{target.Name} nie umiera";
                    while (target.Health.Dying > 0)
                        target.Health.DecreaseDying();
                    return $"{target.Name} przestaje umierać, ale nadal jest nieprzytomny";

                case "force-barrage":
                    // Jeden odłamek na akcję, co dwie rangi o jeden więcej
                    int shards = cast.Actions * (1 + (cast.Rank - 1) / 2);
                    int dealt = DealDamage(caster, target, Dice.Roll(4, shards) + shards, "force");
                    return $"{target.Name}, odłamki: {shards}, obrażenia: {dealt} (siłą)";

                case "blazing-bolt":
                    return BlazingBolt(cast, target);
                case "chain":
                    return ChainLightning(cast, target);
                case "disintegrate":
                    return Disintegrate(cast, target);
                case "execute":
                    return Execute(cast, target);
                case "weapon-storm":
                    return WeaponStorm(cast);
                case "lay-on-hands":
                    return HandsHeal(cast, target, "vitality");
                case "touch-of-void":
                    return HandsHeal(cast, target, "void");
                case "rebuke":
                    return string.Join("; ", SpellTargets(cast, target).Select(unit =>
                    {
                        int wounded = unit.Health.Wounded;
                        int healed = HealUnit(unit, Dice.Roll(6, 2 + cast.Rank));
                        // Powrót z Dying nie zwiększa tym razem Wounded
                        while (unit.Health.Wounded > wounded)
                            unit.Health.DecreaseWounded();
                        return $"{unit.Name} odzyskuje {healed} HP";
                    }));

                case "teleport":
                    caster.Position = cast.Point;
                    EnterZones(caster);
                    return $"{caster.Name} przenosi się w inne miejsce";

                case "dispel":
                    return Dispel(cast, target);

                case "sure-strike":
                    ActiveEffect fortune = NewEffect(cast, EffectEnd.TargetTurnEnd, 1);
                    fortune.Modifiers.Add(new EffectModifier("fortune", Array.Empty<string>(), 1));
                    caster.AddEffect(fortune);
                    return "następny atak w tej turze ma dwa rzuty";

                case "nudge-fate":
                    // Nowe rzucenie kończy poprzednie
                    foreach (Combatant other in _order)
                        RemoveWhere(other, e => e.Source == caster && e.Spell == cast.Spell);
                    ActiveEffect fate = NewEffect(cast, EffectEnd.SourceTurnStart, 10);
                    fate.Modifiers.Add(new EffectModifier("nudge", Array.Empty<string>(), 1));
                    target.AddEffect(fate);
                    return $"los sprzyja: {target.Name}, najbliższa porażka o włos będzie sukcesem";

                case "discern":
                    List<Combatant> advised = SpellTargets(cast, target);
                    foreach (Combatant ally in advised)
                    {
                        ActiveEffect secrets = NewEffect(cast, EffectEnd.SourceTurnStart, 10);
                        secrets.Modifiers.Add(new EffectModifier("mod", ["perception", "skill.religion", "skill.nature", "skill.society"], 1, "status"));
                        ally.AddEffect(secrets);
                        ActiveEffect immunity = new() { Name = "Odporność na Discern Secrets", Source = caster, End = EffectEnd.SourceTurnStart, Turns = 10 };
                        immunity.Modifiers.Add(new EffectModifier("discerned", [], 1));
                        ally.AddEffect(immunity);
                        Combatant unknown = _order.Where(o => o.Side != ally.Side && !o.IsOut && !ally.Memory.Recalled.Contains(o) && Grid.HasLineOfSight(ally.Position, o.Position))
                            .OrderBy(o => BattleGrid.DistanceFeet(o.Position, ally.Position)).FirstOrDefault();
                        if (SeekRefusal(ally) == null)
                            texts.Add(SeekText(ally).TrimEnd('.'));
                        else if (unknown != null)
                            texts.Add(RecallText(ally, unknown).TrimEnd('.'));
                        else
                            texts.Add($"{ally.Name} ma +1 do Percepcji i wiedzy");
                    }
                    StartSustaining(cast, advised, null);
                    return string.Join("; ", texts);

                case "needle":
                    Combatant named = _order.Where(o => o.Side == caster.Side && !o.IsOut).OrderBy(o => BattleGrid.DistanceFeet(o.Position, target.Position)).First();
                    target.AddEffect(new ActiveEffect
                    {
                        Name = cast.Spell.Name, Source = caster, Spell = cast.Spell, Rank = cast.Rank, Dc = cast.Dc, Save = SaveType.Will, End = EffectEnd.SourceTurnStart, Turns = 10, Avenges = named
                    });
                    StartSustaining(cast, new List<Combatant> { target }, null);
                    return $"igła czeka, aż {target.Name} zaatakuje: {named.Name}";

                case "spirit-link":
                    ActiveEffect link = NewEffect(cast, EffectEnd.SourceTurnStart, 100);
                    link.Modifiers.Add(new EffectModifier("link", Array.Empty<string>(), 2 * cast.Rank));
                    target.AddEffect(link);
                    return $"{target.Name} odzyskuje co turę do {2 * cast.Rank} HP kosztem rzucającego{TransferHp(caster, target, 2 * cast.Rank)}";

                case "sanctuary":
                    ActiveEffect sanctuary = new()
                    {
                        Name = cast.Spell.Name, Source = caster, Spell = cast.Spell, Rank = cast.Rank, Dc = cast.Dc, Save = SaveType.Will,
                        End = EffectEnd.SourceTurnStart, Turns = 10, EndsOnHostility = true
                    };
                    sanctuary.Modifiers.Add(new EffectModifier("sanctuary", Array.Empty<string>(), 1));
                    target.AddEffect(sanctuary);
                    return $"{target.Name} jest pod ochroną; atakujący musi zdać test Will";

                case "qi-rush":
                    ApplyOutcome(cast, caster, cast.Spell.Outcomes["all"], texts);
                    caster.Actions.GrantFreeMoves(2);
                    return $"dwa ruchy bez akcji, {string.Join(", ", texts)}";

                case "strike":
                    ActiveEffect upheaval = NewEffect(cast, EffectEnd.TargetTurnEnd, 1);
                    foreach (SpellModifier modifier in cast.Spell.Outcomes["all"].Modifiers)
                        upheaval.Modifiers.Add(ResolveModifier(cast, modifier));
                    caster.AddEffect(upheaval);
                    caster.Actions.GrantFreeStrike();
                    return $"atak bez akcji, {string.Join(", ", upheaval.Modifiers.Select(ModifierText))}";

                case "apprentice":
                    return HandOfTheApprentice(cast, target);
                case "jaws":
                    return GluttonsJaws(cast, target);
                case "lingering":
                    return EmpowerComposition(cast, true);
                case "fortissimo":
                    return EmpowerComposition(cast, false);
                case "splash":
                    return CreativeSplash(cast);
                case "song":
                    return UnfathomableSong(cast, target);
                case "fatal-aria":
                    return FatalAria(cast, target);

                case "renewal":
                    return string.Join("; ", SpellTargets(cast, target).Select(unit =>
                    {
                        // Doba odpoczynku: Kondycja razy poziom, drained i doomed słabną o 1, reszta stanów mija
                        int constitution = unit is PlayerCombatant player ? Math.Max(player.Core.AbilityModifier(AbilityScore.Constitution), 1) : 1;
                        int healed = HealUnit(unit, constitution * unit.Level * 2, false);
                        foreach (Condition condition in Enum.GetValues<Condition>().Where(c => unit.LingeringValue(c) > 0))
                            unit.SetLingering(condition, condition is Condition.Drained or Condition.Doomed ? unit.LingeringValue(condition) - 1 : 0);
                        return $"{unit.Name} odzyskuje {healed} HP";
                    }));

                default:
                    return null;
            }
        }

        // Każda akcja to kolejny promień w innego przeciwnika, a kara za wielokrotny atak rośnie dopiero po wszystkich
        private string BlazingBolt(Cast cast, Combatant target)
        {
            int dice = cast.Actions == 1 ? 2 + (cast.Rank - 2) : 4 + 2 * (cast.Rank - 2);
            List<Combatant> targets = new() { target };
            targets.AddRange(_order.Where(c => c != target && SpellTargetRefusal(cast.Spell, c, cast.Rank, cast.Actions) == null)
                .OrderBy(c => BattleGrid.DistanceFeet(c.Position, target.Position)).Take(cast.Actions - 1));
            int attacks = cast.Caster.Actions.AttacksThisTurn;
            List<string> parts = new();
            foreach (Combatant unit in targets)
            {
                RegisterAttack(cast.Caster);
                (Check.Result roll, string text) = RollSpellAttack(cast, unit, attacks);
                if (roll?.Degree >= DegreeOfSuccess.Success)
                {
                    bool critical = roll.Degree == DegreeOfSuccess.CriticalSuccess;
                    text += $", obrażenia: {DealDamage(cast.Caster, unit, Dice.Roll(6, dice) * (critical ? 2 : 1), "fire", critical)} (od ognia)";
                }
                parts.Add(text);
            }
            return string.Join("; ", parts);
        }

        // Łuk skacze na kolejnego przeciwnika do 30 stóp od poprzedniego, aż któryś zda krytycznie
        private string ChainLightning(Cast cast, Combatant target)
        {
            HashSet<Combatant> hit = new();
            List<string> parts = new();
            Combatant next = target;
            while (next != null)
            {
                hit.Add(next);
                parts.Add(SpellSave(cast, next));
                if (cast.LastSaveCritical)
                    break;
                Combatant from = next;
                next = _order.Where(c => c.Side != cast.Caster.Side && !c.IsOut && !hit.Contains(c)
                        && BattleGrid.DistanceFeet(from.Position, c.Position) <= 30 && Grid.HasLineOfSight(from.Position, c.Position))
                    .OrderBy(c => BattleGrid.DistanceFeet(from.Position, c.Position)).FirstOrDefault();
            }
            return string.Join("; ", parts);
        }

        private string Disintegrate(Cast cast, Combatant target)
        {
            int attacks = cast.Caster.Actions.AttacksThisTurn;
            RegisterAttack(cast.Caster);
            (Check.Result roll, string text) = RollSpellAttack(cast, target, attacks);
            if (roll == null || roll.Degree < DegreeOfSuccess.Success)
                return text;
            Check.Result save = RollSave(target, SaveType.Fortitude, cast.Dc, cast.Spell, cast.Rank);
            DegreeOfSuccess degree = roll.Degree == DegreeOfSuccess.CriticalSuccess ? Check.Shift(save.Degree, -1) : save.Degree;
            int amount = Healing.HalvedOrScaled(Dice.Roll(10, 12 + 2 * (cast.Rank - 6)), degree);
            int dealt = DealDamage(cast.Caster, target, amount, "untyped", degree == DegreeOfSuccess.CriticalFailure);
            return $"{text}; Fortitude: {DegreeName(degree)}, obrażenia: {dealt}";
        }

        private string Execute(Cast cast, Combatant target)
        {
            Check.Result save = RollSave(target, SaveType.Fortitude, cast.Dc, cast.Spell, cast.Rank);
            int amount = Healing.HalvedOrScaled(70 + 10 * (cast.Rank - 7), save.Degree);
            string type = target.IsUndead ? "vitality" : "void";
            int dealt = DealDamage(cast.Caster, target, amount, type, save.Degree == DegreeOfSuccess.CriticalFailure);
            return $"{target.Name} {DegreeName(save.Degree)}, obrażenia: {dealt} ({DamageTypes.DisplayName(type)})";
        }

        private string WeaponStorm(Cast cast)
        {
            Equipment.Weapon weapon = cast.Hero.Core.EquippedWeapon?.Template;
            int sides = weapon == null ? 4 : Dice.NumerOfSides(weapon.DamageDice);
            string type = (weapon?.DamageType ?? WeaponDamageType.Bludgeoning).ToString().ToLowerInvariant();
            int amount = Dice.Roll(sides, 4 + cast.Rank - 4);
            List<string> parts = new();
            foreach (Combatant unit in SpellTargets(cast, null).Where(u => u != cast.Caster))
            {
                Check.Result save = RollSave(unit, SaveType.Reflex, cast.Dc, cast.Spell, cast.Rank, AreaCoverBonus(cast.Caster.Position, unit, SaveType.Reflex, cast.Caster));
                int dealt = DealDamage(cast.Caster, unit, Healing.HalvedOrScaled(amount, save.Degree), type, save.Degree == DegreeOfSuccess.CriticalFailure);
                parts.Add($"{unit.Name} {DegreeName(save.Degree)}, obrażenia: {dealt} ({DamageTypes.DisplayName(type)})");
            }
            return parts.Count > 0 ? string.Join("; ", parts) : "nikt nie jest w obszarze";
        }

        // Lay on Hands i Touch of the Void: leczenie swoich albo obrażenia i -2 do AC dla tych, których ta energia rani
        private string HandsHeal(Cast cast, Combatant target, string type)
        {
            if (target.Side == cast.Caster.Side)
            {
                int healed = HealUnit(target, 6 * cast.Rank);
                bool bonus = type == "vitality" ? target != cast.Caster : target == cast.Caster;
                if (bonus)
                {
                    ActiveEffect effect = NewEffect(cast, EffectEnd.SourceTurnStart, 1);
                    effect.Modifiers.Add(new EffectModifier("mod", new[] { type == "vitality" ? "ac" : "damage" }, 2, "status"));
                    target.AddEffect(effect);
                }
                return $"{target.Name} odzyskuje {healed} HP{(bonus ? type == "vitality" ? " i +2 AC" : " i +2 do obrażeń" : "")}";
            }

            Check.Result save = RollSave(target, SaveType.Fortitude, cast.Dc, cast.Spell, cast.Rank);
            int dealt = DealDamage(cast.Caster, target, Healing.HalvedOrScaled(Dice.Roll(6, cast.Rank), save.Degree), type, save.Degree == DegreeOfSuccess.CriticalFailure);
            if (save.Degree <= DegreeOfSuccess.Failure && !target.IsOut)
            {
                ActiveEffect weakened = NewEffect(cast, EffectEnd.SourceTurnStart, 1);
                weakened.Modifiers.Add(new EffectModifier("mod", new[] { "ac" }, -2, "status"));
                target.AddEffect(weakened);
            }
            return $"{target.Name} {DegreeName(save.Degree)}, obrażenia: {dealt} ({DamageTypes.DisplayName(type)})";
        }

        // Zdejmuje z sojusznika najsilniejszy efekt wroga, a z wroga najsilniejszy efekt jego strony
        private string Dispel(Cast cast, Combatant target)
        {
            bool ally = target.Side == cast.Caster.Side;
            ActiveEffect effect = Dispellable(target, ally);
            Check.Result roll = Check.Roll(cast.Attack, effect.Dc);
            int reach = roll.Degree switch
            {
                DegreeOfSuccess.CriticalSuccess => cast.Rank + 3,
                DegreeOfSuccess.Success => cast.Rank + 1,
                DegreeOfSuccess.Failure => cast.Rank - 1,
                _ => 0
            };
            if (effect.Rank > reach)
                return $"{effect.Name} opiera się: {roll.Total} przeciw DC {roll.Dc}, {DegreeName(roll.Degree)}";
            foreach (ActiveEffect part in target.Effects.Where(e => e.Name == effect.Name && e.Source == effect.Source).ToList())
                target.RemoveEffect(part);
            return $"{effect.Name} na {target.Name} przestaje działać";
        }

        private static ActiveEffect Dispellable(Combatant target, bool ally)
        {
            return target.Effects.Where(e => e.Spell != null && e.Source != null && (e.Source.Side != target.Side) == ally)
                .OrderByDescending(e => e.Rank).FirstOrDefault();
        }

        private string TransferHp(Combatant from, Combatant to, int limit)
        {
            int amount = Math.Min(limit, to.Health.MaxHp - to.Health.CurrentHp);
            if (amount <= 0 || from.IsOut || to.IsOut)
                return "";
            to.Health.HealDamage(amount);
            from.Health.TakeDamage(amount);
            return $" (teraz {amount})";
        }

        // Spirit Link działa na początku tury rzucającego
        private void TickSpiritLink(Combatant caster)
        {
            foreach (Combatant unit in _order.Where(c => c != caster))
            {
                foreach (ActiveEffect effect in unit.Effects.Where(e => e.Source == caster && e.Modifiers.Any(m => m.Kind == "link")))
                {
                    if (TransferHp(caster, unit, effect.Modifiers[0].Value) is string moved && moved != "")
                        Write($"Spirit Link leczy {unit.Name} kosztem {caster.Name}{moved}.");
                }
            }
        }

        private string HandOfTheApprentice(Cast cast, Combatant target)
        {
            CarriedWeapon weapon = cast.Hero.Core.EquippedWeapon;
            if (weapon == null || weapon.Template.Kind != WeaponKind.Melee)
                return "potrzebna jest broń wręcz w ręku";
            int attacks = cast.Caster.Actions.AttacksThisTurn;
            RegisterAttack(cast.Caster);
            (Check.Result roll, string text) = RollSpellAttack(cast, target, attacks);
            if (roll == null || roll.Degree < DegreeOfSuccess.Success)
                return text;
            int ability = cast.Hero.Core.AbilityModifier(Spellcasting.Ability(cast.Hero.Core, cast.Hero.ClassStats));
            int amount = Damage.Roll(weapon.Template, ability, roll.Degree, weapon.StrikingRune);
            string type = weapon.CurrentDamageType.ToString().ToLowerInvariant();
            return $"{text}, obrażenia: {DealDamage(cast.Caster, target, amount, type, roll.Degree == DegreeOfSuccess.CriticalSuccess)} ({DamageTypes.DisplayName(type)})";
        }

        private string GluttonsJaws(Cast cast, Combatant target)
        {
            int attacks = cast.Caster.Actions.AttacksThisTurn;
            RegisterAttack(cast.Caster);
            (Check.Result roll, string text) = RollSpellAttack(cast, target, attacks);
            if (roll == null || roll.Degree < DegreeOfSuccess.Success)
                return text;
            bool critical = roll.Degree == DegreeOfSuccess.CriticalSuccess;
            int dealt = DealDamage(cast.Caster, target, Dice.Roll(6, 2 * cast.Rank) * (critical ? 2 : 1), "piercing", critical);
            int gained = Dice.Roll(4, cast.Rank);
            cast.Caster.GainTemporaryHp(gained);
            return $"{text}, obrażenia: {dealt} (kłute), {gained} tymczasowych HP";
        }

        // Lingering przedłuża następną kompozycję, a Fortissimo zwiększa jej premię. DC to standardowe DC poziomu (GM Core).
        private string EmpowerComposition(Cast cast, bool lingering)
        {
            Check.Result roll = Check.Roll(cast.Hero.SkillBonus(SkillName.Performance), LevelDc(cast.Caster.Level));
            if (roll.Degree < DegreeOfSuccess.Success)
            {
                // Nieudana próba nie kosztuje punktu skupienia
                cast.Hero.Core.FocusSpent = Math.Max(cast.Hero.Core.FocusSpent - 1, 0);
                return $"Performance {roll.Total} przeciw DC {roll.Dc}, {DegreeName(roll.Degree)}; punkt skupienia wraca";
            }
            bool critical = roll.Degree == DegreeOfSuccess.CriticalSuccess;
            if (lingering)
                cast.Hero.CompositionRounds = critical ? 4 : 3;
            else
                cast.Hero.CompositionBonus = critical ? 3 : 2;
            return $"Performance {roll.Total} przeciw DC {roll.Dc}, następna kompozycja {(lingering ? $"potrwa {cast.Hero.CompositionRounds} rundy" : $"da premię +{cast.Hero.CompositionBonus}")}";
        }

        private static int LevelDc(int level)
        {
            int[] dcs = [14, 15, 16, 18, 19, 20, 22, 23, 24, 26, 27, 28, 30, 31, 32, 34, 35, 36, 38, 39, 40];
            return dcs[Math.Clamp(level, 0, dcs.Length - 1)];
        }

        private string CreativeSplash(Cast cast)
        {
            (string Color, Condition Condition, bool Lasting)[] table =
            [
                ("biel", Condition.Dazzled, true), ("czerwień", Condition.Enfeebled, false), ("żółć", Condition.Frightened, false), ("błękit", Condition.Clumsy, false)
            ];
            (string color, Condition condition, bool lasting) = table[Dice.Roll(4, 1) - 1];
            List<string> parts = new();
            foreach (Combatant unit in SpellTargets(cast, null))
            {
                Check.Result save = RollSave(unit, SaveType.Will, cast.Dc, cast.Spell, cast.Rank);
                parts.Add($"{unit.Name} {DegreeName(save.Degree)}");
                if (save.Degree >= DegreeOfSuccess.Success)
                    continue;
                bool critical = save.Degree == DegreeOfSuccess.CriticalFailure;
                Afflict(cast, unit, condition, critical ? 2 : 1, critical && lasting ? 10 : 1);
            }
            return $"{color} ({Conditions.DisplayName(condition)}): {string.Join("; ", parts)}";
        }

        private void Afflict(Cast cast, Combatant unit, Condition condition, int value, int rounds)
        {
            if (Conditions.Lingers(condition))
            {
                Inflict(unit, condition, value);
                return;
            }
            ActiveEffect effect = NewEffect(cast, EffectEnd.SourceTurnStart, rounds);
            effect.Conditions[condition] = value;
            unit.AddEffect(effect);
        }

        private string UnfathomableSong(Cast cast, Combatant target)
        {
            List<string> parts = new();
            foreach (Combatant unit in SpellTargets(cast, target))
            {
                Check.Result save = RollSave(unit, SaveType.Will, cast.Dc, cast.Spell, cast.Rank);
                string text = $"{unit.Name} {DegreeName(save.Degree)}";
                if (save.Degree <= DegreeOfSuccess.Failure)
                {
                    int roll = Dice.Roll(4, 1) + (save.Degree == DegreeOfSuccess.CriticalFailure ? 1 : 0);
                    (Condition condition, int value) = roll switch
                    {
                        1 => (Condition.Frightened, 2),
                        2 => (Condition.Confused, 1),
                        3 => (Condition.Stupefied, 4),
                        4 => (Condition.Blinded, 1),
                        _ => (Condition.Stunned, 3)
                    };
                    Afflict(cast, unit, condition, value, 1);
                    text += $", {Conditions.DisplayName(condition)}";
                }
                parts.Add(text);
            }
            return string.Join("; ", parts);
        }

        private string FatalAria(Cast cast, Combatant target)
        {
            int health = target.Health.CurrentHp + target.TemporaryHp;
            int amount = target.Level <= 16 ? health + 1000 : target.Level == 17 ? health : 50;
            int dealt = DealDamage(cast.Caster, target, amount, "untyped");
            return $"{target.Name}, obrażenia: {dealt}";
        }
    }
}
