using System;
using System.Collections.Generic;
using System.Linq;
using Tracefinder.Character;
using Tracefinder.Gameplay;
using Tracefinder.Items;

namespace Tracefinder.Combat
{
    // Zdolności potworów z Monster Core: zionięcia, zaklęcia, chwyty po trafieniu, aury i regeneracja.
    public partial class Encounter
    {
        // ---------- początek tury ----------

        private void StartMonsterTurn(MonsterCombatant monster)
        {
            monster.StartTurn();
            if (monster.Statblock.Regeneration <= 0)
                return;
            if (monster.RegenerationStopped)
            {
                monster.RegenerationStopped = false;
                return;
            }
            if (HealUnit(monster, monster.Statblock.Regeneration, false) is int healed && healed > 0)
                Write($"{monster.Name} regeneruje {healed} HP.");
        }

        // Uproszczenie: aura działa na początku tury celu, a nie od razu po wejściu w nią
        private void EnterMonsterAuras(Combatant unit)
        {
            foreach (MonsterCombatant monster in _order.OfType<MonsterCombatant>().Where(m => !m.IsOut && m.EffectiveSide != unit.Side).ToList())
            {
                foreach (MonsterAura aura in monster.Statblock.Auras)
                {
                    if (unit.IsOut || monster.Withstood(aura, unit) || BattleGrid.DistanceFeet(monster, unit) > aura.Feet)
                        continue;
                    bool fear = aura.Name == "Frightful Presence";
                    if (unit.HasImmunity(fear ? "fear-effects" : "olfactory") || fear && unit.HasImmunity("mental"))
                        continue;
                    DegreeOfSuccess degree = AbilitySave(monster, unit, aura.Save, aura.Dc, false, fear ? ["fear", "mental"] : []).Degree;
                    string effect = fear ? Terrify(unit, degree) : Sicken(monster, unit, degree);
                    // Strach działa raz na walkę, a na odór uodparnia dopiero udany rzut
                    if (fear || degree >= DegreeOfSuccess.Success)
                        monster.Withstand(aura, unit);
                    Write($"{unit.Name} wobec {aura.Name} ({monster.Name}, DC {aura.Dc}): {DegreeName(degree)}{effect}.");
                }
            }
        }

        private static string Terrify(Combatant unit, DegreeOfSuccess degree)
        {
            int value = degree switch { DegreeOfSuccess.CriticalSuccess => 0, DegreeOfSuccess.Success => 1, DegreeOfSuccess.Failure => 2, _ => 4 };
            if (value == 0)
                return "";
            Inflict(unit, Condition.Frightened, value);
            return $", strach {unit.LingeringValue(Condition.Frightened)}";
        }

        private string Sicken(Combatant source, Combatant unit, DegreeOfSuccess degree)
        {
            if (degree >= DegreeOfSuccess.Success)
                return "";
            Inflict(unit, Condition.Sickened, 1);
            if (degree == DegreeOfSuccess.CriticalFailure)
                Afflict(unit, source, "Stench", Condition.Slowed, 1, EffectEnd.TargetTurnEnd, 1);
            return degree == DegreeOfSuccess.CriticalFailure ? ", mdłości 1 i spowolnienie 1" : ", mdłości 1";
        }

        // ---------- obrażenia ----------

        // Ferocity: reakcja, trzy razy w walce potwór zostaje z 1 HP
        private int EndureBlow(Combatant target, int lost)
        {
            if (target is not MonsterCombatant { Statblock.Ferocity: true } monster || lost < monster.Health.CurrentHp || monster.FerocityUses >= 3 || !CanReact(monster))
                return lost;
            monster.FerocityUses++;
            monster.Actions.UseReaction();
            Write($"{monster.Name}: Ferocity, zostaje z 1 HP.");
            return monster.Health.CurrentHp - 1;
        }

        private static void InterruptRegeneration(Combatant target, string type)
        {
            if (target is MonsterCombatant monster && monster.Statblock.RegenerationStoppedBy.Any(s => DamageTypes.Covers(s, type)))
                monster.RegenerationStopped = true;
        }

        // Dodatkowe obrażenia przy trafieniu; Sneak Attack i Pack Attack są w statblocku
        private int MonsterStrikeDamage(MonsterCombatant monster, Combatant target, StrikeOption strike, StrikeResult result, List<DamagePart> typed, ref string extras)
        {
            typed.AddRange(strike.Monster.Extra.Where(e => !e.Persistent).Select(e => new DamagePart(DiceFormula.Roll(e.Formula), e.Type)));
            int bonus = 0;
            (int dice, int die) = monster.Statblock.SneakAttack;
            if (dice > 0 && result.OffGuard && !target.HasImmunity("precision"))
            {
                bonus += Dice.Roll(Dice.SizeOf(die), dice);
                result.SneakAttack = true;
                extras += " Sneak Attack.";
            }
            if (monster.Statblock.PackAttack != null && _order.Count(c => c != monster && !c.IsOut && c.Side == monster.Side && BattleGrid.DistanceFeet(c, target) <= 5) >= 2)
            {
                bonus += DiceFormula.Roll(monster.Statblock.PackAttack);
                extras += " Pack Attack.";
            }
            if (target.HeldBy == monster)
                bonus += monster.Knack("mauler") ?? 0;
            return bonus;
        }

        private string MonsterStrikeEffects(MonsterCombatant monster, Combatant target, StrikeOption strike, StrikeResult result)
        {
            if (!result.Hit)
                return "";
            string text = "";
            if (result.Critical && monster.Statblock.RechargesOnCritical && monster.RechargeAll())
                text += " Draconic Momentum: zionięcie gotowe.";
            if (target.IsOut)
                return text;
            foreach (MonsterDamage fire in strike.Monster.Extra.Where(e => e.Persistent))
            {
                if (Ignite(target, fire.Formula, fire.Type))
                    text += $" Obrażenia ciągłe ({DamageTypes.DisplayName(fire.Type)}).";
            }
            if (strike.Monster.Poison is Consumable poison && result.HitForDamage)
                text += ExposeTo(monster, target, poison, poison.Dc);
            if (monster.Knack("sinful-bite") != null && strike.Name == "Jaws")
                text += SinfulBite(monster, target);
            if (monster == Current && strike.Monster.Effects.Count > 0)
                monster.FollowUp = (target, strike.Monster.Effects[0]);
            monster.RendTarget = strike.Name == monster.Statblock.Rend ? (target, monster.RendTarget.Target == target ? monster.RendTarget.Hits + 1 : 1, strike) : default;
            return text;
        }

        // ---------- Grab, Knockdown, Push ----------

        // Improved działa za darmo, zwykła wersja kosztuje akcję
        public string FollowUpRefusal()
        {
            if (Current is not MonsterCombatant { FollowUp.Target: { } target } monster || target.IsOut)
                return "Brak trafienia, po którym można to zrobić.";
            if (!monster.FollowUp.Effect.StartsWith("improved") && !monster.Actions.CanUseMainAction(1))
                return "Za mało akcji.";
            if (target.Size > monster.Size + 1)
                return "Cel jest za duży.";
            return monster.FollowUp.Effect.EndsWith("grab") && target.HeldBy == monster ? "Cel jest już pochwycony." : null;
        }

        public ActionResult UseFollowUp()
        {
            if (FollowUpRefusal() is string refusal)
                return new ActionResult(false, refusal);
            MonsterCombatant monster = (MonsterCombatant)Current;
            (Combatant target, string effect) = monster.FollowUp;
            monster.FollowUp = default;
            if (!effect.StartsWith("improved"))
                monster.Actions.UseMainAction(1);

            string kind = effect.Replace("improved-", "");
            int bonus = monster.AthleticsBonus;
            Check.Result roll = Check.Roll(bonus, ManeuverDc(target, kind == "knockdown" ? SaveType.Reflex : SaveType.Fortitude));
            bool critical = roll.Degree == DegreeOfSuccess.CriticalSuccess;
            string extras = "";
            if (roll.Degree >= DegreeOfSuccess.Success)
            {
                switch (kind)
                {
                    case "grab":
                        monster.Hold(target, critical);
                        extras = critical ? $" {target.Name}: skrępowanie." : $" {target.Name}: pochwycenie.";
                        break;
                    case "knockdown":
                        target.IsProne = true;
                        if (critical)
                            extras = $" Obrażenia: {DealDamage(monster, target, Dice.Roll(Dice.DiceSize.D6, 1), "bludgeoning")} (obuchowe).";
                        break;
                    default:
                        extras = $" Odepchnięcie: {PushAway(monster, target, critical ? 10 : 5)} stóp.";
                        break;
                }
            }
            ActionResult result = Done(ManeuverSummary(monster, kind switch { "grab" => "chwyta", "knockdown" => "przewraca", _ => "odpycha" }, target, roll, bonus, extras));
            AfterAttack();
            // Fast Swallow: reakcja zaraz po chwycie
            if (kind == "grab" && target.HeldBy == monster && monster.Statblock.Swallow is { Fast: true } && CanReact(monster) && SwallowRefusal(true) == null)
                return UseSwallow(true);
            return result;
        }

        // Trzymany cel zostaje w uścisku na kolejną turę, bez testu
        public string KeepHoldRefusal()
        {
            return Current is MonsterCombatant { Held: { } held } monster && held.HoldTurnsLeft <= 1 && monster.Strikes.Any(s => s.Monster.Effects.Any(e => e.EndsWith("grab")))
                ? null : "Nie ma czego przedłużać.";
        }

        public ActionResult KeepHold()
        {
            if (CheckCanAct(1) is ActionResult refused)
                return refused;
            if (KeepHoldRefusal() is string refusal)
                return new ActionResult(false, refusal);
            MonsterCombatant monster = (MonsterCombatant)Current;
            Combatant held = monster.Held;
            monster.Actions.UseMainAction(1);
            held.HoldTurnsLeft = 2;
            return Done($"{monster.Name} nie puszcza {held.Name}.");
        }

        public string ConstrictRefusal()
        {
            if (Current is not MonsterCombatant { Held: not null, Statblock.Constrict.Formula: not null } monster)
                return "Nie ma kogo zgnieść.";
            return monster.HasConstricted ? "Raz na turę." : null;
        }

        public ActionResult UseConstrict()
        {
            if (CheckCanAct(1) is ActionResult refused)
                return refused;
            if (ConstrictRefusal() is string refusal)
                return new ActionResult(false, refusal);
            MonsterCombatant monster = (MonsterCombatant)Current;
            Combatant held = monster.Held;
            monster.Actions.UseMainAction(1);
            monster.HasConstricted = true;
            (string formula, string type, int dc) = monster.Statblock.Constrict;
            DegreeOfSuccess degree = AbilitySave(monster, held, SaveType.Fortitude, dc).Degree;
            int dealt = DealDamage(monster, held, (int)(DiceFormula.Roll(formula) * BasicMultiplier(degree)), type);
            ActionResult result = Done($"{monster.Name}: Constrict, {held.Name} (DC {dc}) {DegreeName(degree)}, obrażenia: {dealt}.");
            AfterAttack();
            return result;
        }

        // Rend: po dwóch trafieniach tym samym atakiem w ten sam cel jego obrażenia wchodzą jeszcze raz
        public string RendRefusal() => Current is MonsterCombatant { RendTarget: { Hits: >= 2, Target.IsOut: false } } ? null : "Rend wymaga dwóch trafień z rzędu.";

        public ActionResult UseRend()
        {
            if (CheckCanAct(1) is ActionResult refused)
                return refused;
            if (RendRefusal() is string refusal)
                return new ActionResult(false, refusal);
            MonsterCombatant monster = (MonsterCombatant)Current;
            (Combatant target, _, StrikeOption strike) = monster.RendTarget;
            monster.RendTarget = default;
            monster.Actions.UseMainAction(1);
            List<DamagePart> parts = [new DamagePart(Damage.Roll(strike.Weapon, monster.DamageBonus(strike, false), DegreeOfSuccess.Success), strike.DamageTypeOr(strike.Weapon.DamageType))];
            parts.AddRange(strike.Monster.Extra.Where(e => !e.Persistent).Select(e => new DamagePart(DiceFormula.Roll(e.Formula), e.Type)));
            int dealt = DealDamage(monster, target, parts);
            ActionResult result = Done($"{monster.Name}: Rend, {target.Name} traci {dealt} HP.");
            AfterAttack();
            return result;
        }

        // Draconic Frenzy: trzy ataki za dwie akcje, zwykła kara MAP
        private List<StrikeOption> FrenzyStrikes(MonsterCombatant monster, Combatant target)
        {
            return monster.Statblock.Frenzy
                .SelectMany(f => Enumerable.Repeat(monster.Strikes.FirstOrDefault(s => s.Name == f.Strike), f.Count)).Where(s => s != null && StrikeReach(monster, target, s).Refusal == null).ToList();
        }

        public ActionResult UseFrenzy(Combatant target)
        {
            if (CheckCanAct(2) is ActionResult refused)
                return refused;
            if (Current is not MonsterCombatant monster || monster.Statblock.Frenzy.Count == 0)
                return new ActionResult(false, "Ta jednostka nie ma takiej zdolności.");
            List<StrikeOption> strikes = FrenzyStrikes(monster, target);
            if (strikes.Count < 2)
                return new ActionResult(false, "Cel jest poza zasięgiem.");
            monster.Actions.UseMainAction(2);
            ActionResult last = null;
            foreach (StrikeOption strike in strikes)
            {
                if (State != EncounterState.InProgress || monster.IsOut || target.IsOut || StrikeReach(monster, target, strike).Refusal != null)
                    break;
                last = FinishStrike(monster, MakeStrike(monster, target, strike, StrikeSpec.Plain), " (Draconic Frenzy)");
            }
            return last;
        }

        // ---------- zionięcia i zaklęcia ----------

        // Najlepsze miejsce dla obszaru: jak najwięcej wrogów, jak najmniej swoich. Null, gdy nikogo nie trafi.
        private (GridPos Point, int Score)? BestAim(Combatant unit, Spell spell, int rank, int actions)
        {
            (GridPos Point, int Score)? best = null;
            SpellArea area = spell.AreaAt(rank, actions);
            IEnumerable<GridPos> aims = area.Shape == "emanation" ? [unit.Position] : _order.Where(c => CanAttack(unit, c)).Select(AimCell);
            foreach (GridPos aim in aims.ToList())
            {
                if (area.Shape != "emanation" && SpellPointRefusal(spell, aim, rank, actions) != null)
                    continue;
                HashSet<GridPos> cells = SpellCells(spell, aim, rank, actions);
                int score = 0;
                foreach (Combatant other in _order.Where(c => !c.IsOut && c.IsIn(cells) && Includes(spell, unit, c)))
                    score += CanAttack(unit, other) ? 2 : -3;
                if (score > 0 && (best == null || score > best.Value.Score))
                    best = (aim, score);
            }
            return best;
        }

        public MonsterBurst ReadyBurst(out GridPos point)
        {
            point = default;
            if (Current is not MonsterCombatant monster)
                return null;
            foreach (MonsterBurst burst in monster.Statblock.Bursts.Where(b => monster.CooldownOf(b) == 0 && monster.Actions.CanUseMainAction(b.Effect.Actions)))
            {
                if (BestAim(monster, burst.Effect, 1, burst.Effect.Actions) is not (GridPos aim, _))
                    continue;
                point = aim;
                return burst;
            }
            return null;
        }

        public ActionResult UseBurst(MonsterBurst burst, GridPos point)
        {
            Spell spell = burst.Effect;
            if (CheckCanAct(spell.Actions) is ActionResult refused)
                return refused;
            if (Current is not MonsterCombatant monster || monster.CooldownOf(burst) > 0)
                return new ActionResult(false, $"{spell.Name} nie jest jeszcze gotowe.");
            monster.Actions.UseMainAction(spell.Actions);
            int recharge = burst.Recharge.Contains('d') ? DiceFormula.Roll(burst.Recharge) : int.Parse(burst.Recharge);
            monster.StartCooldown(burst, recharge);
            Cast cast = new() { Caster = monster, Spell = spell, Rank = Math.Max((monster.Level + 1) / 2, 1), Actions = spell.Actions, Point = point, Dc = burst.Dc, InArea = true };
            Perform(monster, null, point, DeedKind.Spell, spell.Damage?.FirstOrDefault()?.Type);
            List<string> texts = SpellTargets(cast, null).Select(o => SpellSave(cast, o)).ToList();
            ActsHostile(monster);
            ActionResult result = Done($"{monster.Name}: {spell.Name} (DC {burst.Dc}): {(texts.Count > 0 ? string.Join("; ", texts) : "nikt nie jest w obszarze")}.");
            AfterAttack();
            return result;
        }

        // Najsilniejsze zaklęcie, które ma teraz sens. Sztuczki są na wypadek, gdy nie ma kogo uderzyć.
        public MonsterSpell ReadySpell(Combatant foe, bool cantripsToo, out GridPos point)
        {
            point = default;
            if (Current is not MonsterCombatant monster || monster.HasCast)
                return null;
            foreach (MonsterSpell known in monster.Statblock.Spells.Where(s => monster.CanCast(s) && (cantripsToo || !s.Spell.IsCantrip)))
            {
                Spell spell = known.Spell;
                if (!monster.Actions.CanUseMainAction(spell.Actions) || foe.Effects.Any(e => e.Spell == spell))
                    continue;
                if (spell.AreaAt(known.Rank, spell.Actions) != null)
                {
                    if (BestAim(monster, spell, known.Rank, spell.Actions) is not (GridPos aim, _))
                        continue;
                    point = aim;
                    return known;
                }
                if (SpellTargetRefusal(spell, foe, known.Rank, spell.Actions) != null)
                    continue;
                point = AimCell(foe);
                return known;
            }
            return null;
        }

        public ActionResult CastMonsterSpell(MonsterSpell known, GridPos point)
        {
            Spell spell = known.Spell;
            if (CheckCanAct(spell.Actions) is ActionResult refused)
                return refused;
            if (Current is not MonsterCombatant monster || !monster.CanCast(known))
                return new ActionResult(false, $"Brak użyć {spell.Name}.");
            Combatant target = spell.AreaAt(known.Rank, spell.Actions) == null ? UnitAt(point) : null;
            monster.Actions.UseMainAction(spell.Actions);
            monster.SpendSpell(known);
            string interrupted = CastingInterrupted(monster, spell) ?? Counterspell(monster, spell, known.Rank, known.Dc);
            if (interrupted == null)
            {
                Cast cast = new()
                {
                    Caster = monster, Spell = spell, Rank = known.Rank, Actions = spell.Actions, Point = point,
                    Attack = known.Attack + monster.Bonus("spell"), Dc = known.Dc + monster.Bonus("spell"), Zone = spell.Zone
                };
                Perform(monster, target, point, DeedKind.Spell, spell.Damage?.FirstOrDefault()?.Type, spell.IsHostile);
                string summary = Resolve(cast, target);
                ActsHostile(monster);
                Write(summary);
                interrupted = null;
                AfterAttack();
                return new ActionResult(true, summary);
            }
            ActionResult lost = Done(interrupted);
            AfterAttack();
            return lost;
        }

        // ---------- ocena ataku ----------

        // Spodziewane obrażenia ataku razem z karą MAP; potwór wybiera nimi między pazurami a szczękami
        public static double ExpectedDamage(Combatant attacker, Combatant target, StrikeOption strike, bool thrown)
        {
            int bonus = attacker.AttackBonus(strike, thrown) + PenaltyFor(attacker, target, strike.Weapon.HasTrait<AgileTrait>(), attacker.Actions.AttacksThisTurn);
            double hit = Math.Clamp((21 + bonus - target.ArmorClass) / 20.0, 0.05, 0.95);
            double critical = Math.Clamp((11 + bonus - target.ArmorClass) / 20.0, 0.05, 0.95);
            double damage = DiceOf(strike) * (Dice.NumerOfSides(strike.Weapon.DamageDice) + 1) / 2.0 + attacker.DamageBonus(strike, thrown);
            if (strike.Monster != null)
                damage += strike.Monster.Extra.Sum(e => DiceFormula.Average(e.Formula)) + (strike.Monster.Poison != null ? 3 : 0) + (strike.Monster.Effects.Count > 0 ? 2 : 0);
            return (hit + critical) * damage;
        }
    }
}
