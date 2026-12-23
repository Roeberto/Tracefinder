using System;

namespace Tracefinder.Art
{
    // Budynki na mapie okolicy i ich małe odpowiedniki na mapie świata (przedrostek mark_)
    public static class LandmarkPainter
    {
        private const int Ink = 0x14141d;
        private const int Glow = 0xffd27a;
        private const int Door = 0x3a231c;

        private static readonly int[][] Roofs =
        [
            [0x4a1f24, 0x722c2c, 0x9c3f36, 0xc05a44],
            [0x242c52, 0x34427a, 0x4a5ea2, 0x6a80c4],
            [0x4a3420, 0x6e4c2a, 0x946a38, 0xb88a4c]
        ];
        private static readonly int[] Plaster = [0x8c7a66, 0xb8a486, 0xd8c6a4, 0xeedfc0];
        private static readonly int[] Stone = [0x3a3c48, 0x585b68, 0x7c808c, 0xa2a6b0];
        private static readonly int[] Dark = [0x17131c, 0x28212c, 0x3a303c, 0x54444e];
        private static readonly int[] Timber = [0x33211b, 0x553522, 0x7a4c2c, 0x9c663a];
        private static readonly int[] Cave = [0x24262d, 0x343840, 0x4c5158, 0x6c7278];

        public static PixelCanvas Paint(string kind, int v)
        {
            PixelCanvas canvas = kind switch
            {
                "house" => new(46, 50),
                "inn" => new(80, 66),
                "tower" => new(34, 74),
                "nest" or "darkkeep" or "ogrekeep" => new(100, 88),
                "mark_town" => new(62, 44),
                _ => new(48, 44)
            };
            int bottom = canvas.Height - 2;
            switch (kind)
            {
                case "house":
                    House(canvas, 4, bottom, 38, 21, 22, Roofs[v % 3], v);
                    break;
                case "inn":
                    House(canvas, 4, bottom, 46, 28, 26, Roofs[0], v);
                    House(canvas, 40, bottom, 36, 20, 20, Roofs[2], v + 1);
                    break;
                case "tower":
                    Tower(canvas, 7, bottom, 20, 46, Stone, Roofs[1], v);
                    break;
                case "nest":
                    Burrow(canvas, 50, bottom, 46, 56, v);
                    break;
                case "ogrekeep":
                    Castle(canvas, 6, bottom, 88, 36, Stone, null, Glow, v);
                    break;
                case "darkkeep":
                    Castle(canvas, 6, bottom, 88, 40, Dark, Roofs[0], 0xff7a30, v);
                    break;
                case "mark_town":
                    Tower(canvas, 26, 34, 9, 18, Plaster, Roofs[1], v);
                    House(canvas, 8, 32, 13, 7, 7, Roofs[0], v);
                    House(canvas, 40, 32, 13, 7, 7, Roofs[1], v);
                    House(canvas, 2, 39, 14, 8, 7, Roofs[1], v + 1);
                    House(canvas, 17, 41, 13, 7, 7, Roofs[0], v);
                    House(canvas, 32, 41, 13, 7, 7, Roofs[2], v);
                    House(canvas, 46, 39, 14, 8, 7, Roofs[0], v + 1);
                    break;
                case "mark_inn":
                    House(canvas, 6, bottom, 22, 14, 13, Roofs[0], v);
                    House(canvas, 24, bottom, 18, 10, 10, Roofs[2], v);
                    break;
                case "mark_nest":
                    Burrow(canvas, 24, bottom, 20, 24, v);
                    break;
                case "mark_keep":
                    Castle(canvas, 4, bottom, 40, 17, Stone, null, Glow, v);
                    break;
                default:
                    Castle(canvas, 4, bottom, 40, 19, Dark, Roofs[0], 0xff7a30, v);
                    break;
            }
            canvas.Outline(Ink);
            return canvas;
        }

        private static double Grain(int x, int y, int seed) => PixelCanvas.Rand(x, y, seed + 300) - 0.5;

        private static void House(PixelCanvas canvas, int x, int bottom, int width, int wall, int roof, int[] tiles, int seed)
        {
            int top = bottom - wall;
            for (int py = top; py < bottom; py++)
            {
                for (int px = x + 2; px < x + width - 2; px++)
                {
                    bool beam = wall > 12 && (px == x + 2 || px == x + width - 3 || py == top + 1 || (px - x) % 11 == 0);
                    canvas.Set(px, py, beam ? Timber[1] : PixelCanvas.Shade(Plaster, 0.75 - (px - x) / (double)width * 0.45 + Grain(px / 2, py / 2, seed) * 0.25));
                }
            }
            // Dach czterospadowy z rzędami dachówek
            for (int row = 0; row < roof; row++)
            {
                double t = row / (double)roof;
                double inset = (1 - t) * Math.Min(width * 0.24, 9);
                for (int px = (int)(x + inset); px < x + width - inset; px++)
                {
                    bool seam = roof > 10 && (row % 4 == 3 || (px + row / 4 * 3) % 6 == 0 && row % 4 == 2);
                    canvas.Set(px, top - roof + row + 2, PixelCanvas.Shade(tiles, (seam ? 0.3 : 0.72) - (px - x) / (double)width * 0.3 - t * 0.1 + Grain(px, row, seed) * 0.15));
                }
            }
            int door = Math.Max(2, width / 7);
            canvas.Rect(x + width / 2 - door / 2, bottom - Math.Max(4, wall / 2), door, Math.Max(4, wall / 2), Door);
            int pane = Math.Max(2, width / 10);
            foreach (int px in new[] { x + width / 5, x + width * 4 / 5 - pane })
                canvas.Rect(px, top + wall / 3 + 1, pane, pane, Glow);
            if (width > 30)
                canvas.Rect(x + width - 12, top - roof - 1, 5, 9, Stone[1]);
        }

        private static void Wall(PixelCanvas canvas, int x, int top, int width, int bottom, int[] ramp, int seed)
        {
            for (int py = top; py < bottom; py++)
            {
                for (int px = x; px < x + width; px++)
                {
                    bool seam = width > 14 && (py % 5 == 0 || (px + py / 5 * 4) % 8 == 0);
                    canvas.Set(px, py, PixelCanvas.Shade(ramp, 0.8 - (px - x) / (double)width * 0.5 - (seam ? 0.2 : 0) + Grain(px / 3, py / 3, seed) * 0.25));
                }
            }
        }

        private static void Tower(PixelCanvas canvas, int x, int bottom, int width, int height, int[] ramp, int[] roof, int seed, int light = Glow)
        {
            int top = bottom - height;
            Wall(canvas, x, top, width, bottom, ramp, seed);
            if (roof == null)
            {
                for (int px = x - 1; px <= x + width; px += 4)
                    canvas.Rect(px, top - 3, 2, 4, ramp[2]);
            }
            else
            {
                int tall = width;
                for (int row = 0; row < tall; row++)
                {
                    double half = (row + 1.0) / tall * (width / 2.0 + 1.5);
                    double mid = x + width / 2.0;
                    for (int px = (int)Math.Round(mid - half); px < mid + half; px++)
                        canvas.Set(px, top - tall + row + 1, PixelCanvas.Shade(roof, 0.75 - (px - mid + half) / (half * 2) * 0.5));
                }
            }
            int pane = Math.Max(1, width / 6);
            canvas.Rect(x + width / 2 - pane / 2, top + Math.Max(2, height / 6), pane, pane * 2, light);
            if (height > 40)
                canvas.Rect(x + width / 2 - 3, bottom - 10, 6, 10, Door);
        }

        private static void Castle(PixelCanvas canvas, int x, int bottom, int width, int height, int[] ramp, int[] roof, int light, int seed)
        {
            int side = width / 5;
            Tower(canvas, x + width / 2 - side / 2 - 1, bottom - height / 3, side + 2, height, ramp, roof, seed, light);
            Wall(canvas, x + side / 2, bottom - height * 2 / 3, width - side, bottom, ramp, seed + 1);
            for (int px = x + side; px < x + width - side; px += 4)
                canvas.Rect(px, bottom - height * 2 / 3 - 2, 2, 3, ramp[2]);
            Tower(canvas, x, bottom, side, height, ramp, roof, seed + 2, light);
            Tower(canvas, x + width - side, bottom, side, height, ramp, roof, seed + 3, light);
            int gate = Math.Max(5, width / 7);
            canvas.Rect(x + width / 2 - gate / 2, bottom - gate - 1, gate, gate + 1, Door);
            canvas.Rect(x + width / 2 - gate / 2, bottom - gate - 2, gate, 1, light);
        }

        // Skalna nora z ciemnym wejściem i pajęczyną
        private static void Burrow(PixelCanvas canvas, double mid, int bottom, double half, int height, int seed)
        {
            for (int row = 0; row < height; row++)
            {
                double t = (row + 1.0) / height;
                double width = half * Math.Sqrt(1 - Math.Pow(1 - t, 2)) + Grain(row / 3, 1, seed) * 5;
                for (int px = (int)(mid - width); px < mid + width; px++)
                    canvas.Set(px, bottom - height + row, PixelCanvas.Shade(Cave, 0.85 - (px - mid + width) / (width * 2) * 0.5 - t * 0.2 + Grain(px / 4, row / 3, seed) * 0.35));
            }
            double hole = half * 0.42;
            double tall = height * 0.55;
            for (int row = 0; row < tall; row++)
            {
                double width = hole * Math.Sqrt(1 - Math.Pow(1 - (row + 1) / tall, 2));
                for (int px = (int)(mid - width); px < mid + width; px++)
                    canvas.Set(px, bottom - (int)tall + row, 0x0c0b12);
            }
            double cy = bottom - tall * 0.5;
            for (int i = 0; i < 7; i++)
            {
                double angle = Math.PI + i * Math.PI / 6;
                canvas.Line(mid, cy, mid + Math.Cos(angle) * hole * 0.95, cy + Math.Sin(angle) * tall * 0.45, 0x8a94a8);
            }
        }
    }
}
