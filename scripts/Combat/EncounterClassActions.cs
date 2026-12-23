using System;
using System.Collections.Generic;
using System.Linq;
using Tracefinder.Character;
using Tracefinder.Gameplay;
using Tracefinder.Items;

namespace Tracefinder.Combat
{
    // Skutki akcji klas i featów. Źródło: dane Foundry, packs/pf2e/{feats,actions/class}.
    public partial class Encounter
    {
        // ---------- Strike z dodatkami ----------

        private ActionResult StrikeAction(ActionContext c, StrikeSpec spec, Func<StrikeResult, string> after = null, int countsAs = 1, bool finisher = false)
        {
            StrikeResult result = MakeStrike(c.Unit, c.Target, c.Strike, spec);
            for (int i = 1; i < countsAs; i++)
                RegisterAttack(c.Unit);
            string extra = c.Unit.IsOut ? "" : after?.Invoke(result) ?? "";
            if (finisher)
                extra += EndFinisher(c.Unit, result);
            return FinishStrike(c.Unit, result, extra);
        }

        // Dwa ciosy w ten sam cel z rosnącą karą; odporność liczy się raz, gdy oba trafią
        private (StrikeResult First, StrikeResult Second) StrikeTwice(ActionContext c)
        {
            StrikeResult first = MakeStrike(c.Unit, c.Target, c.Strike, StrikeSpec.Plain);
            if (c.Unit.IsOut || c.Target.IsOut || !c.Unit.Strikes.Contains(c.Strike) || StrikeRefusal(c.Unit, c.Target, c.Strike) != null)
                return (first, null);
            return (first, MakeStrike(c.Unit, c.Target, c.Strike, new StrikeSpec { SkipsResistance = first.HitForDamage }));
        }

        private ActionResult FinishPair(ActionContext c, StrikeResult first, StrikeResult second, string extra = "")
        {
            ActionResult result = Done(first.Summary + (second == null ? "" : " " + second.Summary) + extra);
            AfterAttack();
            StrikeResult hit = first.Hit ? first : second;
            if (hit is { Hit: true, Thrown: false } && hit.Strike.Weapon.Kind == WeaponKind.Melee)
                TriggerOpportuneBackstab(c.Unit, hit.Target);
            return result;
        }

        private ActionResult FlurryOfBlows(ActionContext c)
        {
            // Stumbling Feint: udany zwód przed serią otwiera cel na oba ciosy
            if (c.Unit.Knows("Stumbling Feint") && c.Unit.Stance?.Feat == "Stumbling Stance")
            {
                Feint(c, false);
                if (c.Target.Effects.Any(e => e.Name == "Feint" && e.Source == c.Unit))
                    c.Target.AddEffect(new ActiveEffect { Name = "Stumbling Feint", Source = c.Unit, End = EffectEnd.SourceTurnEnd, Turns = 1, OffGuardTo = c.Unit, OffGuardInMeleeOnly = true });
            }
            (StrikeResult first, StrikeResult second) = StrikeTwice(c);
            string extra = "";
            if (second != null && (first.HitForDamage || second.HitForDamage) && !c.Target.IsOut && c.Unit.Knows("Stunning Blows"))
            {
                Check.Result save = AbilitySave(c.Unit, c.Target, SaveType.Fortitude, DcOf(c.Unit), incapacitation: true);
                int stunned = save.Degree == DegreeOfSuccess.CriticalFailure ? 3 : save.Degree == DegreeOfSuccess.Failure ? 1 : 0;
                extra = $" Stunning Blows: {DegreeName(save.Degree)}.";
                if (stunned > 0)
                    Inflict(c.Target, Condition.Stunned, stunned);
            }
            return FinishPair(c, first, second, extra);
        }

        // Druga strzała leci w najbliższego innego wroga, a z Triple Shot może trafić w ten sam cel
        private ActionResult DoubleShot(ActionContext c)
        {
            int before = c.Unit.Actions.AttacksThisTurn;
            StrikeSpec spec = new() { AttackModifier = c.Unit.Stance?.Feat == MultishotStance ? -1 : -2, AttacksBefore = before };
            StrikeResult first = MakeStrike(c.Unit, c.Target, c.Strike, spec);
            Combatant second = SecondShotTarget(c.Unit, c.Target, c.Strike);
            StrikeResult next = c.Unit.IsOut || second == null ? null : MakeStrike(c.Unit, second, c.Strike, spec);
            return FinishPair(c, first, next);
        }

        private Combatant SecondShotTarget(Combatant unit, Combatant first, StrikeOption strike)
        {
            if (unit.Knows("Triple Shot") && !first.IsOut)
                return first;
            return _order.Where(o => o != first && StrikeRefusal(unit, o, strike) == null).OrderBy(o => BattleGrid.DistanceFeet(unit, o)).FirstOrDefault();
        }

        // Jeden rzut porównany z dwoma celami. Uproszczenie: obrażenia losują się dla każdego celu osobno.
        private ActionResult StrikeBoth(ActionContext c, Combatant second, bool finisher, bool pierces = false)
        {
            int before = c.Unit.Actions.AttacksThisTurn;
            StrikeResult first = MakeStrike(c.Unit, c.Target, c.Strike, new StrikeSpec { AttacksBefore = before, IsFinisher = finisher });
            StrikeResult next = null;
            if (first.Roll != null && !c.Unit.IsOut && second is { IsOut: false })
                next = MakeStrike(c.Unit, second, c.Strike, new StrikeSpec { AttacksBefore = before, IsFinisher = finisher, Natural = first.Roll.Natural, IgnoresLesserCover = pierces });
            else
                RegisterAttack(c.Unit);
            return FinishPair(c, first, next, finisher ? EndFinisher(c.Unit, first) : "");
        }

        private Combatant SwipeSecond(Combatant unit, Combatant first, StrikeOption strike)
        {
            return _order.FirstOrDefault(o => o != first && BattleGrid.DistanceFeet(o, first) <= 5 && StrikeRefusal(unit, o, strike, true) == null);
        }

        private Combatant BehindOf(Combatant unit, Combatant first)
        {
            Combatant second = UnitAt(MirrorCell(unit, first));
            return second != null && CanAttack(unit, second) ? second : null;
        }

        private ActionResult WhirlwindStrike(ActionContext c)
        {
            int before = c.Unit.Actions.AttacksThisTurn;
            List<string> texts = new();
            foreach (Combatant foe in _order.Where(o => StrikeRefusal(c.Unit, o, c.Strike, true) == null).ToList())
            {
                if (!c.Unit.IsOut && !foe.IsOut)
                    texts.Add(MakeStrike(c.Unit, foe, c.Strike, new StrikeSpec { AttacksBefore = before }).Summary);
            }
            ActionResult result = Done(string.Join(" ", texts));
            AfterAttack();
            return result;
        }

        // ---------- ruch i cios ----------

        private string ChargeRefusal(ActionContext c, int strides)
        {
            if (c.Unit.IsProne || c.Unit.CannotMove)
                return "Ta jednostka nie może się teraz ruszyć.";
            if (c.Target == null || StrikeRefusal(c.Unit, c.Target, c.Strike, true) == null)
                return null;
            return PathNextTo(c.Unit, c.Target, c.Unit.SpeedFeet * strides, AttackRules.MeleeReachFeet(c.Strike.Weapon)) == null ? "Nie da się dobiec do tego celu." : null;
        }

        private ActionResult Charge(ActionContext c, int strides, StrikeSpec special = null)
        {
            string text = "";
            if (StrikeRefusal(c.Unit, c.Target, c.Strike, true) != null)
            {
                MovePath path = PathNextTo(c.Unit, c.Target, c.Unit.SpeedFeet * strides, AttackRules.MeleeReachFeet(c.Strike.Weapon));
                string stopped = MoveAlong(c.Unit, path.Squares, false);
                text = $"{c.Unit.Name} szarżuje {path.CostFeet} stóp. ";
                if (c.Unit.IsOut || StrikeRefusal(c.Unit, c.Target, c.Strike, true) != null)
                    return Done(stopped ?? text.Trim());
            }
            // Onslaught Hide wzmacnia cios z Sudden Charge
            StrikeSpec spec = special ?? (strides == 2 && Wields(c.Unit, "onslaught") ? new StrikeSpec { DamageModifier = Dice.Roll(Dice.DiceSize.D8, 1) } : StrikeSpec.Plain);
            StrikeResult result = MakeStrike(c.Unit, c.Target, c.Strike, spec);
            result.Summary = text + result.Summary + (spec.IsFinisher && !c.Unit.IsOut ? EndFinisher(c.Unit, result) : "");
            return FinishStrike(c.Unit, result);
        }

        // Pole kroku, z którego nadal da się strzelić, możliwie daleko od wrogów
        private GridPos? RetreatSquare(ActionContext c)
        {
            if (c.Unit.IsProne || c.Unit.CannotMove)
                return null;
            GridPos start = c.Unit.Position;
            GridPos? best = null;
            int bestDistance = -1;
            foreach (GridPos pos in StepTargets())
            {
                c.Unit.Position = pos;
                int distance = _order.Where(o => o.Side != c.Unit.Side && !o.IsOut).Select(o => BattleGrid.DistanceFeet(o, pos)).DefaultIfEmpty(0).Min();
                if (distance > bestDistance && StrikeRefusal(c.Unit, c.Target, c.Strike) == null)
                    (best, bestDistance) = (pos, distance);
            }
            c.Unit.Position = start;
            return best;
        }

        private ActionResult PartingShot(ActionContext c)
        {
            c.Unit.Position = RetreatSquare(c).Value;
            EnterZones(c.Unit);
            if (c.Unit.IsOut || StrikeRefusal(c.Unit, c.Target, c.Strike) != null)
                return Done($"{c.Unit.Name} odskakuje.");
            return StrikeAction(c, new StrikeSpec { OffGuard = true });
        }

        private GridPos? KickLanding(ActionContext c)
        {
            List<GridPos> near = JumpCells(c.Unit, LeapFeet(c.Unit)).Where(p => BattleGrid.DistanceFeet(p, c.Target) <= 5).ToList();
            return near.Count == 0 ? null : near.OrderByDescending(p => IsFlankedFrom(p, c.Unit, c.Target)).ThenBy(p => BattleGrid.DistanceFeet(p, c.Unit)).First();
        }

        private ActionResult FlyingKick(ActionContext c)
        {
            string stopped = Jump(c.Unit, KickLanding(c).Value);
            if (stopped != null || c.Unit.IsOut || StrikeRefusal(c.Unit, c.Target, c.Strike) != null)
                return Done(stopped ?? $"{c.Unit.Name} skacze, ale nie dosięga celu.");
            return StrikeAction(c, StrikeSpec.Plain);
        }

        // ---------- finiszery ----------

        private string EndFinisher(Combatant unit, StrikeResult result)
        {
            RemoveWhere(unit, e => e.Name == Combatant.PanacheName);
            unit.Memory.UsedFinisher = true;
            if (result.Hit && result.Target.IsOut && unit.Knows("Finishing Follow-Through"))
            {
                GainPanache(unit);
                return $" {unit.Name} zachowuje panache.";
            }
            if (!result.Hit || result.Target.IsOut || !unit.Knows("Exemplary Finisher"))
                return "";
            Combatant target = result.Target;
            if (unit.Knows("Battledancer"))
                unit.Actions.GrantFreeStep();
            if (unit.Knows("Braggart"))
                unit.Memory.Demoralized.Remove(target);
            if (unit.Knows("Fencer"))
                Afflict(target, unit, "Exemplary Finisher", Condition.OffGuard, 1, EffectEnd.SourceTurnStart, 1);
            if (unit.Knows("Rascal"))
                AddModifier(target, unit, "Exemplary Finisher", EffectEnd.SourceTurnStart, 1, "speed", -10, "circumstance");
            if (unit.Knows("Wit"))
                target.AddEffect(new ActiveEffect { Name = "Exemplary Finisher", Source = unit, End = EffectEnd.SourceTurnStart, Turns = 1, AttackPenaltyToSource = 2 });
            return " Exemplary Finisher.";
        }

        // Gimnastyk dokłada obrażenia przeciw trzymanym i powalonym
        private static int GymnastBonus(ActionContext c)
        {
            bool exposed = c.Target.IsProne || c.Target.IsHeld;
            return exposed && c.Unit.Knows("Exemplary Finisher") && c.Unit.Knows("Gymnast") ? 2 * DiceOf(c.Strike) : 0;
        }

        private static int DiceOf(StrikeOption strike) => strike.Weapon.DiceNumber + (strike.Carried?.EffectiveStriking ?? 0);

        private ActionResult Finisher(ActionContext c, Func<StrikeResult, string> after = null, bool halfOnMiss = false)
        {
            StrikeSpec spec = new() { IsFinisher = true, DamageModifier = GymnastBonus(c), GlancingDamage = halfOnMiss ? PreciseStrikeDamage(c.Unit, true) / (c.Unit.Knows("Precise Finisher") ? 1 : 2) : 0 };
            return StrikeAction(c, spec, after, finisher: true);
        }

        private string StunningFinisher(ActionContext c, StrikeResult result)
        {
            if (!result.Hit || c.Target.IsOut)
                return "";
            Check.Result save = AbilitySave(c.Unit, c.Target, SaveType.Fortitude, DcOf(c.Unit), incapacitation: true);
            if (save.Degree == DegreeOfSuccess.Success && c.Target.Actions.Reaction > 0)
                c.Target.Actions.UseReaction();
            else if (save.Degree <= DegreeOfSuccess.Failure)
                Inflict(c.Target, Condition.Stunned, save.Degree == DegreeOfSuccess.CriticalFailure ? 3 : 1);
            return $" Rzut na Fortitude: {DegreeName(save.Degree)}.";
        }

        // ---------- pozostałe ----------

        private string HoldAfterHit(ActionContext c, StrikeResult result)
        {
            if (!result.Hit || c.Target.IsOut || c.Unit.Held != null)
                return "";
            c.Unit.Hold(c.Target, false);
            return $" {c.Target.Name} zostaje złapany w chwyt.";
        }

        // Shove bez rzutu po trafieniu
        private string ShoveAfterHit(ActionContext c, StrikeResult result, bool onlyPush = false)
        {
            if (c.Target.IsOut)
                return "";
            if (!onlyPush && result.Degree is DegreeOfSuccess.Failure or DegreeOfSuccess.Success or DegreeOfSuccess.CriticalSuccess)
                Afflict(c.Target, c.Unit, "Brutish Shove", Condition.OffGuard, 1, EffectEnd.SourceTurnEnd, 1);
            bool far = !onlyPush && c.Unit.Knows("Flinging Shove");
            if (far && result.Roll != null && result.Degree == DegreeOfSuccess.Failure)
                return PushText(c.Unit, c.Target, 5);
            return result.Hit ? PushText(c.Unit, c.Target, (result.Critical ? 10 : 5) * (far ? 2 : 1)) : "";
        }

        private string DazingSave(ActionContext c, StrikeResult result)
        {
            if (!result.Hit || c.Target.IsOut)
                return "";
            Check.Result save = AbilitySave(c.Unit, c.Target, SaveType.Fortitude, DcOf(c.Unit), incapacitation: true);
            int stunned = 3 - (int)save.Degree;
            if (stunned > 0)
                Inflict(c.Target, Condition.Stunned, stunned);
            return $" Rzut na Fortitude: {DegreeName(save.Degree)}.";
        }

        private ActionResult SlamDown(ActionContext c)
        {
            int before = c.Unit.Actions.AttacksThisTurn;
            StrikeResult result = MakeStrike(c.Unit, c.Target, c.Strike, new StrikeSpec { CountsForPenalty = false, AttacksBefore = before });
            ActionResult done = FinishStrike(c.Unit, result);
            if (result.HitForDamage && !c.Target.IsOut && !c.Unit.IsOut && State == EncounterState.InProgress)
            {
                if (c.Unit.Knows("Crashing Slam") && FreeManeuverRefusal(ManeuverType.Trip, c.Target, WieldsTwoHanded(c.Unit)) == null)
                    return CrashDown(c, done);
                ActionResult trip = Trip(c.Target, true);
                if (trip.Success)
                {
                    RegisterAttack(c.Unit);
                    return new ActionResult(true, done.Message + " " + trip.Message);
                }
            }
            RegisterAttack(c.Unit);
            RegisterAttack(c.Unit);
            return done;
        }

        private int RageRoundsLeft(Combatant unit) => unit.Effects.Where(e => e.Name == Combatant.RageName).Select(e => e.Turns).DefaultIfEmpty(0).Max();

        private ActionResult FuriousFinish(ActionContext c)
        {
            int left = Math.Min(RageRoundsLeft(c.Unit), RageRounds);
            return StrikeAction(c, new StrikeSpec { DamageModifier = left }, _ =>
            {
                ShedRage(c.Unit);
                ActiveEffect tired = Timed("Furious Finish", c.Unit, EffectEnd.Never, 0);
                tired.Conditions[Condition.Fatigued] = 1;
                c.Unit.AddEffect(tired);
                return " Szał mija.";
            });
        }

        private ActionResult TerrifyingHowl(ActionContext c)
        {
            List<string> texts = Watchers(c.Unit).Where(f => BattleGrid.DistanceFeet(c.Unit, f) <= 30 && !c.Unit.Memory.Demoralized.Contains(f))
                .ToList().Select(f => DemoralizeRoll(c.Unit, f, 0)).ToList();
            return Done(string.Join(" ", texts));
        }

        private ActionResult DragonRoar(ActionContext c)
        {
            int dc = 10 + SkillOf(c.Unit, SkillName.Intimidation);
            List<string> scared = new();
            foreach (Combatant foe in Watchers(c.Unit).Where(f => BattleGrid.DistanceFeet(c.Unit, f) <= 15 && !f.IsImmune("mental")).ToList())
            {
                Check.Result save = AbilitySave(c.Unit, foe, SaveType.Will, dc, against: "mental");
                if (save.Degree >= DegreeOfSuccess.Success)
                    continue;
                Inflict(foe, Condition.Frightened, save.Degree == DegreeOfSuccess.CriticalFailure ? 2 : 1);
                scared.Add(foe.Name);
            }
            c.Unit.Memory.DragonRoarCooldown = Dice.Roll(Dice.DiceSize.D4, 1) + 1;
            return Done($"{c.Unit.Name} ryczy. " + (scared.Count > 0 ? $"Strach ogarnia: {string.Join(", ", scared)}." : "Nikt się nie boi."));
        }

        private ActionResult EnterStance(ActionContext c, Stance stance) => Done(TakeStance(c.Unit, stance));

        private string TakeStance(Combatant unit, Stance stance)
        {
            RemoveWhere(unit, e => e.Stance != null);
            ActiveEffect effect = Timed(stance.Feat, unit, EffectEnd.Never, 0);
            effect.Stance = stance;
            switch (stance.Feat)
            {
                case "Crane Stance":
                    effect.Modifiers.Add(new EffectModifier("mod", ["ac"], 1, "circumstance"));
                    break;
                case "Mountain Stance":
                    effect.Modifiers.Add(new EffectModifier("mod", ["speed"], -5));
                    break;
                case "Buckler Dance":
                case ParagonGuard:
                    unit.ShieldRaised = true;
                    break;
                case DuelingDance:
                    effect.Modifiers.Add(new EffectModifier("mod", ["ac"], 2, "circumstance"));
                    break;
                case TwinnedDefense:
                    effect.Modifiers.Add(new EffectModifier("mod", ["ac"], HasParryWeapon(unit) ? 2 : 1, "circumstance"));
                    break;
                case "Cobra Stance":
                    effect.Modifiers.Add(new EffectModifier("mod", ["fortitude"], 1, "circumstance"));
                    effect.Modifiers.Add(new EffectModifier("res", ["poison"], Math.Max(unit.Level / 2, 1)));
                    break;
                case "Ironblood Stance":
                    effect.Modifiers.Add(new EffectModifier("res", ["all"], 2 + Steps(unit.Level, 12, 16, 20)));
                    break;
            }
            unit.AddEffect(effect);
            string text = $"{unit.Name} przyjmuje postawę {stance.Feat}.";
            // Tylko postawy mnicha dają własny atak bez broni
            if (stance.Weapon == null || !unit.Knows("Immortal Techniques") || !unit.Memory.UsedThisTurn.Add("Immortal Techniques"))
                return text;
            ActiveEffect vigor = Timed("Immortal Techniques", unit, EffectEnd.SourceTurnStart);
            vigor.Modifiers.Add(new EffectModifier("temp", [], 20));
            unit.AddEffect(vigor);
            return text + " Immortal Techniques: 20 tymczasowych HP.";
        }

        private static string StanceRefusal(ActionContext c, Stance stance)
        {
            if (c.Unit.Stance?.Feat == stance.Feat)
                return "Ta postawa już trwa.";
            if (c.Unit.Memory.UsedThisTurn.Contains("stance"))
                return "W jednej rundzie można przyjąć tylko jedną postawę.";
            if (stance.NeedsNoArmor && c.Player?.Core.EquippedArmor is { Category: not ArmorCategory.Unarmored })
                return "Ta postawa wymaga walki bez pancerza.";
            if (stance.Feat == "Point Blank Stance" && c.Unit.Strikes.All(s => s.Weapon.Kind != WeaponKind.Ranged))
                return "Potrzebna jest broń dystansowa.";
            if (stance.Feat == "Buckler Dance" && c.Player?.HasBuckler != true)
                return "Potrzebny jest puklerz (Buckler).";
            if (stance.Feat == MultishotStance && !c.Unit.Strikes.Any(s => s.Weapon.Kind == WeaponKind.Ranged && s.Weapon.ActionsToReload < 1))
                return "Potrzebna jest broń dystansowa, której nie trzeba ładować.";
            if (stance.Feat == ParagonGuard && !c.Unit.HasShield)
                return "Potrzebna jest tarcza.";
            if (stance.Feat == LungingStance && c.Unit.Strikes.All(s => s.Carried == null || s.Weapon.Kind != WeaponKind.Melee))
                return "Potrzebna jest broń wręcz.";
            if (stance.Feat is TwinnedDefense or GracefulPoise && !c.Unit.Strikes.Any(s => Fits(StrikeNeed.TwoWeapons, c.Unit, s)))
                return NeedText(StrikeNeed.TwoWeapons);
            if (stance.Feat is "Disarming Stance" or DuelingDance && !c.Unit.Strikes.Any(s => Fits(StrikeNeed.OneHanded, c.Unit, s)))
                return NeedText(StrikeNeed.OneHanded);
            return null;
        }

        private ActionResult DeviseStratagem(ActionContext c)
        {
            string known = StudySubject(c.Unit, c.Target);
            c.Unit.Memory.StratagemTarget = c.Target;
            c.Unit.Memory.StratagemRoll = Dice.Roll(Dice.DiceSize.D20, 1);
            if (c.Unit.Memory.PlansTwice)
                c.Unit.Memory.StratagemRoll = Math.Max(c.Unit.Memory.StratagemRoll, Dice.Roll(Dice.DiceSize.D20, 1));
            c.Unit.Memory.PlansTwice = false;
            return Done($"{c.Unit.Name} obmyśla atak na {c.Target.Name}: wynik {c.Unit.Memory.StratagemRoll} zastąpi rzut najbliższego Strike w ten cel.{known}");
        }

        // Uproszczenie: wraca najwyższy zużyty slot, zamiast wskazania konkretnego rzuconego zaklęcia
        private ActionResult DrainBondedItem(ActionContext c)
        {
            CharacterCore core = c.Player.Core;
            bool again = core.BondedItemDrained;
            int rank = again ? SecondBondRank(c.Player) : core.SpellSlotsUsed.Where(s => s.Value > 0).Max(s => s.Key);
            core.SpellSlotsUsed[rank]--;
            if (again)
                core.UseToday("Superior Bond");
            core.BondedItemDrained = true;
            if (c.Unit.Knows("Linked Focus") && core.FocusSpent > 0)
                core.FocusSpent--;
            return Done($"{c.Unit.Name} czerpie z przedmiotu więzi: wraca slot rangi {rank}.");
        }

        private ActionResult BonMot(ActionContext c)
        {
            int bonus = SkillBonusFor(c.Unit, SkillName.Diplomacy, "Bon Mot", c.Target);
            Check.Result roll = Check.Roll(bonus, 10 + c.Target.SaveBonus(SaveType.Will, "mental"));
            Combatant hurt = roll.Degree == DegreeOfSuccess.CriticalFailure ? c.Unit : roll.Degree >= DegreeOfSuccess.Success ? c.Target : null;
            string text = $"{c.Unit.Name} rzuca ripostę: {RollText(roll, bonus)}.";
            if (hurt != null)
            {
                int value = roll.Degree == DegreeOfSuccess.CriticalSuccess ? -3 : -2;
                ActiveEffect effect = Timed("Bon Mot", c.Unit, EffectEnd.SourceTurnStart, 10);
                effect.Modifiers.Add(new EffectModifier("mod", ["perception", "will"], value, "status"));
                hurt.AddEffect(effect);
                text += $" {hurt.Name}: {value} do Percepcji i Woli.";
            }
            return Done(text + Bravado(c.Unit, "Bon Mot", roll.Degree));
        }

        private ActionResult DirtyTrick(ActionContext c)
        {
            int bonus = SkillBonusFor(c.Unit, SkillName.Thievery, "Dirty Trick", c.Target) + PenaltyFor(c.Unit, c.Target, false, c.Unit.Actions.AttacksThisTurn);
            RegisterAttack(c.Unit);
            Check.Result roll = BravadoRoll(c.Unit, "Dirty Trick", bonus, 10 + c.Target.SaveBonus(SaveType.Reflex));
            string text = $"{c.Unit.Name} stosuje brudną sztuczkę: {RollText(roll, bonus)}.";
            // Uproszczenie: po krytycznym sukcesie utrudnienie trwa całą walkę, bo potwory nie wydają akcji na jego usunięcie
            if (roll.Degree >= DegreeOfSuccess.Success)
                Afflict(c.Target, c.Unit, "Dirty Trick", Condition.Clumsy, 1, roll.Degree == DegreeOfSuccess.CriticalSuccess ? EffectEnd.Never : EffectEnd.SourceTurnStart, 1);
            else if (roll.Degree == DegreeOfSuccess.CriticalFailure)
                c.Unit.IsProne = true;
            return Done(text + Bravado(c.Unit, "Dirty Trick", roll.Degree));
        }

        private ActionResult Perform(ActionContext c)
        {
            c.Unit.Memory.UsedThisFight.Add("perform:" + _order.IndexOf(c.Target));
            int bonus = SkillBonusFor(c.Unit, SkillName.Performance, "Perform", c.Target);
            Check.Result roll = BravadoRoll(c.Unit, "Perform", bonus, 10 + c.Target.SaveBonus(SaveType.Will, "mental"));
            string text = $"{c.Unit.Name} popisuje się przed {c.Target.Name}: {RollText(roll, bonus)}.";
            if (roll.Degree >= (c.Unit.Knows("Focused Fascination") ? DegreeOfSuccess.Success : DegreeOfSuccess.CriticalSuccess) && c.Unit.Knows("Fascinating Performance") && c.Target.Level <= c.Unit.Level && !c.Target.IsImmune("mental"))
            {
                Afflict(c.Target, c.Unit, "Fascinating Performance", Condition.Fascinated, 1, EffectEnd.SourceTurnStart, 1);
                text += " Cel jest zafascynowany.";
            }
            return Done(text + Bravado(c.Unit, "Perform", roll.Degree));
        }
    }
}
