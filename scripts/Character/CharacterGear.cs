using System;
using System.Collections.Generic;
using System.Linq;
using Tracefinder.Items;

namespace Tracefinder.Character
{
    // Ekwipunek postaci: druga ręka, tarcza, runy pancerza, przedmioty noszone, materiały zużywalne i zapas alchemika
    public partial class CharacterCore
    {
        public const int MaxWornItems = 10; // limit przedmiotów z inwestyturą
        public const string VialKey = "vial";

        public CarriedWeapon EquippedWeapon { get; set; }
        public CarriedWeapon OffHandWeapon { get; set; }
        public CarriedWeapon Handwraps { get; set; } // runy ataków bez broni
        public ShieldItem Shield { get; set; }
        public bool ShieldStowed { get; set; }
        public int ShieldHp { get; set; } = ShopCatalog.ShieldMaxHp;
        public Dictionary<string, ArmorRunes> ArmorRuneSets = new(); // nazwa pancerza i jego runy
        public List<WornItem> Worn = new();
        public Dictionary<string, int> Potions = new(); // nazwa przedmiotu zużywalnego i ile sztuk
        public Dictionary<string, int> Infused = new(); // darmowe przedmioty alchemika, ważne do odpoczynku
        public Dictionary<string, int> Scrolls = new(); // klucz z SpellItem.Key i ile sztuk
        public List<string> Wands = new();
        public Dictionary<string, int> DailyUses = new(); // zużyte fiolki, różdżki i runy z limitem dziennym

        public bool HasShield
        {
            get => Shield != null;
            set => Shield = value ? Shield ?? ShopCatalog.SteelShield : null;
        }

        // Tarcza poniżej progu jest uszkodzona i nie daje premii, dopóki kowal w osadzie jej nie naprawi
        public bool ShieldUsable => HasShield && ShieldHp > Shield.BrokenThreshold;

        // Tarcza zajmuje drugą rękę, więc nie da się jej użyć z łukiem, bronią dwuręczną ani drugą bronią
        public bool ShieldInHand => HasShield && !ShieldStowed && OffHandWeapon == null && EquippedWeapon?.Template.HandsToAttack != 2;

        // Broń z cechą free-hand (rękawica) nie zajmuje dłoni
        public bool HasFreeHand
        {
            get
            {
                int busy = Hands(EquippedWeapon) + Hands(OffHandWeapon) + (ShieldInHand ? 1 : 0);
                return busy < 2;
            }
        }

        private static int Hands(CarriedWeapon weapon) => weapon == null || weapon.Template.HasTrait<FreeHandTrait>() ? 0 : weapon.Template.HandsToCarry;

        // Dwie bronie wręcz naraz: warunek Double Slice i podobnych
        public bool HasTwoMeleeWeapons => OffHandWeapon?.Template.Kind == WeaponKind.Melee && EquippedWeapon?.Template.Kind == WeaponKind.Melee;

        public string OffHandRefusal(CarriedWeapon weapon)
        {
            if (weapon == null || !Inventory.Contains(weapon))
                return "Tej broni nie ma w ekwipunku.";
            if (weapon == EquippedWeapon)
                return "Ta broń jest już w głównej ręce.";
            if (weapon.Template.HandsToAttack != 1)
                return "Do drugiej ręki pasuje tylko broń jednoręczna.";
            return EquippedWeapon?.Template.HandsToAttack == 2 ? "Broń w głównej ręce wymaga obu rąk." : null;
        }

        // Zmiana broni w głównej ręce; druga ręka zwalnia się, gdy nowa broń jej potrzebuje
        public void Wield(CarriedWeapon weapon)
        {
            EquippedWeapon = weapon;
            if (OffHandWeapon == weapon || weapon?.Template.HandsToAttack == 2)
                OffHandWeapon = null;
        }

        // ---------- premie z przedmiotów ----------

        public ArmorRunes EquippedArmorRunes => EquippedArmor == null ? null : ArmorRuneSets.GetValueOrDefault(EquippedArmor.Name);
        public IEnumerable<Rune> ArmorProperties => EquippedArmorRunes?.Properties ?? Enumerable.Empty<Rune>();

        // Premie przedmiotów się nie sumują: liczy się największa
        public int ItemBonus(string stat)
        {
            int best = Worn.Select(w => w.Bonuses.GetValueOrDefault(stat)).DefaultIfEmpty(0).Max();
            if (stat == "saves")
                best = Math.Max(best, EquippedArmorRunes?.Resilient ?? 0);
            foreach (Rune rune in ArmorProperties)
            {
                if (rune.Bonus is (string name, int value) && name == stat)
                    best = Math.Max(best, value);
            }
            return best;
        }

        // Pancerz z runą albo Bands of Force, które nie działają razem
        public int ArmorItemBonus => Math.Max((EquippedArmor?.AcBonus ?? 0) + (EquippedArmorRunes?.Potency ?? 0), ItemBonus("ac"));

        // ---------- przedmioty na dzień ----------

        public int UsedToday(string key) => DailyUses.GetValueOrDefault(key);
        public void UseToday(string key) => DailyUses[key] = UsedToday(key) + 1;

        public int CountOf(Consumable item) => Potions.GetValueOrDefault(item.Name) + Infused.GetValueOrDefault(item.Name);

        public void AddItem(Consumable item, int count = 1) => Potions[item.Name] = Potions.GetValueOrDefault(item.Name) + count;

        // Najpierw idzie zapas, który i tak przepadnie po odpoczynku. Zwraca true, gdy przedmiot był z tego zapasu.
        public bool SpendItem(Consumable item)
        {
            if (Infused.GetValueOrDefault(item.Name) > 0)
            {
                Infused[item.Name]--;
                return true;
            }
            Potions[item.Name]--;
            return false;
        }

        private void RenewDailyItems()
        {
            DailyUses.Clear();
            Infused.Clear();
            Alchemy.Prepare(this);
        }
    }

    // Zwój albo różdżka: zaklęcie na stałej randze
    public record SpellItem(Spell Spell, int Rank)
    {
        public string Key => $"{Spell.Id}@{Rank}";
        public string ScrollName => $"Zwój: {Spell.Name} (ranga {Rank})";
        public string WandName => $"Różdżka: {Spell.Name} (ranga {Rank})";

        public static SpellItem Parse(string key)
        {
            int at = key?.LastIndexOf('@') ?? -1;
            if (at < 0 || !int.TryParse(key[(at + 1)..], out int rank) || SpellList.Find(key[..at]) is not Spell spell)
                return null;
            return new SpellItem(spell, rank);
        }

        // Zwoju i różdżki używa ten, kto ma to zaklęcie na liście swojej tradycji. Ceny zwojów obejmują tylko zwykłe zaklęcia.
        public static bool CanUse(CharacterCore core, ClassStats classStats, Spell spell)
        {
            string tradition = Spellcasting.Tradition(core, classStats);
            return tradition != null && spell.Traditions.Contains(tradition);
        }

        // Zaklęcia, które warto kupić na zwoju: znane tradycji, działające w walce i możliwe na tej randze
        public static List<Spell> Offered(CharacterCore core, ClassStats classStats, int rank)
        {
            return SpellList.All.Where(s => !s.IsCantrip && !s.IsFocus && !s.IsRitual && s.Rarity == "common" && s.WorksInCombat && s.DataRank <= rank && CanUse(core, classStats, s))
                .OrderByDescending(s => s.DataRank).ThenBy(s => s.Name).ToList();
        }
    }

    // Alchemik: fiolki, Quick Alchemy i zapas robiony co rano.
    // Uproszczenie: zna wszystkie zwykłe receptury do swojego poziomu, a poranny zapas gra dobiera do dziedziny badań.
    public static class Alchemy
    {
        public static bool Knows(CharacterCore core) => core.HasOption("Quick Alchemy");
        public static int MaxVials(CharacterCore core) => 2 + Math.Max(core.AbilityModifier(AbilityScore.Intelligence), 0);
        public static int VialsLeft(CharacterCore core) => Knows(core) ? Math.Max(MaxVials(core) + (Familiar.Has(core, core.OwnClass, FamiliarAbility.ExtraVial) ? 1 : 0) - core.UsedToday(CharacterCore.VialKey), 0) : 0;

        public static List<Consumable> Formulas(CharacterCore core)
        {
            return ItemCatalog.Consumables.Where(c => c.IsAlchemical && c.IsCommon && c.ItemLevel <= core.Level).ToList();
        }

        public static void Prepare(CharacterCore core)
        {
            if (!core.HasOption("Advanced Alchemy") || !Knows(core))
                return;
            List<Consumable> formulas = Formulas(core);
            Consumable Best(Func<Consumable, bool> match) => formulas.Where(match).OrderByDescending(c => c.ItemLevel).FirstOrDefault();
            Consumable life = Best(c => c.Name.EndsWith("Elixir of Life"));
            Consumable[] picks = core.HasOption("Chirurgeon") ? [life, life, Best(c => c.Name.EndsWith("Antidote"))]
                : core.HasOption("Mutagenist") ? [Best(c => c.Name.EndsWith("Bestial Mutagen")), Best(c => c.Name.EndsWith("Juggernaut Mutagen")), life]
                : core.HasOption("Toxicologist") ? [Best(c => c.IsPoison), Best(c => c.IsPoison), life]
                : [Best(c => c.Name.EndsWith("Alchemist's Fire")), Best(c => c.Name.EndsWith("Bottled Lightning")), life];
            picks = picks.Where(p => p != null).ToArray();
            int count = 4 + Math.Max(core.AbilityModifier(AbilityScore.Intelligence), 0);
            for (int i = 0; i < count && picks.Length > 0; i++)
            {
                string name = picks[i % picks.Length].Name;
                core.Infused[name] = core.Infused.GetValueOrDefault(name) + 1;
            }
        }
    }
}
