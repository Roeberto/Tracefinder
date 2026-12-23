using System;
using System.Collections.Generic;
using System.Linq;
using Tracefinder.Character;
using Tracefinder.Gameplay;
using Tracefinder.Items;

namespace Tracefinder.Combat
{
    // Moce magicznej broni, pancerzy, tarcz i run: aktywacje jako akcje oraz zasady, które działają same.
    // Źródło: Foundry pf2e v14-dev, packs/pf2e/equipment. Limit „raz na minutę” i dłuższy to tutaj raz na walkę.
    public partial class Encounter
    {
        private const string BiteKey = "lion-bite";
        private const string SpinesKey = "spines";
        private const string VioletKey = "violet-scales";
        private const string FloatName = "Floating Shield";
        private const string EtherealKind = "ethereal";
        private const int SpineHitPoints = 6;

        // ---------- ataki wbudowane w ekwipunek ----------

        private static CarriedWeapon Built(int potency, string tag = null)
        {
            Equipment.Weapon frame = new() { Name = "Ekwipunek", Special = new WeaponData { FundamentalRunes = [potency, 0], Materials = tag == null ? [] : [tag] } };
            return new CarriedWeapon(frame);
        }

        private static readonly CarriedWeapon HornRunes = Built(2, "unholy");
        private static readonly CarriedWeapon BossRunes = Built(1);

        // Kości podane w opisie są już razem ze striking, więc runa nic nie dokłada
        private static readonly Equipment.Weapon Horns = new()
        {
            Name = "Rogi hełmu", Category = WeaponCategory.Martial, Group = WeaponGroup.Brawling, Kind = WeaponKind.Melee, DamageDice = Dice.DiceSize.D8, DiceNumber = 2,
            DamageType = WeaponDamageType.Piercing, TraitList = [Trait.Deadly(Dice.DiceSize.D12)]
        };

        private static readonly Equipment.Weapon LionJaws = new()
        {
            Name = "Lwia paszcza", Category = WeaponCategory.Martial, Group = WeaponGroup.Shield, Kind = WeaponKind.Melee, DamageDice = Dice.DiceSize.D6, DiceNumber = 2,
            DamageType = WeaponDamageType.Piercing, TraitList = [Trait.Deadly(Dice.DiceSize.D6)]
        };

        private static readonly Equipment.Weapon ShieldSpines = new()
        {
            Name = "Kolce tarczy", Category = WeaponCategory.Martial, Group = WeaponGroup.Shield, Kind = WeaponKind.Melee, DamageDice = Dice.DiceSize.D6, DiceNumber = 2, DamageType = WeaponDamageType.Piercing
        };

        private static readonly Equipment.Weapon ShotSpine = new()
        {
            Name = "Wystrzelony kolec", Category = WeaponCategory.Martial, Group = WeaponGroup.Dart, Kind = WeaponKind.Ranged, DamageDice = Dice.DiceSize.D6, DiceNumber = 2,
            DamageType = WeaponDamageType.Piercing, RangeIncrement = 120
        };

        public static IEnumerable<StrikeOption> GearStrikes(PlayerCombatant unit)
        {
            CharacterCore core = unit.Core;
            if (unit.HasModifier("claws"))
                yield return new StrikeOption(BracerClaws.Name, BracerClaws, null, null, Wraps: core.Handwraps);
            if (core.EquippedArmor?.Special?.Follows("horns") == true)
                yield return new StrikeOption(Horns.Name, Horns, null, null, Wraps: HornRunes);
            if (core.Shield is not { IsSpecial: true } shield || !core.HasShield || !core.ShieldInHand)
                yield break;
            if (shield.Follows("bite") && unit.Memory.UsedThisFight.Contains(BiteKey))
                yield return new StrikeOption(LionJaws.Name, LionJaws, null, null, Wraps: BossRunes);
            if (shield.Follows("spined") && SpinesLeft(core) > 0)
            {
                yield return new StrikeOption(ShieldSpines.Name, ShieldSpines, null, null, Wraps: BossRunes);
                yield return new StrikeOption(ShotSpine.Name, ShotSpine, null, null, Wraps: BossRunes);
            }
        }

        private static int SpinesLeft(CharacterCore core) => core.Shield?.Follows("spined") == true ? Math.Max(core.Shield.Values[0] - core.UsedToday(SpinesKey), 0) : 0;

        // ---------- zasady działające same: atak ----------

        private static bool Wields(Combatant unit, string rule) => unit is PlayerCombatant { Form: null } player && player.Core.GearFollows(rule);

        private static bool RaisesShield(Combatant unit, string rule) => unit is PlayerCombatant { ShieldRaised: true, HasShield: true } player && player.Core.Shield.Follows(rule);

        private IEnumerable<string> StrikeTags(Combatant attacker, StrikeOption strike, StrikeResult result = null) => attacker.ModifiersOf("tag").SelectMany(m => m.Stats).Concat(strike.RuneSource?.DamageTags ?? []).Concat(result?.Ammo?.Ammo.Rule == "ghost" ? ["ghost-touch"] : []).Concat(FaithTags(attacker)).Concat(attacker is MonsterCombatant ? new[] { "holy", "unholy" }.Where(attacker.HasTrait) : []).Distinct();

        // Lodestone Shield ściąga na siebie strzał w sojusznika obok; trafienie od razu blokuje tarczą
        private Combatant DrawnTo(Combatant attacker, Combatant target)
        {
            Combatant guard = _order.FirstOrDefault(g => g != target && g.Side == target.Side && g.Side != attacker.Side && !g.Memory.UsedThisFight.Contains("lodestone") && RaisesShield(g, "lodestone")
                && CanReact(g) && BattleGrid.DistanceFeet(g, target) <= ((PlayerCombatant)g).Core.Shield.Values[0]);
            if (guard == null)
                return target;
            guard.Actions.UseReaction();
            guard.Memory.UsedThisFight.Add("lodestone");
            guard.ExtraBlockReady = true;
            Write($"{guard.Name}: Lodestone Shield ściąga pocisk na siebie.");
            return guard;
        }

        private static bool IgnoresPhysicalCover(Combatant attacker, StrikeOption strike, bool ranged) => ranged && attacker.HasModifier(EtherealKind) && strike.Carried?.Special?.Activations.Any(a => a.Script == "ethereal") == true;

        // Święta kolczuga chroni przed czartami
        private static int FiendWard(Combatant attacker, Combatant target) => attacker != null && attacker.HasTrait("fiend") && Wields(target, "holy-chain") ? 1 : 0;

        private int GearStrikeDamage(Combatant attacker, Combatant target, StrikeOption strike, int weaponDice, ref string extras)
        {
            CarriedWeapon weapon = strike.RuneSource;
            if (weapon == null)
                return 0;
            int bonus = 0;
            if (weapon.Follows("gloom") && attacker.IsHiddenFrom(target) && !target.HasImmunity("precision"))
            {
                bonus += Dice.Roll(Dice.DiceSize.D6, 1);
                extras += " Gloom Blade.";
            }
            if (weapon.Follows("chaplain") && attacker.Effects.FirstOrDefault(e => e.Name == "Chaplain's Cudgel") is ActiveEffect blessing)
            {
                attacker.RemoveEffect(blessing);
                bonus += weaponDice;
                extras += " Moc bóstwa.";
            }
            return bonus;
        }

        // Dwuakcyjne zaklęcie z tradycji boskiej ładuje maczugę kapelana
        private void ChargeCudgel(PlayerCombatant caster, Spell spell, int actions)
        {
            bool divine = spell.Traditions.Contains("divine") && Spellcasting.Tradition(caster.Core, caster.ClassStats) == "divine";
            bool font = spell == SpellList.Heal && caster.Build.Deity?.Font.Contains("heal") == true || spell.Name == "Harm" && caster.Build.Deity?.Font.Contains("harm") == true;
            if (Wields(caster, "chaplain") && caster.Build.Deity != null && (divine && actions >= 2 || font))
                AddModifier(caster, caster, "Chaplain's Cudgel", EffectEnd.SourceTurnEnd, 2, "none", 0, "status");
        }

        private static readonly Consumable SerpentVenom = new()
        {
            Name = "Dagger Venom", Kind = "poison", ItemLevel = 5, Dc = 21, MaxRounds = 4, Traits = ["poison"],
            Stages = [new PoisonStage { Damage = [["1d8", "poison"]], Conditions = [["enfeebled", 1]] }]
        };

        private string GearAfterHit(Combatant attacker, Combatant target, StrikeOption strike, bool critical, StrikeResult result)
        {
            string text = "";
            if (result.Dealt > 0 && Wields(target, "retribution"))
            {
                foreach (Combatant other in _order)
                    RemoveWhere(other, e => e.Name == "Retribution Axe" && e.Source == target);
                ActiveEffect face = Timed("Retribution Axe", target, EffectEnd.SourceTurnEnd, UntilNextTurnEnd(target));
                face.SourceDamage = (2, null);
                attacker.AddEffect(face);
            }
            RemoveWhere(target, e => e.Name == "Retribution Axe" && e.Source == attacker);
            if (critical && Wields(target, "medusa") && !target.IsOut)
            {
                Afflict(target, target, "Medusa Armor", Condition.Petrified, 1, EffectEnd.SourceTurnStart, 2);
                text += $" {target.Name} kamienieje na rundę.";
            }
            CarriedWeapon weapon = strike.RuneSource;
            if (weapon == null || attacker is not PlayerCombatant player)
                return text;
            if (critical && weapon.Follows("comet") && CanReact(attacker))
            {
                attacker.Actions.UseReaction();
                _pending.Enqueue(() => CometFall(player, target, weapon.Special));
            }
            if (target.IsOut)
                return text;
            if (critical && strike.Weapon == Horns)
            {
                DegreeOfSuccess degree = AbilitySave(attacker, target, SaveType.Fortitude, player.Core.EquippedArmor.Special.Values[0]).Degree;
                if (degree <= DegreeOfSuccess.Failure)
                    Inflict(target, Condition.Drained, degree == DegreeOfSuccess.CriticalFailure ? 2 : 1);
                text += $" Rogi: {DegreeName(degree)}.";
            }
            if (critical && strike.Weapon == LionJaws && Wields(attacker, "lion-armor") && !target.IsImmune("mental"))
            {
                Inflict(target, Condition.Frightened, 1);
                text += " Lwy na zbroi ryczą: strach 1.";
            }
            if (critical && weapon.Follows("serpent") && !target.IsImmune("poison") && AbilitySave(attacker, target, SaveType.Fortitude, weapon.Special.Values[0], false, "poison").Degree <= DegreeOfSuccess.Failure)
            {
                Inflict(target, Condition.Sickened, 1);
                text += " Jad węża: mdłości 1.";
            }
            if (result.Dealt > 0 && weapon.Follows("serpent") && !target.IsImmune("poison") && player.Core.UsedToday("serpent-venom") == 0)
            {
                player.Core.UseToday("serpent-venom");
                text += ExposeTo(attacker, target, SerpentVenom, weapon.Special.Values[1]);
            }
            if (critical && weapon.Follows("bloodletting") && !target.IsImmune("bleed"))
            {
                bool fresh = !target.Persistent.ContainsKey("bleed");
                Ignite(target, "1d8", "bleed");
                text += $" {target.Name} krwawi.";
                if (fresh)
                {
                    int gained = Dice.Roll(Dice.DiceSize.D8, 1);
                    attacker.GainTemporaryHp(gained);
                    text += $" {attacker.Name}: {gained} tymczasowych HP.";
                }
            }
            if (critical && attacker.HasModifier("chalice") && weapon.Special?.Activations.Any(a => a.Script == "sip") == true && target.HasTrait("unholy"))
            {
                Ignite(target, "2d6", "spirit");
                Afflict(target, attacker, "Chalice of Justice", Condition.Slowed, 1, EffectEnd.SourceTurnStart, 1);
                text += " Kielich pali niegodziwca.";
            }
            return text;
        }

        // Kula ognia z młota omija tylko atakującego
        private void CometFall(PlayerCombatant attacker, Combatant target, WeaponData hammer)
        {
            Spell fireball = SpellList.Find("spell:fireball");
            Cast cast = new() { Caster = attacker, Spell = fireball, Rank = hammer.Values[0], Actions = 2, Point = target.CellNearest(attacker.Position), Dc = hammer.Values[1], InArea = true };
            HashSet<GridPos> cells = SpellCells(fireball, cast.Point, cast.Rank, 2);
            List<string> texts = _order.Where(o => o != attacker && !o.IsOut && o.IsIn(cells)).ToList().Select(o => SpellSave(cast, o)).ToList();
            Write($"Comet Fall! {string.Join("; ", texts)}.");
            AfterAttack();
        }

        // ---------- zasady działające same: obrona ----------

        // Największa odporność z ekwipunku, której nie widać w statystykach samej postaci
        private int GearResistance(Combatant target, string type)
        {
            int best = 0;
            if (type == "fire")
                best = _order.Where(o => o.Side == target.Side && !o.IsOut && RaisesShield(o, "forge") && BattleGrid.DistanceFeet(o, target) <= 5)
                    .Select(o => ((PlayerCombatant)o).Core.Shield.Values[0]).DefaultIfEmpty(0).Max();
            if (DamageTypes.IsPhysical(type) && type != "bleed" && Wields(target, "violet"))
                best = Math.Max(best, Math.Min(((PlayerCombatant)target).Core.UsedToday(VioletKey), ((PlayerCombatant)target).Core.EquippedArmor.Special.Values[0]));
            return best;
        }

        private static void TurnScaleViolet(PlayerCombatant player)
        {
            if (Wields(player, "violet"))
                player.Core.UseToday(VioletKey);
        }

        // Tarcza, która sama zasłania sąsiada, ma własną reakcję co rundę
        private Combatant MartyrFor(Combatant target)
        {
            return _order.FirstOrDefault(a => a != target && a.Side == target.Side && !a.IsOut && RaisesShield(a, "martyr") && a.Memory.MartyrRound != Round && BattleGrid.DistanceFeet(a, target) <= 5);
        }

        // Premia z runy parowania, tarczy albo zbroi do rzutu obronnego przeciw zaklęciu
        private static int GearSaveBonus(Combatant unit, SaveType save, Spell spell)
        {
            if (spell == null || unit is not PlayerCombatant { Form: null } player)
                return 0;
            bool area = spell.Area != null || spell.Aura > 0;
            int bonus = 0;
            if (!area && RaisesShield(unit, "spellguard") || player.ShieldRaised && player.HasShield && player.Knows("Emblazon Antimagic"))
                bonus = player.ShieldAcBonus;
            else if (!area && player.Core.EquippedWeapon?.Follows("spellguard") == true | player.Core.OffHandWeapon?.Follows("spellguard") == true && unit.Effects.Any(e => e.Name is "Parry" or "Twin Parry"))
                bonus = 1;
            if (area && save == SaveType.Reflex && RaisesShield(unit, "dragonslayer"))
                bonus = player.ShieldAcBonus;
            return Math.Max(bonus - Math.Max(unit.CircumstanceBonus("saves"), 0), 0);
        }

        // Spellguard Shield zatrzymuje też obrażenia z zaklęcia rzuconego prosto w posiadacza
        private void BlockSpell(Combatant unit, Spell spell, List<DamagePart> parts, List<string> texts)
        {
            int total = parts.Sum(p => p.Amount);
            bool guarded = spell.Area == null && spell.Aura == 0 && RaisesShield(unit, "block-spells");
            if (total <= 0 || !guarded && !unit.Knows("Emblazon Antimagic") || !CanBlock(unit))
                return;
            string extras = "";
            int stopped = total - TryShieldBlock(unit, total, ref extras);
            for (int i = 0; i < parts.Count && stopped > 0; i++)
            {
                int taken = Math.Min(parts[i].Amount, stopped);
                parts[i] = parts[i] with { Amount = parts[i].Amount - taken };
                stopped -= taken;
            }
            texts.Add(extras.Trim(' ', '.'));
        }

        // Reflecting Shield: odbite zaklęcie trafia w tego, kto je rzucił
        private bool Reflects(Cast cast, Combatant unit)
        {
            if (cast.Caster.Side == unit.Side || cast.Reflected || cast.InArea || cast.Spell.Area != null || !RaisesShield(unit, "reflect") || !CanReact(unit) || ((PlayerCombatant)unit).Core.UsedToday("reflect") > 0)
                return false;
            CharacterCore core = ((PlayerCombatant)unit).Core;
            core.UseToday("reflect");
            unit.Actions.UseReaction();
            Check.Result roll = Check.Roll(core.Shield.Values[0], cast.Dc > 0 ? cast.Dc : 10 + cast.Attack);
            int reach = core.Shield.Values[1] + roll.Degree switch { DegreeOfSuccess.CriticalSuccess => 3, DegreeOfSuccess.Success => 1, DegreeOfSuccess.Failure => -1, _ => -99 };
            bool turned = cast.Rank <= reach;
            Write($"{unit.Name}: Reflecting Shield {(turned ? $"odbija {cast.Spell.Name}" : "nie daje rady odbić zaklęcia")}.");
            return turned;
        }

        // Co tarcza robi, gdy przyjmie cios po bloku
        private void StrikeShield(PlayerCombatant blocker, Combatant attacker, int amount)
        {
            CharacterCore core = blocker.Core;
            if (amount <= 0 || core.Shield == null || core.Shield.Follows("indestructible"))
                return;
            int broken = 0;
            while (amount > 0 && SpinesLeft(core) > 0 && amount >= SpineHitPoints)
            {
                core.UseToday(SpinesKey);
                amount -= SpineHitPoints;
                broken++;
            }
            if (broken > 0)
                Write($"{core.Shield.Name}: odłamane kolce: {broken}.");
            if (amount <= 0)
                return;
            // Uproszczenie: kratownica czeka na cios, który zepsułby tarczę
            if (core.ShieldHp - amount <= core.ShieldMaxHp / 2 && Trigger(blocker, "mending") != null)
            {
                core.ShieldHp = core.ShieldMaxHp;
                return;
            }
            bool whole = core.ShieldHp > 0;
            blocker.DamageShield(amount);
            if (attacker == null || attacker.IsOut)
                return;
            if (core.Shield.Follows("forge") && BattleGrid.DistanceFeet(blocker, attacker) <= 5)
                Write($"Forge Fires: {attacker.Name} traci {DealDamage(blocker, attacker, Dice.Roll(Dice.DiceSize.D6, 2), "fire")} HP.");
            if (whole && core.ShieldHp <= 0 && core.Shield.Follows("exploding"))
                Explode(blocker, attacker);
        }

        // Uproszczenie: stożek odłamków obejmuje atakującego i stojących przy nim wrogów
        private void Explode(PlayerCombatant blocker, Combatant attacker)
        {
            ShieldItem shield = blocker.Core.Shield;
            Cast cast = new() { Caster = blocker, Spell = shield.Effect, Rank = 1, Actions = 1, Point = attacker.Position, Dc = shield.Values[0], InArea = true };
            List<string> texts = _order.Where(o => o.Side == attacker.Side && !o.IsOut && BattleGrid.DistanceFeet(o, attacker) <= 5 && BattleGrid.DistanceFeet(o, blocker) <= 15).ToList().Select(o => SpellSave(cast, o)).ToList();
            Write($"{shield.Name} wybucha: {string.Join("; ", texts)}.");
        }

        // Second Chance: Breath of Life z pancerza, gdy postać ma umrzeć
        private bool SecondChance(Combatant unit)
        {
            if (StoneDelaysDeath(unit) || Revivify(unit))
                return true;
            if (!unit.Health.IsDead || unit is not PlayerCombatant player || !player.Core.GearFollows("second-chance") || player.Core.UsedToday("second-chance") > 0)
                return false;
            player.Core.UseToday("second-chance");
            int healed = Dice.Roll(Dice.DiceSize.D8, 5);
            player.Health.Restore(healed, 0, player.Health.Wounded, player.Health.HeroPoints);
            Write($"{unit.Name}: pancerz oddaje życie, {healed} HP.");
            MakeRoom(unit);
            return true;
        }

        private void StartGearTurn(Combatant unit)
        {
            ReleaseShards(unit);
            // Latająca tarcza opada po minucie i leży do końca walki
            if (unit is PlayerCombatant { Core.ShieldFloating: true } player && unit.Effects.All(e => e.Name != FloatName))
            {
                player.Core.ShieldFloating = false;
                player.Core.ShieldStowed = true;
                unit.Memory.UsedThisFight.Add("shield-dropped");
                Write($"{unit.Name}: tarcza opada na ziemię.");
            }
        }

        private static void ResetGear(PlayerCombatant player)
        {
            CharacterCore core = player.Core;
            foreach (CarriedWeapon weapon in core.Inventory.Append(core.Handwraps).Where(w => w != null))
                weapon.ResetAfterFight();
            if (core.ShieldFloating || player.Memory.UsedThisFight.Contains("shield-dropped"))
                core.ShieldStowed = false;
            core.ShieldFloating = false;
            if (core.EquippedWeapon == null && player.Memory.Animated != null)
                core.EquippedWeapon = player.Memory.Animated;
            player.Memory.Animated = null;
        }

        // ---------- runa Animated ----------

        private void FightOnItsOwn(Combatant unit)
        {
            if (unit.Memory.Animated is not CarriedWeapon weapon || unit is not PlayerCombatant player || State != EncounterState.InProgress)
                return;
            int reach = 40 + AttackRules.MeleeReachFeet(weapon.Template);
            Combatant last = unit.Memory.LastStrike?.Target;
            Combatant foe = _order.Where(o => CanAttack(unit, o) && BattleGrid.DistanceFeet(unit, o) <= reach && Grid.HasLineOfSight(unit, o)).OrderByDescending(o => o == last).ThenBy(o => BattleGrid.DistanceFeet(unit, o)).FirstOrDefault();
            if (foe != null)
            {
                int bonus = ItemCatalog.FindRune("Animated").Value + weapon.PotencyRune;
                StrikeOption strike = new(weapon.Name, weapon.Template, weapon, null);
                Check.Result roll = Check.Roll(bonus, foe.ArmorClass + CircumstanceArmor(foe, 0) - (foe.IsOffGuard ? 2 : 0));
                bool critical = roll.Degree == DegreeOfSuccess.CriticalSuccess;
                string text = $"{weapon.Name} atakuje {foe.Name}: {roll.Natural} + {bonus} = {roll.Total} przeciw AC {roll.Dc}, {DegreeName(roll.Degree)}";
                if (roll.Degree >= DegreeOfSuccess.Success)
                {
                    List<DamagePart> parts = [new DamagePart(Damage.Roll(weapon.Template, 0, roll.Degree, weapon.StrikingRune), strike.DamageTypeOr(weapon.CurrentDamageType))];
                    parts.AddRange(RuneDamage(player, strike, foe).Select(p => p with { Amount = p.Amount * (critical ? 2 : 1) }));
                    StrikeResult result = new() { Target = foe, Strike = strike, Roll = roll };
                    text += $", obrażenia: {DealDamage(unit, foe, parts, critical, tags: weapon.DamageTags)}.{RunesAfterHit(unit, foe, strike, critical, result)}";
                }
                Write(text.TrimEnd('.') + ".");
            }
            if (Dice.Roll(Dice.DiceSize.D20, 1) < 6)
            {
                unit.Memory.Animated = null;
                unit.DisarmedWeapon = weapon.Template;
                unit.DisarmedCarriedWeapon = weapon;
                unit.DisarmedWeaponDropped = true;
                RemoveWhere(unit, e => e.Modifiers.Any(m => m.Kind == "animated"));
                Write($"{weapon.Name} opada na ziemię.");
            }
            AfterAttack();
        }

        // ---------- kształty broni ----------

        // Kopia broni z innymi cechami; runy i nazwę trzyma egzemplarz
        private static Equipment.Weapon Reshaped(Equipment.Weapon w, WeaponHandedness hands, List<WeaponTrait> traits, int? range) => new()
        {
            Name = w.Name, Text = w.Text, Category = w.Category, Group = w.Group, Kind = w.Kind, DamageDice = w.DamageDice, DamageType = w.DamageType, DiceNumber = w.DiceNumber,
            Handedness = hands, TraitList = traits, RangeIncrement = range, Special = w.Special, ItemLevel = w.ItemLevel, Bulk = w.Bulk, IsLight = w.IsLight
        };

        private static readonly Equipment.Weapon LongFork = LengthenFork(WeaponList.Named("Fighter's Fork"));

        private static Equipment.Weapon LengthenFork(Equipment.Weapon fork) => Reshaped(fork, WeaponHandedness.TwoHanded, [.. fork.TraitList.Where(t => t is not ThrownTrait), Trait.Reach], null);

        // Kształt, który da teraz aktywacja; null, gdy nie ma w co się zmienić
        private static Equipment.Weapon NextShape(PlayerCombatant player, CarriedWeapon weapon)
        {
            if (weapon.Follows("fluid"))
                return weapon.IsReshaped ? WeaponList.Named(weapon.Name) : LongFork;
            if (weapon.Follows("twining"))
                return weapon.IsReshaped ? WeaponList.Named(weapon.Name) : WeaponList.Named("Bo Staff");
            return weapon.IsReshaped ? null : WeaponList.All.FirstOrDefault(w => IsFavored(player, w));
        }

        // Po zmianie na broń dwuręczną druga ręka musi być wolna
        private static string ShapeRefusal(PlayerCombatant player, CarriedWeapon weapon, Equipment.Weapon shape)
        {
            if (shape == null)
                return "Ta broń nie ma teraz innego kształtu.";
            bool free = player.Core.OffHandWeapon == null && !(player.Core.HasShield && player.Core.ShieldInHand);
            return shape.HandsToCarry == 2 && weapon.Template.HandsToCarry == 1 && !free ? "Ten kształt wymaga obu rąk." : null;
        }

        // Propozycje dla Shifting: najlepsza kość na każdy typ obrażeń i każdą przydatną cechę, osobno dla jednej i dwóch rąk
        public static readonly IReadOnlyList<Equipment.Weapon> ShiftingShapes = PickShapes();

        private static List<Equipment.Weapon> PickShapes()
        {
            List<Equipment.Weapon> shapes = new();
            foreach (IGrouping<int, Equipment.Weapon> hands in WeaponList.All.Where(w => w.Kind == WeaponKind.Melee && w.IsCommon && w.Category is WeaponCategory.Simple or WeaponCategory.Martial && w.DiceNumber > 0 && w != WeaponList.Handwraps).GroupBy(w => w.HandsToCarry))
            {
                IEnumerable<Func<Equipment.Weapon, bool>> wants = Enum.GetValues<WeaponDamageType>().Select(t => (Func<Equipment.Weapon, bool>)(w => w.DamageType == t))
                    .Concat([w => w.HasTrait<ReachTrait>(), w => w.HasTrait<AgileTrait>(), w => w.HasTrait<FinesseTrait>(), w => w.HasTrait<TripTrait>(), w => w.HasTrait<DisarmTrait>(), w => w.Category == WeaponCategory.Simple]);
                foreach (Func<Equipment.Weapon, bool> want in wants)
                {
                    if (hands.Where(want).OrderByDescending(w => w.DamageDice).ThenBy(w => w.Name).FirstOrDefault() is Equipment.Weapon best && !shapes.Contains(best))
                        shapes.Add(best);
                }
            }
            return shapes;
        }

        // ---------- akcje ----------

        private static CarriedWeapon HeldWith(PlayerCombatant player, string rule) => new[] { player.Core.EquippedWeapon, player.Core.OffHandWeapon }.FirstOrDefault(w => w?.HasRune(rule) == true)
            ?? (rule == "animated" && player.HasModifier("animated") && player.Core.EquippedWeapon?.Template.Kind == WeaponKind.Melee ? player.Core.EquippedWeapon : null);

        private static CarriedWeapon HeldSpecial(PlayerCombatant player, ItemData item) => new[] { player.Core.EquippedWeapon, player.Core.OffHandWeapon }.FirstOrDefault(w => w?.Special == item);

        private static IEnumerable<CombatAction> GearActions()
        {
            IEnumerable<SpecialItem> items = WeaponList.Magic.Select(w => (SpecialItem)w.Special).Concat(ShopCatalog.Armors.Select(a => a.Special)).Concat(ShopCatalog.Shields.Where(s => s.IsSpecial)).Concat(ItemCatalog.File.Worn);
            foreach (SpecialItem item in items.Where(i => i != null))
            {
                foreach (ItemActivation power in item.Activations)
                    yield return PowerAction(item, power);
            }
            foreach (Consumable item in ItemCatalog.Consumables)
            {
                foreach (ItemActivation power in item.Activations)
                    yield return PowerAction(item, power);
            }
            foreach (Equipment.Weapon shape in ShiftingShapes)
                yield return ShiftAction(shape);
            foreach (string id in new[] { "spell:enlarge", "spell:shrink" })
                yield return ChangeSize(SpellList.Find(id));
            yield return TakeToTheSkies();
            yield return SetFree();
            yield return ChanneledRelease();
        }

        private static string LimitRefusal(ActionContext c, ItemData item, ItemActivation power)
        {
            string key = PowerKey(item, power);
            bool spent = power.Limit == "day" && c.Player.Core.UsedToday(key) > 0 || power.Limit == "fight" && c.Unit.Memory.UsedThisFight.Contains(key)
                || power.Limit == "round" && c.Unit.Memory.UsedThisTurn.Contains(key);
            return spent ? power.LimitText : null;
        }

        private static string PowerKey(ItemData item, ItemActivation power) => item is WornItem { IsWand: true } ? $"power:{item.Name}" : $"power:{item.Name}:{power.Name}";

        // Zaklęcie o zmiennej liczbie akcji działa tak, jak długo trwa aktywacja
        private static int CastingActions(Spell spell, ItemActivation power) => spell == null ? 0 : spell.MinActions < spell.MaxActions ? Math.Clamp(power.Cost, spell.MinActions, spell.MaxActions) : spell.Actions;

        private static bool CanActivate(Combatant unit, ItemData item, Spell spell) => unit is PlayerCombatant { Form: null } player && item switch
        {
            Consumable consumable => player.Core.CountOf(consumable) > 0,
            WornItem { IsWand: true } wand => player.Core.Worn.Contains(wand) && SpellItem.CanUse(player.Core, player.ClassStats, spell),
            _ => player.Core.ActiveGear.Contains(item)
        };

        private static CombatAction PowerAction(ItemData item, ItemActivation power)
        {
            Spell spell = power.Effect;
            int casting = CastingActions(spell, power);
            bool scripted = power.Script is not (null or "bravery");
            bool atPoint = !scripted && TargetsPoint(spell, power.Rank, casting);
            bool aimed = !scripted && !atPoint && NeedsTarget(spell, power.Rank, casting);
            bool heals = aimed && spell.Heals;
            ActionTarget target = scripted ? ScriptTarget(power.Script) : atPoint ? ActionTarget.Cell : heals ? ActionTarget.Patient : aimed ? ActionTarget.Enemy : ActionTarget.None;
            return new CombatAction
            {
                Name = $"{power.Name} ({item.Name})", Group = ActionGroup.Item, Cost = power.Cost, Target = target, Manipulate = power.Manipulate > 0, Concentrate = power.Manipulate == 0,
                Summary = $"{PowerSummary(power)} {power.LimitText}", Spell = scripted ? null : spell, SpellRank = power.Rank,
                Available = u => CanActivate(u, item, spell),
                Cells = atPoint ? c => c.Encounter.Grid.AllCells().Where(p => c.Encounter.SpellPointRefusal(spell, p, power.Rank, casting) == null) : null,
                Preview = atPoint ? (e, point) => e.SpellPointRefusal(spell, point, power.Rank, casting) == null ? e.SpellCells(spell, point, power.Rank, casting) : [] : null,
                Refusal = c => LimitRefusal(c, item, power) ?? (scripted ? ScriptRefusal(c, item, power) : c.Target != null && aimed ? c.Encounter.SpellTargetRefusal(spell, c.Target, power.Rank, casting) : null),
                Run = c =>
                {
                    string key = PowerKey(item, power);
                    if (power.Limit == "day")
                        c.Player.Core.UseToday(key);
                    else if (power.Limit == "fight")
                        c.Unit.Memory.UsedThisFight.Add(key);
                    else if (power.Limit == "round")
                        c.Unit.Memory.UsedThisTurn.Add(key);
                    if (item is Consumable consumable)
                        c.Player.Core.SpendItem(consumable);
                    return scripted ? c.Encounter.RunPower(c, item, power) : c.Encounter.Unleash(c, item, power);
                }
            };
        }

        private static ActionTarget ScriptTarget(string script) => script is "grip" or "song" or "bite" or "twine" or "net" ? ActionTarget.Enemy : ActionTarget.None;

        private static string PowerSummary(ItemActivation power) => (power.Script ?? power.After) switch
        {
            _ when GadgetSummary(power) is string gadget => gadget,
            "shape" => "Broń zmienia kształt.",
            "grip" => "Po trafieniu tą bronią: Grapple na tym samym celu, z tą samą karą za kolejne ataki.",
            "ethereal" => "Do końca tury strzały z tej kuszy nie zważają na zasłonę.",
            "song" => $"Strzał, który poza krytyczną porażką wybucha dźwiękiem w promieniu 20 stóp ({power.OwnEffect.Damage[0].Formula}, DC {power.Dc}).",
            "gem" => $"Klejnot daje broni runę {power.Option} do końca walki i rani cię za 1d6.",
            "sip" => "Leczy HP równe poziomowi miecza, a trafione krytycznie niegodziwe istoty przez minutę płoną i zwalniają.",
            "dim" => "Kończy olśnienie.",
            "bravery" => "Sojusznicy do 100 stóp: strach słabnie o 1 i +2 do rzutów przeciw strachowi przez minutę.",
            "roar" => "Demoralize przeciw każdemu wrogowi do 30 stóp; po krytycznym sukcesie cel też ucieka.",
            "float" => "Tarcza sama cię osłania przez minutę, a ręka jest wolna. Nie da się nią blokować.",
            "bite" => "Przy podniesionej tarczy: Strike lwią paszczą, która zostaje do końca walki jako dodatkowy atak.",
            "waterwalk" => "Przez 10 minut chodzisz po wodzie.",
            _ => $"{power.Effect.Name}, ranga {power.Rank}{(power.Dc > 0 ? $", DC {power.Dc}" : "")}."
        };

        private ActionResult Unleash(ActionContext c, ItemData item, ItemActivation power)
        {
            Spell spell = power.Effect;
            int casting = CastingActions(spell, power);
            int attack = power.Attack;
            if (power.UsesWeaponAttack > 0 && HeldSpecial(c.Player, item) is CarriedWeapon weapon)
                attack = c.Unit.AttackBonus(c.Unit.Strikes.First(s => s.Carried == weapon), false);
            bool caster = Spellcasting.IsCaster(c.Player.ClassStats);
            Cast cast = new()
            {
                Caster = c.Unit, Spell = spell, Rank = power.Rank, Actions = casting, Point = c.Target?.CellNearest(c.Unit.Position) ?? (TargetsPoint(spell, power.Rank, casting) ? c.Point : c.Unit.Position), Zone = spell.Zone,
                Attack = Math.Max(attack, caster && power.UsesWeaponAttack == 0 ? c.Player.SpellAttack : 0), Dc = power.Dc > 0 ? power.Dc : caster ? c.Player.SpellDc : 10 + c.Unit.Level,
                Choice = (spell.BattleForm > 0 ? Spellcasting.ChoicesFor(c.Player.Core, c.Player.ClassStats, spell, power.Rank) : spell.Choices).FirstOrDefault()?.Value
            };
            string text = power.After == "fumes" ? ReleaseFumes(cast, (Consumable)item) : Resolve(cast, c.Target) + AfterPower(cast, c.Target, power);
            if (power.Script == "bravery")
            {
                foreach (Combatant ally in _order.Where(o => o.Side == c.Unit.Side && !o.IsOut && BattleGrid.DistanceFeet(o, c.Unit) <= 100 && o.LingeringValue(Condition.Frightened) > 0))
                    ally.SetLingering(Condition.Frightened, ally.LingeringValue(Condition.Frightened) - 1);
            }
            if (spell.IsHostile)
                ActsHostile(c.Unit);
            return Done($"{item.Name}: {text}");
        }

        private static string ScriptRefusal(ActionContext c, ItemData item, ItemActivation power)
        {
            PlayerCombatant player = c.Player;
            CarriedWeapon weapon = item is WeaponData ? HeldSpecial(player, item) : null;
            StrikeOption strike = weapon == null ? null : c.Unit.Strikes.FirstOrDefault(s => s.Carried == weapon);
            switch (power.Script)
            {
                case "shape":
                    return ShapeRefusal(player, weapon, NextShape(player, weapon));
                case "grip":
                    StrikeResult last = c.Unit.Memory.LastStrike;
                    if (c.Unit.Memory.LastAction != "Strike" || last is not { Hit: true } || last.Strike.Carried != weapon)
                        return "Najpierw traf kogoś tą bronią.";
                    return c.Target == null ? null : c.Target != last.Target ? "Celem musi być trafiony wróg." : c.Encounter.FreeManeuverRefusal(ManeuverType.Grapple, c.Target, true);
                case "song":
                    return strike == null ? "Tej broni nie da się teraz użyć." : c.Target == null ? null : c.Encounter.StrikeRefusal(c.Unit, c.Target, strike);
                case "gem":
                    return weapon.ActiveGem == power.Option ? "Ten klejnot już działa." : null;
                case "dim":
                    return c.Unit.Has(Condition.Dazzled) ? null : "Nic cię nie olśniewa.";
                case "roar":
                    return c.Encounter.Frightenable(c.Unit).Any() ? null : "Nie ma kogo zastraszyć.";
                case "float":
                    return player.Core.ShieldFloating ? "Tarcza już lata." : player.HasShield ? null : "Tarcza musi być sprawna i w ręku.";
                case "bite":
                    return !c.Unit.ShieldRaised || !player.HasShield ? "Najpierw podnieś tarczę." : c.Target == null ? null : c.Encounter.StrikeRefusal(c.Unit, c.Target, Bite, true);
                default:
                    return GadgetRefusal(c, item, power);
            }
        }

        private static readonly StrikeOption Bite = new(LionJaws.Name, LionJaws, null, null, Wraps: BossRunes);

        private ActionResult RunPower(ActionContext c, ItemData item, ItemActivation power)
        {
            PlayerCombatant player = c.Player;
            CarriedWeapon weapon = item is WeaponData ? HeldSpecial(player, item) : null;
            switch (power.Script)
            {
                case "shape":
                    weapon.Reshape(NextShape(player, weapon));
                    return Done($"{c.Unit.Name}: {weapon.Name} zmienia kształt{(weapon.Template.Name == weapon.Name ? "" : $" na {weapon.Template.Name}")}.");
                case "grip":
                    c.Unit.Actions.ForgetAttack();
                    ActionResult grapple = Grapple(c.Target, true);
                    RegisterAttack(c.Unit);
                    return grapple;
                case "ethereal":
                    return Gain(c.Unit, power.Name, EtherealKind, 1, "patrzy przez soczewki");
                case "song":
                    ActionContext shot = new() { Encounter = this, Unit = c.Unit, Target = c.Target, Point = c.Point, Strike = c.Unit.Strikes.First(s => s.Carried == weapon) };
                    return StrikeAction(shot, StrikeSpec.Plain, result => result.Roll == null || result.Degree == DegreeOfSuccess.CriticalFailure ? "" : SongBlast(c, power));
                case "gem":
                    weapon.ActiveGem = power.Option;
                    int burned = DealDamage(null, c.Unit, Dice.Roll(Dice.DiceSize.D6, 1), ItemCatalog.FindRune(power.Option).Damage[1]);
                    return Done($"{c.Unit.Name} przekręca klejnot: {power.Option}, {burned} obrażeń.");
                case "sip":
                    int healed = HealUnit(c.Unit, item.ItemLevel, false);
                    ActiveEffect grace = Timed(power.Name, c.Unit, EffectEnd.SourceTurnStart, 10);
                    grace.Modifiers.Add(new EffectModifier("chalice", [], 1, "untyped"));
                    c.Unit.AddEffect(grace);
                    return Done($"{c.Unit.Name} pije z kielicha i odzyskuje {healed} HP.");
                case "dim":
                    c.Unit.ClearCondition(Condition.Dazzled);
                    return Done($"{c.Unit.Name} znów widzi wyraźnie.");
                case "roar":
                    return PrideRoar(c.Unit);
                case "float":
                    AddModifier(c.Unit, c.Unit, FloatName, EffectEnd.SourceTurnStart, 10, "ac", player.ShieldAcBonus, "circumstance");
                    c.Unit.ShieldRaised = false;
                    player.Core.ShieldFloating = true;
                    return Done($"Tarcza unosi się obok {c.Unit.Name}.");
                case "bite":
                    c.Unit.Memory.UsedThisFight.Add(BiteKey);
                    return StrikeAction(new ActionContext { Encounter = this, Unit = c.Unit, Target = c.Target, Point = c.Point, Strike = Bite }, StrikeSpec.Plain);
                case "waterwalk":
                    return Gain(c.Unit, power.Name, WaterWalkKind, 100, "może chodzić po wodzie");
                default:
                    return RunGadget(c, item, power);
            }
        }

        private string SongBlast(ActionContext c, ItemActivation power)
        {
            Cast cast = new() { Caster = c.Unit, Spell = power.OwnEffect, Rank = 1, Actions = 2, Point = c.Target.CellNearest(c.Unit.Position), Dc = power.Dc, InArea = true };
            return $" Pieśń łuku: {string.Join("; ", SpellTargets(cast, null).Select(o => SpellSave(cast, o)).ToList())}.";
        }

        private ActionResult PrideRoar(Combatant unit)
        {
            List<string> texts = new();
            foreach (Combatant foe in Frightenable(unit))
            {
                int before = foe.LingeringValue(Condition.Frightened);
                texts.Add(DemoralizeRoll(unit, foe, 0));
                // Strach 2 daje tylko krytyczny sukces
                if (foe.LingeringValue(Condition.Frightened) >= 2 && before < 2)
                    Afflict(foe, unit, "Roar of the Pride", Condition.Fleeing, 1, EffectEnd.SourceTurnStart, 1);
            }
            return Done(string.Join(" ", texts));
        }

        // ---------- akcje z run ----------

        private static CombatAction ShiftAction(Equipment.Weapon shape) => new()
        {
            Name = $"Shift Weapon: {shape.Name}", Group = ActionGroup.Item, Manipulate = true, Summary = $"Runa Shifting: broń zmienia się w {shape.Name}; runy i materiał zostają.",
            Available = u => u is PlayerCombatant { Form: null } player && HeldWith(player, "shifting") is CarriedWeapon weapon && weapon.Template != shape && weapon.Template.HandsToCarry == shape.HandsToCarry,
            Run = c =>
            {
                CarriedWeapon weapon = HeldWith(c.Player, "shifting");
                string before = weapon.Template.Name;
                weapon.Reshape(shape);
                return c.Encounter.Done($"{c.Unit.Name}: {before} zmienia się w {shape.Name}.");
            }
        };

        private static Rune ArmorRune(Combatant unit, string rule) => unit is PlayerCombatant { Form: null } player ? player.Core.ArmorProperties.FirstOrDefault(r => r.Rule == rule) : null;

        private static CombatAction ChangeSize(Spell spell) => new()
        {
            Name = $"Change Size: {spell.Name}", Group = ActionGroup.Item, Concentrate = true, Summary = $"Runa Size-Changing: {spell.Name} na siebie. Raz dziennie.",
            Available = u => ArmorRune(u, "size") != null && spell.WorksInCombat, Refusal = c => c.Player.Core.UsedToday("rune:size") > 0 ? "Raz dziennie." : null,
            Run = c =>
            {
                c.Player.Core.UseToday("rune:size");
                Cast cast = new() { Caster = c.Unit, Spell = spell, Rank = Math.Max(spell.DataRank, 1), Actions = spell.Actions, Point = c.Unit.Position, Dc = 0 };
                return c.Encounter.Done(c.Encounter.Resolve(cast, c.Unit));
            }
        };

        private static CombatAction TakeToTheSkies() => new()
        {
            Name = "Take to the Skies", Group = ActionGroup.Item, Cost = 2, Manipulate = true, Summary = "Runa Winged: skrzydła dają lot z szybkością do 25 stóp. Zwykła raz na walkę.",
            Available = u => ArmorRune(u, "winged") != null,
            Refusal = c => c.Unit.Effects.Any(e => e.Name == "Take to the Skies") ? "Skrzydła są już rozpostarte." : ArmorRune(c.Unit, "winged").Value > 0 && c.Unit.Memory.UsedThisFight.Contains("winged") ? "Raz na walkę." : null,
            Run = c =>
            {
                c.Unit.Memory.UsedThisFight.Add("winged");
                ActiveEffect wings = Timed("Take to the Skies", c.Unit, EffectEnd.Never);
                wings.Modifiers.Add(new EffectModifier("fly", [], Math.Min(25, c.Unit.SpeedFeet), "untyped"));
                c.Unit.AddEffect(wings);
                return c.Encounter.Done($"{c.Unit.Name} rozpościera skrzydła.");
            }
        };

        private static CombatAction SetFree() => new()
        {
            Name = "Set Free", Group = ActionGroup.Item, Cost = 2, Manipulate = true, Summary = "Runa Animated: broń walczy sama na końcu każdej twojej tury, aż nie zda testu DC 6. Raz na walkę.",
            Available = u => u is PlayerCombatant { Form: null } player && player.Core.EquippedWeapon != null && HeldWith(player, "animated") == player.Core.EquippedWeapon,
            Refusal = c => c.Unit.Memory.UsedThisFight.Contains("animated") ? "Raz na walkę." : null,
            Run = c =>
            {
                c.Unit.Memory.UsedThisFight.Add("animated");
                c.Unit.Memory.Animated = c.Player.Core.EquippedWeapon;
                c.Player.Core.EquippedWeapon = null;
                return c.Encounter.Done($"{c.Unit.Name} puszcza {c.Unit.Memory.Animated.Name}, a broń unosi się w powietrzu.");
            }
        };

        private static StrikeOption ReservoirStrike(ActionContext c) => c.Unit.Strikes.FirstOrDefault(s => s.Carried?.HasRune("reservoir") == true && s.Carried.StoredSpell != null);

        // Trafienie wyzwala zapisane zaklęcie w cel; wynik ataku bronią jest też wynikiem ataku zaklęciem
        private static CombatAction ChanneledRelease() => new()
        {
            Name = "Channeled Release", Group = ActionGroup.Item, Cost = 2, Concentrate = true, Target = ActionTarget.Enemy, Summary = "Runa Spell Reservoir: Strike, który przy trafieniu uwalnia w cel zaklęcie zapisane w broni (DC 30).",
            Available = u => u is PlayerCombatant { Form: null } player && HeldWith(player, "reservoir")?.StoredSpell != null,
            Refusal = c => c.Unit.IsRestrained ? "Skrępowana jednostka może tylko próbować się wyrwać." : ReservoirStrike(c) is not StrikeOption strike ? "Tej broni nie da się teraz użyć." : c.Target == null ? null : c.Encounter.StrikeRefusal(c.Unit, c.Target, strike),
            Run = c =>
            {
                StrikeOption strike = ReservoirStrike(c);
                SpellItem stored = SpellItem.Parse(strike.Carried.StoredSpell);
                strike.Carried.StoredSpell = null;
                ActionContext armed = new() { Encounter = c.Encounter, Unit = c.Unit, Target = c.Target, Point = c.Point, Strike = strike };
                return c.Encounter.StrikeAction(armed, StrikeSpec.Plain, result =>
                {
                    if (!result.Hit || c.Target.IsOut)
                        return " Zaklęcie przepada.";
                    Cast cast = new()
                    {
                        Caster = c.Unit, Spell = stored.Spell, Rank = stored.Rank, Actions = stored.Spell.MinActions, Point = c.Target.Position, Attack = result.Roll.Total - result.Roll.Natural,
                        Dc = strike.Carried.PropertyRunes.First(r => r.Rule == "reservoir").Value, Struck = result.Roll, Choice = stored.Spell.Choices.FirstOrDefault()?.Value
                    };
                    return $" {c.Encounter.Resolve(cast, c.Target)}";
                });
            }
        };
    }
}
