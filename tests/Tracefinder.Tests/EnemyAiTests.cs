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
    public class EnemyAiTests
    {
        private static PlayerCombatant Hero(GridPos pos)
        {
            CharacterCore core = GameSession.ExampleCharacter();
            core.Health.SetMaxHp(1000);
            core.Health.SetToMaxHp();
            return new PlayerCombatant(core, ClassList.Fighter, pos);
        }

        // Czarodziej nie ma Reactive Strike, więc wstanie obok niego nie prowokuje ataku.
        private static PlayerCombatant NonReactiveHero(GridPos pos)
        {
            CharacterCore core = GameSession.ExampleCharacter();
            core.Health.SetMaxHp(1000);
            core.Health.SetToMaxHp();
            return new PlayerCombatant(core, ClassList.Wizard, pos);
        }

        // Wysoki Reflex sprawia, że Trip elity zwykle kończy się porażką, a nie powaleniem celu.
        private static PlayerCombatant HighReflexHero(GridPos pos)
        {
            CharacterCore core = GameSession.ExampleCharacter();
            core.Dexterity = 20;
            core.Health.SetMaxHp(1000);
            core.Health.SetToMaxHp();
            return new PlayerCombatant(core, ClassList.Fighter, pos);
        }

        private static Encounter StartedOn(BattleGrid grid, Combatant current, params Combatant[] others)
        {
            List<Combatant> all = new() { current };
            all.AddRange(others);
            Encounter e = new(grid, all);
            e.Start();
            for (int i = 0; i < 50 && e.Current != current; i++)
                e.EndTurn();
            Assert.Same(current, e.Current);
            return e;
        }

        // Kobold bez procy, żeby sprawdzić samą walkę wręcz i bronią rzucaną
        private static readonly Statblock Spearman = new()
        {
            Name = "Kobold Warrior",
            Level = -1,
            MaxHp = 7,
            ArmorClass = 16,
            Strikes = [StatblockList.KoboldWarrior.Strikes[0]]
        };

        private static readonly Statblock Swordsman = new()
        {
            Name = "Bandyta",
            Level = 1,
            MaxHp = 1000,
            ArmorClass = 16,
            Strikes = [new MonsterStrike("Miecz", 5, WeaponList.Longsword, 0)]
        };

        private static readonly Equipment.Weapon Claw = new()
        {
            Name = "Pazur",
            Category = WeaponCategory.Unarmed,
            DamageDice = Dice.DiceSize.D4,
            DamageType = WeaponDamageType.Slashing,
            DiceNumber = 1,
            Group = WeaponGroup.Brawling,
            Kind = WeaponKind.Melee,
            Handedness = WeaponHandedness.OneHanded,
            TraitList = [Trait.Agile]
        };

        private static readonly Statblock ArmedMonster = new()
        {
            Name = "Bandyta",
            Level = 1,
            MaxHp = 1000,
            ArmorClass = 16,
            Strikes =
            [
                new MonsterStrike("Miecz", 5, WeaponList.Longsword, 0),
                new MonsterStrike("Pazur", 5, Claw, 0)
            ]
        };

        private static Equipment.Weapon ThrownAxe()
        {
            return new Equipment.Weapon
            {
                Name = "Topór",
                Category = WeaponCategory.Martial,
                DamageDice = Dice.DiceSize.D6,
                DamageType = WeaponDamageType.Slashing,
                DiceNumber = 1,
                Group = WeaponGroup.Axe,
                Kind = WeaponKind.Melee,
                Handedness = WeaponHandedness.OneHanded,
                RangeIncrement = 10,
                TraitList = [Trait.Thrown(10)]
            };
        }

        [Fact]
        public void MeleeMonsterWalksUpAndAttacks()
        {
            Dice.SetSeed(1);
            MonsterCombatant kobold = new(Spearman, new GridPos(0, 0));
            PlayerCombatant hero = Hero(new GridPos(7, 0));
            Encounter e = StartedOn(new BattleGrid(9, 3), kobold, hero);

            EnemyAi.PlayTurn(e);

            Assert.NotSame(kobold, e.Current);
            Assert.Equal(new GridPos(6, 0), kobold.Position);
            Assert.Contains(e.Log, line => line.Contains("Kobold Warrior atakuje"));
        }

        [Fact]
        public void MonsterDoesNotThrowItsOnlyMeleeWeaponFromAfar()
        {
            Dice.SetSeed(2);
            MonsterCombatant kobold = new(Spearman, new GridPos(0, 0));
            PlayerCombatant hero = Hero(new GridPos(20, 0));
            Encounter e = StartedOn(new BattleGrid(21, 1), kobold, hero);

            Assert.True(EnemyAi.TakeAction(e));

            Assert.NotEqual(new GridPos(0, 0), kobold.Position);
            Assert.DoesNotContain(e.Log, line => line.Contains("atakuje"));
        }

        [Fact]
        public void ArcherShootsFromRangeWithoutMoving()
        {
            Dice.SetSeed(3);
            MonsterCombatant goblin = new(StatblockList.GoblinWarrior, new GridPos(0, 0));
            PlayerCombatant hero = Hero(new GridPos(10, 0));
            Encounter e = StartedOn(new BattleGrid(11, 1), goblin, hero);

            Assert.True(EnemyAi.TakeAction(e));

            Assert.Equal(new GridPos(0, 0), goblin.Position);
            Assert.Contains(e.Log, line => line.Contains("(Shortbow)"));
        }

        [Fact]
        public void AdjacentMonsterPrefersMeleeOverBow()
        {
            Dice.SetSeed(4);
            MonsterCombatant goblin = new(StatblockList.GoblinWarrior, new GridPos(0, 0));
            PlayerCombatant hero = Hero(new GridPos(1, 0));
            Encounter e = StartedOn(new BattleGrid(3, 1), goblin, hero);

            EnemyAi.TakeAction(e);

            Assert.Contains(e.Log, line => line.Contains("(Dogslicer)"));
        }

        [Fact]
        public void MonsterPathsAroundWallInsteadOfGettingStuck()
        {
            Dice.SetSeed(5);
            BattleGrid grid = BattleGrid.Parse(
                "...#...",
                "...#...",
                "...#...",
                ".......");
            MonsterCombatant kobold = new(StatblockList.KoboldWarrior, new GridPos(2, 0));
            PlayerCombatant hero = Hero(new GridPos(4, 0));
            Encounter e = StartedOn(grid, kobold, hero);

            EnemyAi.TakeAction(e);

            // Prosto do celu jest ściana, więc dobra droga prowadzi w dół, do przejścia
            Assert.True(kobold.Position.Y > 0, $"pozycja: {kobold.Position}");
        }

        [Fact]
        public void MonsterWithNoRouteEndsTurnInsteadOfHanging()
        {
            Dice.SetSeed(6);
            BattleGrid grid = BattleGrid.Parse(
                "..#..",
                "..#..");
            MonsterCombatant kobold = new(StatblockList.KoboldWarrior, new GridPos(0, 0));
            PlayerCombatant hero = Hero(new GridPos(4, 0));
            Encounter e = StartedOn(grid, kobold, hero);

            Assert.False(EnemyAi.TakeAction(e));
            Assert.Equal(new GridPos(0, 0), kobold.Position);

            EnemyAi.PlayTurn(e);
            Assert.NotSame(kobold, e.Current);
        }

        [Theory]
        [InlineData(1, -1, 20)]
        [InlineData(1, 1, 40)]
        [InlineData(1, 2, 60)]
        [InlineData(1, 5, 160)]
        [InlineData(1, 9, 160)]
        [InlineData(5, 1, 10)]
        [InlineData(6, 1, 0)]
        public void CreatureExperienceFollowsGmCoreTable(int partyLevel, int creatureLevel, int expected)
        {
            Assert.Equal(expected, Rewards.ExperienceFor(partyLevel, creatureLevel));
        }

        private static Encounter FinishedFight(CharacterCore core, params Statblock[] statblocks)
        {
            List<Combatant> all = new() { new PlayerCombatant(core, ClassList.Fighter, new GridPos(0, 0)) };
            for (int i = 0; i < statblocks.Length; i++)
                all.Add(new MonsterCombatant(statblocks[i], new GridPos(i + 1, 0)));
            Encounter e = new(new BattleGrid(8, 3), all);
            e.Start();
            foreach (Combatant monster in all.Skip(1))
                monster.Health.TakeDamage(1000);
            // Zwycięstwo jest wykrywane przy przejściu do kolejnej tury
            e.EndTurn();
            Assert.Equal(Side.Party, e.Winner);
            return e;
        }

        [Fact]
        public void WinningGrantsExperienceOnce()
        {
            Dice.SetSeed(30);
            CharacterCore core = GameSession.ExampleCharacter();
            Encounter e = FinishedFight(core, StatblockList.GoblinWarrior, StatblockList.KoboldWarrior);
            Assert.Equal(40, e.ExperienceAwarded);
            Assert.Equal(40, core.Experience);
            e.EndTurn();
            Assert.Equal(40, core.Experience);
        }

        [Fact]
        public void EnoughExperienceLevelsUpAndIsLogged()
        {
            Dice.SetSeed(31);
            CharacterCore core = GameSession.ExampleCharacter();
            core.Experience = 990;
            Encounter e = FinishedFight(core, StatblockList.GoblinWarrior);
            Assert.Equal(2, core.Level);
            Assert.Equal(10, core.Experience);
            Assert.Contains(e.Log, line => line.Contains("awansuje na poziom 2"));
        }

        [Fact]
        public void LosingGrantsNoExperience()
        {
            Dice.SetSeed(32);
            CharacterCore core = GameSession.ExampleCharacter();
            MonsterCombatant goblin = new(StatblockList.GoblinWarrior, new GridPos(1, 0));
            PlayerCombatant hero = new(core, ClassList.Fighter, new GridPos(0, 0));
            Encounter e = new(new BattleGrid(4, 1), new Combatant[] { hero, goblin });
            e.Start();
            hero.Health.TakeDamage(1000);
            e.EndTurn();
            Assert.Equal(Side.Enemies, e.Winner);
            Assert.Equal(0, core.Experience);
        }

        [Fact]
        public void ProneMonsterWithOneActionStandsInsteadOfAttacking()
        {
            Dice.SetSeed(10);
            MonsterCombatant kobold = new(Spearman, new GridPos(0, 0));
            // Cel stoi obok, więc stary kod mógłby zaatakować z karą -2 za prone.
            PlayerCombatant hero = NonReactiveHero(new GridPos(1, 0));
            Encounter e = StartedOn(new BattleGrid(3, 1), kobold, hero);
            kobold.IsProne = true;
            kobold.Actions.UseMainAction(2);

            EnemyAi.PlayTurn(e);

            Assert.False(kobold.IsProne);
            Assert.Equal(0, kobold.Actions.AttacksThisTurn);
            Assert.Contains(e.Log, line => line.Contains("wstaje"));
            Assert.DoesNotContain(e.Log, line => line.Contains($"{kobold.Name} atakuje"));
            Assert.NotSame(kobold, e.Current);
        }

        [Fact]
        public void DisarmedMonsterWithoutAlternativeRecoversWeapon()
        {
            Dice.SetSeed(11);
            MonsterCombatant monster = new(Swordsman, new GridPos(0, 0));
            PlayerCombatant hero = Hero(new GridPos(6, 0));
            Encounter e = StartedOn(new BattleGrid(7, 1), monster, hero);
            monster.DisarmedWeapon = WeaponList.Longsword;
            monster.DisarmedWeaponDropped = true;
            Assert.Empty(monster.Strikes);

            EnemyAi.PlayTurn(e);

            Assert.Null(monster.DisarmedWeapon);
            Assert.False(monster.DisarmedWeaponDropped);
            Assert.Single(monster.Strikes);
            Assert.Contains(e.Log, line => line.Contains("odzyskuje broń"));
            Assert.NotSame(monster, e.Current);
        }

        [Fact]
        public void DisarmedMonsterWithAnotherMeleeUsesItInsteadOfRecovering()
        {
            Dice.SetSeed(12);
            MonsterCombatant monster = new(ArmedMonster, new GridPos(0, 0));
            PlayerCombatant hero = Hero(new GridPos(1, 0));
            Encounter e = StartedOn(new BattleGrid(3, 1), monster, hero);
            monster.DisarmedWeapon = WeaponList.Longsword;
            monster.DisarmedWeaponDropped = true;

            EnemyAi.PlayTurn(e);

            Assert.Same(WeaponList.Longsword, monster.DisarmedWeapon);
            Assert.Contains(e.Log, line => line.Contains("(Pazur)"));
            Assert.DoesNotContain(e.Log, line => line.Contains("odzyskuje broń"));
            Assert.NotSame(monster, e.Current);
        }

        [Fact]
        public void OrcThrowsTwiceThenClosesIn()
        {
            Dice.SetSeed(13);
            MonsterCombatant orc = new(MonsterFactory.Create(MonsterFactory.Orc, 1), new GridPos(0, 0));
            PlayerCombatant hero = Hero(new GridPos(10, 0));
            Encounter e = StartedOn(new BattleGrid(11, 1), orc, hero);
            Assert.Equal(2, orc.ThrownAmmoLeft);

            EnemyAi.PlayTurn(e);

            Assert.Equal(0, orc.ThrownAmmoLeft);
            Assert.Equal(2, e.Log.Count(line => line.Contains("(Topór)")));
            Assert.NotEqual(new GridPos(0, 0), orc.Position);
            Assert.NotSame(orc, e.Current);
        }

        [Fact]
        public void ArcherPrefersBowOverThrowingMeleeWeapon()
        {
            Dice.SetSeed(14);
            Statblock archer = new()
            {
                Name = "Ork z łukiem",
                Level = 1,
                MaxHp = 1000,
                ArmorClass = 16,
                ThrownAmmo = 2,
                Strikes =
                [
                    new MonsterStrike("Topór", 5, ThrownAxe(), 0),
                    new MonsterStrike("Łuk", 5, WeaponList.Shortbow, 0)
                ]
            };
            MonsterCombatant orc = new(archer, new GridPos(0, 0));
            PlayerCombatant hero = Hero(new GridPos(4, 0));
            Encounter e = StartedOn(new BattleGrid(5, 1), orc, hero);

            EnemyAi.PlayTurn(e);

            Assert.Equal(2, orc.ThrownAmmoLeft);
            Assert.DoesNotContain(e.Log, line => line.Contains("(Topór)"));
            Assert.Contains(e.Log, line => line.Contains("(Łuk)"));
        }

        [Fact]
        public void EliteTripsAfterFirstAttack()
        {
            Dice.SetSeed(15);
            Statblock block = MonsterFactory.Create(MonsterFactory.Orc, 1, elite: true);
            Assert.True(block.UsesManeuvers);
            MonsterCombatant orc = new(block, new GridPos(0, 0));
            PlayerCombatant hero = Hero(new GridPos(1, 0));
            Encounter e = StartedOn(new BattleGrid(3, 1), orc, hero);

            EnemyAi.PlayTurn(e);

            int attack = e.Log.FindIndex(line => line.Contains("atakuje"));
            int trip = e.Log.FindIndex(line => line.Contains("przewraca"));
            Assert.True(attack >= 0, "Elita powinna najpierw zaatakować.");
            Assert.True(trip > attack, "Trip ma przypadać po pierwszym ataku w turze.");
            Assert.True(orc.Actions.AttacksThisTurn >= 2);
        }

        [Fact]
        public void EliteAttacksProneTargetNormally()
        {
            Dice.SetSeed(18);
            Statblock block = MonsterFactory.Create(MonsterFactory.Orc, 1, elite: true);
            MonsterCombatant orc = new(block, new GridPos(0, 0));
            PlayerCombatant hero = Hero(new GridPos(1, 0));
            hero.IsProne = true;
            Encounter e = StartedOn(new BattleGrid(3, 1), orc, hero);

            EnemyAi.PlayTurn(e);

            Assert.DoesNotContain(e.Log, line => line.Contains("przewraca"));
            Assert.Equal(3, orc.Actions.AttacksThisTurn);
        }

        [Fact]
        public void EliteTripsOnlyOncePerTurnAfterFirstAttack()
        {
            // Reflex 10 daje DC 20, a Trip elity ma +4. Ziarno 1 daje rzut 14, czyli 18:
            // zwykłą porażkę, więc cel nie leży i ork nie pada.
            Dice.SetSeed(1);
            Statblock block = MonsterFactory.Create(MonsterFactory.Orc, 1, elite: true);
            MonsterCombatant orc = new(block, new GridPos(0, 0));
            PlayerCombatant hero = HighReflexHero(new GridPos(1, 0));
            Encounter e = StartedOn(new BattleGrid(3, 1), orc, hero);

            EnemyAi.PlayTurn(e);

            string trip = e.Log.Single(line => line.Contains("przewraca"));
            Assert.Contains("porażka", trip);
            Assert.DoesNotContain("krytyczna porażka", trip);
            int tripIndex = e.Log.IndexOf(trip);
            Assert.Contains(e.Log.Skip(tripIndex + 1), line => line.Contains("atakuje"));
            Assert.Equal(3, orc.Actions.AttacksThisTurn);
        }

        [Fact]
        public void OrdinaryMonsterDoesNotTrip()
        {
            Dice.SetSeed(16);
            Statblock block = MonsterFactory.Create(MonsterFactory.Orc, 1);
            Assert.False(block.UsesManeuvers);
            MonsterCombatant orc = new(block, new GridPos(0, 0));
            PlayerCombatant hero = Hero(new GridPos(1, 0));
            Encounter e = StartedOn(new BattleGrid(3, 1), orc, hero);

            EnemyAi.PlayTurn(e);

            Assert.DoesNotContain(e.Log, line => line.Contains("przewraca"));
            Assert.Equal(3, orc.Actions.AttacksThisTurn);
        }

        [Fact]
        public void MonsterThrowWithoutAmmoIsRefused()
        {
            Dice.SetSeed(17);
            Statblock thrower = new()
            {
                Name = "Ork bez amunicji",
                Level = 1,
                MaxHp = 1000,
                ArmorClass = 16,
                Strikes = [new MonsterStrike("Topór", 5, ThrownAxe(), 0)]
            };
            MonsterCombatant orc = new(thrower, new GridPos(0, 0));
            PlayerCombatant hero = Hero(new GridPos(4, 0));
            Encounter e = StartedOn(new BattleGrid(5, 1), orc, hero);
            int hp = hero.Health.CurrentHp;

            ActionResult result = e.Strike(hero, orc.Strikes[0]);

            Assert.False(result.Success);
            Assert.Equal(0, orc.ThrownAmmoLeft);
            Assert.Equal(hp, hero.Health.CurrentHp);
            Assert.Equal(3, orc.Actions.MainActions);
        }

        [Fact]
        public void MonsterFamiliesCarryThrownAmmo()
        {
            Statblock orc = MonsterFactory.Create(MonsterFactory.Orc, 1);

            Assert.Equal(2, orc.ThrownAmmo);
            Assert.True(orc.Strikes[0].Weapon.HasTrait<ThrownTrait>());
            Assert.Equal(10, orc.Strikes[0].Weapon.RangeIncrement);
            Assert.Equal(1, StatblockList.KoboldWarrior.ThrownAmmo);
            Assert.Equal(0, MonsterFactory.Create(MonsterFactory.Wolf, 1).ThrownAmmo);
        }

        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(4)]
        [InlineData(5)]
        public void GeneratedFightsPlayedByAiAlwaysFinish(int seed)
        {
            Dice.SetSeed(seed);
            foreach (Biome biome in new[] { Biome.Plains, Biome.Forest, Biome.Mountains, Biome.Settlement })
            {
                Location location = LocationGenerator.Generate(seed, seed, seed, biome);
                Encounter e = GameSession.CreateEncounter(location, GameSession.ExampleCharacter(), ClassList.Fighter);
                e.Start();
                for (int i = 0; i < 2000 && e.State == EncounterState.InProgress; i++)
                    EnemyAi.PlayTurn(e);
                Assert.Equal(EncounterState.Finished, e.State);
            }
        }
    }
}
