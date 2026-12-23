using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Tracefinder.Items;

namespace Tracefinder.Character
{
    public record CharacterSave(
        string Name,
        int Level,
        int Experience,
        int Strength,
        int Dexterity,
        int Constitution,
        int Intelligence,
        int Wisdom,
        int Charisma,
        string ClassName,
        AbilityScore KeyAbility,
        string AncestryName,
        List<SkillName> ExtraTrainedSkills,
        string WeaponName,
        List<string> FeatNames,
        Dictionary<SkillName, ProficiencyRank> SkillIncreases = null,
        int SkillIncreasesUsed = 0,
        List<AbilityScore> AttributeBoosts = null,
        List<WeaponSave> Weapons = null,
        int EquippedWeaponIndex = -1,
        string ArmorName = null,
        List<string> OwnedArmors = null,
        bool HasShield = false,
        int ShieldHp = ShopCatalog.ShieldMaxHp,
        Dictionary<string, int> Potions = null,
        int Silver = 0,
        string BackgroundName = null,
        Dictionary<int, int> SpellSlotsUsed = null,
        int FontSlotsUsed = 0,
        int? CurrentHp = null,
        int Dying = 0,
        int Wounded = 0,
        int HeroPoints = 0,
        string HeritageName = null,
        Dictionary<string, string> Choices = null,
        Dictionary<string, int> SkillFeatsInGeneralSlots = null,
        AttributePlan AttributePlan = null,
        List<string> ExtraLanguages = null,
        Dictionary<int, int> CurriculumSlotsUsed = null,
        Dictionary<int, List<string>> KnownSpells = null,
        int FocusSpent = 0,
        bool BondedItemDrained = false,
        string ShieldName = null,
        bool ShieldStowed = false,
        int OffHandWeaponIndex = -1,
        WeaponSave Handwraps = null,
        Dictionary<string, ArmorRuneSave> ArmorRunes = null,
        List<string> Worn = null,
        Dictionary<string, int> Infused = null,
        Dictionary<string, int> Scrolls = null,
        List<string> Wands = null,
        Dictionary<string, int> Goods = null,
        Dictionary<string, int> DailyUses = null,
        int Cursebound = 0,
        bool CompanionDown = false,
        Dictionary<string, int> Talismans = null,
        string ShieldTalisman = null,
        int ShieldRune = 0,
        bool TalismansHeld = false,
        Appearance Look = null);

    public record WeaponSave(string Name, int PotencyRune, int StrikingRune, List<string> Runes = null, string Talisman = null, string Material = null, int MaterialGrade = 0, string StoredSpell = null);
    public record ArmorRuneSave(int Potency, int Resilient, List<string> Properties, string Talisman = null);

    // Zapis postaci jako pliki JSON. Starsze pliki bez ekwipunku i HP wczytują się jako postać w pełni sił.
    public class CharacterRepository
    {
        private const string Extension = ".json";

        private static readonly JsonSerializerOptions Options = new()
        {
            WriteIndented = true,
            Converters = { new JsonStringEnumConverter() }
        };

        private readonly string _directory;

        public CharacterRepository(string directory)
        {
            _directory = directory;
        }

        public IReadOnlyList<string> ListNames()
        {
            if (!Directory.Exists(_directory))
                return Array.Empty<string>();

            return Directory.GetFiles(_directory, "*" + Extension)
                .Select(path => Path.GetFileNameWithoutExtension(path))
                .OrderBy(name => name, StringComparer.CurrentCulture)
                .ToList();
        }

        public bool Exists(string name)
        {
            string fileName = FileNameFor(name);
            return fileName.Length > 0 && File.Exists(Path.Combine(_directory, fileName + Extension));
        }

        public void Save(CharacterCore character)
        {
            string fileName = FileNameFor(character.Name);
            if (fileName.Length == 0)
                throw new ArgumentException("Nazwa postaci jest pusta.");

            Directory.CreateDirectory(_directory);
            File.WriteAllText(Path.Combine(_directory, fileName + Extension), JsonSerializer.Serialize(ToSave(character), Options));
        }

        // Zwraca null, gdy pliku nie ma albo nie da się go odczytać
        public CharacterCore Load(string name)
        {
            string path = Path.Combine(_directory, FileNameFor(name) + Extension);
            if (!File.Exists(path))
                return null;

            try
            {
                CharacterSave save = JsonSerializer.Deserialize<CharacterSave>(File.ReadAllText(path), Options);
                return save == null ? null : FromSave(save);
            }
            catch (JsonException)
            {
                return null;
            }
        }

        // Nazwa postaci to tekst wpisany przez gracza, więc nie może wyjść poza katalog zapisów
        public static string FileNameFor(string name)
        {
            StringBuilder safe = new();
            foreach (char c in name ?? "")
            {
                if (char.IsLetterOrDigit(c) || c == ' ' || c == '-' || c == '_')
                    safe.Append(c);
            }
            return safe.ToString().Trim();
        }

        public static CharacterSave ToSave(CharacterCore c)
        {
            return new CharacterSave(
                c.Name, c.Level, c.Experience,
                c.Strength, c.Dexterity, c.Constitution, c.Intelligence, c.Wisdom, c.Charisma,
                c.ClassID, c.SelectedKeyAbility, c.Ancestry?.Name,
                c.ExtraTrainedSkills.ToList(),
                c.EquippedWeapon?.Name,
                c.Feats.Select(f => f.Name).ToList(),
                new Dictionary<SkillName, ProficiencyRank>(c.SkillIncreases),
                c.SkillIncreasesUsed,
                c.AttributeBoosts.ToList(),
                c.Inventory.Select(ToSave).ToList(),
                c.Inventory.IndexOf(c.EquippedWeapon),
                c.EquippedArmor?.Name,
                c.OwnedArmors.Select(a => a.Name).ToList(),
                c.HasShield,
                c.ShieldHp,
                new Dictionary<string, int>(c.Potions),
                c.Silver,
                c.Background?.Name,
                new Dictionary<int, int>(c.SpellSlotsUsed),
                c.FontSlotsUsed,
                c.Health.CurrentHp,
                c.Health.Dying,
                c.Health.Wounded,
                c.Health.HeroPoints,
                c.Heritage?.Name,
                new Dictionary<string, string>(c.Choices),
                new Dictionary<string, int>(c.SkillFeatsInGeneralSlots),
                c.AttributePlan?.Copy(),
                c.ExtraLanguages.ToList(),
                new Dictionary<int, int>(c.CurriculumSlotsUsed),
                c.KnownSpells.ToDictionary(p => p.Key, p => p.Value.ToList()),
                c.FocusSpent,
                c.BondedItemDrained,
                c.Shield?.Name,
                c.ShieldStowed,
                c.Inventory.IndexOf(c.OffHandWeapon),
                c.Handwraps == null ? null : ToSave(c.Handwraps),
                c.ArmorRuneSets.ToDictionary(p => p.Key, p => new ArmorRuneSave(p.Value.Potency, p.Value.Resilient, p.Value.Properties.Select(r => r.Name).ToList(), p.Value.Talisman?.Name)),
                c.Worn.Select(w => w.Name).ToList(),
                new Dictionary<string, int>(c.Infused),
                new Dictionary<string, int>(c.Scrolls),
                c.Wands.ToList(),
                new Dictionary<string, int>(c.Goods),
                new Dictionary<string, int>(c.DailyUses),
                c.Cursebound,
                c.CompanionDown,
                new Dictionary<string, int>(c.Talismans),
                c.ShieldTalisman?.Name,
                c.ShieldRune,
                c.TalismansHeld,
                c.CustomLook);
        }

        private static WeaponSave ToSave(CarriedWeapon weapon)
        {
            return new WeaponSave(weapon.Name, weapon.PotencyRune, weapon.StrikingRune, weapon.PropertyRunes.Select(r => r.Name).ToList(), weapon.Talisman?.Name, weapon.Material, weapon.MaterialGrade, weapon.StoredSpell);
        }

        private static CarriedWeapon FromSave(WeaponSave saved, Equipment.Weapon template)
        {
            CarriedWeapon weapon = new(template)
            {
                PotencyRune = saved.PotencyRune, StrikingRune = saved.StrikingRune, Talisman = ItemCatalog.FindTalisman(saved.Talisman),
                Material = WeaponMaterial.Named(saved.Material)?.Id, MaterialGrade = saved.MaterialGrade, StoredSpell = SpellItem.Parse(saved.StoredSpell)?.Key
            };
            // Magiczny egzemplarz dostaje swoje runy już przy tworzeniu
            weapon.PropertyRunes.Clear();
            weapon.PropertyRunes.AddRange((saved.Runes ?? new List<string>()).Select(ItemCatalog.FindRune).Where(r => r != null));
            return weapon;
        }

        private static void LoadGear(CharacterCore core, CharacterSave s)
        {
            core.ShieldStowed = s.ShieldStowed;
            core.ShieldTalisman = ItemCatalog.FindTalisman(s.ShieldTalisman);
            core.TalismansHeld = s.TalismansHeld;
            foreach (KeyValuePair<string, int> talisman in (s.Talismans ?? new Dictionary<string, int>()).Where(t => ItemCatalog.FindTalisman(t.Key) != null))
                core.Talismans[talisman.Key] = talisman.Value;
            if (s.Handwraps != null)
                core.Handwraps = FromSave(s.Handwraps, WeaponList.Handwraps);
            foreach (KeyValuePair<string, ArmorRuneSave> saved in s.ArmorRunes ?? new Dictionary<string, ArmorRuneSave>())
            {
                ArmorRunes runes = new() { Potency = saved.Value.Potency, Resilient = saved.Value.Resilient, Talisman = ItemCatalog.FindTalisman(saved.Value.Talisman) };
                runes.Properties.AddRange((saved.Value.Properties ?? new List<string>()).Select(ItemCatalog.FindRune).Where(r => r != null));
                core.ArmorRuneSets[saved.Key] = runes;
            }
            core.Worn.AddRange((s.Worn ?? new List<string>()).Select(n => ItemCatalog.File.Worn.Find(w => w.Name == n)).Where(w => w != null));
            core.Wands.AddRange((s.Wands ?? new List<string>()).Where(k => SpellItem.Parse(k) != null));
            foreach (KeyValuePair<string, int> goods in (s.Goods ?? new Dictionary<string, int>()).Where(g => ItemCatalog.FindGoods(g.Key) != null))
                core.Goods[goods.Key] = goods.Value;
            foreach (KeyValuePair<string, int> infused in s.Infused ?? new Dictionary<string, int>())
                core.Infused[infused.Key] = infused.Value;
            foreach (KeyValuePair<string, int> scroll in s.Scrolls ?? new Dictionary<string, int>())
                core.Scrolls[scroll.Key] = scroll.Value;
            foreach (KeyValuePair<string, int> used in s.DailyUses ?? new Dictionary<string, int>())
                core.DailyUses[used.Key] = used.Value;
        }

        public static CharacterCore FromSave(CharacterSave s)
        {
            CharacterCore core = new()
            {
                Name = s.Name,
                Level = s.Level,
                Experience = s.Experience,
                Strength = s.Strength,
                Dexterity = s.Dexterity,
                Constitution = s.Constitution,
                Intelligence = s.Intelligence,
                Wisdom = s.Wisdom,
                Charisma = s.Charisma,
                ClassID = s.ClassName,
                SelectedKeyAbility = s.KeyAbility,
                Ancestry = AncestryList.All.FirstOrDefault(a => a.Name == s.AncestryName),
                SkillIncreasesUsed = s.SkillIncreasesUsed,
                // Starsze zapisy znały tylko stalową tarczę
                Shield = s.HasShield ? ShopCatalog.Shields.FirstOrDefault(i => i.Name == s.ShieldName) ?? ShopCatalog.SteelShield : null,
                ShieldRune = s.ShieldRune,
                ShieldHp = s.ShieldHp,
                Silver = s.Silver,
                FontSlotsUsed = s.FontSlotsUsed,
                BondedItemDrained = s.BondedItemDrained,
                CompanionDown = s.CompanionDown,
                FocusSpent = s.FocusSpent,
                Cursebound = s.Cursebound,
                Heritage = OptionData.Heritages.FirstOrDefault(h => h.Name == s.HeritageName),
                AttributePlan = s.AttributePlan?.Copy(),
                Background = BackgroundList.All.FirstOrDefault(b => b.Name == s.BackgroundName),
                EquippedArmor = ShopCatalog.Armors.FirstOrDefault(a => a.Name == s.ArmorName),
                CustomLook = s.Look
            };
            foreach (string armor in s.OwnedArmors ?? new List<string>())
            {
                Armor owned = ShopCatalog.Armors.FirstOrDefault(a => a.Name == armor);
                if (owned != null)
                    core.OwnedArmors.Add(owned);
            }
            foreach (KeyValuePair<string, int> potion in s.Potions ?? new Dictionary<string, int>())
                core.Potions[potion.Key] = potion.Value;
            foreach (KeyValuePair<int, int> slot in s.SpellSlotsUsed ?? new Dictionary<int, int>())
                core.SpellSlotsUsed[slot.Key] = slot.Value;
            foreach (KeyValuePair<int, int> slot in s.CurriculumSlotsUsed ?? new Dictionary<int, int>())
                core.CurriculumSlotsUsed[slot.Key] = slot.Value;
            foreach (KeyValuePair<int, List<string>> known in s.KnownSpells ?? new Dictionary<int, List<string>>())
                core.KnownSpells[known.Key] = known.Value.ToList();
            core.ExtraTrainedSkills.AddRange(s.ExtraTrainedSkills ?? new List<SkillName>());
            core.AttributeBoosts.AddRange(s.AttributeBoosts ?? new List<AbilityScore>());
            foreach (KeyValuePair<SkillName, ProficiencyRank> increase in s.SkillIncreases ?? new Dictionary<SkillName, ProficiencyRank>())
                core.SkillIncreases[increase.Key] = increase.Value;

            LoadGear(core, s);
            LoadWeapons(core, s);

            foreach (string featName in s.FeatNames ?? new List<string>())
            {
                Feat feat = FeatList.All.FirstOrDefault(f => f.Name == featName);
                if (feat != null)
                    core.Feats.Add(feat);
            }

            foreach (KeyValuePair<string, string> choice in s.Choices ?? new Dictionary<string, string>())
                core.Choices[choice.Key] = choice.Value;
            foreach (KeyValuePair<string, int> moved in s.SkillFeatsInGeneralSlots ?? new Dictionary<string, int>())
                core.SkillFeatsInGeneralSlots[moved.Key] = moved.Value;
            core.ExtraLanguages.AddRange(s.ExtraLanguages ?? new List<string>());
            if (s.Choices == null)
                MoveBonusFeats(core);

            ClassStats classStats = ClassList.ByName(s.ClassName);
            if (classStats != null)
            {
                core.InitializeHealth(classStats);
                if (s.CurrentHp.HasValue)
                    core.Health.Restore(s.CurrentHp.Value, s.Dying, s.Wounded, s.HeroPoints);
            }
            return core;
        }

        // Starsze zapisy trzymały feat z Natural Ambition i General Training na zwykłej liście
        private static void MoveBonusFeats(CharacterCore core)
        {
            foreach ((Feat source, string flag, FeatCategory category) in new[]
                { (FeatList.NaturalAmbition, "naturalAmbition", FeatCategory.Class), (FeatList.GeneralTraining, "feat", FeatCategory.General) })
            {
                if (!core.Feats.Contains(source))
                    continue;
                Feat bonus = core.Feats.FindLast(f => f.Category == category && f.Level == 1);
                if (bonus == null)
                    continue;
                core.Feats.Remove(bonus);
                core.Choices[$"{source.Id}/{flag}"] = bonus.Id;
            }
        }

        private static void LoadWeapons(CharacterCore core, CharacterSave s)
        {
            if (s.Weapons == null)
            {
                Equipment.Weapon weapon = WeaponList.Named(s.WeaponName);
                if (weapon != null)
                {
                    core.EquippedWeapon = new CarriedWeapon(weapon);
                    core.Inventory.Add(core.EquippedWeapon);
                }
                return;
            }

            foreach (WeaponSave saved in s.Weapons)
            {
                Equipment.Weapon template = WeaponList.Named(saved.Name);
                if (template != null)
                    core.Inventory.Add(FromSave(saved, template));
            }
            if (s.EquippedWeaponIndex >= 0 && s.EquippedWeaponIndex < core.Inventory.Count)
                core.EquippedWeapon = core.Inventory[s.EquippedWeaponIndex];
            if (s.OffHandWeaponIndex >= 0 && s.OffHandWeaponIndex < core.Inventory.Count)
                core.OffHandWeapon = core.Inventory[s.OffHandWeaponIndex];
        }
    }
}
