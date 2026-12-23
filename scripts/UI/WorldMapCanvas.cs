using System;
using System.Linq;
using Godot;
using Tracefinder.Art;
using Tracefinder.World;

namespace Tracefinder.UI
{
    // Mapa świata w ramce: mała bez napisów, duża z krainami i miejscami, które da się przybliżyć kółkiem
    public partial class WorldMapCanvas : Control
    {
        private const float LabelCell = 12;
        private const float MaxZoom = 5;

        private float _zoom = 1;
        private Vector2 _middle;
        private Region _hovered;
        private WorldMap _map;

        // Pole wskazane przez GM-a
        public (int X, int Y)? Marked { get; set; }
        // Kliknięcie krainy przybliża ją, a ponowne oddala
        public bool ZoomOnClick { get; set; }
        public event Action<int, int> CellClicked;
        public event Action<int, int> CellHovered;
        public Campaign Campaign { get; set; }

        public WorldMap Map
        {
            get => _map;
            set
            {
                _map = value;
                _zoom = 1;
                _hovered = null;
            }
        }

        public static string NameFor(Biome biome)
        {
            switch (biome)
            {
                case Biome.Water:
                    return "Woda";
                case Biome.Plains:
                    return "Równina";
                case Biome.Forest:
                    return "Las";
                case Biome.Mountains:
                    return "Góry";
                default:
                    return "Ruiny";
            }
        }

        private float BaseCell => Map == null ? 0 : Mathf.Min(Size.X / Map.Width, Size.Y / Map.Height);
        private float CellSize => BaseCell * _zoom;
        private Vector2 MapSize => new Vector2(Map.Width, Map.Height) * CellSize;

        private Vector2 Origin
        {
            get
            {
                if (_zoom <= 1)
                    return (Size - MapSize) / 2;
                Vector2 at = Size / 2 - _middle * CellSize;
                return new Vector2(Fit(at.X, Size.X, MapSize.X), Fit(at.Y, Size.Y, MapSize.Y));
            }
        }

        private static float Fit(float at, float view, float map) => map <= view ? (view - map) / 2 : Mathf.Clamp(at, view - map, 0);

        public override void _Ready()
        {
            ClipContents = true;
            Resized += QueueRedraw;
        }

        public override void _Draw()
        {
            if (Map == null || Campaign == null)
                return;

            float cell = CellSize;
            Vector2 origin = Origin;
            bool large = BaseCell >= LabelCell;
            DrawTextureRect(WorldArt.World(Campaign), new Rect2(origin, MapSize), false);
            if (large && _hovered != null)
                WorldArt.DrawBorder(this, Campaign.Geography, _hovered, origin, cell, 2, new Color(1, 0.84f, 0.54f, 0.8f));
            foreach (Site site in Campaign.Sites.OrderBy(s => s.Y))
                DrawSite(site, origin, cell, large);
            if (large)
            {
                foreach (Region region in Campaign.Geography.Regions)
                {
                    Vector2 at = origin + new Vector2(region.X + 0.5f, region.Y + 0.5f) * cell;
                    float half = WorldArt.RegionNameWidth(region.Name, 24) / 2 + 6;
                    at.X = Math.Clamp(at.X, origin.X + half, origin.X + MapSize.X - half);
                    WorldArt.DrawRegionName(this, at, region.Name, 24, 1);
                }
                foreach (Site site in Campaign.Sites)
                {
                    Vector2 at = origin + new Vector2(site.X + 0.5f, Math.Max(site.Y - 1.3f, 1.4f)) * cell;
                    float half = WorldArt.PlateWidth(site.Name, 20) / 2;
                    at.X = Math.Clamp(at.X, origin.X + half, origin.X + MapSize.X - half);
                    WorldArt.DrawPlate(this, at, site.Name, WorldArt.DangerColor(site), 20, Campaign.IsCleared(site));
                }
            }
            foreach (Quest quest in Campaign.Quests)
                WorldArt.DrawQuestMark(this, origin + new Vector2(quest.X + 0.5f, quest.Y + 0.5f) * cell, large ? 13 : 7);

            Vector2 hero = origin + new Vector2(Campaign.X + 0.5f, Campaign.Y + 0.5f) * cell;
            DrawArc(hero, large ? 16 : 7, 0, Mathf.Tau, 24, new Color(1, 1, 1), 2);
            if (Marked is (int markedX, int markedY))
                DrawRect(new Rect2(origin + new Vector2(markedX, markedY) * cell, new Vector2(cell, cell)).Grow(3), new Color(1, 0.3f, 0.9f), false, 3);
        }

        private void DrawSite(Site site, Vector2 origin, float cell, bool large)
        {
            Vector2 center = origin + new Vector2(site.X + 0.5f, site.Y + 0.5f) * cell;
            bool cleared = Campaign.IsCleared(site);
            if (!large)
            {
                DrawCircle(center, 5, new Color(0.07f, 0.06f, 0.1f));
                DrawCircle(center, 3.5f, cleared ? new Color(0.55f, 0.55f, 0.55f) : WorldArt.DangerColor(site));
                return;
            }
            SpriteArt.Sprite mark = SpriteArt.Prop(WorldScene.MarkFor(site), 0);
            float scale = cell / WorldPainter.Cell;
            Vector2 corner = center + new Vector2(0, cell * 0.35f) - mark.Foot * scale;
            // Miejsce na skraju świata nie może wystawać poza mapę
            corner.Y = Math.Max(corner.Y, origin.Y);
            DrawTextureRect(mark.Texture, new Rect2(corner, mark.Texture.GetSize() * scale), false, cleared ? new Color(0.55f, 0.55f, 0.55f) : new Color(1, 1, 1));
        }

        public override void _GuiInput(InputEvent @event)
        {
            if (Map == null || CellSize <= 0 || @event is not InputEventMouse mouse)
                return;

            Vector2 local = (mouse.Position - Origin) / CellSize;
            if (@event is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown } wheel)
            {
                float wanted = Mathf.Clamp(_zoom * (wheel.ButtonIndex == MouseButton.WheelUp ? 1.25f : 0.8f), 1, MaxZoom);
                // Pole pod kursorem zostaje pod kursorem
                _middle = local + (Size / 2 - mouse.Position) / (BaseCell * wanted);
                _zoom = wanted;
                QueueRedraw();
                AcceptEvent();
                return;
            }
            int x = Mathf.FloorToInt(local.X);
            int y = Mathf.FloorToInt(local.Y);
            if (!Map.Inside(x, y))
                return;

            if (@event is InputEventMouseMotion)
            {
                Region under = Campaign?.Geography.RegionAt(x, y);
                if (under != _hovered)
                    QueueRedraw();
                _hovered = under;
                CellHovered?.Invoke(x, y);
            }
            else if (@event is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
            {
                CellClicked?.Invoke(x, y);
                if (ZoomOnClick)
                    ToggleRegion(Campaign?.Geography.RegionAt(x, y));
            }
        }

        public void ToggleRegion(Region region)
        {
            if (_zoom > 1.05f || region == null)
                _zoom = 1;
            else
            {
                _middle = new Vector2(region.Left + region.Right + 1, region.Top + region.Bottom + 1) / 2;
                _zoom = Mathf.Clamp(Mathf.Min(Size.X / (region.Right - region.Left + 3), Size.Y / (region.Bottom - region.Top + 3)) / BaseCell, 1.3f, MaxZoom);
            }
            QueueRedraw();
        }
    }
}
