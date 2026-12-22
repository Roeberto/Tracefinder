using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Tracefinder.Gameplay;

namespace Tracefinder.Character
{
    // Sposób na rozbrojenie: umiejętność, DC i wymagana ranga
    public record HazardDisable(SkillName Skill, int Dc, ProficiencyRank Rank);

    // Działanie zagrożenia. Odległości w stopach; te same pola opisują reakcję, rundową rutynę i skutek uderzenia w zagrożenie.
    public class HazardEffect
    {
        // Bok zajętego miejsca w polach i odległość od niego, w której zagrożenie się uruchamia
        [JsonPropertyName("w")] public int Width { get; init; } = 1;
        [JsonPropertyName("tf")] public int TriggerFeet { get; init; }
        // Zasięg skutku; 0 oznacza tylko tego, kto uruchomił zagrożenie
        [JsonPropertyName("af")] public int AreaFeet { get; init; }
        [JsonPropertyName("ctr")] public int CenteredOnVictim { get; init; }
        [JsonPropertyName("gr")] public int GroundOnly { get; init; }
        [JsonPropertyName("lv")] public int LivingOnly { get; init; }
        [JsonPropertyName("med")] public int UpToMedium { get; init; } // większych istot nie przewróci
        // Liczba ciosów w każdy cel i odepchnięcie po trafieniu
        [JsonPropertyName("st")] public int Strikes { get; init; }
        [JsonPropertyName("push")] public int PushFeet { get; init; }
        // Rzut obronny: 0 zawsze, 1 po trafieniu, 2 po trafieniu krytycznym
        [JsonPropertyName("sp")] public Spell Save { get; init; }
        [JsonPropertyName("dc")] public int Dc { get; init; }
        [JsonPropertyName("hit")] public int OnHit { get; init; }
        [JsonPropertyName("auto")] public string[] Damage { get; init; }
        [JsonPropertyName("stay")] public int AlsoAtTurnStart { get; init; }
        [JsonPropertyName("reach")] public int ReachFeet { get; init; }
        // Ponowne działanie: 0 raz na walkę, -1 za każdym razem, n po tylu rundach przerwy
        [JsonPropertyName("cd")] public int Recharge { get; init; }
        [JsonPropertyName("summon")] public int SummonsLevel { get; init; }
        // Rutyna złożonego zagrożenia: ruch o tyle stóp między kolejnymi krokami
        [JsonPropertyName("mv")] public int MoveFeet { get; init; }
        [JsonPropertyName("steps")] public int Steps { get; init; } = 1;
        [JsonPropertyName("rt")] public HazardEffect Routine { get; init; }
        [JsonPropertyName("hs")] public HazardEffect WhenStruck { get; init; }
    }

    // Wpis z data/options/hazards.json (GM Core)
    public class HazardData
    {
        [JsonPropertyName("n")] public string Name { get; init; }
        [JsonPropertyName("l")] public int Level { get; init; }
        [JsonPropertyName("cx")] public int Complex { get; init; }
        [JsonPropertyName("tr")] public List<string> Traits { get; init; } = new();
        [JsonPropertyName("ac")] public int ArmorClass { get; init; }
        [JsonPropertyName("hp")] public int MaxHp { get; init; }
        [JsonPropertyName("hard")] public int Hardness { get; init; }
        [JsonPropertyName("fo")] public int Fortitude { get; init; }
        [JsonPropertyName("re")] public int Reflex { get; init; }
        [JsonPropertyName("imm")] public List<string> Immunities { get; init; } = new();
        [JsonPropertyName("sdc")] public int StealthDc { get; init; }
        [JsonPropertyName("srk")] public ProficiencyRank StealthRank { get; init; }
        [JsonPropertyName("dis")] public JsonElement[][] DisableData { get; init; } = [];
        [JsonPropertyName("need")] public int DisableSuccesses { get; init; } = 1;
        [JsonPropertyName("d")] public string Description { get; init; } = "";
        [JsonPropertyName("o")] public string[][] Texts { get; init; } = [];
        [JsonPropertyName("st")] public MonsterStrikeData Strike { get; init; }
        [JsonPropertyName("fx")] public HazardEffect Effect { get; init; }

        public bool IsComplex => Complex > 0;
        // Bez opisu działania zagrożenie jest tylko znacznikiem, a skutki rozstrzyga GM
        public bool Works => Effect != null;
        // Runy, nawiedzenia i pułapki bez HP można tylko rozbroić
        public bool CanBeBroken => MaxHp > 0;

        private List<HazardDisable> _disables;

        public IReadOnlyList<HazardDisable> Disables => _disables ??= DisableData
            .Select(d => new HazardDisable(Enum.Parse<SkillName>(d[0].GetString(), true), d[1].GetInt32(), (ProficiencyRank)d[2].GetInt32())).ToList();

        // Ciało do bicia i zadawania ciosów, bez miejsca w kolejce tur
        // Pułapka postawiona przez kogoś: wykrywa się ją przeciw DC jego Rzemiosła
        public HazardData WithStealth(int dc) => new()
        {
            Name = Name, Level = Level, Traits = Traits, Description = Description, Strike = Strike, Effect = Effect, StealthDc = dc
        };

        public Statblock ToStatblock() => new()
        {
            Name = Name,
            Level = Level,
            MaxHp = Math.Max(MaxHp, 1),
            ArmorClass = ArmorClass,
            Fortitude = Fortitude,
            Reflex = Reflex,
            SpeedFeet = 0,
            Traits = Traits,
            Immunities = [.. Immunities, "mental", "poison", "bleed"],
            ConstructArmor = (Hardness, ArmorClass),
            Strikes = Strike == null ? [] : [MonsterData.ToStrike(Strike)]
        };
    }

    public static class HazardList
    {
        private static List<HazardData> _all;

        public static IReadOnlyList<HazardData> All => _all ??= OptionData.Load<HazardData>("hazards");

        public static HazardData ByName(string name) => All.FirstOrDefault(h => h.Name == name) ?? Snare(name);

        // Snare położony przez GM-a ma zwykłe DC swojego poziomu
        private static HazardData Snare(string name) => Tracefinder.Items.ItemCatalog.Find(name)?.Snare is HazardData snare ? snare.WithStealth(Tracefinder.Gameplay.Check.LevelDc(snare.Level)) : null;
    }
}
