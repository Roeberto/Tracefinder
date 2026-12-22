using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Tracefinder.Gameplay;
using Tracefinder.Items;

namespace Tracefinder.Character
{
    public enum CompanionStage
    {
        Young,
        Mature,
        Nimble,
        Savage
    }

    public sealed record CompanionAttack(string Name, Dice.DiceSize Die, WeaponDamageType Type, bool Finesse = false, bool Agile = false);

    // Gatunek zwierzęcego towarzysza: modyfikatory w kolejności STR, DEX, CON, WIS, CHA
    public sealed record CompanionType(string Key, string Label, string Name, string Token, int[] Modifiers, int HitPoints, int SpeedFeet, SkillName Skill, CompanionAttack[] Attacks, string Maneuver, int ManeuverCost)
    {
        public bool Flies { get; init; }
        public bool IsMount { get; init; }
        public CreatureSize StartSize { get; init; } = CreatureSize.Small;
        public string Trait { get; init; } = "animal";
        public string Support { get; init; } = "";
    }

    // Zwierzęcy towarzysz konkretnej postaci. Zasady i wartości: Archives of Nethys, Player Core s. 206-211.
    // Pominięte: rekin (tylko woda), jazda wierzchem i barding.
    public sealed class AnimalCompanion
    {
        private const Dice.DiceSize D4 = Dice.DiceSize.D4, D6 = Dice.DiceSize.D6, D8 = Dice.DiceSize.D8;
        private const WeaponDamageType Blunt = WeaponDamageType.Bludgeoning, Pierce = WeaponDamageType.Piercing, Slash = WeaponDamageType.Slashing;

        public static readonly IReadOnlyList<CompanionType> Types =
        [
            new("horse", "Horse", "Koń", "beast", [3, 2, 2, 1, 0], 8, 40, SkillName.Survival, [new("hoof", D6, Blunt, Agile: true)], "Gallop", 2)
                { IsMount = true, StartSize = CreatureSize.Medium, Support = "Cios wręcz zaraz po ruchu o co najmniej 10 stóp zadaje dodatkowe 2 obrażenia za każdą kość broni." },
            new("riding-drake", "Riding Drake", "Drak wierzchowy", "dragon", [2, 1, 2, 1, 2], 8, 45, SkillName.Intimidation, [new("jaws", D8, Pierce), new("tail", D6, Blunt)], "Fire Breath", 2)
                { IsMount = true, StartSize = CreatureSize.Large, Trait = "dragon", Support = "Trafieni przez ciebie wrogowie obok draka dostają 1k4 od ognia (2k4 od etapu zwinnego albo dzikiego)." },
            new("ape", "Ape", "Małpa", "beast", [3, 1, 2, 2, 0], 8, 25, SkillName.Intimidation, [new("fist", D8, Blunt)], "Frightening Display", 1)
                { Support = "Wróg obok małpy, którego zranisz, ma strach 1." },
            new("arboreal-sapling", "Arboreal Sapling", "Młode drzewo", "plant", [3, 1, 2, 2, 0], 8, 25, SkillName.Stealth, [new("branch", D8, Blunt)], "Throw Rock", 1)
                { Trait = "plant", Support = "Wróg obok drzewa, którego zranisz, porusza się o 5 stóp wolniej do początku twojej następnej tury." },
            new("badger", "Badger", "Borsuk", "beast", [2, 2, 2, 2, 0], 8, 25, SkillName.Survival, [new("jaws", D8, Pierce), new("claw", D6, Slash, Agile: true)], "Badger Rage", 1)
                { Support = "Wróg obok borsuka, którego zranisz, nie może użyć Step, dopóki się stamtąd nie ruszy." },
            new("bat", "Bat", "Nietoperz", "bird", [2, 3, 2, 1, 0], 6, 30, SkillName.Stealth, [new("jaws", D6, Pierce, true), new("wing", D4, Slash, true, true)], "Wing Thrash", 2)
                { Flies = true, Support = "Wróg obok nietoperza, którego zranisz, ma -1 do ataków." },
            new("bear", "Bear", "Niedźwiedź", "beast", [3, 2, 2, 1, 0], 8, 35, SkillName.Intimidation, [new("jaws", D8, Pierce), new("claw", D6, Slash, Agile: true)], "Bear Hug", 1)
                { Support = "Wróg obok niedźwiedzia, którego trafisz, dostaje 1k8 ciętych (2k8 od etapu zwinnego albo dzikiego)." },
            new("bird", "Bird", "Ptak", "bird", [2, 3, 1, 2, 0], 4, 60, SkillName.Stealth, [new("jaws", D6, Pierce, true), new("talon", D4, Slash, true, true)], "Flyby Attack", 2)
                { Flies = true, Support = "Wróg obok ptaka, którego zranisz, krwawi za 1k4 (2k4 od etapu zwinnego albo dzikiego) i jest olśniony, dopóki krwawi." },
            new("boar", "Boar", "Dzik", "beast", [3, 1, 2, 2, 0], 8, 35, SkillName.Survival, [new("tusk", D8, Pierce)], "Boar Charge", 2)
                { Support = "Wróg obok dzika, którego zranisz, krwawi za 1k6 (2k6 od etapu zwinnego albo dzikiego)." },
            new("cat", "Cat", "Wielki kot", "beast", [2, 3, 1, 2, 0], 4, 35, SkillName.Stealth, [new("jaws", D6, Pierce, true), new("claw", D4, Slash, true, true)], "Cat Pounce", 1)
                { Support = "Wróg obok kota, którego zranisz, jest off-guard do końca twojej następnej tury." },
            new("crocodile", "Crocodile", "Krokodyl", "lizard_beast", [3, 2, 2, 1, 0], 6, 20, SkillName.Stealth, [new("jaws", D8, Pierce), new("tail", D6, Blunt, true)], "Death Roll", 1)
                { Support = "Krokodyl wczepia się w zranionego przez ciebie wroga i do końca twojej następnej tury porusza się razem z nim." },
            new("dromaeosaur", "Dromaeosaur", "Raptor", "lizard_beast", [2, 3, 2, 1, 0], 6, 50, SkillName.Stealth, [new("jaws", D8, Pierce, true), new("talon", D6, Slash, true, true)], "Darting Attack", 1)
                { Support = "Raptor ciągle zmienia miejsce: przy flankowaniu liczy się każde wolne pole do 10 stóp od niego." },
            new("scorpion", "Scorpion", "Skorpion", "insect", [3, 3, 1, 1, 0], 6, 30, SkillName.Stealth, [new("stinger", D6, Pierce), new("pincer", D6, Slash, Agile: true)], "Grab and Sting", 2)
                { Support = "Wróg obok skorpiona, którego zranisz, dostaje ciągłe 1k6 od trucizny (2k6 od etapu zwinnego albo dzikiego)." },
            new("snake", "Snake", "Wąż", "snake", [3, 3, 1, 1, 0], 6, 20, SkillName.Stealth, [new("jaws", D8, Pierce, true)], "Constrict", 1)
                { Support = "Wróg obok węża nie może użyć reakcji na twoje działania, chyba że ma wyższy poziom." },
            new("wolf", "Wolf", "Wilk", "wolf", [2, 3, 2, 1, 0], 6, 40, SkillName.Survival, [new("jaws", D8, Pierce, true)], "Takedown", 1)
                { Support = "Wróg obok wilka, którego zranisz, porusza się przez minutę o 5 stóp wolniej (o 10 po krytyku)." }
        ];

        private static readonly string[] YoungFeats = ["Animal Companion", "Animal Companion (Ranger)", "Faithful Steed", "Beastmaster Dedication"];
        private static readonly string[] MatureFeats = ["Mature Animal Companion (Druid)", "Mature Animal Companion (Ranger)", "Loyal Warhorse", "Mature Beastmaster Companion"];
        private static readonly string[] AdvancedFeats = ["Incredible Companion (Druid)", "Incredible Companion (Ranger)", "Imposing Destrier", "Incredible Beastmaster Companion"];
        private static readonly string[] SpecialFeats = ["Specialized Companion (Druid)", "Specialized Companion (Ranger)", "Auspicious Mount", "Specialized Beastmaster Companion"];

        private static readonly (string Key, string Label)[] Specializations =
            [("ambusher", "Ambusher"), ("bully", "Bully"), ("daredevil", "Daredevil"), ("racer", "Racer"), ("tracker", "Tracker"), ("wrecker", "Wrecker")];

        public CompanionType Type { get; private init; }
        public CompanionStage Stage { get; private init; }
        public IReadOnlyList<string> Special { get; private init; } = [];
        public int Level { get; private init; }

        public bool IsAdvanced => Stage >= CompanionStage.Nimble;
        public bool IsSpecialized => Special.Count > 0;
        // Kości wsparcia rosną od etapu zwinnego albo dzikiego
        public int SupportDice => IsAdvanced ? 2 : 1;

        // ---------- wybory w rozwoju postaci ----------

        // Dane Foundry nie mają wyboru gatunku ani etapu, więc gra dokłada go do featów
        internal static void AddChoices(IEnumerable<Feat> feats)
        {
            foreach (Feat feat in feats)
            {
                if (YoungFeats.Contains(feat.Name))
                    feat.Choices.Add(Choice("companion", Types.Where(t => feat.Name != "Faithful Steed" || t.IsMount).Select(t => (t.Key, t.Label))));
                else if (AdvancedFeats.Contains(feat.Name))
                    feat.Choices.Add(Choice("companion-form", [("nimble", "Nimble"), ("savage", "Savage")]));
                else if (SpecialFeats.Contains(feat.Name))
                    feat.Choices.Add(Choice("companion-special", Specializations));
                else
                    continue;
                AcceptEitherCompanion(feat);
            }
            foreach (Feat feat in feats.Where(f => MatureFeats.Contains(f.Name) || f.Name == "Masterful Companion"))
                AcceptEitherCompanion(feat);
        }

        private static OptionChoice Choice(string roll, IEnumerable<(string Key, string Label)> options)
        {
            return new OptionChoice { Flag = roll, Prompt = "", Roll = roll, Type = "list", Options = options.Select(o => new OptionValue
            {
                Value = o.Key, Label = o.Label,
                // Feat brany kilka razy za każdym razem daje co innego
                Condition = roll == "companion-special" ? JsonSerializer.SerializeToElement(new[] { new Dictionary<string, string> { ["not"] = $"{roll}:{o.Key}" } }) : null
            }).ToList() };
        }

        // W danych feat łowcy wskazuje towarzysza druida, a kolejne etapy są tylko opisane
        private static void AcceptEitherCompanion(Feat feat)
        {
            for (int i = 0; i < feat.Requirements.Count; i++)
            {
                string[] ids = feat.Requirements[i].Text switch
                {
                    "Animal Companion" => ["feat:animal-companion", "feat:animal-companion-ranger"],
                    "Mature Animal Companion" => ["feat:mature-animal-companion-druid", "feat:mature-animal-companion-ranger"],
                    "Incredible Companion" => ["feat:incredible-companion-druid", "feat:incredible-companion-ranger"],
                    _ => null
                };
                if (ids != null)
                    feat.Requirements[i] = new Requirement { Text = feat.Requirements[i].Text, Any = ids.Select(id => new RequirementOption { Has = id }).ToList() };
            }
        }

        // ---------- statystyki ----------

        // Null, gdy postać nie ma towarzysza
        public static AnimalCompanion Of(CharacterCore core, ClassStats classStats)
        {
            CharacterBuild build = core.Build(classStats);
            CompanionType type = YoungFeats.Any(build.Has) ? Types.FirstOrDefault(t => build.HasRoll("companion:" + t.Key)) : null;
            if (type == null)
                return null;
            CompanionStage stage = !MatureFeats.Any(build.Has) ? CompanionStage.Young
                : !AdvancedFeats.Any(build.Has) ? CompanionStage.Mature
                : build.HasRoll("companion-form:savage") ? CompanionStage.Savage : CompanionStage.Nimble;
            return new AnimalCompanion
            {
                Type = type, Stage = stage, Level = core.Level,
                Special = stage >= CompanionStage.Nimble && SpecialFeats.Any(build.Has) ? Specializations.Select(s => s.Key).Where(s => build.HasRoll("companion-special:" + s)).ToList() : []
            };
        }

        private int Modifier(int index)
        {
            // STR, DEX, CON, WIS, CHA
            int value = Type.Modifiers[index];
            if (Stage >= CompanionStage.Mature && index < 4)
                value++;
            if (IsAdvanced && index < 4)
                value += index == (Stage == CompanionStage.Savage ? 0 : 1) ? 2 : 1;
            if (IsSpecialized && index == 1)
                value++;
            foreach (string special in Special)
            {
                value += (special, index) switch
                {
                    ("ambusher" or "daredevil", 1) or ("bully" or "wrecker", 0) or ("racer", 2) or ("tracker", 3) => 1,
                    ("bully", 4) => 3,
                    _ => 0
                };
            }
            return value;
        }

        private int Proficiency(ProficiencyRank rank) => ProficiencyMath.Bonus(rank, Level);

        private ProficiencyRank SaveRank => IsSpecialized ? ProficiencyRank.Master : Stage >= CompanionStage.Mature ? ProficiencyRank.Expert : ProficiencyRank.Trained;

        private int Athletics => Modifier(0) + Proficiency(Special.Contains("wrecker") ? ProficiencyRank.Master
            : Special.Contains("bully") || Stage == CompanionStage.Savage ? ProficiencyRank.Expert : ProficiencyRank.Trained);

        public int Intimidation
        {
            get
            {
                int rank = Type.Skill == SkillName.Intimidation ? 1 : 0;
                rank += Stage >= CompanionStage.Mature ? 1 : 0;
                if (Special.Contains("bully"))
                    rank = Math.Max(rank + (rank >= 2 ? 1 : 0), 2);
                return Modifier(4) + (rank == 0 ? 0 : Proficiency((ProficiencyRank)rank));
            }
        }

        public int SpecialDc => 10 + Modifier(2) + Proficiency(IsSpecialized ? ProficiencyRank.Expert : ProficiencyRank.Trained);

        public Statblock ToStatblock(int ownerClassDc)
        {
            int attackDice = IsSpecialized ? 3 : Stage >= CompanionStage.Mature ? 2 : 1;
            int extra = (Stage == CompanionStage.Nimble ? 2 : Stage == CompanionStage.Savage ? 3 : 0) * (IsSpecialized ? 2 : 1);
            int accuracy = Proficiency(IsSpecialized ? ProficiencyRank.Expert : ProficiencyRank.Trained);
            List<MonsterStrike> strikes = Type.Attacks.Select(a => new MonsterStrike(a.Name, accuracy + (a.Finesse ? Math.Max(Modifier(0), Modifier(1)) : Modifier(0)), Weapon(a, attackDice), Modifier(0) + extra)
            {
                Extra = a.Name == "stinger" ? [new MonsterDamage(IsSpecialized ? "2d4" : "1d4", "poison", false)] : []
            }).ToList();
            if (Type.Key == "arboreal-sapling" && IsAdvanced)
                strikes.Add(new MonsterStrike("rock", accuracy + Modifier(1), Weapon(new CompanionAttack("rock", D6, Blunt), IsSpecialized ? 3 : 2, 30), 0));

            CreatureSize size = Type.StartSize;
            if (Stage >= CompanionStage.Mature && size <= CreatureSize.Medium)
                size++;
            if (Stage == CompanionStage.Savage && size <= CreatureSize.Medium)
                size++;
            int armorRank = Special.Contains("ambusher") || Special.Contains("daredevil") ? 2 : 1;
            return new Statblock
            {
                Name = Type.Name, Level = Level, Token = Type.Token, Size = size, Traits = [Type.Trait, "minion"],
                MaxHp = Type.HitPoints + (6 + Modifier(2)) * Level,
                ArmorClass = 10 + Modifier(1) + Proficiency((ProficiencyRank)armorRank),
                Perception = Modifier(3) + Proficiency(SaveRank),
                Fortitude = Modifier(2) + Proficiency(Special.Contains("racer") ? ProficiencyRank.Legendary : SaveRank),
                Reflex = Modifier(1) + Proficiency(SaveRank),
                Will = Modifier(3) + Proficiency(SaveRank),
                SpeedFeet = Type.SpeedFeet + (Special.Contains("racer") ? 10 : 0),
                Flies = Type.Flies, Athletics = Athletics, Strikes = strikes,
                SneakAttack = Type.Key == "cat" ? (1, 4) : default,
                Constrict = Type.Key == "snake" && IsAdvanced ? (IsSpecialized ? "20" : "12", "bludgeoning", ownerClassDc) : default,
                Bursts = Type.Key == "riding-drake" && IsAdvanced ? [Breath()] : []
            };
        }

        // Raz na godzinę, czyli raz na walkę
        private MonsterBurst Breath() => new(new Spell
        {
            Id = "companion-fire-breath", Name = "Fire Breath", ActionRange = [2, 2], Area = new SpellArea { Shape = "cone", Feet = 30 }, SaveName = "reflex", Basic = 1, Traits = ["fire"],
            Damage = [new SpellDamage { Formula = $"{Math.Max(Level / 2, 1)}d6", Type = "fire" }]
        }, SpecialDc, "1000");

        private static Equipment.Weapon Weapon(CompanionAttack attack, int dice, int? range = null)
        {
            List<WeaponTrait> traits = [Trait.Unarmed];
            if (attack.Finesse)
                traits.Add(Trait.Finesse);
            if (attack.Agile)
                traits.Add(Trait.Agile);
            return new Equipment.Weapon
            {
                Name = attack.Name, Category = WeaponCategory.Unarmed, Group = WeaponGroup.Brawling, Kind = range == null ? WeaponKind.Melee : WeaponKind.Ranged, Handedness = WeaponHandedness.OneHanded,
                DiceNumber = dice, DamageDice = attack.Die, DamageType = attack.Type, RangeIncrement = range, TraitList = traits
            };
        }
    }
}
