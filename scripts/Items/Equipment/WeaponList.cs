using System;
using System.Collections.Generic;
using System.Linq;
using Tracefinder.Gameplay;

namespace Tracefinder.Items
{
    // Zwykła broń z Player Core i Player Core 2 (dane Foundry)
    public static class WeaponList
    {
        private static readonly Dictionary<string, int> Prices = ItemCatalog.File.Weapons.Concat(ItemCatalog.File.MagicWeapons).ToDictionary(w => w.Name, w => w.PriceSp);
        private static readonly Dictionary<string, Equipment.Weapon> ByName = ItemCatalog.File.Weapons.Concat(ItemCatalog.File.MagicWeapons).ToDictionary(w => w.Name, Build);

        public static readonly Equipment.Weapon Longsword = ByName["Longsword"];
        public static readonly Equipment.Weapon Longbow = ByName["Longbow"];
        public static readonly Equipment.Weapon Dagger = ByName["Dagger"];
        public static readonly Equipment.Weapon Rapier = ByName["Rapier"];
        public static readonly Equipment.Weapon Warhammer = ByName["Warhammer"];
        public static readonly Equipment.Weapon Shortbow = ByName["Shortbow"];

        // Sześć najprostszych do wyboru w kreatorze stoi na początku, dalej kategorie i alfabet
        private static readonly Equipment.Weapon[] First = [Dagger, Longsword, Longbow, Rapier, Warhammer, Shortbow];
        public static readonly IReadOnlyList<Equipment.Weapon> All =
            [.. First, .. ByName.Values.Except(First).Where(w => w.Special == null).OrderBy(w => w.Category).ThenBy(w => w.Name)];
        // Magiczne egzemplarze i laski, od najniższego poziomu
        public static readonly IReadOnlyList<Equipment.Weapon> Magic = ByName.Values.Where(w => w.Special != null).OrderBy(w => w.ItemLevel).ThenBy(w => w.Name).ToList();

        // Wzorzec owijek: ich runy działają na ataki bez broni
        public static readonly Equipment.Weapon Handwraps = new()
        {
            Name = "Handwraps of Mighty Blows",
            Category = WeaponCategory.Unarmed,
            Group = WeaponGroup.Brawling,
            Kind = WeaponKind.Melee,
            Handedness = WeaponHandedness.OneHanded,
            DamageDice = Dice.DiceSize.D4,
            DamageType = WeaponDamageType.Bludgeoning,
            DiceNumber = 1,
            TraitList = [Trait.Unarmed, Trait.FreeHand]
        };

        public static Equipment.Weapon Named(string name) => name == null ? null : ByName.GetValueOrDefault(name);
        public static int PriceSp(Equipment.Weapon weapon) => Prices.GetValueOrDefault(weapon.Name, 10);

        private static Equipment.Weapon Build(WeaponData data)
        {
            return new Equipment.Weapon
            {
                Name = data.Name,
                Text = data.Text,
                IsCommon = data.IsCommon,
                Special = data.IsSpecial ? data : null,
                ItemLevel = data.ItemLevel,
                Bulk = data.Bulk,
                Category = Enum.Parse<WeaponCategory>(data.Category, true),
                Group = Enum.Parse<WeaponGroup>(data.Group, true),
                Kind = data.Ranged > 0 ? WeaponKind.Ranged : WeaponKind.Melee,
                DiceNumber = data.DiceNumber,
                DamageDice = Dice.SizeOf(data.Die),
                DamageType = Enum.Parse<WeaponDamageType>(data.DamageType, true),
                Handedness = data.Hands switch { 1 => WeaponHandedness.OneHanded, 2 => WeaponHandedness.TwoHanded, _ => WeaponHandedness.OneOrTwoHanded },
                RangeIncrement = data.RangeFeet,
                ActionsToReload = data.Reload,
                IsLight = data.LightBulk > 0,
                TraitList = data.Traits.Select(ParseTrait).Where(t => t != null).ToList()
            };
        }

        // Cechy rodowe (elf, orc) i monk nie mają mechaniki poza biegłością, więc zostają w Tags
        private static WeaponTrait ParseTrait(string text) => TraitFor(text);

        public static WeaponTrait TraitFor(string text)
        {
            string[] parts = text.Split('-');
            // Potwory miewają kilka kości, np. deadly-2d10
            Dice.DiceSize Die() => Dice.SizeOf(int.Parse(parts[^1].Split('d')[1]));
            return text switch
            {
                "agile" => Trait.Agile,
                "attached-to-shield" => Trait.AttachedToShield,
                "backstabber" => Trait.Backstabber,
                "backswing" => Trait.Backswing,
                "concealable" => Trait.Concealable,
                "disarm" => Trait.Disarm,
                "finesse" => Trait.Finesse,
                "forceful" => Trait.Forceful,
                "free-hand" => Trait.FreeHand,
                "grapple" => Trait.Grapple,
                "hampering" => Trait.Hampering,
                "modular" => Trait.Modular(WeaponDamageType.Bludgeoning, WeaponDamageType.Piercing, WeaponDamageType.Slashing),
                "nonlethal" => Trait.Nonlethal,
                "parry" => Trait.Parry,
                "propulsive" => Trait.Propulsive,
                "ranged-trip" => Trait.RangedTrip,
                "razing" => Trait.Razing,
                "reach" => Trait.Reach,
                "shove" => Trait.Shove,
                "sweep" => Trait.Sweep,
                "tethered" => Trait.Tethered,
                "thrown" => Trait.Thrown(),
                "trip" => Trait.Trip,
                "twin" => Trait.Twin,
                "unarmed" => Trait.Unarmed,
                "versatile-b" => Trait.Versatile(WeaponDamageType.Bludgeoning),
                "versatile-p" => Trait.Versatile(WeaponDamageType.Piercing),
                "versatile-s" => Trait.Versatile(WeaponDamageType.Slashing),
                _ when parts[0] == "deadly" => Trait.Deadly(Die(), int.TryParse(parts[1].Split('d')[0], out int count) ? count : 1),
                _ when parts[0] == "fatal" => Trait.Fatal(Die()),
                _ when parts[0] == "jousting" => Trait.Jousting(Die()),
                _ when text.StartsWith("two-hand") => Trait.TwoHand(Die()),
                _ when parts[0] == "thrown" => Trait.Thrown(int.Parse(parts[1])),
                _ when parts[0] == "volley" => Trait.Volley(int.Parse(parts[1])),
                _ => new AncestralTrait(text)
            };
        }
    }
}
