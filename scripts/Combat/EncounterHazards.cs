using System;
using System.Collections.Generic;
using System.Linq;
using Tracefinder.Character;
using Tracefinder.Gameplay;
using Tracefinder.Items;

namespace Tracefinder.Combat
{
    // Pułapka, nawiedzenie albo zagrożenie środowiska na mapie walki
    public sealed class Hazard
    {
        public HazardData Data { get; init; }
        public MonsterCombatant Body { get; init; }
        public GridPos Position { get => Body.Position; internal set => Body.Position = value; }
        // Drużyna wie o zagrożeniu; potwory znają je od początku
        public bool Found { get; internal set; }
        public bool Disabled { get; internal set; }
        public bool Fired { get; internal set; }
        public int Successes { get; internal set; }
        // Złożone zagrożenie działa co rundę, dopóki ktoś go nie rozbroi
        public bool Running { get; internal set; }
        internal Combatant SetBy { get; set; } // kto postawił pułapkę; druga strona o niej nie wie
        internal int ReadyRound { get; set; }
        internal bool Struck { get; set; }
        internal HashSet<Combatant> Inside { get; } = new();
        internal (Combatant Unit, int LastRound) Summoned { get; set; }
        public HashSet<GridPos> Cells { get; } = new();

        public int Width => Data.Effect?.Width ?? 1;
        public string Name => Data.Name;
        public bool IsNear(Combatant unit, int feet) => BattleGrid.DistanceFeet(Position, Width, unit.Position, unit.Width) <= feet;
    }

    // Zagrożenia z GM Core: wykrywanie, uruchamianie, rozbrajanie i niszczenie. Źródła: AoN Rules ID 2846, 2852, 2853
    public partial class Encounter
    {
        private const int HazardSeekFeet = 30;
        private const int SummonedLevel = 1;

        private readonly List<Hazard> _hazards = new();

        public IReadOnlyList<Hazard> Hazards => _hazards;

        public Hazard HazardAt(GridPos pos) => _hazards.FirstOrDefault(h => BattleGrid.Square(h.Position, h.Width).Contains(pos)) ?? _hazards.FirstOrDefault(h => h.Cells.Contains(pos));

        // Null, gdy zagrożenie się tu nie mieści
        public Hazard PlaceHazard(HazardData data, GridPos pos, bool found = false)
        {
            if (!HazardFits(data, pos))
                return null;
            Hazard hazard = new() { Data = data, Found = found, Body = new MonsterCombatant(data.ToStatblock(), pos, data.Name) { HasActed = true } };
            _hazards.Add(hazard);
            SettleHazard(hazard);
            CombatantsChanged?.Invoke();
            return hazard;
        }

        public bool HazardFits(HazardData data, GridPos pos) => BattleGrid.Square(pos, data.Effect?.Width ?? 1).All(p => Grid.InBounds(p) && Grid.IsPassable(p));

        // Pola wyzwalania liczą się raz na położenie; kto już na nich stoi, nie uruchamia zagrożenia
        private void SettleHazard(Hazard hazard)
        {
            hazard.Cells.Clear();
            List<GridPos> own = BattleGrid.Square(hazard.Position, hazard.Width).ToList();
            int feet = hazard.Data.Effect?.TriggerFeet ?? 0;
            hazard.Cells.UnionWith(Grid.AllCells().Where(p => !Grid.IsSolid(p) && own.Any(o => o == p || BattleGrid.DistanceFeet(o, p) <= feet && Grid.HasLineOfSight(o, p))));
            hazard.Inside.Clear();
            hazard.Inside.UnionWith(_order.Where(c => c.IsIn(hazard.Cells)));
        }

        // ---------- wykrywanie ----------

        // Uproszczenie: przed walką cała drużyna szukała zagrożeń (Search), więc każdy z wymaganą rangą rzuca raz
        private void SpotHazards()
        {
            foreach (Hazard hazard in _hazards)
                SettleHazard(hazard);
            foreach (Hazard hazard in _hazards.Where(h => !h.Found))
            {
                if (_order.OfType<PlayerCombatant>().FirstOrDefault(p => !p.IsOut && CanNotice(p, hazard) && Check.Roll(p.Perception + TrapFinding(p), hazard.Data.StealthDc).Degree >= DegreeOfSuccess.Success) is not PlayerCombatant scout)
                    continue;
                hazard.Found = true;
                Write($"{scout.Name} zauważa zagrożenie: {hazard.Name}.");
            }
        }

        private static bool CanNotice(PlayerCombatant unit, Hazard hazard) => unit.Core.StatRank(unit.ClassStats, ProficiencyStat.Perception) >= hazard.Data.StealthRank;

        private List<string> SeekHazards(Combatant unit, int natural)
        {
            List<string> found = new();
            if (unit is not PlayerCombatant player)
                return found;
            foreach (Hazard hazard in _hazards.Where(h => !h.Found && CanNotice(player, h) && h.IsNear(unit, HazardSeekFeet) && Grid.HasLineOfSight(unit, h.Position)))
            {
                if (Check.Evaluate(natural, natural + unit.Perception + TrapFinding(unit), hazard.Data.StealthDc).Degree < DegreeOfSuccess.Success)
                    continue;
                hazard.Found = true;
                found.Add(hazard.Name);
            }
            return found;
        }

        // ---------- ruch ----------

        private static bool IsArmed(Hazard hazard) => hazard.Data.Works && !hazard.Disabled && (!hazard.Fired || hazard.Data.Effect.Recharge != 0 || hazard.Running);

        private bool Threatens(Hazard hazard, Combatant unit)
        {
            HazardEffect effect = hazard.Data.Effect;
            return !unit.Knows("Ultimate Skirmisher") && !(effect.UpToMedium > 0 && unit.Width > 1) && !(hazard.SetBy != null && unit.Flies) && !(effect.GroundOnly > 0 && unit.Flies) && !(effect.LivingOnly > 0 && unit.IsUndead);
        }

        // Pola, na które ta jednostka świadomie nie wejdzie, jeśli ma inną drogę
        private HashSet<GridPos> HazardsAvoidedBy(Combatant unit)
        {
            HashSet<GridPos> cells = new();
            foreach (Hazard hazard in _hazards.Where(h => (h.Found && unit.Side == Side.Party || unit.Side == Side.Enemies && h.SetBy?.Side != Side.Party) && IsArmed(h) && !h.Inside.Contains(unit) && Threatens(h, unit)))
                cells.UnionWith(hazard.Cells);
            return cells;
        }

        public bool IsRisky(Combatant unit, GridPos pos) => _hazards.Count > 0 && HazardsAvoidedBy(unit) is { Count: > 0 } cells && BattleGrid.Square(pos, unit.Width).Any(cells.Contains);

        // Dla AI: pola osiągalne bez wchodzenia w znane zagrożenia; avoided to pola do ominięcia
        internal Dictionary<GridPos, int> SafeStrideTargets(out HashSet<GridPos> avoided)
        {
            Combatant unit = Current;
            HashSet<GridPos> cells = avoided = _hazards.Count == 0 || unit == null ? new() : HazardsAvoidedBy(unit);
            if (cells.Count == 0 || unit.IsProne || unit.CannotMove)
                return StrideTargets();
            return Movement.Reachable(Grid, unit.Position, unit.SpeedFeet, pos => IsFoeAt(unit, pos) || cells.Contains(pos), pos => IsOtherAt(unit, pos), TerrainFor(unit), unit.Width);
        }

        private MovePath SafePathFor(Combatant unit, int feet, GridPos destination)
        {
            if (_hazards.Count == 0)
                return null;
            HashSet<GridPos> cells = HazardsAvoidedBy(unit);
            if (cells.Count == 0)
                return null;
            cells.ExceptWith(BattleGrid.Square(destination, unit.Width));
            return Movement.CheapestPath(Grid, unit.Position, feet, destination, pos => IsFoeAt(unit, pos) || cells.Contains(pos), pos => IsOtherAt(unit, pos), TerrainFor(unit), unit.Width);
        }

        // Zwraca true, gdy zagrożenie zatrzymało jednostkę w miejscu
        private bool EnterHazards(Combatant unit)
        {
            if (_hazards.Count == 0 || State != EncounterState.InProgress)
                return false;
            bool stopped = false;
            foreach (Hazard hazard in _hazards.ToList())
            {
                bool inside = unit.SwallowedBy == null && unit.IsIn(hazard.Cells);
                bool entered = inside && !hazard.Inside.Contains(unit);
                if (!inside)
                    hazard.Inside.Remove(unit);
                else
                    hazard.Inside.Add(unit);
                if (!entered || unit.IsOut || !CanFire(hazard, unit))
                    continue;
                bool wasProne = unit.IsProne;
                GridPos at = unit.Position;
                FireHazard(hazard, unit);
                stopped |= unit.CannotMove || unit.IsProne && !wasProne || unit.Position != at;
            }
            return stopped;
        }

        // Aury, które ranią też na początku tury
        private void StartTurnInHazards(Combatant unit)
        {
            foreach (Hazard hazard in _hazards.Where(h => h.Data.Effect?.AlsoAtTurnStart > 0 && !unit.IsOut && unit.IsIn(h.Cells) && CanFire(h, unit)).ToList())
                FireHazard(hazard, unit);
        }

        private bool CanFire(Hazard hazard, Combatant unit) => IsArmed(hazard) && !hazard.Running && Round >= hazard.ReadyRound && Threatens(hazard, unit);

        // ---------- działanie ----------

        private void FireHazard(Hazard hazard, Combatant victim)
        {
            HazardEffect effect = hazard.Data.Effect;
            hazard.Found = true;
            hazard.Fired = true;
            if (effect.Recharge > 0)
                hazard.ReadyRound = Round + effect.Recharge + 1;
            hazard.Running = effect.Routine != null;
            Write($"{hazard.Name}: zagrożenie się uruchamia{(victim == null ? "" : $" ({victim.Name})")}.");
            if (effect.SummonsLevel > 0)
                SummonFromHazard(hazard);
            else
                ApplyHazard(hazard, effect, victim);
        }

        // Savior Spike pomaga złapać się krawędzi zapadni
        private string SaveInHazard(Hazard hazard, Cast cast, Combatant target)
        {
            if (!hazard.Name.Contains("Pit") || Trigger(target, "spike") is not Talisman spike)
                return SpellSave(cast, target);
            return WithCharm(new Charm(target, spike.Values[0], Lifts: true), () => SpellSave(cast, target));
        }

        private void ApplyHazard(Hazard hazard, HazardEffect effect, Combatant victim)
        {
            GridPos center = effect.CenteredOnVictim > 0 && victim != null ? victim.Position : hazard.Position;
            int width = effect.CenteredOnVictim > 0 && victim != null ? victim.Width : hazard.Width;
            List<Combatant> targets = effect.AreaFeet > 0
                ? _order.Where(c => !c.IsOut && c.SwallowedBy == null && BattleGrid.DistanceFeet(center, width, c.Position, c.Width) <= effect.AreaFeet && (c.Covers(center) || Grid.HasLineOfSight(c, center))).ToList()
                : victim != null && (effect.ReachFeet == 0 || hazard.IsNear(victim, effect.ReachFeet)) ? [victim] : [];
            Cast cast = effect.Save == null ? null : new Cast
            {
                Caster = hazard.Body, Spell = effect.Save, Rank = Math.Max((hazard.Data.Level + 1) / 2, 1), Actions = 1, Point = center, Dc = effect.Dc, InArea = effect.AreaFeet > 0
            };
            foreach (Combatant target in targets.Where(t => Threatens(hazard, t)))
            {
                if (State != EncounterState.InProgress)
                    return;
                if (effect.Damage != null)
                    Write($"{hazard.Name}: {target.Name} traci {DealDamage(hazard.Body, target, DiceFormula.Roll(effect.Damage[0]), effect.Damage[1])} HP.");
                for (int i = 0; i < effect.Strikes && !target.IsOut; i++)
                {
                    StrikeResult hit = MakeStrike(hazard.Body, target, hazard.Body.Strikes[0], new StrikeSpec { IsReaction = true, CountsForPenalty = false, AttacksBefore = 0, SeesConcealed = true });
                    Write(hit.Summary);
                    if (!hit.Hit || target.IsOut)
                        continue;
                    if (effect.PushFeet > 0)
                        PushAway(hazard.Body, target, effect.PushFeet);
                    if (cast != null && (effect.OnHit == 1 || effect.OnHit == 2 && hit.Critical))
                        Write($"{hazard.Name} (DC {effect.Dc}): {SaveInHazard(hazard, cast, target)}.");
                }
                if (cast != null && effect.OnHit == 0)
                    Write($"{hazard.Name} (DC {effect.Dc}): {SaveInHazard(hazard, cast, target)}.");
            }
            ReportFallen();
        }

        // Rutyna. Uproszczenie: złożone zagrożenie nie rzuca na inicjatywę, tylko działa na początku każdej rundy
        private void RunHazards()
        {
            foreach (Hazard hazard in _hazards.ToList())
            {
                // Czas trwania skutków liczy się turami źródła, a zagrożenie nie ma tury
                ExpireAtSourceStart(hazard.Body);
                if (hazard.Summoned.Unit is { IsOut: false } guest && Round > hazard.Summoned.LastRound)
                    BanishSummoned(hazard);
                if (!hazard.Running || hazard.Disabled || State != EncounterState.InProgress)
                    continue;
                HazardEffect routine = hazard.Data.Effect.Routine;
                for (int step = 0; step < routine.Steps; step++)
                {
                    if (step > 0 && routine.MoveFeet > 0)
                        MoveHazard(hazard, routine.MoveFeet);
                    ApplyHazard(hazard, routine, null);
                }
            }
        }

        private void MoveHazard(Hazard hazard, int feet)
        {
            (int dx, int dy) = new[] { (1, 0), (-1, 0), (0, 1), (0, -1) }[Dice.Roll(Dice.DiceSize.D4, 1) - 1];
            for (int i = 0; i < feet / BattleGrid.FeetPerSquare; i++)
            {
                GridPos next = new(hazard.Position.X + dx, hazard.Position.Y + dy);
                if (!HazardFits(hazard.Data, next) || UnitAt(next) != null)
                    break;
                hazard.Position = next;
            }
            SettleHazard(hazard);
            Write($"{hazard.Name} przesuwa się.");
        }

        private void SummonFromHazard(Hazard hazard)
        {
            List<MonsterData> choices = MonsterList.All.Where(m => m.Level == SummonedLevel && m.FightsOnLand && m.Strikes.Count > 0 && m.Rarity == "common").ToList();
            Statblock statblock = MonsterList.StatblockOf(choices[Dice.Roll(choices.Count, 1) - 1]);
            if (Join(statblock, Side.Enemies, hazard.Position) is not MonsterCombatant guest)
                return;
            int rounds = Dice.Roll(Dice.DiceSize.D6, 2);
            hazard.Summoned = (guest, Round + rounds);
            guest.GivesNoExperience = true;
            Write($"{hazard.Name} przywołuje: {guest.Name}, rundy: {rounds} (inicjatywa {guest.Initiative}).");
        }

        private void BanishSummoned(Hazard hazard)
        {
            Combatant guest = hazard.Summoned.Unit;
            hazard.Summoned = default;
            if (guest == null || guest.IsOut || !_order.Contains(guest) || _order[_turnIndex] == guest)
                return;
            FreeFromFallen(guest);
            Dismiss(guest);
            Write($"{guest.Name} znika.");
        }

        // ---------- rozbrajanie i niszczenie ----------

        private void DisableHazard(Hazard hazard, string how)
        {
            hazard.Disabled = true;
            hazard.Running = false;
            Write($"{hazard.Name}: {how}.");
            BanishSummoned(hazard);
            CombatantsChanged?.Invoke();
        }

        private IEnumerable<Hazard> KnownHazards => _hazards.Where(h => h.Found && !h.Disabled && h.Data.Works);

        // Najlepsza z dopuszczonych umiejętności, do której wystarcza ranga
        private static (HazardDisable Way, int Bonus)? BestDisable(Hazard hazard, PlayerCombatant unit)
        {
            return hazard.Data.Disables.Where(d => unit.Core.GetSkillRank(d.Skill, unit.ClassStats) >= d.Rank)
                .Select(d => ((HazardDisable Way, int Bonus)?)(d, SkillOf(unit, d.Skill))).OrderByDescending(d => d.Value.Bonus - d.Value.Way.Dc).FirstOrDefault();
        }

        private string DisableRefusal(Combatant unit)
        {
            if (unit is not PlayerCombatant player)
                return "Tylko postać umie rozbrajać zagrożenia.";
            List<Hazard> near = KnownHazards.Where(h => CanTouch(unit, h)).ToList();
            if (near.Count == 0)
                return "Obok nie ma wykrytego zagrożenia.";
            return near.Any(h => BestDisable(h, player) != null) ? null : $"Brakuje wyszkolenia: {string.Join(", ", near[0].Data.Disables.Select(d => $"{d.Skill} ({d.Rank})"))}.";
        }

        // Rozbraja się z brzegu obszaru, nie wchodząc na niego
        private static bool CanTouch(Combatant unit, Hazard hazard) => hazard.Cells.Any(p => BattleGrid.DistanceFeet(unit, p) <= AttackRules.DefaultMeleeReachFeet);

        private IEnumerable<GridPos> DisableCells(Combatant unit)
        {
            return unit is PlayerCombatant player ? KnownHazards.Where(h => CanTouch(unit, h) && BestDisable(h, player) != null).SelectMany(h => h.Cells).Distinct() : [];
        }

        private ActionResult DisableDevice(ActionContext c)
        {
            PlayerCombatant player = c.Player;
            Hazard hazard = KnownHazards.First(h => h.Cells.Contains(c.Point) && CanTouch(player, h) && BestDisable(h, player) != null);
            (HazardDisable way, int bonus) = BestDisable(hazard, player).Value;
            Check.Result roll = Check.Roll(bonus, way.Dc);
            // Krytyczny sukces liczy się za dwa, a krytyczna porażka uruchamia zagrożenie
            hazard.Successes += roll.Degree switch { DegreeOfSuccess.CriticalSuccess => 2, DegreeOfSuccess.Success => 1, _ => 0 };
            ActionResult result = Done($"{player.Name} rozbraja {hazard.Name} ({way.Skill}): {RollText(roll, bonus)}. Sukcesy: {Math.Min(hazard.Successes, hazard.Data.DisableSuccesses)} z {hazard.Data.DisableSuccesses}.");
            if (hazard.Successes >= hazard.Data.DisableSuccesses)
                DisableHazard(hazard, "rozbrojone");
            else if (roll.Degree == DegreeOfSuccess.CriticalFailure && CanFire(hazard, player))
                FireHazard(hazard, player);
            return result;
        }

        private IEnumerable<GridPos> SmashCells(ActionContext c)
        {
            return c.Strike == null ? [] : KnownHazards.Where(h => h.Data.CanBeBroken && StrikeRefusal(c.Unit, h.Body, c.Strike) == null).SelectMany(h => BattleGrid.Square(h.Position, h.Width)).Distinct();
        }

        // Trafienie uruchamia zagrożenie, chyba że je psuje (połowa HP) albo niszczy
        private ActionResult SmashHazard(ActionContext c)
        {
            Hazard hazard = KnownHazards.First(h => h.Data.CanBeBroken && BattleGrid.Square(h.Position, h.Width).Contains(c.Point) && StrikeRefusal(c.Unit, h.Body, c.Strike) == null);
            StrikeResult hit = MakeStrike(c.Unit, hazard.Body, c.Strike, StrikeSpec.Plain);
            ActionResult result = FinishStrike(c.Unit, hit);
            int hp = hazard.Body.Health.CurrentHp;
            if (hp * 2 <= hazard.Data.MaxHp)
                DisableHazard(hazard, hp <= 0 ? "zniszczone" : "zepsute");
            else if (hit.Hit)
                StruckHazard(hazard, c.Unit);
            return result;
        }

        private void StruckHazard(Hazard hazard, Combatant unit)
        {
            if (hazard.Data.Effect.WhenStruck is HazardEffect burst)
            {
                if (hazard.Struck)
                    return;
                hazard.Struck = true;
                ApplyHazard(hazard, burst, unit);
            }
            else if (CanFire(hazard, unit))
            {
                // Zagrożenie działa na swoje miejsce, więc kto bije z daleka, sam nie obrywa
                FireHazard(hazard, unit.IsIn(hazard.Cells) || hazard.IsNear(unit, 5) ? unit : null);
            }
        }

        private int HazardExperience(int partyLevel)
        {
            return _hazards.Where(h => h.Found && (h.Fired || h.Disabled)).Sum(h => Rewards.HazardExperienceFor(partyLevel, h.Data.Level, h.Data.IsComplex));
        }

        private static CombatAction[] HazardActions() =>
        [
            new()
            {
                Name = "Disable a Device", Cost = 2, Group = ActionGroup.Skill, Target = ActionTarget.Cell, OnHazard = true, Manipulate = true,
                Summary = "Rozbrajasz wykryte zagrożenie obok. Krytyczny sukces liczy się za dwa, a krytyczna porażka je uruchamia.",
                Refusal = c => c.Encounter.DisableRefusal(c.Unit), Cells = c => c.Encounter.DisableCells(c.Unit), Run = c => c.Encounter.DisableDevice(c)
            },
            new()
            {
                Name = "Smash Hazard", Group = ActionGroup.Basic, Target = ActionTarget.Cell, OnHazard = true, Need = StrikeNeed.Any,
                Summary = "Strike w wykryte zagrożenie. Połowa HP je psuje, ale słabsze trafienie zwykle uruchamia.",
                Refusal = c => c.Encounter.SmashCells(c).Any() ? null : "Żadnego zagrożenia nie da się teraz uderzyć.", Cells = c => c.Encounter.SmashCells(c), Run = c => c.Encounter.SmashHazard(c)
            }
        ];

        // ---------- GM ----------

        public ActionResult GmPlaceHazard(HazardData data, GridPos pos, bool found)
        {
            if (State != EncounterState.InProgress)
                return GmRefusal("Starcie nie trwa.");
            if (PlaceHazard(data, pos, found) == null)
                return GmRefusal($"{data.Name} się tam nie mieści.");
            // Dziennik widzą gracze, więc ukryte zagrożenie zostaje tylko w komunikacie panelu
            return found ? GmDone($"Na mapie jest teraz {data.Name}.") : new ActionResult(true, $"Ukryte na mapie: {data.Name} (DC {data.StealthDc}).");
        }

        public ActionResult GmRevealHazard(Hazard hazard)
        {
            hazard.Found = true;
            return GmDone($"Drużyna widzi zagrożenie: {hazard.Name}.");
        }

        public ActionResult GmRemoveHazard(Hazard hazard)
        {
            BanishSummoned(hazard);
            _hazards.Remove(hazard);
            CombatantsChanged?.Invoke();
            return hazard.Found ? GmDone($"{hazard.Name} znika z mapy.") : new ActionResult(true, $"Usunięte: {hazard.Name}.");
        }

        // Uruchamia zagrożenie na wskazanej jednostce, także rozbrojone i zużyte
        public ActionResult GmFireHazard(Hazard hazard, Combatant victim)
        {
            if (State != EncounterState.InProgress || victim.IsOut)
                return GmRefusal("Wskaż przytomną jednostkę.");
            if (!hazard.Data.Works)
            {
                hazard.Found = true;
                return GmDone($"{hazard.Name} się uruchamia ({victim.Name}). Skutki rozstrzyga GM.");
            }
            hazard.Disabled = false;
            FireHazard(hazard, victim);
            AfterAttack();
            return new ActionResult(true, $"{hazard.Name}: uruchomione.");
        }
    }
}
