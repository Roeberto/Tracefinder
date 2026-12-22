using System;
using System.Collections.Generic;
using System.Linq;

namespace Tracefinder.Combat
{
    public enum TerrainType
    {
        Floor,
        Difficult,
        Water,
        Wall,
        Pillar
    }

    public readonly record struct GridPos(int X, int Y);

    // Zwykła struktura danych, bez zależności od sceny. Generator map albo ręczna mapa podają ją do Encounter.
    public class BattleGrid
    {
        public const int FeetPerSquare = 5;

        private readonly TerrainType[,] _cells;

        public int Width { get; }
        public int Height { get; }

        public BattleGrid(int width, int height)
        {
            if (width <= 0 || height <= 0)
                throw new ArgumentException("Siatka musi mieć dodatnie wymiary.");
            Width = width;
            Height = height;
            _cells = new TerrainType[width, height];
        }

        // Legenda: . podłoga, ; trudny teren, ~ woda, # ściana, o filar
        public static BattleGrid Parse(params string[] rows)
        {
            BattleGrid grid = new(rows[0].Length, rows.Length);
            for (int y = 0; y < rows.Length; y++)
            {
                if (rows[y].Length != grid.Width)
                    throw new ArgumentException($"Wiersz {y} ma inną długość niż pierwszy.");
                for (int x = 0; x < grid.Width; x++)
                    grid._cells[x, y] = TerrainFor(rows[y][x]);
            }
            return grid;
        }

        private static TerrainType TerrainFor(char symbol)
        {
            switch (symbol)
            {
                case '.':
                    return TerrainType.Floor;
                case ';':
                    return TerrainType.Difficult;
                case '~':
                    return TerrainType.Water;
                case '#':
                    return TerrainType.Wall;
                case 'o':
                    return TerrainType.Pillar;
                default:
                    throw new ArgumentException($"Nieznany symbol terenu: {symbol}");
            }
        }

        public TerrainType this[GridPos pos]
        {
            get => _cells[pos.X, pos.Y];
            set => _cells[pos.X, pos.Y] = value;
        }

        public bool InBounds(GridPos pos)
        {
            return pos.X >= 0 && pos.Y >= 0 && pos.X < Width && pos.Y < Height;
        }

        public bool IsPassable(GridPos pos)
        {
            if (!InBounds(pos))
                return false;
            TerrainType terrain = this[pos];
            return terrain == TerrainType.Floor || terrain == TerrainType.Difficult;
        }

        // Filar nie zasłania widoku, ale daje zasłonę i nadal jest bryłą, której rogu nie da się ściąć
        public bool BlocksSight(GridPos pos)
        {
            if (!InBounds(pos))
                return true;
            return this[pos] == TerrainType.Wall;
        }

        public bool IsSolid(GridPos pos)
        {
            if (!InBounds(pos))
                return true;
            TerrainType terrain = this[pos];
            return terrain == TerrainType.Wall || terrain == TerrainType.Pillar;
        }

        // Przekątne na przemian 5 i 10 stóp, czyli co druga liczy się podwójnie
        public static int DistanceFeet(GridPos a, GridPos b)
        {
            int dx = Math.Abs(a.X - b.X);
            int dy = Math.Abs(a.Y - b.Y);
            int longer = Math.Max(dx, dy);
            int shorter = Math.Min(dx, dy);
            return (longer + shorter / 2) * FeetPerSquare;
        }

        // Odległość od krawędzi do krawędzi, gdy jednostki zajmują kwadraty o podanych bokach
        public static int DistanceFeet(GridPos a, int widthA, GridPos b, int widthB)
        {
            return DistanceFeet(new GridPos(0, 0), new GridPos(Gap(a.X, widthA, b.X, widthB), Gap(a.Y, widthA, b.Y, widthB)));
        }

        private static int Gap(int a, int widthA, int b, int widthB) => Math.Max(Math.Max(b - (a + widthA - 1), a - (b + widthB - 1)), 0);

        public static int DistanceFeet(Combatant a, Combatant b) => DistanceFeet(a.Position, a.Width, b.Position, b.Width);
        public static int DistanceFeet(Combatant a, GridPos b) => DistanceFeet(a.Position, a.Width, b, 1);
        public static int DistanceFeet(GridPos a, Combatant b) => DistanceFeet(b, a);

        // Pola kwadratu o podanym boku; position to jego lewy górny róg
        public static IEnumerable<GridPos> Square(GridPos position, int width)
        {
            for (int y = 0; y < width; y++)
            {
                for (int x = 0; x < width; x++)
                    yield return new GridPos(position.X + x, position.Y + y);
            }
        }

        // Wystarczy jedna para pól, które się widzą
        public bool HasLineOfSight(Combatant from, Combatant to) => from.Cells.Any(a => to.Cells.Any(b => HasLineOfSight(a, b)));
        public bool HasLineOfSight(Combatant from, GridPos to) => from.Cells.Any(a => HasLineOfSight(a, to));
        public bool HasLineOfSight(GridPos from, Combatant to) => HasLineOfSight(to, from);

        // Krawędzie pola startowego i docelowego nie zasłaniają, liczą się tylko pola pomiędzy
        public bool HasLineOfSight(GridPos from, GridPos to)
        {
            foreach (GridPos cell in CellsBetween(from, to))
            {
                if (BlocksSight(cell))
                    return false;
            }
            return true;
        }

        // Pola na linii między dwoma polami, bez obu końców. Zasłona i linia widzenia liczą tę samą linię.
        public IEnumerable<GridPos> CellsBetween(GridPos from, GridPos to)
        {
            int x = from.X;
            int y = from.Y;
            int dx = Math.Abs(to.X - x);
            int dy = -Math.Abs(to.Y - y);
            int stepX = x < to.X ? 1 : -1;
            int stepY = y < to.Y ? 1 : -1;
            int error = dx + dy;

            while (x != to.X || y != to.Y)
            {
                int doubled = 2 * error;
                if (doubled >= dy)
                {
                    error += dy;
                    x += stepX;
                }
                if (doubled <= dx)
                {
                    error += dx;
                    y += stepY;
                }

                GridPos current = new(x, y);
                if (current != to)
                    yield return current;
            }
        }

        public IEnumerable<GridPos> AllCells()
        {
            for (int y = 0; y < Height; y++)
            {
                for (int x = 0; x < Width; x++)
                    yield return new GridPos(x, y);
            }
        }
    }
}
