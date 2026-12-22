using System.Collections.Generic;
using System.Linq;

namespace Tracefinder.Items
{
    public enum ArmorCategory
    {
        Unarmored,
        Light,
        Medium,
        Heavy
    }

    // StrengthRequired to modyfikator Siły, nie wartość cechy. Kary pancerza są ujemne lub równe 0.
    public record Armor(
        string Name,
        ArmorCategory Category,
        int AcBonus,
        int DexCap,
        int PriceSp,
        int ItemLevel,
        int CheckPenalty = 0,
        int SpeedPenalty = 0,
        int StrengthRequired = 0,
        bool Flexible = false,
        bool Noisy = false,
        bool Bulwark = false)
    {
        public ArmorData Special { get; init; } // null przy zwykłym pancerzu
    }

    // Wartości i ceny odczytane z danych systemu PF2e dla Foundry VTT (pakiet equipment). Ceny w srebrnikach, 1 gp = 10 sp.
    public static class ShopCatalog
    {
        public const int SilverPerGold = 10;
        public const int StartingSilver = 150;
        public const int ShieldPriceSp = 20;
        public const int ShieldAcBonus = 2;
        public const int ShieldHardness = 5;
        public const int ShieldMaxHp = 20;
        public const int ShieldBrokenThreshold = 10;
        public const int PotencyRunePriceSp = 350;
        public const int PotencyRuneLevel = 2;
        public const int StrikingRunePriceSp = 650;
        public const int StrikingRuneLevel = 4;

        public static readonly IReadOnlyList<Armor> Armors = ItemCatalog.File.Armors.Select(a => new Armor(
            a.Name, System.Enum.Parse<ArmorCategory>(a.Category, true), a.AcBonus, a.DexCap, a.PriceSp, a.ItemLevel, a.CheckPenalty, a.SpeedPenalty, a.Strength,
            a.Traits.Contains("flexible"), a.Traits.Contains("noisy"), a.Traits.Contains("bulwark")) { Special = a.IsSpecial ? a : null }).ToList();

        public static IReadOnlyList<ShieldItem> Shields => ItemCatalog.File.Shields;
        public static readonly ShieldItem SteelShield = Shields.First(s => s.Name == "Steel Shield");

        // Mikstury leczenia od najsłabszej
        public static readonly IReadOnlyList<Consumable> Potions = ItemCatalog.Consumables.Where(c => c.Name.EndsWith("Healing Potion")).OrderBy(c => c.ItemLevel).ToList();

        public static int WeaponPriceSp(Equipment.Weapon weapon) => WeaponList.PriceSp(weapon);

        // Zwój rangi r jest przedmiotem poziomu 2r-1, a różdżka poziomu 2r+1
        public static int ScrollPriceSp(int rank) => ItemCatalog.File.ScrollPrices[rank - 1];
        public static int WandPriceSp(int rank, bool widened = false) => (widened ? ItemCatalog.File.WideningPrices : ItemCatalog.File.WandPrices)[rank - 1];
        public static int ScrollLevel(int rank) => rank == 10 ? 19 : 2 * rank - 1;
        public static int WandLevel(int rank, bool widened = false) => 2 * rank + (widened ? 2 : 1);
    }

    // Runy na pancerzu danej postaci
    public class ArmorRunes
    {
        public int Potency { get; set; }
        public int Resilient { get; set; }
        public List<Rune> Properties { get; } = new();
        public Talisman Talisman { get; set; }

        // Runy, z którymi pancerz się kupuje
        public static ArmorRunes For(Armor armor)
        {
            ArmorRunes runes = new() { Potency = armor.Special?.FundamentalRunes[0] ?? 0, Resilient = armor.Special?.FundamentalRunes[1] ?? 0 };
            runes.Properties.AddRange((armor.Special?.PropertyRunes ?? []).Select(ItemCatalog.FindRune));
            return runes;
        }
    }
}
