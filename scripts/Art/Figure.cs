using Tracefinder.Character;

namespace Tracefinder.Art
{
    public enum HeadShape { Human, Elf, Dwarf, Gnome, Goblin, Hobgoblin, Orc, Cat, Hyena, Kobold, Leshy, Lizard, Rat, Bird, Frog, Skull, Ghoul, Fiend, Bull, Wolf, Fish, Cyclops, Stone, Mask, Snake, Squid }

    public enum WeaponLook { None, Sword, Greatsword, Dagger, Axe, Hammer, Club, Flail, Pick, Spear, Polearm, Staff, Bow, Crossbow, Claws, Sling, Torch }

    public enum Facing { Down, Up, Right, Left }

    public enum Motion { Idle, Walk, Attack, Shoot, Cast, Hurt, Death }

    // Wygląd dowolnej istoty: dwunożna figurka albo stwór o innym planie ciała
    public abstract record Look
    {
        // Powiększenie całego rysunku; 1 to istota średniego rozmiaru
        public double Scale { get; init; } = 1;
        // Duchy są półprzezroczyste i nie mają nóg
        public bool Ghostly { get; init; }
    }

    // Pełny opis dwunożnej figurki. Rekord porównuje się po wartości, więc służy też za klucz pamięci klatek.
    public sealed record Figure : Look
    {
        public HeadShape Head { get; init; }
        public int Skin { get; init; } = 0xe0ac80;
        public int Eyes { get; init; } = 0x3a2a20;
        public bool GlowingEyes { get; init; }
        public HairStyle Hair { get; init; } = HairStyle.Bald;
        public int HairColor { get; init; } = 0x4a2e22;
        public BeardStyle Beard { get; init; }
        public HeadgearStyle Headgear { get; init; } = HeadgearStyle.None;
        public OutfitStyle Outfit { get; init; } = OutfitStyle.Tunic;
        public int Main { get; init; } = 0x7a4c2c;
        public int Accent { get; init; } = 0xc09a3c;
        public int Metal { get; init; } = 0x8b95a3;
        public bool Cape { get; init; }
        public bool Scarf { get; init; }
        public WeaponLook Weapon { get; init; }
        public WeaponLook OffHand { get; init; }
        public bool Shield { get; init; }
        // Wzrost nóg i tułowia, szerokość oraz powiększenie całej figurki
        public double Height { get; init; } = 1;
        public double Bulk { get; init; } = 1;
        public bool Horns { get; init; }
        public bool Tail { get; init; }
        // Skrzydła: 0 brak, 1 pierzaste, 2 błoniaste, 3 owadzie
        public int Wings { get; init; }
        public int WingColor { get; init; } = 0xd8dce0;
    }

    // Klatka: obraz i punkt, w którym stopy dotykają ziemi
    public sealed record SpriteFrame(PixelCanvas Canvas, int FootX, int FootY);
}
