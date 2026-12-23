using System;

namespace Tracefinder.Art
{
    public enum BodyPlan { Quadruped, Biped, Serpent, Arachnid, Insect, Flyer, Ooze, Fire, Air, Water, Earth, Fish, Worm, Tentacles, Orb, Tree, Flytrap, Hand, Object, Crab, Mound }

    public enum BeastHead { Wolf, Horse, Bear, Cat, Boar, Rodent, Dragon, Croc, Rhino, Elephant, Raptor, Beak, Ram, Turtle, Human, Skull, Ape }

    // Opis stwora innego niż dwunożna figurka
    public sealed record Creature : Look
    {
        public BodyPlan Plan { get; init; }
        public BeastHead Head { get; init; }
        public int Body { get; init; } = 0x6c6258;
        public int Belly { get; init; } = 0x9a8c78;
        public int Accent { get; init; } = 0x3a3230;
        public int Eyes { get; init; } = 0xf0c040;
        // Proporcje: długość i grubość tułowia, długość nóg i szyi
        public double Long { get; init; } = 1;
        public double Thick { get; init; } = 1;
        public double Legs { get; init; } = 1;
        public double Neck { get; init; }
        public int Heads { get; init; } = 1;
        // Skrzydła: 0 brak, 1 pierzaste, 2 błoniaste, 3 owadzie
        public int Wings { get; init; }
        // Ogon: 0 brak, 1 cienki, 2 puszysty, 3 gruby gadzi, 4 maczuga, 5 żądło
        public int Tail { get; init; } = 1;
        public bool Horns { get; init; }
        public bool Mane { get; init; }
        public bool Spikes { get; init; }
        public bool Shell { get; init; }
        public bool Flaming { get; init; }
        // Wzór: 0 brak, 1 pasy, 2 cętki
        public int Pattern { get; init; }
    }

    // Stwory rysowane z boku; w lewo to odbicie. Klatek jest tyle samo co u figurek.
    public sealed class CreaturePainter : RigPainter
    {
        private readonly Creature _c;
        private readonly Motion _motion;
        private readonly int _frame;
        private readonly double _phase;
        private readonly int[] _body;
        private readonly int[] _belly;
        private readonly int[] _accent;
        private readonly int _line;
        private double _lunge, _bob, _jaw, _step, _flap, _rear;

        private CreaturePainter(Creature creature, Motion motion, int frame) : base(creature.Scale, 72, 14)
        {
            _c = creature;
            _motion = motion;
            _frame = frame;
            _phase = frame / (double)FigurePainter.Frames(motion) * Math.PI * 2;
            _body = PixelCanvas.Ramp(creature.Body);
            _belly = PixelCanvas.Ramp(creature.Belly);
            _accent = PixelCanvas.Ramp(creature.Accent);
            _line = PixelCanvas.Darker(creature.Body, 0.72);
        }

        public static SpriteFrame Paint(Creature creature, Facing facing, Motion motion, int frame)
        {
            CreaturePainter painter = new(creature, motion, frame);
            painter.Pose();
            painter.Draw();
            PixelCanvas canvas = painter._canvas;
            if (motion == Motion.Death)
                canvas = Collapse(canvas, painter._footY, Math.Min(1, frame / 4.0));
            if (creature.Ghostly)
            {
                for (int i = 3; i < canvas.Data.Length; i += 4)
                    canvas.Data[i] = (byte)(canvas.Data[i] * 0.65);
            }
            return facing is Facing.Left or Facing.Up
                ? new SpriteFrame(canvas.Flipped(), canvas.Width - 1 - (int)painter._footX, (int)painter._footY)
                : new SpriteFrame(canvas, (int)painter._footX, (int)painter._footY);
        }

        // Stwór pada: rysunek się spłaszcza i przewraca na grzbiet
        private static PixelCanvas Collapse(PixelCanvas source, double footY, double amount)
        {
            PixelCanvas result = new(source.Width, source.Height);
            double squash = 1 - amount * 0.38;
            bool turned = amount > 0.6;
            int top = 0;
            while (top < source.Height - 1 && Empty(source, top))
                top++;
            for (int y = 0; y < source.Height; y++)
            {
                double up = (footY - y) / squash;
                int from = (int)Math.Round(turned ? top + up : footY - up);
                for (int x = 0; x < source.Width; x++)
                {
                    int alpha = from <= footY + 3 && from >= 0 ? source.Alpha(x, from) : 0;
                    if (alpha > 0)
                        result.Set(x, y, source.Get(x, from), alpha);
                }
            }
            return result;
        }

        private static bool Empty(PixelCanvas canvas, int y)
        {
            for (int x = 0; x < canvas.Width; x++)
            {
                if (canvas.Alpha(x, y) > 0)
                    return false;
            }
            return true;
        }

        private void Pose()
        {
            _flap = Math.Sin(_phase);
            switch (_motion)
            {
                case Motion.Idle:
                    _bob = Math.Sin(_phase) * 0.6;
                    break;
                case Motion.Walk:
                    _step = 1;
                    _bob = Math.Abs(Math.Sin(_phase)) * 1.2;
                    break;
                case Motion.Attack:
                    _lunge = new[] { -1.5, -3.5, 4, 7, 4, 1 }[_frame];
                    _jaw = new[] { 0.3, 0.8, 1, 0.4, 0, 0 }[_frame];
                    _rear = new[] { 0.3, 0.7, 0.3, 0, 0, 0 }[_frame];
                    break;
                case Motion.Shoot:
                case Motion.Cast:
                    _rear = Math.Min(_frame, 3) * 0.2;
                    _jaw = _frame >= 2 ? 1 : 0.3;
                    _lunge = _frame >= 3 ? 1.5 : -1;
                    break;
                case Motion.Hurt:
                    _lunge = _frame == 0 ? -3 : -1.5;
                    _jaw = 0.5;
                    break;
            }
        }

        private void Draw()
        {
            switch (_c.Plan)
            {
                case BodyPlan.Quadruped: Quadruped(); break;
                case BodyPlan.Biped: Biped(); break;
                case BodyPlan.Serpent: Serpent(); break;
                case BodyPlan.Arachnid: Arachnid(); break;
                case BodyPlan.Insect: Insect(); break;
                case BodyPlan.Flyer: Flyer(); break;
                case BodyPlan.Ooze: Ooze(); break;
                case BodyPlan.Fire: Fire(); break;
                case BodyPlan.Air: Air(); break;
                case BodyPlan.Water: WaterBody(); break;
                case BodyPlan.Earth: Earth(); break;
                case BodyPlan.Fish: Fish(); break;
                case BodyPlan.Worm: Worm(); break;
                case BodyPlan.Tentacles: Tentacles(); break;
                case BodyPlan.Orb: Orb(); break;
                case BodyPlan.Tree: Tree(); break;
                case BodyPlan.Flytrap: Flytrap(); break;
                case BodyPlan.Hand: HandBody(); break;
                case BodyPlan.Crab: Crab(); break;
                case BodyPlan.Mound: Mound(); break;
                default: ObjectBody(); break;
            }
        }

        private double Swing(double offset) => _step * Math.Sin(_phase + offset);
        private double Lift(double offset) => _step * Math.Max(0, Math.Cos(_phase + offset));

        private void Eye(double x, double y, double size = 1.5)
        {
            Pixel(_canvas, x, y, size, size, 0x14101a);
            Pixel(_canvas, x + size * 0.35, y, size * 0.55, size * 0.6, _c.Eyes);
        }

        private int Patterned(int px, int py, int color)
        {
            double u = (px - _footX) / _s;
            double v = (py - _footY) / _s;
            if (_c.Pattern == 1 && Math.Sin(u * 1.5 + v * 0.35) > 0.62)
                return _accent[1];
            if (_c.Pattern == 2 && PixelCanvas.Noise(u / 1.7, v / 1.7, 9) > 0.68)
                return _accent[1];
            return color;
        }

        private void Torso(double x, double y, double rx, double ry)
        {
            Part(_line, c =>
            {
                Blob(c, x, y, rx, ry, _body);
                for (int py = (int)Y(y - ry); py <= Y(y + ry); py++)
                {
                    for (int px = (int)X(x - rx); px <= X(x + rx); px++)
                    {
                        if (c.Alpha(px, py) == 0)
                            continue;
                        double down = (py - Y(y)) / (ry * _s);
                        if (down > 0.55)
                            c.Set(px, py, _belly[down > 0.8 ? 1 : 2]);
                        else
                            c.Set(px, py, Patterned(px, py, c.Get(px, py)));
                    }
                }
            });
        }

        // ---------- czworonogi i smoki ----------

        private void Quadruped()
        {
            double length = 9 * _c.Long;
            double thick = 4.6 * _c.Thick;
            double legs = 7 * _c.Legs;
            double y = -legs - thick * 0.75 - _bob;
            double back = -length * 0.62 + _lunge * 0.4;
            double front = length * 0.62 + _lunge * 0.7;
            double legThick = 2.1 + (_c.Thick - 1) * 1.6;

            Tail(-length * 0.92 + _lunge * 0.4, y - thick * 0.2);
            if (_c.Wings > 0)
                Wing(length * 0.15 + _lunge * 0.6, y - thick * 0.6, true);
            Leg(back + 1.6, y + thick * 0.4, legThick, Math.PI, true);
            Leg(front + 1.4, y + thick * 0.4, legThick, 0, true);
            Torso(_lunge * 0.55, y, length, thick);
            if (_c.Thick > 1.1 || _c.Head is BeastHead.Bear or BeastHead.Ram)
                Part(_line, c => Blob(c, front - 1, y - thick * 0.22 - _rear, thick * 1.05, thick * 1.05, _body, 0.04));
            if (_c.Shell)
                Part(_line, c =>
                {
                    Blob(c, _lunge * 0.55, y - thick * 0.5, length * 0.95, thick * 1.2, _accent, 0.1);
                    for (int i = -2; i <= 2; i++)
                        Pixel(c, i * length * 0.32 + _lunge * 0.55, y - thick * 1.3 + Math.Abs(i) * thick * 0.2, 0.8, thick * 1.1, _accent[1]);
                });
            if (_c.Spikes)
            {
                for (int i = 0; i < 6; i++)
                {
                    double sx = -length * 0.8 + i * length * 0.3 + _lunge * 0.55;
                    double tall = 3 + 2.2 * Math.Sin((i + 0.5) / 6 * Math.PI);
                    double at = y - thick * Math.Sqrt(Math.Max(0.1, 1 - Math.Pow(sx / length, 2)));
                    Part(_line, c => Shape(c, _accent, 0.6, (sx - 1.5, at + 1), (sx - 0.4, at - tall), (sx + 1.5, at + 1)));
                }
            }
            Leg(back - 0.6, y + thick * 0.4, legThick, 0, false);
            Leg(front - 0.8, y + thick * 0.4, legThick, Math.PI, false);
            if (_c.Flaming)
                Flames(back, front, y - thick);

            // Szyje i głowy; hydra ma ich kilka
            for (int i = 0; i < _c.Heads; i++)
            {
                double fan = _c.Heads == 1 ? 0 : (i - (_c.Heads - 1) / 2.0);
                double neckX = front + 2.4 + _c.Neck * 3.2 + _lunge * 0.5 + fan * 4.6;
                double neckY = y - thick * 0.45 - _c.Neck * 6 - _rear * 4 + Math.Abs(fan) * 1.5 - (i % 2) * 3 + Math.Sin(_phase + i) * (_c.Heads > 1 ? 0.8 : 0);
                double wide = Math.Max(2.4, thick * 0.85 - _c.Neck * 0.7);
                Part(_line, c =>
                {
                    Limb(c, front - 0.6, y - thick * 0.25, neckX - 0.4, neckY + 0.4, wide, _body[2]);
                    Limb(c, front - 0.8, y - thick * 0.25 - wide * 0.3, neckX - 0.8, neckY, wide * 0.4, _body[3]);
                });
                if (_c.Mane)
                    Part(_line, c =>
                    {
                        for (int k = 0; k < 5; k++)
                        {
                            double t = k / 4.0;
                            Blob(c, front - 1.6 + (neckX - front) * t - 1, y - thick * 0.7 + (neckY - y + thick * 0.2) * t, 2.3, 2.5, _accent, k % 2 * 0.1);
                        }
                    });
                Head(neckX, neckY);
            }
            if (_c.Wings > 0)
                Wing(length * 0.1 + _lunge * 0.6, y - thick * 0.55, false);
        }

        private void Leg(double x, double top, double thick, double offset, bool far)
        {
            double swing = Swing(offset) * 3.2 * Math.Min(1.4, _c.Legs);
            double lift = Lift(offset) * 1.8;
            int color = far ? _body[1] : _body[2];
            bool hoof = _c.Head is BeastHead.Horse or BeastHead.Ram or BeastHead.Boar or BeastHead.Rhino or BeastHead.Elephant;
            Part(_line, c =>
            {
                Limb(c, x, top - 1, x + swing * 0.4 - 0.5, (top - lift) * 0.5, thick * 1.25, color);
                Limb(c, x + swing * 0.4 - 0.5, (top - lift) * 0.5, x + swing, -1.4 - lift, thick * 0.9, color);
                Pixel(c, x + swing - thick * 0.6, -1.5 - lift, thick * 1.2 + (hoof ? 0 : 1.2), 1.5, hoof ? _accent[1] : far ? _body[0] : _body[1]);
            });
        }

        private void Tail(double x, double y)
        {
            double wag = Math.Sin(_phase + 1) * 1.6;
            switch (_c.Tail)
            {
                case 1:
                    Part(_line, c =>
                    {
                        Limb(c, x, y, x - 4, y + 2 + wag * 0.4, 1.4, _body[1]);
                        Limb(c, x - 4, y + 2 + wag * 0.4, x - 6.5, y + 0.5 + wag, 1.1, _accent[2]);
                    });
                    break;
                case 2:
                    Part(_line, c =>
                    {
                        Limb(c, x + 1, y, x - 3, y + 1 + wag * 0.4, 2.4, _c.Mane ? _accent[2] : _body[2]);
                        Limb(c, x - 3, y + 1 + wag * 0.4, x - 5.5, y + 5 + wag, 2.8, _c.Mane ? _accent[1] : _body[1]);
                    });
                    break;
                case 3:
                case 4:
                case 5:
                    Part(_line, c =>
                    {
                        double px = x + 2;
                        double py = y;
                        for (int i = 1; i <= 6; i++)
                        {
                            double nx = x + 2 - i * 2.6 * Math.Max(1, _c.Long * 0.85);
                            double ny = y + Math.Sin(i * 0.7 + _phase * 0.5) * 1.2 + i * (_c.Tail == 5 ? -1.6 : 0.75);
                            Limb(c, px, py, nx, ny, Math.Max(1, (4.6 - i * 0.62) * Math.Max(0.8, _c.Thick)), _body[i % 2 + 1]);
                            px = nx;
                            py = ny;
                        }
                        if (_c.Tail == 4)
                            Blob(c, px, py, 3, 2.6, _accent);
                        if (_c.Tail == 5)
                            Shape(c, _accent, 0.6, (px - 1.8, py), (px + 3.6, py - 3.4), (px + 1.4, py + 1.8));
                    });
                    break;
            }
        }

        private void Wing(double x, double y, bool far)
        {
            double up = 8 + _flap * 5 + _rear * 4;
            int[] ramp = far ? [_accent[0], _accent[0], _accent[1], _accent[1], _accent[2]] : _accent;
            double shift = far ? 3 : 0;
            if (_c.Wings == 3)
            {
                Part(0x4a5a68, c =>
                {
                    c.Polygon(far ? 0x8aa0b0 : 0xc0d4dc, (X(x), Y(y)), (X(x - 6 + shift), Y(y - up - 3)), (X(x - 11 + shift), Y(y - up + 2)), (X(x - 3), Y(y + 1)));
                });
                return;
            }
            Part(_line, c =>
            {
                Shape(c, ramp, 0.5,
                    (x + 1 + shift, y + 1), (x + 2 + shift, y - up * 0.7), (x - 3 + shift, y - up - 4), (x - 13 + shift, y - up * 0.75), (x - 14 + shift, y - up * 0.2 + 1),
                    (x - 10 + shift, y - up * 0.3), (x - 8.6 + shift, y + 1.6), (x - 5.4 + shift, y - up * 0.16), (x - 3 + shift, y + 2.6));
                if (_c.Wings == 2)
                {
                    Limb(c, x + 1 + shift, y, x - 3 + shift, y - up - 3.4, 1.3, _body[far ? 1 : 2]);
                    Limb(c, x - 3 + shift, y - up - 3.4, x - 8.6 + shift, y + 1, 0.8, _body[1]);
                    Limb(c, x - 3 + shift, y - up - 3.4, x - 13.4 + shift, y - up * 0.3, 0.8, _body[1]);
                }
                else
                {
                    for (int i = 0; i < 4; i++)
                        Limb(c, x - 2 - i * 2.6 + shift, y - up * 0.9 + i * 0.6, x - 4 - i * 2.7 + shift, y - 1 - i * up * 0.12, 0.7, ramp[1]);
                }
            });
        }

        private void Flames(double from, double to, double y)
        {
            for (int i = 0; i < 7; i++)
            {
                double x = from + (to - from) * i / 6.0;
                double tall = 3 + PixelCanvas.Rand(i, _frame, 4) * 4;
                Part(0x7a1f16, c =>
                {
                    Shape(c, [0xd8451e, 0xf5902c], 0.5, (x - 1.8, y + 2), (x - 0.8, y - tall), (x + 1.8, y + 2));
                    Pixel(c, x - 0.5, y - 0.6, 1, 2, 0xffe184);
                });
            }
        }

        // ---------- głowy ----------

        private void Head(double x, double y)
        {
            double open = _jaw * 2.4;
            int teeth = 0xf2ead6;
            void Ear(double ex, double ey, double half, double tall, double lean, int color) =>
                Part(_line, c => c.Polygon(color, (X(x + ex - half), Y(y + ey)), (X(x + ex + lean), Y(y + ey - tall)), (X(x + ex + half), Y(y + ey))));
            void Jaw(double length, double height, double fx)
            {
                Part(_line, c => Shape(c, _belly, 0.4, (x + fx - 1, y + 1.4), (x + fx + length, y + 1.6 + open), (x + fx + length - 0.6, y + 1.6 + height + open), (x + fx - 1, y + 1.4 + height)));
                if (open > 0.8)
                {
                    Pixel(_canvas, x + fx + length * 0.3, y + 1.4 + open * 0.3, length * 0.5, open * 0.7, 0x7a2028);
                    Pixel(_canvas, x + fx + length - 1.4, y + 0.6 + open, 0.8, 1.2, teeth);
                }
            }
            switch (_c.Head)
            {
                case BeastHead.Wolf:
                case BeastHead.Rodent:
                case BeastHead.Bear:
                case BeastHead.Cat:
                {
                    double size = _c.Head == BeastHead.Bear ? 4.2 : _c.Head == BeastHead.Rodent ? 3.2 : 3.7;
                    double muzzle = _c.Head == BeastHead.Cat ? 2.6 : _c.Head == BeastHead.Bear ? 3.4 : 4.6;
                    if (_c.Mane && _c.Head == BeastHead.Cat)
                        Part(_line, c => Blob(c, x - 0.8, y + 0.4, 6, 6.2, _accent, 0.06));
                    bool round = _c.Head is BeastHead.Bear or BeastHead.Rodent;
                    if (round)
                        Part(_line, c => Blob(c, x - 1.8, y - size + 0.2, 1.9, 1.9, _body, -0.1));
                    else
                        Ear(-2, -1.8, 1.5, 4.4, -0.8, _body[1]);
                    Jaw(muzzle, 1.6, size * 0.6);
                    Part(_line, c =>
                    {
                        Blob(c, x, y, size, size * 0.92, _body, 0.05);
                        Blob(c, x + size * 0.7 + muzzle * 0.35, y + 0.7, muzzle * 0.72, 1.7, _body, 0.12);
                    });
                    Part(_line, c => Pixel(c, x + size * 0.7 + muzzle * 0.9, y - 0.4, 1.3, 1.2, 0x1c161c));
                    if (round)
                        Part(_line, c => Blob(c, x + 0.4, y - size + 0.4, 1.9, 1.9, _body, 0.1));
                    else
                        Ear(0.4, -2.2, 1.5, 4.4, -0.4, _body[3]);
                    Eye(x + size * 0.3, y - 0.8);
                    break;
                }
                case BeastHead.Horse:
                case BeastHead.Ram:
                    Ear(-1.6, -2, 1, 3.4, -0.4, _body[1]);
                    Part(_line, c =>
                    {
                        Shape(c, _body, 0.55, (x - 2.6, y - 2.8), (x + 1.4, y - 3), (x + 7.4, y + 2), (x + 7.4, y + 4.4), (x + 4.6, y + 4.6 + open * 0.4), (x + 0.4, y + 3), (x - 2.6, y + 3.4));
                        Pixel(c, x + 5.8, y + 2, 1.4, 2.2, _belly[2]);
                    });
                    Pixel(_canvas, x + 6.2, y + 2.4, 0.9, 0.9, 0x1c161c);
                    if (_c.Head == BeastHead.Ram)
                        Part(_line, c =>
                        {
                            Limb(c, x - 0.6, y - 2.6, x - 4, y - 7, 1.7, 0xc8b898);
                            Limb(c, x - 4, y - 7, x - 1.6, y - 11, 1.3, 0xe0d4b8);
                            Limb(c, x - 3.8, y - 7, x - 7, y - 9, 1.2, 0xe0d4b8);
                        });
                    else if (_c.Horns)
                        Part(_line, c => Shape(c, [0xd8c890, 0xf8f0d0], 0.6, (x + 0.6, y - 2.2), (x + 6.6, y - 10), (x + 2.4, y - 1.4)));
                    Eye(x + 1, y - 1.2);
                    break;
                case BeastHead.Boar:
                case BeastHead.Rhino:
                    Ear(-1.6, -2.2, 1.4, 3, -0.8, _body[1]);
                    Part(_line, c =>
                    {
                        Blob(c, x, y, 4.4, 4, _body, 0.03);
                        Blob(c, x + 4, y + 1.4, 3.4, 2.6, _body, 0.08);
                    });
                    if (_c.Head == BeastHead.Boar)
                    {
                        Part(_line, c => Pixel(c, x + 6.2, y - 0.2, 1.6, 2.8, 0xc08a80));
                        Part(_line, c => Limb(c, x + 4.4, y + 2.6, x + 6, y - 0.8, 1, teeth));
                    }
                    else
                    {
                        Part(_line, c => Shape(c, [0xa89c88, 0xd8ccb4], 0.5, (x + 4.6, y - 0.4), (x + 8.4, y - 6.4), (x + 7.4, y + 0.6)));
                        Part(_line, c => Shape(c, [0xa89c88, 0xd8ccb4], 0.5, (x + 2, y - 1.8), (x + 3.6, y - 4.8), (x + 4.2, y - 1)));
                    }
                    Eye(x + 1.4, y - 1);
                    break;
                case BeastHead.Elephant:
                {
                    double curl = Math.Sin(_phase) * 1.2 + _rear * 5;
                    Part(_line, c =>
                    {
                        Limb(c, x + 3.4, y, x + 6.4, y + 5 - curl * 0.4, 3, _body[2]);
                        Limb(c, x + 6.4, y + 5 - curl * 0.4, x + 7 + curl, y + 11 - curl * 1.6, 2.1, _body[1]);
                    });
                    Part(_line, c => Blob(c, x + 0.6, y - 0.4, 5, 5, _body, 0.05));
                    Part(_line, c =>
                    {
                        Limb(c, x + 3.4, y + 3, x + 8.6, y + 5, 1.5, teeth);
                        Limb(c, x + 8.6, y + 5, x + 11.4, y + 2.6, 1.1, teeth);
                    });
                    Part(_line, c => Blob(c, x - 2.6, y + 0.4, 3.6, 4.4, _body, -0.08));
                    Eye(x + 2.2, y - 1.4);
                    break;
                }
                case BeastHead.Dragon:
                case BeastHead.Croc:
                case BeastHead.Raptor:
                {
                    double snout = _c.Head == BeastHead.Croc ? 8 : _c.Head == BeastHead.Raptor ? 6 : 6.4;
                    if (_c.Horns)
                        Part(_line, c =>
                        {
                            Limb(c, x - 1, y - 2, x - 5.4, y - 4.6, 1.8, 0xc8b898);
                            Limb(c, x - 5.4, y - 4.6, x - 8.4, y - 4.2, 1.1, 0xe8dcc0);
                        });
                    Jaw(snout, 1.7, 1.4);
                    Part(_line, c =>
                    {
                        Blob(c, x, y, 3.7, 3.3, _body, 0.05);
                        Shape(c, _body, 0.62, (x - 0.5, y - 2.6), (x + 2.4, y - 2.4), (x + snout + 1.4, y - 0.6 - (_c.Head == BeastHead.Dragon ? 0.6 : 0)), (x + snout + 1.8, y + 1.5), (x, y + 2));
                    });
                    Pixel(_canvas, x + snout + 0.4, y - 0.2, 0.8, 0.8, _body[0]);
                    for (int i = 0; i < 3; i++)
                        Pixel(_canvas, x + 2.6 + i * snout * 0.28, y + 1.5, 0.7, 1.1, teeth);
                    Eye(x + 0.6, y - 1.5, 1.7);
                    break;
                }
                case BeastHead.Turtle:
                    Jaw(3, 1.3, 1.6);
                    Part(_line, c => Shape(c, _body, 0.6, (x - 3, y - 2.6), (x + 2.6, y - 3), (x + 5.4, y + 1), (x + 4.4, y + 2.2), (x - 3, y + 2.8)));
                    Eye(x + 1, y - 1.2);
                    break;
                case BeastHead.Beak:
                    Part(_line, c => Blob(c, x, y, 3.7, 3.6, _c.Mane ? _accent : _belly, 0.1));
                    Part(0x4a3014, c => Shape(c, [0xb07a24, 0xe8b448], 0.6, (x + 2.4, y - 1.6), (x + 6.2, y), (x + 6.6, y + 2.8), (x + 4.4, y + 1.4 + open), (x + 2.4, y + 1.8 + open)));
                    Eye(x + 0.8, y - 1.2);
                    break;
                case BeastHead.Skull:
                    Jaw(4.6, 1.2, 1.4);
                    Part(_line, c => Shape(c, _body, 0.65, (x - 2.8, y - 2.8), (x + 1.4, y - 3), (x + 6.6, y + 0.4), (x + 6.4, y + 1.8), (x - 2.4, y + 2.4)));
                    Pixel(_canvas, x + 0.4, y - 1.4, 1.9, 1.8, 0x14101a);
                    Pixel(_canvas, x + 0.9, y - 1, 0.9, 0.9, _c.Eyes);
                    break;
                case BeastHead.Ape:
                    Part(_line, c =>
                    {
                        Blob(c, x, y, 4.4, 4.4, _body, 0.03);
                        Blob(c, x + 1.8, y + 0.8, 2.8, 2.9, _belly, 0.05);
                    });
                    Pixel(_canvas, x + 1, y + 2.4, 3, 0.7 + open * 0.6, 0x2a1a1c);
                    Eye(x + 1.8, y - 0.6);
                    break;
                default:
                    // Ludzka twarz z grzywą: sfinksy, lamie, mantykory
                    Part(_line, c => Blob(c, x - 0.8, y, 5.4, 5.6, _accent, 0));
                    Part(_line, c => Blob(c, x + 1, y, 3.6, 4, PixelCanvas.Ramp(0xd8a078), 0.08));
                    Pixel(_canvas, x + 2.2, y - 0.6, 1.2, 1.7, 0x1e1620);
                    Pixel(_canvas, x + 2, y + 2, 2, 0.6, 0x8a4038);
                    break;
            }
        }

        // ---------- dwunożne gady i małpy ----------

        private void Biped()
        {
            double legs = 9 * _c.Legs;
            double hip = -legs - _bob;
            double thick = 4.8 * _c.Thick;
            Tail(-3 + _lunge * 0.4, hip - 0.6);
            BipedLeg(1.6, hip, Math.PI, true);
            Part(_line, c =>
            {
                Blob(c, _lunge * 0.5, hip - 1.4, 6.8 * _c.Long, thick, _body, 0.02);
                Limb(c, 3 + _lunge * 0.6, hip - 2.6, 7 + _lunge, hip - 8 - _c.Neck * 4, thick * 0.95, _body[2]);
            });
            Part(_line, c => Limb(c, 5.6 + _lunge, hip - 2.6, 8.4 + _lunge * 1.3, hip + 0.6 - _rear * 4, 1.5, _body[1]));
            BipedLeg(-1, hip, 0, false);
            if (_c.Wings > 0)
                Wing(0, hip - thick, false);
            Head(8 + _lunge * 1.1, hip - 10 - _c.Neck * 4);
        }

        private void BipedLeg(double x, double hip, double offset, bool far)
        {
            double swing = Swing(offset) * 4.4;
            double lift = Lift(offset) * 2.4;
            int color = far ? _body[1] : _body[2];
            Part(_line, c =>
            {
                Limb(c, x, hip, x + 2 + swing * 0.5, hip * 0.5, 4 * _c.Thick, color);
                Limb(c, x + 2 + swing * 0.5, hip * 0.5, x - 1 + swing, hip * 0.24 - lift, 2.2, color);
                Limb(c, x - 1 + swing, hip * 0.24 - lift, x + swing + 0.6, -1 - lift, 1.9, color);
                Pixel(c, x + swing - 1, -1.6 - lift, 4.4, 1.6, far ? _body[0] : _body[1]);
            });
        }

        // ---------- węże i robaki ----------

        private void Serpent()
        {
            double thick = 3.8 * _c.Thick;
            double rise = 9 + _rear * 5 + _bob;
            // Zwoje na ziemi, potem uniesiona szyja
            for (int i = 0; i < 3; i++)
            {
                double cx = -7 + i * 4.4 + Math.Sin(_phase + i) * (0.5 + _step);
                Part(_line, c =>
                {
                    Blob(c, cx, -2.6 - i % 2 * 0.6, 6, thick * 0.8, _body, -0.04 * i);
                    for (int px = (int)X(cx - 6); px < X(cx + 6); px++)
                    {
                        for (int py = (int)Y(-6); py < Y(1); py++)
                        {
                            if (c.Alpha(px, py) > 0)
                                c.Set(px, py, Patterned(px, py, c.Get(px, py)));
                        }
                    }
                });
            }
            Part(_line, c => Limb(c, -12, -1.6, -17, -2.4 + Math.Sin(_phase) * 1.4, 1.7, _body[1]));
            double hx = 6 + _lunge * 1.6;
            Part(_line, c =>
            {
                Limb(c, 2, -3.4, 3.4 + _lunge * 0.5, -rise * 0.62, thick, _body[2]);
                Limb(c, 3.4 + _lunge * 0.5, -rise * 0.62, hx, -rise - 1, thick * 0.86, _body[2]);
                Limb(c, 3.4 + thick * 0.35, -4, 4.4 + _lunge * 0.5 + thick * 0.2, -rise * 0.62, thick * 0.4, _belly[3]);
            });
            if (_c.Spikes)
                Part(_line, c => Shape(c, _accent, 0.5, (hx - 3.6, -rise + 3), (hx - 2.4, -rise - 7), (hx + 2, -rise - 2), (hx + 1.6, -rise + 4)));
            if (_c.Wings > 0)
                Wing(2, -rise * 0.6, false);
            if (_c.Head != BeastHead.Wolf)
            {
                Head(hx + 1, -rise - 2);
                return;
            }
            Part(_line, c =>
            {
                Blob(c, hx + 1.8, -rise - 1.6, 4.4, 2.8, _body, 0.1);
                if (_jaw > 0.4)
                    Shape(c, _belly, 0.5, (hx + 1, -rise + 0.4), (hx + 6.4, -rise + 1 + _jaw * 2), (hx + 5.6, -rise + 2.6 + _jaw * 2), (hx, -rise + 1.6));
            });
            Eye(hx + 2.6, -rise - 2.8);
            if (_jaw > 0.4 || _frame % 4 == 1)
                Pixel(_canvas, hx + 6, -rise - 0.6, 3, 0.7, 0xc83040);
        }

        private void Worm()
        {
            double rise = 15 + _rear * 7 + _bob;
            for (int i = 0; i <= 8; i++)
            {
                double t = i / 8.0;
                double x = -9 + t * 12 + Math.Sin(_phase + i * 0.7) * 0.8 + _lunge * t;
                double y = -3 - Math.Pow(t, 1.4) * rise;
                Part(_line, c => Blob(c, x, y, 6 - t * 0.6, 4.6, i % 2 == 0 ? _body : _belly, 0));
            }
            double hx = 4.5 + _lunge;
            double hy = -4 - rise;
            Part(_line, c =>
            {
                Blob(c, hx, hy, 6.2, 5.8, _body, 0.05);
                Blob(c, hx + 1.6, hy, 4.2, 4.2, [0x3a1418, 0x5a1c22]);
                for (int i = 0; i < 8; i++)
                {
                    double a = i / 8.0 * Math.PI * 2;
                    double r = 4 - _jaw * 0.6;
                    Limb(c, hx + 1.6 + Math.Cos(a) * r, hy + Math.Sin(a) * r, hx + 1.6 + Math.Cos(a) * (r - 1.8), hy + Math.Sin(a) * (r - 1.8), 0.9, 0xf2ead6);
                }
            });
            if (_c.Flaming)
                Flames(-6, 4, -8);
        }

        // ---------- stawonogi ----------

        private void Arachnid()
        {
            for (int i = 0; i < 4; i++)
                SpiderLeg(i, true);
            Part(_line, c =>
            {
                Blob(c, -6 + _lunge * 0.6, -8 - _bob, 6.4 * _c.Thick, 5.4 * _c.Thick, _body, 0.02);
                if (_c.Pattern > 0)
                    Shape(c, _accent, 0.7, (-7, -12), (-4.6, -9), (-7, -5.6), (-9.4, -9));
            });
            Part(_line, c => Blob(c, 2 + _lunge * 0.8, -6.6 - _bob - _rear, 4.4, 3.6, _body, 0.08));
            for (int i = 0; i < 4; i++)
                SpiderLeg(i, false);
            for (int i = 0; i < 3; i++)
                Pixel(_canvas, 3.4 + i * 1.3 + _lunge * 0.8, -8.2 - _bob - _rear + i % 2, 1, 1, _c.Eyes);
            double fang = _jaw * 1.6;
            Part(_line, c =>
            {
                Limb(c, 5 + _lunge * 0.8, -5 - _rear, 7 + _lunge * 0.8 + fang, -2.6 - _rear, 1.4, _accent[2]);
                Limb(c, 4 + _lunge * 0.8, -4.6 - _rear, 5 + _lunge * 0.8 + fang, -2 - _rear, 1.4, _accent[1]);
            });
        }

        private void SpiderLeg(int i, bool far)
        {
            double offset = i * Math.PI / 2 + (far ? Math.PI : 0);
            double root = -2 + i * 1.8 + _lunge * 0.7;
            double reach = -13 + i * 8.6 + (far ? 1.6 : 0) + Swing(offset) * 2.2;
            double lift = Lift(offset) * 2;
            double knee = root + (reach - root) * 0.55;
            int color = far ? _body[0] : _body[1];
            Part(far ? Ink : _line, c =>
            {
                Limb(c, root, -6.6 - _bob, knee, -13 - _bob * 0.4 - (i is 1 or 2 ? 0 : 1) - (i == 3 ? _rear * 4 : 0), 1.5, color);
                Limb(c, knee, -13 - _bob * 0.4 - (i is 1 or 2 ? 0 : 1) - (i == 3 ? _rear * 4 : 0), reach, -0.6 - lift - (i == 3 ? _rear * 6 : 0), 1.2, far ? _body[1] : _body[2]);
            });
        }

        private void Insect()
        {
            for (int i = 0; i < 3; i++)
                BugLeg(i, true);
            double y = -6 - _bob;
            if (_c.Tail == 5)
            {
                Part(_line, c =>
                {
                    double px = -7;
                    double py = y;
                    for (int i = 1; i <= 6; i++)
                    {
                        double a = Math.PI + i * 0.52 - (_jaw > 0.7 ? 0.24 * i / 3 : 0);
                        double nx = px + Math.Cos(a) * 3.6;
                        double ny = py + Math.Sin(a) * 3.6;
                        Limb(c, px, py, nx, ny, 2.6 - i * 0.12, _body[i % 2 + 1]);
                        px = nx;
                        py = ny;
                    }
                    Shape(c, _accent, 0.6, (px - 1.2, py - 1.4), (px + 4, py + 2.2), (px - 0.6, py + 1.8));
                });
            }
            if (_c.Wings > 0)
                Wing(1, y - 2, true);
            int segments = Math.Max(2, (int)Math.Round(3 * _c.Long));
            for (int i = 0; i < segments; i++)
            {
                double x = -8 * _c.Long + i * (13.0 * _c.Long / segments) + _lunge * 0.6;
                bool last = i == 0;
                Part(_line, c =>
                {
                    Blob(c, x, y, last ? 5.4 * _c.Thick : 3.8 * _c.Thick, last ? 4.4 * _c.Thick : 3.4 * _c.Thick, _body, i % 2 * 0.08);
                    if (_c.Pattern == 1)
                        Pixel(c, x - 1, y - 3, 1.6, 6, _accent[2]);
                });
            }
            if (_c.Shell)
                Part(_line, c =>
                {
                    Blob(c, -3 + _lunge * 0.6, y - 1.6, 8.4 * _c.Long, 5, _accent, 0.1);
                    Limb(c, -10 * _c.Long, y - 1, 5 * _c.Long, y - 2.4, 0.8, _accent[0]);
                });
            if (_c.Wings > 0)
                Wing(0, y - 2, false);
            for (int i = 0; i < 3; i++)
                BugLeg(i, false);
            double hx = 6.6 * _c.Long + _lunge;
            Part(_line, c => Blob(c, hx, y - 0.4 - _rear * 2, 3.4, 3.1, _body, 0.1));
            Part(_line, c =>
            {
                double bite = 1.4 - _jaw * 1.8;
                double size = _c.Horns ? 6.4 : 3.4;
                Limb(c, hx + 2.4, y - 0.4, hx + 2 + size, y - 1.6 + bite - 1, 1.3, _accent[2]);
                Limb(c, hx + 2.4, y + 0.6, hx + 2 + size, y + 2.8 - bite, 1.3, _accent[1]);
                Limb(c, hx + 1, y - 3, hx + 4.4, y - 7.4 + _flap * 0.5, 0.7, _body[1]);
            });
            Eye(hx + 0.6, y - 1.8 - _rear * 2, 1.7);
        }

        private void BugLeg(int i, bool far)
        {
            double offset = i * 2.1 + (far ? Math.PI : 0);
            double root = (-4 + i * 4) * _c.Long + _lunge * 0.6;
            double reach = root + (i - 1) * 3 + Swing(offset) * 2 + (far ? 1.2 : -0.4);
            Part(far ? Ink : _line, c =>
            {
                Limb(c, root, -5, reach - 0.6, -4.6, 1.2, _body[far ? 0 : 1]);
                Limb(c, reach - 0.6, -4.6, reach + 0.8, -0.5 - Lift(offset) * 1.8, 1.1, _body[far ? 1 : 2]);
            });
        }

        private void Crab()
        {
            for (int i = 0; i < 4; i++)
                SpiderLeg(i, i % 2 == 0);
            Part(_line, c => Blob(c, _lunge * 0.6, -7 - _bob, 8, 4.6, _body, 0.06));
            foreach (int side in new[] { -1, 1 })
            {
                double cx = side < 0 ? -9 + _lunge * 0.5 : 10 + _lunge * 1.4;
                double cy = -12 - _rear * 5 + (side < 0 ? 0 : 1);
                Part(_line, c =>
                {
                    Limb(c, side * 5 + _lunge * 0.6, -8, cx, cy, 2, _body[side < 0 ? 1 : 2]);
                    Blob(c, cx + 1.6, cy - 1, 3.6, 2.8, _body, side * 0.06);
                    Shape(c, [0x2a1a1c], 0.5, (cx + 1.6, cy - 1), (cx + 0.4, cy - 5 - _jaw), (cx + 3.4 + _jaw, cy - 5));
                });
            }
            Part(_line, c => Limb(c, 2 + _lunge * 0.6, -10, 2.4 + _lunge * 0.6, -13.6, 1.1, _body[2]));
            Eye(1.8 + _lunge * 0.6, -14.6 - _bob);
        }

        // ---------- latające ----------

        private void Flyer()
        {
            double y = -15 - _flap * 1.4 - _bob;
            double x = _lunge;
            BigWing(x - 0.6, y - 1.6, true);
            Part(_line, c => Shape(c, _body, 0.4, (x - 5, y - 1), (x - 12, y + 3.6), (x - 9.6, y + 4.6), (x - 3, y + 2.4)));
            Part(_line, c => Blob(c, x, y, 6.4 * _c.Long, 3.9 * _c.Thick, _body, 0.03));
            Part(_line, c => Blob(c, x + 1.6, y + 1.4, 4.4, 2.3, _belly, 0.05));
            foreach (double lx in new[] { -1.4, 1.4 })
                Part(0x4a3014, c =>
                {
                    Limb(c, x + lx, y + 3, x + lx + 0.6 + _jaw * 1.6, y + 6.4, 1.2, 0xc8963c);
                    Limb(c, x + lx + 0.6 + _jaw * 1.6, y + 6.4, x + lx + 2.6 + _jaw * 1.6, y + 7, 1, 0xe0b04a);
                });
            if (_c.Flaming)
                Flames(x - 5, x + 3, y - 3);
            Head(x + 7.4 * _c.Long, y - 3 - _c.Neck * 3);
            BigWing(x - 1, y - 1.4, false);
        }

        private void BigWing(double x, double y, bool far)
        {
            double tip = -12 * _flap;
            int[] ramp = far ? [_body[0], _body[0], _body[1], _body[1], _body[2]] : _c.Wings == 2 ? _accent : _body;
            double shift = far ? 4 : 0;
            Part(_line, c =>
            {
                if (_c.Wings == 2)
                    Shape(c, ramp, 0.5, (x + 3 + shift, y), (x - 1 + shift, y + tip * 0.6 - 3), (x - 12 + shift, y + tip - 2), (x - 13 + shift, y + tip * 0.6 + 4), (x - 8 + shift, y + tip * 0.4 + 2), (x - 7 + shift, y + 6), (x - 3 + shift, y + 3));
                else
                {
                    Shape(c, ramp, 0.55, (x + 3 + shift, y - 0.6), (x - 1 + shift, y + tip * 0.6 - 3), (x - 13 + shift, y + tip - 2), (x - 15 + shift, y + tip + 1.4), (x - 7 + shift, y + tip * 0.35 + 3.6), (x - 2 + shift, y + 3));
                    for (int i = 0; i < 4; i++)
                        Limb(c, x - 4 - i * 2.6 + shift, y + tip * (0.55 + i * 0.12), x - 6 - i * 2.6 + shift, y + tip * (0.4 + i * 0.14) + 3.4, 0.7, ramp[1]);
                }
            });
        }

        private void Fish()
        {
            double y = -8 - Math.Sin(_phase) * 1.2;
            double x = _lunge;
            double wag = Math.Sin(_phase + 1) * 2;
            double length = 11 * _c.Long;
            Part(_line, c => Shape(c, _body, 0.45, (x - length + 2, y - 0.6), (x - length - 5, y - 6 + wag), (x - length - 3, y + wag * 0.5), (x - length - 5, y + 5 + wag)));
            if (_c.Tail != 0)
                Part(_line, c => Shape(c, _body, 0.5, (x - 1.6, y - 3.4 * _c.Thick), (x - 3.4, y - 10 * _c.Thick), (x + 3.6, y - 3.4 * _c.Thick)));
            Torso(x, y, length, 4.7 * _c.Thick);
            Part(_line, c => Shape(c, _body, 0.35, (x + 2, y + 2), (x - 2.6, y + 8 - _flap), (x + 5, y + 2.4)));
            double mx = x + length * 0.55;
            Pixel(_canvas, mx, y + 1.6, length * 0.4, 0.8 + _jaw * 2.4, 0x3a1418);
            for (int i = 0; i < 3; i++)
                Pixel(_canvas, mx + 0.6 + i * length * 0.12, y + 1.6, 0.7, 1, 0xf2ead6);
            Eye(x + length * 0.6, y - 1.6);
        }

        // ---------- bezkształtne i żywioły ----------

        private void Ooze()
        {
            double squash = Math.Sin(_phase) * (1 + _step);
            double half = 11 + squash + Math.Max(0, _lunge) * 0.6;
            double tall = 10 - squash + _rear * 5;
            Part(_line, c =>
            {
                Blob(c, _lunge * 0.5, -tall * 0.62, half, tall * 0.8, _body, 0.02);
                c.Rect(0, (int)Y(0.4), c.Width, c.Height, 0);
                for (int y = (int)Y(0); y < c.Height; y++)
                {
                    for (int x = 0; x < c.Width; x++)
                        c.Set(x, y, 0, 0);
                }
                for (int i = 0; i < 7; i++)
                {
                    double bx = -half * 0.7 + PixelCanvas.Rand(i, 1, 6) * half * 1.4;
                    double by = -2 - PixelCanvas.Rand(i, 2, 6) * tall * 0.75 - _frame * 0.4 % 2;
                    Blob(c, bx, by, 1.3, 1.3, [_body[1], _body[3], _body[4]]);
                }
                Blob(c, -half * 0.35 + _lunge * 0.5, -tall * 1.02, 2.6, 1.2, [_body[4]]);
            });
            if (_jaw > 0.6)
                Part(_line, c => Limb(c, half * 0.5, -tall * 0.5, half + _lunge * 1.2, -tall * 0.55, 3.4, _body[3]));
            Part(_line, c => Blob(c, 3 + _lunge * 0.6, -tall * 0.75, 1.9, 1.9, [_belly[1], _belly[3]]));
            Eye(3.4 + _lunge * 0.6, -tall * 0.75 - 0.8);
        }

        private void Arms(double y, int[] ramp, double reach)
        {
            Part(PixelCanvas.Darker(ramp[1], 0.6), c =>
            {
                Limb(c, -4 + _lunge * 0.5, y, -8.6, y + 4 - _rear * 7, 2.6, ramp[1]);
                Limb(c, 4 + _lunge * 0.5, y, 8 + reach + _lunge, y + 3 - _rear * 9 + _jaw, 2.9, ramp[2]);
                Blob(c, 8.6 + reach + _lunge, y + 3 - _rear * 9 + _jaw, 2.3, 2.3, ramp, 0.12);
            });
        }

        private void Fire()
        {
            int[][] layers = [[0x9a2418, 0xc83a1c], [0xe0601f, 0xf5902c], [0xffc24a, 0xffe184]];
            for (int layer = 0; layer < 3; layer++)
            {
                double size = 1 - layer * 0.27;
                Part(layer == 0 ? 0x5a1414 : layers[layer][0], c =>
                {
                    for (int i = 0; i < 5; i++)
                    {
                        double x = (-6 + i * 3) * size + _lunge * 0.5;
                        double tall = (14 + PixelCanvas.Rand(i, _frame + layer * 7, 3) * 9 - Math.Abs(i - 2) * 3.4) * size;
                        Shape(c, layers[layer], 0.4, (x - 3.4 * size, -1), (x - 3.8 * size, -tall * 0.45), (x + Math.Sin(_phase + i) * 1.4, -tall - 3), (x + 3.8 * size, -tall * 0.45), (x + 3.4 * size, -1));
                    }
                });
            }
            Arms(-11 - _bob, [0x9a2418, 0xc83a1c, 0xe0601f, 0xf5902c, 0xffe184], 0);
            Pixel(_canvas, -1.4 + _lunge * 0.6, -13 - _bob, 2, 2, 0x3a0c10);
            Pixel(_canvas, 2.6 + _lunge * 0.6, -13 - _bob, 2, 2, 0x3a0c10);
            Pixel(_canvas, -0.4 + _lunge * 0.6, -9.4 - _bob, 3.6, 1 + _jaw * 1.4, 0x3a0c10);
        }

        private void Air()
        {
            for (int i = 0; i < 9; i++)
            {
                double t = i / 8.0;
                double y = -1 - t * 22;
                double half = 2.4 + t * 9;
                double x = Math.Sin(_phase + t * 5) * 1.8 + _lunge * t;
                Part(_line, c =>
                {
                    Blob(c, x, y, half, 1.9 + t * 0.6, _body, 0.1 - i % 2 * 0.14);
                    Pixel(c, x - half * 0.7 + (_frame * 2 + i * 3) % 5, y - 0.4, half * 0.8, 0.8, _body[4]);
                });
            }
            Pixel(_canvas, 1 + _lunge, -20, 2, 1.8, 0x1c2440);
            Pixel(_canvas, 5 + _lunge, -20, 2, 1.8, 0x1c2440);
            Pixel(_canvas, 1.4 + _lunge, -20, 1, 1, _c.Eyes);
            Pixel(_canvas, 5.4 + _lunge, -20, 1, 1, _c.Eyes);
        }

        private void WaterBody()
        {
            double sway = Math.Sin(_phase);
            Part(_line, c =>
            {
                Blob(c, 0, -2.6, 10 + sway, 3.2, _body, -0.05);
                Shape(c, _body, 0.5, (-7, -2), (-6 + sway + _lunge * 0.3, -14), (-2 + sway * 1.4 + _lunge * 0.6, -21 - _rear * 4), (5 + sway * 1.4 + _lunge * 0.8, -21 - _rear * 4), (8 + sway + _lunge * 0.4, -13), (8, -2));
                Blob(c, 2 + sway * 1.4 + _lunge * 0.8, -20.6 - _rear * 4, 5, 4, _body, 0.1);
                for (int i = 0; i < 6; i++)
                    Pixel(c, -5 + PixelCanvas.Rand(i, 3, 2) * 10, -18 + (PixelCanvas.Rand(i, 4, 2) * 16 + _frame * 2.6) % 16, 0.9, 2.4, _body[4]);
            });
            Arms(-13, _body, 1);
            double fx = 2 + sway * 1.4 + _lunge * 0.8;
            Eye(fx + 0.2, -22 - _rear * 4, 1.8);
            Eye(fx + 3, -22 - _rear * 4, 1.8);
        }

        private void Earth()
        {
            double y = -_bob;
            Part(_line, c => Blob(c, -4.4 + Swing(0) * 1.6, -3 - Lift(0), 3.4, 3.6, _body, -0.1));
            Part(_line, c => Blob(c, 4.4 + Swing(Math.PI) * 1.6, -3 - Lift(Math.PI), 3.4, 3.6, _body, 0));
            Part(_line, c =>
            {
                Blob(c, _lunge * 0.4, y - 11, 8.4, 7.2, _body, 0);
                for (int i = 0; i < 5; i++)
                    Limb(c, -6 + i * 3, y - 14 + i % 3 * 2, -4 + i * 3, y - 11 + i % 2 * 3, 0.8, _body[0]);
                for (int i = 0; i < 4; i++)
                    Pixel(c, -5 + i * 3, y - 17.4 + Math.Abs(i - 1.5), 2.4, 1.2, _accent[2]);
            });
            Part(_line, c => Blob(c, 2 + _lunge * 0.6, y - 19, 4.2, 3.6, _body, 0.08));
            double hit = _jaw * 2;
            Part(_line, c => Blob(c, -9 + _lunge * 0.2, y - 9 - _rear * 8, 3.6, 4, _body, -0.12));
            Part(_line, c => Blob(c, 10 + _lunge * 1.1, y - 8 - _rear * 10 + hit, 4.2, 4.4, _body, 0.08));
            Eye(2 + _lunge * 0.6, y - 20);
            Eye(4.4 + _lunge * 0.6, y - 20);
        }

        private void Tentacles()
        {
            double y = -13 - _bob;
            for (int i = 0; i < 6; i++)
            {
                double root = -5 + i * 2.1;
                double curl = Math.Sin(_phase + i * 1.1) * 2.2;
                double reach = root * 2.1 + curl + (i >= 4 ? _lunge * 1.6 : 0);
                double end = i >= 4 ? -1 - _rear * 10 - _jaw * 4 : -0.8;
                Part(_line, c =>
                {
                    Limb(c, root, y + 4, root * 1.5 + curl * 0.5, y + 9, 2.8, _body[i % 2 + 1]);
                    Limb(c, root * 1.5 + curl * 0.5, y + 9, reach, end, 1.9, _body[i % 2 + 1]);
                    Pixel(c, root * 1.5 + curl * 0.5, y + 8, 0.9, 0.9, _belly[3]);
                });
            }
            Part(_line, c =>
            {
                Blob(c, _lunge * 0.5, y - 1, 7.4 * _c.Thick, 7.4, _body, 0.04);
                for (int i = 0; i < 6; i++)
                    Blob(c, -5 + PixelCanvas.Rand(i, 5, 3) * 9, y - 6 + PixelCanvas.Rand(i, 6, 3) * 6, 0.9, 0.8, [_accent[2]]);
            });
            if (_c.Heads > 1)
            {
                for (int i = 0; i < 5; i++)
                    Eye(-4 + i * 2.2 + _lunge * 0.5, y - 4 + i % 2 * 3, 1.5);
            }
            else
            {
                Part(_line, c => Blob(c, 2.6 + _lunge * 0.5, y - 0.6, 2.7, 2.5, [0xd8d0b0, 0xf4ecd0]));
                Pixel(_canvas, 2.8 + _lunge * 0.5, y - 1.8, 1.5, 2.6, _c.Eyes);
                Pixel(_canvas, 3.2 + _lunge * 0.5, y - 1.8, 0.8, 2.6, 0x14101a);
            }
            if (_jaw > 0.3)
                Pixel(_canvas, 0.4 + _lunge * 0.5, y + 3.4, 5, _jaw * 2, 0x4a1420);
        }

        private void Orb()
        {
            double y = -14 - Math.Sin(_phase) * 1.8;
            for (int i = 0; i < 3; i++)
            {
                double size = 7.6 - i * 2.2 + Math.Sin(_phase * 2 + i) * 0.5;
                double alpha = 0.24 + i * 0.28;
                for (int py = (int)Y(y - size); py <= Y(y + size); py++)
                {
                    for (int px = (int)X(_lunge - size); px <= X(_lunge + size); px++)
                    {
                        double nx = (px - X(_lunge)) / (size * _s);
                        double ny = (py - Y(y)) / (size * _s);
                        if (nx * nx + ny * ny <= 1)
                            _canvas.Blend(px, py, _body[Math.Min(4, 2 + i)], alpha);
                    }
                }
            }
            if (_c.Wings > 0)
                Wing(-1 + _lunge, y - 1, false);
            Eye(0.6 + _lunge, y - 1, 1.9);
            for (int i = 0; i < 4; i++)
            {
                double a = _phase + i * Math.PI / 2;
                Pixel(_canvas, _lunge + Math.Cos(a) * 9.4, y + Math.Sin(a) * 5, 1.2, 1.2, _body[4]);
            }
        }

        // ---------- rośliny i przedmioty ----------

        private void Tree()
        {
            int[] bark = _body;
            double sway = Math.Sin(_phase) * 0.7;
            foreach (int side in new[] { -1, 1 })
            {
                double offset = side < 0 ? 0 : Math.PI;
                Part(_line, c =>
                {
                    Limb(c, side * 2.4, -7, side * 4 + Swing(offset) * 2, -1.4 - Lift(offset), 3.4, bark[side < 0 ? 1 : 2]);
                    Limb(c, side * 4 + Swing(offset) * 2, -1.4 - Lift(offset), side * 7 + Swing(offset) * 2, -0.8 - Lift(offset), 1.6, bark[1]);
                });
            }
            Part(_line, c =>
            {
                Shape(c, bark, 0.5, (-5, -5), (-4 + _lunge * 0.3, -18), (4.6 + _lunge * 0.5, -18), (5, -5));
                for (int i = 0; i < 6; i++)
                    Limb(c, -3 + i * 1.3, -16 + i % 3 * 2, -3 + i * 1.3, -11 + i % 2 * 2, 0.7, bark[0]);
            });
            Part(_line, c =>
            {
                Limb(c, -3.6 + _lunge * 0.3, -15, -10, -13 - _rear * 5, 2.2, bark[1]);
                Limb(c, -10, -13 - _rear * 5, -12.6, -9 - _rear * 8, 1.5, bark[1]);
                Limb(c, 4 + _lunge * 0.5, -15, 10 + _lunge, -13 - _rear * 8, 2.4, bark[2]);
                Limb(c, 10 + _lunge, -13 - _rear * 8, 14 + _lunge * 1.4, -9 - _rear * 10 + _jaw * 2, 1.7, bark[2]);
            });
            int[] leaves = _accent;
            foreach ((double lx, double ly, double r) in new[] { (-6.0, -21.0, 5.4), (6.0, -21.0, 5.4), (0.0, -25.0, 6.6), (0.0, -20.0, 5.6) })
                Part(PixelCanvas.Darker(leaves[1], 0.6), c =>
                {
                    Blob(c, lx + sway + _lunge * 0.5, ly - _bob, r, r * 0.8, leaves, 0.03);
                    for (int i = 0; i < 9; i++)
                        Pixel(c, lx + sway + (PixelCanvas.Rand(i, 7, (int)(lx * 3)) - 0.5) * r * 1.3, ly - _bob + (PixelCanvas.Rand(i, 8, (int)(lx * 3)) - 0.5) * r, 1, 1, leaves[i % 2 == 0 ? 4 : 1]);
                });
            Eye(-1.4 + _lunge * 0.5, -15, 1.7);
            Eye(2 + _lunge * 0.5, -15, 1.7);
            Pixel(_canvas, -0.6 + _lunge * 0.5, -11.4, 3.6, 1 + _jaw * 1.6, 0x1c1210);
        }

        private void Flytrap()
        {
            double sway = Math.Sin(_phase) * 1.4;
            foreach ((double lx, double ly) in new[] { (-10.0, -4.0), (10.0, -4.0), (-7.0, -8.0), (7.0, -7.0) })
                Part(_line, c => Shape(c, _body, 0.5, (-1.4, -1), (lx * 0.6, ly - 2), (lx, ly), (lx * 0.6, ly + 2.4), (1.4, 0)));
            double hx = 3 + sway + _lunge * 1.4;
            double hy = -17 - _rear * 3;
            Part(_line, c =>
            {
                Limb(c, 0, -1, -3 + sway * 0.4, -9, 2.6, _body[2]);
                Limb(c, -3 + sway * 0.4, -9, hx - 3, hy + 2, 2.4, _body[2]);
            });
            double gape = 1.6 + _jaw * 3.2;
            foreach (int side in new[] { 1, -1 })
            {
                Part(_line, c =>
                {
                    Shape(c, side < 0 ? _body : _accent, 0.5, (hx - 5, hy), (hx - 1, hy + side * (gape + 3.4)), (hx + 6, hy + side * (gape + 2)), (hx + 7, hy + side * gape * 0.7), (hx - 1, hy + side * 0.6));
                    for (int i = 0; i < 4; i++)
                        Limb(c, hx + i * 2, hy + side * (gape * 0.4 + i * 0.3), hx + i * 2 + 0.6, hy + side * (gape * 0.4 - 1.6), 0.7, 0xf0e8c8);
                });
            }
        }

        private void HandBody()
        {
            double y = -5 - _bob - _rear * 3;
            for (int i = 0; i < 4; i++)
            {
                double tip = 5 + i * 2.4 + Swing(i * 1.4) * 1.4 + _lunge;
                Part(_line, c =>
                {
                    Limb(c, 1 + i * 1.3 + _lunge * 0.5, y + 1 - i % 2, tip - 1.4, y - 2.4 + i * 0.5, 2, _body[i % 2 + 1]);
                    Limb(c, tip - 1.4, y - 2.4 + i * 0.5, tip + 1, -0.8 - Lift(i * 1.4), 1.8, _body[i % 2 + 1]);
                    Pixel(c, tip + 0.6, -1.6, 1.4, 1.2, 0xc8b898);
                });
            }
            Part(_line, c => Blob(c, -1 + _lunge * 0.5, y, 5.2, 3.9, _body, 0.05));
            Part(_line, c => Limb(c, -5, y + 0.6, -11, y + 2.4, 3.6, _body[1]));
            Part(0x3a1014, c => Blob(c, -12, y + 2.6, 1.8, 2.6, [0x7a2028, 0xb03a3a]));
        }

        // Ożywiona miotła, strach na wróble bez nóg i podobne sprzęty
        private void ObjectBody()
        {
            double tilt = Math.Sin(_phase) * 0.8 + _lunge;
            double y = -3 - _bob * 2;
            Part(_line, c => Limb(c, -1, y - 8, tilt * 0.8 + 1, y - 24, 1.8, _body[3]));
            Part(_line, c =>
            {
                Shape(c, _accent, 0.55, (-3, y - 9), (2.6, y - 9), (6 + tilt * 0.3, y + 2), (-6 + tilt * 0.3, y + 2));
                for (int i = 0; i < 5; i++)
                    Limb(c, -2 + i, y - 8, -4.6 + i * 2.3 + tilt * 0.3, y + 1.6, 0.7, _accent[i % 2 * 2 + 1]);
                Pixel(c, -3, y - 9, 5.8, 1.6, 0x8a2f38);
            });
        }

        private void Mound()
        {
            double heave = Math.Sin(_phase) * 0.8 + _rear * 4;
            Part(_line, c =>
            {
                Blob(c, _lunge * 0.3, -6, 12, 7 + heave, _body, -0.04);
                Blob(c, -3 + _lunge * 0.4, -11 - heave, 7, 6, _body, 0.04);
                for (int y = (int)Y(0.5); y < c.Height; y++)
                {
                    for (int x = 0; x < c.Width; x++)
                        c.Set(x, y, 0, 0);
                }
                for (int i = 0; i < 26; i++)
                {
                    double x = -10 + PixelCanvas.Rand(i, 11, 4) * 20;
                    double y = -1 - PixelCanvas.Rand(i, 12, 4) * 13;
                    if (c.Alpha((int)X(x), (int)Y(y)) > 0)
                        Limb(c, x, y, x + 1, y + 2.4, 0.9, i % 3 == 0 ? _accent[3] : _accent[1]);
                }
            });
            Part(_line, c =>
            {
                Limb(c, 7 + _lunge * 0.4, -8, 13 + _lunge * 1.4, -7 - _rear * 10 + _jaw * 2, 3.2, _body[2]);
                Limb(c, -8, -8, -13, -4 - _rear * 6, 3, _body[1]);
            });
            Eye(1 + _lunge * 0.4, -12 - heave, 1.8);
            Eye(4.6 + _lunge * 0.4, -11 - heave, 1.8);
            Pixel(_canvas, 1 + _lunge * 0.4, -7.6 - heave * 0.5, 6, 1 + _jaw * 2.2, 0x1c1210);
        }
    }
}
