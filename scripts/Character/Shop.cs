using System;
using System.Collections.Generic;
using System.Linq;
using Tracefinder.Items;

namespace Tracefinder.Character
{
    // Zakupy w osadzie. Sprzedawca ma towar najwyżej o poziom wyższy niż poziom bohatera.
    public static class Shop
    {
        private const int CopiesPerWeapon = 2;

        public static bool IsAvailable(int itemLevel, CharacterCore core)
        {
            return itemLevel <= core.Level + 1;
        }

        // Rzadkie przedmioty nie trafiają do zwykłej osady
        public static bool IsOffered(ItemData item, CharacterCore core) => item.IsCommon && IsAvailable(item.ItemLevel, core);

        private static bool Pay(CharacterCore core, int priceSp)
        {
            if (core.Silver < priceSp)
                return false;
            core.Silver -= priceSp;
            return true;
        }

        public static bool BuyArmor(CharacterCore core, Armor armor)
        {
            if (core.OwnedArmors.Contains(armor) || !IsAvailable(armor.ItemLevel, core) || !Pay(core, armor.PriceSp))
                return false;

            core.OwnedArmors.Add(armor);
            core.EquippedArmor = armor;
            return true;
        }

        // Dwa egzemplarze wystarczą do walki dwiema takimi samymi brońmi
        public static bool BuyWeapon(CharacterCore core, Equipment.Weapon weapon)
        {
            if (core.Inventory.Count(w => w.Template == weapon) >= CopiesPerWeapon || !Pay(core, ShopCatalog.WeaponPriceSp(weapon)))
                return false;

            CarriedWeapon carried = new(weapon);
            core.Inventory.Add(carried);
            core.EquippedWeapon ??= carried;
            return true;
        }

        // Postać nosi jedną tarczę; za starą sprzedawca daje połowę ceny
        public static int ShieldPriceFor(CharacterCore core, ShieldItem shield) => Math.Max(shield.PriceSp - (core.Shield?.PriceSp ?? 0) / 2, 0);

        public static bool BuyShield(CharacterCore core, ShieldItem shield = null)
        {
            shield ??= ShopCatalog.SteelShield;
            if (core.Shield == shield || !IsAvailable(shield.ItemLevel, core) || !Pay(core, ShieldPriceFor(core, shield)))
                return false;

            core.Shield = shield;
            core.ShieldHp = shield.MaxHp;
            return true;
        }

        public static bool BuyPotion(CharacterCore core, Consumable item)
        {
            if (!IsAvailable(item.ItemLevel, core) || !Pay(core, item.PriceSp))
                return false;

            core.AddItem(item);
            return true;
        }

        public static bool BuyScroll(CharacterCore core, SpellItem scroll)
        {
            if (!IsAvailable(ShopCatalog.ScrollLevel(scroll.Rank), core) || !Pay(core, ShopCatalog.ScrollPriceSp(scroll.Rank)))
                return false;
            core.Scrolls[scroll.Key] = core.Scrolls.GetValueOrDefault(scroll.Key) + 1;
            return true;
        }

        public static bool BuyWand(CharacterCore core, SpellItem wand)
        {
            if (wand.Rank >= SpellSlots.MaxRank || core.Wands.Contains(wand.Key) || !IsAvailable(ShopCatalog.WandLevel(wand.Rank), core) || !Pay(core, ShopCatalog.WandPriceSp(wand.Rank)))
                return false;
            core.Wands.Add(wand.Key);
            return true;
        }

        // ---------- przedmioty noszone ----------

        // Null, gdy przedmiot da się założyć: limit inwestytury, jedno miejsce na ciele i jeden apex
        public static string WornRefusal(CharacterCore core, WornItem item)
        {
            if (core.Worn.Contains(item))
                return "Już noszony.";
            if (core.Worn.Count >= CharacterCore.MaxWornItems)
                return $"Najwyżej {CharacterCore.MaxWornItems} przedmiotów naraz.";
            if (item.Apex != null && core.Worn.Any(w => w.Apex != null))
                return "Działa tylko jeden przedmiot apex.";
            return item.Slot != "worn" && core.Worn.Any(w => w.Slot == item.Slot) ? "To miejsce jest zajęte." : null;
        }

        public static bool BuyWorn(CharacterCore core, WornItem item)
        {
            if (WornRefusal(core, item) != null || !IsOffered(item, core) || !Pay(core, item.PriceSp))
                return false;
            core.Worn.Add(item);
            RefreshHealth(core);
            return true;
        }

        public static bool SellWorn(CharacterCore core, WornItem item)
        {
            if (!core.Worn.Remove(item))
                return false;
            core.Silver += item.PriceSp / 2;
            RefreshHealth(core);
            return true;
        }

        private static void RefreshHealth(CharacterCore core)
        {
            if (ClassList.ByName(core.ClassID) is ClassStats classStats && core.Health.MaxHp > 0)
                core.RefreshHealth(classStats);
        }

        // ---------- runy ----------

        // Następny stopień runy podstawowej; ulepszenie kosztuje różnicę cen
        public static (Rune Rune, int PriceSp)? NextRune(string kind, int current)
        {
            if (ItemCatalog.FundamentalRune(kind, current + 1) is not Rune next)
                return null;
            return (next, next.PriceSp - (ItemCatalog.FundamentalRune(kind, current)?.PriceSp ?? 0));
        }

        private static bool BuyNext(CharacterCore core, string kind, int current)
        {
            return NextRune(kind, current) is (Rune rune, int price) && IsAvailable(rune.ItemLevel, core) && Pay(core, price);
        }

        public static bool BuyPotencyRune(CharacterCore core, CarriedWeapon weapon)
        {
            if (weapon == null || !BuyNext(core, "potency", weapon.PotencyRune))
                return false;
            weapon.PotencyRune++;
            return true;
        }

        // Runa striking wymaga wcześniej runy potency
        public static bool BuyStrikingRune(CharacterCore core, CarriedWeapon weapon)
        {
            if (weapon == null || weapon.PotencyRune == 0 || !BuyNext(core, "striking", weapon.StrikingRune))
                return false;
            weapon.StrikingRune++;
            return true;
        }

        public static bool BuyHandwraps(CharacterCore core)
        {
            WeaponData data = ItemCatalog.File.Handwraps;
            if (core.Handwraps != null || !IsAvailable(data.ItemLevel, core) || !Pay(core, data.PriceSp))
                return false;
            core.Handwraps = new CarriedWeapon(WeaponList.Handwraps) { PotencyRune = 1 };
            return true;
        }

        // Null, gdy runę właściwości da się założyć na tę broń
        public static string PropertyRefusal(CarriedWeapon weapon, Rune rune)
        {
            if (weapon == null || rune.Kind != "weapon")
                return "Ta runa nie pasuje do broni.";
            Equipment.Weapon w = weapon.Template;
            bool melee = w.Kind == WeaponKind.Melee && w != WeaponList.Handwraps;
            bool sharp = w.PossibleDamageTypes().Any(t => t != WeaponDamageType.Bludgeoning);
            bool fits = rune.Rule switch
            {
                "keen" => melee && sharp,
                "vorpal" => melee && w.CanDeal(WeaponDamageType.Slashing),
                "shockwave" => melee && w.CanDeal(WeaponDamageType.Bludgeoning),
                "returning" => w.HasTrait<ThrownTrait>(),
                "extending" or "quickstrike" => melee,
                _ => rune.Persistent == null || melee && sharp
            };
            if (!fits)
                return "Ta runa nie pasuje do tej broni.";
            if (rune.Name is "Holy" or "Unholy" && weapon.PropertyRunes.Any(r => r != rune && r.Name is "Holy" or "Unholy"))
                return "Broń nie może być jednocześnie święta i nieświęta.";
            return RoomRefusal(weapon.PropertyRunes, rune, weapon.PotencyRune);
        }

        public static string ArmorPropertyRefusal(CharacterCore core, Rune rune)
        {
            if (core.EquippedArmor == null || rune.Kind != "armor")
                return "Najpierw załóż pancerz.";
            if (rune.Rule == "fortification" && core.EquippedArmor.Category is not (ArmorCategory.Medium or ArmorCategory.Heavy))
                return "Ta runa wymaga średniego albo ciężkiego pancerza.";
            ArmorRunes runes = core.EquippedArmorRunes;
            return RoomRefusal(runes?.Properties ?? new List<Rune>(), rune, runes?.Potency ?? 0);
        }

        private static string RoomRefusal(List<Rune> owned, Rune rune, int room)
        {
            Rune same = owned.FirstOrDefault(r => r.Family == rune.Family);
            if (same != null)
                return same.PriceSp >= rune.PriceSp ? "Ta runa już tu jest." : null;
            return owned.Count >= room ? "Brak miejsca: runa potency daje tyle miejsc, ile wynosi." : null;
        }

        // Większa odmiana zastępuje mniejszą i kosztuje różnicę
        public static int PropertyPrice(IEnumerable<Rune> owned, Rune rune)
        {
            return rune.PriceSp - (owned?.FirstOrDefault(r => r.Family == rune.Family)?.PriceSp ?? 0);
        }

        public static bool BuyPropertyRune(CharacterCore core, CarriedWeapon weapon, Rune rune)
        {
            return PropertyRefusal(weapon, rune) == null && AddProperty(core, weapon.PropertyRunes, rune);
        }

        public static bool BuyArmorProperty(CharacterCore core, Rune rune)
        {
            return ArmorPropertyRefusal(core, rune) == null && AddProperty(core, core.EquippedArmorRunes.Properties, rune);
        }

        private static bool AddProperty(CharacterCore core, List<Rune> owned, Rune rune)
        {
            if (!IsOffered(rune, core) || !Pay(core, PropertyPrice(owned, rune)))
                return false;
            owned.RemoveAll(r => r.Family == rune.Family);
            owned.Add(rune);
            return true;
        }

        public static bool BuyArmorPotency(CharacterCore core)
        {
            if (core.EquippedArmor == null || !BuyNext(core, "armor-potency", core.EquippedArmorRunes?.Potency ?? 0))
                return false;
            RunesOf(core).Potency++;
            return true;
        }

        public static bool BuyResilient(CharacterCore core)
        {
            if (core.EquippedArmorRunes is not { Potency: > 0 } runes || !BuyNext(core, "resilient", runes.Resilient))
                return false;
            runes.Resilient++;
            return true;
        }

        private static ArmorRunes RunesOf(CharacterCore core)
        {
            if (core.EquippedArmorRunes == null)
                core.ArmorRuneSets[core.EquippedArmor.Name] = new ArmorRunes();
            return core.EquippedArmorRunes;
        }

        // Przeniesienie run na inną broń kosztuje 10% ich ceny. Źródło: GM Core, Transferring Runes (z pamięci modelu).
        public static int TransferPrice(CarriedWeapon from)
        {
            int value = from.PropertyRunes.Sum(r => r.PriceSp)
                + (ItemCatalog.FundamentalRune("potency", from.PotencyRune)?.PriceSp ?? 0) + (ItemCatalog.FundamentalRune("striking", from.StrikingRune)?.PriceSp ?? 0);
            return value / 10;
        }

        public static bool TransferRunes(CharacterCore core, CarriedWeapon from, CarriedWeapon to)
        {
            if (from == null || to == null || from == to || from.PotencyRune == 0 || to.PotencyRune > 0 || !Pay(core, TransferPrice(from)))
                return false;
            to.PotencyRune = from.PotencyRune;
            to.StrikingRune = from.StrikingRune;
            foreach (Rune rune in from.PropertyRunes.Where(r => PropertyRefusal(to, r) == null).ToList())
            {
                to.PropertyRunes.Add(rune);
                from.PropertyRunes.Remove(rune);
            }
            from.PotencyRune = from.StrikingRune = 0;
            // Runy, które nie pasują do nowej broni, sprzedawca odkupuje za pół ceny
            core.Silver += from.PropertyRunes.Sum(r => r.PriceSp) / 2;
            from.PropertyRunes.Clear();
            return true;
        }
    }
}
