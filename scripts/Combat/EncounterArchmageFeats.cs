using System;
using System.Collections.Generic;
using System.Linq;
using Tracefinder.Character;
using Tracefinder.Gameplay;
using Tracefinder.Items;

namespace Tracefinder.Combat
{
    // Zaklęcie, które wolno rzucić drugi raz bez slotu (Echoing Spell, Second Thoughts)
    public sealed record SpellEcho(Spell Spell, int Rank, Combatant Except)
    {
        public int Turns { get; set; } = 2; // do końca następnej tury
    }

    // Krąg z Secondary Detonation Array, który wybucha na początku następnej tury maga
    public sealed record RunicArray(HashSet<GridPos> Cells, int Rank, string Type);

    // Featy klas rzucających zaklęcia z poziomów 12-20. Źródło: dane Foundry, packs/pf2e/feats.
    public partial class Encounter
    {
        private const string ConduitName = "Conduit of Void and Vitality";
        private const string EffortlessName = "Effortless Concentration";
        private const string TriumphName = "Triumphant Inspiration";
        private const string ShroudName = "Spell Shroud";
        private const string ReflectKind = "reflectharm";

        // Te zmiany zaklęcia oddają slot rangi 5 albo niższej
        private static readonly string[] SlotConduits = ["Ley Line Conduit", "Bloodline Conduit", "Mystery Conduit"];

        // ---------- katalog ----------

        private static CombatAction[] ArchmageFeats() =>
        [
            // ---------- bard ----------
            Spellshape("Vigorous Anthem"),
            Spellshape("Courageous Onslaught"),
            Feat(TriumphName, 0, StrikeNeed.None, c => c.Encounter.Done($"{c.Unit.Name} triumfuje: następna kompozycja za jedną akcję jest darmowa."), target: ActionTarget.None, refusal: c =>
                c.Unit.Memory.LastStrike is not { Critical: true, Hit: true } ? "Trzeba najpierw trafić krytycznie wręcz."
                : c.Unit.Memory.UsedThisTurn.Contains(TriumphName) ? "Raz na turę." : null),
            Feat("True Hypercognition", 1, StrikeNeed.None, c =>
                c.Encounter.Done(string.Join(" ", c.Encounter.Unstudied(c.Unit).Take(5).ToList().Select(o => c.Encounter.RecallText(c.Unit, o)))),
                target: ActionTarget.None, refusal: c => c.Encounter.Unstudied(c.Unit).Any() ? null : "O wszystkich widocznych wrogach już próbowano sobie coś przypomnieć."),
            new CombatAction
            {
                Name = EffortlessName, Requires = EffortlessName, Group = ActionGroup.Class, Cost = 0, OncePerTurn = true, Summary = FeatList.Summaries[EffortlessName],
                Refusal = c => c.Unit.Memory.LastAction != null || c.Unit.Actions.AttacksThisTurn > 0 ? "Tylko na początku tury." : c.Encounter.SustainableSpells(c.Unit).Any() ? null : "Nie ma czego podtrzymywać.",
                Run = c => c.Encounter.Done($"{c.Unit.Name} utrzymuje zaklęcia bez wysiłku: najbliższe podtrzymanie jest darmowe.")
            },

            // ---------- druid ----------
            Spellshape("Garland Spell"),
            Conduit("Ley Line Conduit"),

            // ---------- wyrocznia ----------
            Feat("Forestall Curse", 1, StrikeNeed.None, c =>
            {
                c.Player.Core.UseToday("Forestall Curse");
                return c.Encounter.Done($"{c.Unit.Name} powstrzymuje klątwę: następna akcja jej nie pogłębi.");
            }, concentrate: true, target: ActionTarget.None, refusal: c => c.Player.Core.UsedToday("Forestall Curse") > 0 ? "Raz na dzień." : null),
            Cursed(ConduitName, 0, c => c.Encounter.Done($"{c.Unit.Name} wplata klątwę w Heal albo Harm: wersja za 3 akcje kosztuje 2."),
                c => FontSpells.Any(s => Spellcasting.Known(c.Player.Core, c.Player.ClassStats).Contains(s) && c.Player.Core.CastingRanks(s, c.Player.ClassStats).Count > 0) ? null : "Potrzebne jest Heal albo Harm i wolny slot."),
            Spellshape("Portentous Spell"),
            Cursed("Mystery Conduit", 0, c => c.Encounter.Done($"{c.Unit.Name} czerpie z tajemnicy: zaklęcie do rangi 5 bez czasu trwania nie zużyje slotu.")),
            Feat("Blaze of Revelation", 0, StrikeNeed.None, c =>
            {
                c.Unit.Memory.UsedThisFight.Add("Blaze of Revelation");
                c.Unit.Memory.BlazeTurns = 10;
                LendFocus(c.Player);
                return c.Encounter.Done($"{c.Unit.Name} płonie objawieniem: co turę jedno zaklęcie misterium bez punktu skupienia.");
            }, target: ActionTarget.None, refusal: c => c.Player.Core.Cursebound < 4 ? "Klątwa musi sięgnąć 4." : OncePerFight(c, "Blaze of Revelation")),

            // ---------- zaklinacz ----------
            Feat("Blood Sovereignty", 0, StrikeNeed.None, c =>
            {
                c.Unit.Memory.BloodSovereign = true;
                return c.Encounter.Done($"{c.Unit.Name} upuszcza krwi: następna magia krwi w tej turze da dwa skutki.");
            }, target: ActionTarget.None, refusal: c => c.Unit.Memory.BloodSovereign ? "Krew już wrze." : KnownBlood(c.Unit).Count() < 2 ? "Trzeba znać dwa skutki magii krwi." : null),
            Spellshape("Interweave Dispel"),
            Spellshape(ShroudName),
            Spellshape("Scintillating Spell"),
            Spellshape("Echoing Spell"),
            Conduit("Bloodline Conduit"),

            // ---------- wiedźma ----------
            new CombatAction
            {
                Name = "Cackle", Requires = "Cackle", Group = ActionGroup.Class, Cost = 0, Concentrate = true, OncePerTurn = true, Summary = FeatList.Summaries["Cackle"],
                Refusal = c => c.Unit is PlayerCombatant { UsedHex: true } && !c.Unit.Knows("Hex Master") ? "W jednej turze można rzucić tylko jeden heks."
                    : c.Player.Core.FreeFocusPoints(c.Player.ClassStats) <= 0 ? "Brak punktów skupienia." : c.Encounter.SustainableSpells(c.Unit).Any(s => s.Spell.IsHex) ? null : "Nie ma heksu do podtrzymania.",
                Run = c => c.Encounter.CackleAt(c)
            },
            Spellshape("Split Hex"),

            // ---------- mag ----------
            Spellshape("Forcible Energy"),
            Spellshape("Secondary Detonation Array")
        ];

        // Raz na minutę zaklęcie rangi 5 albo niższej nie zużywa slotu
        private static CombatAction Conduit(string name) => new()
        {
            Name = name, Requires = name, Group = ActionGroup.Class, Concentrate = true, Shapes = true, Summary = FeatList.Summaries[name],
            Refusal = c => OncePerFight(c, name),
            Run = c =>
            {
                c.Unit.Memory.UsedThisFight.Add(name);
                return c.Encounter.Done($"{c.Unit.Name} czerpie moc z otoczenia: zaklęcie do rangi 5 bez czasu trwania nie zużyje slotu.");
            }
        };

        // ---------- przebieg tury ----------

        private void StartArchmageTurn(Combatant unit)
        {
            if (unit is not PlayerCombatant player)
                return;
            if (unit.Memory.BlazeTurns > 0)
                LendFocus(player);
            foreach (RunicArray array in unit.Memory.Arrays)
            {
                List<Combatant> caught = _order.Where(o => !o.IsOut && o.SwallowedBy == null && o.Cells.Any(array.Cells.Contains)).ToList();
                int amount = Dice.Roll(Dice.DiceSize.D6, array.Rank);
                if (caught.Count > 0)
                    Write($"Secondary Detonation Array: {string.Join("; ", caught.Select(o => BasicSave(unit, o, SaveType.Reflex, player.SpellDc, amount, array.Type)))}.");
            }
            unit.Memory.Arrays.Clear();
        }

        // Punkt na tę turę; niewykorzystany zabiera LosePrayer
        private static void LendFocus(PlayerCombatant oracle)
        {
            if (oracle.Memory.PrayedFocus)
                return;
            oracle.Core.FocusSpent--;
            oracle.Memory.PrayedFocus = true;
        }

        private void FinishArchmageTurn(Combatant unit)
        {
            if (unit.Memory.Echo is SpellEcho echo && --echo.Turns <= 0)
                unit.Memory.Echo = null;
            if (unit.Memory.BlazeTurns > 0 && --unit.Memory.BlazeTurns == 0)
                BurnOut(unit);
        }

        // Koniec Blaze of Revelation. Uproszczenie: krytyczna porażka powala zamiast zabijać.
        private void BurnOut(Combatant unit)
        {
            unit.Memory.BlazeTurns = 0;
            if (unit.IsOut)
                return;
            Check.Result roll = Check.Roll(unit.SaveBonus(SaveType.Fortitude), 40);
            if (roll.Degree < DegreeOfSuccess.CriticalSuccess)
                Inflict(unit, Condition.Drained, roll.Degree == DegreeOfSuccess.Success ? 2 : 4);
            if (roll.Degree == DegreeOfSuccess.CriticalFailure)
                unit.Health.TakeDamage(unit.Health.CurrentHp);
            Write($"Blaze of Revelation gaśnie: {unit.Name} {DegreeName(roll.Degree)}.");
        }

        // Epiphany at the Crossroads: umierająca wyrocznia wstaje na początku swojej tury
        private void ReturnFromCrossroads(Combatant unit)
        {
            if (unit is not PlayerCombatant oracle || !unit.IsOut || unit.Health.IsDead || unit.Health.Dying <= 0 || !unit.Knows("Epiphany at the Crossroads") || oracle.Core.UsedToday("Epiphany at the Crossroads") > 0)
                return;
            oracle.Core.UseToday("Epiphany at the Crossroads");
            int healed = HealUnit(unit, 2 * unit.Level, false);
            unit.IsProne = false;
            Write($"{unit.Name}: Epiphany at the Crossroads, powrót z rozdroża, +{healed} HP.");
        }

        // ---------- koszt i sloty ----------

        // Ile akcji oszczędza zaklęcie dzięki featom z tej partii
        private static int ShapeDiscount(Combatant unit, Spell spell, int actions)
        {
            if (unit == null)
                return 0;
            if (spell.IsComposition && spell.IsCantrip && actions == 1)
                return unit.Memory.LastAction == TriumphName || unit.Memory.FreeSong ? 1 : 0;
            return actions == 3 && unit.Memory.LastAction == ConduitName && FontSpells.Contains(spell) ? 1 : 0;
        }

        private static void SpendDiscount(Combatant unit, Spell spell, int discount)
        {
            if (discount > 0 && spell.IsComposition && unit.Memory.LastAction != TriumphName)
                unit.Memory.FreeSong = false;
        }

        // Rangi, na których da się rzucić zaklęcie, razem z powtórką bez slotu
        public List<int> CastingRanks(PlayerCombatant caster, Spell spell)
        {
            List<int> ranks = caster.Core.CastingRanks(spell, caster.ClassStats);
            if (caster.Memory.Echo is SpellEcho echo && echo.Spell == spell && !ranks.Contains(echo.Rank))
                ranks = ranks.Append(echo.Rank).OrderByDescending(r => r).ToList();
            return ranks;
        }

        private static bool IsEcho(Combatant caster, Spell spell, int rank, Combatant target) =>
            caster.Memory.Echo is SpellEcho echo && echo.Spell == spell && echo.Rank == rank && (echo.Except == null || echo.Except != target);

        private static bool SparesSlot(string shape, Spell spell, int rank) => SlotConduits.Contains(shape) && !spell.IsFocus && !spell.IsCantrip && rank <= 5 && spell.Duration == null;

        // Zapamiętuje powtórkę po rzuceniu zaklęcia
        private string LeaveEcho(Cast cast, Combatant target, SpellTrace trace, bool echoed)
        {
            if (echoed || !trace.OwnPower || cast.Spell.IsFocus || cast.Spell.IsCantrip)
                return "";
            CombatMemory memory = cast.Caster.Memory;
            if (trace.Shape == "Echoing Spell" && cast.Rank <= 4 && cast.Spell.Duration == null)
            {
                memory.Echo = new SpellEcho(cast.Spell, cast.Rank, null);
                return " Echoing Spell: do końca następnej tury można je rzucić jeszcze raz bez slotu.";
            }
            if (cast.InArea || !cast.LastSaveCritical || cast.Spell.Save != SaveType.Will || !cast.Spell.Traits.Contains("mental") || cast.Spell.TargetsAt(cast.Rank, cast.Actions) > 1
                || !cast.Caster.Knows("Second Thoughts") || !CanReact(cast.Caster, evenRestrained: true))
                return "";
            cast.Caster.Actions.UseReaction();
            memory.Echo = new SpellEcho(cast.Spell, cast.Rank, target);
            return " Second Thoughts: do końca następnej tury można je rzucić bez slotu na kogoś innego.";
        }

        // ---------- zmiany zaklęć ----------

        private string ArchmageShape(PlayerCombatant caster, Spell spell, SpellTrace trace)
        {
            List<Combatant> failed = trace.Failed.Concat(trace.Overwhelmed).Concat(spell.Attack > 0 ? trace.Hurt : []).Where(u => !u.IsOut && u.Side != caster.Side).Distinct().ToList();
            SpellArea area = spell.AreaAt(trace.Rank, trace.Actions);
            switch (trace.Shape)
            {
                case "Vigorous Anthem" when spell.Name == "Courageous Anthem":
                    int vigor = 3 + caster.Core.AbilityModifier(AbilityScore.Charisma);
                    foreach (Combatant ally in _order.Where(a => a.Effects.Any(e => e.Source == caster && e.Spell == spell)).ToList())
                    {
                        ActiveEffect hearty = Timed(trace.Shape, caster, EffectEnd.SourceTurnStart, 10);
                        hearty.Modifiers.Add(new EffectModifier("temp", [], vigor));
                        ally.AddEffect(hearty);
                    }
                    return $" Vigorous Anthem: {vigor} tymczasowych HP.";
                case "Courageous Onslaught" when spell.Name == "Courageous Anthem":
                    _pending.Enqueue(() => LeadOnslaught(caster, spell.Name));
                    return "";
                case "Garland Spell" when spell.Traits.Contains("plant") || spell.Traits.Contains("fungus"):
                    return GrowGarland(caster, trace);
                case ConduitName when FontSpells.Contains(spell) && trace.Actions == 3:
                    int surge = Dice.Roll(Dice.DiceSize.D8, Math.Max(caster.Core.Cursebound, 1));
                    if (trace.Healed.Where(h => !h.Health.IsDead).OrderBy(h => (double)h.Health.CurrentHp / h.Health.MaxHp).FirstOrDefault() is Combatant healed)
                        return $" {ConduitName}: {healed.Name} +{HealUnit(healed, surge)} HP.";
                    return trace.Hurt.FirstOrDefault(h => !h.IsOut) is Combatant hurt
                        ? $" {ConduitName}: {hurt.Name}, obrażenia: {DealDamage(caster, hurt, surge, spell == SpellList.Heal ? "vitality" : "void")}." : "";
                case "Portentous Spell" when failed.Count > 0:
                    foreach (Combatant unit in failed)
                        Afflict(unit, caster, trace.Shape, Condition.Fascinated, 1, EffectEnd.SourceTurnStart, 1);
                    return $" Portentous Spell: {string.Join(", ", failed.Select(u => u.Name))} w zafascynowaniu.";
                case "Interweave Dispel" when area == null && failed.Contains(trace.Target):
                    return WeaveDispel(caster, trace.Target);
                case ShroudName when trace.Target == caster:
                    _zones.Add(new ActiveZone
                    {
                        Name = ShroudName, Caster = caster, Turns = 1, AuraFeet = 15,
                        EffectFor = () =>
                        {
                            ActiveEffect mist = new() { Name = ShroudName, Source = caster, FromArea = true };
                            mist.Conditions[Condition.Concealed] = 1;
                            return mist;
                        }
                    });
                    RefreshAreas();
                    return " Spell Shroud: mgła na 15 stóp.";
                case "Scintillating Spell" when spell.HasSave && spell.Save == SaveType.Reflex && spell.Duration == null && !spell.Traits.Contains("darkness") && failed.Count > 0:
                    foreach (Combatant unit in failed)
                        Afflict(unit, caster, trace.Shape, trace.Overwhelmed.Contains(unit) ? Condition.Blinded : Condition.Dazzled, 1, EffectEnd.SourceTurnStart, 1);
                    return $" Scintillating Spell oślepia: {string.Join(", ", failed.Select(u => u.Name))}.";
                case "Forcible Energy" when trace.Types.FirstOrDefault(t => t is "acid" or "cold" or "electricity" or "fire" or "sonic") is string energy:
                    if (trace.Hurt.FirstOrDefault(h => !h.IsOut && h.Side != caster.Side && !h.IsImmune(energy) && h.Resistance(energy) == 0) is not Combatant opened)
                        return "";
                    ActiveEffect weakness = Timed(trace.Shape, caster, EffectEnd.SourceTurnEnd, 2);
                    weakness.Modifiers.Add(new EffectModifier("weak", [energy], 5));
                    opened.AddEffect(weakness);
                    return $" Forcible Energy: {opened.Name} ma słabość 5 na obrażenia {DamageTypes.DisplayName(energy)}.";
                case "Secondary Detonation Array" when area != null && spell.Duration == null && trace.Types.Count > 0:
                    GridPos center = trace.Hurt.FirstOrDefault(h => !h.IsOut && h.Side != caster.Side)?.Position ?? trace.Point;
                    HashSet<GridPos> circle = Grid.AllCells().Where(p => !Grid.IsSolid(p) && BattleGrid.DistanceFeet(center, p) <= 5).ToHashSet();
                    caster.Memory.Arrays.Add(new RunicArray(circle, trace.Rank, trace.Types[0]));
                    _zones.Add(new ActiveZone { Name = trace.Shape, Caster = caster, Turns = 1, Cells = circle });
                    return " Secondary Detonation Array: krąg wybuchnie na początku następnej tury.";
                default:
                    return "";
            }
        }

        // Kolce wokół punktu zaklęcia: trudny teren, który rani za wejście i za koniec tury
        private string GrowGarland(PlayerCombatant druid, SpellTrace trace)
        {
            foreach (ActiveZone old in _zones.Where(z => z.Caster == druid && z.Name == trace.Shape).ToList())
                RemoveZone(old);
            int dice = druid.Level >= 20 ? 4 : druid.Level >= 16 ? 3 : 2;
            SpellZone thorns = new() { Difficult = 1, When = "end", AlsoOnEnter = 1, NoSave = 1, Damage = [new SpellDamage { Formula = $"{dice}d6", Type = "piercing" }] };
            ActiveZone garland = new() { Name = trace.Shape, Caster = druid, Turns = 10, Rank = trace.Rank, Dc = druid.SpellDc, Zone = thorns, Spell = new Spell { Name = trace.Shape, Zone = thorns }, Filter = u => u != druid };
            foreach (GridPos cell in Grid.AllCells().Where(p => !Grid.IsSolid(p) && BattleGrid.DistanceFeet(trace.Point, p) <= 10))
                garland.Cells.Add(cell);
            _zones.Add(garland);
            RefreshAreas();
            return $" Garland Spell: kolce na {garland.Cells.Count} polach.";
        }

        // Dispel Magic rzucone przy okazji, z najtańszego slotu, który powinien wystarczyć
        private string WeaveDispel(PlayerCombatant caster, Combatant target)
        {
            Spell dispel = SpellList.Named("Dispel Magic");
            if (Dispellable(target, false) is not ActiveEffect effect || !Spellcasting.Known(caster.Core, caster.ClassStats).Contains(dispel))
                return "";
            List<int> ranks = caster.Core.CastingRanks(dispel, caster.ClassStats);
            if (ranks.Count == 0)
                return "";
            int rank = ranks.Where(r => r + 1 >= effect.Rank).DefaultIfEmpty(ranks[0]).Min();
            caster.Core.ConsumeSlot(dispel, rank, caster.ClassStats);
            return $" Interweave Dispel: {Dispel(new Cast { Caster = caster, Spell = dispel, Rank = rank, Actions = 2, Attack = caster.SpellAttack, Dc = caster.SpellDc, Point = target.Position }, target)}.";
        }

        // Split Hex: ten sam heks, dwie rangi słabszy, także na drugim wrogu
        private static bool Splits(string shape, Spell spell, int rank, int actions) =>
            shape == "Split Hex" && spell.IsHex && spell.IsHostile && spell.AreaAt(rank, actions) == null && spell.TargetsAt(rank, actions) <= 1;

        private string SplitHex(Cast cast, Combatant first)
        {
            Combatant second = _order.Where(o => o != first && o.Side != cast.Caster.Side && !o.IsOut && SpellTargetRefusal(cast.Spell, o, cast.Rank, cast.Actions) == null)
                .OrderBy(o => BattleGrid.DistanceFeet(o, first)).FirstOrDefault();
            if (second == null)
                return "";
            string text = Affect(cast, second, cast.Caster.Actions.AttacksThisTurn);
            _sustained.LastOrDefault(s => s.Caster == cast.Caster && s.Spell == cast.Spell)?.Targets.Add(second);
            return $" Split Hex: {text}.";
        }

        private ActionResult CackleAt(ActionContext c)
        {
            c.Player.Core.FocusSpent++;
            c.Player.UsedHex = true;
            List<SustainedSpell> hexes = SustainableSpells(c.Unit).Where(s => s.Spell.IsHex).ToList();
            string text = string.Join(" ", hexes.Take(c.Unit.Knows("Hex Master") ? hexes.Count : 1).ToList().Select(h => KeepSustained(c.Player, h, null)));
            return Done($"{c.Unit.Name} chichocze. {text}");
        }

        // ---------- reakcje i wsparcie ----------

        // Coven Spell: wiedźma dokłada rangę do obrażeń zaklęcia sojusznika
        private int CovenBoost(PlayerCombatant caster, Spell spell, int rank, int actions, int own)
        {
            if (own >= rank || !spell.IsHostile || spell.Duration != null || !spell.DamageAt(rank, actions, false).Any(d => d.Persistent == 0 && d.Healing != 1))
                return own;
            Combatant witch = _order.FirstOrDefault(w => w != caster && w.Side == caster.Side && w.Knows("Coven Spell") && CanReact(w, evenRestrained: true) && BattleGrid.DistanceFeet(w, caster) <= 30);
            if (witch == null)
                return own;
            witch.Actions.UseReaction();
            Write($"{witch.Name}: Coven Spell, zaklęcie {caster.Name} zada o {rank} więcej.");
            return rank;
        }

        // Reverberate odbija dźwięk w źródło, a Resounding Finale poświęca kompozycję, żeby go stłumić
        private List<DamagePart> QuellSound(Combatant source, Combatant target, IEnumerable<DamagePart> parts)
        {
            List<DamagePart> all = parts.ToList();
            int index = all.FindIndex(p => p.Type == "sonic" && p.Amount > 0);
            if (index < 0 || target.IsImmune("sonic") || target.IsOut)
                return all;
            if (source != null && source != target && target.Knows("Reverberate") && CanReact(target, evenRestrained: true))
            {
                target.Actions.UseReaction();
                int bonus = SkillOf(target, SkillName.Performance);
                Check.Result roll = Check.Roll(bonus, 10 + source.SaveBonus(SaveType.Will));
                int cut = Math.Min(all[index].Amount, target.Level * roll.Degree switch { DegreeOfSuccess.CriticalSuccess => 4, DegreeOfSuccess.Success => 2, _ => 0 });
                Write($"{target.Name}: Reverberate, {RollText(roll, bonus)}, odbite obrażenia: {cut}.");
                all[index] = all[index] with { Amount = all[index].Amount - cut };
                if (cut > 0)
                {
                    _pending.Enqueue(() =>
                    {
                        if (!source.IsOut)
                            Write($"Reverberate: {source.Name} traci {DealDamage(target, source, cut, "sonic")} HP.");
                    });
                }
            }
            if (all[index].Amount <= 0 || target.Effects.FirstOrDefault(e => e.Spell?.IsComposition == true && e.Source is { IsOut: false } b && b.Side == target.Side && b.Knows("Resounding Finale") && CanReact(b, evenRestrained: true)) is not ActiveEffect song)
                return all;
            Combatant bard = song.Source;
            bard.Actions.UseReaction();
            int rank = Math.Max(song.Rank, 1);
            foreach (Combatant ally in _order.Where(a => a.Effects.Any(e => e.Source == bard && e.Spell == song.Spell)).ToList())
            {
                RemoveWhere(ally, e => e.Source == bard && e.Spell == song.Spell);
                // Osłona znika z końcem tury, w której padł cios
                ActiveEffect brief = Timed("Resounding Finale", Current, EffectEnd.SourceTurnEnd);
                brief.Modifiers.Add(new EffectModifier("res", ["sonic"], 2 * rank));
                ally.AddEffect(brief);
            }
            foreach (SustainedSpell kept in _sustained.Where(s => s.Caster == bard && s.Spell == song.Spell).ToList())
                EndSustained(kept);
            Write($"{bard.Name}: Resounding Finale, odporność {2 * rank} na dźwięk.");
            return all;
        }

        // Courageous Onslaught: sojusznik dobiega do wroga i bije, wszystko za jedną reakcję
        private void LeadOnslaught(Combatant bard, string song)
        {
            foreach (Combatant ally in Inspired(bard, song).ToList())
            {
                Combatant near = _order.Where(o => CanAttack(ally, o) && ReadyMeleeStrike(ally, o) != null).OrderBy(o => o.Health.CurrentHp).FirstOrDefault();
                if (near != null)
                {
                    ReactionStrike(ally, near, "Courageous Onslaught");
                    return;
                }
                if (ally.IsProne || ally.CannotMove || NearestVisibleFoe(ally, 1000) is not Combatant foe || PathNextTo(ally, foe, ally.SpeedFeet) is not MovePath path)
                    continue;
                ally.Actions.UseReaction();
                Write(MoveAlong(ally, path.Squares, false) ?? $"Courageous Onslaught! {ally.Name} rusza na {foe.Name}: {path.CostFeet} stóp.");
                RefreshAreas();
                if (!ally.IsOut && !foe.IsOut && ReadyMeleeStrike(ally, foe) != null)
                    ReactionStrike(ally, foe, "Courageous Onslaught", free: true);
                return;
            }
        }

        // Discordant Voice: ciosy sojuszników pod Courageous Anthem niosą dźwięk
        private static bool IsDiscordant(Combatant attacker) => attacker.Effects.Any(e => e.Spell?.Name == "Courageous Anthem" && e.Source != attacker && e.Source?.Knows("Discordant Voice") == true);

        // Primal Aegis: druid osłania sojuszników do 30 stóp
        private int AegisResistance(Combatant target, string type)
        {
            if (type is not ("acid" or "cold" or "electricity" or "fire" or "vitality" or "void"))
                return 0;
            return _order.OfType<PlayerCombatant>().Where(d => d.Side == target.Side && !d.IsOut && d.Knows("Primal Aegis") && BattleGrid.DistanceFeet(d, target) <= 30)
                .Select(d => d.Core.AbilityModifier(AbilityScore.Wisdom)).DefaultIfEmpty(0).Max();
        }

        // Reflect Harm: pierwsze zaklęcie, które zrani zaklinacza, rani też rzucającego
        private void MirrorHarm(Combatant caster, Combatant unit, int dealt, string type)
        {
            if (dealt <= 0 || caster == null || caster.Side == unit.Side || unit.Effects.FirstOrDefault(e => e.Modifiers.Any(m => m.Kind == ReflectKind)) is not ActiveEffect mirror)
                return;
            unit.RemoveEffect(mirror);
            if (mirror.Source is not PlayerCombatant sorcerer || caster.IsOut)
                return;
            Check.Result roll = Check.Roll(sorcerer.SpellAttack, caster.ArmorClass);
            int back = roll.Degree switch { DegreeOfSuccess.CriticalSuccess => 2 * dealt, DegreeOfSuccess.Success => dealt, _ => 0 };
            _pending.Enqueue(() => Write($"Reflect Harm: {caster.Name} {DegreeName(roll.Degree)}, obrażenia: {(back > 0 && !caster.IsOut ? DealDamage(sorcerer, caster, back, type) : 0)}."));
        }

        // Drugi skutek magii krwi z Blood Sovereignty i Blood Ascendancy: najlepiej na kogoś innego niż pierwszy
        private string SecondBlood(PlayerCombatant caster, BloodEffect first, int rank, Combatant foe)
        {
            BloodEffect second = KnownBlood(caster).Where(e => e != first && (!e.OnFoe || foe != null)).OrderBy(e => e.OnFoe == first.OnFoe).FirstOrDefault();
            return second == null ? "" : ApplyBlood(caster, second, rank, foe);
        }

        // Reflect Spell: przerwane zaklęcie wraca do tego, kto je rzucał
        private string TurnBack(PlayerCombatant unit, Combatant caster, Spell spell, int rank, int dc)
        {
            if (!unit.Knows("Reflect Spell") || !spell.IsHostile || !spell.HasSave && spell.Attack <= 0)
                return "";
            Cast cast = new()
            {
                Caster = unit, Spell = spell, Rank = rank, Actions = spell.Actions, Attack = dc - 10, Dc = dc, Point = caster.Position, Zone = spell.Zone,
                Choice = Spellcasting.ChoicesFor(unit.Core, unit.ClassStats, spell, rank).FirstOrDefault()?.Value
            };
            return $" Reflect Spell: {Affect(cast, caster, 0)}.";
        }

        // Superior Bond: drugi raz na dzień, dla slotu o co najmniej dwie rangi niższego od najwyższego
        private static int SecondBondRank(PlayerCombatant wizard)
        {
            if (!wizard.Knows("Superior Bond") || wizard.Core.UsedToday("Superior Bond") > 0)
                return 0;
            return wizard.Core.SpellSlotsUsed.Where(s => s.Value > 0 && s.Key <= SpellSlots.HighestRank(wizard.Level) - 2).Select(s => s.Key).DefaultIfEmpty(0).Max();
        }
    }
}
