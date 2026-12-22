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
        Grapple
    }

    public record ActionResult(bool Success, string Message);

    public class Encounter
    {
        private readonly List<Combatant> _order;
        private readonly HashSet<Combatant> _reportedFallen = new();
        private readonly HashSet<Combatant> _reportedEnraged = new();
        private int _turnIndex;

        public BattleGrid Grid { get; }
        public IReadOnlyList<Combatant> Combatants => _order;
        public EncounterState State { get; private set; } = EncounterState.NotStarted;
        public int Round { get; private set; }
        public Side? Winner { get; private set; }
        public int ExperienceAwarded { get; private set; }
        public List<string> Log { get; } = new();
        public event Action<string> LogAdded;
        public event Action Finished;
        public int ExperienceMultiplier { get; set; } = 1;

        public Combatant Current => State == EncounterState.InProgress ? _order[_turnIndex] : null;

        public Encounter(BattleGrid grid, IEnumerable<Combatant> combatants)
        {
            Grid = grid;
            _order = combatants.ToList();
            if (_order.Count == 0)
                throw new ArgumentException("Starcie wymaga co najmniej jednej jednostki.");
        }

        public void Start()
        {
            foreach (Combatant combatant in _order)
            {
                combatant.Initiative = Dice.Roll(Dice.DiceSize.D20, 1) + combatant.InitiativeBonus;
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
            BeginTurn();
        }

        public void EndTurn()
        {
            if (State != EncounterState.InProgress)
                return;
            ExpireHold(Current);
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
            }
        }

        // Jednostki bez przytomności tylko robią test wyjścia z Dying i tura przechodzi dalej
        private void BeginTurn()
        {
            for (int skipped = 0; skipped <= _order.Count; skipped++)
            {
                if (CheckVictory())
                    return;

                Combatant combatant = _order[_turnIndex];
                combatant.Actions.ResetTurn();
                combatant.ShieldRaised = false;
                combatant.ExtraBlockReady = combatant.HasQuickShieldBlock;
                combatant.OffGuardUntilNextTurn = false;
                combatant.EscapeBlocked = false;
                combatant.HasActed = true;
                // Odliczanie "recharge" zdolności obszarowej na starcie tury potwora.
                if (combatant is MonsterCombatant monster && monster.RoundsUntilRecharge > 0)
                    monster.RoundsUntilRecharge--;
                if (!combatant.IsOut)
                {
                    Write($"Tura: {combatant.Name}");
                    return;
                }

                if (!combatant.Health.DiesAtZeroHp && !combatant.Health.IsDead && combatant.Health.Dying > 0)
                {
                    Check.Result recovery = combatant.Health.RecoveryCheck();
                    Write($"{combatant.Name} walczy o życie: {recovery.Natural} przeciw DC {recovery.Dc}, Dying {combatant.Health.Dying}");
                    if (combatant.Health.IsDead)
                        Write($"{combatant.Name} ginie.");
                }
                AdvanceTurn();
            }
        }

        private bool CheckVictory()
        {
            if (State == EncounterState.Finished)
                return true;

            bool partyStanding = _order.Any(c => c.Side == Side.Party && !c.IsOut);
            bool enemiesStanding = _order.Any(c => c.Side == Side.Enemies && !c.IsOut);
            if (partyStanding && enemiesStanding)
                return false;

            State = EncounterState.Finished;
            Winner = partyStanding ? Side.Party : Side.Enemies;
            Write(Winner == Side.Party ? "Drużyna wygrywa starcie." : "Drużyna przegrywa starcie.");
            if (Winner == Side.Party)
                AwardExperience();
            foreach (PlayerCombatant player in _order.OfType<PlayerCombatant>())
            {
                // Po walce wytrącona broń wraca do ręki, jeśli gracz nie dobył w tym czasie innej.
                if (player.Core.EquippedWeapon == null && player.DisarmedCarriedWeapon != null)
                    player.Core.EquippedWeapon = player.DisarmedCarriedWeapon;
                player.DisarmedWeapon = null;
                player.DisarmedWeaponDropped = false;
                player.DisarmedCarriedWeapon = null;

                foreach (CarriedWeapon weapon in player.Core.Inventory)
                    weapon.Reload();
            }
            Finished?.Invoke();
            return true;
        }

        private void AwardExperience()
        {
            int partyLevel = _order.Where(c => c.Side == Side.Party).Max(c => c.Level);
            ExperienceAwarded = ExperienceMultiplier * _order.Where(c => c.Side == Side.Enemies).Sum(c => Rewards.ExperienceFor(partyLevel, c.Level));
            Write($"Zdobyte doświadczenie: {ExperienceAwarded} XP.");

            foreach (PlayerCombatant player in _order.OfType<PlayerCombatant>())
            {
                if (player.AwardExperience(ExperienceAwarded) > 0)
                    Write($"{player.Name} awansuje na poziom {player.Level}.");
            }
        }

        public Combatant UnitAt(GridPos pos)
        {
            return _order.FirstOrDefault(c => c.Position == pos && !c.IsOut);
        }

        // Leżący sojusznik obecnej jednostki, którego można jeszcze uratować. Stojąca jednostka na tym polu ma pierwszeństwo.
        public Combatant PatientAt(GridPos pos)
        {
            return UnitAt(pos) ?? _order.FirstOrDefault(c => c.Position == pos && c.IsOut && !c.Health.IsDead && c.Side == Current?.Side);
        }

        // Zasłona liczona po tej samej linii co widzenie: filar daje standardową, przytomna jednostka mniejszą.
        // Standard ma pierwszeństwo. Attacker jest wyłączony, bo stoi na początku linii.
        public CoverLevel CoverBetween(GridPos from, Combatant target, Combatant attacker = null)
        {
            // Ściana przerywa linię efektu: nie ma zasłony, bo nie ma czego zasłaniać.
            if (!Grid.HasLineOfSight(from, target.Position))
                return CoverLevel.None;

            CoverLevel level = CoverLevel.None;
            foreach (GridPos cell in Grid.CellsBetween(from, target.Position))
            {
                if (Grid[cell] == TerrainType.Pillar)
                    return CoverLevel.Standard;

                Combatant blocker = UnitAt(cell);
                if (blocker != null && blocker != attacker && blocker != target)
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
            if (unit == null || unit.IsProne || unit.IsHeld)
                return new Dictionary<GridPos, int>();

            return Movement.Reachable(
                Grid,
                unit.Position,
                unit.SpeedFeet,
                pos => UnitAt(pos) is Combatant other && other.Side != unit.Side,
                pos => UnitAt(pos) != null);
        }

        public List<GridPos> StepTargets()
        {
            Combatant unit = Current;
            if (unit == null || unit.IsProne || unit.IsHeld)
                return new List<GridPos>();
            return Movement.StepTargets(Grid, unit.Position, pos => UnitAt(pos) != null);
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

        public ActionResult Stride(GridPos destination)
        {
            ActionResult refused = CheckCanAct(1);
            if (refused != null)
                return refused;
            if (Current.IsHeld)
                return HeldInPlace;
            if (Current.IsProne)
                return new ActionResult(false, "Powalona jednostka nie może iść; najpierw wstań.");

            Combatant unit = Current;
            MovePath path = Movement.CheapestPath(
                Grid,
                unit.Position,
                unit.SpeedFeet,
                destination,
                pos => UnitAt(pos) is Combatant other && other.Side != unit.Side,
                pos => UnitAt(pos) != null);
            if (path == null)
                return new ActionResult(false, "Tego pola nie da się osiągnąć w jednym ruchu.");

            unit.Actions.UseMainAction(1);
            // Mobility: krótki ruch nie wyzwala reakcji
            bool safe = unit.HasMobility && path.CostFeet * 2 <= unit.SpeedFeet;
            if (!safe && TriggerReactiveStrikes(unit) == ReactiveStrikeOutcome.UnitFell)
                return Done($"{unit.Name} pada, zanim zdąży się ruszyć.");

            int reached = 0;
            bool shortened = false;
            for (int i = 1; i < path.Squares.Count; i++)
            {
                Combatant occupant = UnitAt(path.Squares[i]);
                // Przez sojusznika można przejść, ale wróg blokuje ruch.
                if (occupant != null && occupant.Side != unit.Side)
                {
                    shortened = true;
                    break;
                }

                unit.Position = path.Squares[i];
                reached = i;
                // Ostatnie pole tylko się zajmuje, więc opuszczanie go już nie wyzwala reakcji.
                if (i == path.Squares.Count - 1)
                    break;
                if (!safe && TriggerReactiveStrikes(unit) == ReactiveStrikeOutcome.UnitFell)
                    return Done($"{unit.Name} pada w trakcie ruchu.");
            }

            // Na polu innej jednostki nie można stanąć: cofnij się do ostatniego wolnego.
            while (reached > 0 && _order.Any(c => c != unit && !c.IsOut && c.Position == path.Squares[reached]))
            {
                reached--;
                shortened = true;
            }
            unit.Position = path.Squares[reached];

            if (shortened)
                return Done($"{unit.Name} zatrzymuje się, droga jest zajęta.");
            return Done($"{unit.Name} idzie {path.CostFeet} stóp.");
        }

        public ActionResult Step(GridPos destination)
        {
            ActionResult refused = CheckCanAct(1);
            if (refused != null)
                return refused;
            if (Current.IsHeld)
                return HeldInPlace;
            if (Current.IsProne)
                return new ActionResult(false, "Powalona jednostka nie może zrobić kroku; najpierw wstań.");

            if (!StepTargets().Contains(destination))
                return new ActionResult(false, "Krok musi prowadzić na sąsiednie wolne pole bez trudnego terenu.");

            Combatant unit = Current;
            unit.Position = destination;
            unit.Actions.UseMainAction(1);
            return Done($"{unit.Name} robi krok.");
        }

        // Czy i jak ta broń sięga celu. Null w Refusal oznacza, że atak jest możliwy.
        public (string Refusal, bool Thrown, int? RangeIncrement) StrikeReach(Combatant attacker, Combatant target, StrikeOption strike)
        {
            int distance = BattleGrid.DistanceFeet(attacker.Position, target.Position);
            Equipment.Weapon weapon = strike.Weapon;
            bool thrown = false;

            if (weapon.Kind == WeaponKind.Melee)
            {
                // Lunge to osobna akcja we własnej turze, więc nie wydłuża zasięgu reakcji
                int lunge = attacker.HasLunge && attacker == Current ? 5 : 0;
                if (distance <= AttackRules.MeleeReachFeet(weapon) + lunge)
                    return (null, false, null);
                if (!weapon.HasTrait<ThrownTrait>())
                    return ("Cel jest poza zasięgiem broni wręcz.", false, null);
                thrown = true;
            }

            int? increment = AttackRules.RangeIncrementFor(weapon, thrown);
            if (!AttackRules.IsInRange(increment, distance))
                return ("Cel jest poza maksymalnym zasięgiem.", thrown, increment);
            if (!Grid.HasLineOfSight(attacker.Position, target.Position))
                return ("Brak linii widzenia do celu.", thrown, increment);
            return (null, thrown, increment);
        }

        public ActionResult Strike(
            Combatant target,
            StrikeOption strike,
            WeaponDamageType? damageType = null,
            bool viciousSwing = false,
            bool useHeroPoint = false)
        {
            int cost = viciousSwing ? 2 : 1;
            ActionResult refused = CheckHands(cost);
            if (refused != null)
                return refused;

            Combatant attacker = Current;
            if (target == attacker || target.Side == attacker.Side)
                return new ActionResult(false, "Można atakować tylko przeciwników.");
            if (target.IsOut)
                return new ActionResult(false, "Ten cel już nie walczy.");

            (string refusal, bool thrown, int? increment) = StrikeReach(attacker, target, strike);
            if (refusal != null)
                return new ActionResult(false, refusal);

            // Potwory mają ograniczoną liczbę rzutów bronią; gracze nie używają tego licznika.
            MonsterCombatant thrower = attacker as MonsterCombatant;
            if (thrown && thrower != null && thrower.ThrownAmmoLeft <= 0)
                return new ActionResult(false, "Potwór nie ma już amunicji do rzutu.");

            Equipment.Weapon weapon = strike.Weapon;
            bool ranged = weapon.Kind == WeaponKind.Ranged;
            if (viciousSwing && !attacker.HasViciousSwing)
                return new ActionResult(false, "Ta postać nie zna Vicious Swing.");
            if (viciousSwing && (ranged || thrown))
                return new ActionResult(false, "Vicious Swing działa tylko wręcz.");
            if (viciousSwing && BattleGrid.DistanceFeet(attacker.Position, target.Position) > AttackRules.MeleeReachFeet(weapon))
                return new ActionResult(false, "Vicious Swing nie łączy się z Lunge.");
            if (strike.Carried != null && !strike.Carried.CanFire)
                return new ActionResult(false, $"{strike.Name} nie jest gotowa do użycia.");

            WeaponDamageType type = strike.Carried?.CurrentDamageType ?? weapon.DamageType;
            if (damageType.HasValue)
            {
                bool allowed = strike.Carried != null ? strike.Carried.CanStrikeWith(damageType.Value) : weapon.CanDeal(damageType.Value);
                if (!allowed)
                    return new ActionResult(false, $"{strike.Name} nie zadaje teraz tego typu obrażeń.");
                type = damageType.Value;
            }

            int distance = BattleGrid.DistanceFeet(attacker.Position, target.Position);
            int bonus = attacker.AttackBonus(strike, thrown)
                + AttackRules.MultipleAttackPenalty(attacker.Actions.AttacksThisTurn, weapon);
            if (ranged || thrown)
                bonus += AttackRules.RangePenalty(increment, distance) + AttackRules.VolleyPenalty(weapon, distance);

            attacker.Actions.UseMainAction(cost);
            RegisterAttack(attacker);
            if (viciousSwing)
                RegisterAttack(attacker);

            // Strzał w zasięgu wroga prowokuje Reactive Strike, ale krytyk go nie przerywa
            if ((ranged || thrown) && TriggerReactiveStrikes(attacker) == ReactiveStrikeOutcome.UnitFell)
                return Done($"{attacker.Name} pada, zanim zdąży zaatakować.");

            if (ranged)
                strike.Carried?.Fire();
            else if (thrown)
            {
                strike.Carried?.MarkThrown();
                // Rzut zużywa amunicję niezależnie od tego, czy trafił.
                thrower?.SpendThrownAmmo();
            }

            string summary = ResolveAttack(attacker, target, strike, bonus, thrown, type, viciousSwing, useHeroPoint, out DegreeOfSuccess degree);
            ActionResult result = Done(summary);
            AfterAttack(target);
            if (degree >= DegreeOfSuccess.Success && !ranged && !thrown)
                TriggerOpportuneBackstab(attacker, target);
            return result;
        }

        // Trafienie wręcz otwiera drogę reakcji sojusznika z Opportune Backstab
        private void TriggerOpportuneBackstab(Combatant attacker, Combatant target)
        {
            foreach (Combatant ally in _order.Where(c => c.Side == attacker.Side && c != attacker && !c.IsOut && !c.IsRestrained && c.HasOpportuneBackstab && c.Actions.Reaction > 0).ToList())
            {
                if (target.IsOut || State != EncounterState.InProgress)
                    return;
                StrikeOption melee = ReadyMeleeStrike(ally, target);
                if (melee == null)
                    continue;

                ally.Actions.UseReaction();
                WeaponDamageType type = melee.Carried?.CurrentDamageType ?? melee.Weapon.DamageType;
                Write("Opportune Backstab! " + ResolveAttack(ally, target, melee, ally.AttackBonus(melee, false), false, type, false, false, out _));
                AfterAttack(target);
            }
        }

        // Gotowa broń wręcz, która sięga celu bez Lunge
        private static StrikeOption ReadyMeleeStrike(Combatant unit, Combatant target)
        {
            int distance = BattleGrid.DistanceFeet(unit.Position, target.Position);
            return unit.Strikes.FirstOrDefault(s => s.Weapon.Kind == WeaponKind.Melee
                && (s.Carried == null || s.Carried.CanFire)
                && distance <= AttackRules.MeleeReachFeet(s.Weapon));
        }

        private void AfterAttack(Combatant target)
        {
            ReportFallen();
            CheckVictory();
        }

        private void ReportFallen()
        {
            foreach (Combatant unit in _order.Where(c => c.IsOut && !_reportedFallen.Contains(c)))
            {
                _reportedFallen.Add(unit);
                // Nieprzytomny leży, więc po ocuceniu musi najpierw wstać
                unit.IsProne = true;
                unit.TakingCover = false;
                unit.Held?.BreakHold();
                unit.BreakHold();
                Write(unit.Health.IsDead ? $"{unit.Name} ginie." : $"{unit.Name} pada nieprzytomny.");
            }
            _reportedFallen.RemoveWhere(c => !c.IsOut);
            ReportEnraged();
        }

        // Furia jest sprawdzana po każdej zmianie HP, ale dziennik dostaje tylko pierwszy wpis.
        private void ReportEnraged()
        {
            foreach (Combatant unit in _order)
            {
                if (unit is MonsterCombatant monster && monster.IsEnraged && _reportedEnraged.Add(unit))
                    Write($"{unit.Name} wpada w furię!");
            }
        }

        // Rzut, reakcje obrońcy, obrażenia i opis wyniku do dziennika
        private string ResolveAttack(
            Combatant attacker,
            Combatant target,
            StrikeOption strike,
            int bonus,
            bool thrown,
            WeaponDamageType type,
            bool viciousSwing,
            bool useHeroPoint,
            out DegreeOfSuccess degree)
        {
            Equipment.Weapon weapon = strike.Weapon;
            bool offGuard = IsOffGuardAgainst(attacker, target, strike, thrown);
            int coverBonus = CoverBonus(EffectiveCover(attacker.Position, target, attacker, thrown || weapon.Kind == WeaponKind.Ranged));
            int armorClass = EffectiveArmorClass(target) - (offGuard ? 2 : 0) + coverBonus;
            // Prone obniża wszystkie rzuty ataku, także Reactive Strike i ataki zaklęciem.
            if (attacker.IsProne)
                bonus -= 2;

            Check.Result roll = Check.Roll(bonus, armorClass);
            string extras = offGuard ? " Cel jest off-guard." : "";
            if (coverBonus > 0)
                extras += $" Cel ma zasłonę (+{coverBonus}).";

            if (useHeroPoint && roll.Degree <= DegreeOfSuccess.Failure && attacker.Health.HeroPoints > 0)
            {
                attacker.Health.SpendHeroPoint();
                roll = Check.Roll(bonus, armorClass);
                extras += " Hero Point: przerzut.";
            }

            roll = TryDefensiveReaction(attacker, target, strike, thrown, roll, ref extras);

            int damageBonus = attacker.DamageBonus(strike, thrown);
            if (offGuard && QualifiesForSneakAttack(attacker, weapon, thrown))
            {
                damageBonus += Dice.Roll(Dice.DiceSize.D6, attacker.SneakAttackDice);
                extras += " Sneak Attack.";
            }

            int strikingDice = (strike.Carried?.StrikingRune ?? 0) + (viciousSwing ? ViciousSwingDice(attacker.Level) : 0);
            int amount = Damage.Roll(weapon, damageBonus, roll.Degree, strikingDice);
            amount = TryShieldBlock(target, amount, ref extras);

            if (amount > 0)
                target.Health.TakeDamage(amount, roll.Degree == DegreeOfSuccess.CriticalSuccess);

            string sign = bonus >= 0 ? "+" : "-";
            string summary = $"{attacker.Name} atakuje {target.Name} ({strike.Name}): {roll.Natural} {sign} {Math.Abs(bonus)} = {roll.Total} przeciw AC {roll.Dc}, {DegreeName(roll.Degree)}";
            if (amount > 0)
                summary += $", obrażenia: {amount} ({DamageTypeName(type)})";
            degree = roll.Degree;
            return summary + "." + extras;
        }

        // Dwie kości od poziomu 10, trzy od 18
        private static int ViciousSwingDice(int level)
        {
            if (level >= 18)
                return 3;
            return level >= 10 ? 2 : 1;
        }

        private static int EffectiveArmorClass(Combatant target)
        {
            return target.ArmorClass + (target.ShieldRaised && target.HasShield ? ShopCatalog.ShieldAcBonus : 0);
        }

        // Nimble Dodge i Reactive Shield zużywają reakcję tylko wtedy, gdy zmienia to trafienie w pudło.
        // Popielna Osłona zużywa reakcję przy każdym trafieniu wręcz i zawsze odpycha atakującego.
        private Check.Result TryDefensiveReaction(
            Combatant attacker, Combatant target, StrikeOption strike, bool thrown, Check.Result roll, ref string extras)
        {
            if (roll.Degree < DegreeOfSuccess.Success || target.Actions.Reaction <= 0 || target.IsOut)
                return roll;

            // Reactive Shield odpowiada tylko na Strike wręcz
            bool canShield = target.HasReactiveShield && !thrown && strike.Weapon.Kind == WeaponKind.Melee && target.HasShield && !target.ShieldRaised;
            if (target.HasNimbleDodge || canShield)
            {
                Check.Result withBonus = Check.Evaluate(roll.Natural, roll.Total, roll.Dc + 2);
                if (withBonus.Degree < DegreeOfSuccess.Success)
                {
                    target.Actions.UseReaction();
                    if (target.HasNimbleDodge)
                    {
                        extras += $" {target.Name} unika dzięki Nimble Dodge.";
                    }
                    else
                    {
                        target.ShieldRaised = true;
                        extras += $" {target.Name} zasłania się tarczą.";
                    }
                    return withBonus;
                }
            }

            // Popielna Osłona: tylko atak wręcz, nie broń rzucana.
            if (!target.HasAshWard || thrown || strike.Weapon.Kind != WeaponKind.Melee)
                return roll;

            target.Actions.UseReaction();
            int pushed = PushAway(target, attacker, 5);
            extras += $" {target.Name} osłania się popiołem";
            if (pushed > 0)
                extras += $" i odrzuca {attacker.Name} o {pushed} stóp";
            extras += ".";
            return Check.Evaluate(roll.Natural, roll.Total, roll.Dc + 2);
        }

        private static int TryShieldBlock(Combatant target, int amount, ref string extras)
        {
            if (amount <= 0 || !target.ShieldRaised || !target.HasShield || !target.HasShieldBlock || (target.Actions.Reaction <= 0 && !target.ExtraBlockReady))
                return amount;

            // Najpierw reakcja z Quick Shield Block, bo do niczego innego się nie przyda
            if (target.ExtraBlockReady)
                target.ExtraBlockReady = false;
            else
                target.Actions.UseReaction();
            int reduced = Math.Max(amount - ShopCatalog.ShieldHardness, 0);
            if (target is PlayerCombatant player)
                player.DamageShield(reduced);
            extras += $" {target.Name} blokuje tarczą {amount - reduced} obrażeń.";
            return reduced;
        }

        public bool IsOffGuardAgainst(Combatant attacker, Combatant target, StrikeOption strike, bool thrown)
        {
            // Off-guard nie kumuluje się: prone i stan po krytycznej porażce Disarm wystarczą.
            if (target.IsProne || target.IsHeld || target.OffGuardUntilNextTurn)
                return true;

            // Surprise Attack Zbira. Uproszczenie: działa zawsze w pierwszej rundzie, bez rzutu na inicjatywę z Oszustwa albo Skradania.
            if (Round == 1 && !target.HasActed && attacker.SneakAttackDice > 0)
                return true;

            if (strike.Weapon.Kind == WeaponKind.Ranged || thrown)
                return false;
            return IsFlanked(attacker, target);
        }

        // Sojusznik atakującego stoi naprzeciwko niego, po drugiej stronie celu: linia między środkami
        // pól przechodzi przez przeciwległe boki albo rogi pola celu (Player Core s. 425, AoN Rules ID=2375).
        // Uproszczenie: sprawdzamy tylko geometrię sąsiednich pól, bez zasięgu i broni sojusznika.
        public bool IsFlanked(Combatant attacker, Combatant target)
        {
            // Gang Up: wystarczy, że zbir i sojusznik sięgają celu. Korzysta każdy, kto flankuje razem ze zbirem.
            if (ReadyMeleeStrike(attacker, target) != null
                && _order.Any(c => c != attacker && c != target && c.Side == attacker.Side && !c.IsOut
                    && (attacker.HasGangUp || c.HasGangUp) && ReadyMeleeStrike(c, target) != null))
                return true;

            int dx = target.Position.X - attacker.Position.X;
            int dy = target.Position.Y - attacker.Position.Y;
            if (Math.Abs(dx) > 1 || Math.Abs(dy) > 1)
                return false;

            GridPos opposite = new(target.Position.X + dx, target.Position.Y + dy);
            Combatant ally = UnitAt(opposite);
            return ally != null && ally != attacker && ally.Side == attacker.Side;
        }

        private static bool QualifiesForSneakAttack(Combatant attacker, Equipment.Weapon weapon, bool thrown)
        {
            if (attacker.SneakAttackDice <= 0)
                return false;
            if (weapon.Kind == WeaponKind.Ranged)
                return true;
            return weapon.HasTrait<AgileTrait>() || weapon.HasTrait<FinesseTrait>();
        }

        // Reactive Strike wroga, gdy jednostka rusza się, strzela albo wykonuje akcję manipulate w jego zasięgu.
        // Krytyk przerywa tylko manipulate; o wyniku decyduje ReactiveStrikeOutcome.
        private ReactiveStrikeOutcome TriggerReactiveStrikes(Combatant mover, bool manipulate = false)
        {
            foreach (Combatant foe in _order.Where(c => c.Side != mover.Side && !c.IsOut && !c.IsRestrained && c.HasReactiveStrike && c.Actions.Reaction > 0))
            {
                StrikeOption melee = foe.Strikes.FirstOrDefault(s => s.Weapon.Kind == WeaponKind.Melee && (s.Carried == null || s.Carried.CanFire));
                if (melee == null || BattleGrid.DistanceFeet(foe.Position, mover.Position) > AttackRules.MeleeReachFeet(melee.Weapon))
                    continue;

                foe.Actions.UseReaction();
                WeaponDamageType type = melee.Carried?.CurrentDamageType ?? melee.Weapon.DamageType;
                string summary = ResolveAttack(foe, mover, melee, foe.AttackBonus(melee, false), false, type, false, false, out DegreeOfSuccess degree);
                Write("Reactive Strike! " + summary);
                AfterAttack(mover);
                if (mover.IsOut || State != EncounterState.InProgress)
                    return ReactiveStrikeOutcome.UnitFell;
                if (manipulate && degree == DegreeOfSuccess.CriticalSuccess)
                    return ReactiveStrikeOutcome.ActionInterrupted;
            }

            // Grabbed: akcja manipulate wymaga płaskiego testu DC 5, po wydaniu akcji, a przed jej skutkiem
            if (manipulate && mover.IsHeld)
            {
                int flat = Dice.Roll(Dice.DiceSize.D20, 1);
                Write($"{mover.Name} działa w chwycie: {flat} przeciw DC {GrabbedManipulateDc}.");
                if (flat < GrabbedManipulateDc)
                    return ReactiveStrikeOutcome.ActionInterrupted;
            }
            return ReactiveStrikeOutcome.ActionContinues;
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
            return Done($"{unit.Name} podnosi tarczę (+{ShopCatalog.ShieldAcBonus} do AC).");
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

            player.Core.EquippedWeapon = weapon;
            // Dobycie dowolnej broni kończy stan wytrącenia; inaczej późniejsze RecoverWeapon
            // mogłoby podmienić nową broń na starą.
            player.DisarmedWeapon = null;
            player.DisarmedWeaponDropped = false;
            player.DisarmedCarriedWeapon = null;
            return Done($"{player.Name} dobywa {weapon.Name}.");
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
            if (unit.IsHeld)
                return HeldInPlace;

            unit.Actions.UseMainAction(1);
            if (TriggerReactiveStrikes(unit) == ReactiveStrikeOutcome.UnitFell)
                return Done($"{unit.Name} pada, zanim wstanie.");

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
        // Uproszczenie: kierunek to znak różnicy współrzędnych, bez modelowania rozmiarów stworzeń.
        public int PushAway(Combatant source, Combatant target, int feet)
        {
            int steps = feet / BattleGrid.FeetPerSquare;
            int dx = Math.Sign(target.Position.X - source.Position.X);
            int dy = Math.Sign(target.Position.Y - source.Position.Y);
            if ((dx == 0 && dy == 0) || steps <= 0)
                return 0;

            int moved = 0;
            for (int i = 0; i < steps; i++)
            {
                GridPos next = new(target.Position.X + dx, target.Position.Y + dy);
                if (!Grid.IsPassable(next) || UnitAt(next) != null)
                    break;
                target.Position = next;
                moved += BattleGrid.FeetPerSquare;
            }
            return moved;
        }

        // Cele zdolności obszarowej: przeciwnicy w promieniu z linią widzenia. Boss i jego sojusznicy są pomijani.
        public List<Combatant> AreaAbilityTargets()
        {
            List<Combatant> targets = new();
            if (Current is not MonsterCombatant boss || boss.AreaAbility == null)
                return targets;

            foreach (Combatant unit in _order)
            {
                if (unit == boss || unit.Side == boss.Side || unit.IsOut)
                    continue;
                if (BattleGrid.DistanceFeet(boss.Position, unit.Position) > boss.AreaAbility.RadiusFeet)
                    continue;
                if (!Grid.HasLineOfSight(boss.Position, unit.Position))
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
                parts.Add(ApplySave(unit, ability.Save, ability.Dc, amount, coverBonus));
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
                        equipped.PotencyRune,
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
                default:
                    return weapon.HasTrait<DisarmTrait>();
            }
        }

        // Tarcza i broń albo broń dwuręczna zajmują obie ręce.
        private static bool HasFreeHand(PlayerCombatant player)
        {
            CarriedWeapon equipped = player.Core.EquippedWeapon;
            if (equipped == null)
                return true;
            if (equipped.Template.HandsToCarry >= 2)
                return false;
            return !player.HasShield;
        }

        private static int ManeuverBonus(ManeuverType type, Combatant attacker, Combatant target, ManeuverSetup setup)
        {
            int bonus = setup.BaseBonus + setup.Potency;
            bonus += AttackRules.MultipleAttackPenalty(attacker.Actions.AttacksThisTurn, setup.Agile);
            if (attacker.IsProne)
                bonus -= 2;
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

            Combatant attacker = Current;
            if (target == null)
                return "Brak celu.";
            if (target == attacker || target.Side == attacker.Side)
                return "Można manewrować tylko przeciwko przeciwnikom.";
            if (target.IsOut)
                return "Ten cel już nie walczy.";
            // Po wytrąceniu broni nie śledzimy zbioru: kolejny Disarm na tym celu jest odmawiany.
            if (type == ManeuverType.Disarm && target.DisarmedWeaponDropped)
                return "Cel już nie trzyma tej broni.";

            ManeuverSetup setup = PrepareManeuver(attacker, type, target.HeldBy == attacker);
            if (setup.Refusal != null)
                return setup.Refusal;
            if (BattleGrid.DistanceFeet(attacker.Position, target.Position) > setup.Reach)
                return "Cel jest poza zasięgiem broni wręcz.";

            if (type == ManeuverType.Disarm)
            {
                (string weaponRefusal, _, _) = DisarmTargetWeapon(target);
                if (weaponRefusal != null)
                    return weaponRefusal;
            }
            return null;
        }

        public ActionResult Trip(Combatant target)
        {
            string refusal = ManeuverRefusal(ManeuverType.Trip, target);
            if (refusal != null)
                return new ActionResult(false, refusal);

            Combatant attacker = Current;
            ManeuverSetup setup = PrepareManeuver(attacker, ManeuverType.Trip);
            int bonus = ManeuverBonus(ManeuverType.Trip, attacker, target, setup);
            attacker.Actions.UseMainAction(1);
            RegisterAttack(attacker);

            Check.Result roll = Check.Roll(bonus, 10 + target.SaveBonus(SaveType.Reflex));
            string extras = "";
            if (roll.Degree == DegreeOfSuccess.CriticalSuccess)
            {
                target.IsProne = true;
                int damage = Dice.Roll(Dice.DiceSize.D6, 1);
                target.Health.TakeDamage(damage);
                extras = $" Obrażenia: {damage} (obuchowe).";
            }
            else if (roll.Degree == DegreeOfSuccess.Success)
            {
                target.IsProne = true;
            }
            else if (roll.Degree == DegreeOfSuccess.CriticalFailure)
            {
                attacker.IsProne = true;
                extras = $" {attacker.Name} pada.";
            }

            ActionResult result = Done(ManeuverSummary(attacker, "przewraca", target, roll, bonus, extras));
            AfterAttack(target);
            return result;
        }

        // Grapple przeciw Fortitude: sukces chwyta, krytyczny krępuje, porażka puszcza trzymany cel.
        // Uproszczenia: po krytycznej porażce cel zawsze przewraca atakującego (zasady dają mu wybór), a rozmiarów nie ma.
        public ActionResult Grapple(Combatant target)
        {
            string refusal = ManeuverRefusal(ManeuverType.Grapple, target);
            if (refusal != null)
                return new ActionResult(false, refusal);

            Combatant attacker = Current;
            ManeuverSetup setup = PrepareManeuver(attacker, ManeuverType.Grapple, target.HeldBy == attacker);
            int bonus = ManeuverBonus(ManeuverType.Grapple, attacker, target, setup);
            attacker.Actions.UseMainAction(1);
            RegisterAttack(attacker);

            Check.Result roll = Check.Roll(bonus, 10 + target.SaveBonus(SaveType.Fortitude));
            string extras = "";
            if (roll.Degree >= DegreeOfSuccess.Success)
            {
                bool restrained = roll.Degree == DegreeOfSuccess.CriticalSuccess;
                attacker.Hold(target, restrained);
                extras = restrained ? $" {target.Name}: skrępowanie." : $" {target.Name}: pochwycenie.";
            }
            else
            {
                if (target.HeldBy == attacker)
                {
                    target.BreakHold();
                    extras = " Chwyt puszcza.";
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

        public ActionResult Escape()
        {
            ActionResult refused = CheckCanAct(1);
            if (refused != null)
                return refused;

            Combatant unit = Current;
            if (!unit.IsHeld)
                return new ActionResult(false, "Nikt nie trzyma tej jednostki.");
            if (unit.EscapeBlocked)
                return new ActionResult(false, "Kolejna próba dopiero w następnej turze.");

            int bonus = unit is PlayerCombatant player
                ? player.Core.ComputeEscapeBonus(player.ClassStats)
                : unit.Strikes.Select(s => unit.AttackBonus(s, false)).DefaultIfEmpty(unit.SaveBonus(SaveType.Reflex)).Max();
            bonus += AttackRules.MultipleAttackPenalty(unit.Actions.AttacksThisTurn, false);
            if (unit.IsProne)
                bonus -= 2;
            Combatant holder = unit.HeldBy;
            unit.Actions.UseMainAction(1);
            RegisterAttack(unit);

            Check.Result roll = Check.Roll(bonus, GrappleDc(holder));
            string extras = "";
            if (roll.Degree >= DegreeOfSuccess.Success)
                unit.BreakHold();
            else if (roll.Degree == DegreeOfSuccess.CriticalFailure)
            {
                unit.EscapeBlocked = true;
                extras = " Kolejna próba dopiero w następnej turze.";
            }
            return Done(ManeuverSummary(unit, "wyrywa się z chwytu:", holder, roll, bonus, extras));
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
            for (int dx = -1; dx <= 1; dx++)
            {
                for (int dy = -1; dy <= 1; dy++)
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

        public ActionResult Shove(Combatant target)
        {
            string refusal = ManeuverRefusal(ManeuverType.Shove, target);
            if (refusal != null)
                return new ActionResult(false, refusal);

            Combatant attacker = Current;
            ManeuverSetup setup = PrepareManeuver(attacker, ManeuverType.Shove);
            int bonus = ManeuverBonus(ManeuverType.Shove, attacker, target, setup);
            attacker.Actions.UseMainAction(1);
            RegisterAttack(attacker);

            Check.Result roll = Check.Roll(bonus, 10 + target.SaveBonus(SaveType.Fortitude));
            string extras = "";
            if (roll.Degree == DegreeOfSuccess.CriticalSuccess)
                extras = $" Odepchnięcie: {PushAway(attacker, target, 10)} stóp.";
            else if (roll.Degree == DegreeOfSuccess.Success)
                extras = $" Odepchnięcie: {PushAway(attacker, target, 5)} stóp.";
            else if (roll.Degree == DegreeOfSuccess.CriticalFailure)
            {
                attacker.IsProne = true;
                extras = $" {attacker.Name} pada.";
            }

            return Done(ManeuverSummary(attacker, "odpycha", target, roll, bonus, extras));
        }

        public ActionResult Disarm(Combatant target)
        {
            string refusal = ManeuverRefusal(ManeuverType.Disarm, target);
            if (refusal != null)
                return new ActionResult(false, refusal);

            (string targetRefusal, Equipment.Weapon targetWeapon, CarriedWeapon targetCarried) = DisarmTargetWeapon(target);
            if (targetRefusal != null)
                return new ActionResult(false, targetRefusal);

            Combatant attacker = Current;
            ManeuverSetup setup = PrepareManeuver(attacker, ManeuverType.Disarm);
            int bonus = ManeuverBonus(ManeuverType.Disarm, attacker, target, setup);
            attacker.Actions.UseMainAction(1);
            RegisterAttack(attacker);

            Check.Result roll = Check.Roll(bonus, 10 + target.SaveBonus(SaveType.Reflex));
            string extras = "";
            if (roll.Degree == DegreeOfSuccess.CriticalSuccess)
            {
                target.DisarmedWeapon = targetWeapon;
                target.DisarmedWeaponDropped = true;
                target.DisarmedCarriedWeapon = targetCarried;
                if (target is PlayerCombatant player)
                    player.Core.EquippedWeapon = null;
                extras = " Broń wypada.";
            }
            else if (roll.Degree == DegreeOfSuccess.Success)
            {
                target.DisarmedWeapon = targetWeapon;
                target.DisarmedWeaponDropped = false;
                target.DisarmedCarriedWeapon = targetCarried;
                extras = " Cel ma -2 do ataków tą bronią.";
            }
            else if (roll.Degree == DegreeOfSuccess.CriticalFailure)
            {
                attacker.OffGuardUntilNextTurn = true;
                extras = $" {attacker.Name} jest off-guard do początku następnej tury.";
            }

            return Done(ManeuverSummary(attacker, "rozbraja", target, roll, bonus, extras));
        }

        private static string ManeuverSummary(
            Combatant attacker, string verb, Combatant target, Check.Result roll, int bonus, string extras)
        {
            string sign = bonus >= 0 ? "+" : "-";
            return $"{attacker.Name} {verb} {target.Name}: {roll.Natural} {sign} {Math.Abs(bonus)} = {roll.Total} przeciw DC {roll.Dc}, {DegreeName(roll.Degree)}.{extras}";
        }

        public ActionResult DrinkPotion(Potion potion)
        {
            ActionResult refused = CheckHands(1);
            if (refused != null)
                return refused;

            if (Current is not PlayerCombatant player || player.Core.Potions.GetValueOrDefault(potion.Name) <= 0)
                return new ActionResult(false, "Nie ma takiej mikstury.");

            player.Actions.UseMainAction(1);
            ReactiveStrikeOutcome reaction = TriggerReactiveStrikes(player, manipulate: true);
            if (reaction == ReactiveStrikeOutcome.UnitFell)
                return Done($"{player.Name} pada, zanim wypije miksturę.");

            player.Core.Potions[potion.Name]--;
            if (reaction == ReactiveStrikeOutcome.ActionInterrupted)
                return Done($"{player.Name} przerywa picie {potion.Name}; mikstura przepada.");

            int healed = Dice.Roll(potion.Die, potion.Dice) + potion.Flat;
            player.Health.HealDamage(healed);
            return Done($"{player.Name} pije {potion.Name} i odzyskuje {healed} HP.");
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
            if (BattleGrid.DistanceFeet(player.Position, target.Position) > 5)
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

        public int SpellRange(Spell spell)
        {
            // Reach Spell to dodatkowa akcja, więc działa tylko wtedy, gdy na nią starcza
            bool reach = Current is PlayerCombatant player && player.Core.HasFeat(FeatList.ReachSpell) && player.Actions.CanUseMainAction(spell.Actions + 1);
            return spell.RangeFeet + (reach ? 30 : 0);
        }

        public string SpellTargetRefusal(Spell spell, Combatant target)
        {
            Combatant caster = Current;
            if (target.IsOut && (target.Health.IsDead || spell.Effect != SpellEffect.Heal || target.Side != caster.Side))
                return "Ten cel już nie walczy.";

            if (spell.Effect == SpellEffect.Heal)
            {
                if (target.Side != caster.Side && !target.IsUndead)
                    return "Heal leczy sojuszników, a przeciwnika może tylko ranić, gdy jest nieumarły.";
                if (target.Side == caster.Side && target.IsUndead)
                    return "Tego celu nie da się wyleczyć.";
            }
            else if (spell.BurstFeet == 0 && target.Side == caster.Side)
            {
                return "To zaklęcie rzuca się na przeciwników.";
            }
            else if ((spell == SpellList.Harm || spell == SpellList.VoidWarp) && target.IsUndead)
            {
                return $"{spell.Name} nie rani nieumarłych.";
            }

            int distance = BattleGrid.DistanceFeet(caster.Position, target.Position);
            if (distance > SpellRange(spell))
                return "Cel jest poza zasięgiem zaklęcia.";
            if (target != caster && !Grid.HasLineOfSight(caster.Position, target.Position))
                return "Brak linii widzenia do celu.";
            return null;
        }

        public ActionResult CastSpell(Spell spell, Combatant target, int? chosenRank = null)
        {
            ActionResult refused = CheckHands(spell.Actions);
            if (refused != null)
                return refused;

            if (Current is not PlayerCombatant caster)
                return new ActionResult(false, "Ta jednostka nie rzuca zaklęć.");

            string refusal = SpellTargetRefusal(spell, target);
            if (refusal != null)
                return new ActionResult(false, refusal);

            List<int> ranks = caster.Core.CastingRanks(spell, caster.ClassStats);
            int rank = chosenRank ?? (ranks.Count > 0 ? ranks[0] : 0);
            if (!ranks.Contains(rank))
                return new ActionResult(false, $"Brak wolnych slotów na {spell.Name}.");

            bool reached = BattleGrid.DistanceFeet(caster.Position, target.Position) > spell.RangeFeet;
            caster.Actions.UseMainAction(spell.Actions + (reached ? 1 : 0));
            caster.Core.ConsumeSlot(spell, rank, caster.ClassStats);
            ReactiveStrikeOutcome reaction = TriggerReactiveStrikes(caster, manipulate: true);
            if (reaction == ReactiveStrikeOutcome.UnitFell)
                return Done($"{caster.Name} pada, zanim dokończy zaklęcie.");
            if (reaction == ReactiveStrikeOutcome.ActionInterrupted)
                return Done($"{caster.Name} przerywa rzucanie {spell.Name}; slot przepada.");

            string summary;
            switch (spell.Effect)
            {
                case SpellEffect.AttackRoll:
                    summary = CastAttack(caster, spell, rank, target);
                    break;
                case SpellEffect.BasicSave:
                    summary = CastSave(caster, spell, rank, target);
                    break;
                case SpellEffect.Heal:
                    summary = CastHeal(caster, spell, rank, target);
                    break;
                default:
                    int amount = SpellSlots.RollEffect(spell, rank);
                    target.Health.TakeDamage(amount);
                    summary = $"{caster.Name} rzuca {spell.Name} na {target.Name}: {amount} obrażeń ({spell.DamageName}).";
                    break;
            }

            ActionResult result = Done(summary);
            ReportFallen();
            CheckVictory();
            return result;
        }

        private string CastAttack(PlayerCombatant caster, Spell spell, int rank, Combatant target)
        {
            int bonus = caster.Core.ComputeSpellAttack(caster.ClassStats) + AttackRules.MultipleAttackPenalty(caster.Actions.AttacksThisTurn, false);
            if (caster.IsProne)
                bonus -= 2;
            RegisterAttack(caster);
            int coverBonus = CoverBonus(EffectiveCover(caster.Position, target, caster, true));
            bool offGuard = target.IsProne || target.IsHeld || target.OffGuardUntilNextTurn;
            int armorClass = EffectiveArmorClass(target) - (offGuard ? 2 : 0) + coverBonus;
            Check.Result roll = Check.Roll(bonus, armorClass);
            int amount = 0;
            if (roll.Degree >= DegreeOfSuccess.Success)
            {
                amount = SpellSlots.RollEffect(spell, rank);
                if (roll.Degree == DegreeOfSuccess.CriticalSuccess)
                    amount *= 2;
                target.Health.TakeDamage(amount, roll.Degree == DegreeOfSuccess.CriticalSuccess);
            }
            string text = $"{caster.Name} rzuca {spell.Name} na {target.Name}: {roll.Natural} + {bonus} = {roll.Total} przeciw AC {roll.Dc}, {DegreeName(roll.Degree)}";
            text = amount > 0 ? $"{text}, obrażenia: {amount} ({spell.DamageName})." : text + ".";
            if (offGuard)
                text += " Cel jest off-guard.";
            if (coverBonus > 0)
                text += $" Cel ma zasłonę (+{coverBonus}).";
            return text;
        }

        private string CastSave(PlayerCombatant caster, Spell spell, int rank, Combatant target)
        {
            int dc = caster.Core.ComputeSpellDc(caster.ClassStats);
            int amount = SpellSlots.RollEffect(spell, rank);
            List<Combatant> targets = spell.BurstFeet > 0
                ? _order.Where(c => !c.IsOut
                    && BattleGrid.DistanceFeet(c.Position, target.Position) <= spell.BurstFeet
                    && Grid.HasLineOfSight(target.Position, c.Position)).ToList()
                : new List<Combatant> { target };

            List<string> parts = new();
            foreach (Combatant unit in targets)
            {
                int coverBonus = spell.BurstFeet > 0 ? AreaCoverBonus(target.Position, unit, spell.Save, caster) : 0;
                parts.Add(ApplySave(unit, spell.Save, dc, amount, coverBonus));
            }
            return $"{caster.Name} rzuca {spell.Name} (DC {dc}, ranga {rank}): {string.Join("; ", parts)}.";
        }

        // Przy efekcie obszarowym linia biegnie od punktu początkowego, a premię do Reflex daje dopiero standardowa zasłona (+2) albo większa (+4).
        private int AreaCoverBonus(GridPos origin, Combatant unit, SaveType save, Combatant attacker = null)
        {
            CoverLevel level = EffectiveCover(origin, unit, attacker, false);
            return save == SaveType.Reflex && level >= CoverLevel.Standard ? CoverBonus(level) : 0;
        }

        private static string ApplySave(Combatant unit, SaveType save, int dc, int amount, int coverBonus = 0)
        {
            Check.Result roll = Check.Roll(unit.SaveBonus(save) + coverBonus, dc);
            int taken = Healing.HalvedOrScaled(amount, roll.Degree);
            if (taken > 0)
                unit.Health.TakeDamage(taken, roll.Degree == DegreeOfSuccess.CriticalFailure);
            string cover = coverBonus > 0 ? $" (zasłona +{coverBonus})" : "";
            return $"{unit.Name} {DegreeName(roll.Degree)}{cover}, obrażenia: {taken}";
        }

        private string CastHeal(PlayerCombatant caster, Spell spell, int rank, Combatant target)
        {
            Dice.DiceSize die = caster.Core.HasFeat(FeatList.HealingHands) ? Dice.DiceSize.D10 : spell.Die;

            if (target.IsUndead)
            {
                int damage = SpellSlots.RollEffect(spell, rank, false, die);
                return $"{caster.Name} rzuca {spell.Name}: {ApplySave(target, SaveType.Fortitude, caster.Core.ComputeSpellDc(caster.ClassStats), damage)}.";
            }

            int amount = SpellSlots.RollEffect(spell, rank, true, die);
            target.Health.HealDamage(amount);
            string text = $"{caster.Name} leczy {target.Name} o {amount} HP.";
            if (!caster.Core.HasFeat(FeatList.CommunalHealing))
                return text;

            // Communal Healing: gracz nie wybiera drugiej osoby, dostaje ją najbardziej potrzebujący w zasięgu
            Combatant second = _order
                .Where(c => c != target && c.Side == caster.Side && !c.IsUndead && !c.Health.IsDead && c.Health.CurrentHp < c.Health.MaxHp
                    && BattleGrid.DistanceFeet(caster.Position, c.Position) <= spell.RangeFeet
                    && (c == caster || Grid.HasLineOfSight(caster.Position, c.Position)))
                .OrderBy(c => (double)c.Health.CurrentHp / c.Health.MaxHp)
                .FirstOrDefault();
            if (second == null)
                return text;
            second.Health.HealDamage(rank);
            return $"{text} Communal Healing: {second.Name} +{rank} HP.";
        }

        private ActionResult Done(string message)
        {
            Write(message);
            return new ActionResult(true, message);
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
