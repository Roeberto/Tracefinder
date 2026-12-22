using System;
using System.Collections.Generic;
using System.Linq;

namespace Tracefinder.Character
{
    public enum FamiliarAbility
    {
        FamiliarFocus,
        RestorativeFamiliar,
        SpellBattery,
        CantripConnection,
        ExtraVial,
        SpellDelivery
    }

    // Chowaniec: liczą się tylko zdolności działające w walce. Dane: Foundry, packs/pf2e/familiar-abilities i class-features.
    // Uproszczenia: nie stoi na polu walki, trzyma się przy właścicielu, a zdolności na dany dzień dobierają się same w kolejności z listy.
    public static class Familiar
    {
        private static readonly string[] Sources = ["Familiar (Witch)", "Familiar", "Leshy Familiar", "Alchemical Familiar", "Familiar Master Dedication"];
        private const int SpeedFeet = 25;
        private const int BatteryRankGap = 3;

        public static bool Exists(CharacterCore core, ClassStats classStats) => Sources.Any(core.Build(classStats).Has);

        // Dwie zdolności, po featach cztery albo sześć; wiedźma i mag z Improved Familiar Attunement mają kolejne.
        // Zdolność od patrona wiedźmy jest poza tą liczbą.
        public static int AbilityCount(CharacterCore core, ClassStats classStats)
        {
            if (!Exists(core, classStats))
                return 0;
            CharacterBuild build = core.Build(classStats);
            int count = build.Has("Incredible Familiar") ? 6 : build.Has("Enhanced Familiar") ? 4 : 2;
            if (build.Has("Familiar (Witch)") || build.Has("Improved Familiar Attunement"))
                count += 1 + new[] { 6, 12, 18 }.Count(l => core.Level >= l);
            return count;
        }

        public static List<FamiliarAbility> Abilities(CharacterCore core, ClassStats classStats)
        {
            int count = AbilityCount(core, classStats);
            return count == 0 ? [] : Enum.GetValues<FamiliarAbility>().Where(a => IsUseful(a, core, classStats)).Take(count).ToList();
        }

        public static bool Has(CharacterCore core, ClassStats classStats, FamiliarAbility ability) => Abilities(core, classStats).Contains(ability);

        private static bool IsUseful(FamiliarAbility ability, CharacterCore core, ClassStats classStats)
        {
            bool caster = Spellcasting.IsCaster(classStats);
            return ability switch
            {
                FamiliarAbility.FamiliarFocus => Spellcasting.FocusPoints(core, classStats) > 0,
                FamiliarAbility.SpellBattery => caster && BatteryRank(core) > 0,
                FamiliarAbility.CantripConnection or FamiliarAbility.SpellDelivery => caster,
                FamiliarAbility.ExtraVial => Alchemy.Knows(core),
                _ => true
            };
        }

        private static int BatteryRank(CharacterCore core) => Math.Max(SpellSlots.HighestRank(core.Level) - BatteryRankGap, 0);

        // Spell Battery: jeden slot o trzy rangi niższy od najwyższego
        public static int ExtraSlots(CharacterCore core, ClassStats classStats, int rank)
        {
            return rank > 0 && rank == BatteryRank(core) && Has(core, classStats, FamiliarAbility.SpellBattery) ? 1 : 0;
        }

        public static int DeliveryFeet(CharacterCore core, ClassStats classStats) => Has(core, classStats, FamiliarAbility.SpellDelivery) ? SpeedFeet : 0;

        // Restorative Familiar: k8 za każde dwa poziomy
        public static int HealingDice(CharacterCore core) => Math.Max(core.Level / 2, 1);
    }
}
