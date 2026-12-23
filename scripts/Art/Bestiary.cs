using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Tracefinder.Character;

namespace Tracefinder.Art
{
    // Jaki rysunek należy do którego potwora. Najpierw decyduje nazwa, potem rodzina.
    public static class Bestiary
    {
        private static readonly ConcurrentDictionary<(string, string, CreatureSize, WeaponLook, WeaponLook, bool), Look> Cache = new();

        private static double ScaleOf(CreatureSize size) => size switch
        {
            CreatureSize.Tiny => 0.62,
            CreatureSize.Small => 0.84,
            CreatureSize.Medium => 1,
            CreatureSize.Large => 1.75,
            CreatureSize.Huge => 2.6,
            _ => 3.4
        };

        public static Look LookFor(Statblock monster)
        {
            IEnumerable<string> strikes = monster.Strikes.Select(s => s.Name.ToLowerInvariant());
            List<WeaponLook> weapons = strikes.Select(WeaponOf).Where(w => w != WeaponLook.None).ToList();
            // Broń w ręce pokazuje pierwszy cios wręcz, a łucznik trzyma łuk
            WeaponLook melee = weapons.FirstOrDefault(w => w is not (WeaponLook.Claws or WeaponLook.Bow or WeaponLook.Crossbow or WeaponLook.Sling));
            WeaponLook ranged = weapons.FirstOrDefault(w => w is WeaponLook.Bow or WeaponLook.Crossbow or WeaponLook.Sling);
            WeaponLook main = weapons.Count > 0 && weapons[0] == ranged ? ranged : melee != WeaponLook.None ? melee : ranged != WeaponLook.None ? ranged : weapons.FirstOrDefault();
            bool shield = strikes.Any(s => s.Contains("shield")) || monster.OtherAbilities.Any(a => a.Name.Contains("Shield"));
            return LookFor(monster.Name, monster.Token, monster.Size, main, melee != main ? melee : WeaponLook.None, shield);
        }

        public static Look LookFor(string name, string token, CreatureSize size, WeaponLook weapon = WeaponLook.None, WeaponLook spare = WeaponLook.None, bool shield = false)
        {
            return Cache.GetOrAdd((name, token, size, weapon, spare, shield), _ =>
            {
                Look look = Find(name.ToLowerInvariant(), token ?? "bandit");
                double scale = ScaleOf(size) * look.Scale;
                if (look is Figure figure)
                {
                    bool armed = weapon != WeaponLook.None && weapon != WeaponLook.Claws;
                    WeaponLook held = armed ? weapon : figure.Weapon;
                    bool twoHands = held is WeaponLook.Bow or WeaponLook.Crossbow or WeaponLook.Greatsword or WeaponLook.Polearm or WeaponLook.Staff;
                    return figure with { Scale = scale, Weapon = held, Shield = (shield || figure.Shield) && !twoHands };
                }
                return look with { Scale = scale };
            });
        }

        // Rodzaj broni widoczny w ręce, rozpoznany po nazwie ciosu
        public static WeaponLook WeaponOf(string strike)
        {
            foreach ((string words, WeaponLook look) in WeaponWords)
            {
                if (words.Split('|').Any(strike.Contains))
                    return look;
            }
            return WeaponLook.None;
        }

        private static readonly (string, WeaponLook)[] WeaponWords =
        [
            ("crossbow|kusza", WeaponLook.Crossbow),
            ("bow|łuk", WeaponLook.Bow),
            ("sling|blowgun", WeaponLook.Sling),
            ("greatsword|bastard|falchion|katana", WeaponLook.Greatsword),
            ("sword|scimitar|rapier|szabla|miecz|wakizashi", WeaponLook.Sword),
            ("glaive|halberd|guisarme|ranseur|scythe|sickle|horsechopper|ogre hook", WeaponLook.Polearm),
            ("spear|trident|javelin|lance|włócznia|gaff", WeaponLook.Spear),
            ("dagger|knife|dogslicer|shears|fork|pliers|syringe|dart|necksplitter", WeaponLook.Dagger),
            ("axe|hatchet|topór", WeaponLook.Axe),
            ("hammer|maul", WeaponLook.Hammer),
            ("flail|chain|whip|morningstar|bola", WeaponLook.Flail),
            ("pick", WeaponLook.Pick),
            ("staff", WeaponLook.Staff),
            ("club|mace|maczuga|baton|tetsubo|frying|meat", WeaponLook.Club),
            ("flame of|torch", WeaponLook.Torch),
            ("claw|talon|pazury|fist|hand", WeaponLook.Claws)
        ];

        // ---------- opis rodzin ----------

        private static Figure Person(HeadShape head, int skin, OutfitStyle outfit, int main, int accent = 0xc09a3c) => new() { Head = head, Skin = skin, Outfit = outfit, Main = main, Accent = accent };

        private static readonly Creature Beast = new() { Plan = BodyPlan.Quadruped };
        private static readonly Creature DragonShape = new() { Plan = BodyPlan.Quadruped, Head = BeastHead.Dragon, Wings = 2, Tail = 3, Horns = true, Neck = 1.2, Long = 1.15, Thick = 1.2 };

        private static Creature Dragon(int body, int belly, int wings) => DragonShape with { Body = body, Belly = belly, Accent = wings, Spikes = true };

        private static readonly (string Words, Look Look)[] Rules =
        [
            // kampania
            ("herszt wrona", Person(HeadShape.Human, 0xd8a078, OutfitStyle.Leather, 0x2a2a34, 0x8a2f38) with { Headgear = HeadgearStyle.FeatherCap, Cape = true, Beard = BeardStyle.Short, HairColor = 0x1e1a20, Hair = HairStyle.Long, Scale = 1.15 }),
            ("królowa pająków", new Creature { Plan = BodyPlan.Arachnid, Body = 0x4a3448, Accent = 0xc83a4a, Eyes = 0xff4a3a, Pattern = 1, Thick = 1.25, Scale = 1.5 }),
            ("wódz ogrów", Person(HeadShape.Orc, 0xb08a68, OutfitStyle.Fur, 0x6a3a2a) with { Headgear = HeadgearStyle.HornedHelm, Bulk = 1.4, Scale = 1.5, Beard = BeardStyle.Braided, HairColor = 0x3a2a24 }),
            ("władca popiołów", Person(HeadShape.Skull, 0xb8a898, OutfitStyle.Plate, 0x3a1c20, 0x8a2418) with { Metal = 0x4a4450, Headgear = HeadgearStyle.Crown, Cape = true, GlowingEyes = true, Eyes = 0xff7a2a, Weapon = WeaponLook.Greatsword, Scale = 1.35 }),
            ("popielny strażnik|ash guard", Person(HeadShape.Skull, 0xa89c94, OutfitStyle.Plate, 0x4a2a28, 0x8a3a20) with { Metal = 0x5a5660, Headgear = HeadgearStyle.FullHelm, GlowingEyes = true, Eyes = 0xff8a3a }),
            ("popielny łucznik", Person(HeadShape.Skull, 0xb0a498, OutfitStyle.Leather, 0x4a3838, 0x8a3a20) with { Headgear = HeadgearStyle.Hood, GlowingEyes = true, Eyes = 0xff8a3a }),
            ("bandyta", Person(HeadShape.Human, 0xd8a078, OutfitStyle.Leather, 0x5a3f2c, 0x8a2f38) with { Headgear = HeadgearStyle.Bandana, Beard = BeardStyle.Stubble }),
            ("kłusownik", Person(HeadShape.Human, 0xc88c60, OutfitStyle.Leather, 0x3f5a3a) with { Headgear = HeadgearStyle.Hood }),
            ("przywołane pnącze", new Creature { Plan = BodyPlan.Flytrap, Body = 0x4f7a3a, Accent = 0xb03a5a }),

            // smoki
            ("fey dragonet", Dragon(0xb868c8, 0xf0d0e8, 0x78c8d8) with { Wings = 3, Spikes = false }),
            ("river drake", Dragon(0x3a7a8a, 0xb8c8a8, 0x2a5a6a) with { Neck = 0.8 }),
            ("flame drake", Dragon(0xb84a28, 0xe8b060, 0x7a2418)),
            ("jungle drake|wyvern", Dragon(0x4f7a3a, 0xc8b878, 0x2f4a2a) with { Tail = 5 }),
            ("frost drake", Dragon(0xa8c8e0, 0xe8f0f8, 0x6a8ab8)),
            ("desert drake", Dragon(0xc09a58, 0xe8d8a8, 0x8a6a3a)),
            ("riding drake|drak wierzchowy", Dragon(0x6a8a4a, 0xd0c088, 0x4a6238) with { Wings = 0 }),
            ("omen dragon", Dragon(0x4a3a6a, 0xa898c8, 0x2a2044)),
            ("conspirator dragon", Dragon(0x2f4a48, 0x8aa898, 0x1c2c30)),
            ("horned dragon", Dragon(0x3f7a44, 0xc8d090, 0x28502f)),
            ("adamantine dragon", Dragon(0x5a606c, 0xa8b0b8, 0x343842)),
            ("mirage dragon", Dragon(0xc8a878, 0xf0e0c0, 0x9a6a8a)),
            ("empyreal dragon", Dragon(0xe0c878, 0xf8f0d0, 0xf0f0f0) with { Wings = 1 }),
            ("fortune dragon", Dragon(0xb83a4a, 0xf0c860, 0xd8a030)),
            ("diabolic dragon", Dragon(0x8a1f24, 0xd88a4a, 0x3a1418)),
            ("dragon turtle", DragonShape with { Body = 0x4a7a5a, Belly = 0xc8c090, Accent = 0x3a5a48, Wings = 0, Shell = true, Legs = 0.6, Neck = 0.6 }),
            ("ice linnorm", new Creature { Plan = BodyPlan.Serpent, Head = BeastHead.Dragon, Body = 0x8ab0d0, Belly = 0xe0ecf4, Accent = 0x5a7aa8, Spikes = true, Horns = true, Thick = 1.3 }),
            ("tarn linnorm", new Creature { Plan = BodyPlan.Serpent, Head = BeastHead.Dragon, Body = 0x3a5a5a, Belly = 0x9ab0a0, Accent = 0x24383c, Spikes = true, Horns = true, Thick = 1.3 }),
            ("linnorm", new Creature { Plan = BodyPlan.Serpent, Head = BeastHead.Dragon, Body = 0x7a5040, Belly = 0xc8a888, Accent = 0x4a2e28, Spikes = true, Horns = true, Thick = 1.3 }),

            // wierzchowce i zwierzęta kopytne
            ("hippocampus", new Creature { Plan = BodyPlan.Serpent, Head = BeastHead.Horse, Body = 0x4a8a9a, Belly = 0xb8d8d0, Accent = 0x2f6a7a, Spikes = true }),
            ("pegasus", Beast with { Head = BeastHead.Horse, Body = 0xe8e4dc, Belly = 0xf4f0e8, Accent = 0xf0ece4, Mane = true, Wings = 1, Tail = 2, Legs = 1.3, Neck = 0.8 }),
            ("unicorn", Beast with { Head = BeastHead.Horse, Body = 0xf0ecf4, Belly = 0xffffff, Accent = 0xc8a8d8, Mane = true, Horns = true, Tail = 2, Legs = 1.3, Neck = 0.8 }),
            ("greater nightmare|nightmare", Beast with { Head = BeastHead.Horse, Body = 0x2a2430, Belly = 0x3a3240, Accent = 0xe0601f, Mane = true, Tail = 2, Legs = 1.3, Neck = 0.8, Flaming = true, Eyes = 0xff4020 }),
            ("skeletal horse", Beast with { Head = BeastHead.Skull, Body = 0xd0c8b0, Belly = 0x8a8270, Accent = 0x8a8270, Tail = 1, Legs = 1.3, Neck = 0.8, Thick = 0.8, Eyes = 0xf05030 }),
            ("hippogriff|griffon", Beast with { Head = BeastHead.Beak, Body = 0xa8824a, Belly = 0xe8dcc0, Accent = 0x7a5a38, Wings = 1, Tail = 1, Neck = 0.3 }),
            ("war horse|war pony", Beast with { Head = BeastHead.Horse, Body = 0x4a3a34, Belly = 0x6a564a, Accent = 0x1e1a1e, Mane = true, Tail = 2, Legs = 1.3, Neck = 0.8 }),
            ("horse|pony|koń", Beast with { Head = BeastHead.Horse, Body = 0x8a5a34, Belly = 0xb08858, Accent = 0x3a2a24, Mane = true, Tail = 2, Legs = 1.3, Neck = 0.8 }),
            ("nuckelavee", Beast with { Head = BeastHead.Horse, Body = 0x8a3a38, Belly = 0xb86a5a, Accent = 0x4a1a20, Mane = true, Tail = 1, Legs = 1.2, Neck = 0.8, Eyes = 0xff4030 }),
            ("centaur", Beast with { Head = BeastHead.Human, Body = 0x7a5034, Belly = 0xa87c50, Accent = 0x4a2e22, Tail = 2, Legs = 1.2, Neck = 1.4 }),
            ("alce|elk", Beast with { Head = BeastHead.Ram, Body = 0x7a5a3a, Belly = 0xb8986c, Accent = 0x3a2a20, Tail = 1, Legs = 1.3, Neck = 0.8 }),
            ("daeodon|boar|dzik", Beast with { Head = BeastHead.Boar, Body = 0x5a4438, Belly = 0x7a6050, Accent = 0x2f2420, Tail = 1, Legs = 0.8, Thick = 1.2 }),
            ("woolly rhino", Beast with { Head = BeastHead.Rhino, Body = 0x6a4a34, Belly = 0x8a6a4c, Accent = 0x4a3424, Mane = true, Thick = 1.5, Legs = 0.9 }),
            ("rhinoceros", Beast with { Head = BeastHead.Rhino, Body = 0x8a8a88, Belly = 0xa8a49c, Accent = 0x5a5a5c, Thick = 1.5, Legs = 0.9 }),
            ("mammoth", Beast with { Head = BeastHead.Elephant, Body = 0x6a4630, Belly = 0x8a6040, Accent = 0x4a3024, Thick = 1.7, Legs = 1.1, Mane = true }),
            ("elephant", Beast with { Head = BeastHead.Elephant, Body = 0x868890, Belly = 0xa0a0a4, Accent = 0x5a5c64, Thick = 1.6, Legs = 1.1 }),

            // drapieżniki
            ("werewolf", Person(HeadShape.Wolf, 0x6a5e58, OutfitStyle.Rags, 0x5a4030) with { Tail = true, Bulk = 1.2, Weapon = WeaponLook.Claws }),
            ("wererat", Person(HeadShape.Rat, 0x8a7a6c, OutfitStyle.Leather, 0x4a4038) with { Tail = true }),
            ("werebear", Person(HeadShape.Hyena, 0x5a3c28, OutfitStyle.Fur, 0x5a3c28) with { Bulk = 1.4 }),
            ("hell hound", Beast with { Body = 0x5a2420, Belly = 0xc85a28, Accent = 0xe0601f, Flaming = true, Eyes = 0xffd040, Tail = 1 }),
            ("dire wolf|witchwarg|warg", Beast with { Body = 0x4a464e, Belly = 0x7a7478, Accent = 0x2a2830, Tail = 2, Mane = true, Thick = 1.15, Eyes = 0xff8030 }),
            ("wolf|wilk", Beast with { Body = 0x76706e, Belly = 0xb0a8a0, Accent = 0x46424a, Tail = 2 }),
            ("barghest", Beast with { Body = 0x5a4a6a, Belly = 0x8a7a94, Accent = 0x342a44, Tail = 2, Mane = true, Eyes = 0xff5030 }),
            ("hyaenodon|hyena", Beast with { Body = 0xa88a5a, Belly = 0xc8b088, Accent = 0x4a3a2c, Tail = 1, Pattern = 2 }),
            ("goblin dog", Beast with { Head = BeastHead.Rodent, Body = 0x8a7068, Belly = 0xb09888, Accent = 0xc88a84, Tail = 1, Thick = 1.1 }),
            ("dog|sod hound", Beast with { Body = 0x9a7048, Belly = 0xd0b088, Accent = 0x5a4030, Tail = 1 }),
            ("pipefox", Beast with { Body = 0xd87a34, Belly = 0xf4e4d0, Accent = 0xf0e8dc, Tail = 2, Long = 1.4, Legs = 0.6 }),
            ("elananx", Beast with { Head = BeastHead.Cat, Body = 0x5a8a9a, Belly = 0xc8e0e0, Accent = 0x2f5060, Pattern = 1 }),
            ("cinder rat", Beast with { Head = BeastHead.Rodent, Body = 0x4a2c2a, Belly = 0xc84a20, Accent = 0xd8602a, Flaming = true, Legs = 0.6 }),
            ("giant rat|rat", Beast with { Head = BeastHead.Rodent, Body = 0x6a5c54, Belly = 0x9a8a80, Accent = 0xc88a84, Legs = 0.6 }),
            ("badger|borsuk", Beast with { Head = BeastHead.Bear, Body = 0x5a5a60, Belly = 0xd8d4cc, Accent = 0x24242c, Legs = 0.6, Pattern = 1, Tail = 2 }),
            ("cave bear", Beast with { Head = BeastHead.Bear, Body = 0x5c4636, Belly = 0x7a604a, Accent = 0x3a2a20, Thick = 1.5, Tail = 0 }),
            ("bear|niedźwiedź", Beast with { Head = BeastHead.Bear, Body = 0x7a5236, Belly = 0x9a7450, Accent = 0x4a3020, Thick = 1.4, Tail = 0 }),
            ("tiger", Beast with { Head = BeastHead.Cat, Body = 0xd0843a, Belly = 0xf0e4d0, Accent = 0x2a2024, Pattern = 1 }),
            ("leopard", Beast with { Head = BeastHead.Cat, Body = 0xd0a050, Belly = 0xf0e0c0, Accent = 0x4a3420, Pattern = 2 }),
            ("smilodon|wielki kot", Beast with { Head = BeastHead.Cat, Body = 0xb08a58, Belly = 0xe0ccaa, Accent = 0x7a5a38, Thick = 1.2 }),
            ("lion", Beast with { Head = BeastHead.Cat, Body = 0xc89a54, Belly = 0xe8cc98, Accent = 0x7a4a28, Mane = true }),
            ("chimera", Beast with { Head = BeastHead.Cat, Body = 0xb88a4a, Belly = 0xe0c088, Accent = 0x7a3a28, Heads = 3, Wings = 2, Mane = true, Tail = 3 }),
            ("manticore (scorpion", Beast with { Head = BeastHead.Human, Body = 0xb07a44, Belly = 0xd8b080, Accent = 0x6a3420, Wings = 2, Tail = 5 }),
            ("manticore", Beast with { Head = BeastHead.Human, Body = 0xb07a44, Belly = 0xd8b080, Accent = 0x6a3420, Wings = 2, Tail = 4, Spikes = true }),
            ("sphinx", Beast with { Head = BeastHead.Human, Body = 0xc8a060, Belly = 0xe8d0a0, Accent = 0x3a4a7a, Wings = 1 }),
            ("lamia", Beast with { Head = BeastHead.Human, Body = 0xb08c5c, Belly = 0xd8bc90, Accent = 0x5a3040, Neck = 1.2 }),
            ("bandersnatch", Beast with { Head = BeastHead.Dragon, Body = 0x5a5a8a, Belly = 0x9a98c0, Accent = 0xd8d0c0, Spikes = true, Tail = 4, Mane = true }),
            ("smaranava|vicharamuni", Beast with { Head = BeastHead.Horse, Body = 0x4a8a78, Belly = 0xd8d0a0, Accent = 0xd8a040, Mane = true, Horns = true, Tail = 2, Neck = 0.6 }),
            ("krooth", Beast with { Head = BeastHead.Croc, Body = 0x5a6a4a, Belly = 0x9a9a70, Accent = 0x3a4430, Spikes = true, Tail = 3, Legs = 0.7 }),
            ("shuln|quai dau to", Beast with { Head = BeastHead.Bear, Body = 0x4a4048, Belly = 0x7a6a70, Accent = 0x8a90a0, Thick = 1.5, Legs = 0.7, Spikes = true }),
            ("cauthooj", new Creature { Plan = BodyPlan.Biped, Head = BeastHead.Beak, Body = 0x4a6a8a, Belly = 0xc8b060, Accent = 0xc84a3a, Mane = true, Tail = 2 }),
            ("cockatrice", new Creature { Plan = BodyPlan.Biped, Head = BeastHead.Beak, Body = 0x8a8a4a, Belly = 0xd8c070, Accent = 0xb83a34, Mane = true, Wings = 2, Tail = 3 }),
            ("winged chupacabra", Beast with { Head = BeastHead.Rodent, Body = 0x6a6a5a, Belly = 0x9a987a, Accent = 0x4a3a44, Spikes = true, Wings = 2 }),
            ("chupacabra", Beast with { Head = BeastHead.Rodent, Body = 0x6a6a5a, Belly = 0x9a987a, Accent = 0x4a3a44, Spikes = true }),
            ("slurk", new Creature { Plan = BodyPlan.Quadruped, Head = BeastHead.Turtle, Body = 0xb8b89a, Belly = 0xd8d4b8, Accent = 0x8a8a70, Legs = 0.6, Thick = 1.3, Tail = 0 }),
            ("poracha", Beast with { Head = BeastHead.Croc, Body = 0x4a7a6a, Belly = 0x9ab8a0, Accent = 0x2f4a44, Legs = 0.7, Tail = 3 }),
            ("gargoyle", Person(HeadShape.Fiend, 0x7a7e86, OutfitStyle.Rags, 0x6a6e76) with { Wings = 2, WingColor = 0x5a5e68, Horns = true, Tail = true, Weapon = WeaponLook.Claws }),
            ("gorilla|gigantopithecus|megaprimatus|małpa", new Creature { Plan = BodyPlan.Quadruped, Head = BeastHead.Ape, Body = 0x3f3a40, Belly = 0x7a6a62, Accent = 0x2a262c, Thick = 1.4, Tail = 0, Neck = 0.4 }),
            ("yeti", Person(HeadShape.Hyena, 0xd8e0e8, OutfitStyle.Fur, 0xd8e0e8) with { Bulk = 1.35, Weapon = WeaponLook.Claws }),
            ("minotaur", Person(HeadShape.Bull, 0x7a5038, OutfitStyle.Fur, 0x6a4a34) with { Bulk = 1.3, Weapon = WeaponLook.Axe }),
            ("rakshasa|raja-krodha|raktavarna", Person(HeadShape.Cat, 0xd0843a, OutfitStyle.Robe, 0x8a2f38, 0xd8a840) with { Tail = true }),

            // wodne i węże
            ("shark|megalodon", new Creature { Plan = BodyPlan.Fish, Body = 0x5f6f80, Belly = 0xd0d6d8, Accent = 0x3a4654 }),
            ("orca", new Creature { Plan = BodyPlan.Fish, Body = 0x24262e, Belly = 0xe8ecec, Accent = 0xe8ecec, Thick = 1.2 }),
            ("dolphin", new Creature { Plan = BodyPlan.Fish, Body = 0x7a90a0, Belly = 0xd8e0e0, Accent = 0x5a7080 }),
            ("eel|con rit", new Creature { Plan = BodyPlan.Serpent, Body = 0x4a6a5a, Belly = 0xb0b890, Accent = 0xd8c850, Pattern = 2 }),
            ("sea serpent", new Creature { Plan = BodyPlan.Serpent, Head = BeastHead.Dragon, Body = 0x2f6a7a, Belly = 0xa8d0c0, Accent = 0x3a9a8a, Spikes = true, Thick = 1.2 }),
            ("quetz coatl", new Creature { Plan = BodyPlan.Serpent, Head = BeastHead.Dragon, Body = 0x2f8a5a, Belly = 0xe0c860, Accent = 0xd84a3a, Wings = 1, Spikes = true }),
            ("octopus", new Creature { Plan = BodyPlan.Tentacles, Body = 0xb05a48, Belly = 0xe8b8a0, Accent = 0x8a3a34 }),
            ("kraken", new Creature { Plan = BodyPlan.Tentacles, Body = 0x5a4a7a, Belly = 0xb0a0c8, Accent = 0x3a2a54, Thick = 1.15 }),
            ("viper|żmija", new Creature { Plan = BodyPlan.Serpent, Body = 0x6a8a3a, Belly = 0xd0c888, Accent = 0x34481f, Pattern = 2, Thick = 0.8 }),
            ("anaconda|python|snake|wąż", new Creature { Plan = BodyPlan.Serpent, Body = 0x7a7a3a, Belly = 0xd0c080, Accent = 0x3a3420, Pattern = 2 }),
            ("magma worm", new Creature { Plan = BodyPlan.Worm, Body = 0x7a2a1c, Belly = 0xe0702a, Flaming = true }),
            ("firewyrm", new Creature { Plan = BodyPlan.Serpent, Head = BeastHead.Dragon, Body = 0xc84a1f, Belly = 0xf8c050, Accent = 0xf09030, Spikes = true, Thick = 1.2 }),
            ("worm", new Creature { Plan = BodyPlan.Worm, Body = 0x8a5a5a, Belly = 0xb08a78 }),
            ("mukradi", new Creature { Plan = BodyPlan.Insect, Body = 0x5a4a6a, Accent = 0xc87a3a, Long = 1.7, Horns = true, Pattern = 1 }),
            ("mantis", new Creature { Plan = BodyPlan.Insect, Body = 0x5f8a3a, Accent = 0x3a5a28, Wings = 3, Horns = true, Eyes = 0xf0e060 }),

            // pajęczaki i owady
            ("tarantula", new Creature { Plan = BodyPlan.Arachnid, Body = 0x6a4a3a, Accent = 0xb0683a, Eyes = 0xf0c040, Thick = 1.15 }),
            ("spider|pająk", new Creature { Plan = BodyPlan.Arachnid, Body = 0x54484c, Accent = 0x9a3a34, Eyes = 0xf04a3a, Pattern = 1 }),
            ("flash beetle", new Creature { Plan = BodyPlan.Insect, Body = 0x4a3a30, Accent = 0xc8b83a, Shell = true, Eyes = 0xf8f0a0 }),
            ("stag beetle", new Creature { Plan = BodyPlan.Insect, Body = 0x3a2a28, Accent = 0x5a2e28, Shell = true, Horns = true }),
            ("centipede", new Creature { Plan = BodyPlan.Insect, Body = 0x8a4a2a, Accent = 0xc87a34, Long = 1.7, Thick = 0.8 }),
            ("giant ant|ankhrav", new Creature { Plan = BodyPlan.Insect, Body = 0x6a4a34, Accent = 0x8a8a4a, Horns = true, Long = 1.1 }),
            ("scorpion|skorpion", new Creature { Plan = BodyPlan.Insect, Body = 0x6a4632, Accent = 0x3a2420, Tail = 5, Horns = true }),
            ("wasp", new Creature { Plan = BodyPlan.Insect, Body = 0xc8a030, Accent = 0x2a2420, Wings = 3, Pattern = 1 }),
            ("vescavor", new Creature { Plan = BodyPlan.Insect, Body = 0x5a2a4a, Accent = 0xa83a5a, Wings = 3, Horns = true, Eyes = 0xff5030 }),
            ("reefclaw", new Creature { Plan = BodyPlan.Crab, Body = 0xa84a3a, Belly = 0xd8a080, Accent = 0x5a2a28 }),

            // dinozaury i gady
            ("compsognathus|velociraptor|deinonychus|raptor", new Creature { Plan = BodyPlan.Biped, Head = BeastHead.Raptor, Body = 0x8a7a42, Belly = 0xd0c088, Accent = 0x4a3a24, Pattern = 1, Tail = 3 }),
            ("tyrannosaurus", new Creature { Plan = BodyPlan.Biped, Head = BeastHead.Dragon, Body = 0x6a5a3c, Belly = 0xb8a070, Accent = 0x3f3424, Pattern = 1, Tail = 3, Thick = 1.25 }),
            ("pachycephalosaurus|hadrosaurid", new Creature { Plan = BodyPlan.Biped, Head = BeastHead.Turtle, Body = 0x5a7a5a, Belly = 0xb8b880, Accent = 0x9a5a3a, Tail = 3, Thick = 1.15 }),
            ("ankylosaurus", Beast with { Head = BeastHead.Turtle, Body = 0x7a6a4a, Belly = 0xb0a078, Accent = 0x5a4a34, Shell = true, Spikes = true, Tail = 4, Legs = 0.6 }),
            ("stegosaurus", Beast with { Head = BeastHead.Turtle, Body = 0x5a7a48, Belly = 0xb0b078, Accent = 0xb06a3a, Spikes = true, Tail = 3, Thick = 1.4 }),
            ("triceratops", Beast with { Head = BeastHead.Rhino, Body = 0x7a7a58, Belly = 0xb0a880, Accent = 0x5a4a38, Tail = 3, Thick = 1.4, Legs = 0.9 }),
            ("brontosaurus", Beast with { Head = BeastHead.Turtle, Body = 0x6a7a7a, Belly = 0xa8b0a0, Accent = 0x4a5658, Neck = 3, Tail = 3, Thick = 1.5, Long = 1.1 }),
            ("hydra", Beast with { Head = BeastHead.Dragon, Body = 0x3f7a5a, Belly = 0xb8c088, Accent = 0x2a5040, Heads = 5, Neck = 1.6, Tail = 3, Thick = 1.3 }),
            ("deinosuchus|crocodile|krokodyl", Beast with { Head = BeastHead.Croc, Body = 0x4f6a3a, Belly = 0xa8a878, Accent = 0x344828, Legs = 0.5, Tail = 3, Long = 1.2, Spikes = true }),
            ("basilisk", Beast with { Head = BeastHead.Croc, Body = 0x6a7a4a, Belly = 0xc0b880, Accent = 0x3f4a2a, Legs = 0.6, Tail = 3, Spikes = true, Eyes = 0x60ff70 }),
            ("frilled lizard", Beast with { Head = BeastHead.Croc, Body = 0xa87a42, Belly = 0xe0c890, Accent = 0xc84a30, Mane = true, Tail = 3, Legs = 0.7 }),
            ("gecko|monitor", Beast with { Head = BeastHead.Croc, Body = 0x5a8a5a, Belly = 0xc0c890, Accent = 0xc87a3a, Legs = 0.6, Tail = 3, Pattern = 2 }),

            // latające
            ("pteranodon|quetzalcoatlus", new Creature { Plan = BodyPlan.Flyer, Head = BeastHead.Raptor, Body = 0x8a6a5a, Belly = 0xc8a890, Accent = 0x6a4a44, Wings = 2 }),
            ("bat|nietoperz", new Creature { Plan = BodyPlan.Flyer, Head = BeastHead.Rodent, Body = 0x4a3f4a, Belly = 0x7a6a70, Accent = 0x5a3a44, Wings = 2 }),
            ("phoenix", new Creature { Plan = BodyPlan.Flyer, Head = BeastHead.Beak, Body = 0xe0702a, Belly = 0xf8c84a, Accent = 0xf8e080, Wings = 1, Flaming = true }),
            ("harpy", Person(HeadShape.Human, 0xd0a080, OutfitStyle.Rags, 0x6a5040) with { Wings = 1, WingColor = 0x7a5a44, Hair = HairStyle.Long, HairColor = 0x3a2a30, Weapon = WeaponLook.Claws }),
            ("hawk|eagle|roc|bird|ptak", new Creature { Plan = BodyPlan.Flyer, Head = BeastHead.Beak, Body = 0x6f4e34, Belly = 0xe0d8c8, Accent = 0x4a3426, Wings = 1 }),

            // nieumarli
            ("crawling hand", new Creature { Plan = BodyPlan.Hand, Body = 0x8a9a78 }),
            ("skeletal hulk|skeletal giant", Person(HeadShape.Skull, 0xd8d0b8, OutfitStyle.Rags, 0x6a4a38) with { GlowingEyes = true, Eyes = 0xf05030, Bulk = 1.2 }),
            ("skeletal champion", Person(HeadShape.Skull, 0xd8d0b8, OutfitStyle.Plate, 0x5a2a34) with { GlowingEyes = true, Eyes = 0xf05030, Headgear = HeadgearStyle.Helmet, Metal = 0x7a7a80, Shield = true }),
            ("skulltaker", new Creature { Plan = BodyPlan.Mound, Body = 0xc8c0a8, Belly = 0x8a8270, Accent = 0x5a5244, Eyes = 0xf05030 }),
            ("skeleton", Person(HeadShape.Skull, 0xd8d0b8, OutfitStyle.Rags, 0x5a4438) with { GlowingEyes = true, Eyes = 0xf05030 }),
            ("dullahan|graveknight", Person(HeadShape.Skull, 0xa8a0a0, OutfitStyle.Plate, 0x2f3a5a, 0x3a2a5a) with { Headgear = HeadgearStyle.FullHelm, GlowingEyes = true, Eyes = 0x70d8f0, Metal = 0x484c5a, Cape = true }),
            ("lich", Person(HeadShape.Skull, 0xc8c0a8, OutfitStyle.Robe, 0x3a2a5a, 0xc09a3c) with { Headgear = HeadgearStyle.Crown, GlowingEyes = true, Eyes = 0x60e8a0, Weapon = WeaponLook.Staff, Cape = true }),
            ("death|reaper", Person(HeadShape.Skull, 0xd0c8b8, OutfitStyle.Robe, 0x24222c, 0x24222c) with { Headgear = HeadgearStyle.Hood, GlowingEyes = true, Eyes = 0x80d0f0, Weapon = WeaponLook.Polearm, Cape = true, Ghostly = true }),
            ("mummy pharaoh", Person(HeadShape.Ghoul, 0xc8b88c, OutfitStyle.Chain, 0x2f6a7a, 0xd8a840) with { Metal = 0xc8b88c, Headgear = HeadgearStyle.Crown, GlowingEyes = true, Eyes = 0x60d8e0 }),
            ("mummy", Person(HeadShape.Ghoul, 0xc8b88c, OutfitStyle.Chain, 0xb8a878, 0x9a8a60) with { Metal = 0xc8b88c, GlowingEyes = true, Eyes = 0xf0a040, Weapon = WeaponLook.Claws }),
            ("vampire", Person(HeadShape.Fiend, 0xd8d0d8, OutfitStyle.Tunic, 0x2a2430, 0x8a1f2a) with { Hair = HairStyle.Long, HairColor = 0x201c26, Cape = true, GlowingEyes = true, Eyes = 0xf03030 }),
            ("zombie hulk|zombie brute", Person(HeadShape.Ghoul, 0x7a8a68, OutfitStyle.Rags, 0x4a4438) with { Bulk = 1.4, Weapon = WeaponLook.Claws }),
            ("warsworn", new Creature { Plan = BodyPlan.Mound, Body = 0x6a5a58, Belly = 0x8a7a70, Accent = 0x9aa0a8, Eyes = 0xf04030 }),
            ("ghoul|ghul|zombie|herexen|wight|revenant", Person(HeadShape.Ghoul, 0x8a9a80, OutfitStyle.Rags, 0x4f4640) with { Weapon = WeaponLook.Claws, Hair = HairStyle.Spiky, HairColor = 0x3a3a38 }),
            ("shadow giant", Person(HeadShape.Human, 0x4a4858, OutfitStyle.Fur, 0x2a2834) with { GlowingEyes = true, Eyes = 0xb080f0, Bulk = 1.3 }),
            ("shadow", Person(HeadShape.Ghoul, 0x2a2834, OutfitStyle.Robe, 0x24222e) with { Ghostly = true, GlowingEyes = true, Eyes = 0xd0c0f0, Weapon = WeaponLook.Claws }),
            ("phantom knight", Person(HeadShape.Skull, 0x8ab8d0, OutfitStyle.Plate, 0x5a8aa8) with { Ghostly = true, Metal = 0x9ac0d8, Headgear = HeadgearStyle.FullHelm, GlowingEyes = true, Eyes = 0xe0ffff, Shield = true }),
            ("phantom beast", Beast with { Body = 0x8ab8d8, Belly = 0xc0e0f0, Accent = 0x5a88a8, Ghostly = true, Eyes = 0xffffff, Tail = 2 }),
            ("banshee|poltergeist|dybbuk|wraith|ghost commoner|ghost mage", Person(HeadShape.Ghoul, 0xa8c8d8, OutfitStyle.Robe, 0x6a94b0, 0x9ac0d8) with { Ghostly = true, Hair = HairStyle.Long, HairColor = 0xc0d8e4, GlowingEyes = true, Eyes = 0xe8ffff, Weapon = WeaponLook.Claws }),

            // konstrukty
            ("animated broom", new Creature { Plan = BodyPlan.Object, Body = 0x8a5a34, Accent = 0xc8a050 }),
            ("animated armor", Person(HeadShape.Skull, 0x2a2834, OutfitStyle.Plate, 0x34507e) with { Headgear = HeadgearStyle.FullHelm, GlowingEyes = true, Eyes = 0x70c8f8 }),
            ("soulbound homunculus|homunculus", Person(HeadShape.Fiend, 0xa88a78, OutfitStyle.Rags, 0x7a5a4a) with { Wings = 2, WingColor = 0x8a5a54 }),
            ("soulbound doll", Person(HeadShape.Mask, 0xf0dcc8, OutfitStyle.Tunic, 0x8a4a7a) with { Hair = HairStyle.Bob, HairColor = 0x7a4a2a, Eyes = 0x2f5a8a }),
            ("scarecrow", Person(HeadShape.Mask, 0xc8a868, OutfitStyle.Rags, 0x5a4a34) with { Headgear = HeadgearStyle.StrawHat, GlowingEyes = true, Eyes = 0xf09030, Weapon = WeaponLook.Claws }),
            ("statue|stone bulwark", Person(HeadShape.Stone, 0x9a9a98, OutfitStyle.Plate, 0x8a8a88, 0x7a7a78) with { Metal = 0xa0a09c, Bulk = 1.2 }),
            ("charnel creation", Person(HeadShape.Ghoul, 0x9a7a70, OutfitStyle.Rags, 0x5a4a48) with { Bulk = 1.45, Weapon = WeaponLook.Claws }),
            ("clay effigy", Person(HeadShape.Stone, 0xa87850, OutfitStyle.Rags, 0x8a6040) with { Bulk = 1.4 }),
            ("iron warden|guthallath", Person(HeadShape.Stone, 0x6a707c, OutfitStyle.Plate, 0x4a505c) with { Metal = 0x6a707c, Headgear = HeadgearStyle.FullHelm, GlowingEyes = true, Eyes = 0xff8030, Bulk = 1.45 }),
            ("noxious needler", new Creature { Plan = BodyPlan.Arachnid, Body = 0x6a7480, Accent = 0x7ac850, Eyes = 0x90ff60 }),
            ("paleohemoth|aolaz", Beast with { Head = BeastHead.Elephant, Body = 0x8a8478, Belly = 0xb0a894, Accent = 0x5a5a60, Thick = 1.6, Legs = 1.1, Eyes = 0x70d8f8 }),

            // żywioły
            ("fire scamp", Person(HeadShape.Fiend, 0xd8602a, OutfitStyle.Rags, 0xb83a1c) with { Wings = 2, WingColor = 0xe08a30, GlowingEyes = true, Eyes = 0xfff080, Weapon = WeaponLook.Claws }),
            ("earth scamp", Person(HeadShape.Fiend, 0x8a7a5a, OutfitStyle.Rags, 0x6a5a40) with { Wings = 2, WingColor = 0x6a6050, GlowingEyes = true, Eyes = 0xf0e080, Weapon = WeaponLook.Claws }),
            ("water scamp", Person(HeadShape.Fiend, 0x4a8ac0, OutfitStyle.Rags, 0x2f6a9a) with { Wings = 2, WingColor = 0x6ab0d8, GlowingEyes = true, Eyes = 0xe0ffff, Weapon = WeaponLook.Claws }),
            ("air scamp", Person(HeadShape.Fiend, 0xb8d0e0, OutfitStyle.Rags, 0x8ab0c8) with { Wings = 2, WingColor = 0xd8e8f0, GlowingEyes = true, Eyes = 0xffffff, Weapon = WeaponLook.Claws }),
            ("ifrit|jann|jaathoom|faydhaan|jabali", Person(HeadShape.Fiend, 0xb8603a, OutfitStyle.Leather, 0x8a2f38, 0xe0b040) with { Hair = HairStyle.Ponytail, HairColor = 0x2a1c20, Horns = true, Beard = BeardStyle.Short }),
            ("wildfire|inferno", new Creature { Plan = BodyPlan.Fire, Body = 0xe0601f }),
            ("whirlwind|hurricane|phade", new Creature { Plan = BodyPlan.Air, Body = 0x9ab8d0 }),
            ("waterfall|tsunami|quatoid", new Creature { Plan = BodyPlan.Water, Body = 0x3a7ac0 }),
            ("landslide|avalanche|stone mauler", new Creature { Plan = BodyPlan.Earth, Body = 0x7f6f5c, Accent = 0x5a8a3a }),

            // rośliny
            ("leshy", Person(HeadShape.Leshy, 0x7aa050, OutfitStyle.Tunic, 0x5a7a3a, 0xc87a30) with { Height = 0.75 }),
            ("dryad", Person(HeadShape.Elf, 0xa8b878, OutfitStyle.Robe, 0x4f7a3a, 0xc8a050) with { Hair = HairStyle.Long, HairColor = 0x5f8a3a }),
            ("troll", Person(HeadShape.Goblin, 0x5a7a4a, OutfitStyle.Rags, 0x4a4030) with { Bulk = 1.25, Weapon = WeaponLook.Claws, Hair = HairStyle.Spiky, HairColor = 0x2f4a30 }),
            ("flytrap|dezullon", new Creature { Plan = BodyPlan.Flytrap, Body = 0x4f7a3a, Accent = 0xb03a5a }),
            ("sprigjack|twigjack|arboreal|awakened tree|młode drzewo", new Creature { Plan = BodyPlan.Tree, Body = 0x6a4a34, Accent = 0x5a8a3c, Eyes = 0xf0e060 }),
            ("heap|ofalth|terotricus", new Creature { Plan = BodyPlan.Mound, Body = 0x4a5a3a, Accent = 0x7a8a3f, Eyes = 0xf0d040 }),
            ("fungus", Person(HeadShape.Leshy, 0xc8a898, OutfitStyle.Tunic, 0x8a5a6a) with { Height = 0.75 }),

            // śluzy i aberracje
            ("tar|omox", new Creature { Plan = BodyPlan.Ooze, Body = 0x34303a, Belly = 0xd0b060 }),
            ("tomb jelly|string slime", new Creature { Plan = BodyPlan.Ooze, Body = 0xb8a86a, Belly = 0xf0e8b0 }),
            ("ooze|globster|slime", new Creature { Plan = BodyPlan.Ooze, Body = 0x5f9a4a, Belly = 0xe0f0b0 }),
            ("wisp", new Creature { Plan = BodyPlan.Orb, Body = 0x8ad8e8, Eyes = 0xffffff }),
            ("grindylow", Person(HeadShape.Goblin, 0x5a8a80, OutfitStyle.Rags, 0x3a5a5a) with { Tail = true }),
            ("envyspawn|gluttonyspawn|greedspawn|lustspawn|pridespawn|slothspawn|wrathspawn", Person(HeadShape.Stone, 0xc8a890, OutfitStyle.Rags, 0x8a5a4a) with { Weapon = WeaponLook.Claws, Bulk = 1.15 }),
            ("bogwid|gogiteth|jah-tohl|irnakurse|rhu-chalik|vidileth|quelaunt|gosreg", new Creature { Plan = BodyPlan.Tentacles, Body = 0x7a5a7a, Belly = 0xc8a8b8, Accent = 0x4a344a, Heads = 2 }),
            ("xoarian|grikkitog", new Creature { Plan = BodyPlan.Tentacles, Body = 0xc88a90, Belly = 0xf0c8c0, Accent = 0x8a4a5a }),
            ("grothlut|larval", new Creature { Plan = BodyPlan.Mound, Body = 0xb08a78, Accent = 0x7a5a50, Eyes = 0xf0f0c0 }),
            ("ugothol|zecui|nilith", Person(HeadShape.Squid, 0x8a8aa8, OutfitStyle.Robe, 0x3a3a54) with { GlowingEyes = true, Eyes = 0xe0e060 }),

            // czarty i niebianie
            ("imp|cacodaemon|cythnigot|pusk|ort", Person(HeadShape.Fiend, 0xb04a3a, OutfitStyle.Rags, 0x6a2420) with { Wings = 2, WingColor = 0x7a2a28, Horns = true, Tail = true, Weapon = WeaponLook.Claws }),
            ("augnagar|thulgant|vrolikai|leukodaemon|astradaemon", new Creature { Plan = BodyPlan.Arachnid, Body = 0x6a3a44, Accent = 0xd06a3a, Eyes = 0xffd040, Thick = 1.2, Pattern = 1 }),
            ("succubus|gylou|seraptis", Person(HeadShape.Fiend, 0xd89a98, OutfitStyle.Leather, 0x5a2034, 0xb83a4a) with { Hair = HairStyle.Long, HairColor = 0x2a1a24, Wings = 2, WingColor = 0x6a2438, Horns = true, Tail = true }),
            ("arbiter|cassisian|nosoi|voidworm", new Creature { Plan = BodyPlan.Orb, Body = 0xd8c070, Wings = 1, Accent = 0xf0ece0, Eyes = 0x60a0e0 }),
            ("treerazer|shemhazian|nessari", Person(HeadShape.Fiend, 0x5a6a3a, OutfitStyle.Plate, 0x5a2420) with { Metal = 0x4a4038, Wings = 2, WingColor = 0x4a2a24, Horns = true, Tail = true, Bulk = 1.25, GlowingEyes = true, Eyes = 0xff5020 }),
            ("axiomite|akhana|yamaraj|keketar", Person(HeadShape.Mask, 0xc8b8e0, OutfitStyle.Robe, 0x4a4a8a, 0xd8c070) with { GlowingEyes = true, Eyes = 0xf0f0ff }),

            // baśniowe
            ("mitflit|pugwampi|jinkin", Person(HeadShape.Goblin, 0x6a84a8, OutfitStyle.Rags, 0x5a4a3a) with { Height = 0.8 }),
            ("redcap", Person(HeadShape.Gnome, 0xc88c70, OutfitStyle.Leather, 0x5a3a34) with { Headgear = HeadgearStyle.WizardHat, Main = 0xa82a2a, Beard = BeardStyle.Long, HairColor = 0xd8d4cc, Weapon = WeaponLook.Polearm, Height = 0.75 }),
            ("satyr", Person(HeadShape.Human, 0xb8845c, OutfitStyle.Fur, 0x5a4030) with { Horns = true, Beard = BeardStyle.Short, Hair = HairStyle.Curly }),
            ("naiad", Person(HeadShape.Elf, 0x9ac8c8, OutfitStyle.Robe, 0x3a8aa0, 0xc8e8e8) with { Hair = HairStyle.Long, HairColor = 0x2f7a8a }),
            ("sprite|pixie|tooth fairy|draxie|gimmerling|pukwudgie", Person(HeadShape.Elf, 0xe8c8a8, OutfitStyle.Tunic, 0x5a9a5a, 0xe0b0d0) with { Wings = 3, WingColor = 0xd0e8f0, Hair = HairStyle.Short, HairColor = 0xc87ab0, Height = 0.8 }),
            ("vilderavn", Person(HeadShape.Bird, 0x2a2a38, OutfitStyle.Plate, 0x2a2438) with { Metal = 0x3a3a4c, Cape = true, Wings = 1, WingColor = 0x2a2a38 }),
            ("norn", Person(HeadShape.Human, 0xd0c0d0, OutfitStyle.Robe, 0x4a3a6a) with { Headgear = HeadgearStyle.Hood }),

            // olbrzymy
            ("cyclops", Person(HeadShape.Cyclops, 0xb8906a, OutfitStyle.Fur, 0x6a4a34) with { Bulk = 1.3 }),
            ("frost giant|snow oni", Person(HeadShape.Human, 0xa8c0d8, OutfitStyle.Fur, 0x5a6a8a) with { Hair = HairStyle.Braids, HairColor = 0xe0e8f0, Beard = BeardStyle.Braided, Bulk = 1.25, Headgear = HeadgearStyle.HornedHelm }),
            ("fire giant|caldera oni", Person(HeadShape.Human, 0x7a4038, OutfitStyle.Plate, 0x5a2420) with { Hair = HairStyle.Mohawk, HairColor = 0xf08030, Beard = BeardStyle.Long, Bulk = 1.25, Metal = 0x4a464c }),
            ("cloud giant", Person(HeadShape.Human, 0xc8d4e4, OutfitStyle.Tunic, 0x5a7ab0, 0xe0c060) with { Hair = HairStyle.Long, HairColor = 0xf0f0f4, Bulk = 1.15, Cape = true }),
            ("stone giant|rune giant", Person(HeadShape.Stone, 0x9a9488, OutfitStyle.Fur, 0x6a6258) with { Bulk = 1.3 }),
            ("marsh giant", Person(HeadShape.Fish, 0x6a8a6a, OutfitStyle.Rags, 0x4a5a40) with { Bulk = 1.35 }),
            ("oni", Person(HeadShape.Orc, 0xb04a44, OutfitStyle.Leather, 0x3a3a5a, 0xd8a840) with { Horns = true, Bulk = 1.25, Hair = HairStyle.Long, HairColor = 0xe0dcd4 }),
            ("ogre|ogr", Person(HeadShape.Orc, 0xb89470, OutfitStyle.Fur, 0x6a4a34) with { Bulk = 1.4, Hair = HairStyle.Spiky, HairColor = 0x3a2e28, Weapon = WeaponLook.Club }),

            // ludy
            ("hobgoblin general", Person(HeadShape.Hobgoblin, 0x8a8a86, OutfitStyle.Plate, 0x8a2f38) with { Headgear = HeadgearStyle.HornedHelm, Cape = true, Shield = true }),
            ("hobgoblin", Person(HeadShape.Hobgoblin, 0x8a8a86, OutfitStyle.Chain, 0x6a2a30) with { Headgear = HeadgearStyle.Helmet }),
            ("bugbear", Person(HeadShape.Goblin, 0x8a6a48, OutfitStyle.Fur, 0x5a4030) with { Bulk = 1.25 }),
            ("goblin pyro", Person(HeadShape.Goblin, 0x7a9a48, OutfitStyle.Leather, 0x8a4a20) with { Height = 0.75, Weapon = WeaponLook.Torch, Headgear = HeadgearStyle.Bandana }),
            ("goblin war chanter", Person(HeadShape.Goblin, 0x7a9a48, OutfitStyle.Tunic, 0x6a4a86) with { Height = 0.75, Headgear = HeadgearStyle.FeatherCap }),
            ("goblin commando", Person(HeadShape.Goblin, 0x6c8f42, OutfitStyle.Leather, 0x4a4a34) with { Height = 0.75, Headgear = HeadgearStyle.Helmet }),
            ("goblin", Person(HeadShape.Goblin, 0x7a9a48, OutfitStyle.Rags, 0x7a4c2c) with { Height = 0.75, Hair = HairStyle.Spiky, HairColor = 0x2a2420 }),
            ("kobold cavern mage", Person(HeadShape.Kobold, 0x4a7a9a, OutfitStyle.Robe, 0x5a3a7a) with { Height = 0.75, Tail = true, Weapon = WeaponLook.Staff }),
            ("kobold", Person(HeadShape.Kobold, 0xb0503a, OutfitStyle.Leather, 0x5a4634) with { Height = 0.75, Tail = true }),
            ("orc commander", Person(HeadShape.Orc, 0x5f8a5a, OutfitStyle.Plate, 0x7a2a28) with { Headgear = HeadgearStyle.HornedHelm, Bulk = 1.2, Cape = true }),
            ("orc|ork", Person(HeadShape.Orc, 0x6f925a, OutfitStyle.Fur, 0x6a4430) with { Bulk = 1.18, Hair = HairStyle.Braids, HairColor = 0x221c20, Weapon = WeaponLook.Axe }),
            ("lizardfolk stargazer|boggard swampseer|bone prophet", Person(HeadShape.Lizard, 0x5a8a6a, OutfitStyle.Robe, 0x6a5a3a) with { Tail = true, Weapon = WeaponLook.Staff }),
            ("boggard", Person(HeadShape.Frog, 0x5f8a4a, OutfitStyle.Rags, 0x5a4a34) with { Bulk = 1.15 }),
            ("lizardfolk|xulgath", Person(HeadShape.Lizard, 0x4f8a5a, OutfitStyle.Leather, 0x6a5038) with { Tail = true }),
            ("serpentfolk|coil spy|aapoph", Person(HeadShape.Snake, 0x6a8a4a, OutfitStyle.Tunic, 0x5a3a6a, 0xd0a840) with { Tail = true }),
            ("medusa", Person(HeadShape.Snake, 0x8aa870, OutfitStyle.Robe, 0x3a6a5a, 0xd8b050) with { GlowingEyes = true, Eyes = 0xf0f060 }),
            ("dwarf|hryngar", Person(HeadShape.Dwarf, 0xc89878, OutfitStyle.Chain, 0x5a3a34) with { Height = 0.8, Bulk = 1.15, Beard = BeardStyle.Braided, HairColor = 0x8a4a2a, Hair = HairStyle.Short }),
            ("elf|aiuvarin", Person(HeadShape.Elf, 0xe8c8a4, OutfitStyle.Leather, 0x3f6a3f) with { Hair = HairStyle.Long, HairColor = 0xd8c078 }),
            ("umbral gnome", Person(HeadShape.Gnome, 0x8a8494, OutfitStyle.Leather, 0x3a3a4a) with { Height = 0.75, Hair = HairStyle.Spiky, HairColor = 0xc8c4d0 }),
            ("gnome", Person(HeadShape.Gnome, 0xe0b088, OutfitStyle.Tunic, 0x2b6a70, 0xe0b040) with { Height = 0.75, Hair = HairStyle.Curly, HairColor = 0x8a2f6a, Headgear = HeadgearStyle.FeatherCap }),
            ("halfling", Person(HeadShape.Human, 0xd8a47c, OutfitStyle.Tunic, 0x5a6a3a) with { Height = 0.75, Hair = HairStyle.Curly, HairColor = 0x6a4228 }),
            ("catfolk", Person(HeadShape.Cat, 0xc8904c, OutfitStyle.Leather, 0x6a3a3a) with { Tail = true }),
            ("kholo", Person(HeadShape.Hyena, 0xa88858, OutfitStyle.Fur, 0x6a4a34) with { Bulk = 1.1 }),
            ("ratfolk", Person(HeadShape.Rat, 0x8a7a6c, OutfitStyle.Leather, 0x5a4a5a) with { Height = 0.78, Tail = true }),
            ("tengu", Person(HeadShape.Bird, 0x34384a, OutfitStyle.Leather, 0x4a3a5a)),
            ("azarketi|merfolk|sedacthy|athamaru", Person(HeadShape.Fish, 0x5a9a9a, OutfitStyle.Leather, 0x2f5a6a, 0xd8b060) with { Weapon = WeaponLook.Spear }),
            ("caligni|dero|duskwalker", Person(HeadShape.Hobgoblin, 0xa8a8b0, OutfitStyle.Leather, 0x2a2a38) with { Hair = HairStyle.Spiky, HairColor = 0xd8d8dc, Headgear = HeadgearStyle.Hood, GlowingEyes = true, Eyes = 0xc0b0f0, Height = 0.85 }),
            ("hag", Person(HeadShape.Goblin, 0x7a8a78, OutfitStyle.Robe, 0x4a3a4a, 0x7a6a3a) with { Hair = HairStyle.Long, HairColor = 0x8a8a84, Weapon = WeaponLook.Claws }),
            ("shining child", Person(HeadShape.Mask, 0xf8f0c0, OutfitStyle.Robe, 0xf0e090, 0xffffff) with { GlowingEyes = true, Eyes = 0xffffff, Height = 0.8 }),
            ("dromaar", Person(HeadShape.Orc, 0x9aa078, OutfitStyle.Fur, 0x6a5038) with { Hair = HairStyle.Ponytail, HairColor = 0x2a2220 }),
            ("dhampir|wizard|elementalist|changeling|pitborn", Person(HeadShape.Human, 0xd8bca8, OutfitStyle.Robe, 0x4a3a6a, 0xc09a3c) with { Hair = HairStyle.Long, HairColor = 0x3a2a34, Weapon = WeaponLook.Staff }),
            ("lawbringer", Person(HeadShape.Human, 0xe0b08c, OutfitStyle.Plate, 0xc8b060, 0xf0f0f0) with { Headgear = HeadgearStyle.Helmet, Cape = true, Shield = true })
        ];

        private static readonly Dictionary<string, Look> Families = new()
        {
            ["dragon"] = Dragon(0x8a3a34, 0xd8b078, 0x5a2428),
            ["beast"] = Beast with { Head = BeastHead.Bear, Thick = 1.2 },
            ["wolf"] = Beast with { Tail = 2 },
            ["fiend"] = Person(HeadShape.Fiend, 0xa8483c, OutfitStyle.Leather, 0x3a2028, 0xd8803a) with { Horns = true, Tail = true, Wings = 2, WingColor = 0x5a2028, GlowingEyes = true, Eyes = 0xffc040, Weapon = WeaponLook.Claws, Bulk = 1.1 },
            ["celestial"] = Person(HeadShape.Human, 0xf0d8b8, OutfitStyle.Plate, 0xe8e0c8, 0xe0b850) with { Metal = 0xd8c890, Wings = 1, WingColor = 0xf4f0e8, Hair = HairStyle.Long, HairColor = 0xe8d088, GlowingEyes = true, Eyes = 0x90d0ff },
            ["construct"] = Person(HeadShape.Stone, 0x8a8a90, OutfitStyle.Plate, 0x6a6a70) with { Bulk = 1.2 },
            ["aberration"] = new Creature { Plan = BodyPlan.Tentacles, Body = 0x7a5a7a, Belly = 0xc8a8b8, Accent = 0x4a344a },
            ["ghoul"] = Person(HeadShape.Ghoul, 0x8a9a80, OutfitStyle.Rags, 0x4f4640) with { Weapon = WeaponLook.Claws },
            ["fey"] = Person(HeadShape.Elf, 0xd8c8a8, OutfitStyle.Tunic, 0x4f7a4a) with { Wings = 3, Hair = HairStyle.Long, HairColor = 0x9a5a8a },
            ["lizard_beast"] = Beast with { Head = BeastHead.Croc, Body = 0x5a7a4a, Belly = 0xb8b880, Tail = 3, Legs = 0.7 },
            ["plant"] = new Creature { Plan = BodyPlan.Tree, Body = 0x6a4a34, Accent = 0x5a8a3c },
            ["ogre"] = Person(HeadShape.Orc, 0xb89470, OutfitStyle.Fur, 0x6a4a34) with { Bulk = 1.4 },
            ["lizard"] = Person(HeadShape.Lizard, 0x4f8a5a, OutfitStyle.Leather, 0x6a5038) with { Tail = true },
            ["ghost"] = Person(HeadShape.Ghoul, 0xa8c8d8, OutfitStyle.Robe, 0x6a94b0) with { Ghostly = true, GlowingEyes = true, Eyes = 0xffffff },
            ["insect"] = new Creature { Plan = BodyPlan.Insect, Body = 0x6a4a34, Accent = 0x4a3020 },
            ["bird"] = new Creature { Plan = BodyPlan.Flyer, Head = BeastHead.Beak, Body = 0x6f4e34, Belly = 0xe0d8c8, Wings = 1 },
            ["goblin"] = Person(HeadShape.Goblin, 0x7a9a48, OutfitStyle.Rags, 0x7a4c2c) with { Height = 0.75 },
            ["elemental_fire"] = new Creature { Plan = BodyPlan.Fire, Body = 0xe0601f },
            ["elemental_earth"] = new Creature { Plan = BodyPlan.Earth, Body = 0x7f6f5c, Accent = 0x5a8a3a },
            ["elemental_water"] = new Creature { Plan = BodyPlan.Water, Body = 0x3a7ac0 },
            ["elemental_air"] = new Creature { Plan = BodyPlan.Air, Body = 0x9ab8d0 },
            ["ooze"] = new Creature { Plan = BodyPlan.Ooze, Body = 0x5f9a4a, Belly = 0xe0f0b0 },
            ["skeleton"] = Person(HeadShape.Skull, 0xd8d0b8, OutfitStyle.Rags, 0x5a4438) with { GlowingEyes = true, Eyes = 0xf05030 },
            ["kobold"] = Person(HeadShape.Kobold, 0xb0503a, OutfitStyle.Leather, 0x5a4634) with { Height = 0.75, Tail = true },
            ["snake"] = new Creature { Plan = BodyPlan.Serpent, Body = 0x6a8a3a, Accent = 0x34481f, Pattern = 2 },
            ["orc"] = Person(HeadShape.Orc, 0x6f925a, OutfitStyle.Fur, 0x6a4430) with { Bulk = 1.18, Hair = HairStyle.Braids, HairColor = 0x221c20 },
            ["spider"] = new Creature { Plan = BodyPlan.Arachnid, Body = 0x54484c, Accent = 0x9a3a34, Eyes = 0xf04a3a, Pattern = 1 },
            ["boss_ash"] = Person(HeadShape.Skull, 0xb8a898, OutfitStyle.Plate, 0x3a1c20, 0x8a2418) with { Metal = 0x4a4450, Headgear = HeadgearStyle.Crown, Cape = true, GlowingEyes = true, Eyes = 0xff7a2a, Scale = 1.35 },
            ["poacher"] = Person(HeadShape.Human, 0xc88c60, OutfitStyle.Leather, 0x3f5a3a) with { Headgear = HeadgearStyle.Hood, Weapon = WeaponLook.Bow }
        };

        private static readonly Figure Stranger = Person(HeadShape.Human, 0xd8a078, OutfitStyle.Leather, 0x5a3f2c) with { Hair = HairStyle.Short };

        // Słowo musi zaczynać się na granicy wyrazu, żeby „ant” nie pasowało do „giant”
        private static bool Mentions(string name, string word)
        {
            int at = name.IndexOf(word, StringComparison.Ordinal);
            while (at >= 0)
            {
                bool start = at == 0 || !char.IsLetter(name[at - 1]);
                int end = at + word.Length;
                bool finish = end >= name.Length || !char.IsLetter(name[end]) || word.Length > 4;
                if (start && finish)
                    return true;
                at = name.IndexOf(word, at + 1, StringComparison.Ordinal);
            }
            return false;
        }

        private static Look Find(string name, string token)
        {
            foreach ((string words, Look look) in Rules)
            {
                if (words.Split('|').Any(word => Mentions(name, word)))
                    return look;
            }
            return Families.GetValueOrDefault(token, Stranger);
        }

        // Czy wygląd wynika z nazwy, a nie z ogólnej rodziny; do testów
        public static bool Knows(string name) => Rules.Any(r => r.Words.Split('|').Any(word => Mentions(name.ToLowerInvariant(), word)));
    }
}
