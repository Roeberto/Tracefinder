using System.Collections.Concurrent;

namespace Tracefinder.Art
{
    // Klatki istot malowane przy pierwszym użyciu i trzymane w pamięci
    public static class Sprites
    {
        private static readonly ConcurrentDictionary<(Look, Facing, Motion, int), SpriteFrame> Cache = new();

        public static SpriteFrame Frame(Look look, Facing facing, Motion motion, int frame)
        {
            return Cache.GetOrAdd((look, facing, motion, frame), key => key.Item1 is Figure figure
                ? FigurePainter.Paint(figure, key.Item2, key.Item3, key.Item4)
                : CreaturePainter.Paint((Creature)key.Item1, key.Item2, key.Item3, key.Item4));
        }

        // Portret: głowa figurki albo cały stwór wpisany w kwadrat
        public static PixelCanvas Portrait(Look look, int size)
        {
            if (look is Figure figure)
                return FigurePainter.Portrait(figure with { Scale = 1 }, size);
            PixelCanvas source = CreaturePainter.Paint((Creature)look with { Scale = 1 }, Facing.Right, Motion.Idle, 0).Canvas;
            int left = source.Width, top = source.Height, right = 0, bottom = 0;
            for (int y = 0; y < source.Height; y++)
            {
                for (int x = 0; x < source.Width; x++)
                {
                    if (source.Alpha(x, y) == 0)
                        continue;
                    left = System.Math.Min(left, x);
                    right = System.Math.Max(right, x);
                    top = System.Math.Min(top, y);
                    bottom = System.Math.Max(bottom, y);
                }
            }
            PixelCanvas result = new(size, size);
            double step = System.Math.Max(right - left + 1, bottom - top + 1) / (size - 2.0);
            double shiftX = left - (size * step - (right - left + 1)) / 2;
            double shiftY = top - (size * step - (bottom - top + 1)) / 2;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    int sx = (int)System.Math.Floor(shiftX + (x + 0.5) * step);
                    int sy = (int)System.Math.Floor(shiftY + (y + 0.5) * step);
                    if (source.Alpha(sx, sy) > 0)
                        result.Set(x, y, source.Get(sx, sy), source.Alpha(sx, sy));
                }
            }
            return result;
        }
    }
}
