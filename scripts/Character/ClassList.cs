using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using Tracefinder.Items;

namespace Tracefinder.Character
{
    // Wiersz z data/options/classes.json
    public class ClassData : CharacterOption
    {
        public record FeatureEntry([property: JsonPropertyName("id")] string Id, [property: JsonPropertyName("l")] int Level);

        [JsonPropertyName("hp")] public int HitPoints { get; init; }
        [JsonPropertyName("key")] public List<string> KeyAbilities { get; init; } = new();
        [JsonPropertyName("perception")] public int Perception { get; init; }
        [JsonPropertyName("saves")] public Dictionary<string, int> Saves { get; init; } = new();
        [JsonPropertyName("attacks")] public Dictionary<string, int> Attacks { get; init; } = new();
        [JsonPropertyName("defenses")] public Dictionary<string, int> Defenses { get; init; } = new();
        [JsonPropertyName("spellcasting")] public int Spellcasting { get; init; }
        [JsonPropertyName("skills")] public List<string> Skills { get; init; } = new();
        [JsonPropertyName("additional")] public int AdditionalSkills { get; init; }
        [JsonPropertyName("ancestryFeats")] public List<int> AncestryFeats { get; init; } = new();
        [JsonPropertyName("classFeats")] public List<int> ClassFeats { get; init; } = new();
        [JsonPropertyName("generalFeats")] public List<int> GeneralFeats { get; init; } = new();
        [JsonPropertyName("skillFeats")] public List<int> SkillFeats { get; init; } = new();
        [JsonPropertyName("skillIncreases")] public List<int> SkillIncreases { get; init; } = new();
        [JsonPropertyName("features")] public List<FeatureEntry> Features { get; init; } = new();
    }

    // Klasy z Player Core i Player Core 2. Rangi rosnące bez wyboru gracza trafiają do RankUps,
    // a zależne od podklasy albo grupy broni liczy CharacterBuild.
    public static class ClassList
    {
        public static readonly IReadOnlyList<ClassStats> All = OptionData.Load<ClassData>("classes").Select(FromData).ToList();

        public static readonly ClassStats Fighter = ByName("Fighter");
        public static readonly ClassStats Wizard = ByName("Wizard");
        public static readonly ClassStats Cleric = ByName("Cleric");
        public static readonly ClassStats Rogue = ByName("Rogue");

        public static ClassStats ByName(string name)
        {
            foreach (ClassStats classStats in All)
            {
                if (classStats.Name == name)
                    return classStats;
            }
            return null;
        }

        private static ClassStats FromData(ClassData data)
        {
            ClassStats stats = new()
            {
                Name = data.Name,
                Data = data,
                KeyAbilityOptions = data.KeyAbilities.Select(Abilities.Parse).ToList(),
                HitPointsPerLevel = data.HitPoints,
                TrainedSkills = data.Skills.Select(s => Enum.Parse<SkillName>(s, true)).ToList(),
                BonusSkillCount = data.AdditionalSkills,
                PerceptionProficiency = (ProficiencyRank)data.Perception,
                FortitudeProficiency = (ProficiencyRank)data.Saves["fortitude"],
                ReflexProficiency = (ProficiencyRank)data.Saves["reflex"],
                WillProficiency = (ProficiencyRank)data.Saves["will"],
                ClassDcProficiency = ProficiencyRank.Trained,
                UnarmoredProficiency = (ProficiencyRank)data.Defenses["unarmored"],
                LightArmorProficiency = (ProficiencyRank)data.Defenses["light"],
                MediumArmorProficiency = (ProficiencyRank)data.Defenses["medium"],
                HeavyArmorProficiency = (ProficiencyRank)data.Defenses["heavy"],
                SpellcastingProficiency = (ProficiencyRank)data.Spellcasting,
                WeaponProficiencies = new()
                {
                    [WeaponCategory.Simple] = (ProficiencyRank)data.Attacks["simple"],
                    [WeaponCategory.Martial] = (ProficiencyRank)data.Attacks["martial"],
                    [WeaponCategory.Advanced] = (ProficiencyRank)data.Attacks["advanced"],
                    [WeaponCategory.Unarmed] = (ProficiencyRank)data.Attacks["unarmed"]
                }
            };

            foreach (ClassData.FeatureEntry entry in data.Features)
            {
                CharacterOption feature = OptionData.Find(entry.Id);
                stats.Features.Add((entry.Level, feature));
                if (entry.Level == 1)
                    stats.Level1Features.Add(feature.Name);
                foreach (OptionEffect effect in feature.Effects)
                {
                    if (effect.Kind == "rank" && effect.Condition == null && int.TryParse(effect.Value, out int rank)
                        && CharacterBuild.StatPaths.TryGetValue(effect.Path, out ProficiencyStat stat))
                        stats.RankUps.Add(new RankUp(entry.Level, stat, (ProficiencyRank)rank));
                }
            }
            return stats;
        }
    }
}
