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
    // Zwierzęcy towarzysze. Wartości: Archives of Nethys, Player Core s. 206-211.
    public class CompanionTests
    {
        private static readonly string[] Druid = ["Animal Order", "Mature Animal Companion (Druid)", "Incredible Companion (Druid)", "Specialized Companion (Druid)"];
        private static readonly string[] Ranger = ["Animal Companion (Ranger)", "Mature Animal Companion (Ranger)", "Incredible Companion (Ranger)", "Specialized Companion (Ranger)"];

        private static MonsterCombatant Foe(int x, int y, string name = "Bandyta", int hp = 5000)
        {
            MonsterCombatant foe = new(MonsterFactory.Create(MonsterFactory.Bandit, 1), new GridPos(x, y), name);
            foe.Health.SetMaxHp(hp);
            foe.Health.SetToMaxHp();
            return foe;
        }

        private static PlayerCombatant Owner(string cls, int level, string animal, params string[] options)
        {
            // Etapy tylko od poziomu, na którym można wziąć feat
            int[] levels = cls == "Druid" ? [1, 4, 8, 14] : [1, 6, 10, 16];
            IEnumerable<string> stages = (cls == "Druid" ? Druid : Ranger).Where((_, i) => levels[i] <= level);
            return ItemSetup.Hero(cls, level, new GridPos(3, 5), WeaponList.All.First(w => w.Name == "Mace"), [animal, .. stages, .. options]);
        }

        private static Encounter Fight(params Combatant[] units)
        {
            Encounter e = new(new BattleGrid(20, 12), units);
            e.Start();
            Until(e, units[0]);
            return e;
        }

        private static void Until(Encounter e, Combatant unit)
        {
            for (int i = 0; i < 40 && e.Current != unit; i++)
                e.EndTurn();
            Assert.Equal(unit, e.Current);
        }

        private static ActionResult Use(Encounter e, string name, GridPos at)
        {
            ActionResult result = e.UseAction(Encounter.AllActions.First(a => a.Name == name), at);
            Assert.True(result.Success, $"{name}: {result.Message}");
            return result;
        }

        private static CompanionCombatant Pet(Encounter e) => e.Combatants.OfType<CompanionCombatant>().Single();

        // ---------- statystyki ----------

        // Wilk: STR +2, DEX +3, CON +2, WIS +1, 6 HP z gatunku
        [Theory]
        [InlineData(1, CompanionStage.Young, 14, 16, 6, 1, 2)]
        [InlineData(4, CompanionStage.Mature, 42, 20, 10, 2, 3)]
        [InlineData(8, CompanionStage.Nimble, 86, 26, 16, 2, 6)]
        [InlineData(14, CompanionStage.Nimble, 146, 33, 25, 3, 8)]
        public void WolfGrowsWithFeats(int level, CompanionStage stage, int hp, int ac, int attack, int dice, int damage)
        {
            PlayerCombatant hero = Owner("Druid", level, "Wolf", "Nimble", "Tracker");
            AnimalCompanion wolf = hero.Companion;
            Assert.NotNull(wolf);
            Assert.Equal(("wolf", stage), (wolf.Type.Key, wolf.Stage));
            Statblock stats = wolf.ToStatblock(20);
            MonsterStrike jaws = Assert.Single(stats.Strikes);
            Assert.Equal((hp, ac, attack, dice, damage), (stats.MaxHp, stats.ArmorClass, jaws.AttackBonus, jaws.Weapon.DiceNumber, jaws.DamageBonus));
        }

        [Fact]
        public void RangerCanTakeEveryStage()
        {
            AnimalCompanion bear = Owner("Ranger", 16, "Bear", "Savage", "Wrecker").Companion;
            Assert.Equal(("bear", CompanionStage.Savage), (bear.Type.Key, bear.Stage));
            Assert.Equal(["wrecker"], bear.Special);
            Assert.Equal(CreatureSize.Large, bear.ToStatblock(20).Size);
        }

        [Fact]
        public void HeroWithoutFeatHasNoCompanion()
        {
            Assert.Null(ItemSetup.Hero("Fighter", 5, new GridPos(3, 5)).Companion);
            Encounter e = Fight(ItemSetup.Hero("Fighter", 5, new GridPos(3, 5)), Foe(8, 5));
            Assert.Equal(2, e.Combatants.Count);
            Assert.DoesNotContain(e.KnownActions(e.Current), a => a.Name.StartsWith("Command"));
        }

        // ---------- rozkazy ----------

        [Fact]
        public void CommandCostsOneActionAndGivesTwo()
        {
            PlayerCombatant hero = Owner("Druid", 1, "Wolf");
            MonsterCombatant foe = Foe(8, 5);
            Encounter e = Fight(hero, foe);
            CompanionCombatant wolf = Pet(e);
            Assert.Equal(5, BattleGrid.DistanceFeet(hero.Position, wolf.Position));
            Use(e, "Command: Attack", foe.Position);
            Assert.Equal(hero, e.Current);
            Assert.Equal(2, hero.Actions.MainActions);
            Assert.Equal(0, wolf.Actions.MainActions);
            Assert.Equal(1, wolf.Actions.AttacksThisTurn);
            Assert.Equal(5, BattleGrid.DistanceFeet(foe.Position, wolf.Position));
            Assert.False(e.UseAction(Encounter.AllActions.First(a => a.Name == "Command: Attack"), foe.Position).Success);
        }

        [Fact]
        public void YoungCompanionWaitsAndMatureActsAlone()
        {
            foreach ((int level, bool acts) in new[] { (1, false), (4, true) })
            {
                PlayerCombatant hero = Owner("Druid", level, "Wolf");
                MonsterCombatant foe = Foe(12, 5);
                Encounter e = Fight(hero, foe);
                CompanionCombatant wolf = Pet(e);
                GridPos start = wolf.Position;
                e.EndTurn();
                Assert.Equal(acts, e.Current == wolf);
                if (acts)
                {
                    Assert.Equal(1, wolf.Actions.MainActions);
                    EnemyAi.PlayTurn(e);
                }
                Assert.Equal(acts, wolf.Position != start);
            }
        }

        [Fact]
        public void CommandedMatureCompanionDoesNotActAgain()
        {
            PlayerCombatant hero = Owner("Druid", 4, "Wolf");
            MonsterCombatant foe = Foe(12, 5);
            Encounter e = Fight(hero, foe);
            Use(e, "Command: Attack", foe.Position);
            e.EndTurn();
            Assert.NotEqual(Pet(e), e.Current);
        }

        [Fact]
        public void CompanionsCryGivesThreeActions()
        {
            PlayerCombatant hero = Owner("Ranger", 4, "Wolf", "Companion's Cry");
            MonsterCombatant foe = Foe(6, 5);
            Encounter e = Fight(hero, foe);
            Use(e, "Companion's Cry", foe.Position);
            Assert.Equal(1, hero.Actions.MainActions);
            Assert.Equal(2, Pet(e).Actions.AttacksThisTurn);
        }

        [Fact]
        public void MoveOrderGoesToCell()
        {
            Encounter e = Fight(Owner("Druid", 1, "Wolf"), Foe(18, 5));
            Use(e, "Command: Move", new GridPos(8, 8));
            Assert.Equal(new GridPos(8, 8), Pet(e).Position);
        }

        // ---------- wsparcie i manewry ----------

        [Fact]
        public void WolfSupportSlowsHitFoe()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Owner("Druid", 1, "Wolf");
                MonsterCombatant foe = Foe(4, 5);
                Encounter e = Fight(hero, foe);
                int speed = foe.SpeedFeet;
                Use(e, "Command: Support", foe.Position);
                e.Strike(foe, hero.Strikes[0]);
                if (hero.Memory.LastStrike is not { HitForDamage: true, Critical: false })
                    return false;
                Assert.Equal(speed - 5, foe.SpeedFeet);
                e.EndTurn();
                Until(e, hero);
                Assert.False(hero.HasModifier("support"));
                return true;
            }, "wsparcie wilka");
        }

        [Fact]
        public void WolfTakedownKnocksDown()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Owner("Druid", 8, "Wolf", "Nimble");
                MonsterCombatant foe = Foe(5, 5);
                Encounter e = Fight(hero, foe);
                Pet(e).Position = new GridPos(5, 6);
                Use(e, "Command: Maneuver", foe.Position);
                return foe.IsProne;
            }, "Takedown");
        }

        [Fact]
        public void ManeuverNeedsAdvancedStage()
        {
            Encounter e = Fight(Owner("Druid", 4, "Wolf"), Foe(5, 5));
            ActionResult result = e.UseAction(Encounter.AllActions.First(a => a.Name == "Command: Maneuver"), new GridPos(5, 5));
            Assert.False(result.Success);
            Assert.Contains("zwinnego", result.Message);
        }

        [Fact]
        public void SideBySideAlwaysFlanks()
        {
            foreach (bool taken in new[] { false, true })
            {
                PlayerCombatant hero = Owner("Druid", 10, "Wolf", taken ? "Side by Side (Druid)" : "");
                MonsterCombatant foe = Foe(4, 5);
                Encounter e = Fight(hero, foe);
                Pet(e).Position = new GridPos(3, 4);
                Assert.Equal(taken, e.IsFlanked(hero, foe));
            }
        }

        [Fact]
        public void HuntPreyIsShared()
        {
            PlayerCombatant hero = Owner("Ranger", 1, "Wolf", "Flurry");
            MonsterCombatant foe = Foe(6, 5);
            Encounter e = Fight(hero, foe);
            Use(e, "Hunt Prey", foe.Position);
            Assert.Equal(foe, Pet(e).Memory.Prey);
            Assert.Equal(-3, Encounter.PenaltyFor(Pet(e), foe, false, 1));
        }

        // ---------- po walce i losowe walki ----------

        [Fact]
        public void FallenCompanionReturnsAfterRest()
        {
            PlayerCombatant hero = Owner("Druid", 1, "Wolf");
            MonsterCombatant foe = Foe(5, 5, hp: 1);
            Encounter e = Fight(hero, foe);
            CompanionCombatant wolf = Pet(e);
            e.DealDamage(foe, wolf, [new DamagePart(500, "slashing")]);
            Assert.True(wolf.IsOut);
            e.DealDamage(hero, foe, [new DamagePart(500, "slashing")]);
            e.EndTurn();
            Assert.Equal(EncounterState.Finished, e.State);
            Assert.True(hero.Core.CompanionDown);
            Assert.Equal(2, new Encounter(new BattleGrid(20, 12), [hero, Foe(5, 5)]).Combatants.Count);
            hero.Core.Rest();
            Assert.Equal(3, new Encounter(new BattleGrid(20, 12), [hero, Foe(5, 5)]).Combatants.Count);
        }

        [Fact]
        public void SaveKeepsAnimalAndItsState()
        {
            string directory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "tracefinder-" + Guid.NewGuid().ToString("N"));
            PlayerCombatant hero = Owner("Druid", 8, "Bear", "Savage");
            hero.Core.CompanionDown = true;
            CharacterRepository repository = new(directory);
            repository.Save(hero.Core);
            CharacterCore loaded = repository.Load(hero.Core.Name);
            System.IO.Directory.Delete(directory, true);
            Assert.True(loaded.CompanionDown);
            AnimalCompanion bear = AnimalCompanion.Of(loaded, ClassList.ByName("Druid"));
            Assert.Equal(("bear", CompanionStage.Savage), (bear.Type.Key, bear.Stage));
        }

        public static IEnumerable<object[]> Animals => AnimalCompanion.Types.SelectMany(t => new[] { "Nimble", "Savage" }.Select(f => new object[] { t.Label, f }));

        // Każde zwierzę wykonuje każdy rozkaz, a walka pozostaje spójna
        [Theory]
        [MemberData(nameof(Animals))]
        public void EveryAnimalFollowsEveryOrder(string animal, string form)
        {
            string[] orders = ["Command: Attack", "Command: Support", "Command: Maneuver", "Command: Move", "Companion's Cry"];
            HashSet<string> used = new();
            for (int seed = 0; seed < 12; seed++)
            {
                Dice.SetSeed(seed);
                Random random = new(seed);
                PlayerCombatant hero = Owner("Ranger", seed % 2 == 0 ? 10 : 16, animal, form, "Companion's Cry");
                BattleGrid grid = new(12, 10);
                grid[new GridPos(5, 4)] = TerrainType.Pillar;
                MonsterCombatant[] foes = [Foe(6, 5, "A", 300), Foe(8, 6, "B", 300)];
                Encounter e = new(grid, [hero, .. foes]);
                e.Start();
                for (int step = 0; step < 60 && e.State == EncounterState.InProgress; step++)
                {
                    if (e.Current != hero)
                    {
                        EnemyAi.PlayTurn(e);
                        continue;
                    }
                    CombatAction action = Encounter.AllActions.First(a => a.Name == orders[(seed + step) % orders.Length]);
                    List<GridPos> cells = e.ActionCells(action);
                    if (cells.Count > 0)
                    {
                        Use(e, action.Name, cells[random.Next(cells.Count)]);
                        used.Add(action.Name);
                    }
                    if (e.State == EncounterState.InProgress && e.Current == hero && (hero.Actions.MainActions == 0 || !EnemyAi.TakeAction(e)))
                        e.EndTurn();
                    List<GridPos> standing = e.Combatants.Where(c => !c.IsOut).Select(c => c.Position).ToList();
                    Assert.Equal(standing.Count, standing.Distinct().Count());
                    Assert.All(standing, p => Assert.True(grid.IsPassable(p)));
                }
            }
            Assert.Equal(orders.Length, used.Count);
        }
    }
}
