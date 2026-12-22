using System.Collections.Generic;
using System.Linq;
using Tracefinder.Character;
using Tracefinder.Items;

namespace Tracefinder.World
{
    // Towarzysze do zwerbowania w osadzie, po jednym na klasę. Własne postacie kampanii, nie pregeny z podręcznika.
    public static class Companions
    {
        private record Recipe(string Name, ClassStats Class, AbilityScore Key, int[] Scores, string Background, SkillName[] Skills, Equipment.Weapon[] Weapons, Feat Feat);

        private static readonly Recipe[] Recipes =
        [
            new("Bronisz", ClassList.Fighter, AbilityScore.Strength, [18, 14, 16, 10, 12, 8], "Warrior", [SkillName.Survival, SkillName.Acrobatics, SkillName.Medicine],
                [WeaponList.Longsword, WeaponList.Dagger], FeatList.ViciousSwing),
            new("Mirosława", ClassList.Wizard, AbilityScore.Intelligence, [8, 16, 14, 18, 12, 10], "Scholar", [SkillName.Occultism, SkillName.Society, SkillName.Crafting, SkillName.Nature],
                [WeaponList.Dagger], FeatList.ReachSpell),
            new("Dobrawa", ClassList.Cleric, AbilityScore.Wisdom, [14, 12, 14, 10, 18, 10], "Field Medic", [SkillName.Diplomacy, SkillName.Nature],
                [WeaponList.Dagger], FeatList.HealingHands),
            new("Lis", ClassList.Rogue, AbilityScore.Dexterity, [10, 18, 14, 12, 12, 12], "Criminal", [SkillName.Acrobatics, SkillName.Deception, SkillName.Diplomacy, SkillName.Society, SkillName.Performance, SkillName.Athletics, SkillName.Survival],
                [WeaponList.Rapier, WeaponList.Shortbow], FeatList.NimbleDodge)
        ];

        public static IReadOnlyList<string> Names => Recipes.Select(r => r.Name).ToList();

        public static string ClassOf(string name)
        {
            return Recipes.FirstOrDefault(r => r.Name == name)?.Class.Name;
        }

        // Zwraca null dla nieznanego imienia
        public static CharacterCore Create(string name, int level)
        {
            Recipe recipe = Recipes.FirstOrDefault(r => r.Name == name);
            if (recipe == null)
                return null;

            CharacterCore core = new()
            {
                Name = recipe.Name,
                Level = level,
                ClassID = recipe.Class.Name,
                SelectedKeyAbility = recipe.Key,
                Ancestry = AncestryList.Human,
                Background = BackgroundList.All.FirstOrDefault(b => b.Name == recipe.Background),
                Heritage = OptionData.Heritages.FirstOrDefault(h => h.Name == "Skilled Human"),
                Strength = recipe.Scores[0],
                Dexterity = recipe.Scores[1],
                Constitution = recipe.Scores[2],
                Intelligence = recipe.Scores[3],
                Wisdom = recipe.Scores[4],
                Charisma = recipe.Scores[5]
            };
            foreach (Equipment.Weapon weapon in recipe.Weapons)
                core.Inventory.Add(new CarriedWeapon(weapon));
            core.EquippedWeapon = core.Inventory[0];
            if (LevelUp.AvailableFeatSlots(core, recipe.Class, FeatCategory.Class) > 0)
                LevelUp.TakeFeat(core, recipe.Class, recipe.Feat);
            core.Choices["heritage:skilled-human/skill"] = recipe.Skills[0].ToString().ToLowerInvariant();
            LevelUp.ChooseDefaults(core, recipe.Class);
            // Lista z zapasem: umiejętności wyszkolone skądinąd są pomijane, a resztę wybiera gracz przy rozwoju
            foreach (SkillName skill in recipe.Skills)
                LevelUp.TrainSkill(core, recipe.Class, skill);
            core.InitializeHealth(recipe.Class);
            return core;
        }
    }
}
