using System;
using System.Collections.Generic;
using System.Linq;
using Tracefinder.Character;
using Tracefinder.Gameplay;
using Tracefinder.Items;

namespace Tracefinder.Combat
{
    public enum EncounterState
    {
        NotStarted,
        InProgress,
        Finished
    }

    // Lesser daje tylko +1 do AC, a Greater wymaga akcji Take Cover
    public enum CoverLevel
    {
        None,
        Lesser,
        Standard,
        Greater
    }

    // Wynik reakcji wroga: akcja może trwać dalej, zostać przerwana przez krytyk albo jednostka pada.
    public enum ReactiveStrikeOutcome
    {
        ActionContinues,
        ActionInterrupted,
        UnitFell
    }

    public enum ManeuverType
    {
        Trip,
        Shove,
        Disarm,
        Grapple,
        Reposition
    }

    public record ActionResult(bool Success, string Message);

    public partial class Encounter
    {
        private readonly List<Combatant> _order;
        private readonly HashSet<Combatant> _reportedFallen = new();
        private readonly HashSet<Combatant> _reportedEnraged = new();
        private int _turnIndex;
        private const int MaxSkippedRounds = 200;

        public BattleGrid Grid { get; }
        public IReadOnlyList<Combatant> Combatants => _order;
        public EncounterState State { get; private set; } = EncounterState.NotStarted;
        public int Round { get; private set; }
        public Side? Winner { get; private set; }
        public int ExperienceAwarded { get; private set; }
        public List<string> Log { get; } = new();
        public event Action<string> LogAdded;
        // Ciosy, strzały i zaklęcia do pokazania na mapie
        public event Action<CombatDeed> Performed;
        public event Action Finished;
        public int ExperienceMultiplier { get; set; } = 1;

        public Combatant Current => State == EncounterState.InProgress ? _commanded ?? _order[_turnIndex] : null;

        public Encounter(BattleGrid grid, IEnumerable<Combatant> combatants)
        {
            Grid = grid;
            _order = combatants.ToList();
            if (_order.Count == 0)
                throw new ArgumentException("Starcie wymaga co najmniej jednej jednostki.");
            FitCreatures();
            BringCompanions();
        }

        public void Start()
        {
            PrepareInitiative();
            foreach (Combatant combatant in _order.Where(c => c is not CompanionCombatant))
            {
                combatant.Initiative = InitiativeRoll(combatant);
                Write($"{combatant.Name}: inicjatywa {combatant.Initiative}");
            }

            // Przy remisie potwory działają przed graczami
            List<Combatant> sorted = _order
                .OrderByDescending(c => c.Initiative)
                .ThenBy(c => c.Side == Side.Enemies ? 0 : 1)
                .ToList();
            _order.Clear();
            _order.AddRange(sorted);

            State = EncounterState.InProgress;
            Round = 1;
            _turnIndex = 0;
            Write($"Runda {Round}");
            SwaggerIn();
            UseInitiativeFeatures();
            SeatCompanions();
            SpotHazards();
            BeginTurn();
        }

        public void EndTurn()
        {
            if (State != EncounterState.InProgress)
                return;
            Combatant unit = Current;
            ExpireHold(unit);
            FinishUnitTurn(unit);
            unit.Memory.Delayed = false;
            AdvanceTurn();
            BeginTurn();
        }

        private void AdvanceTurn()
        {
            _turnIndex++;
            if (_turnIndex >= _order.Count)
            {
                _turnIndex = 0;
                Round++;
                Write($"Runda {Round}");
                DismissVipers();
                RunHazards();
            }
        }

        // Jednostki bez przytomności tylko robią test wyjścia z Dying i tura przechodzi dalej
        private void BeginTurn()
        {
            // Paraliż i sen mogą zabierać tury przez wiele rund, stąd zapas większy niż liczba jednostek
            for (int skipped = 0; skipped <= _order.Count * MaxSkippedRounds; skipped++)
            {
                if (CheckVictory())
                    return;

                Combatant combatant = _order[_turnIndex];
                // Powrót po Delay: tura już się zaczęła, więc nic się nie odnawia drugi raz
                if (combatant.Memory.Delayed)
                {
                    if (combatant.IsOut)
                    {
                        combatant.Memory.Delayed = false;
                        AdvanceTurn();
                        continue;
                    }
                    combatant.Actions.RestoreReaction();
                    Write($"Tura: {combatant.Name}");
                    return;
                }
                if (combatant is PlayerCombatant caster)
                    caster.UsedHex = false;
                ReturnFromCrossroads(combatant);
                bool acts = StartUnitTurn(combatant);
                if (combatant is CompanionCombatant pet)
                    acts = ActsOnItsOwn(pet) && acts;
                RefreshAreas();
                if (CheckVictory())
                    return;
                combatant.ShieldRaised = combatant.Stance?.Feat is "Buckler Dance" or ParagonGuard && combatant.HasShield || combatant.HasShield && combatant.Knows("Shield Paragon");
                combatant.Memory.SpareReactive = combatant.Knows("Tactical Reflexes");
                combatant.Memory.SpareRiposte = combatant.Knows("Reflexive Riposte");
                combatant.ExtraBlockReady = combatant.HasQuickShieldBlock;
                combatant.OffGuardUntilNextTurn = false;
                combatant.EscapeBlocked = false;
                combatant.HasActed = true;
                // Odliczanie "recharge" zdolności obszarowej na starcie tury potwora.
                if (combatant is MonsterCombatant monster && monster.RoundsUntilRecharge > 0)
                    monster.RoundsUntilRecharge--;
                if (!combatant.IsOut)
                {
                    if (acts || combatant is not CompanionCombatant)
                        Write($"Tura: {combatant.Name}");
                    if (acts)
                        return;
                    ExpireHold(combatant);
                    FinishUnitTurn(combatant);
                    AdvanceTurn();
                    continue;
                }

                if (!combatant.Health.DiesAtZeroHp && !combatant.Health.IsDead && combatant.Health.Dying > 0)
                {
                    Check.Result recovery = combatant.Health.RecoveryCheck();
                    Write($"{combatant.Name} walczy o życie: {recovery.Natural} przeciw DC {recovery.Dc}, Dying {combatant.Health.Dying}");
                    if (combatant.Health.IsDead && !SecondChance(combatant))
                        Write($"{combatant.Name} ginie.");
                }
                AdvanceTurn();
            }
        }

        private bool CheckVictory()
        {
            if (State == EncounterState.Finished)
                return true;

            bool partyStanding = _order.Any(c => c.Side == Side.Party && !c.IsOut && c.SummonedBy == null);
            bool enemiesStanding = _order.Any(c => c.Side == Side.Enemies && !c.IsOut);
            if (partyStanding && enemiesStanding)
                return false;

            Finish(partyStanding);
            return true;
        }

        private void Finish(bool partyStanding)
        {
            State = EncounterState.Finished;
            Winner = partyStanding ? Side.Party : Side.Enemies;
            Write(Winner == Side.Party ? "Drużyna wygrywa starcie." : "Drużyna przegrywa starcie.");
            foreach (Combatant blazing in _order.Where(u => u.Memory.BlazeTurns > 0).ToList())
                BurnOut(blazing);
            if (Winner == Side.Party)
                AwardExperience();
            foreach (PlayerCombatant player in _order.OfType<PlayerCombatant>())
            {
                player.Core.RestoreDyingLimit();
                player.Core.CompanionDown |= CompanionOf(player) is { IsOut: true };
                // Po walce wytrącona broń wraca do ręki, jeśli gracz nie dobył w tym czasie innej.
                if (player.Core.EquippedWeapon == null && player.DisarmedCarriedWeapon != null)
                    player.Core.EquippedWeapon = player.DisarmedCarriedWeapon;
                player.DisarmedWeapon = null;
                player.DisarmedWeaponDropped = false;
                player.DisarmedCarriedWeapon = null;
                ResetGear(player);

                foreach (CarriedWeapon weapon in player.Core.Inventory)
                    weapon.Reload();
            }
            Finished?.Invoke();
        }

        private void AwardExperience()
        {
            int partyLevel = _order.Where(c => c.Side == Side.Party && c.SummonedBy == null).Max(c => c.Level);
            ExperienceAwarded = ExperienceMultiplier * _order.Where(c => c.Side == Side.Enemies && !c.GivesNoExperience).Sum(c => Rewards.ExperienceFor(partyLevel, c.Level)) + ExperienceMultiplier * HazardExperience(partyLevel);
            Write($"Zdobyte doświadczenie: {ExperienceAwarded} XP.");

            foreach (PlayerCombatant player in _order.OfType<PlayerCombatant>())
            {
                if (player.AwardExperience(ExperienceAwarded) > 0)
                    Write($"{player.Name} awansuje na poziom {player.Level}.");
            }
        }

        public Combatant UnitAt(GridPos pos)
        {
            return _order.FirstOrDefault(c => !c.IsOut && c.SwallowedBy == null && c.Covers(pos));
        }

        // Leżący sojusznik obecnej jednostki, którego można jeszcze uratować. Stojąca jednostka na tym polu ma pierwszeństwo.
        public Combatant PatientAt(GridPos pos)
        {
            // Połknięty opatruje na swoim polu siebie, a nie potwora
            if (Current?.SwallowedBy != null && pos == Current.Position)
                return Current;
            return UnitAt(pos) ?? _order.FirstOrDefault(c => c.Covers(pos) && c.SwallowedBy == null && c.IsOut && !c.Health.IsDead && c.Side == Current?.Side);
        }

        // Zasłona liczona po tej samej linii co widzenie: filar daje standardową, przytomna jednostka mniejszą.
        // Standard ma pierwszeństwo. Attacker jest wyłączony, bo stoi na początku linii.
        public CoverLevel CoverBetween(GridPos from, Combatant target, Combatant attacker = null)
        {
            // Duże stworzenia: liczy się najmniej zasłonięta z linii między ich polami
            IEnumerable<GridPos> starts = attacker != null && attacker.Position == from ? attacker.Cells : [from];
            return starts.SelectMany(a => target.Cells.Where(b => Grid.HasLineOfSight(a, b)).Select(b => CoverOnLine(a, b, target, attacker)))
                .DefaultIfEmpty(CoverLevel.None).Min();
        }

        // Ściana przerywa linię efektu, więc takie linie są pomijane: nie ma czego zasłaniać.
        private CoverLevel CoverOnLine(GridPos from, GridPos to, Combatant target, Combatant attacker)
        {

            CoverLevel level = CoverLevel.None;
            foreach (GridPos cell in Grid.CellsBetween(from, to))
            {
                if (Grid[cell] == TerrainType.Pillar)
                    return CoverLevel.Standard;

                Combatant blocker = UnitAt(cell);
                if (blocker == null || blocker == attacker || blocker == target)
                    continue;
                // Stworzenie o dwa rozmiary większe od obu stron zasłania jak filar (Player Core s. 424)
                if (blocker.Width > 1 && blocker.Size >= target.Size + 2 && (attacker == null || blocker.Size >= attacker.Size + 2))
                    return CoverLevel.Standard;
                level = CoverLevel.Lesser;
            }
            return level;
        }

        // Zasłona z linii widzenia poprawiona o akcję Take Cover celu
        private CoverLevel EffectiveCover(GridPos from, Combatant target, Combatant attacker, bool ranged)
        {
            CoverLevel level = CoverBetween(from, target, attacker);
            if (!target.TakingCover)
                return level;
            if (level == CoverLevel.Standard || (target.IsProne && ranged))
                return CoverLevel.Greater;
            return target.CoverFeature ? CoverLevel.Standard : level;
        }

        private static void RegisterAttack(Combatant unit)
        {
            unit.Actions.RegisterAttack();
            unit.TakingCover = false;
        }

        // Premia do AC i do rzutu Reflex przeciw efektom obszarowym
        public static int CoverBonus(CoverLevel level)
        {
            switch (level)
            {
                case CoverLevel.Greater:
                    return 4;
                case CoverLevel.Standard:
                    return 2;
                case CoverLevel.Lesser:
                    return 1;
                default:
                    return 0;
            }
        }

        public Dictionary<GridPos, int> StrideTargets()
        {
            Combatant unit = Current;
            if (unit == null || unit.IsProne || unit.CannotMove)
                return new Dictionary<GridPos, int>();

            return ReachableFor(unit, unit.SpeedFeet);
        }

        private bool IsFoeAt(Combatant unit, GridPos pos) => UnitAt(pos) is Combatant other && other.Side != unit.Side;
        private bool IsOtherAt(Combatant unit, GridPos pos) => _order.Any(c => c != unit && !c.IsOut && c.SwallowedBy == null && c.Covers(pos));

        private Dictionary<GridPos, int> ReachableFor(Combatant unit, int feet)
        {
            return Movement.Reachable(Grid, unit.Position, feet, pos => IsFoeAt(unit, pos), pos => IsOtherAt(unit, pos), TerrainFor(unit), unit.Width);
        }

        private MovePath PathFor(Combatant unit, int feet, GridPos destination)
        {
            return SafePathFor(unit, feet, destination) ?? Movement.CheapestPath(Grid, unit.Position, feet, destination, pos => IsFoeAt(unit, pos), pos => IsOtherAt(unit, pos), TerrainFor(unit), unit.Width);
        }

        // Czy jednostka zmieści się, stojąc lewym górnym rogiem na tym polu
        private bool CanStand(Combatant unit, GridPos position)
        {
            return BattleGrid.Square(position, unit.Width).All(pos => Grid.IsPassable(pos) && !IsOtherAt(unit, pos));
        }

        // Pola, które zajmie obecna jednostka, stając lewym górnym rogiem na wskazanym polu
        private static IEnumerable<GridPos> Footprint(Encounter e, GridPos pos) => e.Current.Width == 1 ? [] : BattleGrid.Square(pos, e.Current.Width);

        // Kliknięte pole nie musi być rogiem: wybiera najtańsze ustawienie, w którym jednostka je zajmie
        public GridPos AnchorFor(Combatant unit, GridPos pos, bool step = false)
        {
            if (unit.Width == 1)
                return pos;
            if (step)
                return StepTargets().Where(t => BattleGrid.Square(t, unit.Width).Contains(pos)).OrderBy(t => BattleGrid.DistanceFeet(t, pos)).Select(t => (GridPos?)t).FirstOrDefault() ?? pos;
            return StrideTargets().Where(t => BattleGrid.Square(t.Key, unit.Width).Contains(pos)).OrderBy(t => t.Value).Select(t => (GridPos?)t.Key).FirstOrDefault() ?? pos;
        }

        // Rozstawia duże stworzenia tam, gdzie się mieszczą. Uproszczenie Squeeze: kto nie dojdzie do wroga, zajmuje przez całą walkę mniej miejsca.
        private void FitCreatures()
        {
            foreach (Combatant unit in _order.Where(c => c.Width > 1).OrderByDescending(c => c.Width).ToList())
                Fit(unit);
        }

        private void Fit(Combatant unit)
        {
            GridPos wanted = unit.Position;
            for (; unit.Width > 1; unit.Width--)
            {
                if (NearestFree(wanted, unit) is not GridPos place)
                    continue;
                if (!ReachesFoes(unit, place))
                    continue;
                unit.Position = place;
                return;
            }
        }

        // Ustawienia obok wroga, na które pozwala teren
        public List<GridPos> PlacesNextTo(Combatant unit, Combatant foe)
        {
            return Grid.AllCells().Where(p => FeetFrom(unit, p, foe) is > 0 and <= BattleGrid.FeetPerSquare && BattleGrid.Square(p, unit.Width).All(Grid.IsPassable)).ToList();
        }

        private bool ReachesFoes(Combatant unit, GridPos place)
        {
            List<Combatant> foes = _order.Where(c => c.Side != unit.Side && !c.IsOut).ToList();
            if (foes.Count == 0)
                return true;
            Dictionary<GridPos, int> reach = Movement.Distances(Grid, [place], int.MaxValue / 2, unit.Width);
            return foes.Any(f => reach.Keys.Any(p => BattleGrid.DistanceFeet(p, unit.Width, f.Position, f.Width) <= BattleGrid.FeetPerSquare));
        }

        // Lot mija trudny teren i wodę, a strefy zaklęć dokładają trudny teren
        private MoveTerrain TerrainFor(Combatant unit)
        {
            bool overWater = unit.HasModifier(WaterWalkKind) || Wields(unit, "swim") || unit.Knows("Water Step") || unit.IsRaging && unit.Knows("Raging Athlete") || unit.HasPanache && unit.Knows("Flamboyant Athlete");
            return unit.Flies || unit.HasModifier("fly") ? new MoveTerrain(_ => false, true)
                : unit.HasModifier(NimbleKind) || unit.Knows("Ultimate Skirmisher") ? new MoveTerrain(_ => false, overWater)
                : unit.Knows("Light Step") ? new MoveTerrain(_ => false, false) : new MoveTerrain(RoughGround(unit), overWater);
        }

        public List<GridPos> StepTargets()
        {
            Combatant unit = Current;
            if (unit == null || unit.IsProne || unit.CannotMove || IsUndermined(unit))
                return new List<GridPos>();
            // Tygrysia postawa: krok na 10 stóp, o ile szybkość to przynajmniej 20
            if (unit.Stance?.Feat == "Tiger Stance" && unit.SpeedFeet >= 20)
                return Movement.Reachable(Grid, unit.Position, 10, pos => IsFoeAt(unit, pos) || TerrainFor(unit).IsDifficult(pos), pos => IsOtherAt(unit, pos), TerrainFor(unit)).Keys.ToList();
            return Movement.StepTargets(Grid, unit.Position, pos => IsOtherAt(unit, pos), TerrainFor(unit), unit.Width);
        }

        private ActionResult CheckCanAct(int cost)
        {
            if (State != EncounterState.InProgress)
                return new ActionResult(false, "Starcie nie trwa.");
            if (Current.IsOut)
                return new ActionResult(false, "Ta jednostka już nie może działać.");
            if (!Current.Actions.CanUseMainAction(cost))
                return new ActionResult(false, "Brakuje akcji w tej turze.");
            return null;
        }

        // Skrępowana jednostka (restrained) nie może używać akcji attack ani manipulate
        private ActionResult CheckHands(int cost)
        {
            ActionResult refused = CheckCanAct(cost);
            if (refused != null)
                return refused;
            return Current.IsRestrained ? new ActionResult(false, "Skrępowana jednostka może tylko próbować się wyrwać.") : null;
        }

        private static readonly ActionResult HeldInPlace = new(false, "Pochwycona jednostka nie może się ruszyć; najpierw się wyrwij.");

        // Ruch i atak mogą skorzystać z akcji od Haste, dostępnych tylko dla nich
        private ActionResult CheckCanMove()
        {
            return Current?.Actions is { MainActions: 0, CanMove: true } && !Current.IsOut && State == EncounterState.InProgress ? null : CheckCanAct(1);
        }

        public ActionResult Stride(GridPos destination)
        {
            ActionResult refused = CheckCanMove();
            if (refused != null)
                return refused;
            if (Current.CannotMove)
                return HeldInPlace;
            if (Current.IsProne)
                return new ActionResult(false, "Powalona jednostka nie może iść; najpierw wstań.");

            Combatant unit = Current;
            MovePath path = PathFor(unit, unit.SpeedFeet, destination);
            if (path == null)
                return new ActionResult(false, "Tego pola nie da się osiągnąć w jednym ruchu.");

            unit.Actions.UseMove();
            unit.Memory.LastAction = "Stride";
            unit.Memory.MovedFeet = path.CostFeet;
            // Mobility: krótki ruch nie wyzwala reakcji
            // Shielded Stride tak samo, ale z podniesioną tarczą
            bool safe = (unit.HasMobility || unit.ShieldRaised && unit.HasShield && unit.Knows("Shielded Stride")) && path.CostFeet * 2 <= unit.SpeedFeet;
            GridPos start = unit.Position;
            string stopped = MoveAlong(unit, path.Squares, safe);
            ActionResult result = Done(stopped ?? $"{unit.Name} idzie {path.CostFeet} stóp.");
            FollowRunner(unit, start);
            DragLatched(unit);
            return result;
        }

        // Przejście kolejnych pól ze strefami i reakcjami. Zwraca opis, gdy ruch skończył się wcześniej, a null, gdy jednostka doszła do celu.
        // trample: wróg na drodze nie zatrzymuje, tylko dostaje kopytami
        private string MoveAlong(Combatant unit, IReadOnlyList<GridPos> squares, bool safe, Action<Combatant> trample = null)
        {
            if (squares.Count > 1 && unit.Stance?.Feat == MultishotStance)
                RemoveWhere(unit, e => e.Stance != null);
            ReactiveStrikeOutcome leaving = safe ? ReactiveStrikeOutcome.ActionContinues : TriggerReactiveStrikes(unit, move: true);
            if (leaving == ReactiveStrikeOutcome.UnitFell)
                return $"{unit.Name} pada, zanim zdąży się ruszyć.";
            if (leaving == ReactiveStrikeOutcome.ActionInterrupted)
                return $"{unit.Name} zostaje na miejscu, ruch przerwany.";

            int reached = 0;
            string stopped = null;
            for (int i = 1; i < squares.Count; i++)
            {
                List<Combatant> foes = Occupants(unit, squares[i]).Where(o => o.Side != unit.Side).ToList();
                // Przez sojusznika można przejść, ale wróg blokuje ruch.
                if (foes.Count > 0 && trample == null)
                {
                    stopped = $"{unit.Name} zatrzymuje się, droga jest zajęta.";
                    break;
                }

                unit.Position = squares[i];
                reached = i;
                foreach (Combatant foe in foes)
                    trample(foe);
                bool trapped = EnterZones(unit);
                // Zagrożenie mogło odepchnąć jednostkę z drogi
                if (unit.Position != squares[i])
                    return unit.IsOut ? $"{unit.Name} pada w trakcie ruchu." : $"{unit.Name} nie idzie dalej.";
                TriggerReadiedStrikes(unit);
                if (unit.IsOut)
                    return $"{unit.Name} pada w trakcie ruchu.";
                if (trapped)
                {
                    stopped = $"{unit.Name} nie idzie dalej.";
                    break;
                }
                // Ostatnie pole tylko się zajmuje, więc opuszczanie go już nie wyzwala reakcji.
                if (i == squares.Count - 1)
                    break;
                ReactiveStrikeOutcome outcome = safe ? ReactiveStrikeOutcome.ActionContinues : TriggerReactiveStrikes(unit, move: true);
                if (outcome == ReactiveStrikeOutcome.UnitFell)
                    return $"{unit.Name} pada w trakcie ruchu.";
                if (outcome == ReactiveStrikeOutcome.ActionInterrupted)
                {
                    stopped = $"{unit.Name} zatrzymuje się, ruch przerwany.";
                    break;
                }
            }

            // Na polu innej jednostki nie można stanąć: cofnij się do ostatniego wolnego.
            while (reached > 0 && Occupants(unit, squares[reached]).Any())
            {
                reached--;
                stopped ??= $"{unit.Name} zatrzymuje się, droga jest zajęta.";
            }
            unit.Position = squares[reached];
            return stopped;
        }

        private IEnumerable<Combatant> Occupants(Combatant unit, GridPos position)
        {
            return _order.Where(c => c != unit && !c.IsOut && c.SwallowedBy == null && c.Overlaps(position, unit.Width));
        }

        public ActionResult Step(GridPos destination)
        {
            // Darmowy krok po finiszerze albo zwodzie nie wymaga akcji, a Haste go nie daje
            ActionResult refused = Current?.Actions is { CanStep: true } && !Current.IsOut && State == EncounterState.InProgress ? null : CheckCanAct(1);
            if (refused != null)
                return refused;
            if (Current.CannotMove)
                return HeldInPlace;
            if (Current.IsProne)
                return new ActionResult(false, "Powalona jednostka nie może zrobić kroku; najpierw wstań.");

            if (!StepTargets().Contains(destination))
                return new ActionResult(false, "Krok musi prowadzić na sąsiednie wolne pole bez trudnego terenu.");

            Combatant unit = Current;
            unit.Position = destination;
            unit.Actions.UseStep();
            unit.Memory.LastAction = "Step";
            EnterZones(unit);
            TriggerReadiedStrikes(unit);
            return Done($"{unit.Name} robi krok.", stealthy: true);
        }

        // Czy i jak ta broń sięga celu. Null w Refusal oznacza, że atak jest możliwy.
        public (string Refusal, bool Thrown, int? RangeIncrement) StrikeReach(Combatant attacker, Combatant target, StrikeOption strike)
        {
            int distance = BattleGrid.DistanceFeet(attacker, target);
            Equipment.Weapon weapon = strike.Weapon;
            bool thrown = false;
            if (Separated(attacker, target))
                return ("Między wami jest ciało potwora.", false, null);
            if (attacker.SwallowedBy != null && !FitsInside(strike))
                return ("W środku jest miejsce tylko na lekką broń albo pięści.", false, null);

            if (weapon.Kind == WeaponKind.Melee)
            {
                // Lunge to osobna akcja we własnej turze, więc nie wydłuża zasięgu reakcji
                int lunge = attacker.HasLunge && attacker == Current ? 5 : 0;
                if (distance <= AttackRules.MeleeReachFeet(weapon) + lunge + ReachBonus(attacker, weapon))
                    return (null, false, null);
                if (!weapon.HasTrait<ThrownTrait>())
                    return ("Cel jest poza zasięgiem broni wręcz.", false, null);
                thrown = true;
            }

            int? increment = AttackRules.RangeIncrementFor(weapon, thrown);
            if (attacker.Knows("Far Shot"))
                increment *= 2;
            if (thrown && attacker.Knows("Strong Arm"))
                increment += 10;
            if (!AttackRules.IsInRange(increment, distance))
                return ("Cel jest poza maksymalnym zasięgiem.", thrown, increment);
            if (strike.Monster?.MaxRangeFeet > 0 && distance > strike.Monster.MaxRangeFeet)
                return ("Cel jest poza maksymalnym zasięgiem.", thrown, increment);
            if (!Grid.HasLineOfSight(attacker, target))
                return ("Brak linii widzenia do celu.", thrown, increment);
            return (null, thrown, increment);
        }

        public ActionResult Reload(CarriedWeapon weapon)
        {
            if (weapon.IsLoaded)
                return new ActionResult(false, "Ta broń jest już gotowa.");

            int cost = weapon.ActionsToReady;
            ActionResult refused = CheckHands(cost);
            if (refused != null)
                return refused;

            Combatant unit = Current;
            unit.Actions.UseMainAction(cost);
            ReactiveStrikeOutcome reaction = TriggerReactiveStrikes(unit, manipulate: true);
            if (reaction == ReactiveStrikeOutcome.UnitFell)
                return Done($"{unit.Name} pada, zanim przygotuje broń.");
            if (reaction == ReactiveStrikeOutcome.ActionInterrupted)
                return Done($"{unit.Name} przerywa przygotowanie {weapon.Name}.");

            weapon.Reload();
            return Done($"{unit.Name} przygotowuje {weapon.Name}.");
        }

        public ActionResult SwitchModular(CarriedWeapon weapon, WeaponDamageType type)
        {
            ActionResult refused = CheckHands(1);
            if (refused != null)
                return refused;

            if (!CanSwitchModular(weapon, type))
                return new ActionResult(false, $"{weapon.Name} nie ma trybu {DamageTypeName(type)}.");

            Combatant unit = Current;
            unit.Actions.UseMainAction(1);
            ReactiveStrikeOutcome reaction = TriggerReactiveStrikes(unit, manipulate: true);
            if (reaction == ReactiveStrikeOutcome.UnitFell)
                return Done($"{unit.Name} pada, zanim przełączy {weapon.Name}.");
            if (reaction == ReactiveStrikeOutcome.ActionInterrupted)
                return Done($"{unit.Name} przerywa przełączanie {weapon.Name}.");

            weapon.SwitchModular(type);
            return Done($"{unit.Name} przełącza {weapon.Name} na {DamageTypeName(type)}.");
        }

        private static bool CanSwitchModular(CarriedWeapon weapon, WeaponDamageType type)
        {
            return weapon.Template.TraitList.Any(trait => trait is ModularTrait modular && modular.DamageTypes.Contains(type));
        }

        public ActionResult RaiseShield()
        {
            ActionResult refused = CheckCanAct(1);
            if (refused != null)
                return refused;

            Combatant unit = Current;
            if (!unit.HasShield)
                return new ActionResult(false, "Ta postać nie ma tarczy.");
            if (unit.ShieldRaised)
                return new ActionResult(false, "Tarcza jest już podniesiona.");

            unit.Actions.UseMainAction(1);
            unit.ShieldRaised = true;
            return Done($"{unit.Name} podnosi tarczę (+{unit.ShieldAcBonus} do AC).");
        }

        public ActionResult EquipWeapon(CarriedWeapon weapon)
        {
            ActionResult refused = CheckHands(1);
            if (refused != null)
                return refused;

            if (Current is not PlayerCombatant player || !player.Core.Inventory.Contains(weapon))
                return new ActionResult(false, "Tej broni nie ma w ekwipunku.");
            // Ponowne dobicie tej samej broni jest dozwolone, gdy usuwa karę po Disarm (zmiana chwytu).
            if (player.Core.EquippedWeapon == weapon && player.DisarmedWeapon != weapon.Template)
                return new ActionResult(false, "Ta broń jest już w ręku.");

            player.Actions.UseMainAction(1);
            ReactiveStrikeOutcome reaction = TriggerReactiveStrikes(player, manipulate: true);
            if (reaction == ReactiveStrikeOutcome.UnitFell)
                return Done($"{player.Name} pada, zanim dobędzie broń.");
            if (reaction == ReactiveStrikeOutcome.ActionInterrupted)
                return Done($"{player.Name} przerywa dobywanie {weapon.Name}.");

            player.Core.Wield(weapon);
            // Dobycie dowolnej broni kończy stan wytrącenia; inaczej późniejsze RecoverWeapon
            // mogłoby podmienić nową broń na starą.
            player.DisarmedWeapon = null;
            player.DisarmedWeaponDropped = false;
            player.DisarmedCarriedWeapon = null;
            // Uproszczenie: darmowy cios po dobyciu nie musi paść od razu, tylko w tej turze
            bool quick = player.Knows("Quick Draw") || player.Knows("Brandishing Draw");
            if (quick)
                player.Actions.GrantFreeStrike();
            return Done($"{player.Name} dobywa {weapon.Name}{(quick ? " i od razu może uderzyć" : "")}.");
        }

        // Stand ma cechę move, więc Reactive Strike jej nie przerywa; prone blokuje tylko ruch.
        public ActionResult Stand()
        {
            ActionResult refused = CheckCanAct(1);
            if (refused != null)
                return refused;

            Combatant unit = Current;
            if (!unit.IsProne)
                return new ActionResult(false, "Ta jednostka już stoi.");
            if (IsPinned(unit))
                return new ActionResult(false, "Wróg nie daje wstać do następnej tury.");
            if (unit.CannotMove)
                return HeldInPlace;

            unit.Actions.UseMainAction(1);
            ReactiveStrikeOutcome reaction = TriggerReactiveStrikes(unit, move: true);
            if (reaction == ReactiveStrikeOutcome.UnitFell)
                return Done($"{unit.Name} pada, zanim wstanie.");
            if (reaction == ReactiveStrikeOutcome.ActionInterrupted)
                return Done($"{unit.Name} zostaje na ziemi, wstawanie przerwane.");

            if (PinDown(unit))
                return Done($"{unit.Name} zostaje na ziemi.");
            unit.IsProne = false;
            return Done($"{unit.Name} wstaje.");
        }

        // Podniesienie wytrąconej broni to akcja manipulate, więc krytyk ją przerywa.
        public ActionResult RecoverWeapon()
        {
            ActionResult refused = CheckHands(1);
            if (refused != null)
                return refused;

            Combatant unit = Current;
            if (unit.DisarmedWeapon == null)
                return new ActionResult(false, "Nie ma wytrąconej broni do podniesienia.");

            unit.Actions.UseMainAction(1);
            ReactiveStrikeOutcome reaction = TriggerReactiveStrikes(unit, manipulate: true);
            if (reaction == ReactiveStrikeOutcome.UnitFell)
                return Done($"{unit.Name} pada, zanim podniesie broń.");
            if (reaction == ReactiveStrikeOutcome.ActionInterrupted)
                return Done($"{unit.Name} przerywa podnoszenie broni.");

            if (unit is PlayerCombatant player && unit.DisarmedCarriedWeapon != null)
                player.Core.EquippedWeapon = unit.DisarmedCarriedWeapon;

            unit.DisarmedWeapon = null;
            unit.DisarmedWeaponDropped = false;
            unit.DisarmedCarriedWeapon = null;
            return Done($"{unit.Name} odzyskuje broń.");
        }

        // Pchanie po prostej od źródła; zatrzymuje się przed nieprzejezdnym polem albo jednostką.
        // Uproszczenie: kierunek to strona, po której cel wystaje poza pola źródła.
        public int PushAway(Combatant source, Combatant target, int feet)
        {
            int steps = feet / BattleGrid.FeetPerSquare;
            int dx = SideOf(source.Position.X, source.Width, target.Position.X, target.Width);
            int dy = SideOf(source.Position.Y, source.Width, target.Position.Y, target.Width);
            if ((dx == 0 && dy == 0) || steps <= 0)
                return 0;

            steps = Brake(source, target, steps);
            int moved = 0;
            for (int i = 0; i < steps; i++)
            {
                GridPos next = new(target.Position.X + dx, target.Position.Y + dy);
                if (!CanStand(target, next))
                {
                    HitWall(source, target, next);
                    Collide(source, target, next, steps - i);
                    break;
                }
                target.Position = next;
                moved += BattleGrid.FeetPerSquare;
                if (EnterHazards(target) || target.IsOut)
                    break;
            }
            return moved;
        }

        private static int SideOf(int source, int sourceWidth, int target, int targetWidth)
        {
            return target >= source + sourceWidth ? 1 : target + targetWidth <= source ? -1 : 0;
        }

        // Cele zdolności obszarowej: przeciwnicy w promieniu z linią widzenia. Boss i jego sojusznicy są pomijani.
        public List<Combatant> AreaAbilityTargets()
        {
            List<Combatant> targets = new();
            if (Current is not MonsterCombatant boss || boss.AreaAbility == null)
                return targets;

            foreach (Combatant unit in _order)
            {
                if (unit == boss || unit.Side == boss.Side || unit.IsOut || Separated(boss, unit))
                    continue;
                if (BattleGrid.DistanceFeet(boss, unit) > boss.AreaAbility.RadiusFeet)
                    continue;
                if (!Grid.HasLineOfSight(boss, unit))
                    continue;
                targets.Add(unit);
            }
            return targets;
        }

        // Popielna Nova: własny balans kampanii, nie dane PF2e. Po użyciu licznik "recharge" rusza od 1d4.
        public ActionResult UseAreaAbility()
        {
            if (State != EncounterState.InProgress)
                return new ActionResult(false, "Starcie nie trwa.");
            if (Current is not MonsterCombatant boss || boss.AreaAbility == null)
                return new ActionResult(false, "Ta jednostka nie ma zdolności obszarowej.");

            Statblock.AreaAbility ability = boss.AreaAbility;
            ActionResult refused = CheckCanAct(ability.Actions);
            if (refused != null)
                return refused;
            if (boss.RoundsUntilRecharge > 0)
                return new ActionResult(false, $"{ability.Name} nie jest gotowa (jeszcze {boss.RoundsUntilRecharge} rund).");

            List<Combatant> targets = AreaAbilityTargets();
            if (targets.Count == 0)
                return new ActionResult(false, "Brak celu w zasięgu zdolności.");

            boss.Actions.UseMainAction(ability.Actions);
            int amount = Dice.Roll(ability.Die, ability.DiceCount) + ability.Flat;
            List<string> parts = new();
            foreach (Combatant unit in targets)
            {
                int coverBonus = AreaCoverBonus(boss.Position, unit, ability.Save, boss);
                parts.Add(ApplySave(boss, unit, ability.Save, ability.Dc, amount, coverBonus));
            }

            boss.RoundsUntilRecharge = Dice.Roll(Dice.DiceSize.D4, 1);
            ActionResult result = Done(
                $"{boss.Name} używa {ability.Name} (DC {ability.Dc}): {string.Join("; ", parts)}. " +
                $"Ponowne użycie za {boss.RoundsUntilRecharge} rund.");
            ReportFallen();
            CheckVictory();
            return result;
        }

        private sealed record ManeuverSetup(
            int BaseBonus, int Potency, bool Agile, int Reach, string Refusal);

        // Gracz używa Atletyki, a potwór (uproszczenie) najwyższego bonusu ataku wręcz ze statblocku.
        private static ManeuverSetup PrepareManeuver(Combatant attacker, ManeuverType type, bool alreadyHeld = false)
        {
            if (attacker is PlayerCombatant player)
            {
                CarriedWeapon equipped = player.Core.EquippedWeapon;
                if (equipped != null && HasManeuverTrait(type, equipped.Template))
                {
                    return new ManeuverSetup(
                        player.Core.ComputeSkillBonus(SkillName.Athletics, player.ClassStats, attackTrait: true),
                        equipped.EffectivePotency,
                        equipped.Template.HasTrait<AgileTrait>(),
                        AttackRules.MeleeReachFeet(equipped.Template),
                        null);
                }

                // Ponowny Grapple na trzymanym celu nie wymaga wolnej ręki
                if (!alreadyHeld && !HasFreeHand(player))
                    return new ManeuverSetup(0, 0, false, 0, "Do manewru potrzebna jest wolna ręka.");

                return new ManeuverSetup(
                    player.Core.ComputeSkillBonus(SkillName.Athletics, player.ClassStats, attackTrait: true),
                    0,
                    false,
                    AttackRules.DefaultMeleeReachFeet,
                    null);
            }

            // Manewr jest atakiem tą bronią, więc idzie tą samą drogą co AttackBonus potwora:
            // dostaje premię Furii i karę po Disarm, ale nie MAP (tę dokłada ManeuverBonus).
            StrikeOption best = attacker.Strikes
                .Where(s => s.Weapon.Kind == WeaponKind.Melee)
                .OrderByDescending(s => attacker.AttackBonus(s, false))
                .FirstOrDefault();
            if (attacker is MonsterCombatant { Statblock.Athletics: not null } skilled)
                return new ManeuverSetup(skilled.AthleticsBonus, 0, false, best == null ? AttackRules.DefaultMeleeReachFeet : AttackRules.MeleeReachFeet(best.Weapon), null);
            if (best == null)
                return new ManeuverSetup(0, 0, false, 0, "Ta jednostka nie ma ataku wręcz.");

            return new ManeuverSetup(
                attacker.AttackBonus(best, false),
                0,
                best.Weapon.HasTrait<AgileTrait>(),
                AttackRules.MeleeReachFeet(best.Weapon),
                null);
        }

        private static bool HasManeuverTrait(ManeuverType type, Equipment.Weapon weapon)
        {
            switch (type)
            {
                case ManeuverType.Trip:
                    return weapon.HasTrait<TripTrait>();
                case ManeuverType.Shove:
                    return weapon.HasTrait<ShoveTrait>();
                case ManeuverType.Grapple:
                    return weapon.HasTrait<GrappleTrait>();
                case ManeuverType.Reposition:
                    return false;
                default:
                    return weapon.HasTrait<DisarmTrait>();
            }
        }

        // Tarcza i broń albo broń dwuręczna zajmują obie ręce.
        private static bool HasFreeHand(PlayerCombatant player) => player.Core.HasFreeHand;

        private static int ManeuverBonus(ManeuverType type, Combatant attacker, Combatant target, ManeuverSetup setup)
        {
            int bonus = setup.BaseBonus + setup.Potency + (attacker is PlayerCombatant ? attacker.Bonus("skill", "skill.athletics") : 0);
            bonus += ManeuverPenalty(attacker, target, setup.Agile);
            if (attacker.IsProne)
                bonus -= 2;
            if (BravadoActions(attacker).Contains(type.ToString()))
                bonus += StylishBonus(attacker);
            bonus += TrainedManeuver(attacker, type);
            // Sly Disarm: zręczne palce zamiast siły
            if (type == ManeuverType.Disarm && attacker is PlayerCombatant sly && sly.Knows("Sly Disarm"))
                bonus += Math.Max(sly.SkillBonus(SkillName.Thievery) - sly.SkillBonus(SkillName.Athletics), 0);
            // Kolejny Disarm na tym samym celu jest łatwiejszy.
            if (type == ManeuverType.Disarm && target.DisarmedWeapon != null)
                bonus += 2;
            return bonus;
        }

        // Broń celu, którą obejmie Disarm. Potwór: pierwszy atak wręcz spoza grupy Brawling.
        private static (string Refusal, Equipment.Weapon Weapon, CarriedWeapon Carried) DisarmTargetWeapon(Combatant target)
        {
            if (target is PlayerCombatant player)
            {
                CarriedWeapon equipped = player.Core.EquippedWeapon;
                if (equipped == null)
                    return ("Cel nie ma broni do wytrącenia.", null, null);
                if (equipped.Template.Group == WeaponGroup.Brawling)
                    return ("Nie da się wytrącić broni naturalnej.", null, null);
                return (null, equipped.Template, equipped);
            }

            MonsterCombatant monster = (MonsterCombatant)target;
            StrikeOption strike = monster.Strikes.FirstOrDefault(s =>
                s.Weapon.Kind == WeaponKind.Melee && s.Weapon.Group != WeaponGroup.Brawling);
            if (strike == null)
                return ("Nie da się wytrącić tej broni.", null, null);
            return (null, strike.Weapon, null);
        }

        // Null oznacza, że manewr jest możliwy. Interfejs użyje tego w Task 7.
        public string ManeuverRefusal(ManeuverType type, Combatant target)
        {
            ActionResult refused = CheckHands(1);
            if (refused != null)
                return refused.Message;
            return FreeManeuverRefusal(type, target);
        }

        private static bool WieldsTwoHanded(Combatant unit)
        {
            return unit is PlayerCombatant player && player.Core.EquippedWeapon?.Template.HandsToAttack == 2;
        }

        // Te same warunki bez kosztu akcji, dla manewrów wchodzących w skład innych akcji
        private string FreeManeuverRefusal(ManeuverType type, Combatant target, bool ignoreHands = false)
        {
            Combatant attacker = Current;
            if (attacker.Memory.UsedFinisher)
                return AfterFinisher;
            if (target == null)
                return "Brak celu.";
            if (Separated(attacker, target))
                return "Między wami jest ciało potwora.";
            if (target == attacker || target.Side == attacker.EffectiveSide)
                return "Można manewrować tylko przeciwko przeciwnikom.";
            if (target.IsOut)
                return "Ten cel już nie walczy.";
            // Player Core: cel najwyżej o jeden rozmiar większy, z Titan Wrestler o dwa
            if (type != ManeuverType.Reposition && target.Size > attacker.Size + (attacker.Knows("Titan Wrestler") || type == ManeuverType.Disarm && attacker.Stance?.Feat == "Disarming Stance" ? 2 : 1))
                return "Cel jest za duży na ten manewr.";
            // Po wytrąceniu broni nie śledzimy zbioru: kolejny Disarm na tym celu jest odmawiany.
            if (type == ManeuverType.Disarm && target.DisarmedWeaponDropped)
                return "Cel już nie trzyma tej broni.";

            ManeuverSetup setup = PrepareManeuver(attacker, type, target.HeldBy == attacker || ignoreHands);
            if (setup.Refusal != null)
                return setup.Refusal;
            if (BattleGrid.DistanceFeet(attacker, target) > setup.Reach)
                return "Cel jest poza zasięgiem broni wręcz.";

            if (type == ManeuverType.Disarm)
            {
                (string weaponRefusal, _, _) = DisarmTargetWeapon(target);
                if (weaponRefusal != null)
                    return weaponRefusal;
            }
            return null;
        }

        public ActionResult Trip(Combatant target) => Trip(target, false);

        // free: manewr jest częścią innej akcji, więc sam nic nie kosztuje
        private ActionResult Trip(Combatant target, bool free)
        {
            string refusal = free ? FreeManeuverRefusal(ManeuverType.Trip, target, WieldsTwoHanded(Current)) : ManeuverRefusal(ManeuverType.Trip, target);
            if (refusal != null)
                return new ActionResult(false, refusal);

            Combatant attacker = Current;
            ManeuverSetup setup = PrepareManeuver(attacker, ManeuverType.Trip, free && WieldsTwoHanded(attacker));
            int bonus = ManeuverBonus(ManeuverType.Trip, attacker, target, setup);
            if (!free)
                attacker.Actions.UseMainAction(1);
            RegisterAttack(attacker);
            attacker.Memory.LastAction = "Maneuver";

            attacker.Memory.Shoved = null;
            bool harder = attacker.Knows("The Harder They Fall") && (target.IsOffGuard || IsFlanked(attacker, target));
            Check.Result roll = BravadoRoll(attacker, "Trip", bonus, ManeuverDc(target, SaveType.Reflex), target);
            string extras = Bravado(attacker, "Trip", roll.Degree) + Bully(attacker, target, roll.Degree);
            if (roll.Degree >= DegreeOfSuccess.Success && attacker is PlayerCombatant biter && biter.Core.AbilityModifier(AbilityScore.Strength) > 0 && Trigger(attacker, "wolf") != null)
                extras += $" Wolf Fang: {DealDamage(attacker, target, biter.Core.AbilityModifier(AbilityScore.Strength), "bludgeoning")} obrażeń.";
            if (roll.Degree == DegreeOfSuccess.CriticalSuccess || harder && roll.Degree == DegreeOfSuccess.Success)
            {
                target.IsProne = true;
                bool precise = harder && roll.Degree == DegreeOfSuccess.CriticalSuccess && !target.HasImmunity("precision");
                int damage = Dice.Roll(Dice.DiceSize.D6, 1 + (precise ? attacker.SneakAttackDice : 0));
                damage = DealDamage(attacker, target, damage, "bludgeoning");
                extras += $" Obrażenia: {damage} (obuchowe).";
            }
            else if (roll.Degree == DegreeOfSuccess.Success)
            {
                target.IsProne = true;
            }
            else if (roll.Degree == DegreeOfSuccess.CriticalFailure)
            {
                attacker.IsProne = true;
                extras += $" {attacker.Name} pada.";
            }

            ActionResult result = Done(ManeuverSummary(attacker, "przewraca", target, roll, bonus, extras));
            AfterAttack();
            return result;
        }

        // Grapple przeciw Fortitude: sukces chwyta, krytyczny krępuje, porażka puszcza trzymany cel.
        // Uproszczenia: po krytycznej porażce cel zawsze przewraca atakującego (zasady dają mu wybór), a rozmiarów nie ma.
        public ActionResult Grapple(Combatant target) => Grapple(target, false);

        private ActionResult Grapple(Combatant target, bool free)
        {
            string refusal = free ? FreeManeuverRefusal(ManeuverType.Grapple, target, true) : ManeuverRefusal(ManeuverType.Grapple, target);
            if (refusal != null)
                return new ActionResult(false, refusal);

            Combatant attacker = Current;
            ManeuverSetup setup = PrepareManeuver(attacker, ManeuverType.Grapple, free || target.HeldBy == attacker);
            int bonus = ManeuverBonus(ManeuverType.Grapple, attacker, target, setup);
            if (!free)
                attacker.Actions.UseMainAction(1);
            RegisterAttack(attacker);
            attacker.Memory.LastAction = "Maneuver";

            Check.Result roll = BravadoRoll(attacker, "Grapple", bonus, 10 + target.SaveBonus(SaveType.Fortitude), target);
            string extras = Bravado(attacker, "Grapple", roll.Degree) + Bully(attacker, target, roll.Degree);
            if (roll.Degree >= DegreeOfSuccess.Success)
            {
                bool restrained = roll.Degree == DegreeOfSuccess.CriticalSuccess;
                attacker.Hold(target, restrained);
                extras += restrained ? $" {target.Name}: skrępowanie." : $" {target.Name}: pochwycenie.";
                if (attacker is PlayerCombatant strong && strong.Knows("Crushing Grab"))
                    extras += $" Crushing Grab: {DealDamage(attacker, target, strong.Core.AbilityModifier(AbilityScore.Strength), "bludgeoning")} obrażeń.";
            }
            else
            {
                if (target.HeldBy == attacker)
                {
                    target.BreakHold();
                    extras += " Chwyt puszcza.";
                }
                if (roll.Degree == DegreeOfSuccess.CriticalFailure)
                {
                    attacker.IsProne = true;
                    extras += $" {attacker.Name} pada.";
                }
            }
            return Done(ManeuverSummary(attacker, "chwyta", target, roll, bonus, extras));
        }

        private const int GrabbedManipulateDc = 5;

        // Chwyt trwa do końca następnej tury trzymającego
        private void ExpireHold(Combatant holder)
        {
            Combatant target = holder.Held;
            if (target == null || --target.HoldTurnsLeft > 0)
                return;
            target.BreakHold();
            Write($"{holder.Name} puszcza {target.Name}.");
        }

        // Atletyka trzymającego jako DC. Potwór (uproszczenie) liczy najwyższy bonus ataku wręcz, jak przy manewrach.
        private static int GrappleDc(Combatant holder)
        {
            if (holder is PlayerCombatant player)
                return 10 + player.Core.ComputeSkillBonus(SkillName.Athletics, player.ClassStats);
            return 10 + PrepareManeuver(holder, ManeuverType.Grapple).BaseBonus;
        }

        private static int EscapeBonus(Combatant unit)
        {
            return unit is PlayerCombatant player
                ? player.Core.ComputeEscapeBonus(player.ClassStats) + player.Bonus("escape")
                : unit.Strikes.Select(s => unit.AttackBonus(s, false)).DefaultIfEmpty(unit.SaveBonus(SaveType.Reflex)).Max();
        }

        // Postawa góry utrudnia przewrócenie i odepchnięcie
        private static int ManeuverDc(Combatant target, SaveType save)
        {
            return 10 + target.SaveBonus(save) + (target.Stance?.Feat == "Mountain Stance" ? 2 : 0);
        }

        public ActionResult Escape() => Escape(false);

        private ActionResult Escape(bool free)
        {
            ActionResult refused = CheckCanAct(free ? 0 : 1);
            if (refused != null)
                return refused;

            Combatant unit = Current;
            ActiveEffect snare = unit.Effects.FirstOrDefault(e => e.Escapable);
            if (!unit.IsHeld && snare == null)
                return new ActionResult(false, "Nikt nie trzyma tej jednostki.");
            if (unit.EscapeBlocked)
                return new ActionResult(false, "Kolejna próba dopiero w następnej turze.");

            int bonus = _charm?.ByAcrobatics == true && unit is PlayerCombatant slippery ? slippery.SkillBonus(SkillName.Acrobatics) + CharmBonus(unit) : EscapeBonus(unit);
            bonus += AttackRules.MultipleAttackPenalty(unit.Actions.AttacksThisTurn, false);
            if (unit.IsProne)
                bonus -= 2;
            Combatant holder = unit.Holder;
            bool swallowed = unit.HeldBy == null && unit.SwallowedBy != null;
            if (!free)
                unit.Actions.UseMainAction(1);
            RegisterAttack(unit);

            // Unieruchomienie z zaklęcia: test przeciw DC zaklęcia
            if (!unit.IsHeld)
            {
                Check.Result escape = Charmed(unit, Check.Roll(bonus, snare.Dc));
                if (escape.Degree >= DegreeOfSuccess.Success)
                    unit.RemoveEffect(snare);
                else if (escape.Degree == DegreeOfSuccess.CriticalFailure)
                    unit.EscapeBlocked = true;
                return Done($"{unit.Name} wyrywa się z {snare.Name}: {escape.Total} przeciw DC {escape.Dc}, {DegreeName(escape.Degree)}.");
            }

            Check.Result roll = Charmed(unit, Check.Roll(bonus, GrappleDc(holder)));
            string extras = "";
            if (roll.Degree >= DegreeOfSuccess.Success && swallowed)
                Disgorge(unit);
            else if (roll.Degree >= DegreeOfSuccess.Success)
                unit.BreakHold();
            else if (roll.Degree == DegreeOfSuccess.CriticalFailure)
            {
                unit.EscapeBlocked = true;
                extras = " Kolejna próba dopiero w następnej turze.";
            }
            return Done(ManeuverSummary(unit, swallowed ? "wydostaje się ze środka:" : "wyrywa się z chwytu:", holder, roll, bonus, extras));
        }

        // Null oznacza, że Take Cover jest teraz możliwe
        public string TakeCoverRefusal()
        {
            ActionResult refused = CheckCanAct(1);
            if (refused != null)
                return refused.Message;
            if (Current.TakingCover)
                return "Ta jednostka już się kryje.";
            return Current.IsProne || HasCoverFeature(Current) ? null : "Nie ma tu za czym się schować.";
        }

        // Ściana albo filar obok, albo standardowa zasłona przed którymś z przeciwników
        private bool HasCoverFeature(Combatant unit)
        {
            for (int dx = -1; dx <= unit.Width; dx++)
            {
                for (int dy = -1; dy <= unit.Width; dy++)
                {
                    GridPos pos = new(unit.Position.X + dx, unit.Position.Y + dy);
                    if (Grid.InBounds(pos) && Grid[pos] is TerrainType.Wall or TerrainType.Pillar)
                        return true;
                }
            }
            return _order.Any(c => c.Side != unit.Side && !c.IsOut && CoverBetween(c.Position, unit, c) == CoverLevel.Standard);
        }

        public ActionResult TakeCover()
        {
            string refusal = TakeCoverRefusal();
            if (refusal != null)
                return new ActionResult(false, refusal);

            Combatant unit = Current;
            unit.Actions.UseMainAction(1);
            unit.CoverFeature = HasCoverFeature(unit);
            unit.TakingCover = true;
            return Done($"{unit.Name} kryje się za osłoną.");
        }

        public ActionResult Shove(Combatant target) => Shove(target, false);

        // free: manewr jest częścią innej akcji, więc sam nic nie kosztuje
        private ActionResult Shove(Combatant target, bool free)
        {
            string refusal = free ? FreeManeuverRefusal(ManeuverType.Shove, target, WieldsTwoHanded(Current)) : ManeuverRefusal(ManeuverType.Shove, target);
            if (refusal != null)
                return new ActionResult(false, refusal);

            Combatant attacker = Current;
            ManeuverSetup setup = PrepareManeuver(attacker, ManeuverType.Shove, free && WieldsTwoHanded(attacker));
            int bonus = ManeuverBonus(ManeuverType.Shove, attacker, target, setup) + CharmBonus(attacker);
            int distance = (_charm?.ShoveFeet > 0 ? _charm.ShoveFeet : 5) + (attacker.Knows("Improved Knockback") ? 5 : 0);
            if (!free)
                attacker.Actions.UseMainAction(1);
            RegisterAttack(attacker);
            attacker.Memory.LastAction = "Maneuver";

            Check.Result roll = BravadoRoll(attacker, "Shove", bonus, ManeuverDc(target, SaveType.Fortitude), target);
            string extras = Bravado(attacker, "Shove", roll.Degree) + Bully(attacker, target, roll.Degree);
            attacker.Memory.Shoved = roll.Degree >= DegreeOfSuccess.Success ? target : null;
            if (roll.Degree == DegreeOfSuccess.CriticalSuccess)
                extras += $" Odepchnięcie: {PushAway(attacker, target, distance * 2)} stóp.";
            else if (roll.Degree == DegreeOfSuccess.Success)
                extras += $" Odepchnięcie: {PushAway(attacker, target, distance)} stóp.";
            else if (roll.Degree == DegreeOfSuccess.CriticalFailure)
            {
                attacker.IsProne = true;
                extras += $" {attacker.Name} pada.";
            }

            return Done(ManeuverSummary(attacker, "odpycha", target, roll, bonus, extras));
        }

        public ActionResult Disarm(Combatant target) => Disarm(target, false);

        private ActionResult Disarm(Combatant target, bool free)
        {
            string refusal = free ? FreeManeuverRefusal(ManeuverType.Disarm, target, true) : ManeuverRefusal(ManeuverType.Disarm, target);
            if (refusal != null)
                return new ActionResult(false, refusal);

            (string targetRefusal, Equipment.Weapon targetWeapon, CarriedWeapon targetCarried) = DisarmTargetWeapon(target);
            if (targetRefusal != null)
                return new ActionResult(false, targetRefusal);

            Combatant attacker = Current;
            ManeuverSetup setup = PrepareManeuver(attacker, ManeuverType.Disarm, free);
            int bonus = ManeuverBonus(ManeuverType.Disarm, attacker, target, setup);
            if (!free)
                attacker.Actions.UseMainAction(1);
            RegisterAttack(attacker);
            attacker.Memory.LastAction = "Maneuver";

            Check.Result roll = BravadoRoll(attacker, "Disarm", bonus, 10 + target.SaveBonus(SaveType.Reflex), target);
            attacker.Memory.Shoved = null;
            if (roll.Degree >= DegreeOfSuccess.Success && attacker.Knows("Sly Disarm"))
                target.AddEffect(new ActiveEffect { Name = "Sly Disarm", Source = attacker, End = EffectEnd.SourceTurnEnd, Turns = 1, OffGuardTo = attacker, EndsWhenStruck = true });
            string extras = Bravado(attacker, "Disarm", roll.Degree) + Bully(attacker, target, roll.Degree);
            if (roll.Degree >= DegreeOfSuccess.Success)
                extras += LoosenGrip(target, targetWeapon, targetCarried, roll.Degree == DegreeOfSuccess.CriticalSuccess);
            else if (roll.Degree == DegreeOfSuccess.CriticalFailure)
            {
                attacker.OffGuardUntilNextTurn = true;
                extras += $" {attacker.Name} jest off-guard do początku następnej tury.";
            }

            return Done(ManeuverSummary(attacker, "rozbraja", target, roll, bonus, extras));
        }

        private static string ManeuverSummary(
            Combatant attacker, string verb, Combatant target, Check.Result roll, int bonus, string extras)
        {
            string sign = bonus >= 0 ? "+" : "-";
            return $"{attacker.Name} {verb} {target.Name}: {roll.Natural} {sign} {Math.Abs(bonus)} = {roll.Total} przeciw DC {roll.Dc}, {DegreeName(roll.Degree)}.{extras}";
        }

        // Null oznacza, że Battle Medicine można teraz użyć na tym celu
        public string BattleMedicineRefusal(Combatant target)
        {
            if (Current is not PlayerCombatant player || !player.Core.HasFeat(FeatList.BattleMedicine))
                return "Ta postać nie zna Battle Medicine.";
            if (target.Side != player.Side || target.Health.IsDead)
                return "Tego celu nie da się opatrzyć.";
            if (target.UsedBattleMedicine)
                return "Battle Medicine już zużyte na tym celu w tej walce.";
            if (BattleGrid.DistanceFeet(player, target) > 5)
                return "Pacjent musi być na sąsiednim polu.";
            return null;
        }

        // Bez celu postać opatruje siebie
        public ActionResult UseBattleMedicine(Combatant target = null)
        {
            ActionResult refused = CheckHands(1);
            if (refused != null)
                return refused;

            Combatant patient = target ?? Current;
            string refusal = BattleMedicineRefusal(patient);
            if (refusal != null)
                return new ActionResult(false, refusal);
            PlayerCombatant player = (PlayerCombatant)Current;

            player.Actions.UseMainAction(1);
            ReactiveStrikeOutcome reaction = TriggerReactiveStrikes(player, manipulate: true);
            if (reaction == ReactiveStrikeOutcome.UnitFell)
                return Done($"{player.Name} pada, zanim opatrzy rany.");
            if (reaction == ReactiveStrikeOutcome.ActionInterrupted)
                return Done($"{player.Name} przerywa opatrywanie ran.");

            HealingResult result = Healing.TreatWounds(player.Core, player.ClassStats, patient.Health, false);
            if (!result.Attempted)
                return Done($"{player.Name} nie ma wyszkolenia w Medycynie.");

            patient.UsedBattleMedicine = true;
            string whose = patient == player ? "" : $" ({patient.Name})";
            return Done(result.Healed > 0
                ? $"{player.Name} opatruje rany{whose}: {result.Healed} HP."
                : result.Damage > 0 ? $"{player.Name} pogarsza rany{whose}: {result.Damage} obrażeń." : $"{player.Name} nie udaje się opatrzyć ran.");
        }

        // Przy efekcie obszarowym linia biegnie od punktu początkowego, a premię do Reflex daje dopiero standardowa zasłona (+2) albo większa (+4).
        private int AreaCoverBonus(GridPos origin, Combatant unit, SaveType save, Combatant attacker = null)
        {
            CoverLevel level = EffectiveCover(origin, unit, attacker, false);
            return save == SaveType.Reflex && level >= CoverLevel.Standard ? CoverBonus(level) : 0;
        }

        private string ApplySave(Combatant source, Combatant unit, SaveType save, int dc, int amount, int coverBonus = 0)
        {
            Check.Result roll = Check.Roll(unit.SaveBonus(save) + coverBonus, dc);
            int taken = Healing.HalvedOrScaled(amount, roll.Degree);
            taken = DealDamage(source, unit, taken, "fire", roll.Degree == DegreeOfSuccess.CriticalFailure);
            string cover = coverBonus > 0 ? $" (zasłona +{coverBonus})" : "";
            return $"{unit.Name} {DegreeName(roll.Degree)}{cover}, obrażenia: {taken}";
        }

        // Ukryta jednostka zdradza się każdą akcją poza Hide, Sneak i Step (stealthy)
        private ActionResult Done(string message, bool stealthy = false)
        {
            if (!stealthy)
                Current?.HiddenFrom.Clear();
            FadeFutures();
            RefreshAreas();
            RefreshHiding();
            Write(message);
            RunPendingReactions();
            return new ActionResult(true, message);
        }

        private void Perform(Combatant unit, Combatant target, GridPos at, DeedKind kind, string type = null, bool hostile = true, string weapon = null)
        {
            Performed?.Invoke(new CombatDeed(unit, target, at, kind, type, hostile, weapon));
        }

        private void Write(string message)
        {
            Log.Add(message);
            LogAdded?.Invoke(message);
        }

        public static string DegreeName(DegreeOfSuccess degree)
        {
            switch (degree)
            {
                case DegreeOfSuccess.CriticalSuccess:
                    return "krytyczny sukces";
                case DegreeOfSuccess.Success:
                    return "sukces";
                case DegreeOfSuccess.Failure:
                    return "porażka";
                default:
                    return "krytyczna porażka";
            }
        }

        public static string DamageTypeName(WeaponDamageType type)
        {
            switch (type)
            {
                case WeaponDamageType.Bludgeoning:
                    return "obuchowe";
                case WeaponDamageType.Piercing:
                    return "kłute";
                default:
                    return "cięte";
            }
        }
    }
}
