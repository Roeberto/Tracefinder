using System;
using System.Collections.Generic;
using System.Linq;
using Tracefinder.Character;
using Tracefinder.Gameplay;
using Tracefinder.Items;

namespace Tracefinder.Combat
{
    // Zwierzęcy towarzysze: rozkazy, wsparcie i manewry gatunków. Źródło: Archives of Nethys, Player Core s. 206-211.
    public partial class Encounter
    {
        // Zwierzę wykonujące rozkaz; na ten czas jest obecną jednostką zamiast właściciela
        private CompanionCombatant _commanded;

        private const string SupportName = "Support";
        private const string LatchName = "Krokodyl";
        private const string BleedDazzleName = "Ptak";

        public CompanionCombatant CompanionOf(Combatant owner) => _order.OfType<CompanionCombatant>().FirstOrDefault(p => p.Owner == owner);

        // ---------- katalog ----------

        private static CombatAction[] CompanionActions() =>
        [
            Order("Command: Attack", "Zwierzę ma dwie akcje: podchodzi do wskazanego wroga i go gryzie.", 1, (c, pet) => c.Encounter.SendCompanion(pet, c.Target)),
            Order("Companion's Cry", "Rozkaz za dwie akcje: zwierzę ma trzy i atakuje wskazanego wroga.", 2, (c, pet) => c.Encounter.SendCompanion(pet, c.Target), requires: "Companion's Cry"),
            Order("Command: Support", "Zwierzę podchodzi do wroga i do początku twojej następnej tury pomaga ci w atakach. Skutek zależy od gatunku.", 1, (c, pet) => c.Encounter.SupportOwner(pet, c.Target)),
            Order("Command: Maneuver", "Zwierzę używa manewru swojego gatunku na wskazanym wrogu. Od etapu zwinnego albo dzikiego.", 1, (c, pet) => c.Encounter.PerformManeuver(pet, c.Target),
                refusal: (c, pet) => pet.Companion.IsAdvanced ? null : "Zwierzę zna manewr dopiero od etapu zwinnego albo dzikiego."),
            new CombatAction
            {
                Name = "Command: Move", Group = ActionGroup.Class, Target = ActionTarget.Cell, Concentrate = true, Available = HasCompanion,
                Summary = "Zwierzę przechodzi na wskazane pole, a drugą akcją gryzie wroga, jeśli ma go w zasięgu.",
                Refusal = c => c.Encounter.CommandRefusal(c), Cells = c => c.Encounter.CompanionCells(c.Unit),
                Run = c => c.Encounter.Command(c, 2, pet => c.Encounter.MoveCompanion(pet, c.Point))
            }
        ];

        private static bool HasCompanion(Combatant unit) => unit is PlayerCombatant { HasCompanion: true };

        private static CombatAction Order(string name, string summary, int cost, Action<ActionContext, CompanionCombatant> run, string requires = null, Func<ActionContext, CompanionCombatant, string> refusal = null)
        {
            return new CombatAction
            {
                Name = name, Requires = requires, Group = ActionGroup.Class, Cost = cost, Target = ActionTarget.Enemy, RangeFeet = 1000, Concentrate = true, Available = HasCompanion,
                Summary = requires == null ? summary : FeatList.Summaries[requires],
                Refusal = c => c.Encounter.CommandRefusal(c) ?? refusal?.Invoke(c, c.Encounter.CompanionOf(c.Unit)),
                Run = c => c.Encounter.Command(c, cost + 1, pet => run(c, pet))
            };
        }

        // ---------- wejście do walki i tura ----------

        private void BringCompanions()
        {
            foreach (PlayerCombatant owner in _order.OfType<PlayerCombatant>().Where(p => p.HasCompanion && !p.Core.CompanionDown).ToList())
            {
                CompanionCombatant pet = new(owner.Companion, owner, owner.Position);
                Fit(pet);
                if (NearestFree(owner.Position, pet) is not GridPos place)
                    continue;
                pet.Position = place;
                _order.Insert(_order.IndexOf(owner) + 1, pet);
            }
        }

        // Zwierzę działa zaraz po właścicielu, więc nie rzuca na inicjatywę
        private void SeatCompanions()
        {
            foreach (CompanionCombatant pet in _order.OfType<CompanionCombatant>().ToList())
            {
                _order.Remove(pet);
                pet.Initiative = pet.Owner.Initiative;
                _order.Insert(_order.IndexOf(pet.Owner) + 1, pet);
            }
        }

        // Bez rozkazu młode zwierzę czeka, a dojrzałe wykonuje jedną akcję
        private static bool ActsOnItsOwn(CompanionCombatant pet)
        {
            bool free = !pet.WasCommanded && pet.Companion.Stage >= CompanionStage.Mature;
            pet.WasCommanded = false;
            pet.Actions.UseMainAction(free ? Math.Max(pet.Actions.MainActions - 1, 0) : ActionTracker.MaxMainAction);
            return free && pet.Actions.MainActions > 0;
        }

        // unit: kto ma się tam zmieścić; domyślnie ktoś na jedno pole
        private GridPos? NearestFree(GridPos from, Combatant unit = null)
        {
            GridPos? best = null;
            (int, int) bestRank = default;
            for (int x = 0; x < Grid.Width; x++)
            {
                for (int y = 0; y < Grid.Height; y++)
                {
                    GridPos pos = new(x, y);
                    if (unit == null ? !Grid.IsPassable(pos) || UnitAt(pos) != null : !CanStand(unit, pos))
                        continue;
                    // Pole za ścianą tylko wtedy, gdy nie ma innego
                    (int, int) rank = (Grid.HasLineOfSight(from, pos) ? 0 : 1, BattleGrid.DistanceFeet(pos, from));
                    if (best == null || rank.CompareTo(bestRank) < 0)
                        (best, bestRank) = (pos, rank);
                }
            }
            return best;
        }

        // ---------- rozkazy ----------

        private string CommandRefusal(ActionContext c)
        {
            CompanionCombatant pet = CompanionOf(c.Unit);
            return pet == null || pet.IsOut ? "Zwierzę nie może teraz walczyć."
                : pet.WasCommanded ? "Zwierzę wykonało już rozkaz w tej turze."
                : pet.IsHelpless ? "Zwierzę nie może teraz działać." : null;
        }

        private ActionResult Command(ActionContext c, int actions, Action<CompanionCombatant> order)
        {
            CompanionCombatant pet = CompanionOf(c.Unit);
            ActionResult result = Done($"{c.Unit.Name} wydaje rozkaz: {pet.Name}.");
            pet.WasCommanded = true;
            pet.Memory.StartTurn();
            pet.StartTurn();
            pet.Actions.ResetTurn();
            int lost = Math.Max(pet.ConditionValue(Condition.Slowed), pet.LingeringValue(Condition.Stunned));
            pet.Actions.UseMainAction(ActionTracker.MaxMainAction - Math.Max(actions - lost, 0));
            _commanded = pet;
            try
            {
                order(pet);
            }
            finally
            {
                _commanded = null;
            }
            return result;
        }

        private bool PetActs(CompanionCombatant pet) => State == EncounterState.InProgress && !pet.IsOut && pet.Actions.MainActions > 0;

        private void SendCompanion(CompanionCombatant pet, Combatant target)
        {
            pet.Memory.Ordered = target;
            for (int i = 0; i < 6 && PetActs(pet); i++)
            {
                if (!CloseIn(pet, target) && !EnemyAi.TakeAction(this))
                    break;
            }
            pet.Memory.Ordered = null;
        }

        // Podchodzi do celu, najchętniej na pole, z którego flankuje z kimś z drużyny. False, gdy nie było ruchu.
        private bool CloseIn(CompanionCombatant pet, Combatant target)
        {
            if (target.IsOut || pet.IsPacified || pet.Has(Condition.Fleeing) || InPetReach(pet, target))
                return false;
            GridPos[] near = StrideTargets().Where(t => BattleGrid.DistanceFeet(t.Key, target) <= 5)
                .OrderBy(t => IsFlankedFrom(t.Key, pet, target) ? 0 : 1).ThenBy(t => t.Value).Select(t => t.Key).ToArray();
            return near.Length > 0 && Stride(near[0]).Success;
        }

        private static bool InPetReach(Combatant pet, Combatant target) => BattleGrid.DistanceFeet(pet, target) <= 5;

        // Zwierzę zbliża się tak długo, jak ma akcje, i zostawia tyle, ile potrzeba na resztę rozkazu
        private bool Approach(CompanionCombatant pet, Combatant target, int keep)
        {
            pet.Memory.Ordered = target;
            for (int i = 0; i < 4 && PetActs(pet) && !target.IsOut && pet.Actions.MainActions > keep && (pet.IsProne || !InPetReach(pet, target)); i++)
            {
                if (!CloseIn(pet, target) && !EnemyAi.TakeAction(this))
                    break;
            }
            pet.Memory.Ordered = null;
            return PetActs(pet) && !target.IsOut && InPetReach(pet, target) && pet.Actions.MainActions >= keep;
        }

        private IEnumerable<GridPos> CompanionCells(Combatant owner)
        {
            CompanionCombatant pet = CompanionOf(owner);
            if (pet == null || pet.IsOut)
                return [];
            CompanionCombatant before = _commanded;
            _commanded = pet;
            List<GridPos> cells = StrideTargets().Keys.SelectMany(p => BattleGrid.Square(p, pet.Width)).Where(p => !pet.Covers(p)).Distinct().ToList();
            _commanded = before;
            return cells;
        }

        private void MoveCompanion(CompanionCombatant pet, GridPos point)
        {
            Stride(AnchorFor(pet, point));
            Combatant foe = _order.Where(o => CanAttack(pet, o) && InPetReach(pet, o)).OrderBy(o => o.Health.CurrentHp).FirstOrDefault();
            if (foe != null && PetActs(pet))
                SendCompanion(pet, foe);
        }

        // ---------- wsparcie ----------

        private void SupportOwner(CompanionCombatant pet, Combatant target)
        {
            if (!Approach(pet, target, 1))
            {
                Write($"{pet.Name} nie zdążył podejść, żeby pomóc.");
                return;
            }
            pet.Actions.UseMainAction(1);
            pet.Owner.AddEffect(new ActiveEffect { Name = SupportName, Source = pet.Owner, End = EffectEnd.SourceTurnStart, Turns = 1, Modifiers = { new EffectModifier("support", [], 1) } });
            Write($"{pet.Name} pomaga: {pet.Owner.Name}. {pet.Companion.Type.Support}");
        }

        // Zwierzę, które teraz wspiera tę postać i ma cel w zasięgu
        private CompanionCombatant SupporterAgainst(Combatant owner, Combatant target)
        {
            return owner.HasModifier("support") && CompanionOf(owner) is { IsOut: false } pet && InPetReach(pet, target) ? pet : null;
        }

        private string SupportAfterHit(Combatant attacker, Combatant target, StrikeOption strike, bool critical, bool melee)
        {
            if (SupporterAgainst(attacker, target) is not CompanionCombatant pet)
                return "";
            int dice = pet.Companion.SupportDice;
            string Hurt(int amount, string type) => target.IsOut ? "" : $" {pet.Name}: {DealDamage(pet, target, amount, type)} ({DamageTypes.DisplayName(type)}).";
            void Slow(int feet, EffectEnd end, int turns) => target.AddEffect(new ActiveEffect { Name = pet.Name, Source = attacker, End = end, Turns = turns, Modifiers = { new EffectModifier("mod", ["speed"], -feet, "status") } });
            switch (pet.Companion.Type.Key)
            {
                case "horse" when melee && attacker.Memory.LastAction == "Stride" && attacker.Memory.MovedFeet >= 10 && BattleGrid.DistanceFeet(pet, attacker) <= 5:
                    return Hurt(2 * DiceOf(strike), DamageTypeName(strike));
                case "riding-drake":
                    return Hurt(Dice.Roll(4, dice), "fire");
                case "bear":
                    return Hurt(Dice.Roll(8, dice), "slashing");
                case "ape" when !target.IsImmune("mental"):
                    Inflict(target, Condition.Frightened, 1);
                    return $" {pet.Name} straszy cel.";
                case "arboreal-sapling":
                    Slow(5, EffectEnd.SourceTurnStart, 1);
                    return $" {pet.Name} oplata nogi celu.";
                case "wolf":
                    Slow(critical ? 10 : 5, EffectEnd.SourceTurnStart, 10);
                    return $" {pet.Name} spowalnia cel.";
                case "badger":
                    target.AddEffect(new ActiveEffect { Name = pet.Name, Source = attacker, End = EffectEnd.Never, Modifiers = { new EffectModifier("nostep", [], CellCode(target.Position)) } });
                    return $" {pet.Name} podkopuje cel.";
                case "bat":
                    AddModifier(target, attacker, pet.Name, EffectEnd.SourceTurnStart, 1, "attack", -1, "circumstance");
                    return $" {pet.Name} przeszkadza celowi.";
                case "bird":
                    Bleed(target, $"{dice}d4", "bleed");
                    if (target.Persistent.ContainsKey("bleed"))
                        Afflict(target, attacker, BleedDazzleName, Condition.Dazzled, 1, EffectEnd.Never, 0);
                    return $" {pet.Name} dziobie cel po oczach.";
                case "boar":
                    Bleed(target, $"{dice}d6", "bleed");
                    return $" {pet.Name} rozdziera ranę.";
                case "scorpion":
                    Bleed(target, $"{dice}d6", "poison");
                    return $" {pet.Name} zatruwa ranę.";
                case "cat":
                    Afflict(target, attacker, pet.Name, Condition.OffGuard, 1, EffectEnd.SourceTurnEnd, UntilNextTurnEnd(attacker));
                    return $" {pet.Name} wytrąca cel z równowagi.";
                case "crocodile" when !_order.Any(o => o.Effects.Any(e => e.Source == attacker && e.Name == LatchName)):
                    target.AddEffect(new ActiveEffect { Name = LatchName, Source = attacker, End = EffectEnd.SourceTurnEnd, Turns = UntilNextTurnEnd(attacker), Modifiers = { new EffectModifier("latch", [], 1) } });
                    return $" {pet.Name} wczepia się w cel.";
                default:
                    return "";
            }
        }

        private static string DamageTypeName(StrikeOption strike) => strike.DamageTypeOr(strike.Carried?.CurrentDamageType ?? strike.Weapon.DamageType);

        private static int CellCode(GridPos pos) => pos.X * 1000 + pos.Y + 1;

        // Borsuk: Step wraca dopiero po ruszeniu się z podkopanego pola
        private static bool IsUndermined(Combatant unit)
        {
            RemoveWhere(unit, e => e.Modifiers.Any(m => m.Kind == "nostep" && m.Value != CellCode(unit.Position)));
            return unit.HasModifier("nostep");
        }

        private void DragLatched(Combatant mover)
        {
            foreach (ActiveEffect latch in mover.Effects.Where(e => e.Name == LatchName).ToList())
            {
                if (CompanionOf(latch.Source) is { IsOut: false, IsHeld: false } pet && !InPetReach(pet, mover) && NearestFree(mover.Position, pet) is GridPos place)
                {
                    pet.Position = place;
                    Write($"{pet.Name} nie puszcza: {mover.Name}.");
                }
            }
        }

        // Side by Side i raptor pozwalają flankować bez stania naprzeciwko
        private bool CompanionFlanks(Combatant attacker, Combatant target)
        {
            CompanionCombatant pet = attacker as CompanionCombatant ?? CompanionOf(attacker);
            if (pet == null || pet.IsOut || pet.Owner.IsOut)
                return false;
            Combatant owner = pet.Owner;
            if ((owner.Knows("Side by Side (Druid)") || owner.Knows("Side by Side (Ranger)")) && InPetReach(pet, target) && InPetReach(owner, target))
                return true;
            if (pet.Companion.Type.Key != "dromaeosaur" || !owner.HasModifier("support") || attacker != owner || !InPetReach(owner, target))
                return false;
            GridPos opposite = MirrorCell(owner, target);
            return Grid.InBounds(opposite) && Grid.IsPassable(opposite) && UnitAt(opposite) == null && BattleGrid.DistanceFeet(pet, opposite) <= 10;
        }

        // Wąż: wróg w jego splotach nie reaguje na działania właściciela
        private bool IsCoiled(Combatant foe, Combatant mover)
        {
            return foe.Level <= mover.Level && SupporterAgainst(mover, foe) is { Companion.Type.Key: "snake" };
        }

        // ---------- obrażenia zwierzęcia ----------

        private static int CompanionDamage(CompanionCombatant pet, Combatant target, StrikeOption strike, ref string extras)
        {
            int bonus = pet.HasModifier("badgerrage") ? strike.Name == "jaws" ? 4 : 2 : 0;
            if (pet.Memory.Prey != target || !pet.Knows("Precision"))
                return bonus;
            int hits = pet.Memory.PreyHits++;
            int dice = hits == 0 ? 1 + Steps(pet.Level, 11, 19)
                : !pet.Knows("Masterful Hunter (Precision)") ? 0
                : hits == 1 ? 1 + Steps(pet.Level, 19) : hits == 2 ? Steps(pet.Level, 19) : 0;
            if (dice == 0)
                return bonus;
            extras += " Precision.";
            return bonus + Dice.Roll(Dice.DiceSize.D8, dice);
        }

        // ---------- manewry gatunków ----------

        private StrikeResult PetStrike(CompanionCombatant pet, Combatant target, string name, StrikeSpec spec = null, int cost = 1)
        {
            StrikeOption strike = pet.Strikes.First(s => s.Name == name);
            if (StrikeRefusal(pet, target, strike) != null)
                return null;
            pet.Actions.UseMainAction(cost);
            StrikeResult result = MakeStrike(pet, target, strike, spec ?? StrikeSpec.Plain);
            FinishStrike(pet, result);
            return result;
        }

        private void PerformManeuver(CompanionCombatant pet, Combatant target)
        {
            Write($"{pet.Name}: {pet.Companion.Type.Maneuver}.");
            switch (pet.Companion.Type.Key)
            {
                case "horse":
                    RushTo(pet, target, 2 * (pet.SpeedFeet + 10), 2);
                    break;
                case "riding-drake":
                    if (ReadyBurst(out GridPos aim) is MonsterBurst burst)
                        UseBurst(burst, aim);
                    break;
                case "ape":
                    Frighten(pet, target);
                    break;
                case "arboreal-sapling":
                    PetStrike(pet, target, "rock");
                    break;
                case "badger" when !pet.HasModifier("badgerrage"):
                    pet.Actions.UseMainAction(1);
                    pet.AddEffect(new ActiveEffect
                    {
                        Name = "Badger Rage", Source = pet, End = EffectEnd.SourceTurnStart, Turns = 10,
                        Modifiers = { new EffectModifier("badgerrage", [], 1), new EffectModifier("mod", ["ac"], -1) }
                    });
                    break;
                case "bat" when Approach(pet, target, 2):
                    ThrashWings(pet, target);
                    break;
                case "bear" when Approach(pet, target, 1):
                    if (PetStrike(pet, target, "claw") is { Hit: true } && PetActs(pet) && !target.IsOut && PetStrike(pet, target, "claw") is { Hit: true })
                        Seize(pet, target);
                    break;
                case "bird":
                    Flyby(pet, target);
                    break;
                case "boar":
                    int ran = RushTo(pet, target, 2 * pet.SpeedFeet, 2);
                    if (ran >= 0 && !pet.IsOut)
                        PetStrike(pet, target, "tusk", new StrikeSpec { AttackModifier = ran >= 20 ? 2 : 0 }, 0);
                    break;
                case "cat":
                    if (RushTo(pet, target, pet.SpeedFeet, 1) >= 0 && !pet.IsOut)
                        PetStrike(pet, target, "jaws", null, 0);
                    break;
                case "crocodile" when Approach(pet, target, 1):
                    if (pet.Held != target)
                        Grapple(target);
                    if (PetActs(pet) && pet.Held == target && PetStrike(pet, target, "jaws", new StrikeSpec { AttackModifier = 2 }) is { } bite)
                    {
                        if (bite.Hit)
                            target.IsProne = true;
                        else
                            target.BreakHold();
                    }
                    break;
                case "dromaeosaur":
                    if (RushTo(pet, target, 10, 1, safe: true) >= 0)
                        PetStrike(pet, target, "jaws", null, 0);
                    break;
                case "scorpion" when Approach(pet, target, 2):
                    if (PetStrike(pet, target, "pincer") is { Hit: true } && !target.IsOut && !pet.IsOut)
                    {
                        Seize(pet, target);
                        PetStrike(pet, target, "stinger");
                    }
                    break;
                case "snake" when Approach(pet, target, 1):
                    if (pet.Held != target)
                        Grapple(target);
                    if (PetActs(pet) && pet.Held == target)
                        UseConstrict();
                    break;
                case "wolf" when Approach(pet, target, 1):
                    if (PetStrike(pet, target, "jaws") is { Hit: true } && PetActs(pet) && !target.IsOut)
                    {
                        pet.Actions.UseMainAction(1);
                        target.IsProne = true;
                        Write($"{pet.Name} powala: {target.Name}.");
                    }
                    break;
            }
            // Akcje, których manewr nie zużył, idą na zwykły atak
            if (PetActs(pet))
                SendCompanion(pet, target);
        }

        private void Seize(CompanionCombatant pet, Combatant target)
        {
            if (target.IsOut)
                return;
            pet.Hold(target, false);
            Write($"{pet.Name} trzyma: {target.Name}.");
        }

        // Bieg pod cel za podaną liczbę akcji. Zwraca przebyte stopy, 0 gdy zwierzę już stoi obok, a -1 gdy nie dotarło.
        private int RushTo(CompanionCombatant pet, Combatant target, int feet, int cost, bool safe = false)
        {
            if (pet.Actions.MainActions < cost)
                return -1;
            if (InPetReach(pet, target))
            {
                pet.Actions.UseMainAction(cost);
                return 0;
            }
            if (pet.IsProne || pet.CannotMove || PathNextTo(pet, target, feet) is not MovePath path)
                return -1;
            pet.Actions.UseMainAction(cost);
            Write(MoveAlong(pet, path.Squares, safe) ?? $"{pet.Name} biegnie {path.CostFeet} stóp.");
            RefreshAreas();
            return !pet.IsOut && InPetReach(pet, target) ? path.CostFeet : -1;
        }

        private void Flyby(CompanionCombatant pet, Combatant target)
        {
            GridPos start = pet.Position;
            if (RushTo(pet, target, pet.SpeedFeet / 2, 2) <= 0)
                return;
            PetStrike(pet, target, "talon", null, 0);
            if (pet.IsOut || pet.CannotMove || State != EncounterState.InProgress)
                return;
            MovePath back = PathFor(pet, pet.SpeedFeet / 2, start);
            if (back != null)
                Write(MoveAlong(pet, back.Squares, false) ?? $"{pet.Name} odlatuje.");
        }

        private void ThrashWings(CompanionCombatant pet, Combatant target)
        {
            int before = pet.Actions.AttacksThisTurn;
            pet.Actions.UseMainAction(2);
            foreach (Combatant foe in _order.Where(o => CanAttack(pet, o) && InPetReach(pet, o)).OrderBy(o => o == target ? 0 : 1).Take(3).ToList())
            {
                if (pet.IsOut || State != EncounterState.InProgress)
                    return;
                PetStrike(pet, foe, "wing", new StrikeSpec { AttacksBefore = before }, 0);
            }
        }

        private void Frighten(CompanionCombatant pet, Combatant target)
        {
            if (BattleGrid.DistanceFeet(pet, target) > 30 && !CloseIn(pet, target) || !PetActs(pet) || BattleGrid.DistanceFeet(pet, target) > 30)
                return;
            pet.Actions.UseMainAction(1);
            int bonus = pet.Companion.Intimidation;
            Check.Result roll = Check.Roll(bonus, 10 + target.SaveBonus(SaveType.Will, "mental"));
            string text = $"{pet.Name} zastrasza {target.Name}: {RollText(roll, bonus)}.";
            if (roll.Degree >= DegreeOfSuccess.Success && !target.IsImmune("mental"))
            {
                int fear = roll.Degree == DegreeOfSuccess.CriticalSuccess ? 2 : 1;
                Inflict(target, Condition.Frightened, fear);
                target.AddEffect(new ActiveEffect { Name = "Frightening Display", Source = pet, End = EffectEnd.TargetTurnEnd, Turns = fear, OffGuardTo = pet });
            }
            Write(text);
        }
    }
}
