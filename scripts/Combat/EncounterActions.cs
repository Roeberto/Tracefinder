using System;
using System.Collections.Generic;
using System.Linq;
using Tracefinder.Character;
using Tracefinder.Gameplay;
using Tracefinder.Items;

namespace Tracefinder.Combat
{
    // Akcje z listy: kto je zna, kiedy wolno ich użyć i co robią akcje podstawowe oraz umiejętności.
    // Źródło: dane Foundry, packs/pf2e/actions/{basic,skill}.
    public partial class Encounter
    {
        private const int AidDc = 15;
        private const int LongJumpDc = 15;

        // ---------- lista i warunki ----------

        public static CombatAction ActionNamed(string name) => AllActions.FirstOrDefault(a => a.Name == name);

        // Akcje, które ta jednostka zna, także gdy teraz nie może ich użyć
        public List<CombatAction> KnownActions(Combatant unit)
        {
            IEnumerable<CombatAction> own = unit is MonsterCombatant monster ? MonsterActions(monster) : [];
            // Jeden odczyt postaci na całą listę, bo każde Knows liczy skrót postaci od nowa
            Func<string, bool> knows = unit is PlayerCombatant player ? player.Build.Has : unit.Knows;
            return own.Concat(AllActions.Where(a => a.Sources == null || a.Sources.Any(knows)).Where(a => a.Available == null || a.Available(unit)).Where(a => !a.OnHazard || unit is PlayerCombatant && KnownHazards.Any())).ToList();
        }

        private ActionContext ContextFor(CombatAction action, GridPos? point, StrikeOption chosen)
        {
            GridPos at = point ?? Current.Position;
            Combatant target = action.Target switch
            {
                ActionTarget.None or ActionTarget.Cell => null,
                ActionTarget.Patient => point.HasValue ? PatientAt(at) : null,
                _ => point.HasValue ? UnitAt(at) : null
            };
            return new ActionContext { Encounter = this, Unit = Current, Target = target, Point = at, Strike = StrikeFor(action.Need, Current, chosen) };
        }

        // Wybrany atak, jeśli pasuje do akcji, a inaczej pierwszy pasujący
        private static StrikeOption StrikeFor(StrikeNeed need, Combatant unit, StrikeOption chosen)
        {
            if (need == StrikeNeed.None)
                return null;
            return chosen != null && unit.Strikes.Contains(chosen) && Fits(need, unit, chosen) ? chosen : unit.Strikes.FirstOrDefault(s => Fits(need, unit, s));
        }

        private static bool Fits(StrikeNeed need, Combatant unit, StrikeOption strike)
        {
            Equipment.Weapon weapon = strike.Weapon;
            bool melee = weapon.Kind == WeaponKind.Melee;
            return need switch
            {
                StrikeNeed.Melee => melee,
                StrikeNeed.Ranged => !melee,
                StrikeNeed.Unarmed => melee && weapon.HasTrait<UnarmedTrait>(),
                StrikeNeed.TwoHanded => melee && strike.Carried != null && weapon.HandsToAttack == 2,
                StrikeNeed.OneHanded => melee && strike.Carried != null && weapon.HandsToAttack == 1 && unit is PlayerCombatant holder && HasFreeHand(holder),
                StrikeNeed.TwoWeapons => strike.Carried != null && unit is PlayerCombatant { Core.HasTwoMeleeWeapons: true },
                StrikeNeed.Parry => melee && strike.Carried != null && weapon.HasTrait<ParryTrait>(),
                StrikeNeed.FreeHand => melee && unit is PlayerCombatant player && HasFreeHand(player),
                StrikeNeed.Precise => IsPreciseWeapon(weapon, false),
                StrikeNeed.Stance => unit.Stance?.Weapon == weapon,
                _ => true
            };
        }

        private static string NeedText(StrikeNeed need) => need switch
        {
            StrikeNeed.Ranged => "Potrzebna jest broń dystansowa.",
            StrikeNeed.TwoHanded => "Potrzebna jest dwuręczna broń wręcz.",
            StrikeNeed.OneHanded => "Potrzebna jest jednoręczna broń wręcz i pusta druga ręka.",
            StrikeNeed.FreeHand => "Potrzebna jest wolna ręka.",
            StrikeNeed.Precise => "Potrzebna jest broń wręcz agile albo finesse.",
            StrikeNeed.Stance => "Potrzebna jest odpowiednia postawa.",
            StrikeNeed.TwoWeapons => "Potrzebne są dwie bronie wręcz, po jednej w każdej ręce.",
            StrikeNeed.Parry => "Potrzebna jest broń z cechą parry.",
            _ => "Brak odpowiedniej broni."
        };

        // Null oznacza, że akcję da się teraz zacząć; cel sprawdza dopiero ActionRefusal
        public string ActionUnavailable(CombatAction action, StrikeOption chosen = null)
        {
            ActionResult refused = CheckCanAct(State == EncounterState.InProgress ? PriceOf(action, Current) : action.Cost);
            if (refused != null)
                return refused.Message;
            Combatant unit = Current;
            if (action.Requires != null && !action.Requires.Split('|').Any(unit.Knows))
                return $"Ta postać nie zna {action.Name}.";
            if (action.Available != null && !action.Available(unit))
                return "Brak przedmiotu, który daje tę akcję.";
            bool attacks = action.Need != StrikeNeed.None;
            if (unit.IsRestrained && (attacks || action.Manipulate))
                return "Skrępowana jednostka może tylko próbować się wyrwać.";
            if (unit is PlayerCombatant { Form: not null } && action.Group is ActionGroup.Class or ActionGroup.Stance)
                return "W formie bojowej to niemożliwe.";
            if (attacks && unit.Memory.UsedFinisher)
                return AfterFinisher;
            if (action.Finisher && !unit.HasPanache)
                return "Finiszer wymaga panache.";
            if (action.Flourish && unit.Memory.UsedFlourish)
                return "W jednej turze można użyć tylko jednej akcji z cechą flourish.";
            if (action.Press && unit.Actions.AttacksThisTurn == 0)
                return "Ta akcja wymaga wcześniejszego ataku w tej turze.";
            if (action.RageOnly && !unit.IsRaging)
                return "Ta akcja działa tylko w szale.";
            if (action.Concentrate && !action.RageOnly && unit.IsRaging && !unit.HasModifier(ClarityKind) && !(action.Name == "Demoralize" && unit.Knows("Raging Intimidation")))
                return "W szale nie można używać akcji wymagających skupienia.";
            if (action.OncePerTurn && unit.Memory.UsedThisTurn.Contains(action.Name))
                return "Raz na turę.";
            if (action.OnPrey && !unit.Memory.HasLivingPrey)
                return "Najpierw wyznacz zdobycz (Hunt Prey).";
            ActionContext context = ContextFor(action, null, chosen);
            if (attacks && context.Strike == null)
                return NeedText(action.Need);
            return action.Refusal?.Invoke(context);
        }

        public string ActionRefusal(CombatAction action, GridPos point, StrikeOption chosen = null)
        {
            string unavailable = ActionUnavailable(action, chosen);
            if (unavailable != null)
                return unavailable;
            ActionContext context = ContextFor(action, point, chosen);
            return TargetRefusal(action, context) ?? action.Refusal?.Invoke(context);
        }

        private string TargetRefusal(CombatAction action, ActionContext context)
        {
            Combatant unit = context.Unit;
            Combatant target = context.Target;
            if (action.Target == ActionTarget.None)
                return null;
            if (action.Target == ActionTarget.Cell)
                return action.Cells(context).Contains(context.Point) ? null : "Tego pola nie da się tak osiągnąć.";
            if (target == null)
                return "Na tym polu nie ma celu.";
            if (Separated(unit, target))
                return "Między wami jest ciało potwora.";
            if (action.Target is ActionTarget.Ally or ActionTarget.Patient)
            {
                if (target.Side != unit.Side || action.Target == ActionTarget.Ally && target == unit)
                    return "Celem musi być sojusznik.";
            }
            else if (!CanAttack(unit, target))
            {
                return "Celem musi być przeciwnik.";
            }
            if (action.OnPrey && !unit.Memory.Hunts(target))
                return "Celem musi być zdobycz.";
            if (action.Need != StrikeNeed.None && action.RangeFeet == 0)
                return StrikeRefusal(unit, target, context.Strike);
            if (action.RangeFeet > 0 && BattleGrid.DistanceFeet(unit, target) > action.RangeFeet)
                return "Cel jest za daleko.";
            return target == unit || Grid.HasLineOfSight(unit, target) ? null : "Brak linii widzenia do celu.";
        }

        // Pola do podświetlenia dla akcji
        public List<GridPos> ActionCells(CombatAction action, StrikeOption chosen = null)
        {
            if (ActionUnavailable(action, chosen) != null)
                return new List<GridPos>();
            if (action.Target == ActionTarget.Cell)
                return action.Cells(ContextFor(action, null, chosen)).ToList();
            return _order.SelectMany(c => c.Cells).Distinct().Where(p => ActionRefusal(action, p, chosen) == null).ToList();
        }

        public ActionResult UseAction(CombatAction action, GridPos? point = null, StrikeOption chosen = null)
        {
            string refusal = point.HasValue && action.Target != ActionTarget.None ? ActionRefusal(action, point.Value, chosen) : ActionUnavailable(action, chosen);
            if (refusal != null)
                return new ActionResult(false, refusal);
            if (action.Target != ActionTarget.None && !point.HasValue)
                return new ActionResult(false, "Wskaż cel.");

            ActionContext context = ContextFor(action, point, chosen);
            if (action.PaysItself)
                return action.Run(context);
            Combatant unit = context.Unit;
            Pay(action, unit);
            unit.Memory.UsedThisTurn.Add(action.Name);
            unit.Memory.UsedFlourish |= action.Flourish;
            if (action.Manipulate)
            {
                ReactiveStrikeOutcome reaction = TriggerReactiveStrikes(unit, manipulate: true);
                if (reaction == ReactiveStrikeOutcome.UnitFell)
                    return Done($"{unit.Name} pada, zanim użyje {action.Name}.");
                if (reaction == ReactiveStrikeOutcome.ActionInterrupted)
                    return Done($"{unit.Name} przerywa {action.Name}.");
            }
            ActionResult result = action.Run(context);
            unit.Memory.LastAction = action.Name;
            AfterAttack();
            return result;
        }

        // ---------- testy umiejętności ----------

        // Potwory nie mają umiejętności w tabelach, z których powstają, więc używają rzutu Reflex albo Woli
        private static int SkillOf(Combatant unit, SkillName skill, Combatant target = null)
        {
            if (unit is not PlayerCombatant player)
                return unit.SaveBonus(skill is SkillName.Stealth or SkillName.Acrobatics or SkillName.Athletics ? SaveType.Reflex : SaveType.Will);
            int bonus = player.SkillBonus(skill);
            // Outwit: łatwiej podejść zdobycz
            if (target != null && player.Memory.Hunts(target) && player.Knows("Outwit")
                && skill is SkillName.Deception or SkillName.Intimidation or SkillName.Stealth or SkillName.Arcana or SkillName.Nature or SkillName.Occultism or SkillName.Religion or SkillName.Society)
                bonus += player.Knows("Masterful Hunter (Outwit)") && player.Core.GetSkillRank(skill, player.ClassStats) >= ProficiencyRank.Master ? 4 : 2;
            return bonus;
        }

        private static string RollText(Check.Result roll, int bonus) => $"{roll.Natural} {(bonus < 0 ? "-" : "+")} {Math.Abs(bonus)} = {roll.Total} przeciw DC {roll.Dc}, {DegreeName(roll.Degree)}";

        private int SkillBonusFor(Combatant unit, SkillName skill, string action, Combatant target = null)
        {
            int bonus = SkillOf(unit, skill, target);
            // Versatile Performance: występ zamiast zastraszania
            if (action == "Demoralize" && unit.Knows("Versatile Performance"))
                bonus = Math.Max(bonus, SkillOf(unit, SkillName.Performance, target));
            return bonus + (BravadoActions(unit).Contains(action) ? StylishBonus(unit) : 0);
        }

        private string DemoralizeRoll(Combatant unit, Combatant target, int extra, int? natural = null)
        {
            unit.Memory.Demoralized.Add(target);
            int bonus = SkillBonusFor(unit, SkillName.Intimidation, "Demoralize", target) + extra;
            int dc = 10 + target.SaveBonus(SaveType.Will, "mental", "fear", "emotion");
            Check.Result roll = natural is int same ? Check.Evaluate(same, same + bonus, dc) : BravadoRoll(unit, "Demoralize", bonus, dc);
            unit.Memory.FailedTalk = roll.Degree == DegreeOfSuccess.Failure ? ("Demoralize", target) : default;
            string text = $"{unit.Name} zastrasza {target.Name}: {RollText(roll, bonus)}.";
            if (target.IsImmune("mental"))
                return text + " Cel jest odporny.";
            if (roll.Degree >= DegreeOfSuccess.Success)
            {
                Inflict(target, Condition.Frightened, roll.Degree == DegreeOfSuccess.CriticalSuccess ? 2 : 1);
                text += $" Strach {target.ConditionValue(Condition.Frightened)}." + HoldFear(unit, target);
            }
            if (roll.Degree == DegreeOfSuccess.CriticalSuccess && unit.Knows("Terrified Retreat") && target.Level < unit.Level)
            {
                Afflict(target, unit, "Terrified Retreat", Condition.Fleeing, 1, EffectEnd.SourceTurnStart, 1);
                text += $" {target.Name} ucieka.";
            }
            return text + Bravado(unit, "Demoralize", roll.Degree);
        }

        private ActionResult Feint(ActionContext c, bool goading)
        {
            bool glamorous = RaisesShield(c.Unit, "glamorous");
            int bonus = SkillBonusFor(c.Unit, SkillName.Deception, "Feint", c.Target) + (c.Unit.Stance?.Feat == "Stumbling Stance" ? 1 : 0) + (glamorous ? ItemBonusOver(c.Player, SkillName.Deception, 1) : 0);
            Check.Result roll = Charmed(c.Unit, BravadoRoll(c.Unit, "Feint", bonus, 10 + c.Target.Perception));
            c.Unit.Memory.FailedTalk = roll.Degree == DegreeOfSuccess.Failure ? ("Feint", c.Target) : default;
            string text = $"{c.Unit.Name} zwodzi {c.Target.Name}: {RollText(roll, bonus)}.";
            bool critical = roll.Degree == DegreeOfSuccess.CriticalSuccess;
            if (glamorous && roll.Degree >= DegreeOfSuccess.Success && c.Player.Core.UsedToday("dazzling-feint") == 0)
            {
                c.Player.Core.UseToday("dazzling-feint");
                Afflict(c.Target, c.Unit, "Dazzling Feint", Condition.Dazzled, 1, EffectEnd.SourceTurnStart, 1);
                text += " Tarcza olśniewa cel.";
            }
            // Overextending Feint: przeciw odsłoniętemu celowi zwód utrudnia mu ataki
            goading |= c.Unit.Knows("Overextending Feint") && (c.Target.IsOffGuard || IsFlanked(c.Unit, c.Target));
            if (roll.Degree >= DegreeOfSuccess.Success && goading)
            {
                c.Target.AddEffect(new ActiveEffect { Name = "Goading Feint", Source = c.Unit, End = EffectEnd.TargetTurnEnd, Turns = 1, AttackPenaltyToSource = 2, EndsAfterOwnStrike = !critical });
                text += " Cel ma -2 do ataków na zwodzącego.";
            }
            else if (roll.Degree >= DegreeOfSuccess.Success)
            {
                bool scoundrel = c.Unit.Knows("Scoundrel");
                // Scoundrel: sukces działa do końca następnej tury, a krytyczny otwiera cel dla całej drużyny
                if (critical && scoundrel)
                    Afflict(c.Target, c.Unit, "Feint", Condition.OffGuard, 1, EffectEnd.SourceTurnEnd, 2);
                else
                    c.Target.AddEffect(new ActiveEffect
                    {
                        Name = "Feint", Source = c.Unit, End = EffectEnd.SourceTurnEnd, Turns = critical || scoundrel ? 2 : 1,
                        OffGuardTo = c.Unit, OffGuardInMeleeOnly = true, EndsWhenStruck = !critical && !scoundrel
                    });
                if (scoundrel && c.Unit.Strikes.Any(s => IsPreciseWeapon(s.Weapon, false)))
                    c.Unit.Actions.GrantFreeStep();
                text += " Cel jest off-guard.";
                if (c.Unit.Knows("Distracting Feint"))
                {
                    ActiveEffect distracted = Timed("Distracting Feint", c.Unit, EffectEnd.SourceTurnEnd, critical || scoundrel ? 2 : 1);
                    distracted.Modifiers.Add(new EffectModifier("mod", ["perception", "reflex"], -2, "circumstance"));
                    c.Target.AddEffect(distracted);
                }
            }
            else if (roll.Degree == DegreeOfSuccess.CriticalFailure)
            {
                c.Unit.AddEffect(new ActiveEffect { Name = "Nieudany Feint", Source = c.Unit, End = EffectEnd.SourceTurnEnd, Turns = 2, OffGuardTo = c.Target, OffGuardInMeleeOnly = true });
                text += $" {c.Unit.Name} odsłania się przed celem.";
            }
            return Done(text + Bravado(c.Unit, "Feint", roll.Degree));
        }

        private ActionResult CreateDiversion(ActionContext c)
        {
            Combatant unit = c.Unit;
            int bonus = SkillBonusFor(unit, SkillName.Deception, "Create a Diversion");
            int natural = Dice.Roll(Dice.DiceSize.D20, 1);
            DegreeOfSuccess best = DegreeOfSuccess.CriticalFailure;
            List<string> fooled = new();
            foreach (Combatant foe in Watchers(unit))
            {
                int dc = 10 + foe.Perception + (unit.Memory.SeenThroughDiversion.Contains(foe) ? 4 : 0);
                Check.Result roll = Check.Evaluate(natural, natural + bonus, dc);
                best = roll.Degree > best ? roll.Degree : best;
                unit.Memory.SeenThroughDiversion.Add(foe);
                if (roll.Degree < DegreeOfSuccess.Success)
                    continue;
                unit.HiddenFrom[foe] = true;
                fooled.Add(foe.Name);
            }
            string text = $"{unit.Name} odwraca uwagę: {natural} + {bonus} = {natural + bonus}. " + (fooled.Count > 0 ? $"Ukrycie przed: {string.Join(", ", fooled)}." : "Nikt się nie nabrał.");
            return Done(text + Bravado(unit, "Create a Diversion", best), stealthy: true);
        }

        private IEnumerable<Combatant> Watchers(Combatant unit) => _order.Where(o => o.Side != unit.Side && !o.IsOut);

        private int HidingBonus(Combatant unit, Combatant foe) => Math.Max(CoverBonus(EffectiveCover(foe.Position, unit, foe, true)), 0) is int cover && cover >= 2 ? cover : 0;

        private string HideRefusal(Combatant unit)
        {
            return Watchers(unit).Any(foe => !unit.IsHiddenFrom(foe) && CanHideFrom(unit, foe)) ? null : "Nie ma się za czym ukryć albo wszyscy już stracili tę jednostkę z oczu.";
        }

        private ActionResult Hide(ActionContext c)
        {
            Combatant unit = c.Unit;
            int natural = Dice.Roll(Dice.DiceSize.D20, 1);
            List<string> lost = new();
            foreach (Combatant foe in Watchers(unit).Where(f => !unit.IsHiddenFrom(f) && CanHideFrom(unit, f)))
            {
                int total = natural + SkillOf(unit, SkillName.Stealth, foe) + HidingBonus(unit, foe);
                if (Check.Evaluate(natural, total, 10 + foe.Perception).Degree < DegreeOfSuccess.Success)
                    continue;
                unit.HiddenFrom[foe] = false;
                lost.Add(foe.Name);
            }
            return Done(lost.Count > 0 ? $"{unit.Name} znika z oczu: {string.Join(", ", lost)}.{Vanish(unit)}" : $"{unit.Name} próbuje się ukryć, ale wszyscy patrzą.", stealthy: true);
        }

        private List<GridPos> SneakCells(Combatant unit)
        {
            if (unit.IsProne || unit.CannotMove)
                return new List<GridPos>();
            int feet = unit.Knows("Swift Sneak") || unit.HasModifier(FullSneakKind) ? unit.SpeedFeet : unit.SpeedFeet / 2;
            return ReachableFor(unit, feet).Keys.ToList();
        }

        private ActionResult Sneak(ActionContext c)
        {
            Combatant unit = c.Unit;
            List<Combatant> unaware = unit.HiddenFrom.Keys.ToList();
            MovePath path = PathFor(unit, unit.SpeedFeet, c.Point);
            string stopped = MoveAlong(unit, path.Squares, false);
            if (unit.IsOut)
                return Done(stopped);
            int natural = Dice.Roll(Dice.DiceSize.D20, 1);
            List<string> noticed = new();
            foreach (Combatant foe in unaware.Where(f => !f.IsOut))
            {
                int total = natural + SkillOf(unit, SkillName.Stealth, foe) + HidingBonus(unit, foe) + CharmBonus(unit);
                // Sneak Adept: zwykła porażka liczy się jak sukces
                DegreeOfSuccess needed = unit.Knows("Sneak Adept") ? DegreeOfSuccess.Failure : DegreeOfSuccess.Success;
                if (CanHideFrom(unit, foe) && Check.Evaluate(natural, total, 10 + foe.Perception).Degree >= needed)
                    unit.HiddenFrom[foe] = false;
                else if (unit.HiddenFrom.Remove(foe))
                    noticed.Add(foe.Name);
            }
            return Done($"{unit.Name} skrada się{(noticed.Count > 0 ? $", ale widzi to {string.Join(", ", noticed)}" : "")}.{Vanish(unit)}", stealthy: unit.HiddenFrom.Count > 0);
        }

        private string SeekRefusal(Combatant unit) => _order.Any(o => !o.IsOut && o.Side != unit.Side && o.IsHiddenFrom(unit)) ? null : "Nikt się przed tą jednostką nie ukrywa.";

        private ActionResult Seek(ActionContext c) => Done(SeekText(c.Unit));

        private string SeekText(Combatant unit)
        {
            unit.Memory.Sought = true;
            int natural = Dice.Roll(Dice.DiceSize.D20, 1);
            List<string> found = new();
            foreach (Combatant hidden in _order.Where(o => !o.IsOut && o.Side != unit.Side && o.IsHiddenFrom(unit)).ToList())
            {
                int bonus = unit.Perception + (unit.Memory.Hunts(hidden) ? 2 : 0);
                if (Check.Evaluate(natural, natural + bonus, 10 + SkillOf(hidden, SkillName.Stealth)).Degree < DegreeOfSuccess.Success)
                    continue;
                hidden.HiddenFrom.Remove(unit);
                found.Add(hidden.Name);
            }
            found.AddRange(SeekHazards(unit, natural));
            return found.Count > 0 ? $"{unit.Name} wypatruje: {string.Join(", ", found)}." : $"{unit.Name} wypatruje, ale nikogo nie znajduje.";
        }

        // ---------- ruch ----------

        private List<GridPos> CrawlCells(Combatant unit)
        {
            if (!unit.IsProne || unit.CannotMove || unit.SpeedFeet < 10)
                return new List<GridPos>();
            int feet = 5;
            if (unit is PlayerCombatant player && player.Knows("Nimble Crawl"))
                feet = player.Core.GetSkillRank(SkillName.Acrobatics, player.ClassStats) >= ProficiencyRank.Master ? unit.SpeedFeet : Math.Max(unit.SpeedFeet / 2, 5);
            return ReachableFor(unit, feet).Keys.ToList();
        }

        private ActionResult Crawl(ActionContext c)
        {
            MovePath path = PathFor(c.Unit, c.Unit.SpeedFeet, c.Point);
            string stopped = MoveAlong(c.Unit, path.Squares, false);
            return Done(stopped ?? $"{c.Unit.Name} czołga się {path.CostFeet} stóp.");
        }

        private static int LeapFeet(Combatant unit)
        {
            if (unit.SpeedFeet < 15)
                return 0;
            // Potion of Leaping: każdy skok jak zaklęcie Jump
            if (unit.HasModifier("leap"))
                return 30;
            bool athlete = IsAthlete(unit);
            int feet = (unit.SpeedFeet >= 30 ? 15 : 10) + (athlete ? 5 : 0);
            return feet + (unit.Knows("Dancing Leaf") ? 5 : 0) + (unit.Knows("Powerful Leap") ? 5 : 0) + (unit.Stance?.Feat == "Crane Stance" ? 5 : 0);
        }

        // Skok nad wodą i trudnym terenem, ale nie przez ściany ani nad jednostkami
        private List<GridPos> JumpCells(Combatant unit, int feet)
        {
            if (unit.IsProne || unit.CannotMove)
                return new List<GridPos>();
            return Grid.AllCells().Where(pos => pos != unit.Position && BattleGrid.DistanceFeet(unit.Position, pos) <= feet && CanStand(unit, pos)
                && Grid.HasLineOfSight(unit.Position, pos)
                && Grid.CellsBetween(unit.Position, pos).All(cell => !Grid.IsSolid(cell) && !IsOtherAt(unit, cell))).ToList();
        }

        // Zwraca opis, gdy jednostka padła przed skokiem
        private string Jump(Combatant unit, GridPos landing)
        {
            ReactiveStrikeOutcome reaction = TriggerReactiveStrikes(unit, move: true);
            if (reaction == ReactiveStrikeOutcome.UnitFell)
                return $"{unit.Name} pada, zanim skoczy.";
            if (reaction == ReactiveStrikeOutcome.ActionInterrupted)
                return $"{unit.Name} nie skacze, ruch przerwany.";
            unit.Position = landing;
            EnterZones(unit);
            TriggerReadiedStrikes(unit);
            return null;
        }

        // Uproszczenie: rozbieg jest wliczony w akcję i nie przesuwa jednostki, a skok niedoskakujący ląduje na ostatnim wolnym polu po drodze
        private ActionResult LongJump(ActionContext c)
        {
            Combatant unit = c.Unit;
            int bonus = SkillOf(unit, SkillName.Athletics);
            Check.Result roll = Check.Roll(bonus, LongJumpDc - (IsAthlete(unit) ? 10 : 0));
            int feet = roll.Degree >= DegreeOfSuccess.Success ? Math.Min(roll.Total / 5 * 5 + (unit.Knows("Dancing Leaf") ? 5 : 0), unit.SpeedFeet) : LeapFeet(unit);
            List<GridPos> line = Grid.CellsBetween(unit.Position, c.Point).Append(c.Point).ToList();
            GridPos landing = line.LastOrDefault(p => BattleGrid.DistanceFeet(unit.Position, p) <= feet && CanStand(unit, p), unit.Position);
            int jumped = BattleGrid.DistanceFeet(unit.Position, landing);
            string stopped = Jump(unit, landing);
            if (stopped == null && roll.Degree == DegreeOfSuccess.CriticalFailure)
                unit.IsProne = true;
            return Done(stopped ?? $"{unit.Name} skacze: {RollText(roll, bonus)}, {jumped} stóp{(unit.IsProne ? " i pada" : "")}.");
        }

        // Wejście na pole wroga i wyjście po jego drugiej stronie. Pole wroga kosztuje jak trudny teren.
        private (MovePath Approach, GridPos Exit)? TumblePath(Combatant unit, Combatant foe)
        {
            if (unit.IsProne || unit.CannotMove)
                return null;
            (MovePath Approach, GridPos Exit)? best = null;
            double bestScore = double.MinValue;
            Func<GridPos, MovePath> approaches = Movement.PathsFrom(Grid, unit.Position, unit.SpeedFeet, pos => IsFoeAt(unit, pos), pos => IsOtherAt(unit, pos), TerrainFor(unit), unit.Width);
            foreach (GridPos exit in Grid.AllCells().Where(p => p != unit.Position && FeetFrom(unit, p, foe) is > 0 and <= 5 && CanStand(unit, p)))
            {
                GridPos entry = new(Mirror(exit.X, unit.Width, foe.Position.X, foe.Width) - unit.Width / 2, Mirror(exit.Y, unit.Width, foe.Position.Y, foe.Width) - unit.Width / 2);
                MovePath approach = entry == unit.Position ? new MovePath([entry], 0) : approaches(entry);
                int left = unit.SpeedFeet - (approach?.CostFeet ?? 1000) - 10 * foe.Width - 5 * unit.Width;
                if (left < 0)
                    continue;
                // Najlepiej tam, gdzie po drugiej stronie stoi sojusznik, a potem najbliżej
                double score = (IsFlankedFrom(exit, unit, foe) ? 1000 : 0) + left;
                if (score > bestScore)
                {
                    bestScore = score;
                    best = (approach, exit);
                }
            }
            return best;
        }

        private ActionResult TumbleThrough(ActionContext c)
        {
            Combatant unit = c.Unit;
            (MovePath approach, GridPos exit) = TumblePath(unit, c.Target).Value;
            if (approach.Squares.Count > 1 && MoveAlong(unit, approach.Squares, false) is string stopped)
                return Done(stopped);
            int bonus = SkillBonusFor(unit, SkillName.Acrobatics, "Tumble Through", c.Target);
            Check.Result roll = BravadoRoll(unit, "Tumble Through", bonus, 10 + c.Target.SaveBonus(SaveType.Reflex));
            string text = $"{unit.Name} przetacza się przez pole {c.Target.Name}: {RollText(roll, bonus)}.";
            if (roll.Degree < DegreeOfSuccess.Success)
            {
                string bravado = Bravado(unit, "Tumble Through", roll.Degree);
                if (TriggerReactiveStrikes(unit, move: true) == ReactiveStrikeOutcome.UnitFell)
                    return Done($"{text} {unit.Name} pada.");
                return Done(text + bravado);
            }
            unit.Position = exit;
            EnterZones(unit);
            if (unit.Knows("Tumble Behind (Rogue)") || unit.Knows("Tumble Behind (Swashbuckler)"))
            {
                c.Target.AddEffect(new ActiveEffect { Name = "Tumble Behind", Source = unit, End = EffectEnd.SourceTurnEnd, Turns = 1, OffGuardTo = unit, EndsWhenStruck = true });
                text += " Cel jest off-guard.";
            }
            return Done(text + Bravado(unit, "Tumble Through", roll.Degree));
        }

        // ---------- pozostałe ----------

        // Uproszczenie: nowe miejsce celu wybiera gra, najpierw takie, przy którym jest flankowany, potem najdalsze od jego sojuszników
        private int MoveWithinReach(Combatant mover, Combatant target, int feet, int reach)
        {
            List<GridPos> options = Movement.Reachable(Grid, target.Position, feet, pos => IsOtherAt(target, pos), pos => IsOtherAt(target, pos), TerrainFor(target), target.Width).Keys
                .Where(p => FeetFrom(target, p, mover) <= reach).ToList();
            if (options.Count == 0)
                return 0;
            GridPos start = target.Position;
            GridPos best = options.OrderByDescending(p =>
            {
                target.Position = p;
                bool flanked = _order.Any(a => a.Side == mover.Side && !a.IsOut && IsFlanked(a, target));
                int away = _order.Where(o => o.Side == target.Side && o != target && !o.IsOut).Select(o => BattleGrid.DistanceFeet(o, target)).DefaultIfEmpty(0).Min();
                return (flanked ? 1000 : 0) + away;
            }).First();
            target.Position = best;
            EnterHazards(target);
            return BattleGrid.DistanceFeet(start, best);
        }

        private ActionResult RepositionRoll(Combatant attacker, Combatant target)
        {
            ManeuverSetup setup = PrepareManeuver(attacker, ManeuverType.Reposition, target.HeldBy == attacker);
            int bonus = ManeuverBonus(ManeuverType.Reposition, attacker, target, setup);
            RegisterAttack(attacker);
            Check.Result roll = BravadoRoll(attacker, "Reposition", bonus, ManeuverDc(target, SaveType.Fortitude), target);
            string extras = Bravado(attacker, "Reposition", roll.Degree) + Bully(attacker, target, roll.Degree);
            if (roll.Degree >= DegreeOfSuccess.Success)
                extras += $" Przesunięcie: {MoveWithinReach(attacker, target, roll.Degree == DegreeOfSuccess.CriticalSuccess ? 10 : 5, setup.Reach)} stóp.";
            else if (roll.Degree == DegreeOfSuccess.CriticalFailure)
                extras += $" {target.Name} przesuwa atakującego o {MoveWithinReach(target, attacker, 5, AttackRules.DefaultMeleeReachFeet)} stóp.";
            return Done(ManeuverSummary(attacker, "przestawia", target, roll, bonus, extras));
        }

        // Pomocnik czeka z reakcją na najbliższy atak sojusznika
        private int AidFor(Combatant unit, ref string extras)
        {
            Combatant helper = _order.FirstOrDefault(c => c.Memory.AidTarget == unit && CanReact(c));
            if (helper == null)
                return 0;
            helper.Memory.AidTarget = null;
            helper.Actions.UseReaction();
            StrikeOption best = helper.Strikes.OrderByDescending(s => helper.AttackBonus(s, false)).FirstOrDefault();
            int bonus = best == null ? helper.Level : helper.AttackBonus(best, false);
            ProficiencyRank rank = best != null && helper is PlayerCombatant armed ? armed.Core.GetWeaponRank(best.Weapon, armed.ClassStats) : ProficiencyRank.Trained;
            if (helper is PlayerCombatant speaker && helper.Knows("One for All") && SkillOf(helper, SkillName.Diplomacy) > bonus)
            {
                bonus = SkillOf(helper, SkillName.Diplomacy);
                rank = speaker.Core.GetSkillRank(SkillName.Diplomacy, speaker.ClassStats);
            }
            Check.Result roll = Check.Roll(bonus, AidDc);
            if (helper.Knows("One for All") && roll.Degree >= DegreeOfSuccess.Failure)
                GainPanache(helper, roll.Degree == DegreeOfSuccess.Failure);
            int aid = roll.Degree switch
            {
                DegreeOfSuccess.CriticalSuccess => rank >= ProficiencyRank.Legendary ? 4 : rank >= ProficiencyRank.Master ? 3 : 2,
                DegreeOfSuccess.Success => 1,
                DegreeOfSuccess.CriticalFailure => -1,
                _ => 0
            };
            extras += $" {helper.Name} pomaga ({(aid < 0 ? "" : "+")}{aid}).";
            return aid;
        }

        private ActionResult Ready(ActionContext c)
        {
            c.Unit.Memory.ReadiedStrike = c.Strike;
            c.Unit.Memory.ReadiedPenaltyAttacks = c.Unit.Actions.AttacksThisTurn;
            ActionResult result = Done($"{c.Unit.Name} czeka z ciosem ({c.Strike.Name}) na wroga, który podejdzie.");
            EndTurn();
            return result;
        }

        private string DelayRefusal(Combatant unit)
        {
            if (unit.Memory.Delayed || unit.Actions.MainActions < ActionTracker.MaxMainAction || unit.Memory.UsedThisTurn.Count > 0 || unit.Memory.LastAction != null)
                return "Turę można odłożyć tylko na jej początku.";
            return NextStanding() < 0 ? "W tej rundzie nikt już po tej jednostce nie działa." : null;
        }

        private int NextStanding()
        {
            for (int i = _turnIndex + 1; i < _order.Count; i++)
            {
                if (!_order[i].IsOut)
                    return i;
            }
            return -1;
        }

        // Tura wraca zaraz po następnej przytomnej jednostce; można ją odłożyć ponownie w kolejnej rundzie
        private ActionResult Delay(ActionContext c)
        {
            Combatant unit = c.Unit;
            int next = NextStanding();
            unit.Memory.UsedThisTurn.Clear();
            TickPersistentDamage(unit);
            ActionResult result = Done($"{unit.Name} odkłada turę i działa po {_order[next].Name}.");
            ReportFallen();
            if (CheckVictory())
                return result;
            unit.Actions.UseReaction();
            unit.Memory.Delayed = true;
            _order.Remove(unit);
            _order.Insert(next, unit);
            CombatantsChanged?.Invoke();
            BeginTurn();
            return result;
        }

        private static readonly SkillName[] KnowledgeSkills = [SkillName.Arcana, SkillName.Nature, SkillName.Occultism, SkillName.Religion, SkillName.Society];

        // Uproszczenie: nieumarłych rozpoznaje Religia, a pozostałych Natura albo Społeczeństwo, co lepsze
        private ActionResult RecallKnowledge(ActionContext c, int extra = 0) => Done(RecallText(c.Unit, c.Target, extra));

        private string RecallText(Combatant unit, Combatant target, int extra = 0, Action<DegreeOfSuccess> learned = null, SkillName? instead = null)
        {
            unit.Memory.Recalled.Add(target);
            SkillName skill = target.IsUndead ? SkillName.Religion
                : SkillOf(unit, SkillName.Nature, target) > SkillOf(unit, SkillName.Society, target) ? SkillName.Nature : SkillName.Society;
            skill = instead ?? skill;
            int bonus = SkillOf(unit, skill, target) + extra;
            Check.Result roll = Assure(unit, skill, bonus, LevelDc(target.Level));
            if (unit.Knows("Just the Facts"))
                roll = roll with { Degree = Check.Shift(roll.Degree, 1) };
            learned?.Invoke(roll.Degree);
            string text = $"{unit.Name} przypomina sobie wiedzę o {target.Name}: {RollText(roll, bonus)}.";
            if (roll.Degree < DegreeOfSuccess.Success)
                return text;

            unit.Memory.Identified.Add(target);
            if (roll.Degree == DegreeOfSuccess.CriticalSuccess && unit.Knows("Knowledge is Power (Wizard)"))
                Outwit(unit, target);
            SaveType weakest = Enum.GetValues<SaveType>().OrderBy(s => target.SaveBonus(s)).First();
            text += $" AC {target.ArmorClass}, HP {target.Health.CurrentHp}, najsłabszy rzut: {weakest}.";
            if (roll.Degree == DegreeOfSuccess.CriticalSuccess)
                text += $" Percepcja {target.Perception}, poziom {target.Level}{(target.HasReactiveStrike ? ", zna Reactive Strike" : "")}{(target.AreaAbility != null ? $", zdolność: {target.AreaAbility.Name}" : "")}.";
            if (unit.Knows("Mastermind"))
            {
                bool critical = roll.Degree == DegreeOfSuccess.CriticalSuccess;
                target.AddEffect(new ActiveEffect { Name = "Mastermind", Source = unit, End = EffectEnd.SourceTurnStart, Turns = critical ? 10 : 1, OffGuardTo = unit });
                text += " Cel jest off-guard wobec tej postaci.";
            }
            // Additional Recollection: sukces przy zdobyczy daje od razu test o kimś jeszcze
            if (unit.Memory.Hunts(target) && unit.Knows("Additional Recollection")
                && _order.FirstOrDefault(o => o != target && CanAttack(unit, o) && !unit.Memory.Recalled.Contains(o) && !o.IsHiddenFrom(unit) && Grid.HasLineOfSight(unit, o)) is Combatant other)
                text += " " + RecallText(unit, other);
            return text;
        }

        private ActionResult Stabilize(ActionContext c)
        {
            int bonus = SkillOf(c.Unit, SkillName.Medicine);
            Check.Result roll = Check.Roll(bonus, 15 + c.Target.Health.Dying);
            string text = $"{c.Unit.Name} ratuje {c.Target.Name}: {RollText(roll, bonus)}.";
            if (roll.Degree >= DegreeOfSuccess.Success)
            {
                while (c.Target.Health.Dying > 0)
                    c.Target.Health.DecreaseDying();
                c.Target.Health.IncreaseWounded();
                text += $" {c.Target.Name} przestaje umierać.";
            }
            else if (roll.Degree == DegreeOfSuccess.CriticalFailure)
            {
                c.Target.Health.IncreaseDying();
                text += $" Dying {c.Target.Health.Dying}.";
            }
            return Done(text);
        }

        private ActionResult StopBleeding(ActionContext c)
        {
            int bonus = SkillOf(c.Unit, SkillName.Medicine);
            Check.Result roll = Check.Roll(bonus, 15);
            string text = $"{c.Unit.Name} tamuje krwawienie {c.Target.Name}: {RollText(roll, bonus)}.";
            // Skuteczna pomoc daje od razu płaski test z DC 10 zamiast 15
            if (roll.Degree >= DegreeOfSuccess.Success && Dice.Roll(Dice.DiceSize.D20, 1) >= 10)
            {
                c.Target.Persistent.Remove("bleed");
                text += " Krwawienie ustaje.";
            }
            else if (roll.Degree == DegreeOfSuccess.CriticalFailure)
            {
                text += $" Rana puszcza: {DealDamage(null, c.Target, DiceFormula.Roll(c.Target.Persistent["bleed"].Formula), "bleed")} obrażeń.";
            }
            return Done(text);
        }
    }
}
