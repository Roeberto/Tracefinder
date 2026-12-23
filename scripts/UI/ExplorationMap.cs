using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using Tracefinder.Art;
using Tracefinder.World;

namespace Tracefinder.UI
{
    // Jedna mapa na każde powiększenie: z daleka namalowany świat z krainami, z bliska ta sama okolica w kafelkach
    public partial class ExplorationMap : Node2D
    {
        public const float CellSize = TerrainPainter.Tile * WorldScene.TilesPerCell;
        // Poniżej tego powiększenia widać mapę świata
        public const float FarZoom = 1f;
        private const float NearFade = 0.3f;
        private const int ChunkCells = 4;
        private const int ChunkTiles = ChunkCells * WorldScene.TilesPerCell;
        private const int Painters = 4;
        private const int MaxLights = 24;
        private const float FigureGap = 26;
        private const int TrailStep = 2;

        private sealed record Walker(Look Look, Sprite2D Node)
        {
            public Facing Facing { get; set; } = Facing.Down;
            public Vector2 Last { get; set; }
            public float Moving { get; set; }
        }

        private readonly List<Vector2> _trail = new();
        private readonly List<Walker> _walkers = new();
        private readonly List<(Site Site, Rect2 Box)> _plates = new();
        private readonly CancellationTokenSource _stop = new();
        private Campaign _campaign;
        private TileScene _scene;
        private Sprite2D _world;
        private Node2D _near;
        private Node2D _actors;
        private Node2D _overlay;
        private float _zoom = 3;
        private double _time;

        // Kraina pod kursorem i trasa marszu do pokazania
        public Region Hovered { get; set; }
        public IReadOnlyList<Vector2> Route { get; set; } = [];

        public Campaign Campaign
        {
            get => _campaign;
            set
            {
                _campaign = value;
                Build();
            }
        }

        public float ViewZoom
        {
            get => _zoom;
            set
            {
                _zoom = value;
                float near = NearAlpha;
                _near.Visible = _actors.Visible = near > 0;
                _near.Modulate = _actors.Modulate = new Color(1, 1, 1, near);
            }
        }

        private float NearAlpha => Mathf.Clamp((_zoom - FarZoom) / NearFade, 0, 1);

        private void Build()
        {
            _scene = WorldArt.Scene(_campaign);
            _world = new Sprite2D { Texture = WorldArt.World(_campaign), Centered = false, Scale = Vector2.One * CellSize / WorldPainter.Cell, Material = WorldArt.Sharp };
            _near = new Node2D();
            _actors = new Node2D { YSortEnabled = true, UseParentMaterial = false };
            _overlay = new Node2D { ZIndex = 10 };
            _overlay.Draw += DrawOverlay;
            foreach (Node2D layer in new[] { _world, _near, _actors, _overlay })
                AddChild(layer);

            // Rekwizyty stoją w rzędach, a każdy rząd sortuje się z postaciami według wysokości na ekranie
            foreach (IGrouping<int, SceneProp> row in _scene.Props.Where(p => !PropPainter.IsFlat(p.Kind)).GroupBy(p => (int)(p.Y * 2)))
            {
                float baseline = (row.Key + 0.5f) / 2 * TerrainPainter.Tile;
                Node2D node = new() { Position = new Vector2(0, baseline), Material = WorldArt.Sharp };
                List<SceneProp> props = row.OrderBy(p => p.Y).ToList();
                node.Draw += () =>
                {
                    foreach (SceneProp prop in props)
                    {
                        SpriteArt.Sprite sprite = SpriteArt.Prop(prop.Kind, prop.Variant);
                        node.DrawTexture(sprite.Texture, (new Vector2((float)prop.X, (float)prop.Y) * TerrainPainter.Tile - sprite.Foot - new Vector2(0, baseline)).Round());
                    }
                };
                _actors.AddChild(node);
            }

            foreach ((int, int) chunk in WorldArt.Chunks.Keys)
                ShowChunk(chunk);
            if (!WorldArt.Headless)
                PaintAround(_campaign.X, _campaign.Y);
        }

        public override void _ExitTree()
        {
            _stop.Cancel();
        }

        // ---------- podłoże ----------

        // Fragmenty malują się w tle, najpierw te najbliżej bohatera; do tego czasu pod spodem widać mapę świata
        private void PaintAround(int cellX, int cellY)
        {
            float cx = cellX / (float)ChunkCells;
            float cy = cellY / (float)ChunkCells;
            List<(int X, int Y)> wanted = new();
            for (int y = 0; y * ChunkCells < _campaign.Map.Height; y++)
            {
                for (int x = 0; x * ChunkCells < _campaign.Map.Width; x++)
                {
                    if (!WorldArt.Chunks.ContainsKey((x, y)))
                        wanted.Add((x, y));
                }
            }
            System.Collections.Concurrent.ConcurrentQueue<(int X, int Y)> queue = new(wanted.OrderBy(c => Math.Pow(c.X + 0.5 - cx, 2) + Math.Pow(c.Y + 0.5 - cy, 2)));
            var painted = WorldArt.Painted;
            TileScene scene = _scene;
            CancellationToken stop = _stop.Token;
            for (int i = 0; i < Painters; i++)
            {
                Task.Run(() =>
                {
                    while (!stop.IsCancellationRequested && queue.TryDequeue(out (int X, int Y) chunk))
                        painted[chunk] = TerrainPainter.Paint(scene, chunk.X * ChunkTiles, chunk.Y * ChunkTiles, ChunkTiles, ChunkTiles);
                });
            }
        }

        private void ShowChunk((int X, int Y) chunk)
        {
            Image mask = Image.CreateEmpty(ChunkTiles, ChunkTiles, false, Image.Format.Rgba8);
            int left = chunk.X * ChunkTiles;
            int top = chunk.Y * ChunkTiles;
            for (int y = 0; y < ChunkTiles; y++)
            {
                for (int x = 0; x < ChunkTiles; x++)
                    mask.SetPixel(x, y, new Color(0, 1, _scene[left + x, top + y] == Ground.Water ? 1 : 0));
            }
            Vector3[] lights = _scene.Lights
                .Where(l => l.X + l.Radius > left && l.Y + l.Radius > top && l.X - l.Radius < left + ChunkTiles && l.Y - l.Radius < top + ChunkTiles)
                .Take(MaxLights).Select(l => new Vector3((float)l.X - left, (float)l.Y - top, (float)l.Radius)).ToArray();
            ShaderMaterial material = new() { Shader = GD.Load<Shader>("res://resources/shaders/pixel_tiles.gdshader") };
            material.SetShaderParameter("ground", WorldArt.Chunks[chunk]);
            material.SetShaderParameter("mask_map", ImageTexture.CreateFromImage(mask));
            material.SetShaderParameter("tiles", (float)ChunkTiles);
            material.SetShaderParameter("origin", new Vector2(left, top));
            material.SetShaderParameter("light_count", lights.Length);
            material.SetShaderParameter("lights", lights);
            _near.AddChild(new ColorRect
            {
                Position = new Vector2(left, top) * TerrainPainter.Tile,
                Size = Vector2.One * ChunkTiles * TerrainPainter.Tile,
                MouseFilter = Control.MouseFilterEnum.Ignore,
                Material = material
            });
        }

        // ---------- drużyna ----------

        public void SetParty(IEnumerable<Look> looks, Vector2 at)
        {
            List<Look> wanted = looks.ToList();
            if (wanted.SequenceEqual(_walkers.Select(w => w.Look)))
                return;
            foreach (Walker walker in _walkers)
                walker.Node.QueueFree();
            _walkers.Clear();
            foreach (Look look in wanted)
            {
                Sprite2D node = new() { Centered = false, Material = WorldArt.Sharp, Position = at };
                _actors.AddChild(node);
                _walkers.Add(new Walker(look, node) { Last = at });
            }
            _trail.Clear();
        }

        // Bohater prowadzi, a reszta idzie po jego śladach
        public void MoveParty(Vector2 hero, float delta)
        {
            _time += delta;
            if (_trail.Count == 0 || _trail[0].DistanceTo(hero) > FigureGap * 4)
            {
                _trail.Clear();
                for (int i = 0; i < 80; i++)
                    _trail.Add(hero + new Vector2(-i * TrailStep, 0));
            }
            while (_trail[0].DistanceTo(hero) >= TrailStep)
                _trail.Insert(0, _trail[0].MoveToward(hero, TrailStep));
            if (_trail.Count > 80)
                _trail.RemoveRange(80, _trail.Count - 80);

            for (int i = 0; i < _walkers.Count; i++)
            {
                Walker walker = _walkers[i];
                Vector2 at = i == 0 ? hero : _trail[Math.Min((int)(i * FigureGap / TrailStep), _trail.Count - 1)];
                Vector2 step = at - walker.Last;
                walker.Moving = step.LengthSquared() > 0.001f ? 0.12f : walker.Moving - delta;
                if (step.LengthSquared() > 0.001f)
                    walker.Facing = Math.Abs(step.X) >= Math.Abs(step.Y) ? step.X < 0 ? Facing.Left : Facing.Right : step.Y < 0 ? Facing.Up : Facing.Down;
                walker.Last = at;
                Motion motion = walker.Moving > 0 ? Motion.Walk : Motion.Idle;
                int frame = (int)(_time * (motion == Motion.Walk ? 10 : 4) + i * 1.7) % FigurePainter.Frames(motion);
                SpriteArt.Sprite sprite = SpriteArt.Frame(walker.Look, walker.Facing, motion, frame);
                walker.Node.Texture = sprite.Texture;
                walker.Node.Offset = -sprite.Foot;
                walker.Node.Position = at;
                // W wodzie widać postać od kolan w górę
                bool wading = _scene[Mathf.FloorToInt(at.X / TerrainPainter.Tile), Mathf.FloorToInt(at.Y / TerrainPainter.Tile)] == Ground.Water;
                walker.Node.RegionEnabled = wading;
                if (wading)
                    walker.Node.RegionRect = new Rect2(0, 0, sprite.Texture.GetWidth(), sprite.Foot.Y - 7);
            }
        }

        public override void _Process(double delta)
        {
            if (_campaign == null)
                return;
            // Najwyżej trzy fragmenty na klatkę, żeby wgrywanie tekstur nie szarpało
            int shown = 0;
            foreach ((int X, int Y) chunk in WorldArt.Painted.Keys)
            {
                if (shown++ >= 3)
                    break;
                if (!WorldArt.Painted.TryRemove(chunk, out PixelCanvas canvas) || WorldArt.Chunks.ContainsKey(chunk))
                    continue;
                WorldArt.Chunks[chunk] = SpriteArt.ToTexture(canvas);
                ShowChunk(chunk);
            }
            _overlay.QueueRedraw();
        }

        // ---------- nazwy i znaczniki ----------

        public Site SiteUnder(Vector2 point) => _plates.Where(p => p.Box.HasPoint(point)).Select(p => p.Site).FirstOrDefault()
            ?? _campaign.Sites.FirstOrDefault(s => Center(s.X, s.Y).DistanceTo(point) < CellSize * (_zoom < FarZoom ? 0.9f : 0.6f));

        public static Vector2 Center(int x, int y) => new((x + 0.5f) * CellSize, (y + 0.5f) * CellSize);

        // Napisy rysują się w rozmiarze ekranu, przypięte do punktu świata; bez punktu wraca zwykły układ
        private void Pin(Vector2? point)
        {
            if (point is Vector2 at)
                _overlay.DrawSetTransform(at, 0, Vector2.One / _zoom);
            else
                _overlay.DrawSetTransform(Vector2.Zero, 0, Vector2.One);
        }

        private void DrawOverlay()
        {
            float near = NearAlpha;
            float unit = 1 / _zoom;
            Vector2 world = new Vector2(_campaign.Map.Width, _campaign.Map.Height) * CellSize;
            if (near < 1)
            {
                if (Hovered != null)
                    WorldArt.DrawBorder(_overlay, _campaign.Geography, Hovered, Vector2.Zero, CellSize, 3 * unit, new Color(1, 0.84f, 0.54f, 0.75f * (1 - near)));
                foreach (Site site in _campaign.Sites.OrderBy(s => s.Y))
                {
                    SpriteArt.Sprite mark = SpriteArt.Prop(WorldScene.MarkFor(site), 0);
                    float scale = CellSize / WorldPainter.Cell;
                    Vector2 foot = Center(site.X, site.Y) + new Vector2(0, CellSize * 0.35f);
                    float shade = _campaign.IsCleared(site) ? 0.55f : 1;
                    foot.Y = Math.Max(foot.Y, mark.Foot.Y * scale);
                    _overlay.DrawTextureRect(mark.Texture, new Rect2(foot - mark.Foot * scale, mark.Texture.GetSize() * scale), false, new Color(shade, shade, shade, 1 - near));
                }
                foreach (Region region in _campaign.Geography.Regions)
                {
                    Vector2 middle = Center(region.X, region.Y);
                    float reach = (WorldArt.RegionNameWidth(region.Name, 24) / 2 + 8) * unit;
                    middle.X = Math.Clamp(middle.X, reach, world.X - reach);
                    Pin(middle);
                    WorldArt.DrawRegionName(_overlay, Vector2.Zero, region.Name, 24, 1 - near);
                }
                Pin(null);
            }

            for (int i = 0; i < Route.Count; i++)
                _overlay.DrawCircle(Route[i], (i == Route.Count - 1 ? 7 : 4) * unit, new Color(1, 0.88f, 0.6f, 0.9f));

            _plates.Clear();
            foreach (Site site in _campaign.Sites)
            {
                float up = near < 1 ? CellSize * 0.35f + SpriteArt.Prop(WorldScene.MarkFor(site), 0).Foot.Y * -CellSize / WorldPainter.Cell : -CellSize * 1.35f;
                const int size = 18;
                string text = site.Kind == SiteKind.Town ? site.Name : $"{site.Name} {site.Level}";
                Vector2 at = Center(site.X, site.Y) + new Vector2(0, up - 4 * unit);
                at.Y = Math.Max(at.Y, near < 1 ? size * 1.6f * unit : -CellSize);
                float half = (WorldArt.Font.GetStringSize(text, HorizontalAlignment.Left, -1, size).X / 2 + size) * unit;
                at.X = Math.Clamp(at.X, half, world.X - half);
                Pin(at);
                Rect2 box = WorldArt.DrawPlate(_overlay, Vector2.Zero, text, WorldArt.DangerColor(site), size, _campaign.IsCleared(site));
                _plates.Add((site, new Rect2(at + box.Position * unit, box.Size * unit)));
            }
            foreach (Quest quest in _campaign.Quests)
            {
                Pin(Center(quest.X, quest.Y) + new Vector2(0, quest.Kind == QuestKind.Delivery ? -CellSize * 0.55f : 0));
                WorldArt.DrawQuestMark(_overlay, Vector2.Zero, 16);
            }
            Pin(null);

            // Z daleka zamiast figurki stoi portret w ramce
            if (near < 1 && _walkers.Count > 0)
            {
                Vector2 hero = _walkers[0].Last;
                float half = 22 * unit;
                Rect2 box = new(hero - new Vector2(half, half * 2.4f), new Vector2(half, half) * 2);
                _overlay.DrawColoredPolygon([hero, new Vector2(hero.X - half * 0.4f, box.End.Y), new Vector2(hero.X + half * 0.4f, box.End.Y)], new Color(1, 0.75f, 0.35f, 1 - near));
                _overlay.DrawRect(box.Grow(3 * unit), new Color(1, 0.75f, 0.35f, 1 - near));
                _overlay.DrawRect(box, new Color(0.09f, 0.11f, 0.18f, 1 - near));
                _overlay.DrawTextureRect(SpriteArt.Portrait(_walkers[0].Look), box, false, new Color(1, 1, 1, 1 - near));
            }
        }
    }
}
