using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Tracefinder.Character
{
    // Jeden stały efekt opcji, np. ranga biegłości albo HP. Znaczenie pól opisuje CharacterBuild.Apply.
    public class OptionEffect
    {
        [JsonPropertyName("fx")] public string Kind { get; init; }
        [JsonPropertyName("path")] public string Path { get; init; }
        [JsonPropertyName("v")] public string Value { get; init; }
        [JsonPropertyName("if")] public JsonElement? Condition { get; init; }
        [JsonPropertyName("def")] public JsonElement? Weapons { get; init; }
        [JsonPropertyName("same")] public string SameAs { get; init; }
        [JsonPropertyName("max")] public string Max { get; init; }
        [JsonPropertyName("per")] public string Counter { get; init; }
    }

    // Nadanie innej opcji: stałej (Id) albo wybranej przez gracza (Choice)
    public class OptionGrant
    {
        [JsonPropertyName("id")] public string Id { get; init; }
        [JsonPropertyName("choice")] public string Choice { get; init; }
        [JsonPropertyName("if")] public JsonElement? Condition { get; init; }
    }

    public class OptionValue
    {
        [JsonPropertyName("v")] public string Value { get; init; }
        [JsonPropertyName("l")] public string Label { get; init; }
        [JsonPropertyName("p")] public Dictionary<string, string> Properties { get; init; }
        [JsonPropertyName("if")] public JsonElement? Condition { get; init; }
    }

    // Wybór wewnątrz opcji, np. podklasa albo umiejętność z feata
    public class OptionChoice
    {
        [JsonPropertyName("flag")] public string Flag { get; init; }
        [JsonPropertyName("prompt")] public string Prompt { get; init; }
        [JsonPropertyName("type")] public string Type { get; init; } // list, item, skill, weaponGroup, save, lore, domain
        [JsonPropertyName("options")] public List<OptionValue> Options { get; init; }
        [JsonPropertyName("roll")] public string Roll { get; init; }
        [JsonPropertyName("if")] public JsonElement? Condition { get; init; }
        [JsonPropertyName("trait")] public string Trait { get; init; } // class, ancestry, adopted: lista zależy od postaci
        [JsonPropertyName("maxLevel")] public int MaxLevel { get; init; }
        [JsonPropertyName("minRank")] public int? MinRank { get; init; }
        [JsonPropertyName("exactRank")] public int? ExactRank { get; init; }
    }

    // Jedna z możliwości spełnienia wymagania; wystarczy dowolna
    public class RequirementOption
    {
        [JsonPropertyName("rank")] public string RankPath { get; init; }
        [JsonPropertyName("ability")] public string Ability { get; init; }
        [JsonPropertyName("has")] public string Has { get; init; }
        [JsonPropertyName("trait")] public string Trait { get; init; }
        [JsonPropertyName("sense")] public string Sense { get; init; }
        [JsonPropertyName("roll")] public string Roll { get; init; }
        [JsonPropertyName("tradition")] public string Tradition { get; init; }
        [JsonPropertyName("lore")] public bool Lore { get; init; }
        [JsonPropertyName("maxHp")] public int MaxClassHp { get; init; }
        [JsonPropertyName("level")] public int Level { get; init; }
        [JsonPropertyName("v")] public int Value { get; init; }
    }

    // Any puste oznacza wymaganie opisowe, którego gra nie umie sprawdzić i tylko je pokazuje
    public class Requirement
    {
        [JsonPropertyName("t")] public string Text { get; init; }
        [JsonPropertyName("any")] public List<RequirementOption> Any { get; init; }
    }

    // Wspólna część wszystkiego, co postać może mieć: featów, cech klas, dziedzictw, teł, rodowodów i klas
    public class CharacterOption
    {
        [JsonPropertyName("id")] public string Id { get; init; } = "";
        [JsonPropertyName("n")] public string Name { get; init; } = "";
        [JsonPropertyName("d")] public string Text { get; init; } = "";
        [JsonPropertyName("l")] public int Level { get; init; }
        [JsonPropertyName("tr")] public List<string> Traits { get; init; } = new();
        [JsonPropertyName("tags")] public List<string> Tags { get; init; } = new();
        [JsonPropertyName("fx")] public List<OptionEffect> Effects { get; init; } = new();
        [JsonPropertyName("grants")] public List<OptionGrant> Grants { get; init; } = new();
        [JsonPropertyName("choices")] public List<OptionChoice> Choices { get; init; } = new();

        public string Slug => Id.Substring(Id.IndexOf(':') + 1);
        public string Kind => Id.Substring(0, Math.Max(Id.IndexOf(':'), 0));
    }

    public class ClassFeature : CharacterOption
    {
        // Podklasa może dołożyć cechę kluczową, np. Ruffian Siłę
        [JsonPropertyName("key")] public List<string> KeyAbilities { get; init; } = new();
    }

    public class Heritage : CharacterOption
    {
        // Null oznacza dziedzictwo dostępne dla każdego rodowodu
        [JsonPropertyName("anc")] public string AncestryName { get; init; }
    }

    public class DeitySanctification
    {
        [JsonPropertyName("modal")] public string Modal { get; init; }
        [JsonPropertyName("what")] public List<string> What { get; init; } = new();
    }

    public class Deity : CharacterOption
    {
        [JsonPropertyName("skills")] public List<string> Skills { get; init; } = new();
        [JsonPropertyName("weapons")] public List<string> Weapons { get; init; } = new();
        [JsonPropertyName("font")] public List<string> Font { get; init; } = new();
        [JsonPropertyName("domains")] public List<string> Domains { get; init; } = new();
        [JsonPropertyName("sanctification")] public DeitySanctification Sanctification { get; init; } = new();
    }

    // Dane z data/options (generator: Foundry VTT pf2e, gałąź v14-dev), wbudowane w bibliotekę, więc działają też w testach
    public static class OptionData
    {
        private static readonly Dictionary<string, CharacterOption> ById = new();

        public static readonly IReadOnlyList<Feat> Feats;
        public static readonly IReadOnlyList<Heritage> Heritages;
        public static readonly IReadOnlyList<Deity> Deities;

        static OptionData()
        {
            List<Feat> feats = new();
            List<Heritage> heritages = new();
            using (JsonDocument document = JsonDocument.Parse(Open("features")))
            {
                foreach (JsonElement element in document.RootElement.EnumerateArray())
                {
                    string id = element.GetProperty("id").GetString();
                    if (id.StartsWith("feat:"))
                        feats.Add(element.Deserialize<Feat>());
                    else if (id.StartsWith("heritage:"))
                        heritages.Add(element.Deserialize<Heritage>());
                    else
                        Register(element.Deserialize<ClassFeature>());
                }
            }
            AnimalCompanion.AddChoices(feats);
            Spellcasting.AddChoices(feats);
            Feats = feats;
            Heritages = heritages;
            Deities = Load<Deity>("deities");
            foreach (CharacterOption option in feats.Concat<CharacterOption>(heritages).Concat(Deities))
                Register(option);
        }

        public static IEnumerable<ClassFeature> ClassFeatures => ById.Values.OfType<ClassFeature>();

        public static List<T> Load<T>(string name)
        {
            using Stream stream = Open(name);
            return JsonSerializer.Deserialize<List<T>>(stream);
        }

        public static T LoadOne<T>(string name)
        {
            using Stream stream = Open(name);
            return JsonSerializer.Deserialize<T>(stream);
        }

        public static void Register(CharacterOption option)
        {
            ById[option.Id] = option;
        }

        // Null, gdy w danych nie ma takiej opcji (np. zapis z innej wersji gry)
        public static CharacterOption Find(string id)
        {
            return id == null ? null : ById.GetValueOrDefault(id);
        }

        private static Stream Open(string name)
        {
            return Assembly.GetExecutingAssembly().GetManifestResourceStream($"options.{name}.json")
                ?? throw new InvalidOperationException($"Brak danych options.{name}.json w bibliotece.");
        }
    }
}
