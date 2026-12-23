using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using Tracefinder.Art;

namespace Tracefinder.UI
{
    // Namalowane klatki jako tekstury Godota, każda tworzona raz
    public static class SpriteArt
    {
        // Stopy liczone w pikselach rysunku
        public sealed record Sprite(Texture2D Texture, Vector2 Foot);

        private static readonly Dictionary<(Look, Facing, Motion, int), Sprite> Frames = new();
        private static readonly Dictionary<(string, int), Sprite> Props = new();
        private static readonly Dictionary<(Look, int), Texture2D> Portraits = new();

        public static ImageTexture ToTexture(PixelCanvas canvas)
        {
            return ImageTexture.CreateFromImage(Image.CreateFromData(canvas.Width, canvas.Height, false, Image.Format.Rgba8, canvas.Data));
        }

        private static Sprite ToSprite(SpriteFrame frame) => new(ToTexture(frame.Canvas), new Vector2(frame.FootX, frame.FootY));

        private static Sprite FromProp(PixelCanvas canvas) => new(ToTexture(canvas), new Vector2(canvas.Width / 2, canvas.Height));

        public static Sprite Frame(Look look, Facing facing, Motion motion, int frame)
        {
            if (!Frames.TryGetValue((look, facing, motion, frame), out Sprite sprite))
                Frames[(look, facing, motion, frame)] = sprite = ToSprite(Sprites.Frame(look, facing, motion, frame));
            return sprite;
        }

        public static Sprite Prop(string kind, int variant)
        {
            if (!Props.TryGetValue((kind, variant), out Sprite sprite))
                Props[(kind, variant)] = sprite = FromProp(PropPainter.Sprite(kind, variant));
            return sprite;
        }

        public static Texture2D Portrait(Look look, int size = 48)
        {
            if (!Portraits.TryGetValue((look, size), out Texture2D texture))
                Portraits[(look, size)] = texture = ToTexture(Sprites.Portrait(look, size));
            return texture;
        }

        // Klatki walki malują się w tle, zanim będą potrzebne
        public static void Prepare(IEnumerable<Look> looks)
        {
            List<Look> list = new(looks);
            Task.Run(() =>
            {
                foreach (Motion motion in new[] { Motion.Idle, Motion.Walk, Motion.Attack, Motion.Hurt, Motion.Death, Motion.Shoot, Motion.Cast })
                {
                    foreach (Look look in list)
                    {
                        foreach (Facing facing in look is Creature ? new[] { Facing.Right, Facing.Left } : [Facing.Right, Facing.Left, Facing.Down, Facing.Up])
                        {
                            for (int i = 0; i < FigurePainter.Frames(motion); i++)
                                Sprites.Frame(look, facing, motion, i);
                        }
                    }
                }
            });
        }
    }
}
