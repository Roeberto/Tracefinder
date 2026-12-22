using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Tracefinder.Character;
using Tracefinder.Combat;
using Tracefinder.World;

namespace Tracefinder.UI
{
    // Mapa bitewna w stylu stołu wirtualnego: malowane podłoże z shadera, a na nim rekwizyty, ściany i żetony
    public partial class BattleGridView : Control
    {
        private const float TokenScale = 1.45f;
        private const float BossScale = 1.9f;
        private static readonly Color Highlight = new(0.98f, 0.82f, 0.36f, 0.3f);
        private static readonly Color HighlightEdge = new(1f, 0.86f, 0.42f, 0.9f);
        private static readonly Color WallDark = new(0.03f, 0.03f, 0.03f);
        private static readonly Color WallLine = new(0.93f, 0.9f, 0.76f);
        private static readonly Color ActiveRing = new(1f, 0.62f, 0.14f);
        private static readonly Color PartyBar = new(0.32f, 0.82f, 0.36f);
        private static readonly Color EnemyBar = new(0.86f, 0.24f, 0.22f);

        private record Decor(Texture2D Texture, Vector2 Center, float Size, float Angle, bool Above);

        private readonly List<Decor> _decor = new();
        private readonly List<Vector3> _lights = new();
        private ColorRect _ground;
        private ShaderMaterial _material;
        private Image _maskImage;
        private ImageTexture _maskTexture;
        private readonly List<GridPos> _visionFrom = new();
        private bool[,] _seen;
        private GridPos? _hover;
        private Encounter _encounter;
        private FastNoiseLite _patches;

        // Żeton dogania prawdziwą pozycję pole po polu, a zmiana HP pokazuje liczbę nad jednostką
        private const float TokenSpeed = 11f;
        private const float FloaterSeconds = 1.1f;
        private const float FlashSeconds = 0.3f;
        private record Floater(Combatant Unit, string Text, Color Color) { public float Age { get; set; } }
        private readonly Dictionary<Combatant, Vector2> _shown = new();
        private readonly Dictionary<Combatant, Queue<GridPos>> _path = new();
        private readonly Dictionary<Combatant, int> _shownHp = new();
        private readonly Dictionary<Combatant, float> _flash = new();
        private readonly List<Floater> _floaters = new();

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
                _encounter = value;
                TrackUnits();
                Build();
            }
        }

        private float CellSize => _encounter == null
            ? 0
            : Mathf.Min(Size.X / _encounter.Grid.Width, Size.Y / _encounter.Grid.Height);

        private Vector2 Origin => (Size - new Vector2(_encounter.Grid.Width, _encounter.Grid.Height) * CellSize) / 2;

        public override void _Ready()
        {
            Resized += OnResized;
        }

        private void OnResized()
        {
            if (_ground != null)
            {
                _ground.Position = Origin;
                _ground.Size = new Vector2(_encounter.Grid.Width, _encounter.Grid.Height) * CellSize;
            }
            QueueRedraw();
        }

        // ---------- animacje ----------

        // Wołane też po przywołaniu istoty w trakcie walki
        public void TrackUnits()
        {
            foreach (Combatant unit in _encounter.Combatants.Where(c => !_shown.ContainsKey(c)))
            {
                Queue<GridPos> path = new();
                _shown[unit] = new Vector2(unit.Position.X, unit.Position.Y);
                _path[unit] = path;
                _shownHp[unit] = unit.Health.CurrentHp;
                unit.Moved += path.Enqueue;
            }
        }

        public override void _Process(double delta)
        {
            if (_encounter == null)
                return;

            float step = (float)delta;
            bool changed = _floaters.Count > 0 || _flash.Count > 0;
            foreach (Combatant unit in _encounter.Combatants)
            {
                changed |= MoveToken(unit, step * TokenSpeed);
                int difference = unit.Health.CurrentHp - _shownHp[unit];
                if (difference == 0)
                    continue;
                _shownHp[unit] = unit.Health.CurrentHp;
                _floaters.Add(new Floater(unit, difference > 0 ? $"+{difference}" : difference.ToString(), difference > 0 ? PartyBar : new Color(1f, 0.36f, 0.3f)));
                if (difference < 0)
                    _flash[unit] = FlashSeconds;
                changed = true;
            }

            foreach (Floater floater in _floaters)
                floater.Age += step;
            _floaters.RemoveAll(f => f.Age >= FloaterSeconds);
            foreach (Combatant unit in _flash.Keys.ToList())
            {
                _flash[unit] -= step;
                if (_flash[unit] <= 0)
                    _flash.Remove(unit);
            }
            if (changed)
                QueueRedraw();
        }

        private bool MoveToken(Combatant unit, float distance)
        {
            Queue<GridPos> path = _path[unit];
            if (path.Count == 0)
                return false;

            while (path.Count > 0 && distance > 0)
            {
                Vector2 next = new(path.Peek().X, path.Peek().Y);
                float gap = _shown[unit].DistanceTo(next);
                _shown[unit] = _shown[unit].MoveToward(next, distance);
                if (gap > distance)
                    break;
                distance -= gap;
                path.Dequeue();
            }
            return true;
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

        private void DrawFloaters(float cell, Vector2 origin)
        {
            Font font = GetThemeDefaultFont();
            int fontSize = Mathf.Max((int)(cell * 0.5f), 16);
            // Kilka liczb nad tą samą jednostką układa się jedna nad drugą
            Dictionary<Combatant, int> stacked = new();
            for (int i = _floaters.Count - 1; i >= 0; i--)
            {
                Floater floater = _floaters[i];
                int row = stacked.GetValueOrDefault(floater.Unit);
                stacked[floater.Unit] = row + 1;
                float progress = floater.Age / FloaterSeconds;
                float alpha = Mathf.Clamp((1 - progress) * 2.5f, 0, 1);
                float width = font.GetStringSize(floater.Text, HorizontalAlignment.Left, -1, fontSize).X;
                Vector2 place = origin + (_shown[floater.Unit] + new Vector2(0.5f * floater.Unit.Width, 0.1f - 0.7f * progress - 0.5f * row)) * cell - new Vector2(width / 2, 0);
                DrawStringOutline(font, place, floater.Text, HorizontalAlignment.Left, -1, fontSize, 6, new Color(0, 0, 0, alpha));
                DrawString(font, place, floater.Text, HorizontalAlignment.Left, -1, fontSize, new Color(floater.Color, alpha));
            }
        }

        // ---------- budowa mapy ----------

        private void Build()
        {
            BattleGrid grid = _encounter.Grid;
            Location ??= new Location(grid, Biome.Plains, 1, new List<GridPos>(), new List<GridPos>());
            RandomNumberGenerator random = new() { Seed = (ulong)(uint)Location.Seed };
            _seen = new bool[grid.Width, grid.Height];

            bool interior = Location.Style != MapStyle.Outdoor;
            Image ids = MapArt.NewIdImage(grid.Width, grid.Height);
            _maskImage = Image.CreateEmpty(grid.Width, grid.Height, false, Image.Format.Rgba8);
            _patches = MapArt.NewPatchNoise(Location.Seed);
            foreach (GridPos pos in grid.AllCells())
            {
                MapArt.SetId(ids, pos.X, pos.Y, MaterialFor(pos));
                _maskImage.SetPixel(pos.X, pos.Y, new Color(grid[pos] == TerrainType.Wall ? 1 : 0, 1, 0));
            }
            _maskTexture = ImageTexture.CreateFromImage(_maskImage);

            BuildDecor(random);

            _material = MapArt.NewGroundMaterial();
            _material.SetShaderParameter("id_map", ImageTexture.CreateFromImage(ids));
            _material.SetShaderParameter("mask_map", _maskTexture);
            _material.SetShaderParameter("grid_size", new Vector2(grid.Width, grid.Height));
            _material.SetShaderParameter("warp", interior ? 0.0f : 0.85f);
            _material.SetShaderParameter("grid_alpha", 0.22f);
            _material.SetShaderParameter("wall_shadow", interior ? 0.72f : 0.5f);
            _material.SetShaderParameter("hidden_light", interior ? 0.4f : 0.62f);
            _material.SetShaderParameter("ambient", AmbientFor());
            _material.SetShaderParameter("light_count", Mathf.Min(_lights.Count, 12));
            _material.SetShaderParameter("lights", _lights.Take(12).ToArray());

            _ground?.QueueFree();
            _ground = new ColorRect
            {
                ShowBehindParent = true,
                MouseFilter = MouseFilterEnum.Ignore,
                Material = _material,
                Position = Origin,
                Size = new Vector2(grid.Width, grid.Height) * CellSize
            };
            AddChild(_ground);
        }

        private Vector3 AmbientFor()
        {
            switch (Location.Style)
            {
                case MapStyle.Hall:
                    return new Vector3(0.62f, 0.56f, 0.5f);
                case MapStyle.Keep:
                    return new Vector3(0.42f, 0.42f, 0.5f);
                default:
                    return new Vector3(0.92f, 0.92f, 0.88f);
            }
        }

        private bool InRoom(GridPos pos)
        {
            return Location.Rooms != null && Location.Rooms.Any(r => pos.X >= r.X && pos.Y >= r.Y && pos.X < r.X + r.Width && pos.Y < r.Y + r.Height);
        }

        private int MaterialFor(GridPos pos)
        {
            TerrainType terrain = _encounter.Grid[pos];
            if (terrain == TerrainType.Water)
                return MapArt.MatWater;

            if (Location.Style == MapStyle.Hall)
                return terrain == TerrainType.Wall ? MapArt.MatWall : MapArt.MatWood;
            if (Location.Style == MapStyle.Keep)
                return terrain == TerrainType.Wall ? MapArt.MatWall : InRoom(pos) ? MapArt.MatStone : MapArt.MatKeep;

            if (terrain == TerrainType.Wall)
                return Location.Biome == Biome.Settlement ? MapArt.MatWall : MapArt.MatRock;
            if (InRoom(pos))
                return MapArt.MatWood;
            if (terrain == TerrainType.Difficult)
                return Location.Biome == Biome.Mountains ? MapArt.MatDirt : MapArt.MatMud;

            float patch = _patches.GetNoise2D(pos.X, pos.Y);
            switch (Location.Biome)
            {
                case Biome.Mountains:
                    return patch > 0.3f ? MapArt.MatDirt : MapArt.MatRock;
                case Biome.Settlement:
                    return patch > -0.1f ? MapArt.MatDirt : MapArt.MatGrass;
                default:
                    return patch > 0.3f ? MapArt.MatDirt : MapArt.MatGrass;
            }
        }

        private void AddDecor(string name, float x, float y, float size, float angle = 0, bool above = false)
        {
            Texture2D texture = MapArt.Prop(name);
            if (texture != null)
                _decor.Add(new Decor(texture, new Vector2(x, y), size, angle, above));
        }

        private void BuildDecor(RandomNumberGenerator random)
        {
            _decor.Clear();
            _lights.Clear();
            BattleGrid grid = _encounter.Grid;
            float RandomAngle() => random.RandfRange(0, Mathf.Tau);

            // Dywany najpierw, żeby meble stały na nich, a nie pod nimi
            if (Location.Rooms != null)
            {
                foreach (MapRoom room in Location.Rooms)
                    RoomDecor(room, random);
            }
            if (Location.Style != MapStyle.Outdoor)
                HallDecor();

            foreach (GridPos pos in grid.AllCells())
            {
                float cx = pos.X + 0.5f;
                float cy = pos.Y + 0.5f;
                switch (grid[pos])
                {
                    case TerrainType.Pillar:
                        PillarDecor(cx, cy, random);
                        break;
                    case TerrainType.Difficult:
                        DifficultDecor(cx, cy, random);
                        break;
                    case TerrainType.Water:
                        if (random.Randf() < 0.08f)
                            AddDecor("prop_reeds", cx, cy, 1.1f, RandomAngle());
                        break;
                    case TerrainType.Floor:
                        if (Location.Style == MapStyle.Outdoor && !InRoom(pos) && random.Randf() < 0.05f)
                            AddDecor(Location.Biome == Biome.Mountains ? "prop_rubble" : "prop_reeds", cx, cy, 0.9f, RandomAngle());
                        break;
                }
            }
        }

        private void PillarDecor(float x, float y, RandomNumberGenerator random)
        {
            GridPos cell = new(Mathf.FloorToInt(x), Mathf.FloorToInt(y));
            if (Location.Hearths != null && Location.Hearths.Contains(cell))
            {
                AddDecor("prop_hearth", x, y, 1.5f);
                _lights.Add(new Vector3(x, y, 7f));
                return;
            }
            if (InRoom(cell))
            {
                string[] furniture = { "prop_barrel", "prop_crate", "prop_bed" };
                AddDecor(furniture[random.RandiRange(0, 2)], x, y, 1f, random.RandfRange(-0.2f, 0.2f));
                return;
            }

            switch (Location.Style)
            {
                case MapStyle.Hall:
                    AddDecor(random.Randf() < 0.7f ? "prop_table" : "prop_barrel", x, y, 1.15f, random.Randf() < 0.5f ? 0 : Mathf.Pi / 2);
                    return;
                case MapStyle.Keep:
                    AddDecor("prop_column", x, y, 1.1f);
                    return;
            }

            switch (Location.Biome)
            {
                case Biome.Forest:
                    AddDecor($"prop_tree{random.RandiRange(0, 3)}", x, y, random.RandfRange(1.5f, 2.1f), random.RandfRange(0, Mathf.Tau), true);
                    return;
                case Biome.Mountains:
                    AddDecor($"prop_rock{random.RandiRange(0, 2)}", x, y, 1.3f, random.RandfRange(0, Mathf.Tau));
                    return;
                case Biome.Settlement:
                    AddDecor(random.Randf() < 0.5f ? "prop_barrel" : "prop_crate", x, y, 0.95f, random.RandfRange(-0.4f, 0.4f));
                    return;
                default:
                    AddDecor(random.Randf() < 0.5f ? "prop_tree1" : "prop_rock1", x, y, 1.3f, random.RandfRange(0, Mathf.Tau));
                    return;
            }
        }

        private void DifficultDecor(float x, float y, RandomNumberGenerator random)
        {
            string name;
            switch (Location.Style)
            {
                case MapStyle.Hall:
                    name = "prop_debris";
                    break;
                case MapStyle.Keep:
                    name = "prop_rubble";
                    break;
                default:
                    name = Location.Biome == Biome.Mountains ? "prop_rubble" : Location.Biome == Biome.Forest ? "prop_bush" : "prop_reeds";
                    break;
            }
            if (random.Randf() < 0.6f)
                AddDecor(name, x, y, 1.05f, random.RandfRange(0, Mathf.Tau));
        }

        private void RoomDecor(MapRoom room, RandomNumberGenerator random)
        {
            if (room.Width < 2 || room.Height < 2)
                return;

            float cx = room.X + room.Width / 2f;
            float cy = room.Y + room.Height / 2f;
            if (random.Randf() < 0.6f)
                AddDecor(random.Randf() < 0.5f ? "prop_rug0" : "prop_rug1", cx, cy, Mathf.Min(room.Width, 3));
            _lights.Add(new Vector3(cx, cy, 3.6f));
        }

        private void HallDecor()
        {
            BattleGrid grid = _encounter.Grid;
            float midY = grid.Height / 2f;
            AddDecor(Location.Style == MapStyle.Hall ? "prop_rug0" : "prop_rug1", grid.Width / 2f, midY, 5.5f);
            _lights.Add(new Vector3(2.5f, midY, 5f));
            _lights.Add(new Vector3(grid.Width - 2.5f, midY, 5f));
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
                _maskImage.SetPixel(pos.X, pos.Y, new Color(wall ? 1 : 0, seen || wall ? 1 : 0, 0));
            }
            _maskTexture.Update(_maskImage);
        }

        // ---------- rysowanie ----------

        public override void _Draw()
        {
            if (_encounter == null)
                return;

            UpdateVision();
            float cell = CellSize;
            Vector2 origin = Origin;

            foreach (Decor decor in _decor.Where(d => !d.Above))
                DrawDecor(decor, cell, origin);

            DrawWalls(cell, origin);

            foreach (ActiveZone zone in _encounter.Zones)
            {
                Color color = ZoneColor(zone);
                foreach (GridPos pos in _encounter.Grid.AllCells().Where(p => zone.Covers(p) && !_encounter.Grid.IsSolid(p)))
                    DrawRect(new Rect2(origin + new Vector2(pos.X, pos.Y) * cell, new Vector2(cell, cell)), color);
            }

            foreach (Hazard hazard in _encounter.Hazards.Where(h => h.Found || ShowHidden))
                DrawHazard(hazard, cell, origin);

            foreach (GridPos pos in Highlighted)
            {
                Rect2 rect = new(origin + new Vector2(pos.X, pos.Y) * cell, new Vector2(cell, cell));
                DrawRect(rect, Highlight);
                DrawRect(rect, HighlightEdge, false, 1);
            }

            if (_hover is GridPos target && PreviewAt != null)
            {
                foreach (GridPos pos in PreviewAt(target))
                    DrawRect(new Rect2(origin + new Vector2(pos.X, pos.Y) * cell, new Vector2(cell, cell)), new Color(0.95f, 0.35f, 0.2f, 0.35f));
            }

            foreach (Combatant unit in _encounter.Combatants.OrderBy(c => c.IsOut ? 0 : 1))
                DrawUnit(unit, cell, origin);

            foreach (Decor decor in _decor.Where(d => d.Above))
                DrawDecor(decor, cell, origin);

            DrawFloaters(cell, origin);
            if (_hover.HasValue)
                DrawHover(cell, origin);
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

        private void DrawDecor(Decor decor, float cell, Vector2 origin)
        {
            float size = decor.Size * cell;
            DrawSetTransform(origin + decor.Center * cell, decor.Angle, Vector2.One);
            DrawTextureRect(decor.Texture, new Rect2(-size / 2, -size / 2, size, size), false);
            DrawSetTransform(Vector2.Zero, 0, Vector2.One);
        }

        // Linia ściany jak na stole wirtualnym: gruba czarna z jasnym środkiem, wzdłuż granic pól
        private void DrawWalls(float cell, Vector2 origin)
        {
            BattleGrid grid = _encounter.Grid;
            List<(Vector2 A, Vector2 B)> edges = new();
            foreach (GridPos pos in grid.AllCells())
            {
                if (grid[pos] != TerrainType.Wall)
                    continue;
                Vector2 tl = origin + new Vector2(pos.X, pos.Y) * cell;
                Vector2 tr = tl + new Vector2(cell, 0);
                Vector2 bl = tl + new Vector2(0, cell);
                Vector2 br = tl + new Vector2(cell, cell);
                if (IsOpen(pos.X, pos.Y - 1)) edges.Add((tl, tr));
                if (IsOpen(pos.X, pos.Y + 1)) edges.Add((bl, br));
                if (IsOpen(pos.X - 1, pos.Y)) edges.Add((tl, bl));
                if (IsOpen(pos.X + 1, pos.Y)) edges.Add((tr, br));
            }

            bool drawn = Location.Style != MapStyle.Outdoor || Location.Biome == Biome.Settlement;
            if (!drawn)
                return;
            foreach ((Vector2 a, Vector2 b) in edges)
                DrawLine(a, b, WallDark, 5);
            foreach ((Vector2 a, Vector2 b) in edges)
                DrawLine(a, b, WallLine, 1.6f);
        }

        private bool IsOpen(int x, int y)
        {
            GridPos pos = new(x, y);
            return _encounter.Grid.InBounds(pos) && _encounter.Grid[pos] != TerrainType.Wall;
        }

        // Bok żetonu w polach: duże stwory wypełniają swój kwadrat, a małe są tylko trochę większe od pola
        private static float ScaleOf(Combatant unit) => unit.Width > 1 ? unit.Width * 1.15f : unit.UsesManeuvers ? BossScale : unit.Size switch
        {
            CreatureSize.Tiny => 1.0f,
            CreatureSize.Small => 1.25f,
            _ => TokenScale
        };

        private void DrawUnit(Combatant unit, float cell, Vector2 origin)
        {
            // Połkniętego nie widać
            if (unit.SwallowedBy != null)
                return;
            Vector2 center = origin + (_shown[unit] + new Vector2(0.5f, 0.5f) * unit.Width) * cell;
            float size = cell * ScaleOf(unit);
            // Obwódka i pasek życia rosną razem z zajętym kwadratem
            float space = cell * unit.Width;
            Texture2D token = MapArt.Token(unit.Token);

            // Obwódka strony, żeby ciemny żeton nie ginął na ciemnej podłodze
            if (!unit.IsOut)
            {
                Color side = unit.Side == Tracefinder.Combat.Side.Party ? PartyBar : EnemyBar;
                DrawArc(center, space * 0.46f, 0, Mathf.Tau, 40, new Color(side, 0.85f), 1.5f, true);
            }

            if (unit == _encounter.Current && !unit.IsOut)
            {
                DrawArc(center, space * 0.52f, 0, Mathf.Tau, 48, new Color(0, 0, 0, 0.6f), 5, true);
                DrawArc(center, space * 0.52f, 0, Mathf.Tau, 48, ActiveRing, 2.5f, true);
            }

            bool visible = unit.Cells.Any(p => _seen[p.X, p.Y]);
            Color tint = unit.IsOut ? new Color(0.42f, 0.36f, 0.36f, 0.75f) : visible ? new Color(1, 1, 1) : new Color(0.62f, 0.62f, 0.68f);
            if (_flash.TryGetValue(unit, out float flash))
                tint = tint.Lerp(new Color(1f, 0.25f, 0.2f, tint.A), flash / FlashSeconds);
            // Powalony żeton leży bokiem, żeby odróżnić go od stojących bez dodatkowych zasobów.
            DrawSetTransform(center, Facing(unit) + (unit.IsProne ? Mathf.Pi / 2 : 0), Vector2.One);
            DrawTextureRect(token, new Rect2(-size / 2, -size / 2, size, size), false, tint);
            DrawSetTransform(Vector2.Zero, 0, Vector2.One);

            if (unit.IsOut)
                return;

            float fraction = (float)unit.Health.CurrentHp / Mathf.Max(unit.Health.MaxHp, 1);
            Rect2 bar = new(center + new Vector2(-space * 0.42f, space * 0.38f), new Vector2(space * 0.84f, Mathf.Max(cell * 0.09f, 4)));
            DrawRect(bar.Grow(1), new Color(0, 0, 0, 0.85f));
            DrawRect(new Rect2(bar.Position, new Vector2(bar.Size.X * fraction, bar.Size.Y)), unit.Side == Tracefinder.Combat.Side.Party ? PartyBar : EnemyBar);
        }

        // Żeton patrzy na najbliższego przeciwnika, a na obrazku przód jest u góry
        private float Facing(Combatant unit)
        {
            Combatant foe = _encounter.Combatants
                .Where(c => c.Side != unit.Side && !c.IsOut)
                .OrderBy(c => BattleGrid.DistanceFeet(c, unit))
                .FirstOrDefault();
            if (foe == null)
                return 0;
            Vector2 direction = new(foe.Position.X - unit.Position.X + (foe.Width - unit.Width) / 2f, foe.Position.Y - unit.Position.Y + (foe.Width - unit.Width) / 2f);
            return direction.Angle() + Mathf.Pi / 2;
        }

        private void DrawHover(float cell, Vector2 origin)
        {
            GridPos pos = _hover.Value;
            Rect2 rect = new(origin + new Vector2(pos.X, pos.Y) * cell, new Vector2(cell, cell));
            DrawRect(rect, new Color(1, 1, 1, 0.5f), false, 1);

            Combatant unit = _encounter.PatientAt(pos);
            Hazard hazard = unit == null && _encounter.HazardAt(pos) is { } here && (here.Found || ShowHidden) ? here : null;
            if (unit == null && hazard == null)
                return;

            Font font = GetThemeDefaultFont();
            const int fontSize = 14;
            string text = hazard != null ? hazard.Name + (hazard.Disabled ? " (rozbrojone)" : hazard.Found ? "" : " (ukryte)") : $"{unit.Name}  {unit.Health.CurrentHp}/{unit.Health.MaxHp}";
            Vector2 textSize = font.GetStringSize(text, HorizontalAlignment.Left, -1, fontSize);
            Vector2 place = rect.Position + new Vector2((cell - textSize.X) / 2, -8);
            DrawRect(new Rect2(place + new Vector2(-6, -textSize.Y), textSize + new Vector2(12, 6)), new Color(0.07f, 0.07f, 0.08f, 0.92f));
            DrawString(font, place, text, HorizontalAlignment.Left, -1, fontSize, new Color(0.96f, 0.94f, 0.88f));
        }

        public override void _GuiInput(InputEvent @event)
        {
            float cell = CellSize;
            if (_encounter == null || cell <= 0 || @event is not InputEventMouse mouse)
                return;

            Vector2 local = (mouse.Position - Origin) / cell;
            GridPos pos = new(Mathf.FloorToInt(local.X), Mathf.FloorToInt(local.Y));
            bool inside = _encounter.Grid.InBounds(pos);

            if (@event is InputEventMouseMotion)
            {
                GridPos? hover = inside ? pos : null;
                if (hover != _hover)
                {
                    _hover = hover;
                    QueueRedraw();
                }
            }
            else if (inside && @event is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
            {
                CellClicked?.Invoke(pos);
            }
        }
    }
}
