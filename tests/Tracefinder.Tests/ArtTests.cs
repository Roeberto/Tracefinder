using System;
using System.Collections.Generic;
using System.Linq;
using Tracefinder.Art;
using Tracefinder.Character;
using Tracefinder.Combat;
using Tracefinder.World;
using Xunit;

namespace Tracefinder.Tests
{
    public class ArtTests
    {
        private static int Painted(PixelCanvas canvas) => Enumerable.Range(0, canvas.Data.Length / 4).Count(i => canvas.Data[i * 4 + 3] > 0);

        private static void AssertAnimated(Look look, string name)
        {
            foreach (Motion motion in Enum.GetValues<Motion>())
            {
                List<byte[]> frames = new();
                for (int i = 0; i < FigurePainter.Frames(motion); i++)
                {
                    SpriteFrame frame = Sprites.Frame(look, Facing.Right, motion, i);
                    Assert.True(Painted(frame.Canvas) > 30, $"{name}: pusta klatka {motion} {i}");
                    frames.Add(frame.Canvas.Data);
                }
                Assert.True(frames.Any(f => !f.SequenceEqual(frames[0])), $"{name}: {motion} się nie rusza");
            }
        }

        [Fact]
        public void EveryMonsterIsPaintedInEveryMotion()
        {
            // Jeden rysunek na wygląd; powiększenie nie zmienia tego, co widać
            foreach (IGrouping<Look, Statblock> group in MonsterList.All.Select(MonsterList.StatblockOf).GroupBy(m => Bestiary.LookFor(m) with { Scale = 1 }))
                AssertAnimated(group.Key, group.First().Name);
        }

        [Fact]
        public void MonstersOutsideFamiliesHaveTheirOwnLook()
        {
            List<string> generic = MonsterList.All.Where(m => !Bestiary.Knows(m.Name)).Select(m => m.Name).ToList();
            Assert.True(generic.Count <= 25, string.Join(", ", generic));
        }

        [Theory]
        [InlineData("Giant Rat", BodyPlan.Quadruped)]
        [InlineData("Giant Ant", BodyPlan.Insect)]
        [InlineData("Viper", BodyPlan.Serpent)]
        public void NamesPointToTheRightBody(string name, BodyPlan plan)
        {
            Creature creature = Assert.IsType<Creature>(Bestiary.LookFor(name, "bandit", CreatureSize.Medium));
            Assert.Equal(plan, creature.Plan);
        }

        [Fact]
        public void EveryAncestryAndAppearanceOptionIsPainted()
        {
            Random random = new(4);
            foreach (Ancestry ancestry in AncestryList.All)
            {
                for (int i = 0; i < 6; i++)
                {
                    CharacterCore core = new() { Name = "Test", ClassID = "Fighter", Ancestry = ancestry, CustomLook = Appearance.Random(random, ancestry.Name) };
                    foreach (Facing facing in Enum.GetValues<Facing>())
                        Assert.True(Painted(Sprites.Frame(Looks.Of(core), facing, Motion.Idle, 0).Canvas) > 100, ancestry.Name);
                }
                AssertAnimated(Looks.Of(new CharacterCore { Name = "Test", ClassID = "Fighter", Ancestry = ancestry }), ancestry.Name);
            }
        }

        [Fact]
        public void AppearanceSurvivesSaving()
        {
            Appearance look = Appearance.Random(new Random(9), "Elf");
            CharacterCore core = new() { Name = "Test", ClassID = "Fighter", CustomLook = look };
            Assert.Equal(look, CharacterRepository.FromSave(CharacterRepository.ToSave(core)).Look);
            Assert.Null(CharacterRepository.FromSave(CharacterRepository.ToSave(new CharacterCore { Name = "Test", ClassID = "Fighter" })).CustomLook);
        }

        [Theory]
        [InlineData(Biome.Plains)]
        [InlineData(Biome.Forest)]
        [InlineData(Biome.Mountains)]
        [InlineData(Biome.Settlement)]
        [InlineData(Biome.Water)]
        public void BlockingCellsAreVisibleOnTheScene(Biome biome)
        {
            Location location = LocationGenerator.Generate(12, 3, 4, biome);
            TileScene scene = BattleScene.Build(location);
            foreach (GridPos pos in location.Grid.AllCells())
            {
                if (location.Grid[pos] == TerrainType.Pillar)
                    Assert.Contains(scene.Props, p => (int)p.X == pos.X && (int)p.Y == pos.Y && p.Kind != "lamp");
                if (location.Grid[pos] == TerrainType.Water)
                    Assert.Equal(Ground.Water, scene[pos.X, pos.Y]);
                if (location.Grid[pos] == TerrainType.Wall)
                    Assert.True(scene[pos.X, pos.Y] is Ground.Wall or Ground.Cliff);
            }
        }
    }
}
