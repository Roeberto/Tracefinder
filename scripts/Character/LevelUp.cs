using System;
using System.Collections.Generic;
using System.Linq;

namespace Tracefinder.Character
{
    // Wybory dostępne przy awansie. Liczy, co postaci się należy z poziomu, i odejmuje to, co już wydała.
    public static class LevelUp
    {
        public const int BoostsPerAttributeLevel = 4;
        private const int FullBoostScoreLimit = 18;
        private const int MasterSkillLevel = 7;
        private const int LegendarySkillLevel = 15;

        public static int AvailableFeatSlots(CharacterCore core, ClassStats classStats, FeatCategory category)
        {
            return Math.Max(Progression.FeatSlots(category, core.Level, classStats) - TakenLevels(core, category).Count, 0);
        }

        // Poziomy featów zajmujących miejsca danej kategorii. Feat umiejętności może zająć miejsce ogólne.
        private static List<int> TakenLevels(CharacterCore core, FeatCategory slot)
        {
            Dictionary<string, int> moved = new(core.SkillFeatsInGeneralSlots);
            List<int> levels = new();
            foreach (Feat feat in core.Feats)
            {
                FeatCategory used = feat.Category;
                if (used == FeatCategory.Skill && moved.GetValueOrDefault(feat.Name) > 0)
                {
                    moved[feat.Name]--;
                    used = FeatCategory.General;
                }
                if (used == slot)
                    levels.Add(feat.Level);
            }
            return levels;
        }

        // Featy, które można wziąć na wolne miejsce tej kategorii. Miejsce ogólne przyjmuje też featy umiejętności,
        // a klasowe featy archetypów.
        public static List<Feat> AvailableFeats(CharacterCore core, ClassStats classStats, FeatCategory slot)
        {
            CharacterBuild build = core.Build(classStats);
            List<int> slots = Progression.FeatLevels(slot, core.Level, classStats);
            List<int> taken = TakenLevels(core, slot);
            return FeatList.All
                .Where(f => FitsSlot(f, slot, build, classStats) && HasSlotForLevel(slots, taken, f.Level) && build.CanGain(f))
                .ToList();
        }

        private static bool FitsSlot(Feat feat, FeatCategory slot, CharacterBuild build, ClassStats classStats)
        {
            return slot switch
            {
                FeatCategory.Ancestry => feat.IsForAncestry(build),
                FeatCategory.Class => feat.IsForClass(classStats) || (feat.Category == FeatCategory.Class && feat.IsArchetype),
                FeatCategory.Skill => feat.Category == FeatCategory.Skill,
                _ => feat.Category is FeatCategory.General or FeatCategory.Skill
            };
        }

        // Feat poziomu N zajmuje miejsce zdobyte na poziomie N albo wyższym
        private static bool HasSlotForLevel(List<int> slots, List<int> taken, int featLevel)
        {
            if (taken.Count >= slots.Count)
                return false;
            for (int level = 2; level <= featLevel; level++)
            {
                if (taken.Count(l => l >= level) >= slots.Count(l => l >= level))
                    return false;
            }
            return true;
        }

        public static bool TakeFeat(CharacterCore core, ClassStats classStats, Feat feat, FeatCategory? slot = null)
        {
            FeatCategory category = slot ?? feat.Category;
            if (!AvailableFeats(core, classStats, category).Contains(feat))
                return false;

            if (feat.Category == FeatCategory.Skill && category == FeatCategory.General)
                core.SkillFeatsInGeneralSlots[feat.Name] = core.SkillFeatsInGeneralSlots.GetValueOrDefault(feat.Name) + 1;
            core.Feats.Add(feat);
            core.RefreshHealth(classStats);
            return true;
        }

        // Cofnięcie wyboru w kreatorze. Featy, które przestały spełniać wymagania, usuwa DropInvalidFeats.
        public static void RemoveFeat(CharacterCore core, ClassStats classStats, Feat feat)
        {
            int index = core.Feats.FindLastIndex(f => f == feat);
            if (index < 0)
                return;
            core.Feats.RemoveAt(index);
            if (core.SkillFeatsInGeneralSlots.GetValueOrDefault(feat.Name) > 0 && --core.SkillFeatsInGeneralSlots[feat.Name] == 0)
                core.SkillFeatsInGeneralSlots.Remove(feat.Name);
            foreach (string key in core.Choices.Keys.Where(k => k.StartsWith(feat.Id + "/")).ToList())
                core.Choices.Remove(key);
        }

        // Po zmianie klasy, rodowodu albo cech: bierze featy od nowa po kolei i pomija te, które już nie pasują
        public static void DropInvalidFeats(CharacterCore core, ClassStats classStats)
        {
            List<Feat> feats = core.Feats.ToList();
            Dictionary<string, int> general = new(core.SkillFeatsInGeneralSlots);
            core.Feats.Clear();
            core.SkillFeatsInGeneralSlots.Clear();
            foreach (Feat feat in feats)
            {
                bool inGeneral = general.GetValueOrDefault(feat.Name) > 0;
                if (inGeneral)
                    general[feat.Name]--;
                TakeFeat(core, classStats, feat, inGeneral ? FeatCategory.General : null);
            }
            // Wybrany element mógł przestać być dostępny, np. dziedzictwo innego rodowodu
            HashSet<string> keys = core.Build(classStats).Choices.Select(c => c.Key).ToHashSet();
            foreach (string key in core.Choices.Keys.Where(k => !keys.Contains(k)).ToList())
                core.Choices.Remove(key);
        }

        // ---------- wybory wewnątrz opcji: podklasy, bóstwo, umiejętności z featów ----------

        public static List<BuildChoice> OpenChoices(CharacterCore core, ClassStats classStats)
        {
            return core.Build(classStats).Choices.Where(c => c.Selected == null).ToList();
        }

        public static bool Choose(CharacterCore core, ClassStats classStats, BuildChoice choice, string value)
        {
            if (!core.Build(classStats).OptionsFor(choice).Exists(o => o.Value == value))
                return false;
            core.Choices[choice.Key] = value;
            core.RefreshHealth(classStats);
            return true;
        }

        public static void ClearChoice(CharacterCore core, ClassStats classStats, BuildChoice choice)
        {
            core.Choices.Remove(choice.Key);
            core.RefreshHealth(classStats);
        }

        // Uzupełnia otwarte wybory: domyślnym działaniem albo pierwszą dostępną opcją, najchętniej działającym featem
        public static void ChooseDefaults(CharacterCore core, ClassStats classStats)
        {
            const int limit = 200;
            HashSet<string> skipped = new();
            for (int i = 0; i < limit; i++)
            {
                BuildChoice choice = OpenChoices(core, classStats).Find(c => !skipped.Contains(c.Key));
                if (choice == null)
                    return;
                List<OptionValue> options = core.Build(classStats).OptionsFor(choice);
                OptionValue pick = options.Find(o => o.Value == choice.Default)
                    ?? options.OrderByDescending(o => OptionData.Find(o.Value) is Feat feat ? (int)feat.Status : 0).FirstOrDefault();
                if (pick == null || !Choose(core, classStats, choice, pick.Value))
                    skipped.Add(choice.Key);
            }
        }

        // ---------- umiejętności wyszkolone ----------

        // Klasa daje stałą liczbę plus modyfikator INT, a powtórzone wyszkolenie zamienia się na dowolne inne
        public static int TrainedSkillLimit(CharacterCore core, ClassStats classStats)
        {
            return Math.Max(classStats.BonusSkillCount + core.AbilityModifier(AbilityScore.Intelligence), 0) + core.Build(classStats).OverlappingTrainings;
        }

        public static int AvailableTrainings(CharacterCore core, ClassStats classStats)
        {
            return Math.Max(TrainedSkillLimit(core, classStats) - core.ExtraTrainedSkills.Count, 0);
        }

        public static bool TrainSkill(CharacterCore core, ClassStats classStats, SkillName skill)
        {
            if (AvailableTrainings(core, classStats) == 0 || core.GetSkillRank(skill, classStats) != ProficiencyRank.Untrained)
                return false;
            core.ExtraTrainedSkills.Add(skill);
            return true;
        }

        public static int AvailableSkillIncreases(CharacterCore core, ClassStats classStats)
        {
            int granted = 0;
            for (int level = 1; level <= core.Level; level++)
            {
                if (Progression.GrantsSkillIncrease(level, classStats))
                    granted++;
            }
            return Math.Max(granted - core.SkillIncreasesUsed, 0);
        }

        public static ProficiencyRank HighestSkillRank(int level)
        {
            if (level >= LegendarySkillLevel)
                return ProficiencyRank.Legendary;
            if (level >= MasterSkillLevel)
                return ProficiencyRank.Master;
            return ProficiencyRank.Expert;
        }

        public static bool CanIncreaseSkill(CharacterCore core, ClassStats classStats, SkillName skill)
        {
            return AvailableSkillIncreases(core, classStats) > 0
                && core.GetSkillRank(skill, classStats) < HighestSkillRank(core.Level);
        }

        public static bool IncreaseSkill(CharacterCore core, ClassStats classStats, SkillName skill)
        {
            if (!CanIncreaseSkill(core, classStats, skill))
                return false;

            core.SkillIncreases[skill] = core.GetSkillRank(skill, classStats) + 1;
            core.SkillIncreasesUsed++;
            return true;
        }

        public static int AvailableAttributeBoosts(CharacterCore core)
        {
            int granted = 0;
            for (int level = 1; level <= core.Level; level++)
            {
                if (Progression.GrantsAttributeBoosts(level))
                    granted += BoostsPerAttributeLevel;
            }
            return Math.Max(granted - core.AttributeBoosts.Count, 0);
        }

        // W jednej paczce czterech przyrostów każda cecha może być podniesiona tylko raz
        public static bool CanBoost(CharacterCore core, AbilityScore ability)
        {
            if (AvailableAttributeBoosts(core) <= 0)
                return false;

            int inCurrentBatch = core.AttributeBoosts.Count % BoostsPerAttributeLevel;
            return !core.AttributeBoosts.TakeLast(inCurrentBatch).Contains(ability);
        }

        public static bool Boost(CharacterCore core, ClassStats classStats, AbilityScore ability)
        {
            if (!CanBoost(core, ability))
                return false;

            int score = core.GetScore(ability);
            core.SetScore(ability, score + (score >= FullBoostScoreLimit ? 1 : 2));
            core.AttributeBoosts.Add(ability);
            core.RefreshHealth(classStats);
            return true;
        }

        public static int PendingChoices(CharacterCore core, ClassStats classStats)
        {
            CharacterBuild build = core.Build(classStats);
            int total = AvailableSkillIncreases(core, classStats) + AvailableAttributeBoosts(core) + AvailableTrainings(core, classStats);
            if (core.Heritage == null && core.Ancestry != null)
                total++;
            // Wybór z domyślnym działaniem można zmienić, ale nie trzeba
            total += OpenChoices(core, classStats).Count(c => c.Default == null && build.OptionsFor(c).Count > 0);
            foreach (FeatCategory category in Enum.GetValues<FeatCategory>())
            {
                int slots = AvailableFeatSlots(core, classStats, category);
                // Pusty slot liczy się tylko wtedy, gdy jest z czego wybierać
                if (slots > 0)
                    total += Math.Min(slots, AvailableFeats(core, classStats, category).Count);
            }
            return total;
        }
    }
}
