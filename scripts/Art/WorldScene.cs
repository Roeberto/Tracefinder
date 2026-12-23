using System;
using System.Collections.Generic;
using System.Linq;
using Tracefinder.World;

namespace Tracefinder.Art
{
    // Cały świat w kafelkach: każde pole mapy to kwadrat 3 na 3, z tymi samymi rzekami i drogami co na mapie świata
    public static class WorldScene
    {
        public const int TilesPerCell = 3;
        // Droga biegnie środkiem pola, rzeka obok, dlatego mogą iść równolegle, a przecinają się mostem
        private const int RoadLane = 1;
        private const int RiverLane = 2;

        public static string BuildingFor(Site site) => site.Kind switch
        {
            SiteKind.Town => "town",
            SiteKind.Fortress => "darkkeep",
            _ => Campaign.StyleOf(site) switch { MapStyle.Hall => "inn", MapStyle.Keep => "ogrekeep", _ => "nest" }
        };

        public static string MarkFor(Site site) => BuildingFor(site) switch
        {
            "town" => "mark_town",
            "darkkeep" => "mark_fortress",
            "inn" => "mark_inn",
            "ogrekeep" => "mark_keep",
            _ => "mark_nest"
        };

        public static TileScene Build(WorldMap map, Geography land, IReadOnlyList<Site> sites)
        {
            TileScene scene = new(map.Width * TilesPerCell, map.Height * TilesPerCell, map.Seed & 0xffff);
            for (int y = 0; y < scene.Height; y++)
            {
                for (int x = 0; x < scene.Width; x++)
                    scene[x, y] = GroundAt(map, land, x, y);
            }
            HashSet<(int, int)> kept = Lanes(scene, map, land);
            foreach (Site site in sites)
                Settle(scene, map, site, kept);
            for (int y = 0; y < scene.Height; y++)
            {
                for (int x = 0; x < scene.Width; x++)
                {
                    if (!kept.Contains((x, y)))
                        Dress(scene, map, land, x, y);
                }
            }
            return scene;
        }

        private static bool Sea(WorldMap map, int x, int y) => map[Math.Clamp(x, 0, map.Width - 1), Math.Clamp(y, 0, map.Height - 1)] == Biome.Water;

        private static Ground GroundAt(WorldMap map, Geography land, int x, int y)
        {
            int cx = x / TilesPerCell;
            int cy = y / TilesPerCell;
            int dx = x % TilesPerCell - 1;
            int dy = y % TilesPerCell - 1;
            if (Sea(map, cx, cy))
                return Ground.Water;
            bool side = dx != 0 && Sea(map, cx + dx, cy);
            bool end = dy != 0 && Sea(map, cx, cy + dy);
            // Ścięte rogi zamiast kwadratowego brzegu
            if (side && end || (side || end) && dx != 0 && dy != 0 && PixelCanvas.Rand(x, y, (map.Seed & 0xffff) + 3) < 0.4)
                return Ground.Water;
            Climate climate = land.ClimateAt((x + 0.5) / TilesPerCell - 0.5, (y + 0.5) / TilesPerCell - 0.5);
            if ((side || end) && climate != Climate.Snow)
                return Ground.Sand;
            double patch = PixelCanvas.Noise(x / 5.0, y / 5.0, map.Seed & 0xffff);
            Biome biome = map[cx, cy];
            if (biome == Biome.Mountains)
                return climate == Climate.Snow && patch > 0.35 ? Ground.Snow : Ground.Rock;
            if (climate == Climate.Snow)
                return Ground.Snow;
            if (climate == Climate.Desert)
                return Ground.Sand;
            if (climate == Climate.Swamp)
                return patch > 0.72 ? Ground.Water : patch > 0.55 ? Ground.Mud : Ground.Marsh;
            if (biome == Biome.Settlement)
                return patch > 0.45 ? Ground.Path : Ground.Grass;
            return biome == Biome.Forest && patch > 0.7 ? Ground.Mud : Ground.Grass;
        }

        private static HashSet<(int, int)> Lanes(TileScene scene, WorldMap map, Geography land)
        {
            HashSet<(int, int)> kept = new();
            HashSet<(int, int)> water = new();
            foreach (bool river in new[] { true, false })
            {
                int lane = river ? RiverLane : RoadLane;
                for (int y = 0; y < map.Height; y++)
                {
                    for (int x = 0; x < map.Width; x++)
                    {
                        Links links = river ? land.RiversAt(x, y) : land.RoadsAt(x, y);
                        if (links == Links.None || Sea(map, x, y))
                            continue;
                        int tx = x * TilesPerCell + lane;
                        int ty = y * TilesPerCell + lane;
                        for (int i = 0; i <= TilesPerCell; i++)
                        {
                            if ((links & Links.East) != 0) Lay(tx + i, ty);
                            if ((links & Links.South) != 0) Lay(tx, ty + i);
                            // Do sąsiada z zachodu i północy dochodzi jego własny odcinek, chyba że sąsiad to morze
                            if ((links & Links.West) != 0 && Sea(map, x - 1, y)) Lay(tx - i, ty);
                            if ((links & Links.North) != 0 && Sea(map, x, y - 1)) Lay(tx, ty - i);
                        }
                    }
                }

                void Lay(int x, int y)
                {
                    if (x < 0 || y < 0 || x >= scene.Width || y >= scene.Height || river && scene[x, y] == Ground.Water)
                        return;
                    if (river)
                        water.Add((x, y));
                    scene[x, y] = river ? Ground.Water : water.Contains((x, y)) ? Ground.Bridge : Ground.Path;
                    kept.Add((x, y));
                }
            }
            return kept;
        }

        private static void Settle(TileScene scene, WorldMap map, Site site, HashSet<(int, int)> kept)
        {
            double x = site.X * TilesPerCell + 1.5;
            double y = site.Y * TilesPerCell + 1.5;
            string building = BuildingFor(site);
            bool town = building == "town";
            int reach = town ? 4 : 2;
            for (int ty = (int)y - reach; ty <= y + reach; ty++)
            {
                for (int tx = (int)x - reach; tx <= x + reach; tx++)
                {
                    if (tx < 0 || ty < 0 || tx >= scene.Width || ty >= scene.Height || scene[tx, ty] is Ground.Water or Ground.Bridge)
                        continue;
                    if (Math.Abs(tx + 0.5 - x) + Math.Abs(ty + 0.5 - y) <= reach)
                        scene[tx, ty] = building == "darkkeep" ? Ground.Ash : Ground.Path;
                    kept.Add((tx, ty));
                }
            }
            // Budynek nad wodą wyglądałby źle, więc takie miejsce zostaje puste
            void Put(string kind, double dx, double dy, int variant)
            {
                int ty = (int)Math.Floor(y + dy - 0.2);
                double half = kind is "house" ? 0.8 : 0.3;
                bool Dry(double at) => at >= 0 && at < scene.Width && scene[(int)at, ty] is not (Ground.Water or Ground.Bridge);
                if (kind == building || ty >= 0 && ty < scene.Height && Dry(x + dx - half) && Dry(x + dx + half))
                    scene.Add(kind, x + dx, y + dy, variant);
            }
            if (!town)
            {
                Put(building, 0, 0.1, site.X % 3);
                Put("lamp", -2.2, 0.8, 0);
                Put("lamp", 2.2, 0.8, 1);
                scene.Lights.Add(new SceneLight(x, y - 0.5, 5));
                return;
            }
            (double X, double Y)[] houses = [(-2.7, -1.1), (0, -1.6), (2.7, -1.1), (-3, 1.9), (3, 1.9), (-1.2, 3.4), (1.6, 3.4)];
            for (int i = 0; i < houses.Length; i++)
                Put(i == 1 ? "tower" : "house", houses[i].X, houses[i].Y, (site.X + i) % 3);
            Put("well", 1.2, 0.6, 0);
            Put("cart", -1.6, 1.2, 0);
            Put("barrel", 2.1, -0.6, 0);
            Put("lamp", -0.9, -0.6, 0);
            Put("lamp", 1.6, 1.9, 1);
            scene.Lights.Add(new SceneLight(x, y, 6.5));
        }

        private static void Dress(TileScene scene, WorldMap map, Geography land, int x, int y)
        {
            int cx = x / TilesPerCell;
            int cy = y / TilesPerCell;
            int salt = map.Seed & 0xffff;
            double roll = PixelCanvas.Rand(x, y, salt + 5);
            double pick = PixelCanvas.Rand(x, y, salt + 6);
            int variant = (int)(PixelCanvas.Rand(x, y, salt + 9) * 12);
            void Add(string kind) => scene.Add(kind, x + 0.2 + PixelCanvas.Rand(x, y, salt + 7) * 0.6, y + 0.45 + PixelCanvas.Rand(x, y, salt + 8) * 0.5, variant);
            string Pick(params string[] kinds) => kinds[Math.Min((int)(pick * kinds.Length), kinds.Length - 1)];
            Ground ground = scene[x, y];
            if (ground == Ground.Water)
            {
                if (roll < 0.1 && !Sea(map, cx, cy))
                    Add(Pick("reeds", "lily"));
                return;
            }
            Biome biome = map[cx, cy];
            Climate climate = land.ClimateOf(cx, cy);
            // Latarnie przy gościńcach
            if (roll < 0.05 && x % 5 == 0 && (scene[x, y - 1] == Ground.Path || scene[x, y + 1] == Ground.Path) && biome != Biome.Mountains)
            {
                scene.Add("lamp", x + 0.5, y + 0.6, variant);
                scene.Lights.Add(new SceneLight(x + 0.5, y, 4));
                return;
            }
            switch (biome)
            {
                case Biome.Forest when roll < 0.5:
                    Add(climate switch
                    {
                        Climate.Snow => Pick("snowpine", "snowpine", "snowpine", "pine", "deadtree"),
                        Climate.Swamp => Pick("deadtree", "tree", "deadtree", "bush"),
                        Climate.Desert => Pick("pine", "tree", "bush", "rock"),
                        _ => Pick("tree", "tree", "pine", "tree", "pine", "tree", "autumn", "bush")
                    });
                    break;
                case Biome.Mountains when roll < 0.42:
                    Add(climate == Climate.Snow ? Pick("rock", "rock", "snowpine") : Pick("rock", "rock", "rock", "pine"));
                    break;
                case Biome.Settlement when roll < 0.35:
                    Add(Pick("column", "debris", "column", "statue", "debris", "crate"));
                    break;
                default:
                    if (roll > 0.8)
                        Add(climate switch
                        {
                            Climate.Snow => Pick("pebbles", "snowpine", "rock"),
                            Climate.Desert => Pick("pebbles", "pebbles", "rock", "bones", "deadtree"),
                            Climate.Swamp => Pick("reeds", "tuft", "reeds", "mushrooms", "deadtree"),
                            _ => Pick("tuft", "flowers", "tuft", "flowers", "tuft", "bush", "mushrooms", "tuft", "tree", "rock")
                        });
                    break;
            }
        }
    }
}
