using System.Linq;
using Tracefinder.Character;
using Tracefinder.Gameplay;
using Tracefinder.Items;

namespace Tracefinder.Combat
{
    // Snares: pułapki stawiane przez postać w walce. Działają na silniku zagrożeń (EncounterHazards), a wrogowie o nich nie wiedzą.
    // Źródło: Foundry pf2e v14-dev. Uproszczenie: pułapka jest w torbie gotowa do ustawienia, a postaci bez szybkiego stawiania nie zdążą jej ustawić w walce.
    public partial class Encounter
    {
        // 0, gdy postawienie zajęłoby minutę
        public static int SnareCost(Combatant unit, Consumable snare) => snare.QuickToSet > 0 ? 1 : !unit.Knows("Snare Crafting") ? 0 : unit.Knows("Lightning Snares") ? 1 : unit.Knows("Snare Genius") || unit.Knows("Snarecrafter Dedication") ? 3 : 0;

        public string SnareRefusal(Consumable snare, GridPos pos)
        {
            if (Current is not PlayerCombatant player || !snare.IsSnare || player.Core.CountOf(snare) <= 0)
                return "Nie ma takiej pułapki.";
            if (player.Form != null)
                return "W formie bojowej to niemożliwe.";
            if (SnareCost(player, snare) == 0)
                return "Bez szybkiego stawiania pułapek zajęłoby to minutę.";
            if (BattleGrid.DistanceFeet(player.Position, pos) > 5 || !HazardFits(snare.Snare, pos))
                return "Pułapkę stawia się na polu obok.";
            return HazardAt(pos) != null ? "Tu już jest pułapka." : UnitAt(pos) != null ? "To pole jest zajęte." : null;
        }

        public ActionResult SetSnare(Consumable snare, GridPos pos)
        {
            if (SnareRefusal(snare, pos) is string refusal)
                return new ActionResult(false, refusal);
            int cost = SnareCost(Current, snare);
            ActionResult refused = CheckHands(cost);
            if (refused != null)
                return refused;
            PlayerCombatant player = (PlayerCombatant)Current;
            player.Actions.UseMainAction(cost);
            ReactiveStrikeOutcome reaction = TriggerReactiveStrikes(player, manipulate: true);
            if (reaction == ReactiveStrikeOutcome.UnitFell)
                return Done($"{player.Name} pada, zanim ustawi pułapkę.");
            player.Core.SpendItem(snare);
            if (reaction == ReactiveStrikeOutcome.ActionInterrupted)
                return Done($"{player.Name} psuje pułapkę; {snare.Name} przepada.");
            Hazard hazard = PlaceHazard(snare.Snare.WithStealth(10 + SkillOf(player, SkillName.Crafting)), pos, true);
            hazard.SetBy = player;
            return Done($"{player.Name} stawia pułapkę: {snare.Name}.");
        }
    }
}
