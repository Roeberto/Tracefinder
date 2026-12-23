using System;
using System.Collections.Concurrent;
using System.Collections.Generic;

namespace Tracefinder.Art
{
    // Rekwizyty: każdy powstaje z kształtów i szumu, raz na odmianę, a potem jest brany z pamięci
    public static class PropPainter
    {
        private const int Ink = 0x10141c;

        private static readonly int[] Leaves = [0x16281f, 0x22392a, 0x2f4a2f, 0x435f35, 0x64803f];
        private static readonly int[] Autumn = [0x3a2418, 0x5e3a1c, 0x8a5a22, 0xb4812f, 0xd8ab48];
        private static readonly int[] Needles = [0x0c161d, 0x12262d, 0x1a3238, 0x25474a, 0x47726a];
        private static readonly int[] Bark = [0x1f1616, 0x33221c, 0x4a3024, 0x63422f, 0x7a553a];
        private static readonly int[] Stone = [0x2c3138, 0x464c54, 0x646b72, 0x858b90, 0xadb8c1];
        private static readonly int[] WoodTone = [0x33211b, 0x553522, 0x7a4c2c, 0x9c663a, 0xbf8850];
        private static readonly int[] Metal = [0x23262f, 0x3d434f, 0x5f6876, 0x8b95a3, 0xc4ccd4];
        private static readonly int[] Cloth = [0x5d574c, 0x857d6b, 0xaaa088, 0xc9c0a4, 0xe4dcc2];
        private static readonly int[] SnowTone = [0x7f93b8, 0xa3b4d2, 0xc4d1e6, 0xdde6f3, 0xf5f9ff];

        private static readonly ConcurrentDictionary<(string, int), PixelCanvas> Cache = new();

        private static readonly HashSet<string> Flat = ["flowers", "tuft", "fern", "pebbles", "mushrooms", "lily", "rug", "debris", "puddle", "bones", "skull", "crack", "field"];

        // Płaskie rekwizyty wtapiają się w podłoże i nigdy nie zasłaniają postaci
        public static bool IsFlat(string kind) => Flat.Contains(kind);

        public static (double, double) ShadowOf(string kind) => kind switch
        {
            "tree" or "autumn" => (19, 7),
            "pine" or "snowpine" => (15, 5),
            "deadtree" => (11, 4),
            "rock" => (12, 4),
            "bush" => (10, 4),
            "lamp" or "well" or "column" or "statue" => (9, 4),
            "barrel" or "crate" or "stump" or "table" or "bed" or "crystal" => (9, 3),
            "cart" or "tent" => (22, 6),
            "house" => (24, 6),
            "tower" => (15, 5),
            "inn" => (40, 8),
            "nest" or "ogrekeep" or "darkkeep" => (48, 9),
            "campfire" or "hearth" => (0, 0),
            _ => (0, 0)
        };

        public static PixelCanvas Sprite(string kind, int variant)
        {
            return Cache.GetOrAdd((kind, variant), key => Paint(key.Item1, key.Item2));
        }

        private static PixelCanvas Paint(string kind, int v) => kind switch
        {
            "tree" => Tree(v, Leaves),
            "autumn" => Tree(v, Autumn),
            "pine" => Pine(v, false),
            "snowpine" => Pine(v, true),
            "deadtree" => DeadTree(v),
            "bush" => Bush(v),
            "rock" => Rock(v),
            "pebbles" => Pebbles(v),
            "flowers" => Flowers(v),
            "tuft" => Tuft(v),
            "fern" => Tuft(v + 40),
            "mushrooms" => Mushrooms(v),
            "reeds" => Reeds(v),
            "lily" => Lily(v),
            "stump" => Stump(),
            "log" => Log(),
            "lamp" => Lamp(v),
            "barrel" => Barrel(),
            "crate" => Crate(),
            "fence" => Fence(),
            "cart" => Cart(),
            "well" => Well(),
            "column" => Column(v),
            "statue" => Statue(),
            "table" => Table(),
            "bed" => Bed(v),
            "hearth" => Hearth(),
            "campfire" => Campfire(),
            "tent" => Tent(),
            "rug" => Rug(v),
            "debris" => Debris(v),
            "bones" => Bones(),
            "crystal" => Crystal(v),
            "house" or "inn" or "tower" or "nest" or "ogrekeep" or "darkkeep" => LandmarkPainter.Paint(kind, v),
            _ when kind.StartsWith("mark_") => LandmarkPainter.Paint(kind, v),
            _ => Rock(v)
        };

        private static double R(int i, int seed) => PixelCanvas.Rand(i, 17, seed);

        // ---------- rośliny ----------

        private static PixelCanvas Tree(int v, int[] leaves)
        {
            PixelCanvas canvas = new(58, 62);
            int seed = v * 91 + 7;
            double size = 0.86 + R(0, seed) * 0.14;
            // Pień rozszerza się przy ziemi
            for (int y = 34; y < 60; y++)
            {
                double half = 4.2 + Math.Pow(Math.Max(0, y - 50) / 10.0, 2) * 5 + (y < 40 ? 1.2 : 0);
                for (int x = (int)(29 - half); x < 29 + half; x++)
                {
                    double t = (x - 29 + half) / (half * 2);
                    canvas.Set(x, y, PixelCanvas.Shade(Bark, 0.85 - t * 0.75 + (PixelCanvas.Rand(x, y / 4, seed) - 0.5) * 0.3));
                }
            }
            // Korona z kępek: tylne i dolne ciemniejsze, przednie u góry najjaśniejsze
            Clump(canvas, 29, 25, 24 * size, 19 * size, leaves, seed, -0.24);
            for (int i = 0; i < 9; i++)
            {
                double angle = i / 9.0 * Math.PI * 2 + R(i, seed) * 0.6;
                double rx = 8 + R(i, seed + 1) * 3;
                Clump(canvas, 29 + Math.Cos(angle) * 15 * size, 25 + Math.Sin(angle) * 12 * size, rx, rx * 0.8, leaves, seed + i, -0.1 - Math.Sin(angle) * 0.14);
            }
            for (int i = 0; i < 4; i++)
                Clump(canvas, 21 + i * 5 + R(i, seed + 2) * 3, 15 + R(i, seed + 3) * 9, 9, 7, leaves, seed + 20 + i, 0.02);
            canvas.Outline(Ink);
            return canvas;
        }

        // Kępka liści: kula o postrzępionym brzegu i drobnych listkach
        private static void Clump(PixelCanvas canvas, double cx, double cy, double rx, double ry, int[] ramp, int seed, double bias)
        {
            for (int y = (int)(cy - ry - 2); y <= cy + ry + 2; y++)
            {
                for (int x = (int)(cx - rx - 2); x <= cx + rx + 2; x++)
                {
                    double nx = (x + 0.5 - cx) / rx;
                    double ny = (y + 0.5 - cy) / ry;
                    double d = Math.Sqrt(nx * nx + ny * ny) + (PixelCanvas.Rand(x / 2, y / 2, seed) - 0.5) * 0.28;
                    if (d > 1)
                        continue;
                    double light = 0.44 - ny * 0.36 - nx * 0.12 + bias;
                    double leaf = PixelCanvas.Rand(x, y, seed + 5);
                    light += leaf > 0.86 ? 0.2 : leaf < 0.16 ? -0.16 : (PixelCanvas.Rand(x / 2, y / 2, seed + 6) - 0.5) * 0.22;
                    canvas.Set(x, y, PixelCanvas.Shade(ramp, light));
                }
            }
        }

        private static PixelCanvas Pine(int v, bool snow)
        {
            PixelCanvas canvas = new(44, 60);
            int seed = v * 57 + 3;
            canvas.Rect(19, 50, 7, 9, Bark[2]);
            canvas.Rect(23, 50, 3, 9, Bark[1]);
            const int layers = 6;
            for (int layer = 0; layer < layers; layer++)
            {
                int topY = 1 + layer * 7;
                int height = 14;
                double wide = 6 + layer * 2.9 + R(layer, seed) * 1.5;
                for (int y = 0; y < height; y++)
                {
                    double half = wide * Math.Pow((y + 1.0) / height, 0.85);
                    for (int x = (int)Math.Round(22 - half); x < 22 + half; x++)
                    {
                        // Zębaty dół każdej warstwy
                        if (y >= height - 2 && (x + layer) % 3 == 0 || y == height - 1 && (x + layer) % 3 != 1)
                            continue;
                        double nx = (x - 22) / Math.Max(half, 1);
                        double value = 0.62 - nx * 0.28 - (y < 4 && layer > 0 ? 0.32 : 0) + (y > height - 5 ? 0.1 : 0) + (PixelCanvas.Rand(x, y + layer * 20, seed) - 0.5) * 0.3;
                        bool icy = snow && y > 1 && y < height - 4 + (int)(PixelCanvas.Rand(x / 2, layer, seed + 9) * 3) && Math.Abs(nx) > 0.12 + PixelCanvas.Rand(x, layer, seed + 4) * 0.2;
                        canvas.Set(x, topY + y, PixelCanvas.Shade(icy ? SnowTone : Needles, icy ? value + 0.15 : value));
                    }
                }
            }
            canvas.Outline(Ink);
            return canvas;
        }

        private static PixelCanvas DeadTree(int v)
        {
            PixelCanvas canvas = new(44, 50);
            int seed = v * 31 + 5;
            void Branch(double x, double y, double angle, double length, int thick)
            {
                double ex = x + Math.Cos(angle) * length;
                double ey = y + Math.Sin(angle) * length;
                canvas.Line(x, y, ex, ey, Bark[2], thick);
                canvas.Line(x + thick / 2.0, y, ex + thick / 2.0, ey, Bark[1]);
                if (thick <= 1)
                    return;
                Branch(ex, ey, angle - 0.55 - R((int)(x + y), seed) * 0.4, length * 0.72, thick - 1);
                Branch(ex, ey, angle + 0.45 + R((int)(x * 3 + y), seed) * 0.4, length * 0.66, thick - 1);
            }
            Branch(22, 48, -Math.PI / 2 + (R(1, seed) - 0.5) * 0.3, 15, 5);
            canvas.Rect(18, 46, 9, 3, Bark[2]);
            canvas.Outline(Ink);
            return canvas;
        }

        private static PixelCanvas Bush(int v)
        {
            PixelCanvas canvas = new(26, 19);
            int seed = v * 13 + 2;
            Clump(canvas, 8, 11, 7, 6, Leaves, seed, 0.02);
            Clump(canvas, 18, 11, 7, 6, Leaves, seed + 1, -0.04);
            Clump(canvas, 13, 8, 8, 6.5, Leaves, seed + 2, 0.1);
            if (v % 3 == 1)
            {
                for (int i = 0; i < 6; i++)
                    canvas.Set(5 + (int)(R(i, seed) * 17), 5 + (int)(R(i, seed + 1) * 9), 0xb8363e);
            }
            canvas.Outline(Ink);
            return canvas;
        }

        private static PixelCanvas Flowers(int v)
        {
            PixelCanvas canvas = new(24, 18);
            int seed = v * 29 + 11;
            (int petal, int dark, int heart) = (v % 4) switch
            {
                0 => (0xd9e0e2, 0x9aa7b2, 0xc8b050),
                1 => (0xd2b048, 0x9a7228, 0xe8dfa8),
                2 => (0xc890b4, 0x8c5a84, 0xf0d0e0),
                _ => (0x7f9ad0, 0x4e629c, 0xe0e8f8)
            };
            for (int i = 0; i < 9; i++)
            {
                int x = 4 + (int)(R(i, seed) * 16);
                int tall = 3 + (int)(R(i, seed + 1) * 5);
                for (int j = 0; j < tall; j++)
                    canvas.Set(x, 17 - j, j < 2 ? 0x1e3528 : i % 2 == 0 ? 0x2c482e : 0x4c6e36);
                canvas.Set(x + 1, 17, 0x1e3528);
            }
            for (int i = 0; i < 7; i++)
            {
                int x = 3 + (int)(R(i, seed + 2) * 18);
                int y = 3 + (int)(R(i, seed + 3) * 9);
                canvas.Set(x, y + 1, dark);
                canvas.Set(x - 1, y, dark);
                canvas.Set(x + 1, y, petal);
                canvas.Set(x, y - 1, petal);
                canvas.Set(x, y, heart);
            }
            return canvas;
        }

        private static PixelCanvas Tuft(int v)
        {
            PixelCanvas canvas = new(20, 13);
            int seed = v * 37 + 1;
            for (int i = 0; i < 15; i++)
            {
                double x = 3 + R(i, seed) * 14;
                double lean = (x - 10) * 0.35 + (R(i, seed + 1) - 0.5) * 2;
                double tall = 5 + R(i, seed + 2) * 7;
                canvas.Line(x, 12, x + lean, 12 - tall, i % 3 == 0 ? 0x5d8244 : i % 3 == 1 ? 0x2c482e : 0x1e3528);
            }
            return canvas;
        }

        private static PixelCanvas Mushrooms(int v)
        {
            PixelCanvas canvas = new(16, 13);
            int cap = v % 2 == 0 ? 0x8a4a30 : 0xa8302e;
            void One(int x, int y, int half)
            {
                canvas.Rect(x - 1, y, 2, 4, 0xd8ccb0);
                canvas.Ball(x, y, half, half * 0.75, PixelCanvas.Ramp(cap), 0.05);
                canvas.Set(x - 1, y - 2, 0xe8dcc0);
                canvas.Set(x + half / 2, y - 1, 0xe8dcc0);
            }
            One(5, 5, 4);
            One(11, 8, 3);
            canvas.Outline(Ink);
            return canvas;
        }

        private static PixelCanvas Reeds(int v)
        {
            PixelCanvas canvas = new(18, 26);
            int seed = v * 19 + 6;
            for (int i = 0; i < 6; i++)
            {
                int x = 2 + i * 3 - (int)(R(i, seed) * 2);
                int tall = 12 + (int)(R(i, seed + 1) * 9);
                for (int y = 25 - tall; y < 26; y++)
                    canvas.Set(x, y, y % 5 == 0 ? 0x748f3c : i % 2 == 0 ? 0x5d7a38 : 0x3f5e32);
                if (i % 2 == 0)
                {
                    canvas.Rect(x, 25 - tall - 4, 2, 5, 0xa85a2a);
                    canvas.Set(x, 25 - tall - 4, 0xd07a3a);
                }
            }
            return canvas;
        }

        private static PixelCanvas Lily(int v)
        {
            PixelCanvas canvas = new(12, 8);
            canvas.Ball(6, 4, 5, 3, [0x22452f, 0x2f5c38, 0x40733f, 0x5d9048], 0.08);
            canvas.Set(7, 5, 0x1b386f);
            canvas.Set(8, 6, 0x1b386f);
            if (v % 2 == 0)
            {
                canvas.Rect(4, 1, 3, 2, 0xe8dce4);
                canvas.Set(5, 1, 0xe0b860);
            }
            return canvas;
        }

        // ---------- skały ----------

        private static PixelCanvas Rock(int v)
        {
            PixelCanvas canvas = new(32, 24);
            int seed = v * 41 + 9;
            Boulder(canvas, 21, 15, 8, 7, seed);
            Boulder(canvas, 10, 15, 8, 7.5, seed + 1);
            if (v % 3 != 0)
                Boulder(canvas, 16, 10, 8, 8, seed + 2);
            Boulder(canvas, 15 + v % 4, 18, 6, 4.5, seed + 3);
            canvas.Outline(Ink);
            // Mech na wierzchu
            for (int i = 0; i < 10; i++)
            {
                int x = 6 + (int)(R(i, seed + 4) * 20);
                for (int y = 1; y < 20; y++)
                {
                    if (canvas.Alpha(x, y) > 0 && canvas.Get(x, y) != Ink)
                    {
                        canvas.Set(x, y, 0x5d7a45);
                        break;
                    }
                }
            }
            return canvas;
        }

        // Głaz o ściętych płaszczyznach
        private static void Boulder(PixelCanvas canvas, double cx, double cy, double rx, double ry, int seed)
        {
            for (int y = (int)(cy - ry); y <= cy + ry; y++)
            {
                for (int x = (int)(cx - rx); x <= cx + rx; x++)
                {
                    double nx = (x + 0.5 - cx) / rx;
                    double ny = (y + 0.5 - cy) / ry;
                    if (Math.Pow(Math.Abs(nx), 2.6) + Math.Pow(Math.Abs(ny), 2.6) > 1)
                        continue;
                    double plane = ny < -0.25 - nx * 0.3 ? 0.78 : nx < 0.25 ? 0.5 : 0.24;
                    canvas.Set(x, y, PixelCanvas.Shade(Stone, plane + (PixelCanvas.Noise(x / 3.0, y / 3.0, seed) - 0.5) * 0.3));
                }
            }
            for (int x = (int)(cx - rx + 1); x < cx + rx; x++)
            {
                if (canvas.Alpha(x, (int)(cy + ry - 1)) > 0)
                    canvas.Set(x, (int)(cy + ry - 1), Stone[0]);
            }
        }

        private static PixelCanvas Pebbles(int v)
        {
            PixelCanvas canvas = new(18, 10);
            Boulder(canvas, 5, 5, 4, 3, v);
            Boulder(canvas, 12, 5.5, 4, 3, v + 1);
            canvas.Outline(Ink);
            return canvas;
        }

        private static PixelCanvas Crystal(int v)
        {
            PixelCanvas canvas = new(22, 28);
            int[] ramp = v % 2 == 0 ? [0x2a2350, 0x4a3f8c, 0x7a6cc8, 0xb0a4f0, 0xe8e0ff] : [0x12404a, 0x1f6c78, 0x38a0a8, 0x78d4d0, 0xd8fff4];
            foreach ((double x, double top, double half) in new[] { (6.0, 12.0, 3.0), (16.0, 9.0, 3.5), (11.0, 1.0, 4.5) })
                canvas.Polygon((px, _) => PixelCanvas.Shade(ramp, px < x - half * 0.3 ? 0.9 : px < x + half * 0.3 ? 0.6 : 0.25), (x, top), (x + half, top + 5), (x + half, 26), (x - half, 26), (x - half, top + 5));
            canvas.Outline(Ink);
            return canvas;
        }

        // ---------- drewno i dobytek ----------

        private static void Box(PixelCanvas canvas, int x, int y, int width, int height, int[] ramp, double tone = 0.5)
        {
            for (int py = y; py < y + height; py++)
            {
                for (int px = x; px < x + width; px++)
                {
                    double value = tone + (py == y ? 0.22 : py == y + height - 1 ? -0.22 : 0) + (px == x ? 0.1 : px == x + width - 1 ? -0.16 : 0) + (PixelCanvas.Rand(px / 3, py, 5) - 0.5) * 0.14;
                    canvas.Set(px, py, PixelCanvas.Shade(ramp, value));
                }
            }
        }

        private static PixelCanvas Stump()
        {
            PixelCanvas canvas = new(18, 17);
            Box(canvas, 2, 5, 14, 10, Bark);
            canvas.Ball(9, 5.5, 7, 4, [0xa87a48, 0xbf9058, 0xd0a468], 0);
            canvas.Ball(9, 5.5, 4, 2, [0x9a6c3e], 0);
            canvas.Ball(9, 5.5, 2, 1, [0xd0a468], 0);
            canvas.Outline(Ink);
            return canvas;
        }

        private static PixelCanvas Log()
        {
            PixelCanvas canvas = new(34, 13);
            Box(canvas, 1, 3, 29, 9, Bark);
            canvas.Ball(29.5, 7.5, 3.5, 4.5, [0xa87a48, 0xbf9058, 0xd0a468], 0);
            canvas.Rect(8, 2, 6, 2, 0x4c6e36);
            canvas.Rect(18, 2, 4, 2, 0x5d8244);
            canvas.Outline(Ink);
            return canvas;
        }

        private static PixelCanvas Lamp(int v)
        {
            PixelCanvas canvas = new(26, 40);
            Box(canvas, 4, 4, 4, 34, WoodTone);
            Box(canvas, 3, 36, 6, 3, WoodTone, 0.3);
            Box(canvas, 1, 2, 23, 4, WoodTone, 0.62);
            canvas.Line(8, 13, 14, 6, WoodTone[2], 2);
            canvas.Rect(18, 6, 1, 4, Metal[1]);
            canvas.Rect(15, 10, 8, 2, Metal[1]);
            canvas.Rect(15, 12, 8, 8, 0xf6a93a);
            canvas.Rect(17, 13, 4, 6, 0xffe79a);
            canvas.Rect(18, 14, 2, 4, 0xfffbe0);
            canvas.Rect(15, 20, 8, 2, Metal[1]);
            canvas.Outline(Ink);
            return v % 2 == 1 ? canvas.Flipped() : canvas;
        }

        private static PixelCanvas Barrel()
        {
            PixelCanvas canvas = new(18, 21);
            for (int y = 2; y < 20; y++)
            {
                double half = 6.2 + Math.Sin((y - 2) / 17.0 * Math.PI) * 1.6;
                for (int x = (int)(9 - half); x < 9 + half; x++)
                {
                    double t = (x - 9 + half) / (half * 2);
                    bool hoop = y is 6 or 7 or 14 or 15;
                    canvas.Set(x, y, PixelCanvas.Shade(hoop ? Metal : WoodTone, 0.8 - t * 0.65 - (!hoop && x % 4 == 0 ? 0.2 : 0)));
                }
            }
            canvas.Ball(9, 3, 6, 2.2, [WoodTone[1], WoodTone[2]], 0.1);
            canvas.Outline(Ink);
            return canvas;
        }

        private static PixelCanvas Crate()
        {
            PixelCanvas canvas = new(20, 21);
            Box(canvas, 1, 1, 18, 5, WoodTone, 0.75);
            Box(canvas, 1, 6, 18, 14, WoodTone, 0.42);
            canvas.Line(3, 8, 16, 17, WoodTone[3], 2);
            canvas.Rect(1, 6, 18, 2, WoodTone[3]);
            canvas.Rect(1, 18, 18, 2, WoodTone[2]);
            canvas.Rect(1, 6, 2, 14, WoodTone[3]);
            canvas.Rect(17, 6, 2, 14, WoodTone[2]);
            canvas.Rect(1, 5, 18, 1, WoodTone[0]);
            canvas.Outline(Ink);
            return canvas;
        }

        private static PixelCanvas Fence()
        {
            PixelCanvas canvas = new(26, 18);
            canvas.Rect(0, 5, 26, 3, WoodTone[2]);
            canvas.Rect(0, 5, 26, 1, WoodTone[3]);
            canvas.Rect(0, 11, 26, 3, WoodTone[2]);
            canvas.Rect(0, 11, 26, 1, WoodTone[3]);
            Box(canvas, 3, 1, 4, 16, WoodTone, 0.55);
            Box(canvas, 18, 1, 4, 16, WoodTone, 0.55);
            canvas.Outline(Ink);
            return canvas;
        }

        private static PixelCanvas Cart()
        {
            PixelCanvas canvas = new(54, 34);
            canvas.Line(40, 22, 52, 27, WoodTone[2], 2);
            canvas.Ball(20, 9, 18, 8, Cloth, 0.08);
            Box(canvas, 1, 10, 39, 13, WoodTone, 0.5);
            canvas.Rect(1, 10, 39, 2, WoodTone[4]);
            canvas.Rect(1, 16, 39, 1, WoodTone[0]);
            canvas.Rect(13, 10, 2, 13, WoodTone[1]);
            canvas.Rect(27, 10, 2, 13, WoodTone[1]);
            foreach (int x in new[] { 9, 32 })
            {
                canvas.Ball(x, 25, 7.5, 7.5, [WoodTone[0]], 0);
                canvas.Ball(x, 25, 5.8, 5.8, [WoodTone[2]], 0);
                canvas.Ball(x, 25, 4.6, 4.6, [0x2b201c], 0);
                canvas.Rect(x - 5, 25, 11, 1, WoodTone[3]);
                canvas.Rect(x, 20, 1, 11, WoodTone[3]);
                canvas.Line(x - 3, 22, x + 3, 28, WoodTone[2]);
                canvas.Line(x + 3, 22, x - 3, 28, WoodTone[2]);
                canvas.Rect(x - 1, 24, 3, 3, Metal[3]);
            }
            canvas.Outline(Ink);
            return canvas;
        }

        private static PixelCanvas Well()
        {
            PixelCanvas canvas = new(30, 38);
            Box(canvas, 4, 10, 3, 18, WoodTone);
            Box(canvas, 23, 10, 3, 18, WoodTone);
            canvas.Polygon((x, y) => PixelCanvas.Shade([0x5a2420, 0x7e3429, 0xa04a34, 0xc0684a], 0.75 - (y - 2) % 4 * 0.16 + (PixelCanvas.Rand(x / 3, y / 4, 4) - 0.5) * 0.3), (15, 0), (30, 12), (0, 12));
            canvas.Rect(7, 15, 16, 1, WoodTone[3]);
            canvas.Rect(14, 16, 1, 7, 0xb8a888);
            Box(canvas, 3, 25, 24, 12, Stone, 0.45);
            canvas.Rect(3, 24, 24, 3, Stone[3]);
            canvas.Rect(6, 25, 18, 2, 0x16264a);
            for (int i = 0; i < 4; i++)
            {
                canvas.Rect(3 + i * 6, 28, 1, 4, Stone[1]);
                canvas.Rect(6 + i * 6, 33, 1, 4, Stone[1]);
            }
            canvas.Rect(3, 32, 24, 1, Stone[1]);
            canvas.Outline(Ink);
            return canvas;
        }

        private static PixelCanvas Column(int v)
        {
            PixelCanvas canvas = new(20, 40);
            int top = v % 3 == 2 ? 16 : 3;
            for (int y = top; y < 36; y++)
            {
                for (int x = 5; x < 15; x++)
                {
                    if (top > 3 && y < top + (int)(R(x, v) * 5))
                        continue;
                    canvas.Set(x, y, PixelCanvas.Shade(Stone, 0.85 - (x - 5) / 10.0 * 0.7 - (x % 3 == 0 ? 0.14 : 0)));
                }
            }
            if (top == 3)
                Box(canvas, 3, 1, 14, 4, Stone, 0.65);
            Box(canvas, 3, 35, 14, 4, Stone, 0.55);
            canvas.Outline(Ink);
            return canvas;
        }

        private static PixelCanvas Statue()
        {
            PixelCanvas canvas = new(20, 40);
            Box(canvas, 3, 31, 14, 8, Stone, 0.45);
            canvas.Ball(10, 21, 5, 11, Stone, 0.08);
            canvas.Ball(10, 8, 4, 4.5, Stone, 0.05);
            canvas.Rect(9, 16, 2, 15, Stone[4]);
            canvas.Outline(Ink);
            return canvas;
        }

        private static PixelCanvas Table()
        {
            PixelCanvas canvas = new(28, 22);
            Box(canvas, 3, 13, 3, 8, WoodTone, 0.35);
            Box(canvas, 22, 13, 3, 8, WoodTone, 0.35);
            Box(canvas, 1, 4, 26, 10, WoodTone, 0.62);
            canvas.Rect(1, 12, 26, 2, WoodTone[1]);
            canvas.Rect(5, 3, 4, 4, 0xc8a050);
            canvas.Ball(18, 7, 4, 2, Metal, 0);
            canvas.Outline(Ink);
            return canvas;
        }

        private static PixelCanvas Bed(int v)
        {
            PixelCanvas canvas = new(22, 30);
            Box(canvas, 1, 1, 20, 6, WoodTone, 0.6);
            int[] blanket = PixelCanvas.Ramp(v % 3 == 0 ? 0x8a3038 : v % 3 == 1 ? 0x34507e : 0x4a6a3c);
            Box(canvas, 2, 7, 18, 20, blanket, 0.5);
            Box(canvas, 4, 6, 14, 6, Cloth, 0.75);
            canvas.Rect(2, 13, 18, 2, blanket[3]);
            Box(canvas, 1, 26, 20, 3, WoodTone, 0.45);
            canvas.Outline(Ink);
            return canvas;
        }

        private static void Flame(PixelCanvas canvas, double cx, double bottom, double size)
        {
            foreach ((double scale, int color) in new[] { (1.0, 0xd8451e), (0.72, 0xf5902c), (0.42, 0xffe184) })
                canvas.Polygon(color, (cx - 5 * size * scale, bottom), (cx - 6 * size * scale, bottom - 5 * size * scale), (cx - 2 * size * scale, bottom - 9 * size * scale), (cx, bottom - 15 * size * scale), (cx + 3 * size * scale, bottom - 8 * size * scale), (cx + 6 * size * scale, bottom - 5 * size * scale), (cx + 5 * size * scale, bottom));
        }

        private static PixelCanvas Hearth()
        {
            PixelCanvas canvas = new(28, 30);
            Box(canvas, 2, 18, 24, 11, Stone, 0.42);
            canvas.Rect(2, 17, 24, 3, Stone[3]);
            canvas.Rect(5, 19, 18, 4, 0x1d1418);
            Flame(canvas, 14, 23, 1.2);
            canvas.Outline(Ink);
            return canvas;
        }

        private static PixelCanvas Campfire()
        {
            PixelCanvas canvas = new(26, 26);
            for (int i = 0; i < 7; i++)
                canvas.Ball(4 + i * 3, 22 + Math.Sin(i / 6.0 * Math.PI) * 1.5, 2.6, 2.2, Stone, 0.05);
            canvas.Line(6, 21, 19, 16, WoodTone[1], 3);
            canvas.Line(19, 21, 7, 16, WoodTone[2], 3);
            Flame(canvas, 13, 19, 1.1);
            canvas.Outline(Ink);
            return canvas;
        }

        private static PixelCanvas Tent()
        {
            PixelCanvas canvas = new(56, 42);
            canvas.Polygon((x, y) => PixelCanvas.Shade(Cloth, 0.75 - (x > 28 ? 0.3 : 0) + (PixelCanvas.Noise(x / 5.0, y / 9.0, 3) - 0.5) * 0.3), (28, 2), (54, 40), (2, 40));
            canvas.Polygon(0x1d1a22, (28, 14), (36, 40), (20, 40));
            canvas.Line(28, 0, 28, 14, WoodTone[2], 2);
            canvas.Polygon(Cloth[1], (28, 14), (20, 40), (16, 40));
            canvas.Outline(Ink);
            return canvas;
        }

        private static PixelCanvas Rug(int v)
        {
            PixelCanvas canvas = new(66, 42);
            int[] ramp = PixelCanvas.Ramp(v % 2 == 0 ? 0x7e2c34 : 0x2f4672);
            for (int y = 0; y < 42; y++)
            {
                for (int x = 2; x < 64; x++)
                {
                    int edge = Math.Min(Math.Min(x - 2, 63 - x), Math.Min(y, 41 - y));
                    double diamond = Math.Abs(x - 33) / 24.0 + Math.Abs(y - 21) / 14.0;
                    int color = edge == 0 ? ramp[0] : edge is 3 or 4 ? 0xb08a48 : diamond is > 0.85 and < 1 ? 0xb08a48 : diamond < 0.4 ? ramp[3] : ramp[2];
                    canvas.Set(x, y, (x + y) % 2 == 0 ? color : PixelCanvas.Darker(color, 0.1));
                }
                if (y % 2 == 0)
                {
                    canvas.Rect(0, y, 2, 1, 0xb08a48);
                    canvas.Rect(64, y, 2, 1, 0xb08a48);
                }
            }
            return canvas;
        }

        private static PixelCanvas Debris(int v)
        {
            PixelCanvas canvas = new(22, 16);
            int seed = v * 23 + 8;
            for (int i = 0; i < 5; i++)
            {
                int x = 2 + (int)(R(i, seed) * 14);
                int y = 4 + (int)(R(i, seed + 1) * 9);
                if (i % 2 == 0)
                    canvas.Line(x, y, x + 5, y + (int)(R(i, seed + 2) * 4) - 2, WoodTone[2], 2);
                else
                    canvas.Ball(x + 2, y, 2.6, 2.2, Stone, 0.05);
            }
            canvas.Outline(Ink);
            return canvas;
        }

        private static PixelCanvas Bones()
        {
            PixelCanvas canvas = new(20, 13);
            canvas.Line(3, 10, 12, 6, 0xc8bfa4, 2);
            canvas.Line(5, 5, 14, 10, 0xb0a68c, 2);
            canvas.Ball(15, 5, 3.5, 3.2, [0x8a8068, 0xc8bfa4, 0xe0d8c0], 0);
            canvas.Set(14, 5, Ink);
            canvas.Set(16, 5, Ink);
            canvas.Outline(Ink);
            return canvas;
        }
    }
}
