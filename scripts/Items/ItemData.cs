using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using Tracefinder.Character;
using Tracefinder.Gameplay;

namespace Tracefinder.Items
{
    // Przedmioty z danych Foundry (data/options/items.json). Skrócone nazwy pól opisuje notatki/narzedzia/gen_items.py.
    public abstract class ItemData
    {
        [JsonPropertyName("n")] public string Name { get; init; } = "";
        [JsonPropertyName("l")] public int ItemLevel { get; init; }
        [JsonPropertyName("p")] public int PriceSp { get; init; }
        [JsonPropertyName("r")] public string Rarity { get; init; } = "common";
        [JsonPropertyName("d")] public string Text { get; init; } = "";
        [JsonPropertyName("tr")] public List<string> Traits { get; init; } = new();
        [JsonIgnore] public bool IsCommon => Rarity == "common";
    }

    // Moc, którą uruchamia się z przedmiotu: zaklęcie, skutek w zapisie zaklęcia albo zasada w kodzie (Script)
    public class ItemActivation
    {
        [JsonPropertyName("n")] public string Name { get; init; } = "";
        [JsonPropertyName("a")] public int Cost { get; init; } = 1;
        [JsonPropertyName("per")] public string Limit { get; init; } = "will"; // day, fight albo will
        [JsonPropertyName("fx")] public Spell OwnEffect { get; init; }
        [JsonPropertyName("sp")] public string SpellId { get; init; }
        [JsonPropertyName("rk")] public int Rank { get; init; } = 1;
        [JsonPropertyName("dc")] public int Dc { get; init; }
        [JsonPropertyName("x")] public string Script { get; init; }
        [JsonPropertyName("o")] public string Option { get; init; }
        [JsonPropertyName("wa")] public int UsesWeaponAttack { get; init; }
        [JsonPropertyName("mp")] public int Manipulate { get; init; }
        [JsonPropertyName("af")] public string After { get; init; } // zasada w kodzie dokładana po skutku zaklęcia
        [JsonPropertyName("at")] public int Attack { get; init; } // własna premia przedmiotu do rzutu
        [JsonPropertyName("v")] public int[] Values { get; init; } = [];
        [JsonIgnore] public Spell Effect => SpellId != null ? SpellList.Find(SpellId) : OwnEffect;
        [JsonIgnore] public string LimitText => Limit switch { "day" => "Raz dziennie.", "fight" => "Raz na walkę.", "round" => "Raz na rundę.", _ => "Bez limitu." };
    }

    // Magiczny egzemplarz broni, pancerza albo tarczy: gotowe runy, stałe premie, własne zasady i aktywacje
    public abstract class SpecialItem : ItemData
    {
        [JsonPropertyName("x")] public int IsSpecialData { get; init; }
        [JsonPropertyName("rn")] public int[] FundamentalRunes { get; init; } = [0, 0]; // potency i striking albo resilient
        [JsonPropertyName("pr")] public List<string> PropertyRunes { get; init; } = new();
        [JsonPropertyName("mt")] public List<string> Materials { get; init; } = new();
        [JsonPropertyName("sr")] public List<string> Rules { get; init; } = new();
        [JsonPropertyName("v")] public int[] Values { get; init; } = [];
        [JsonPropertyName("m")] public Dictionary<string, int> Bonuses { get; init; } = new();
        [JsonPropertyName("res")] public Dictionary<string, int> Resistances { get; init; } = new();
        [JsonPropertyName("act")] public List<ItemActivation> Activations { get; init; } = new();
        [JsonPropertyName("fx")] public Spell Effect { get; init; }
        [JsonIgnore] public bool IsSpecial => IsSpecialData > 0;
        public bool Follows(string rule) => Rules.Contains(rule);
        // Czy egzemplarz ma w walce coś ponad zwykłe statystyki i runy
        [JsonIgnore] public bool HasPowers => Rules.Count > 0 || Activations.Count > 0 || Bonuses.Count > 0 || Resistances.Count > 0;
    }

    // Talizman przyczepia się do broni, pancerza albo tarczy i zużywa przy uruchomieniu
    public class Talisman : ItemData
    {
        [JsonPropertyName("w")] public string AffixedTo { get; init; } = "";
        [JsonPropertyName("a")] public int Cost { get; init; } // 0 darmowa, -1 reakcja
        [JsonPropertyName("f")] public string Rule { get; init; } // null: działanie poza walką, rozstrzyga GM
        [JsonPropertyName("v")] public int[] Values { get; init; } = [];
        [JsonPropertyName("sk")] public string[] Skill { get; init; } // umiejętność i wymagana ranga

        [JsonIgnore] public bool WorksInCombat => Rule != null;
        // Sam odpala przy swoim wyzwalaczu; pozostałe uruchamia się akcją
        [JsonIgnore] public bool IsTriggered => WorksInCombat && Cost <= 0 && Rule != "feather";
        [JsonIgnore] public bool FitsShield => AffixedTo is "shield" or "shield-or-weapon";
        [JsonIgnore] public bool FitsArmor => AffixedTo == "armor";
        public bool FitsWeapon(Equipment.Weapon weapon) => AffixedTo switch
        {
            "weapon" or "shield-or-weapon" => true,
            "melee-weapon" => weapon.Kind == WeaponKind.Melee,
            "metal-weapon" => weapon.Group is not (WeaponGroup.Brawling or WeaponGroup.Bow or WeaponGroup.Sling),
            _ => false
        };
    }

    public class WeaponData : SpecialItem
    {
        [JsonPropertyName("c")] public string Category { get; init; }
        [JsonPropertyName("g")] public string Group { get; init; }
        [JsonPropertyName("dc")] public int DiceNumber { get; init; }
        [JsonPropertyName("die")] public int Die { get; init; }
        [JsonPropertyName("t")] public string DamageType { get; init; }
        [JsonPropertyName("h")] public int Hands { get; init; }
        [JsonPropertyName("ranged")] public int Ranged { get; init; }
        [JsonPropertyName("rg")] public int? RangeFeet { get; init; }
        [JsonPropertyName("rl")] public int Reload { get; init; }
        [JsonPropertyName("lb")] public int LightBulk { get; init; }
        [JsonPropertyName("bk")] public int Bulk { get; init; }
        [JsonPropertyName("stf")] public Dictionary<int, List<string>> StaffSpells { get; init; } // laska: ranga i zaklęcia, 0 to sztuczki
        [JsonIgnore] public bool IsStaff => StaffSpells != null;
    }

    public class ArmorData : SpecialItem
    {
        [JsonPropertyName("c")] public string Category { get; init; }
        [JsonPropertyName("ac")] public int AcBonus { get; init; }
        [JsonPropertyName("dex")] public int DexCap { get; init; }
        [JsonPropertyName("cp")] public int CheckPenalty { get; init; }
        [JsonPropertyName("sp")] public int SpeedPenalty { get; init; }
        [JsonPropertyName("str")] public int Strength { get; init; }
    }

    public class ShieldItem : SpecialItem
    {
        [JsonPropertyName("ac")] public int AcBonus { get; init; }
        [JsonPropertyName("hd")] public int Hardness { get; init; }
        [JsonPropertyName("hp")] public int MaxHp { get; init; }
        [JsonPropertyName("sp")] public int SpeedPenalty { get; init; }
        [JsonIgnore] public int BrokenThreshold => MaxHp / 2;
    }

    // Runa. Kind: potency i striking na broń, armor-potency i resilient na pancerz, weapon i armor to runy właściwości.
    public class Rune : ItemData
    {
        [JsonPropertyName("k")] public string Kind { get; init; }
        [JsonPropertyName("v")] public int Value { get; init; }
        [JsonPropertyName("f")] public string Rule { get; init; }
        [JsonPropertyName("dm")] public string[] Damage { get; init; } // kości i typ przy każdym trafieniu
        [JsonPropertyName("ud")] public string[] UndeadDamage { get; init; }
        [JsonPropertyName("pd")] public string[] Persistent { get; init; } // obrażenia ciągłe przy trafieniu
        [JsonPropertyName("up")] public string[] UndeadPersistent { get; init; }
        [JsonPropertyName("cd")] public string[] CriticalPersistent { get; init; }
        [JsonPropertyName("sv")] public object[] CriticalSaveData { get; init; }
        [JsonPropertyName("cc")] public object[] CriticalConditionData { get; init; }
        [JsonPropertyName("m")] public object[] BonusData { get; init; }
        [JsonPropertyName("res")] public object[] ResistanceData { get; init; }
        [JsonPropertyName("ir")] public int IgnoresResistance { get; init; }
        [JsonPropertyName("rf")] public int[] Reinforcement { get; init; } // twardość, HP i ich maksima

        [JsonIgnore] public (SaveType Save, int Dc, string Condition, int Value, string Time)? CriticalSave => CriticalSaveData == null ? null
            : (Enum.Parse<SaveType>(Text0(CriticalSaveData, 0), true), Number(CriticalSaveData, 1), Text0(CriticalSaveData, 2), Number(CriticalSaveData, 3), Text0(CriticalSaveData, 4));
        [JsonIgnore] public (string Condition, int Value)? CriticalCondition => CriticalConditionData == null ? null : (Text0(CriticalConditionData, 0), Number(CriticalConditionData, 1));
        [JsonIgnore] public (string Stat, int Value)? Bonus => BonusData == null ? null : (Text0(BonusData, 0), Number(BonusData, 1));
        [JsonIgnore] public (string Type, int Value)? Resistance => ResistanceData == null ? null : (Text0(ResistanceData, 0), Number(ResistanceData, 1));
        // Większa odmiana zastępuje mniejszą tej samej runy
        [JsonIgnore] public string Family => Name.Replace("Greater ", "").Replace("Major ", "");

        private static string Text0(object[] data, int index) => data[index].ToString();
        private static int Number(object[] data, int index) => int.Parse(data[index].ToString());
    }

    public class BombData
    {
        [JsonPropertyName("f")] public string Formula { get; init; }
        [JsonPropertyName("t")] public string Type { get; init; }
        [JsonPropertyName("sl")] public int Splash { get; init; }
        [JsonPropertyName("at")] public int AttackBonus { get; init; }
        [JsonPropertyName("pd")] public string[] Persistent { get; init; }
        [JsonPropertyName("c")] public object[][] HitConditions { get; init; } = [];
        [JsonPropertyName("cc")] public object[][] CriticalConditions { get; init; }
        [JsonPropertyName("sp")] public int[] SpeedPenalty { get; init; } // stopy i rundy
        [JsonPropertyName("esc")] public int EscapeDc { get; init; }
        [JsonPropertyName("sv")] public int DeafeningDc { get; init; }
        [JsonPropertyName("ud")] public int OnlyUndead { get; init; }
        [JsonPropertyName("fl")] public int IgnitionDc { get; init; } // płaski test, czy lampka oliwy się zapali
        [JsonPropertyName("foe")] public string OnlyTrait { get; init; } // święcona woda rani tylko nieświętych
    }

    public class PoisonStage
    {
        [JsonPropertyName("dm")] public string[][] Damage { get; init; } = [];
        [JsonPropertyName("c")] public object[][] Conditions { get; init; } = [];
        [JsonPropertyName("sp")] public int SpeedPenalty { get; init; }
        [JsonPropertyName("long")] public int Long { get; init; } // etap dłuższy niż walka, bez kolejnych rzutów
    }

    public class NaturalAttack
    {
        [JsonPropertyName("n")] public string Name { get; init; }
        [JsonPropertyName("dc")] public int DiceNumber { get; init; }
        [JsonPropertyName("die")] public int Die { get; init; }
        [JsonPropertyName("t")] public string Type { get; init; }
        [JsonPropertyName("agile")] public int Agile { get; init; }
    }

    // Mikstura, eliksir, mutagen, olej, trucizna albo bomba. Skutek ma ten sam zapis co zaklęcie, więc działa na tych samych zasadach.
    // Magiczna amunicja: do jakiej broni pasuje, zasada w kodzie i koszt aktywacji
    public sealed class AmmoData
    {
        [JsonPropertyName("g")] public List<string> Groups { get; init; } = new();
        [JsonPropertyName("x")] public string Rule { get; init; }
        [JsonPropertyName("a")] public int Cost { get; init; }
        [JsonPropertyName("v")] public int[] Values { get; init; } = [];

        public bool Fits(Equipment.Weapon weapon) => weapon.Kind == WeaponKind.Ranged && !weapon.HasTrait<ThrownTrait>() && Groups.Contains(weapon.Group.ToString());
    }

    public class Consumable : ItemData
    {
        [JsonPropertyName("k")] public string Kind { get; init; } = "";
        [JsonPropertyName("fx")] public Spell OwnEffect { get; init; }
        [JsonPropertyName("sp")] public string SpellId { get; init; }
        [JsonPropertyName("rk")] public int SpellRank { get; init; } = 1;
        [JsonPropertyName("tm")] public int Rounds { get; init; }
        [JsonPropertyName("at")] public List<NaturalAttack> AttackData { get; init; } = new();
        [JsonPropertyName("bomb")] public BombData Bomb { get; init; }
        [JsonPropertyName("rg")] public int RangeFeet { get; init; }
        [JsonPropertyName("dc")] public int Dc { get; init; }
        [JsonPropertyName("mx")] public int MaxRounds { get; init; }
        [JsonPropertyName("st")] public List<PoisonStage> Stages { get; init; } = new();
        [JsonPropertyName("am")] public AmmoData Ammo { get; init; }
        [JsonPropertyName("hz")] public HazardData Snare { get; init; }
        [JsonPropertyName("qk")] public int QuickToSet { get; init; } // rozsypie to każdy, jedną akcją
        [JsonPropertyName("act")] public List<ItemActivation> Activations { get; init; } = new();

        [JsonIgnore] public Spell Effect => SpellId != null ? SpellList.Find(SpellId) : OwnEffect;
        [JsonIgnore] public bool IsBomb => Bomb != null;
        [JsonIgnore] public bool IsPoison => Kind == "poison";
        [JsonIgnore] public bool IsAmmo => Ammo != null;
        [JsonIgnore] public bool IsSnare => Snare != null;
        // Coś, co się wypija albo czym się kogoś smaruje
        [JsonIgnore] public bool IsTaken => !IsBomb && !IsPoison && !IsAmmo && !IsSnare && !IsActivated;
        // Zużywa się przez własną akcję z listy, np. rzut zastygłą lawą
        [JsonIgnore] public bool IsActivated => Activations.Count > 0;
        [JsonIgnore] public bool IsMutagen => Kind == "mutagen";
        [JsonIgnore] public bool IsAlchemical => Traits.Contains("alchemical");
        // Leczenie jako wzór, np. 2d8+5; puste, gdy przedmiot nie leczy
        [JsonIgnore] public string HealingFormula => OwnEffect?.Damage.FirstOrDefault(d => d.Healing > 0)?.Formula;

        private List<Equipment.Weapon> _attacks;
        // Pazury i szczęki z Bestial Mutagen; jeden egzemplarz, bo walka porównuje broń po referencji
        [JsonIgnore] public IReadOnlyList<Equipment.Weapon> Attacks => _attacks ??= AttackData.Select(a => new Equipment.Weapon
        {
            Name = a.Name,
            Category = WeaponCategory.Unarmed,
            Group = WeaponGroup.Brawling,
            Kind = WeaponKind.Melee,
            Handedness = WeaponHandedness.OneHanded,
            DiceNumber = a.DiceNumber,
            DamageDice = Dice.SizeOf(a.Die),
            DamageType = Enum.Parse<WeaponDamageType>(a.Type, true),
            TraitList = a.Agile > 0 ? [Trait.Unarmed, Trait.Agile] : [Trait.Unarmed]
        }).ToList();

        private readonly Dictionary<int, CarriedWeapon> _thrown = new();

        // Bomba jako broń do rzutu. Zasięg zależy od rzucającego (Far Lobber).
        public CarriedWeapon AsWeapon(int rangeFeet)
        {
            if (_thrown.TryGetValue(rangeFeet, out CarriedWeapon weapon))
                return weapon;
            string[] dice = (Bomb.Formula ?? "0").Split('d');
            Equipment.Weapon template = new()
            {
                Name = Name,
                Category = WeaponCategory.Martial,
                Group = WeaponGroup.Bomb,
                Kind = WeaponKind.Ranged,
                Handedness = WeaponHandedness.OneHanded,
                DiceNumber = dice.Length == 2 ? int.Parse(dice[0]) : 0,
                DamageDice = dice.Length == 2 ? Dice.SizeOf(int.Parse(dice[1])) : Dice.DiceSize.D4,
                RangeIncrement = rangeFeet
            };
            return _thrown[rangeFeet] = new CarriedWeapon(template) { PotencyRune = Bomb.AttackBonus };
        }

        // Obrażenia bez kości, np. 1 od kwasu z Acid Flask
        [JsonIgnore] public int FlatDamage => Bomb?.Formula != null && !Bomb.Formula.Contains('d') ? int.Parse(Bomb.Formula) : 0;
    }

    // Przedmiot noszony ze stałą premią do umiejętności, Percepcji, szybkości albo z podniesieniem cechy (apex)
    // Rzecz noszona (inwestytura), trzymana pod ręką („held”) albo różdżka ze zmienionym zaklęciem („wand”)
    public class WornItem : SpecialItem
    {
        [JsonPropertyName("u")] public string Slot { get; init; } = "worn";
        [JsonPropertyName("cls")] public string ClassName { get; init; } // działa tylko w rękach tej klasy
        [JsonPropertyName("ax")] public string ApexName { get; init; }
        [JsonIgnore] public bool IsWand => Slot == "wand";
        [JsonIgnore] public bool IsInvested => Slot is not ("held" or "wand");
        [JsonIgnore] public AbilityScore? Apex => ApexName == null ? null : Enum.Parse<AbilityScore>(ApexName);
    }

    // Dobytek bez działania w walce: narzędzia, pojemniki, skarby. Używa go fabuła, więc rozstrzyga GM.
    public class GoodsItem : ItemData
    {
        [JsonPropertyName("k")] public string Kind { get; init; } = "";
        [JsonPropertyName("full")] public int KeepsValue { get; init; } // skarb sprzedaje się za pełną cenę
        [JsonIgnore] public int SalePriceSp => KeepsValue > 0 ? PriceSp : PriceSp / 2;
    }

    public class ItemFile
    {
        [JsonPropertyName("weapons")] public List<WeaponData> Weapons { get; init; }
        [JsonPropertyName("magic")] public List<WeaponData> MagicWeapons { get; init; }
        [JsonPropertyName("talismans")] public List<Talisman> Talismans { get; init; }
        [JsonPropertyName("armors")] public List<ArmorData> Armors { get; init; }
        [JsonPropertyName("shields")] public List<ShieldItem> Shields { get; init; }
        [JsonPropertyName("runes")] public List<Rune> Runes { get; init; }
        [JsonPropertyName("consumables")] public List<Consumable> Consumables { get; init; }
        [JsonPropertyName("worn")] public List<WornItem> Worn { get; init; }
        [JsonPropertyName("handwraps")] public WeaponData Handwraps { get; init; }
        [JsonPropertyName("scrolls")] public List<int> ScrollPrices { get; init; }
        [JsonPropertyName("wands")] public List<int> WandPrices { get; init; }
        [JsonPropertyName("widening")] public List<int> WideningPrices { get; init; }
        [JsonPropertyName("goods")] public List<GoodsItem> Goods { get; init; }
    }

    public static class ItemCatalog
    {
        public static readonly ItemFile File = OptionData.LoadOne<ItemFile>("items");

        // Fiolka alchemika rośnie z jego poziomem. Źródło: opis Versatile Vial, progi 4, 12 i 18.
        public static readonly IReadOnlyList<Consumable> VersatileVials = new[] { (1, 1, 0), (4, 2, 1), (12, 3, 2), (18, 4, 3) }.Select(v => new Consumable
        {
            Name = "Versatile Vial",
            Kind = "bomb",
            ItemLevel = v.Item1,
            Traits = ["acid", "alchemical", "bomb", "splash"],
            RangeFeet = 20,
            Bomb = new BombData { Formula = $"{v.Item2}d6", Type = "acid", Splash = v.Item2, AttackBonus = v.Item3 }
        }).ToList();

        private static readonly Dictionary<string, Consumable> ConsumablesByName = File.Consumables.ToDictionary(c => c.Name);
        private static readonly Dictionary<string, Rune> RunesByName = File.Runes.ToDictionary(r => r.Name);

        private static readonly Dictionary<string, Talisman> TalismansByName = File.Talismans.ToDictionary(t => t.Name);

        public static IReadOnlyList<Talisman> Talismans => File.Talismans;
        public static Talisman FindTalisman(string name) => name == null ? null : TalismansByName.GetValueOrDefault(name);
        public static IReadOnlyList<Consumable> Consumables => File.Consumables;
        private static readonly Dictionary<string, GoodsItem> GoodsByName = File.Goods.ToDictionary(g => g.Name);
        public static GoodsItem FindGoods(string name) => name == null ? null : GoodsByName.GetValueOrDefault(name);
        public static Consumable Find(string name) => name == null ? null : ConsumablesByName.GetValueOrDefault(name);
        public static Rune FindRune(string name) => name == null ? null : RunesByName.GetValueOrDefault(name);
        public static Rune FundamentalRune(string kind, int value) => File.Runes.FirstOrDefault(r => r.Kind == kind && r.Value == value);
        public static Consumable VialFor(int level) => VersatileVials.Last(v => v.ItemLevel <= level);
    }
}
