using System.Collections.Concurrent;
using System.Collections.Generic;
using Godot;
using Tracefinder.Art;
using Tracefinder.World;

namespace Tracefinder.UI
{
    // Namalowany świat ostatnio używanego ziarna i wspólne rysowanie nazw. Zostaje w pamięci między scenami, więc powrót z walki jest natychmiastowy.
    public static class WorldArt
    {
        private static readonly Color Ink = new(0.07f, 0.06f, 0.1f);
        private static readonly Color Paper = new(0.953f, 0.914f, 0.824f);
        private static readonly Color Panel = new(0.09f, 0.11f, 0.18f, 0.92f);

        private static int? _seed;
        private static Texture2D _world;
        private static TileScene _scene;

        public static bool Headless => DisplayServer.GetName() == "headless";
        public static ConcurrentDictionary<(int X, int Y), PixelCanvas> Painted { get; private set; } = new();
        public static Dictionary<(int X, int Y), Texture2D> Chunks { get; } = new();
        public static Font Font { get; } = new FontVariation { BaseFont = GD.Load<Font>("res://assets/fonts/Jersey20.ttf"), VariationEmbolden = 0.3f };
        public static ShaderMaterial Sharp { get; } = new() { Shader = GD.Load<Shader>("res://resources/shaders/pixel_sharp.gdshader") };

        private static void Use(Campaign campaign)
        {
            if (_seed == campaign.Seed)
                return;
            _seed = campaign.Seed;
            _world = null;
            _scene = null;
            // Nowy słownik, bo stare zadania mogą jeszcze kończyć fragmenty poprzedniego świata
            Painted = new();
            Chunks.Clear();
        }

        public static Texture2D World(Campaign campaign)
        {
            Use(campaign);
            return _world ??= Headless ? new PlaceholderTexture2D() : SpriteArt.ToTexture(WorldPainter.Paint(campaign.Map, campaign.Geography));
        }

        public static TileScene Scene(Campaign campaign)
        {
            Use(campaign);
            return _scene ??= WorldScene.Build(campaign.Map, campaign.Geography, campaign.Sites);
        }

        // Kolor miejsca według poziomu, jak w legendzie mapy: zielony, pomarańczowy, czerwony
        public static Color DangerColor(Site site) => site.Kind == SiteKind.Town ? new Color(1, 0.835f, 0.541f)
            : site.Level <= 3 ? new Color(0.725f, 0.843f, 0.486f)
            : site.Level <= 5 ? new Color(0.941f, 0.631f, 0.235f)
            : new Color(0.847f, 0.259f, 0.235f);

        private static string Spaced(string name) => string.Join("\u200a", name.ToUpper().ToCharArray());
        public static float RegionNameWidth(string name, int size) => Font.GetStringSize(Spaced(name), HorizontalAlignment.Left, -1, size).X;

        // Nazwa krainy: rozstrzelone litery z ciemnym obrysem
        public static void DrawRegionName(CanvasItem item, Vector2 center, string name, int size, float alpha)
        {
            string text = Spaced(name);
            Vector2 measured = Font.GetStringSize(text, HorizontalAlignment.Left, -1, size);
            Vector2 at = center + new Vector2(-measured.X / 2, size * 0.35f);
            item.DrawStringOutline(Font, at, text, HorizontalAlignment.Left, -1, size, size / 2, new Color(Ink, alpha));
            item.DrawString(Font, at, text, HorizontalAlignment.Left, -1, size, new Color(Paper, alpha));
        }

        public static float PlateWidth(string name, int size) => Font.GetStringSize(name, HorizontalAlignment.Left, -1, size).X + size * 1.9f;

        // Tabliczka miejsca; zwraca jej prostokąt, żeby dało się ją kliknąć
        public static Rect2 DrawPlate(CanvasItem item, Vector2 bottomCenter, string name, Color color, int size, bool faded)
        {
            Vector2 text = Font.GetStringSize(name, HorizontalAlignment.Left, -1, size);
            Rect2 box = new(bottomCenter - new Vector2(text.X / 2 + size * 0.95f, size * 1.5f), new Vector2(text.X + size * 1.5f, size * 1.5f));
            item.DrawRect(box.Grow(2), Ink);
            item.DrawRect(box, Panel);
            item.DrawRect(new Rect2(box.Position, new Vector2(size * 0.4f, box.Size.Y)), faded ? new Color(0.5f, 0.5f, 0.55f) : color);
            item.DrawString(Font, new Vector2(box.Position.X + size * 0.85f, box.End.Y - size * 0.42f), name, HorizontalAlignment.Left, -1, size, faded ? new Color(0.65f, 0.65f, 0.68f) : Paper);
            return box;
        }

        // Granica krainy po krawędziach pól
        public static void DrawBorder(CanvasItem item, Geography land, Region region, Vector2 origin, float cell, float width, Color color)
        {
            for (int y = region.Top; y <= region.Bottom; y++)
            {
                for (int x = region.Left; x <= region.Right; x++)
                {
                    if (land.RegionAt(x, y) != region)
                        continue;
                    Vector2 a = origin + new Vector2(x, y) * cell;
                    Vector2 b = a + new Vector2(cell, cell);
                    if (land.RegionAt(x, y - 1) != region) item.DrawLine(a, new Vector2(b.X, a.Y), color, width);
                    if (land.RegionAt(x, y + 1) != region) item.DrawLine(new Vector2(a.X, b.Y), b, color, width);
                    if (land.RegionAt(x - 1, y) != region) item.DrawLine(a, new Vector2(a.X, b.Y), color, width);
                    if (land.RegionAt(x + 1, y) != region) item.DrawLine(new Vector2(b.X, a.Y), b, color, width);
                }
            }
        }

        public static void DrawQuestMark(CanvasItem item, Vector2 center, float size)
        {
            Vector2[] diamond = [center + new Vector2(0, -size), center + new Vector2(size, 0), center + new Vector2(0, size), center + new Vector2(-size, 0)];
            item.DrawColoredPolygon(diamond, new Color(1, 0.75f, 0.35f));
            item.DrawPolyline([.. diamond, diamond[0]], Ink, Mathf.Max(size * 0.16f, 1));
            int letter = Mathf.Max((int)(size * 1.4f), 1);
            Vector2 text = Font.GetStringSize("!", HorizontalAlignment.Left, -1, letter);
            item.DrawString(Font, center + new Vector2(-text.X / 2, letter * 0.36f), "!", HorizontalAlignment.Left, -1, letter, Ink);
        }
    }
}
