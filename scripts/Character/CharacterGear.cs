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
        public Dictionary<string, int> Talismans = new(); // zapas nieprzyczepionych talizmanów
        public Talisman ShieldTalisman { get; set; }
        public int ShieldRune { get; set; } // stopień runy wzmacniającej, 0 to brak
        public bool ShieldFloating { get; set; } // Floating Shield w powietrzu, tylko w walce
        public bool TalismansHeld { get; set; } // gracz oszczędza talizmany, więc nic nie odpala samo
        public Dictionary<string, int> DailyUses = new(); // zużyte fiolki, różdżki i runy z limitem dziennym

        public bool HasShield
        {
            get => Shield != null;
            set => Shield = value ? Shield ?? ShopCatalog.SteelShield : null;
        }

        // Tarcza poniżej progu jest uszkodzona i nie daje premii, dopóki kowal w osadzie jej nie naprawi
        public bool ShieldUsable => HasShield && ShieldHp > ShieldMaxHp / 2;

        // Runa wzmacniająca podnosi twardość i HP zwykłej tarczy, ale nie ponad swoje maksimum
        private int[] Reinforcement => ShieldRune > 0 ? ItemCatalog.FundamentalRune("reinforcing", ShieldRune)?.Reinforcement : null;
        public int ShieldHardness => Shield == null ? 0 : Reinforcement is { } r ? Math.Max(Math.Min(Shield.Hardness + r[0], r[2]), Shield.Hardness) : Shield.Hardness;
        public int ShieldMaxHp => Shield == null ? 0 : Reinforcement is { } r ? Math.Max(Math.Min(Shield.MaxHp + r[1], r[3]), Shield.MaxHp) : Shield.MaxHp;

        // Nowa tarcza zaczyna w pełni sprawna i bez runy poprzedniej
        public void TakeShield(ShieldItem shield)
        {
            ReturnTalisman(ShieldTalisman);
            ShieldTalisman = null;
            Shield = shield;
            ShieldRune = 0;
            ShieldHp = ShieldMaxHp;
        }

        // Magiczny pancerz przychodzi ze swoimi runami
        public void OwnArmor(Armor armor)
        {
            OwnedArmors.Add(armor);
            if (armor.Special != null)
                ArmorRuneSets[armor.Name] = ArmorRunes.For(armor);
        }

        public void ReturnTalisman(Talisman talisman)
        {
            if (talisman != null)
                Talismans[talisman.Name] = Talismans.GetValueOrDefault(talisman.Name) + 1;
        }

        // Magiczne rzeczy, które teraz działają: broń w rękach, założony pancerz i tarcza w ręku
        public IEnumerable<SpecialItem> ActiveGear
        {
            get
            {
                if (EquippedWeapon?.Special != null)
                    yield return EquippedWeapon.Special;
                if (OffHandWeapon?.Special != null && OffHandWeapon.Special != EquippedWeapon?.Special)
                    yield return OffHandWeapon.Special;
                if (EquippedArmor?.Special != null)
                    yield return EquippedArmor.Special;
                if (Shield is { IsSpecial: true } && (ShieldInHand || ShieldFloating))
                    yield return Shield;
                foreach (WornItem item in Worn.Where(w => w.HasPowers))
                    yield return item;
            }
        }

        // Rzeczy bez działania w walce: narzędzia, skarby, ubrania
        public Dictionary<string, int> Goods = new();

        public bool GearFollows(string rule) => ActiveGear.Any(g => g.Follows(rule));

        // Tarcza zajmuje drugą rękę, więc nie da się jej użyć z łukiem, bronią dwuręczną ani drugą bronią
        public bool ShieldInHand => HasShield && !ShieldStowed && !ShieldFloating && OffHandWeapon == null && EquippedWeapon?.Template.HandsToAttack != 2;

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
            int best = Math.Max(0, Worn.Select(w => w.Bonuses.GetValueOrDefault(stat)).DefaultIfEmpty(0).Max());
            best = Math.Max(best, ActiveGear.Select(g => g.Bonuses.GetValueOrDefault(stat)).DefaultIfEmpty(0).Max());
            if (stat == "saves")
                best = Math.Max(best, EquippedArmorRunes?.Resilient ?? 0);
            foreach (Rune rune in ArmorProperties)
            {
                if (rune.Bonus is (string name, int value) && name == stat)
                    best = Math.Max(best, value);
            }
            // Kara z przedmiotu, np. Clandestine Cloak, liczy się obok premii
            return best + Math.Min(ActiveGear.Select(g => g.Bonuses.GetValueOrDefault(stat)).DefaultIfEmpty(0).Min(), 0);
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
    // Widened: Wand of Widening, większy obszar za jedną akcję więcej
    public record SpellItem(Spell Spell, int Rank, bool Widened = false)
    {
        public string Key => $"{Spell.Id}@{Rank}{(Widened ? "+w" : "")}";
        public string ScrollName => $"Zwój: {Spell.Name} (ranga {Rank})";
        public string WandName => $"{(Widened ? "Wand of Widening" : "Różdżka")}: {Spell.Name} (ranga {Rank})";

        public static SpellItem Parse(string key)
        {
            bool widened = key?.EndsWith("+w") == true;
            if (widened)
                key = key[..^2];
            int at = key?.LastIndexOf('@') ?? -1;
            if (at < 0 || !int.TryParse(key[(at + 1)..], out int rank) || SpellList.Find(key[..at]) is not Spell spell)
                return null;
            return new SpellItem(spell, rank, widened);
        }

        // Wand of Widening przyjmuje tylko zaklęcia bez czasu trwania, za najwyżej dwie akcje, z wybuchem od 10 stóp, stożkiem albo linią
        public static bool CanWiden(Spell spell)
        {
            SpellArea area = spell.AreaAt(Math.Max(spell.DataRank, 1), spell.Actions);
            return spell.Duration == null && spell.Actions is 1 or 2 && area != null && (area.Shape is "cone" or "line" || area.Shape == "burst" && area.Feet >= 10);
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
            // Efficient Alchemy i Advanced Efficient Alchemy
            int batch = core.HasOption("Advanced Efficient Alchemy") ? core.Level >= 16 ? 10 : 8 : core.HasOption("Efficient Alchemy (Alchemist)") ? 6 : 4;
            int count = batch + Math.Max(core.AbilityModifier(AbilityScore.Intelligence), 0);
            for (int i = 0; i < count && picks.Length > 0; i++)
            {
                string name = picks[i % picks.Length].Name;
                core.Infused[name] = core.Infused.GetValueOrDefault(name) + 1;
            }
        }
    }

    // Laska: zaklęcia za ładunki. Dziennie ma ich tyle, ile wynosi najwyższa ranga slotów właściciela; źródło: GM Core, Staves.
    // Uproszczenie: bez dokładania ładunków ze slotów i bez zużywania slotów przez klasy spontaniczne.
    public static class Staff
    {
        private const string ChargesKey = "staff-charges";
        private const string BoundKey = "staff:";

        public static CarriedWeapon Held(CharacterCore core) => new[] { core.EquippedWeapon, core.OffHandWeapon }.FirstOrDefault(w => w?.Special?.IsStaff == true);

        public static int MaxCharges(CharacterCore core, ClassStats classStats) => Spellcasting.IsCaster(classStats) ? SpellSlots.HighestRank(core.Level) : 0;

        public static int ChargesLeft(CharacterCore core, ClassStats classStats) => Math.Max(MaxCharges(core, classStats) - core.UsedToday(ChargesKey), 0);

        // Zaklęcia, które ta postać może rzucić z laski: z listy swojej tradycji
        public static List<SpellItem> Spells(CharacterCore core, ClassStats classStats, CarriedWeapon staff)
        {
            List<SpellItem> spells = new();
            foreach ((int rank, List<string> ids) in staff?.Special?.StaffSpells ?? new Dictionary<int, List<string>>())
                spells.AddRange(ids.Select(SpellList.Find).Where(s => s != null && SpellItem.CanUse(core, classStats, s)).Select(s => new SpellItem(s, rank == 0 ? Math.Max((core.Level + 1) / 2, 1) : rank)));
            return spells;
        }

        public static string Refusal(CharacterCore core, ClassStats classStats, SpellItem spell)
        {
            CarriedWeapon staff = Held(core);
            if (staff == null)
                return "Laskę trzeba trzymać w ręku.";
            if (!Spells(core, classStats, staff).Contains(spell))
                return "Tego zaklęcia nie da się rzucić z tej laski.";
            if (core.DailyUses.Keys.Any(k => k.StartsWith(BoundKey) && k != BoundKey + staff.Name))
                return "Dziś przygotowana jest inna laska.";
            return spell.Spell.IsCantrip || ChargesLeft(core, classStats) >= spell.Rank ? null : $"Za mało ładunków: zostało {ChargesLeft(core, classStats)}.";
        }

        public static void Spend(CharacterCore core, SpellItem spell)
        {
            core.DailyUses[BoundKey + Held(core).Name] = 1;
            if (!spell.Spell.IsCantrip)
                core.DailyUses[ChargesKey] = core.UsedToday(ChargesKey) + spell.Rank;
        }
    }

    // Przyczepianie talizmanów poza walką (Affix a Talisman, 10 minut), jeden na przedmiot
    public static class Talismans
    {
        // Miejsca na talizman tej postaci: opis, obecny talizman, dopasowanie i zmiana
        public static List<TalismanSlot> Slots(CharacterCore core)
        {
            List<TalismanSlot> slots = new();
            foreach (CarriedWeapon weapon in core.Inventory.Append(core.Handwraps).Where(w => w != null))
                slots.Add(new TalismanSlot(weapon.FullName, weapon.Talisman, t => t.FitsWeapon(weapon.Template), t => weapon.Talisman = t));
            if (core.EquippedArmor is Armor armor)
            {
                slots.Add(new TalismanSlot(armor.Name, core.EquippedArmorRunes?.Talisman, t => t.FitsArmor, t =>
                {
                    if (!core.ArmorRuneSets.TryGetValue(armor.Name, out ArmorRunes runes))
                        core.ArmorRuneSets[armor.Name] = runes = new ArmorRunes();
                    runes.Talisman = t;
                }));
            }
            if (core.HasShield)
                slots.Add(new TalismanSlot(core.Shield.Name, core.ShieldTalisman, t => t.FitsShield, t => core.ShieldTalisman = t));
            return slots;
        }

        public static bool Affix(CharacterCore core, TalismanSlot slot, Talisman talisman)
        {
            if (talisman == null || !slot.Fits(talisman) || core.Talismans.GetValueOrDefault(talisman.Name) <= 0)
                return false;
            core.Talismans[talisman.Name]--;
            core.ReturnTalisman(slot.Current);
            slot.Set(talisman);
            return true;
        }

        public static bool Remove(CharacterCore core, TalismanSlot slot)
        {
            if (slot.Current == null)
                return false;
            core.ReturnTalisman(slot.Current);
            slot.Set(null);
            return true;
        }

        // Null, gdy postać ma wymaganą rangę
        public static string SkillRefusal(CharacterCore core, ClassStats classStats, Talisman talisman)
        {
            if (talisman.Skill == null)
                return null;
            ProficiencyRank needed = Enum.Parse<ProficiencyRank>(talisman.Skill[1]);
            ProficiencyRank rank = talisman.Skill[0] == "Perception" ? PerceptionRank(core, classStats) : core.GetSkillRank(Enum.Parse<SkillName>(talisman.Skill[0]), classStats);
            return rank >= needed ? null : $"Wymaga: {talisman.Skill[0]} ({talisman.Skill[1]}).";
        }

        // Ranga Percepcji odczytana z gotowego wyniku, bo klasy trzymają ją różnie
        private static ProficiencyRank PerceptionRank(CharacterCore core, ClassStats classStats)
        {
            int bonus = core.ComputePerception(classStats) - core.AbilityModifier(AbilityScore.Wisdom) - core.ItemBonus("perception") - core.Level;
            return bonus >= 8 ? ProficiencyRank.Legendary : bonus >= 6 ? ProficiencyRank.Master : bonus >= 4 ? ProficiencyRank.Expert : bonus >= 2 ? ProficiencyRank.Trained : ProficiencyRank.Untrained;
        }
    }

    public sealed record TalismanSlot(string Item, Talisman Current, Func<Talisman, bool> Fits, Action<Talisman> Set);

    // Runa Spell Reservoir: zaklęcie do rangi 3 włożone w broń poza walką, kosztem slotu
    public static class SpellReservoir
    {
        public const int MaxRank = 3;

        public static List<SpellItem> Storable(CharacterCore core, ClassStats classStats, int maxRank = MaxRank)
        {
            if (!Spellcasting.IsCaster(classStats))
                return new List<SpellItem>();
            return Spellcasting.Known(core, classStats).Where(s => !s.IsFocus && s.WorksInCombat && s.MinActions <= 2 && s.Who is "any" or "all" && s.IsHostile && s.AreaAt(1, s.MinActions) == null)
                .SelectMany(s => core.CastingRanks(s, classStats).Where(r => r <= maxRank).Select(r => new SpellItem(s, r))).ToList();
        }

        public static bool Store(CharacterCore core, ClassStats classStats, CarriedWeapon weapon, SpellItem spell)
        {
            if (weapon?.HasRune("reservoir") != true || weapon.StoredSpell != null || !Storable(core, classStats).Contains(spell))
                return false;
            if (!spell.Spell.IsCantrip)
                core.ConsumeSlot(spell.Spell, spell.Rank, classStats);
            weapon.StoredSpell = spell.Key;
            return true;
        }
    }
}
