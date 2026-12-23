using System;
using System.Collections.Generic;
using System.Linq;
using Tracefinder.Combat;

namespace Tracefinder.World
{
    public enum MapStyle
    {
        Outdoor,
        Hall,
        Keep
    }

    public readonly record struct MapRoom(int X, int Y, int Width, int Height);

    // To, co na mapie świata przechodzi przez pole i ma być widać w walce
    public sealed record Surroundings(Climate Climate = Climate.Temperate, bool Road = false, bool River = false);

    public record Location(BattleGrid Grid, Biome Biome, int Seed, IReadOnlyList<GridPos> PartySpawns, IReadOnlyList<GridPos> EnemySpawns, MapStyle Style = MapStyle.Outdoor, IReadOnlyList<MapRoom> Rooms = null, IReadOnlyList<GridPos> Hearths = null, Climate Climate = Climate.Temperate, IReadOnlySet<GridPos> Road = null, IReadOnlySet<GridPos> Crossing = null);

    public static class LocationGenerator
    {
        public const int DefaultWidth = 24;
        public const int DefaultHeight = 16;
        private const int SpawnZoneColumns = 3;
        private const int SpawnSlots = 4;

        [ThreadStatic]
        private static List<MapRoom> _roomsStorage;
        private static List<MapRoom> _rooms => _roomsStorage ??= new List<MapRoom>();

        public static Location Generate(int worldSeed, int worldX, int worldY, Biome biome, int width = DefaultWidth, int height = DefaultHeight, Surroundings around = null)
        {
            int seed = WorldMap.LocationSeed(worldSeed, worldX, worldY);
            Random random = new(seed);
            BattleGrid grid = new(width, height);
            _rooms.Clear();

            switch (biome)
            {
                case Biome.Plains:
                    Scatter(grid, random, TerrainType.Difficult, 6, 3);
                    Sprinkle(grid, random, TerrainType.Pillar, 4);
                    break;
                case Biome.Forest:
                    Scatter(grid, random, TerrainType.Difficult, 10, 3);
                    Sprinkle(grid, random, TerrainType.Pillar, width * height / 9);
                    break;
                case Biome.Mountains:
                    Scatter(grid, random, TerrainType.Wall, 6, 3);
                    Scatter(grid, random, TerrainType.Difficult, 8, 2);
                    break;
                case Biome.Settlement:
                    Buildings(grid, random, 5);
                    Sprinkle(grid, random, TerrainType.Difficult, 8);
                    break;
                case Biome.Water:
                    Scatter(grid, random, TerrainType.Water, 7, 4);
                    break;
                default:
                    throw new ArgumentException($"Unknown biome: {biome}");
            }

            around ??= new Surroundings();
            HashSet<GridPos> river = around.River ? DigRiver(grid, random) : new HashSet<GridPos>();
            HashSet<GridPos> road = around.Road || around.River ? LayRoad(grid, random, river, around.Road) : new HashSet<GridPos>();
            ClearSpawnZones(grid);
            ConnectSpawnZones(grid, random);
            HashSet<GridPos> crossing = new(river.Where(p => grid[p] != TerrainType.Water));
            return new Location(grid, biome, seed, Spawns(grid, 1), Spawns(grid, width - 2), MapStyle.Outdoor, _rooms.ToArray(), null, around.Climate, road, crossing);
        }

        // Rzeka płynie z góry na dół między stronami, szeroka na dwa pola
        private static HashSet<GridPos> DigRiver(BattleGrid grid, Random random)
        {
            HashSet<GridPos> river = new();
            int x = random.Next(grid.Width / 2 - 3, grid.Width / 2 + 2);
            for (int y = 0; y < grid.Height; y++)
            {
                for (int i = 0; i < 2; i++)
                    river.Add(new GridPos(x + i, y));
                // Przy przeprawie koryto jest proste, żeby most miał równe brzegi
                if (Math.Abs(y - grid.Height / 2) > 4 && random.Next(2) == 0)
                    x = Math.Clamp(x + random.Next(-1, 2), SpawnZoneColumns + 2, grid.Width - SpawnZoneColumns - 4);
            }
            foreach (GridPos pos in river)
                grid[pos] = TerrainType.Water;
            return river;
        }

        // Gościniec w poprzek mapy, szeroki na dwa pola. Bez drogi zostaje samo przejście przez rzekę: bród w trudnym terenie.
        private static HashSet<GridPos> LayRoad(BattleGrid grid, Random random, HashSet<GridPos> river, bool paved)
        {
            HashSet<GridPos> road = new();
            int y = random.Next(grid.Height / 2 - 3, grid.Height / 2 + 2);
            for (int x = 0; x < grid.Width; x++)
            {
                for (int i = 0; i < 2; i++)
                {
                    GridPos pos = new(x, y + i);
                    if (!paved && !river.Contains(pos))
                        continue;
                    grid[pos] = paved ? TerrainType.Floor : TerrainType.Difficult;
                    if (paved)
                        road.Add(pos);
                }
                // Most jest prosty, więc droga skręca tylko z dala od wody
                bool bank = river.Contains(new GridPos(x, y)) || river.Contains(new GridPos(x + 1, y)) || river.Contains(new GridPos(x + 2, y));
                if (paved && !bank && random.Next(4) == 0)
                    y = Math.Clamp(y + random.Next(-1, 2), 2, grid.Height - 4);
            }
            return road;
        }

        // Wnętrze: wielka sala z rzędami izb u góry i na dole. Strony startowe to wolne pasy po obu krańcach sali.
        public static Location GenerateInterior(int seed, Biome biome, MapStyle style, int width = DefaultWidth, int height = DefaultHeight)
        {
            const int roomDepth = 4;
            Random random = new(seed);
            BattleGrid grid = new(width, height);
            List<MapRoom> rooms = new();

            for (int x = 0; x < width; x++)
            {
                grid[new GridPos(x, 0)] = TerrainType.Wall;
                grid[new GridPos(x, height - 1)] = TerrainType.Wall;
            }
            for (int y = 0; y < height; y++)
            {
                grid[new GridPos(0, y)] = TerrainType.Wall;
                grid[new GridPos(width - 1, y)] = TerrainType.Wall;
            }

            int left = SpawnZoneColumns + 2;
            int right = width - SpawnZoneColumns - 3;
            RoomRow(grid, random, rooms, left, right, 1, roomDepth, roomDepth);
            RoomRow(grid, random, rooms, left, right, height - 1 - roomDepth, height - 2, height - 1 - roomDepth);

            int hallTop = roomDepth + 1;
            int hallBottom = height - 2 - roomDepth;
            if (style == MapStyle.Keep)
            {
                for (int x = left + 2; x < right - 1; x += 4)
                {
                    grid[new GridPos(x, hallTop + 1)] = TerrainType.Pillar;
                    grid[new GridPos(x, hallBottom - 1)] = TerrainType.Pillar;
                }
            }
            else
            {
                for (int i = 0; i < 5; i++)
                    grid[new GridPos(random.Next(left + 1, right), random.Next(hallTop + 1, hallBottom))] = TerrainType.Pillar;
            }
            for (int i = 0; i < 7; i++)
                grid[new GridPos(random.Next(left, right + 1), random.Next(hallTop, hallBottom + 1))] = TerrainType.Difficult;

            // Paleniska i meble wyglądają na pełne, więc naprawdę blokują przejście
            int hallMiddle = (hallTop + hallBottom) / 2;
            List<GridPos> hearths = new() { new GridPos(width / 2 - 5, hallMiddle), new GridPos(width / 2 + 4, hallMiddle) };
            foreach (GridPos hearth in hearths)
                grid[hearth] = TerrainType.Pillar;
            foreach (MapRoom room in rooms)
            {
                int far = room.Y <= hallTop ? room.Y : room.Y + room.Height - 1;
                grid[new GridPos(room.X, far)] = TerrainType.Pillar;
                if (room.Width >= 3)
                    grid[new GridPos(room.X + room.Width - 1, far)] = TerrainType.Pillar;
            }

            List<GridPos> party = Spawns(grid, 1);
            List<GridPos> enemies = Spawns(grid, width - 2);
            if (!Reaches(grid, party[1], enemies[0]))
            {
                int row = (hallTop + hallBottom) / 2;
                for (int x = 1; x < width - 1; x++)
                    grid[new GridPos(x, row)] = TerrainType.Floor;
            }
            return new Location(grid, biome, seed, party, enemies, style, rooms, hearths);
        }

        // Rząd izb między wierszami top i bottom, a wiersz door to ściana z wejściami do sali
        private static void RoomRow(BattleGrid grid, Random random, List<MapRoom> rooms, int left, int right, int top, int bottom, int door)
        {
            for (int y = top; y <= bottom; y++)
            {
                grid[new GridPos(left, y)] = TerrainType.Wall;
                grid[new GridPos(right, y)] = TerrainType.Wall;
            }
            for (int x = left; x <= right; x++)
                grid[new GridPos(x, door)] = TerrainType.Wall;

            int roomTop = door == bottom ? top : top + 1;
            int roomHeight = bottom - top;
            int start = left;
            while (start < right)
            {
                int end = Math.Min(start + random.Next(4, 7), right);
                if (right - end < 3)
                    end = right;
                for (int y = top; y <= bottom; y++)
                    grid[new GridPos(end, y)] = TerrainType.Wall;
                grid[new GridPos((start + end) / 2, door)] = TerrainType.Floor;
                rooms.Add(new MapRoom(start + 1, roomTop, end - start - 1, roomHeight));
                start = end;
            }
        }

        private static void Scatter(BattleGrid grid, Random random, TerrainType terrain, int patches, int radius)
        {
            for (int i = 0; i < patches; i++)
            {
                int cx = random.Next(grid.Width);
                int cy = random.Next(grid.Height);
                int r = random.Next(1, radius + 1);
                for (int y = cy - r; y <= cy + r; y++)
                {
                    for (int x = cx - r; x <= cx + r; x++)
                    {
                        GridPos pos = new(x, y);
                        if (grid.InBounds(pos) && (x - cx) * (x - cx) + (y - cy) * (y - cy) <= r * r)
                            grid[pos] = terrain;
                    }
                }
            }
        }

        private static void Sprinkle(BattleGrid grid, Random random, TerrainType terrain, int count)
        {
            for (int i = 0; i < count; i++)
                grid[new GridPos(random.Next(grid.Width), random.Next(grid.Height))] = terrain;
        }

        private static void Buildings(BattleGrid grid, Random random, int count)
        {
            for (int i = 0; i < count; i++)
            {
                int w = random.Next(4, 7);
                int h = random.Next(3, 6);
                int left = random.Next(SpawnZoneColumns, Math.Max(SpawnZoneColumns + 1, grid.Width - SpawnZoneColumns - w));
                int top = random.Next(0, Math.Max(1, grid.Height - h));
                _rooms.Add(new MapRoom(left + 1, top + 1, w - 2, h - 2));
                for (int y = top; y < top + h && y < grid.Height; y++)
                {
                    for (int x = left; x < left + w && x < grid.Width; x++)
                    {
                        bool edge = x == left || x == left + w - 1 || y == top || y == top + h - 1;
                        if (edge)
                            grid[new GridPos(x, y)] = TerrainType.Wall;
                    }
                }
                // Wejście do budynku
                int doorX = left + w / 2;
                int doorY = random.Next(2) == 0 ? top : top + h - 1;
                GridPos door = new(doorX, doorY);
                if (grid.InBounds(door))
                    grid[door] = TerrainType.Floor;
            }
        }

        private static void ClearSpawnZones(BattleGrid grid)
        {
            for (int y = 0; y < grid.Height; y++)
            {
                for (int i = 0; i < SpawnZoneColumns; i++)
                {
                    grid[new GridPos(i, y)] = TerrainType.Floor;
                    grid[new GridPos(grid.Width - 1 - i, y)] = TerrainType.Floor;
                }
            }
        }

        // Gdy teren odciął strony od siebie, przebija przejście przez całą szerokość mapy
        private static void ConnectSpawnZones(BattleGrid grid, Random random)
        {
            if (Reaches(grid, new GridPos(0, 0), new GridPos(grid.Width - 1, 0)))
                return;

            int row = random.Next(grid.Height);
            for (int x = 0; x < grid.Width; x++)
            {
                GridPos pos = new(x, row);
                if (!grid.IsPassable(pos))
                    grid[pos] = TerrainType.Floor;
            }
        }

        public static bool Reaches(BattleGrid grid, GridPos from, GridPos to)
        {
            return from == to || Movement.Reachable(grid, from, int.MaxValue / 2, _ => false, _ => false).ContainsKey(to);
        }

        private static List<GridPos> Spawns(BattleGrid grid, int column)
        {
            List<GridPos> spawns = new();
            for (int i = 0; i < SpawnSlots; i++)
                spawns.Add(new GridPos(column, (i + 1) * grid.Height / (SpawnSlots + 1)));
            return spawns;
        }
    }
}
