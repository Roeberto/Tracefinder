using System.Collections.Generic;
using Godot;
using Tracefinder.Art;

namespace Tracefinder.UI
{
    // Ruszający się podgląd postaci albo potwora
    public partial class FigurePreview : Control
    {
        private static readonly Dictionary<Motion, float> Seconds = new()
        {
            [Motion.Idle] = 1.1f, [Motion.Walk] = 0.6f, [Motion.Attack] = 0.7f, [Motion.Shoot] = 0.7f, [Motion.Cast] = 0.8f, [Motion.Hurt] = 0.5f, [Motion.Death] = 1.4f
        };

        private Look _look;
        private float _time;
        private int _drawn = -1;

        // Ile pikseli ekranu ma piksel rysunku
        public int PixelSize { get; set; } = 6;
        public Facing Facing { get; set; } = Facing.Down;
        public Motion Motion { get; set; } = Motion.Idle;
        public bool Lawn { get; set; } = true;

        public Look Look
        {
            get => _look;
            set
            {
                _look = value;
                Redraw();
            }
        }

        public FigurePreview()
        {
            TextureFilter = TextureFilterEnum.Nearest;
            ClipContents = true;
            MouseFilter = MouseFilterEnum.Ignore;
        }

        public void Redraw()
        {
            _drawn = -1;
            QueueRedraw();
        }

        private int Frame
        {
            get
            {
                int count = FigurePainter.Frames(Motion);
                return Mathf.Min((int)(_time / Seconds[Motion] % 1 * count), count - 1);
            }
        }

        public override void _Process(double delta)
        {
            _time += (float)delta;
            if (_look != null && IsVisibleInTree() && Frame != _drawn)
                QueueRedraw();
        }

        public override void _Draw()
        {
            if (_look == null)
                return;
            _drawn = Frame;
            Vector2 feet = new(Mathf.Round(Size.X / 2), Mathf.Round(Size.Y - PixelSize * 7));
            if (Lawn)
            {
                DrawRect(new Rect2(Vector2.Zero, Size), new Color("2c3a34"));
                DrawRect(new Rect2(0, Size.Y * 0.62f, Size.X, Size.Y * 0.38f), new Color("4d613d"));
                DrawSetTransform(feet, 0, new Vector2(1, 0.4f));
                DrawCircle(Vector2.Zero, PixelSize * 9, new Color(0.06f, 0.07f, 0.1f, 0.4f));
                DrawSetTransform(Vector2.Zero, 0, Vector2.One);
            }
            SpriteArt.Sprite sprite = SpriteArt.Frame(_look, Facing, Motion, _drawn);
            DrawTextureRect(sprite.Texture, new Rect2(feet - sprite.Foot * PixelSize, sprite.Texture.GetSize() * PixelSize), false);
        }
    }
}
