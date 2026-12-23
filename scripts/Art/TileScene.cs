using System.Collections.Generic;

namespace Tracefinder.Art
{
    public enum Ground : byte
    {
        Grass,
        Path,
        Mud,
        Marsh,
        Rock,
        Sand,
        Snow,
        Ash,
        Water,
        Lava,
        // Skarpa: wyższy teren z widoczną ścianą od południa
        Cliff,
        Wood,
        Stone,
        Keep,
        Wall,
        Bridge
    }

    // Rekwizyt stoi stopami w punkcie (X, Y) podanym w polach; płaskie są wtapiane w podłoże
    public record SceneProp(string Kind, double X, double Y, int Variant = 0);

    // Światło w polach: środek i zasięg
    public record SceneLight(double X, double Y, double Radius);

    // Opis kawałka świata do namalowania, wspólny dla walki i eksploracji
    public sealed class TileScene
    {
        private readonly Ground[,] _cells;

        public int Width { get; }
        public int Height { get; }
        public int Seed { get; }
        // Trawa, skała, śnieg albo piasek na szczytach skarp
        public Ground CliffTop { get; set; } = Ground.Grass;
        public List<SceneProp> Props { get; } = new();
        public List<SceneLight> Lights { get; } = new();

        public TileScene(int width, int height, int seed)
        {
            Width = width;
            Height = height;
            Seed = seed;
            _cells = new Ground[width, height];
        }

        // Poza brzegiem mapy ciągnie się skrajne pole, żeby krawędź nie dostała konturów
        public Ground this[int x, int y]
        {
            get => _cells[System.Math.Clamp(x, 0, Width - 1), System.Math.Clamp(y, 0, Height - 1)];
            set => _cells[x, y] = value;
        }

        public void Add(string kind, double x, double y, int variant = 0) => Props.Add(new SceneProp(kind, x, y, variant));
    }
}
