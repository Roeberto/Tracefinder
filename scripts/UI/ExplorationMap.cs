using System.Collections.Generic;
using System.Linq;
using Godot;
using Tracefinder.World;

namespace Tracefinder.UI
{
    // Świat malowany tym samym shaderem co mapy walki: podłoże, a na nim drzewa, skały i miejsca
    public partial class ExplorationMap : Node2D
    {
        public const float CellSize = 64f;
        private const int IconCells = 3;
        private const int FontSize = 18;

        private record Decor(Texture2D Texture, Vector2 Center, float Size, float Angle);

        private readonly List<Decor> _decor = new();
        private Campaign _campaign;

        public Campaign Campaign
        {
            get => _campaign;
            set
            {
                _campaign = value;
                Build();
            }
        }

        private void Build()
        {
            WorldMap map = _campaign.Map;
            Image ids = MapArt.NewIdImage(map.Width, map.Height);
            Image mask = Image.CreateEmpty(map.Width, map.Height, false, Image.Format.Rgba8);
            mask.Fill(new Color(0, 1, 0));
            RandomNumberGenerator random = new() { Seed = (ulong)(uint)map.Seed };
            FastNoiseLite patches = MapArt.NewPatchNoise(map.Seed);
            _decor.Clear();

            for (int y = 0; y < map.Height; y++)
            {
                for (int x = 0; x < map.Width; x++)
                {
                    MapArt.SetId(ids, x, y, _campaign.SiteAt(x, y) != null ? MapArt.MatDirt : MaterialFor(map[x, y], patches.GetNoise2D(x, y)));
                    if (_campaign.SiteAt(x, y) == null)
                        AddTerrainDecor(map[x, y], x, y, random);
                }
            }

            ShaderMaterial material = MapArt.NewGroundMaterial();
            material.SetShaderParameter("id_map", ImageTexture.CreateFromImage(ids));
            material.SetShaderParameter("mask_map", ImageTexture.CreateFromImage(mask));
            material.SetShaderParameter("grid_size", new Vector2(map.Width, map.Height));
            material.SetShaderParameter("tex_cells", 3.0f);
            material.SetShaderParameter("warp", 0.9f);
            material.SetShaderParameter("grid_alpha", 0.0f);
            material.SetShaderParameter("wall_shadow", 0.0f);
            material.SetShaderParameter("hidden_light", 1.0f);
            material.SetShaderParameter("vignette", 0.3f);
            material.SetShaderParameter("ambient", new Vector3(0.88f, 0.88f, 0.84f));

            AddChild(new ColorRect
            {
                ShowBehindParent = true,
                MouseFilter = Control.MouseFilterEnum.Ignore,
                Material = material,
                Size = new Vector2(map.Width, map.Height) * CellSize
            });

            _decor.Sort((a, b) => a.Center.Y.CompareTo(b.Center.Y));
            QueueRedraw();
        }

        private static int MaterialFor(Biome biome, float patch)
        {
            switch (biome)
            {
                case Biome.Water:
                    return MapArt.MatWater;
                case Biome.Mountains:
                    return MapArt.MatRock;
                case Biome.Settlement:
                    return MapArt.MatDirt;
                case Biome.Forest:
                    return patch > 0.1f ? MapArt.MatMud : MapArt.MatGrass;
                default:
                    return patch > 0.42f ? MapArt.MatDirt : MapArt.MatGrass;
            }
        }

        private void AddTerrainDecor(Biome biome, int x, int y, RandomNumberGenerator random)
        {
            switch (biome)
            {
                case Biome.Forest:
                    for (int i = 0; i < 2; i++)
                        Add($"prop_tree{random.RandiRange(0, 3)}", x + random.Randf(), y + random.Randf(), random.RandfRange(1.0f, 1.6f), random.RandfRange(0, Mathf.Tau));
                    break;
                case Biome.Mountains:
                    if (random.Randf() < 0.6f)
                        Add($"prop_rock{random.RandiRange(0, 2)}", x + random.Randf(), y + random.Randf(), random.RandfRange(0.9f, 1.7f), random.RandfRange(0, Mathf.Tau));
                    break;
                case Biome.Settlement:
                    Add("prop_rubble", x + 0.5f, y + 0.5f, 1.2f, random.RandfRange(0, Mathf.Tau));
                    break;
                case Biome.Plains:
                    if (random.Randf() < 0.05f)
                        Add("prop_bush", x + random.Randf(), y + random.Randf(), 0.8f, random.RandfRange(0, Mathf.Tau));
                    break;
            }
        }

        private void Add(string name, float x, float y, float size, float angle)
        {
            Texture2D texture = MapArt.Prop(name);
            if (texture != null)
                _decor.Add(new Decor(texture, new Vector2(x, y) * CellSize, size * CellSize, angle));
        }

        public override void _Draw()
        {
            if (_campaign == null)
                return;

            foreach (Decor decor in _decor)
            {
                DrawSetTransform(decor.Center, decor.Angle, Vector2.One);
                DrawTextureRect(decor.Texture, new Rect2(-decor.Size / 2, -decor.Size / 2, decor.Size, decor.Size), false);
            }
            DrawSetTransform(Vector2.Zero, 0, Vector2.One);

            foreach (Site site in _campaign.Sites)
                DrawSite(site);
            foreach (Quest quest in _campaign.Quests)
                DrawQuest(quest);
        }

        // Znacznik celu zlecenia: złoty romb z wykrzyknikiem
        private void DrawQuest(Quest quest)
        {
            Vector2 center = new((quest.X + 0.5f) * CellSize, (quest.Y + (quest.Kind == QuestKind.Delivery ? -0.1f : 0.5f)) * CellSize);
            float size = CellSize * 0.3f;
            Vector2[] diamond = [center + new Vector2(0, -size), center + new Vector2(size, 0), center + new Vector2(0, size), center + new Vector2(-size, 0)];
            DrawColoredPolygon(diamond, new Color(0.93f, 0.73f, 0.2f));
            DrawPolyline([.. diamond, diamond[0]], new Color(0.2f, 0.1f, 0.05f), 3);
            DrawString(ThemeDB.FallbackFont, center + new Vector2(-FontSize * 0.14f, FontSize * 0.35f), "!", HorizontalAlignment.Left, -1, FontSize, new Color(0.2f, 0.1f, 0.05f));
        }

        private void DrawSite(Site site)
        {
            string icon = site.Kind switch
            {
                SiteKind.Town => "site_town",
                SiteKind.Lair => "site_lair",
                _ => "site_fortress"
            };
            float size = CellSize * IconCells * (site.Kind == SiteKind.Fortress ? 1.3f : 1f);
            Vector2 center = new((site.X + 0.5f) * CellSize, (site.Y + 0.5f) * CellSize);
            bool cleared = _campaign.IsCleared(site);
            DrawTextureRect(MapArt.Prop(icon), new Rect2(center - new Vector2(size, size) / 2, new Vector2(size, size)), false, cleared ? new Color(0.5f, 0.5f, 0.5f) : new Color(1, 1, 1));

            Font font = ThemeDB.FallbackFont;
            Vector2 textSize = font.GetStringSize(site.Name, HorizontalAlignment.Left, -1, FontSize);
            float left = Mathf.Clamp(center.X - textSize.X / 2, 4, _campaign.Map.Width * CellSize - textSize.X - 4);
            float top = Mathf.Max(center.Y - size / 2, textSize.Y + 4);
            DrawRect(new Rect2(left - 6, top - textSize.Y, textSize.X + 12, textSize.Y + 6), new Color(0.07f, 0.07f, 0.08f, 0.82f));
            DrawString(font, new Vector2(left, top - 2), site.Name, HorizontalAlignment.Left, -1, FontSize, new Color(0.96f, 0.93f, 0.85f));
        }
    }
}
