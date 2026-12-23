using System;
using Tracefinder.Character;

namespace Tracefinder.Art
{
    // Rysuje dwunożną figurkę z części ustawionych w pozie. Jednostką jest piksel postaci średniego wzrostu.
    public sealed class FigurePainter : RigPainter
    {

        public static int Frames(Motion motion) => motion switch
        {
            Motion.Idle => 4,
            Motion.Walk => 6,
            Motion.Attack => 6,
            Motion.Shoot => 5,
            Motion.Cast => 6,
            Motion.Hurt => 2,
            _ => 6
        };

        private readonly Figure _figure;
        private readonly Facing _facing;
        private readonly Motion _motion;
        private readonly int _frame;

        // Poza
        private double _bob, _lean, _legA, _legB, _liftA, _liftB, _handX, _handY, _angle, _offX, _offY, _sway, _glow;
        private bool _smear, _released;

        private double Hip => -5 * _figure.Height;
        private double Shoulder => Hip - 8 * _figure.Height - _bob;
        private double HeadY => Shoulder - 4.6;
        private double Wide => 5.2 * _figure.Bulk;
        private bool Side => _facing == Facing.Right;
        private bool Back => _facing == Facing.Up;

        private FigurePainter(Figure figure, Facing facing, Motion motion, int frame) : base(figure.Scale, 58, 12)
        {
            _figure = figure;
            _facing = facing;
            _motion = motion;
            _frame = frame;
        }

        public static SpriteFrame Paint(Figure figure, Facing facing, Motion motion, int frame)
        {
            // Lewa strona to odbicie prawej
            FigurePainter painter = new(figure, facing == Facing.Left ? Facing.Right : facing, motion, frame);
            painter.Pose();
            painter.Draw();
            PixelCanvas canvas = painter._canvas;
            if (motion == Motion.Death)
                canvas = Fallen(canvas, painter._footX, painter._footY, Math.Min(1, frame / 4.0));
            if (figure.Ghostly)
                Fade(canvas, painter._footY - 7 * painter._s, painter._footY);
            if (facing == Facing.Left)
                return new SpriteFrame(canvas.Flipped(), canvas.Width - 1 - (int)painter._footX, (int)painter._footY);
            return new SpriteFrame(canvas, (int)painter._footX, (int)painter._footY);
        }

        // Portret: głowa i ramiona w dużym powiększeniu
        public static PixelCanvas Portrait(Figure figure, int size)
        {
            double scale = size / 21.0;
            Figure big = figure with { Scale = scale, Weapon = WeaponLook.None, OffHand = WeaponLook.None, Shield = false, Wings = 0 };
            FigurePainter painter = new(big, Facing.Down, Motion.Idle, 0);
            painter.Pose();
            painter.Draw();
            PixelCanvas result = new(size, size);
            int left = (int)painter._footX - size / 2;
            int top = (int)(painter._footY + (painter.HeadY - 11) * scale);
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    int alpha = painter._canvas.Alpha(left + x, top + y);
                    if (alpha > 0)
                        result.Set(x, y, painter._canvas.Get(left + x, top + y), alpha);
                }
            }
            return result;
        }

        private static void Fade(PixelCanvas canvas, double from, double to)
        {
            for (int y = 0; y < canvas.Height; y++)
            {
                double fade = Math.Clamp((y - from) / (to - from), 0, 1);
                for (int x = 0; x < canvas.Width; x++)
                {
                    int alpha = canvas.Alpha(x, y);
                    if (alpha > 0)
                        canvas.Set(x, y, canvas.Get(x, y), (int)(alpha * 0.72 * (1 - fade)));
                }
            }
        }

        // Upadek: obrót wokół stóp aż do leżenia
        private static PixelCanvas Fallen(PixelCanvas source, double footX, double footY, double amount)
        {
            double angle = amount * Math.PI / 2;
            double cos = Math.Cos(angle);
            double sin = Math.Sin(angle);
            PixelCanvas result = new(source.Width, source.Height);
            // Leżący jest wyśrodkowany na polu, z tułowiem nad ziemią
            double shift = -amount * source.Width * 0.2;
            double lift = amount * source.Height * 0.09;
            for (int y = 0; y < source.Height; y++)
            {
                for (int x = 0; x < source.Width; x++)
                {
                    double dx = x - footX + shift;
                    double dy = y - footY + lift;
                    int sx = (int)Math.Round(footX + dx * cos - dy * sin);
                    int sy = (int)Math.Round(footY + dx * sin + dy * cos);
                    int alpha = source.Alpha(sx, sy);
                    if (alpha > 0)
                        result.Set(x, y, source.Get(sx, sy), alpha);
                }
            }
            return result;
        }

        // ---------- pozy ----------

        private bool Thrusts => _figure.Weapon is WeaponLook.Spear or WeaponLook.Polearm or WeaponLook.Dagger or WeaponLook.None or WeaponLook.Claws;
        private bool Upright => _figure.Weapon is WeaponLook.Staff or WeaponLook.Spear or WeaponLook.Polearm;

        private void Pose()
        {
            double phase = _frame / (double)Frames(_motion) * Math.PI * 2;
            double rest = Upright ? -Math.PI / 2 : Side ? -1.05 : -1.3;
            _angle = rest;
            _handX = Side ? 3.5 : Wide + 1.6;
            _handY = Hip - 2.2;
            _offX = Side ? -1.5 : -Wide - 1.4;
            _offY = Hip - 2.2;
            _sway = Math.Sin(phase);
            switch (_motion)
            {
                case Motion.Idle:
                    _bob = _frame is 1 or 2 ? 0 : 0.7;
                    _handY -= _bob * 0.6;
                    _offY -= _bob * 0.6;
                    break;
                case Motion.Walk:
                    _legA = Math.Sin(phase);
                    _legB = -_legA;
                    _liftA = Math.Max(0, Math.Cos(phase)) * 1.8;
                    _liftB = Math.Max(0, -Math.Cos(phase)) * 1.8;
                    _bob = Math.Abs(Math.Cos(phase)) * 1.3;
                    _handX += Side ? -_legA * 2.4 : 0;
                    _handY += Side ? 0 : _legB * 1.1 - _bob * 0.5;
                    _offX += Side ? _legA * 2.4 : 0;
                    _offY += Side ? 0 : _legA * 1.1 - _bob * 0.5;
                    _lean = Side ? 0.7 : 0;
                    break;
                case Motion.Attack:
                    AttackPose(rest);
                    break;
                case Motion.Shoot:
                    _angle = Side ? 0 : Back ? -Math.PI / 2 : Math.PI / 2;
                    _handX = Side ? 7 : 2;
                    _handY = Shoulder + (Side ? 4 : Back ? 1 : 6);
                    _offX = Side ? 4 - Math.Min(_frame, 3) * 2.2 : -1;
                    _offY = _handY;
                    _released = _frame == 4;
                    _lean = _frame is 2 or 3 ? -0.8 : 0;
                    break;
                case Motion.Cast:
                    _glow = new[] { 0.25, 0.5, 0.8, 1, 1.15, 0.4 }[_frame];
                    _bob = _frame is 2 or 3 or 4 ? 1.2 : 0.3;
                    _angle = -Math.PI / 2 + (_frame >= 3 && Side ? 0.5 : 0);
                    _handY = Shoulder + (_frame >= 1 ? 0.5 : 4);
                    _offY = Shoulder + (_frame >= 1 ? 0.5 : 4);
                    _handX = Side ? 6 : Wide + 2.5;
                    _offX = Side ? 7.5 : -Wide - 2.5;
                    break;
                case Motion.Hurt:
                    _lean = _frame == 0 ? -2.4 : -1.2;
                    _bob = -0.8;
                    break;
                case Motion.Death:
                    _lean = _frame == 0 ? -2 : 0;
                    break;
            }
        }

        private void AttackPose(double rest)
        {
            double[] lean = [-1, -1.8, 2.2, 3, 2, 0.6];
            _lean = Side ? lean[_frame] : 0;
            _legA = Side ? new[] { 0, -0.3, 0.8, 1, 0.8, 0.3 }[_frame] : 0;
            _legB = -_legA * 0.7;
            _bob = _frame is 2 or 3 ? -0.8 : 0.4;
            if (Thrusts)
            {
                double reach = new double[] { -1.5, -3.5, 4, 6, 3.5, 0 }[_frame];
                _angle = Side ? 0.05 : Back ? -1.45 : 1.35;
                _handX = Side ? 4 + reach : Wide + 0.6 - Math.Max(0, reach) * 0.25;
                _handY = Side ? Shoulder + 4.5 : Shoulder + 4.5 + (Back ? -reach : reach) * 0.8;
                _smear = _frame is 2 or 3 && !Side;
                if (_frame is 0 or 5 && !Upright && _figure.Weapon == WeaponLook.Dagger)
                    _angle = rest * 0.5;
                return;
            }
            double[] swing = Side ? [-1.9, -2.5, -0.5, 0.55, 0.75, -0.4] : [-1.7, -2.2, -0.3, 1.3, 1.6, -0.6];
            _angle = swing[_frame];
            _handX = Side ? new double[] { 0, -2, 5.5, 7, 6, 4 }[_frame] : Wide + new[] { 1.6, 1.8, 2, 0.4, -0.6, 1.4 }[_frame];
            _handY = Shoulder + new[] { 1, -0.6, 2, 6, 7, 5.5 }[_frame];
            _smear = _frame is 2 or 3;
        }

        // ---------- składanie ----------

        private void Draw()
        {
            bool weaponBehind = Back;
            if (_figure.Wings > 0 && !Back)
                Wings();
            if (_figure.Tail && !Back)
                TailPart();
            if (_figure.Cape && !Back)
                CapeBack();
            if (Side && _figure.OffHand != WeaponLook.None)
                Weapon(_figure.OffHand, _offX + _lean + 3, _offY, _angle + 0.3);
            if (Side)
                Arm(_offX + _lean, _offY, -1);
            if (weaponBehind)
            {
                Weapon(_figure.Weapon, -_handX, _handY, Math.PI - _angle);
                if (_figure.OffHand != WeaponLook.None)
                    Weapon(_figure.OffHand, -_offX, _offY, _angle);
            }
            if (!_figure.Ghostly)
                Legs();
            // Długie włosy opadają za plecami, więc są pod tułowiem
            if (HasHair && !Back && !HeadCovered)
                HairBehind(HeadX, HeadY, 6, 5.7);
            Torso();
            if (!Side)
            {
                Arm(Back ? -_offX : _offX, _offY, Back ? 1 : -1);
                Arm(Back ? -_handX : _handX, _handY, Back ? -1 : 1);
            }
            if (_figure.Cape && Back)
                CapeBack();
            if (_figure.Tail && Back)
                TailPart();
            if (_figure.Wings > 0 && Back)
                Wings();
            Head();
            if (_figure.Scarf)
                ScarfPart();
            if (_figure.Shield)
                ShieldPart();
            if (!weaponBehind)
            {
                if (_smear)
                    Smear();
                if (!Side && _figure.OffHand != WeaponLook.None)
                    Weapon(_figure.OffHand, _offX, _offY, Math.PI - _angle);
                Weapon(_figure.Weapon, _handX + _lean, _handY, _angle);
                if (Side)
                    Arm(_handX + _lean, _handY, 1);
                Hand(_handX + _lean, _handY);
            }
            if (_glow > 0)
                Glow();
        }

        private int[] Skin => PixelCanvas.Ramp(_figure.Skin);
        private int[] ClothRamp => _figure.Outfit switch
        {
            OutfitStyle.Plate or OutfitStyle.Chain => PixelCanvas.Ramp(_figure.Metal),
            OutfitStyle.Fur => PixelCanvas.Ramp(0x7a6048),
            _ => PixelCanvas.Ramp(_figure.Main)
        };

        private int Shadowed(int color) => PixelCanvas.Darker(color, 0.62);

        private void Legs()
        {
            if (_figure.Outfit == OutfitStyle.Robe)
            {
                int[] robe = PixelCanvas.Ramp(_figure.Main);
                double spread = 1.4 + Math.Abs(_legA) * 1.3;
                Part(Shadowed(_figure.Main), c => c.Polygon((x, _) => PixelCanvas.Shade(robe, 0.68 - (x - X(-Wide)) / (Wide * 2 * _s) * 0.45),
                    (X(-Wide + 0.5 + _lean * 0.5), Y(Hip - 2)), (X(Wide - 0.5 + _lean * 0.5), Y(Hip - 2)), (X(Wide + spread + _legA), Y(0)), (X(-Wide - spread + _legA), Y(0))));
                Part(Shadowed(_figure.Accent), c => c.Rect((int)X(-Wide - spread + _legA + 0.8), (int)Y(-1.2), (int)((Wide * 2 + spread * 2 - 1.6) * _s), Math.Max(1, (int)_s), _figure.Accent));
                return;
            }
            int cloth = _figure.Outfit switch
            {
                OutfitStyle.Plate => PixelCanvas.Darker(_figure.Metal, 0.12),
                OutfitStyle.Rags => _figure.Skin,
                OutfitStyle.Fur => 0x5a4636,
                _ => PixelCanvas.Darker(PixelCanvas.Mix(_figure.Main, 0x3a3434, 0.6), 0.1)
            };
            int boot = _figure.Outfit switch
            {
                OutfitStyle.Plate => PixelCanvas.Darker(_figure.Metal, 0.35),
                OutfitStyle.Rags => PixelCanvas.Darker(_figure.Skin, 0.2),
                _ => 0x4a3024
            };
            void Leg(double x, double lift, double shift, bool far)
            {
                int tone = far ? PixelCanvas.Darker(cloth, 0.3) : cloth;
                Part(Shadowed(cloth), c =>
                {
                    double top = Hip - 1.5;
                    double foot = -lift;
                    double fx = x + shift;
                    Limb(c, x, top, fx, foot - 2, 3.4 * _figure.Bulk, tone);
                    c.Rect((int)X(fx - 1.7 * _figure.Bulk), (int)Math.Round(Y(foot - 2)), (int)Math.Round((3.4 * _figure.Bulk + (Side ? 1.2 : 0)) * _s), (int)Math.Round(2 * _s), far ? PixelCanvas.Darker(boot, 0.3) : boot);
                });
            }
            if (Side)
            {
                Leg(-0.4, _liftB, _legB * 3.2, true);
                Leg(0.4, _liftA, _legA * 3.2, false);
            }
            else
            {
                Leg(-Wide * 0.5, _liftA + (_legA < 0 ? 0.6 : 0), 0, false);
                Leg(Wide * 0.5, _liftB + (_legB < 0 ? 0.6 : 0), 0, false);
            }
        }

        private void Torso()
        {
            int[] ramp = ClothRamp;
            double half = Side ? Wide * 0.78 : Wide;
            double top = Shoulder;
            double bottom = _figure.Ghostly ? 1 : Hip;
            Part(Shadowed(ramp[2]), c =>
            {
                for (int y = (int)Math.Round(Y(top)); y < Y(bottom); y++)
                {
                    double t = (y - Y(top)) / Math.Max(1, Y(bottom) - Y(top));
                    double shape = t < 0.12 ? 0.86 : 1 - Math.Sin(t * Math.PI) * 0.07;
                    double lean = _lean * (1 - t * 0.7);
                    for (int x = (int)Math.Round(X(-half * shape + lean)); x < X(half * shape + lean); x++)
                    {
                        double u = (x - X(-half + lean)) / (half * 2 * _s);
                        int color = PixelCanvas.Shade(ramp, 0.78 - u * 0.5 - t * 0.12);
                        // Kolczuga w kratkę, blacha z połyskiem, futro w kępki
                        if (_figure.Outfit == OutfitStyle.Chain && (x + y) % 2 == 0)
                            color = PixelCanvas.Darker(color, 0.25);
                        if (_figure.Outfit == OutfitStyle.Fur && PixelCanvas.Rand(x, y / 2, 3) > 0.7)
                            color = PixelCanvas.Lighter(color, 0.2);
                        if (_figure.Outfit == OutfitStyle.Rags && (t > 0.75 || PixelCanvas.Rand(x / 2, y / 2, 8) > 0.86))
                            color = PixelCanvas.Shade(Skin, 0.5);
                        c.Set(x, y, color);
                    }
                }
                int unit = Math.Max(1, (int)Math.Round(_s));
                int waist = (int)Math.Round(Y(bottom - 2.4));
                if (_figure.Outfit is not (OutfitStyle.Rags or OutfitStyle.Plate) && !_figure.Ghostly)
                {
                    c.Rect((int)X(-half + _lean * 0.4), waist, (int)(half * 2 * _s), unit, 0x4a3024);
                    if (!Back)
                        c.Rect((int)X(-0.8 + (Side ? 2 : 0)), waist, 2 * unit, unit, 0xd8b058);
                }
                if (_figure.Outfit is OutfitStyle.Plate or OutfitStyle.Chain && !Side)
                {
                    // Tabard w barwach postaci
                    int[] tabard = PixelCanvas.Ramp(_figure.Main);
                    for (int y = (int)Y(top + 2); y < Y(bottom); y++)
                    {
                        for (int x = (int)Math.Round(X(-2.3)); x < X(2.3); x++)
                            c.Set(x, y, tabard[x < X(-0.8) ? 3 : 2]);
                    }
                }
                if (_figure.Outfit == OutfitStyle.Leather)
                {
                    for (int i = 0; i < 3 && !Side; i++)
                        c.Rect((int)X(-1), (int)Y(top + 1.6 + i * 1.8), 2 * unit, unit, _figure.Accent);
                }
                if (_figure.Outfit is OutfitStyle.Tunic or OutfitStyle.Robe && !Back)
                    c.Rect((int)X(-half * 0.45 + _lean), (int)Math.Round(Y(top)), (int)(half * 0.9 * _s), unit, _figure.Accent);
            });
            if (_figure.Outfit == OutfitStyle.Plate)
            {
                // Naramienniki
                foreach (int side in Side ? new[] { 0 } : [-1, 1])
                    Part(Shadowed(_figure.Metal), c => Blob(c, side * (Wide + 0.2) + _lean, Shoulder + 1.6, 2.7, 2.1, PixelCanvas.Ramp(_figure.Metal), 0.1));
            }
        }

        private void Arm(double handX, double handY, int side)
        {
            double shoulderX = Side ? side * 0.8 + _lean : side * (Wide - 0.2);
            int[] sleeve = _figure.Outfit is OutfitStyle.Rags or OutfitStyle.Fur ? Skin : ClothRamp;
            int tone = side < 0 && Side ? PixelCanvas.Darker(sleeve[2], 0.35) : Side ? sleeve[2] : side < 0 ? sleeve[3] : PixelCanvas.Darker(sleeve[2], 0.08);
            Part(Shadowed(sleeve[2]), c =>
            {
                Limb(c, shoulderX, Shoulder + 2, handX, handY, 2.5 * Math.Sqrt(_figure.Bulk), tone);
                Hand(c, handX, handY);
            });
        }

        private void Hand(double x, double y) => Part(Shadowed(_figure.Skin), c => Hand(c, x, y));

        private void Hand(PixelCanvas canvas, double x, double y)
        {
            int size = Math.Max(2, (int)Math.Round(2.2 * _s));
            int color = _figure.Outfit == OutfitStyle.Plate ? _figure.Metal : _figure.Skin;
            canvas.Rect((int)Math.Round(X(x) - size / 2.0), (int)Math.Round(Y(y) - size / 2.0), size, size, color);
        }

        // ---------- głowa ----------

        private double HeadX => _lean * 1.1 + (Side ? 0.6 : 0);
        private bool HasHair => _figure.Head is HeadShape.Human or HeadShape.Elf or HeadShape.Dwarf or HeadShape.Gnome or HeadShape.Goblin or HeadShape.Hobgoblin or HeadShape.Orc or HeadShape.Fiend or HeadShape.Ghoul or HeadShape.Cyclops or HeadShape.Mask;
        private bool HeadCovered => _figure.Headgear is HeadgearStyle.Helmet or HeadgearStyle.FullHelm or HeadgearStyle.Hood or HeadgearStyle.HornedHelm;

        private void Head()
        {
            double x = HeadX;
            double y = HeadY;
            double rx = 6;
            double ry = 5.7;
            HeadShape head = _figure.Head;
            if (head is HeadShape.Goblin or HeadShape.Frog)
            {
                rx = 6.8;
                ry = 5;
            }
            if (head == HeadShape.Dwarf)
                rx = 6.3;
            int[] skin = Skin;

            bool hair = HasHair;
            bool covered = HeadCovered;
            EarsBehind(x, y, rx, skin);

            Part(Shadowed(_figure.Skin), c =>
            {
                Blob(c, x, y, rx, ry, skin, 0.06);
                if (!Back)
                    Face(c, x, y, rx, ry, skin);
            });
            if (!Back)
                Muzzle(x, y, skin);
            if (_figure.Beard != BeardStyle.None && !Back && hair)
                BeardPart(x, y, rx, ry);
            if (hair && _figure.Hair != HairStyle.Bald && !covered)
                HairFront(x, y, rx, ry);
            EarsFront(x, y, rx, skin);
            if (_figure.Horns)
                HornsPart(x, y);
            Headgear(x, y, rx, ry);
        }

        private void Face(PixelCanvas c, double x, double y, double rx, double ry, int[] skin)
        {
            HeadShape head = _figure.Head;
            if (head == HeadShape.Skull)
            {
                foreach (double ex in Side ? new[] { 1.6 } : [-3.6, 1.2])
                {
                    Pixel(c, x + ex, y - 0.6, 2.4, 2.6, 0x1a1218);
                    if (_figure.GlowingEyes)
                        Pixel(c, x + ex + 0.7, y + 0.2, 1, 1, _figure.Eyes);
                }
                Pixel(c, x + (Side ? 4 : -0.5), y + 1.6, 1, 1, 0x1a1218);
                for (int i = 0; i < 3; i++)
                    Pixel(c, x + (Side ? 1 : -2.4) + i * 1.8, y + 3.6, 0.8, 1.4, 0x1a1218);
                return;
            }
            if (head == HeadShape.Cyclops)
            {
                Pixel(c, x + (Side ? 2 : -1.5), y - 1, 3, 2.4, 0xf0ead8);
                Pixel(c, x + (Side ? 3.2 : -0.5), y - 0.6, 1.2, 1.6, _figure.Eyes);
                Pixel(c, x + (Side ? 2 : -2.5), y + 3, 4, 0.8, skin[0]);
                return;
            }
            int white = head is HeadShape.Fiend or HeadShape.Ghoul ? 0xe8d888 : 0xf4ecdc;
            double eyeY = head == HeadShape.Frog ? y - 3.6 : y - 0.4;
            double gap = head is HeadShape.Goblin or HeadShape.Frog ? 3.8 : 3.3;
            foreach (double ex in Side ? new[] { 2.2 } : [-gap, gap - 1.7])
            {
                if (_figure.GlowingEyes)
                {
                    Pixel(c, x + ex - 0.3, eyeY, 2.2, 1.7, PixelCanvas.Darker(_figure.Eyes, 0.4));
                    Pixel(c, x + ex + 0.2, eyeY + 0.3, 1.2, 1, PixelCanvas.Lighter(_figure.Eyes, 0.4));
                    continue;
                }
                Pixel(c, x + ex, eyeY, 1.7, 2.4, 0x1e1620);
                if (_s >= 1.6)
                {
                    Pixel(c, x + ex - 0.4, eyeY + 0.2, 2.5, 2.2, white);
                    Pixel(c, x + ex + 0.2, eyeY + 0.3, 1.5, 2, _figure.Eyes);
                    Pixel(c, x + ex + 0.6, eyeY + 0.8, 0.8, 1, 0x14101a);
                    Pixel(c, x + ex - 0.4, eyeY - 0.3, 2.5, 0.5, 0x1e1620);
                    Pixel(c, x + ex - 0.3, eyeY - 1.6, 2.4, 0.5, PixelCanvas.Darker(_figure.HairColor, 0.3));
                }
                else
                {
                    Pixel(c, x + ex, eyeY + 1.2, 1, 1, PixelCanvas.Mix(_figure.Eyes, 0x1e1620, 0.25));
                }
            }
            if (head is HeadShape.Human or HeadShape.Elf or HeadShape.Dwarf or HeadShape.Gnome or HeadShape.Mask && _s >= 1.6)
            {
                Pixel(c, x + (Side ? 4.8 : -0.3), y + 1.4, 0.8, 1, skin[1]);
                Pixel(c, x + (Side ? 2.8 : -1.2), y + 3.4, 2.4, 0.5, PixelCanvas.Darker(PixelCanvas.Mix(_figure.Skin, 0xa03a3a, 0.4), 0.2));
            }
            if (head is HeadShape.Orc or HeadShape.Hobgoblin or HeadShape.Goblin or HeadShape.Ghoul or HeadShape.Fiend)
            {
                Pixel(c, x + (Side ? 1.4 : -2.6), y + 3, Side ? 3.6 : 5, 0.8, skin[0]);
                if (head == HeadShape.Orc)
                {
                    Pixel(c, x + (Side ? 3.4 : -2.8), y + 1.8, 0.9, 1.7, 0xf0e6cc);
                    if (!Side)
                        Pixel(c, x + 1.8, y + 1.8, 0.9, 1.7, 0xf0e6cc);
                }
                else
                {
                    Pixel(c, x + (Side ? 2.6 : -1.6), y + 3, 0.8, 1, 0xf0e6cc);
                    if (!Side)
                        Pixel(c, x + 0.8, y + 3, 0.8, 1, 0xf0e6cc);
                }
            }
            if (head == HeadShape.Stone)
            {
                Pixel(c, x - 3, y + 3, 6, 0.8, skin[0]);
                Pixel(c, x - 5, y - 2, 3, 0.7, skin[1]);
                Pixel(c, x + 1, y - 4, 0.7, 3, skin[1]);
            }
        }

        // Pyski, dzioby i ryje wystają poza owal twarzy
        private void Muzzle(double x, double y, int[] skin)
        {
            int[] light = PixelCanvas.Ramp(PixelCanvas.Lighter(_figure.Skin, 0.35));
            int outline = Shadowed(_figure.Skin);
            double mx = x + (Side ? 4.6 : 0);
            switch (_figure.Head)
            {
                case HeadShape.Cat:
                    Part(outline, c => Blob(c, mx, y + 2.6, Side ? 2.4 : 2.8, 1.9, light));
                    Part(outline, c => Pixel(c, mx + (Side ? 1.2 : -0.7), y + 1.2, 1.4, 1, 0xb85a60));
                    break;
                case HeadShape.Hyena:
                case HeadShape.Wolf:
                case HeadShape.Rat:
                    Part(outline, c => Blob(c, mx + (Side ? 1.4 : 0), y + 2.6, Side ? 3.8 : 2.6, 2.1, light));
                    Part(outline, c => Pixel(c, mx + (Side ? 4 : -0.9), y + 1, 1.6, 1.3, _figure.Head == HeadShape.Rat ? 0xd08a8a : 0x221a20));
                    break;
                case HeadShape.Lizard:
                case HeadShape.Kobold:
                case HeadShape.Snake:
                    Part(outline, c =>
                    {
                        Blob(c, mx + (Side ? 1.4 : 0), y + 2.2, Side ? 4 : 3.4, 2.4, skin, 0.1);
                        Pixel(c, mx + (Side ? 0 : -2.6), y + 3.2, Side ? 5 : 5.2, 0.7, skin[0]);
                        Pixel(c, mx + (Side ? 4 : -1.4), y + 1.2, 0.8, 0.8, skin[0]);
                        if (!Side)
                            Pixel(c, mx + 0.8, y + 1.2, 0.8, 0.8, skin[0]);
                    });
                    break;
                case HeadShape.Bird:
                    Part(outline, c => c.Polygon((_, py) => py < Y(y + 2.2) ? 0xe0b04a : 0xa87a2a,
                        (X(mx - (Side ? 1.5 : 2.2)), Y(y + 0.4)), (X(mx + (Side ? 6 : 2.2)), Y(y + (Side ? 2.6 : 0.4))), (X(mx + (Side ? 4 : 0)), Y(y + (Side ? 3.8 : 5.6))), (X(mx - (Side ? 1.5 : 0)), Y(y + (Side ? 3.8 : 5.6)))));
                    break;
                case HeadShape.Bull:
                    Part(outline, c =>
                    {
                        Blob(c, mx + (Side ? 1 : 0), y + 2.8, Side ? 3.4 : 3.8, 2.6, light);
                        Pixel(c, mx - 1.8, y + 2.2, 1, 1, 0x221a20);
                        Pixel(c, mx + 1, y + 2.2, 1, 1, 0x221a20);
                        Pixel(c, mx - 0.6, y + 4, 1.6, 1, 0xd8b058);
                    });
                    break;
                case HeadShape.Frog:
                    Part(outline, c => Pixel(c, x + (Side ? 0.5 : -4), y + 1.6, Side ? 6 : 8, 0.7, skin[0]));
                    break;
                case HeadShape.Squid:
                    for (int i = 0; i < 4; i++)
                    {
                        double tx = x - 3.4 + i * 2.2;
                        Part(outline, c => Limb(c, tx, y + 3, tx + Math.Sin(_frame + i) * 1.1, y + 9, 1.6, skin[2 + i % 2]));
                    }
                    break;
                case HeadShape.Fish:
                    Part(outline, c => Pixel(c, x + (Side ? 1.6 : -2.4), y + 2.6, Side ? 4 : 4.8, 0.8, skin[0]));
                    break;
            }
        }

        private void EarsBehind(double x, double y, double rx, int[] skin)
        {
            void Ear(double tipX, double tipY, double baseY, double baseHeight, int side)
            {
                double bx = x + side * (rx - 1);
                Part(Shadowed(_figure.Skin), c => c.Polygon(side < 0 ? skin[3] : skin[2], (X(bx), Y(y + baseY)), (X(x + side * tipX), Y(y + tipY)), (X(bx), Y(y + baseY + baseHeight))));
            }
            int[] sides = Side ? [-1] : [-1, 1];
            foreach (int side in sides)
            {
                switch (_figure.Head)
                {
                    case HeadShape.Elf:
                        if (!Side)
                            Ear(rx + 4, -2.6, -1.4, 3.4, side);
                        break;
                    case HeadShape.Gnome or HeadShape.Hobgoblin or HeadShape.Orc or HeadShape.Fiend:
                        if (!Side)
                            Ear(rx + 2.6, -1.8, -1.2, 3.2, side);
                        break;
                    case HeadShape.Goblin:
                        Ear(rx + (Side ? 4 : 6), -3, -2, 4.6, side);
                        break;
                    case HeadShape.Fish:
                        Ear(rx + 3.4, -3, -2, 6, side);
                        break;
                }
            }
            if (_figure.Head == HeadShape.Snake)
                Part(Shadowed(_figure.Skin), c => Blob(c, x, y + 2, Side ? 5.5 : 8.6, 6, skin, -0.12));
        }

        private void EarsFront(double x, double y, double rx, int[] skin)
        {
            int outline = Shadowed(_figure.Skin);
            void Triangle(double cx, double half, double tall, double lean)
            {
                Part(outline, c =>
                {
                    c.Polygon(skin[2], (X(cx - half), Y(y - 3)), (X(cx + lean), Y(y - 3 - tall)), (X(cx + half), Y(y - 3)));
                    if (!Back)
                        c.Polygon(0xb87a78, (X(cx - half * 0.4), Y(y - 3.6)), (X(cx + lean * 0.8), Y(y - 1.6 - tall)), (X(cx + half * 0.4), Y(y - 3.6)));
                });
            }
            switch (_figure.Head)
            {
                case HeadShape.Cat or HeadShape.Wolf when _figure.Headgear is not (HeadgearStyle.Helmet or HeadgearStyle.FullHelm or HeadgearStyle.Hood):
                    Triangle(x - (Side ? 1.6 : 4), 2.2, 6, -0.6);
                    if (!Side)
                        Triangle(x + 4, 2.2, 6, 0.6);
                    break;
                case HeadShape.Hyena or HeadShape.Rat:
                    double size = _figure.Head == HeadShape.Rat ? 3 : 2.3;
                    foreach (double ex in Side ? new[] { -1.8 } : [-4.8, 4.8])
                    {
                        Part(outline, c =>
                        {
                            Blob(c, x + ex, y - 5, size, size, skin);
                            if (!Back)
                                Blob(c, x + ex, y - 4.8, size * 0.55, size * 0.55, [0xb87a78]);
                        });
                    }
                    if (_figure.Head == HeadShape.Hyena)
                        Part(outline, c => Pixel(c, x - 1.2, y - 7.4, 2.4, 3.4, 0x3a2c26));
                    break;
                case HeadShape.Elf when Side:
                    Part(outline, c => c.Polygon(skin[3], (X(x - 0.6), Y(y - 1)), (X(x - 5), Y(y - 4)), (X(x + 0.8), Y(y + 1.8))));
                    break;
                case HeadShape.Frog when !Back:
                    foreach (double ex in Side ? new[] { 2.6 } : [-3.4, 3.4])
                    {
                        Part(outline, c =>
                        {
                            Blob(c, x + ex, y - 4.2, 2.3, 2.2, skin, 0.1);
                            Pixel(c, x + ex - 0.6, y - 4.8, 1.6, 1.8, 0x1e1620);
                        });
                    }
                    break;
                case HeadShape.Kobold:
                    foreach (double ex in Side ? new[] { -2.4 } : [-3.6, 3.6])
                        Part(outline, c => c.Polygon(0xd8ccb0, (X(x + ex - 1), Y(y - 4)), (X(x + ex * 1.5), Y(y - 8.5)), (X(x + ex + 1), Y(y - 4))));
                    break;
                case HeadShape.Leshy:
                    foreach ((double lx, double ly) in new[] { (-4.0, -9.0), (0.0, -11.0), (4.0, -9.0) })
                        Part(0x1e3528, c => c.Polygon((px, _) => px < X(x + lx * 0.7) ? 0x7aa848 : 0x4f7a3a, (X(x - 1), Y(y - 4.6)), (X(x + lx - 1.4), Y(y + ly + 2)), (X(x + lx), Y(y + ly)), (X(x + lx + 1.4), Y(y + ly + 2)), (X(x + 1), Y(y - 4.6))));
                    break;
                case HeadShape.Lizard or HeadShape.Fish:
                    Part(outline, c =>
                    {
                        int crest = _figure.Head == HeadShape.Fish ? 0x3a8a9a : PixelCanvas.Darker(_figure.Skin, 0.25);
                        for (int i = 0; i < 4; i++)
                            Pixel(c, x - 1 - (Side ? i * 1.4 : 0), y - 7.4 + i * 0.9, 1.8, 2.4, crest);
                    });
                    break;
                case HeadShape.Bird:
                    Part(outline, c =>
                    {
                        for (int i = 0; i < 3; i++)
                            Limb(c, x - 1 + i * 0.8, y - 5, x - 3 + i * 1.6, y - 8.6 + Math.Abs(i - 1), 1.3, skin[1 + i]);
                    });
                    break;
                case HeadShape.Bull:
                    foreach (int side in Side ? new[] { 1 } : [-1, 1])
                    {
                        Part(outline, c =>
                        {
                            Limb(c, x + side * 4.5, y - 4, x + side * 8, y - 5, 2, 0xe0d4b8);
                            Limb(c, x + side * 8, y - 5, x + side * 9, y - 8.6, 1.4, 0xf4ecd8);
                        });
                    }
                    break;
            }
        }

        private void HornsPart(double x, double y)
        {
            foreach (int side in Side ? new[] { -1 } : [-1, 1])
            {
                Part(0x1e1620, c =>
                {
                    Limb(c, x + side * 3, y - 4.6, x + side * 5.4, y - 7.6, 1.8, 0x6a5a58);
                    Limb(c, x + side * 5.4, y - 7.6, x + side * 4.6, y - 10.4, 1.2, 0x9a8a80);
                });
            }
        }

        // ---------- włosy i broda ----------

        private int[] HairRamp => PixelCanvas.Ramp(_figure.HairColor);

        private void HairBehind(double x, double y, double rx, double ry)
        {
            int[] ramp = HairRamp;
            int outline = Shadowed(_figure.HairColor);
            double drift = _sway * 0.5 - (Side ? Math.Abs(_legA) * 0.8 : 0);
            switch (_figure.Hair)
            {
                case HairStyle.Long:
                    Part(outline, c => c.Polygon((px, _) => PixelCanvas.Shade(ramp, px < X(x) ? 0.45 : 0.22),
                        (X(x - rx - (Side ? 0.6 : 0.8)), Y(y - 2)), (X(x + (Side ? 1 : rx + 0.8)), Y(y - 2)), (X(x + (Side ? 0 : rx + 0.6) + drift), Y(y + 10.5)), (X(x - rx - 0.6 + drift), Y(y + 10.5))));
                    break;
                case HairStyle.Ponytail when Side:
                    Part(outline, c =>
                    {
                        Limb(c, x - rx + 0.5, y - 2.5, x - rx - 3 + drift, y + 1, 3, ramp[2]);
                        Limb(c, x - rx - 3 + drift, y + 1, x - rx - 2.4 + drift * 1.6, y + 7, 2.2, ramp[1]);
                    });
                    break;
                case HairStyle.Curly:
                    Part(outline, c =>
                    {
                        foreach ((double hx, double hy) in new[] { (-6.0, 0.0), (6.0, 0.0), (-5.5, 3.4), (5.5, 3.4) })
                        {
                            if (!Side || hx < 0)
                                Blob(c, x + hx, y + hy, 2.8, 2.8, ramp);
                        }
                    });
                    break;
            }
        }

        private void HairFront(double x, double y, double rx, double ry)
        {
            int[] ramp = HairRamp;
            int outline = Shadowed(_figure.HairColor);
            double drift = _sway * 0.4;
            HairStyle style = _figure.Hair;
            if (style == HairStyle.Mohawk)
            {
                Part(outline, c =>
                {
                    for (int i = 0; i < 6; i++)
                    {
                        double hx = Side ? -5 + i * 2 : 0;
                        double tall = Side ? 8.6 - Math.Abs(i - 3) * 0.8 : 9.4;
                        Limb(c, x + hx, y - 4.4 + (Side ? Math.Abs(i - 3) * 0.7 : 0), x + hx - (Side ? 1 : 0), y - tall + (Side ? 0 : i * 0.6), Side ? 1.8 : 1 + i * 0.35, ramp[i % 2 + 2]);
                    }
                    if (Back)
                        Limb(c, x, y - 6, x, y + 4, 2.4, ramp[2]);
                });
                return;
            }

            Part(outline, c =>
            {
                double hrx = (rx + 0.7) * _s;
                double hry = (ry + 1) * _s;
                double cx = X(x);
                double cy = Y(y - 0.5);
                for (int py = (int)(cy - hry); py <= cy + hry; py++)
                {
                    for (int px = (int)(cx - hrx); px <= cx + hrx; px++)
                    {
                        double nx = (px + 0.5 - cx) / hrx;
                        double ny = (py + 0.5 - cy) / hry;
                        if (nx * nx + ny * ny > 1)
                            continue;
                        double strand = (PixelCanvas.Rand((int)Math.Floor((nx + 2) * 6), 1, 5) - 0.5) * 0.22;
                        bool show = Back ? ny < (style is HairStyle.Short or HairStyle.Spiky ? 0.55 : 0.85) + strand
                            : Side ? nx < -0.12 + strand - Math.Max(0, ny) * 0.4 || ny < -0.38 + strand + Math.Max(0, nx) * 0.1
                            : ny < -0.4 + nx * nx * (style is HairStyle.Bob or HairStyle.Long or HairStyle.Curly ? 1.3 : 0.62) + strand;
                        if (Side && style is HairStyle.Short or HairStyle.Spiky && ny > 0.35)
                            show = false;
                        if (show)
                            c.Set(px, py, PixelCanvas.Shade(ramp, 0.6 - ny * 0.34 - nx * 0.18 + strand * 0.7));
                    }
                }
                if (style == HairStyle.Spiky)
                {
                    for (int i = 0; i < 5; i++)
                    {
                        double hx = -4.6 + i * 2.3;
                        c.Polygon(ramp[2 + i % 2], (X(x + hx - 1.5), Y(y - 4.4)), (X(x + hx * 1.35), Y(y - 9.4 + Math.Abs(i - 2) * 0.9)), (X(x + hx + 1.5), Y(y - 4.4)));
                    }
                }
                if (style == HairStyle.Curly)
                {
                    for (int i = 0; i < 5; i++)
                        Blob(c, x - 5 + i * 2.5, y - 5 + Math.Abs(i - 2) * 0.9, 2.3, 2.2, ramp, 0.1);
                }
            });
            switch (style)
            {
                case HairStyle.Bun:
                    Part(outline, c => Blob(c, x + (Side ? -4.6 : 0), y - 7.4 + (Side ? 2.4 : 0), 2.9, 2.6, ramp, 0.1));
                    break;
                case HairStyle.Ponytail when Back:
                    Part(outline, c =>
                    {
                        Limb(c, x, y - 2, x + drift, y + 8, 3.2, ramp[3]);
                        Pixel(c, x - 1.4, y - 1, 2.8, 1, _figure.Accent);
                    });
                    break;
                case HairStyle.Braids:
                    foreach (int side in Side ? new[] { -1 } : [-1, 1])
                    {
                        Part(outline, c =>
                        {
                            for (int i = 0; i < 4; i++)
                                Blob(c, x + side * (rx - 0.2) + drift * i * 0.2, y + 2 + i * 2.1, 1.6, 1.5, ramp, i % 2 * 0.12);
                            Pixel(c, x + side * (rx - 0.2) - 0.9, y + 9.6, 1.8, 0.9, _figure.Accent);
                        });
                    }
                    break;
                case HairStyle.Long when Back:
                    Part(outline, c => c.Polygon((px, _) => PixelCanvas.Shade(ramp, 0.66 - (px - X(x - rx)) / (rx * 2 * _s) * 0.4 + (PixelCanvas.Rand(px, 2, 4) - 0.5) * 0.2),
                        (X(x - rx - 0.4), Y(y)), (X(x + rx + 0.4), Y(y)), (X(x + rx - 0.4 + drift), Y(y + 11)), (X(x - rx + 0.4 + drift), Y(y + 11))));
                    break;
            }
        }

        private void BeardPart(double x, double y, double rx, double ry)
        {
            int[] ramp = HairRamp;
            double shift = Side ? 2 : 0;
            if (_figure.Beard == BeardStyle.Moustache)
            {
                Part(Shadowed(_figure.HairColor), c => Pixel(c, x + shift - 2.6 + (Side ? 1 : 0), y + 2.4, Side ? 3.4 : 5.2, 1.2, ramp[2]));
                return;
            }
            double drop = _figure.Beard switch { BeardStyle.Stubble => 0, BeardStyle.Short => 1.4, _ => 4.4 };
            Part(_figure.Beard == BeardStyle.Stubble ? Shadowed(_figure.Skin) : Shadowed(_figure.HairColor), c =>
            {
                for (int py = (int)Y(y + 1.6); py <= Y(y + ry + drop); py++)
                {
                    double t = (py - Y(y + 1.6)) / Math.Max(1, (ry + drop - 1.6) * _s);
                    double half = (rx - 0.4) * Math.Sqrt(Math.Max(0, 1 - t * t * 0.95)) * (Side ? 0.72 : 1);
                    for (int px = (int)Math.Round(X(x + shift - half)); px < X(x + shift + half); px++)
                    {
                        bool mouth = t < 0.42 && Math.Abs(px - X(x + shift + (Side ? 1.6 : 0))) < 1.9 * _s && t > 0.18;
                        if (mouth && _figure.Beard != BeardStyle.Stubble)
                        {
                            c.Set(px, py, PixelCanvas.Mix(_figure.Skin, 0x9a3a3a, 0.45));
                            continue;
                        }
                        int color = PixelCanvas.Shade(ramp, 0.68 - (px - X(x + shift - half)) / Math.Max(1, half * 2 * _s) * 0.4 + (PixelCanvas.Rand(px, py / 2, 6) - 0.5) * 0.25);
                        c.Set(px, py, _figure.Beard == BeardStyle.Stubble ? PixelCanvas.Mix(_figure.Skin, _figure.HairColor, 0.4) : color);
                    }
                }
                if (_figure.Beard == BeardStyle.Braided)
                {
                    Pixel(c, x + shift - 1.6, y + ry + 2, 3.2, 1, _figure.Accent);
                    Pixel(c, x + shift - 1.6, y + ry + 4.4, 3.2, 1, _figure.Accent);
                }
            });
        }

        // ---------- nakrycia głowy ----------

        private void Headgear(double x, double y, double rx, double ry)
        {
            int[] metal = PixelCanvas.Ramp(_figure.Metal);
            int[] main = PixelCanvas.Ramp(_figure.Main);
            int metalLine = Shadowed(_figure.Metal);
            int mainLine = Shadowed(_figure.Main);
            switch (_figure.Headgear)
            {
                case HeadgearStyle.Helmet:
                case HeadgearStyle.HornedHelm:
                    Part(metalLine, c =>
                    {
                        Shell(c, x, y - 0.6, rx + 1, ry + 1, metal, (nx, ny) => Back ? ny < 0.6 : Side ? ny < -0.12 || nx < -0.2 && ny < 0.6 : ny < -0.12 || Math.Abs(nx) > 0.72 && ny < 0.62);
                        if (!Back && !Side)
                            Pixel(c, x - 0.7, y - 2, 1.4, 3.4, metal[3]);
                        Pixel(c, x - rx - 0.6, y - 1.8, Back ? rx * 2 + 1.2 : Side ? rx * 2 + 1 : rx * 2 + 1.2, 0.9, metal[1]);
                    });
                    if (_figure.Headgear == HeadgearStyle.HornedHelm)
                    {
                        foreach (int side in Side ? new[] { 1 } : [-1, 1])
                        {
                            Part(0x1e1620, c =>
                            {
                                Limb(c, x + side * 5.4 - (Side ? 5 : 0), y - 4, x + side * 8.6 - (Side ? 5 : 0), y - 6, 2.2, 0xd8ccb0);
                                Limb(c, x + side * 8.6 - (Side ? 5 : 0), y - 6, x + side * 8.8 - (Side ? 5 : 0), y - 9.6, 1.4, 0xf0e8d4);
                            });
                        }
                    }
                    break;
                case HeadgearStyle.FullHelm:
                    Part(metalLine, c =>
                    {
                        Shell(c, x, y - 0.3, rx + 1, ry + 1.1, metal, (_, _) => true);
                        if (!Back)
                        {
                            Pixel(c, x + (Side ? 0.6 : -4), y - 0.8, Side ? 5.4 : 8, 1.4, 0x14101a);
                            if (_figure.GlowingEyes)
                            {
                                Pixel(c, x + (Side ? 3 : -2.8), y - 0.8, 1.2, 1.2, _figure.Eyes);
                                if (!Side)
                                    Pixel(c, x + 1.6, y - 0.8, 1.2, 1.2, _figure.Eyes);
                            }
                            for (int i = 0; i < 3; i++)
                                Pixel(c, x + (Side ? 1.6 : -2.2) + i * 1.8, y + 2.4, 0.8, 1.8, metal[0]);
                        }
                        Pixel(c, x - 0.6, y - ry - 1, 1.2, ry, metal[4]);
                    });
                    Part(mainLine, c => Limb(c, x - (Side ? 1 : 0), y - ry - 2, x - (Side ? 5 : 0) + _sway * 0.6, y - ry - (Side ? 1.6 : 4.4), 2.2, main[3]));
                    break;
                case HeadgearStyle.Hood:
                    Part(mainLine, c =>
                    {
                        Shell(c, x, y, rx + 1.3, ry + 1.4, main, (nx, ny) => Back || (Side ? nx < 0.1 - ny * 0.1 || ny < -0.42 : ny < -0.42 || Math.Abs(nx) > 0.72 || ny > 0.86));
                        c.Polygon(main[1], (X(x - 1.6), Y(y - ry - 0.6)), (X(x - (Side ? 5 : 0)), Y(y - ry - 3)), (X(x + 1.6), Y(y - ry - 0.6)));
                    });
                    if (!Back)
                        Part(mainLine, c => Pixel(c, x + (Side ? 0 : -3.4), y - 2.4, Side ? 5 : 6.8, 1, main[0]));
                    break;
                case HeadgearStyle.WizardHat:
                    Part(mainLine, c =>
                    {
                        c.Polygon((px, _) => PixelCanvas.Shade(main, px < X(x) ? 0.7 : 0.36), (X(x - 5.4), Y(y - 3)), (X(x - 2), Y(y - 11)), (X(x - 4.4), Y(y - 15)), (X(x + 1.8), Y(y - 12.4)), (X(x + 5.4), Y(y - 3)));
                        Blob(c, x, y - 3, rx + 3.4, 2, main, 0.08);
                        Pixel(c, x - 5, y - 5.2, 10, 1.4, _figure.Accent);
                    });
                    break;
                case HeadgearStyle.StrawHat:
                    Part(0x3a2a18, c =>
                    {
                        int[] straw = PixelCanvas.Ramp(0xc8a050);
                        Blob(c, x, y - 5, 4.6, 3.4, straw, 0.1);
                        Blob(c, x, y - 3, rx + 3.6, 2.1, straw, 0.08);
                        Pixel(c, x - 4.4, y - 4.6, 8.8, 1.1, _figure.Main);
                    });
                    break;
                case HeadgearStyle.FeatherCap:
                    Part(mainLine, c =>
                    {
                        Blob(c, x - 0.6, y - 4.6, rx + 0.4, 2.8, main, 0.1);
                        Pixel(c, x - rx - 0.4, y - 3.4, rx * 2 + (Side ? 3 : 1), 1.2, main[1]);
                    });
                    Part(0x3a2024, c => Limb(c, x + (Side ? -2 : 4), y - 4.6, x + (Side ? -7 : 8), y - 10 + _sway * 0.5, 1.7, 0xd8d0c0));
                    break;
                case HeadgearStyle.Circlet:
                    Part(0x5a3a14, c =>
                    {
                        Pixel(c, x - rx - 0.2, y - 3, rx * 2 + 0.4, 1, 0xe0b850);
                        if (!Back)
                            Pixel(c, x + (Side ? 3.4 : -0.7), y - 3.4, 1.4, 1.6, 0x5ac0d8);
                    });
                    break;
                case HeadgearStyle.Crown:
                    Part(0x5a3a14, c =>
                    {
                        Pixel(c, x - rx + 0.4, y - 5.6, rx * 2 - 0.8, 2.2, 0xe0b850);
                        for (int i = 0; i < 4; i++)
                            Pixel(c, x - rx + 0.6 + i * 3.2, y - 8, 1.4, 2.6, i % 2 == 0 ? 0xf4d880 : 0xe0b850);
                        Pixel(c, x - 0.6, y - 5, 1.2, 1.2, 0xc03a44);
                    });
                    break;
                case HeadgearStyle.Bandana:
                    Part(mainLine, c =>
                    {
                        Shell(c, x, y - 0.4, rx + 0.8, ry + 0.9, main, (nx, ny) => ny < -0.3 + (Side ? -nx * 0.1 : 0));
                        for (int i = 0; i < 4; i++)
                            Pixel(c, x - 4 + i * 2.6, y - 4 + i % 2, 0.8, 0.8, main[4]);
                    });
                    if (Side || Back)
                        Part(mainLine, c => Limb(c, x - (Side ? rx : 0), y - 1.4, x - (Side ? rx + 3 : 1), y + 2 + _sway * 0.6, 1.8, main[1]));
                    break;
            }
        }

        private void Shell(PixelCanvas canvas, double x, double y, double rx, double ry, int[] ramp, Func<double, double, bool> covers)
        {
            for (int py = (int)Y(y - ry); py <= Y(y + ry); py++)
            {
                for (int px = (int)X(x - rx); px <= X(x + rx); px++)
                {
                    double nx = (px + 0.5 - X(x)) / (rx * _s);
                    double ny = (py + 0.5 - Y(y)) / (ry * _s);
                    if (nx * nx + ny * ny <= 1 && covers(nx, ny))
                        canvas.Set(px, py, PixelCanvas.Shade(ramp, 0.56 - ny * 0.34 - nx * 0.3));
                }
            }
        }

        // ---------- dodatki ----------

        private void CapeBack()
        {
            int[] ramp = PixelCanvas.Ramp(_figure.Accent);
            double drift = _sway * 0.9 - (_motion == Motion.Walk && Side ? 2.6 : 0);
            double half = Side ? 2.6 : Wide + 1.6;
            double cx = Side ? -Wide * 0.5 + _lean : 0;
            Part(Shadowed(_figure.Accent), c => c.Polygon((px, py) => PixelCanvas.Shade(ramp, (Back ? 0.66 : 0.4) - (px - X(cx - half)) / (half * 2 * _s) * 0.36 + ((int)((px - X(0)) / (2 * _s)) % 2 == 0 ? 0.08 : 0)),
                (X(cx - half * 0.7), Y(Shoulder + 0.4)), (X(cx + half * 0.7), Y(Shoulder + 0.4)), (X(cx + half + drift * 0.5), Y(-1.4)), (X(cx - half - 1 + drift), Y(-1.4 - Math.Abs(drift) * 0.4))));
        }

        private void ScarfPart()
        {
            int[] ramp = PixelCanvas.Ramp(_figure.Accent);
            int line = Shadowed(_figure.Accent);
            double y = Shoulder + 0.4;
            double wind = _sway * 1.2;
            // Końce szalika powiewają za postacią
            if (!Back || Side)
            {
                double from = Side ? -3 : 4;
                double way = Side ? -1 : 1;
                Part(line, c =>
                {
                    Limb(c, from + _lean, y, from + way * 4 + _lean, y - 0.6 + wind * 0.5, 2.4, ramp[2]);
                    Limb(c, from + way * 4 + _lean, y - 0.6 + wind * 0.5, from + way * 7.5 + _lean, y + 0.8 - wind, 2, ramp[1]);
                });
            }
            Part(line, c =>
            {
                Pixel(c, -Wide + 0.6 + _lean, y - 0.6, Wide * 2 - 1.2, 2.2, ramp[2]);
                Pixel(c, -Wide + 1.2 + _lean, y - 0.6, Wide, 0.8, ramp[3]);
            });
        }

        private void ShieldPart()
        {
            double x = Side ? 2.6 + _lean + (_motion == Motion.Walk ? _legA * 1.5 : 0) : Back ? Wide + 1.6 : -Wide - 1.6;
            double y = (_motion == Motion.Cast ? Shoulder + 3 : _offY - 0.8);
            double half = Side ? 2.9 : 3.7;
            int[] ramp = PixelCanvas.Ramp(_figure.Main);
            Part(Ink, c =>
            {
                (double, double)[] shape = [(X(x - half), Y(y - 4.2)), (X(x + half), Y(y - 4.2)), (X(x + half), Y(y + 1)), (X(x), Y(y + 5)), (X(x - half), Y(y + 1))];
                c.Polygon(PixelCanvas.Shade(PixelCanvas.Ramp(_figure.Metal), 0.7), shape);
                (double, double)[] inner = [(X(x - half + 1), Y(y - 3.2)), (X(x + half - 1), Y(y - 3.2)), (X(x + half - 1), Y(y + 0.6)), (X(x), Y(y + 3.6)), (X(x - half + 1), Y(y + 0.6))];
                c.Polygon((px, _) => Back ? 0x5a3c28 : px < X(x) ? ramp[3] : ramp[2], inner);
                if (!Back)
                    Pixel(c, x - 0.6, y - 2.4, 1.2, 4.4, _figure.Accent);
            });
        }

        private void TailPart()
        {
            int[] skin = Skin;
            double wag = _sway * 1.4;
            double from = Side ? -Wide * 0.6 : 0;
            double way = Side ? -1 : 0.8;
            Part(Shadowed(_figure.Skin), c =>
            {
                Limb(c, from, Hip, from + way * 4, Hip + 3, 2.2, skin[1]);
                Limb(c, from + way * 4, Hip + 3, from + way * 8, Hip + 1 + wag, 1.7, skin[1]);
                Limb(c, from + way * 8, Hip + 1 + wag, from + way * 9, Hip - 2 + wag, 1.3, skin[2]);
            });
        }

        private void Wings()
        {
            double flap = _motion is Motion.Walk or Motion.Idle ? _sway * 2.2 : _motion == Motion.Attack ? -2 : 0;
            int[] ramp = PixelCanvas.Ramp(_figure.WingColor);
            int line = Shadowed(_figure.WingColor);
            double top = Shoulder + 1;
            foreach (int side in Side ? new[] { -1 } : [-1, 1])
            {
                double b = side * 2 + _lean;
                if (_figure.Wings == 3)
                {
                    Part(line, c =>
                    {
                        c.Polygon(ramp[3], (X(b), Y(top)), (X(side * 12), Y(top - 9 - flap)), (X(side * 14), Y(top - 5 - flap)), (X(b), Y(top + 3)));
                        c.Polygon(ramp[2], (X(b), Y(top + 2)), (X(side * 11), Y(top + 4 + flap)), (X(side * 8), Y(top + 7 + flap)));
                    });
                    continue;
                }
                bool skin = _figure.Wings == 2;
                Part(line, c =>
                {
                    c.Polygon((px, py) => PixelCanvas.Shade(ramp, 0.62 - (py - Y(top - 10)) / (20 * _s) * 0.4 + (!skin && (int)((px - X(0)) / (2 * _s)) % 2 == 0 ? 0.14 : 0)),
                        (X(b), Y(top)), (X(side * 9), Y(top - 9 - flap)), (X(side * 16), Y(top - 6 - flap)), (X(side * 15), Y(top + 2 - flap * 0.5)), (X(side * 11), Y(top + (skin ? 0 : 5))), (X(side * 9), Y(top + 6)), (X(side * 6), Y(top + (skin ? 2 : 6))), (X(b), Y(top + 6)));
                    if (skin)
                    {
                        Limb(c, side * 9, top - 9 - flap, side * 11, top, 1, ramp[1]);
                        Limb(c, side * 9, top - 9 - flap, side * 6, top + 2, 1, ramp[1]);
                    }
                });
            }
        }

        // ---------- broń ----------

        private void Weapon(WeaponLook kind, double x, double y, double angle)
        {
            if (kind == WeaponLook.None)
                return;
            double cos = Math.Cos(angle);
            double sin = Math.Sin(angle);
            // Punkt w układzie broni: wzdłuż i w poprzek
            (double X, double Y) At(double along, double across) => (X(x + cos * along - sin * across), Y(y + sin * along + cos * across));
            void Stroke(PixelCanvas c, double a0, double b0, double a1, double b1, double thick, int color)
            {
                (double x0, double y0) = At(a0, b0);
                (double x1, double y1) = At(a1, b1);
                c.Line(x0, y0, x1, y1, color, Math.Max(1, (int)Math.Round(thick * _s)));
            }
            const int wood = 0x8a5a34;
            const int dark = 0x5a3a24;
            const int steel = 0xb8c2cc;
            const int shine = 0xeef2f6;
            Part(Ink, c =>
            {
                switch (kind)
                {
                    case WeaponLook.Sword:
                    case WeaponLook.Greatsword:
                    {
                        double length = kind == WeaponLook.Sword ? 13 : 17;
                        double thick = kind == WeaponLook.Sword ? 2 : 2.8;
                        Stroke(c, -2.4, 0, 0, 0, 1.4, dark);
                        Stroke(c, 1.6, 0, length, 0, thick, steel);
                        Stroke(c, 1.6, -thick * 0.25, length - 1, -thick * 0.25, 0.7, shine);
                        Stroke(c, 1.2, -2.6, 1.2, 2.6, 1.2, 0xd8a840);
                        break;
                    }
                    case WeaponLook.Dagger:
                        Stroke(c, -1.6, 0, 0, 0, 1.2, dark);
                        Stroke(c, 1, 0, 7, 0, 1.5, steel);
                        Stroke(c, 0.8, -1.6, 0.8, 1.6, 0.9, 0xd8a840);
                        break;
                    case WeaponLook.Axe:
                        Stroke(c, -3, 0, 11, 0, 1.4, wood);
                        c.Polygon((_, _) => steel, At(7.4, 0.5), At(6, 5.4), At(9.4, 6.4), At(12.6, 5), At(11.4, 0.5));
                        Stroke(c, 6.4, 5.6, 12.2, 5.4, 0.8, shine);
                        break;
                    case WeaponLook.Hammer:
                        Stroke(c, -3, 0, 11, 0, 1.4, wood);
                        Stroke(c, 10.4, -3.4, 10.4, 3.4, 3.6, 0x7a828e);
                        Stroke(c, 9.6, -3.4, 9.6, 3.4, 0.8, steel);
                        break;
                    case WeaponLook.Club:
                        Stroke(c, -2.4, 0, 5, 0, 1.6, dark);
                        Stroke(c, 5, 0, 11.6, 0, 3.4, wood);
                        Stroke(c, 6, -0.9, 11, -0.9, 0.8, 0xb07c4c);
                        break;
                    case WeaponLook.Flail:
                    {
                        Stroke(c, -3, 0, 7, 0, 1.4, wood);
                        Stroke(c, 7, 0, 10, 2.4, 0.7, 0x7a828e);
                        (double bx, double by) = At(11.6, 3.6);
                        c.Ball(bx, by, 2.6 * _s, 2.6 * _s, PixelCanvas.Ramp(0x7a828e), 0);
                        break;
                    }
                    case WeaponLook.Pick:
                        Stroke(c, -3, 0, 11, 0, 1.4, wood);
                        Stroke(c, 10, -1.4, 9, 5.6, 1.5, steel);
                        break;
                    case WeaponLook.Spear:
                        Stroke(c, -9, 0, 13, 0, 1.3, wood);
                        c.Polygon((_, _) => steel, At(12.6, -1.8), At(18.4, 0), At(12.6, 1.8));
                        break;
                    case WeaponLook.Polearm:
                        Stroke(c, -10, 0, 13, 0, 1.3, wood);
                        c.Polygon((_, _) => steel, At(11, 0.4), At(11, 4.4), At(15.6, 4), At(20, 0.6), At(12, -1));
                        break;
                    case WeaponLook.Staff:
                    {
                        Stroke(c, -9, 0, 11, 0, 1.6, wood);
                        (double gx, double gy) = At(12.6, 0);
                        c.Ball(gx, gy, 2.3 * _s, 2.3 * _s, PixelCanvas.Ramp(0x5ab8d8), 0, 0, 0.12);
                        break;
                    }
                    case WeaponLook.Torch:
                    {
                        Stroke(c, -3, 0, 7, 0, 1.6, wood);
                        (double fx, double fy) = At(9, 0);
                        c.Ball(fx, fy, 2.4 * _s, 3 * _s, [0xd8451e, 0xf5902c, 0xffe184], 0.2, _frame);
                        break;
                    }
                    case WeaponLook.Bow:
                    {
                        // Łuk stoi w poprzek kierunku strzału
                        double turn = _motion == Motion.Shoot ? 0 : Math.PI / 2;
                        double ca = Math.Cos(angle + turn);
                        double sa = Math.Sin(angle + turn);
                        (double, double) Bow(double along, double across) => (X(x + ca * along - sa * across), Y(y + sa * along + ca * across));
                        double pull = _motion == Motion.Shoot && !_released ? Math.Min(_frame, 3) * 1.7 : 0;
                        (double X, double Y)? last = null;
                        for (int i = -8; i <= 8; i++)
                        {
                            (double, double) point = Bow(2.4 - i * i / 14.0, i);
                            if (last != null)
                                c.Line(last.Value.X, last.Value.Y, point.Item1, point.Item2, Math.Abs(i) < 2 ? dark : wood, Math.Max(1, (int)Math.Round(1.5 * _s)));
                            last = point;
                        }
                        (double tx, double ty) = Bow(-2, -8);
                        (double mx, double my) = Bow(-2 - pull, 0);
                        (double ux, double uy) = Bow(-2, 8);
                        c.Line(tx, ty, mx, my, 0xd8d0c0);
                        c.Line(mx, my, ux, uy, 0xd8d0c0);
                        if (_motion == Motion.Shoot && !_released)
                        {
                            (double ax, double ay) = Bow(7 - pull, 0);
                            c.Line(mx, my, ax, ay, 0xc8a878);
                            c.Rect((int)ax, (int)ay, Math.Max(1, (int)(1.5 * _s)), Math.Max(1, (int)(1.5 * _s)), shine);
                        }
                        break;
                    }
                    case WeaponLook.Crossbow:
                        Stroke(c, -3, 0, 8, 0, 2, wood);
                        Stroke(c, 7, -5, 7.6, 5, 1.4, 0x7a828e);
                        Stroke(c, 7, -5, 2, 0, 0.6, 0xd8d0c0);
                        Stroke(c, 7.4, 5, 2, 0, 0.6, 0xd8d0c0);
                        break;
                    case WeaponLook.Sling:
                        Stroke(c, 0, 0, 7, 1.6, 0.8, 0xa88a5a);
                        Stroke(c, 7, 0.6, 8.6, 2, 2, 0x7a828e);
                        break;
                    case WeaponLook.Claws:
                        for (int i = -1; i <= 1; i++)
                            Stroke(c, 1, i * 1.3, 4.4, i * 1.9, 0.8, 0xe8dcc4);
                        break;
                }
            });
        }

        // Jasny ślad zamachu
        private void Smear()
        {
            if (Thrusts || _figure.Weapon == WeaponLook.None)
                return;
            double from = _frame == 2 ? -2.2 : -0.8;
            double to = _angle;
            double radius = _figure.Weapon is WeaponLook.Greatsword or WeaponLook.Polearm ? 16 : 13;
            double cx = _handX + _lean;
            for (double a = from; a < to; a += 0.02 / _s)
            {
                double t = (a - from) / Math.Max(0.01, to - from);
                for (double r = radius * (1 - 0.32 * t); r < radius; r += 0.5 / _s)
                    _canvas.Blend((int)X(cx + Math.Cos(a) * r), (int)Y(_handY + Math.Sin(a) * r), 0xf4f0e0, 0.25 + 0.55 * t);
            }
        }

        private void Glow()
        {
            double size = 3.4 * _glow;
            foreach (double hx in Side ? new[] { _handX + 2 } : [_handX, _offX])
            {
                double cx = X(Back ? -hx : hx);
                double cy = Y(_handY - 1.5);
                for (int y = (int)(cy - size * _s - 1); y <= cy + size * _s + 1; y++)
                {
                    for (int x = (int)(cx - size * _s - 1); x <= cx + size * _s + 1; x++)
                    {
                        double d = Math.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy)) / (size * _s);
                        if (d < 1)
                            _canvas.Blend(x, y, d < 0.45 ? 0xfff8dc : 0x78d0f0, d < 0.45 ? 1 : 0.75 - d * 0.4);
                    }
                }
            }
        }
    }
}
