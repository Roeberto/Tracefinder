using System;
using System.Collections.Generic;
using System.Linq;
using Tracefinder.Gameplay;
using Tracefinder.Items;

namespace Tracefinder.Character
{
    public record MonsterStrike(string Name, int AttackBonus, Equipment.Weapon Weapon, int DamageBonus)
    {
        public string DamageType { get; init; } // typ, którego broń nie zna, np. ogień albo obrażenia duchowe
        public IReadOnlyList<MonsterDamage> Extra { get; init; } = [];
        public IReadOnlyList<string> Effects { get; init; } = []; // grab, knockdown, push, także z przedrostkiem improved-
        public Consumable Poison { get; init; }
        public int MaxRangeFeet { get; init; } // zasięg bez przedziałów
    }

    // Połykanie: największy rozmiar ofiary, obrażenia co turę, próg rozcięcia i czy łyka od razu po chwycie
    public record MonsterSwallow(CreatureSize Size, IReadOnlyList<MonsterDamage> Damage, int Rupture, bool Fast);

    public record MonsterTrample(CreatureSize Size, string Strike, int Dc);

    public record MonsterDamage(string Formula, string Type, bool Persistent);

    // Odporność z wyjątkami, np. na wszystko poza siłą i energią życia
    public record MonsterResistance(string Type, int Value, IReadOnlyList<string> Except);

    // Zionięcie albo wybuch. Skutek ma ten sam zapis co zaklęcie, a Recharge to kość rund do ponownego użycia.
    public record MonsterBurst(Spell Effect, int Dc, string Recharge);

    public record MonsterAura(string Name, int Feet, SaveType Save, int Dc);

    // Uses 0 oznacza dowolną liczbę użyć
    public record MonsterSpell(Spell Spell, int Rank, int Uses, int Dc, int Attack);

    // Korekta trudności stwora (Monster Core, AoN Rules ID 3262)
    public enum CreatureAdjustment
    {
        Weak = -1,
        None = 0,
        Elite = 1
    }

    public record Statblock
    {
        // Zdolność obszarowa potwora. To własny balans kampanii, nie dane PF2e.
        public record AreaAbility(string Name, int Actions, int RadiusFeet, int DiceCount, Dice.DiceSize Die, int Flat, int Dc, SaveType Save);

        public string Name { get; init; } = "";
        public int Level { get; init; }
        public int MaxHp { get; init; }
        public int ArmorClass { get; init; }
        public int Perception { get; init; }
        public int Fortitude { get; init; }
        public int Reflex { get; init; }
        public int Will { get; init; }
        public int SpeedFeet { get; init; } = 25;
        public bool IsUndead { get; init; }
        public bool HasReactiveStrike { get; init; }
        // Elita potrafi używać manewrów (na razie tylko Trip) po pierwszym ataku w turze.
        public bool UsesManeuvers { get; init; }
        // Ile razy potwór może rzucić bronią z cechą Thrown; 0 oznacza brak takiej opcji.
        public int ThrownAmmo { get; init; }
        public string Token { get; init; } = "bandit"; // nazwa obrazka żetonu
        public IReadOnlyList<MonsterStrike> Strikes { get; init; } = [];

        // Zdolności Władcy Popiołów; własny balans kampanii, nie dane PF2e.
        public AreaAbility Area { get; init; }
        public bool AshWard { get; init; }
        public int EnragedAttackBonus { get; init; }

        // Zdolności z Monster Core
        public CreatureSize Size { get; init; } = CreatureSize.Medium;
        public IReadOnlyList<string> Traits { get; init; } = [];
        public string Rarity { get; init; } = "common";
        public int? Athletics { get; init; }
        public bool Flies { get; init; }
        public int MagicSaveBonus { get; init; }
        public IReadOnlyList<string> Immunities { get; init; } = [];
        public IReadOnlyList<MonsterResistance> Resistances { get; init; } = [];
        public IReadOnlyDictionary<string, int> Weaknesses { get; init; }
        public (int Dice, int Die) SneakAttack { get; init; }
        public string PackAttack { get; init; }
        public bool Ferocity { get; init; }
        public int Regeneration { get; init; }
        public IReadOnlyList<string> RegenerationStoppedBy { get; init; } = [];
        public (string Formula, string Type, int Dc) Constrict { get; init; }
        public IReadOnlyList<MonsterAura> Auras { get; init; } = [];
        public IReadOnlyList<MonsterBurst> Bursts { get; init; } = [];
        public IReadOnlyList<MonsterSpell> Spells { get; init; } = [];
        public IReadOnlyList<(string Strike, int Count)> Frenzy { get; init; } = [];
        public string Rend { get; init; }
        public bool RechargesOnCritical { get; init; }
        public bool AlwaysSlowed { get; init; }
        public MonsterSwallow Swallow { get; init; }
        public MonsterTrample Trample { get; init; }
        // Pancerz konstruktu: twardość i AC po jego pęknięciu
        public (int Hardness, int BrokenArmorClass) ConstructArmor { get; init; }
        public (string Formula, int Dc) Sting { get; init; }
        // Zdolności opisane nazwą i najwyżej jedną liczbą, np. pounce albo mauler
        public IReadOnlyDictionary<string, int> Knacks { get; init; } = new Dictionary<string, int>();
        // Zdolności, których gra nie wykonuje, tylko z opisu
        public IReadOnlyList<(string Name, string Text)> OtherAbilities { get; init; } = [];

        // Rekord tylko dla kopii ze zmianami (with); dwa stwory to ten sam wpis wyłącznie wtedy, gdy to ten sam obiekt
        public virtual bool Equals(Statblock other) => ReferenceEquals(this, other);
        public override int GetHashCode() => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this);

        private static int AdjustedHp(int level, CreatureAdjustment adjustment)
        {
            return adjustment switch
            {
                CreatureAdjustment.Elite => level <= 1 ? 10 : level <= 4 ? 15 : level <= 19 ? 20 : 30,
                CreatureAdjustment.Weak => level <= 2 ? -10 : level <= 5 ? -15 : level <= 20 ? -20 : -30,
                _ => 0
            };
        }

        // Elite i weak: ±2 do AC, ataków, DC, rzutów, Percepcji i obrażeń ciosów oraz HP według poziomu.
        // Uproszczenie: obrażenia zaklęć, zionięć i trucizn zostają bez zmian.
        public Statblock Adjusted(CreatureAdjustment adjustment)
        {
            if (adjustment == CreatureAdjustment.None)
                return this;
            int shift = 2 * (int)adjustment;
            bool elite = adjustment == CreatureAdjustment.Elite;
            return this with
            {
                Name = $"{Name} ({(elite ? "elite" : "weak")})",
                Level = elite ? Level + (Level <= 0 ? 2 : 1) : Level - (Level == 1 ? 2 : 1),
                MaxHp = Math.Max(MaxHp + AdjustedHp(Level, adjustment), 1),
                ArmorClass = ArmorClass + shift,
                Perception = Perception + shift,
                Fortitude = Fortitude + shift,
                Reflex = Reflex + shift,
                Will = Will + shift,
                Athletics = Athletics + shift,
                Strikes = Strikes.Select(s => s with { AttackBonus = s.AttackBonus + shift, DamageBonus = s.DamageBonus + shift }).ToList(),
                Area = Area == null ? null : Area with { Dc = Area.Dc + shift },
                Constrict = Constrict.Formula == null ? Constrict : (Constrict.Formula, Constrict.Type, Constrict.Dc + shift),
                Auras = Auras.Select(a => a with { Dc = a.Dc > 0 ? a.Dc + shift : 0 }).ToList(),
                Bursts = Bursts.Select(b => b with { Dc = b.Dc + shift }).ToList(),
                Spells = Spells.Select(s => s with { Dc = s.Dc + shift, Attack = s.Attack + shift }).ToList(),
                Trample = Trample == null ? null : Trample with { Dc = Trample.Dc + shift },
                ConstructArmor = ConstructArmor.Hardness == 0 ? ConstructArmor : (ConstructArmor.Hardness, ConstructArmor.BrokenArmorClass + shift),
                Sting = Sting.Formula == null ? Sting : (Sting.Formula, Sting.Dc + shift)
            };
        }
    }

    // Monster Core, odczytane z danych systemu PF2e dla Foundry VTT
    public static class StatblockList
    {
        private static readonly Equipment.Weapon Dogslicer = new()
        {
            Name = "Dogslicer",
            Category = WeaponCategory.Martial,
            DamageDice = Dice.DiceSize.D6,
            DamageType = WeaponDamageType.Slashing,
            DiceNumber = 1,
            Group = WeaponGroup.Sword,
            Kind = WeaponKind.Melee,
            Handedness = WeaponHandedness.OneHanded,
            TraitList = [Trait.Agile, Trait.Backstabber, Trait.Finesse]
        };

        private static readonly Equipment.Weapon Spear = new()
        {
            Name = "Spear",
            Category = WeaponCategory.Simple,
            DamageDice = Dice.DiceSize.D6,
            DamageType = WeaponDamageType.Piercing,
            DiceNumber = 1,
            Group = WeaponGroup.Spear,
            Kind = WeaponKind.Melee,
            Handedness = WeaponHandedness.OneHanded,
            TraitList = [Trait.Thrown(20)],
            RangeIncrement = 20
        };

        private static readonly Equipment.Weapon Scimitar = new()
        {
            Name = "Scimitar",
            Category = WeaponCategory.Martial,
            DamageDice = Dice.DiceSize.D6,
            DamageType = WeaponDamageType.Slashing,
            DiceNumber = 1,
            Group = WeaponGroup.Sword,
            Kind = WeaponKind.Melee,
            Handedness = WeaponHandedness.OneHanded,
            TraitList = [Trait.Forceful, Trait.Sweep]
        };

        private static readonly Equipment.Weapon Sling = new()
        {
            Name = "Sling",
            Category = WeaponCategory.Simple,
            DamageDice = Dice.DiceSize.D4,
            DamageType = WeaponDamageType.Bludgeoning,
            DiceNumber = 1,
            Group = WeaponGroup.Sling,
            Kind = WeaponKind.Ranged,
            Handedness = WeaponHandedness.OneHanded,
            RangeIncrement = 50
        };

        private static readonly Equipment.Weapon Claw = new()
        {
            Name = "Claw",
            Category = WeaponCategory.Unarmed,
            DamageDice = Dice.DiceSize.D4,
            DamageType = WeaponDamageType.Slashing,
            DiceNumber = 1,
            Group = WeaponGroup.Brawling,
            Kind = WeaponKind.Melee,
            Handedness = WeaponHandedness.OneHanded,
            TraitList = [Trait.Agile]
        };

        public static readonly Statblock GoblinWarrior = new()
        {
            Name = "Goblin Warrior",
            Token = "goblin",
            Level = -1,
            MaxHp = 6,
            ArmorClass = 16,
            Perception = 2,
            Fortitude = 5,
            Reflex = 7,
            Will = 3,
            Strikes =
            [
                new("Dogslicer", 7, Dogslicer, 0),
                new("Shortbow", 7, WeaponList.Shortbow, 0)
            ]
        };

        public static readonly Statblock KoboldWarrior = new()
        {
            Name = "Kobold Warrior",
            Token = "kobold",
            Level = -1,
            MaxHp = 7,
            ArmorClass = 16,
            Perception = 3,
            Fortitude = 3,
            Reflex = 7,
            Will = 3,
            ThrownAmmo = 1,
            Strikes =
            [
                new("Spear", 3, Spear, 1),
                new("Sling", 5, Sling, 0)
            ]
        };

        public static readonly Statblock SkeletonGuard = new()
        {
            Name = "Skeleton Guard",
            Token = "skeleton",
            IsUndead = true,
            Level = -1,
            MaxHp = 4,
            ArmorClass = 16,
            Perception = 2,
            Fortitude = 2,
            Reflex = 8,
            Will = 2,
            Strikes =
            [
                new("Scimitar", 6, Scimitar, 2),
                new("Claw", 6, Claw, 2),
                new("Shortbow", 6, WeaponList.Shortbow, 0)
            ]
        };

        public static readonly IReadOnlyList<Statblock> All =
        [
            GoblinWarrior, KoboldWarrior, SkeletonGuard
        ];
    }
}
