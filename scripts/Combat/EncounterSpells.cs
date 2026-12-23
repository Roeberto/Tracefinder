using System;
using System.Collections.Generic;
using System.Linq;
using Tracefinder.Character;
using Tracefinder.Gameplay;
using Tracefinder.Items;
using Tracefinder.World;

namespace Tracefinder.Combat
{
    // Rzucanie zaklęć. Większość działa wprost z danych (obrażenia, rzuty, stany, premie, strefy), a wyjątki mają własne skrypty.
    public partial class Encounter
    {
        private readonly List<SustainedSpell> _sustained = new();
        public IReadOnlyList<SustainedSpell> Sustained => _sustained;

        // Wszystko o jednym rzuceniu zaklęcia. Obrażenia są rzucane raz dla wszystkich celów.
        private sealed class Cast
        {
            public Combatant Caster { get; init; }
            public int? Rebuttal { get; set; } // premia z Divine Rebuttal, wspólna dla wszystkich celów
            public bool Castigating { get; set; } // cel przeciwnej strony: obrażenia ducha
            // Rdzeń postaci; potwory rzucają tylko zaklęcia, które go nie potrzebują
            public PlayerCombatant Hero => Caster as PlayerCombatant;
            public Consumable Item { get; init; }
            public Spell Spell { get; init; }
            public int Rank { get; init; }
            public int Actions { get; init; }
            public string Choice { get; init; }
            public GridPos Point { get; init; }
            public int Attack { get; init; }
            public int Dc { get; init; }
            public bool InArea { get; set; }
            public SpellZone Zone { get; init; }
            public int LargestHit { get; set; }
            public Check.Result Struck { get; init; } // zaklęcie z broni: rozstrzygnął je już rzut ataku
            public bool Reflected { get; set; }
            public bool LastSaveCritical { get; set; }
            public int Potency { get; init; } // Sorcerous Potency albo mędrzec z Meddling Futures
            public string FusedType { get; set; } // Energy Fusion
            public int FusedAmount { get; set; }
            private readonly HashSet<Combatant> _surged = new();
            private readonly Dictionary<string, int> _rolled = new();

            // Każda istota dostaje dodatek tylko raz na zaklęcie
            public int Surge(Combatant unit) => Potency + FusedAmount > 0 && _surged.Add(unit) ? Potency + FusedAmount : 0;

            public int Value(string formula) => DiceFormula.Roll(formula, Rank, Caster.Level);

            public int RollOnce(SpellDamage part)
            {
                if (!_rolled.TryGetValue(part.Formula, out int amount))
                {
                    amount = Value(part.Formula) + (part.AddsModifier > 0 && Hero != null ? Hero.Core.AbilityModifier(Spellcasting.Ability(Hero.Core, Hero.ClassStats)) : 0);
                    _rolled[part.Formula] = amount;
                }
                return amount;
            }

            public string DamageType(SpellDamage part) => part.Type == "@choice" ? Choice : part.Type;
        }

        // ---------- zasięg i cele ----------

        public int SpellRange(Spell spell, int? rank = null, int? actions = null)
        {
            int cost = actions ?? spell.Actions;
            int range = spell.RangeAt(rank ?? DefaultRank(spell), cost);
            if (range > 0 && Current?.Memory.LastAction == ReachShape)
                return range + 30;
            // Reach Spell to dodatkowa akcja, więc działa tylko wtedy, gdy na nią starcza
            bool spare = range > 0 && Current is PlayerCombatant && Current.Actions.CanUseMainAction(cost + 1);
            if (!spare)
                return range;
            PlayerCombatant player = (PlayerCombatant)Current;
            if (player.Core.HasFeat(FeatList.ReachSpell))
                return range + 30;
            // Spell Delivery: za dodatkową akcję chowaniec zanosi zaklęcie dotykowe do celu
            return range <= 5 ? Math.Max(range, Familiar.DeliveryFeet(player.Core, player.ClassStats)) : range;
        }

        private int DefaultRank(Spell spell)
        {
            return Current is PlayerCombatant player ? Math.Max(player.Core.CastingRank(spell, player.ClassStats), Math.Max(spell.DataRank, 1)) : Math.Max(spell.DataRank, 1);
        }

        // Zaklęcia, które działają na samego rzucającego albo na obszar wokół niego, nie potrzebują celu
        public static bool NeedsTarget(Spell spell, int rank, int actions)
        {
            if (spell.TeleportFeet > 0)
                return true;
            SpellArea area = spell.AreaAt(rank, actions);
            if (area != null)
                return area.Shape != "emanation";
            return spell.Summons != null || spell.Who is not ("self" or "none");
        }

        // Zaklęcie można skierować na dowolne pole, nie tylko na jednostkę
        public static bool TargetsPoint(Spell spell, int rank, int actions)
        {
            return spell.TeleportFeet > 0 || spell.Summons != null || spell.AreaAt(rank, actions) is { } area && area.Shape != "emanation";
        }

        public string SpellTargetRefusal(Spell spell, Combatant target, int? rank = null, int? actions = null)
        {
            Combatant caster = Current;
            int cost = actions ?? spell.Actions;
            int castRank = rank ?? DefaultRank(spell);
            if (TargetsPoint(spell, castRank, cost))
                return SpellPointRefusal(spell, AimCell(target), rank, actions);
            if (!NeedsTarget(spell, castRank, cost))
                return target == caster ? null : "To zaklęcie działa na rzucającego albo na obszar wokół niego.";

            if (Separated(caster, target))
                return "Między wami jest ciało potwora.";
            bool rescues = spell.Heals || spell.Script is "stabilize" or "lay-on-hands" or "rebuke" or "touch-of-void";
            if (target.IsOut && (target.Health.IsDead || !rescues || target.Side != caster.Side))
                return "Ten cel już nie walczy.";

            string side = SideRefusal(spell, caster, target);
            if (side != null)
                return side;

            if (BattleGrid.DistanceFeet(caster, target) > ChargeRange(caster, target, SpellRange(spell, rank, actions)))
                return "Cel jest poza zasięgiem zaklęcia.";
            if (target != caster && !Grid.HasLineOfSight(caster, target))
                return "Brak linii widzenia do celu.";
            return null;
        }

        private static string SideRefusal(Spell spell, Combatant caster, Combatant target)
        {
            bool ally = target.Side == caster.Side;
            // Energia życia leczy żywych i rani nieumarłych, a pustka odwrotnie
            if (spell.Heals && spell.HasSave || spell.Script is "lay-on-hands" or "touch-of-void")
            {
                bool heals = HealsTarget(spell, target);
                if (ally)
                    return heals ? null : "Tego celu nie da się tym wyleczyć.";
                return heals && !Castigates(caster, spell, target) ? $"{spell.Name} uleczyłoby tego przeciwnika." : null;
            }
            if (spell.Script == "dispel" && Dispellable(target, ally) == null)
                return $"Na {target.Name} nie ma czego rozproszyć.";
            if (spell.Script == "discern" && target.HasModifier("discerned"))
                return $"{target.Name} przez minutę nie skorzysta z tego ponownie.";
            if (!spell.IsHostile)
                return ally || spell.Who == "any" ? null : "To zaklęcie rzuca się na siebie i sojuszników.";
            if (ally)
                return "To zaklęcie rzuca się na przeciwników.";
            if (spell.OnlyUndead > 0 && !target.IsUndead)
                return $"{spell.Name} działa tylko na nieumarłych.";
            if (spell.Damage.Count > 0 && !Castigates(caster, spell, target) && spell.Script != "execute" && spell.Damage.All(d => d.Type is "void" or "vitality" && target.IsImmune(d.Type)))
                return target.IsUndead ? $"{spell.Name} nie rani nieumarłych." : $"{spell.Name} nie rani żywych.";
            return null;
        }

        private static bool HealsTarget(Spell spell, Combatant target)
        {
            bool isVoid = spell.Script == "touch-of-void" || spell.Damage.Any(d => d.Healing > 0 && d.Type == "void");
            return target.IsUndead == isVoid;
        }

        public string SpellPointRefusal(Spell spell, GridPos point, int? rank = null, int? actions = null)
        {
            Combatant caster = Current;
            if (!Grid.InBounds(point))
                return "To pole leży poza mapą.";
            int range = spell.TeleportFeet > 0 ? spell.TeleportFeet : SpellRange(spell, rank, actions);
            SpellArea area = spell.AreaAt(rank ?? DefaultRank(spell), actions ?? spell.Actions);
            bool directed = spell.TeleportFeet == 0 && area?.Shape is "cone" or "line";
            if (directed)
                return caster.Covers(point) ? "Wskaż kierunek." : null;
            if (BattleGrid.DistanceFeet(caster, point) > range)
                return "Cel jest poza zasięgiem zaklęcia.";
            if (!caster.Covers(point) && !Grid.HasLineOfSight(caster, point))
                return "Brak linii widzenia do celu.";
            if ((spell.TeleportFeet > 0 || spell.Summons != null) && (!Grid.IsPassable(point) || UnitAt(point) != null))
                return "To pole musi być wolne.";
            return null;
        }

        // Pola objęte zaklęciem rzuconym w punkt; interfejs pokazuje je przed rzuceniem
        public HashSet<GridPos> SpellCells(Spell spell, GridPos point, int rank, int actions)
        {
            SpellArea area = AreaOf(spell, rank, actions);
            HashSet<GridPos> cells = new();
            if (area == null)
                return cells;
            // Stożek i linia zaczynają się na brzegu rzucającego, od strony celu
            GridPos caster = Current.CellNearest(point);
            switch (area.Shape)
            {
                case "cone":
                    double dx = point.X - caster.X;
                    double dy = point.Y - caster.Y;
                    double length = Math.Sqrt(dx * dx + dy * dy);
                    foreach (GridPos cell in Grid.AllCells())
                    {
                        double cx = cell.X - caster.X;
                        double cy = cell.Y - caster.Y;
                        double distance = Math.Sqrt(cx * cx + cy * cy);
                        // Ćwiartka koła: do 45 stopni w każdą stronę od wskazanego kierunku
                        bool inside = distance > 0 && length > 0 && (cx * dx + cy * dy) / (distance * length) >= 0.7071 - 1e-6;
                        if (inside && BattleGrid.DistanceFeet(caster, cell) <= area.Feet && Grid.HasLineOfSight(caster, cell) && !Grid.IsSolid(cell))
                            cells.Add(cell);
                    }
                    break;
                case "line":
                    if (point == caster)
                        break;
                    int reach = Math.Max(Grid.Width, Grid.Height) * 2;
                    GridPos far = new(caster.X + (point.X - caster.X) * reach, caster.Y + (point.Y - caster.Y) * reach);
                    foreach (GridPos cell in Grid.CellsBetween(caster, far))
                    {
                        if (Grid.BlocksSight(cell) || BattleGrid.DistanceFeet(caster, cell) > area.Feet)
                            break;
                        cells.Add(cell);
                    }
                    break;
                case "wall":
                    AddWallCells(cells, caster, point, area.Feet);
                    break;
                default:
                    List<GridPos> origins = area.Shape == "emanation" ? Current.Cells.ToList() : [point];
                    foreach (GridPos cell in Grid.AllCells())
                    {
                        if (!Grid.IsSolid(cell) && origins.Any(o => BattleGrid.DistanceFeet(o, cell) <= area.Feet && (cell == o || Grid.HasLineOfSight(o, cell))))
                            cells.Add(cell);
                    }
                    break;
            }
            return cells;
        }

        // Ściana staje w poprzek linii od rzucającego, w obie strony od wskazanego pola, i omija pola z jednostkami
        private void AddWallCells(HashSet<GridPos> cells, GridPos caster, GridPos point, int feet)
        {
            int dx = Math.Sign(point.X - caster.X);
            int dy = Math.Sign(point.Y - caster.Y);
            (int stepX, int stepY) = Math.Abs(point.X - caster.X) > 2 * Math.Abs(point.Y - caster.Y) ? (0, 1)
                : Math.Abs(point.Y - caster.Y) > 2 * Math.Abs(point.X - caster.X) ? (1, 0) : (-dy, dx);
            int half = feet / BattleGrid.FeetPerSquare / 2;
            foreach (int direction in new[] { 1, -1 })
            {
                for (int i = direction == 1 ? 0 : 1; i < half; i++)
                {
                    GridPos cell = new(point.X + stepX * i * direction, point.Y + stepY * i * direction);
                    if (!Grid.InBounds(cell) || Grid.IsSolid(cell))
                        break;
                    if (UnitAt(cell) == null)
                        cells.Add(cell);
                }
            }
        }

        // Kogo obejmie zaklęcie wskazane na cel: obszar albo cel główny i kolejne najbliższe, gdy zaklęcie ma ich kilka
        private List<Combatant> SpellTargets(Cast cast, Combatant target)
        {
            Spell spell = cast.Spell;
            SpellArea area = spell.AreaAt(cast.Rank, cast.Actions);
            if (area != null)
            {
                cast.InArea = true;
                HashSet<GridPos> cells = SpellCells(spell, cast.Point, cast.Rank, cast.Actions);
                return Spared(cast, _order.Where(c => !c.IsOut && !IsAntimagic(c) && !(c == cast.Caster && _casting?.Shape == "Safeguard Spell") && c.IsIn(cells) && Includes(spell, cast.Caster, c)).ToList());
            }
            if (target == null)
                return new List<Combatant> { cast.Caster };

            List<Combatant> targets = new() { target };
            int count = spell.TargetsAt(cast.Rank, cast.Actions);
            if (count > 1)
            {
                bool hostile = target.Side != cast.Caster.Side;
                targets.AddRange(_order
                    .Where(c => c != target && !c.IsOut && c.Side != cast.Caster.Side == hostile && SpellTargetRefusal(spell, c, cast.Rank, cast.Actions) == null)
                    .OrderBy(c => BattleGrid.DistanceFeet(c, target)).Take(count - 1));
            }
            return targets;
        }

        private static bool Includes(Spell spell, Combatant caster, Combatant unit)
        {
            if (Separated(caster, unit))
                return false;
            if (spell.SparesCaster > 0 && unit == caster || spell.OnlyUndead > 0 && !unit.IsUndead)
                return false;
            return spell.Who switch
            {
                "allies" => unit.Side == caster.Side,
                "enemies" or "enemy" => unit.Side != caster.Side,
                "self" => unit == caster,
                // Heal i Harm na trzy akcje działają na wszystkich wokół poza samym rzucającym tylko wtedy, gdy są wrogie
                _ => spell.Area?.Shape != "emanation" || unit != caster || spell.Heals
            };
        }

        // ---------- rzucenie ----------

        public ActionResult CastSpell(Spell spell, Combatant target, int? chosenRank = null, int? actions = null, string choice = null)
        {
            return CastSpellAt(spell, target == null ? Current?.Position ?? default : AimCell(target), target, chosenRank, actions, choice);
        }

        // Pole celu, w które mierzy obecna jednostka: najbliższe widoczne
        private GridPos AimCell(Combatant target)
        {
            return Current == null || target.Width == 1 ? target.Position
                : target.Cells.OrderBy(p => Grid.HasLineOfSight(Current, p) ? 0 : 1).ThenBy(p => BattleGrid.DistanceFeet(Current, p)).First();
        }

        // Zaklęcie w dowolne pole: obszary, teleportacja i przywołania
        public ActionResult CastSpellAt(Spell spell, GridPos point, int? chosenRank = null, int? actions = null, string choice = null)
        {
            return CastSpellAt(spell, point, SpellTargetAt(spell, point), chosenRank, actions, choice);
        }

        // Kogo trafi zaklęcie rzucone na to pole; połknięty dzieli pole z potworem, więc rozstrzyga rodzaj zaklęcia
        public Combatant SpellTargetAt(Spell spell, GridPos point)
        {
            bool heals = spell.Heals || spell.Script is "lay-on-hands" or "touch-of-void";
            if (Current?.SwallowedBy != null && point == Current.Position && (heals ? HealsTarget(spell, Current) : !spell.IsHostile))
                return Current;
            return UnitAt(point) ?? (spell.Heals ? PatientAt(point) : null);
        }

        private ActionResult CastSpellAt(Spell spell, GridPos point, Combatant target, int? chosenRank, int? actions, string choice, SpellItem item = null, ItemSource source = ItemSource.Scroll)
        {
            int cost = actions ?? spell.Actions;
            bool hurried = cost > 1 && Current?.Memory.LastAction == "Quickened Casting";
            int discount = item == null ? ChannelDiscount(Current, spell, cost) : 0;
            ActionResult refused = CheckHands((hurried ? cost - 1 : cost) - discount);
            if (refused != null)
                return refused;
            if (Current is not PlayerCombatant caster)
                return new ActionResult(false, "Ta jednostka nie rzuca zaklęć.");
            if (caster.Form != null)
                return new ActionResult(false, "W formie bojowej nie można rzucać zaklęć.");
            if (!spell.WorksInCombat)
                return new ActionResult(false, $"{spell.Name} nie ma działania w walce.");
            if (cost < spell.MinActions || cost > spell.MaxActions)
                return new ActionResult(false, "To zaklęcie kosztuje inną liczbę akcji.");
            if (caster.IsRaging && !caster.HasModifier(ClarityKind) && spell.Traits.Contains("concentrate"))
                return new ActionResult(false, "W szale nie można rzucać zaklęć wymagających skupienia.");
            if (caster.UsedHex && spell.IsHex && !caster.Knows("Hex Master"))
                return new ActionResult(false, "W jednej turze można rzucić tylko jeden heks.");
            if (CompositionRefusal(caster, spell) is string sung)
                return new ActionResult(false, sung);

            List<int> ranks = item != null ? [item.Rank] : CastingRanks(caster, spell);
            int rank = chosenRank ?? (ranks.Count > 0 ? ranks[0] : 0);
            if (!ranks.Contains(rank))
                return new ActionResult(false, spell.IsFocus ? "Brak punktów skupienia." : $"Brak wolnych slotów na {spell.Name}.");

            int saved = discount + (hurried && item == null && IsQuickened(caster, spell, rank) ? 1 : 0);
            refused = CheckHands(cost - saved);
            if (refused != null)
                return refused;

            bool needsTarget = NeedsTarget(spell, rank, cost);
            if (!needsTarget)
            {
                target = caster;
                point = caster.Position;
            }
            else
            {
                bool atPoint = TargetsPoint(spell, rank, cost);
                if (!atPoint && target == null)
                    return new ActionResult(false, "Na tym polu nie ma celu.");
                string refusal = atPoint ? SpellPointRefusal(spell, point, rank, cost) : SpellTargetRefusal(spell, target, rank, cost);
                if (refusal != null)
                    return new ActionResult(false, refusal);
            }
            List<OptionValue> choices = Spellcasting.ChoicesFor(caster.Core, caster.ClassStats, spell, rank);
            if (spell.BattleForm > 0 && choices.Count == 0)
                return new ActionResult(false, "Na tej randze nie ma jeszcze żadnej formy bojowej.");
            if (choices.Count > 0 && !choices.Any(c => c.Value == choice))
                choice = choices[0].Value;

            bool echoed = item == null && IsEcho(caster, spell, rank, target);
            if (item == null && !echoed && !caster.Core.CastingRanks(spell, caster.ClassStats).Contains(rank))
                return new ActionResult(false, "Powtórzyć można tylko na innym celu.");

            int baseRange = spell.RangeAt(rank, cost);
            bool reached = caster.Memory.LastAction != ReachShape && needsTarget && !(target != null && ChargeRange(caster, target, baseRange) > baseRange) && spell.TeleportFeet == 0 && baseRange > 0 && BattleGrid.DistanceFeet(caster, point) > baseRange
                && spell.AreaAt(rank, cost)?.Shape is not ("cone" or "line");
            caster.Actions.UseMainAction(cost - saved + (reached ? 1 : 0));
            SpendDiscount(caster, spell, discount);
            if (echoed)
                caster.Memory.Echo = null;
            else if (item == null && !SparesSlot(caster.Memory.LastAction, spell, rank))
                caster.Core.ConsumeSlot(spell, rank, caster.ClassStats);
            else if (item == null)
                Write($"{caster.Memory.LastAction}: slot zostaje.");
            else if (source == ItemSource.Staff)
                Staff.Spend(caster.Core, item);
            else if (source == ItemSource.Wand)
                caster.Core.UseToday(item.Key);
            else
                caster.Core.Scrolls[item.Key]--;
            if (spell.IsHex)
                caster.UsedHex = true;

            string shape = caster.Memory.LastAction;
            if (Splits(shape, spell, rank, cost))
                rank = Math.Max(rank - 2, 1);
            SpellTrace trace = new() { Spell = spell, Rank = rank, Target = target, Actions = cost, Point = point, Shape = shape, OwnPower = item == null };
            caster.Memory.LastSpell = trace;
            caster.Memory.LastAction = spell.IsCantrip ? "Cantrip" : "Spell";
            string interrupted = CastingInterrupted(caster, spell) ?? Counterspell(caster, spell, rank, caster.SpellDc);
            if (interrupted != null)
                return Done(interrupted);

            Cast cast = new()
            {
                Caster = caster,
                Spell = spell,
                Rank = rank,
                Actions = cost,
                Choice = choice,
                Point = point,
                Attack = caster.SpellAttack,
                Dc = caster.SpellDc,
                Zone = spell.Zone,
                Potency = CovenBoost(caster, spell, rank, cost, PotencyFor(caster, spell, rank, item == null))
            };
            if (shape == "Energy Fusion" && item == null)
                Fuse(cast);
            BeginComposition(caster, spell, shape);
            Perform(caster, target, point, DeedKind.Spell, spell.Damage?.FirstOrDefault()?.Type, spell.IsHostile);
            _casting = trace;
            string summary = Resolve(cast, target);
            if (Splits(shape, spell, rank, cost))
                summary += SplitHex(cast, target);
            _casting = null;
            ChargeCudgel(caster, spell, cost);
            summary += ApplySpellshape(caster, shape, spell, trace) + ArchmageShape(caster, spell, trace) + LeaveEcho(cast, target, trace, echoed) + AfterCasting(caster, spell, trace) + (spell.IsHex ? PatronFamiliar(caster, target) : "");
            // Lingering i Fortissimo Composition wzmacniają tylko następną kompozycję
            if (spell.IsComposition && spell.Script is not ("lingering" or "fortissimo"))
            {
                caster.CompositionRounds = 0;
                caster.CompositionBonus = 0;
            }
            if (spell.IsHostile)
                ActsHostile(caster);
            if (cast.InArea || spell.HasSave || spell.Attack > 0)
                caster.SpendSingleUse("spell");

            ActionResult result = Done(summary);
            ReportFallen();
            CheckVictory();
            return result;
        }

        // Reakcje wrogów, otępienie i głuchota mogą zniweczyć rzucanie. Null oznacza, że zaklęcie dochodzi do skutku.
        private string CastingInterrupted(Combatant caster, Spell spell)
        {
            caster.Memory.HasCastSpells = true;
            bool concentrate = spell.Traits.Contains("concentrate");
            if (spell.IsManipulate || concentrate)
            {
                ReactiveStrikeOutcome reaction = TriggerReactiveStrikes(caster, manipulate: spell.IsManipulate, concentrate: concentrate);
                if (reaction == ReactiveStrikeOutcome.UnitFell)
                    return $"{caster.Name} pada, zanim dokończy zaklęcie.";
                if (reaction == ReactiveStrikeOutcome.ActionInterrupted && !(caster.Knows("Steady Spellcasting") && Dice.Roll(Dice.DiceSize.D20, 1) >= 15))
                    return $"{caster.Name} przerywa rzucanie {spell.Name}; slot przepada.";
            }
            int stupefied = caster.ConditionValue(Condition.Stupefied);
            int dc = Math.Max(stupefied > 0 ? 5 + stupefied : 0, caster.Has(Condition.Deafened) && spell.Traits.Contains("auditory") ? 5 : 0);
            if (dc == 0)
                return null;
            int flat = Dice.Roll(Dice.DiceSize.D20, 1);
            return flat >= dc ? null : $"{caster.Name} gubi wątek zaklęcia {spell.Name}: {flat} przeciw DC {dc}; slot przepada.";
        }

        private Cast _resolving; // zaklęcie, którego skutki właśnie się liczą, także potwora

        private string Resolve(Cast cast, Combatant target)
        {
            Cast outer = _resolving;
            _resolving = cast;
            try
            {
                return ResolveEffects(cast, target);
            }
            finally
            {
                _resolving = outer;
            }
        }

        private string ResolveEffects(Cast cast, Combatant target)
        {
            Spell spell = cast.Spell;
            string header = $"{cast.Caster.Name} rzuca {spell.Name}";
            if (spell.Script != null && ResolveScript(cast, target) is string scripted)
                return $"{header}: {scripted}.";
            if (spell.Summons != null)
                return $"{header}: {Summon(cast)}.";
            if (spell.BattleForm > 0)
                return $"{header}: {AssumeForm(cast)}.";

            List<string> parts = new();
            List<Combatant> targets = SpellTargets(cast, target);
            bool auraEffect = spell.Aura > 0;
            HashSet<Combatant> failed = auraEffect && spell.HasSave ? new HashSet<Combatant>() : null;
            if (failed != null)
            {
                foreach (Combatant unit in targets)
                    parts.Add(ResistAura(cast, unit, failed));
            }
            else if (!auraEffect && spell.OnlyZone == 0)
            {
                int attacks = cast.Caster.Actions.AttacksThisTurn;
                foreach (Combatant unit in targets)
                    parts.Add(Affect(cast, unit, attacks));
            }
            if (spell.Leech > 0)
                parts.Add(LeechText(cast));

            ActiveZone zone = PlaceZone(cast, failed);
            if (zone != null)
                parts.Add(auraEffect ? $"aura {zone.AuraFeet} stóp" : $"obszar: {zone.Cells.Count} pól");
            StartSustaining(cast, targets, zone);
            RefreshAreas();

            string dc = spell.HasSave && targets.Count > 0 ? $" (DC {cast.Dc}, ranga {cast.Rank})" : "";
            return $"{header}{dc}: {(parts.Count > 0 ? string.Join("; ", parts) : "nikt nie jest w obszarze")}.";
        }

        private static string LeechText(Cast cast)
        {
            int gained = (int)(cast.LargestHit * cast.Spell.Leech);
            cast.Caster.GainTemporaryHp(gained);
            return $"{cast.Caster.Name} zyskuje {gained} tymczasowych HP";
        }

        // ---------- skutek dla jednego celu ----------

        private string Affect(Cast cast, Combatant unit, int attacksBefore)
        {
            Spell spell = cast.Spell;
            RiseBlood(cast, unit);
            if (Reflects(cast, unit))
            {
                cast.Reflected = true;
                unit = cast.Caster;
            }
            cast.Castigating = Castigates(cast.Caster, spell, unit);
            if (spell.Heals && !cast.Castigating && HealsTarget(spell, unit) && (unit.Side == cast.Caster.Side || cast.InArea))
                return HealWithSpell(cast, unit);
            if (spell.Cures.Count > 0)
            {
                string cured = Cure(cast, unit);
                if (spell.Outcomes.Count == 0 && spell.Damage.Count == 0)
                    return cured;
            }
            if (spell.Attack > 0)
                return SpellAttack(cast, unit, attacksBefore);
            if (spell.HasSave)
                return SpellSave(cast, unit);

            List<string> texts = new();
            DealSpellDamage(cast, unit, 1, false, texts);
            ApplyOutcome(cast, unit, spell.Outcomes.GetValueOrDefault("all"), texts);
            return $"{unit.Name} {(texts.Count > 0 ? string.Join(", ", texts) : "bez zmian")}";
        }

        private string SpellAttack(Cast cast, Combatant unit, int attacksBefore)
        {
            RegisterAttack(cast.Caster);
            (Check.Result roll, string text) = RollSpellAttack(cast, unit, attacksBefore);
            if (roll == null)
                return text;
            List<string> texts = new();
            SpellOutcome outcome = OutcomeFor(cast.Spell, roll.Degree);
            double multiplier = outcome?.Multiplier ?? roll.Degree switch
            {
                DegreeOfSuccess.CriticalSuccess => 2,
                DegreeOfSuccess.Success => 1,
                _ => 0
            };
            DealSpellDamage(cast, unit, multiplier, roll.Degree == DegreeOfSuccess.CriticalSuccess, texts);
            ApplyOutcome(cast, unit, outcome, texts);
            string answer = roll.Degree >= DegreeOfSuccess.Success ? PunishBlow(cast.Caster, unit) : "";
            return (texts.Count > 0 ? $"{text}, {string.Join(", ", texts)}" : text) + SplitShot(cast, unit, roll) + answer.TrimEnd('.');
        }

        // Rzut ataku zaklęciem; Roll jest pusty, gdy celu nie udało się dostrzec
        private (Check.Result Roll, string Text) RollSpellAttack(Cast cast, Combatant unit, int attacksBefore)
        {
            Combatant caster = cast.Caster;
            if (cast.Struck != null)
                return (cast.Struck, $"{unit.Name}: {DegreeName(cast.Struck.Degree)}");
            string unseen = FailsConcealment(caster, unit);
            if (unseen != null)
                return (null, unseen.TrimEnd('.'));
            int bonus = cast.Attack + caster.Bonus("attack", "attack.ranged") + AttackRules.MultipleAttackPenalty(attacksBefore, false) - (caster.IsProne ? 2 : 0);
            int cover = CoverBonus(EffectiveCover(caster.Position, unit, caster, true));
            bool offGuard = unit.IsOffGuard || caster.IsHiddenFrom(unit) || IsOffGuardOnlyTo(caster, unit, true);
            (int assisted, int whispered) = UseMarks(caster, unit);
            bonus += assisted + whispered;
            int armorClass = unit.ArmorClass + CircumstanceArmor(unit, cover) + unit.Bonus("ac.ranged") - (offGuard ? 2 : 0);
            Check.Result roll = RollAttack(caster, bonus, ShadowedDefense(caster, unit, armorClass));
            caster.SpendSingleUse("attack");
            string defied = "";
            if (caster.Side != unit.Side)
                roll = DefyAttack(unit, SmashSpell(caster, unit, roll, offGuard), ref defied);
            string text = $"{unit.Name}: {roll.Natural} + {bonus} = {roll.Total} przeciw AC {roll.Dc}, {DegreeName(roll.Degree)}{defied}";
            if (offGuard)
                text += " (off-guard)";
            if (cover > 0)
                text += $" (zasłona +{cover})";
            return (roll, text);
        }

        // Sure Strike: dwa rzuty i lepszy wynik
        private static Check.Result RollAttack(Combatant attacker, int bonus, int dc)
        {
            Check.Result roll = Check.Roll(bonus, dc);
            return Fated(attacker, roll, bonus, dc);
        }

        private Check.Result RollSave(Combatant unit, SaveType save, int dc, Spell spell, int rank, int bonus = 0)
        {
            bool mental = spell?.Traits.Contains("mental") == true;
            List<string> against = spell == null ? new() : [.. spell.Traits.Any(t => t is "mechanical" or "environmental") ? Array.Empty<string>() : ["magic"], .. spell.Traits.Where(t => t is "mental" or "poison" or "fear" or "emotion" or "morph" or "polymorph" or "void")];
            if (spell?.Basic > 0 && save == SaveType.Reflex)
                bonus += BulwarkBonus(unit);
            bonus += SpellSaveModifier(unit, spell) + GearSaveBonus(unit, save, spell);
            Talisman medallion = BraceAgainstFear(unit, save, against.Contains("fear"));
            Check.Result roll = Charmed(unit, Steadied(medallion, Check.Roll(unit.SaveBonus(save, against.ToArray()) + bonus + CharmBonus(unit), dc)));
            unit.SpendSingleUse("saves", save.ToString().ToLowerInvariant());
            roll = RaiseAegis(unit, ForeseeMind(unit, TrySaveReaction(unit, roll, spell != null, save), mental), spell);
            roll = UpgradeSave(unit, save, Metabolize(unit, save, roll), spell?.Traits.Contains("fear") == true);
            Embolden(unit, save, roll, spell?.Traits.Contains("fear") == true);
            if (save == SaveType.Will)
                roll = BurnRage(unit, roll);
            roll = DefySave(unit, roll);
            // Serene Mutagen od stopnia Greater
            if (mental && roll.Degree == DegreeOfSuccess.Success && unit.ModifiersOf("upgrade").Any(m => m.Stats.Contains("mental")))
                roll = roll with { Degree = DegreeOfSuccess.CriticalSuccess };
            // Incapacitation: cel o poziomie wyższym niż dwukrotność rangi ma wynik o stopień lepszy
            if (spell?.Traits.Contains("incapacitation") == true && unit.Level > rank * 2)
                roll = roll with { Degree = Check.Shift(roll.Degree, 1) };
            AfterFailedSave(unit, spell, roll);
            return roll;
        }

        private string SpellSave(Cast cast, Combatant unit)
        {
            Spell spell = cast.Spell;
            int cover = cast.InArea ? AreaCoverBonus(spell.AreaAt(cast.Rank, cast.Actions)?.Shape is "cone" or "line" ? cast.Caster.Position : cast.Point, unit, spell.Save, cast.Caster) : 0;
            Check.Result roll = RollSave(unit, spell.Save, cast.Dc, spell, cast.Rank, cover + Unwarded(cast.Caster, unit, spell.Save) + Math.Max(SaveInsight(cast.Caster, unit), Rebuke(cast, unit)));
            cast.LastSaveCritical = roll.Degree == DegreeOfSuccess.CriticalSuccess;
            List<string> texts = new();
            SpellOutcome outcome = OutcomeFor(spell, roll.Degree);
            DealSpellDamage(cast, unit, outcome?.Multiplier ?? BasicMultiplier(roll.Degree), roll.Degree == DegreeOfSuccess.CriticalFailure, texts);
            ApplyOutcome(cast, unit, outcome, texts);
            string text = $"{unit.Name} {DegreeName(roll.Degree)}{(cover > 0 ? $" (zasłona +{cover})" : "")}";
            return texts.Count > 0 ? $"{text}, {string.Join(", ", texts)}" : text;
        }

        private static double BasicMultiplier(DegreeOfSuccess degree)
        {
            return degree switch
            {
                DegreeOfSuccess.CriticalSuccess => 0,
                DegreeOfSuccess.Success => 0.5,
                DegreeOfSuccess.Failure => 1,
                _ => 2
            };
        }

        private static SpellOutcome OutcomeFor(Spell spell, DegreeOfSuccess degree)
        {
            string key = degree switch
            {
                DegreeOfSuccess.CriticalSuccess => "cs",
                DegreeOfSuccess.Success => "s",
                DegreeOfSuccess.Failure => "f",
                _ => "cf"
            };
            return spell.Outcomes.GetValueOrDefault(key) ?? spell.Outcomes.GetValueOrDefault("all");
        }

        private void DealSpellDamage(Cast cast, Combatant unit, double multiplier, bool critical, List<string> texts)
        {
            ActiveEffect dodge = DodgeBlast(cast, unit, multiplier);
            List<SpellDamage> source = cast.Zone?.Damage != null && cast.Spell.Zone == cast.Zone && _inZone
                ? cast.Zone.Damage
                : cast.Spell.DamageAt(cast.Rank, cast.Actions, cast.Spell.Heals ? false : null, cast.Choice);
            DealParts(cast, unit, source.Where(d => d.Healing != 1), multiplier, critical, texts);
            if (cast.Spell.UndeadDamage != null && unit.IsUndead)
                DealParts(cast, unit, new[] { cast.Spell.UndeadDamage }, multiplier, critical, texts);
            if (dodge != null)
                unit.RemoveEffect(dodge);
        }

        private void DealParts(Cast cast, Combatant unit, IEnumerable<SpellDamage> damage, double multiplier, bool critical, List<string> texts)
        {
            if (multiplier <= 0)
                return;
            List<DamagePart> parts = new();
            int surge = -1;
            foreach (SpellDamage part in damage)
            {
                if (part.Persistent > 0)
                {
                    if (multiplier >= 1)
                        AddPersistent(cast, unit, part, texts);
                    continue;
                }
                if (surge < 0)
                    surge = cast.Surge(unit);
                int rolled = (int)((cast.RollOnce(Empowered(cast, part)) + surge) * multiplier);
                surge = 0;
                parts.Add(new DamagePart(rolled > 0 ? rolled + Overwhelm(cast, unit, cast.DamageType(part)) : 0, cast.DamageType(part)));
            }
            if (parts.Count == 0)
                return;
            Blend(cast, parts);
            // Klątwa wojownika śmiertelnika: słabość na obrażenia z zaklęć
            if (unit.HasModifier("spellweak"))
                parts[0] = parts[0] with { Amount = parts[0].Amount + unit.ModifierValue("spellweak") };
            if (cast.Castigating)
            {
                parts = parts.Select(p => p with { Type = "spirit" }).ToList();
                ChargeCastigation(cast);
            }
            SoftenChannel(unit, cast.Spell, parts);
            BlockSpell(unit, cast.Spell, parts, texts);
            int dealt = DealDamage(cast.Caster, unit, parts, critical, tags: cast.Spell.Traits.Where(t => t is "holy" or "unholy").Concat(cast.Caster.Knows("Greater Spiritual Evolution") ? ["ghost-touch"] : []));
            if (cast.Spell.LeechType == null || parts.Any(p => p.Type == cast.Spell.LeechType))
                cast.LargestHit = Math.Max(cast.LargestHit, cast.Spell.LeechType == null ? dealt : Math.Min(dealt, parts.Where(p => p.Type == cast.Spell.LeechType).Sum(p => p.Amount)));
            texts.Add($"obrażenia: {dealt} ({string.Join(", ", parts.Select(p => DamageTypes.DisplayName(p.Type)).Distinct())})");
        }

        // Obrażenia ciągłe tego samego typu się nie sumują, zostają większe
        private static void AddPersistent(Cast cast, Combatant unit, SpellDamage part, List<string> texts)
        {
            string type = cast.DamageType(part);
            if (unit.IsImmune(type))
                return;
            string formula = ResolveFormula(part.Formula, cast);
            if (!unit.Persistent.TryGetValue(type, out PersistentDamage old) || DiceFormula.Average(old.Formula) < DiceFormula.Average(formula))
                unit.Persistent[type] = new PersistentDamage(type, formula);
            texts.Add($"obrażenia ciągłe ({DamageTypes.DisplayName(type)})");
        }

        // Ranga i poziom wpisane na stałe, bo efekt żyje dłużej niż rzucenie
        private static string ResolveFormula(string formula, Cast cast)
        {
            return formula.Replace("@item.level", cast.Rank.ToString()).Replace("@actor.level", cast.Caster.Level.ToString());
        }

        private string HealWithSpell(Cast cast, Combatant unit)
        {
            Spell spell = cast.Spell;
            bool healingHands = spell == SpellList.Heal && cast.Hero.Core.HasFeat(FeatList.HealingHands);
            int amount = 0;
            foreach (SpellDamage part in spell.DamageAt(cast.Rank, cast.Actions, true).Where(d => d.Healing > 0))
                amount += cast.RollOnce(healingHands ? new SpellDamage { Formula = part.Formula.Replace("d8", "d10"), Healing = part.Healing } : Empowered(cast, part));
            bool dying = unit.Health.Dying > 0;
            int healed = HealUnit(unit, amount + cast.Surge(unit));
            if (dying)
                KeepHealing(cast.Caster, unit);
            if (healed > 0)
                _casting?.Healed.Add(unit);
            List<string> texts = new();
            ApplyOutcome(cast, unit, spell.Outcomes.GetValueOrDefault("all"), texts);
            string text = $"{unit.Name} odzyskuje {healed} HP{(texts.Count > 0 ? ", " + string.Join(", ", texts) : "")}";
            if (spell != SpellList.Heal || cast.InArea || !cast.Hero.Core.HasFeat(FeatList.CommunalHealing))
                return text;

            // Communal Healing: gracz nie wybiera drugiej osoby, dostaje ją najbardziej potrzebujący w zasięgu
            Combatant second = _order
                .Where(c => c != unit && c.Side == cast.Caster.Side && !c.IsUndead && !c.Health.IsDead && c.Health.CurrentHp < c.Health.MaxHp
                    && BattleGrid.DistanceFeet(cast.Caster, c) <= spell.RangeAt(cast.Rank, cast.Actions)
                    && (c == cast.Caster || Grid.HasLineOfSight(cast.Caster, c)))
                .OrderBy(c => (double)c.Health.CurrentHp / c.Health.MaxHp)
                .FirstOrDefault();
            if (second == null)
                return text;
            second.Health.HealDamage(cast.Rank);
            MakeRoom(second);
            return $"{text}. Communal Healing: {second.Name} +{cast.Rank} HP";
        }

        private static string Cure(Cast cast, Combatant unit)
        {
            IEnumerable<string> names = cast.Spell.Cures.Concat(cast.Spell.CuresAtRank.Where(p => p.Key <= cast.Rank).SelectMany(p => p.Value));
            List<string> cured = new();
            foreach (string name in names)
            {
                if (name is "poison" or "poisoned" && CurePoison(unit))
                    cured.Add("trucizna");
                if (name is "grabbed" or "restrained" && unit.IsHeld)
                {
                    unit.BreakHold();
                    cured.Add("chwyt");
                }
                if (Conditions.Parse(name) is Condition condition && unit.ClearCondition(condition))
                    cured.Add(Conditions.DisplayName(condition));
            }
            return cured.Count > 0 ? $"{unit.Name} pozbywa się: {string.Join(", ", cured)}" : $"{unit.Name} nie ma z czego się wyleczyć";
        }

        // ---------- stany i premie ----------

        private void ApplyOutcome(Cast cast, Combatant unit, SpellOutcome outcome, List<string> texts)
        {
            if (outcome == null || unit.IsOut && outcome.Damage.Count == 0)
                return;
            Spell spell = cast.Spell;
            DealParts(cast, unit, outcome.Damage, 1, false, texts);
            if (outcome.Kill > 0 && !unit.IsOut)
            {
                DealDamage(cast.Caster, unit, unit.Health.CurrentHp + unit.TemporaryHp + 1000, "untyped");
                texts.Add("śmierć");
            }
            if (unit.IsOut)
                return;
            if (outcome.Push > 0 && PushAway(cast.Caster, unit, outcome.Push) is int pushed && pushed > 0)
                texts.Add($"odepchnięcie {pushed} stóp");
            if (outcome.Pull > 0 && PullTowards(cast.Point, unit, outcome.Pull) is int pulled && pulled > 0)
                texts.Add($"przyciągnięcie {pulled} stóp");
            if (outcome.Reveal > 0)
            {
                unit.ClearCondition(Condition.Invisible);
                unit.ClearCondition(Condition.Concealed);
            }

            // Każdy stan i premia ma własny czas, więc efekty dzielą się według niego
            List<(EffectEnd End, int Turns, ActiveEffect Effect)> groups = new();
            ActiveEffect GroupFor(int rounds, string until)
            {
                (EffectEnd end, int turns) = Duration(cast, rounds != 0 ? rounds : outcome.Rounds, until);
                int found = groups.FindIndex(g => g.End == end && g.Turns == turns);
                if (found >= 0)
                    return groups[found].Effect;
                ActiveEffect effect = NewEffect(cast, end, turns, outcome);
                groups.Add((end, turns, effect));
                return effect;
            }

            foreach (SpellCondition applied in outcome.Conditions)
            {
                if (Conditions.Parse(applied.Name) is not Condition condition)
                    continue;
                int value = Math.Max(applied.Value, 1);
                texts.Add(Conditions.DisplayName(condition) + (Conditions.HasValue(condition) ? $" {value}" : ""));
                if (condition == Condition.Prone)
                    unit.IsProne = true;
                else if (Conditions.Lingers(condition))
                    Inflict(unit, condition, value);
                else
                    GroupFor(applied.Rounds, applied.Until).Conditions[condition] = value;
            }
            foreach (SpellModifier modifier in outcome.Modifiers)
            {
                EffectModifier resolved = ResolveModifier(cast, modifier);
                GroupFor(modifier.Rounds, modifier.Until).Modifiers.Add(resolved);
                texts.Add(ModifierText(resolved));
            }
            if (outcome.NoReactions > 0 || spell.Pacifies > 0 && outcome.Conditions.Count > 0)
                GroupFor(0, null);

            foreach ((_, _, ActiveEffect effect) in groups.Where(g => !g.Effect.IsEmpty))
                unit.AddEffect(effect);
            if (outcome.NoReactions > 0)
                texts.Add("bez reakcji");
            if (unit.CannotReact)
                unit.Actions.UseReaction();
            // Sen i paraliż przerywają chwyt trzymany przez cel
            if (unit.IsHelpless)
                unit.Held?.BreakHold();
        }

        // Stany z wartością, które same nie mijają z czasem zaklęcia. Zostaje wyższa wartość.
        private static void Inflict(Combatant unit, Condition condition, int value)
        {
            if (condition == Condition.Frightened && unit.Knows("Aura of Courage") && --value <= 0)
                return;
            // Bravery: każdy strach słabszy o 1
            if (condition == Condition.Frightened && unit.Knows("Bravery"))
                value--;
            int before = unit.LingeringValue(condition);
            if (value <= before)
                return;
            if (condition == Condition.Doomed && Wields(unit, "urn") && ((PlayerCombatant)unit).Core.UsedToday("urn") == 0)
            {
                ((PlayerCombatant)unit).Core.UseToday("urn");
                return;
            }
            unit.SetLingering(condition, value);
            switch (condition)
            {
                case Condition.Drained:
                    // Drained zabiera od razu HP równe poziomowi za każdy nowy punkt
                    int lost = Math.Min(unit.Level * (value - before), unit.Health.CurrentHp - 1);
                    if (lost > 0)
                        unit.Health.TakeDamage(lost);
                    break;
                case Condition.Doomed:
                    unit.Health.DyingLimit = Math.Max(unit.Health.DyingLimit - (value - before), 1);
                    break;
                case Condition.Stunned:
                    unit.Actions.UseReaction();
                    break;
            }
        }

        private static (EffectEnd End, int Turns) Duration(Cast cast, int rounds, string until)
        {
            if (rounds < 0)
                rounds = Dice.Roll(-rounds, 1);
            switch (until ?? (rounds > 0 ? null : cast.Spell.Duration?.Until))
            {
                case "ts":
                    return (EffectEnd.TargetTurnStart, 1);
                case "te":
                    return (EffectEnd.TargetTurnEnd, 1);
                case "cs":
                    return (EffectEnd.SourceTurnStart, 1);
                case "ce":
                    // Koniec tej tury dla wzmocnień na własny użytek, a koniec następnej dla klątw na celu
                    return (EffectEnd.SourceTurnEnd, cast.Spell.IsHostile ? 2 : 1);
            }
            if (rounds == 0)
                rounds = cast.Item?.Rounds > 0 ? cast.Item.Rounds : cast.Spell.RoundsAt(cast.Rank);
            if (cast.Spell.IsComposition && rounds == 1 && cast.Hero?.CompositionRounds > 0)
                rounds = cast.Hero.CompositionRounds;
            if (rounds == 0)
                return cast.Spell.IsSustained ? (EffectEnd.SourceTurnStart, 100) : (EffectEnd.Never, 0);
            return (EffectEnd.SourceTurnStart, rounds);
        }

        private static ActiveEffect NewEffect(Cast cast, EffectEnd end, int turns, SpellOutcome outcome = null, bool fromArea = false)
        {
            Spell spell = cast.Spell;
            return new ActiveEffect
            {
                Name = spell.Name,
                Source = cast.Caster,
                Spell = spell,
                Item = cast.Item,
                Rank = cast.Rank,
                Dc = spell.EscapeDc > 0 ? spell.EscapeDc : cast.Dc,
                Save = spell.Save,
                End = end,
                Turns = turns,
                FromArea = fromArea,
                RepeatSave = outcome?.RepeatSave > 0 || spell.RepeatSave > 0 && outcome?.Conditions.Any(c => c.Rounds > 1) == true,
                NoReactions = outcome?.NoReactions > 0,
                Pacified = spell.Pacifies > 0 && outcome?.Conditions.Count > 0,
                EndsOnHostility = spell.BreaksOnHostility(cast.Rank),
                SingleUse = spell.SingleUse > 0,
                Escapable = spell.Escapable > 0,
                KeepsFear = spell.KeepsCondition > 0,
                KeepsAsleep = spell.KeepsAsleep(cast.Rank),
                Petrifies = spell.Petrifies > 0 && outcome?.Conditions.Any(c => c.Rounds > 1) == true
            };
        }

        private static EffectModifier ResolveModifier(Cast cast, SpellModifier modifier)
        {
            List<string> stats = modifier.Stats.Select(s => s == "@choice" ? cast.Choice : s).ToList();
            int value = cast.Value(modifier.Value);
            if (cast.Spell.IsComposition && modifier.BonusType == "status" && value > 0)
                value = Math.Max(value, cast.Hero.CompositionBonus);
            return new EffectModifier(modifier.Kind, stats, value, modifier.BonusType, modifier.Type, modifier.Die);
        }

        public static string ModifierText(EffectModifier modifier)
        {
            string stats = string.Join(", ", modifier.Stats.Select(StatName));
            string signed = modifier.Value >= 0 ? $"+{modifier.Value}" : modifier.Value.ToString();
            return modifier.Kind switch
            {
                "mod" => $"{signed} {stats}",
                "res" => $"odporność {modifier.Value} ({stats})",
                "weak" => $"słabość {modifier.Value} ({stats})",
                "imm" => $"niewrażliwość ({stats})",
                "temp" => $"{modifier.Value} tymczasowych HP",
                "regen" => $"{modifier.Value} HP co turę",
                "dice" when modifier.Die == 0 => $"{modifier.Value} dodatkowa kość broni",
                "dice" => $"+{modifier.Value}k{modifier.Die} obrażeń ({DamageTypes.DisplayName(modifier.Type)})",
                "reach" => $"+{modifier.Value} stóp zasięgu",
                "fly" => "lot",
                "free" => "swoboda ruchu",
                "see" => "widzi niewidzialne",
                "thorns" => "rani atakujących wręcz",
                "heal" => $"+{modifier.Value} do leczenia",
                "brand" => "piętno",
                "dazzle" => "olśniewa sąsiadów",
                "armor" => $"łuski: +{modifier.Value} do AC zamiast pancerza",
                "upgrade" => "sukcesy w rzutach stają się krytyczne",
                "cateye" => "widzi ukrytych do 30 stóp",
                "bombcover" => "bomby omijają zasłonę",
                "stonefist" => "kamienne pięści",
                "keen" => "ostrze krytykuje przy 19",
                "dull" => $"-{modifier.Value} obrażeń za kość broni",
                "breath" => $"zionięcie {modifier.Value}k6 ({DamageTypes.DisplayName(modifier.Type)})",
                "fortune" => "dwa rzuty na następny atak",
                "misfortune" => "następny atak z gorszym z dwóch rzutów",
                "omen" => "los rozstrzygnie następny atak",
                "skyfire" => "ogień z nieba na końcu tury",
                VisionsKind => "widzi najbliższą przyszłość",
                "ward" => $"+{modifier.Value} do rzutów przeciw zaklęciom",
                "sympathy" => $"-{modifier.Value} do rzutów przeciw heksom",
                "educated" => $"+{modifier.Value} do rzutów przeciw sztuczkom",
                "aegis" => "+1 do rzutów przeciw magii niebiańskiej obcej",
                "sage" => "mocniejsze następne zaklęcie",
                "spite" => "zemsta za pierwszą ranę",
                "beacon" => "iskry zdradzają cel",
                "echo" => "wyczuwa ukrytych",
                "waterwalk" => "chodzi po wodzie",
                "nimble" => "nie zważa na trudny teren",
                "fullsneak" => "skrada się z pełną szybkością",
                "resdown" => $"odporności mniejsze o {modifier.Value}",
                ClarityKind => "może się skupić mimo szału",
                AimKind => "następny rzut bronią omija zasłonę",
                "leap" => "skacze na 30 stóp",
                "truesight" => "widzi rzeczy takimi, jakie są",
                "salve" => $"pierwszy cios fizyczny słabszy o {modifier.Value}",
                "tag" => $"ciosy liczą się jako: {string.Join(", ", modifier.Stats.Select(TagName))}",
                "revelation" => "następna rana zdradza cel",
                "repulse" => $"odpycha atakujących wręcz, Fortitude DC {modifier.Value}",
                "animated" => "broń może walczyć sama",
                "antimagic" => "zaklęcia nie działają",
                "claws" => "pazury z karwaszy",
                "signet" => "następne zaklęcie trafia w najsłabszą obronę",
                "shards" => "co turę strzela odłamkami mocy",
                "ethereal" => "strzały mijają zasłonę",
                "chalice" => "krytyki palą niegodziwych",
                _ => modifier.Kind
            };
        }

        private static string TagName(string tag) => tag switch { "silver" => "srebro", "holy" => "święte", "unholy" => "nieświęte", "ghost-touch" => "Ghost Touch", _ => tag };

        private static string StatName(string stat)
        {
            return stat switch
            {
                "ac" => "AC",
                "ac.ranged" => "AC przeciw strzałom",
                "attack" => "ataki",
                "damage" => "obrażenia",
                "damage.melee" => "obrażenia wręcz",
                "saves" => "rzuty obronne",
                "saves.mental" => "rzuty przeciw efektom psychicznym",
                "will" => "Will",
                "fortitude" => "Fortitude",
                "reflex" => "Reflex",
                "saves.poison" => "rzuty przeciw truciznom",
                "saves.fear" => "rzuty przeciw strachowi",
                "attack.unarmed" => "ataki bez broni",
                "attack.dexterity" => "ataki ze Zręczności",
                "escape" => "Escape",
                "perception" => "Percepcja",
                "skill" => "umiejętności",
                "speed" => "szybkość",
                "spell" => "ataki i DC zaklęć",
                _ when stat.StartsWith("skill.") => char.ToUpperInvariant(stat[6]) + stat.Substring(7),
                "all-damage" => "wszystkie obrażenia",
                "physical" => "fizyczne",
                _ => DamageTypes.DisplayName(stat)
            };
        }

        private int PullTowards(GridPos point, Combatant unit, int feet)
        {
            int moved = 0;
            while (moved < feet && !unit.Covers(point))
            {
                GridPos next = new(unit.Position.X + Math.Sign(point.X - unit.Position.X), unit.Position.Y + Math.Sign(point.Y - unit.Position.Y));
                if (!CanStand(unit, next))
                    break;
                unit.Position = next;
                moved += BattleGrid.FeetPerSquare;
                if (EnterHazards(unit) || unit.IsOut)
                    break;
            }
            return moved;
        }

        // ---------- strefy, aury i podtrzymywanie ----------

        // Strefa rani przez te same funkcje co rzucenie, ale może mieć własne obrażenia
        private bool _inZone;

        private ActiveZone PlaceZone(Cast cast, HashSet<Combatant> failed)
        {
            Spell spell = cast.Spell;
            if (spell.Zone == null && spell.Aura == 0)
                return null;
            SpellArea area = spell.AreaAt(cast.Rank, cast.Actions);
            bool aura = spell.Aura > 0 || area?.Shape == "emanation";
            int turns = Math.Max(spell.RoundsAt(cast.Rank), 1);
            ActiveZone zone = new()
            {
                Name = spell.Name,
                Caster = cast.Caster,
                Spell = spell,
                Zone = spell.Zone,
                Rank = cast.Rank,
                Dc = cast.Dc,
                Turns = spell.Duration?.Rounds > 0 || spell.IsSustained ? turns == 1 && spell.IsSustained ? 100 : turns : spell.Duration?.Until != null ? 1 : 10,
                Cells = aura ? new HashSet<GridPos>() : SpellCells(spell, cast.Point, cast.Rank, cast.Actions),
                AuraFeet = aura ? area?.Feet ?? 0 : 0,
                Filter = unit => Includes(spell, cast.Caster, unit),
                FailedSave = failed,
                EffectFor = () => AreaEffect(cast)
            };
            if (spell.Aura > 0)
                zone.Lingering.AddRange((spell.Outcomes.GetValueOrDefault("all")?.Conditions ?? new List<SpellCondition>())
                    .Select(c => Conditions.Parse(c.Name)).Where(c => c != null && Conditions.Lingers(c.Value)).Select(c => c.Value));
            foreach (ActiveZone old in _zones.Where(z => z.Name == zone.Name && z.Caster == zone.Caster).ToList())
                RemoveZone(old);
            _zones.Add(zone);
            return zone;
        }

        private static ActiveEffect AreaEffect(Cast cast)
        {
            Spell spell = cast.Spell;
            ActiveEffect effect = NewEffect(cast, EffectEnd.SourceTurnStart, 100, null, true);
            foreach (string name in spell.Zone?.Conditions ?? new List<string>())
            {
                if (Conditions.Parse(name) is Condition condition)
                    effect.Conditions[condition] = 1;
            }
            if (spell.Aura > 0)
            {
                SpellOutcome outcome = spell.Outcomes.GetValueOrDefault("all") ?? spell.Outcomes.GetValueOrDefault("f");
                foreach (SpellModifier modifier in outcome?.Modifiers ?? new List<SpellModifier>())
                    effect.Modifiers.Add(ResolveModifier(cast, modifier));
                foreach (SpellCondition applied in outcome?.Conditions ?? new List<SpellCondition>())
                {
                    if (Conditions.Parse(applied.Name) is Condition condition && !Conditions.Lingers(condition))
                        effect.Conditions[condition] = Math.Max(applied.Value, 1);
                }
            }
            return effect;
        }

        private string ResistAura(Cast cast, Combatant unit, HashSet<Combatant> failed)
        {
            Check.Result roll = RollSave(unit, cast.Spell.Save, cast.Dc, cast.Spell, cast.Rank);
            if (roll.Degree <= DegreeOfSuccess.Failure)
                failed.Add(unit);
            return $"{unit.Name} {DegreeName(roll.Degree)}";
        }

        private Cast ZoneCast(ActiveZone zone)
        {
            return new Cast
            {
                Caster = zone.Caster,
                Spell = zone.Spell,
                Rank = zone.Rank,
                Actions = zone.Spell.Actions,
                Point = zone.AuraFeet > 0 ? zone.Caster.Position : zone.Cells.FirstOrDefault(),
                Dc = zone.Dc,
                Zone = zone.Zone,
                InArea = false
            };
        }

        private string AffectWithZone(ActiveZone zone, Combatant unit)
        {
            Cast cast = ZoneCast(zone);
            Spell spell = zone.Spell;
            _inZone = true;
            try
            {
                if (spell.Heals && HealsTarget(spell, unit))
                    return HealWithSpell(cast, unit);
                if (spell.HasSave && zone.Zone.NoSave == 0)
                    return SpellSave(cast, unit);
                List<string> texts = new();
                DealSpellDamage(cast, unit, 1, false, texts);
                return texts.Count > 0 ? $"{unit.Name} {string.Join(", ", texts)}" : null;
            }
            finally
            {
                _inZone = false;
            }
        }

        private SustainedSpell StartSustaining(Cast cast, List<Combatant> targets, ActiveZone zone, Combatant summoned = null)
        {
            if (!cast.Spell.IsSustained)
                return null;
            foreach (SustainedSpell old in _sustained.Where(s => s.Caster == cast.Caster && s.Spell == cast.Spell && s.Summoned == null).ToList())
                _sustained.Remove(old);
            int rounds = cast.Spell.RoundsAt(cast.Rank);
            SustainedSpell sustained = new() { Caster = cast.Caster, Spell = cast.Spell, Rank = cast.Rank, Choice = cast.Choice, Turns = rounds > 0 ? rounds : 100, Zone = zone, Summoned = summoned };
            sustained.Targets.AddRange(targets);
            _sustained.Add(sustained);
            return sustained;
        }

        public IEnumerable<SustainedSpell> SustainableSpells(Combatant caster)
        {
            return _sustained.Where(s => s.Caster == caster && !s.IsNew && !s.SustainedThisTurn);
        }

        // Sustain a Spell: przedłuża zaklęcie, a niektóre powtarza na najbliższym celu albo powiększa ich aurę
        public ActionResult Sustain(SustainedSpell spell, Combatant target = null)
        {
            int price = Current?.Memory.LastAction == EffortlessName ? 0 : 1;
            ActionResult refused = CheckCanAct(price);
            if (refused != null)
                return refused;
            if (spell.Caster != Current || !_sustained.Contains(spell))
                return new ActionResult(false, "To zaklęcie już nie trwa.");
            if (spell.IsNew || spell.SustainedThisTurn)
                return new ActionResult(false, "To zaklęcie jest już podtrzymane w tej turze.");

            PlayerCombatant caster = (PlayerCombatant)Current;
            caster.Actions.UseMainAction(price);
            caster.Memory.LastAction = "Sustain";
            ActionResult result = Done(KeepSustained(caster, spell, target));
            ReportFallen();
            CheckVictory();
            return result;
        }

        private string KeepSustained(PlayerCombatant caster, SustainedSpell spell, Combatant target)
        {
            spell.SustainedThisTurn = true;
            string text = $"{caster.Name} podtrzymuje {spell.Spell.Name}";
            string repeated = spell.Spell.RepeatsOnSustain ? RepeatSustained(caster, spell, target) : null;
            if (spell.Zone != null && spell.Spell.AuraGrowthFeet > 0)
            {
                spell.Zone.AuraFeet += spell.Spell.AuraGrowthFeet;
                repeated = $"aura {spell.Zone.AuraFeet} stóp";
                if (spell.Zone.FailedSave != null)
                {
                    Cast cast = ZoneCast(spell.Zone);
                    foreach (Combatant unit in _order.Where(c => !c.IsOut && spell.Zone.Affects(c) && spell.Zone.Contains(this, c) && !spell.Targets.Contains(c)).ToList())
                    {
                        repeated += "; " + ResistAura(cast, unit, spell.Zone.FailedSave);
                        spell.Targets.Add(unit);
                    }
                }
                RefreshAreas();
            }
            return (repeated == null ? text + "." : $"{text}: {repeated}.") + (spell.Spell.IsHex ? PatronFamiliar(caster, target ?? spell.Targets.FirstOrDefault(t => !t.IsOut)) : "");
        }

        private string RepeatSustained(PlayerCombatant caster, SustainedSpell sustained, Combatant target)
        {
            Spell spell = sustained.Spell;
            bool same = spell.RepeatsDamageOnly;
            target ??= sustained.Targets.FirstOrDefault(c => !c.IsOut && c.Side != caster.Side)
                ?? _order.Where(c => c.Side != caster.Side && !c.IsOut && !same).OrderBy(c => BattleGrid.DistanceFeet(c, caster)).FirstOrDefault();
            if (target == null)
                return "nie ma już celu";
            if (SpellTargetRefusal(spell, target, sustained.Rank) is string refusal)
                return refusal.TrimEnd('.').ToLowerInvariant();

            Cast cast = new()
            {
                Caster = caster,
                Spell = spell,
                Rank = sustained.Rank,
                Actions = spell.Actions,
                Choice = sustained.Choice,
                Point = target.Position,
                Attack = caster.SpellAttack,
                Dc = caster.SpellDc,
                Zone = spell.Zone
            };
            if (spell.Script != null && ResolveScript(cast, target) is string scripted)
                return scripted;
            List<Combatant> targets = same ? sustained.Targets.Where(c => !c.IsOut && c.Side != caster.Side).ToList() : SpellTargets(cast, target);
            int attacks = caster.Actions.AttacksThisTurn;
            return string.Join("; ", targets.Select(unit => Affect(cast, unit, attacks)));
        }

        private void EndUnsustained(Combatant caster)
        {
            foreach (SustainedSpell spell in _sustained.Where(s => s.Caster == caster && !s.IsNew && !s.SustainedThisTurn).ToList())
                EndSustained(spell);
        }

        private void EndSustained(SustainedSpell spell)
        {
            if (!_sustained.Remove(spell))
                return;
            foreach (Combatant unit in _order)
                RemoveWhere(unit, e => e.Source == spell.Caster && e.Spell == spell.Spell);
            if (spell.Zone != null)
                RemoveZone(spell.Zone);
            if (spell.Summoned != null)
                Dismiss(spell.Summoned);
            Write($"{spell.Spell.Name} kończy się.");
        }

        // Nieprzytomny rzucający przestaje podtrzymywać zaklęcia
        private void DropSustained(Combatant caster)
        {
            foreach (SustainedSpell spell in _sustained.Where(s => s.Caster == caster).ToList())
                EndSustained(spell);
        }

        // ---------- formy bojowe ----------

        private string AssumeForm(Cast cast)
        {
            BattleForm form = BattleFormList.For(cast.Hero.Core, cast.Hero.ClassStats, cast.Spell, cast.Rank).First(f => $"{f.SpellName}:{f.Name}" == cast.Choice);
            FormStats stats = form.At(cast.Rank);
            List<string> names = new();
            // Primal Herd zmienia także sojuszników, ale przywołane istoty zostają sobą
            foreach (PlayerCombatant unit in (cast.Spell.Who == "self" ? new List<Combatant> { cast.Caster } : SpellTargets(cast, cast.Caster)).OfType<PlayerCombatant>())
            {
                // Nowa forma zastępuje poprzednią
                RemoveWhere(unit, e => e.Form != null);
                ActiveEffect effect = new()
                {
                    Name = form.Name, Source = cast.Caster, Spell = cast.Spell, Rank = cast.Rank, Dc = cast.Dc,
                    End = EffectEnd.SourceTurnStart, Turns = Math.Max(cast.Spell.RoundsAt(cast.Rank), 10), Form = stats
                };
                effect.Modifiers.Add(new EffectModifier("temp", Array.Empty<string>(), stats.TemporaryHp));
                if (stats.Flies > 0)
                    effect.Modifiers.Add(new EffectModifier("fly", Array.Empty<string>(), 1));
                foreach (KeyValuePair<string, int> resistance in stats.Resistances)
                    effect.Modifiers.Add(new EffectModifier("res", new[] { resistance.Key }, resistance.Value));
                unit.AddEffect(effect);
                unit.ShieldRaised = false;
                names.Add(unit.Name);
            }
            return $"{string.Join(", ", names)} przybiera formę {form.Name} (AC {stats.ArmorClass} + poziom, tymczasowe HP {stats.TemporaryHp})";
        }

        // Dismiss: powrót do własnej postaci
        public ActionResult DismissForm()
        {
            ActionResult refused = CheckCanAct(1);
            if (refused != null)
                return refused;
            if (Current is not PlayerCombatant { Form: not null } unit)
                return new ActionResult(false, "Ta postać nie jest w formie bojowej.");
            unit.Actions.UseMainAction(1);
            RemoveWhere(unit, e => e.Form != null);
            return Done($"{unit.Name} wraca do własnej postaci.");
        }

        // ---------- przywołania ----------

        private string Summon(Cast cast)
        {
            Statblock statblock = (cast.Choice != null ? MonsterList.ByName(cast.Choice) : null) ?? MonsterFactory.Summoned(cast.Spell.Summons, Spellcasting.SummonLevel(cast.Rank));
            MonsterCombatant creature = new(statblock, cast.Point, statblock.Name, cast.Caster.Side) { SummonedBy = cast.Caster, Initiative = cast.Caster.Initiative };
            Fit(creature);
            if (!CanStand(creature, creature.Position) && NearestFree(cast.Point, creature) is GridPos free)
                creature.Position = free;
            // Istota działa zaraz po rzucającym
            _order.Insert(_order.IndexOf(cast.Caster) + 1, creature);
            SustainedSpell sustained = StartSustaining(cast, new List<Combatant>(), null, creature);
            if (sustained != null)
                sustained.Summoned = creature;
            CombatantsChanged?.Invoke();
            return $"zjawia się {creature.Name} (poziom {creature.Level}){ArriveExplosively(cast, creature)}";
        }

        public event Action CombatantsChanged;

        private void Dismiss(Combatant creature)
        {
            int index = _order.IndexOf(creature);
            if (index < 0)
                return;
            if (index == _turnIndex)
            {
                // W środku własnej tury istoty nie da się wyjąć z kolejki, więc po prostu pada
                creature.Health.TakeDamage(creature.Health.CurrentHp);
                return;
            }
            creature.BreakHold();
            creature.Held?.BreakHold();
            _order.RemoveAt(index);
            if (index < _turnIndex)
                _turnIndex--;
            CombatantsChanged?.Invoke();
        }
    }
}
