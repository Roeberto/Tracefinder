using System;
using System.Linq;
using Tracefinder.Character;
using Tracefinder.Combat;
using Tracefinder.Items;

namespace Tracefinder.Art
{
    // Wygląd bohatera z jego rodowodu, wybranych cech i noszonego sprzętu, a jednostki w walce także z formy bojowej
    public static class Looks
    {
        public static Figure Of(CharacterCore core)
        {
            string ancestry = core.Ancestry?.Name;
            Appearance look = core.Look;
            int[] skins = Appearance.SkinsFor(ancestry);
            int Pick(int[] palette, int index) => palette[Math.Clamp(index, 0, palette.Length - 1)];
            (HeadShape head, double height, double bulk, bool tail) = BodyOf(ancestry);
            ArmorCategory? armor = core.EquippedArmor?.Category;
            return new Figure
            {
                Head = head,
                Height = height,
                Bulk = bulk * look.Build switch { BuildStyle.Slim => 0.88, BuildStyle.Stout => 1.16, _ => 1 },
                Tail = tail,
                Skin = Pick(skins, look.Skin),
                Eyes = Pick(Appearance.EyeColors, look.Eyes),
                Hair = Appearance.GrowsHair(ancestry) ? look.Hair : HairStyle.Bald,
                HairColor = Pick(Appearance.HairColors, look.HairColor),
                Beard = Appearance.GrowsHair(ancestry) ? look.Beard : BeardStyle.None,
                Headgear = look.Headgear == HeadgearStyle.Auto ? HeadgearFor(core.ClassID, armor) : look.Headgear,
                Outfit = look.Outfit == OutfitStyle.Auto ? OutfitFor(core.ClassID, core.EquippedArmor) : look.Outfit,
                Main = Pick(Appearance.ClothColors, look.MainColor),
                Accent = Pick(Appearance.ClothColors, look.AccentColor),
                Cape = look.Cape,
                Scarf = look.Scarf,
                Weapon = WeaponOf(core.EquippedWeapon?.Template),
                OffHand = WeaponOf(core.OffHandWeapon?.Template),
                Shield = core.ShieldInHand
            };
        }

        public static Look Of(Combatant unit)
        {
            if (unit is PlayerCombatant hero)
            {
                if (hero.Form is FormStats form && BattleFormList.All.FirstOrDefault(f => f.Ranks.ContainsValue(form)) is BattleForm shape)
                    return Bestiary.LookFor(shape.Name, "beast", CreatureSize.Medium) with { Scale = 1.4 };
                return Of(hero.Core);
            }
            return unit is MonsterCombatant monster ? Bestiary.LookFor(monster.Statblock) : new Figure();
        }

        private static (HeadShape, double, double, bool) BodyOf(string ancestry) => ancestry switch
        {
            "Dwarf" => (HeadShape.Dwarf, 0.8, 1.14, false),
            "Elf" => (HeadShape.Elf, 1.06, 0.95, false),
            "Gnome" => (HeadShape.Gnome, 0.75, 1, false),
            "Goblin" => (HeadShape.Goblin, 0.75, 1, false),
            "Halfling" => (HeadShape.Human, 0.75, 1, false),
            "Hobgoblin" => (HeadShape.Hobgoblin, 1, 1, false),
            "Orc" => (HeadShape.Orc, 1.04, 1.14, false),
            "Catfolk" => (HeadShape.Cat, 1, 1, true),
            "Kholo" => (HeadShape.Hyena, 1.02, 1.05, true),
            "Kobold" => (HeadShape.Kobold, 0.75, 1, true),
            "Leshy" => (HeadShape.Leshy, 0.75, 1, false),
            "Lizardfolk" => (HeadShape.Lizard, 1.04, 1.06, true),
            "Ratfolk" => (HeadShape.Rat, 0.8, 1, true),
            "Tengu" => (HeadShape.Bird, 0.95, 0.95, false),
            "Tripkee" => (HeadShape.Frog, 0.8, 1, false),
            _ => (HeadShape.Human, 1, 1, false)
        };

        private static OutfitStyle OutfitFor(string className, Armor armor)
        {
            if (armor != null && armor.Name.Contains("Hide"))
                return OutfitStyle.Fur;
            return armor?.Category switch
            {
                ArmorCategory.Heavy => OutfitStyle.Plate,
                ArmorCategory.Medium => OutfitStyle.Chain,
                ArmorCategory.Light => OutfitStyle.Leather,
                _ => className switch
                {
                    "Wizard" or "Witch" or "Sorcerer" or "Oracle" or "Cleric" => OutfitStyle.Robe,
                    "Barbarian" => OutfitStyle.Fur,
                    _ => OutfitStyle.Tunic
                }
            };
        }

        private static HeadgearStyle HeadgearFor(string className, ArmorCategory? armor) => armor == ArmorCategory.Heavy ? HeadgearStyle.Helmet : className switch
        {
            "Wizard" or "Witch" => HeadgearStyle.WizardHat,
            "Rogue" or "Ranger" => HeadgearStyle.Hood,
            "Swashbuckler" or "Bard" => HeadgearStyle.FeatherCap,
            "Oracle" or "Druid" => HeadgearStyle.Circlet,
            _ => HeadgearStyle.None
        };

        public static WeaponLook WeaponOf(Equipment.Weapon weapon)
        {
            if (weapon == null)
                return WeaponLook.None;
            WeaponLook named = Bestiary.WeaponOf(weapon.Name.ToLowerInvariant());
            if (named is not (WeaponLook.None or WeaponLook.Claws))
                return named;
            return weapon.Group switch
            {
                WeaponGroup.Axe => WeaponLook.Axe,
                WeaponGroup.Bow => WeaponLook.Bow,
                WeaponGroup.Club => WeaponLook.Club,
                WeaponGroup.Crossbow => WeaponLook.Crossbow,
                WeaponGroup.Dart or WeaponGroup.Knife => WeaponLook.Dagger,
                WeaponGroup.Flail => WeaponLook.Flail,
                WeaponGroup.Hammer => WeaponLook.Hammer,
                WeaponGroup.Pick => WeaponLook.Pick,
                WeaponGroup.Polearm => WeaponLook.Polearm,
                WeaponGroup.Sling => WeaponLook.Sling,
                WeaponGroup.Spear => WeaponLook.Spear,
                WeaponGroup.Sword => weapon.HandsToAttack == 2 ? WeaponLook.Greatsword : WeaponLook.Sword,
                _ => WeaponLook.None
            };
        }
    }
}
