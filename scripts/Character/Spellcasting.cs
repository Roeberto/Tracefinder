using System;
using System.Collections.Generic;
using System.Linq;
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
            return build.Options.Select(o => o.Id).Distinct().Select(id => Sources.Options.GetValueOrDefault(id)).Where(s => s != null);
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
            return Math.Max(slots - (gift ? 1 : 0), 0);
        }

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
            List<string> ids = SourcesOf(build).SelectMany(s => s.Focus).Where(f => f.Tier <= tier).Select(f => f.SpellId).ToList();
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
            bool full = build.Options.Any(o => o.Name is "Devoted Focus" or "Domain Focus" or "Primal Focus" or "Bloodline Focus" or "Hex Focus" or "Bonded Focus" or "Inspirational Focus" or "Meditative Focus" or "Warden's Focus");
            core.Cursebound = Math.Max(core.Cursebound - 1, 0);
            core.FocusSpent = full ? 0 : Math.Max(core.FocusSpent - 1, 0);
        }
    }
}
