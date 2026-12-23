using System;
using System.Collections.Generic;
using System.Linq;
using Tracefinder.Character;
using Tracefinder.Gameplay;
using Tracefinder.Items;

namespace Tracefinder.Combat
{
    // Featy łotrzyka, mnicha, barda, kapłana, championa, druida i łowcy. Źródło: dane Foundry, packs/pf2e/feats.
    public partial class Encounter
    {
        private static readonly string[] MartialSongs = ["Courageous Anthem", "Rallying Anthem", "Song of Strength"];

        // ---------- katalog ----------

        private static CombatAction[] SupportClassFeats() =>
        [
            // ---------- łotrzyk ----------
            Feat("Analyze Weakness", 1, StrikeNeed.None, c =>
            {
                c.Unit.Memory.Analyzed = c.Target;
                return c.Encounter.Done($"{c.Unit.Name} szuka słabych punktów: {c.Target.Name}.", stealthy: true);
            }, range: 1000, refusal: c => c.Target == null || c.Unit.Memory.Identified.Contains(c.Target) ? null : "Najpierw trzeba rozpoznać cel (Recall Knowledge)."),
            Feat("Predictable!", 1, StrikeNeed.None, c =>
            {
                Check.Result roll = Check.Roll(c.Unit.Perception, Math.Max(10 + SkillOf(c.Target, SkillName.Deception), LevelDc(c.Target.Level) + 2));
                int bonus = roll.Degree switch { DegreeOfSuccess.CriticalSuccess => 2, DegreeOfSuccess.Success => 1, DegreeOfSuccess.CriticalFailure => -1, _ => 0 };
                (c.Unit.Memory.ReadFoe, c.Unit.Memory.ReadBonus) = (c.Target, bonus);
                return c.Encounter.Done($"{c.Unit.Name} odczytuje zamiary {c.Target.Name}: {RollText(roll, c.Unit.Perception)}. AC przeciw niemu {bonus:+0;-0;0}.");
            }, range: 1000),
            Feat("Underhanded Assault", 2, StrikeNeed.Melee, c => c.Encounter.UnderhandedAssault(c), range: 1000, refusal: c =>
                c.Target == null ? null
                : !c.Encounter._order.Any(a => a != c.Unit && a.Side == c.Unit.Side && !a.IsOut && BattleGrid.DistanceFeet(a, c.Target) <= 5) ? "Obok celu musi stać sojusznik."
                : c.Unit.IsProne || c.Unit.CannotMove || c.Encounter.PathNextTo(c.Unit, c.Target, SneakFeet(c.Unit)) == null ? "Nie da się tam podkraść." : null),
            Feat("Shove Down", 0, StrikeNeed.None, c => c.Encounter.ShoveDown(c), target: ActionTarget.None, refusal: c =>
                c.Unit.Memory.LastAction == "Maneuver" && c.Unit.Memory.Shoved is { IsOut: false, IsProne: false } ? null : "Ostatnią akcją musi być udany Shove."),

            // ---------- mnich ----------
            Feat("Knockback Strike", 2, StrikeNeed.Unarmed, c =>
            {
                ActionResult struck = c.Encounter.StrikeAction(c, StrikeSpec.Plain);
                if (c.Unit.Memory.LastStrike is not { Hit: true } || c.Target.IsOut || c.Unit.IsOut || c.Encounter.State != EncounterState.InProgress)
                    return struck;
                // Ta sama kara co przy ciosie, a Shove nie liczy się jako kolejny atak
                c.Unit.Actions.ForgetAttack();
                ActionResult shove = c.Encounter.Shove(c.Target, true);
                if (!shove.Success)
                    RegisterAttack(c.Unit);
                return shove.Success ? new ActionResult(true, struck.Message + " " + shove.Message) : struck;
            }, concentrate: true),
            Feat("Sleeper Hold", 1, StrikeNeed.None, c => c.Encounter.SleeperHold(c), target: ActionTarget.None, refusal: c => c.Unit.Held == null ? "Trzeba kogoś trzymać." : null),
            Feat("Cobra Envenom", 1, StrikeNeed.Stance, c =>
            {
                c.Unit.Memory.UsedThisFight.Add("Cobra Envenom");
                return c.Encounter.StrikeAction(c, StrikeSpec.Plain, r =>
                {
                    if (r.Hit)
                        Bleed(c.Target, $"{DiceOf(c.Strike)}d4", "poison");
                    return "";
                });
            }, refusal: c => c.Unit.Stance?.Feat != "Cobra Stance" ? "Potrzebna jest Cobra Stance." : OncePerFight(c, "Cobra Envenom")),

            // ---------- zmiany następnego zaklęcia ----------
            Spellshape("Courageous Advance"),
            Spellshape("Courageous Assault"),
            Spellshape("Defensive Coordination"),
            Spellshape("Divine Infusion"),
            Spellshape("Martyr"),
            Spellshape("Heroic Recovery"),
            Spellshape("Healing Transformation"),
            Spellshape("Thunderclap Spell"),
            Spellshape("Overwhelming Energy"),
            Spellshape("Widen Spell"),
            Spellshape("Mercy"),
            Spellshape("Cruelty"),
            new CombatAction
            {
                Name = "Quickened Casting", Requires = "Quickened Casting", Group = ActionGroup.Class, Cost = 0, Concentrate = true, Summary = FeatList.Summaries["Quickened Casting"],
                Refusal = c => c.Player.Core.UsedToday("Quickened Casting") > 0 ? "Raz na dzień." : null,
                Run = c =>
                {
                    c.Player.Core.UseToday("Quickened Casting");
                    return c.Encounter.Done($"{c.Unit.Name} przyspiesza następne zaklęcie.");
                }
            }
        ];

        private static int SneakFeet(Combatant unit) => unit.Knows("Swift Sneak") ? unit.SpeedFeet : unit.SpeedFeet / 2;

        // ---------- łotrzyk ----------

        private ActionResult UnderhandedAssault(ActionContext c)
        {
            MovePath path = PathNextTo(c.Unit, c.Target, SneakFeet(c.Unit));
            string stopped = MoveAlong(c.Unit, path.Squares, false);
            if (stopped != null || c.Unit.IsOut)
                return Done(stopped ?? $"{c.Unit.Name} pada w trakcie ruchu.");
            int bonus = SkillOf(c.Unit, SkillName.Stealth, c.Target) - 2;
            Check.Result roll = Check.Roll(bonus, 10 + c.Target.Perception);
            string text = $"{c.Unit.Name} podkrada się do {c.Target.Name}: {RollText(roll, bonus)}.";
            if (roll.Degree < DegreeOfSuccess.Success || StrikeRefusal(c.Unit, c.Target, c.Strike, true) != null)
                return Done(text);
            Write(text);
            return StrikeAction(c, new StrikeSpec { OffGuard = true });
        }

        private ActionResult ShoveDown(ActionContext c)
        {
            Combatant target = c.Unit.Memory.Shoved;
            c.Unit.Memory.Shoved = null;
            int bonus = SkillOf(c.Unit, SkillName.Athletics, target) + PenaltyFor(c.Unit, target, false, c.Unit.Actions.AttacksThisTurn);
            RegisterAttack(c.Unit);
            Check.Result roll = Check.Roll(bonus, ManeuverDc(target, SaveType.Reflex));
            string text = $"{c.Unit.Name} dociska {target.Name} do ziemi: {RollText(roll, bonus)}.";
            if (roll.Degree >= DegreeOfSuccess.Success)
                target.IsProne = true;
            if (roll.Degree == DegreeOfSuccess.CriticalSuccess)
                text += $" Obrażenia: {DealDamage(c.Unit, target, Dice.Roll(Dice.DiceSize.D6, 1), "bludgeoning")} (obuchowe).";
            else if (roll.Degree == DegreeOfSuccess.CriticalFailure)
                c.Unit.IsProne = true;
            ActionResult result = Done(text);
            AfterAttack();
            return result;
        }

        // Dodatkowe osłabienia z Debilitating Strike, zależne od rodzaju łotrzyka. Null oznacza zwykłe osłabienie.
        private string RacketDebilitation(PlayerCombatant rogue, Combatant target)
        {
            int turns = UntilNextTurnEnd(rogue);
            if (rogue.Knows("Precise Debilitations"))
            {
                ActiveEffect precise = Timed("Precise Debilitations", rogue, EffectEnd.SourceTurnEnd, turns);
                precise.Modifiers.Add(new EffectModifier("precise", [], 2));
                target.AddEffect(precise);
                return " Kolejne ciosy: +2k6.";
            }
            if (rogue.Knows("Vicious Debilitations") && rogue.Strikes.FirstOrDefault() is StrikeOption strike)
            {
                ActiveEffect vicious = Timed("Vicious Debilitations", rogue, EffectEnd.SourceTurnEnd, turns);
                vicious.Modifiers.Add(new EffectModifier("weak", [strike.DamageTypeOr(strike.Weapon.DamageType)], 5));
                target.AddEffect(vicious);
                return " Słabość 5 na tę broń.";
            }
            if (rogue.Knows("Tactical Debilitations") && !target.CannotReact)
            {
                target.AddEffect(new ActiveEffect { Name = "Tactical Debilitations", Source = rogue, End = EffectEnd.SourceTurnEnd, Turns = turns, NoReactions = true });
                return " Cel traci reakcje.";
            }
            return null;
        }

        // Obrażenia precyzyjne z featów, poza samym Sneak Attack
        private int ExtraPrecision(Combatant attacker, Combatant target, Equipment.Weapon weapon, StrikeResult result, ref string extras)
        {
            if (!QualifiesForSneakAttack(attacker, target, weapon))
                return 0;
            int dice = 0;
            if (result.SneakAttack && attacker == Current && attacker.Memory.Analyzed == target)
            {
                dice += 2 + Steps(attacker.Level, 11, 17);
                attacker.Memory.Analyzed = null;
                extras += " Analyze Weakness.";
            }
            if (!result.OffGuard && attacker.Knows("Sly Striker") && !attacker.Knows("Impossible Striker"))
                dice += attacker.SneakAttackDice >= 3 && attacker.Level >= 14 ? 2 : 1;
            if (target.Effects.Any(e => e.Source == attacker && e.Modifiers.Any(m => m.Kind == "precise")))
                dice += 2;
            return dice > 0 ? Dice.Roll(Dice.DiceSize.D6, dice) : 0;
        }

        // Sidestep: chybiony cios leci w innego wroga łotrzyka
        private void OfferSidestep(Combatant attacker, Combatant target, StrikeOption strike, StrikeSpec spec)
        {
            if (spec.IsReaction || attacker.Side == target.Side || !target.Knows("Sidestep") || !CanReact(target))
                return;
            Combatant other = _order.FirstOrDefault(o => o != target && o != attacker && o.Side != target.Side && !o.IsOut
                && BattleGrid.DistanceFeet(o, target) <= 5 && StrikeReach(attacker, o, strike).Refusal == null);
            if (other == null)
                return;
            int before = Math.Max(attacker.Actions.AttacksThisTurn - 1, 0);
            _pending.Enqueue(() =>
            {
                if (attacker.IsOut || other.IsOut || !CanReact(target))
                    return;
                target.Actions.UseReaction();
                (_, bool thrown, _) = StrikeReach(attacker, other, strike);
                StrikeResult moved = new() { Target = other, Strike = strike, Thrown = thrown };
                int bonus = attacker.AttackBonus(strike, thrown) + PenaltyFor(attacker, other, strike.Weapon.HasTrait<AgileTrait>(), before);
                ResolveAttack(attacker, other, strike, bonus, before, strike.Carried?.CurrentDamageType ?? strike.Weapon.DamageType, ReactionSpec, moved);
                Write($"Sidestep! {target.Name} przekierowuje cios. {moved.Summary}");
                AfterAttack();
            });
        }

        // Skutki trafienia, które zadało obrażenia
        private string AfterDamagingStrike(Combatant attacker, Combatant target, StrikeOption strike, bool critical, bool melee)
        {
            string text = SupportAfterHit(attacker, target, strike, critical, melee);
            if (critical && attacker.Knows("Brutal Beating") && !target.IsImmune("mental"))
            {
                Inflict(target, Condition.Frightened, 1);
                text += $" {target.Name}: strach {target.ConditionValue(Condition.Frightened)}.";
            }
            if (critical && attacker.Knows("Unbalancing Blow"))
                target.AddEffect(new ActiveEffect { Name = "Unbalancing Blow", Source = attacker, End = EffectEnd.SourceTurnEnd, Turns = UntilNextTurnEnd(attacker), OffGuardTo = attacker });
            if (attacker.Knows("Martial Performance"))
            {
                foreach (ActiveEffect song in _order.SelectMany(o => o.Effects).Where(e => e.Source == attacker && MartialSongs.Contains(e.Name) && !e.Extended).ToList())
                {
                    song.Turns++;
                    song.Extended = true;
                }
            }
            if (attacker is PlayerCombatant cleric && cleric.Knows("Replenishment of War") && IsFavored(cleric, strike.Weapon))
            {
                ActiveEffect blessing = Timed("Replenishment of War", attacker, EffectEnd.SourceTurnStart);
                int vigor = critical ? attacker.Level : attacker.Level / 2;
                blessing.Modifiers.Add(new EffectModifier("temp", [], vigor));
                ReplenishTarget(cleric, vigor).AddEffect(blessing);
            }
            if (critical && melee && target is PlayerCombatant druid && druid.Knows("Storm Retribution") && BattleGrid.DistanceFeet(attacker, target) <= 5)
                _pending.Enqueue(() => StormRetribution(druid, attacker));
            return text;
        }

        // ---------- mnich ----------

        private ActionResult SleeperHold(ActionContext c)
        {
            Combatant target = c.Unit.Held;
            int bonus = SkillOf(c.Unit, SkillName.Athletics, target) + PenaltyFor(c.Unit, target, false, c.Unit.Actions.AttacksThisTurn);
            RegisterAttack(c.Unit);
            Check.Result roll = Check.Roll(bonus, 10 + target.SaveBonus(SaveType.Fortitude));
            // Incapacitation: przeciw silniejszemu celowi wynik jest o stopień gorszy
            if (target.Level > c.Unit.Level)
                roll = roll with { Degree = Check.Shift(roll.Degree, -1) };
            string text = $"{c.Unit.Name} zaciska chwyt na {target.Name}: {RollText(roll, bonus)}.";
            if (roll.Degree == DegreeOfSuccess.CriticalSuccess)
                Afflict(target, c.Unit, "Sleeper Hold", Condition.Unconscious, 1, EffectEnd.SourceTurnStart, 10);
            else if (roll.Degree == DegreeOfSuccess.Success)
                Afflict(target, c.Unit, "Sleeper Hold", Condition.Clumsy, 1, EffectEnd.TargetTurnEnd, 1);
            return Done(text);
        }

        // Tangled Forest Stance: wróg w zasięgu, który chce odejść, musi zdać Reflex. Raz na akcję ruchu.
        private bool IsEntangled(Combatant mover)
        {
            if (mover.IsProne)
                return false;
            foreach (Combatant monk in _order.Where(m => m.Stance?.Feat == "Tangled Forest Stance" && m.Side != mover.EffectiveSide && !m.IsOut && !m.IsHelpless && !m.Has(Condition.Stunned)
                && BattleGrid.DistanceFeet(m, mover) <= 5))
            {
                if (!mover.Memory.Entangled.Add((monk, Round, mover.Actions.MainActions)))
                    continue;
                Check.Result roll = AbilitySave(monk, mover, SaveType.Reflex, DcOf(monk));
                Write($"{monk.Name} oplata {mover.Name}: {DegreeName(roll.Degree)}.");
                if (roll.Degree <= DegreeOfSuccess.Failure)
                    return true;
            }
            return false;
        }

        // ---------- broń bóstwa ----------

        private static bool IsFavored(PlayerCombatant unit, Equipment.Weapon weapon)
        {
            return unit.Build.Deity?.Weapons.Any(w => string.Equals(w.Replace("-", " "), weapon.Name, StringComparison.OrdinalIgnoreCase)) == true;
        }

        // Deadly Simplicity: prosta broń bóstwa ma kość o stopień większą
        private static Equipment.Weapon DamageWeapon(Combatant attacker, Equipment.Weapon weapon)
        {
            if (attacker is not PlayerCombatant { Form: null } cleric || !cleric.Knows("Deadly Simplicity") || weapon.Category is not (WeaponCategory.Simple or WeaponCategory.Unarmed) || !IsFavored(cleric, weapon))
                return weapon;
            Dice.DiceSize bigger = weapon.DamageDice switch
            {
                Dice.DiceSize.D4 => Dice.DiceSize.D6,
                Dice.DiceSize.D6 => Dice.DiceSize.D8,
                Dice.DiceSize.D8 => Dice.DiceSize.D10,
                _ => Dice.DiceSize.D12
            };
            return UnarmedAttacks.WithDie(weapon, bigger);
        }

        // ---------- zaklęcia ----------

        // Quickened Casting: sztuczka albo zaklęcie o co najmniej dwie rangi słabsze od najwyższego slotu
        private static bool IsQuickened(PlayerCombatant caster, Spell spell, int rank)
        {
            return caster.Memory.LastAction == "Quickened Casting" && !spell.IsFocus && (spell.IsCantrip || rank <= (caster.Level + 1) / 2 - 2);
        }

        // Widen Spell powiększa wybuch, stożek albo linię zaklęcia bez czasu trwania
        private SpellArea AreaOf(Spell spell, int rank, int actions)
        {
            SpellArea area = spell.AreaAt(rank, actions);
            bool widened = Widens(_casting != null ? _casting.Shape : Current?.Memory.LastAction);
            if (area == null || !widened || spell.Duration != null)
                return area;
            int more = area.Shape switch
            {
                "burst" => area.Feet >= 10 ? 5 : 0,
                "cone" or "line" => area.Feet <= 15 ? 5 : 10,
                _ => 0
            };
            return more == 0 ? area : new SpellArea { Shape = area.Shape, Feet = area.Feet + more };
        }

        // Selective Energy: do pięciu osób w obszarze Heal albo Harm nie jest objętych
        private static List<Combatant> Spared(Cast cast, List<Combatant> targets)
        {
            if (!cast.Caster.Knows("Selective Energy") || !FontSpells.Contains(cast.Spell))
                return targets;
            List<Combatant> unwanted = targets.Where(t => HealsTarget(cast.Spell, t) != (t.Side == cast.Caster.Side)).Take(5).ToList();
            return targets.Except(unwanted).ToList();
        }

        private static SpellDamage Empowered(Cast cast, SpellDamage part)
        {
            return cast.Spell == SpellList.Harm && cast.Caster.Knows("Harming Hands")
                ? new SpellDamage { Formula = part.Formula.Replace("d8", "d10"), Type = part.Type, Healing = part.Healing, Persistent = part.Persistent, AddsModifier = part.AddsModifier } : part;
        }

        // Overwhelming Energy: zaklęcie przebija odporność na energię do wysokości poziomu
        private int Overwhelm(Cast cast, Combatant unit, string type)
        {
            if (_casting?.Shape == "Surging Might" && type is "spirit" or "vitality" or "void")
                return Math.Min(unit.Resistance(type), cast.Caster.Level);
            return _casting?.Shape == "Overwhelming Energy" && type is "acid" or "cold" or "electricity" or "fire" or "sonic" ? Math.Min(unit.Resistance(type), cast.Caster.Level) : 0;
        }

        private static readonly string[] PerformanceTraits = ["auditory", "illusion", "linguistic", "sonic", "visual"];

        // Premie i kary do rzutu przeciw zaklęciu, które zależą od jego cech
        private int SpellSaveModifier(Combatant unit, Spell spell)
        {
            if (spell == null)
                return 0;
            int bonus = unit.Knows("Well-Versed") && spell.Traits.Any(PerformanceTraits.Contains) ? 1 : 0;
            if (spell.Traits.Contains("fear") && InDespair(unit))
                bonus--;
            return CasterSaveModifier(unit, spell, Math.Max(bonus, 0)) + Math.Min(bonus, 0);
        }

        private void AfterFailedSave(Combatant unit, Spell spell, Check.Result roll)
        {
            if (_casting == null || spell == null || _casting.Spell != spell || roll.Degree >= DegreeOfSuccess.Success)
                return;
            (roll.Degree == DegreeOfSuccess.Failure ? _casting.Failed : _casting.Overwhelmed).Add(unit);
            if (!spell.Traits.Contains("emotion"))
                return;
            Combatant bard = _order.FirstOrDefault(b => b.Side != unit.Side && b.Knows("Emotional Push") && CanReact(b));
            if (bard == null)
                return;
            bard.Actions.UseReaction();
            unit.AddEffect(new ActiveEffect { Name = "Emotional Push", Source = bard, End = EffectEnd.SourceTurnEnd, Turns = UntilNextTurnEnd(bard), OffGuardTo = bard, EndsWhenStruck = true });
            Write($"{bard.Name}: Emotional Push, {unit.Name} jest off-guard.");
        }

        // Featy, które działają same po rzuceniu
        private string AfterCasting(PlayerCombatant caster, Spell spell, SpellTrace trace)
        {
            string text = "";
            List<Combatant> hurt = trace.Hurt.Where(h => !h.IsOut).ToList();
            if (spell == SpellList.Heal)
            {
                foreach (Combatant undead in hurt.Where(h => h.IsUndead))
                {
                    if (caster.Knows("Cremate Undead"))
                        Bleed(undead, trace.Rank.ToString(), "fire");
                    if (!caster.Knows("Panic the Dead") || !trace.Failed.Contains(undead) && !trace.Overwhelmed.Contains(undead))
                        continue;
                    Inflict(undead, Condition.Frightened, 1);
                    if (trace.Overwhelmed.Contains(undead))
                        Afflict(undead, caster, "Panic the Dead", Condition.Fleeing, 1, EffectEnd.SourceTurnStart, 1);
                }
            }
            if (spell == SpellList.Harm)
            {
                if (caster.Knows("Sap Life") && !caster.IsUndead && trace.Hurt.Any(h => !h.IsUndead))
                    text += $" Sap Life: +{HealUnit(caster, trace.Rank)} HP.";
                if (caster.Knows("Void Siphon"))
                {
                    foreach (Combatant living in hurt.Where(h => !h.IsUndead && trace.Overwhelmed.Contains(h)))
                        Inflict(living, Condition.Drained, 1);
                }
            }
            if (spell.IsFocus && spell.Traits.Contains("cleric") && caster.Knows("Shield of Faith"))
            {
                AddModifier(caster, caster, "Shield of Faith", EffectEnd.SourceTurnStart, 1, "ac", 1, "status");
                text += " Shield of Faith: +1 do AC.";
            }
            if (spell.Traits.Contains("monk") && caster.Knows("Align Qi") && caster.Health.CurrentHp < caster.Health.MaxHp && CanReact(caster, evenRestrained: true) && caster.Memory.UsedThisFight.Add("Align Qi"))
            {
                caster.Actions.UseReaction();
                text += $" Align Qi: +{HealUnit(caster, caster.Level + caster.Core.AbilityModifier(AbilityScore.Wisdom))} HP.";
            }
            return text + AfterDevotedCasting(caster, spell, trace) + StirBlood(caster, spell, trace) + CasterShape(caster, trace.Shape, spell, trace) + Rush(caster, spell, trace);
        }

        // Dalszy ciąg ApplySpellshape
        private string ApplySupportShape(PlayerCombatant caster, string shape, Spell spell, SpellTrace trace)
        {
            Combatant healed = trace.Healed.Count == 1 && FontSpells.Contains(spell) ? trace.Healed[0] : null;
            switch (shape)
            {
                case "Courageous Assault" when spell.Name == "Courageous Anthem":
                    _pending.Enqueue(() => LeadAssault(caster, spell.Name));
                    return "";
                case "Courageous Advance" when spell.Name == "Courageous Anthem":
                    _pending.Enqueue(() => LeadAdvance(caster, spell.Name));
                    return "";
                case "Defensive Coordination" when spell.Name == "Rallying Anthem":
                    Combatant guard = Inspired(caster, spell.Name).FirstOrDefault(a => a.HasShield && !a.ShieldRaised);
                    caster.ShieldRaised |= caster.HasShield;
                    if (guard != null)
                    {
                        guard.Actions.UseReaction();
                        guard.ShieldRaised = true;
                    }
                    return $" Defensive Coordination: tarcze w górę{(guard != null ? $", {guard.Name} także" : "")}.";
                case "Divine Infusion" when healed != null:
                    int dice = 1 + Steps(trace.Rank, 5, 8);
                    ActiveEffect infusion = Timed(shape, caster, EffectEnd.TargetTurnEnd, healed == Current ? 2 : 1);
                    infusion.Modifiers.Add(new EffectModifier("dice", [], dice, Type: spell == SpellList.Harm ? "void" : "vitality", Die: 6));
                    healed.AddEffect(infusion);
                    return $" Divine Infusion: ciosy {healed.Name} +{dice}k6.";
                case "Heroic Recovery" when healed != null && spell == SpellList.Heal:
                    ActiveEffect heroic = Timed(shape, caster, EffectEnd.TargetTurnEnd, healed == Current ? 2 : 1);
                    heroic.Modifiers.Add(new EffectModifier("mod", ["speed"], 5, "status"));
                    heroic.Modifiers.Add(new EffectModifier("mod", ["attack", "damage"], 1, "status"));
                    healed.AddEffect(heroic);
                    if (!healed.IsOut && !healed.IsHeld)
                        healed.IsProne = false;
                    return $" Heroic Recovery: {healed.Name} wstaje do walki, +1 do ataków i obrażeń.";
                case "Martyr" when healed != null && healed != caster:
                    // Kapłan nie pada od własnej ofiary
                    int given = Math.Min(Dice.Roll(Dice.DiceSize.D8, trace.Rank), caster.Health.CurrentHp - 1);
                    if (given <= 0)
                        return "";
                    caster.Health.TakeDamage(given);
                    return $" Martyr: {caster.Name} oddaje {given} HP, {healed.Name} odzyskuje {HealUnit(healed, given, false)}.";
                case "Healing Transformation" when spell.BattleForm > 0 || spell.Traits.Contains("polymorph") && spell.AreaAt(trace.Rank, spell.Actions) == null:
                    Combatant changed = trace.Target ?? caster;
                    return $" Healing Transformation: {changed.Name} odzyskuje {HealUnit(changed, Dice.Roll(Dice.DiceSize.D6, trace.Rank))} HP.";
                case "Thunderclap Spell" when spell.HasSave && spell.Duration == null && (spell.Traits.Contains("electricity") || trace.Types.Contains("electricity")):
                    foreach (Combatant stunned in trace.Failed.Concat(trace.Overwhelmed).Where(u => !u.IsOut))
                        Afflict(stunned, caster, shape, Condition.Deafened, 1, EffectEnd.SourceTurnStart, 1);
                    foreach (Combatant thrown in trace.Overwhelmed.Where(u => !u.IsOut))
                        thrown.IsProne = true;
                    return trace.Failed.Count + trace.Overwhelmed.Count > 0 ? " Thunderclap Spell: grzmot ogłusza cele." : "";
                case "Mercy" when spell.Script == "lay-on-hands" && trace.Target?.Side == caster.Side:
                    return ShowMercy(caster, trace);
                case "Cruelty" when spell.Script == "touch-of-void" && trace.Target is { IsOut: false } cursed && cursed.Side != caster.Side:
                    int value = trace.Overwhelmed.Contains(cursed) ? 2 : trace.Failed.Contains(cursed) ? 1 : 0;
                    if (value == 0)
                        return "";
                    Afflict(cursed, caster, shape, Condition.Enfeebled, value, EffectEnd.SourceTurnStart, 10);
                    return $" Cruelty: {cursed.Name}, osłabienie {value}.";
                case "Greater Cruelty: niezdarność" or "Greater Cruelty: otępienie" when spell.Script == "touch-of-void" && trace.Target is { IsOut: false } victim && victim.Side != caster.Side:
                    int harm = trace.Overwhelmed.Contains(victim) ? 2 : trace.Failed.Contains(victim) ? 1 : 0;
                    if (harm == 0)
                        return "";
                    Condition hindrance = shape.EndsWith("niezdarność") ? Condition.Clumsy : Condition.Stupefied;
                    Afflict(victim, caster, "Greater Cruelty", hindrance, harm, EffectEnd.SourceTurnStart, 10);
                    return $" Greater Cruelty: {victim.Name}, {Conditions.DisplayName(hindrance)} {harm}.";
                default:
                    return DevotedShape(caster, shape, spell, trace);
            }
        }

        private static readonly Dictionary<string, Condition[]> GreaterMercies = new()
        {
            ["body"] = [Condition.Drained, Condition.Slowed],
            ["grace"] = [Condition.Immobilized, Condition.Slowed],
            ["mind"] = [Condition.Confused, Condition.Controlled, Condition.Slowed]
        };

        private static readonly Dictionary<string, Condition[]> Mercies = new()
        {
            ["body"] = [Condition.Blinded, Condition.Sickened, Condition.Enfeebled, Condition.Dazzled, Condition.Deafened],
            ["grace"] = [Condition.Paralyzed, Condition.Clumsy],
            ["mind"] = [Condition.Fleeing, Condition.Frightened, Condition.Stupefied]
        };

        // Uproszczenie: DC przeciwdziałania według poziomu championa, bo stany nie pamiętają DC źródła
        private string ShowMercy(PlayerCombatant champion, SpellTrace trace)
        {
            List<string> kinds = Mercies.Keys.Where(k => champion.Build.HasRoll("mercy:" + k)).ToList();
            Condition? found = kinds.SelectMany(k => Mercies[k].Concat(champion.Knows("Greater Mercy") ? GreaterMercies[k] : [])).Where(trace.Target.Has).Select(c => (Condition?)c).FirstOrDefault();
            bool held = found == null && kinds.Contains("grace") && trace.Target.IsHeld;
            bool sick = found == null && !held && champion.Knows("Affliction Mercy") && trace.Target.Afflictions.Count > 0;
            if (found == null && !held && !sick)
                return "";
            Check.Result roll = Check.Roll(champion.SpellAttack, LevelDc(champion.Level));
            if (roll.Degree < DegreeOfSuccess.Success)
                return " Mercy: nie udaje się zdjąć stanu.";
            if (held)
                trace.Target.BreakHold();
            else if (sick)
                CurePoison(trace.Target);
            else
                trace.Target.ClearCondition(found.Value);
            return $" Mercy: {trace.Target.Name} pozbywa się: {(held ? "pochwycenie" : sick ? "trucizna" : Conditions.DisplayName(found.Value))}.";
        }

        // ---------- bard ----------

        private IEnumerable<Combatant> Inspired(Combatant bard, string song)
        {
            return _order.Where(a => a != bard && a.Side == bard.Side && CanReact(a) && a.Effects.Any(e => e.Name == song));
        }

        private void LeadAssault(Combatant bard, string song)
        {
            bool shared = false;
            foreach (Combatant ally in Inspired(bard, song).ToList())
            {
                Combatant foe = _order.Where(o => CanAttack(ally, o) && ReadyMeleeStrike(ally, o) != null).OrderBy(o => o.Health.CurrentHp).FirstOrDefault();
                if (foe == null)
                    continue;
                bool critical = ReactionStrike(ally, foe, "Courageous Assault") is { Hit: true, Critical: true };
                // Shared Assault: krytyk porywa jeszcze jednego sojusznika, ale już nie trzeciego
                if (!critical || shared || !bard.Knows("Shared Assault"))
                    return;
                shared = true;
            }
        }

        private void LeadAdvance(Combatant bard, string song)
        {
            foreach (Combatant ally in Inspired(bard, song).Where(a => !a.IsProne && !a.CannotMove).ToList())
            {
                Combatant foe = NearestVisibleFoe(ally, 1000);
                if (foe == null || BattleGrid.DistanceFeet(ally, foe) <= 5 || PathNextTo(ally, foe, ally.SpeedFeet) is not MovePath path)
                    continue;
                ally.Actions.UseReaction();
                Write(MoveAlong(ally, path.Squares, false) ?? $"Courageous Advance! {ally.Name} rusza na {foe.Name}: {path.CostFeet} stóp.");
                RefreshAreas();
                return;
            }
        }

        // ---------- kapłan i druid ----------

        // Rapid Response: kapłan biegnie do powalonego sojusznika
        private void RushToFallen(Combatant fallen)
        {
            foreach (Combatant cleric in _order.Where(c => c != fallen && c.Side == fallen.Side && c.Knows("Rapid Response")).ToList())
            {
                _pending.Enqueue(() =>
                {
                    if (!CanReact(cleric) || cleric.IsProne || cleric.CannotMove || !fallen.IsOut || BattleGrid.DistanceFeet(cleric, fallen) <= 5
                        || PathNextTo(cleric, fallen, cleric.SpeedFeet + 10) is not MovePath path)
                        return;
                    cleric.Actions.UseReaction();
                    Write(MoveAlong(cleric, path.Squares, false) ?? $"Rapid Response! {cleric.Name} biegnie do {fallen.Name}.");
                    RefreshAreas();
                });
            }
        }

        private void StormRetribution(PlayerCombatant druid, Combatant attacker)
        {
            Spell surge = SpellList.Named("Tempest Surge");
            List<int> ranks = druid.Core.CastingRanks(surge, druid.ClassStats);
            if (attacker.IsOut || druid.Form != null || ranks.Count == 0 || !CanReact(druid))
                return;
            druid.Actions.UseReaction();
            druid.Core.ConsumeSlot(surge, ranks[0], druid.ClassStats);
            Cast cast = new() { Caster = druid, Spell = surge, Rank = ranks[0], Actions = surge.Actions, Point = attacker.Position, Attack = druid.SpellAttack, Dc = druid.SpellDc, Zone = surge.Zone };
            SpellTrace trace = new() { Spell = surge, Rank = ranks[0], Target = attacker };
            SpellTrace outer = _casting;
            _casting = trace;
            string text = Resolve(cast, attacker);
            _casting = outer;
            int feet = trace.Overwhelmed.Contains(attacker) ? 10 : trace.Failed.Contains(attacker) ? 5 : 0;
            if (feet > 0 && !attacker.IsOut)
                text += PushText(druid, attacker, feet);
            Write("Storm Retribution! " + text);
            AfterAttack();
        }

        // ---------- champion ----------

        private bool InDespair(Combatant unit)
        {
            return _order.Any(c => c.Side != unit.Side && !c.IsOut && c.Knows("Aura of Despair") && BattleGrid.DistanceFeet(c, unit) <= ChampionAura(c));
        }

        // Aura of Courage: strach sojuszników słabnie na końcu tury championa
        private void EncourageAllies(Combatant champion)
        {
            if (champion.IsOut || !champion.Knows("Aura of Courage"))
                return;
            foreach (Combatant ally in _order.Where(a => a != champion && a.Side == champion.Side && !a.IsOut && BattleGrid.DistanceFeet(a, champion) <= ChampionAura(champion)))
                ally.SetLingering(Condition.Frightened, Math.Max(ally.LingeringValue(Condition.Frightened) - 1, 0));
        }

        private static bool CanBlock(Combatant unit)
        {
            return unit.ShieldRaised && unit.HasShield && unit.HasShieldBlock && !unit.CannotReact && !unit.IsOut && (unit.Actions.Reaction > 0 || unit.ExtraBlockReady);
        }

        // Tarczą zasłania się cel albo stojący obok niego sojusznik z Shield Warden
        private Combatant BlockerFor(Combatant target)
        {
            return CanBlock(target) ? target
                : _order.FirstOrDefault(a => a != target && a.Side == target.Side && a.Knows("Shield Warden") && CanBlock(a) && BattleGrid.DistanceFeet(a, target) <= 5);
        }

        // ---------- łowca i inicjatywa ----------

        // Monster Hunter: przy krytycznie udanym rozpoznaniu cała drużyna dostaje +1 do następnego ataku
        private string StudyPrey(Combatant ranger, Combatant prey)
        {
            if (CompanionOf(ranger) is CompanionCombatant pet)
            {
                pet.Memory.Prey = prey;
                pet.Memory.MorePrey.Clear();
                pet.Memory.MorePrey.AddRange(ranger.Memory.MorePrey);
            }
            if (!ranger.Knows("Monster Hunter") || !ranger.Memory.UsedThisFight.Add("monster-hunter:" + _order.IndexOf(prey)))
                return "";
            int bonus = Math.Max(SkillOf(ranger, SkillName.Nature, prey), SkillOf(ranger, SkillName.Society, prey));
            Check.Result roll = Check.Roll(bonus, LevelDc(prey.Level));
            if (roll.Degree >= DegreeOfSuccess.Success)
                ranger.Memory.Identified.Add(prey);
            if (roll.Degree < (ranger.Knows("Master Monster Hunter") ? DegreeOfSuccess.Success : DegreeOfSuccess.CriticalSuccess))
                return $" Monster Hunter: {DegreeName(roll.Degree)}.";
            foreach (Combatant ally in _order.Where(a => a.Side == ranger.Side && !a.IsOut))
            {
                ActiveEffect lesson = new() { Name = "Monster Hunter", Source = ranger, End = EffectEnd.SourceTurnStart, Turns = 10, SingleUse = true };
                lesson.Modifiers.Add(new EffectModifier("mod", ["attack"], ranger.Knows("Legendary Monster Hunter") ? 2 : 1, "circumstance"));
                ally.AddEffect(lesson);
                if (ranger.Knows("Monster Warden"))
                    ally.AddEffect(new ActiveEffect { Name = WardenName, Source = prey, End = EffectEnd.Never });
            }
            return $" Monster Hunter: drużyna ma +{(ranger.Knows("Legendary Monster Hunter") ? 2 : 1)} do następnego ataku.";
        }

        private void PrepareClassFeats()
        {
            foreach (PlayerCombatant unit in _order.OfType<PlayerCombatant>())
            {
                if (unit.Knows("Emblazon Armament"))
                    AddModifier(unit, unit, "Emblazon Armament", EffectEnd.Never, 0, "damage", 1, "status");
                if (unit.Knows("Divine Health"))
                    AddModifier(unit, unit, "Divine Health", EffectEnd.Never, 0, "saves.poison", 2, "status");
                if (!unit.Knows("Scout's Warning"))
                    continue;
                foreach (Combatant ally in _order.Where(a => a != unit && a.Side == unit.Side))
                {
                    ActiveEffect warning = Timed("Scout's Warning", unit, EffectEnd.SourceTurnStart);
                    warning.Modifiers.Add(new EffectModifier("initiative", [], 1));
                    ally.AddEffect(warning);
                }
            }
        }

        private void HuntFavoredPrey(Combatant ranger)
        {
            if (!ranger.Knows("Favored Prey") || !ranger.Knows("Hunt Prey"))
                return;
            // Uproszczenie: dane nie zapisują wybranego rodzaju, więc działa każdy z listy
            Combatant prey = Watchers(ranger).OfType<MonsterCombatant>().Where(m => m.Statblock.Traits.Any(t => t is "animal" or "beast" or "dragon" or "fungus" or "plant") && Grid.HasLineOfSight(ranger, m))
                .OrderBy(m => BattleGrid.DistanceFeet(m, ranger)).FirstOrDefault();
            if (prey == null)
                return;
            SetPrey(ranger, prey);
            Write($"Favored Prey! {ranger.Name} wybiera zdobycz: {PreyNames(ranger)}.{StudyPrey(ranger, prey)}");
        }
    }
}
