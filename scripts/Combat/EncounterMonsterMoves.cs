using System;
using System.Collections.Generic;
using System.Linq;
using Tracefinder.Character;
using Tracefinder.Gameplay;
using Tracefinder.Items;

namespace Tracefinder.Combat
{
    // Zdolności potworów z Monster Core związane z ruchem i obroną: połykanie, tratowanie, skok z ciosem i reakcje na trafienie
    public partial class Encounter
    {
        public const string SwallowName = "Swallow Whole";
        // Nadziany na róg trzyma się bez dalszych akcji potwora
        private const int HeldForGood = 1000;
        private const int LungeFeet = 20;
        private const int CroakFeet = 30;

        // ---------- połknięcie ----------

        // Połkniętego odcina od reszty walki ciało potwora: sięga tylko jego i współtowarzyszy niedoli
        private static bool Separated(Combatant from, Combatant to)
        {
            return from.SwallowedBy != to.SwallowedBy && to != from.SwallowedBy;
        }

        // W środku da się walczyć tylko bez broni albo lekką bronią
        private static bool FitsInside(StrikeOption strike)
        {
            return strike.Weapon.Category == WeaponCategory.Unarmed || strike.Weapon.IsLight;
        }

        public string SwallowRefusal(bool free = false)
        {
            if (Current is not MonsterCombatant { Statblock.Swallow: { } swallow } monster)
                return "Ta jednostka nikogo nie połknie.";
            if (monster.Held is not { IsOut: false } held)
                return "Najpierw trzeba kogoś pochwycić.";
            if (held.Size > swallow.Size)
                return "Cel jest za duży, żeby go połknąć.";
            if (monster.Swallowed.Any(s => s.Size == swallow.Size))
                return "W środku nie ma już miejsca.";
            return free || monster.Actions.CanUseMainAction(1) ? null : "Za mało akcji.";
        }

        // Atletyka przeciw Refleksowi pochwyconego. free: Fast Swallow, reakcja zaraz po chwycie.
        public ActionResult UseSwallow(bool free = false)
        {
            if (SwallowRefusal(free) is string refusal)
                return new ActionResult(false, refusal);
            MonsterCombatant monster = (MonsterCombatant)Current;
            Combatant prey = monster.Held;
            if (free)
                monster.Actions.UseReaction();
            else
                monster.Actions.UseMainAction(1);
            int bonus = monster.AthleticsBonus + AttackRules.MultipleAttackPenalty(monster.Actions.AttacksThisTurn, false);
            RegisterAttack(monster);
            Check.Result roll = Check.Roll(bonus, 10 + prey.SaveBonus(SaveType.Reflex));
            string extras = "";
            if (roll.Degree >= DegreeOfSuccess.Success)
            {
                prey.BreakHold();
                prey.EnterBelly(monster);
                ActiveEffect inside = new() { Name = SwallowName, Source = monster, End = EffectEnd.Never };
                inside.Conditions[Condition.Slowed] = 1;
                prey.AddEffect(inside);
                extras = $" Obrażenia: {Digest(monster, prey)}.";
            }
            ActionResult result = Done(ManeuverSummary(monster, "połyka", prey, roll, bonus, extras));
            AfterAttack();
            return result;
        }

        private int Digest(MonsterCombatant monster, Combatant prey)
        {
            return DealDamage(monster, prey, monster.Statblock.Swallow.Damage.Select(d => new DamagePart(DiceFormula.Roll(d.Formula), d.Type)).ToList());
        }

        // Koniec tury połkniętego
        private void DigestSwallowed(Combatant unit)
        {
            if (unit.SwallowedBy is not MonsterCombatant { IsOut: false } monster)
                return;
            Write($"{unit.Name} w brzuchu {monster.Name}: {Digest(monster, unit)} obrażeń.");
            ReportFallen();
        }

        private void Disgorge(Combatant unit)
        {
            if (unit.SwallowedBy is not { } monster)
                return;
            unit.LeaveBelly();
            if (NearestFree(monster.Position) is GridPos free)
                unit.Position = free;
        }

        // Uproszczenie: z martwego potwora połknięci wychodzą od razu, bez rozcinania go trzema akcjami
        private void FreeFromFallen(Combatant fallen)
        {
            foreach (Combatant unit in fallen.Swallowed.ToList())
            {
                Disgorge(unit);
                Write($"{unit.Name} wydostaje się z ciała: {fallen.Name}.");
            }
        }

        // Rupture: dość duże obrażenia kłute albo cięte od jednego ciosu lub zaklęcia rozcinają potwora
        private void TryRupture(Combatant target, int cutting)
        {
            if (target is not MonsterCombatant { Statblock.Swallow: { } swallow } || target.Swallowed.Count == 0 || cutting < swallow.Rupture)
                return;
            foreach (Combatant unit in target.Swallowed.ToList())
            {
                Disgorge(unit);
                Write($"{target.Name} zostaje rozcięty: {unit.Name} wydostaje się na zewnątrz.");
            }
        }

        // ---------- tratowanie ----------

        // Najkrótsza droga przez kolejnych najbliższych wrogów do wolnego pola, w granicach podwójnej szybkości
        public (List<GridPos> Path, List<Combatant> Victims) PlanTrample()
        {
            (List<GridPos>, List<Combatant>) none = (new List<GridPos>(), new List<Combatant>());
            if (Current is not MonsterCombatant { Statblock.Trample: { } trample } monster || monster.IsProne || monster.CannotMove || !monster.Actions.CanUseMainAction(3))
                return none;

            bool CanTrample(Combatant unit) => CanAttack(monster, unit) && unit.Size <= trample.Size;
            bool Blocked(GridPos pos) => IsFoeAt(monster, pos) && !CanTrample(UnitAt(pos));
            Func<GridPos, MovePath> Legs(GridPos from, int feet, bool exit) =>
                Movement.PathsFrom(Grid, from, feet, Blocked, pos => exit && IsOtherAt(monster, pos), TerrainFor(monster), monster.Width);

            int budget = 2 * monster.SpeedFeet;
            GridPos at = monster.Position;
            List<GridPos> path = [at];
            List<GridPos> best = null;
            List<Combatant> left = _order.Where(CanTrample).ToList();
            Func<GridPos, MovePath> toPrey = Legs(at, budget, false);
            while (left.Count > 0)
            {
                Combatant next = left.OrderBy(o => FeetFrom(monster, at, o)).First();
                left.Remove(next);
                if (path.Any(p => next.Overlaps(p, monster.Width)))
                    continue;
                // Duży stwór może nadepnąć ofiarę którymkolwiek ze swoich pól
                MovePath leg = BattleGrid.Square(new GridPos(next.Position.X - monster.Width + 1, next.Position.Y - monster.Width + 1), monster.Width)
                    .Select(toPrey).Where(p => p != null).OrderBy(p => p.CostFeet).FirstOrDefault();
                if (leg == null)
                    continue;
                GridPos over = leg.Squares[^1];
                MovePath exit = null;
                Func<GridPos, MovePath> toExit = Legs(over, budget - leg.CostFeet, true);
                foreach (GridPos free in Around(over, monster.Width).Where(p => p != monster.Position && CanStand(monster, p)))
                {
                    if (toExit(free) is { } way && (exit == null || way.CostFeet < exit.CostFeet))
                        exit = way;
                }
                if (exit == null)
                    continue;
                path.AddRange(leg.Squares.Skip(1));
                best = [.. path, .. exit.Squares.Skip(1)];
                budget -= leg.CostFeet;
                at = over;
                toPrey = Legs(at, budget, false);
            }
            return best == null ? none : (best, _order.Where(o => CanTrample(o) && best.Any(p => o.Overlaps(p, monster.Width))).ToList());
        }

        private IEnumerable<GridPos> Around(GridPos center, int steps = 1)
        {
            for (int x = center.X - steps; x <= center.X + steps; x++)
            {
                for (int y = center.Y - steps; y <= center.Y + steps; y++)
                {
                    GridPos pos = new(x, y);
                    if (pos != center && Grid.InBounds(pos))
                        yield return pos;
                }
            }
        }

        public ActionResult UseTrample()
        {
            if (CheckCanAct(3) is ActionResult refused)
                return refused;
            (List<GridPos> path, List<Combatant> victims) = PlanTrample();
            if (victims.Count == 0)
                return new ActionResult(false, "Nie ma kogo stratować.");
            MonsterCombatant monster = (MonsterCombatant)Current;
            (_, string strikeName, int dc) = monster.Statblock.Trample;
            StrikeOption strike = monster.Strikes.First(s => s.Name.Equals(strikeName, StringComparison.OrdinalIgnoreCase));
            monster.Actions.UseMainAction(3);
            monster.Memory.LastAction = "Trample";
            ActsHostile(monster);
            HashSet<Combatant> trampled = new();
            List<string> texts = new();
            string stopped = MoveAlong(monster, path, false, victim =>
            {
                if (!victims.Contains(victim) || !trampled.Add(victim))
                    return;
                DegreeOfSuccess degree = AbilitySave(monster, victim, SaveType.Reflex, dc).Degree;
                double part = BasicMultiplier(degree);
                List<DamagePart> parts = [new DamagePart((int)(Damage.Roll(strike.Weapon, monster.DamageBonus(strike, false), DegreeOfSuccess.Success) * part), strike.DamageTypeOr(strike.Weapon.DamageType))];
                parts.AddRange(strike.Monster.Extra.Where(e => !e.Persistent).Select(e => new DamagePart((int)(DiceFormula.Roll(e.Formula) * part), e.Type)));
                texts.Add($"{victim.Name} {DegreeName(degree)}, obrażenia: {DealDamage(monster, victim, parts)}");
            });
            ActionResult result = Done($"{monster.Name} tratuje (DC {dc}): {(texts.Count > 0 ? string.Join("; ", texts) : "nikogo")}.{(stopped == null ? "" : " " + stopped)}");
            AfterAttack();
            return result;
        }

        // ---------- ruch z ciosem ----------

        // Najbliższe miejsce, z którego szarża sięgnie celu
        private (string Refusal, GridPos Landing, List<StrikeOption> Strikes) PlanCharge(Combatant foe)
        {
            (string, GridPos, List<StrikeOption>) No(string why) => (why, default, null);
            if (Current is not MonsterCombatant monster || monster.Knack("impaling-charge") == null && monster.Knack("pounce") == null)
                return No("Ta jednostka nie zna szarży.");
            bool impaling = monster.Knack("impaling-charge") != null;
            if (CheckCanAct(impaling ? 2 : 1) is ActionResult refused)
                return No(refused.Message);
            if (impaling && monster.Held != null)
                return No("Na rogu już ktoś jest.");

            List<StrikeOption> strikes = monster.Strikes.Where(s => s.Weapon.Kind == WeaponKind.Melee && (!impaling || s.Name == "Horn")).ToList();
            GridPos? landing = null;
            int cheapest = int.MaxValue;
            foreach ((GridPos pos, int feet) in StrideTargets())
            {
                int distance = FeetFrom(monster, pos, foe);
                if (feet < cheapest && BattleGrid.Square(pos, monster.Width).Any(p => Grid.HasLineOfSight(p, foe)) && strikes.Any(s => distance <= AttackRules.MeleeReachFeet(s.Weapon)))
                    (landing, cheapest) = (pos, feet);
            }
            return landing is GridPos place ? (null, place, strikes) : No("Cel jest za daleko na szarżę.");
        }

        public string ChargeRefusal(Combatant foe) => PlanCharge(foe).Refusal;

        // Pounce (1 akcja) albo Impaling Charge (2 akcje): Stride i cios na końcu
        public ActionResult UseCharge(Combatant foe)
        {
            (string refusal, GridPos destination, List<StrikeOption> strikes) = PlanCharge(foe);
            if (refusal != null)
                return new ActionResult(false, refusal);
            MonsterCombatant monster = (MonsterCombatant)Current;
            bool impaling = monster.Knack("impaling-charge") != null;
            int cost = impaling ? 2 : 1;
            MovePath path = PathFor(monster, monster.SpeedFeet, destination);
            string name = impaling ? "Impaling Charge" : "Pounce";
            monster.Actions.UseMainAction(cost);
            monster.Memory.LastAction = name;
            string stopped = MoveAlong(monster, path.Squares, false);
            StrikeOption strike = strikes.Where(s => StrikeReach(monster, foe, s).Refusal == null).OrderByDescending(s => ExpectedDamage(monster, foe, s, false)).FirstOrDefault();
            if (monster.IsOut || foe.IsOut || strike == null || State != EncounterState.InProgress)
            {
                ActionResult moved = Done(stopped ?? $"{monster.Name}: {name}, ale cel jest poza zasięgiem.");
                AfterAttack();
                return moved;
            }
            StrikeResult hit = MakeStrike(monster, foe, strike, StrikeSpec.Plain);
            string extra = $" ({name})";
            if (impaling && hit.Hit && !foe.IsOut)
            {
                monster.Hold(foe, false);
                foe.HoldTurnsLeft = HeldForGood;
                extra += $" {foe.Name} jest nadziany na róg.";
            }
            return FinishStrike(monster, hit, extra);
        }

        // Gallop (2 akcje, +10 stóp) i Speed Surge (1 akcja, trzy razy na dzień): dwa ruchy
        public string DashRefusal()
        {
            if (Current is not MonsterCombatant monster || monster.IsProne || monster.CannotMove)
                return "Ta jednostka nie może się rozpędzić.";
            return CanSurge(monster) || monster.Knack("gallop") != null ? null : "Ta jednostka nie umie się rozpędzić.";
        }

        private static bool CanSurge(MonsterCombatant monster) => monster.Knack("speed-surge") != null && monster.Uses("speed-surge") < 3;

        public ActionResult UseDash()
        {
            if (DashRefusal() is string refusal)
                return new ActionResult(false, refusal);
            MonsterCombatant monster = (MonsterCombatant)Current;
            bool surge = CanSurge(monster);
            int cost = surge ? 1 : 2;
            if (CheckCanAct(cost) is ActionResult refused)
                return refused;
            monster.Actions.UseMainAction(cost);
            monster.Actions.GrantFreeMoves(2);
            if (surge)
                monster.Use("speed-surge");
            else
                AddModifier(monster, monster, "Gallop", EffectEnd.TargetTurnEnd, 1, "speed", 10, "circumstance");
            return Done($"{monster.Name} się rozpędza: dwa ruchy.");
        }

        // Lunging Bite: paszcza sięga na 20 stóp, 2 akcje
        public ActionResult UseLungingBite(Combatant foe)
        {
            if (Current is not MonsterCombatant monster || monster.Knack("lunging-bite") == null)
                return new ActionResult(false, "Ta jednostka tego nie umie.");
            if (CheckCanAct(2) is ActionResult refused)
                return refused;
            StrikeOption jaws = monster.Strikes.FirstOrDefault(s => s.Name == "Jaws");
            if (jaws == null || !CanAttack(monster, foe) || BattleGrid.DistanceFeet(monster, foe) > LungeFeet || !Grid.HasLineOfSight(monster, foe))
                return new ActionResult(false, "Cel jest poza zasięgiem.");
            monster.Actions.UseMainAction(2);
            return FinishStrike(monster, MakeStrike(monster, foe, jaws, StrikeSpec.Plain), " (Lunging Bite)");
        }

        // Thrash: po jednym ciosie w każdego w zasięgu, z tą samą karą MAP. Paszcza, żądło i ogon uderzają najwyżej raz.
        private List<(Combatant Foe, StrikeOption Strike)> PlanThrash()
        {
            List<(Combatant, StrikeOption)> plan = new();
            if (Current is not MonsterCombatant monster || monster.Knack("thrash") == null || !monster.Actions.CanUseMainAction(2))
                return plan;
            HashSet<StrikeOption> used = new();
            foreach (Combatant foe in _order.Where(o => CanAttack(monster, o)))
            {
                StrikeOption strike = monster.Strikes.Where(s => s.Weapon.Kind == WeaponKind.Melee && !used.Contains(s) && StrikeReach(monster, foe, s) is { Refusal: null, Thrown: false })
                    .OrderByDescending(s => ExpectedDamage(monster, foe, s, false)).FirstOrDefault();
                if (strike == null)
                    continue;
                if (strike.Name is not ("Body" or "Leg"))
                    used.Add(strike);
                plan.Add((foe, strike));
            }
            return plan;
        }

        public int ThrashTargets() => PlanThrash().Count;

        public ActionResult UseThrash()
        {
            if (CheckCanAct(2) is ActionResult refused)
                return refused;
            List<(Combatant Foe, StrikeOption Strike)> plan = PlanThrash();
            if (plan.Count == 0)
                return new ActionResult(false, "Nikogo nie ma w zasięgu.");
            MonsterCombatant monster = (MonsterCombatant)Current;
            monster.Actions.UseMainAction(2);
            StrikeSpec spec = new() { AttacksBefore = monster.Actions.AttacksThisTurn, AttackModifier = monster.Knack("thrash").Value };
            ActionResult last = null;
            foreach ((Combatant foe, StrikeOption strike) in plan)
            {
                if (State != EncounterState.InProgress || monster.IsOut)
                    break;
                if (!foe.IsOut && StrikeReach(monster, foe, strike).Refusal == null)
                    last = FinishStrike(monster, MakeStrike(monster, foe, strike, spec), " (Thrash)");
            }
            return last ?? new ActionResult(true, "");
        }

        // Terrifying Croak: raz na walkę, strach 1 bez udanego testu Will
        public string CroakRefusal()
        {
            if (Current is not MonsterCombatant monster || monster.Knack("terrifying-croak") == null || monster.Uses("terrifying-croak") > 0)
                return "Ta jednostka już nikogo nie wystraszy.";
            if (!monster.Actions.CanUseMainAction(1))
                return "Za mało akcji.";
            return CroakTargets(monster).Any() ? null : "Nikt tego nie usłyszy.";
        }

        private IEnumerable<Combatant> CroakTargets(MonsterCombatant monster)
        {
            return _order.Where(o => o.Side != monster.Side && !o.IsOut && !Separated(monster, o) && !o.Has(Condition.Frightened) && !o.IsImmune("mental") && BattleGrid.DistanceFeet(o, monster) <= CroakFeet);
        }

        public ActionResult UseCroak()
        {
            if (CroakRefusal() is string refusal)
                return new ActionResult(false, refusal);
            MonsterCombatant monster = (MonsterCombatant)Current;
            int dc = monster.Knack("terrifying-croak").Value;
            monster.Actions.UseMainAction(1);
            monster.Use("terrifying-croak");
            List<string> texts = new();
            foreach (Combatant unit in CroakTargets(monster).ToList())
            {
                DegreeOfSuccess degree = AbilitySave(monster, unit, SaveType.Will, dc, false, "fear", "mental", "emotion", "auditory").Degree;
                if (degree < DegreeOfSuccess.Success)
                    Inflict(unit, Condition.Frightened, 1);
                texts.Add($"{unit.Name} {DegreeName(degree)}");
            }
            return Done($"{monster.Name}: Terrifying Croak (DC {dc}): {string.Join("; ", texts)}.");
        }

        // ---------- obrona ----------

        // Reakcje, po których trafienie staje się słabsze
        private Check.Result SoftenCritical(Combatant target, Check.Result roll, ref string extras)
        {
            if (roll.Degree != DegreeOfSuccess.CriticalSuccess || target is not MonsterCombatant monster || monster.Knack("resilient-form") is not int dc || !CanReact(monster, evenRestrained: true))
                return roll;
            monster.Actions.UseReaction();
            if (Dice.Roll(Dice.DiceSize.D20, 1) < dc)
            {
                extras += " Resilient Form zawodzi.";
                return roll;
            }
            extras += " Resilient Form: zwykłe trafienie.";
            return roll with { Degree = DegreeOfSuccess.Success };
        }

        // Scintillating Defense: ukrycie wobec tego ataku, czyli płaski test DC 5
        private static bool Scintillates(Combatant target, ref string extras)
        {
            if (target is not MonsterCombatant monster || monster.Knack("scintillating-defense") == null)
                return false;
            monster.Actions.UseReaction();
            bool missed = Dice.Roll(Dice.DiceSize.D20, 1) < 5;
            extras += missed ? $" Blask łusek myli cios ({target.Name})." : " Blask łusek nie pomaga.";
            return missed;
        }

        // Divine Deflection: odporność na wszystko przeciw trafieniu krytycznemu
        private static List<DamagePart> DeflectCritical(Combatant target, List<DamagePart> parts, bool critical, ref string extras)
        {
            if (!critical || target is not MonsterCombatant monster || monster.Knack("divine-deflection") is not int resistance || !CanReact(monster, evenRestrained: true))
                return parts;
            monster.Actions.UseReaction();
            extras += " Divine Deflection osłabia cios.";
            return parts.Select(p => p with { Amount = Math.Max(p.Amount - resistance, 0) }).ToList();
        }

        // Hell's Sting: krytyczny cios wręcz boli też atakującego
        private string StingBack(Combatant attacker, Combatant target)
        {
            if (target is not MonsterCombatant { IsOut: false, Statblock.Sting: { Formula: not null } sting } monster || attacker.IsOut || !CanReact(monster, evenRestrained: true))
                return "";
            monster.Actions.UseReaction();
            DegreeOfSuccess degree = AbilitySave(monster, attacker, SaveType.Will, sting.Dc, false, "mental").Degree;
            int dealt = DealDamage(monster, attacker, (int)(DiceFormula.Roll(sting.Formula) * BasicMultiplier(degree)), "mental");
            return $" Hell's Sting: {attacker.Name} {DegreeName(degree)}, obrażenia: {dealt}.";
        }

        // Sinful Bite: paszcza grzechu budzi mdłości
        private string SinfulBite(MonsterCombatant monster, Combatant target)
        {
            DegreeOfSuccess degree = AbilitySave(monster, target, SaveType.Will, monster.Knack("sinful-bite").Value, false, "mental").Degree;
            if (degree == DegreeOfSuccess.CriticalSuccess)
                return "";
            Inflict(target, Condition.Sickened, degree == DegreeOfSuccess.Success ? 1 : 2);
            if (degree == DegreeOfSuccess.CriticalFailure)
                Afflict(target, monster, "Sinful Bite", Condition.Enfeebled, 2, EffectEnd.SourceTurnStart, 10);
            return $" Sinful Bite: mdłości {target.LingeringValue(Condition.Sickened)}.";
        }

        // Formation: +1 do AC i rzutów obronnych przy co najmniej dwóch sąsiednich sojusznikach
        private void RefreshFormations()
        {
            foreach (MonsterCombatant monster in _order.OfType<MonsterCombatant>().Where(m => m.Knack("formation") != null))
            {
                bool closed = !monster.IsOut && _order.Count(o => o != monster && !o.IsOut && o.Side == monster.Side && BattleGrid.DistanceFeet(o, monster) <= 5) >= 2;
                bool has = monster.Effects.Any(e => e.Name == "Formation");
                if (closed == has)
                    continue;
                if (!closed)
                {
                    RemoveWhere(monster, e => e.Name == "Formation");
                    continue;
                }
                ActiveEffect ranks = new() { Name = "Formation", Source = monster, End = EffectEnd.Never };
                ranks.Modifiers.Add(new EffectModifier("mod", ["ac", "saves"], 1, "circumstance"));
                monster.AddEffect(ranks);
            }
        }
    }
}
