using System;
using System.Collections.Generic;
using System.Linq;

namespace Tracefinder.World
{
    public enum Climate { Temperate, Snow, Desert, Swamp }

    [Flags]
    public enum Links { None = 0, North = 1, East = 2, South = 4, West = 8 }

    // Kraina: spójny kawałek lądu z nazwą. Bounds to prostokąt pól, do którego przybliża się mapa.
    public sealed record Region(int Id, string Name, Biome Biome, Climate Climate, int X, int Y, int Cells, int Left, int Top, int Right, int Bottom);

    // Klimat, krainy, rzeki i drogi świata. Wszystko wynika z ziarna i położenia miejsc, więc nie trafia do zapisu gry.
    public sealed class Geography
    {
        private const int CellsPerRegion = 95;
        private const int MaxRegions = 12;
        private const int SmallestRegion = 14;
        private const int RiverCount = 7;

        private static readonly (int X, int Y, Links Link)[] Sides = [(0, -1, Links.North), (1, 0, Links.East), (0, 1, Links.South), (-1, 0, Links.West)];

        private static readonly Dictionary<string, string[]> Names = new()
        {
            ["Mountains"] = ["Szare Turnie", "Wilcze Granie", "Kruczy Grzbiet", "Żelazne Szczyty", "Orle Skały", "Dzikie Wierchy"],
            ["Snow"] = ["Białe Pustkowie", "Mroźna Połać", "Lodowe Wzgórza", "Siwe Pola", "Zimowa Marchia", "Szronowe Lasy"],
            ["Forest"] = ["Czarny Bór", "Srebrny Las", "Głucha Puszcza", "Sowi Gaj", "Stare Dęby", "Cienista Knieja"],
            ["Plains"] = ["Złote Łany", "Szerokie Błonia", "Wietrzne Pola", "Zielona Nizina", "Niskie Łąki", "Otwarte Stepy"],
            ["Desert"] = ["Rdzawe Piaski", "Suche Wydmy", "Spalona Równina", "Bursztynowa Pustynia"],
            ["Swamp"] = ["Mgliste Bagna", "Żabie Mokradła", "Grząskie Trzęsawiska", "Czarne Rozlewiska"]
        };

        private readonly Climate[,] _climate;
        private readonly int[,] _region;
        private readonly Links[,] _roads;
        private readonly Links[,] _rivers;
        private readonly List<Region> _regions = new();

        public WorldMap Map { get; }
        public IReadOnlyList<Region> Regions => _regions;

        public Geography(WorldMap map, IReadOnlyList<Site> sites)
        {
            Map = map;
            _climate = new Climate[map.Width, map.Height];
            _region = new int[map.Width, map.Height];
            _roads = new Links[map.Width, map.Height];
            _rivers = new Links[map.Width, map.Height];
            foreach ((int x, int y) in Cells())
                _climate[x, y] = ClimateAt(x, y);
            SplitRegions();
            DigRivers(sites);
            LayRoads(sites);
        }

        private IEnumerable<(int X, int Y)> Cells() => from y in Enumerable.Range(0, Map.Height) from x in Enumerable.Range(0, Map.Width) select (x, y);
        private bool Land(int x, int y) => Map.Inside(x, y) && WorldMap.IsVisitable(Map[x, y]);
        private double Roll(int x, int y, int salt) => (uint)WorldMap.LocationSeed(Map.Seed + salt, x, y) % 10000 / 10000.0;

        public Climate ClimateOf(int x, int y) => _climate[Math.Clamp(x, 0, Map.Width - 1), Math.Clamp(y, 0, Map.Height - 1)];
        public Links RoadsAt(int x, int y) => Map.Inside(x, y) ? _roads[x, y] : Links.None;
        public Links RiversAt(int x, int y) => Map.Inside(x, y) ? _rivers[x, y] : Links.None;
        // Morze nie należy do żadnej krainy
        public Region RegionAt(int x, int y) => Map.Inside(x, y) && _region[x, y] >= 0 ? _regions[_region[x, y]] : null;

        // Północ jest zimna, południe suche; granice falują, żeby nie były prostymi pasami
        public Climate ClimateAt(double x, double y)
        {
            double wave = Map.Moisture(x * 0.6 + 200, y * 0.6 + 90) - 0.5;
            double north = y / Map.Height + wave * 0.42;
            double wet = Map.Moisture(x, y);
            if (north < 0.2)
                return Climate.Snow;
            if (north > 0.74 && wet < 0.56)
                return Climate.Desert;
            return wet > 0.6 && Map.Elevation(x, y) < 0.47 ? Climate.Swamp : Climate.Temperate;
        }

        // ---------- krainy ----------

        private void SplitRegions()
        {
            List<(int X, int Y)> land = Cells().Where(c => Land(c.X, c.Y)).ToList();
            foreach ((int x, int y) in Cells())
                _region[x, y] = -1;
            if (land.Count == 0)
                return;

            // Zalążki rozstawione możliwie daleko od siebie
            int wanted = Math.Clamp(land.Count / CellsPerRegion, 3, MaxRegions);
            HashSet<(int X, int Y)> wide = new();
            foreach ((int X, int Y) cell in land)
            {
                if (!wide.Contains(cell) && Flood(cell.X, cell.Y) is { Count: >= SmallestRegion } part)
                    wide.UnionWith(part);
            }
            // Same drobne wyspy też muszą dostać jakąś krainę
            List<(int X, int Y)> places = wide.Count > 0 ? land.Where(wide.Contains).ToList() : land;
            List<(int X, int Y)> seeds = [places[(int)(Roll(1, 1, 31) * places.Count)]];
            while (seeds.Count < wanted)
                seeds.Add(places.OrderByDescending(c => seeds.Min(s => Math.Abs(s.X - c.X) + Math.Abs(s.Y - c.Y)) + Roll(c.X, c.Y, 37) * 3).First());

            Spread(seeds.Select((s, i) => (s.X, s.Y, i)));
            // Wyspy bez zalążka: większa jest osobną krainą, a mała należy do najbliższej
            foreach ((int x, int y) in land)
            {
                if (_region[x, y] >= 0)
                    continue;
                List<(int X, int Y)> island = Flood(x, y);
                int id = seeds.Count;
                if (island.Count >= SmallestRegion)
                    seeds.Add((x, y));
                else
                {
                    (int X, int Y) near = land.Where(c => _region[c.X, c.Y] >= 0).MinBy(c => Math.Abs(c.X - x) + Math.Abs(c.Y - y));
                    id = _region[near.X, near.Y];
                }
                foreach ((int ix, int iy) in island)
                    _region[ix, iy] = id;
            }

            HashSet<string> used = new();
            for (int id = 0; id < seeds.Count; id++)
            {
                List<(int X, int Y)> cells = land.Where(c => _region[c.X, c.Y] == id).ToList();
                Climate climate = cells.GroupBy(c => _climate[c.X, c.Y]).MaxBy(g => g.Count()).Key;
                Biome biome = cells.Where(c => Map[c.X, c.Y] != Biome.Settlement).GroupBy(c => Map[c.X, c.Y]).OrderByDescending(g => g.Count()).Select(g => g.Key).DefaultIfEmpty(Biome.Plains).First();
                double mx = cells.Average(c => c.X);
                double my = cells.Average(c => c.Y);
                (int X, int Y) middle = cells.MinBy(c => Math.Abs(c.X - mx) + Math.Abs(c.Y - my));
                _regions.Add(new Region(id, NameFor(id, climate, biome, used), biome, climate, middle.X, middle.Y, cells.Count,
                    cells.Min(c => c.X), cells.Min(c => c.Y), cells.Max(c => c.X), cells.Max(c => c.Y)));
            }
        }

        // Krainy rosną po równo, a góry i zmiana klimatu je spowalniają, więc granice idą grzbietami
        private void Spread(IEnumerable<(int X, int Y, int Id)> seeds)
        {
            PriorityQueue<(int X, int Y, int Id), double> queue = new();
            foreach ((int x, int y, int id) in seeds)
                queue.Enqueue((x, y, id), 0);
            while (queue.TryDequeue(out (int X, int Y, int Id) cell, out double cost))
            {
                if (_region[cell.X, cell.Y] >= 0)
                    continue;
                _region[cell.X, cell.Y] = cell.Id;
                foreach ((int dx, int dy, _) in Sides)
                {
                    (int x, int y) = (cell.X + dx, cell.Y + dy);
                    if (Land(x, y) && _region[x, y] < 0)
                        queue.Enqueue((x, y, cell.Id), cost + 1 + Roll(x, y, 41) * 0.6 + (Map[x, y] == Map[cell.X, cell.Y] ? 0 : 0.8) + (_climate[x, y] == _climate[cell.X, cell.Y] ? 0 : 1.5));
                }
            }
        }

        private List<(int X, int Y)> Flood(int startX, int startY)
        {
            List<(int X, int Y)> found = [(startX, startY)];
            HashSet<(int, int)> seen = [(startX, startY)];
            for (int i = 0; i < found.Count; i++)
            {
                foreach ((int dx, int dy, _) in Sides)
                {
                    (int X, int Y) next = (found[i].X + dx, found[i].Y + dy);
                    if (Land(next.X, next.Y) && seen.Add(next))
                        found.Add(next);
                }
            }
            return found;
        }

        private string NameFor(int id, Climate climate, Biome biome, HashSet<string> used)
        {
            string kind = climate != Climate.Temperate ? climate.ToString() : biome.ToString();
            string[] pool = Names.GetValueOrDefault(kind, Names["Plains"]);
            int start = (int)(Roll(id, 3, 43) * pool.Length);
            for (int i = 0; i < pool.Length; i++)
            {
                string name = pool[(start + i) % pool.Length];
                if (used.Add(name))
                    return name;
            }
            string next = $"{pool[start]} {id + 1}";
            used.Add(next);
            return next;
        }

        // ---------- rzeki ----------

        private void DigRivers(IReadOnlyList<Site> sites)
        {
            List<(int X, int Y)> springs = new();
            foreach ((int X, int Y) spring in Cells().Where(c => Land(c.X, c.Y)).OrderByDescending(c => Map.Elevation(c.X, c.Y) + Roll(c.X, c.Y, 53) * 0.12))
            {
                if (springs.Count >= RiverCount)
                    break;
                if (springs.Any(s => Math.Abs(s.X - spring.X) + Math.Abs(s.Y - spring.Y) < 9) || _rivers[spring.X, spring.Y] != Links.None)
                    continue;
                if (Descend(spring, sites) is { } path)
                {
                    springs.Add(spring);
                    Connect(_rivers, path);
                }
            }
        }

        // Najtańsza droga w dół do morza albo do istniejącej rzeki; płynięcie pod górę dużo kosztuje
        private List<(int X, int Y)> Descend((int X, int Y) spring, IReadOnlyList<Site> sites)
        {
            List<(int X, int Y)> path = Route(spring, c => !Land(c.X, c.Y) || _rivers[c.X, c.Y] != Links.None,
                (from, to) => 0.25 + Roll(to.X, to.Y, 59) * 0.5 + Math.Max(0, Map.Elevation(to.X, to.Y) - Map.Elevation(from.X, from.Y)) * 60 + (sites.Any(s => s.X == to.X && s.Y == to.Y) ? 50 : 0), true);
            return path is { Count: >= 5 and <= 34 } ? path : null;
        }

        private static void Connect(Links[,] links, List<(int X, int Y)> path)
        {
            for (int i = 1; i < path.Count; i++)
            {
                foreach ((int dx, int dy, Links link) in Sides)
                {
                    if (path[i - 1].X + dx != path[i].X || path[i - 1].Y + dy != path[i].Y)
                        continue;
                    links[path[i - 1].X, path[i - 1].Y] |= link;
                    links[path[i].X, path[i].Y] |= Opposite(link);
                }
            }
        }

        private static Links Opposite(Links link) => link switch
        {
            Links.North => Links.South,
            Links.South => Links.North,
            Links.East => Links.West,
            _ => Links.East
        };

        private List<(int X, int Y)> Route((int X, int Y) from, Func<(int X, int Y), bool> arrived, Func<(int X, int Y), (int X, int Y), double> price, bool toSea)
        {
            Dictionary<(int, int), (int X, int Y)> before = new();
            Dictionary<(int, int), double> best = new() { [from] = 0 };
            PriorityQueue<(int X, int Y), double> queue = new();
            queue.Enqueue(from, 0);
            HashSet<(int, int)> done = new();
            while (queue.TryDequeue(out (int X, int Y) cell, out double cost))
            {
                if (!done.Add(cell))
                    continue;
                if (cell != from && arrived(cell))
                {
                    List<(int X, int Y)> path = [cell];
                    while (path[^1] != from)
                        path.Add(before[path[^1]]);
                    path.Reverse();
                    return path;
                }
                foreach ((int dx, int dy, _) in Sides)
                {
                    (int X, int Y) next = (cell.X + dx, cell.Y + dy);
                    if (!Map.Inside(next.X, next.Y) || !toSea && !Land(next.X, next.Y))
                        continue;
                    double total = cost + price(cell, next);
                    if (total >= best.GetValueOrDefault(next, double.MaxValue))
                        continue;
                    best[next] = total;
                    before[next] = cell;
                    queue.Enqueue(next, total);
                }
            }
            return null;
        }

        // ---------- drogi ----------

        private void LayRoads(IReadOnlyList<Site> sites)
        {
            if (sites.Count < 2)
                return;
            // Drzewo łączące wszystkie miejsca: każde następne dochodzi najtańszą drogą do już połączonych
            HashSet<(int, int)> joined = [(sites[0].X, sites[0].Y)];
            foreach (Site site in sites.Skip(1).OrderBy(s => Math.Abs(s.X - sites[0].X) + Math.Abs(s.Y - sites[0].Y)))
            {
                List<(int X, int Y)> path = Path((site.X, site.Y), joined.Contains);
                if (path == null)
                    continue;
                Connect(_roads, path);
                joined.UnionWith(path.Select(p => (p.X, p.Y)));
            }
        }

        private double Effort((int X, int Y) from, (int X, int Y) to)
        {
            if (_roads[to.X, to.Y] != Links.None && _roads[from.X, from.Y] != Links.None)
                return 1;
            double ground = Map[to.X, to.Y] switch { Biome.Mountains => 5, Biome.Forest => 2.6, _ => 1.5 };
            // Droga nie biegnie korytem rzeki, najwyżej je przecina
            bool along = _rivers[from.X, from.Y] != Links.None && _rivers[to.X, to.Y] != Links.None;
            return ground + (along ? 6 : _rivers[to.X, to.Y] != Links.None ? 1.5 : 0) + Roll(to.X, to.Y, 61) * 0.4;
        }

        private List<(int X, int Y)> Path((int X, int Y) from, Func<(int, int), bool> arrived) => Route(from, c => arrived(c), Effort, false);

        // Najwygodniejsza droga między polami, chętnie po gościńcach; null, gdy dzieli je woda
        public List<(int X, int Y)> PathBetween((int X, int Y) from, (int X, int Y) to)
        {
            return from == to ? [from] : Land(to.X, to.Y) ? Path(from, c => c == to) : null;
        }
    }
}
