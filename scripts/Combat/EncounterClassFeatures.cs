using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Tracefinder.Character;
using Tracefinder.Gameplay;
using Tracefinder.Items;

namespace Tracefinder.Combat
{
    // Stałe zdolności klas i featów, które wpływają na ataki, obrażenia i rzuty obronne. Źródło: dane Foundry (class-features, feats, actions/class).
    public partial class Encounter
    {
        private const int RageRounds = 10;
        private const int ChampionAuraFeet = 15;

        private static int Steps(int level, params int[] thresholds) => thresholds.Count(t => level >= t);

        // ---------- efekty ----------

        // turns przy SourceTurnEnd: 1 to koniec najbliższej tury źródła, 2 koniec kolejnej
        private static ActiveEffect Timed(string name, Combatant source, EffectEnd end, int turns = 1)
        {
            return new ActiveEffect { Name = name, Source = source, End = end, Turns = turns };
        }

        // „Do końca twojej następnej tury”: w swojej turze licznik obejmuje też bieżącą
        private int UntilNextTurnEnd(Combatant source) => Current == source ? 2 : 1;

        private void Afflict(Combatant target, Combatant source, string name, Condition condition, int value, EffectEnd end, int turns)
        {
            if (target.IsOut)
                return;
            ActiveEffect effect = Timed(name, source, end, turns);
            effect.Conditions[condition] = value;
            target.AddEffect(effect);
        }

        private static void AddModifier(Combatant target, Combatant source, string name, EffectEnd end, int turns, string stat, int value, string bonusType)
        {
            ActiveEffect effect = Timed(name, source, end, turns);
            effect.Modifiers.Add(new EffectModifier("mod", [stat], value, bonusType));
            target.AddEffect(effect);
        }

        private static void Bleed(Combatant target, string formula, string type = "bleed")
        {
            if (!target.IsOut && !target.IsImmune(type))
                target.Persistent[type] = new PersistentDamage(type, formula);
        }

        // Rzut obronny przeciw zdolności, a nie zaklęciu. Incapacitation chroni cele o wyższym poziomie niż używający.
        private Check.Result AbilitySave(Combatant source, Combatant target, SaveType save, int dc, bool incapacitation = false, params string[] against)
        {
            Talisman medallion = BraceAgainstFear(target, save, against.Contains("fear"));
            Check.Result roll = Check.Roll(target.SaveBonus(save, against) + (target.CircumstanceBonus("saves") <= 0 ? FiendWard(source, target) : 0) + SaveInsight(source, target), dc);
            target.SpendSingleUse("saves", save.ToString().ToLowerInvariant());
            roll = ForeseeMind(target, Steadied(medallion, roll), against.Contains("mental"));
            roll = UpgradeSave(target, save, Metabolize(target, save, roll), against.Contains("fear"));
            Embolden(target, save, roll, against.Contains("fear"));
            if (save == SaveType.Will)
                roll = BurnRage(target, roll);
            if (source == null || source.Side != target.Side)
                roll = DefySave(target, roll);
            if (incapacitation && target.Level > source.Level)
                roll = roll with { Degree = Check.Shift(roll.Degree, 1) };
            return roll;
        }

        private static int DcOf(Combatant unit) => unit is PlayerCombatant player ? player.ClassDc : 14 + unit.Level;

        // ---------- rzuty obronne ----------

        private static readonly Regex BetterSave = new(@"success (?:on|at) an? (Fortitude|Reflex|Will) save, you get a critical success instead", RegexOptions.Compiled);
        private static readonly Dictionary<string, SaveType[]> SaveFeatures = OptionData.ClassFeatures
            .Where(f => f.Name != "Warpriest" && f.Text != null)
            .Select(f => (f.Name, Saves: BetterSave.Matches(f.Text).Select(m => Enum.Parse<SaveType>(m.Groups[1].Value)).ToArray()))
            .Where(f => f.Saves.Length > 0).GroupBy(f => f.Name).ToDictionary(g => g.Key, g => g.First().Saves);

        // Evasion, Juggernaut, Resolve i Bravery: sukces liczy się jak krytyczny
        private static Check.Result UpgradeSave(Combatant unit, SaveType save, Check.Result roll, bool fear)
        {
            if (roll.Degree != DegreeOfSuccess.Success || unit is not PlayerCombatant player)
                return roll;
            // Juggernaut Mutagen od stopnia Greater
            if (unit.ModifiersOf("upgrade").Any(m => m.Stats.Contains(save.ToString().ToLowerInvariant())))
                return roll with { Degree = DegreeOfSuccess.CriticalSuccess };
            bool better = player.Build.Options.Any(o => SaveFeatures.TryGetValue(o.Name, out SaveType[] saves) && saves.Contains(save))
                || player.Knows("Path to Perfection") && player.Build.HasRoll("path-to-perfection:" + save.ToString().ToLowerInvariant())
                || fear && save == SaveType.Will && player.Knows("Bravery");
            return better ? roll with { Degree = DegreeOfSuccess.CriticalSuccess } : roll;
        }

        // Charmed Life i Divine Grace: +2 do rzutu, gdy zamienia to porażkę w coś lepszego
        private Check.Result TrySaveReaction(Combatant unit, Check.Result roll, bool againstSpell, SaveType save)
        {
            bool leavesStance = false;
            roll = NudgeFate(unit, roll);
            string name = unit.Knows("Charmed Life") ? "Charmed Life" : againstSpell && unit.Knows("Divine Grace") ? "Divine Grace"
                : save == SaveType.Reflex && unit.Knows("Nimble Roll") ? "Nimble Roll" : save == SaveType.Reflex && unit.Knows("Flashy Roll") ? "Flashy Roll" : null;
            if (name == null && save == SaveType.Reflex && unit.Stance != null && unit.Knows("Prevailing Position"))
                (name, leavesStance) = ("Prevailing Position", true);
            if (name == null || !CanReact(unit, evenRestrained: true))
                return roll;
            Check.Result better = Check.Evaluate(roll.Natural, roll.Total + (leavesStance ? 4 : 2), roll.Dc);
            // Incredible Luck: dwa rzuty, więc reakcja odpala przy każdej porażce
            bool lucky = name == "Charmed Life" && unit.Knows("Incredible Luck (Swashbuckler)") && roll.Degree <= DegreeOfSuccess.Failure;
            if (lucky && Check.Roll(roll.Total - roll.Natural + 2, roll.Dc) is { } second && second.Total > better.Total)
                better = second;
            if (!lucky && better.Degree <= roll.Degree)
                return roll;
            unit.Actions.UseReaction();
            if (leavesStance)
                RemoveWhere(unit, e => e.Stance != null);
            Write($"{unit.Name}: {name} poprawia rzut obronny.");
            if (name == "Charmed Life" && better.Degree >= DegreeOfSuccess.Success)
                GainPanache(unit, true);
            return better;
        }

        // ---------- inicjatywa ----------

        private void UseInitiativeFeatures()
        {
            ApplyArmorRunes();
            UseOpeningTalismans();
            foreach (Combatant unit in _order.ToList())
            {
                if (unit.Knows("Vivacious Speed"))
                    AddModifier(unit, unit, "Vivacious Speed", EffectEnd.Never, 0, "speed", PanacheSpeed(unit) / 10 * 5, "status");
                if (unit is PlayerCombatant player && unit.Knows("Quick-Tempered") && player.Core.EquippedArmor?.Category != ArmorCategory.Heavy)
                    Write(EnterRage(player));
                HuntFavoredPrey(unit);
                if (unit.Knows("Battle Cry") && NearestVisibleFoe(unit, 60) is Combatant shaken)
                    Write($"Battle Cry! {DemoralizeRoll(unit, shaken, 0)}");
                PrepareMasterFeats(unit);
                if (unit is PlayerCombatant devoted)
                    PrepareDevotedFeats(devoted);
            }
        }

        private Combatant NearestVisibleFoe(Combatant unit, int feet)
        {
            return _order.Where(c => c.Side != unit.Side && !c.IsOut && !c.IsHiddenFrom(unit)
                    && BattleGrid.DistanceFeet(unit, c) <= feet && Grid.HasLineOfSight(unit, c))
                .OrderBy(c => BattleGrid.DistanceFeet(unit, c)).FirstOrDefault();
        }

        // ---------- barbarzyńca ----------

        private string EnterRage(PlayerCombatant unit)
        {
            ActiveEffect rage = Timed(Combatant.RageName, unit, EffectEnd.SourceTurnStart, RageRounds);
            int temporary = 0;
            if (unit.Memory.RageCooldown <= 0)
            {
                temporary = unit.Level + unit.Core.AbilityModifier(AbilityScore.Constitution);
                unit.Memory.RageCooldown = RageRounds;
            }
            rage.Modifiers.Add(new EffectModifier("temp", [], temporary));
            if (unit.Knows("Giant Instinct"))
                rage.Conditions[Condition.Clumsy] = 1;
            if (unit.Knows("Raging Resistance"))
            {
                int resisted = 3 + unit.Core.AbilityModifier(AbilityScore.Constitution);
                foreach (string type in RagingResistances(unit))
                    rage.Modifiers.Add(new EffectModifier("res", [type], resisted));
            }
            if (unit.Knows("Adrenaline Rush"))
                rage.Modifiers.Add(new EffectModifier("mod", ["escape"], 1, "status"));
            if (unit.Knows("Draconic Arrogance"))
                rage.Modifiers.Add(new EffectModifier("mod", ["saves.emotion"], 2, "status"));
            unit.Memory.UsedThisFight.Remove("Share Rage");
            unit.AddEffect(rage);
            string healed = "";
            if (unit.Knows("Superstition Instinct") && unit.Memory.UsedThisFight.Add("superstition"))
                healed = $", leczy {HealUnit(unit, temporary, false)} HP";
            string scoured = unit.Knows("Scouring Rage") ? ScouringRage(unit) : "";
            return $"{unit.Name} wpada w szał: {temporary} tymczasowych HP{healed}.{scoured}";
        }

        // Spirit i Superstition chronią przed źródłem obrażeń, a nie typem, więc tu tylko pustka
        private static IEnumerable<string> RagingResistances(PlayerCombatant unit)
        {
            if (unit.Knows("Animal Instinct"))
                return ["piercing", "slashing"];
            if (unit.Knows("Fury Instinct"))
                return ["bludgeoning", "piercing", "slashing"];
            if (unit.Knows("Giant Instinct"))
                return ["bludgeoning", "fire"];
            if (unit.Knows("Dragon Instinct"))
                return ["piercing", DragonDamage(unit) ?? "fire"];
            return ["void"];
        }

        private static string DragonDamage(PlayerCombatant unit)
        {
            BuildChoice choice = unit.Build.Choices.FirstOrDefault(c => c.Definition.Flag == "dragon");
            return choice?.Definition.Options?.FirstOrDefault(o => o.Value == choice.Value)?.Properties?.GetValueOrDefault("damageType");
        }

        // Obrażenia z szału według instynktu na poziomach 1, 7 (specjalizacja) i 15 (większa specjalizacja)
        private (int Amount, string Type) RageDamage(PlayerCombatant unit, StrikeOption strike)
        {
            int tier = unit.Level >= 15 ? 2 : unit.Level >= 7 ? 1 : 0;
            (int[] amounts, string type) =
                unit.Knows("Dragon Instinct") ? (new[] { 4, 8, 16 }, DragonDamage(unit))
                : unit.Knows("Fury Instinct") ? (new[] { 3, 7, 13 }, null)
                : unit.Knows("Spirit Instinct") ? (new[] { 3, 7, 13 }, "spirit")
                : unit.Knows("Superstition Instinct") ? (new[] { 3, 7, 13 }, null)
                : unit.Knows("Giant Instinct") && strike.Carried != null ? (new[] { 6, 10, 18 }, null)
                : unit.Knows("Animal Instinct") && UnarmedAttacks.IsAnimalAttack(strike.Weapon) ? (new[] { 2, 5, 12 }, null)
                : (new[] { 2, 2, 2 }, (string)null);
            int amount = strike.Weapon.HasTrait<AgileTrait>() ? amounts[tier] / 2 : amounts[tier];
            // Mighty Rage: pierwszy cios po Quick-Tempered dostaje te obrażenia dwa razy
            if (Round == 1 && Current == unit && unit.Knows("Mighty Rage") && unit.Memory.UsedThisFight.Add("mighty-rage"))
                amount *= 2;
            return (amount, type);
        }

        // ---------- zawadiaka ----------

        private static int PanacheSpeed(Combatant unit) => unit.Knows("Vivacious Speed") ? 10 + 5 * Steps(unit.Level, 7, 11, 15, 19) : 5;

        private void GainPanache(Combatant unit, bool brief = false)
        {
            if (!unit.Knows("Panache") || unit.Effects.Any(e => e.Name == Combatant.PanacheName && e.End == EffectEnd.Never))
                return;
            RemoveWhere(unit, e => e.Name == Combatant.PanacheName);
            ActiveEffect panache = brief ? Timed(Combatant.PanacheName, unit, EffectEnd.SourceTurnEnd, UntilNextTurnEnd(unit)) : Timed(Combatant.PanacheName, unit, EffectEnd.Never, 0);
            panache.Modifiers.Add(new EffectModifier("mod", ["speed"], PanacheSpeed(unit), "status"));
            unit.AddEffect(panache);
            unit.Memory.GainedPanache = true;
        }

        // Akcje, które dają panache przy stylu tej postaci
        private static HashSet<string> BravadoActions(Combatant unit)
        {
            HashSet<string> actions = new();
            if (!unit.Knows("Panache"))
                return actions;
            actions.Add("Tumble Through");
            if (unit.Knows("Battledancer"))
                actions.Add("Perform");
            if (unit.Knows("Braggart"))
                actions.Add("Demoralize");
            if (unit.Knows("Fencer"))
                actions.UnionWith(["Feint", "Create a Diversion"]);
            if (unit.Knows("Gymnast"))
                actions.UnionWith(["Grapple", "Reposition", "Shove", "Trip"]);
            if (unit.Knows("Disarming Flair"))
                actions.Add("Disarm");
            if (unit.Knows("Vexing Tumble"))
                actions.Add("Vexing Tumble");
            if (unit.Knows("Rascal"))
                actions.Add("Dirty Trick");
            if (unit.Knows("Wit"))
                actions.Add("Bon Mot");
            return actions;
        }

        private static int StylishBonus(Combatant unit) => unit.Knows("Stylish Combatant") ? 1 : 0;

        // Sukces daje panache, a zwykła porażka panache tylko do końca następnej tury
        private string Bravado(Combatant unit, string action, DegreeOfSuccess degree)
        {
            if (!BravadoActions(unit).Contains(action) || degree == DegreeOfSuccess.CriticalFailure || unit.HasPanache && degree < DegreeOfSuccess.Success)
                return "";
            GainPanache(unit, degree == DegreeOfSuccess.Failure);
            return $" {unit.Name} zyskuje panache.";
        }

        // Broń, z którą działa Precise Strike
        private static bool IsPreciseWeapon(Equipment.Weapon weapon, bool thrown)
        {
            return weapon.Kind == WeaponKind.Melee && !thrown && (weapon.HasTrait<AgileTrait>() || weapon.HasTrait<FinesseTrait>());
        }

        private static int PreciseStrikeDamage(Combatant unit, bool finisher)
        {
            int steps = Steps(unit.Level, 5, 9, 13, 17);
            return finisher ? Dice.Roll(Dice.DiceSize.D6, 2 + steps) : 2 + steps;
        }

        // ---------- śledczy ----------

        private static bool UsesStratagem(Combatant attacker, Combatant target, Equipment.Weapon weapon, bool ranged)
        {
            return attacker is PlayerCombatant && attacker.Memory.StratagemTarget == target
                && FitsStratagem(attacker, weapon, ranged);
        }

        // Inteligencja zamiast Siły albo Zręczności, jeśli jest wyższa
        private static int StratagemBonus(PlayerCombatant unit, Equipment.Weapon weapon, bool thrown)
        {
            return Math.Max(unit.Core.AbilityModifier(AbilityScore.Intelligence) - unit.Core.AbilityModifier(unit.Core.AttackAbility(weapon, thrown)), 0);
        }

        // ---------- premie do ataku i obrażeń ----------

        // Premie sytuacyjne nie sumują się ze sobą ani z tymi z efektów, kary dodają się osobno
        private int SituationalAttack(Combatant attacker, Combatant target, StrikeOption strike, StrikeSpec spec, ref string extras)
        {
            Equipment.Weapon weapon = strike.Weapon;
            int best = Math.Max(spec.AttackModifier, 0);
            if ((weapon.HasTrait<SweepTrait>() || strike.RuneSource?.HasTigerGrip == true) && attacker.Memory.AttackedThisTurn.Any(t => t != target))
                best = Math.Max(best, 1);
            if (weapon.HasTrait<BackswingTrait>() && attacker.Memory.MissedWith == weapon)
                best = Math.Max(best, 1);
            int aided = AidFor(attacker, ref extras);
            best = Math.Max(best, aided);
            (int assisted, int whispered) = UseMarks(attacker, target);
            best = Math.Max(best, assisted);
            int own = attacker.CircumstanceBonus("attack");
            int penalty = Math.Min(spec.AttackModifier, 0) + Math.Min(aided, 0);
            penalty -= attacker.Effects.Where(e => e.Source == target).Select(e => e.AttackPenaltyToSource).DefaultIfEmpty(0).Max();
            return Math.Max(best - own, 0) + penalty + whispered;
        }

        // Outwit daje zdobyczy łowcy gorsze ataki na niego
        private int ArmorAgainst(Combatant attacker, Combatant target)
        {
            int read = target.Memory.ReadFoe == attacker ? target.Memory.ReadBonus : 0;
            if (target.Effects.Any(e => e.Name == WardenName && e.Source == attacker))
                read = Math.Max(read, 2);
            read = Math.Max(read, TrapSense(attacker, target));
            if (!target.Memory.Hunts(attacker) || !target.Knows("Outwit"))
                return read;
            return target.Knows("Masterful Hunter (Outwit)") ? Math.Max(read, 2) : Math.Max(read, 1);
        }

        private int StrikeBonusDamage(
            Combatant attacker, Combatant target, StrikeOption strike, int attacksBefore, bool stratagem, StrikeSpec spec,
            int weaponDice, StrikeResult result, List<DamagePart> typed, ref string extras)
        {
            Equipment.Weapon weapon = strike.Weapon;
            bool ranged = result.Thrown || weapon.Kind == WeaponKind.Ranged;
            int bonus = 0;

            if ((result.OffGuard || attacker.Knows("Impossible Striker")) && QualifiesForSneakAttack(attacker, target, weapon))
            {
                bonus += Dice.Roll(Dice.DiceSize.D6, attacker.SneakAttackDice);
                result.SneakAttack = true;
                extras += " Sneak Attack.";
            }
            bonus += ExtraPrecision(attacker, target, weapon, result, ref extras);
            if (weapon.HasTrait<BackstabberTrait>() && result.OffGuard)
                bonus += (strike.RuneSource?.EffectivePotency ?? 0) >= 3 ? 2 : 1;
            if ((weapon.HasTrait<ForcefulTrait>() || HasDiamondFists(attacker, weapon) || strike.RuneSource?.HasTigerGrip == true) && !spec.IsReaction)
                bonus += Math.Min(attacksBefore, 2) * weaponDice;
            // Twin: druga taka sama broń w tej samej turze bije mocniej
            if (weapon.HasTrait<TwinTrait>() && attacker.Memory.StruckWith.Any(w => w != strike.Carried && w.Template == weapon))
                bonus += weaponDice;
            bonus += Math.Max(MartialDamage(attacker, target) - attacker.CircumstanceBonus("damage"), 0);
            typed.AddRange(ZealDamage(attacker, target));
            typed.AddRange(GruesomeDamage(attacker, target, spec));
            bonus += LessonDamage(attacker, target, ref extras);
            typed.AddRange(RuneDamage(attacker, strike, target, result.Ammo));
            bonus += BeakDamage(attacker, target, strike, result) + GearStrikeDamage(attacker, target, strike, weaponDice, ref extras);
            if (attacker is MonsterCombatant monster && strike.Monster != null)
                bonus += MonsterStrikeDamage(monster, target, strike, result, typed, ref extras);

            foreach ((int amount, string type) in target.Effects.Where(e => e.Source == attacker).Select(e => e.SourceDamage).Where(d => d.Amount > 0))
            {
                if (type == null)
                    bonus += amount;
                else
                    typed.Add(new DamagePart(amount, type));
            }
            if (attacker is CompanionCombatant pet)
                return bonus + CompanionDamage(pet, target, strike, ref extras);
            if (attacker is not PlayerCombatant player || player.Form != null)
                return bonus;

            if (player.IsRaging && (!ranged || result.Thrown && player.Knows("Raging Thrower")))
            {
                (int amount, string type) = RageDamage(player, strike);
                if (type != null)
                    typed.Add(new DamagePart(amount, type));
                else
                    bonus += amount;
            }
            if (player.Memory.Hunts(target) && player.Knows("Precision"))
            {
                int hits = player.Memory.PreyHits++;
                int dice = hits == 0 ? 1 + Steps(player.Level, 11, 19)
                    : !player.Knows("Masterful Hunter (Precision)") ? 0
                    : hits == 1 ? 1 + Steps(player.Level, 19) : hits == 2 ? Steps(player.Level, 19) : 0;
                if (dice > 0)
                {
                    bonus += Dice.Roll(Dice.DiceSize.D8, dice);
                    extras += " Precision.";
                }
            }
            if (player.Knows("Precise Strike") && !spec.NoPrecise && (IsPreciseWeapon(weapon, result.Thrown) || FliesTrue(player, target, weapon, result.Thrown)))
                bonus += PreciseStrikeDamage(player, spec.IsFinisher);
            if (stratagem && player.Knows("Strategic Strike"))
            {
                bonus += Dice.Roll(Dice.DiceSize.D6, StrategicDice(player.Level));
                extras += " Strategic Strike.";
            }
            else if (player.Knows("Ongoing Strategy") && FitsStratagem(player, weapon, ranged))
                bonus += StrategicDice(player.Level);
            if (player.Stance?.Feat == "Point Blank Stance" && weapon.Kind == WeaponKind.Ranged && !weapon.HasTrait<VolleyTrait>()
                && BattleGrid.DistanceFeet(player, target) <= weapon.RangeIncrement)
                bonus += 2;
            return bonus;
        }

        // ---------- po rozstrzygnięciu ataku ----------

        private void AfterResolved(Combatant attacker, Combatant target, StrikeOption strike, StrikeSpec spec, bool critical, StrikeResult result, ref string extras)
        {
            RemoveWhere(target, e => e.EndsWhenStruck && (e.OffGuardTo ?? e.Source) == attacker);
            RemoveWhere(attacker, e => e.EndsAfterOwnStrike && e.Source == target);
            attacker.Memory.AttackedThisTurn.Add(target);
            attacker.Memory.LastStrike = result;
            extras += PrickAttacker(attacker, target) + AnswerInvitation(attacker, target, result) + AfterStratagem(attacker, target, strike, result);
            RemoveWhere(target, e => e.Name == WardenName && e.Source == attacker);
            RemoveWhere(attacker, e => e.Name == AntagonizeName && e.Source == target);
            if (strike.Carried != null)
                attacker.Memory.StruckWith.Add(strike.Carried);
            extras += WeaponPoisonAfter(attacker, target, strike, result) + AmmoAfterShot(attacker, target, strike, result) + RevealByOil(attacker, target, result);
            if (attacker is MonsterCombatant monster && strike.Monster != null)
                extras += MonsterStrikeEffects(monster, target, strike, result);
            if (result.Hit)
                extras += RunesAfterHit(attacker, target, strike, critical, result) + GearAfterHit(attacker, target, strike, critical, result) + TalismansAfterHit(attacker, target, strike, result);
            attacker.Memory.MissedWith = result.Hit ? null : strike.Weapon;
            bool melee = strike.Weapon.Kind == WeaponKind.Melee && !result.Thrown;
            AfterMasterStrike(attacker, target, strike, spec, result, melee, ref extras);

            if (!result.Hit)
            {
                TalismansAfterMiss(target);
                OfferSidestep(attacker, target, strike, spec);
                if (target.Knows("Extravagant Parry") && target.Effects.Any(e => e.Name == "Extravagant Parry"))
                    GainPanache(target, true);
                if (result.Degree == DegreeOfSuccess.CriticalFailure && target is PlayerCombatant { HasBuckler: true, ShieldRaised: true } && target.Knows("Elegant Buckler"))
                    GainPanache(target, true);
                bool fumbled = result.Degree == DegreeOfSuccess.CriticalFailure && melee;
                if (InvitesRiposte(attacker, target, result, melee))
                    _pending.Enqueue(() => Riposte(target, attacker));
                else if (fumbled && ReadyToRiposte(target, "Twin Riposte"))
                    _pending.Enqueue(() => WeaponRiposte(target, attacker, "Twin Riposte"));
                else if (fumbled && ReadyToRiposte(target, "Dueling Riposte"))
                    _pending.Enqueue(() => WeaponRiposte(target, attacker, "Dueling Riposte"));
                return;
            }

            if (melee && target.Stance?.Feat == "Stumbling Stance")
                attacker.AddEffect(new ActiveEffect { Name = "Stumbling Stance", Source = target, End = EffectEnd.SourceTurnEnd, Turns = UntilNextTurnEnd(target), OffGuardTo = target, OffGuardInMeleeOnly = true, EndsWhenStruck = true });
            if (target.IsOut)
            {
                AfterKill(attacker, target);
                return;
            }
            if (result.Dealt <= 0)
                return;
            extras += AfterDamagingStrike(attacker, target, strike, critical, melee);
            if (critical && attacker.Knows("Clever Gambit") && attacker == Current && attacker.Memory.Recalled.Contains(target) && CanReact(attacker))
            {
                attacker.Actions.UseReaction();
                attacker.Actions.GrantFreeStep();
                extras += " Clever Gambit: darmowy krok.";
            }
            if (critical)
                OfferTangle(attacker, target);
            if (critical && strike.Weapon.Name == "Tiger Claw")
                Bleed(target, "1d4");
            if (critical && (HasCriticalSpecialization(attacker, target, strike, result) || strike.RuneSource != null && Trigger(attacker, "claw", strike.RuneSource) != null))
                extras += CriticalSpecialization(attacker, target, strike, result);
            if (result.OffGuard && attacker is PlayerCombatant rogue)
                extras += Debilitate(rogue, target, critical);
        }

        // Cleave i You're Next: powalony wróg otwiera drogę do następnego
        private void AfterKill(Combatant attacker, Combatant fallen)
        {
            if (attacker.Side == fallen.Side)
                return;
            if (attacker.Knows("Cleave") && attacker.IsRaging)
            {
                bool chained = _cleaving == attacker && attacker.Knows("Great Cleave");
                Combatant next = _order.FirstOrDefault(c => c.Side != attacker.Side && !c.IsOut && BattleGrid.DistanceFeet(c, fallen) <= 5 && ReadyMeleeStrike(attacker, c) != null);
                if (next != null)
                {
                    _pending.Enqueue(() => CleaveInto(attacker, next, chained));
                    return;
                }
            }
            if (attacker.Knows("You're Next") && NearestVisibleFoe(attacker, 60) is Combatant shaken && !attacker.Memory.Demoralized.Contains(shaken))
            {
                _pending.Enqueue(() =>
                {
                    if (shaken.IsOut || !CanReact(attacker))
                        return;
                    attacker.Actions.UseReaction();
                    Write($"You're Next! {DemoralizeRoll(attacker, shaken, 2)}");
                });
            }
        }

        // Debilitating Strike i Master Strike. Uproszczenie: gra sama wybiera osłabienie dla walczących wręcz, a spowolnienie dla pozostałych.
        private string Debilitate(PlayerCombatant rogue, Combatant target, bool critical)
        {
            string text = "";
            if (rogue.Knows("Debilitating Strike"))
            {
                string special = critical && rogue.Knows("Critical Debilitation") ? CripplingBlow(rogue, target) : RacketDebilitation(rogue, target);
                if (special == null && rogue.Knows("Bloody Debilitation"))
                {
                    Bleed(target, "3d6");
                    special = " Krwawienie 3k6.";
                }
                bool both = special == null && rogue.Knows("Double Debilitation");
                if (special != null && !rogue.Knows("Double Debilitation"))
                    return special + MasterStrike(rogue, target);
                bool melee = target.Strikes.Any(s => s.Weapon.Kind == WeaponKind.Melee);
                int turns = UntilNextTurnEnd(rogue);
                if (both || melee)
                    Afflict(target, rogue, "Debilitating Strike", Condition.Enfeebled, 1, EffectEnd.SourceTurnEnd, turns);
                if (both || !melee)
                    AddModifier(target, rogue, "Debilitating Strike (ruch)", EffectEnd.SourceTurnEnd, turns, "speed", -10, "status");
                text = special + (both ? " Osłabienie 1 i wolniejszy ruch." : melee ? " Osłabienie 1." : " Szybkość -10.");
            }
            return text + MasterStrike(rogue, target);
        }

        private string MasterStrike(PlayerCombatant rogue, Combatant target)
        {
            if (!rogue.Knows("Master Strike") || !rogue.Memory.MasterStruck.Add(target))
                return "";
            Check.Result save = AbilitySave(rogue, target, SaveType.Fortitude, rogue.ClassDc, incapacitation: true);
            string text = $" Master Strike: {DegreeName(save.Degree)}.";
            if (save.Degree == DegreeOfSuccess.Success)
                Afflict(target, rogue, "Master Strike", Condition.Enfeebled, 2, EffectEnd.SourceTurnEnd, UntilNextTurnEnd(rogue));
            else if (save.Degree == DegreeOfSuccess.Failure)
                Afflict(target, rogue, "Master Strike", Condition.Paralyzed, 1, EffectEnd.SourceTurnStart, 4);
            else if (save.Degree == DegreeOfSuccess.CriticalFailure)
                DealDamage(null, target, target.Health.CurrentHp + target.TemporaryHp + 1000, "untyped");
            return text;
        }

        // ---------- specjalizacje krytyczne ----------

        // Uproszczenie: pominięte źródła zależne od broni bóstwa, broni rodowej i kompozycji barda
        private static bool HasCriticalSpecialization(Combatant attacker, Combatant target, StrikeOption strike, StrikeResult result)
        {
            if (attacker is not PlayerCombatant unit || unit.Form != null)
                return false;
            Equipment.Weapon weapon = strike.Weapon;
            ProficiencyRank rank = unit.Core.GetWeaponRank(weapon, unit.ClassStats);
            bool light = weapon.HasTrait<AgileTrait>() || weapon.HasTrait<FinesseTrait>();
            return unit.Knows("Fighter Weapon Mastery") && rank >= ProficiencyRank.Master
                || unit.Knows("Brutality") && unit.IsRaging && weapon.Kind == WeaponKind.Melee
                || unit.Knows("Expert Strikes") && weapon.HasTrait<UnarmedTrait>()
                || unit.Knows("Ranger Weapon Expertise") && unit.Memory.Hunts(target)
                || unit.Knows("Weapon Expertise (Swashbuckler)") && rank >= ProficiencyRank.Expert
                || unit.Knows("Weapon Tricks") && result.OffGuard && light
                || unit.Knows("Blessed Armament")
                || result.OffGuard && IsRuffianWeapon(unit, weapon);
        }

        private string CriticalSpecialization(Combatant attacker, Combatant target, StrikeOption strike, StrikeResult result)
        {
            int dc = DcOf(attacker);
            int dice = strike.Weapon.DiceNumber + (strike.Carried?.EffectiveStriking ?? 0);
            // Grievous wzmacnia efekt zależnie od grupy broni
            bool grievous = strike.RuneSource?.HasRune("grievous") == true;
            bool Fails(SaveType save, int harder = 0) => AbilitySave(attacker, target, save, dc + harder).Degree <= DegreeOfSuccess.Failure;
            switch (strike.Weapon.Group)
            {
                case WeaponGroup.Sword:
                    Afflict(target, attacker, "Specjalizacja: miecz", Condition.OffGuard, 1, grievous ? EffectEnd.SourceTurnEnd : EffectEnd.SourceTurnStart, grievous ? UntilNextTurnEnd(attacker) : 1);
                    return $" {target.Name} traci równowagę.";
                case WeaponGroup.Spear:
                    Afflict(target, attacker, "Specjalizacja: włócznia", Condition.Clumsy, 1, EffectEnd.SourceTurnStart, grievous ? 2 : 1);
                    return $" {target.Name}: niezdarność 1.";
                // Noże, rzutki, kusze i kilofy z pamięci modelu: tych grup nie ma w opisach Foundry
                case WeaponGroup.Knife:
                case WeaponGroup.Dart:
                case WeaponGroup.Crossbow:
                    int item = strike.Carried?.EffectivePotency ?? 0;
                    string die = strike.Weapon.Group == WeaponGroup.Crossbow ? "1d8" : grievous && strike.Weapon.Group == WeaponGroup.Dart ? "2d6" : "1d6";
                    if (grievous && strike.Weapon.Group == WeaponGroup.Knife)
                        AddModifier(target, attacker, BleedDazzleName, EffectEnd.Never, 0, "speed", -5, "status");
                    if (grievous && strike.Weapon.Group == WeaponGroup.Crossbow && IsNextToSurface(target.Position))
                        Afflict(target, attacker, "Przygwożdżenie bełtem", Condition.Immobilized, 1, EffectEnd.SourceTurnStart, 1);
                    Bleed(target, item > 0 ? $"{die}+{item}" : die);
                    return $" {target.Name} krwawi.";
                case WeaponGroup.Pick:
                    return $" Ostrze wchodzi głęboko: {DealDamage(attacker, target, (grievous ? 4 : 2) * dice, strike.DamageTypeOr(strike.Weapon.DamageType))} dodatkowych obrażeń.";
                case WeaponGroup.Club:
                    return PushText(attacker, target, grievous ? 15 : 10);
                case WeaponGroup.Shield:
                case WeaponGroup.Polearm:
                    return PushText(attacker, target, grievous ? 10 : 5);
                case WeaponGroup.Hammer when Fails(SaveType.Fortitude):
                case WeaponGroup.Flail when Fails(SaveType.Reflex):
                    target.IsProne = true;
                    return $" {target.Name} pada na ziemię.{(grievous ? PushText(attacker, target, 5) : "")}";
                case WeaponGroup.Brawling when Fails(SaveType.Fortitude, grievous ? 4 : 0):
                    Afflict(target, attacker, "Specjalizacja: pięści", Condition.Slowed, 1, EffectEnd.SourceTurnEnd, UntilNextTurnEnd(attacker));
                    return $" {target.Name}: spowolnienie 1.";
                case WeaponGroup.Sling when Fails(SaveType.Fortitude):
                    Inflict(target, Condition.Stunned, 1);
                    if (grievous)
                        AddModifier(target, attacker, "Grievous", EffectEnd.SourceTurnStart, 1, "speed", -10, "status");
                    return $" {target.Name}: ogłuszenie 1.";
                case WeaponGroup.Axe:
                    List<Combatant> near = _order.Where(c => c != target && c.Side == target.Side && !c.IsOut && BattleGrid.DistanceFeet(c, target) <= 5
                        && BattleGrid.DistanceFeet(c, attacker) <= AttackRules.MeleeReachFeet(strike.Weapon) && c.ArmorClass < result.Roll.Total).Take(grievous ? 2 : 1).ToList();
                    return string.Concat(near.Select(c => $" Ostrze sięga też {c.Name}: {DealDamage(attacker, c, Dice.Roll(strike.Weapon.DamageDice, dice), strike.DamageTypeOr(strike.Weapon.DamageType))} obrażeń."));
                case WeaponGroup.Bow when IsNextToSurface(target.Position):
                    ActiveEffect pinned = new() { Name = "Przygwożdżenie strzałą", Source = attacker, End = EffectEnd.Never, Escapable = true, Dc = 10 };
                    pinned.Conditions[Condition.Immobilized] = 1;
                    target.AddEffect(pinned);
                    return $" Strzała przygważdża {target.Name}.";
                default:
                    return "";
            }
        }

        private string PushText(Combatant attacker, Combatant target, int feet)
        {
            int moved = PushAway(attacker, target, feet);
            return moved > 0 ? $" {target.Name} leci {moved} stóp do tyłu." : "";
        }

        private bool IsNextToSurface(GridPos pos)
        {
            for (int dx = -1; dx <= 1; dx++)
            {
                for (int dy = -1; dy <= 1; dy++)
                {
                    GridPos next = new(pos.X + dx, pos.Y + dy);
                    if (Grid.InBounds(next) && Grid.IsSolid(next))
                        return true;
                }
            }
            return false;
        }

        // ---------- champion ----------

        // Reakcja championa zmniejsza obrażenia i karze atakującego. Wybory przeciwnika (Repent, Kneel) podejmuje gra.
        private int TryChampionReaction(Combatant source, Combatant target, int total)
        {
            if (source == null || source.Side == target.Side || source.IsOut)
                return total;
            foreach (Combatant champion in _order.Where(c => c.Side == target.Side && CanReact(c, evenRestrained: true, spare: c.Memory.Reckoning || c.Memory.SpareReactions.Contains(ReflexesName))))
            {
                if (champion is not PlayerCombatant player || !player.Knows("Champion's Aura") && !player.Knows("Champion's Reaction")
                    || BattleGrid.DistanceFeet(player, source) > ChampionAura(player) || BattleGrid.DistanceFeet(player, target) > ChampionAura(player))
                    continue;
                int? changed = target == champion ? DefendSelf(player, source, total) : DefendAlly(player, source, target, total);
                if (changed.HasValue)
                {
                    NoteProvocation(champion, source);
                    return changed.Value;
                }
            }
            return total;
        }

        private static int ChampionAura(Combatant champion) => Math.Max(champion.ModifierValue("championaura"), ChampionAuraFeet);

        private static int ReactionDice(int level) => 1 + Steps(level, 5, 9, 12, 16, 19);

        private int? DefendAlly(PlayerCombatant champion, Combatant source, Combatant ally, int total)
        {
            int resistance = 2 + champion.Level;
            string name = champion.Knows("Justice") ? "Retributive Strike" : champion.Knows("Redemption") ? "Glimpse of Redemption"
                : champion.Knows("Liberation") ? "Liberating Step" : champion.Knows("Grandeur") ? "Flash of Grandeur" : null;
            if (name == null)
                return null;
            if (!champion.Memory.Reckoning)
                SpendChampionReaction(champion);
            champion.Memory.Reckoning = false;
            int left = Math.Max(total - resistance, 0);
            string relentless = champion.Knows("Relentless Reaction") && champion.Core.AbilityModifier(AbilityScore.Charisma) is int charisma && charisma > 0 ? charisma.ToString() : null;
            string text = $"{champion.Name}: {name} chroni {ally.Name}";
            switch (name)
            {
                case "Retributive Strike":
                    _pending.Enqueue(() =>
                    {
                        StepIntoReach(champion, source);
                        if (ReactionStrike(champion, source, name, new StrikeSpec { IsReaction = true, Zealous = true }, free: true) is { Hit: true } && relentless != null)
                            Bleed(source, relentless, "spirit");
                    });
                    break;
                case "Glimpse of Redemption":
                    // Wróg żałuje tylko wtedy, gdy i tak nic by nie zyskał
                    if (left == 0)
                    {
                        Write($"{text}. {source.Name} odstępuje od ciosu.");
                        return 0;
                    }
                    // Weight of Guilt: rzucającym zaklęcia bardziej szkodzi otępienie
                    bool stupefies = champion.Knows("Weight of Guilt") && source.Memory.HasCastSpells;
                    Afflict(source, champion, name, stupefies ? Condition.Stupefied : Condition.Enfeebled, 2, EffectEnd.TargetTurnEnd, Current == source ? 2 : 1);
                    if (relentless != null)
                        Bleed(source, relentless, "spirit");
                    break;
                case "Liberating Step":
                    if (ally.IsHeld)
                    {
                        Check.Result escape = Check.Roll(EscapeBonus(ally), GrappleDc(ally.Holder));
                        if (escape.Degree >= DegreeOfSuccess.Success)
                            ally.BreakHold();
                        if (relentless != null)
                            Bleed(source, relentless, "spirit");
                    }
                    break;
                default:
                    // Revealing Light: olśnienie i koniec ukrycia
                    source.ClearCondition(Condition.Invisible);
                    source.HiddenFrom.Clear();
                    Afflict(source, champion, name, Condition.Dazzled, 1, EffectEnd.SourceTurnEnd, UntilNextTurnEnd(champion));
                    if (champion.Knows("Brilliant Flash"))
                        Afflict(source, champion, "Brilliant Flash", Condition.OffGuard, 1, EffectEnd.SourceTurnStart, 1);
                    if (relentless != null)
                        Bleed(source, relentless, "spirit");
                    break;
            }
            Write($"{text}, odporność {resistance}.");
            return left;
        }

        private int? DefendSelf(PlayerCombatant champion, Combatant source, int total)
        {
            int tier = Steps(champion.Level, 9, 16);
            void Grudge(int amount) => source.AddEffect(new ActiveEffect
            {
                Name = GrudgeName, Source = champion, End = EffectEnd.SourceTurnEnd, Turns = UntilNextTurnEnd(champion), SourceDamage = (amount, "spirit")
            });

            int dice = ReactionDice(champion.Level);
            if (champion.Knows("Desecration"))
            {
                SpendChampionReaction(champion);
                int charisma = champion.Core.AbilityModifier(AbilityScore.Charisma);
                int resistance = champion.Level / 2 + (champion.Knows("Relentless Reaction") && charisma >= 3 ? charisma : 2);
                Grudge(1 + tier);
                if (champion.Knows("Ongoing Selfishness"))
                    ResistUntil(champion, "Ongoing Selfishness", "all-damage", resistance / 2, EffectEnd.TargetTurnStart, 1);
                Write($"{champion.Name}: Selfish Shield, odporność {resistance}.");
                return Math.Max(total - resistance, 0);
            }
            if (champion.Knows("Obedience"))
            {
                SpendChampionReaction(champion);
                Grudge(1 + tier);
                if (source.IsProne || source.Health.CurrentHp > dice * 6 * 3)
                {
                    // Iron Repercussions: ból wraca co turę, więc opłaca się, dopóki cel nie jest bliski padnięcia
                    bool lingers = champion.Knows("Iron Repercussions") && !source.Persistent.ContainsKey("mental");
                    if (lingers)
                        Bleed(source, $"{dice}d6", "mental");
                    int dealt = lingers ? 0 : DealDamage(champion, source, Dice.Roll(Dice.DiceSize.D6, dice), "mental");
                    Write($"{champion.Name}: Iron Command, {source.Name} nie klęka i traci {dealt} HP.");
                }
                else
                {
                    source.IsProne = true;
                    Write($"{champion.Name}: Iron Command, {source.Name} klęka.");
                }
                return total;
            }
            // Destructive Vengeance zwiększa własne obrażenia, więc tylko gdy champion to przeżyje
            if (!champion.Knows("Iniquity") || champion.Health.CurrentHp <= total + dice * 6)
                return null;
            SpendChampionReaction(champion);
            Grudge(2 + 2 * tier);
            int extra = Dice.Roll(Dice.DiceSize.D6, dice);
            int burned = DealDamage(champion, source, Dice.Roll(Dice.DiceSize.D6, dice) + (champion.Knows("Vicious Vengeance") ? dice : 0), "spirit");
            if (burned > 0 && champion.Knows("Relentless Reaction"))
                Bleed(source, Math.Max(champion.Core.AbilityModifier(AbilityScore.Charisma), 1).ToString(), "spirit");
            Write($"{champion.Name}: Destructive Vengeance, {source.Name} traci {burned} HP.");
            return total + extra;
        }

        // ---------- ukrywanie ----------

        // Czy ta jednostka ma się przed kim schować: zasłona standardowa, brak linii widzenia albo ukrycie
        private bool CanHideFrom(Combatant unit, Combatant observer)
        {
            return !Grid.HasLineOfSight(observer, unit) || unit.Has(Condition.Concealed) || unit.Has(Condition.Invisible)
                || EffectiveCover(observer.Position, unit, observer, true) >= CoverLevel.Standard;
        }

        private void RefreshHiding()
        {
            foreach (Combatant unit in _order.Where(u => u.HiddenFrom.Count > 0))
            {
                foreach (Combatant observer in unit.HiddenFrom.Where(h => !h.Value && !CanHideFrom(unit, h.Key) || h.Key.IsOut).Select(h => h.Key).ToList())
                    unit.HiddenFrom.Remove(observer);
            }
        }

        // Odwrócenie uwagi działa do końca tury; potem trzeba mieć za czym się schować
        private void EndDiversion(Combatant unit)
        {
            foreach (Combatant observer in unit.HiddenFrom.Keys.ToList())
                unit.HiddenFrom[observer] = false;
            RefreshHiding();
        }
    }
}
