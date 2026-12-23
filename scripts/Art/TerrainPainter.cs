using System;
using System.Collections.Generic;
using System.Linq;

namespace Tracefinder.Art
{
    // Maluje podłoże: pole ma 24 piksele, a brzegi wody i skarp idą schodkami po 8. Wynik zależy tylko od opisu sceny.
    public static class TerrainPainter
    {
        public const int Tile = 24;
        private const int Step = 8;

        private static readonly int[] Grass = [0x334730, 0x3b5035, 0x435839, 0x4d613d, 0x5b7045];
        private static readonly int[] HighGrass = [0x3f573c, 0x445c3e, 0x4f6644, 0x5a7149, 0x648446];
        private static readonly int[] Path = [0x4a3429, 0x5a4035, 0x6b4f42, 0x755848, 0x866852];
        private static readonly int[] Mud = [0x2e3428, 0x3a3a2b, 0x453f2f, 0x504735, 0x5c523d];
        private static readonly int[] Marsh = [0x26392f, 0x2d4335, 0x35503b, 0x3f5b40, 0x527049];
        private static readonly int[] Rock = [0x3d4247, 0x484d52, 0x555a5d, 0x62676a, 0x777c7d];
        private static readonly int[] Sand = [0x7a6a45, 0x8a784e, 0x9a8758, 0xa89562, 0xbcaa76];
        private static readonly int[] Snow = [0x8d9fc0, 0xa3b4d2, 0xb8c6e0, 0xc9d5ea, 0xe0e8f5];
        private static readonly int[] Ash = [0x2e2529, 0x382c2f, 0x443437, 0x503d3e, 0x654b47];
        private static readonly int[] Water = [0x10214c, 0x152b5c, 0x1b386f, 0x24487f, 0x3a68a0];
        private static readonly int[] Lava = [0x7a1f16, 0xb5361a, 0xe0601f, 0xf79a35, 0xffdc70];
        private static readonly int[] Earth = [0x2c1d1a, 0x3f2a22, 0x553a2b, 0x6f4f38, 0x866246];
        private static readonly int[] Cliffs = [0x24262d, 0x343840, 0x474c54, 0x5e646b, 0x7c8286];
        private static readonly int[] Planks = [0x33211b, 0x4a2f22, 0x643f2a, 0x744a31, 0x8a5c3c];
        private static readonly int[] Flags = [0x34363f, 0x464954, 0x575b66, 0x656974, 0x7a7e87];
        private static readonly int[] KeepFlags = [0x25242e, 0x33323f, 0x403f4d, 0x4c4b5a, 0x5f5e6d];
        private static readonly int[] Bricks = [0x211f29, 0x373742, 0x4d4e59, 0x62636d, 0x80818a];

        public static PixelCanvas Paint(TileScene scene) => Paint(scene, 0, 0, scene.Width, scene.Height);

        // Fragment sceny w polach; sąsiednie fragmenty pasują do siebie bez szwów
        public static PixelCanvas Paint(TileScene scene, int left, int top, int width, int height)
        {
            PixelCanvas canvas = new(width * Tile, height * Tile);
            for (int y = 0; y < canvas.Height; y++)
            {
                for (int x = 0; x < canvas.Width; x++)
                    canvas.Set(x, y, ColorAt(scene, left * Tile + x, top * Tile + y));
            }
            Tufts(scene, canvas, left, top, width, height);

            // Cienie pod wysokimi rekwizytami, potem płaskie rekwizyty od tylnych do przednich
            List<SceneProp> near = scene.Props.Where(p => p.X > left - 4 && p.Y > top - 4 && p.X < left + width + 4 && p.Y < top + height + 4).ToList();
            foreach (SceneProp prop in near)
                Shadow(canvas, prop, left, top);
            foreach (SceneProp prop in near.Where(p => PropPainter.IsFlat(p.Kind)).OrderBy(p => p.Y))
            {
                PixelCanvas sprite = PropPainter.Sprite(prop.Kind, prop.Variant);
                canvas.Draw(sprite, (int)Math.Round((prop.X - left) * Tile) - sprite.Width / 2, (int)Math.Round((prop.Y - top) * Tile) - sprite.Height);
            }
            return canvas;
        }

        private static void Shadow(PixelCanvas canvas, SceneProp prop, int left, int top)
        {
            (double rx, double ry) = PropPainter.ShadowOf(prop.Kind);
            if (rx <= 0)
                return;
            double cx = (prop.X - left) * Tile + 1;
            double cy = (prop.Y - top) * Tile - 1;
            for (int y = (int)(cy - ry); y <= cy + ry; y++)
            {
                for (int x = (int)(cx - rx); x <= cx + rx; x++)
                {
                    double nx = (x + 0.5 - cx) / rx;
                    double ny = (y + 0.5 - cy) / ry;
                    double d = nx * nx + ny * ny;
                    if (d < 0.7 || d < 1 && (x + y) % 2 == 0)
                        canvas.Blend(x, y, 0x10141a, 0.4);
                }
            }
        }

        // ---------- granice ----------

        private static bool IsWet(Ground ground) => ground == Ground.Water || ground == Ground.Lava;

        // Udział pól danego rodzaju wokół środka ośmiopikselowej kostki; próg 0,5 daje ukośne schodki
        private static bool Covers(TileScene scene, int stepX, int stepY, Func<Ground, bool> kind)
        {
            double x = (stepX + 0.5) / 3 - 0.5;
            double y = (stepY + 0.5) / 3 - 0.5;
            int x0 = (int)Math.Floor(x);
            int y0 = (int)Math.Floor(y);
            double tx = x - x0;
            double ty = y - y0;
            double sum = 0;
            if (kind(scene[x0, y0])) sum += (1 - tx) * (1 - ty);
            if (kind(scene[x0 + 1, y0])) sum += tx * (1 - ty);
            if (kind(scene[x0, y0 + 1])) sum += (1 - tx) * ty;
            if (kind(scene[x0 + 1, y0 + 1])) sum += tx * ty;
            return sum > 0.5;
        }

        private static bool Wet(TileScene scene, int stepX, int stepY) => Covers(scene, stepX, stepY, IsWet);

        private static bool High(TileScene scene, int stepX, int stepY) => Covers(scene, stepX, stepY, g => g == Ground.Cliff);

        private static int ColorAt(TileScene scene, int px, int py)
        {
            int tileX = px / Tile;
            int tileY = py / Tile;
            Ground tile = scene[tileX, tileY];
            if (tile == Ground.Wall)
                return WallColor(scene, px, py, tileX, tileY);
            if (tile is Ground.Wood or Ground.Stone or Ground.Keep)
                return FloorColor(scene, tile, px, py, tileX, tileY);
            if (tile == Ground.Bridge)
                return BridgeColor(scene, px, py, tileX, tileY);

            int sx = px / Step;
            int sy = py / Step;
            int ox = px % Step;
            int oy = py % Step;
            if (High(scene, sx, sy))
                return CliffColor(scene, px, py, sx, sy, ox, oy);
            if (Wet(scene, sx, sy))
                return WaterColor(scene, px, py, sx, sy, ox, oy);

            int color = SoftColor(scene, px, py, out Ground soft);
            // Jasna krawędź trawy nad wodą
            int rim = Rim(soft);
            bool east = Wet(scene, sx + 1, sy) && ox >= Step - 2;
            bool west = Wet(scene, sx - 1, sy) && ox < 2;
            bool north = Wet(scene, sx, sy - 1) && oy < 2;
            bool south = Wet(scene, sx, sy + 1) && oy >= Step - 3 + (PixelCanvas.Rand(px, 0, scene.Seed) > 0.6 ? 0 : 1);
            if (east || west || north || south)
                return ox == 0 && west || ox == Step - 1 && east || oy == 0 && north ? PixelCanvas.Darker(rim, 0.25) : rim;
            // Cień pod skarpą i murem
            int shade = 0;
            if (High(scene, sx, sy - 1))
                shade = 5 - oy;
            if (py % Tile < 6 && scene[tileX, tileY - 1] == Ground.Wall)
                shade = Math.Max(shade, 6 - py % Tile);
            if (shade > 0)
                color = PixelCanvas.Darker(color, 0.12 + shade * 0.07);
            if (High(scene, sx - 1, sy) && ox < 3)
                color = PixelCanvas.Darker(color, 0.3);
            return color;
        }

        private static int Rim(Ground ground) => ground switch
        {
            Ground.Snow => 0xe8eef8,
            Ground.Sand => 0xcdbb84,
            Ground.Rock => 0x8a9090,
            Ground.Ash => 0x7a5a50,
            Ground.Path or Ground.Mud => 0x7a6a45,
            Ground.Marsh => 0x5f7d3f,
            _ => 0x748f3c
        };

        // ---------- miękkie podłoża ----------

        private static int SoftColor(TileScene scene, int px, int py, out Ground ground)
        {
            int seed = scene.Seed;
            // Ziarnisty, poszarpany brzeg zamiast prostej krawędzi pola
            double bendX = (PixelCanvas.Noise(px / 11.0, py / 11.0, seed + 1) - 0.5) * 15 + (PixelCanvas.Noise(px / 3.0, py / 3.0, seed + 2) - 0.5) * 7;
            double bendY = (PixelCanvas.Noise(px / 11.0, py / 11.0, seed + 3) - 0.5) * 15 + (PixelCanvas.Noise(px / 3.0, py / 3.0, seed + 4) - 0.5) * 7;
            double fx = (px + bendX) / Tile - 0.5;
            double fy = (py + bendY) / Tile - 0.5;
            int x0 = (int)Math.Floor(fx);
            int y0 = (int)Math.Floor(fy);
            double tx = fx - x0;
            double ty = fy - y0;
            Ground a = Natural(scene, x0, y0);
            Ground b = Natural(scene, x0 + 1, y0);
            Ground c = Natural(scene, x0, y0 + 1);
            Ground d = Natural(scene, x0 + 1, y0 + 1);
            double wa = (1 - tx) * (1 - ty);
            double wb = tx * (1 - ty);
            double wc = (1 - tx) * ty;
            double wd = tx * ty;
            double Weight(Ground g) => (a == g ? wa : 0) + (b == g ? wb : 0) + (c == g ? wc : 0) + (d == g ? wd : 0);
            ground = a;
            double best = Weight(a);
            foreach (Ground g in (ReadOnlySpan<Ground>)[b, c, d])
            {
                double weight = Weight(g);
                if (weight > best)
                {
                    best = weight;
                    ground = g;
                }
            }
            int color = Texture(ground, px, py, seed);
            // Obrzeże ścieżki jest ciemniejsze
            if (best < 0.6 && ground is Ground.Path or Ground.Mud && best < 0.6)
                color = PixelCanvas.Mix(color, 0x4a3429, 0.6);
            return color;
        }

        // Twarde pola udają trawę sąsiadów, żeby miękki brzeg nie próbował ich rozmywać
        private static Ground Natural(TileScene scene, int x, int y)
        {
            Ground ground = scene[x, y];
            if (ground < Ground.Water)
                return ground;
            foreach ((int dx, int dy) in (ReadOnlySpan<(int, int)>)[(1, 0), (-1, 0), (0, 1), (0, -1)])
            {
                if (scene[x + dx, y + dy] < Ground.Water && scene[x + dx, y + dy] != Ground.Path)
                    return scene[x + dx, y + dy];
            }
            return scene.CliffTop;
        }

        private static int Texture(Ground ground, int px, int py, int seed)
        {
            int[] ramp = ground switch
            {
                Ground.Path => Path,
                Ground.Mud => Mud,
                Ground.Marsh => Marsh,
                Ground.Rock => Rock,
                Ground.Sand => Sand,
                Ground.Snow => Snow,
                Ground.Ash => Ash,
                _ => Grass
            };
            double patch = PixelCanvas.Noise(px / 26.0, py / 20.0, seed + 5) * 0.6 + PixelCanvas.Noise(px / 9.0, py / 7.0, seed + 6) * 0.4;
            double grain = PixelCanvas.Rand(px, py / 2, seed + 7);
            double value = 0.5 + (patch - 0.5) * 0.75 + (grain - 0.5) * 0.24;
            if (ground == Ground.Path)
                value = 0.5 + (PixelCanvas.Noise(px / 5.0, py / 3.0, seed + 8) - 0.5) * 0.7 + (grain - 0.5) * 0.35;
            if (ground is Ground.Rock or Ground.Ash)
                value += PixelCanvas.Noise(px / 6.0, py / 4.0, seed + 9) > 0.72 ? -0.25 : 0;
            if (ground == Ground.Marsh && PixelCanvas.Noise(px / 14.0, py / 5.0, seed + 10) > 0.7)
                return PixelCanvas.Mix(Water[2], Marsh[1], 0.35);
            double speck = PixelCanvas.Rand(px, py, seed + 11);
            if (speck > 0.9985)
                return ground == Ground.Snow ? 0xffffff : 0xa89a4a;
            if (speck < 0.0012 && ground is Ground.Grass)
                return 0x7a4a26;
            return PixelCanvas.Shade(ramp, value);
        }

        // Pojedyncze źdźbła rozrzucone po trawie
        private static void Tufts(TileScene scene, PixelCanvas canvas, int left, int top, int width, int height)
        {
            for (int cy = top * 4; cy < (top + height) * 4; cy++)
            {
                for (int cx = left * 4; cx < (left + width) * 4; cx++)
                {
                    double chance = PixelCanvas.Rand(cx, cy, scene.Seed + 20);
                    if (chance > 0.42)
                        continue;
                    int px = cx * 6 + (int)(PixelCanvas.Rand(cx, cy, scene.Seed + 21) * 6);
                    int py = cy * 6 + (int)(PixelCanvas.Rand(cx, cy, scene.Seed + 22) * 6);
                    if (scene[px / Tile, py / Tile] is not (Ground.Grass or Ground.Marsh) || High(scene, px / Step, py / Step) || Wet(scene, px / Step, py / Step))
                        continue;
                    SoftColor(scene, px, py, out Ground ground);
                    if (ground is not (Ground.Grass or Ground.Marsh))
                        continue;
                    int x = px - left * Tile;
                    int y = py - top * Tile;
                    if (chance < 0.06)
                    {
                        // Większa kępka
                        for (int i = -2; i <= 2; i++)
                        {
                            int tall = 2 + (int)(PixelCanvas.Rand(px + i, py, scene.Seed) * 4);
                            for (int j = 0; j < tall; j++)
                                Put(canvas, x + i, y - j, i % 2 == 0 ? 0x2c482e : 0x3f5e32);
                        }
                    }
                    else
                    {
                        int tone = chance < 0.24 ? 0x5f7548 : 0x334a31;
                        Put(canvas, x, y, tone);
                        Put(canvas, x, y - 1, tone);
                    }
                }
            }
        }

        private static void Put(PixelCanvas canvas, int x, int y, int color)
        {
            if (canvas.Inside(x, y))
                canvas.Set(x, y, color);
        }

        // ---------- woda ----------

        private static int WaterColor(TileScene scene, int px, int py, int sx, int sy, int ox, int oy)
        {
            int seed = scene.Seed;
            bool lava = scene[px / Tile, py / Tile] == Ground.Lava;
            // Brzeg od północy to widoczna ziemna ścianka na całą kostkę
            if (!Wet(scene, sx, sy - 1))
            {
                if (oy < 2 + (PixelCanvas.Rand(px / 2, sy, seed + 30) > 0.6 ? 1 : 0))
                {
                    SoftColor(scene, px, Math.Max(0, py - 6), out Ground above);
                    return oy == 0 ? Rim(above) : PixelCanvas.Darker(Rim(above), 0.3);
                }
                if (oy == Step - 1)
                    return lava ? Lava[4] : Water[4];
                return EarthColor(px, py, seed, Earth);
            }
            if (!Wet(scene, sx - 1, sy) && ox == 0 || !Wet(scene, sx + 1, sy) && ox == Step - 1)
                return PixelCanvas.Darker(Earth[1], 0.2);

            int[] ramp = lava ? Lava : Water;
            double value = 0.36 + (PixelCanvas.Noise(px / 15.0, py / 11.0, seed + 31) - 0.5) * 0.75;
            int color = PixelCanvas.Shade(ramp, Math.Min(value, 0.75));
            // Krótkie poziome fale
            int row = py / 2;
            double wave = PixelCanvas.Noise(px / 7.0, row * 1.7, seed + 32);
            if (py % 2 == 0 && wave > 0.79)
                color = ramp[3 + (wave > 0.88 ? 1 : 0)];
            return color;
        }

        private static int EarthColor(int px, int py, int seed, int[] ramp)
        {
            // Nieregularne kamienie: krótkie poziome cegły z ciemną spoiną
            int row = py / 4;
            int shift = (int)(PixelCanvas.Rand(row, 3, seed) * 7);
            int brick = (px + shift) / 6;
            if (py % 4 == 3 || (px + shift) % 6 == 5)
                return ramp[PixelCanvas.Rand(px, py, seed + 33) > 0.3 ? 0 : 1];
            double value = 0.35 + PixelCanvas.Rand(brick, row, seed + 34) * 0.4 + (py % 4 == 0 ? 0.18 : 0) + (PixelCanvas.Rand(px, py, seed + 35) - 0.5) * 0.2;
            return PixelCanvas.Shade(ramp, value);
        }

        // ---------- skarpy ----------

        private static int CliffColor(TileScene scene, int px, int py, int sx, int sy, int ox, int oy)
        {
            int seed = scene.Seed;
            bool rocky = scene.CliffTop is Ground.Rock or Ground.Snow or Ground.Ash;
            int[] face = rocky ? Cliffs : Earth;
            if (scene.CliffTop == Ground.Ash)
                face = Ash;
            int below = !High(scene, sx, sy + 1) ? 0 : !High(scene, sx, sy + 2) ? 1 : 2;
            int rim = Rim(scene.CliffTop);
            // Dwie dolne kostki to pionowa ściana, wyżej jest trawa z nierównym nawisem
            int fromTop = below == 1 ? oy : below == 0 ? oy + Step : -1;
            if (fromTop >= 0)
            {
                int hang = 2 + (int)(PixelCanvas.Rand(px / 2, sy + below, seed + 40) * 4) + (int)(PixelCanvas.Rand(px, 1, seed + 41) * 2);
                if (fromTop < hang)
                    return fromTop < hang - 2 ? rim : PixelCanvas.Darker(rim, 0.3);
                if (fromTop == 15)
                    return PixelCanvas.Darker(face[0], 0.4);
                bool side = !High(scene, sx - 1, sy) && ox == 0 || !High(scene, sx + 1, sy) && ox == Step - 1;
                int color = EarthColor(px, py, seed, face);
                return side || fromTop < hang + 2 ? PixelCanvas.Darker(color, 0.45) : color;
            }

            bool west = !High(scene, sx - 1, sy) && ox < 2;
            bool east = !High(scene, sx + 1, sy) && ox >= Step - 2;
            bool north = !High(scene, sx, sy - 1) && oy < 2;
            if (west || east || north)
                return ox == 0 && west || ox == Step - 1 && east || oy == 0 && north ? rim : PixelCanvas.Darker(rim, 0.15);
            if (scene.CliffTop == Ground.Grass)
            {
                double value = 0.5 + (PixelCanvas.Noise(px / 14.0, py / 10.0, seed + 42) - 0.5) * 0.7 + (PixelCanvas.Rand(px, py / 2, seed + 7) - 0.5) * 0.25;
                return PixelCanvas.Shade(HighGrass, value);
            }
            return PixelCanvas.Lighter(Texture(scene.CliffTop, px, py, seed), 0.08);
        }

        // ---------- budowle ----------

        private static int FloorColor(TileScene scene, Ground tile, int px, int py, int tileX, int tileY)
        {
            int seed = scene.Seed;
            int color;
            if (tile == Ground.Wood)
            {
                int plank = py / 6;
                int offset = (int)(PixelCanvas.Rand(plank, 0, seed + 50) * 40);
                int board = (px + offset) / 40;
                double value = 0.42 + PixelCanvas.Rand(board, plank, seed + 51) * 0.3 + (PixelCanvas.Noise(px / 12.0, py * 1.0, seed + 52) - 0.5) * 0.35;
                color = PixelCanvas.Shade(Planks, value);
                if (py % 6 == 5 || (px + offset) % 40 == 0)
                    color = Planks[0];
                else if (py % 6 == 0)
                    color = PixelCanvas.Lighter(color, 0.07);
                if (((px + offset) % 40 == 2 || (px + offset) % 40 == 38) && py % 6 == 2)
                    color = Planks[1];
            }
            else
            {
                int[] ramp = tile == Ground.Stone ? Flags : KeepFlags;
                int row = py / 12;
                int shift = row % 2 * 8;
                int column = (px + shift) / 16;
                double value = 0.4 + PixelCanvas.Rand(column, row, seed + 53) * 0.25 + (PixelCanvas.Noise(px / 5.0, py / 5.0, seed + 54) - 0.5) * 0.3 + (PixelCanvas.Rand(px, py, seed + 55) - 0.5) * 0.12;
                color = PixelCanvas.Shade(ramp, value);
                if (py % 12 == 11 || (px + shift) % 16 == 15)
                    color = ramp[0];
                else if (py % 12 == 0 || (px + shift) % 16 == 0)
                    color = PixelCanvas.Lighter(color, 0.08);
            }
            int shade = scene[tileX, tileY - 1] == Ground.Wall ? 7 - py % Tile : 0;
            if (scene[tileX - 1, tileY] == Ground.Wall)
                shade = Math.Max(shade, 4 - px % Tile);
            return shade > 0 ? PixelCanvas.Darker(color, 0.1 + shade * 0.07) : color;
        }

        // Mur: widoczny wierzch, a od południa ceglana ściana
        private static int WallColor(TileScene scene, int px, int py, int tileX, int tileY)
        {
            int ox = px % Tile;
            int oy = py % Tile;
            bool open = scene[tileX, tileY + 1] != Ground.Wall;
            const int crest = 9;
            if (open && oy >= crest)
            {
                if (oy == crest)
                    return Bricks[0];
                int row = (oy - crest - 1) / 5;
                int shift = row % 2 * 5;
                bool joint = (oy - crest - 1) % 5 == 4 || (px + shift) % 10 == 9;
                if (joint || oy == Tile - 1)
                    return Bricks[0];
                double value = 0.38 + PixelCanvas.Rand((px + shift) / 10, tileY * 3 + row, scene.Seed + 60) * 0.3 + (PixelCanvas.Rand(px, py, scene.Seed + 61) - 0.5) * 0.18 + ((oy - crest - 1) % 5 == 0 ? 0.15 : 0);
                return PixelCanvas.Shade(Bricks, value);
            }
            int end = open ? crest : Tile;
            bool edge = ox == 0 && scene[tileX - 1, tileY] != Ground.Wall || ox == Tile - 1 && scene[tileX + 1, tileY] != Ground.Wall
                || oy == 0 && scene[tileX, tileY - 1] != Ground.Wall;
            if (edge)
                return 0x121117;
            bool trim = ox <= 2 && scene[tileX - 1, tileY] != Ground.Wall || ox >= Tile - 3 && scene[tileX + 1, tileY] != Ground.Wall
                || oy <= 2 && scene[tileX, tileY - 1] != Ground.Wall || open && oy >= end - 2;
            if (trim)
                return PixelCanvas.Shade(Bricks, 0.72 + (PixelCanvas.Rand(px / 3, py / 3, scene.Seed + 62) - 0.5) * 0.3);
            return PixelCanvas.Shade([0x1b1a23, 0x23222c, 0x2b2a35], PixelCanvas.Noise(px / 6.0, py / 6.0, scene.Seed + 63));
        }

        // Pomost w kierunku wschód-zachód, z belkami po bokach
        private static int BridgeColor(TileScene scene, int px, int py, int tileX, int tileY)
        {
            int oy = py % Tile;
            bool first = scene[tileX, tileY - 1] != Ground.Bridge;
            bool last = scene[tileX, tileY + 1] != Ground.Bridge;
            if (first && oy < 6 || last && oy >= Tile - 6)
            {
                int rail = first ? oy : Tile - 1 - oy;
                bool post = px % Tile < 7;
                if (rail == 0 && !post || rail == 5 || px % Tile == 7 || px % Tile == 0)
                    return Planks[0];
                return post ? rail < 3 ? 0xa8683c : 0x8a5230 : rail < 3 ? 0x96603a : 0x744a31;
            }
            int plank = px / 6;
            if (px % 6 == 5)
                return Planks[0];
            double value = 0.5 + PixelCanvas.Rand(plank, tileY / 8, scene.Seed + 64) * 0.3 + (PixelCanvas.Noise(px * 1.0, py / 9.0, scene.Seed + 65) - 0.5) * 0.35;
            return PixelCanvas.Shade(Planks, value + (px % 6 == 0 ? 0.12 : 0));
        }
    }
}
