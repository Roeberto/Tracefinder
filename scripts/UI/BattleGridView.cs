using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Tracefinder.Art;
using Tracefinder.Combat;
using Tracefinder.World;

namespace Tracefinder.UI
{
    // Mapa bitewna: malowane podłoże, na nim postacie i rekwizyty ułożone od najdalszych do najbliższych, a na wierzchu paski i liczby
    public partial class BattleGridView : Control
    {
        private const int MaxLights = 24;
        private const float MaxZoom = 4f;
        private static readonly Color Highlight = new(1f, 0.75f, 0.35f, 0.24f);
        private static readonly Color HighlightEdge = new(1f, 0.84f, 0.54f, 0.85f);
        private static readonly Color ActiveRing = new(1f, 0.75f, 0.35f);
        private static readonly Color PartyBar = new(0.5f, 0.8f, 0.36f);
        private static readonly Color EnemyBar = new(0.86f, 0.24f, 0.22f);

        private sealed record Standing(SpriteArt.Sprite Sprite, Vector2 Feet, string Kind);

        private readonly List<Standing> _standing = new();
        private ColorRect _ground;
        private Control _actors;
        private Control _overlay;
        private ShaderMaterial _groundMaterial;
        private ShaderMaterial _spriteMaterial;
        private Image _maskImage;
        private ImageTexture _maskTexture;
        private readonly List<GridPos> _visionFrom = new();
        private bool[,] _seen;
        private GridPos? _hover;
        private Encounter _encounter;

        // Przybliżenie 1 pokazuje całą mapę; _center to pole na środku ekranu
        private float _zoom = 1;
        private Vector2 _center;
        private Vector2 _wantedCenter;
        private float _arrival = 1;
        private bool _dragging;
        private Combatant _followed;

        public event Action<GridPos> CellClicked;
        public Location Location { get; set; }
        public HashSet<GridPos> Highlighted { get; } = new();
        // Pola, które obejmie zaklęcie rzucone tam, gdzie wskazuje mysz
        public Func<GridPos, IEnumerable<GridPos>> PreviewAt { get; set; }
        // GM widzi też zagrożenia, których drużyna nie wykryła
        public bool ShowHidden { get; set; }

        public Encounter Encounter
        {
            get => _encounter;
            set
            {
                if (_encounter != null)
                    _encounter.Performed -= OnPerformed;
                _encounter = value;
                _encounter.Performed += OnPerformed;
                TrackUnits();
                Build();
            }
        }

        private float FitCell => Mathf.Min(Size.X / _encounter.Grid.Width, Size.Y / _encounter.Grid.Height);
        private float CellSize => _encounter == null ? 0 : FitCell * _zoom * (0.45f + 0.55f * Mathf.SmoothStep(0, 1, _arrival));
        private Vector2 GridSize => new(_encounter.Grid.Width, _encounter.Grid.Height);
        private Vector2 Origin => (Size / 2 - Middle * CellSize).Round();

        // Środek widoku nie wychodzi poza mapę bardziej, niż trzeba
        private Vector2 Middle
        {
            get
            {
                Vector2 half = Size / CellSize / 2;
                Vector2 grid = GridSize;
                float x = half.X * 2 >= grid.X ? grid.X / 2 : Mathf.Clamp(_center.X, half.X, grid.X - half.X);
                float y = half.Y * 2 >= grid.Y ? grid.Y / 2 : Mathf.Clamp(_center.Y, half.Y, grid.Y - half.Y);
                return new Vector2(x, y);
            }
        }

        public override void _Ready()
        {
            Resized += PlaceGround;
            _actors = NewLayer(DrawActors);
            _overlay = NewLayer(DrawOverlay);
        }

        public override void _ExitTree()
        {
            if (_encounter != null)
                _encounter.Performed -= OnPerformed;
        }

        private Control NewLayer(Action draw)
        {
            Control layer = new() { MouseFilter = MouseFilterEnum.Ignore };
            layer.SetAnchorsPreset(LayoutPreset.FullRect);
            layer.Draw += draw;
            AddChild(layer);
            return layer;
        }

        private void PlaceGround()
        {
            if (_ground == null)
                return;
            _ground.Position = Origin;
            _ground.Size = GridSize * CellSize;
            _spriteMaterial.SetShaderParameter("origin", Origin);
            _spriteMaterial.SetShaderParameter("cell", CellSize);
            QueueRedraw();
        }

        // Kolor strefy według obrażeń albo rodzaju: przyjazne aury na zielono
        private static Color ZoneColor(ActiveZone zone)
        {
            string type = (zone.Zone?.Damage ?? zone.Spell.Damage).FirstOrDefault()?.Type;
            Color color = type switch
            {
                "fire" => new Color(1f, 0.4f, 0.1f),
                "cold" => new Color(0.5f, 0.8f, 1f),
                "acid" or "poison" => new Color(0.5f, 0.8f, 0.2f),
                "electricity" => new Color(0.6f, 0.6f, 1f),
                "void" => new Color(0.4f, 0.1f, 0.5f),
                _ when !zone.Spell.IsHostile => new Color(0.4f, 0.9f, 0.5f),
                _ => new Color(0.7f, 0.5f, 0.8f)
            };
            return new Color(color, zone.AuraFeet > 0 ? 0.12f : 0.25f);
        }

        // ---------- budowa mapy ----------

        private void Build()
        {
            BattleGrid grid = _encounter.Grid;
            Location ??= new Location(grid, Biome.Plains, 1, new List<GridPos>(), new List<GridPos>());
            _seen = new bool[grid.Width, grid.Height];
            _visionFrom.Clear();
            _center = _wantedCenter = GridSize / 2;
            _arrival = Animated ? 0 : 1;

            TileScene scene = BattleScene.Build(Location);
            _maskImage = Image.CreateEmpty(grid.Width, grid.Height, false, Image.Format.Rgba8);
            foreach (GridPos pos in grid.AllCells())
                _maskImage.SetPixel(pos.X, pos.Y, new Color(grid[pos] == TerrainType.Wall ? 1 : 0, 1, grid[pos] == TerrainType.Water ? 1 : 0));
            _maskTexture = ImageTexture.CreateFromImage(_maskImage);

            _standing.Clear();
            foreach (SceneProp prop in scene.Props.Where(p => !PropPainter.IsFlat(p.Kind)))
                _standing.Add(new Standing(SpriteArt.Prop(prop.Kind, prop.Variant), new Vector2((float)prop.X, (float)prop.Y), prop.Kind));

            Vector3[] lights = scene.Lights.Take(MaxLights).Select(l => new Vector3((float)l.X, (float)l.Y, (float)l.Radius)).ToArray();
            _groundMaterial = NewMaterial("pixel_ground", lights);
            _groundMaterial.SetShaderParameter("ground", SpriteArt.ToTexture(TerrainPainter.Paint(scene)));
            _spriteMaterial = NewMaterial("pixel_sprite", lights);
            _actors.Material = _spriteMaterial;

            _ground?.QueueFree();
            _ground = new ColorRect { ShowBehindParent = true, MouseFilter = MouseFilterEnum.Ignore, Material = _groundMaterial };
            AddChild(_ground);
            PlaceGround();
        }

        private ShaderMaterial NewMaterial(string shader, Vector3[] lights)
        {
            ShaderMaterial material = new() { Shader = GD.Load<Shader>($"res://resources/shaders/{shader}.gdshader") };
            material.SetShaderParameter("mask_map", _maskTexture);
            material.SetShaderParameter("grid_size", GridSize);
            material.SetShaderParameter("hidden_light", Location.Style == MapStyle.Outdoor ? 0.6f : 0.4f);
            material.SetShaderParameter("ambient", Location.Style switch
            {
                MapStyle.Hall => new Vector3(0.66f, 0.6f, 0.58f),
                MapStyle.Keep => new Vector3(0.5f, 0.5f, 0.62f),
                _ => new Vector3(0.94f, 0.92f, 0.96f)
            });
            material.SetShaderParameter("light_count", lights.Length);
            material.SetShaderParameter("lights", lights);
            return material;
        }

        // ---------- widzenie ----------

        private void UpdateVision()
        {
            // Drużyna widzi razem: pole jest odsłonięte, gdy widzi je ktokolwiek przytomny
            List<GridPos> viewers = _encounter.Combatants
                .Where(c => c.Side == Tracefinder.Combat.Side.Party && !c.IsOut)
                .SelectMany(c => c.Cells)
                .ToList();
            if (viewers.Count == 0 || viewers.SequenceEqual(_visionFrom))
                return;

            _visionFrom.Clear();
            _visionFrom.AddRange(viewers);
            BattleGrid grid = _encounter.Grid;
            foreach (GridPos pos in grid.AllCells())
            {
                bool seen = viewers.Any(from => pos == from || grid.HasLineOfSight(from, pos));
                _seen[pos.X, pos.Y] = seen;
                bool wall = grid[pos] == TerrainType.Wall;
                _maskImage.SetPixel(pos.X, pos.Y, new Color(wall ? 1 : 0, seen || wall ? 1 : 0, grid[pos] == TerrainType.Water ? 1 : 0));
            }
            _maskTexture.Update(_maskImage);
        }

        // ---------- rysowanie na ziemi ----------

        public override void _Draw()
        {
            if (_encounter == null)
                return;

            UpdateVision();
            _actors.QueueRedraw();
            _overlay.QueueRedraw();
            float cell = CellSize;
            Vector2 origin = Origin;
            Rect2 CellRect(GridPos pos) => new(origin + new Vector2(pos.X, pos.Y) * cell, new Vector2(cell, cell));

            foreach (ActiveZone zone in _encounter.Zones)
            {
                Color color = ZoneColor(zone);
                foreach (GridPos pos in _encounter.Grid.AllCells().Where(p => zone.Covers(p) && !_encounter.Grid.IsSolid(p)))
                    DrawRect(CellRect(pos), color);
            }

            foreach (Hazard hazard in _encounter.Hazards.Where(h => h.Found || ShowHidden))
                DrawHazard(hazard, cell, origin);

            foreach (GridPos pos in Highlighted)
            {
                DrawRect(CellRect(pos), Highlight);
                DrawRect(CellRect(pos).Grow(-1), HighlightEdge, false, 1);
            }

            if (_hover is GridPos target && PreviewAt != null)
            {
                foreach (GridPos pos in PreviewAt(target))
                    DrawRect(CellRect(pos), new Color(0.95f, 0.35f, 0.2f, 0.35f));
            }

            foreach (Combatant unit in _encounter.Combatants.Where(u => u.SwallowedBy == null))
                DrawShadow(unit, cell, origin);
        }

        // Cień i obwódka strony leżą płasko pod stopami
        private void DrawShadow(Combatant unit, float cell, Vector2 origin)
        {
            UnitView view = _views[unit];
            Vector2 feet = origin + FeetOf(unit, view) * cell;
            float half = cell * unit.Width * 0.42f;
            DrawSetTransform(feet - new Vector2(0, half * 0.12f), 0, new Vector2(1, 0.48f));
            DrawCircle(Vector2.Zero, half * 0.86f, new Color(0.04f, 0.04f, 0.1f, 0.34f));
            if (!view.Down)
            {
                DrawArc(Vector2.Zero, half, 0, Mathf.Tau, 36, new Color(unit.Side == Tracefinder.Combat.Side.Party ? PartyBar : EnemyBar, 0.8f), 2);
                if (unit == _encounter.Current)
                    DrawArc(Vector2.Zero, half * (1.12f + 0.05f * Mathf.Sin(_clock * 4)), 0, Mathf.Tau, 40, ActiveRing, 3.5f);
            }
            DrawSetTransform(Vector2.Zero, 0, Vector2.One);
        }

        // Obszar wyzwalania i znak na środku; rozbrojone są szare, a niewykryte widzi tylko GM
        private void DrawHazard(Hazard hazard, float cell, Vector2 origin)
        {
            Color color = hazard.Disabled || hazard.Fired && hazard.Data.Works && hazard.Data.Effect.Recharge == 0 && !hazard.Running ? new Color(0.6f, 0.6f, 0.6f)
                : hazard.Found ? new Color(0.95f, 0.45f, 0.1f) : new Color(0.7f, 0.35f, 0.95f);
            foreach (GridPos pos in hazard.Cells)
                DrawRect(new Rect2(origin + new Vector2(pos.X, pos.Y) * cell, new Vector2(cell, cell)), new Color(color, 0.16f));
            Rect2 own = new(origin + new Vector2(hazard.Position.X, hazard.Position.Y) * cell, new Vector2(cell, cell) * hazard.Width);
            DrawRect(own.Grow(-2), new Color(color, 0.22f));
            DrawRect(own.Grow(-2), color, false, 2);
            Vector2 center = own.GetCenter();
            float size = cell * 0.3f;
            Vector2[] triangle = [center + new Vector2(0, -size), center + new Vector2(size, size * 0.8f), center + new Vector2(-size, size * 0.8f)];
            DrawColoredPolygon(triangle, new Color(0.08f, 0.07f, 0.06f, 0.9f));
            DrawPolyline([.. triangle, triangle[0]], color, 2, true);
            DrawLine(center + new Vector2(0, -size * 0.35f), center + new Vector2(0, size * 0.25f), color, 2.5f);
            DrawCircle(center + new Vector2(0, size * 0.52f), 1.8f, color);
        }

        // ---------- napisy ----------

        private void DrawHover(float cell, Vector2 origin)
        {
            GridPos pos = _hover.Value;
            Rect2 rect = new(origin + new Vector2(pos.X, pos.Y) * cell, new Vector2(cell, cell));
            _overlay.DrawRect(rect, new Color(1, 1, 1, 0.5f), false, 1);

            Combatant unit = _encounter.PatientAt(pos);
            Hazard hazard = unit == null && _encounter.HazardAt(pos) is { } here && (here.Found || ShowHidden) ? here : null;
            if (unit == null && hazard == null)
                return;

            Font font = GetThemeDefaultFont();
            const int fontSize = 14;
            string text = hazard != null ? hazard.Name + (hazard.Disabled ? " (rozbrojone)" : hazard.Found ? "" : " (ukryte)") : $"{unit.Name}  {unit.Health.CurrentHp}/{unit.Health.MaxHp}";
            Vector2 textSize = font.GetStringSize(text, HorizontalAlignment.Left, -1, fontSize);
            Vector2 place = rect.Position + new Vector2((cell - textSize.X) / 2, -8);
            _overlay.DrawRect(new Rect2(place + new Vector2(-6, -textSize.Y), textSize + new Vector2(12, 6)), new Color(0.07f, 0.07f, 0.08f, 0.92f));
            _overlay.DrawString(font, place, text, HorizontalAlignment.Left, -1, fontSize, new Color(0.96f, 0.94f, 0.88f));
        }

        // ---------- mysz ----------

        public override void _GuiInput(InputEvent @event)
        {
            float cell = CellSize;
            if (_encounter == null || cell <= 0 || @event is not InputEventMouse mouse)
                return;

            Vector2 local = (mouse.Position - Origin) / cell;
            GridPos pos = new(Mathf.FloorToInt(local.X), Mathf.FloorToInt(local.Y));
            bool inside = _encounter.Grid.InBounds(pos);

            switch (@event)
            {
                case InputEventMouseMotion motion:
                    if (_dragging)
                    {
                        _center = _wantedCenter = Middle - motion.Relative / cell;
                        PlaceGround();
                    }
                    GridPos? hover = inside ? pos : null;
                    if (hover != _hover)
                    {
                        _hover = hover;
                        QueueRedraw();
                    }
                    break;
                case InputEventMouseButton { ButtonIndex: MouseButton.Middle or MouseButton.Right } drag:
                    _dragging = drag.Pressed;
                    break;
                case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelUp }:
                    ZoomBy(1.2f, mouse.Position);
                    break;
                case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelDown }:
                    ZoomBy(1 / 1.2f, mouse.Position);
                    break;
                case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } when inside:
                    CellClicked?.Invoke(pos);
                    break;
            }
        }

        // Pole pod kursorem zostaje pod kursorem
        private void ZoomBy(float factor, Vector2 mouse)
        {
            Vector2 under = (mouse - Origin) / CellSize;
            _arrival = 1;
            _zoom = Mathf.Clamp(_zoom * factor, 1, MaxZoom);
            _center = _wantedCenter = under - (mouse - Size / 2) / CellSize;
            _center = _wantedCenter = Middle;
            PlaceGround();
        }
    }
}
