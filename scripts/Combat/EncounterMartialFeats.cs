using System;
using System.Collections.Generic;
using System.Linq;
using Tracefinder.Character;
using Tracefinder.Gameplay;
using Tracefinder.Items;

namespace Tracefinder.Combat
{
    // Trzecia partia featów klas walczących, do 10 poziomu: reakcje, szarże, manewry i finiszery.
    // Źródło: dane Foundry, packs/pf2e/feats. Premie stałe podpięte są w miejscach, których dotyczą.
    public partial class Encounter
    {
        private const string InviteName = "Come and Get Me";
        private const string WardenName = "Monster Warden";
        private const string AntagonizeName = "Antagonize";
        private const string ClarityKind = "clarity";
        private const string AimKind = "bullseye";
        private const int ScentFeet = 30;
        private const int SprintStrides = 5;

        // Kto właśnie wykonuje cios z Cleave: jego kolejne ofiary nie kosztują reakcji
        private Combatant _cleaving;
        private bool _twinHits; // oba ciosy ostatniej pary zraniły cel

        // ---------- katalog ----------

        private static CombatAction[] MartialFeats() =>
        [
            // ---------- wojownik ----------
            Feat("Barreling Charge", 2, StrikeNeed.Melee, c => c.Encounter.BarrelingCharge(c), flourish: true, range: 1000, refusal: c =>
                c.Unit.IsProne || c.Unit.CannotMove ? "Ta jednostka nie może się teraz ruszyć."
                : c.Target == null || c.Encounter.StrikeRefusal(c.Unit, c.Target, c.Strike, true) == null || c.Encounter.BarrelPath(c) != null ? null : "Nie da się dobiec do tego celu."),
            Feat("Sudden Leap", 2, StrikeNeed.Melee, c => c.Encounter.SuddenLeap(c), range: 1000, refusal: c =>
                c.Unit.IsProne || c.Unit.CannotMove ? "Ta jednostka nie może teraz skoczyć."
                : c.Target == null || c.Encounter.LeapLanding(c) != null ? null : "Nie da się tam doskoczyć."),
            Feat("Disarming Twist", 1, StrikeNeed.OneHanded, c => c.Encounter.StrikeAction(c, new StrikeSpec { AttackModifier = c.Unit.Stance?.Feat == "Disarming Stance" ? 1 : 0 }, r =>
            {
                if (r.Degree == DegreeOfSuccess.Failure && r.Roll != null)
                    c.Encounter.Afflict(c.Target, c.Unit, "Disarming Twist", Condition.OffGuard, 1, EffectEnd.SourceTurnEnd, 1);
                if (!r.Hit || c.Target.IsOut || c.Target.DisarmedWeaponDropped)
                    return "";
                (string refusal, Equipment.Weapon weapon, CarriedWeapon carried) = DisarmTargetWeapon(c.Target);
                return refusal != null ? "" : LoosenGrip(c.Target, weapon, carried, r.Critical);
            }), press: true),
            Feat("Flinging Charge", 2, StrikeNeed.Any, c => c.Encounter.FlingingCharge(c), flourish: true, range: 1000, refusal: c =>
                !IsMeleeWeaponWith(c.Strike, w => w.HasTrait<ThrownTrait>()) ? "Potrzebna jest broń do rzucania."
                : c.Unit.IsProne || c.Unit.CannotMove ? "Ta jednostka nie może się teraz ruszyć."
                : c.Target != null && BattleGrid.DistanceFeet(c.Unit, c.Target) <= 5 ? "Cel musi stać dalej." : null),

            // ---------- barbarzyńca ----------
            Feat("Moment of Clarity", 1, StrikeNeed.None, c =>
            {
                ActiveEffect clear = Timed("Moment of Clarity", c.Unit, EffectEnd.SourceTurnEnd);
                clear.Modifiers.Add(new EffectModifier(ClarityKind, [], 1));
                c.Unit.AddEffect(clear);
                return c.Encounter.Done($"{c.Unit.Name} odpycha szał i może się skupić.");
            }, rage: true, concentrate: true, target: ActionTarget.None, refusal: c => c.Unit.HasModifier(ClarityKind) ? "To już działa." : null),
            Feat("Inner Strength", 1, StrikeNeed.None, c =>
            {
                c.Unit.SetLingering(Condition.Enfeebled, c.Unit.LingeringValue(Condition.Enfeebled) - 1);
                return c.Encounter.Done($"{c.Unit.Name} zbiera siły: osłabienie {c.Unit.ConditionValue(Condition.Enfeebled)}.");
            }, rage: true, concentrate: true, target: ActionTarget.None, refusal: c => c.Unit.LingeringValue(Condition.Enfeebled) > 0 ? null : "Nie ma osłabienia do zdjęcia."),
            Feat(InviteName, 1, StrikeNeed.None, c =>
            {
                ActiveEffect open = Timed(InviteName, c.Unit, EffectEnd.Never, 0);
                open.Conditions[Condition.OffGuard] = 1;
                c.Unit.AddEffect(open);
                return c.Encounter.Done($"{c.Unit.Name} odsłania się i zaprasza do bitki.");
            }, rage: true, concentrate: true, target: ActionTarget.None, refusal: c => c.Unit.Effects.Any(e => e.Name == InviteName && e.Source == c.Unit && e.OffGuardTo == null) ? "To już działa." : null),
            Feat("Share Rage", 1, StrikeNeed.None, c => c.Encounter.ShareRage(c), rage: true, target: ActionTarget.Ally, range: 30, refusal: c =>
                c.Unit.Memory.UsedThisFight.Contains("Share Rage") && !c.Unit.Knows("Contagious Rage") ? "Raz na szał."
                : c.Target != null && (c.Target is not PlayerCombatant { Form: null } || c.Target == c.Unit || c.Target.IsRaging) ? "To musi być członek drużyny, który nie jest w szale." : null),
            new CombatAction
            {
                Name = "Furious Sprint", Requires = "Furious Sprint", Group = ActionGroup.Class, Cost = 2, RageOnly = true, Target = ActionTarget.Cell, Summary = FeatList.Summaries["Furious Sprint"],
                Refusal = c => c.Unit.IsProne || c.Unit.CannotMove ? "Ta jednostka nie może się teraz ruszyć." : null,
                Cells = c => c.Encounter.SprintLines(c.Unit).Select(l => l[^1]),
                Run = c =>
                {
                    List<GridPos> line = c.Encounter.SprintLines(c.Unit).First(l => l[^1] == c.Point);
                    string stopped = c.Encounter.MoveAlong(c.Unit, line, false);
                    return c.Encounter.Done(stopped ?? $"{c.Unit.Name} pędzi prosto przed siebie, {BattleGrid.DistanceFeet(line[0], line[^1])} stóp.");
                }
            },
            Feat("Resounding Blow", 2, StrikeNeed.Melee, c => c.Encounter.StrikeAction(c, StrikeSpec.Plain, r =>
            {
                if (!r.HitForDamage || c.Target.IsOut)
                    return "";
                c.Encounter.Afflict(c.Target, c.Unit, "Resounding Blow", Condition.Deafened, 1, EffectEnd.SourceTurnStart, r.Critical ? 10 : 1);
                return $" {c.Target.Name} nic nie słyszy.";
            }), rage: true, refusal: c => DamageRefusal(c, WeaponDamageType.Bludgeoning)),
            Feat("Silencing Strike", 1, StrikeNeed.Melee, c => c.Encounter.StrikeAction(c, StrikeSpec.Plain, r =>
            {
                if (!r.Hit || c.Target.IsOut)
                    return "";
                Check.Result save = c.Encounter.AbilitySave(c.Unit, c.Target, SaveType.Fortitude, DcOf(c.Unit), incapacitation: true);
                if (save.Degree <= DegreeOfSuccess.Failure)
                    Inflict(c.Target, Condition.Stunned, save.Degree == DegreeOfSuccess.CriticalFailure ? 3 : 1);
                return $" Rzut na Fortitude: {DegreeName(save.Degree)}.";
            }), rage: true),

            // ---------- mnich, łowca, łotrzyk ----------
            new CombatAction
            {
                Name = "Winding Flow", Requires = "Winding Flow", Group = ActionGroup.Class, OncePerTurn = true, Summary = FeatList.Summaries["Winding Flow"],
                Refusal = c => c.Unit.CannotMove ? "Ta jednostka nie może się teraz ruszyć." : null,
                Run = c =>
                {
                    c.Unit.Actions.GrantFreeMoves(1);
                    if (!c.Unit.IsProne)
                    {
                        c.Unit.Actions.GrantFreeStep();
                        return c.Encounter.Done($"{c.Unit.Name} płynie dalej: darmowy ruch i krok.");
                    }
                    if (c.Encounter.TriggerReactiveStrikes(c.Unit, move: true) == ReactiveStrikeOutcome.UnitFell)
                        return c.Encounter.Done($"{c.Unit.Name} pada, zanim wstanie.");
                    c.Unit.IsProne = false;
                    return c.Encounter.Done($"{c.Unit.Name} wstaje i ma darmowy ruch.");
                }
            },
            Feat("Penetrating Shot", 2, StrikeNeed.Ranged, c =>
            {
                Combatant screen = c.Encounter.ScreenOf(c.Unit, c.Target);
                return c.Encounter.StrikeBoth(new ActionContext { Encounter = c.Encounter, Unit = c.Unit, Target = screen, Point = screen.Position, Strike = c.Strike }, c.Target, false, pierces: true);
            }, range: 1000, refusal: c =>
                c.Unit.Memory.Prey == null ? "Najpierw wyznacz zdobycz (Hunt Prey)."
                : c.Target == null ? null
                : !c.Unit.Memory.Hunts(c.Target) ? "Celem musi być zdobycz."
                : c.Encounter.ScreenOf(c.Unit, c.Target) is not Combatant screen ? "Nikt nie stoi na linii strzału."
                : c.Encounter.StrikeRefusal(c.Unit, screen, c.Strike)),
            Feat("Watch Your Back", 1, StrikeNeed.None, c => c.Encounter.WatchYourBack(c), concentrate: true, range: 30, refusal: c =>
                c.Target?.Effects.Any(e => e.Name == "Watch Your Back") == true ? "Ten cel już się ogląda." : null),
            Feat("Bullseye", 1, StrikeNeed.None, c =>
            {
                ActiveEffect aim = Timed("Bullseye", c.Unit, EffectEnd.SourceTurnEnd);
                aim.Modifiers.Add(new EffectModifier(AimKind, [], 1));
                c.Unit.AddEffect(aim);
                return c.Encounter.Done($"{c.Unit.Name} mierzy rzut.");
            }, target: ActionTarget.None, refusal: c => c.Unit.HasModifier(AimKind) ? "Cel jest już namierzony."
                : c.Unit.Strikes.Any(s => s.Weapon.HasTrait<ThrownTrait>()) ? null : "Potrzebna jest broń do rzucania."),

            // ---------- zawadiaka ----------
            new CombatAction
            {
                Name = "Vexing Tumble", Requires = "Vexing Tumble", Group = ActionGroup.Class, Target = ActionTarget.Cell, Summary = FeatList.Summaries["Vexing Tumble"],
                Refusal = c => c.Unit.IsProne || c.Unit.CannotMove ? "Ta jednostka nie może się teraz ruszyć." : null,
                Cells = c => c.Encounter.ReachableFor(c.Unit, c.Unit.SpeedFeet / 2).Keys.Where(p => p != c.Unit.Position),
                Run = c => c.Encounter.VexingTumble(c)
            },
            new CombatAction
            {
                Name = "Dastardly Dash", Requires = "Dastardly Dash", Group = ActionGroup.Class, Target = ActionTarget.Enemy, RangeFeet = 1000, Flourish = true, Summary = FeatList.Summaries["Dastardly Dash"],
                Refusal = c => c.Unit.IsRestrained || c.Unit.IsProne || c.Unit.CannotMove ? "Ta jednostka nie może się teraz ruszyć."
                    : PrepareManeuver(c.Unit, ManeuverType.Trip).Refusal
                    ?? (c.Target == null || c.Encounter.FreeManeuverRefusal(ManeuverType.Trip, c.Target) == null ? null
                        : BattleGrid.DistanceFeet(c.Unit, c.Target) <= 5 ? c.Encounter.FreeManeuverRefusal(ManeuverType.Trip, c.Target)
                        : c.Target.Size > c.Unit.Size + (c.Unit.Knows("Titan Wrestler") ? 2 : 1) ? "Cel jest za duży na ten manewr."
                        : c.Encounter.PathNextTo(c.Unit, c.Target, c.Unit.SpeedFeet / 2) == null ? "Nie da się tam dobiec." : null),
                Run = c =>
                {
                    if (c.Encounter.FreeManeuverRefusal(ManeuverType.Trip, c.Target) != null)
                    {
                        MovePath path = c.Encounter.PathNextTo(c.Unit, c.Target, c.Unit.SpeedFeet / 2);
                        string stopped = c.Encounter.MoveAlong(c.Unit, path.Squares, false);
                        if (c.Unit.IsOut || c.Encounter.FreeManeuverRefusal(ManeuverType.Trip, c.Target) != null)
                            return c.Encounter.Done(stopped ?? $"{c.Unit.Name} nie dosięga celu.");
                        c.Encounter.Write($"{c.Unit.Name} przemyka {path.CostFeet} stóp.");
                    }
                    return c.Encounter.Trip(c.Target, true);
                }
            },
            FinisherAction("Twirling Throw", c => c.Encounter.StrikeAction(c, new StrikeSpec { IsFinisher = true, IgnoresRange = true, DamageModifier = GymnastBonus(c) }, r =>
            {
                if (r.Degree > DegreeOfSuccess.CriticalFailure)
                    c.Strike.Carried?.Reload();
                return "";
            }, finisher: true), c => !IsMeleeWeaponWith(c.Strike, w => w.HasTrait<ThrownTrait>()) ? "Potrzebna jest broń do rzucania agile albo finesse."
                : c.Target != null && BattleGrid.DistanceFeet(c.Unit, c.Target) <= AttackRules.MeleeReachFeet(c.Strike.Weapon) ? "Cel musi stać dalej." : null),
            TargetingFinisher("ręka", Condition.Enfeebled),
            TargetingFinisher("głowa", Condition.Stupefied),
            TargetingFinisher("nogi", null)
        ];

        private static CombatAction TargetingFinisher(string part, Condition? harm)
        {
            void Hinder(ActionContext c, int value, EffectEnd end, int turns)
            {
                string name = $"Targeting Finisher ({part}{(turns > 2 ? ", minuta" : "")})";
                if (harm is Condition condition)
                    c.Encounter.Afflict(c.Target, c.Unit, name, condition, value, end, turns);
                else
                    AddModifier(c.Target, c.Unit, name, end, turns, "speed", -5 * value, "status");
            }
            return new CombatAction
            {
                Name = $"Targeting Finisher: {part}", Requires = "Targeting Finisher", Group = ActionGroup.Class, Target = ActionTarget.Enemy, Need = StrikeNeed.Precise, Finisher = true, Summary = FeatList.Summaries["Targeting Finisher"],
                Run = c => c.Encounter.Finisher(c, r =>
                {
                    if (!r.HitForDamage || c.Target.IsOut)
                        return "";
                    Hinder(c, 2, EffectEnd.SourceTurnEnd, 2);
                    if (r.Critical)
                        Hinder(c, 1, EffectEnd.SourceTurnStart, 10);
                    return $" Trafiona {(part == "nogi" ? "noga" : part)} odmawia posłuszeństwa.";
                })
            };
        }

        // ---------- ruch z ciosem ----------

        // Najtańsza droga pod cel, która może prowadzić przez pola wrogów
        private MovePath BarrelPath(ActionContext c)
        {
            int reach = AttackRules.MeleeReachFeet(c.Strike.Weapon);
            Func<GridPos, MovePath> paths = Movement.PathsFrom(Grid, c.Unit.Position, c.Unit.SpeedFeet, pos => UnitAt(pos) == c.Target, pos => IsOtherAt(c.Unit, pos), TerrainFor(c.Unit), c.Unit.Width);
            return Grid.AllCells().Where(p => p != c.Unit.Position && FeetFrom(c.Unit, p, c.Target) <= reach && CanStand(c.Unit, p)).Select(paths).Where(p => p != null).OrderBy(p => p.CostFeet).FirstOrDefault();
        }

        private ActionResult BarrelingCharge(ActionContext c)
        {
            Combatant unit = c.Unit;
            string text = "";
            if (StrikeRefusal(unit, c.Target, c.Strike, true) != null)
            {
                List<GridPos> squares = BarrelPath(c).Squares.ToList();
                Dictionary<Combatant, bool> passed = new(); // true: krytyczny sukces
                Combatant barrier = null;
                for (int i = 1; i < squares.Count && barrier == null; i++)
                {
                    foreach (Combatant foe in Occupants(unit, squares[i]).Where(o => o.Side != unit.Side && !passed.ContainsKey(o)).ToList())
                    {
                        int bonus = SkillOf(unit, SkillName.Athletics, foe);
                        Check.Result roll = Check.Roll(bonus, ManeuverDc(foe, SaveType.Fortitude));
                        text += $"{unit.Name} przepycha się obok {foe.Name}: {RollText(roll, bonus)}. ";
                        if (roll.Degree >= DegreeOfSuccess.Success)
                        {
                            passed[foe] = roll.Degree == DegreeOfSuccess.CriticalSuccess;
                            continue;
                        }
                        barrier = foe;
                        squares = squares.Take(i).ToList();
                        break;
                    }
                }
                HashSet<Combatant> hurt = new();
                string stopped = MoveAlong(unit, squares, false, foe =>
                {
                    if (unit is not PlayerCombatant player || !unit.Knows("Overpowering Charge") || !passed.TryGetValue(foe, out bool hard) || !hurt.Add(foe))
                        return;
                    text += $"{foe.Name} traci {DealDamage(unit, foe, player.Core.AbilityModifier(AbilityScore.Strength) * (hard ? 2 : 1), "bludgeoning")} HP. ";
                    if (hard)
                        Afflict(foe, unit, "Overpowering Charge", Condition.OffGuard, 1, EffectEnd.SourceTurnEnd, 2);
                });
                ReportFallen();
                if (unit.IsOut || CheckVictory())
                    return Done(text + (stopped ?? $"{unit.Name} kończy szarżę."));
                // Kto zatrzymał szarżę, sam nadstawia się pod cios
                Combatant target = StrikeRefusal(unit, c.Target, c.Strike, true) == null ? c.Target : barrier != null && StrikeRefusal(unit, barrier, c.Strike, true) == null ? barrier : null;
                if (target == null)
                    return Done(text + (stopped ?? $"{unit.Name} nie dosięga celu."));
                c = new ActionContext { Encounter = this, Unit = unit, Target = target, Point = target.Position, Strike = c.Strike };
            }
            StrikeResult result = MakeStrike(unit, c.Target, c.Strike, StrikeSpec.Plain);
            result.Summary = text + result.Summary;
            return FinishStrike(unit, result);
        }

        // Najbliższe pole, z którego skoczek dosięgnie celu
        private GridPos? LeapLanding(ActionContext c)
        {
            int reach = AttackRules.MeleeReachFeet(c.Strike.Weapon);
            return JumpCells(c.Unit, Math.Max(c.Unit.SpeedFeet * 2, LeapFeet(c.Unit))).Where(p => FeetFrom(c.Unit, p, c.Target) <= reach && Grid.HasLineOfSight(p, c.Target.CellNearest(p)))
                .OrderBy(p => BattleGrid.DistanceFeet(c.Unit.Position, p)).Select(p => (GridPos?)p).FirstOrDefault();
        }

        private ActionResult SuddenLeap(ActionContext c, StrikeSpec spec = null)
        {
            Combatant unit = c.Unit;
            GridPos landing = LeapLanding(c).Value;
            int distance = BattleGrid.DistanceFeet(unit.Position, landing);
            string text = $"{unit.Name} skacze {distance} stóp. ";
            if (distance > LeapFeet(unit))
            {
                int bonus = SkillOf(unit, SkillName.Athletics);
                Check.Result roll = Check.Roll(bonus, Math.Max(distance, LongJumpDc) - (IsAthlete(unit) ? 10 : 0));
                text = $"{unit.Name} skacze {distance} stóp: {RollText(roll, bonus)}. ";
                if (roll.Degree < DegreeOfSuccess.Success)
                    return Done(text + "Skok jest za krótki.");
            }
            if (Jump(unit, landing) is string stopped)
                return Done(stopped);
            if (unit.IsOut || StrikeRefusal(unit, c.Target, c.Strike, true) != null)
                return Done(text.Trim());
            StrikeResult result = MakeStrike(unit, c.Target, c.Strike, spec ?? StrikeSpec.Plain);
            result.Summary = text + result.Summary + (spec?.IsFinisher == true && !unit.IsOut ? EndFinisher(unit, result) : "");
            return FinishStrike(unit, result);
        }

        private ActionResult FlingingCharge(ActionContext c)
        {
            StrikeResult result = MakeStrike(c.Unit, c.Target, c.Strike, StrikeSpec.Plain);
            if (result.Hit && !c.Target.IsOut)
                c.Target.AddEffect(new ActiveEffect { Name = "Flinging Charge", Source = c.Unit, End = EffectEnd.SourceTurnEnd, Turns = 1, OffGuardTo = c.Unit, OffGuardInMeleeOnly = true, EndsWhenStruck = true });
            ActionResult done = FinishStrike(c.Unit, result);
            if (c.Unit.IsOut || State != EncounterState.InProgress || PathNextTo(c.Unit, c.Target, c.Unit.SpeedFeet * 2) is not MovePath path)
                return done;
            string stopped = MoveAlong(c.Unit, path.Squares, false);
            return new ActionResult(true, done.Message + " " + Done(stopped ?? $"{c.Unit.Name} dobiega {path.CostFeet} stóp.").Message);
        }

        // Proste drogi w ośmiu kierunkach, każda zakończona innym polem
        private List<List<GridPos>> SprintLines(Combatant unit)
        {
            List<List<GridPos>> lines = new();
            for (int dx = -1; dx <= 1; dx++)
            {
                for (int dy = -1; dy <= 1; dy++)
                {
                    if (dx == 0 && dy == 0)
                        continue;
                    List<GridPos> line = [unit.Position];
                    int slow = 0;
                    while (true)
                    {
                        GridPos next = new(line[^1].X + dx, line[^1].Y + dy);
                        if (!CanStand(unit, next))
                            break;
                        slow += TerrainFor(unit).IsDifficult(next) ? BattleGrid.FeetPerSquare : 0;
                        if (BattleGrid.DistanceFeet(unit.Position, next) + slow > unit.SpeedFeet * SprintStrides)
                            break;
                        line.Add(next);
                        lines.Add([.. line]);
                    }
                }
            }
            return lines;
        }

        private ActionResult VexingTumble(ActionContext c)
        {
            Combatant unit = c.Unit;
            List<GridPos> squares = PathFor(unit, unit.SpeedFeet / 2, c.Point).Squares.ToList();
            int bonus = SkillBonusFor(unit, SkillName.Acrobatics, "Vexing Tumble");
            DegreeOfSuccess best = DegreeOfSuccess.CriticalFailure;
            string text = "";
            unit.Memory.Evaded.Clear();
            foreach (Combatant foe in Watchers(unit).ToList())
            {
                int reach = foe.Strikes.Where(s => s.Weapon.Kind == WeaponKind.Melee).Select(s => AttackRules.MeleeReachFeet(s.Weapon)).DefaultIfEmpty(0).Max();
                int entered = squares.FindIndex(p => FeetFrom(unit, p, foe) <= reach);
                if (entered < 0)
                    continue;
                Check.Result roll = BravadoRoll(unit, "Vexing Tumble", bonus, 10 + foe.SaveBonus(SaveType.Reflex));
                text += $"{unit.Name} wymija {foe.Name}: {RollText(roll, bonus)}. ";
                if (roll.Degree > best)
                    best = roll.Degree;
                if (roll.Degree >= DegreeOfSuccess.Success)
                    unit.Memory.Evaded.Add(foe);
                if (roll.Degree == DegreeOfSuccess.CriticalSuccess)
                    foe.AddEffect(new ActiveEffect { Name = "Vexing Tumble", Source = unit, End = EffectEnd.SourceTurnEnd, Turns = 1, OffGuardTo = unit });
                if (roll.Degree == DegreeOfSuccess.CriticalFailure)
                    squares = squares.Take(entered + 1).ToList();
            }
            string stopped = squares.Count > 1 ? MoveAlong(unit, squares, false) : $"{unit.Name} nie rusza z miejsca.";
            unit.Memory.Evaded.Clear();
            return Done(text + (stopped ?? $"{unit.Name} przechodzi {BattleGrid.DistanceFeet(squares[0], squares[^1])} stóp.") + (text == "" ? "" : Bravado(unit, "Vexing Tumble", best)));
        }

        // ---------- reakcje ----------

        // Guardian's Deflection: broń sojusznika przechwytuje cios. Premia nie sumuje się z tarczą ani zasłoną.
        private Check.Result DeflectForAlly(Combatant attacker, Combatant target, Check.Result roll, int circumstance, ref string extras)
        {
            int gained = 2 - circumstance;
            if (roll.Degree < DegreeOfSuccess.Success || gained <= 0)
                return roll;
            Check.Result better = Check.Evaluate(roll.Natural, roll.Total, roll.Dc + gained);
            if (better.Degree >= roll.Degree)
                return roll;
            Combatant guard = _order.FirstOrDefault(g => g != target && g.Side == target.Side && (g.Knows("Guardian's Deflection (Fighter)") || g.Knows("Guardian's Deflection (Swashbuckler)"))
                && CanReact(g) && !attacker.IsHiddenFrom(g) && g.Strikes.Any(s => Fits(StrikeNeed.OneHanded, g, s) && BattleGrid.DistanceFeet(g, target) <= AttackRules.MeleeReachFeet(s.Weapon)));
            if (guard == null)
                return roll;
            guard.Actions.UseReaction();
            extras += $" {guard.Name} odbija cios wymierzony w {target.Name}.";
            return better;
        }

        private static bool CanCut(Combatant target) => target is PlayerCombatant player && (HasFreeHand(player) || player.Core.EquippedWeapon?.Template.Kind == WeaponKind.Melee);

        // Projectile Snatching: złapany pocisk wraca do strzelca jako broń rzucana
        private void ThrowBack(Combatant monk, Combatant shooter, StrikeOption shot)
        {
            if (monk.IsOut || shooter.IsOut || State != EncounterState.InProgress)
                return;
            StrikeOption caught = new(shot.Name, shot.Weapon, null, null);
            StrikeResult result = new() { Target = shooter, Strike = caught, Thrown = true };
            ResolveAttack(monk, shooter, caught, monk.AttackBonus(caught, true), 0, shot.Weapon.DamageType, ReactionSpec, result);
            Write($"Projectile Snatching! {result.Summary}");
            AfterAttack();
        }

        private void OfferAggressiveBlock(Combatant blocker, Combatant attacker)
        {
            if (attacker == null || !blocker.Knows("Aggressive Block"))
                return;
            _pending.Enqueue(() =>
            {
                if (attacker.IsOut || blocker.IsOut || BattleGrid.DistanceFeet(blocker, attacker) > 5 || attacker.Size > blocker.Size + (blocker.Knows("Powerful Shove") ? 2 : 0))
                    return;
                int pushed = PushAway(blocker, attacker, blocker.Knows("Flinging Shove") ? 10 : 5);
                if (pushed == 0)
                    Afflict(attacker, blocker, "Aggressive Block", Condition.OffGuard, 1, EffectEnd.SourceTurnStart, 1);
                Write($"{blocker.Name} napiera tarczą: {attacker.Name} {(pushed > 0 ? $"cofa się o {pushed} stóp" : "traci równowagę")}.");
            });
        }

        // Blade Brake skraca albo zatrzymuje ruch wymuszony
        private int Brake(Combatant source, Combatant target, int steps)
        {
            if (source.Side == target.Side || !target.Knows("Blade Brake") || !CanReact(target) || target is not PlayerCombatant { Core.EquippedWeapon.Template.Kind: WeaponKind.Melee })
                return steps;
            target.Actions.UseReaction();
            Write($"{target.Name} wbija broń w ziemię i hamuje.");
            return steps * BattleGrid.FeetPerSquare >= 20 ? 1 : 0;
        }

        // Powerful Shove: ściana albo filar na drodze pchniętego
        private void HitWall(Combatant source, Combatant target, GridPos next)
        {
            if (source is not PlayerCombatant player || source.Side == target.Side || !source.Knows("Powerful Shove") || !BattleGrid.Square(next, target.Width).Any(p => Grid.InBounds(p) && Grid.IsSolid(p)))
                return;
            int hurt = DealDamage(source, target, Math.Max(player.Core.AbilityModifier(AbilityScore.Strength), 1), "bludgeoning");
            Write($"{target.Name} uderza o przeszkodę i traci {hurt} HP.");
        }

        private void Riposte(Combatant unit, Combatant foe)
        {
            bool spare = unit.Memory.SpareRiposte && CanReact(unit, spare: true);
            StrikeSpec spec = new() { IsReaction = true, RollTwice = unit.Knows("Felicitous Riposte") };
            StrikeResult result = ReactionStrike(unit, foe, "Opportune Riposte", spec, free: spare) ?? DistantRiposte(unit, foe, spec, spare);
            if (result == null)
                return;
            if (spare)
                unit.Memory.SpareRiposte = false;
            if (result.Hit)
                GainPanache(unit);
        }

        private void CleaveInto(Combatant unit, Combatant next, bool chained)
        {
            _cleaving = unit;
            ReactionStrike(unit, next, "Cleave", free: chained);
            _cleaving = null;
        }

        private void OfferTangle(Combatant attacker, Combatant target)
        {
            if (attacker != Current || !attacker.IsRaging || !attacker.Knows("Tangle of Battle") || attacker.Held != null || BattleGrid.DistanceFeet(attacker, target) > 5)
                return;
            _pending.Enqueue(() =>
            {
                if (attacker != Current || attacker.Held != null || !CanReact(attacker) || FreeManeuverRefusal(ManeuverType.Grapple, target) != null)
                    return;
                attacker.Actions.UseReaction();
                Grapple(target, true);
            });
        }

        // ---------- manewry ----------

        // Agile Maneuvers: łagodniejsza kara, a z panache i bronią agile jeszcze mniejsza
        internal static int ManeuverPenalty(Combatant attacker, Combatant target, bool agile)
        {
            int before = attacker.Actions.AttacksThisTurn;
            int penalty = PenaltyFor(attacker, target, agile, before);
            return before > 0 && attacker.Knows("Agile Maneuvers") ? Math.Max(penalty, (agile && attacker.HasPanache ? -3 : -4) * Math.Min(before, 2)) : penalty;
        }

        internal static int FinisherPenalty(Combatant attacker, Combatant target, bool agile, int before, StrikeSpec spec)
        {
            int penalty = PenaltyFor(attacker, target, agile, before);
            return before > 0 && spec.IsFinisher && attacker.Knows("Combination Finisher") ? Math.Max(penalty, (agile ? -3 : -4) * Math.Min(before, 2)) : penalty;
        }

        private static int TrainedManeuver(Combatant attacker, ManeuverType type)
        {
            if (attacker.IsRaging && attacker.Knows("Furious Bully"))
                return 2;
            return type == ManeuverType.Disarm && attacker.Stance?.Feat == "Disarming Stance" ? 1 : 0;
        }

        // Brutal Bully
        private string Bully(Combatant attacker, Combatant target, DegreeOfSuccess degree)
        {
            if (degree < DegreeOfSuccess.Success || !attacker.IsRaging || attacker is not PlayerCombatant player || !attacker.Knows("Brutal Bully") || player.Core.AbilityModifier(AbilityScore.Strength) <= 0)
                return "";
            return $" Brutal Bully: {DealDamage(attacker, target, player.Core.AbilityModifier(AbilityScore.Strength), "bludgeoning")} obrażeń.";
        }

        // Skutek udanego Disarm: -2 do ataków tą bronią albo broń na ziemi
        private static string LoosenGrip(Combatant target, Equipment.Weapon weapon, CarriedWeapon carried, bool drops)
        {
            target.DisarmedWeapon = weapon;
            target.DisarmedWeaponDropped = drops;
            target.DisarmedCarriedWeapon = carried;
            if (!drops)
                return " Cel ma -2 do ataków tą bronią.";
            if (target is PlayerCombatant player)
                player.Core.EquippedWeapon = null;
            return " Broń wypada.";
        }

        // Crashing Slam: jak krytyczny Trip, z kością broni dwuręcznej. Oba ataki nadal liczą się do kary.
        private ActionResult CrashDown(ActionContext c, ActionResult struck)
        {
            RegisterAttack(c.Unit);
            RegisterAttack(c.Unit);
            c.Target.IsProne = true;
            int dealt = DealDamage(c.Unit, c.Target, Dice.Roll(WieldsTwoHanded(c.Unit) ? c.Strike.Weapon.DamageDice : Dice.DiceSize.D6, 1), "bludgeoning");
            ActionResult result = Done($"Crashing Slam: {c.Target.Name} wali się na ziemię i traci {dealt} HP.");
            AfterAttack();
            return new ActionResult(true, struck.Message + " " + result.Message);
        }

        // Derring-Do: z panache lepszy z dwóch rzutów
        private static Check.Result BravadoRoll(Combatant unit, string action, int bonus, int dc, Combatant target = null)
        {
            if (PlannedManeuver(unit, target, action, bonus, dc) is Check.Result planned)
                return planned;
            Check.Result roll = Check.Roll(bonus, dc);
            if (!unit.HasPanache || !unit.Knows("Derring-Do") || !BravadoActions(unit).Contains(action))
                return roll;
            Check.Result again = Check.Roll(bonus, dc);
            return again.Natural > roll.Natural ? again : roll;
        }

        // ---------- premie ----------

        private static bool IsAthlete(Combatant unit) => unit.IsRaging && unit.Knows("Raging Athlete") || unit.HasPanache && unit.Knows("Flamboyant Athlete");

        private static int TrapFinding(Combatant unit) => unit.Knows("Hazard Finder") || unit.Knows("Trap Finder") ? 1 : 0;

        // Premia do AC i rzutów obronnych przeciw zagrożeniom, a z Defensive Stratagem przeciw badanemu wrogowi
        private int TrapSense(Combatant source, Combatant target) => source != null && (target.Memory.GuardedFrom == source || TrapFinding(target) > 0 && _hazards.Any(h => h.Body == source)) ? 1 : 0;

        // Premie sytuacyjne do obrażeń: Fearsome Brute i odsłonięcie się w Come and Get Me
        private static int MartialDamage(Combatant attacker, Combatant target)
        {
            int fear = 0;
            if (attacker is PlayerCombatant player && attacker.Knows("Fearsome Brute"))
                fear = target.ConditionValue(Condition.Frightened) * (player.Core.GetSkillRank(SkillName.Intimidation, player.ClassStats) >= ProficiencyRank.Master ? 3 : 2);
            return Math.Max(fear, IsInviting(target) ? 2 : 0);
        }

        private static bool IsInviting(Combatant unit) => unit.Effects.Any(e => e.Name == InviteName && e.OffGuardTo == null);

        // Kto trafi zapraszającego, sam się odsłania; cios w niego daje tymczasowe HP
        private string AnswerInvitation(Combatant attacker, Combatant target, StrikeResult result)
        {
            if (!result.Hit)
                return "";
            if (IsInviting(target) && attacker.Side != target.Side)
                attacker.AddEffect(new ActiveEffect { Name = "Odsłonięcie", Source = target, End = EffectEnd.SourceTurnEnd, Turns = UntilNextTurnEnd(target), OffGuardTo = target });
            if (!IsInviting(attacker) || attacker is not PlayerCombatant player || !target.Effects.Any(e => e.Name == "Odsłonięcie" && e.Source == attacker))
                return "";
            int gained = Math.Max(player.Core.AbilityModifier(AbilityScore.Constitution), 0) * (result.Critical ? 2 : 1);
            attacker.GainTemporaryHp(gained);
            return $" {attacker.Name} zyskuje {gained} tymczasowych HP.";
        }

        private static bool FliesTrue(Combatant unit, Combatant target, Equipment.Weapon weapon, bool thrown)
        {
            return unit.Knows("Flying Blade") && (thrown || weapon.Kind == WeaponKind.Ranged && weapon.HasTrait<ThrownTrait>()) && (weapon.HasTrait<AgileTrait>() || weapon.HasTrait<FinesseTrait>())
                && BattleGrid.DistanceFeet(unit, target) <= (weapon.TraitList.OfType<ThrownTrait>().FirstOrDefault()?.Range ?? weapon.RangeIncrement ?? 0);
        }

        // Bullseye zużywa się przy pierwszym rzucie
        private StrikeSpec TakeAim(Combatant attacker, Combatant target, StrikeSpec spec, bool thrown)
        {
            if (!thrown || !attacker.HasModifier(AimKind))
                return spec;
            RemoveWhere(attacker, e => e.Modifiers.Any(m => m.Kind == AimKind));
            return spec with { AttackModifier = spec.AttackModifier + (spec.AttackModifier > 0 ? 0 : 1), IgnoresCover = true, SeesConcealed = spec.SeesConcealed || ConcealmentDc(attacker, target) <= ConcealedDc };
        }

        // Antagonize: strach trzyma, dopóki cel nie zaatakuje zawadiaki
        private static string HoldFear(Combatant unit, Combatant target)
        {
            if (!unit.Knows("Antagonize"))
                return "";
            target.AddEffect(new ActiveEffect { Name = AntagonizeName, Source = unit, End = EffectEnd.Never, KeepsFear = true });
            return " Cel nie zapomni zniewagi.";
        }

        // Resounding Bravery
        private void Embolden(Combatant unit, SaveType save, Check.Result roll, bool fear)
        {
            if (save != SaveType.Will || roll.Degree != DegreeOfSuccess.CriticalSuccess || unit.IsOut || !unit.Knows("Resounding Bravery"))
                return;
            int times = fear ? 2 : 1;
            RemoveWhere(unit, e => e.Name == "Resounding Bravery");
            AddModifier(unit, unit, "Resounding Bravery", EffectEnd.SourceTurnStart, 10, "saves", times, "status");
            unit.GainTemporaryHp(unit.Level / 2 * times);
            Write($"{unit.Name} nabiera odwagi.");
        }

        private ActionResult ShareRage(ActionContext c)
        {
            PlayerCombatant ally = (PlayerCombatant)c.Target;
            c.Unit.Memory.UsedThisFight.Add("Share Rage");
            ActiveEffect rage = Timed(Combatant.RageName, ally, EffectEnd.SourceTurnStart, RageRounds);
            int temporary = ally.Level + ally.Core.AbilityModifier(AbilityScore.Constitution);
            rage.Modifiers.Add(new EffectModifier("temp", [], temporary));
            rage.Modifiers.Add(new EffectModifier(ClarityKind, [], 1));
            ally.AddEffect(rage);
            return Done($"{c.Unit.Name} zaraża szałem: {ally.Name} zyskuje {temporary} tymczasowych HP.");
        }

        private ActionResult WatchYourBack(ActionContext c)
        {
            int bonus = SkillOf(c.Unit, SkillName.Intimidation, c.Target);
            Check.Result roll = Check.Roll(bonus, 10 + c.Target.SaveBonus(SaveType.Will, "mental", "fear", "emotion"));
            string text = $"{c.Unit.Name} straszy {c.Target.Name}: {RollText(roll, bonus)}.";
            if (c.Target.IsImmune("mental"))
                return Done(text + " Cel jest odporny.");
            if (roll.Degree < DegreeOfSuccess.Success)
                return Done(text);
            ActiveEffect wary = Timed("Watch Your Back", c.Unit, EffectEnd.SourceTurnStart, 10);
            wary.Modifiers.Add(new EffectModifier("mod", ["saves.fear"], -2, "status"));
            wary.Modifiers.Add(new EffectModifier("mod", ["perception"], 2, "status"));
            c.Target.AddEffect(wary);
            return Done(text + " Cel boi się bardziej, ale ma się na baczności.");
        }

        // Pierwszy wróg na linii strzału do zdobyczy
        private Combatant ScreenOf(Combatant unit, Combatant prey) =>
            Grid.CellsBetween(unit.CellNearest(prey.Position), prey.CellNearest(unit.Position)).Select(UnitAt).FirstOrDefault(o => o != null && o != prey && o != unit && CanAttack(unit, o));

        private ActionResult TwinFeint(ActionContext c)
        {
            int before = c.Target.Health.CurrentHp;
            ActionResult result = StrikeWithBoth(c, false, true);
            if (!c.Unit.Knows("Twin Distraction") || c.Target.IsOut || c.Unit.IsOut || !_twinHits || c.Target.Health.CurrentHp >= before)
                return result;
            Check.Result save = AbilitySave(c.Unit, c.Target, SaveType.Will, DcOf(c.Unit));
            if (save.Degree <= DegreeOfSuccess.Failure)
                Afflict(c.Target, c.Unit, "Twin Distraction", Condition.Stupefied, 1, EffectEnd.SourceTurnEnd, 2);
            Write($"Twin Distraction, rzut na Will: {DegreeName(save.Degree)}.");
            return result;
        }
    }
}
