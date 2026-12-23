using System;
using System.Collections.Generic;
using System.Linq;
using Tracefinder.Character;
using Tracefinder.Gameplay;
using Tracefinder.Items;

namespace Tracefinder.Combat
{
    // Featy klas walczących z poziomów 12-20: wojownik, barbarzyńca, mnich, łowca, łotrzyk i zawadiaka.
    // Źródło: dane Foundry, packs/pf2e/feats. Premie stałe podpięte są w miejscach, których dotyczą.
    public partial class Encounter
    {
        private const string PerfectKind = "perfectclarity";
        private const string LungeKind = "giantlunge";
        private const string ImpaledKind = "impaled";
        private const string WrathName = "Desperate Wrath";
        private const string DisruptName = "Disrupt Qi";
        private const string QuakeKey = "Mountain Quake";
        private const string DuelingDance = "Dueling Dance (Fighter)";
        private const string TwinnedDefense = "Twinned Defense (Fighter)";
        private const string ParagonGuard = "Paragon's Guard";
        private const string LungingStance = "Lunging Stance";
        private const string MultishotStance = "Multishot Stance";
        private const string GracefulPoise = "Graceful Poise";
        private const string StillDown = "stay-down";

        // ---------- katalog ----------

        private static string CannotRush(ActionContext c) => c.Unit.IsProne || c.Unit.CannotMove ? "Ta jednostka nie może się teraz ruszyć." : null;

        private static string TurnStarted(ActionContext c) => c.Unit.Memory.LastAction != null || c.Unit.Memory.UsedThisTurn.Count > 0 || c.Unit.Actions.AttacksThisTurn > 0 ? "Tylko na początku tury." : null;

        private static string StanceNeeded(ActionContext c, string stance) => c.Unit.Stance?.Feat == stance ? null : $"Potrzebna jest postawa {stance}.";

        private static CombatAction[] MasterFeats() =>
        [
            // ---------- wojownik ----------
            Feat("Brutal Finish", 1, StrikeNeed.TwoHanded, c =>
            {
                int dice = c.Unit.Level >= 18 ? 2 : 1;
                return c.Encounter.StrikeAction(c, new StrikeSpec { ExtraDice = dice, GlancingDamage = Dice.Roll(c.Strike.Weapon.DamageDice, dice) }, _ =>
                {
                    c.Unit.Actions.EndActions();
                    return "";
                });
            }, press: true),
            Feat("Dashing Strike", 1, StrikeNeed.Melee, c => c.Encounter.Charge(c, 1), press: true, range: 1000, refusal: c =>
                c.Encounter._order.Any(o => o != c.Target && CanBeFoe(c, o) && BattleGrid.DistanceFeet(o, c.Unit) <= 5) ? c.Encounter.ChargeRefusal(c, 1) : "Obok musi stać inny wróg."),
            Feat("Incredible Ricochet", 1, StrikeNeed.Ranged, c => c.Encounter.StrikeAction(c, new StrikeSpec { IgnoresCover = true, SeesConcealed = !c.Target.IsHiddenFrom(c.Unit) }), press: true, concentrate: true,
                refusal: c => c.Target == null || c.Unit.Memory.AttackedThisTurn.Contains(c.Target) ? null : "Ten cel nie był jeszcze atakowany w tej turze."),
            Feat("Desperate Finisher", 0, StrikeNeed.None, c =>
            {
                c.Unit.Actions.GrantPress();
                c.Unit.Actions.LoseReactions();
                c.Unit.Memory.SpareReactive = c.Unit.Memory.SpareRiposte = c.Unit.ExtraBlockReady = false;
                c.Unit.Memory.SpareReactions.Clear();
                return c.Encounter.Done($"{c.Unit.Name} rzuca wszystko na ostatni cios: darmowa akcja z cechą press, bez reakcji do następnej tury.");
            }, target: ActionTarget.None, refusal: c =>
                c.Unit.Actions.MainActions > 0 ? "Najpierw trzeba wykorzystać wszystkie akcje."
                : c.Unit.Memory.UsedThisTurn.Contains("Desperate Finisher") ? "Raz na turę."
                : c.Unit.Actions.AttacksThisTurn == 0 ? "Ta akcja wymaga wcześniejszego ataku w tej turze." : null),
            Feat("Determination", 1, StrikeNeed.None, c => c.Encounter.ShrugOff(c), concentrate: true, target: ActionTarget.None, refusal: c =>
                c.Player.Core.UsedToday("Determination") > 0 ? "Raz na dzień." : WorstCondition(c.Unit) == null && Dispellable(c.Unit, true) == null ? "Nie ma czego odrzucić." : null),
            Feat("Guiding Finish", 1, StrikeNeed.OneHanded, c => c.Encounter.StrikeAction(c, StrikeSpec.Plain, r => c.Encounter.Guide(c, r, 10, 5)), press: true),
            Feat("Two-Weapon Flurry", 1, StrikeNeed.TwoWeapons, c => c.Encounter.StrikeWithBoth(c, false, separate: true), flourish: true, press: true),
            Feat("Overwhelming Blow", 3, StrikeNeed.Melee, c => c.Encounter.StrikeAction(c, new StrikeSpec { HitsCritically = true, DeadlyDie = Dice.DiceSize.D12 }, _ =>
            {
                Inflict(c.Unit, Condition.Stunned, 1);
                c.Encounter.Afflict(c.Unit, c.Unit, "Overwhelming Blow", Condition.OffGuard, 1, EffectEnd.SourceTurnStart, 1);
                return $" {c.Unit.Name} traci równowagę.";
            }, countsAs: 3)),
            Feat("Impossible Volley", 3, StrikeNeed.Ranged, c => c.Encounter.StrikeMany(c, c.Encounter.VolleyTargets(c), -2), flourish: true, refusal: c =>
                c.Strike?.Weapon.HasTrait<VolleyTrait>() != true ? "Potrzebna jest broń z cechą volley." : ReloadRefusal(c)
                ?? (c.Target != null && AttackRules.VolleyPenalty(c.Strike.Weapon, BattleGrid.DistanceFeet(c.Unit, c.Target)) != 0 ? "Cel stoi za blisko." : null)),

            // ---------- barbarzyńca ----------
            Feat("Furious Grab", 1, StrikeNeed.None, c =>
            {
                Combatant target = c.Unit.Memory.LastStrike.Target;
                c.Unit.Hold(target, false);
                return c.Encounter.Done($"{c.Unit.Name} łapie {target.Name} w chwyt.");
            }, rage: true, target: ActionTarget.None, refusal: c => LastStrikeRefusal(c)
                ?? (c.Unit.Held == c.Unit.Memory.LastStrike.Target ? "Ten wróg jest już trzymany."
                    : BattleGrid.DistanceFeet(c.Unit, c.Unit.Memory.LastStrike.Target) > 5 + ReachBonus(c.Unit, c.Unit.Memory.LastStrike.Strike.Weapon) && !c.Unit.Memory.LastStrike.Strike.Weapon.HasTrait<ReachTrait>() ? "Cel jest za daleko."
                    : HasFreeHand(c.Player) || c.Unit.Memory.LastStrike.Strike.Weapon.HasTrait<GrappleTrait>() ? null : "Potrzebna jest wolna ręka.")),
            Feat("Predator's Pounce", 1, StrikeNeed.Melee, c => c.Encounter.Charge(c, 1), rage: true, flourish: true, range: 1000, refusal: c =>
                c.Player.Core.EquippedArmor is { Category: ArmorCategory.Medium or ArmorCategory.Heavy } ? "Pancerz jest za ciężki." : c.Encounter.ChargeRefusal(c, 1)),
            Feat("Spirit's Wrath", 1, StrikeNeed.None, c => c.Encounter.SpiritsWrath(c), rage: true, concentrate: true, range: 120, refusal: c => c.Unit.Memory.UsedFinisher ? AfterFinisher : null),
            Feat("Sunder Spell", 2, StrikeNeed.Melee, c =>
            {
                c.Unit.Memory.UsedThisFight.Add(SunderKey(c));
                return c.Encounter.StrikeAction(c, StrikeSpec.Plain, r => r.Hit && Dispellable(c.Target, false) is ActiveEffect spell
                    ? $" {c.Encounter.Dispel(CounterCast(c.Unit, 0), c.Target, Check.Evaluate(r.Roll.Natural, r.Roll.Total, spell.Dc))}." : "");
            }, rage: true, concentrate: true, refusal: c => c.Target != null && c.Unit.Memory.UsedThisFight.Contains(SunderKey(c)) ? "Raz na walkę dla każdego celu." : null),
            Sweep(ManeuverType.Trip),
            Sweep(ManeuverType.Shove),
            RageStance("Dragon's Rage Wings", "fly", 1, "rozwija smocze skrzydła i lata"),
            RageStance("Giant's Lunge", LungeKind, 5, "wydłuża ciosy do 10 stóp"),
            Feat("Impaling Thrust", 2, StrikeNeed.Melee, c => c.Encounter.StrikeAction(c, StrikeSpec.Plain, r =>
            {
                if (!r.HitForDamage || c.Target.IsOut)
                    return "";
                c.Unit.Hold(c.Target, false);
                c.Target.HoldTurnsLeft = int.MaxValue;
                ActiveEffect impaled = Timed("Impaling Thrust", c.Unit, EffectEnd.Never, 0);
                impaled.Modifiers.Add(new EffectModifier(ImpaledKind, [], DiceOf(c.Strike)));
                c.Target.AddEffect(impaled);
                return $" {c.Target.Name} wisi na broni.";
            }), rage: true, refusal: c => c.Strike?.Carried == null ? "Potrzebna jest broń wręcz." : DamageRefusal(c, WeaponDamageType.Piercing)),
            Feat("Whirlwind Toss", 1, StrikeNeed.Unarmed, c => c.Encounter.Thrash(c, true), rage: true, target: ActionTarget.None, refusal: c => c.Unit.Held == null ? "Trzeba kogoś trzymać." : null),
            Feat(WrathName, 0, StrikeNeed.None, c =>
            {
                ActiveEffect wrath = Timed(WrathName, c.Unit, EffectEnd.Never, 0);
                wrath.Modifiers.Add(new EffectModifier("mod", ["attack"], 2, "circumstance"));
                wrath.Modifiers.Add(new EffectModifier("mod", ["ac"], -1));
                wrath.Modifiers.Add(new EffectModifier("mod", ["saves"], -1));
                c.Unit.AddEffect(wrath);
                return c.Encounter.Done($"{c.Unit.Name} walczy z rozpaczą: +2 do ataków, -1 do AC i rzutów obronnych.");
            }, rage: true, target: ActionTarget.None, refusal: c => c.Unit.Effects.Any(e => e.Name == WrathName) ? "To już działa." : !IsDesperate(c.Unit) ? "Działa dopiero przy połowie HP." : TurnStarted(c)),
            Feat("Penetrating Projectile", 2, StrikeNeed.Any, c => c.Encounter.StrikeMany(c, c.Encounter.LineTargets(c), 0), rage: true, flourish: true, range: 30, refusal: c =>
                c.Strike.Weapon.Kind != WeaponKind.Ranged && !c.Strike.Weapon.HasTrait<ThrownTrait>() ? "Potrzebna jest broń dystansowa albo do rzucania."
                : DamageRefusal(c, WeaponDamageType.Piercing) ?? (c.Target == null ? null : c.Encounter.StrikeRefusal(c.Unit, c.Target, c.Strike))),
            Feat("Perfect Clarity", 0, StrikeNeed.None, c =>
            {
                ActiveEffect clear = Timed("Perfect Clarity", c.Unit, EffectEnd.Never, 0);
                clear.Modifiers.Add(new EffectModifier(PerfectKind, [], 1));
                c.Unit.AddEffect(clear);
                return c.Encounter.Done($"{c.Unit.Name} jest gotów spalić szał, gdy zawiedzie atak albo Wola.");
            }, rage: true, concentrate: true, target: ActionTarget.None, refusal: c => c.Unit.HasModifier(PerfectKind) ? "To już działa." : null),
            Feat("Vicious Evisceration", 2, StrikeNeed.Melee, c => c.Encounter.StrikeAction(c, StrikeSpec.Plain, r =>
            {
                if (!r.HitForDamage || c.Target.IsOut)
                    return "";
                Inflict(c.Target, Condition.Drained, r.Critical ? 2 : 1);
                return $" {c.Target.Name}: wyczerpanie {c.Target.ConditionValue(Condition.Drained)}.";
            }), rage: true),
            Feat("Annihilating Swing", 2, StrikeNeed.Melee, c => c.Encounter.StrikeAction(c, new StrikeSpec { PiercesResistance = true })),

            // ---------- mnich ----------
            Feat(DisruptName, 2, StrikeNeed.Unarmed, c => c.Encounter.StrikeAction(c, StrikeSpec.Plain, r =>
            {
                if (!r.HitForDamage || c.Target.IsOut || c.Target.IsUndead || c.Target.HasTrait("construct") || c.Target.IsImmune("void"))
                    return "";
                Bleed(c.Target, $"{c.Unit.Level / 6}d6", "void");
                c.Encounter.Afflict(c.Target, c.Unit, DisruptName, Condition.Enfeebled, 1, EffectEnd.Never, 0);
                return $" Przepływ życia w {c.Target.Name} zanika.";
            })),
            Feat("Ironblood Surge", 1, StrikeNeed.None, c =>
            {
                ActiveEffect surge = Timed("Ironblood Surge", c.Unit, EffectEnd.SourceTurnStart);
                surge.Modifiers.Add(new EffectModifier("mod", ["ac"], 1, "circumstance"));
                surge.Modifiers.Add(new EffectModifier("res", ["all"], Math.Max(c.Player.Core.AbilityModifier(AbilityScore.Strength), 0)));
                c.Unit.AddEffect(surge);
                return c.Encounter.Done($"{c.Unit.Name} napina mięśnie: +1 do AC, odporność {c.Unit.Resistance("slashing")}.");
            }, target: ActionTarget.None, refusal: c => StanceNeeded(c, "Ironblood Stance") ?? (c.Unit.Effects.Any(e => e.Name == "Ironblood Surge") ? "To już działa." : null)),
            Feat(QuakeKey, 1, StrikeNeed.None, c => c.Encounter.MountainQuake(c), target: ActionTarget.None, refusal: c =>
                StanceNeeded(c, "Mountain Stance") ?? (c.Unit.Memory.Cooldowns.ContainsKey(QuakeKey) ? "Ziemia musi się uspokoić." : null)),
            Feat("Tangled Forest Rake", 1, StrikeNeed.Stance, c => c.Encounter.StrikeAction(c, StrikeSpec.Plain, r => r.HitForDamage ? c.Encounter.Guide(c, r, 10, 0) : ""), refusal: c => StanceNeeded(c, "Tangled Forest Stance")),
            Feat("Shattering Strike (Monk)", 2, StrikeNeed.Unarmed, c => c.Encounter.StrikeAction(c, new StrikeSpec { PiercesResistance = true, HalvesHardness = true })),
            Feat("Godbreaker", 3, StrikeNeed.Unarmed, c => c.Encounter.Godbreaker(c), target: ActionTarget.None, refusal: c => c.Unit.Held == null ? "Trzeba kogoś trzymać." : null),

            // ---------- łowca ----------
            Feat("Second Sting", 1, StrikeNeed.TwoWeapons, c => c.Encounter.StrikeAction(c, new StrikeSpec { GlancingDamage = Math.Max(c.Unit.DamageBonus(OtherHand(c.Unit, c.Strike), false), 0) }), press: true, prey: true),
            FreeAfterSpell("Warden's Reload", c =>
            {
                CarriedWeapon weapon = EmptyWeapon(c.Player);
                weapon.Reload();
                return c.Encounter.Done($"{c.Unit.Name} ładuje {weapon.Name}.");
            }, c => AfterSpell(c, t => t.Spell.IsFocus, "Potrzebne jest zaklęcie skupienia.") ?? (EmptyWeapon(c.Player) == null ? "Broń jest już załadowana." : null)),
            Feat("Impossible Flurry", 3, StrikeNeed.TwoWeapons, c => c.Encounter.ImpossibleFlurry(c), flourish: true),
            Feat("Perfect Shot", 3, StrikeNeed.Ranged, c => c.Encounter.StrikeAction(c, new StrikeSpec { MaxDamage = true }, _ =>
            {
                c.Unit.Actions.EndActions();
                return "";
            }), flourish: true, prey: true, refusal: c => c.Strike.Weapon.ActionsToReload < 1 ? "Potrzebna jest broń, którą trzeba ładować." : c.Unit.Memory.UsedThisTurn.Contains("Warden's Reload") ? "Broń musi być załadowana od poprzedniej tury." : null),

            // ---------- łotrzyk ----------
            Feat("Fantastic Leap", 2, StrikeNeed.Melee, c => c.Encounter.SuddenLeap(c), range: 1000, refusal: LeapRefusal),
            new CombatAction
            {
                Name = "Preparation", Requires = "Preparation", Group = ActionGroup.Class, Flourish = true, Summary = FeatList.Summaries["Preparation"],
                Run = c =>
                {
                    c.Unit.Actions.GrantReaction();
                    return c.Encounter.Done($"{c.Unit.Name} ocenia pole walki: dodatkowa reakcja.");
                }
            },
            Feat("Spring from the Shadows", 1, StrikeNeed.Melee, c => c.Encounter.Charge(c, 1, new StrikeSpec { OffGuard = true }), flourish: true, range: 1000, refusal: c =>
                c.Target != null && !c.Unit.IsHiddenFrom(c.Target) ? "Ten wróg cię widzi." : c.Encounter.ChargeRefusal(c, 1)),
            Feat("Instant Opening", 1, StrikeNeed.None, c =>
            {
                c.Target.AddEffect(new ActiveEffect { Name = "Instant Opening", Source = c.Unit, End = EffectEnd.SourceTurnEnd, Turns = 2, OffGuardTo = c.Unit });
                return c.Encounter.Done($"{c.Unit.Name} rozprasza {c.Target.Name}: cel jest off-guard wobec tej postaci.");
            }, concentrate: true, range: 30, refusal: c => c.Target?.Effects.Any(e => e.Name == "Instant Opening" && e.Source == c.Unit) == true ? "Ten cel jest już rozproszony." : null),
            Feat("Dispelling Slice", 2, StrikeNeed.Any, c => c.Encounter.StrikeAction(c, StrikeSpec.Plain, r => r is { SneakAttack: true, Dealt: > 0 } && Dispellable(c.Target, false) != null
                    ? $" {c.Encounter.Dispel(CounterCast(c.Unit, DcOf(c.Unit) - 10), c.Target)}." : ""),
                refusal: c => c.Target == null || c.Encounter.IsOffGuardAgainst(c.Unit, c.Target, c.Strike, false) ? null : "Cel musi być off-guard."),

            // ---------- zawadiaka ----------
            Feat("Get Used to Disappointment", 0, StrikeNeed.None, c =>
            {
                int fear = c.Target.ConditionValue(Condition.Frightened);
                string text = c.Encounter.DemoralizeRoll(c.Unit, c.Target, 0);
                if (c.Target.ConditionValue(Condition.Frightened) > fear)
                    c.Encounter.GainPanache(c.Unit);
                return c.Encounter.Done(text);
            }, range: 30, refusal: c => TurnStarted(c) ?? (c.Target == null ? null : !c.Target.Memory.Missed.Contains(c.Unit) ? "Ten wróg nie chybił cię w swojej ostatniej turze."
                : c.Unit.Memory.Demoralized.Contains(c.Target) ? "Ten cel jest już odporny na zastraszanie." : null)),
            new CombatAction
            {
                Name = "Mobile Finisher", Requires = "Mobile Finisher", Group = ActionGroup.Class, Target = ActionTarget.Enemy, RangeFeet = 1000, Need = StrikeNeed.Precise, Finisher = true, Summary = FeatList.Summaries["Mobile Finisher"],
                Refusal = c => c.Encounter.ChargeRefusal(c, 1), Run = c => c.Encounter.Charge(c, 1, new StrikeSpec { IsFinisher = true })
            },
            new CombatAction
            {
                Name = "Flamboyant Leap", Requires = "Flamboyant Leap", Group = ActionGroup.Class, Cost = 2, Target = ActionTarget.Enemy, RangeFeet = 1000, Need = StrikeNeed.Precise, Finisher = true, Summary = FeatList.Summaries["Flamboyant Leap"],
                Refusal = LeapRefusal, Run = c => c.Encounter.SuddenLeap(c, new StrikeSpec { IsFinisher = true })
            },
            FinisherAction("Perfect Finisher", c => c.Encounter.StrikeAction(c, new StrikeSpec { IsFinisher = true, RollTwice = true, DamageModifier = GymnastBonus(c) }, finisher: true)),
            FinisherAction("Revitalizing Finisher", c => c.Encounter.Finisher(c, r =>
            {
                if (r.Roll == null || r.Degree == DegreeOfSuccess.CriticalFailure)
                    return "";
                foreach (Combatant ally in c.Encounter._order.Where(o => !o.IsOut && (o == c.Unit || r.Hit && o.Side == c.Unit.Side && BattleGrid.DistanceFeet(o, c.Unit) <= 30)))
                    ally.GainTemporaryHp(c.Unit.Level / 2);
                return $" {(r.Hit ? "Drużyna zyskuje" : $"{c.Unit.Name} zyskuje")} {c.Unit.Level / 2} tymczasowych HP.";
            })),
            FinisherAction("Lethal Finisher", c => c.Encounter.StrikeAction(c, new StrikeSpec { IsFinisher = true, NoPrecise = true, DamageModifier = GymnastBonus(c) }, r => c.Encounter.LethalWound(c, r), finisher: true)),
            new CombatAction
            {
                Name = "Illimitable Finisher", Requires = "Illimitable Finisher", Group = ActionGroup.Class, Target = ActionTarget.Enemy, Need = StrikeNeed.Precise, Finisher = true, Flourish = true, Summary = FeatList.Summaries["Illimitable Finisher"],
                Run = c => c.Encounter.IllimitableFinisher(c)
            }
        ];

        private static bool CanBeFoe(ActionContext c, Combatant other) => !other.IsOut && other.Side != c.Unit.Side;

        private static string SunderKey(ActionContext c) => "sunder:" + c.Encounter._order.IndexOf(c.Target);

        private static string LeapRefusal(ActionContext c) => c.Unit.IsProne || c.Unit.CannotMove ? "Ta jednostka nie może teraz skoczyć."
            : c.Target != null && c.Encounter.LeapLanding(c) == null ? "Nie da się tam doskoczyć." : null;

        private static CombatAction Sweep(ManeuverType type)
        {
            return new CombatAction
            {
                Name = $"Unbalancing Sweep: {type}", Requires = "Unbalancing Sweep", Group = ActionGroup.Class, Cost = 3, Flourish = true, Summary = FeatList.Summaries["Unbalancing Sweep"],
                Refusal = c => c.Encounter.SweepTargets(type).Count > 0 ? null : PrepareManeuver(c.Unit, type).Refusal ?? "W zasięgu nie ma nikogo, na kogo zadziała ten manewr.",
                Run = c => c.Encounter.UnbalancingSweep(c, type)
            };
        }

        // Przemiana, która trwa do końca szału
        private static CombatAction RageStance(string name, string kind, int value, string what)
        {
            return Feat(name, 1, StrikeNeed.None, c =>
            {
                ActiveEffect change = Timed(name, c.Unit, EffectEnd.SourceTurnStart, Math.Max(c.Encounter.RageRoundsLeft(c.Unit), 1));
                change.Modifiers.Add(new EffectModifier(kind, [], value));
                c.Unit.AddEffect(change);
                return c.Encounter.Done($"{c.Unit.Name} {what}.");
            }, rage: true, concentrate: kind == LungeKind, target: ActionTarget.None, refusal: c => c.Unit.Effects.Any(e => e.Name == name) ? "To już działa." : null);
        }

        // ---------- koszt akcji ----------

        // Darmowe akcje z ograniczeniem: press z Desperate Finisher, popisy z Panache Paragon i postawa na początku tury mnicha
        private static int PriceOf(CombatAction action, Combatant unit)
        {
            if (action.Cost == 1 && (action.Shapes && unit.Knows("Spellshape Mastery") || UsesPress(action, unit) || UsesFlair(action, unit) || UsesFacts(action, unit) || ChannelShapes.Contains(action.Name) && unit.Knows("Spellshape Channel")))
                return 0;
            return action.Group == ActionGroup.Stance && unit.Knows("Master of Many Styles") && unit.Memory.LastAction == null && unit.Memory.UsedThisTurn.Count == 0 && unit.Actions.AttacksThisTurn == 0 ? 0 : action.Cost;
        }

        private static bool UsesPress(CombatAction action, Combatant unit) => action.Press && unit.Actions.PressActions > 0;

        private static bool UsesFlair(CombatAction action, Combatant unit) => unit.Actions.FlairActions > 0 && BravadoActions(unit).Contains(action.Name);

        private static void Pay(CombatAction action, Combatant unit)
        {
            int price = PriceOf(action, unit);
            if (price == action.Cost)
                unit.Actions.UseMainAction(price);
            else if (UsesPress(action, unit))
                unit.Actions.UsePress();
            else if (UsesFlair(action, unit))
                unit.Actions.UseFlair();
            else if (UsesFacts(action, unit))
                unit.Memory.UsedThisTurn.Add(FactsKey);
        }

        // Just the Facts: jedno Recall Knowledge na turę za darmo
        private static bool UsesFacts(CombatAction action, Combatant unit) => action.Name == "Recall Knowledge" && (unit.Knows("Just the Facts") || unit.Knows("Enigma's Knowledge")) && !unit.Memory.UsedThisTurn.Contains(FactsKey);

        // Stałe przyspieszenie nie sumuje się z Haste, bo to ten sam stan
        private static void GrantQuickness(Combatant unit)
        {
            // Swift Retribution. Uproszczenie: dodatkowa akcja nie musi dotyczyć tego wroga.
            if (unit.Memory.Retaliates)
                unit.Actions.GrantHaste();
            unit.Memory.Retaliates = false;
            if (unit.Actions.HasteActions > 0)
                return;
            if (unit.Knows("Weapon Supremacy"))
                unit.Actions.GrantFreeStrike();
            else if (unit.Knows("Enduring Quickness"))
                unit.Actions.GrantFreeMoves(1);
            else if (unit.Knows("Eternal Composition"))
                unit.Memory.FreeSong = true;
            else if (unit.Knows("Panache Paragon"))
                unit.Actions.GrantFlair();
            else if (unit.Knows("Swift Paragon"))
                unit.Actions.GrantFreeMoves(1);
        }

        // ---------- przebieg tury ----------

        private void PrepareMasterFeats(Combatant unit)
        {
            if (unit is not PlayerCombatant player)
                return;
            if (unit.Knows("Peerless Form"))
                AddModifier(unit, unit, "Peerless Form", EffectEnd.Never, 0, "fortitude", 2, "status");
            if (unit.Knows("Peerless Form"))
                AddModifier(unit, unit, "Peerless Form (Wola)", EffectEnd.Never, 0, "will", 2, "status");
            if (unit.Knows("Unstoppable Juggernaut"))
                ResistUntil(unit, "Unstoppable Juggernaut", "all", Math.Max(3 + player.Core.AbilityModifier(AbilityScore.Constitution), 0), EffectEnd.Never, 0);
            if (unit.Knows("Cloud Step"))
            {
                ActiveEffect light = Timed("Cloud Step", unit, EffectEnd.Never, 0);
                light.Modifiers.Add(new EffectModifier(WaterWalkKind, [], 1));
                unit.AddEffect(light);
            }
            if (!unit.Knows("Opening Stance") && !unit.Knows("Reflexive Stance"))
                return;
            // Uproszczenie: gra przyjmuje pierwszą postawę, na którą pozwala ekwipunek
            ActionContext context = new() { Encounter = this, Unit = unit, Point = unit.Position };
            if (UnarmedAttacks.Stances.FirstOrDefault(s => unit.Knows(s.Feat) && StanceRefusal(context, s) == null) is Stance stance)
                Write(TakeStance(unit, stance));
        }

        private void StartMasterTurn(Combatant unit)
        {
            foreach (string key in unit.Memory.Cooldowns.Keys.ToList())
            {
                if (--unit.Memory.Cooldowns[key] <= 0)
                    unit.Memory.Cooldowns.Remove(key);
            }
            if (!IsDesperate(unit))
                RemoveWhere(unit, e => e.Name == WrathName);
            unit.Memory.SpareReactions.Clear();
            foreach (string name in new[] { "Twin Riposte", "Dueling Riposte" }.Where(n => SparesRiposte(unit, n)))
                unit.Memory.SpareReactions.Add(name);
            foreach (Combatant foe in _order.Where(o => o.Side != unit.Side && !o.IsOut))
            {
                // Uproszczenie: reakcja się odnawia, zamiast dochodzić do niewykorzystanej, i nadaje się do wszystkiego
                if (foe.Knows("Boundless Reprisals"))
                    foe.Actions.RestoreReaction();
                if (foe.Knows("Inexhaustible Countermoves"))
                    foe.Memory.SpareRiposte = true;
            }
        }

        private void FinishMasterTurn(Combatant unit)
        {
            if (!unit.Persistent.ContainsKey("void"))
                RemoveWhere(unit, e => e.Name == DisruptName);
            ReleaseImpaled();
            if (unit.IsOut || !unit.Knows("Swift River"))
                return;
            ActiveEffect bond = unit.Effects.FirstOrDefault(e => e.Conditions.ContainsKey(Condition.Slowed) || e.Conditions.ContainsKey(Condition.Immobilized) || e.Modifiers.Any(m => m.Kind == "mod" && m.Value < 0 && m.Type == "status" && m.Stats.Contains("speed")));
            if (bond == null)
                return;
            if (!bond.Conditions.Remove(Condition.Slowed) && !bond.Conditions.Remove(Condition.Immobilized))
                bond.Modifiers.RemoveAll(m => m.Kind == "mod" && m.Value < 0 && m.Stats.Contains("speed"));
            if (bond.IsEmpty)
                unit.RemoveEffect(bond);
            Write($"{unit.Name} wymyka się jak rzeka: {bond.Name} już nie spowalnia.");
        }

        // Nadziany wróg krwawi, gdy tylko broń z niego wyjdzie
        private void ReleaseImpaled()
        {
            foreach (Combatant unit in _order)
            {
                foreach (ActiveEffect impaled in unit.Effects.Where(e => e.Source != unit.HeldBy && e.Modifiers.Any(m => m.Kind == ImpaledKind)).ToList())
                {
                    unit.RemoveEffect(impaled);
                    Bleed(unit, impaled.Modifiers[0].Value.ToString());
                    if (!unit.IsOut)
                        Write($"{unit.Name} zsuwa się z broni i krwawi.");
                }
            }
        }

        // Zasięg ciosów wręcz z powiększenia, a z Giant's Lunge także 10 stóp dla broni bez cechy reach
        private static int ReachBonus(Combatant unit, Equipment.Weapon weapon) => unit.ModifierValue("reach") + (unit.HasModifier(LungeKind) && weapon.Kind == WeaponKind.Melee && !weapon.HasTrait<ReachTrait>() ? 5 : 0);

        public static bool IsPinned(Combatant unit) => unit.Memory.UsedThisTurn.Contains(StillDown);

        private static bool IsDesperate(Combatant unit) => unit.Health.CurrentHp * 2 <= unit.Health.MaxHp;

        // ---------- stany i zaklęcia ----------

        private static readonly Condition[] Shruggable = [Condition.Stunned, Condition.Frightened, Condition.Sickened, Condition.Drained];

        private static object WorstCondition(Combatant unit)
        {
            foreach (Condition condition in Shruggable.Where(c => unit.LingeringValue(c) > 0))
                return condition;
            return unit.Effects.FirstOrDefault(e => e.Spell == null && e.Source != null && e.Source.Side != unit.Side && e.Conditions.Count > 0);
        }

        // Uproszczenie: stan wybiera gra, najpierw taki, który kończy się na pewno
        private ActionResult ShrugOff(ActionContext c)
        {
            c.Player.Core.UseToday("Determination");
            switch (WorstCondition(c.Unit))
            {
                case Condition condition:
                    c.Unit.SetLingering(condition, 0);
                    return Done($"{c.Unit.Name} zbiera siły i odrzuca stan: {Conditions.DisplayName(condition)}.");
                case ActiveEffect effect:
                    c.Unit.RemoveEffect(effect);
                    return Done($"{c.Unit.Name} zbiera siły i odrzuca {effect.Name}.");
                default:
                    return Done($"{c.Unit.Name} walczy z zaklęciem: {Dispel(CounterCast(c.Unit, c.Unit.SaveBonus(SaveType.Will)), c.Unit)}.");
            }
        }

        private static Cast CounterCast(Combatant unit, int modifier) => new() { Caster = unit, Attack = modifier, Rank = (unit.Level + 1) / 2 };

        // Smash from the Air: Cut From the Air działa też na zaklęcia
        private Check.Result SmashSpell(Combatant caster, Combatant target, Check.Result roll, bool offGuard)
        {
            if (roll.Degree < DegreeOfSuccess.Success || offGuard || !target.Knows("Smash from the Air") || !CanReact(target) || !CanCut(target) || BattleGrid.DistanceFeet(caster, target) <= 5)
                return roll;
            int gained = 4 - target.CircumstanceBonus("ac");
            Check.Result cut = Check.Evaluate(roll.Natural, roll.Total, roll.Dc + Math.Max(gained, 0));
            if (cut.Degree >= DegreeOfSuccess.Success)
                return roll;
            target.Actions.UseReaction();
            Write($"{target.Name} odbija zaklęcie w locie.");
            return cut;
        }

        // Dodging Roll: odporność na jeden wybuch
        private ActiveEffect DodgeBlast(Cast cast, Combatant unit, double multiplier)
        {
            if (!cast.InArea || multiplier <= 0 || cast.Spell.Save != SaveType.Reflex || cast.Spell.Damage is not { Count: > 0 } || !unit.Knows("Dodging Roll") || !CanReact(unit))
                return null;
            unit.Actions.UseReaction();
            ActiveEffect dodge = Timed("Dodging Roll", unit, EffectEnd.Never, 0);
            dodge.Modifiers.Add(new EffectModifier("res", ["all"], unit.Level));
            unit.AddEffect(dodge);
            Write($"{unit.Name} turla się przed wybuchem: odporność {unit.Level}.");
            return dodge;
        }

        // ---------- rzut ataku ----------

        private static Check.Result Better(Check.Result first, Check.Result second) => second.Natural > first.Natural ? second : first;

        // Perfect Clarity spala szał, żeby przerzucić nieudany atak albo rzut na Wolę
        private Check.Result BurnRage(Combatant unit, Check.Result roll)
        {
            if (roll.Degree > DegreeOfSuccess.Failure || !unit.IsRaging || !unit.HasModifier(PerfectKind) || !CanReact(unit, evenRestrained: true))
                return roll;
            unit.Actions.UseReaction();
            Check.Result again = Check.Roll(roll.Total - roll.Natural + 2, roll.Dc);
            ShedRage(unit);
            Write($"Perfect Clarity! {unit.Name} spala szał i rzuca jeszcze raz: {again.Natural}.");
            return again.Total > roll.Total ? again : roll;
        }

        private static bool CanDefy(Combatant unit) => unit.Knows("Impossible Technique") && CanReact(unit, evenRestrained: true) && !unit.Has(Condition.Fatigued) && unit is PlayerCombatant { Core.EquippedArmor: null or { Category: ArmorCategory.Unarmored } };

        private Check.Result DefyAttack(Combatant target, Check.Result roll, ref string extras)
        {
            if (roll.Degree < DegreeOfSuccess.Success || !CanDefy(target))
                return roll;
            target.Actions.UseReaction();
            Check.Result again = Check.Roll(roll.Total - roll.Natural, roll.Dc);
            extras += $" Impossible Technique: drugi rzut {again.Natural}.";
            return again.Total < roll.Total ? again : roll;
        }

        private Check.Result DefySave(Combatant unit, Check.Result roll)
        {
            if (roll.Degree > DegreeOfSuccess.Failure || !CanDefy(unit))
                return roll;
            unit.Actions.UseReaction();
            Check.Result again = Check.Roll(roll.Total - roll.Natural, roll.Dc);
            Write($"Impossible Technique! {unit.Name} rzuca jeszcze raz: {again.Natural}.");
            return again.Total > roll.Total ? again : roll;
        }

        private static bool IsLegendary(Combatant unit, Equipment.Weapon weapon, ProficiencyRank rank = ProficiencyRank.Legendary) =>
            unit is PlayerCombatant { Form: null } player && player.Core.GetWeaponRank(weapon, player.ClassStats) >= rank;

        // ---------- obrażenia ----------

        private static bool HasDiamondFists(Combatant unit, Equipment.Weapon weapon) => weapon.HasTrait<UnarmedTrait>() && unit.Knows("Diamond Fists");

        // Cechy dodane przez featy: Diamond Fists, Deadly Grace i Overwhelming Blow
        private static Equipment.Weapon Sharpen(Combatant attacker, Equipment.Weapon weapon, Dice.DiceSize? deadly)
        {
            List<WeaponTrait> traits = weapon.TraitList.ToList();
            Dice.DiceSize die = weapon.DamageDice;
            if (HasDiamondFists(attacker, weapon))
            {
                bool had = weapon.HasTrait<ForcefulTrait>() || weapon.HasTrait<DeadlyTrait>();
                if (!weapon.HasTrait<DeadlyTrait>())
                    traits.Add(Trait.Deadly(Dice.DiceSize.D10));
                if (had && die < Dice.DiceSize.D12)
                    die++;
            }
            if (attacker.Knows("Deadly Grace") && IsPreciseWeapon(weapon, false))
            {
                List<DeadlyTrait> own = traits.OfType<DeadlyTrait>().ToList();
                if (own.Count == 0)
                    traits.Add(Trait.Deadly(Dice.DiceSize.D8));
                else
                    traits.AddRange(own);
            }
            if (deadly is Dice.DiceSize size)
            {
                traits.RemoveAll(t => t is DeadlyTrait);
                traits.Add(Trait.Deadly(size));
            }
            return traits.Count == weapon.TraitList.Count && die == weapon.DamageDice && deadly == null ? weapon : UnarmedAttacks.WithDie(weapon, die, traits);
        }

        // Znaczniki ciosu, które osłabiają twardość konstruktów
        private static IEnumerable<string> HardnessTags(Combatant attacker, StrikeOption strike, StrikeSpec spec)
        {
            if (spec.HalvesHardness)
                yield return "half-hardness";
            if (strike.Weapon.Kind == WeaponKind.Melee && attacker.IsRaging && attacker.Knows("Shattering Blows"))
                yield return attacker.Knows("Devastator") ? "shatter-10" : "shatter-5";
        }

        private static int HardnessAgainst(int hardness, List<string> tags)
        {
            if (tags.Contains("adamantine") || tags.Contains("half-hardness"))
                hardness /= 2;
            return Math.Max(hardness - (tags.Contains("shatter-10") ? 10 : tags.Contains("shatter-5") ? 5 : 0), 0);
        }

        // Defensive Roll, Cheat Death i Unstoppable Juggernaut: cios, który powaliłby bohatera
        private int SurviveBlow(Combatant target, int lost, bool physical)
        {
            if (target is not PlayerCombatant player || target.Health.CurrentHp <= 0 || lost < target.Health.CurrentHp)
                return lost;
            if (physical && target.Knows("Defensive Roll") && target.Memory.UsedThisFight.Add("Defensive Roll"))
            {
                lost /= 2;
                Write($"{target.Name} przetacza się z ciosem i traci tylko {lost} HP.");
                if (lost < target.Health.CurrentHp)
                    return lost;
            }
            if (!CanReact(target, evenRestrained: true))
                return lost;
            if (target.Knows("Cheat Death") && target.Health.DyingLimit > 1)
            {
                target.Actions.UseReaction();
                Inflict(target, Condition.Doomed, target.LingeringValue(Condition.Doomed) + 1);
                GainPanache(target);
                Write($"{target.Name} oszukuje śmierć: 1 HP, zguba {target.LingeringValue(Condition.Doomed)}.");
                return target.Health.CurrentHp - 1;
            }
            if (target.IsRaging && target.Knows("Unstoppable Juggernaut"))
            {
                target.Actions.UseReaction();
                ShedRage(target);
                player.Health.IncreaseWounded();
                player.Health.IncreaseWounded();
                Write($"{target.Name} nie daje się powalić: 1 HP, szał mija.");
                return target.Health.CurrentHp - 1;
            }
            return lost;
        }

        // ---------- po ciosie ----------

        private void AfterMasterStrike(Combatant attacker, Combatant target, StrikeOption strike, StrikeSpec spec, StrikeResult result, bool melee, ref string extras)
        {
            // Atak bronią, na której ktoś wisi, uwalnia go
            if (strike.Carried != null && attacker.Held is Combatant held && held.Effects.Any(e => e.Source == attacker && e.Modifiers.Any(m => m.Kind == ImpaledKind)))
            {
                held.BreakHold();
                ReleaseImpaled();
            }
            if (!result.Hit)
                attacker.Memory.Missed.Add(target);
            if (spec.IsFinisher && result.Dealt > 0)
                attacker.Memory.FinishedFoes.Add(target);
            if (result.Critical && melee && result.Dealt > 0 && !target.IsOut && attacker.Knows("Brutal Critical"))
                Bleed(target, $"2d{Dice.NumerOfSides(DamageWeapon(attacker, strike.Weapon).DamageDice)}");
            if (result.Hit && !melee && attacker == Current && attacker.Memory.Hunts(target))
                extras += DistractPrey(attacker, target, result);
            if (!result.Hit || target.IsOut || attacker.Side == target.Side || !melee)
                return;
            if (result.Critical && result.OffGuard && result.Dealt > 0 && attacker.Knows("Leave an Opening"))
                _pending.Enqueue(() =>
                {
                    Combatant ally = _order.FirstOrDefault(a => a != attacker && a.Side == attacker.Side && a.HasReactiveStrike && CanReact(a) && ReadyMeleeStrike(a, target) != null);
                    if (ally != null)
                        ReactionStrike(ally, target, "Reactive Strike");
                });
            if (target.IsRaging)
                _pending.Enqueue(() => AnswerBlow(target, attacker, result));
        }

        // Distracting Shot i Greater Distracting Shot
        private string DistractPrey(Combatant attacker, Combatant target, StrikeResult result)
        {
            bool greater = attacker.Knows("Greater Distracting Shot");
            if (target.IsOut || !greater && !attacker.Knows("Distracting Shot"))
                return "";
            bool strong = result.Critical | !attacker.Memory.ShotPrey.Add(target);
            if (!strong && !greater)
                return "";
            Afflict(target, attacker, "Distracting Shot", Condition.OffGuard, 1, strong && greater ? EffectEnd.SourceTurnEnd : EffectEnd.SourceTurnStart, strong && greater ? 2 : 1);
            return $" {target.Name} traci orientację.";
        }

        // Reakcje barbarzyńcy na cios wręcz: Vengeful Strike, Furious Vengeance i Embrace the Pain
        private void AnswerBlow(Combatant unit, Combatant foe, StrikeResult blow)
        {
            if (unit.IsOut || foe.IsOut || !unit.IsRaging || unit.CannotReact)
                return;
            bool vengeful = unit.Knows("Vengeful Strike") && IsInviting(unit);
            if (vengeful && blow.Critical)
                ReactionStrike(unit, foe, "Vengeful Strike", free: true);
            else if (vengeful || blow.Critical && unit.Knows("Furious Vengeance"))
                ReactionStrike(unit, foe, vengeful ? "Vengeful Strike" : "Furious Vengeance");
            else if (blow.Dealt > 0 && unit.Knows("Embrace the Pain") && unit.Held == null && CanReact(unit))
                EmbracePain(unit, foe);
        }

        // Test Atletyki poza własną turą: bez kary za wcześniejsze ataki
        private static Check.Result ReactiveAthletics(Combatant unit, Combatant foe, ManeuverType type, SaveType save, out int bonus)
        {
            ManeuverSetup setup = PrepareManeuver(unit, type, true);
            bonus = ManeuverBonus(type, unit, foe, setup) - ManeuverPenalty(unit, foe, setup.Agile);
            return Check.Roll(bonus, ManeuverDc(foe, save));
        }

        private void EmbracePain(Combatant unit, Combatant foe)
        {
            ManeuverSetup setup = PrepareManeuver(unit, ManeuverType.Grapple);
            if (setup.Refusal != null || BattleGrid.DistanceFeet(unit, foe) > setup.Reach || foe.Size > unit.Size + (unit.Knows("Titan Wrestler") ? 2 : 1))
                return;
            unit.Actions.UseReaction();
            Check.Result roll = ReactiveAthletics(unit, foe, ManeuverType.Grapple, SaveType.Fortitude, out int bonus);
            if (roll.Degree >= DegreeOfSuccess.Success)
                unit.Hold(foe, roll.Degree == DegreeOfSuccess.CriticalSuccess);
            Write($"Embrace the Pain! {unit.Name} łapie {foe.Name}: {RollText(roll, bonus)}.");
        }

        // Stay Down!: wróg, który próbuje wstać, zostaje na ziemi
        private bool PinDown(Combatant riser)
        {
            foreach (Combatant rogue in _order.Where(o => o.Side != riser.EffectiveSide && o.Knows("Stay Down!") && CanReact(o) && !riser.IsHiddenFrom(o) && ReadyMeleeStrike(o, riser) != null).ToList())
            {
                rogue.Actions.UseReaction();
                Check.Result roll = ReactiveAthletics(rogue, riser, ManeuverType.Trip, SaveType.Fortitude, out int bonus);
                Write($"Stay Down! {rogue.Name} przytrzymuje {riser.Name}: {RollText(roll, bonus)}.");
                if (roll.Degree < DegreeOfSuccess.Success)
                    continue;
                if (roll.Degree == DegreeOfSuccess.CriticalSuccess)
                    riser.Memory.UsedThisTurn.Add(StillDown);
                return true;
            }
            return false;
        }

        // Reactive Interference: łotrzyk obok psuje cudzą reakcję
        private bool Interferes(Combatant reactor)
        {
            Combatant rogue = _order.FirstOrDefault(o => o.Side != reactor.Side && o.Knows("Reactive Interference") && CanReact(o) && !reactor.IsHiddenFrom(o) && BattleGrid.DistanceFeet(o, reactor) <= 5);
            if (rogue == null)
                return false;
            rogue.Actions.UseReaction();
            bool stops = reactor.Level <= rogue.Level;
            if (!stops && rogue.Strikes.FirstOrDefault(s => s.Weapon.Kind == WeaponKind.Melee) is StrikeOption strike)
                stops = RollAttack(rogue, rogue.AttackBonus(strike, false), reactor.ArmorClass - (reactor.IsOffGuard ? 2 : 0)).Degree >= DegreeOfSuccess.Success;
            Write($"Reactive Interference! {rogue.Name} {(stops ? "udaremnia reakcję" : "nie powstrzymuje reakcji")}: {reactor.Name}.");
            return stops;
        }

        // ---------- riposty ----------

        private static bool SparesRiposte(Combatant unit, string name) => name == "Twin Riposte"
            ? unit.Knows("Improved Twin Riposte (Fighter)") || unit.Knows("Improved Twin Riposte (Ranger)") : unit.Knows("Improved Dueling Riposte");

        private static bool ReadyToRiposte(Combatant unit, string name)
        {
            if (!unit.Knows(name))
                return false;
            bool twin = name == "Twin Riposte";
            if (unit.Effects.Any(e => e.Name == (twin ? "Twin Parry" : "Dueling Parry")) || unit.Stance?.Feat == (twin ? TwinnedDefense : DuelingDance))
                return true;
            return SparesRiposte(unit, name) && unit.Strikes.Any(s => Fits(twin ? StrikeNeed.TwoWeapons : StrikeNeed.OneHanded, unit, s));
        }

        private void WeaponRiposte(Combatant unit, Combatant foe, string name)
        {
            bool spare = unit.Memory.SpareReactions.Contains(name) && CanReact(unit, spare: true);
            StrikeResult result = ReactionStrike(unit, foe, name, free: spare);
            if (result == null)
                return;
            if (spare)
                unit.Memory.SpareReactions.Remove(name);
            if (name == "Dueling Riposte" && result.Hit && !foe.IsOut && unit.Knows("Guiding Riposte") && MoveWithinReach(unit, foe, 10, AttackRules.MeleeReachFeet(result.Strike.Weapon)) is int feet && feet > 0)
                Write($"{unit.Name} prowadzi {foe.Name} o {feet} stóp.");
        }

        // Opportune Riposte: zwykle po krytycznej porażce wręcz, a z featami także po strzale i zwykłym chybieniu
        private static bool InvitesRiposte(Combatant attacker, Combatant target, StrikeResult result, bool melee)
        {
            if (!target.Knows("Opportune Riposte") || result.Roll == null)
                return false;
            if (result.Degree == DegreeOfSuccess.CriticalFailure)
                return melee || target.Knows("Impossible Riposte");
            return result.Degree == DegreeOfSuccess.Failure && target.Knows("Parry and Riposte") && target.Memory.FinishedFoes.Contains(attacker)
                && target.Effects.Any(e => e.Name is "Parry" or "Extravagant Parry");
        }

        // Impossible Riposte: odbity pocisk wraca do strzelca, z obrażeniami swojego typu
        private StrikeResult DistantRiposte(Combatant unit, Combatant foe, StrikeSpec spec, bool free)
        {
            StrikeOption blade = unit.Strikes.FirstOrDefault(s => s.Weapon.Kind == WeaponKind.Melee && s.Carried != null) ?? unit.Strikes.FirstOrDefault(s => s.Weapon.Kind == WeaponKind.Melee);
            if (!unit.Knows("Impossible Riposte") || foe.Memory.LastStrike?.Degree != DegreeOfSuccess.CriticalFailure || blade == null || foe.IsOut || unit.IsOut || State != EncounterState.InProgress || !free && !CanReact(unit) || !Grid.HasLineOfSight(unit, foe))
                return null;
            if (!free)
                unit.Actions.UseReaction();
            StrikeResult result = new() { Target = foe, Strike = blade };
            ResolveAttack(unit, foe, blade, unit.AttackBonus(blade, false), 0, foe.Memory.LastStrike?.Strike.Weapon.DamageType ?? blade.Weapon.DamageType, spec, result);
            Write($"Impossible Riposte! {result.Summary}");
            AfterAttack();
            return result;
        }

        // ---------- ciosy ----------

        private string Guide(ActionContext c, StrikeResult result, int onHit, int onFailure)
        {
            int feet = result.Hit ? onHit : result.Roll != null && result.Degree == DegreeOfSuccess.Failure ? onFailure : 0;
            return feet == 0 || c.Target.IsOut ? "" : $" Przesunięcie: {MoveWithinReach(c.Unit, c.Target, feet, AttackRules.MeleeReachFeet(c.Strike.Weapon))} stóp.";
        }

        // Po jednym ciosie w każdy cel z tą samą karą. Uproszczenie: obrażenia losują się dla każdego celu osobno.
        private ActionResult StrikeMany(ActionContext c, List<Combatant> targets, int modifier)
        {
            int before = c.Unit.Actions.AttacksThisTurn;
            List<string> texts = new();
            foreach (Combatant foe in targets)
            {
                if (!c.Unit.IsOut && !foe.IsOut)
                    texts.Add(MakeStrike(c.Unit, foe, c.Strike, new StrikeSpec { AttacksBefore = before, AttackModifier = modifier, IgnoresLesserCover = true }).Summary);
            }
            ActionResult result = Done(string.Join(" ", texts));
            AfterAttack();
            return result;
        }

        private List<Combatant> VolleyTargets(ActionContext c) => _order.Where(o => BattleGrid.DistanceFeet(o, c.Target) <= 10 && StrikeRefusal(c.Unit, o, c.Strike) == null).ToList();

        private List<Combatant> LineTargets(ActionContext c)
        {
            HashSet<GridPos> line = LineThrough(c.Unit, c.Target.CellNearest(c.Unit.Position), 30);
            return _order.Where(o => o == c.Target || CanAttack(c.Unit, o) && o.IsIn(line) && Grid.HasLineOfSight(c.Unit, o)).OrderBy(o => BattleGrid.DistanceFeet(c.Unit, o)).ToList();
        }

        private ActionResult ImpossibleFlurry(ActionContext c)
        {
            StrikeOption other = OtherHand(c.Unit, c.Strike);
            int first = Math.Max(c.Unit.Actions.AttacksThisTurn, 1);
            List<string> texts = new();
            for (int i = 0; i < 6; i++)
            {
                StrikeOption strike = i % 2 == 0 ? c.Strike : other;
                if (!c.Unit.IsOut && StrikeRefusal(c.Unit, c.Target, strike) == null)
                    texts.Add(MakeStrike(c.Unit, c.Target, strike, new StrikeSpec { AttacksBefore = i < 2 ? first : 2 }).Summary);
            }
            ActionResult result = Done(string.Join(" ", texts));
            AfterAttack();
            return result;
        }

        private static CarriedWeapon EmptyWeapon(PlayerCombatant player) => player.Strikes.Select(s => s.Carried).FirstOrDefault(w => w is { IsLoaded: false });

        private ActionResult SpiritsWrath(ActionContext c)
        {
            PlayerCombatant unit = c.Player;
            // Biegłość w broni żołnierskiej, sprawdzana na mieczu długim
            int proficiency = ProficiencyMath.Bonus(unit.Core.GetWeaponRank(WeaponList.All.First(w => w.Name == "Longsword"), unit.ClassStats), unit.Level);
            int bonus = proficiency + unit.Core.AbilityModifier(AbilityScore.Strength) + 2 + unit.Bonus("attack", "attack.melee") + PenaltyFor(unit, c.Target, false, unit.Actions.AttacksThisTurn) - (unit.IsProne ? 2 : 0);
            RegisterAttack(unit);
            bool offGuard = c.Target.IsOffGuard || unit.IsHiddenFrom(c.Target);
            Check.Result roll = RollAttack(unit, bonus, c.Target.ArmorClass + CircumstanceArmor(c.Target, 0) - (offGuard ? 2 : 0));
            string text = $"{unit.Name} posyła ducha na {c.Target.Name}: {RollText(roll, bonus)}.";
            if (roll.Degree >= DegreeOfSuccess.Success)
            {
                bool critical = roll.Degree == DegreeOfSuccess.CriticalSuccess;
                int amount = Math.Max(Dice.Roll(Dice.DiceSize.D8, 4) + unit.Core.AbilityModifier(AbilityScore.Constitution), 1) * (critical ? 2 : 1);
                text += $" Obrażenia: {DealDamage(unit, c.Target, amount, "spirit", critical)}.";
                if (critical && !c.Target.IsOut)
                    Inflict(c.Target, Condition.Frightened, 1);
            }
            ActsHostile(unit);
            return Done(text);
        }

        private List<Combatant> SweepTargets(ManeuverType type)
        {
            return _order.Where(o => o.Side != Current.Side && FreeManeuverRefusal(type, o) == null).OrderBy(o => BattleGrid.DistanceFeet(o, Current)).Take(3).ToList();
        }

        private ActionResult UnbalancingSweep(ActionContext c, ManeuverType type)
        {
            List<string> texts = new();
            int tries = 0;
            foreach (Combatant foe in SweepTargets(type))
            {
                ActionResult result = c.Unit.IsOut || State != EncounterState.InProgress ? null : type == ManeuverType.Trip ? Trip(foe, true) : Shove(foe, true);
                if (result?.Success != true)
                    continue;
                texts.Add(result.Message);
                tries++;
                c.Unit.Actions.ForgetAttack();
            }
            for (int i = 0; i < tries; i++)
                RegisterAttack(c.Unit);
            return new ActionResult(true, texts.Count > 0 ? string.Join(" ", texts) : $"{c.Unit.Name} nie dosięga nikogo.");
        }

        // Knockback, a z Awesome Blow test Atletyki, który dodatkowo przewraca
        private ActionResult KnockBack(PlayerCombatant unit, Combatant target)
        {
            if (!unit.Knows("Awesome Blow"))
                return Done($"{unit.Name} odrzuca {target.Name}.{PushText(unit, target, 5)}");
            Check.Result roll = ReactiveAthletics(unit, target, ManeuverType.Shove, SaveType.Fortitude, out int bonus);
            bool critical = roll.Degree == DegreeOfSuccess.CriticalSuccess;
            string text = $"{unit.Name} odrzuca {target.Name}: {RollText(roll, bonus)}.{PushText(unit, target, critical ? 10 : 5)}";
            if (roll.Degree < DegreeOfSuccess.Success || target.IsOut)
                return Done(text);
            target.IsProne = true;
            text += $" {target.Name} pada na ziemię.";
            if (critical)
                text += $" Obrażenia: {DealDamage(unit, target, Dice.Roll(Dice.DiceSize.D6, 1), "bludgeoning")}.";
            return Done(text);
        }

        // Thrash z Collateral Thrash i Whirlwind Toss: trzymany wróg obija sąsiadów, a na koniec leci
        private ActionResult Thrash(ActionContext c, bool whirl)
        {
            Combatant target = c.Unit.Held;
            (int rage, _) = RageDamage(c.Player, c.Strike);
            int amount = Math.Max(c.Player.Core.ComputeDamageBonus(c.Strike.Weapon) + rage, 1);
            List<Combatant> near = !c.Unit.Knows("Collateral Thrash") ? new() : _order.Where(o => o != target && CanBeFoe(c, o) && (BattleGrid.DistanceFeet(o, target) <= 5 || whirl && BattleGrid.DistanceFeet(o, c.Unit) <= 5)).ToList();
            // Sam wybór jednego sąsiada zostaje przy Collateral Thrash
            if (whirl)
            {
                Combatant struck = near.FirstOrDefault(o => BattleGrid.DistanceFeet(o, target) <= 5);
                near = near.Where(o => o == struck || BattleGrid.DistanceFeet(o, c.Unit) <= 5).ToList();
            }
            string text = $"{c.Unit.Name} szarpie {target.Name}: {BasicSave(c.Unit, target, SaveType.Fortitude, c.Player.ClassDc, amount, "bludgeoning")}.";
            foreach (Combatant other in whirl ? near : near.Take(1))
                text += $" Oberwał też {BasicSave(c.Unit, other, SaveType.Reflex, c.Player.ClassDc, amount, "bludgeoning")}.";
            if (!whirl || target.IsOut)
                return Done(text);
            target.BreakHold();
            text += PushText(c.Unit, target, 10);
            target.IsProne = true;
            return Done(text + $" {target.Name} pada na ziemię.");
        }

        private ActionResult MountainQuake(ActionContext c)
        {
            c.Unit.Memory.Cooldowns[QuakeKey] = Dice.Roll(Dice.DiceSize.D4, 1) + 1;
            int amount = Math.Max(c.Player.Core.AbilityModifier(AbilityScore.Strength), 0);
            List<string> texts = new();
            foreach (Combatant other in _order.Where(o => o != c.Unit && !o.IsOut && !o.Flies && !o.HasModifier("fly") && BattleGrid.DistanceFeet(o, c.Unit) <= 20).ToList())
            {
                Check.Result save = AbilitySave(c.Unit, other, SaveType.Fortitude, c.Player.ClassDc);
                int dealt = DealDamage(c.Unit, other, (int)(amount * BasicMultiplier(save.Degree)), "bludgeoning");
                if (save.Degree <= DegreeOfSuccess.Failure && !other.IsOut)
                    other.IsProne = true;
                texts.Add($"{other.Name} {DegreeName(save.Degree)}, obrażenia: {dealt}{(other.IsProne ? ", leży" : "")}");
            }
            ActsHostile(c.Unit);
            return Done($"{c.Unit.Name} wstrząsa ziemią. {string.Join("; ", texts)}".TrimEnd() + ".");
        }

        // Każdy cios unosi trzymanego o 20 stóp wyżej. Pudło kończy lot i obaj spadają, a po trzech trafieniach spada tylko wróg.
        private ActionResult Godbreaker(ActionContext c)
        {
            Combatant target = c.Unit.Held;
            List<string> texts = new();
            int height = 0;
            for (int i = 0; i < 3 && !target.IsOut && !c.Unit.IsOut; i++)
            {
                height += 20;
                StrikeResult result = MakeStrike(c.Unit, target, c.Strike, StrikeSpec.Plain);
                texts.Add(result.Summary);
                if (result.Hit)
                    continue;
                target.BreakHold();
                texts.Add($"Obaj spadają z {height} stóp: {target.Name} traci {DealDamage(null, target, height / 2, "bludgeoning")} HP, {c.Unit.Name} {DealDamage(null, c.Unit, height / 2, "bludgeoning")} HP.");
                ActionResult fallen = Done(string.Join(" ", texts));
                AfterAttack();
                return fallen;
            }
            if (!target.IsOut && !c.Unit.IsOut)
            {
                int amount = Damage.Roll(Sharpen(c.Unit, c.Strike.Weapon, null), c.Unit.DamageBonus(c.Strike, false), DegreeOfSuccess.Success, c.Strike.RuneSource?.EffectiveStriking ?? 0);
                texts.Add($"{c.Unit.Name} wbija {target.Name} w ziemię: {DealDamage(c.Unit, target, amount + height / 2, "bludgeoning")} obrażeń.");
            }
            ActionResult done = Done(string.Join(" ", texts));
            AfterAttack();
            return done;
        }

        // Improved Knockback: przerwany lot kończy się uderzeniem w to, co stało na drodze
        private void Collide(Combatant source, Combatant target, GridPos next, int steps)
        {
            if (source.Side == target.Side || !source.Knows("Improved Knockback") || steps <= 0)
                return;
            int amount = Dice.Roll(Dice.DiceSize.D6, steps);
            string text = $"{target.Name} zderza się z przeszkodą i traci {DealDamage(source, target, amount, "bludgeoning")} HP";
            if (Occupants(target, next).FirstOrDefault(o => o != source) is Combatant other)
                text += $", a {other.Name} {DealDamage(source, other, amount, "bludgeoning")} HP";
            Write(text + ".");
        }

        private string PunchAway(ActionContext c, StrikeResult result)
        {
            if (!result.HitForDamage || c.Target.IsOut || !c.Unit.Knows("One-Millimeter Punch"))
                return "";
            Check.Result save = AbilitySave(c.Unit, c.Target, SaveType.Fortitude, DcOf(c.Unit));
            int feet = save.Degree switch
            {
                DegreeOfSuccess.CriticalSuccess => 0,
                DegreeOfSuccess.Success => 5,
                DegreeOfSuccess.Failure => 10,
                _ => 20
            };
            return $" One-Millimeter Punch, rzut na Fortitude: {DegreeName(save.Degree)}.{PushText(c.Unit, c.Target, feet)}";
        }

        // ---------- łowca i łotrzyk ----------

        // Double Prey i Triple Threat. Uproszczenie: pozostałe zdobycze to poprzednio wybrane, a potem najbliżsi widoczni wrogowie.
        private void SetPrey(Combatant ranger, Combatant prey)
        {
            int extra = ranger.Knows("Triple Threat") ? 2 : ranger.Knows("Double Prey") ? 1 : 0;
            CombatMemory memory = ranger.Memory;
            List<Combatant> others = memory.MorePrey.Prepend(memory.Prey).Where(p => p != null)
                .Concat(_order.Where(o => o.Side != ranger.Side && !o.IsHiddenFrom(ranger) && Grid.HasLineOfSight(ranger, o)).OrderBy(o => BattleGrid.DistanceFeet(o, ranger)))
                .Where(p => p != prey && !p.IsOut).Distinct().Take(extra).ToList();
            memory.Prey = prey;
            memory.PreyHits = 0;
            memory.MorePrey.Clear();
            memory.MorePrey.AddRange(others);
        }

        private static string PreyNames(Combatant ranger) => string.Join(", ", ranger.Memory.MorePrey.Prepend(ranger.Memory.Prey).Select(p => p.Name));

        // Critical Debilitation zajmuje miejsce zwykłego osłabienia
        private string CripplingBlow(PlayerCombatant rogue, Combatant target)
        {
            Check.Result save = AbilitySave(rogue, target, SaveType.Fortitude, rogue.ClassDc, incapacitation: true);
            int turns = UntilNextTurnEnd(rogue);
            if (save.Degree == DegreeOfSuccess.CriticalFailure)
                Afflict(target, rogue, "Critical Debilitation", Condition.Paralyzed, 1, EffectEnd.SourceTurnEnd, turns);
            else if (save.Degree < DegreeOfSuccess.CriticalSuccess)
                Afflict(target, rogue, "Critical Debilitation", Condition.Slowed, save.Degree == DegreeOfSuccess.Success ? 1 : 2, EffectEnd.SourceTurnEnd, turns);
            return $" Critical Debilitation: {DegreeName(save.Degree)}.";
        }

        // Hidden Paragon: kto zniknął wszystkim, staje się niewidzialny na minutę
        private string Vanish(Combatant unit)
        {
            if (!unit.Knows("Hidden Paragon") || unit.Memory.UsedThisFight.Contains("Hidden Paragon") || !CanReact(unit) || Watchers(unit).Any(f => !unit.IsHiddenFrom(f)))
                return "";
            unit.Memory.UsedThisFight.Add("Hidden Paragon");
            unit.Actions.UseReaction();
            Afflict(unit, unit, "Hidden Paragon", Condition.Invisible, 1, EffectEnd.SourceTurnStart, 10);
            return $" {unit.Name} staje się niewidzialny.";
        }

        // ---------- finiszery ----------

        private string LethalWound(ActionContext c, StrikeResult result)
        {
            if (!result.Hit || c.Target.IsOut)
                return "";
            if (c.Target.HasImmunity("precision"))
                return " Cel nie ma słabego punktu.";
            DegreeOfSuccess degree = AbilitySave(c.Unit, c.Target, SaveType.Fortitude, DcOf(c.Unit)).Degree;
            if (result.Critical)
                degree = Check.Shift(degree, -1);
            int amount = degree switch
            {
                DegreeOfSuccess.CriticalSuccess => 6,
                DegreeOfSuccess.Success => Dice.Roll(Dice.DiceSize.D6, 6),
                DegreeOfSuccess.Failure => Dice.Roll(Dice.DiceSize.D6, 12),
                _ => Dice.Roll(Dice.DiceSize.D6, 18)
            };
            return $" Śmiertelne pchnięcie, rzut na Fortitude: {DegreeName(degree)}, obrażenia: {DealDamage(c.Unit, c.Target, amount, c.Strike.DamageTypeOr(c.Strike.Carried?.CurrentDamageType ?? c.Strike.Weapon.DamageType))}.";
        }

        // Trafienie oddaje panache, więc od razu idzie drugi finiszer: w ten sam cel albo w sąsiedniego wroga
        private ActionResult IllimitableFinisher(ActionContext c)
        {
            c.Unit.Actions.GrantFreeStep();
            StrikeSpec spec = new() { IsFinisher = true, DamageModifier = GymnastBonus(c) };
            StrikeResult first = MakeStrike(c.Unit, c.Target, c.Strike, spec);
            Combatant next = !first.Hit || c.Unit.IsOut ? null : StrikeRefusal(c.Unit, c.Target, c.Strike, true) == null ? c.Target : _order.FirstOrDefault(o => StrikeRefusal(c.Unit, o, c.Strike, true) == null);
            StrikeResult second = next == null ? null : MakeStrike(c.Unit, next, c.Strike, spec);
            return FinishPair(c, first, second, c.Unit.IsOut ? "" : EndFinisher(c.Unit, second ?? first));
        }
    }
}
