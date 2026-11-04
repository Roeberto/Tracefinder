using System.Collections.Generic;
using Godot;

namespace Tracefinder.UI
{
    // Wspólne zasoby malowanych map: materiały podłoża, rekwizyty i żetony
    public static class MapArt
    {
        public const int MatGrass = 0;
        public const int MatDirt = 1;
        public const int MatStone = 2;
        public const int MatWood = 3;
        public const int MatMud = 4;
        public const int MatWater = 5;
        public const int MatRock = 6;
        public const int MatKeep = 7;
        public const int MatWall = 8;

        private static readonly Dictionary<string, Texture2D> Cache = new();

        private static Texture2D Load(string path)
        {
            if (!Cache.TryGetValue(path, out Texture2D texture))
            {
                texture = ResourceLoader.Exists(path) ? GD.Load<Texture2D>(path) : null;
                Cache[path] = texture;
            }
            return texture;
        }

        public static Texture2D Prop(string name) => Load($"res://assets/battle/{name}.png");

        public static Texture2D Token(string name) => Load($"res://assets/tokens/{name}.png") ?? Load("res://assets/tokens/bandit.png");

        public static ShaderMaterial NewGroundMaterial()
        {
            ShaderMaterial material = new() { Shader = GD.Load<Shader>("res://resources/shaders/battle_map.gdshader") };
            foreach (string name in new[] { "grass", "dirt", "stone", "wood", "mud", "water", "rock", "keep", "wall" })
                material.SetShaderParameter($"mat_{name}", GD.Load<Texture2D>($"res://assets/battle/tex_{name}.png"));
            return material;
        }

        // Spójne plamy terenu z szumu, bo losowanie po jednym polu daje widoczne kwadraty
        public static FastNoiseLite NewPatchNoise(int seed)
        {
            return new FastNoiseLite { Seed = seed, Frequency = 0.11f, NoiseType = FastNoiseLite.NoiseTypeEnum.Simplex };
        }

        // Numer materiału trzymany w czerwonym kanale, jako n/16
        public static Image NewIdImage(int width, int height)
        {
            return Image.CreateEmpty(width, height, false, Image.Format.Rgba8);
        }

        public static void SetId(Image image, int x, int y, int material)
        {
            image.SetPixel(x, y, new Color(material / 16f, 0, 0));
        }
    }
}
