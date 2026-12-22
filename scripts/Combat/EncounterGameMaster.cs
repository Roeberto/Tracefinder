using System;
using System.Collections.Generic;
using System.Linq;
using Tracefinder.Character;
using Tracefinder.Gameplay;

namespace Tracefinder.Combat
{
    // Wpływ GM-a na trwającą walkę. Nie kosztuje akcji i omija odporności oraz reakcje.
    public partial class Encounter
    {
        // Chwyty i kontrola potrzebują drugiej strony, więc nie da się ich nadać z ręki
        public static readonly IReadOnlyList<Condition> GmConditions = Enum.GetValues<Condition>()
            .Where(c => c is not (Condition.Grabbed or Condition.Restrained or Condition.Controlled)).ToList();

        private static ActionResult GmRefusal(string message) => new(false, message);

        private ActionResult GmDone(string message)
        {
            Write("GM: " + message);
            ReportFallen();
            if (!CheckVictory())
            {
                if (_commanded is { IsOut: true })
                    _commanded = null;
                // Kto padł w swojej turze, już nic nie zrobi
                if (Current.IsOut)
                    EndTurn();
            }
            return new ActionResult(true, message);
        }

        public ActionResult GmHurt(Combatant unit, int amount)
        {
            if (State != EncounterState.InProgress || amount <= 0 || unit.IsOut)
                return GmRefusal("Nie ma komu zadać obrażeń.");
            unit.Health.TakeDamage(amount - unit.AbsorbWithTemporaryHp(amount));
            return GmDone($"{unit.Name} traci {amount} HP.");
        }

        // Podnosi także pokonanych i umarłych
        public ActionResult GmHeal(Combatant unit, int amount)
        {
            if (State != EncounterState.InProgress || amount <= 0)
                return GmRefusal("Leczenie musi być większe od zera.");
            HealthTracker health = unit.Health;
            if (health.IsDead && !health.DiesAtZeroHp)
                health.Restore(1, 0, health.Wounded, health.HeroPoints);
            int healed = HealUnit(unit, amount, false);
            return healed <= 0 ? GmRefusal($"{unit.Name} ma już pełne HP.") : GmDone($"{unit.Name} odzyskuje {healed} HP.");
        }

        // Wartość 0 zdejmuje stan. Nadany stan trwa do końca walki, chyba że sam słabnie, jak Frightened.
        public ActionResult GmSetCondition(Combatant unit, Condition condition, int value)
        {
            if (State != EncounterState.InProgress || !GmConditions.Contains(condition))
                return GmRefusal("Tego stanu nie da się nadać.");
            string name = Conditions.DisplayName(condition);
            if (condition == Condition.Prone)
            {
                if (unit.IsProne == value > 0)
                    return GmRefusal("Bez zmian.");
                unit.IsProne = value > 0;
                return GmDone($"{unit.Name}: {name}{(value > 0 ? "" : " mija")}.");
            }

            int before = unit.ConditionValue(condition);
            int doomed = unit.LingeringValue(Condition.Doomed);
            unit.ClearCondition(condition);
            if (condition == Condition.Doomed)
                unit.Health.DyingLimit += doomed;
            if (value <= 0)
                return before == 0 ? GmRefusal("Bez zmian.") : GmDone($"{unit.Name}: {name} mija.");

            int wanted = Conditions.HasValue(condition) ? value : 1;
            if (Conditions.Lingers(condition))
            {
                Inflict(unit, condition, wanted);
            }
            else
            {
                ActiveEffect effect = new() { Name = "GM: " + name, End = EffectEnd.Never };
                effect.Conditions[condition] = wanted;
                unit.AddEffect(effect);
            }
            if (!unit.Has(condition))
                return GmRefusal($"{unit.Name} jest na to niewrażliwy.");
            if (unit.IsHelpless)
                unit.Held?.BreakHold();
            return GmDone($"{unit.Name}: {name}{(Conditions.HasValue(condition) ? $" {wanted}" : "")}.");
        }

        // Posiłki rzucają na inicjatywę i wchodzą na swoje miejsce w kolejce. Sojusznik GM-a działa jak istota przywołana przez pierwszą osobę.
        public ActionResult GmAdd(Statblock statblock, Side side)
        {
            if (State != EncounterState.InProgress)
                return GmRefusal("Starcie nie trwa.");
            // Drużyna zaczyna po lewej, a wrogowie po prawej, więc posiłki wchodzą od swojej krawędzi
            GridPos edge = new(side == Side.Party ? 1 : Grid.Width - 2, Grid.Height / 2);
            if (Join(statblock, side, edge) is not MonsterCombatant unit)
                return GmRefusal("Na mapie nie ma już miejsca.");
            return GmDone($"Do walki dołącza {unit.Name} (inicjatywa {unit.Initiative}).");
        }

        // Nowa jednostka w trakcie walki, jak najbliżej wskazanego pola. Null, gdy nie ma miejsca.
        private MonsterCombatant Join(Statblock statblock, Side side, GridPos near)
        {
            int number = _order.Count(c => c is MonsterCombatant m && m.Statblock.Name == statblock.Name);
            string name = statblock.Name;
            while (_order.Any(c => c.Name == name))
                name = $"{statblock.Name} {++number}";
            MonsterCombatant unit = new(statblock, near, name, side)
            {
                SummonedBy = side == Side.Party ? _order.OfType<PlayerCombatant>().FirstOrDefault() : null
            };
            Fit(unit);
            if (!CanStand(unit, unit.Position))
            {
                if (NearestFree(near, unit) is not GridPos free)
                    return null;
                unit.Position = free;
            }
            unit.Initiative = InitiativeRoll(unit);
            int place = _order.FindIndex(c => c is not CompanionCombatant && c.Initiative < unit.Initiative);
            if (place < 0)
                place = _order.Count;
            _order.Insert(place, unit);
            if (place <= _turnIndex)
                _turnIndex++;
            CombatantsChanged?.Invoke();
            return unit;
        }

        // Potwór odchodzi: nie ginie i nie daje doświadczenia
        public ActionResult GmRemove(Combatant unit)
        {
            if (State != EncounterState.InProgress || unit is not MonsterCombatant)
                return GmRefusal("Z walki można usunąć tylko potwora.");
            if (_order[_turnIndex] == unit)
            {
                EndTurn();
                if (State != EncounterState.InProgress)
                    return new ActionResult(true, "Starcie skończone.");
            }
            if (_order[_turnIndex] == unit)
                return GmRefusal($"{unit.Name} działa teraz jako jedyny.");
            FreeFromFallen(unit);
            DropSustained(unit);
            Dismiss(unit);
            return GmDone($"{unit.Name} opuszcza walkę.");
        }

        public ActionResult GmMove(Combatant unit, GridPos pos)
        {
            if (State != EncounterState.InProgress || unit.SwallowedBy != null)
                return GmRefusal("Tej jednostki nie da się przesunąć.");
            if (!CanStand(unit, pos))
                return GmRefusal($"{unit.Name} się tam nie zmieści.");
            unit.Position = pos;
            RefreshAreas();
            return GmDone($"{unit.Name} zmienia miejsce.");
        }

        // Wrogowie uciekają albo się poddają: drużyna wygrywa i dostaje pełne doświadczenie
        public ActionResult GmEndFight()
        {
            if (State != EncounterState.InProgress)
                return GmRefusal("Starcie nie trwa.");
            _commanded = null;
            Write("GM: koniec walki.");
            Finish(true);
            return new ActionResult(true, "Koniec walki.");
        }
    }
}
