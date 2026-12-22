using System.Collections.Generic;
using System.Linq;
using Tracefinder.Character;
using Tracefinder.Combat;
using Tracefinder.Gameplay;
using Tracefinder.Items;
using Tracefinder.World;
using Xunit;

namespace Tracefinder.Tests
{
    // Manewry i powalenie. Ziarna są dobrane tak, żeby trzeci rzut d20 po inicjatywie
    // dawał konkretny stopień sukcesu (patrz komentarze przy teoriach).
    public class ManeuverTests
    {
        private static readonly Equipment.Weapon Fist = new()
        {
            Name = "Pięść",
            Category = WeaponCategory.Unarmed,
            Group = WeaponGroup.Brawling,
            Kind = WeaponKind.Melee,
            DamageDice = Dice.DiceSize.D4,
            DamageType = WeaponDamageType.Bludgeoning,
            DiceNumber = 1,
            Handedness = WeaponHandedness.OneHanded
        };

        private static readonly Equipment.Weapon Claw = new()
        {
            Name = "Pazur",
            Category = WeaponCategory.Unarmed,
            Group = WeaponGroup.Brawling,
            Kind = WeaponKind.Melee,
            DamageDice = Dice.DiceSize.D4,
            DamageType = WeaponDamageType.Slashing,
            DiceNumber = 1,
            Handedness = WeaponHandedness.OneHanded,
            TraitList = [Trait.Agile]
        };

        // Wojownik ma Athletics +7 na poziomie 1 (wytrenowanie + Siła 18).
        private static PlayerCombatant FighterHero(GridPos pos, Equipment.Weapon weapon = null)
        {
            CarriedWeapon carried = new(weapon ?? WeaponList.Longsword);
            CharacterCore core = new()
            {
                Name = "Bors", Strength = 18, Dexterity = 14, Constitution = 16, Wisdom = 12,
                SelectedKeyAbility = AbilityScore.Strength, EquippedWeapon = carried
            };
            core.Inventory.Add(carried);
            core.InitializeHealth(ClassList.Fighter);
            return new PlayerCombatant(core, ClassList.Fighter, pos);
        }

        // Czarodziej nie ma Reactive Strike, więc nie przeszkadza w testach podnoszenia broni.
        private static PlayerCombatant ManeuverHero(GridPos pos, Equipment.Weapon weapon = null, Armor armor = null, bool shield = false)
        {
            CarriedWeapon carried = new(weapon ?? WeaponList.Longsword);
            CharacterCore core = new()
            {
                Name = "Amber", Strength = 18, Dexterity = 14, Constitution = 16, Wisdom = 12,
                SelectedKeyAbility = AbilityScore.Strength, EquippedWeapon = carried,
                EquippedArmor = armor, HasShield = shield
            };
            core.ExtraTrainedSkills.Add(SkillName.Athletics);
            core.Inventory.Add(carried);
            core.InitializeHealth(ClassList.Wizard);
            return new PlayerCombatant(core, ClassList.Wizard, pos);
        }

        private static PlayerCombatant Wizard(GridPos pos)
        {
            CharacterCore core = new()
            {
                Name = "Iris", Strength = 10, Dexterity = 14, Constitution = 14, Intelligence = 18,
                Wisdom = 12, Charisma = 10, Level = 1, ClassID = ClassList.Wizard.Name,
                SelectedKeyAbility = AbilityScore.Intelligence
            };
            core.InitializeHealth(ClassList.Wizard);
            return new PlayerCombatant(core, ClassList.Wizard, pos);
        }

        private static MonsterCombatant Dummy(
            int x, int y, int reflex = 0, int fortitude = 0, int hp = 1000,
            params MonsterStrike[] strikes)
        {
            if (strikes == null || strikes.Length == 0)
                strikes = [new MonsterStrike("Pięść", 0, Fist, 0)];

            Statblock statblock = new()
            {
                Name = "Kukła", Level = 0, MaxHp = hp, ArmorClass = 10, Perception = -50,
                Fortitude = fortitude, Reflex = reflex, Will = 0, Strikes = strikes
            };
            return new MonsterCombatant(statblock, new GridPos(x, y));
        }

        private static MonsterCombatant ArmedDummy(int x, int y)
        {
            return Dummy(x, y, strikes:
            [
                new MonsterStrike("Miecz", 0, WeaponList.Longsword, 0),
                new MonsterStrike("Pazur", 0, Claw, 0)
            ]);
        }

        private static MonsterCombatant TwoWeaponDummy(int x, int y)
        {
            return Dummy(x, y, strikes:
            [
                new MonsterStrike("Miecz", 0, WeaponList.Longsword, 0),
                new MonsterStrike("Sztylet", 0, WeaponList.Dagger, 0)
            ]);
        }

        private static MonsterCombatant AttackerDummy(int x, int y, int attackBonus, bool reactive = false)
        {
            Statblock statblock = new()
            {
                Name = "Napastnik", Level = 1, MaxHp = 1000, ArmorClass = 10, Perception = 0,
                Fortitude = 0, Reflex = 0, Will = 0, HasReactiveStrike = reactive,
                Strikes = [new MonsterStrike("Miecz", attackBonus, WeaponList.Longsword, 0)]
            };
            return new MonsterCombatant(statblock, new GridPos(x, y));
        }

        private static Equipment.Weapon TwoHandedWeapon(bool tripTrait)
        {
            List<WeaponTrait> traits = new();
            if (tripTrait)
                traits.Add(Trait.Trip);

            return new Equipment.Weapon
            {
                Name = "Wielki topór", Category = WeaponCategory.Martial, Group = WeaponGroup.Axe,
                Kind = WeaponKind.Melee, DamageDice = Dice.DiceSize.D12,
                DamageType = WeaponDamageType.Slashing, DiceNumber = 1,
                Handedness = WeaponHandedness.TwoHanded, TraitList = traits
            };
        }

        private static BattleGrid Open(int w = 8, int h = 8) => new(w, h);

        private static Encounter Started(BattleGrid grid, Combatant current, params Combatant[] others)
        {
            List<Combatant> all = new() { current };
            all.AddRange(others);
            Encounter e = new(grid, all);
            e.Start();
            int guard = 0;
            while (e.Current != current && guard++ < 50)
                e.EndTurn();
            Assert.Same(current, e.Current);
            return e;
        }

        // Trzeci rzut d20 przy dwóch jednostkach: 37 daje 13 (krytyczny sukces przy +7 i DC 10),
        // 1 daje 10 (sukces), 9 daje 2 (porażka), 19 daje 1 (krytyczna porażka).
        [Theory]
        [InlineData(37, true, true)]
        [InlineData(1, true, false)]
        [InlineData(9, false, false)]
        [InlineData(19, false, false)]
        public void TripAppliesAllFourDegrees(int seed, bool targetProne, bool damaged)
        {
            Dice.SetSeed(seed);
            PlayerCombatant hero = ManeuverHero(new GridPos(0, 0));
            MonsterCombatant target = Dummy(1, 0);
            Encounter e = Started(new BattleGrid(3, 1), hero, target);
            int before = target.Health.CurrentHp;

            ActionResult result = e.Trip(target);

            Assert.True(result.Success);
            Assert.Equal(targetProne, target.IsProne);
            Assert.Equal(damaged ? 1 : 0, target.Health.CurrentHp < before ? 1 : 0);
            if (damaged)
                Assert.InRange(before - target.Health.CurrentHp, 1, 6);
            else
                Assert.Equal(before, target.Health.CurrentHp);

            Assert.Equal(seed == 19, hero.IsProne);
            Assert.Equal(1, hero.Actions.AttacksThisTurn);
            Assert.Equal(2, hero.Actions.MainActions);
        }

        [Theory]
        [InlineData(37, 10)]
        [InlineData(1, 5)]
        [InlineData(9, 0)]
        [InlineData(19, 0)]
        public void ShovePushesByDegree(int seed, int expectedFeet)
        {
            Dice.SetSeed(seed);
            PlayerCombatant hero = ManeuverHero(new GridPos(0, 0));
            MonsterCombatant target = Dummy(1, 0);
            Encounter e = Started(new BattleGrid(6, 1), hero, target);

            ActionResult result = e.Shove(target);

            Assert.True(result.Success);
            Assert.Equal(1 + expectedFeet / BattleGrid.FeetPerSquare, target.Position.X);
            Assert.Equal(seed == 19, hero.IsProne);
            Assert.Equal(1, hero.Actions.AttacksThisTurn);
        }

        [Theory]
        [InlineData(37, true, true)]
        [InlineData(1, false, true)]
        [InlineData(9, false, false)]
        [InlineData(19, false, false)]
        public void DisarmAppliesAllFourDegrees(int seed, bool dropped, bool affected)
        {
            Dice.SetSeed(seed);
            PlayerCombatant hero = ManeuverHero(new GridPos(0, 0));
            MonsterCombatant target = ArmedDummy(1, 0);
            Encounter e = Started(new BattleGrid(3, 1), hero, target);

            ActionResult result = e.Disarm(target);

            Assert.True(result.Success);
            Assert.Equal(dropped, target.DisarmedWeaponDropped);

            if (dropped)
            {
                Assert.Equal(WeaponList.Longsword, target.DisarmedWeapon);
                Assert.DoesNotContain(target.Strikes, s => s.Weapon == WeaponList.Longsword);
                Assert.Single(target.Strikes);
            }
            else if (affected)
            {
                Assert.Equal(WeaponList.Longsword, target.DisarmedWeapon);
                StrikeOption sword = target.Strikes.First(s => s.Weapon == WeaponList.Longsword);
                Assert.Equal(-2, target.AttackBonus(sword, false));
            }
            else
            {
                Assert.Null(target.DisarmedWeapon);
                Assert.Equal(seed == 19, hero.OffGuardUntilNextTurn);
            }

            Assert.Equal(1, hero.Actions.AttacksThisTurn);
        }

        [Fact]
        public void SubsequentDisarmGetsBonusAndMultipleAttackPenalty()
        {
            Dice.SetSeed(1);
            PlayerCombatant hero = ManeuverHero(new GridPos(0, 0));
            MonsterCombatant target = ArmedDummy(1, 0);
            Encounter e = Started(new BattleGrid(3, 1), hero, target);

            Assert.True(e.Disarm(target).Success);
            // 7 z Atletyki + 2 za wcześniejszy Disarm - 5 MAP bez broni z cechą
            Assert.Contains("+ 4 =", e.Disarm(target).Message);
        }

        [Fact]
        public void ManeuverIgnoresArmorCheckPenalty()
        {
            Dice.SetSeed(1);
            Armor scale = new(
                "Scale Mail", ArmorCategory.Medium, 3, 2, 40, 0,
                CheckPenalty: -3, StrengthRequired: 5);
            PlayerCombatant hero = ManeuverHero(new GridPos(0, 0), armor: scale);
            MonsterCombatant target = Dummy(1, 0);
            Encounter e = Started(new BattleGrid(3, 1), hero, target);

            // Zwykły test Atletyki miałby +4, ale manewr ma cechę attack i pomija karę pancerza.
            Assert.Contains("+ 7 =", e.Trip(target).Message);
        }

        [Fact]
        public void TraitWeaponAddsPotencyAndUsesAgileMultipleAttackPenalty()
        {
            Dice.SetSeed(1);
            Equipment.Weapon rapier = new()
            {
                Name = "Rapier", Category = WeaponCategory.Martial, Group = WeaponGroup.Sword,
                Kind = WeaponKind.Melee, DamageDice = Dice.DiceSize.D6,
                DamageType = WeaponDamageType.Piercing, DiceNumber = 1,
                Handedness = WeaponHandedness.OneHanded,
                TraitList = [Trait.Trip, Trait.Agile]
            };
            PlayerCombatant hero = ManeuverHero(new GridPos(0, 0), rapier);
            hero.Core.EquippedWeapon.PotencyRune = 2;
            MonsterCombatant target = Dummy(1, 0);
            Encounter e = Started(new BattleGrid(3, 1), hero, target);

            Assert.Contains("+ 9 =", e.Trip(target).Message);
            // 7 + 2 - 4, bo broń ma cechę agile
            Assert.Contains("+ 5 =", e.Trip(target).Message);
        }

        [Fact]
        public void ProneBlocksStrideAndStep()
        {
            Dice.SetSeed(1);
            PlayerCombatant hero = FighterHero(new GridPos(0, 0));
            hero.IsProne = true;
            Encounter e = Started(new BattleGrid(4, 4), hero, Dummy(3, 3));

            Assert.Empty(e.StrideTargets());
            Assert.Empty(e.StepTargets());
            Assert.False(e.Stride(new GridPos(1, 0)).Success);
            Assert.False(e.Step(new GridPos(0, 1)).Success);
            Assert.Equal(new GridPos(0, 0), hero.Position);
        }

        [Fact]
        public void StandTriggersReactiveStrikeEvenFromProneEnemy()
        {
            Dice.SetSeed(1);
            PlayerCombatant hero = FighterHero(new GridPos(0, 0));
            hero.IsProne = true;
            MonsterCombatant foe = AttackerDummy(1, 0, 7, reactive: true);
            foe.IsProne = true;
            Encounter e = Started(new BattleGrid(3, 1), hero, foe);

            ActionResult result = e.Stand();

            Assert.True(result.Success);
            Assert.False(hero.IsProne);
            Assert.Equal(0, foe.Actions.Reaction);
            Assert.Contains(e.Log, line => line.Contains("Reactive Strike!"));
            // Prone atakującego obniża też Reactive Strike: 7 - 2 = 5.
            string reaction = e.Log.Last(line => line.Contains("Reactive Strike!"));
            Assert.Contains("+ 5 =", reaction);
        }

        [Fact]
        public void ProneAttackerTakesMinusTwoOnStrike()
        {
            Dice.SetSeed(1);
            PlayerCombatant hero = FighterHero(new GridPos(0, 0));
            hero.IsProne = true;
            MonsterCombatant target = Dummy(1, 0);
            Encounter e = Started(new BattleGrid(3, 1), hero, target);

            // Wojownik z Longswordem ma +9, a prone obniża do +7.
            Assert.Contains("+ 7 =", e.Strike(target, hero.Strikes[0]).Message);
        }

        [Fact]
        public void ProneTargetIsOffGuardAgainstRangedStrike()
        {
            Dice.SetSeed(1);
            PlayerCombatant archer = FighterHero(new GridPos(0, 0), WeaponList.Shortbow);
            MonsterCombatant target = Dummy(2, 0);
            target.IsProne = true;
            Encounter e = Started(new BattleGrid(4, 1), archer, target);

            Assert.True(e.IsOffGuardAgainst(archer, target, archer.Strikes[0], false));
            string message = e.Strike(target, archer.Strikes[0]).Message;
            Assert.Contains("Cel jest off-guard.", message);
            // AC 10 - 2, bez zasłony
            Assert.Contains("przeciw AC 8", message);
        }

        [Fact]
        public void ProneTargetAndProneCasterAffectSpellAttack()
        {
            Dice.SetSeed(1);
            PlayerCombatant caster = Wizard(new GridPos(0, 0));
            caster.IsProne = true;
            MonsterCombatant target = Dummy(2, 0);
            target.IsProne = true;
            Encounter e = Started(new BattleGrid(4, 1), caster, target);

            Assert.True(e.CastSpell(SpellList.TelekineticProjectile, target).Success);

            string message = e.Log.Last(line => line.Contains("Telekinetic Projectile"));
            Assert.Contains("off-guard", message);
            Assert.Contains("przeciw AC 8", message);
            // Atak zaklęciem +7, prone obniża do +5.
            Assert.Contains("+ 5 =", message);
        }

        [Fact]
        public void ProneOffGuardDoesNotStackWithFlanking()
        {
            Dice.SetSeed(37);
            PlayerCombatant hero = FighterHero(new GridPos(0, 0));
            MonsterCombatant target = Dummy(0, 1);
            target.IsProne = true;
            PlayerCombatant ally = FighterHero(new GridPos(0, 2));
            Encounter e = Started(new BattleGrid(1, 3), hero, target, ally);

            Assert.True(e.IsFlanked(hero, target));
            Assert.Contains("przeciw AC 8", e.Strike(target, hero.Strikes[0]).Message);
        }

        [Fact]
        public void DisarmCriticalFailureMakesAttackerOffGuardUntilNextTurn()
        {
            Dice.SetSeed(19);
            PlayerCombatant hero = ManeuverHero(new GridPos(0, 0));
            MonsterCombatant target = ArmedDummy(1, 0);
            Encounter e = Started(new BattleGrid(3, 1), hero, target);

            Assert.True(e.Disarm(target).Success);
            Assert.True(hero.OffGuardUntilNextTurn);
            Assert.True(e.IsOffGuardAgainst(target, hero, target.Strikes[0], false));

            e.EndTurn();
            e.EndTurn();

            Assert.Same(hero, e.Current);
            Assert.False(hero.OffGuardUntilNextTurn);
            Assert.False(e.IsOffGuardAgainst(target, hero, target.Strikes[0], false));
        }

        [Fact]
        public void ShovePushStopsAtWallUnitAndWater()
        {
            PlayerCombatant hero = FighterHero(new GridPos(0, 0));
            MonsterCombatant target = Dummy(1, 0);
            Encounter wall = Started(BattleGrid.Parse("...#.", "....."), hero, target);

            Assert.Equal(5, wall.PushAway(hero, target, 10));
            Assert.Equal(new GridPos(2, 0), target.Position);

            PlayerCombatant hero2 = FighterHero(new GridPos(0, 0));
            MonsterCombatant target2 = Dummy(1, 0);
            Encounter unit = Started(Open(6, 1), hero2, target2, Dummy(3, 0));
            Assert.Equal(5, unit.PushAway(hero2, target2, 10));
            Assert.Equal(new GridPos(2, 0), target2.Position);

            PlayerCombatant hero3 = FighterHero(new GridPos(0, 0));
            MonsterCombatant target3 = Dummy(1, 0);
            Encounter water = Started(BattleGrid.Parse("..~..."), hero3, target3);
            Assert.Equal(0, water.PushAway(hero3, target3, 10));
            Assert.Equal(new GridPos(1, 0), target3.Position);
        }

        [Fact]
        public void ShoveDoesNotTriggerReactiveStrike()
        {
            Dice.SetSeed(37);
            PlayerCombatant shover = ManeuverHero(new GridPos(0, 0));
            MonsterCombatant target = Dummy(1, 0);
            PlayerCombatant reactiveAlly = FighterHero(new GridPos(2, 1));
            Encounter e = Started(new BattleGrid(4, 2), shover, target, reactiveAlly);

            ActionResult result = e.Shove(target);

            Assert.True(result.Success);
            Assert.Equal(new GridPos(2, 0), target.Position);
            Assert.Equal(1, reactiveAlly.Actions.Reaction);
            Assert.DoesNotContain(e.Log, line => line.Contains("Reactive Strike"));
        }

        [Fact]
        public void ShoveStopsAtGridEdge()
        {
            Dice.SetSeed(37);
            PlayerCombatant hero = ManeuverHero(new GridPos(0, 0));
            MonsterCombatant target = Dummy(1, 0);
            Encounter e = Started(new BattleGrid(3, 1), hero, target);

            ActionResult result = e.Shove(target);

            Assert.True(result.Success);
            Assert.Equal(new GridPos(2, 0), target.Position);
            Assert.Contains("Odepchnięcie: 5 stóp", result.Message);
        }

        [Fact]
        public void ManeuverRequiresFreeHandUnlessWeaponHasTrait()
        {
            MonsterCombatant target = Dummy(1, 0);
            PlayerCombatant twoHanded = ManeuverHero(new GridPos(0, 0), TwoHandedWeapon(false));
            Encounter blocked = Started(new BattleGrid(3, 1), twoHanded, target);
            Assert.NotNull(blocked.ManeuverRefusal(ManeuverType.Trip, target));
            Assert.False(blocked.Trip(target).Success);
            Assert.Equal(3, twoHanded.Actions.MainActions);

            MonsterCombatant target2 = Dummy(1, 0);
            PlayerCombatant shielded = ManeuverHero(new GridPos(0, 0), WeaponList.Longsword, shield: true);
            Encounter withShield = Started(new BattleGrid(3, 1), shielded, target2);
            Assert.NotNull(withShield.ManeuverRefusal(ManeuverType.Trip, target2));

            MonsterCombatant target3 = Dummy(1, 0);
            PlayerCombatant free = ManeuverHero(new GridPos(0, 0));
            Encounter withFreeHand = Started(new BattleGrid(3, 1), free, target3);
            Assert.Null(withFreeHand.ManeuverRefusal(ManeuverType.Trip, target3));

            MonsterCombatant target4 = Dummy(1, 0);
            PlayerCombatant trait = ManeuverHero(new GridPos(0, 0), TwoHandedWeapon(true));
            Encounter withTrait = Started(new BattleGrid(3, 1), trait, target4);
            Assert.Null(withTrait.ManeuverRefusal(ManeuverType.Trip, target4));
        }

        [Fact]
        public void ManeuverRefusalRejectsFriendlyAndDistantTargets()
        {
            PlayerCombatant hero = ManeuverHero(new GridPos(0, 0));
            PlayerCombatant ally = ManeuverHero(new GridPos(0, 1));
            MonsterCombatant near = Dummy(1, 0);
            MonsterCombatant far = Dummy(5, 0);
            Encounter e = Started(Open(6, 2), hero, ally, near, far);

            Assert.NotNull(e.ManeuverRefusal(ManeuverType.Trip, ally));
            Assert.NotNull(e.ManeuverRefusal(ManeuverType.Trip, far));
            Assert.Null(e.ManeuverRefusal(ManeuverType.Trip, near));
        }

        [Fact]
        public void NaturalWeaponCannotBeDisarmed()
        {
            Dice.SetSeed(1);
            PlayerCombatant hero = ManeuverHero(new GridPos(0, 0));
            MonsterCombatant clawOnly = Dummy(1, 0, strikes: [new MonsterStrike("Pazur", 0, Claw, 0)]);
            Encounter e = Started(new BattleGrid(3, 1), hero, clawOnly);

            Assert.NotNull(e.ManeuverRefusal(ManeuverType.Disarm, clawOnly));
            Assert.False(e.Disarm(clawOnly).Success);
            Assert.Equal(3, hero.Actions.MainActions);
        }

        [Fact]
        public void MonsterWithOnlyABowRefusesDisarmWithGenericMessage()
        {
            Dice.SetSeed(1);
            PlayerCombatant hero = ManeuverHero(new GridPos(0, 0));
            Statblock statblock = new()
            {
                Name = "Łucznik", Level = 1, MaxHp = 100, ArmorClass = 10, Perception = 0,
                Fortitude = 0, Reflex = 0, Will = 0,
                Strikes = [new MonsterStrike("Łuk", 5, WeaponList.Shortbow, 0)]
            };
            MonsterCombatant archer = new(statblock, new GridPos(1, 0));
            Encounter e = Started(new BattleGrid(3, 1), hero, archer);

            ActionResult refused = e.Disarm(archer);

            Assert.False(refused.Success);
            Assert.Equal("Nie da się wytrącić tej broni.", refused.Message);
            Assert.Equal(3, hero.Actions.MainActions);
        }

        [Fact]
        public void OrcWithAxeCanBeDisarmed()
        {
            Dice.SetSeed(1);
            PlayerCombatant hero = ManeuverHero(new GridPos(0, 0));
            MonsterCombatant orc = new(MonsterFactory.Create(MonsterFactory.Orc, 1), new GridPos(1, 0));
            Encounter e = Started(new BattleGrid(3, 1), hero, orc);

            ActionResult result = e.Disarm(orc);

            Assert.True(result.Success);
            Assert.DoesNotContain("Nie da się wytrącić", result.Message);
        }

        [Fact]
        public void MonsterManeuverUsesHighestMeleeAttackBonus()
        {
            Dice.SetSeed(1);
            Statblock statblock = new()
            {
                Name = "Potwór", Level = 1, MaxHp = 1000, ArmorClass = 10, Perception = 0,
                Fortitude = 0, Reflex = 0, Will = 0,
                Strikes =
                [
                    new MonsterStrike("Słaby", 3, WeaponList.Dagger, 0),
                    new MonsterStrike("Mocny", 9, WeaponList.Longsword, 0)
                ]
            };
            MonsterCombatant attacker = new(statblock, new GridPos(0, 0));
            PlayerCombatant target = ManeuverHero(new GridPos(1, 0));
            Encounter e = Started(new BattleGrid(3, 1), attacker, target);

            Assert.Contains("+ 9 =", e.Trip(target).Message);
        }

        [Fact]
        public void EnragedBossManeuverUsesEnragedAttackBonus()
        {
            Dice.SetSeed(1);
            Statblock statblock = new()
            {
                Name = "Boss", Level = 1, MaxHp = 100, ArmorClass = 10, Perception = 0,
                Fortitude = 0, Reflex = 0, Will = 0, EnragedAttackBonus = 2,
                Strikes = [new MonsterStrike("Topór", 7, WeaponList.Longsword, 0)]
            };
            MonsterCombatant calm = new(statblock, new GridPos(0, 0));
            MonsterCombatant enraged = new(statblock, new GridPos(0, 0));
            enraged.Health.TakeDamage(60);
            Assert.True(enraged.IsEnraged);

            PlayerCombatant calmTarget = ManeuverHero(new GridPos(1, 0));
            PlayerCombatant enragedTarget = ManeuverHero(new GridPos(1, 0));

            Assert.Contains("+ 7 =", Started(new BattleGrid(3, 1), calm, calmTarget).Trip(calmTarget).Message);
            Assert.Contains("+ 9 =", Started(new BattleGrid(3, 1), enraged, enragedTarget).Trip(enragedTarget).Message);
        }

        [Fact]
        public void DisarmedMonsterManeuverTakesDisarmPenalty()
        {
            Dice.SetSeed(1);
            MonsterCombatant attacker = AttackerDummy(0, 0, 7);
            attacker.DisarmedWeapon = attacker.Strikes[0].Weapon;
            PlayerCombatant target = ManeuverHero(new GridPos(1, 0));
            Encounter e = Started(new BattleGrid(3, 1), attacker, target);

            Assert.Contains("+ 5 =", e.Trip(target).Message);
        }

        [Fact]
        public void ProneMonsterManeuverTakesMinusTwo()
        {
            Dice.SetSeed(1);
            MonsterCombatant attacker = AttackerDummy(0, 0, 7);
            attacker.IsProne = true;
            PlayerCombatant target = ManeuverHero(new GridPos(1, 0));
            Encounter e = Started(new BattleGrid(3, 1), attacker, target);

            Assert.Contains("+ 5 =", e.Trip(target).Message);
        }

        [Fact]
        public void MonsterWeaponRecoveredAfterDisarm()
        {
            Dice.SetSeed(37);
            PlayerCombatant hero = ManeuverHero(new GridPos(0, 0));
            MonsterCombatant target = ArmedDummy(1, 0);
            Encounter e = Started(new BattleGrid(3, 1), hero, target);

            Assert.True(e.Disarm(target).Success);
            Assert.True(target.DisarmedWeaponDropped);
            Assert.Single(target.Strikes);

            e.EndTurn();
            Assert.Same(target, e.Current);
            Assert.True(e.RecoverWeapon().Success);

            Assert.Null(target.DisarmedWeapon);
            Assert.False(target.DisarmedWeaponDropped);
            Assert.Equal(2, target.Strikes.Count);
        }

        [Fact]
        public void PlayerWeaponDroppedStaysInInventoryAndCanBeEquipped()
        {
            Dice.SetSeed(1);
            PlayerCombatant target = ManeuverHero(new GridPos(0, 0));
            MonsterCombatant attacker = AttackerDummy(1, 0, 20);
            Encounter e = Started(new BattleGrid(3, 1), attacker, target);
            CarriedWeapon sword = target.Core.EquippedWeapon;

            Assert.True(e.Disarm(target).Success);
            Assert.True(target.DisarmedWeaponDropped);
            Assert.Null(target.Core.EquippedWeapon);
            Assert.Contains(sword, target.Core.Inventory);
            // Zostaje tylko walka bez broni
            Assert.Equal("Fist", Assert.Single(target.Strikes).Name);

            e.EndTurn();
            Assert.Same(target, e.Current);
            Assert.True(e.EquipWeapon(sword).Success);

            Assert.Same(sword, target.Core.EquippedWeapon);
            Assert.Null(target.DisarmedWeapon);
            Assert.Equal(2, target.Strikes.Count); // broń i pięść
        }

        [Fact]
        public void EquipWeaponClearsDisarmPenalty()
        {
            Dice.SetSeed(1);
            PlayerCombatant target = ManeuverHero(new GridPos(0, 0));
            MonsterCombatant attacker = AttackerDummy(1, 0, 7);
            Encounter e = Started(new BattleGrid(3, 1), attacker, target);
            CarriedWeapon sword = target.Core.EquippedWeapon;
            StrikeOption strike = target.Strikes[0];
            int baseBonus = target.AttackBonus(strike, false);

            Assert.True(e.Disarm(target).Success);
            Assert.Equal(sword.Template, target.DisarmedWeapon);
            Assert.False(target.DisarmedWeaponDropped);
            Assert.Equal(baseBonus - 2, target.AttackBonus(strike, false));

            e.EndTurn();
            Assert.Same(target, e.Current);
            Assert.True(e.EquipWeapon(sword).Success);

            Assert.Null(target.DisarmedWeapon);
            Assert.Equal(baseBonus, target.AttackBonus(strike, false));
        }

        [Fact]
        public void SecondDisarmRefusedAfterFirstWeaponDropped()
        {
            Dice.SetSeed(37);
            PlayerCombatant hero = ManeuverHero(new GridPos(0, 0));
            MonsterCombatant target = TwoWeaponDummy(1, 0);
            Encounter e = Started(new BattleGrid(3, 1), hero, target);

            Assert.True(e.Disarm(target).Success);
            Assert.True(target.DisarmedWeaponDropped);
            Assert.Equal(WeaponList.Longsword, target.DisarmedWeapon);
            Assert.Single(target.Strikes);
            int actions = hero.Actions.MainActions;

            ActionResult second = e.Disarm(target);

            Assert.False(second.Success);
            Assert.Equal(actions, hero.Actions.MainActions);
            Assert.Equal(WeaponList.Longsword, target.DisarmedWeapon);
            Assert.DoesNotContain(target.Strikes, s => s.Weapon == WeaponList.Longsword);
            Assert.Single(target.Strikes);
        }

        [Fact]
        public void DisarmedPlayerWeaponReturnsAfterVictory()
        {
            Dice.SetSeed(1);
            PlayerCombatant target = ManeuverHero(new GridPos(0, 0));
            MonsterCombatant attacker = AttackerDummy(1, 0, 20);
            Encounter e = Started(new BattleGrid(3, 1), attacker, target);
            CarriedWeapon sword = target.Core.EquippedWeapon;

            Assert.True(e.Disarm(target).Success);
            Assert.True(target.DisarmedWeaponDropped);
            Assert.Null(target.Core.EquippedWeapon);

            attacker.Health.TakeDamage(1000);
            e.EndTurn();

            Assert.Equal(EncounterState.Finished, e.State);
            Assert.Same(sword, target.Core.EquippedWeapon);
        }

        [Fact]
        public void PlayerWhoDrewAnotherWeaponKeepsItAfterVictory()
        {
            Dice.SetSeed(1);
            PlayerCombatant target = ManeuverHero(new GridPos(0, 0));
            CarriedWeapon dagger = new(WeaponList.Dagger);
            target.Core.Inventory.Add(dagger);
            MonsterCombatant attacker = AttackerDummy(1, 0, 20);
            Encounter e = Started(new BattleGrid(3, 1), attacker, target);
            CarriedWeapon sword = target.Core.EquippedWeapon;

            Assert.True(e.Disarm(target).Success);
            e.EndTurn();
            Assert.Same(target, e.Current);
            Assert.True(e.EquipWeapon(dagger).Success);

            // Dobycie innej broni czyści stan wytrącenia, więc RecoverWeapon nie nadpisze sztyletu.
            Assert.Null(target.DisarmedWeapon);
            Assert.False(target.DisarmedWeaponDropped);
            Assert.Null(target.DisarmedCarriedWeapon);
            Assert.False(e.RecoverWeapon().Success);
            Assert.Same(dagger, target.Core.EquippedWeapon);

            attacker.Health.TakeDamage(1000);
            e.EndTurn();

            Assert.Equal(EncounterState.Finished, e.State);
            Assert.Same(dagger, target.Core.EquippedWeapon);
            Assert.NotSame(sword, target.Core.EquippedWeapon);
        }
    }
}
