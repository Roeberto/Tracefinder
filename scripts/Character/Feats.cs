using System.Collections.Generic;

namespace Tracefinder.Character
{
    public enum FeatCategory
    {
        Ancestry,
        Class,
        Skill,
        General
    }

    // Efekty działają w walce i na arkuszu. Wszystkie odczytane z danych systemu PF2e dla Foundry VTT (gałąź v14-dev).
    // RequiredSkill i RequiredRank to wymaganie wstępne, np. ekspert w Medycynie.
    public record Feat(string Name, int Level, FeatCategory Category, string Source, string Summary, SkillName? RequiredSkill = null, ProficiencyRank RequiredRank = ProficiencyRank.Untrained);

    public static class FeatList
    {
        public static readonly Feat ViciousSwing = new("Vicious Swing", 1, FeatCategory.Class, "Fighter", "Atak wręcz za dwie akcje z dodatkową kością obrażeń. Liczy się jak dwa ataki do MAP.");
        public static readonly Feat ReactiveShield = new("Reactive Shield", 1, FeatCategory.Class, "Fighter", "Reakcja: podnosisz tarczę, gdy dzięki temu atak wręcz by chybił.");
        public static readonly Feat NimbleDodge = new("Nimble Dodge", 1, FeatCategory.Class, "Rogue", "Reakcja: +2 do AC, gdy dzięki temu atak by chybił.");
        public static readonly Feat ReachSpell = new("Reach Spell", 1, FeatCategory.Class, "Wizard", "Dodatkowa akcja zwiększa zasięg zaklęcia o 30 stóp. Zużywa się sama, gdy cel jest dalej niż zwykły zasięg.");
        public static readonly Feat HealingHands = new("Healing Hands", 1, FeatCategory.Class, "Cleric", "Heal używa k10 zamiast k8.");
        public static readonly Feat Toughness = new("Toughness", 1, FeatCategory.General, "General", "Dodatkowe HP równe poziomowi postaci.");
        public static readonly Feat Fleet = new("Fleet", 1, FeatCategory.General, "General", "Szybkość większa o 5 stóp.");
        public static readonly Feat IncredibleInitiative = new("Incredible Initiative", 1, FeatCategory.General, "General", "Premia +2 do inicjatywy.");
        public static readonly Feat BattleMedicine = new("Battle Medicine", 1, FeatCategory.Skill, "Skill", "Raz na walkę dla każdego pacjenta: opatrujesz siebie albo sąsiada jedną akcją. Wymaga wyszkolenia w Medycynie.");
        public static readonly Feat NaturalAmbition = new("Natural Ambition", 1, FeatCategory.Ancestry, "Human", "Dodatkowy feat klasowy.");
        public static readonly Feat GeneralTraining = new("General Training", 1, FeatCategory.Ancestry, "Human", "Dodatkowy feat ogólny.");

        public static readonly Feat Lunge = new("Lunge", 2, FeatCategory.Class, "Fighter", "Strike bronią wręcz sięga o 5 stóp dalej.");
        public static readonly Feat QuickShieldBlock = new("Quick Shield Block", 8, FeatCategory.Class, "Fighter", "Dodatkowa reakcja co turę, tylko na Shield Block.");
        public static readonly Feat Mobility = new("Mobility", 2, FeatCategory.Class, "Rogue", "Stride na najwyżej połowę szybkości nie wyzwala reakcji.");
        public static readonly Feat GangUp = new("Gang Up", 6, FeatCategory.Class, "Rogue", "Flankujesz z sojusznikiem, który sięga celu, niezależnie od ustawienia.");
        public static readonly Feat OpportuneBackstab = new("Opportune Backstab", 8, FeatCategory.Class, "Rogue", "Reakcja: Strike w przeciwnika, którego sojusznik właśnie trafił wręcz.");
        public static readonly Feat CommunalHealing = new("Communal Healing", 2, FeatCategory.Class, "Cleric", "Heal leczy też drugą, najbardziej ranną osobę w zasięgu o rangę zaklęcia.");
        public static readonly Feat Diehard = new("Diehard", 1, FeatCategory.General, "General", "Giniesz dopiero przy Dying 5.");
        public static readonly Feat ContinualRecovery = new("Continual Recovery", 2, FeatCategory.Skill, "Skill", "Rany można opatrywać znacznie częściej. Wymaga eksperta w Medycynie.", SkillName.Medicine, ProficiencyRank.Expert);

        public static readonly IReadOnlyList<Feat> All =
        [
            ViciousSwing, ReactiveShield, NimbleDodge, ReachSpell, HealingHands,
            Toughness, Fleet, IncredibleInitiative, BattleMedicine, NaturalAmbition, GeneralTraining,
            Lunge, QuickShieldBlock, Mobility, GangUp, OpportuneBackstab, CommunalHealing, Diehard, ContinualRecovery
        ];
    }

    // Harmonogramy z Player Core, sprawdzone w Archives of Nethys
    public static class Progression
    {
        public const int ExperiencePerLevel = 1000;
        public const int MaxLevel = 20;

        public static bool GrantsAncestryFeat(int level)
        {
            return level == 1 || level == 5 || level == 9 || level == 13 || level == 17;
        }

        public static bool GrantsGeneralFeat(int level)
        {
            return level == 3 || level == 7 || level == 11 || level == 15 || level == 19;
        }

        public static bool GrantsClassFeat(int level, ClassStats classStats)
        {
            return level % 2 == 0 || (level == 1 && classStats.ClassFeatAtFirstLevel);
        }

        public static bool GrantsSkillFeat(int level, ClassStats classStats)
        {
            return classStats.SkillFeatEveryLevel || level % 2 == 0;
        }

        public static bool GrantsSkillIncrease(int level, ClassStats classStats)
        {
            if (level < 2)
                return false;
            return classStats.SkillIncreaseEveryLevel || level % 2 == 1;
        }

        public static bool GrantsAttributeBoosts(int level)
        {
            return level == 5 || level == 10 || level == 15 || level == 20;
        }

        public static int FeatSlots(FeatCategory category, int level, ClassStats classStats)
        {
            int slots = 0;
            for (int l = 1; l <= level; l++)
            {
                bool grants = category switch
                {
                    FeatCategory.Ancestry => GrantsAncestryFeat(l),
                    FeatCategory.Class => GrantsClassFeat(l, classStats),
                    FeatCategory.Skill => GrantsSkillFeat(l, classStats),
                    _ => GrantsGeneralFeat(l)
                };
                if (grants)
                    slots++;
            }
            return slots;
        }
    }
}
