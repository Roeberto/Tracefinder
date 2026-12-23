using System.Collections.Generic;
using System.Linq;
using Tracefinder.Character;
using Tracefinder.Items;

namespace Tracefinder.Combat
{
    // Wybiera jedną akcję na raz, dzięki czemu interfejs może pokazywać kolejne ruchy z przerwą
    public static class EnemyAi
    {
        private const int UnlimitedFeet = int.MaxValue / 2;

        // Wykonuje jedną akcję obecnej jednostki. Zwraca false, gdy nie ma już nic sensownego do zrobienia w tej turze.
        public static bool TakeAction(Encounter encounter)
        {
            Combatant unit = encounter.Current;
            if (unit == null || unit.IsOut)
                return false;
            // Improved Grab i podobne są darmowe, więc działają też po ostatniej akcji
            if (!unit.IsPacified && !unit.ActsOnItsOwn && encounter.FollowUpRefusal() == null)
                return encounter.UseFollowUp().Success;
            if (!unit.Actions.CanDoAnything)
                return false;

            // Uspokojony albo oczarowany nie walczy, a przerażony tylko ucieka
            if (unit.IsPacified)
                return false;
            if (unit.Has(Condition.Fleeing))
                return Flee(encounter, unit);

            // Popielna Nova ma pierwszeństwo przed ruchem i atakiem, ale nie gdy boss leży.
            if (unit is MonsterCombatant monster
                && monster.AreaAbility != null
                && !unit.IsProne
                && monster.RoundsUntilRecharge == 0
                && unit.Actions.CanUseMainAction(monster.AreaAbility.Actions)
                && encounter.AreaAbilityTargets().Count > 0)
                return encounter.UseAreaAbility().Success;

            Combatant foe = unit.Held is { IsOut: false } held && encounter.CanAttack(unit, held) ? held : NearestFoe(encounter, unit);
            if (foe == null)
                return false;

            // Zostały tylko akcje od Haste: ruch albo atak
            if (!unit.Actions.CanUseMainAction(1))
            {
                StrikeOption extra = unit.Actions.CanStrike ? BestStrike(encounter, unit, foe) : null;
                if (extra != null)
                    return encounter.Strike(foe, extra).Success;
                return !unit.IsProne && !unit.CannotMove && MoveToward(encounter, unit, foe);
            }

            // Gdy wszyscy się ukryli, najpierw próbuje kogoś wypatrzyć, raz na turę
            if (foe.IsHiddenFrom(unit) && !unit.Memory.Sought)
                return encounter.UseAction(Encounter.ActionNamed("Seek")).Success;

            // Pochwycona jednostka walczy z tym, kogo sięga, a wyrywa się dopiero wtedy, gdy nie ma celu albo jest skrępowana.
            if (unit.IsHeld && (unit.IsRestrained || BestStrike(encounter, unit, foe) == null))
                return encounter.Escape().Success;

            // Powalona jednostka najpierw wstaje. Przy jednej akcji wstaje zamiast atakować z karą.
            if (unit.IsProne && !unit.IsHeld && !Encounter.IsPinned(unit))
                return encounter.Stand().Success;

            // Unieruchomiony zaklęciem wyrywa się, gdy nie ma kogo uderzyć
            if (!unit.IsHeld && unit.CannotMove && BestStrike(encounter, unit, foe) == null)
                return !unit.EscapeBlocked && unit.Effects.Any(e => e.Escapable) && encounter.Escape().Success;

            if (unit is MonsterCombatant beast && UseMonsterAbility(encounter, beast, foe))
                return true;

            // Wytrącona broń wraca tylko wtedy, gdy nie ma już żadnej innej opcji ataku.
            if (unit.DisarmedWeaponDropped && unit.Strikes.Count == 0)
                return encounter.RecoverWeapon().Success;

            // Elita po pierwszym ataku w turze próbuje Trip zamiast ataku z MAP.
            if (ShouldTrip(encounter, unit, foe))
                return encounter.Trip(foe).Success;

            StrikeOption strike = BestStrike(encounter, unit, foe);
            if (strike != null)
            {
                // Trzeci atak przy karze MAP rzadko trafia, więc łucznik woli wtedy odsunąć się od celu
                bool pointless = unit.Actions.AttacksThisTurn >= 2 && strike.Weapon.Kind == WeaponKind.Ranged;
                if (pointless)
                    return StepAway(encounter, unit, foe);
                return encounter.Strike(foe, strike).Success;
            }

            return MoveToward(encounter, unit, foe);
        }

        // Zdolności z Monster Core, od najgroźniejszych: zionięcie, zaklęcie, seria ataków, zgniatanie
        private static bool UseMonsterAbility(Encounter encounter, MonsterCombatant unit, Combatant foe)
        {
            if (unit.ActsOnItsOwn)
                return false;
            if (encounter.ReadyBurst(out GridPos aim) is MonsterBurst burst)
                return encounter.UseBurst(burst, aim).Success;

            bool canStrike = BestStrike(encounter, unit, foe) != null;
            if (unit.Actions.AttacksThisTurn <= 1 && encounter.SwallowRefusal() == null)
                return encounter.UseSwallow().Success;
            if (unit.Actions.AttacksThisTurn == 0 && encounter.ThrashTargets() >= 2)
                return encounter.UseThrash().Success;
            // Tratowanie zajmuje całą turę, więc opłaca się dopiero przy dwóch ofiarach, a połykacz woli wtedy chwytać
            if (unit.Statblock.Trample != null && encounter.PlanTrample().Victims.Count >= (unit.Statblock.Swallow != null ? 3 : 2))
                return encounter.UseTrample().Success;
            if (encounter.CroakRefusal() == null)
                return encounter.UseCroak().Success;
            // Z wrogiem obok rzuca tylko zaklęcia ze slotów, a sztuczki zostawia na odległość
            if (encounter.ReadySpell(foe, !canStrike, out GridPos point) is MonsterSpell spell)
                return encounter.CastMonsterSpell(spell, point).Success;
            if (!canStrike && !unit.CannotMove && Approach(encounter, unit, foe))
                return true;
            if (unit.RendTarget.Hits >= 2 && encounter.UseRend().Success)
                return true;
            if (unit.Held != null && unit.Statblock.Constrict.Formula != null && !unit.HasConstricted)
                return encounter.UseConstrict().Success;
            if (unit.Statblock.Frenzy.Count > 0 && unit.Actions.AttacksThisTurn == 0 && unit.Actions.CanUseMainAction(2) && encounter.UseFrenzy(foe).Success)
                return true;
            // Zamiast ataku z pełną karą pilnuje, żeby zdobycz nie uciekła
            return unit.Held != null && unit.Actions.AttacksThisTurn >= 1 && encounter.KeepHold().Success;
        }

        // Sposoby na wroga poza zasięgiem, lepsze niż zwykły ruch
        private static bool Approach(Encounter encounter, MonsterCombatant unit, Combatant foe)
        {
            if (encounter.UseLungingBite(foe).Success || encounter.UseCharge(foe).Success)
                return true;
            bool far = BattleGrid.DistanceFeet(unit, foe) > unit.SpeedFeet + 5;
            return far && unit.Actions.FreeMoves == 0 && encounter.UseDash().Success;
        }

        private static bool ShouldTrip(Encounter encounter, Combatant unit, Combatant foe)
        {
            // Dokładnie po pierwszym ataku: druga próba z -10 często powalała samego potwora.
            return unit.UsesManeuvers
                && unit.Actions.AttacksThisTurn == 1
                && !foe.IsProne
                && encounter.ManeuverRefusal(ManeuverType.Trip, foe) == null;
        }

        // Ucieczka: jak najdalej od wrogów, wszystkimi akcjami
        private static bool Flee(Encounter encounter, Combatant unit)
        {
            if (unit.CannotMove)
                return false;
            if (unit.IsProne)
                return unit.Actions.CanUseMainAction(1) && encounter.Stand().Success;
            List<Combatant> foes = encounter.Combatants.Where(c => !c.IsOut && c.Side != unit.Side).ToList();
            if (foes.Count == 0)
                return false;
            int Distance(GridPos pos) => foes.Min(f => Encounter.FeetFrom(unit, pos, f));
            GridPos best = encounter.SafeStrideTargets(out _).Keys.OrderByDescending(Distance).FirstOrDefault(unit.Position);
            return Distance(best) > Distance(unit.Position) && encounter.Stride(best).Success;
        }

        private static bool StepAway(Encounter encounter, Combatant unit, Combatant foe)
        {
            int current = BattleGrid.DistanceFeet(unit, foe);
            GridPos? best = null;
            foreach (GridPos target in encounter.StepTargets().Where(p => !encounter.IsRisky(unit, p)))
            {
                int distance = Encounter.FeetFrom(unit, target, foe);
                if (distance > current)
                {
                    current = distance;
                    best = target;
                }
            }
            return best.HasValue && encounter.Step(best.Value).Success;
        }

        public static void PlayTurn(Encounter encounter)
        {
            Combatant unit = encounter.Current;
            while (encounter.Current == unit && TakeAction(encounter))
            {
            }

            if (encounter.Current == unit)
                encounter.EndTurn();
        }

        private static Combatant NearestFoe(Encounter encounter, Combatant unit)
        {
            if (unit.Memory.Ordered is Combatant ordered && encounter.CanAttack(unit, ordered))
                return ordered;
            return encounter.Combatants
                .Where(c => encounter.CanAttack(unit, c))
                // Śpiących i skamieniałych zostawia na koniec
                .OrderBy(c => c.IsHiddenFrom(unit) ? 1 : 0)
                .ThenBy(c => c.IsHelpless && BattleGrid.DistanceFeet(c, unit) > 5 ? 1 : 0)
                .ThenBy(c => BattleGrid.DistanceFeet(c, unit))
                .FirstOrDefault();
        }

        // Wręcz ma pierwszeństwo. Rzut bronią wręcz jest opcją tylko wtedy, gdy cel jest poza zasięgiem
        // wręcz, potwór ma amunicję i nie ma gotowego ataku dystansowego (łuk ma pierwszeństwo).
        // Uproszczenie: po rzucie broń nie znika z opcji wręcz, bo potwór ma zapasową.
        private static StrikeOption BestStrike(Encounter encounter, Combatant unit, Combatant foe)
        {
            bool hasRanged = HasReadyRangedStrike(encounter, unit, foe);
            StrikeOption best = null;
            double bestBonus = double.MinValue;
            foreach (StrikeOption strike in unit.Strikes)
            {
                (string refusal, bool thrown, _) = encounter.StrikeReach(unit, foe, strike);
                if (refusal != null)
                    continue;
                if (strike.Carried != null && strike.Weapon.Kind == WeaponKind.Ranged && !strike.Carried.CanFire)
                    continue;

                if (thrown)
                {
                    // Gracze nie mają licznika amunicji, więc AI rzuca tylko potworami.
                    if (unit is not MonsterCombatant monster || monster.ThrownAmmoLeft <= 0)
                        continue;
                    if (hasRanged)
                        continue;
                }

                int priority = strike.Weapon.Kind == WeaponKind.Melee ? 100 : 0;
                // Pięść tylko wtedy, gdy nie ma nic lepszego
                if (unit is PlayerCombatant && strike.Weapon == UnarmedAttacks.FistOf((PlayerCombatant)unit))
                    priority -= 50;
                double bonus = unit is MonsterCombatant ? Encounter.ExpectedDamage(unit, foe, strike, thrown) + priority * 100 : unit.AttackBonus(strike, thrown) + priority;
                if (bonus > bestBonus)
                {
                    bestBonus = bonus;
                    best = strike;
                }
            }
            return best;
        }

        // Gotowy atak dystansowy (np. łuk) wygrywa z rzutem bronią wręcz.
        private static bool HasReadyRangedStrike(Encounter encounter, Combatant unit, Combatant foe)
        {
            foreach (StrikeOption strike in unit.Strikes)
            {
                if (strike.Weapon.Kind != WeaponKind.Ranged)
                    continue;
                if (strike.Carried != null && !strike.Carried.CanFire)
                    continue;

                (string refusal, bool thrown, _) = encounter.StrikeReach(unit, foe, strike);
                if (refusal == null && !thrown)
                    return true;
            }
            return false;
        }

        // Liczy drogę od celu, a nie linię prostą, żeby nie utknąć po złej stronie ściany
        private static bool MoveToward(Encounter encounter, Combatant unit, Combatant foe)
        {
            // Duży stwór szuka drogi do miejsc obok wroga, w których się zmieści
            Dictionary<GridPos, int> DistancesToFoe(HashSet<GridPos> avoided) => unit.Width == 1
                ? Movement.Reachable(encounter.Grid, foe.Position, UnlimitedFeet, avoided.Contains, _ => false)
                : Movement.Distances(encounter.Grid, encounter.PlacesNextTo(unit, foe), UnlimitedFeet, unit.Width, avoided.Contains);
            Dictionary<GridPos, int> targets = encounter.SafeStrideTargets(out HashSet<GridPos> hazards);
            Dictionary<GridPos, int> toFoe = DistancesToFoe(hazards);
            // Bez drogi dookoła zagrożenia zostaje tylko przejście przez nie
            if (hazards.Count > 0 && !toFoe.ContainsKey(unit.Position))
            {
                targets = encounter.StrideTargets();
                toFoe = DistancesToFoe([]);
            }
            int current = toFoe.GetValueOrDefault(unit.Position, int.MaxValue);

            GridPos? best = null;
            int bestDistance = current;
            foreach (KeyValuePair<GridPos, int> target in targets)
            {
                if (toFoe.TryGetValue(target.Key, out int distance) && distance < bestDistance)
                {
                    bestDistance = distance;
                    best = target.Key;
                }
            }

            return best.HasValue && encounter.Stride(best.Value).Success;
        }
    }
}
