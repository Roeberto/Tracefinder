using System;
using System.Collections.Generic;
using System.Linq;
using Tracefinder.Character;
using Tracefinder.Gameplay;
using Tracefinder.Items;

namespace Tracefinder.Combat
{
    // Featy alchemika, śledczego, championa i kapłana z poziomów 12-20. Źródło: dane Foundry, packs/pf2e/feats.
    public partial class Encounter
    {
        private const string GrudgeName = "Gniew championa";
        private const string CounterName = "Blessed Counterstrike";
        private const string CounterKind = "strikeweak";
        private const string TouchName = "Rejuvenating Touch";
        private const string ResurrectName = "Resurrectionist";
        private const string DidacticName = "Didactic Strike";
        private const string ReflexesName = "Divine Reflexes";
        private const string MegaBomb = "Mega Bomb";
        private const string ExploitiveBomb = "Exploitive Bomb";
        private const string FactsKey = "just-the-facts";
        private const int MegaBombFeet = 60;
        private const int MegaBlastFeet = 30;
        private const int EternalAuraFeet = 15;

        // Zmiany, które działają tylko na Heal i Harm, więc ze Spellshape Channel są darmowe
        private static readonly HashSet<string> ChannelShapes = ["Cast Down", "Divine Infusion", "Heroic Recovery", "Martyr", "Defensive Recovery", "Ebb and Flow", "Echoing Channel"];

        private readonly List<(Cast Cast, HashSet<Combatant> Failed, HashSet<Combatant> Tried)> _eternalBanes = new();
        private (Combatant Seer, int Round, int Turn) _clarity;

        // ---------- katalog ----------

        private static CombatAction[] DevotedFeats() =>
        [
            // ---------- champion ----------
            Feat(CounterName, 1, StrikeNeed.Any, c =>
            {
                c.Unit.Memory.Provoker = null;
                return c.Encounter.StrikeAction(c, new StrikeSpec { ExtraDice = 1, Zealous = true }, r =>
                {
                    if (!r.Hit || c.Target.IsOut)
                        return "";
                    ActiveEffect opening = Timed(CounterName, c.Unit, EffectEnd.SourceTurnStart);
                    opening.Modifiers.Add(new EffectModifier(CounterKind, [], c.Unit.Level / 2));
                    c.Target.AddEffect(opening);
                    return $" {c.Target.Name}: słabość {c.Unit.Level / 2} na ciosy drużyny.";
                });
            }, flourish: true, refusal: c => c.Unit.Memory.Provoker is not { IsOut: false } foe ? "Najpierw wróg musi wywołać reakcję championa."
                : c.Target != null && c.Target != foe ? $"Reakcję wywołał {foe.Name}." : null),
            Feat("Gruesome Strike", 1, StrikeNeed.Any, c =>
            {
                c.Target.Memory.UsedThisFight.Add("gruesome:" + c.Encounter._order.IndexOf(c.Unit));
                return c.Encounter.StrikeAction(c, new StrikeSpec { DoublesGrudge = true }, r =>
                {
                    if (!r.Hit || c.Target.IsOut)
                        return "";
                    Check.Result save = c.Encounter.AbilitySave(c.Unit, c.Target, SaveType.Fortitude, DcOf(c.Unit));
                    if (save.Degree <= DegreeOfSuccess.Failure)
                        Inflict(c.Target, Condition.Drained, 1);
                    return $" Gruesome Strike: {DegreeName(save.Degree)}.";
                });
            }, refusal: c => c.Target == null ? c.Encounter._order.Any(o => !o.IsOut && BearsGrudge(c.Unit, o)) ? null : NoGrudge
                : !BearsGrudge(c.Unit, c.Target) ? NoGrudge
                : c.Target.Memory.UsedThisFight.Contains("gruesome:" + c.Encounter._order.IndexOf(c.Unit)) ? "Ten cel jest już odporny." : null),
            new CombatAction
            {
                Name = "Ultimate Mercy", Requires = "Ultimate Mercy", Group = ActionGroup.Class, Cost = 2, Manipulate = true, Summary = FeatList.Summaries["Ultimate Mercy"],
                Refusal = c => HandsRank(c.Player) == 0 ? "Potrzebny jest punkt skupienia i Lay on Hands." : c.Encounter.FreshlySlain(c.Unit, 1) == null ? NoSlain : null,
                Run = c =>
                {
                    Combatant fallen = c.Encounter.FreshlySlain(c.Unit, 1);
                    int rank = HandsRank(c.Player);
                    c.Player.Core.ConsumeSlot(LayOnHands, rank, c.Player.ClassStats);
                    c.Encounter.Revive(fallen, 1);
                    int healed = c.Encounter.HealUnit(fallen, 6 * rank);
                    AddModifier(fallen, c.Unit, "Lay on Hands", EffectEnd.SourceTurnStart, 1, "ac", 2, "status");
                    return c.Encounter.Done($"{c.Unit.Name} przywraca życie: {fallen.Name}, {healed + 1} HP.");
                }
            },

            // ---------- kapłan ----------
            Spellshape("Defensive Recovery"),
            Spellshape("Ebb and Flow"),
            Spellshape("Echoing Channel"),
            Feat("Channeling Block", 0, StrikeNeed.None, c =>
            {
                c.Unit.Memory.ChannelsBlock = true;
                return c.Encounter.Done($"{c.Unit.Name} przeleje Heal albo Harm w następny blok tarczą.");
            }, target: ActionTarget.None, refusal: c => c.Unit.Memory.ChannelsBlock ? "To już przygotowane."
                : !c.Unit.ShieldRaised || !c.Unit.HasShield ? "Najpierw podnieś tarczę." : BlockSpellFor(c.Player) == null ? "Brak zaklęć Heal i Harm." : null),

            // ---------- śledczy ----------
            Feat("Empiricist's Eye", 1, StrikeNeed.None, c =>
            {
                foreach (Combatant ally in c.Encounter._order.Where(a => a != c.Unit && a.Side == c.Unit.Side && !a.IsOut))
                    c.Target.AddEffect(new ActiveEffect { Name = $"Empiricist's Eye ({c.Encounter._order.IndexOf(ally)})", Source = c.Unit, End = EffectEnd.SourceTurnStart, Turns = 1, OffGuardTo = ally });
                return c.Encounter.Done($"{c.Unit.Name} wskazuje luki w obronie: {c.Target.Name} jest off-guard wobec sojuszników.");
            }, range: 1000, refusal: c => c.Encounter._order.Any(a => a != c.Unit && a.Side == c.Unit.Side && !a.IsOut) ? null : "Nie ma sojusznika, który by skorzystał."),
            Feat("Just as Planned", 0, StrikeNeed.None, c =>
            {
                c.Unit.Memory.UsedThisFight.Add("Just as Planned");
                c.Unit.Memory.PlansTwice = true;
                return c.Encounter.Done($"{c.Unit.Name} przewiduje ruchy wroga: następny Devise a Stratagem to dwa rzuty.");
            }, target: ActionTarget.None, refusal: c => c.Unit.Memory.UsedThisFight.Contains("Just as Planned") ? "Raz na walkę."
                : c.Unit.Memory.UsedThisTurn.Contains("Devise a Stratagem") ? "Plan na tę turę już jest." : null),
            Feat("Reason Rapidly", 1, StrikeNeed.None, c =>
                c.Encounter.Done(string.Join(" ", c.Encounter.Unstudied(c.Unit).Take(5).ToList().Select(o => c.Encounter.RecallText(c.Unit, o)))),
                concentrate: true, target: ActionTarget.None, refusal: c => c.Encounter.Unstudied(c.Unit).Any() ? null : "Nie widać nikogo nieznanego."),
            SurgicalShock("niezdarność", Condition.Clumsy),
            SurgicalShock("otępienie", Condition.Stupefied),

            // ---------- alchemik ----------
            Additive("Debilitating Bomb: osłabienie 2", "True Debilitating Bomb", "True Debilitating Bomb"),
            Additive("Debilitating Bomb: otępienie 2", "True Debilitating Bomb", "True Debilitating Bomb"),
            Additive("Debilitating Bomb: szybkość 15", "True Debilitating Bomb", "True Debilitating Bomb"),
            Additive(ExploitiveBomb, ExploitiveBomb, ExploitiveBomb),
            Additive(MegaBomb, MegaBomb, MegaBomb, 1),
            new CombatAction
            {
                Name = "Miracle Worker", Requires = "Miracle Worker", Group = ActionGroup.Class, Manipulate = true, Summary = FeatList.Summaries["Miracle Worker"],
                Refusal = c => c.Unit.Memory.UsedThisFight.Contains("Miracle Worker") ? "Raz na walkę."
                    : StrongElixir(c.Player) == null ? "Potrzebny jest Major albo True Elixir of Life." : c.Encounter.FreshlySlain(c.Unit, 2) == null ? NoSlain : null,
                Run = c =>
                {
                    Combatant fallen = c.Encounter.FreshlySlain(c.Unit, 2);
                    c.Unit.Memory.UsedThisFight.Add("Miracle Worker");
                    c.Player.Core.SpendItem(StrongElixir(c.Player));
                    c.Encounter.Revive(fallen, 1);
                    return c.Encounter.Done($"{c.Unit.Name} wlewa eliksir: {fallen.Name} wraca do życia z 1 HP.");
                }
            }
        ];

        private const string NoGrudge = "Ciosy muszą mieć dodatkowe obrażenia z reakcji championa.";
        private const string NoSlain = "Obok nie ma sojusznika, który dopiero co zginął.";

        // ---------- przebieg walki ----------

        private void PrepareDevotedFeats(PlayerCombatant unit)
        {
            if (unit.Knows("Aura of Determination"))
                RaiseChampionAura(unit, "Aura of Determination", new EffectModifier("mod", ["saves.mental", "saves.morph", "saves.polymorph"], 1, "status"));
            if (unit.Knows("Aura of Life"))
                RaiseChampionAura(unit, "Aura of Life", new EffectModifier("res", ["void"], 5), new EffectModifier("mod", ["saves.void"], 1, "status"));
            if (unit.Knows("Aura of Righteousness"))
                RaiseChampionAura(unit, "Aura of Righteousness", new EffectModifier("res", ["unholy"], 5));
            if (unit.Knows("Shield Paragon") && unit.HasShield)
                unit.ShieldRaised = true;
            if (unit.Knows("Eternal Blessing"))
                RaiseEternalAura(unit, "Bless", null);
            if (unit.Knows("Eternal Bane"))
            {
                HashSet<Combatant> failed = new();
                _eternalBanes.Add((RaiseEternalAura(unit, "Bane", failed), failed, new()));
            }
            RefreshAreas();
        }

        private void RaiseChampionAura(Combatant champion, string name, params EffectModifier[] modifiers)
        {
            _zones.Add(new ActiveZone
            {
                Name = name, Caster = champion, Turns = 1000, FollowsChampion = true, AuraFeet = ChampionAura(champion), Filter = u => u.Side == champion.Side,
                EffectFor = () =>
                {
                    ActiveEffect grace = new() { Name = name, Source = champion, FromArea = true };
                    grace.Modifiers.AddRange(modifiers);
                    return grace;
                }
            });
        }

        private Cast RaiseEternalAura(PlayerCombatant cleric, string spell, HashSet<Combatant> failed)
        {
            Cast cast = new() { Caster = cleric, Spell = SpellList.Named(spell), Rank = (cleric.Level + 1) / 2, Actions = 2, Point = cleric.Position, Attack = cleric.SpellAttack, Dc = cleric.SpellDc };
            ActiveZone zone = PlaceZone(cast, failed);
            zone.AuraFeet = EternalAuraFeet;
            zone.Turns = 1000;
            return cast;
        }

        private void StartDevotedTurn(Combatant unit)
        {
            // Uproszczenie: wróg rzuca przeciw stałemu Bane raz, na początku swojej pierwszej tury w aurze
            foreach ((Cast cast, HashSet<Combatant> failed, HashSet<Combatant> tried) in _eternalBanes)
            {
                if (cast.Caster.Side != unit.Side && !cast.Caster.IsOut && BattleGrid.DistanceFeet(cast.Caster, unit) <= EternalAuraFeet && Grid.HasLineOfSight(cast.Caster, unit) && tried.Add(unit))
                {
                    Write($"Eternal Bane: {ResistAura(cast, unit, failed)}.");
                    RefreshAreas();
                }
            }
            if (unit.Knows(ReflexesName))
                unit.Memory.SpareReactions.Add(ReflexesName);
            if (unit.Effects.FirstOrDefault(e => e.Name == TouchName) is ActiveEffect touch)
                RefreshTouch(unit, touch.Source);
        }

        private static void RefreshTouch(Combatant unit, Combatant champion)
        {
            ActiveEffect vigor = Timed(TouchName + " (HP)", champion, EffectEnd.TargetTurnStart);
            vigor.Modifiers.Add(new EffectModifier("temp", [], 10));
            unit.AddEffect(vigor);
        }

        private static void LoseDevotion(Combatant fallen) => RemoveWhere(fallen, e => e.Name is TouchName or ResurrectName);

        // ---------- powrót do życia ----------

        private static readonly Spell LayOnHands = SpellList.Named("Lay on Hands");

        private static int HandsRank(PlayerCombatant unit) => unit.Core.CastingRanks(LayOnHands, unit.ClassStats).FirstOrDefault();

        private static Consumable StrongElixir(PlayerCombatant unit) => BestElixir(unit) is Consumable { Name: "Major Elixir of Life" or "True Elixir of Life" } elixir ? elixir : null;

        private Combatant FreshlySlain(Combatant healer, int rounds)
        {
            return _order.Where(o => o != healer && o.Side == healer.Side && o is PlayerCombatant && o.Health.IsDead && o.SwallowedBy == null && Round - o.Memory.DiedRound <= rounds && BattleGrid.DistanceFeet(o, healer) <= 5)
                .OrderByDescending(o => o.Memory.DiedRound).FirstOrDefault();
        }

        private void NoteDeaths()
        {
            foreach (Combatant unit in _order.Where(o => o.Health.IsDead && o.Memory.DiedRound == 0))
                unit.Memory.DiedRound = Round;
        }

        private void Revive(Combatant unit, int hp)
        {
            unit.Health.Restore(hp, 0, 1, unit.Health.HeroPoints);
            unit.Memory.DiedRound = 0;
            MakeRoom(unit);
        }

        // Alchemical Revivification. Uproszczenie: wraca od razu, a nie na początku swojej tury, i bez mutagenu.
        private bool Revivify(Combatant unit)
        {
            if (!unit.Health.IsDead || !unit.Knows("Alchemical Revivification") || !unit.Effects.Any(e => e.Item?.Traits.Contains("elixir") == true) || !unit.Memory.UsedThisFight.Add("Alchemical Revivification"))
                return false;
            RemoveWhere(unit, e => e.Item?.Traits.Contains("alchemical") == true || e.Item?.Traits.Contains("elixir") == true);
            Revive(unit, 1);
            int healed = HealUnit(unit, DiceFormula.Roll(ItemCatalog.Consumables.First(i => i.Name == "True Elixir of Life").HealingFormula), false);
            Write($"{unit.Name}: eliksiry we krwi przywracają życie, {healed + 1} HP.");
            return true;
        }

        // ---------- champion ----------

        private static bool BearsGrudge(Combatant champion, Combatant foe) => foe.Effects.Any(e => e.Name == GrudgeName && e.Source == champion);

        private static void SpendChampionReaction(Combatant champion)
        {
            if (!champion.Memory.SpareReactions.Remove(ReflexesName))
                champion.Actions.UseReaction();
        }

        private static void NoteProvocation(Combatant champion, Combatant foe)
        {
            champion.Memory.Provoker = foe;
            if (champion.Knows("Swift Retribution"))
                champion.Memory.Retaliates = true;
        }

        // Aura of Faith: ciosy w aurze championa mają jego świętość
        private IEnumerable<string> FaithTags(Combatant attacker)
        {
            return _order.OfType<PlayerCombatant>().Where(p => p.Side == attacker.Side && !p.IsOut && p.Knows("Aura of Faith") && BattleGrid.DistanceFeet(p, attacker) <= ChampionAura(p))
                .Select(SanctityOf).Where(s => s != null);
        }

        private bool IsEscorted(Combatant mover) =>
            _order.Any(c => c != mover && c.Side == mover.Side && !c.IsOut && c.Knows("Swift Paragon") && BattleGrid.DistanceFeet(c, mover) <= ChampionAura(c));

        // Divine Wall: pola obok championa z tarczą są trudnym terenem dla jego wrogów
        private Func<GridPos, bool> RoughGround(Combatant unit)
        {
            List<Combatant> walls = _order.Where(c => c.Side != unit.Side && !c.IsOut && c.HasShield && c.Knows("Divine Wall")).ToList();
            return walls.Count == 0 ? IsDifficult : pos => IsDifficult(pos) || walls.Any(w => BattleGrid.DistanceFeet(w, pos) <= 5);
        }

        private static int SacredResistance(Combatant source, Combatant target, string type)
        {
            if (type is not ("bludgeoning" or "piercing" or "slashing") || !target.Knows("Sacred Defender"))
                return 0;
            return source != null && Opposes(SanctityOf(target as PlayerCombatant), source) ? 10 : 5;
        }

        private static Check.Result DenyLuck(Combatant target, Check.Result roll)
        {
            return roll.Natural == 20 && target.Knows("Sacred Defender") ? Check.Evaluate(10, roll.Total, roll.Dc) with { Natural = 20 } : roll;
        }

        // Shield of Grace: resztę obrażeń po bloku champion bierze na pół z sojusznikiem, o ile sam przez to nie padnie
        private int ShareWound(Combatant champion, Combatant struck, int amount, ref string extras)
        {
            int share = amount / 2;
            if (champion == struck || share <= 0 || !champion.Knows("Shield of Grace") || champion.Health.CurrentHp + champion.TemporaryHp <= share)
                return amount;
            int absorbed = champion.AbsorbWithTemporaryHp(share);
            champion.Health.TakeDamage(share - absorbed);
            extras += $" {champion.Name} przejmuje {share} obrażeń.";
            return amount - share;
        }

        // ---------- ciosy ----------

        // Słabość z Blessed Counterstrike i odporność ominięta przez Strategic Bypass albo Exploitive Bomb
        private static List<DamagePart> DevotedParts(Combatant attacker, Combatant target, List<DamagePart> parts, StrikeSpec spec, StrikeResult result)
        {
            int opening = target.Effects.Where(e => e.Source?.Side == attacker.Side).SelectMany(e => e.Modifiers).Where(m => m.Kind == CounterKind).Select(m => m.Value).DefaultIfEmpty(0).Max();
            if (opening > 0 && parts.Count > 0)
                parts[0] = parts[0] with { Amount = parts[0].Amount + opening };
            int bypass = spec.BypassResistance;
            if (result.Stratagem && attacker is PlayerCombatant sleuth && sleuth.Knows("Strategic Bypass"))
                bypass = Math.Max(bypass, sleuth.Core.AbilityModifier(AbilityScore.Intelligence));
            return bypass <= 0 ? parts : parts.Select(p => p.Amount <= 0 ? p : p with { Amount = p.Amount + Math.Min(target.Resistance(p.Type), bypass) }).ToList();
        }

        private static IEnumerable<DamagePart> GruesomeDamage(Combatant attacker, Combatant target, StrikeSpec spec)
        {
            return spec.DoublesGrudge ? target.Effects.Where(e => e.Name == GrudgeName && e.Source == attacker && e.SourceDamage.Amount > 0).Select(e => new DamagePart(e.SourceDamage.Amount, e.SourceDamage.Type ?? "spirit")) : [];
        }

        private static int LessonDamage(Combatant attacker, Combatant target, ref string extras)
        {
            if (!target.Effects.Any(e => e.OffGuardTo == attacker && e.Name.StartsWith(DidacticName)) || target.HasImmunity("precision"))
                return 0;
            extras += " Didactic Strike.";
            return Dice.Roll(Dice.DiceSize.D6, 2);
        }

        private string AfterDevotedStrike(Combatant attacker, Combatant target, StrikeOption strike, StrikeSpec spec, bool critical, StrikeResult result)
        {
            if (!result.Hit)
                return "";
            string text = "";
            if (critical && !target.IsOut && attacker.Knows("Instrument of Slaughter") && BearsGrudge(attacker, target))
            {
                Bleed(target, $"2d{Dice.NumerOfSides(strike.Weapon.DamageDice)}");
                text += " Instrument of Slaughter: krwawienie.";
            }
            if (critical && spec.Zealous && !target.IsOut && attacker.Knows("Instrument of Zeal"))
            {
                Afflict(target, attacker, "Instrument of Zeal", Condition.Slowed, 1, EffectEnd.TargetTurnEnd, Current == target ? 2 : 1);
                text += $" Instrument of Zeal: {target.Name} zwalnia.";
            }
            if (attacker.Side == target.Side || target is not PlayerCombatant cleric)
                return text;
            bool melee = !result.Thrown && strike.Weapon.Kind == WeaponKind.Melee;
            if (melee && result.Dealt > 0 && !attacker.IsOut && cleric.Knows("Sapping Symbol") && cleric.Effects.Any(e => e.Name == "Raise Symbol") && CanReact(cleric, evenRestrained: true) && attacker.Memory.UsedThisFight.Add("sapped"))
            {
                cleric.Actions.UseReaction();
                Check.Result roll = Check.Roll(SkillOf(cleric, SkillName.Religion), 10 + attacker.SaveBonus(SaveType.Will));
                text += $" Sapping Symbol: {DegreeName(roll.Degree)}.";
                // Uproszczenie: do końca następnej tury kapłana zamiast do odejścia od niego
                if (roll.Degree >= DegreeOfSuccess.Success)
                    Afflict(attacker, cleric, "Sapping Symbol", Condition.Enfeebled, roll.Degree == DegreeOfSuccess.CriticalSuccess ? 2 : 1, EffectEnd.SourceTurnEnd, UntilNextTurnEnd(cleric));
            }
            return text + PunishBlow(attacker, cleric);
        }

        // Inviolable
        private string PunishBlow(Combatant attacker, Combatant target)
        {
            if (!target.Knows("Inviolable") || attacker.IsOut || attacker.Side == target.Side)
                return "";
            string sanctity = SanctityOf(target as PlayerCombatant);
            int dealt = DealDamage(target, attacker, [new DamagePart(Dice.Roll(Dice.DiceSize.D6, 3), "spirit")], tags: sanctity == null ? null : [sanctity]);
            return $" Inviolable: {attacker.Name} traci {dealt} HP.";
        }

        // Avatar's Protection. Uproszczenie: gra używa go sama, gdy cios krytyczny spada na kapłana mającego najwyżej połowę HP.
        private Check.Result CallAvatar(Combatant attacker, Combatant target, Check.Result roll, ref string extras)
        {
            if (roll.Degree != DegreeOfSuccess.CriticalSuccess || attacker.Side == target.Side || target is not PlayerCombatant { Form: null } cleric || !cleric.Knows("Avatar's Protection")
                || cleric.Health.CurrentHp * 2 > cleric.Health.MaxHp || !CanReact(cleric, evenRestrained: true))
                return roll;
            Spell avatar = SpellList.Named("Avatar");
            int rank = cleric.Core.CastingRanks(avatar, cleric.ClassStats).FirstOrDefault();
            List<OptionValue> forms = rank == 0 ? [] : Spellcasting.ChoicesFor(cleric.Core, cleric.ClassStats, avatar, rank);
            if (forms.Count == 0)
                return roll;
            cleric.Actions.UseReaction();
            cleric.Core.ConsumeSlot(avatar, rank, cleric.ClassStats);
            Write($"Avatar's Protection! {Resolve(new Cast { Caster = cleric, Spell = avatar, Rank = rank, Actions = avatar.Actions, Choice = forms[0].Value, Point = cleric.Position, Attack = cleric.SpellAttack, Dc = cleric.SpellDc }, cleric)}");
            extras += " Avatar's Protection: zwykłe trafienie.";
            return roll with { Degree = DegreeOfSuccess.Success };
        }

        // ---------- kapłan ----------

        private static Spell BlockSpellFor(PlayerCombatant unit) => FontSpells.FirstOrDefault(s => unit.Core.CastingRanks(s, unit.ClassStats).Count > 0);

        // Channeling Block: 1k8 twardości za rangę zużytego zaklęcia
        private static int ChannelHardness(Combatant blocker, int amount, ref string extras)
        {
            if (!blocker.Memory.ChannelsBlock || amount <= blocker.ShieldHardness || blocker is not PlayerCombatant cleric || BlockSpellFor(cleric) is not Spell spell)
                return 0;
            blocker.Memory.ChannelsBlock = false;
            int rank = cleric.Core.CastingRanks(spell, cleric.ClassStats)[0];
            cleric.Core.ConsumeSlot(spell, rank, cleric.ClassStats);
            int hardness = Dice.Roll(Dice.DiceSize.D8, rank);
            extras += $" Channeling Block: twardość +{hardness}.";
            return hardness;
        }

        // Fast Channel: wersja za 3 akcje kosztuje 2. Ile akcji oszczędza kapłan na tym zaklęciu.
        private static int ChannelDiscount(Combatant unit, Spell spell, int actions)
        {
            return actions == 3 && unit is PlayerCombatant cleric && FontSpells.Contains(spell) && cleric.Knows("Fast Channel") && cleric.Core.IsFontSpell(spell) ? 1 : ShapeDiscount(unit, spell, actions);
        }

        // Ile akcji naprawdę kosztuje to zaklęcie, dla przycisków na ekranie
        public int SpellCost(Spell spell, int actions) => Current == null || spell == null ? actions : actions - ChannelDiscount(Current, spell, actions);

        private Check.Result ForeseeMind(Combatant unit, Check.Result roll, bool mental)
        {
            if (!mental || roll.Degree >= DegreeOfSuccess.Success || !CanReact(unit, evenRestrained: true))
                return roll;
            bool own = unit.Knows("Premonition of Clarity") && unit.Memory.UsedThisFight.Add("Premonition of Clarity");
            // Uproszczenie: sojusznik korzysta tylko wtedy, gdy rzuca po kapłanie
            bool shared = !own && _clarity.Seer is { IsOut: false } seer && seer != unit && seer.Side == unit.Side && _clarity.Round == Round && _clarity.Turn == _turnIndex && BattleGrid.DistanceFeet(seer, unit) <= 15;
            if (!own && !shared)
                return roll;
            unit.Actions.UseReaction();
            if (own && unit.Knows("Shared Clarity"))
                _clarity = (unit, Round, _turnIndex);
            Write($"{unit.Name}: Premonition of Clarity, rzut jeszcze raz z premią 2.");
            return Check.Roll(roll.Total - roll.Natural + 2, roll.Dc);
        }

        // Kto poza wskazanym celem skorzysta na Heal albo Harm: ranny sojusznik albo najbliższy wróg, którego to zrani
        private Combatant ChannelPartner(PlayerCombatant caster, Spell spell, int feet, Combatant except, bool heals)
        {
            IEnumerable<Combatant> near = _order.Where(o => o != except && !o.Health.IsDead && o.SwallowedBy == null && BattleGrid.DistanceFeet(caster, o) <= feet && (o == caster || Grid.HasLineOfSight(caster, o)));
            return heals
                ? near.Where(o => o.Side == caster.Side && HealsTarget(spell, o) && o.Health.CurrentHp < o.Health.MaxHp).OrderBy(o => (double)o.Health.CurrentHp / o.Health.MaxHp).FirstOrDefault()
                : near.Where(o => o.Side != caster.Side && !o.IsOut && (!HealsTarget(spell, o) || Castigates(caster, spell, o))).OrderBy(o => BattleGrid.DistanceFeet(caster, o)).FirstOrDefault();
        }

        private string ChannelTo(PlayerCombatant caster, Spell spell, int rank, int actions, Combatant target) =>
            Affect(new Cast { Caster = caster, Spell = spell, Rank = rank, Actions = actions, Point = target.Position, Attack = caster.SpellAttack, Dc = caster.SpellDc }, target, 0);

        private string DevotedShape(PlayerCombatant caster, string shape, Spell spell, SpellTrace trace)
        {
            if (!FontSpells.Contains(spell) || trace.Target == null || trace.Actions > 2)
                return "";
            bool harmed = trace.Target.Side != caster.Side;
            switch (shape)
            {
                case "Defensive Recovery" when trace.Healed.Count == 1:
                    ActiveEffect shelter = Timed(shape, caster, EffectEnd.SourceTurnStart);
                    shelter.Modifiers.Add(new EffectModifier("mod", ["ac", "saves"], 2, "status"));
                    trace.Healed[0].AddEffect(shelter);
                    return $" Defensive Recovery: {trace.Healed[0].Name} +2 do AC i rzutów obronnych.";
                case "Ebb and Flow":
                    return ChannelPartner(caster, spell, spell.RangeAt(trace.Rank, trace.Actions), trace.Target, harmed) is Combatant other ? $" Ebb and Flow: {ChannelTo(caster, spell, trace.Rank, trace.Actions, other)}." : "";
                case "Echoing Channel" when trace.Actions == 2:
                    int feet = spell.RangeAt(trace.Rank, 2);
                    Combatant echo = ChannelPartner(caster, spell, feet, trace.Target, !harmed) ?? ChannelPartner(caster, spell, feet, trace.Target, harmed);
                    return echo == null ? "" : $" Echoing Channel: {ChannelTo(caster, spell, trace.Rank, 1, echo)}.";
                default:
                    return "";
            }
        }

        private static string AfterDevotedCasting(PlayerCombatant caster, Spell spell, SpellTrace trace)
        {
            if (spell.Script == "lay-on-hands" && caster.Knows(TouchName) && trace.Target is { IsOut: false } healed && healed != caster && healed.Side == caster.Side)
            {
                ActiveEffect touch = Timed(TouchName, caster, EffectEnd.TargetTurnEnd, 10);
                touch.Modifiers.Add(new EffectModifier("rejuvenate", [], 10));
                healed.AddEffect(touch);
                RefreshTouch(healed, caster);
                return $" Rejuvenating Touch: {healed.Name} zyskuje co turę 10 tymczasowych HP.";
            }
            if (!spell.IsFocus || !spell.Traits.Contains("cleric") || !caster.Knows("Deity's Protection"))
                return "";
            ResistUntil(caster, "Deity's Protection", "all-damage", trace.Rank, EffectEnd.SourceTurnStart, 1);
            return $" Deity's Protection: odporność {trace.Rank} na wszystko.";
        }

        // Resurrectionist: ocucony zdrowieje dalej sam
        private static void KeepHealing(Combatant caster, Combatant unit)
        {
            if (!caster.Knows(ResurrectName) || unit.IsOut)
                return;
            ActiveEffect renewal = Timed(ResurrectName, caster, EffectEnd.SourceTurnStart, 10);
            renewal.Modifiers.Add(new EffectModifier("regen", [], 5));
            unit.AddEffect(renewal);
        }

        // Rebounding Smite: energia chybionego ciosu trafia w kogoś innego w zasięgu ręki
        private string Rebound(PlayerCombatant cleric, Combatant missed, Spell spell, int rank)
        {
            if (!cleric.Knows("Rebounding Smite") || cleric.IsOut)
                return "";
            Combatant other = ChannelPartner(cleric, spell, 5, missed, false) ?? ChannelPartner(cleric, spell, 5, missed, true);
            return other == null ? "" : $" Rebounding Smite: {ChannelTo(cleric, spell, rank, 1, other)}.";
        }

        // Shared Replenishment: gdy kapłan ma już zapas, dostaje go sojusznik obok
        private Combatant ReplenishTarget(PlayerCombatant cleric, int amount)
        {
            if (!cleric.Knows("Shared Replenishment") || cleric.TemporaryHp < amount)
                return cleric;
            return _order.Where(a => a != cleric && a.Side == cleric.Side && !a.IsOut && a.TemporaryHp < amount && BattleGrid.DistanceFeet(a, cleric) <= 10)
                .OrderBy(a => (double)a.Health.CurrentHp / a.Health.MaxHp).FirstOrDefault() ?? cleric;
        }

        // ---------- śledczy ----------

        private IEnumerable<Combatant> Unstudied(Combatant unit)
        {
            return _order.Where(o => o.Side != unit.Side && !o.IsOut && !unit.Memory.Recalled.Contains(o) && !o.IsHiddenFrom(unit) && Grid.HasLineOfSight(unit, o)).OrderBy(o => BattleGrid.DistanceFeet(unit, o));
        }

        private static CombatAction SurgicalShock(string kind, Condition condition) => new()
        {
            Name = $"Surgical Shock: {kind}", Requires = "Surgical Shock", Group = ActionGroup.Class, Target = ActionTarget.Enemy, RangeFeet = 5, Summary = FeatList.Summaries["Surgical Shock"],
            Refusal = c => c.Target?.Memory.UsedThisFight.Contains("Surgical Shock") == true ? "Ten cel jest już odporny." : null,
            Run = c =>
            {
                int bonus = SkillOf(c.Unit, SkillName.Medicine) + PenaltyFor(c.Unit, c.Target, false, c.Unit.Actions.AttacksThisTurn);
                RegisterAttack(c.Unit);
                Check.Result roll = Check.Roll(bonus, 10 + c.Target.SaveBonus(SaveType.Fortitude));
                string text = $"{c.Unit.Name} uderza w czuły punkt: {c.Target.Name}, {RollText(roll, bonus)}.";
                if (roll.Degree >= DegreeOfSuccess.Success)
                {
                    int value = roll.Degree == DegreeOfSuccess.CriticalSuccess ? 3 : 2;
                    c.Target.Memory.UsedThisFight.Add("Surgical Shock");
                    c.Encounter.Afflict(c.Target, c.Unit, "Surgical Shock", condition, value, EffectEnd.SourceTurnEnd, 2);
                    text += $" {Conditions.DisplayName(condition)} {value}.";
                }
                else if (roll.Degree == DegreeOfSuccess.Failure)
                {
                    ActiveEffect opening = new() { Name = "Surgical Shock", Source = c.Unit, End = EffectEnd.SourceTurnEnd, Turns = 1, SingleUse = true };
                    opening.Modifiers.Add(new EffectModifier("mod", ["attack"], 1, "circumstance"));
                    c.Unit.AddEffect(opening);
                }
                else
                    c.Encounter.TriggerReactiveStrikes(c.Unit, manipulate: true);
                return c.Encounter.Done(text);
            }
        };

        // ---------- alchemik ----------

        // Mega Bomb: każdy w obszarze rzuca na Reflex i dostaje obrażenia jak główny cel, razem z rozbryzgiem
        private string Detonate(PlayerCombatant player, Combatant target, Consumable bomb, StrikeOption strike, int splash)
        {
            List<string> texts = new();
            int rolled = bomb.Bomb.Formula == null ? 0 : DiceFormula.Roll(bomb.Bomb.Formula);
            foreach (Combatant unit in _order.Where(o => !o.IsOut && BattleGrid.DistanceFeet(o, target) <= MegaBlastFeet && (o == target || Grid.HasLineOfSight(target, o))).ToList())
            {
                if (bomb.Bomb.OnlyUndead > 0 && !unit.IsUndead)
                    continue;
                Check.Result save = AbilitySave(player, unit, SaveType.Reflex, player.ClassDc);
                int dealt = DealDamage(player, unit, Healing.HalvedOrScaled(rolled + splash, save.Degree), strike.EnergyType, save.Degree == DegreeOfSuccess.CriticalFailure);
                texts.Add($"{unit.Name} {DegreeName(save.Degree)}, -{dealt} HP" + (save.Degree <= DegreeOfSuccess.Failure && !unit.IsOut ? BombEffects(player, unit, bomb, false, true).TrimEnd('.') : ""));
            }
            return string.Join("; ", texts);
        }

        // Mutant Innervation: Cognitive Mutagen pomaga też w innych umiejętnościach. Reszta skutków nie dotyczy walki.
        private static string Innervate(PlayerCombatant player, Consumable item)
        {
            if (!player.Knows("Mutant Innervation") || !item.Name.EndsWith("Cognitive Mutagen") || player.Effects.LastOrDefault(e => e.Item == item) is not ActiveEffect mutagen)
                return "";
            int bonus = mutagen.Modifiers.Where(m => m.Value > 0 && m.Stats.Any(s => s.StartsWith("skill."))).Select(m => m.Value).DefaultIfEmpty(0).Max();
            if (bonus == 0)
                return "";
            mutagen.Modifiers.Add(new EffectModifier("mod", ["skill.deception", "skill.diplomacy", "skill.intimidation", "skill.medicine", "skill.nature", "skill.performance", "skill.religion", "skill.survival"], bonus, "item"));
            return $", +{bonus} do pozostałych umiejętności";
        }
    }
}
