using System.Collections.Generic;
using System.Linq;
using Tracefinder.Character;
using Tracefinder.Gameplay;
using Tracefinder.Items;

namespace Tracefinder.Combat
{
    // Ataki bez broni: pięść, postawy mnicha i zwierzęcy instynkt barbarzyńcy. Wartości z danych Foundry (feats, class-features).
    public static class UnarmedAttacks
    {
        public static readonly Equipment.Weapon Fist = Make("Fist", Dice.DiceSize.D4, WeaponDamageType.Bludgeoning, Trait.Agile, Trait.Finesse, Trait.Nonlethal, Trait.Unarmed);
        private static readonly Equipment.Weapon PowerfulFist = Make("Fist", Dice.DiceSize.D6, WeaponDamageType.Bludgeoning, Trait.Agile, Trait.Finesse, Trait.Nonlethal, Trait.Unarmed);

        // Stone Fist Elixir
        private static readonly Equipment.Weapon StoneFist = Make("Fist", Dice.DiceSize.D6, WeaponDamageType.Bludgeoning, Trait.Agile, Trait.Finesse, Trait.Unarmed);

        public static readonly IReadOnlyList<Stance> Stances =
        [
            new("Crane Stance", Make("Crane Wing", Dice.DiceSize.D6, WeaponDamageType.Bludgeoning, Trait.Agile, Trait.Finesse, Trait.Nonlethal, Trait.Unarmed), true),
            new("Dragon Stance", Make("Dragon Tail", Dice.DiceSize.D10, WeaponDamageType.Bludgeoning, Trait.Backswing, Trait.Nonlethal, Trait.Unarmed)),
            new("Mountain Stance", Make("Falling Stone", Dice.DiceSize.D8, WeaponDamageType.Bludgeoning, Trait.Forceful, Trait.Nonlethal, Trait.Unarmed), true),
            new("Stumbling Stance", Make("Stumbling Swing", Dice.DiceSize.D8, WeaponDamageType.Bludgeoning, Trait.Agile, Trait.Backstabber, Trait.Finesse, Trait.Nonlethal, Trait.Unarmed), true, false),
            new("Tiger Stance", Make("Tiger Claw", Dice.DiceSize.D8, WeaponDamageType.Slashing, Trait.Agile, Trait.Finesse, Trait.Nonlethal, Trait.Unarmed)),
            new("Wolf Stance", Make("Wolf Jaw", Dice.DiceSize.D8, WeaponDamageType.Piercing, Trait.Agile, Trait.Backstabber, Trait.Finesse, Trait.Nonlethal, Trait.Unarmed)),
            new("Cobra Stance", Make("Cobra Fang", Dice.DiceSize.D4, WeaponDamageType.Piercing, Trait.Agile, Trait.Deadly(Dice.DiceSize.D10), Trait.Finesse, Trait.Unarmed), true, false),
            new("Ironblood Stance", Make("Iron Sweep", Dice.DiceSize.D8, WeaponDamageType.Bludgeoning, Trait.Nonlethal, Trait.Parry, Trait.Sweep, Trait.Unarmed)),
            new("Tangled Forest Stance", Make("Lashing Branch", Dice.DiceSize.D8, WeaponDamageType.Slashing, Trait.Agile, Trait.Finesse, Trait.Nonlethal, Trait.Unarmed)),
            new("Point Blank Stance", NeedsNoArmor: false),
            new("Disruptive Stance", NeedsNoArmor: false),
            new("Disarming Stance", NeedsNoArmor: false),
            new("Mobile Shot Stance", NeedsNoArmor: false),
            new("Buckler Dance", NeedsNoArmor: false),
            new("Dueling Dance (Fighter)", NeedsNoArmor: false),
            new("Lunging Stance", NeedsNoArmor: false),
            new("Paragon's Guard", NeedsNoArmor: false),
            new("Graceful Poise", NeedsNoArmor: false),
            new("Multishot Stance", NeedsNoArmor: false),
            new("Twinned Defense (Fighter)", NeedsNoArmor: false)
        ];

        // Ataki zwierząt z Animal Instinct. Sieć pająka pominięta, bo nie zadaje obrażeń.
        private static readonly Dictionary<string, (string Name, int Die, WeaponDamageType Type, WeaponTrait[] Traits)[]> Animals = new()
        {
            ["ankylosaurus"] = [("Tail", 10, WeaponDamageType.Bludgeoning, [Trait.Razing])],
            ["ant"] = [("Mandibles", 10, WeaponDamageType.Piercing, [Trait.Grapple])],
            ["ape"] = [("Ape Fist", 10, WeaponDamageType.Bludgeoning, [Trait.Grapple])],
            ["bat"] = [("Fangs", 10, WeaponDamageType.Piercing, []), ("Wings", 4, WeaponDamageType.Piercing, [Trait.Parry])],
            ["bear"] = [("Jaws", 10, WeaponDamageType.Piercing, []), ("Claw", 6, WeaponDamageType.Slashing, [Trait.Agile])],
            ["bird"] = [("Beak", 10, WeaponDamageType.Piercing, []), ("Talon", 6, WeaponDamageType.Slashing, [Trait.Agile])],
            ["brontosaurus"] = [("Tail", 10, WeaponDamageType.Bludgeoning, [Trait.Trip])],
            ["bull"] = [("Horn", 10, WeaponDamageType.Piercing, [Trait.Shove])],
            ["cat"] = [("Jaws", 10, WeaponDamageType.Piercing, []), ("Claw", 6, WeaponDamageType.Slashing, [Trait.Agile])],
            ["crab"] = [("Claw", 10, WeaponDamageType.Bludgeoning, [Trait.Razing]), ("Small Claw", 4, WeaponDamageType.Slashing, [Trait.Parry])],
            ["crocodile"] = [("Jaws", 10, WeaponDamageType.Piercing, []), ("Tail", 6, WeaponDamageType.Bludgeoning, [Trait.Agile])],
            ["deer"] = [("Antler", 10, WeaponDamageType.Piercing, [Trait.Grapple])],
            ["frog"] = [("Jaws", 10, WeaponDamageType.Bludgeoning, []), ("Tongue", 6, WeaponDamageType.Bludgeoning, [Trait.Agile])],
            ["orca"] = [("Jaws", 8, WeaponDamageType.Piercing, [Trait.Forceful])],
            ["scorpion"] = [("Stinger", 6, WeaponDamageType.Piercing, [Trait.Reach]), ("Pincer", 4, WeaponDamageType.Slashing, [Trait.Parry])],
            ["seal"] = [("Jaws", 10, WeaponDamageType.Piercing, [Trait.Grapple])],
            ["shark"] = [("Jaws", 10, WeaponDamageType.Piercing, [Trait.Grapple])],
            ["snake"] = [("Fangs", 10, WeaponDamageType.Piercing, [Trait.Grapple])],
            ["spider"] = [("Fangs", 8, WeaponDamageType.Piercing, [Trait.Grapple])],
            ["tyrannosaurus"] = [("Jaws", 8, WeaponDamageType.Piercing, [Trait.Deadly(Dice.DiceSize.D12)]), ("Tail", 6, WeaponDamageType.Bludgeoning, [Trait.Agile])],
            ["wasp"] = [("Stinger", 4, WeaponDamageType.Piercing, [Trait.Backstabber, Trait.Deadly(Dice.DiceSize.D8)])],
            ["wolf"] = [("Jaws", 10, WeaponDamageType.Piercing, [Trait.Trip])]
        };

        // Witch's Armaments
        private static readonly Dictionary<string, Equipment.Weapon> Armaments = new()
        {
            ["nails"] = Make("Eldritch Nails", Dice.DiceSize.D6, WeaponDamageType.Slashing, Trait.Agile, Trait.Unarmed),
            ["teeth"] = Make("Iron Teeth", Dice.DiceSize.D8, WeaponDamageType.Piercing, Trait.Unarmed),
            ["hair"] = Make("Living Hair", Dice.DiceSize.D4, WeaponDamageType.Bludgeoning, Trait.Agile, Trait.Disarm, Trait.Finesse, Trait.Trip, Trait.Unarmed)
        };

        public static bool IsArmament(Equipment.Weapon weapon) => Armaments.ContainsValue(weapon);

        // Jeden egzemplarz na zwierzę i rozmiar kości, bo walka porównuje broń po referencji
        private static readonly Dictionary<(string Animal, bool Bigger), List<Equipment.Weapon>> AnimalWeapons = Animals
            .SelectMany(a => new[] { false, true }.Select(bigger => (a.Key, bigger, a.Value)))
            .ToDictionary(a => (a.Key, a.bigger), a => a.Value.Select(v => Make(v.Name, System.Enum.Parse<Dice.DiceSize>("D" + (v.Die + (a.bigger ? 2 : 0))), v.Type, [Trait.Unarmed, .. v.Traits])).ToList());

        // Wzór broni z cechą fatal na jeden cios
        public static Equipment.Weapon WithFatal(Equipment.Weapon weapon, Dice.DiceSize die)
        {
            return Make(weapon.Name, weapon.DamageDice, weapon.DamageType, [.. weapon.TraitList, Trait.Fatal(die)]);
        }

        // Kopia broni z inną kością obrażeń, tylko do rzutu na obrażenia
        public static Equipment.Weapon WithDie(Equipment.Weapon weapon, Dice.DiceSize die, IReadOnlyList<WeaponTrait> traits = null)
        {
            return new Equipment.Weapon
            {
                Name = weapon.Name, Category = weapon.Category, Group = weapon.Group, Kind = weapon.Kind, Handedness = weapon.Handedness, DamageDice = die,
                DiceNumber = weapon.DiceNumber, DamageType = weapon.DamageType, TraitList = [.. traits ?? weapon.TraitList], RangeIncrement = weapon.RangeIncrement
            };
        }

        private static Equipment.Weapon Make(string name, Dice.DiceSize die, WeaponDamageType type, params WeaponTrait[] traits)
        {
            return new Equipment.Weapon
            {
                Name = name,
                Category = WeaponCategory.Unarmed,
                Group = WeaponGroup.Brawling,
                Kind = WeaponKind.Melee,
                Handedness = WeaponHandedness.OneHanded,
                DamageDice = die,
                DiceNumber = 1,
                DamageType = type,
                TraitList = [.. traits]
            };
        }

        public static Equipment.Weapon FistOf(Combatant unit) => unit.HasModifier("stonefist") ? StoneFist : unit.Knows("Powerful Fist") ? PowerfulFist : Fist;

        public static bool IsAnimalAttack(Equipment.Weapon weapon) => AnimalWeapons.Values.Any(list => list.Contains(weapon));

        // Broń w ręku na początku, a pięść na końcu. W szale zwierzęcego instynktu i w części postaw broń jest niedostępna.
        public static List<StrikeOption> StrikesFor(PlayerCombatant unit)
        {
            List<StrikeOption> strikes = new();
            Stance stance = unit.Stance;
            if (stance is { Exclusive: true })
                return [Unarmed(unit, stance.Weapon)];

            string animal = unit.IsRaging && unit.Knows("Animal Instinct")
                ? unit.Build.Choices.FirstOrDefault(c => c.Definition.Flag == "animalInstinct")?.Value : null;
            CarriedWeapon weapon = unit.Core.EquippedWeapon;
            if (animal != null && AnimalWeapons.TryGetValue((animal, unit.Level >= 7), out List<Equipment.Weapon> attacks))
                strikes.AddRange(attacks.Select(w => Encounter.Furred(unit, Unarmed(unit, w), 1)));
            else
            {
                Encounter.MatchRings(unit.Core);
                foreach (CarriedWeapon held in new[] { weapon, unit.Core.OffHandWeapon }.Where(w => w != null))
                    strikes.Add(new StrikeOption(held.Name, held.Template, held, null));
            }
            if (animal == null)
                strikes.AddRange(Encounter.CloakStrikes(unit));
            strikes.AddRange(Encounter.GearStrikes(unit));
            // Bestial Mutagen: jego kości nie rosną od runy striking
            foreach (Consumable mutagen in unit.Effects.Where(e => e.Item != null).Select(e => e.Item))
                strikes.AddRange(mutagen.Attacks.Select(w => Unarmed(unit, w) with { FixedDice = true }));
            if (stance?.Weapon != null)
                strikes.Add(Unarmed(unit, stance.Weapon));
            strikes.AddRange(unit.Build.Choices.Where(c => c.Definition.Flag == "witchsArmaments" && c.Value != null && Armaments.ContainsKey(c.Value)).Select(c => Unarmed(unit, Armaments[c.Value])));
            Equipment.Weapon fist = FistOf(unit);
            strikes.Add(Unarmed(unit, fist));
            return strikes;
        }

        private static StrikeOption Unarmed(PlayerCombatant unit, Equipment.Weapon weapon) => new(weapon.Name, weapon, null, null, Wraps: unit.Core.Handwraps);
    }
}
