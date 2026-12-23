using System;

namespace Tracefinder.Art
{
    // Obraz w pamięci i proste narzędzia malarskie. Kolor to 0xRRGGBB, a piksel trzyma jeszcze przezroczystość.
    public sealed class PixelCanvas
    {
        public int Width { get; }
        public int Height { get; }
        // Kolejność bajtów RGBA, taka sama jak w obrazach Godota
        public byte[] Data { get; }

        public PixelCanvas(int width, int height)
        {
            Width = width;
            Height = height;
            Data = new byte[width * height * 4];
        }

        public bool Inside(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height;

        public int Alpha(int x, int y) => Inside(x, y) ? Data[(y * Width + x) * 4 + 3] : 0;

        public int Get(int x, int y)
        {
            if (!Inside(x, y))
                return 0;
            int i = (y * Width + x) * 4;
            return Data[i] << 16 | Data[i + 1] << 8 | Data[i + 2];
        }

        public void Set(int x, int y, int color, int alpha = 255)
        {
            if (!Inside(x, y))
                return;
            int i = (y * Width + x) * 4;
            Data[i] = (byte)(color >> 16);
            Data[i + 1] = (byte)(color >> 8);
            Data[i + 2] = (byte)color;
            Data[i + 3] = (byte)alpha;
        }

        // Kładzie kolor na istniejący z podanym kryciem 0-1
        public void Blend(int x, int y, int color, double opacity)
        {
            if (!Inside(x, y))
                return;
            if (Alpha(x, y) == 0)
                Set(x, y, color, (int)(opacity * 255));
            else
                Set(x, y, Mix(Get(x, y), color, opacity), Math.Max(Alpha(x, y), (int)(opacity * 255)));
        }

        public void Rect(int x, int y, int width, int height, int color)
        {
            for (int py = y; py < y + height; py++)
            {
                for (int px = x; px < x + width; px++)
                    Set(px, py, color);
            }
        }

        public void Line(double x0, double y0, double x1, double y1, int color, int thickness = 1)
        {
            int steps = Math.Max(1, (int)Math.Ceiling(Math.Max(Math.Abs(x1 - x0), Math.Abs(y1 - y0))));
            for (int i = 0; i <= steps; i++)
            {
                double t = (double)i / steps;
                int x = (int)Math.Round(x0 + (x1 - x0) * t - (thickness - 1) / 2.0);
                int y = (int)Math.Round(y0 + (y1 - y0) * t - (thickness - 1) / 2.0);
                Rect(x, y, thickness, thickness, color);
            }
        }

        // Elipsa cieniowana jak kula oświetlona z lewej góry; ramp idzie od najciemniejszego do najjaśniejszego
        public void Ball(double cx, double cy, double rx, double ry, int[] ramp, double grain = 0.12, int seed = 0, double bias = 0)
        {
            for (int y = (int)Math.Floor(cy - ry); y <= (int)Math.Ceiling(cy + ry); y++)
            {
                for (int x = (int)Math.Floor(cx - rx); x <= (int)Math.Ceiling(cx + rx); x++)
                {
                    double nx = (x + 0.5 - cx) / rx;
                    double ny = (y + 0.5 - cy) / ry;
                    double d = nx * nx + ny * ny;
                    if (d > 1)
                        continue;
                    double nz = Math.Sqrt(1 - d);
                    double light = -nx * 0.45 - ny * 0.62 + nz * 0.55;
                    Set(x, y, Shade(ramp, 0.42 + light * 0.52 + bias + (Rand(x, y, seed) - 0.5) * grain * 2));
                }
            }
        }

        public static int Shade(int[] ramp, double value)
        {
            return ramp[Math.Clamp((int)(value * ramp.Length), 0, ramp.Length - 1)];
        }

        // Wielokąt wypełniony jednym kolorem
        public void Polygon(int color, params (double X, double Y)[] points)
        {
            Polygon((_, _) => color, points);
        }

        public void Polygon(Func<int, int, int> colorAt, params (double X, double Y)[] points)
        {
            double top = double.MaxValue;
            double bottom = double.MinValue;
            double left = double.MaxValue;
            double right = double.MinValue;
            foreach ((double x, double y) in points)
            {
                top = Math.Min(top, y);
                bottom = Math.Max(bottom, y);
                left = Math.Min(left, x);
                right = Math.Max(right, x);
            }
            for (int y = (int)Math.Floor(top); y <= (int)Math.Ceiling(bottom); y++)
            {
                for (int x = (int)Math.Floor(left); x <= (int)Math.Ceiling(right); x++)
                {
                    if (Contains(points, x + 0.5, y + 0.5))
                        Set(x, y, colorAt(x, y));
                }
            }
        }

        private static bool Contains((double X, double Y)[] points, double x, double y)
        {
            bool inside = false;
            for (int i = 0, j = points.Length - 1; i < points.Length; j = i++)
            {
                if (points[i].Y > y != points[j].Y > y && x < (points[j].X - points[i].X) * (y - points[i].Y) / (points[j].Y - points[i].Y) + points[i].X)
                    inside = !inside;
            }
            return inside;
        }

        // Ciemny kontur dookoła wszystkiego, co już namalowane
        public void Outline(int color)
        {
            bool[] solid = new bool[Width * Height];
            for (int i = 0; i < solid.Length; i++)
                solid[i] = Data[i * 4 + 3] > 127;
            for (int y = 0; y < Height; y++)
            {
                for (int x = 0; x < Width; x++)
                {
                    if (solid[y * Width + x])
                        continue;
                    bool near = x > 0 && solid[y * Width + x - 1] || x < Width - 1 && solid[y * Width + x + 1]
                        || y > 0 && solid[(y - 1) * Width + x] || y < Height - 1 && solid[(y + 1) * Width + x];
                    if (near)
                        Set(x, y, color);
                }
            }
        }

        public void Draw(PixelCanvas source, int left, int top, bool flip = false)
        {
            for (int y = 0; y < source.Height; y++)
            {
                for (int x = 0; x < source.Width; x++)
                {
                    int alpha = source.Alpha(x, y);
                    if (alpha == 0)
                        continue;
                    int target = left + (flip ? source.Width - 1 - x : x);
                    if (alpha == 255)
                        Set(target, top + y, source.Get(x, y));
                    else
                        Blend(target, top + y, source.Get(x, y), alpha / 255.0);
                }
            }
        }

        public PixelCanvas Flipped()
        {
            PixelCanvas result = new(Width, Height);
            result.Draw(this, 0, 0, true);
            return result;
        }

        // ---------- kolory i szum ----------

        public static int Mix(int a, int b, double t)
        {
            t = Math.Clamp(t, 0, 1);
            int r = (int)Math.Round((a >> 16 & 255) + ((b >> 16 & 255) - (a >> 16 & 255)) * t);
            int g = (int)Math.Round((a >> 8 & 255) + ((b >> 8 & 255) - (a >> 8 & 255)) * t);
            int blue = (int)Math.Round((a & 255) + ((b & 255) - (a & 255)) * t);
            return r << 16 | g << 8 | blue;
        }

        public static int Darker(int color, double amount) => Mix(color, 0x0d0f1b, amount);

        public static int Lighter(int color, double amount) => Mix(color, 0xfff0cf, amount);

        // Pięć odcieni od cienia do światła zbudowanych z jednego koloru
        public static int[] Ramp(int color)
        {
            return [Darker(color, 0.62), Darker(color, 0.36), color, Lighter(color, 0.2), Lighter(color, 0.42)];
        }

        public static double Rand(int x, int y, int seed)
        {
            unchecked
            {
                uint h = (uint)seed * 2654435761u + (uint)x * 73856093u ^ (uint)y * 19349663u;
                h = (h ^ h >> 13) * 2246822519u;
                h = (h ^ h >> 15) * 3266489917u;
                h ^= h >> 16;
                return (h & 0xffffff) / (double)0x1000000;
            }
        }

        // Płynny szum 0-1 o oczku jednostkowym
        public static double Noise(double x, double y, int seed)
        {
            int x0 = (int)Math.Floor(x);
            int y0 = (int)Math.Floor(y);
            double tx = x - x0;
            double ty = y - y0;
            tx = tx * tx * (3 - 2 * tx);
            ty = ty * ty * (3 - 2 * ty);
            double top = Rand(x0, y0, seed) + (Rand(x0 + 1, y0, seed) - Rand(x0, y0, seed)) * tx;
            double bottom = Rand(x0, y0 + 1, seed) + (Rand(x0 + 1, y0 + 1, seed) - Rand(x0, y0 + 1, seed)) * tx;
            return top + (bottom - top) * ty;
        }
    }
}
