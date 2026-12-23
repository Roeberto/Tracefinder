using System;
using System.Collections.Generic;
using System.Linq;
using Tracefinder.Character;
using Tracefinder.Gameplay;
using Tracefinder.Items;

namespace Tracefinder.Combat
{
    // Ataki bronią i bez broni: rzut, premie z sytuacji, obrażenia, reakcje obrońcy i to, co dzieje się po trafieniu
    public partial class Encounter
    {
        private const string AfterFinisher = "Po finiszerze nie można już atakować w tej turze.";

        // ---------- Strike ----------

        public ActionResult Strike(
            Combatant target,
            StrikeOption strike,
            WeaponDamageType? damageType = null,
            bool viciousSwing = false,
            bool useHeroPoint = false)
        {
            int cost = viciousSwing ? 2 : 1;
            bool extra = cost == 1 && Current?.Actions is { MainActions: 0, CanStrike: true } && !Current.IsOut && !Current.IsRestrained;
            ActionResult refused = extra ? null : CheckHands(cost);
            if (refused != null)
                return refused;

            Combatant attacker = Current;
            if (viciousSwing && !attacker.HasViciousSwing)
                return new ActionResult(false, "Ta postać nie zna Vicious Swing.");
            string refusal = StrikeRefusal(attacker, target, strike, viciousSwing, damageType);
            if (refusal != null)
                return new ActionResult(false, refusal);

            if (cost == 1)
                attacker.Actions.UseStrike();
            else
                attacker.Actions.UseMainAction(cost);
            StrikeSpec spec = new() { ExtraDice = viciousSwing ? ViciousSwingDice(attacker.Level) : 0, UseHeroPoint = useHeroPoint };
            StrikeResult result = MakeStrike(attacker, target, strike, spec, damageType);
            if (viciousSwing && !(attacker.Knows("Furious Focus") && Fits(StrikeNeed.TwoHanded, attacker, strike)))
                RegisterAttack(attacker);
            attacker.Memory.LastAction = "Strike";
            return FinishStrike(attacker, result);
        }

        // Null oznacza, że Strike jest możliwy, pomijając koszt akcji
        private string StrikeRefusal(Combatant attacker, Combatant target, StrikeOption strike, bool meleeOnly = false, WeaponDamageType? damageType = null)
        {
            if (target == null)
                return "Na tym polu nie ma celu.";
            if (strike == null)
                return "Brak broni, którą dałoby się to zrobić.";
            if (target.IsOut)
                return "Ten cel już nie walczy.";
            if (!CanAttack(attacker, target))
                return "Można atakować tylko przeciwników.";
            if (attacker.Memory.GuardedFrom == target)
                return "Defensive Stratagem: tego celu nie można teraz atakować.";
            if (attacker.IsPacified || attacker.Has(Condition.Fleeing))
                return $"{attacker.Name} nie może teraz atakować.";
            if (attacker.Memory.UsedFinisher)
                return AfterFinisher;

            (string refusal, bool thrown, _) = StrikeReach(attacker, target, strike);
            if (refusal != null)
                return refusal;
            // Potwory mają ograniczoną liczbę rzutów bronią; gracze nie używają tego licznika.
            if (thrown && attacker is MonsterCombatant { ThrownAmmoLeft: <= 0 })
                return "Potwór nie ma już amunicji do rzutu.";
            if (meleeOnly && (strike.Weapon.Kind == WeaponKind.Ranged || thrown))
                return "Ta akcja działa tylko wręcz.";
            if (meleeOnly && BattleGrid.DistanceFeet(attacker, target) > AttackRules.MeleeReachFeet(strike.Weapon) + ReachBonus(attacker, strike.Weapon))
                return "Ta akcja nie łączy się z Lunge.";
            if (strike.Carried != null && !strike.Carried.CanFire)
                return $"{strike.Name} nie jest gotowa do użycia.";
            if (damageType.HasValue)
            {
                bool allowed = strike.Carried != null ? strike.Carried.CanStrikeWith(damageType.Value) : strike.Weapon.CanDeal(damageType.Value);
                if (!allowed)
                    return $"{strike.Name} nie zadaje teraz tego typu obrażeń.";
            }
            return null;
        }

        // Sam atak po opłaceniu akcji: kara MAP, zasięg, amunicja i rzut. Wpis do dziennika robi wywołujący.
        private StrikeResult MakeStrike(Combatant attacker, Combatant target, StrikeOption strike, StrikeSpec spec, WeaponDamageType? damageType = null)
        {
            Equipment.Weapon weapon = strike.Weapon;
            bool ranged = weapon.Kind == WeaponKind.Ranged;
            (_, bool thrown, int? increment) = StrikeReach(attacker, target, strike);
            if (ranged || thrown)
            {
                Combatant drawn = DrawnTo(attacker, target);
                if (drawn != target && StrikeReach(attacker, drawn, strike).Refusal == null)
                    target = drawn;
            }
            spec = TakeAim(attacker, target, spec, thrown || ranged && weapon.HasTrait<ThrownTrait>());
            WeaponDamageType type = damageType ?? strike.Carried?.CurrentDamageType ?? weapon.DamageType;
            int distance = BattleGrid.DistanceFeet(attacker, target);
            int before = spec.AttacksBefore ?? attacker.Actions.AttacksThisTurn;
            ChargeWeapon(attacker, target, strike, spec, before);
            if (weapon == ShotSpine)
                (attacker as PlayerCombatant)?.Core.UseToday(SpinesKey);
            int bonus = attacker.AttackBonus(strike, thrown) + FinisherPenalty(attacker, target, weapon.HasTrait<AgileTrait>(), before, spec);
            if (ranged || thrown)
            {
                // Hunt Prey: strzał w drugim przedziale zasięgu bez kary
                int range = AttackRules.RangePenalty(increment, distance);
                if (attacker.Memory.Hunts(target) && range == -2)
                    range = 0;
                if (range >= -8 && attacker.Memory.Hunts(target) && attacker.Knows("Legendary Shot") && IsLegendary(attacker, weapon, ProficiencyRank.Master))
                    range = 0;
                if (spec.IgnoresRange && range >= -4)
                    range = 0;
                if (thrown && attacker.Knows("Far Throw"))
                    range /= 2;
                bonus += range + (attacker.Stance?.Feat == "Point Blank Stance" ? 0 : AttackRules.VolleyPenalty(weapon, distance));
            }

            if (spec.CountsForPenalty)
                RegisterAttack(attacker);
            StrikeResult result = new() { Target = target, Strike = strike, Thrown = thrown };
            // Strzał w zasięgu wroga prowokuje Reactive Strike, ale krytyk go nie przerywa
            if ((ranged || thrown) && !spec.IsReaction && attacker.Stance?.Feat != "Mobile Shot Stance" && TriggerReactiveStrikes(attacker) == ReactiveStrikeOutcome.UnitFell)
            {
                result.Summary = $"{attacker.Name} pada, zanim zdąży zaatakować.";
                return result;
            }

            Perform(attacker, target, target.Position, ranged || thrown ? DeedKind.Shot : DeedKind.Strike, strike.EnergyType, weapon: strike.Name);
            if (ranged)
            {
                strike.Carried?.Fire();
                if (strike.Carried?.Ammo is Consumable loaded)
                {
                    (result.Ammo, result.AmmoSpell) = (loaded, strike.Carried.AmmoSpell);
                    strike.Carried.Ammo = null;
                    strike.Carried.AmmoSpell = null;
                }
                if (weapon.HasTrait<ThrownTrait>() && strike.Carried?.HasRune("returning") == true)
                    strike.Carried.Reload();
            }
            else if (thrown)
            {
                strike.Carried?.MarkThrown();
                if (strike.Carried?.HasRune("returning") == true)
                    strike.Carried.Reload();
                // Rzut zużywa amunicję niezależnie od tego, czy trafił.
                (attacker as MonsterCombatant)?.SpendThrownAmmo();
            }

            string prevented = FailsSanctuary(attacker, target) ?? (spec.SeesConcealed || !ranged && !thrown && attacker.IsRaging && attacker.Knows("Instinctive Strike") && distance <= ScentFeet ? null : FailsConcealment(attacker, target));
            if (prevented == null && (ranged || thrown) && target.IsRaging && target.HasModifier("interference") && Dice.Roll(Dice.DiceSize.D20, 1) < 5)
                prevented = $"Duchy odchylają atak {attacker.Name} na {target.Name}.";
            if (prevented != null)
            {
                result.Summary = prevented;
                return result;
            }

            ResolveAttack(attacker, target, strike, bonus, before, type, spec, result);
            ActsHostile(attacker);
            return result;
        }

        private ActionResult FinishStrike(Combatant attacker, StrikeResult result, string extra = "", bool stealthy = false)
        {
            ActionResult done = Done(result.Summary + extra, stealthy);
            AfterAttack();
            if (result.Hit && !result.Thrown && result.Strike.Weapon.Kind == WeaponKind.Melee)
                TriggerOpportuneBackstab(attacker, result.Target);
            return done;
        }

        // Trafienie wręcz otwiera drogę reakcji sojusznika z Opportune Backstab
        private void TriggerOpportuneBackstab(Combatant attacker, Combatant target)
        {
            foreach (Combatant ally in _order.Where(c => c.Side == attacker.Side && c != attacker && c.HasOpportuneBackstab && CanReact(c)).ToList())
                ReactionStrike(ally, target, "Opportune Backstab");
        }

        // Gotowa broń wręcz, która sięga celu bez Lunge
        private static StrikeOption ReadyMeleeStrike(Combatant unit, Combatant target, int lunge = 0)
        {
            int distance = BattleGrid.DistanceFeet(unit, target);
            if (Separated(unit, target))
                return null;
            return unit.Strikes.FirstOrDefault(s => s.Weapon.Kind == WeaponKind.Melee && (unit.SwallowedBy == null || FitsInside(s))
                && (s.Carried == null || s.Carried.CanFire)
                && distance <= AttackRules.MeleeReachFeet(s.Weapon) + ReachBonus(unit, s.Weapon) + lunge);
        }

        private void AfterAttack()
        {
            ReportFallen();
            RunPendingReactions();
            CheckVictory();
        }

        private void ReportFallen()
        {
            NoteDeaths();
            foreach (Combatant unit in _order.Where(c => c.IsOut && !_reportedFallen.Contains(c)).ToList())
            {
                if (SecondChance(unit))
                    continue;
                _reportedFallen.Add(unit);
                // Nieprzytomny leży, więc po ocuceniu musi najpierw wstać
                unit.IsProne = true;
                unit.TakingCover = false;
                LoseDevotion(unit);
                unit.HiddenFrom.Clear();
                unit.Held?.BreakHold();
                unit.BreakHold();
                FreeFromFallen(unit);
                RemoveWhere(unit, e => e.Stance != null);
                ShedRage(unit);
                SurgeFocus(unit);
                RushToFallen(unit);
                DropSustained(unit);
                Write(unit.Health.IsDead ? $"{unit.Name} ginie." : $"{unit.Name} pada nieprzytomny.");
            }
            _reportedFallen.RemoveWhere(c => !c.IsOut);
            ReportEnraged();
        }

        // Furia jest sprawdzana po każdej zmianie HP, ale dziennik dostaje tylko pierwszy wpis.
        private void ReportEnraged()
        {
            foreach (Combatant unit in _order)
            {
                if (unit is MonsterCombatant monster && monster.IsEnraged && _reportedEnraged.Add(unit))
                    Write($"{unit.Name} wpada w furię!");
            }
        }

        // ---------- rozstrzygnięcie ataku ----------

        // Rzut, reakcje obrońcy, obrażenia i opis wyniku do dziennika
        private void ResolveAttack(
            Combatant attacker, Combatant target, StrikeOption strike, int bonus, int attacksBefore,
            WeaponDamageType type, StrikeSpec spec, StrikeResult result)
        {
            Equipment.Weapon weapon = strike.Weapon;
            bool thrown = result.Thrown;
            bool rangedAttack = thrown || weapon.Kind == WeaponKind.Ranged;
            bool offGuard = spec.OffGuard || IsOffGuardAgainst(attacker, target, strike, thrown);
            CoverLevel cover = EffectiveCover(attacker.Position, target, attacker, rangedAttack);
            if (spec.IgnoresCover || result.Ammo?.Ammo.Rule == "ghost" || IgnoresPhysicalCover(attacker, strike, rangedAttack) || spec.IgnoresLesserCover && cover == CoverLevel.Lesser)
                cover = CoverLevel.None;
            int coverBonus = CoverBonus(cover);
            if (weapon.Group == WeaponGroup.Bomb)
                coverBonus = cover == CoverLevel.Lesser && Wields(attacker, "alch-goggles") ? 0 : Math.Max(coverBonus - attacker.ModifierValue("bombcover"), 0);
            int circumstance = CircumstanceArmor(target, coverBonus);
            int armorClass = target.ArmorClass + circumstance - (offGuard ? 2 : 0);
            if (rangedAttack)
                armorClass += target.Bonus("ac.ranged");
            armorClass += ArmorAgainst(attacker, target);
            if (circumstance == 0 && target.CircumstanceBonus("ac") <= 0)
                armorClass += FiendWard(attacker, target);
            // Prone obniża wszystkie rzuty ataku, także Reactive Strike i ataki zaklęciem.
            if (attacker.IsProne)
                bonus -= 2;
            string extras = offGuard ? " Cel jest off-guard." : "";
            bonus += SituationalAttack(attacker, target, strike, spec, ref extras);

            bool stratagem = spec.Natural == null && UsesStratagem(attacker, target, weapon, rangedAttack);
            Check.Result roll;
            if (spec.Natural is int same)
                roll = Check.Evaluate(same, same + bonus, armorClass);
            else if (stratagem)
            {
                bonus += StratagemBonus((PlayerCombatant)attacker, weapon, thrown);
                int natural = attacker.Memory.StratagemRoll;
                roll = Check.Evaluate(natural, natural + bonus, armorClass);
                attacker.Memory.StratagemTarget = null;
                result.Stratagem = true;
                extras += " Wynik z Devise a Stratagem.";
            }
            else
            {
                roll = RollAttack(attacker, bonus, armorClass);
                if (spec.RollTwice)
                    roll = Better(roll, RollAttack(attacker, bonus, armorClass));
            }
            if (coverBonus > 0)
                extras += $" Cel ma zasłonę (+{coverBonus}).";

            if (spec.UseHeroPoint && roll.Degree <= DegreeOfSuccess.Failure && attacker.Health.HeroPoints > 0)
            {
                attacker.Health.SpendHeroPoint();
                roll = Check.Roll(bonus, armorClass);
                extras += " Hero Point: przerzut.";
            }

            roll = DenyLuck(target, BurnRage(attacker, roll));
            roll = AdjustCritical(attacker, target, strike, NudgeFate(attacker, roll, true), thrown, ref extras);
            roll = CallAvatar(attacker, target, SoftenCritical(target, roll, ref extras), ref extras);
            // Odporność na trafienia krytyczne: zwykłe trafienie
            if (roll.Degree == DegreeOfSuccess.CriticalSuccess && target.HasImmunity("critical-hits"))
                roll = roll with { Degree = DegreeOfSuccess.Success };
            roll = TryDefensiveReaction(attacker, target, strike, thrown, roll, circumstance + target.CircumstanceBonus("ac"), ref extras);
            roll = DeflectForAlly(attacker, target, roll, circumstance + target.CircumstanceBonus("ac"), ref extras);
            if (attacker.Side != target.Side)
                roll = DefyAttack(target, roll, ref extras);
            bool rolledCritical = roll.Degree == DegreeOfSuccess.CriticalSuccess;
            if (spec.HitsCritically && roll.Degree == DegreeOfSuccess.Success && !target.HasImmunity("critical-hits"))
                roll = roll with { Degree = DegreeOfSuccess.CriticalSuccess };
            result.Roll = roll;
            result.OffGuard = offGuard;

            int strikingDice = (strike.FixedDice ? 0 : Math.Max(strike.RuneSource?.EffectiveStriking ?? 0, BonusWeaponDice(attacker))) + spec.ExtraDice;
            bool critical = roll.Degree == DegreeOfSuccess.CriticalSuccess;
            List<DamagePart> typed = new();
            int damageBonus = attacker.DamageBonus(strike, thrown) + spec.DamageModifier;
            damageBonus -= attacker.ModifierValue("dull") * (weapon.DiceNumber + strikingDice);
            if (roll.Degree >= DegreeOfSuccess.Success)
            {
                string bonusText = "";
                damageBonus += Dice.AtMaximum(spec.MaxDamage, () => StrikeBonusDamage(attacker, target, strike, attacksBefore, stratagem, spec, weapon.DiceNumber + strikingDice, result, typed, ref bonusText));
                extras += bonusText;
            }
            Equipment.Weapon sharpened = Sharpen(attacker, critical && spec.FatalDie is Dice.DiceSize fatal ? UnarmedAttacks.WithFatal(weapon, fatal) : DamageWeapon(attacker, weapon), rolledCritical ? spec.DeadlyDie : null);
            int amount = Dice.AtMaximum(spec.MaxDamage, () => Damage.Roll(sharpened, damageBonus, roll.Degree, strikingDice, TwoHandDie(attacker, strike)));
            // Brutal Critical: kość dochodzi po podwojeniu, jak przy deadly
            if (critical && !rangedAttack && attacker.Knows("Brutal Critical"))
                amount += Dice.Roll(TwoHandDie(attacker, strike) ?? sharpened.DamageDice, 1);
            if (critical && spec.Zealous && attacker.Knows("Instrument of Zeal"))
                amount += Dice.Roll(TwoHandDie(attacker, strike) ?? sharpened.DamageDice, 1);
            // Slumber Arrow zamiast ranić tylko usypia
            bool harmless = spec.NoDamage || result.Ammo?.Ammo.Rule == "slumber";
            if (harmless)
                amount = 0;
            if (roll.Degree == DegreeOfSuccess.Failure)
                amount = spec.GlancingDamage;
            amount = TryShieldBlock(target, amount, ref extras, attacker, !rangedAttack);

            attacker.SpendSingleUse("attack");
            if (roll.Degree >= DegreeOfSuccess.Success)
            {
                List<DamagePart> parts = StrikeDamage(attacker, target, amount, strike.DamageTypeOr(type), critical);
                parts.AddRange(typed.Select(p => p with { Amount = p.Amount * (critical ? 2 : 1) }));
                AddSplash(parts, spec.Splash);
                parts = DevotedParts(attacker, target, parts, spec, result);
                parts = DeflectCritical(target, parts, critical, ref extras);
                if (harmless && !spec.NoDamage)
                    parts.Clear();
                if (spec.PiercesResistance)
                    parts = parts.Select(p => p with { IgnoresResistance = true }).ToList();
                amount = WithoutResistance(target, result.Ammo, () => DealDamage(attacker, target, parts, critical, skipResistance: spec.SkipsResistance, tags: StrikeTags(attacker, strike, result).Concat(HardnessTags(attacker, strike, spec))));
                if (!rangedAttack)
                    extras += TakeThorns(attacker, target) + Repulse(attacker, target) + (critical ? StingBack(attacker, target) : "");
            }
            else if (amount > 0)
            {
                amount = WithoutResistance(target, result.Ammo, () => DealDamage(attacker, target, [new DamagePart(amount, strike.DamageTypeOr(type))], tags: StrikeTags(attacker, strike, result)));
            }
            result.Dealt = amount;
            AfterResolved(attacker, target, strike, spec, critical, result, ref extras);
            extras += AfterDevotedStrike(attacker, target, strike, spec, critical, result);

            string sign = bonus >= 0 ? "+" : "-";
            string summary = $"{attacker.Name} atakuje {target.Name} ({strike.Name}): {roll.Natural} {sign} {Math.Abs(bonus)} = {roll.Total} przeciw AC {roll.Dc}, {DegreeName(roll.Degree)}";
            if (amount > 0)
                summary += $", obrażenia: {amount} ({(strike.EnergyType != null ? DamageTypes.DisplayName(strike.EnergyType) : DamageTypeName(type))})";
            result.Summary = summary + "." + extras;
        }

        // Dwie kości od poziomu 10, trzy od 18
        private static int ViciousSwingDice(int level)
        {
            if (level >= 18)
                return 3;
            return level >= 10 ? 2 : 1;
        }

        // Tarcza, zasłona i premie sytuacyjne z efektów nie sumują się: liczy się największa. Zwraca nadwyżkę ponad to, co już jest w AC.
        private static int CircumstanceArmor(Combatant target, int coverBonus)
        {
            int own = target.CircumstanceBonus("ac");
            int shield = target.ShieldRaised && target.HasShield ? target.ShieldAcBonus : 0;
            return Math.Max(Math.Max(shield, coverBonus), own) - own;
        }

        // Kara za kolejne ataki w turze, z wyjątkami rangera i featów
        public static int PenaltyFor(Combatant attacker, Combatant target, bool agile, int attacksBefore)
        {
            if (attacksBefore <= 0)
                return 0;
            int step = Math.Min(attacksBefore, 2);
            if (target != null && attacker.Memory.Hunts(target) && attacker.Knows("Flurry"))
            {
                if (attacker.Knows("Masterful Hunter (Flurry)"))
                    return agile ? -step : -2 * step;
                return agile ? -2 * step : -3 * step;
            }
            if (agile && attacker.Knows("Agile Grace"))
                return -3 * step;
            return AttackRules.MultipleAttackPenalty(attacksBefore, agile);
        }

        // Reakcje, które dają premię do AC, zużywają się tylko wtedy, gdy zmienia to trafienie w pudło.
        // Popielna Osłona zużywa reakcję przy każdym trafieniu wręcz i zawsze odpycha atakującego.
        private Check.Result TryDefensiveReaction(
            Combatant attacker, Combatant target, StrikeOption strike, bool thrown, Check.Result roll, int circumstance, ref string extras)
        {
            if (roll.Degree < DegreeOfSuccess.Success || !CanReact(target, evenRestrained: true))
                return roll;

            if (Scintillates(target, ref extras))
                return roll with { Degree = DegreeOfSuccess.Failure };
            bool ranged = thrown || strike.Weapon.Kind == WeaponKind.Ranged;
            // Reactive Shield odpowiada tylko na Strike wręcz
            bool canShield = target.HasReactiveShield && !ranged && target.HasShield && !target.ShieldRaised;
            (string Name, int Bonus, bool Usable)[] options =
            [
                ("Nimble Dodge", 2, target.HasNimbleDodge),
                ("Prevailing Position", 4, target.Stance != null && target.Knows("Prevailing Position")),
                ("Retract Body", 2, target is MonsterCombatant dragon && dragon.Knack("retract-body") != null),
                ("Flashy Dodge", 2, target.Knows("Flashy Dodge")),
                ("Crane Flutter", 3, target.Knows("Crane Flutter") && target.Stance?.Feat == "Crane Stance"),
                ("Deflect Projectile", 4, ranged && target.Knows("Deflect Projectile") && !target.IsOffGuard && target is PlayerCombatant monk && HasFreeHand(monk)),
                ("Cut From the Air", 4, ranged && strike.EnergyType == null && target.Knows("Cut From the Air") && CanCut(target) && !IsOffGuardAgainst(attacker, target, strike, thrown)),
                ("Foresee Danger", 10 + target.Perception - roll.Dc + circumstance, target.Knows("Foresee Danger") && !attacker.IsHiddenFrom(target)),
                (BracersName, 2, ranged && roll.Degree == DegreeOfSuccess.Success && BracersReady(target)),
                ("tarcza", target.ShieldAcBonus, canShield)
            ];
            foreach ((string name, int bonus, bool usable) in options)
            {
                // Premie sytuacyjne się nie sumują, więc unik daje tylko to, co przewyższa tarczę albo zasłonę
                int gained = bonus - circumstance;
                if (!usable || gained <= 0)
                    continue;
                Check.Result withBonus = Check.Evaluate(roll.Natural, roll.Total, roll.Dc + gained);
                if (withBonus.Degree >= DegreeOfSuccess.Success)
                    continue;
                target.Actions.UseReaction();
                if (name == "tarcza")
                {
                    target.ShieldRaised = true;
                    extras += $" {target.Name} zasłania się tarczą.";
                    return withBonus;
                }
                extras += $" {target.Name} unika dzięki {name}.";
                if (name == "Deflect Projectile" && target.Knows("Projectile Snatching"))
                    _pending.Enqueue(() => ThrowBack(target, attacker, strike));
                if (name == BracersName)
                    SpendBracers(target);
                if (name == "Prevailing Position")
                    RemoveWhere(target, e => e.Stance != null);
                if (name == "Nimble Dodge" && target.Knows("Nimble Strike"))
                    _pending.Enqueue(() => ReactionStrike(target, attacker, "Nimble Strike", free: true));
                if (name == "Flashy Dodge")
                    GainPanache(target, true);
                if (name == "Crane Flutter")
                    _pending.Enqueue(() => ReactionStrike(target, attacker, "Crane Flutter", new StrikeSpec { AttackModifier = -2 }, free: true));
                return withBonus;
            }

            // Popielna Osłona: tylko atak wręcz, nie broń rzucana.
            if (!target.HasAshWard || ranged)
                return roll;

            target.Actions.UseReaction();
            int pushed = PushAway(target, attacker, 5);
            extras += $" {target.Name} osłania się popiołem";
            if (pushed > 0)
                extras += $" i odrzuca {attacker.Name} o {pushed} stóp";
            extras += ".";
            return Check.Evaluate(roll.Natural, roll.Total, roll.Dc + 2);
        }

        private int TryShieldBlock(Combatant struck, int amount, ref string extras, Combatant attacker = null, bool melee = false)
        {
            Combatant target = amount > 0 ? BlockerFor(struck) : null;
            Combatant martyr = amount > 0 && target == null ? MartyrFor(struck) : null;
            int bonus = 0;
            if (martyr != null)
                target = martyr;
            else if (target == null && amount > 0 && CabochonHardness(struck) is int harder && harder > 0)
                (target, bonus) = (struck, harder);
            if (target == null)
                return amount;

            // Najpierw reakcja z Quick Shield Block, bo do niczego innego się nie przyda
            if (martyr != null)
                martyr.Memory.MartyrRound = Round;
            else if (target.ExtraBlockReady)
                target.ExtraBlockReady = false;
            else
                target.Actions.UseReaction();
            bonus += ChannelHardness(target, amount, ref extras);
            int reduced = Math.Max(amount - target.ShieldHardness - bonus, 0);
            target.Memory.Reckoning = reduced > 0 && target != struck && target.Knows("Shield of Reckoning");
            if (target is PlayerCombatant player)
                StrikeShield(player, attacker, reduced);
            OfferAggressiveBlock(target, attacker);
            extras += $" {target.Name} blokuje tarczą {amount - reduced} obrażeń{(target == struck ? "" : $", osłaniając {struck.Name}")}." + PetrifyAttacker(target, attacker, melee);
            return ShareWound(target, struck, reduced, ref extras);
        }

        // ---------- off-guard ----------

        public bool IsOffGuardAgainst(Combatant attacker, Combatant target, StrikeOption strike, bool thrown)
        {
            bool ranged = strike.Weapon.Kind == WeaponKind.Ranged || thrown;
            // Off-guard nie kumuluje się: wystarczy jedno źródło
            if (target.IsOffGuard || IsOffGuardOnlyTo(attacker, target, ranged))
                return true;
            if (attacker.Knows("Dread Striker") && target.Has(Condition.Frightened) || attacker.Knows("Nature's Edge") && target.Cells.Any(IsDifficult))
                return true;

            // Deny Advantage: zaskoczenie, flankowanie i ukrycie nie działają od kogoś, kto nie jest wyższego poziomu
            if (target.Knows("Deny Advantage") && attacker.Level <= target.Level)
                return false;
            // Niewidzialnego albo ukrytego atakującego nie widać, więc nie ma jak się bronić
            if (!target.Knows("Blind-Fight") && !target.HasModifier(EchoKind) && (attacker.IsHiddenFrom(target) || attacker.Has(Condition.Invisible) && !target.HasModifier("see")))
                return true;

            // Surprise Attack Zbira. Uproszczenie: działa zawsze w pierwszej rundzie, bez rzutu na inicjatywę z Oszustwa albo Skradania.
            if (Round == 1 && !target.HasActed && attacker.SneakAttackDice > 0)
                return true;
            return !ranged && IsFlanked(attacker, target);
        }

        private static bool IsOffGuardOnlyTo(Combatant attacker, Combatant target, bool ranged)
        {
            return target.Effects.Any(e => e.OffGuardTo == attacker && !(e.OffGuardInMeleeOnly && ranged));
        }

        // Sojusznik atakującego stoi naprzeciwko niego, po drugiej stronie celu: linia między środkami
        // pól przechodzi przez przeciwległe boki albo rogi pola celu (Player Core s. 425, AoN Rules ID=2375).
        // Uproszczenie: sprawdzamy tylko geometrię sąsiednich pól, bez zasięgu i broni sojusznika.
        public bool IsFlanked(Combatant attacker, Combatant target)
        {
            if (_hazards.Any(h => h.Body == attacker || h.Body == target))
                return false;
            if (target is MonsterCombatant beast && beast.Knack("all-around-vision") != null)
                return false;
            // Gang Up: wystarczy, że zbir i sojusznik sięgają celu. Korzysta każdy, kto flankuje razem ze zbirem.
            if (ReadyMeleeStrike(attacker, target) != null
                && _order.Any(c => c != attacker && c != target && c.Side == attacker.Side && !c.IsOut
                    && (attacker.HasGangUp || c.HasGangUp) && ReadyMeleeStrike(c, target) != null))
                return true;
            return IsFlankedFrom(attacker.Position, attacker, target) || CompanionFlanks(attacker, target) || ScriptFlanks(attacker, target);
        }

        // Odległość, jaka byłaby po przejściu jednostki na inne pole
        public static int FeetFrom(Combatant unit, GridPos position, Combatant other) => BattleGrid.DistanceFeet(position, unit.Width, other.Position, other.Width);

        private bool IsFlankedFrom(GridPos from, Combatant attacker, Combatant target)
        {
            return BattleGrid.DistanceFeet(from, attacker.Width, target.Position, target.Width) is > 0 and <= 5
                && _order.Any(ally => ally != attacker && ally != target && ally.Side == attacker.Side && !ally.IsOut && ally.SwallowedBy == null
                    && BattleGrid.DistanceFeet(ally, target) is > 0 and <= 5 && AreOpposite(from, attacker.Width, ally, target));
        }

        // Czy linia między środkami obu jednostek przecina dwa przeciwległe boki albo rogi pola celu
        private static bool AreOpposite(GridPos from, int width, Combatant ally, Combatant target)
        {
            const double Tolerance = 1e-9;
            (double ax, double ay) = (from.X + width / 2.0, from.Y + width / 2.0);
            (double bx, double by) = (ally.Position.X + ally.Width / 2.0, ally.Position.Y + ally.Width / 2.0);
            (double left, double top) = (target.Position.X, target.Position.Y);
            (double right, double bottom) = (left + target.Width, top + target.Width);
            // Boki prostopadłe do osi X, a po zamianie współrzędnych te drugie
            static bool Crosses(double a1, double a2, double b1, double b2, double near, double far, double low, double high)
            {
                if (Math.Min(a1, b1) > near || Math.Max(a1, b1) < far)
                    return false;
                double At(double side) => a2 + (b2 - a2) * (side - a1) / (b1 - a1);
                return At(near) >= low - Tolerance && At(near) <= high + Tolerance && At(far) >= low - Tolerance && At(far) <= high + Tolerance;
            }
            return Crosses(ax, ay, bx, by, left, right, top, bottom) || Crosses(ay, ax, by, bx, top, bottom, left, right);
        }

        // Pole po drugiej stronie celu, w tej samej odległości
        private static GridPos MirrorCell(Combatant unit, Combatant target)
        {
            return new GridPos(Mirror(unit.Position.X, unit.Width, target.Position.X, target.Width), Mirror(unit.Position.Y, unit.Width, target.Position.Y, target.Width));
        }

        private static int Mirror(int unit, int unitWidth, int target, int targetWidth) => (int)Math.Floor(2 * (target + targetWidth / 2.0) - (unit + unitWidth / 2.0));

        private static bool QualifiesForSneakAttack(Combatant attacker, Combatant target, Equipment.Weapon weapon)
        {
            if (attacker.SneakAttackDice <= 0 || target.HasImmunity("precision") && !attacker.Knows("Powerful Sneak"))
                return false;
            if (weapon.Kind == WeaponKind.Ranged || weapon.HasTrait<AgileTrait>() || weapon.HasTrait<FinesseTrait>())
                return true;
            return IsRuffianWeapon(attacker, weapon);
        }

        // Ruffian: broń prosta do k8 i żołnierska do k6
        private static bool IsRuffianWeapon(Combatant attacker, Equipment.Weapon weapon)
        {
            return attacker.Knows("Ruffian") && weapon.DamageDice <= (weapon.Category is WeaponCategory.Simple or WeaponCategory.Unarmed ? Dice.DiceSize.D8 : Dice.DiceSize.D6);
        }

        // ---------- reakcje atakiem ----------

        private readonly Queue<Action> _pending = new();
        private bool _runningPending;

        // Reakcje wywołane w środku cudzej akcji czekają na wpis o niej w dzienniku
        private void RunPendingReactions()
        {
            if (_runningPending)
                return;
            _runningPending = true;
            while (_pending.Count > 0)
            {
                Action reaction = _pending.Dequeue();
                if (State == EncounterState.InProgress)
                    reaction();
            }
            _runningPending = false;
        }

        private static bool CanReact(Combatant unit, bool evenRestrained = false, bool spare = false)
        {
            return !unit.IsOut && (evenRestrained || !unit.IsRestrained) && !unit.CannotReact && !unit.IsPacified && !unit.Memory.Delayed && (spare || unit.Actions.Reaction > 0);
        }

        // Strike wręcz w ramach reakcji: bez MAP i bez wpływu na nią. free: reakcja jest już zużyta albo niepotrzebna.
        private StrikeResult ReactionStrike(Combatant unit, Combatant foe, string name, StrikeSpec spec = null, bool free = false)
        {
            if (foe.IsOut || unit.IsOut || State != EncounterState.InProgress || !free && !CanReact(unit))
                return null;
            StrikeOption melee = ReadyMeleeStrike(unit, foe, name == "Reactive Strike" && unit.Stance?.Feat == LungingStance ? 5 : 0);
            // Snap Shot: strzał w sąsiada zamiast ciosu pięścią
            if (melee?.Carried == null && (unit.Knows("Snap Shot") || name == "Reactive Strike" && unit.Stance?.Feat == "Mobile Shot Stance") && BattleGrid.DistanceFeet(unit, foe) <= 5)
                melee = unit.Strikes.FirstOrDefault(s => s.Weapon.Kind == WeaponKind.Ranged && s.Carried is { CanFire: true }) ?? melee;
            // Nimble Reprisal: Retributive Strike z dystansu, gdy wróg nie stoi w zasięgu
            if (melee == null && name == "Retributive Strike" && unit.Knows("Nimble Reprisal") && Grid.HasLineOfSight(unit, foe))
                melee = unit.Strikes.FirstOrDefault(s => s.Weapon.Kind == WeaponKind.Ranged && s.Carried is { CanFire: true });
            if (melee == null)
                return null;
            if (!free)
            {
                unit.Actions.UseReaction();
                if (Interferes(unit))
                    return null;
            }
            if (melee.Weapon.Kind == WeaponKind.Ranged)
                melee.Carried.Fire();
            WeaponDamageType type = melee.Carried?.CurrentDamageType ?? melee.Weapon.DamageType;
            StrikeResult result = new() { Target = foe, Strike = melee };
            ResolveAttack(unit, foe, melee, unit.AttackBonus(melee, false), 0, type, spec ?? ReactionSpec, result);
            Write($"{name}! {result.Summary}");
            AfterAttack();
            return result;
        }

        private static readonly StrikeSpec ReactionSpec = new() { IsReaction = true };

        // Reakcje na ruch, strzał albo akcję manipulate w zasięgu: Reactive Strike, Stand Still i Disrupt Prey.
        // Krytyk przerywa manipulate, a przy Stand Still i Disrupt Prey także ruch.
        private ReactiveStrikeOutcome TriggerReactiveStrikes(Combatant mover, bool manipulate = false, bool move = false, bool concentrate = false)
        {
            if (move && IsEntangled(mover))
                return ReactiveStrikeOutcome.ActionInterrupted;
            if (move && IsEscorted(mover))
                return ReactiveStrikeOutcome.ActionContinues;
            foreach (Combatant foe in _order.Where(c => c.EffectiveSide != mover.Side && c != mover && CanReact(c, spare: c.Memory.SpareReactive && c.HasReactiveStrike) && !mover.IsHiddenFrom(c) && !(move && mover.Memory.Evaded.Contains(c)) && !IsCoiled(c, mover)).ToList())
            {
                bool disruptive = foe.Stance?.Feat == "Disruptive Stance" && foe.HasReactiveStrike;
                bool prey = foe.Memory.Hunts(mover) && foe.Knows("Disrupt Prey") && (move || manipulate);
                string name = foe.HasReactiveStrike && (!concentrate || manipulate || disruptive) ? "Reactive Strike"
                    : move && foe.Knows("Stand Still") ? "Stand Still"
                    : prey ? "Disrupt Prey"
                    : (!concentrate || manipulate) && foe.Knows("Reflexive Courage") && foe.Effects.Any(e => e.Name == "Courageous Anthem") ? "Reflexive Courage" : null;
                bool fang = (move || manipulate || !concentrate) && HasViperFang(foe, mover);
                bool spare = name == "Reactive Strike" && foe.Memory.SpareReactive;
                if (!spare && foe.Actions.Reaction <= 0)
                    continue;
                if (name == null && !fang)
                    continue;
                StrikeSpec guarded = move && mover.Knows("Guarded Movement") ? new StrikeSpec { IsReaction = true, AttackModifier = -4 }
                    : move && IsUrged(mover) ? new StrikeSpec { IsReaction = true, AttackModifier = -2 } : null;
                StrikeResult result = fang ? ViperStrike(foe, mover) : ReactionStrike(foe, mover, name, guarded, free: spare);
                if (result == null)
                    continue;
                if (spare && !fang)
                    foe.Memory.SpareReactive = false;
                if (name == "Reactive Strike" && result.Hit && foe.Knows("Disorienting Opening"))
                    Afflict(mover, foe, "Disorienting Opening", Condition.OffGuard, 1, EffectEnd.SourceTurnStart, 1);
                if (mover.IsOut || State != EncounterState.InProgress)
                    return ReactiveStrikeOutcome.UnitFell;
                bool stops = manipulate || concentrate && disruptive || move && !fang && name is not ("Reactive Strike" or "Reflexive Courage");
                if (stops && (result.Critical || disruptive && result.Hit && !move))
                    return ReactiveStrikeOutcome.ActionInterrupted;
            }

            // Grabbed: akcja manipulate wymaga płaskiego testu DC 5, po wydaniu akcji, a przed jej skutkiem
            if (manipulate && mover.IsHeld)
            {
                int flat = Dice.Roll(Dice.DiceSize.D20, 1);
                Write($"{mover.Name} działa w chwycie: {flat} przeciw DC {GrabbedManipulateDc}.");
                if (flat < GrabbedManipulateDc)
                    return ReactiveStrikeOutcome.ActionInterrupted;
            }
            return ReactiveStrikeOutcome.ActionContinues;
        }

        // Ready: przygotowany Strike odpala, gdy wróg wejdzie w zasięg. Kara MAP zostaje z chwili przygotowania.
        private void TriggerReadiedStrikes(Combatant mover)
        {
            foreach (Combatant unit in _order.Where(c => c.Memory.ReadiedStrike != null && c.Side != mover.EffectiveSide && CanReact(c) && !mover.IsHiddenFrom(c)).ToList())
            {
                StrikeOption strike = unit.Memory.ReadiedStrike;
                int reach = strike.Weapon.Kind == WeaponKind.Melee ? AttackRules.MeleeReachFeet(strike.Weapon) : Math.Min(strike.Weapon.RangeIncrement ?? 0, 30);
                if (mover.IsOut || BattleGrid.DistanceFeet(unit, mover) > reach || StrikeRefusal(unit, mover, strike) != null)
                    continue;
                unit.Memory.ReadiedStrike = null;
                unit.Actions.UseReaction();
                StrikeResult result = MakeStrike(unit, mover, strike, new StrikeSpec { IsReaction = true, CountsForPenalty = false, AttacksBefore = unit.Memory.ReadiedPenaltyAttacks });
                Write("Ready! " + result.Summary);
                AfterAttack();
            }
        }

        // No Escape i Reactive Pursuit: ruszają za wrogiem, który odszedł z sąsiedniego pola
        private void FollowRunner(Combatant runner, GridPos start)
        {
            foreach (Combatant unit in _order.Where(c => c.Side != runner.EffectiveSide && CanReact(c) && !c.IsProne && !c.CannotMove
                && (c.Knows("No Escape") && c.IsRaging || c.Knows("Reactive Pursuit"))).ToList())
            {
                if (runner.IsOut || runner.IsHiddenFrom(unit) || BattleGrid.DistanceFeet(unit, start) > 5 || BattleGrid.DistanceFeet(unit, runner) <= 5)
                    continue;
                MovePath path = PathNextTo(unit, runner, unit.SpeedFeet);
                if (path == null)
                    continue;
                unit.Actions.UseReaction();
                string stopped = MoveAlong(unit, path.Squares, unit.Knows("Reactive Pursuit"));
                Write(stopped ?? $"{unit.Name} rusza za {runner.Name}: {path.CostFeet} stóp.");
                RefreshAreas();
            }
        }

        // Najkrótsza droga na wolne pole obok celu
        private MovePath PathNextTo(Combatant unit, Combatant target, int feet, int reachFeet = 5)
        {
            List<GridPos> near = ReachableFor(unit, feet).Where(r => FeetFrom(unit, r.Key, target) <= reachFeet).OrderBy(r => r.Value).Select(r => r.Key).ToList();
            return near.Count == 0 ? null : PathFor(unit, feet, near[0]);
        }
    }
}
