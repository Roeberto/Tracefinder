using System;
using System.Collections.Generic;

namespace Tracefinder.Character
{
    public enum HairStyle { Bald, Short, Spiky, Long, Ponytail, Bun, Braids, Mohawk, Curly, Bob }
    public enum BeardStyle { None, Stubble, Short, Long, Braided, Moustache }
    // Auto wynika z noszonego pancerza i klasy
    public enum HeadgearStyle { Auto, None, Helmet, FullHelm, Hood, WizardHat, FeatherCap, Circlet, Crown, HornedHelm, Bandana, StrawHat }
    public enum OutfitStyle { Auto, Tunic, Leather, Chain, Plate, Robe, Fur, Rags }
    public enum BuildStyle { Slim, Normal, Stout }

    // Wygląd postaci wybierany przez gracza; nie wpływa na zasady. Kolory to numery w paletach poniżej.
    public sealed record Appearance
    {
        public int Skin { get; init; }
        public HairStyle Hair { get; init; } = HairStyle.Short;
        public int HairColor { get; init; } = 2;
        public int Eyes { get; init; }
        public BeardStyle Beard { get; init; }
        public HeadgearStyle Headgear { get; init; } = HeadgearStyle.Auto;
        public OutfitStyle Outfit { get; init; } = OutfitStyle.Auto;
        public int MainColor { get; init; }
        public int AccentColor { get; init; } = 7;
        public BuildStyle Build { get; init; } = BuildStyle.Normal;
        public bool Cape { get; init; }
        public bool Scarf { get; init; }

        public static readonly int[] HairColors = [0x2a2024, 0x4a2e22, 0x7a4a2a, 0xa8522a, 0xc8963c, 0xe2cc84, 0xd8dce0, 0x8a8c94, 0x8a2f3a, 0x3d6a8a, 0x4f7a4a, 0x7a4f96];
        public static readonly int[] EyeColors = [0x3a2a20, 0x2f5a8a, 0x3a7a44, 0x8a6a2a, 0x7a3a8a, 0xb03a30, 0x5a6470];
        public static readonly int[] ClothColors = [0x8a2f38, 0x34507e, 0x3f6a3f, 0x6a4a86, 0x2b6a70, 0x7a4c2c, 0x3a3d4a, 0xc09a3c, 0xb8b0a0, 0xb0602c, 0x9a4a70, 0x55603a];

        private static readonly int[] Fair = [0xf0c8a0, 0xe0ac80, 0xc88c60, 0xa06a44, 0x7a4c32, 0x54342a, 0xf4d8c4, 0xb89a80];
        private static readonly Dictionary<string, int[]> Skins = new()
        {
            ["Goblin"] = [0x7a9a48, 0x5c8a50, 0x96a050, 0x4f7a5c, 0x8a8a5a, 0x6c7f3a],
            ["Hobgoblin"] = [0x8a8a86, 0x7a8272, 0x9a8474, 0x6c7480, 0xa08a6a, 0x5d6468],
            ["Orc"] = [0x6f8f5a, 0x5a7a56, 0x7f8a6a, 0x4f6a52, 0x8a9a7a, 0x6a6f64],
            ["Catfolk"] = [0xc8904c, 0x8a8a90, 0x3a3640, 0xe0d4c0, 0x96603a, 0xb8a078],
            ["Kholo"] = [0xa88858, 0x8a7050, 0x6c5a48, 0xbca074, 0x746a60, 0x584638],
            ["Kobold"] = [0xa84a38, 0x4a7a8a, 0x5a8a4a, 0x8a6ab0, 0xb89040, 0x4a4a58],
            ["Leshy"] = [0x6a9a48, 0x8ab050, 0xc87a30, 0x9a7a50, 0x4a7a50, 0xb8b060],
            ["Lizardfolk"] = [0x4f8a5a, 0x6a8a3a, 0x3f7a80, 0x8a7a4a, 0x5a6a6a, 0x9a6a3a],
            ["Ratfolk"] = [0x8a7a6c, 0x6a5a50, 0xb0a498, 0x4a4244, 0xd8d0c8, 0x96704e],
            ["Tengu"] = [0x34384a, 0x24242c, 0x4a4454, 0x5a4a40, 0xb8b8c0, 0x2f4a5a],
            ["Tripkee"] = [0x5a9a4a, 0x3f8a7a, 0xb8903a, 0x4a6ab0, 0xb04a4a, 0x7aa85a]
        };

        // Odcienie skóry, futra, łusek albo piór dostępne dla rodowodu
        public static int[] SkinsFor(string ancestry) => ancestry != null && Skins.TryGetValue(ancestry, out int[] skins) ? skins : Fair;

        public static bool GrowsHair(string ancestry) => ancestry is not ("Kobold" or "Leshy" or "Lizardfolk" or "Tengu" or "Tripkee" or "Kholo" or "Ratfolk" or "Catfolk");

        public static Appearance Random(Random random, string ancestry)
        {
            T Pick<T>() where T : struct, Enum
            {
                T[] values = Enum.GetValues<T>();
                return values[random.Next(values.Length)];
            }
            return new Appearance
            {
                Skin = random.Next(SkinsFor(ancestry).Length),
                Hair = Pick<HairStyle>(),
                HairColor = random.Next(HairColors.Length),
                Eyes = random.Next(EyeColors.Length),
                Beard = random.Next(3) == 0 ? Pick<BeardStyle>() : BeardStyle.None,
                Headgear = random.Next(3) == 0 ? Pick<HeadgearStyle>() : HeadgearStyle.Auto,
                Outfit = random.Next(3) == 0 ? Pick<OutfitStyle>() : OutfitStyle.Auto,
                MainColor = random.Next(ClothColors.Length),
                AccentColor = random.Next(ClothColors.Length),
                Build = Pick<BuildStyle>(),
                Cape = random.Next(2) == 0,
                Scarf = random.Next(4) == 0
            };
        }

        // Domyślny wygląd zależy od imienia, więc starsze postacie i towarzysze zawsze wyglądają tak samo
        public static Appearance Default(string name, string ancestry)
        {
            int seed = 17;
            foreach (char letter in name ?? "")
                seed = unchecked(seed * 31 + letter);
            return Random(new Random(seed & 0x7fffffff), ancestry) with { Headgear = HeadgearStyle.Auto, Outfit = OutfitStyle.Auto };
        }
    }
}
