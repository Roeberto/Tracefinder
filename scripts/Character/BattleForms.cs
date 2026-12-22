using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using Tracefinder.Gameplay;
using Tracefinder.Items;

namespace Tracefinder.Character
{
    public class FormStrike
    {
        [JsonPropertyName("n")] public string Name { get; init; }
        [JsonPropertyName("at")] public int Attack { get; init; } // 0 = własna premia do ataku
        [JsonPropertyName("dc")] public int DiceCount { get; init; }
        [JsonPropertyName("die")] public int Die { get; init; }
        [JsonPropertyName("mod")] public int Flat { get; init; }
        [JsonPropertyName("t")] public string Type { get; init; }
        [JsonPropertyName("reach")] public int ReachFeet { get; init; } = 5;
        [JsonPropertyName("agile")] public int Agile { get; init; }
        [JsonPropertyName("range")] public int? RangeFeet { get; init; }

        private Equipment.Weapon _weapon;

        // Ten sam egzemplarz za każdym razem, bo walka porównuje broń po referencji
        public Equipment.Weapon Weapon => _weapon ??= new Equipment.Weapon
        {
            Name = Name,
            Category = WeaponCategory.Unarmed,
            Group = WeaponGroup.Brawling,
            Kind = RangeFeet == null ? WeaponKind.Melee : WeaponKind.Ranged,
            Handedness = WeaponHandedness.OneHanded,
            DamageDice = Enum.Parse<Dice.DiceSize>("D" + Die),
            DiceNumber = DiceCount,
            DamageType = Enum.TryParse(Type, true, out WeaponDamageType physical) ? physical : WeaponDamageType.Bludgeoning,
            RangeIncrement = RangeFeet,
            ReachFeet = ReachFeet,
            TraitList = Agile > 0 ? [Trait.Agile] : []
        };
    }

    public class FormStats
    {
        [JsonPropertyName("ac")] public int ArmorClass { get; init; } // plus poziom postaci
        [JsonPropertyName("hp")] public int TemporaryHp { get; init; }
        [JsonPropertyName("speed")] public int SpeedFeet { get; init; }
        [JsonPropertyName("fly")] public int Flies { get; init; }
        [JsonPropertyName("res")] public Dictionary<string, int> Resistances { get; init; } = new();
        [JsonPropertyName("strikes")] public List<FormStrike> Strikes { get; init; } = new();
    }

    // Formy bojowe z polimorfii (data/options/forms.json, generuje je notatki/narzedzia/gen_forms.py)
    public class BattleForm
    {
        [JsonPropertyName("s")] public string SpellName { get; init; }
        [JsonPropertyName("n")] public string Name { get; init; }
        [JsonPropertyName("ranks")] public Dictionary<int, FormStats> Ranks { get; init; } = new();

        public FormStats At(int rank) => Ranks.Where(p => p.Key <= rank).OrderByDescending(p => p.Key).Select(p => p.Value).FirstOrDefault();
    }

    public static class BattleFormList
    {
        public static readonly IReadOnlyList<BattleForm> All = OptionData.Load<BattleForm>("forms");

        // Featy druida, które dokładają kształty do Untamed Form
        private static readonly (string Feat, string Spell)[] UntamedShapes =
        [
            ("Insect Shape", "Insect Form"), ("Soaring Shape", "Aerial Form"), ("Ferocious Shape", "Dinosaur Form"), ("Elemental Shape", "Elemental Form"),
            ("Plant Shape", "Plant Form"), ("Dragon Shape", "Dragon Form"), ("Monstrosity Shape", "Monstrosity Form"), ("True Shapeshifter", "Nature Incarnate")
        ];

        public static List<BattleForm> For(CharacterCore core, ClassStats classStats, Spell spell, int rank)
        {
            CharacterBuild build = core.Build(classStats);
            HashSet<string> spells = new() { spell.Name };
            if (spell.Name == "Untamed Form")
            {
                spells.Add("Animal Form");
                spells.UnionWith(UntamedShapes.Where(s => build.Has(s.Feat)).Select(s => s.Spell));
            }
            List<BattleForm> forms = All.Where(f => spells.Contains(f.SpellName) && f.At(rank) != null).ToList();
            // Avatar przybiera postać własnego bóstwa; bez bóstwa z listy wybiera się dowolną
            BattleForm own = spell.Name == "Avatar" ? forms.FirstOrDefault(f => f.Name == build.Deity?.Name) : null;
            return own != null ? [own] : forms;
        }
    }
}
