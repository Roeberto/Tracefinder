using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace Tracefinder.Character
{
    public enum CreatureSize
    {
        Tiny,
        Small,
        Medium,
        Large,
        Huge,
        Gargantuan
    }

    public enum Vision
    {
        Normal,
        LowLight,
        Darkvision
    }

    public class Ancestry : CharacterOption
    {
        [JsonPropertyName("hp")] public int HitPoints { get; init; }
        [JsonPropertyName("size")] public string SizeCode { get; init; }
        [JsonPropertyName("speed")] public int SpeedFeet { get; init; }
        [JsonPropertyName("boosts")] public List<string> BoostNames { get; init; } = new();
        [JsonPropertyName("free")] public int FreeBoosts { get; init; }
        [JsonPropertyName("flaws")] public List<string> FlawNames { get; init; } = new();
        [JsonPropertyName("vision")] public string VisionCode { get; init; }
        [JsonPropertyName("languages")] public List<string> Languages { get; init; } = new();
        [JsonPropertyName("moreLanguages")] public List<string> AdditionalLanguages { get; init; } = new();
        [JsonPropertyName("extraLanguages")] public int ExtraLanguages { get; init; }

        public CreatureSize Size => SizeCode == "sm" ? CreatureSize.Small : CreatureSize.Medium;
        public IReadOnlyList<AbilityScore> Boosts => BoostNames.Select(Abilities.Parse).ToList();
        public AbilityScore? Flaw => FlawNames.Count > 0 ? Abilities.Parse(FlawNames[0]) : null;
        public Vision Vision => VisionCode switch
        {
            "darkvision" => Vision.Darkvision,
            "low-light-vision" => Vision.LowLight,
            _ => Vision.Normal
        };
    }

    public static class Abilities
    {
        public static AbilityScore Parse(string name)
        {
            return Enum.Parse<AbilityScore>(name, true);
        }
    }

    public static class AncestryList
    {
        public static readonly IReadOnlyList<Ancestry> All = OptionData.Load<Ancestry>("ancestries");

        public static readonly Ancestry Dwarf = ByName("Dwarf");
        public static readonly Ancestry Elf = ByName("Elf");
        public static readonly Ancestry Human = ByName("Human");
        public static readonly Ancestry Orc = ByName("Orc");

        public static Ancestry ByName(string name)
        {
            return All.FirstOrDefault(a => a.Name == name);
        }
    }

    public class Background : CharacterOption
    {
        [JsonPropertyName("skills")] public List<string> SkillNames { get; init; } = new();
        [JsonPropertyName("lore")] public List<string> Lores { get; init; } = new();
        // Pierwszy przyrost z listy cech, drugi dowolny
        [JsonPropertyName("boosts")] public List<List<string>> BoostNames { get; init; } = new();
        [JsonPropertyName("free")] public int FreeBoosts { get; init; }

        // Null, gdy umiejętność z tła wybiera gracz
        public SkillName? TrainedSkill => SkillNames.Count > 0 ? Enum.Parse<SkillName>(SkillNames[0], true) : null;
    }

    public static class BackgroundList
    {
        public static readonly IReadOnlyList<Background> All = OptionData.Load<Background>("backgrounds");
    }
}
