using System;
using System.Collections.Generic;

using Tracefinder.Gameplay;

namespace Tracefinder.Items
{

    public static class Equipment
    {
        public class Weapon
        {
            public string Name;
            public string Text = "";
            public bool IsCommon = true;
            public WeaponCategory Category;
            public WeaponGroup Group;
            public WeaponKind Kind;
            public Dice.DiceSize DamageDice;
            public WeaponDamageType DamageType;
            public int DiceNumber;
            public WeaponHandedness Handedness;
            public int HandsToCarry => Handedness == WeaponHandedness.TwoHanded ? 2 : 1;
            public int HandsToAttack => Handedness == WeaponHandedness.OneHanded ? 1 : 2;
            public List<WeaponTrait> TraitList = new();
            public int? RangeIncrement; // null = broń wręcz bez cechy Thrown (nie używa mechaniki range increment)
            public int? ReachFeet; // formy bojowe sięgają dalej niż cecha Reach
            public WeaponData Special; // magiczny egzemplarz albo laska, null przy zwykłej broni
            public int ItemLevel;
            public int Bulk; // 0 przy wadze Light
            public bool IsLight; // waga Light albo mniejsza
            public int ActionsToReload; // ile akcji zajmuje przeładowanie
            public List<WeaponDamageType> PossibleDamageTypes()
            {
                List<WeaponDamageType> types = new();
                types.Add(DamageType);

                foreach (WeaponTrait trait in TraitList)
                {
                    if (trait is VersatileTrait versatile)
                    {
                        types.Add(versatile.Damage);
                    }

                    if (trait is ModularTrait modular)
                    {
                        foreach (WeaponDamageType type in modular.DamageTypes)
                        {
                            if (!types.Contains(type))
                                types.Add(type);
                        }
                    }
                }

                return types;
            }
            
            public bool HasTrait<T>() where T:WeaponTrait
            {
                foreach (WeaponTrait trait in TraitList)
                {
                    if (trait is T)
                        return true;
                }
                return false;
            }
            
            public bool CanDeal(WeaponDamageType type)
            {
                return PossibleDamageTypes().Contains(type);
            }
        }
    }

}


