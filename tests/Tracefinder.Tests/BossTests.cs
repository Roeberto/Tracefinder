using System;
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
    // Zdolności Władcy Popiołów. To własny balans kampanii, nie dane PF2e.
    // Ziarna 1, 9, 19 i 37 dają przy dwóch jednostkach trzecie d20 równe 10, 2, 1 i 13
    // (patrz ManeuverTests), więc atak Wojownika +9 trafia dokładnie AC 19.
    public class BossTests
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

        private static Statblock.AreaAbility Nova(int dc = 21, int diceCount = 2, int flat = 7)
        {
            return new Statblock.AreaAbility("Popielna Nova", 2, 15, diceCount, Dice.DiceSize.D8, flat, dc, SaveType.Reflex);
        }

        private static MonsterCombatant Boss(
            GridPos pos, int ac = 10, int hp = 1000, bool ashWard = true,
            Statblock.AreaAbility area = null, int enraged = 2)
        {
            Statblock statblock = new()
            {
                Name = "Władca Popiołów",
                Level = 6,
                MaxHp = hp,
                ArmorClass = ac,
                Perception = -50,
                Fortitude = 0,
                Reflex = 0,
                Will = 0,
                Area = area,
                AshWard = ashWard,
                EnragedAttackBonus = enraged,
                Strikes = [new MonsterStrike("Pięść", 0, Fist, 0)]
            };
            return new MonsterCombatant(statblock, pos);
        }

        private static PlayerCombatant Fighter(GridPos pos, Equipment.Weapon weapon = null)
        {
            CarriedWeapon carried = new(weapon ?? WeaponList.Longsword);
            CharacterCore core = new()
            {
                Name = "Bors",
                Strength = 18,
                Dexterity = 14,
                Constitution = 16,
                Wisdom = 12,
                SelectedKeyAbility = AbilityScore.Strength,
                EquippedWeapon = carried
            };
            core.Inventory.Add(carried);
            core.InitializeHealth(ClassList.Fighter);
            return new PlayerCombatant(core, ClassList.Fighter, pos);
        }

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

        // Cel z dowolnym Refleksem i dużym HP; gracz i sojusznik mogą być po obu stronach.
        private class Target : Combatant
        {
            private readonly HealthTracker _health = new() { DiesAtZeroHp = true };
            private readonly int _reflex;

            public Target(string name, GridPos pos, int reflex, int hp = 1000, Side side = Side.Party)
            {
                Name = name;
                Side = side;
                Position = pos;
                _reflex = reflex;
                _health.SetMaxHp(hp);
                _health.SetToMaxHp();
            }

            public override HealthTracker Health => _health;
            public override int Level => 1;
            public override int BaseSpeedFeet => 25;
            public override int BaseArmorClass => 10;
            public override int BasePerception => -50;
            public override IReadOnlyList<StrikeOption> Strikes => Array.Empty<StrikeOption>();
            public override int BaseAttackBonus(StrikeOption strike, bool thrown) => 0;
            public override int BaseDamageBonus(StrikeOption strike, bool thrown) => 0;
            public override int BaseSaveBonus(SaveType save) => save == SaveType.Reflex ? _reflex : 0;
        }

        [Fact]
        public void AshLordUsesCreatureRowAndCarriesItsOwnAbilities()
        {
            Statblock ash = MonsterFactory.CreateAshLord(6, "Władca Popiołów", "boss_ash");
            Statblock elite = MonsterFactory.Create(MonsterFactory.Wraith, 6, true, "Władca Popiołów", "boss_ash");

            Assert.Equal(elite.MaxHp, ash.MaxHp);
            Assert.Equal(elite.ArmorClass, ash.ArmorClass);
            Assert.Equal(elite.Strikes[0].AttackBonus, ash.Strikes[0].AttackBonus);
            Assert.Equal(elite.Strikes[0].DamageBonus, ash.Strikes[0].DamageBonus);
            Assert.Equal("boss_ash", ash.Token);
            Assert.Equal("Władca Popiołów", ash.Name);
            Assert.Equal(6, ash.Level);

            Assert.NotNull(ash.Area);
            Assert.Equal("Popielna Nova", ash.Area.Name);
            Assert.Equal(2, ash.Area.Actions);
            Assert.Equal(15, ash.Area.RadiusFeet);
            Assert.Equal(2, ash.Area.DiceCount);
            Assert.Equal(Dice.DiceSize.D8, ash.Area.Die);
            Assert.Equal(9, ash.Area.Flat);
            Assert.Equal(23, ash.Area.Dc);
            Assert.Equal(SaveType.Reflex, ash.Area.Save);
            Assert.True(ash.AshWard);
            Assert.Equal(2, ash.EnragedAttackBonus);
        }

        [Fact]
        public void FortressBossIsAshLordFromFactory()
        {
            Campaign c = Campaign.New(5, GameSession.ExampleCharacter());
            Site fortress = c.Sites.Single(s => s.Kind == SiteKind.Fortress);

            Statblock boss = c.SitePlan(fortress).Enemies[0];

            Assert.Equal("boss_ash", boss.Token);
            Assert.Equal("Władca Popiołów", boss.Name);
            Assert.Equal(6, boss.Level);
            Assert.NotNull(boss.Area);
            Assert.True(boss.AshWard);
            Assert.Equal(2, boss.EnragedAttackBonus);
        }

        [Fact]
        public void OrdinaryMonstersHaveNoAshLordAbilities()
        {
            Statblock goblin = StatblockList.GoblinWarrior;
            Assert.Null(goblin.Area);
            Assert.False(goblin.AshWard);
            Assert.Equal(0, goblin.EnragedAttackBonus);

            Statblock bandit = MonsterFactory.Create(MonsterFactory.Bandit, 6);
            Assert.Null(bandit.Area);
            Assert.False(bandit.AshWard);
            Assert.Equal(0, bandit.EnragedAttackBonus);

            MonsterCombatant combatant = new(bandit, new GridPos(0, 0));
            Assert.Null(combatant.AreaAbility);
            Assert.False(combatant.HasAshWard);

            PlayerCombatant hero = Fighter(new GridPos(0, 0));
            Encounter e = Started(new BattleGrid(3, 1), hero, combatant);
            Assert.False(e.UseAreaAbility().Success);
        }

        // Podstawowy rzut Reflex: dokładne obrażenia 0, 5, 10 i 20 pokazują wszystkie cztery stopnie.
        // Kość zastąpiona zerem, więc wynik zależy wyłącznie od stopnia sukcesu.
        [Fact]
        public void NovaUsesBasicReflexSaveWithAllFourDegrees()
        {
            for (int seed = 1; seed <= 30; seed++)
            {
                Dice.SetSeed(seed);
                MonsterCombatant boss = Boss(new GridPos(0, 0), area: Nova(diceCount: 0, flat: 10));
                Target target = new("Cel", new GridPos(1, 0), reflex: 0);
                Encounter e = Started(new BattleGrid(3, 1), boss, target);

                Assert.True(e.UseAreaAbility().Success);
                string line = e.Log.Last(l => l.Contains("Popielna Nova"));
                int damage = 1000 - target.Health.CurrentHp;

                if (line.Contains("krytyczna porażka"))
                    Assert.Equal(20, damage);
                else if (line.Contains("krytyczny sukces"))
                    Assert.Equal(0, damage);
                else if (line.Contains("sukces"))
                    Assert.Equal(5, damage);
                else
                    Assert.Equal(10, damage);
            }

            for (int seed = 1; seed <= 30; seed++)
            {
                Dice.SetSeed(seed);
                MonsterCombatant boss = Boss(new GridPos(0, 0), area: Nova(diceCount: 0, flat: 10));
                Target target = new("Cel", new GridPos(1, 0), reflex: 1000);
                Encounter e = Started(new BattleGrid(3, 1), boss, target);

                Assert.True(e.UseAreaAbility().Success);
                string line = e.Log.Last(l => l.Contains("Popielna Nova"));
                int damage = 1000 - target.Health.CurrentHp;

                Assert.True(line.Contains("krytyczny sukces") || line.Contains("sukces"), line);
                Assert.Equal(line.Contains("krytyczny sukces") ? 0 : 5, damage);
            }
        }

        [Fact]
        public void NovaHitsOnlyFoesInRadius()
        {
            Dice.SetSeed(4);
            MonsterCombatant boss = Boss(new GridPos(0, 0), area: Nova());
            Target near = new("Bliski", new GridPos(2, 0), reflex: -1000);
            Target far = new("Daleki", new GridPos(4, 0), reflex: -1000);
            Target ally = new("Sojusznik", new GridPos(1, 0), reflex: -1000, side: Side.Enemies);
            Encounter e = Started(new BattleGrid(6, 1), boss, near, far, ally);

            Assert.True(e.UseAreaAbility().Success);

            Assert.True(near.Health.CurrentHp < 1000);
            Assert.Equal(1000, far.Health.CurrentHp);
            Assert.Equal(1000, ally.Health.CurrentHp);
            Assert.Equal(1000, boss.Health.CurrentHp);
            Assert.Equal(1, boss.Actions.MainActions);
            Assert.InRange(boss.RoundsUntilRecharge, 1, 4);
        }

        [Fact]
        public void WallBlocksNovaButPillarOnlyGivesCover()
        {
            Dice.SetSeed(5);
            MonsterCombatant wallBoss = Boss(new GridPos(0, 0), area: Nova());
            Target behindWall = new("Za ścianą", new GridPos(3, 0), reflex: -1000);
            Encounter wall = Started(BattleGrid.Parse(".#..."), wallBoss, behindWall);

            Assert.Empty(wall.AreaAbilityTargets());
            Assert.False(wall.UseAreaAbility().Success);
            Assert.Equal(1000, behindWall.Health.CurrentHp);
            Assert.Equal(3, wallBoss.Actions.MainActions);

            Dice.SetSeed(5);
            MonsterCombatant pillarBoss = Boss(new GridPos(0, 0), area: Nova());
            Target behindPillar = new("Za filarem", new GridPos(3, 0), reflex: -1000);
            Encounter pillar = Started(BattleGrid.Parse("..o.."), pillarBoss, behindPillar);

            Assert.Single(pillar.AreaAbilityTargets());
            Assert.True(pillar.UseAreaAbility().Success);
            Assert.Contains(pillar.Log, line => line.Contains("Popielna Nova") && line.Contains("(zasłona +2)"));
        }

        [Fact]
        public void NovaRechargeCountsDownExactlyOncePerBossTurn()
        {
            Dice.SetSeed(6);
            MonsterCombatant boss = Boss(new GridPos(0, 0), area: Nova(diceCount: 0, flat: 10));
            Target target = new("Cel", new GridPos(1, 0), reflex: -1000);
            Encounter e = Started(new BattleGrid(3, 1), boss, target);

            // Licznik ustawiony jawnie, żeby sprawdzić dokładnie jedno odliczenie na turę bossa.
            boss.RoundsUntilRecharge = 3;
            ActionResult refused = e.UseAreaAbility();
            Assert.False(refused.Success);
            Assert.Contains("nie jest gotowa", refused.Message);
            Assert.Equal(3, boss.RoundsUntilRecharge);
            Assert.Equal(3, boss.Actions.MainActions);

            // Zwykła akcja bossa nie rusza licznika.
            Assert.True(e.Strike(target, boss.Strikes[0]).Success);
            Assert.Equal(3, boss.RoundsUntilRecharge);

            // Tura innej jednostki też nie.
            e.EndTurn();
            Assert.Same(target, e.Current);
            Assert.Equal(3, boss.RoundsUntilRecharge);

            // Każde rozpoczęcie tury bossa to dokładnie -1.
            e.EndTurn();
            Assert.Same(boss, e.Current);
            Assert.Equal(2, boss.RoundsUntilRecharge);

            e.EndTurn();
            e.EndTurn();
            Assert.Equal(1, boss.RoundsUntilRecharge);

            e.EndTurn();
            e.EndTurn();
            Assert.Equal(0, boss.RoundsUntilRecharge);

            Assert.Same(boss, e.Current);
            Assert.True(e.UseAreaAbility().Success);
            Assert.InRange(boss.RoundsUntilRecharge, 1, 4);
        }

        [Fact]
        public void AshWardTurnsHitIntoMissAndPushesAttacker()
        {
            Dice.SetSeed(1);
            PlayerCombatant hero = Fighter(new GridPos(1, 0));
            MonsterCombatant boss = Boss(new GridPos(0, 0), ac: 19);
            Encounter e = Started(new BattleGrid(4, 1), hero, boss);

            ActionResult result = e.Strike(boss, hero.Strikes[0]);

            Assert.True(result.Success);
            Assert.Contains("popiołem", result.Message);
            Assert.Equal(1000, boss.Health.CurrentHp);
            Assert.Equal(new GridPos(2, 0), hero.Position);
            Assert.Equal(0, boss.Actions.Reaction);

            Dice.SetSeed(1);
            PlayerCombatant hero2 = Fighter(new GridPos(1, 0));
            MonsterCombatant plainBoss = Boss(new GridPos(0, 0), ac: 19, ashWard: false);
            Encounter plain = Started(new BattleGrid(4, 1), hero2, plainBoss);

            Assert.True(plain.Strike(plainBoss, hero2.Strikes[0]).Success);
            Assert.True(plainBoss.Health.CurrentHp < 1000);
        }

        // Trafienie pozostaje trafieniem, ale reakcja i odepchnięcie i tak działają.
        [Fact]
        public void AshWardStillPushesWhenBonusDoesNotChangeOutcome()
        {
            Dice.SetSeed(37);
            PlayerCombatant hero = Fighter(new GridPos(1, 0));
            MonsterCombatant boss = Boss(new GridPos(0, 0), ac: 19);
            Encounter e = Started(new BattleGrid(4, 1), hero, boss);

            ActionResult result = e.Strike(boss, hero.Strikes[0]);

            Assert.True(result.Success);
            Assert.Contains("popiołem", result.Message);
            Assert.True(boss.Health.CurrentHp < 1000);
            Assert.Equal(0, boss.Actions.Reaction);
            Assert.Equal(new GridPos(2, 0), hero.Position);
        }

        [Fact]
        public void AshWardReactionRefreshesOnBossTurn()
        {
            Dice.SetSeed(1);
            PlayerCombatant hero = Fighter(new GridPos(1, 0));
            MonsterCombatant boss = Boss(new GridPos(0, 0), ac: 19);
            Encounter e = Started(BattleGrid.Parse("..#.."), hero, boss);

            Assert.True(e.Strike(boss, hero.Strikes[0]).Success);
            Assert.Equal(0, boss.Actions.Reaction);

            e.EndTurn();
            e.EndTurn();

            Assert.Same(hero, e.Current);
            Assert.Equal(1, boss.Actions.Reaction);
        }

        [Fact]
        public void AshWardAllowsOnlyOneReactionPerRound()
        {
            Dice.SetSeed(1);
            PlayerCombatant hero = Fighter(new GridPos(1, 0));
            MonsterCombatant boss = Boss(new GridPos(0, 0), ac: 19);
            Encounter e = Started(new BattleGrid(4, 1), hero, boss);

            ActionResult first = e.Strike(boss, hero.Strikes[0]);
            Assert.True(first.Success);
            Assert.Equal(new GridPos(2, 0), hero.Position);
            Assert.Equal(0, boss.Actions.Reaction);

            // Wracamy na pole przy bossie; druga reakcja w tej samej rundzie jest już niedostępna.
            hero.Position = new GridPos(1, 0);
            ActionResult second = e.Strike(boss, hero.Strikes[0]);

            Assert.True(second.Success);
            Assert.Contains("przeciw AC", second.Message);
            Assert.Equal(new GridPos(1, 0), hero.Position);
            Assert.Single(e.Log, line => line.Contains("osłania się popiołem"));
            Assert.Equal(0, boss.Actions.Reaction);
        }

        [Fact]
        public void AshWardIgnoresRangedAttacksAndNaturalMisses()
        {
            Dice.SetSeed(1);
            PlayerCombatant archer = Fighter(new GridPos(2, 0), WeaponList.Shortbow);
            MonsterCombatant boss = Boss(new GridPos(0, 0));
            Encounter ranged = Started(new BattleGrid(5, 1), archer, boss);

            ActionResult shot = ranged.Strike(boss, archer.Strikes[0]);

            Assert.True(shot.Success);
            Assert.Contains("przeciw AC", shot.Message);
            Assert.Equal(1, boss.Actions.Reaction);
            Assert.Equal(new GridPos(2, 0), archer.Position);
            Assert.DoesNotContain(ranged.Log, line => line.Contains("popiołem"));

            // Broń z cechą thrown liczona jest jak dystansowa.
            Dice.SetSeed(1);
            PlayerCombatant thrower = Fighter(new GridPos(2, 0), StatblockList.KoboldWarrior.Strikes[0].Weapon);
            MonsterCombatant boss2 = Boss(new GridPos(0, 0));
            Encounter thrown = Started(new BattleGrid(5, 1), thrower, boss2);

            ActionResult toss = thrown.Strike(boss2, thrower.Strikes[0]);

            Assert.True(toss.Success);
            Assert.Contains("przeciw AC", toss.Message);
            Assert.Equal(1, boss2.Actions.Reaction);
            Assert.Equal(new GridPos(2, 0), thrower.Position);
            Assert.DoesNotContain(thrown.Log, line => line.Contains("popiołem"));

            Dice.SetSeed(1);
            PlayerCombatant hero = Fighter(new GridPos(1, 0));
            MonsterCombatant armored = Boss(new GridPos(0, 0), ac: 100);
            Encounter missed = Started(new BattleGrid(4, 1), hero, armored);

            Assert.True(missed.Strike(armored, hero.Strikes[0]).Success);
            Assert.Equal(1, armored.Actions.Reaction);
            Assert.Equal(new GridPos(1, 0), hero.Position);
            Assert.DoesNotContain(missed.Log, line => line.Contains("popiołem"));
        }

        [Fact]
        public void FuryAddsAttackBonusAtHalfHpAndLogsOnce()
        {
            Dice.SetSeed(1);
            PlayerCombatant hero = Fighter(new GridPos(0, 0));
            MonsterCombatant boss = Boss(new GridPos(1, 0), ac: 100, hp: 200, area: Nova(), enraged: 2);
            Encounter e = Started(new BattleGrid(3, 1), hero, boss);
            StrikeOption strike = boss.Strikes[0];

            Assert.Equal(0, boss.AttackBonus(strike, false));

            boss.Health.TakeDamage(99);
            Assert.True(e.Strike(boss, hero.Strikes[0]).Success);
            Assert.Equal(0, boss.AttackBonus(strike, false));
            Assert.DoesNotContain(e.Log, line => line.Contains("wpada w furię"));

            boss.Health.TakeDamage(1);
            Assert.True(e.Strike(boss, hero.Strikes[0]).Success);
            Assert.Equal(2, boss.AttackBonus(strike, false));
            Assert.Single(e.Log, line => line.Contains("wpada w furię"));

            Assert.True(e.Strike(boss, hero.Strikes[0]).Success);
            Assert.Single(e.Log, line => line.Contains("wpada w furię"));

            // Furia nie zmienia DC novy.
            e.EndTurn();
            Assert.Same(boss, e.Current);
            Assert.True(e.UseAreaAbility().Success);
            Assert.Contains(e.Log, line => line.Contains("Popielna Nova") && line.Contains("(DC 21)"));
        }

        [Fact]
        public void StridePassesThroughAllyToDestination()
        {
            Dice.SetSeed(1);
            MonsterCombatant boss = Boss(new GridPos(0, 0), ac: 10);
            Target ally = new("Sojusznik", new GridPos(1, 0), reflex: 0, side: Side.Enemies);
            Target farFoe = new("Cel", new GridPos(5, 0), reflex: 0);
            Encounter e = Started(new BattleGrid(6, 1), boss, ally, farFoe);

            ActionResult result = e.Stride(new GridPos(2, 0));

            Assert.True(result.Success, result.Message);
            Assert.Equal(new GridPos(2, 0), boss.Position);
            Assert.Equal(2, boss.Actions.MainActions);
            Assert.Contains("idzie", result.Message);
        }

        [Fact]
        public void StrideDoesNotStopAtAllyOnFirstPathSquare()
        {
            Dice.SetSeed(1);
            MonsterCombatant boss = Boss(new GridPos(0, 0), ac: 10);
            Target ally = new("Sojusznik", new GridPos(1, 0), reflex: 0, side: Side.Enemies);
            Target farFoe = new("Cel", new GridPos(5, 0), reflex: 0);
            Encounter e = Started(new BattleGrid(6, 1), boss, ally, farFoe);

            ActionResult result = e.Stride(new GridPos(3, 0));

            Assert.True(result.Success, result.Message);
            Assert.Equal(new GridPos(3, 0), boss.Position);
            Assert.Equal(2, boss.Actions.MainActions);
        }

        // Osłona odepchnięta reakcją gracza może trafić na pole wyliczonej wcześniej ścieżki.
        // Boss nie może wejść na zajęte pole; zatrzymuje się przed nim, ale akcję już zużył.
        [Fact]
        public void StrideStopsBeforeSquareTakenByReactionPush()
        {
            Dice.SetSeed(1);
            PlayerCombatant hero = Fighter(new GridPos(3, 0));
            MonsterCombatant boss = Boss(new GridPos(2, 0), ac: 10);
            Encounter e = Started(new BattleGrid(6, 2), boss, hero);

            ActionResult result = e.Stride(new GridPos(4, 0));

            Assert.True(result.Success);
            Assert.Equal(new GridPos(4, 0), hero.Position);
            Assert.Equal(new GridPos(3, 1), boss.Position);
            Assert.Equal(2, boss.Actions.MainActions);
            Assert.Contains(e.Log, line => line.Contains("popiołem"));
            Assert.Contains("zatrzymuje się, droga jest zajęta", result.Message);
            AssertAshWardHit(e, 10);
        }

        // Wąski korytarz wymusza ścieżkę przez (3,3); Osłona odrzuca tam gracza stojącego w (2,2).
        [Fact]
        public void StrideStopsBeforeEnemyPushedOntoMiddleOfPath()
        {
            Dice.SetSeed(1);
            BattleGrid grid = BattleGrid.Parse(
                "#####",
                "#..~#",
                "#...#",
                "##..#",
                "##..#");
            PlayerCombatant hero = Fighter(new GridPos(2, 2));
            MonsterCombatant boss = Boss(new GridPos(1, 1), ac: 10);
            Encounter e = Started(grid, boss, hero);

            ActionResult result = e.Stride(new GridPos(3, 4));

            Assert.True(result.Success, result.Message);
            Assert.Equal(new GridPos(3, 3), hero.Position);
            Assert.Equal(new GridPos(3, 2), boss.Position);
            Assert.Equal(2, boss.Actions.MainActions);
            Assert.Contains(e.Log, line => line.Contains("popiołem"));
            Assert.Contains("zatrzymuje się, droga jest zajęta", result.Message);
            AssertAshWardHit(e, 10);
        }

        // Zatrzymanie wypada na polu sojusznika, więc boss cofa się do ostatniego wolnego pola.
        [Fact]
        public void StrideBacktracksFromAllySquareWhenBlocked()
        {
            Dice.SetSeed(1);
            BattleGrid grid = BattleGrid.Parse(
                "#####",
                "#..~#",
                "#...#",
                "##..#",
                "##..#");
            PlayerCombatant hero = Fighter(new GridPos(2, 2));
            MonsterCombatant boss = Boss(new GridPos(1, 1), ac: 10);
            Target ally = new("Sojusznik", new GridPos(3, 2), reflex: 0, side: Side.Enemies);
            Encounter e = Started(grid, boss, hero, ally);

            ActionResult result = e.Stride(new GridPos(3, 4));

            Assert.True(result.Success, result.Message);
            Assert.Equal(new GridPos(3, 3), hero.Position);
            Assert.Equal(new GridPos(2, 1), boss.Position);
            Assert.NotEqual(ally.Position, boss.Position);
            Assert.Equal(2, boss.Actions.MainActions);
            Assert.Contains("zatrzymuje się, droga jest zajęta", result.Message);
            AssertAshWardHit(e, 10);
        }

        // Dwóch sojuszników z rzędu na końcu ścieżki: cofanie o dwa pola do ostatniego wolnego.
        [Fact]
        public void StrideBacktracksTwoSquaresWhenAlliesFillPathEnd()
        {
            Dice.SetSeed(1);
            BattleGrid grid = BattleGrid.Parse(
                ".#..",
                "....",
                "....",
                "....");
            PlayerCombatant hero = Fighter(new GridPos(1, 1));
            MonsterCombatant boss = Boss(new GridPos(0, 0), ac: 10);
            Target first = new("Sojusznik 1", new GridPos(0, 1), reflex: 0, side: Side.Enemies);
            Target second = new("Sojusznik 2", new GridPos(1, 2), reflex: 0, side: Side.Enemies);
            Encounter e = Started(grid, boss, hero, first, second);

            ActionResult result = e.Stride(new GridPos(3, 2));

            Assert.True(result.Success, result.Message);
            Assert.Equal(new GridPos(2, 2), hero.Position);
            Assert.Equal(new GridPos(0, 0), boss.Position);
            Assert.NotEqual(first.Position, boss.Position);
            Assert.NotEqual(second.Position, boss.Position);
            Assert.Equal(2, boss.Actions.MainActions);
            Assert.Contains("zatrzymuje się, droga jest zajęta", result.Message);
            AssertAshWardHit(e, 10);
        }

        // Sojusznik na pierwszym polu, wróg zaraz za nim: nie ma gdzie stanąć poza polem startowym.
        [Fact]
        public void StrideStaysAtStartWhenOnlyFreeSquareIsStart()
        {
            Dice.SetSeed(1);
            BattleGrid grid = BattleGrid.Parse(
                "....",
                "..~.");
            PlayerCombatant hero = Fighter(new GridPos(1, 0));
            MonsterCombatant boss = Boss(new GridPos(0, 0), ac: 10);
            Target ally = new("Sojusznik", new GridPos(1, 1), reflex: 0, side: Side.Enemies);
            Encounter e = Started(grid, boss, hero, ally);

            ActionResult result = e.Stride(new GridPos(3, 0));

            Assert.True(result.Success, result.Message);
            Assert.Equal(new GridPos(2, 0), hero.Position);
            Assert.Equal(new GridPos(0, 0), boss.Position);
            Assert.NotEqual(ally.Position, boss.Position);
            Assert.Equal(2, boss.Actions.MainActions);
            Assert.Contains("zatrzymuje się, droga jest zajęta", result.Message);
            AssertAshWardHit(e, 10);
        }

        // Wróg odepchnięty na środkowe pole ścieżki bez sojuszników: stop dokładnie przed nim.
        [Fact]
        public void StrideStopsDirectlyBeforeEnemyPushedOntoMiddlePath()
        {
            Dice.SetSeed(1);
            BattleGrid grid = BattleGrid.Parse(
                ".#..",
                "....",
                "....",
                "....");
            PlayerCombatant hero = Fighter(new GridPos(1, 1));
            MonsterCombatant boss = Boss(new GridPos(0, 0), ac: 10);
            Encounter e = Started(grid, boss, hero);

            ActionResult result = e.Stride(new GridPos(3, 2));

            Assert.True(result.Success, result.Message);
            Assert.Equal(new GridPos(2, 2), hero.Position);
            Assert.Equal(new GridPos(1, 2), boss.Position);
            Assert.Equal(2, boss.Actions.MainActions);
            Assert.Contains("zatrzymuje się, droga jest zajęta", result.Message);
            AssertAshWardHit(e, 10);
        }

        [Fact]
        public void StrideMessageShowsCostOnlyWhenMoveCompletes()
        {
            Dice.SetSeed(1);
            MonsterCombatant boss = Boss(new GridPos(0, 0), ac: 10);
            Target ally = new("Sojusznik", new GridPos(1, 0), reflex: 0, side: Side.Enemies);
            Target farFoe = new("Cel", new GridPos(5, 0), reflex: 0);
            Encounter full = Started(new BattleGrid(6, 1), boss, ally, farFoe);

            ActionResult completed = full.Stride(new GridPos(2, 0));
            Assert.True(completed.Success, completed.Message);
            Assert.Contains("idzie 10 stóp", completed.Message);

            Dice.SetSeed(1);
            BattleGrid grid = BattleGrid.Parse(
                ".#..",
                "....",
                "....",
                "....");
            PlayerCombatant hero = Fighter(new GridPos(1, 1));
            MonsterCombatant stoppedBoss = Boss(new GridPos(0, 0), ac: 10);
            Encounter stopped = Started(grid, stoppedBoss, hero);

            ActionResult shortened = stopped.Stride(new GridPos(3, 2));
            Assert.True(shortened.Success, shortened.Message);
            Assert.DoesNotContain("stóp", shortened.Message);
            Assert.DoesNotContain("20", shortened.Message);
            Assert.DoesNotContain("idzie", shortened.Message);
        }

        private static void AssertAshWardHit(Encounter e, int ac)
        {
            string line = e.Log.Last(l => l.Contains("Reactive Strike!"));
            Assert.Contains($"przeciw AC {ac + 2},", line);
            Assert.Contains("sukces", line);
            Assert.DoesNotContain("porażka", line);
        }

        [Fact]
        public void AiUsesNovaFirstButNotWhileProne()
        {
            Dice.SetSeed(7);
            MonsterCombatant boss = new(MonsterFactory.CreateAshLord(6, "Władca Popiołów", "boss_ash"), new GridPos(0, 0));
            Target foe = new("Bohater", new GridPos(2, 0), reflex: 0, hp: 500);
            Encounter e = Started(new BattleGrid(5, 1), boss, foe);

            Assert.True(EnemyAi.TakeAction(e));
            Assert.Contains(e.Log, line => line.Contains("Popielna Nova"));
            Assert.Equal(1, boss.Actions.MainActions);

            Dice.SetSeed(7);
            MonsterCombatant proneBoss = new(MonsterFactory.CreateAshLord(6, "Władca Popiołów", "boss_ash"), new GridPos(0, 0));
            proneBoss.IsProne = true;
            Target foe2 = new("Bohater", new GridPos(2, 0), reflex: 0, hp: 500);
            Encounter prone = Started(new BattleGrid(5, 1), proneBoss, foe2);

            // Task 5 może tu wstać, więc nie sprawdzamy wyniku; liczy się brak novy i brak zużycia licznika.
            EnemyAi.TakeAction(prone);
            Assert.DoesNotContain(prone.Log, line => line.Contains("Popielna Nova"));
            Assert.Equal(0, proneBoss.RoundsUntilRecharge);
        }

        [Fact]
        public void AiSkipsNovaWithoutTwoActions()
        {
            Dice.SetSeed(7);
            MonsterCombatant boss = new(MonsterFactory.CreateAshLord(6, "Władca Popiołów", "boss_ash"), new GridPos(0, 0));
            Target foe = new("Bohater", new GridPos(2, 0), reflex: 0, hp: 500);
            Encounter e = Started(new BattleGrid(5, 1), boss, foe);
            boss.Actions.UseMainAction(2);

            EnemyAi.TakeAction(e);

            Assert.DoesNotContain(e.Log, line => line.Contains("Popielna Nova"));
            // Jedna akcja poszła na ruch zwykłą ścieżką.
            Assert.Equal(0, boss.Actions.MainActions);
        }
    }
}
