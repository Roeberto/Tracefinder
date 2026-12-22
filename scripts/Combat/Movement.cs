using System;
using System.Collections.Generic;
using System.Linq;

namespace Tracefinder.Combat
{
    // Najtańsza ścieżka do pola: Squares zawiera pole startowe i docelowe, CostFeet jest sumą kosztów.
    public sealed record MovePath(IReadOnlyList<GridPos> Squares, int CostFeet);

    // Strefy zaklęć i lot zmieniają koszt pól, a woda jest przejezdna tylko w powietrzu
    public sealed record MoveTerrain(Func<GridPos, bool> IsDifficult, bool OverWater);

    public static class Movement
    {
        private static readonly (int X, int Y)[] Directions =
        [
            (1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (1, -1), (-1, 1), (-1, -1)
        ];

        private sealed class SearchResult
        {
            public Dictionary<(GridPos Pos, bool OddDiagonal), int> Cost { get; } = new();
            public Dictionary<(GridPos Pos, bool OddDiagonal), (GridPos Pos, bool OddDiagonal)> Previous { get; } = new();
        }

        // Pola osiągalne za budżet stóp i ich koszt. Przez isBlocked (wrogowie) nie da się przejść,
        // a na isOccupied (każda inna jednostka) nie da się stanąć.
        public static Dictionary<GridPos, int> Reachable(
            BattleGrid grid,
            GridPos start,
            int budgetFeet,
            Func<GridPos, bool> isBlocked,
            Func<GridPos, bool> isOccupied,
            MoveTerrain terrain = null,
            int width = 1)
        {
            Dictionary<GridPos, int> result = new();
            Search(grid, [start], budgetFeet, isBlocked, isOccupied, result, false, terrain, width);
            return result;
        }

        // Koszt drogi do każdego pola od najbliższego z pól startowych, bez zważania na jednostki
        public static Dictionary<GridPos, int> Distances(BattleGrid grid, IReadOnlyCollection<GridPos> starts, int budgetFeet, int width, Func<GridPos, bool> isBlocked = null)
        {
            Dictionary<GridPos, int> result = new();
            Search(grid, starts, budgetFeet, isBlocked ?? (_ => false), _ => false, result, false, null, width);
            foreach (GridPos start in starts)
                result[start] = 0;
            return result;
        }

        // Odtwarza najtańszą ścieżkę do celu; jej koszt jest zgodny z Reachable dla tego samego pola.
        public static MovePath CheapestPath(
            BattleGrid grid,
            GridPos start,
            int budgetFeet,
            GridPos destination,
            Func<GridPos, bool> isBlocked,
            Func<GridPos, bool> isOccupied,
            MoveTerrain terrain = null,
            int width = 1)
        {
            if (destination == start || Any(destination, width, isOccupied))
                return null;
            return PathsFrom(grid, start, budgetFeet, isBlocked, isOccupied, terrain, width)(destination);
        }

        // Jedno przeszukanie dla wielu celów: zwraca funkcję, która podaje najtańszą drogę do pola albo null
        public static Func<GridPos, MovePath> PathsFrom(
            BattleGrid grid,
            GridPos start,
            int budgetFeet,
            Func<GridPos, bool> isBlocked,
            Func<GridPos, bool> isOccupied,
            MoveTerrain terrain = null,
            int width = 1)
        {
            SearchResult search = Search(grid, [start], budgetFeet, isBlocked, isOccupied, null, true, terrain, width);
            return destination => destination == start || Any(destination, width, isOccupied) ? null : PathTo(search, destination);
        }

        private static MovePath PathTo(SearchResult search, GridPos destination)
        {
            (GridPos Pos, bool OddDiagonal)? best = null;
            int bestCost = int.MaxValue;
            foreach (bool oddDiagonal in new[] { false, true })
            {
                if (search.Cost.TryGetValue((destination, oddDiagonal), out int cost) && cost < bestCost)
                {
                    best = (destination, oddDiagonal);
                    bestCost = cost;
                }
            }
            if (best == null)
                return null;

            List<GridPos> squares = new();
            (GridPos Pos, bool OddDiagonal) state = best.Value;
            while (true)
            {
                squares.Add(state.Pos);
                if (!search.Previous.TryGetValue((state.Pos, state.OddDiagonal), out (GridPos Pos, bool OddDiagonal) previous))
                    break;
                state = previous;
            }
            squares.Reverse();
            return new MovePath(squares, bestCost);
        }

        // Wspólne przeszukiwanie stanów (pole, parzystość przekątnej) dla Reachable i CheapestPath.
        // Pole oznacza lewy górny róg kwadratu o boku width, a warunki dotyczą każdego pola pod nim.
        private static SearchResult Search(
            BattleGrid grid,
            IReadOnlyCollection<GridPos> starts,
            int budgetFeet,
            Func<GridPos, bool> isBlocked,
            Func<GridPos, bool> isOccupied,
            Dictionary<GridPos, int> result,
            bool trackPath,
            MoveTerrain terrain,
            int width)
        {
            terrain ??= new MoveTerrain(pos => grid[pos] == TerrainType.Difficult, false);
            SearchResult search = new();
            PriorityQueue<(GridPos Pos, bool OddDiagonal, int Cost), int> queue = new();
            foreach (GridPos start in starts)
            {
                search.Cost[(start, false)] = 0;
                queue.Enqueue((start, false, 0), 0);
            }

            while (queue.Count > 0)
            {
                (GridPos pos, bool oddDiagonal, int cost) = queue.Dequeue();
                if (search.Cost[(pos, oddDiagonal)] < cost)
                    continue;

                if (result != null && !starts.Contains(pos) && !Any(pos, width, isOccupied) && (!result.TryGetValue(pos, out int known) || cost < known))
                    result[pos] = cost;

                foreach ((int dx, int dy) in Directions)
                {
                    GridPos next = new(pos.X + dx, pos.Y + dy);
                    if (!CanEnter(grid, pos, next, terrain.OverWater, width) || Any(next, width, isBlocked))
                        continue;

                    bool diagonal = dx != 0 && dy != 0;
                    int stepCost = diagonal && oddDiagonal ? 10 : BattleGrid.FeetPerSquare;
                    if (Any(next, width, terrain.IsDifficult))
                        stepCost += BattleGrid.FeetPerSquare;

                    int nextCost = cost + stepCost;
                    if (nextCost > budgetFeet)
                        continue;

                    bool nextOdd = diagonal ? !oddDiagonal : oddDiagonal;
                    if (!search.Cost.TryGetValue((next, nextOdd), out int previous) || nextCost < previous)
                    {
                        search.Cost[(next, nextOdd)] = nextCost;
                        if (trackPath)
                            search.Previous[(next, nextOdd)] = (pos, oddDiagonal);
                        queue.Enqueue((next, nextOdd, nextCost), nextCost);
                    }
                }
            }
            return search;
        }

        // Step to jedno pole, nie wolno nim wejść na trudny teren
        public static List<GridPos> StepTargets(BattleGrid grid, GridPos start, Func<GridPos, bool> isOccupied, MoveTerrain terrain = null, int width = 1)
        {
            terrain ??= new MoveTerrain(pos => grid[pos] == TerrainType.Difficult, false);
            List<GridPos> targets = new();
            foreach ((int dx, int dy) in Directions)
            {
                GridPos next = new(start.X + dx, start.Y + dy);
                if (CanEnter(grid, start, next, terrain.OverWater, width) && !Any(next, width, terrain.IsDifficult) && !Any(next, width, isOccupied))
                    targets.Add(next);
            }
            return targets;
        }

        private static bool Any(GridPos position, int width, Func<GridPos, bool> match)
        {
            return width == 1 ? match(position) : BattleGrid.Square(position, width).Any(match);
        }

        private static bool CanEnter(BattleGrid grid, GridPos from, GridPos to, bool overWater, int width)
        {
            for (int x = 0; x < width; x++)
            {
                for (int y = 0; y < width; y++)
                {
                    if (!CanEnter(grid, new GridPos(from.X + x, from.Y + y), new GridPos(to.X + x, to.Y + y), overWater))
                        return false;
                }
            }
            return true;
        }

        // Nie da się ściąć rogu ściany ani filara po przekątnej
        private static bool CanEnter(BattleGrid grid, GridPos from, GridPos to, bool overWater)
        {
            if (!grid.IsPassable(to) && !(overWater && grid.InBounds(to) && grid[to] == TerrainType.Water))
                return false;
            if (from.X == to.X || from.Y == to.Y)
                return true;
            return !IsSolid(grid, new GridPos(from.X, to.Y)) && !IsSolid(grid, new GridPos(to.X, from.Y));
        }

        private static bool IsSolid(BattleGrid grid, GridPos pos)
        {
            return grid.IsSolid(pos);
        }
    }
}
