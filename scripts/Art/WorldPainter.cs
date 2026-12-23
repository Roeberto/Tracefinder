using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Tracefinder.World;

namespace Tracefinder.Art
{
    // Mapa całego świata malowana z ziarna: morze z płyciznami, wybrzeża, śnieg, pustynia, góry, lasy, rzeki i drogi
    public sealed class WorldPainter
    {
        // Pikseli rysunku na pole świata
        public const int Cell = 20;
        private const int Ink = 0x141420;

        private static readonly int[] Sea = [0x0f2350, 0x12295c, 0x173669, 0x1f4a80, 0x2c6496, 0x3f82ae];
        private static readonly int[] Grass = [0x2c4430, 0x344f34, 0x3c5a39, 0x46663e];
        private static readonly int[] Dry = [0x7a6c44, 0x8c7c4c, 0x9c8b56, 0xab9a62];
        private static readonly int[] Snow = [0xa8b8d4, 0xbccae2, 0xcfdaee, 0xe2eaf6];
        private static readonly int[] Marsh = [0x24403c, 0x2c4a40, 0x355444, 0x3e5e48];
        private static readonly int[] Stone = [0x34343f, 0x4a4b58, 0x666874, 0x858892, 0xa4a7ae];
        private static readonly int[] Rust = [0x3e2c2c, 0x59403a, 0x75564a, 0x93705c, 0xb08c70];
        private static readonly int[] Leaf = [0x14251a, 0x1f3a22, 0x2f522a, 0x446c31, 0x5f8a3c];
        private static readonly int[] Amber = [0x4a2c14, 0x7a4a1c, 0xa86a24, 0xcf9032, 0xe8b448];
        private static readonly int[] Needle = [0x0e2228, 0x14323a, 0x1d464a, 0x2a5c5a, 0x3f7a70];

        private readonly WorldMap _map;
        private readonly Geography _land;
        private readonly PixelCanvas _canvas;
        private readonly bool[,] _wet;
        private readonly float[,] _shore;

        private WorldPainter(WorldMap map, Geography land)
        {
            _map = map;
            _land = land;
            _canvas = new PixelCanvas(map.Width * Cell, map.Height * Cell);
            _wet = new bool[_canvas.Width, _canvas.Height];
            _shore = new float[_canvas.Width, _canvas.Height];
        }

        public static PixelCanvas Paint(WorldMap map, Geography land)
        {
            WorldPainter painter = new(map, land);
            painter.FindShores();
            Parallel.For(0, painter._canvas.Height, painter.PaintRow);
            painter.Rivers();
            painter.Roads();
            painter.Growth();
            return painter._canvas;
        }

        private double Rand(int x, int y, int salt) => PixelCanvas.Rand(x, y, (_map.Seed & 0xffff) + salt);

        // ---------- linia brzegu ----------

        // O wodzie decyduje pole, a między polami miękkie przejście z szumem, więc brzeg zgadza się z tym, gdzie da się wejść
        private double Dryness(double u, double v)
        {
            double x = u - 0.5;
            double y = v - 0.5;
            int x0 = (int)Math.Floor(x);
            int y0 = (int)Math.Floor(y);
            double tx = x - x0;
            double ty = y - y0;
            double Solid(int cx, int cy) => _map[Math.Clamp(cx, 0, _map.Width - 1), Math.Clamp(cy, 0, _map.Height - 1)] == Biome.Water ? 0 : 1;
            return (Solid(x0, y0) * (1 - tx) + Solid(x0 + 1, y0) * tx) * (1 - ty) + (Solid(x0, y0 + 1) * (1 - tx) + Solid(x0 + 1, y0 + 1) * tx) * ty;
        }

        private void FindShores()
        {
            int width = _canvas.Width;
            int height = _canvas.Height;
            Parallel.For(0, height, y =>
            {
                for (int x = 0; x < width; x++)
                {
                    double ripple = (PixelCanvas.Noise(x / 9.0, y / 9.0, 71) - 0.5) * 0.36 + (PixelCanvas.Noise(x / 3.5, y / 3.5, 73) - 0.5) * 0.14;
                    _wet[x, y] = Dryness((x + 0.5) / Cell, (y + 0.5) / Cell) + ripple < 0.5;
                }
            });
            // Odległość od brzegu w dwóch przejściach; dodatnia w wodzie i na lądzie
            const float far = 999;
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    bool edge = x > 0 && _wet[x, y] != _wet[x - 1, y] || y > 0 && _wet[x, y] != _wet[x, y - 1] || x < width - 1 && _wet[x, y] != _wet[x + 1, y] || y < height - 1 && _wet[x, y] != _wet[x, y + 1];
                    float best = edge ? 0 : far;
                    if (x > 0) best = Math.Min(best, _shore[x - 1, y] + 1);
                    if (y > 0) best = Math.Min(best, _shore[x, y - 1] + 1);
                    if (x > 0 && y > 0) best = Math.Min(best, _shore[x - 1, y - 1] + 1.41f);
                    if (x < width - 1 && y > 0) best = Math.Min(best, _shore[x + 1, y - 1] + 1.41f);
                    _shore[x, y] = best;
                }
            }
            for (int y = height - 1; y >= 0; y--)
            {
                for (int x = width - 1; x >= 0; x--)
                {
                    float best = _shore[x, y];
                    if (x < width - 1) best = Math.Min(best, _shore[x + 1, y] + 1);
                    if (y < height - 1) best = Math.Min(best, _shore[x, y + 1] + 1);
                    if (x < width - 1 && y < height - 1) best = Math.Min(best, _shore[x + 1, y + 1] + 1.41f);
                    if (x > 0 && y < height - 1) best = Math.Min(best, _shore[x - 1, y + 1] + 1.41f);
                    _shore[x, y] = best;
                }
            }
        }

        // ---------- podłoże ----------

        private void PaintRow(int y)
        {
            for (int x = 0; x < _canvas.Width; x++)
                _canvas.Set(x, y, _wet[x, y] ? SeaColor(x, y) : LandColor(x, y));
        }

        private int SeaColor(int x, int y)
        {
            double shore = _shore[x, y];
            // Ciemna skarpa pod południowym brzegiem lądu
            if (y >= 1 && !_wet[x, y - 1] || y >= 2 && !_wet[x, y - 2] || y >= 3 && !_wet[x, y - 3])
                return y >= 1 && !_wet[x, y - 1] ? 0x7a5236 : (x + y) % 5 == 0 ? 0x3a2620 : 0x553628;
            if (shore is >= 2.6f and < 3.6f)
                return 0xb8d8e8;
            if (shore < 2.6)
                return Sea[5];
            double depth = shore + (PixelCanvas.Noise(x / 14.0, y / 14.0, 5) - 0.5) * 9 + ((x + y) % 2 == 0 ? 1.4 : 0);
            int tone = depth < 7 ? 5 : depth < 13 ? 4 : depth < 21 ? 3 : depth < 32 ? 2 : depth < 50 ? 1 : 0;
            // Krótkie poziome fale
            if (tone < 4 && PixelCanvas.Rand(x / 5, y, 9) > 0.965 && PixelCanvas.Rand(x / 60, y / 12, 4) > 0.4)
                tone++;
            return Sea[tone];
        }

        private int LandColor(int x, int y)
        {
            double shore = _shore[x, y];
            double u = (x + 0.5) / Cell;
            double v = (y + 0.5) / Cell;
            double jag = (PixelCanvas.Noise(x / 6.0, y / 6.0, 21) - 0.5) * 1.1;
            Climate climate = _land.ClimateAt(u - 0.5 + jag, v - 0.5 + jag * 0.7);
            if (shore < 1.5)
                return 0x8a7a5a;
            if (shore < 3.4 && climate != Climate.Snow)
                return (x + y) % 3 == 0 ? 0xb8a478 : 0xa8956a;
            int[] ramp = climate switch { Climate.Snow => Snow, Climate.Desert => Dry, Climate.Swamp => Marsh, _ => Grass };
            double tone = 0.5 + (PixelCanvas.Noise(x / 26.0, y / 26.0, 11) - 0.5) * 1.1 + (PixelCanvas.Rand(x, y, 13) - 0.5) * 0.55 + (PixelCanvas.Noise(x / 5.0, y / 5.0, 12) - 0.5) * 0.4;
            int color = ramp[Math.Clamp((int)(tone * ramp.Length), 0, ramp.Length - 1)];
            // Rozlewiska na bagnach
            if (climate == Climate.Swamp && PixelCanvas.Noise(x / 9.0, y / 2.6, 15) > 0.7)
                return (x + y) % 2 == 0 ? 0x24505e : 0x1e4654;
            Biome biome = _map[Math.Clamp((int)(u + jag * 0.5), 0, _map.Width - 1), Math.Clamp((int)(v + jag * 0.5), 0, _map.Height - 1)];
            if (biome == Biome.Mountains)
                color = PixelCanvas.Mix(color, climate == Climate.Desert ? 0x6a4c40 : 0x4e505a, climate == Climate.Snow ? 0.2 : 0.4);
            else if (biome == Biome.Forest && climate != Climate.Snow)
                color = PixelCanvas.Darker(color, 0.18);
            return color;
        }

        // ---------- rzeki i drogi ----------

        private static readonly (int X, int Y, Links Link)[] Ways = [(1, 0, Links.East), (0, 1, Links.South)];

        // Punkt drogi albo rzeki w polu jest trochę przesunięty, żeby linie nie szły po kratce
        private (double X, double Y) Bend(int x, int y, int salt)
        {
            return ((x + 0.5 + (Rand(x, y, salt) - 0.5) * 0.5) * Cell, (y + 0.5 + (Rand(x, y, salt + 1) - 0.5) * 0.5) * Cell);
        }

        private IEnumerable<(double X, double Y, double T)> Curve(int x, int y, int dx, int dy, int salt)
        {
            (double ax, double ay) = Bend(x, y, salt);
            (double bx, double by) = Bend(x + dx, y + dy, salt);
            double steps = Math.Max(Math.Abs(bx - ax), Math.Abs(by - ay)) * 2;
            double sway = (Rand(x + dx * 7, y + dy * 5, salt + 2) - 0.5) * 9;
            for (int i = 0; i <= steps; i++)
            {
                double t = i / steps;
                double bow = Math.Sin(t * Math.PI) * sway;
                yield return (ax + (bx - ax) * t + dy * bow, ay + (by - ay) * t + dx * bow, t);
            }
        }

        private void Rivers()
        {
            foreach (bool bank in new[] { true, false })
            {
                for (int y = 0; y < _map.Height; y++)
                {
                    for (int x = 0; x < _map.Width; x++)
                    {
                        foreach ((int dx, int dy, Links link) in Ways)
                        {
                            if ((_land.RiversAt(x, y) & link) == 0)
                                continue;
                            foreach ((double px, double py, _) in Curve(x, y, dx, dy, 80))
                                RiverDot((int)px, (int)py, bank);
                        }
                    }
                }
            }
        }

        private void RiverDot(int px, int py, bool bank)
        {
            int size = bank ? 5 : 3;
            for (int y = py - size / 2; y <= py + size / 2; y++)
            {
                for (int x = px - size / 2; x <= px + size / 2; x++)
                {
                    if (_canvas.Inside(x, y) && !_wet[x, y])
                        _canvas.Set(x, y, bank ? 0x24382e : x == px - 1 ? 0x4f94c0 : 0x2a62a0);
                }
            }
        }

        private void Roads()
        {
            for (int y = 0; y < _map.Height; y++)
            {
                for (int x = 0; x < _map.Width; x++)
                {
                    foreach ((int dx, int dy, Links link) in Ways)
                    {
                        if ((_land.RoadsAt(x, y) & link) == 0)
                            continue;
                        int step = 0;
                        foreach ((double px, double py, _) in Curve(x, y, dx, dy, 90))
                        {
                            bool river = IsRiver((int)px, (int)py);
                            if (++step % 12 < 8 || river)
                            {
                                if (!river)
                                    _canvas.Rect((int)px, (int)py + 2, 2, 1, RoadEdge);
                                _canvas.Rect((int)px, (int)py, 2, 2, river ? 0xb0743e : RoadColor);
                            }
                        }
                    }
                }
            }
        }

        // Drzewo ma około 15 pikseli w górę, więc nie może stać tuż pod rzeką ani drogą
        private bool NearLane(int x, int y)
        {
            for (int dy = -11; dy <= 1; dy += 3)
            {
                for (int dx = -5; dx <= 5; dx += 5)
                {
                    int color = _canvas.Get(Math.Clamp(x + dx, 0, _canvas.Width - 1), Math.Clamp(y + dy, 0, _canvas.Height - 1)) & 0xffffff;
                    if (color is 0x4f94c0 or 0x2a62a0 or 0xb0743e or RoadColor or RoadEdge)
                        return true;
                }
            }
            return false;
        }

        private const int RoadColor = 0xb27a54;
        private const int RoadEdge = 0x5c3c30;

        private bool IsRiver(int x, int y) => _canvas.Get(Math.Clamp(x, 0, _canvas.Width - 1), Math.Clamp(y, 0, _canvas.Height - 1)) is 0x4f94c0 or 0x2a62a0 or 0xb0743e;

        // ---------- góry i drzewa ----------

        private void Growth()
        {
            List<(double Y, Action Draw)> sprites = new();
            for (int y = 0; y < _map.Height; y++)
            {
                for (int x = 0; x < _map.Width; x++)
                {
                    int cx = x;
                    int cy = y;
                    Biome biome = _map[x, y];
                    Climate climate = _land.ClimateOf(x, y);
                    bool busy = _land.RoadsAt(x, y) != Links.None || _land.RiversAt(x, y) != Links.None;
                    if (biome == Biome.Mountains)
                    {
                        for (int i = 0; i < (busy ? 1 : 2); i++)
                        {
                            double px = (x + (busy ? 0.12 : 0.15 + 0.5 * i) + Rand(x, y, 101 + i) * 0.35) * Cell;
                            double py = (y + (busy ? 0.3 : 0.55 + 0.4 * i) + Rand(x, y, 103 + i) * 0.25) * Cell;
                            double tall = 17 + Rand(x, y, 105 + i) * 13 + (_map.Elevation(x, y) - 0.66) * 50;
                            int salt = i;
                            sprites.Add((py, () => Peak(px, py, tall, climate, cx * 31 + cy * 7 + salt)));
                        }
                    }
                    else if (biome == Biome.Forest)
                    {
                        for (int i = 0; i < (busy ? 5 : 9); i++)
                        {
                            double fx = Rand(x, y, 111 + i * 2);
                            double fy = Rand(x, y, 112 + i * 2);
                            // Pas środkiem pola zostaje wolny dla drogi i rzeki
                            if (busy && Math.Abs(fx - 0.5) < 0.24 && Math.Abs(fy - 0.5) < 0.5)
                                continue;
                            // Skraj lasu jest nierówny: drzewa wychodzą poza pole, a część znika
                            double px = (x + fx * 1.5 - 0.25) * Cell;
                            double py = (y + fy * 1.5 - 0.25) * Cell;
                            int nx = (int)Math.Floor(px / Cell);
                            int ny = (int)Math.Floor(py / Cell);
                            if (_map.Inside(nx, ny) && _map[nx, ny] != Biome.Forest && (Rand(x, y, 151 + i) < 0.45 || _land.RoadsAt(nx, ny) != Links.None))
                                continue;
                            if (_canvas.Inside((int)px, (int)py) && (_wet[(int)px, (int)py] || _shore[(int)px, (int)py] < 4 || NearLane((int)px, (int)py)))
                                continue;
                            int salt = i;
                            sprites.Add((py, () => TreeMark(px, py, climate, cx * 13 + cy * 29 + salt)));
                        }
                    }
                    else if (biome != Biome.Water && !busy && Rand(x, y, 131) < 0.09)
                    {
                        double px = (x + 0.2 + Rand(x, y, 132) * 0.6) * Cell;
                        double py = (y + 0.3 + Rand(x, y, 133) * 0.6) * Cell;
                        if (_shore[(int)px, (int)py] > 7)
                            sprites.Add((py, () => Hill(px, py, climate, cx + cy * 5)));
                    }
                }
            }
            foreach ((_, Action draw) in sprites.OrderBy(s => s.Y))
                draw();
        }

        private void Peak(double x, double y, double tall, Climate climate, int seed)
        {
            int[] ramp = climate == Climate.Desert ? Rust : Stone;
            double half = tall * 0.62;
            double snow = climate == Climate.Snow ? 0.62 : climate == Climate.Desert ? 0 : 0.36;
            PixelCanvas canvas = new((int)(half * 2) + 6, (int)tall + 4);
            double mid = canvas.Width / 2.0;
            for (int row = 0; row < tall; row++)
            {
                double t = row / tall;
                double width = half * Math.Pow(t, 0.92) + 0.6;
                double ridge = mid + (PixelCanvas.Noise(row / 4.0, seed, 3) - 0.5) * 5 * t;
                double jag = (PixelCanvas.Rand(row / 2, seed, 4) - 0.5) * 2.4;
                for (int px = (int)(mid - width + jag); px < mid + width + jag; px++)
                {
                    bool lit = px < ridge;
                    double value = (lit ? 0.66 : 0.24) + (PixelCanvas.Rand(px / 2, row / 3, seed) - 0.5) * 0.3 - t * 0.08;
                    bool capped = t < snow + (PixelCanvas.Rand(px, 1, seed) - 0.5) * 0.24;
                    canvas.Set(px, row + 2, capped ? lit ? 0xeef2fa : 0xa8b6d0 : PixelCanvas.Shade(ramp, value));
                }
            }
            canvas.Outline(Ink);
            _canvas.Draw(canvas, (int)(x - mid), (int)(y - tall));
        }

        private void TreeMark(double x, double y, Climate climate, int seed)
        {
            bool pine = climate == Climate.Snow || PixelCanvas.Rand(seed, 2, 5) < 0.3;
            PixelCanvas canvas = new(13, 17);
            canvas.Rect(6, 12, 2, 4, 0x4a2e22);
            if (pine)
            {
                for (int layer = 0; layer < 3; layer++)
                {
                    for (int row = 0; row < 5; row++)
                    {
                        double half = 1 + row * 0.75 + layer * 0.8;
                        for (int px = (int)Math.Round(6.5 - half); px < 6.5 + half; px++)
                            canvas.Set(px, 1 + layer * 4 + row, climate == Climate.Snow && row is 1 or 2 ? px < 7 ? 0xe6eef8 : 0xa8bcd4 : PixelCanvas.Shade(Needle, 0.7 - (px - 6.5) * 0.09 - (row == 0 ? 0.25 : 0)));
                    }
                }
            }
            else
            {
                int[] ramp = climate == Climate.Swamp ? Marsh.Select(c => PixelCanvas.Darker(c, 0.2)).ToArray() : PixelCanvas.Rand(seed, 3, 5) < 0.09 ? Amber : Leaf;
                canvas.Ball(6.5, 7.5, 5, 5, ramp, 0.22, seed, 0.02);
                canvas.Ball(5, 5.4, 3, 2.6, ramp, 0.2, seed + 1, 0.14);
            }
            canvas.Outline(Ink);
            _canvas.Draw(canvas, (int)x - 6, (int)y - 15);
        }

        private void Hill(double x, double y, Climate climate, int seed)
        {
            int[] ramp = climate switch { Climate.Snow => Snow, Climate.Desert => Dry, Climate.Swamp => Marsh, _ => Grass };
            ramp = ramp.Select(c => PixelCanvas.Lighter(c, 0.1)).ToArray();
            double half = 6 + PixelCanvas.Rand(seed, 1, 9) * 4;
            PixelCanvas canvas = new((int)half * 2 + 4, 10);
            for (int row = 0; row < 7; row++)
            {
                double width = half * Math.Sqrt(1 - Math.Pow(1 - (row + 1) / 7.0, 2));
                for (int px = (int)(half + 2 - width); px < half + 2 + width; px++)
                    canvas.Set(px, row + 2, PixelCanvas.Shade(ramp, 0.85 - row * 0.1 + (PixelCanvas.Rand(px, row, seed) - 0.5) * 0.3));
            }
            canvas.Outline(PixelCanvas.Darker(ramp[0], 0.4));
            _canvas.Draw(canvas, (int)(x - half), (int)y - 9);
        }
    }
}
