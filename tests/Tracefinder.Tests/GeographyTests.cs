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
    public class GeographyTests
    {
        private static Campaign World(int seed) => Campaign.New(seed, new CharacterCore { Name = "Test", ClassID = "Fighter" });

        [Fact]
        public void SameSeed_GivesTheSameWorld()
        {
            Geography a = World(42).Geography;
            Geography b = World(42).Geography;
            Assert.Equal(a.Regions, b.Regions);
            for (int y = 0; y < a.Map.Height; y++)
            {
                for (int x = 0; x < a.Map.Width; x++)
                    Assert.Equal((a.RoadsAt(x, y), a.RiversAt(x, y), a.ClimateOf(x, y)), (b.RoadsAt(x, y), b.RiversAt(x, y), b.ClimateOf(x, y)));
            }
        }

        [Fact]
        public void EveryLandCell_BelongsToANamedRegion()
        {
            for (int seed = 1; seed <= 25; seed++)
            {
                Geography land = World(seed * 37).Geography;
                Assert.InRange(land.Regions.Count, 3, 20);
                Assert.Equal(land.Regions.Count, land.Regions.Select(r => r.Name).Distinct().Count());
                for (int y = 0; y < land.Map.Height; y++)
                {
                    for (int x = 0; x < land.Map.Width; x++)
                    {
                        Region region = land.RegionAt(x, y);
                        Assert.Equal(WorldMap.IsVisitable(land.Map[x, y]), region != null);
                        if (region != null)
                            Assert.True(x >= region.Left && x <= region.Right && y >= region.Top && y <= region.Bottom);
                    }
                }
            }
        }

        [Fact]
        public void Roads_JoinEverySite()
        {
            for (int seed = 1; seed <= 25; seed++)
            {
                Campaign c = World(seed * 53);
                HashSet<(int, int)> seen = [(c.StartTown.X, c.StartTown.Y)];
                Queue<(int X, int Y)> queue = new([(c.StartTown.X, c.StartTown.Y)]);
                while (queue.TryDequeue(out (int X, int Y) cell))
                {
                    foreach ((Links link, Links back, int dx, int dy) in new[] { (Links.North, Links.South, 0, -1), (Links.South, Links.North, 0, 1), (Links.East, Links.West, 1, 0), (Links.West, Links.East, -1, 0) })
                    {
                        if ((c.Geography.RoadsAt(cell.X, cell.Y) & link) == 0)
                            continue;
                        (int X, int Y) next = (cell.X + dx, cell.Y + dy);
                        Assert.True((c.Geography.RoadsAt(next.X, next.Y) & back) != 0, "droga ma dwa końce");
                        Assert.True(c.CanWalk(next.X, next.Y), "droga idzie lądem");
                        if (seen.Add(next))
                            queue.Enqueue(next);
                    }
                }
                Assert.All(c.Sites, s => Assert.Contains((s.X, s.Y), seen));
            }
        }

        [Fact]
        public void PathBetween_WalksCellByCellOnLand()
        {
            Campaign c = World(7);
            Site target = c.Sites.First(s => s.Kind == SiteKind.Fortress);
            List<(int X, int Y)> path = c.Geography.PathBetween((c.X, c.Y), (target.X, target.Y));
            Assert.Equal((target.X, target.Y), path[^1]);
            Assert.All(path, p => Assert.True(c.CanWalk(p.X, p.Y)));
            Assert.All(path.Zip(path.Skip(1)), s => Assert.Equal(1, Math.Abs(s.First.X - s.Second.X) + Math.Abs(s.First.Y - s.Second.Y)));
        }

        [Fact]
        public void PathBetween_IsNullAcrossWater()
        {
            Campaign c = World(7);
            (int X, int Y) sea = (from y in Enumerable.Range(0, c.Map.Height) from x in Enumerable.Range(0, c.Map.Width) where c.Map[x, y] == Biome.Water select (x, y)).First();
            Assert.Null(c.Geography.PathBetween((c.X, c.Y), sea));
        }

        // Rzeka i droga z mapy świata są w walce, a strony zawsze mogą do siebie dojść
        [Fact]
        public void RiverAndRoad_ShowUpInBattle_AndStayCrossable()
        {
            foreach (Biome biome in new[] { Biome.Plains, Biome.Forest, Biome.Mountains, Biome.Settlement })
            {
                for (int seed = 0; seed < 40; seed++)
                {
                    foreach (bool road in new[] { true, false })
                    {
                        Location l = LocationGenerator.Generate(seed, 3, 4, biome, around: new Surroundings(Climate.Snow, road, true));
                        Assert.Contains(l.Grid.AllCells(), p => l.Grid[p] == TerrainType.Water);
                        Assert.NotEmpty(l.Crossing);
                        Assert.Equal(road, l.Road.Count > 0);
                        Assert.All(l.EnemySpawns, p => Assert.True(LocationGenerator.Reaches(l.Grid, l.PartySpawns[1], p), $"{biome} {seed}"));
                        TileScene scene = BattleScene.Build(l);
                        Assert.All(l.Crossing, p => Assert.NotEqual(Ground.Water, scene[p.X, p.Y]));
                    }
                }
            }
        }

        [Fact]
        public void PaintedWorld_IsRepeatable()
        {
            Campaign c = World(5);
            PixelCanvas a = WorldPainter.Paint(c.Map, c.Geography);
            Assert.Equal((c.Map.Width * WorldPainter.Cell, c.Map.Height * WorldPainter.Cell), (a.Width, a.Height));
            Assert.Equal(a.Data, WorldPainter.Paint(c.Map, c.Geography).Data);
        }

        // Środek każdego pola lądu jest suchy albo ma most, rzekę lub rozlewisko, a morze zostaje morzem
        [Fact]
        public void WorldScene_MatchesTheMap()
        {
            Campaign c = World(11);
            TileScene scene = WorldScene.Build(c.Map, c.Geography, c.Sites);
            for (int y = 0; y < c.Map.Height; y++)
            {
                for (int x = 0; x < c.Map.Width; x++)
                {
                    Ground middle = scene[x * WorldScene.TilesPerCell + 1, y * WorldScene.TilesPerCell + 1];
                    if (c.Map[x, y] == Biome.Water)
                        Assert.Equal(Ground.Water, middle);
                    else if (c.Geography.ClimateOf(x, y) != Climate.Swamp && c.Geography.RoadsAt(x, y) != Links.None)
                        Assert.NotEqual(Ground.Water, middle);
                }
            }
            Assert.All(scene.Props, p => Assert.NotNull(PropPainter.Sprite(p.Kind, p.Variant)));
        }
    }
}
