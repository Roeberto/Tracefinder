using System;
using System.Linq;
using Tracefinder.Combat;
using Tracefinder.World;

namespace Tracefinder.Art
{
    // Zamienia siatkę walki na opis do namalowania: każde pole zasad dostaje teren i rekwizyt, który je tłumaczy
    public static class BattleScene
    {
        public static TileScene Build(Location location)
        {
            BattleGrid grid = location.Grid;
            TileScene scene = new(grid.Width, grid.Height, location.Seed) { CliffTop = location.Climate != Climate.Temperate ? Soil(location) : location.Biome == Biome.Mountains ? Ground.Rock : Ground.Grass };
            foreach (GridPos pos in grid.AllCells())
                scene[pos.X, pos.Y] = GroundFor(location, pos);
            foreach (MapRoom room in location.Rooms ?? [])
                Furnish(scene, location, room);
            if (location.Style != MapStyle.Outdoor)
                scene.Add("rug", grid.Width / 2.0, grid.Height / 2.0 + 0.5, 1);
            foreach (GridPos pos in grid.AllCells())
                Dress(scene, location, pos);
            if (location.Style == MapStyle.Outdoor)
                Lanterns(scene, location);
            return scene;
        }

        private static bool InRoom(Location location, GridPos pos) => location.Rooms != null
            && location.Rooms.Any(r => pos.X >= r.X && pos.Y >= r.Y && pos.X < r.X + r.Width && pos.Y < r.Y + r.Height);

        private static Ground Soil(Location location) => location.Climate switch
        {
            Climate.Snow => Ground.Snow,
            Climate.Desert => Ground.Sand,
            Climate.Swamp => Ground.Marsh,
            _ => Ground.Grass
        };

        private static Ground GroundFor(Location location, GridPos pos)
        {
            TerrainType terrain = location.Grid[pos];
            if (terrain == TerrainType.Water)
                return Ground.Water;
            // Przez rzekę prowadzi most, gdy jest droga, a inaczej bród
            if (location.Crossing?.Contains(pos) == true)
                return location.Road.Count > 0 ? Ground.Bridge : Ground.Sand;
            if (location.Road?.Contains(pos) == true && terrain == TerrainType.Floor)
                return Ground.Path;
            if (location.Style != MapStyle.Outdoor)
                return terrain == TerrainType.Wall ? Ground.Wall : location.Style == MapStyle.Hall ? Ground.Wood : InRoom(location, pos) ? Ground.Stone : Ground.Keep;
            if (terrain == TerrainType.Wall)
                return location.Biome == Biome.Settlement ? Ground.Wall : Ground.Cliff;
            if (InRoom(location, pos))
                return Ground.Wood;
            double patch = PixelCanvas.Noise(pos.X / 4.0, pos.Y / 4.0, location.Seed & 0xffff);
            if (terrain == TerrainType.Difficult)
                return location.Climate == Climate.Desert ? Ground.Rock : location.Biome == Biome.Mountains ? Ground.Path : Ground.Mud;
            if (location.Climate != Climate.Temperate && patch < 0.7)
                return location.Biome == Biome.Mountains && patch < 0.4 ? Ground.Rock : Soil(location);
            return location.Biome switch
            {
                Biome.Mountains => patch > 0.62 ? Ground.Path : Ground.Rock,
                Biome.Settlement => patch > 0.4 ? Ground.Path : Ground.Grass,
                Biome.Water => patch > 0.6 ? Ground.Sand : Ground.Grass,
                _ => patch > 0.68 ? Ground.Path : Ground.Grass
            };
        }

        private static void Furnish(TileScene scene, Location location, MapRoom room)
        {
            if (room.Width < 2 || room.Height < 2)
                return;
            double x = room.X + room.Width / 2.0;
            double y = room.Y + room.Height / 2.0;
            if (PixelCanvas.Rand(room.X, room.Y, location.Seed & 0xffff) < 0.6)
                scene.Add("rug", x, y + 0.5, room.X % 3);
            scene.Lights.Add(new SceneLight(x, y, 3.8));
        }

        private static void Dress(TileScene scene, Location location, GridPos pos)
        {
            double roll = PixelCanvas.Rand(pos.X, pos.Y, (location.Seed & 0xffff) + 5);
            int variant = (int)(PixelCanvas.Rand(pos.X, pos.Y, (location.Seed & 0xffff) + 9) * 1000);
            // Drobiazgi leżą nierówno, a to, co blokuje pole, stoi na jego środku
            void Add(string kind, double down = 0.92) => scene.Add(kind,
                pos.X + 0.5 + (down < 0.9 ? (variant % 7 - 3) * 0.08 : 0), pos.Y + down + (down < 0.9 ? (variant % 5 - 2) * 0.09 : 0), variant);
            string Pick(params string[] kinds) => kinds[Math.Min((int)(roll * kinds.Length), kinds.Length - 1)];
            bool outdoor = location.Style == MapStyle.Outdoor && !InRoom(location, pos);
            switch (location.Grid[pos])
            {
                case TerrainType.Pillar when location.Hearths != null && location.Hearths.Contains(pos):
                    Add("hearth");
                    scene.Lights.Add(new SceneLight(pos.X + 0.5, pos.Y + 0.5, 7));
                    break;
                case TerrainType.Pillar when !outdoor:
                    Add(location.Style == MapStyle.Keep && !InRoom(location, pos) ? "column" : location.Style == MapStyle.Hall && !InRoom(location, pos) ? Pick("table", "table", "barrel") : Pick("barrel", "crate", "bed"));
                    break;
                case TerrainType.Pillar:
                    Add(location.Biome switch
                    {
                        Biome.Forest or Biome.Plains when location.Climate == Climate.Snow => Pick("snowpine", "snowpine", "pine", "snowpine", "rock"),
                        Biome.Forest or Biome.Plains when location.Climate == Climate.Desert => Pick("rock", "deadtree", "pine", "rock"),
                        Biome.Forest or Biome.Plains when location.Climate == Climate.Swamp => Pick("deadtree", "tree", "deadtree", "stump"),
                        Biome.Mountains when location.Climate == Climate.Snow => Pick("rock", "rock", "snowpine"),
                        Biome.Forest => Pick("tree", "tree", "pine", "tree", "autumn", "pine"),
                        Biome.Mountains => Pick("rock", "rock", "pine"),
                        Biome.Settlement => Pick("barrel", "crate", "well", "barrel", "cart"),
                        _ => Pick("tree", "rock", "autumn")
                    });
                    break;
                case TerrainType.Difficult when !outdoor:
                    Add("debris", 0.7);
                    break;
                case TerrainType.Difficult:
                    if (roll < 0.75)
                        Add(location.Climate is Climate.Snow or Climate.Desert ? Pick("pebbles", "pebbles", "pebbles", "stump", "bones") : location.Biome == Biome.Mountains ? "pebbles" : location.Biome == Biome.Forest ? Pick("fern", "bush", "mushrooms", "stump") : Pick("reeds", "tuft", "bush"), 0.8);
                    break;
                case TerrainType.Water:
                    if (roll < 0.12)
                        Add(roll < 0.06 ? "reeds" : "lily", 0.7);
                    break;
                case TerrainType.Floor when outdoor && scene[pos.X, pos.Y] == Ground.Grass:
                    if (roll < 0.16)
                        Add(roll < 0.05 ? "flowers" : roll < 0.14 ? "tuft" : "mushrooms", 0.7);
                    break;
                case TerrainType.Floor when outdoor && roll < 0.08:
                    Add("pebbles", 0.7);
                    break;
            }
        }

        // Latarnie stoją na rogach pól, więc niczego nie zasłaniają w zasadach
        private static void Lanterns(TileScene scene, Location location)
        {
            int count = location.Biome == Biome.Settlement ? 6 : 3;
            Random random = new(location.Seed ^ 0x51ab);
            for (int i = 0, tries = 0; i < count && tries < 200; tries++)
            {
                GridPos pos = new(random.Next(2, location.Grid.Width - 2), random.Next(2, location.Grid.Height - 1));
                GridPos above = new(pos.X, pos.Y - 1);
                if (location.Grid[pos] != TerrainType.Floor || location.Grid[above] != TerrainType.Floor || InRoom(location, pos)
                    || scene.Lights.Any(l => Math.Abs(l.X - pos.X) + Math.Abs(l.Y - pos.Y) < 6))
                    continue;
                scene.Add("lamp", pos.X + 0.06, pos.Y + 0.1, i);
                scene.Lights.Add(new SceneLight(pos.X + 0.06, pos.Y - 0.6, 4.6));
                i++;
            }
        }
    }
}
