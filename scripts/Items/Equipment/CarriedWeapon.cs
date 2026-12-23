using System.Collections.Generic;
using System.Linq;

namespace Tracefinder.Items
{
    // Konkretny egzemplarz broni. Equipment.Weapon to wspólny wzorzec i nie zmienia się w trakcie gry.
    public class CarriedWeapon
    {
        private readonly Equipment.Weapon _original;
        private Equipment.Weapon _shape;
        // Kształt z runy Shifting i podobnych trwa do końca walki; runy, materiał i nazwa zostają
        public Equipment.Weapon Template => _shape ?? _original;
        public bool IsReshaped => _shape != null;
        public int PotencyRune { get; set; }
        public int StrikingRune { get; set; }
        // Runy właściwości, najwyżej tyle, ile wynosi potency
        public List<Rune> PropertyRunes { get; } = new();
        // Trucizna nałożona na ostrze; znika po trafieniu albo krytycznym pudle
        public Consumable Poison { get; set; }
        public Consumable SecondPoison { get; set; } // Double Poison
        public int PoisonDc { get; set; }
        public Consumable Ammo { get; set; } // aktywowana magiczna amunicja, czeka na strzał
        public Tracefinder.Character.SpellItem AmmoSpell { get; set; }
        public int? Ammunition { get; set; }
        public bool IsLoaded { get; private set; } = true;
        public WeaponDamageType CurrentDamageType { get; private set; }

        public CarriedWeapon(Equipment.Weapon template)
        {
            _original = template;
            CurrentDamageType = template.DamageType;
            if (template.Special == null)
                return;
            PotencyRune = template.Special.FundamentalRunes[0];
            StrikingRune = template.Special.FundamentalRunes[1];
            PropertyRunes.AddRange(template.Special.PropertyRunes.Select(ItemCatalog.FindRune));
        }

        public string Name => _original.Name;
        public WeaponData Special => _original.Special;
        public bool Follows(string rule) => Special?.Follows(rule) == true;
        // Magiczny egzemplarz ma swoje moce zamiast miejsc na runy właściwości; laska działa jak zwykła broń
        public bool TakesPropertyRunes => Special == null || Special.IsStaff;
        public bool HasRune(string rule) => Properties.Any(r => r.Rule == rule);

        // Doubling Rings: broń w drugiej ręce bierze runy z głównej, a swoje traci
        public CarriedWeapon Mirror { get; set; }
        public bool MirrorsProperties { get; set; }
        private IEnumerable<Rune> Properties => Mirror != null && MirrorsProperties && Special == null ? Mirror.PropertyRunes : PropertyRunes;

        // ---------- talizman, materiał i stany na czas walki ----------

        public Talisman Talisman { get; set; }
        public string Material { get; set; } // kupiony materiał, np. cold-iron
        public int MaterialGrade { get; set; } // 1 low, 2 standard, 3 high
        public string StoredSpell { get; set; } // zaklęcie w runie Spell Reservoir, klucz SpellItem
        public int BoostedRunes { get; set; } // Potency Crystal i Gloom Blade
        public bool HasTigerGrip { get; set; }
        public string BorrowedMaterial { get; set; } // Alloy Orb
        public string ActiveGem { get; set; } // Four-Ways Dogslicer

        public int EffectivePotency => System.Math.Max(Mirror?.PotencyRune ?? PotencyRune, BoostedRunes);
        public int EffectiveStriking => System.Math.Max(Mirror?.StrikingRune ?? StrikingRune, BoostedRunes);
        public bool HasForceful => HasTigerGrip || Template.HasTrait<ForcefulTrait>();
        public bool HasSweep => HasTigerGrip || Template.HasTrait<SweepTrait>();
        public IEnumerable<Rune> ActiveRunes => ActiveGem == null ? Properties : Properties.Append(ItemCatalog.FindRune(ActiveGem));

        // Czym broń jest dla słabości i odporności. Dawnsilver liczy się jako srebro.
        public IEnumerable<string> DamageTags
        {
            get
            {
                IEnumerable<string> materials = BorrowedMaterial != null ? [BorrowedMaterial] : (Special?.Materials ?? []).Append(Material);
                foreach (string material in materials.Where(m => m != null))
                    yield return material == "dawnsilver" ? "silver" : material;
                foreach (Rune rune in ActiveRunes)
                {
                    if (rune.Rule == "ghost-touch" || rune.Family == "Astral")
                        yield return "ghost-touch";
                    if (rune.Name is "Holy" or "Unholy")
                        yield return rune.Name.ToLowerInvariant();
                }
            }
        }

        public void Reshape(Equipment.Weapon shape)
        {
            _shape = shape == _original ? null : shape;
            CurrentDamageType = Template.DamageType;
        }

        public void ResetAfterFight()
        {
            if (_shape != null)
                Reshape(_original);
            BoostedRunes = 0;
            HasTigerGrip = false;
            BorrowedMaterial = ActiveGem = null;
            Ammo = null;
            AmmoSpell = null;
        }

        // Pełna nazwa z runami, np. +1 Striking Flaming Longsword
        public string FullName
        {
            get
            {
                string text = PotencyRune > 0 ? $"+{PotencyRune} " : "";
                text += StrikingRune switch { 1 => "Striking ", 2 => "Greater Striking ", 3 => "Major Striking ", _ => "" };
                string material = Material == null ? "" : WeaponMaterial.Named(Material).Label + " ";
                return text + string.Concat(PropertyRunes.Select(r => r.Name + " ")) + material + Name;
            }
        }

        // Versatile wybiera się przy każdym ataku, a Modular przełącza akcją Interact
        public bool CanStrikeWith(WeaponDamageType type)
        {
            if (type == CurrentDamageType)
                return true;

            foreach (WeaponTrait trait in Template.TraitList)
            {
                if (trait is VersatileTrait versatile && versatile.Damage == type)
                    return true;
            }
            return false;
        }

        public bool SwitchModular(WeaponDamageType type)
        {
            foreach (WeaponTrait trait in Template.TraitList)
            {
                if (trait is ModularTrait modular && System.Array.IndexOf(modular.DamageTypes, type) >= 0)
                {
                    CurrentDamageType = type;
                    return true;
                }
            }
            return false;
        }

        public bool CanFire => IsLoaded && (!Ammunition.HasValue || Ammunition.Value > 0);

        public void Fire()
        {
            if (Ammunition.HasValue)
                Ammunition--;
            if (Template.ActionsToReload > 0)
                IsLoaded = false;
        }

        // Rzucona broń trzeba dobyć ponownie, tak jak przeładowanie kosztuje to akcję
        public void MarkThrown()
        {
            IsLoaded = false;
        }

        public int ActionsToReady => System.Math.Max(Template.ActionsToReload, 1);

        public void Reload()
        {
            IsLoaded = true;
        }
    }

    // Materiał broni i jego stopnie. Ceny za stopień plus dopłata za Bulk. Źródło: Archives of Nethys, Equipment ID 2860 (srebro), 375 (zimne żelazo)
    // oraz wpisy adamantytu i dawnsilver. Zwykły adamantyt (1400 gp, poziom 11) tylko z cytatu na forum Paizo.
    // Duskwood i orichalcum pominięte, bo ich cen nie udało się potwierdzić.
    public sealed record WeaponMaterial(string Id, string Label, bool Common, params (int Level, int PriceGp)?[] Grades)
    {
        public static readonly WeaponMaterial[] All =
        [
            new("cold-iron", "Cold Iron", true, (2, 40), (10, 880), (16, 9000)),
            new("silver", "Silver", true, (2, 40), (10, 880), (16, 9000)),
            new("adamantine", "Adamantine", false, null, (11, 1400), (17, 13500)),
            new("dawnsilver", "Dawnsilver", false, null, (11, 1400), (17, 13500))
        ];

        public static WeaponMaterial Named(string id) => All.FirstOrDefault(m => m.Id == id);
        // Najwyższy poziom run dla stopnia; te same progi podaje opis Alloy Orb
        public static int MaxRuneLevel(int grade) => grade switch { 1 => 8, 2 => 15, _ => 99 };
        public int PriceSp(int grade, int bulk) => Grades[grade - 1] is (_, int gold) ? (gold * 10 + gold * bulk) : 0;
    }
}
