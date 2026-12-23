using System;

namespace Tracefinder.Art
{
    // Wspólne narzędzia rysowania istot z części. Współrzędne liczy się od stóp, w pikselach istoty średniego rozmiaru.
    public abstract class RigPainter
    {
        protected const int Ink = 0x141018;

        protected readonly double _s;
        protected readonly double _footX;
        protected readonly double _footY;
        protected PixelCanvas _canvas;

        protected RigPainter(double scale, double side, double below)
        {
            _s = scale;
            int size = (int)Math.Ceiling(side * scale);
            _canvas = new PixelCanvas(size, size);
            _footX = size / 2;
            _footY = size - Math.Ceiling(below * scale);
        }

        protected double X(double units) => _footX + units * _s;
        protected double Y(double units) => _footY + units * _s;

        // Część z własnym ciemnym konturem, żeby ręka nie zlewała się z tułowiem
        protected void Part(int outline, Action<PixelCanvas> paint)
        {
            PixelCanvas part = new(_canvas.Width, _canvas.Height);
            paint(part);
            part.Outline(outline);
            _canvas.Draw(part, 0, 0);
        }

        protected void Blob(PixelCanvas canvas, double x, double y, double rx, double ry, int[] ramp, double bias = 0)
        {
            canvas.Ball(X(x), Y(y), rx * _s, ry * _s, ramp, 0.03, 3, bias);
        }

        protected void Limb(PixelCanvas canvas, double x0, double y0, double x1, double y1, double thick, int color)
        {
            canvas.Line(X(x0), Y(y0), X(x1), Y(y1), color, Math.Max(1, (int)Math.Round(thick * _s)));
        }

        protected void Pixel(PixelCanvas canvas, double x, double y, double width, double height, int color)
        {
            canvas.Rect((int)Math.Round(X(x)), (int)Math.Round(Y(y)), Math.Max(1, (int)Math.Round(width * _s)), Math.Max(1, (int)Math.Round(height * _s)), color);
        }

        protected void Shape(PixelCanvas canvas, int[] ramp, double tone, params (double X, double Y)[] points)
        {
            (double X, double Y)[] placed = new (double, double)[points.Length];
            double top = double.MaxValue;
            double bottom = double.MinValue;
            for (int i = 0; i < points.Length; i++)
            {
                placed[i] = (X(points[i].X), Y(points[i].Y));
                top = Math.Min(top, placed[i].Y);
                bottom = Math.Max(bottom, placed[i].Y);
            }
            canvas.Polygon((_, y) => PixelCanvas.Shade(ramp, tone + 0.18 - (y - top) / Math.Max(1, bottom - top) * 0.36), placed);
        }
    }
}
