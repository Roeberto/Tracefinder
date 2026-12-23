using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Tracefinder.Gameplay;

namespace Tracefinder.Character
{
    public class FocusSource
    {
        [JsonPropertyName("s")] public string SpellId { get; init; }
        [JsonPropertyName("t")] public int Tier { get; init; } = 1; // 1 podstawowe, 2 zaawansowane, 3 większe
    }

    // Zaklęcia, które daje opcja: Learn według rangi (0 to sztuczki) oraz zaklęcia skupienia
    public class SpellSource
    {
        [JsonPropertyName("learn")] public Dictionary<int, List<string>> Learn { get; init; } = new();
        [JsonPropertyName("focus")] public List<FocusSource> Focus { get; init; } = new();
    }

    public class SpellSourceData
    {
        [JsonPropertyName("options")] public Dictionary<string, SpellSource> Options { get; init; } = new();
        [JsonPropertyName("domains")] public Dictionary<string, List<string>> Domains { get; init; } = new();
    }

    // Co postać umie rzucić. Uproszczenie: zaklęcia przygotowane i znane działają tak samo, każde można rzucić
    // z dowolnego slotu nie niższego niż jego ranga (bez przypisywania do slotów i bez signature spells).
    public static class Spellcasting
    {
        public const int CantripCount = 5;
        public const int MaxFocusPoints = 3;

        private static readonly SpellSourceData Sources = OptionData.LoadOne<SpellSourceData>("sources");

        private static readonly Dictionary<string, string> DefaultTradition = new()
        {
            ["Bard"] = "occult",
            ["Cleric"] = "divine",
            ["Druid"] = "primal",
            ["Oracle"] = "divine",
            ["Sorcerer"] = "arcane",
            ["Witch"] = "occult",
            ["Wizard"] = "arcane"
        };

        // Kolejność, w jakiej gra sama uzupełnia niewybrane zaklęcia (towarzysze, stare zapisy, pominięty wybór)
        private static readonly string[] Preferred =
        [
            "Electric Arc", "Telekinetic Projectile", "Frostbite", "Divine Lance", "Void Warp", "Needle Darts", "Ignition", "Guidance", "Shield", "Daze", "Tangle Vine", "Vitality Lash",
            "Force Barrage", "Heal", "Thunderstrike", "Fear", "Soothe", "Bless", "Breathe Fire", "Phantom Pain", "Harm", "Mystic Armor", "Grease", "Runic Weapon",
            "Acid Grip", "Blazing Bolt", "Noise Blast", "Laughing Fit", "Spiritual Armament", "Resist Energy", "False Vitality", "Stupefy", "Calm",
            "Fireball", "Lightning Bolt", "Slow", "Vampiric Feast", "Haste", "Heroism", "Crisis of Faith", "Paralyze", "Holy Light",
            "Divine Wrath", "Ice Storm", "Confusion", "Vision of Death", "Fire Shield", "Vampiric Maiden", "Fly",
            "Divine Immolation", "Howling Blizzard", "Synesthesia", "Slither", "Impaling Spike", "Toxic Cloud",
            "Spirit Blast", "Chain Lightning", "Disintegrate", "Phantasmal Calamity", "Vampiric Exsanguination", "Dominate",
            "Eclipse Burst", "Divine Decree", "Execute", "Sunburst", "Regenerate", "Warp Mind",
            "Arctic Rift", "Desiccate", "Spirit Song", "Canticle of Everlasting Grief", "Uncontrollable Dance",
            "Implosion", "Falling Stars", "Phantasmagoria", "Wails of the Damned", "Massacre", "Cataclysm"
        ];

        private const string RitesFlag = "rites-of-convocation";

        // Rites of Convocation: dane Foundry nie mają wyboru zaklęcia, a tradycja zależy od patrona
        internal static void AddChoices(IEnumerable<Feat> feats)
        {
            foreach (Feat feat in feats.Where(f => f.Name == "Rites of Convocation"))
            {
                feat.Choices.Add(new OptionChoice
                {
                    Flag = RitesFlag, Prompt = "", Type = "list",
                    Options = SpellList.All.Where(s => s.Summons != null && !s.IsFocus && s.Rarity == "common" && s.DataRank == 1).Select(s => new OptionValue
                    {
                        Value = s.Id, Label = s.Name,
                        Condition = JsonSerializer.SerializeToElement(new[] { new Dictionary<string, object> { ["or"] = s.Traditions.Select(t => "tradition:" + t).ToArray() } })
                    }).ToList()
                });
            }
        }

        // Feat, którego dane wprost dają zaklęcie działające w walce
        internal static string GiftOf(string id)
        {
            if (!Sources.Options.TryGetValue(id, out SpellSource source))
                return null;
            List<string> names = source.Focus.Select(f => f.SpellId).Concat(source.Learn.Values.SelectMany(l => l)).Select(SpellList.Find).Where(s => s?.WorksInCombat == true).Select(s => s.Name).ToList();
            return names.Count == 0 ? null : $"Daje zaklęcie: {string.Join(", ", names)}.";
        }

        public static bool IsCaster(ClassStats classStats) => DefaultTradition.ContainsKey(classStats.Name);

        // Zaklinacz i wyrocznia mają o jeden slot na rangę więcej
        public static int SlotsPerRank(ClassStats classStats) => classStats?.Name is "Sorcerer" or "Oracle" ? 4 : 3;

        public static bool IsSpontaneous(ClassStats classStats) => classStats.Name is "Bard" or "Oracle" or "Sorcerer";

        public static string Tradition(CharacterCore core, ClassStats classStats)
        {
            if (!DefaultTradition.TryGetValue(classStats.Name, out string fallback))
                return null;
            return core.Build(classStats).Traditions.FirstOrDefault() ?? fallback;
        }

        // Cecha zaklęć: rzucający używają swojej kluczowej, a czempion, mnich i łowca cechy swoich zaklęć skupienia
        public static AbilityScore Ability(CharacterCore core, ClassStats classStats)
        {
            if (IsCaster(classStats))
                return core.SelectedKeyAbility;
            return classStats.Name is "Champion" ? AbilityScore.Charisma : AbilityScore.Wisdom;
        }

        private static IEnumerable<SpellSource> SourcesOf(CharacterBuild build)
        {
            // Drugi ród z Crossblooded Evolution daje tylko magię krwi
            string foreign = build.Has("Crossblooded Evolution") ? build.Choices.FirstOrDefault(c => c.Owner.Name == "Crossblooded Evolution")?.Value : null;
            if (foreign != null && build.Choices.Any(c => c.Owner.Name == "Bloodline" && c.Value == foreign))
                foreign = null;
            return build.Options.Select(o => o.Id).Distinct().Where(id => id != foreign).Select(id => SourceFor(build, id)).Where(s => s != null);
        }

        // Dary, które zależą od żywiołu albo smoka. W danych każdy ród ma tylko ostatni wariant z listy. Źródło: opisy rodów w features.json.
        private static readonly Dictionary<string, SpellSource> Variants = new[]
        {
            ("feature:bloodline-elemental", "air", new[] { "0:gale-blast", "1:tailwind", "3:wall-of-wind", "6:chain-lightning" }),
            ("feature:bloodline-elemental", "earth", ["0:scatter-scree", "1:pummeling-rubble", "3:earthbind", "6:petrify"]),
            ("feature:bloodline-elemental", "fire", ["0:ignition", "1:breathe-fire", "3:fireball", "6:tree-of-seasons"]),
            ("feature:bloodline-elemental", "metal", ["0:electric-arc", "1:thunderstrike", "3:lightning-bolt", "6:chain-lightning"]),
            ("feature:bloodline-elemental", "water", ["0:frostbite", "1:hydraulic-push", "3:aqueous-orb", "6:scintillating-safeguard"]),
            ("feature:bloodline-draconic", "arcane", ["2:blazing-bolt", "5:subconscious-suggestion", "8:quandary"]),
            ("feature:bloodline-draconic", "divine", ["2:augury", "5:divine-immolation", "8:divine-inspiration"]),
            ("feature:bloodline-draconic", "occult", ["2:blood-vendetta", "5:slither", "8:unrelenting-observation"])
        }.ToDictionary(v => $"{v.Item1}/{v.Item2}", v =>
        {
            SpellSource common = Sources.Options[v.Item1];
            Dictionary<int, List<string>> learn = new(common.Learn);
            foreach (string[] gift in v.Item3.Select(g => g.Split(':')))
                learn[int.Parse(gift[0])] = ["spell:" + gift[1]];
            return new SpellSource { Learn = learn, Focus = common.Focus };
        });

        private static SpellSource SourceFor(CharacterBuild build, string id)
        {
            string variant = id switch
            {
                "feature:bloodline-elemental" => build.Choices.FirstOrDefault(c => c.Definition.Flag == "elementalBloodline")?.Value,
                "feature:bloodline-draconic" => build.Traditions.FirstOrDefault(),
                _ => null
            };
            return variant != null && Variants.TryGetValue($"{id}/{variant}", out SpellSource own) ? own : Sources.Options.GetValueOrDefault(id);
        }

        // Dar rodu ze slotu albo zaklęcie rodu za punkt skupienia
        public static bool IsBloodlineSpell(CharacterCore core, ClassStats classStats, Spell spell)
        {
            if (classStats.Name != "Sorcerer" || spell.IsCantrip)
                return false;
            return spell.IsFocus ? spell.Traits.Contains("sorcerer") : IsGranted(core, classStats, spell);
        }

        public static bool IsGranted(CharacterCore core, ClassStats classStats, Spell spell) => SourcesOf(core.Build(classStats)).Any(s => s.Learn.Any(p => p.Value.Contains(spell.Id)));

        // Zaklęcia, które feat pozwala rzucać z jego własnego slotu, także gdy postać ich nie zna
        public static readonly IReadOnlyDictionary<string, string[]> EvolutionSpells = new Dictionary<string, string[]>
        {
            ["Divine Evolution"] = ["Heal", "Harm"],
            ["Primal Evolution"] = ["Summon Animal", "Summon Plant or Fungus"],
            ["True Shapeshifter"] = ["Nature Incarnate"]
        };

        // Featy, które pozwalają zamienić przygotowane zaklęcie na przywołanie
        private static readonly Dictionary<string, string[]> SummonFeats = new()
        {
            ["Call of the Wild"] = ["Summon Animal", "Summon Plant or Fungus"],
            ["Elemental Summons"] = ["Summon Elemental"]
        };

        private static List<Spell> Evolved(CharacterBuild build)
        {
            return EvolutionSpells.Where(p => build.Has(p.Key)).SelectMany(p => p.Value).Select(SpellList.Named).Where(s => s != null).ToList();
        }

        public static bool IsBorrowed(CharacterCore core, ClassStats classStats, Spell spell)
        {
            return Evolved(core.Build(classStats)).Contains(spell) && !Repertoire(core, classStats).Contains(spell);
        }

        // Zaklęcia dane przez podklasę, lekcję albo szkołę, bez zajmowania miejsca na własny wybór
        public static List<Spell> Granted(CharacterCore core, ClassStats classStats)
        {
            List<Spell> granted = new();
            if (!IsCaster(classStats))
                return granted;
            int highest = SpellSlots.HighestRank(core.Level);
            foreach (SpellSource source in SourcesOf(core.Build(classStats)))
            {
                foreach (KeyValuePair<int, List<string>> learned in source.Learn.Where(p => p.Key <= highest))
                    granted.AddRange(learned.Value.Select(SpellList.Find).Where(s => s != null));
            }
            foreach (string summon in SummonFeats.Where(p => core.Build(classStats).Has(p.Key)).SelectMany(p => p.Value))
                granted.Add(SpellList.Named(summon));
            if (core.Build(classStats).Choices.FirstOrDefault(c => c.Definition.Flag == RitesFlag)?.Value is string rite && SpellList.Find(rite) is Spell called)
                granted.Add(called);
            if (classStats.Name == ClassList.Cleric.Name)
                granted.Add(core.Build(classStats).HasRoll("divine-font:harm") ? SpellList.Harm : SpellList.Heal);
            return granted.Distinct().ToList();
        }

        // Program szkoły maga: te zaklęcia mają własny dodatkowy slot na każdej randze
        public static bool IsCurriculum(CharacterCore core, ClassStats classStats, Spell spell)
        {
            return HasCurriculum(core, classStats) && !spell.IsCantrip && SourcesOf(core.Build(classStats)).Any(s => s.Learn.Any(p => p.Value.Contains(spell.Id)));
        }

        public static bool HasCurriculum(CharacterCore core, ClassStats classStats)
        {
            return classStats.Name == ClassList.Wizard.Name && SourcesOf(core.Build(classStats)).Any(s => s.Learn.Count > 0);
        }

        // Ile zaklęć danej rangi (0 to sztuczki) postać wybiera sama
        public static int ChoiceCount(CharacterCore core, ClassStats classStats, int rank)
        {
            if (!IsCaster(classStats))
                return 0;
            if (rank == 0)
                return CantripCount + (core.Build(classStats).Has("Cantrip Expansion") ? 2 : 0) + (Familiar.Has(core, classStats, FamiliarAbility.CantripConnection) ? 1 : 0);
            int slots = SpellSlots.SlotsAt(core.Level, rank, SlotsPerRank(classStats));
            // Dar rodu i zaklęcia misterium wliczają się do repertuaru
            bool gift = SlotsPerRank(classStats) == 4 && SourcesOf(core.Build(classStats)).Any(s => s.Learn.ContainsKey(rank));
            // Deep Lore i Greater Mental Evolution: jedno zaklęcie więcej na każdej randze
            int lore = slots > 0 && (core.Build(classStats).Has("Deep Lore") || core.Build(classStats).Has("Greater Mental Evolution")) ? 1 : 0;
            return Math.Max(slots - (gift ? 1 : 0), 0) + lore;
        }

        // Featy z 20. poziomu: drugi slot na 10. randze
        private static readonly string[] Capstones = ["Maker of Miracles", "Perfect Encore", "Hierophant's Power", "Oracular Providence", "Bloodline Perfection", "Patron's Truth", "Archwizard's Might"];

        // Spell Mastery. Uproszczenie: po jednym slocie na rangach 6-9 zamiast czterech wybranych zaklęć.
        public static int CapstoneSlots(CharacterCore core, ClassStats classStats, int rank) => rank == SpellSlots.MaxRank ? (Capstones.Any(core.Build(classStats).Has) ? 1 : 0) : rank is >= 6 and <= 9 && core.Build(classStats).Has("Spell Mastery") ? 1 : 0;

        // Zaklęcia do wyboru na miejsce danej rangi: z listy tradycji, także niższych rang
        public static List<Spell> Options(CharacterCore core, ClassStats classStats, int rank)
        {
            string tradition = Tradition(core, classStats);
            if (tradition == null)
                return new List<Spell>();
            return SpellList.All
                .Where(s => s.Traditions.Contains(tradition) && !s.IsRitual && !s.IsFocus && s.Rarity == "common"
                    && (rank == 0 ? s.IsCantrip : !s.IsCantrip && s.DataRank <= rank))
                .OrderByDescending(s => s.DataRank).ThenBy(s => s.Name).ToList();
        }

        // Wybór gracza z danej rangi; brakujące i nieaktualne miejsca zostają puste
        public static List<Spell> Chosen(CharacterCore core, ClassStats classStats, int rank)
        {
            HashSet<Spell> allowed = Options(core, classStats, rank).ToHashSet();
            return (core.KnownSpells.GetValueOrDefault(rank) ?? new List<string>()).Select(SpellList.Find)
                .Where(s => s != null && allowed.Contains(s)).Distinct().Take(ChoiceCount(core, classStats, rank)).ToList();
        }

        // Sztuczki i zaklęcia ze slotów: dane przez klasę, wybrane i uzupełnione przez grę
        public static List<Spell> Known(CharacterCore core, ClassStats classStats)
        {
            List<Spell> known = Repertoire(core, classStats);
            known.AddRange(Evolved(core.Build(classStats)).Where(s => !known.Contains(s)));
            return known;
        }

        private static List<Spell> Repertoire(CharacterCore core, ClassStats classStats)
        {
            List<Spell> known = Granted(core, classStats);
            if (!IsCaster(classStats))
                return known;

            for (int rank = 0; rank <= SpellSlots.HighestRank(core.Level); rank++)
                known.AddRange(Chosen(core, classStats, rank).Where(s => !known.Contains(s)));
            for (int rank = 0; rank <= SpellSlots.HighestRank(core.Level); rank++)
                known.AddRange(AutoPick(core, classStats, rank, known));
            return known.OrderBy(s => s.BaseRank).ThenBy(s => s.Name).ToList();
        }

        public static List<Spell> AutoPick(CharacterCore core, ClassStats classStats, int rank, IReadOnlyCollection<Spell> known)
        {
            int missing = ChoiceCount(core, classStats, rank) - Chosen(core, classStats, rank).Count;
            if (missing <= 0)
                return new List<Spell>();
            return Options(core, classStats, rank)
                .Where(s => s.WorksInCombat && !known.Contains(s) && (rank == 0 || s.DataRank == rank))
                .OrderBy(s => Array.IndexOf(Preferred, s.Name) is int i && i >= 0 ? i : int.MaxValue)
                .ThenByDescending(s => AverageDamage(s, Math.Max(rank, 1)))
                .Take(missing).ToList();
        }

        // Warianty do wyboru przy rzucaniu: z danych zaklęcia albo lista form bojowych
        public static List<OptionValue> ChoicesFor(CharacterCore core, ClassStats classStats, Spell spell, int rank)
        {
            if (spell.BattleForm > 0)
                return BattleFormList.For(core, classStats, spell, rank).Select(f => new OptionValue { Value = $"{f.SpellName}:{f.Name}", Label = f.Name }).ToList();
            if (spell.Summons != null)
                return SummonChoices(spell.Summons, SummonLevel(rank));
            return spell.Choices;
        }

        // Poziom przywołanej istoty dla rangi zaklęcia (Player Core, cecha summon)
        public static int SummonLevel(int rank)
        {
            int[] levels = [-1, 1, 2, 3, 5, 7, 9, 11, 13, 15];
            return levels[Math.Clamp(rank, 1, levels.Length) - 1];
        }

        // Zwykłe istoty o wybranej cesze, od najsilniejszych. Summon Lesser Servitor bierze każdego posłańca sfer.
        private static List<OptionValue> SummonChoices(string kind, int level)
        {
            string[] traits = kind == "servitor" ? ["celestial", "fiend", "monitor"] : kind == "plant" ? ["plant", "fungus"] : [kind];
            return MonsterList.All.Where(m => m.Level <= level && m.Rarity == "common" && m.FightsOnLand && m.Traits.Any(traits.Contains))
                .OrderByDescending(m => m.Level).ThenBy(m => m.Name).Select(m => new OptionValue { Value = m.Name, Label = $"{m.Name} (poziom {m.Level})" }).ToList();
        }

        public static double AverageDamage(Spell spell, int rank)
        {
            return spell.DamageAt(rank, spell.Actions).Where(d => d.Healing == 0).Sum(d => DiceFormula.Average(d.Formula, rank, rank * 2));
        }

        // Zaklęcia skupienia wraz ze sztuczkami kompozycji i heksów, które nie kosztują punktów
        public static List<Spell> FocusSpells(CharacterCore core, ClassStats classStats)
        {
            CharacterBuild build = core.Build(classStats);
            int tier = build.Has("Greater Bloodline") || build.Has("Greater Revelation") ? 3
                : build.Has("Advanced Bloodline") || build.Has("Advanced Revelation") || build.Has("Advanced School Spell") ? 2 : 1;
            // Order Explorer nie daje zaklęcia nowego zakonu, robi to dopiero Order Magic
            HashSet<string> closed = build.Choices.Where(c => c.Owner.Name == "Order Explorer" && c.Value != null).Select(c => c.Value).Skip(build.Options.Count(o => o.Name == "Order Magic")).ToHashSet();
            HashSet<SpellSource> withheld = closed.Select(id => Sources.Options.GetValueOrDefault(id)).ToHashSet();
            List<string> ids = SourcesOf(build).Where(s => !withheld.Contains(s)).SelectMany(s => s.Focus).Where(f => f.Tier <= tier).Select(f => f.SpellId).ToList();
            ids.AddRange(build.Choices.Where(c => c.Definition.Flag == "focusSpell").Select(c => c.Value));

            List<List<string>> domains = build.Choices.Where(c => c.Definition.Type == "domain" && c.Value != null)
                .Select(c => Sources.Domains.GetValueOrDefault(c.Value.ToLowerInvariant())).Where(d => d != null).ToList();
            int advanced = build.Options.Count(o => o.Name is "Advanced Domain" or "Advanced Deity's Domain" or "Domain Fluency");
            ids.AddRange(domains.Select(d => d[0]));
            ids.AddRange(domains.Take(advanced).Select(d => d[1]));
            return ids.Select(SpellList.Find).Where(s => s != null).Distinct().OrderBy(s => s.IsCantrip ? 0 : 1).ThenBy(s => s.Name).ToList();
        }

        public static int FocusPoints(CharacterCore core, ClassStats classStats)
        {
            return Math.Min(FocusSpells(core, classStats).Count(s => s.IsFocus), MaxFocusPoints);
        }

        // Wszystko, co postać może próbować rzucić w walce
        public static List<Spell> Castable(CharacterCore core, ClassStats classStats)
        {
            return FocusSpells(core, classStats).Concat(Known(core, classStats)).Where(s => s.WorksInCombat).Distinct().ToList();
        }

        // Odpoczynek z ponownym skupieniem przywraca punkt, a z featem typu Devoted Focus całą pulę
        public static void Refocus(CharacterCore core, ClassStats classStats)
        {
            CharacterBuild build = core.Build(classStats);
            bool full = build.Options.Any(o => o.Name is "Devoted Focus" or "Domain Focus" or "Primal Focus" or "Bloodline Focus" or "Hex Focus" or "Bonded Focus" or "Inspirational Focus" or "Meditative Focus" or "Warden's Focus" or "Revelation's Focus");
            core.Cursebound = Math.Max(core.Cursebound - 1, 0);
            core.FocusSpent = full ? 0 : Math.Max(core.FocusSpent - 1, 0);
        }
    }
}
