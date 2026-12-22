using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace Tracefinder.Character
{
    public enum FeatCategory
    {
        Ancestry,
        Class,
        Skill,
        General
    }

    // Czy wybór feata coś zmienia w tej grze
    public enum FeatStatus
    {
        NotInGame, // tylko opis
        PassiveEffects, // działają efekty stałe: rangi, HP, szybkość, nadane opcje
        Works // działa w całości, także w walce
    }

    // Dane z systemu PF2e dla Foundry VTT (gałąź v14-dev)
    public class Feat : CharacterOption
    {
        [JsonPropertyName("c")] public string CategoryName { get; init; }
        [JsonPropertyName("pre")] public List<Requirement> Requirements { get; init; } = new();
        [JsonPropertyName("act")] public string Actions { get; init; } // 1, 2, 3, reaction, free albo null
        [JsonPropertyName("max")] public int MaxTaken { get; init; } = 1;
        [JsonPropertyName("r")] public string Rarity { get; init; }
        [JsonPropertyName("live")] public int Live { get; init; }

        public FeatCategory Category => CategoryName switch
        {
            "ancestry" => FeatCategory.Ancestry,
            "class" => FeatCategory.Class,
            "skill" => FeatCategory.Skill,
            _ => FeatCategory.General
        };

        public FeatStatus Status => FeatList.Summaries.ContainsKey(Name) ? FeatStatus.Works : Live > 0 ? FeatStatus.PassiveEffects : FeatStatus.NotInGame;

        // Polski opis działania w grze, a dla pozostałych featów oryginalny tekst
        public string Summary => FeatList.Summaries.GetValueOrDefault(Name) ?? Text;

        public bool IsArchetype => Traits.Contains("archetype");

        public bool IsForClass(ClassStats classStats)
        {
            return Category == FeatCategory.Class && !IsArchetype && Traits.Contains(classStats.Data.Slug);
        }

        public bool IsForAncestry(CharacterBuild build)
        {
            return Category == FeatCategory.Ancestry && Traits.Exists(build.AncestryTraits.Contains);
        }

        // Feat archetypu wymaga jego dedykacji, bezpośrednio albo przez inny feat
        public bool BelongsTo(Feat dedication)
        {
            return BelongsTo(dedication.Id, 0);
        }

        private bool BelongsTo(string dedicationId, int depth)
        {
            if (depth > 6 || Traits.Contains("dedication"))
                return false;
            foreach (Requirement requirement in Requirements)
            {
                foreach (RequirementOption option in requirement.Any ?? new List<RequirementOption>())
                {
                    if (option.Has == dedicationId || (OptionData.Find(option.Has) is Feat feat && feat.IsArchetype && feat.BelongsTo(dedicationId, depth + 1)))
                        return true;
                }
            }
            return false;
        }
    }

    public static class FeatList
    {
        // Featy, których działanie w grze jest zaprogramowane
        public static readonly IReadOnlyDictionary<string, string> Summaries = new Dictionary<string, string>
        {
            ["Shield Block"] = "Reakcja: podniesiona tarcza pochłania część obrażeń z ataku fizycznego i sama się przy tym niszczy.",
            ["Vicious Swing"] = "Atak wręcz za dwie akcje z dodatkową kością obrażeń. Liczy się jak dwa ataki do MAP.",
            ["Reactive Shield"] = "Reakcja: podnosisz tarczę, gdy dzięki temu atak wręcz by chybił.",
            ["Nimble Dodge"] = "Reakcja: +2 do AC, gdy dzięki temu atak by chybił.",
            ["Reach Spell"] = "Dodatkowa akcja zwiększa zasięg zaklęcia o 30 stóp. Zużywa się sama, gdy cel jest dalej niż zwykły zasięg.",
            ["Healing Hands"] = "Heal używa k10 zamiast k8.",
            ["Toughness"] = "Dodatkowe HP równe poziomowi postaci.",
            ["Fleet"] = "Szybkość większa o 5 stóp.",
            ["Incredible Initiative"] = "Premia +2 do inicjatywy.",
            ["Battle Medicine"] = "Raz na walkę dla każdego pacjenta: opatrujesz siebie albo sąsiada jedną akcją. Wymaga wyszkolenia w Medycynie.",
            ["Natural Ambition"] = "Dodatkowy feat klasowy.",
            ["General Training"] = "Dodatkowy feat ogólny.",
            ["Lunge"] = "Strike bronią wręcz sięga o 5 stóp dalej.",
            ["Quick Shield Block"] = "Dodatkowa reakcja co turę, tylko na Shield Block.",
            ["Mobility"] = "Stride na najwyżej połowę szybkości nie wyzwala reakcji.",
            ["Gang Up"] = "Flankujesz z sojusznikiem, który sięga celu, niezależnie od ustawienia.",
            ["Opportune Backstab"] = "Reakcja: Strike w przeciwnika, którego sojusznik właśnie trafił wręcz.",
            ["Communal Healing"] = "Heal leczy też drugą, najbardziej ranną osobę w zasięgu o rangę zaklęcia.",
            ["Diehard"] = "Giniesz dopiero przy Dying 5.",
            ["Continual Recovery"] = "Rany można opatrywać znacznie częściej. Wymaga eksperta w Medycynie."
        };

        public static readonly IReadOnlyList<Feat> All = OptionData.Feats;

        public static readonly Feat ViciousSwing = ByName("Vicious Swing");
        public static readonly Feat ReactiveShield = ByName("Reactive Shield");
        public static readonly Feat NimbleDodge = ByName("Nimble Dodge");
        public static readonly Feat ReachSpell = ByName("Reach Spell");
        public static readonly Feat HealingHands = ByName("Healing Hands");
        public static readonly Feat Toughness = ByName("Toughness");
        public static readonly Feat Fleet = ByName("Fleet");
        public static readonly Feat IncredibleInitiative = ByName("Incredible Initiative");
        public static readonly Feat BattleMedicine = ByName("Battle Medicine");
        public static readonly Feat NaturalAmbition = ByName("Natural Ambition");
        public static readonly Feat GeneralTraining = ByName("General Training");
        public static readonly Feat Lunge = ByName("Lunge");
        public static readonly Feat QuickShieldBlock = ByName("Quick Shield Block");
        public static readonly Feat Mobility = ByName("Mobility");
        public static readonly Feat GangUp = ByName("Gang Up");
        public static readonly Feat OpportuneBackstab = ByName("Opportune Backstab");
        public static readonly Feat CommunalHealing = ByName("Communal Healing");
        public static readonly Feat Diehard = ByName("Diehard");
        public static readonly Feat ContinualRecovery = ByName("Continual Recovery");

        // Null dla nieznanej nazwy
        public static Feat ByName(string name)
        {
            return All.FirstOrDefault(f => f.Name == name);
        }
    }

    // Harmonogramy z Player Core, sprawdzone w Archives of Nethys
    public static class Progression
    {
        public const int ExperiencePerLevel = 1000;
        public const int MaxLevel = 20;

        private static readonly int[] AttributeLevels = [5, 10, 15, 20];

        public static bool GrantsClassFeat(int level, ClassStats classStats)
        {
            return classStats.Data.ClassFeats.Contains(level);
        }

        public static bool GrantsSkillIncrease(int level, ClassStats classStats)
        {
            return classStats.Data.SkillIncreases.Contains(level);
        }

        public static bool GrantsAttributeBoosts(int level)
        {
            return System.Array.IndexOf(AttributeLevels, level) >= 0;
        }

        // Poziomy, na których postać dostała miejsca na featy tej kategorii
        public static List<int> FeatLevels(FeatCategory category, int level, ClassStats classStats)
        {
            List<int> levels = category switch
            {
                FeatCategory.Ancestry => classStats.Data.AncestryFeats,
                FeatCategory.Class => classStats.Data.ClassFeats,
                FeatCategory.Skill => classStats.Data.SkillFeats,
                _ => classStats.Data.GeneralFeats
            };
            return levels.Where(l => l <= level).ToList();
        }

        public static int FeatSlots(FeatCategory category, int level, ClassStats classStats)
        {
            return FeatLevels(category, level, classStats).Count;
        }
    }
}
