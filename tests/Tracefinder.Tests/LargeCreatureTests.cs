using System.Collections.Generic;
using System.Linq;
using Tracefinder.Character;
using Tracefinder.Combat;
using Tracefinder.Gameplay;
using Tracefinder.World;
using Xunit;

namespace Tracefinder.Tests
{
    // Stworzenia zajmujące więcej niż jedno pole (Player Core s. 421-425)
    public class LargeCreatureTests
    {
        private static MonsterCombatant Monster(string name, int x, int y) => new(MonsterList.ByName(name), new GridPos(x, y));

        private static PlayerCombatant Hero(int x, int y, string name = "Bohater")
        {
            CharacterCore core = CampaignBot.MakeHero("Fighter");
            core.Name = name;
            return new PlayerCombatant(core, ClassList.Fighter, new GridPos(x, y));
        }

        private static Encounter Fight(BattleGrid grid, params Combatant[] units)
        {
            Encounter e = new(grid, units);
            e.Start();
            for (int i = 0; i < 20 && e.Current != units[0]; i++)
                e.EndTurn();
            Assert.Equal(units[0], e.Current);
            return e;
        }

        [Theory]
        [InlineData("Tiger", 2)]
        [InlineData("Mammoth", 3)]
        [InlineData("Cave Worm", 4)]
        [InlineData("Goblin Warrior", 1)]
        public void SpaceFollowsSize(string name, int width)
        {
            MonsterCombatant monster = Monster(name, 3, 3);
            Assert.Equal(width, monster.Width);
            Assert.Equal(width * width, monster.Cells.Distinct().Count());
            Encounter e = Fight(new BattleGrid(20, 12), Hero(15, 5), monster);
            Assert.All(monster.Cells, p => Assert.Equal(monster, e.UnitAt(p)));
            Assert.Null(e.UnitAt(new GridPos(3 + width, 3)));
        }

        [Fact]
        public void DistanceIsMeasuredFromTheEdge()
        {
            MonsterCombatant mammoth = Monster("Mammoth", 3, 3);
            Assert.Equal(5, BattleGrid.DistanceFeet(mammoth, new GridPos(6, 5)));
            Assert.Equal(5, BattleGrid.DistanceFeet(mammoth, new GridPos(2, 2)));
            Assert.Equal(0, BattleGrid.DistanceFeet(mammoth, new GridPos(4, 4)));
            Assert.Equal(15, BattleGrid.DistanceFeet(mammoth, new GridPos(8, 4)));
        }

        [Fact]
        public void WideCreatureNeedsWideGap()
        {
            BattleGrid grid = BattleGrid.Parse(
                "............",
                "............",
                "#####.######",
                "............",
                "............");
            Dictionary<GridPos, int> narrow = Movement.Reachable(grid, new GridPos(4, 0), 100, _ => false, _ => false);
            Dictionary<GridPos, int> wide = Movement.Reachable(grid, new GridPos(4, 0), 100, _ => false, _ => false, null, 2);
            Assert.Contains(new GridPos(5, 3), narrow.Keys);
            Assert.All(wide.Keys, p => Assert.Equal(0, p.Y));
            Assert.DoesNotContain(new GridPos(11, 0), wide.Keys);
        }

        // Bez drogi dla dwóch pól tygrys przeciska się, zamiast utknąć za ścianą
        [Fact]
        public void CreatureSqueezesWhenItCannotReachFoes()
        {
            BattleGrid grid = BattleGrid.Parse(
                "......#.....",
                "......#.....",
                "............",
                "......#.....",
                "......#.....");
            MonsterCombatant tiger = Monster("Tiger", 9, 1);
            Encounter e = Fight(grid, tiger, Hero(1, 2));
            Assert.Equal(1, tiger.Width);
            MonsterCombatant free = Monster("Tiger", 9, 1);
            Fight(new BattleGrid(12, 5), free, Hero(1, 2));
            Assert.Equal(2, free.Width);
        }

        [Fact]
        public void SpawnMovesCreatureToFreeSpace()
        {
            MonsterCombatant worm = Monster("Cave Worm", 18, 10);
            MonsterCombatant tiger = Monster("Tiger", 18, 9);
            BattleGrid grid = new(20, 12);
            Fight(grid, Hero(2, 5), worm, tiger);
            Assert.All(worm.Cells.Concat(tiger.Cells), p => Assert.True(grid.InBounds(p)));
            Assert.Empty(worm.Cells.Intersect(tiger.Cells));
        }

        [Theory]
        // Mamut 3x3 zajmuje pola 5-7 na 4-6
        [InlineData(4, 5, 8, 5, true)]
        [InlineData(4, 4, 8, 6, true)]
        [InlineData(4, 3, 8, 7, true)]
        [InlineData(6, 3, 6, 7, true)]
        [InlineData(4, 5, 6, 3, false)]
        [InlineData(4, 4, 4, 6, false)]
        [InlineData(3, 5, 8, 5, false)]
        public void FlankingUsesCentersOfSpaces(int ax, int ay, int bx, int by, bool flanked)
        {
            PlayerCombatant a = Hero(ax, ay, "A"), b = Hero(bx, by, "B");
            MonsterCombatant mammoth = Monster("Mammoth", 5, 4);
            Encounter e = Fight(new BattleGrid(20, 12), a, b, mammoth);
            Assert.Equal(flanked, e.IsFlanked(a, mammoth));
            Assert.Equal(flanked, e.IsFlanked(b, mammoth));
        }

        [Fact]
        public void HugeCreatureBetweenGivesStandardCover()
        {
            PlayerCombatant hero = Hero(2, 5);
            MonsterCombatant goblin = Monster("Goblin Warrior", 12, 5);
            Encounter huge = Fight(new BattleGrid(20, 12), hero, goblin, Monster("Mammoth", 6, 4));
            Assert.Equal(CoverLevel.Standard, huge.CoverBetween(hero.Position, goblin, hero));

            PlayerCombatant other = Hero(2, 5);
            MonsterCombatant target = Monster("Goblin Warrior", 12, 5);
            Encounter small = Fight(new BattleGrid(20, 12), other, target, Monster("Goblin Warrior", 6, 5));
            Assert.Equal(CoverLevel.Lesser, small.CoverBetween(other.Position, target, other));
        }

        [Fact]
        public void BurstHitsCreatureByAnyCell()
        {
            MonsterCombatant mammoth = Monster("Mammoth", 5, 4);
            Assert.True(mammoth.IsIn([new GridPos(7, 6)]));
            Assert.False(mammoth.IsIn([new GridPos(8, 6)]));
        }

        [Fact]
        public void EmanationStartsAtTheEdge()
        {
            MonsterCombatant mammoth = Monster("Mammoth", 6, 4);
            Encounter e = Fight(new BattleGrid(20, 12), mammoth, Hero(18, 5));
            Spell pulse = SpellList.All.First(s => s.Area?.Shape == "emanation" && s.Area.Feet == 30);
            HashSet<GridPos> cells = e.SpellCells(pulse, mammoth.Position, 1, pulse.Actions);
            Assert.Contains(new GridPos(14, 5), cells);
            Assert.DoesNotContain(new GridPos(15, 5), cells);
            Assert.Contains(new GridPos(0, 5), cells);
        }

        // Duży stwór dochodzi do bohatera na prawdziwych mapach i nigdy nie nachodzi na ścianę ani innych
        [Fact]
        public void LargeMonstersFightOnGeneratedMaps()
        {
            string[] names = ["Tiger", "Mammoth", "Cave Worm", "Tyrannosaurus", "Horned Dragon (Young)"];
            int struck = 0;
            for (int seed = 0; seed < 40; seed++)
            {
                Dice.SetSeed(seed);
                Biome biome = new[] { Biome.Plains, Biome.Forest, Biome.Mountains, Biome.Settlement }[seed % 4];
                Location map = seed % 5 == 4 ? LocationGenerator.GenerateInterior(seed, biome, MapStyle.Hall) : LocationGenerator.Generate(seed, 3, 4, biome);
                PlayerCombatant hero = Hero(map.PartySpawns[1].X, map.PartySpawns[1].Y);
                hero.Health.SetMaxHp(5000);
                hero.Health.SetToMaxHp();
                MonsterCombatant monster = Monster(names[seed % names.Length], map.EnemySpawns[0].X, map.EnemySpawns[0].Y);
                MonsterCombatant second = Monster("Tiger", map.EnemySpawns[2].X, map.EnemySpawns[2].Y);
                Encounter e = new(map.Grid, [hero, monster, second]);
                e.Start();
                for (int turn = 0; turn < 30 && e.State == EncounterState.InProgress; turn++)
                {
                    if (e.Current is MonsterCombatant)
                        EnemyAi.PlayTurn(e);
                    else
                        e.EndTurn();
                    Assert.All(monster.Cells.Concat(second.Cells), p => Assert.True(map.Grid.IsPassable(p) || monster.Flies, $"ziarno {seed}: {p}"));
                    if (hero.SwallowedBy == null)
                        Assert.Equal(monster.Width * monster.Width + second.Width * second.Width + 1, monster.Cells.Concat(second.Cells).Append(hero.Position).Distinct().Count());
                }
                if (hero.Health.CurrentHp < 5000)
                    struck++;
            }
            Assert.Equal(40, struck);
        }
    }
}
