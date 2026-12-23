using System;
using System.Collections.Generic;
using System.Linq;
using Tracefinder.Character;
using Tracefinder.Gameplay;
using Tracefinder.Items;

namespace Tracefinder.Combat
{
    // Magia krwi, kompozycje i featy klas rzucających zaklęcia do poziomu 10. Źródło: dane Foundry, packs/pf2e/{feats,class-features}.
    public partial class Encounter
    {
        private const string BloodName = "Blood Magic";
        private const string ReachShape = "Knowledge of Shapes: zasięg";
        private const string WidenShape = "Knowledge of Shapes: obszar";
        private const string MenhirName = "Raise Menhir: ";
        private const string ArrayName = "Spell Protection Array";
        private const string MeddlingName = "Meddling Futures";
        private const string VisionsKind = "visions";

        // Skutek magii krwi: skąd go postać zna i czy dotyka wroga, czy jej samej
        private sealed record BloodEffect(string Name, string Source, bool OnFoe, string Summary);

        private static readonly BloodEffect[] BloodEffects =
        [
            new("Eerie Veil: wróg", "Bloodline: Aberrant", true, "cel ma -1 do Will przez rundę"),
            new("Eerie Veil: ty", "Bloodline: Aberrant", false, "+2 do Will przez rundę"),
            new("Divine Aura", "Bloodline: Angelic", false, "+1 do rzutów obronnych przez rundę"),
            new("Corruption of Sin: wróg", "Bloodline: Demonic", true, "cel ma -1 do AC przez rundę"),
            new("Corruption of Sin: ty", "Bloodline: Demonic", false, "+2 do Zastraszania przez rundę"),
            new("Tongue of Flame: wróg", "Bloodline: Diabolic", true, "cel dostaje 1 obrażenie od ognia za rangę zaklęcia"),
            new("Tongue of Flame: ty", "Bloodline: Diabolic", false, "+2 do Oszustwa przez rundę"),
            new("Scaly Hide", "Bloodline: Draconic", false, "+1 do AC przez rundę"),
            new("Elemental Fury: wróg", "Bloodline: Elemental", true, "cel dostaje 1 obrażenie za rangę zaklęcia, typ zależy od żywiołu"),
            new("Elemental Fury: ty", "Bloodline: Elemental", false, "+2 do Zastraszania przez rundę"),
            new("Cloak of Ribbons: ukrycie", "Bloodline: Fey", false, "ukrycie częściowe przez rundę"),
            new("Cloak of Ribbons: występ", "Bloodline: Fey", false, "+2 do Występów przez rundę"),
            new("Retributive Spite", "Bloodline: Hag", false, "pierwszy, kto cię zrani, dostaje 4 obrażenia psychiczne za rangę, a gdy nikt tego nie zrobi, masz tymczasowe HP"),
            new("Imperious Defense: AC", "Bloodline: Imperial", false, "+1 do AC przez rundę"),
            new("Imperious Defense: rzuty", "Bloodline: Imperial", false, "+1 do rzutów obronnych przez rundę"),
            new("Stolen Life: wróg", "Bloodline: Undead", true, "cel dostaje 1 obrażenie od pustki za rangę zaklęcia"),
            new("Stolen Life: ty", "Bloodline: Undead", false, "tymczasowe HP równe randze przez rundę"),
            new("Propelling Sorcery: krok", "Propelling Sorcery", false, "darmowy Step"),
            new("Propelling Sorcery: wróg", "Propelling Sorcery", true, "przesuwasz cel o 5 stóp"),
            new("Terraforming Trickery", "Terraforming Trickery", false, "pola wokół ciebie stają się trudnym terenem do twojej następnej tury"),
            new("Reflect Harm", "Reflect Harm", false, "pierwsze zaklęcie, które cię zrani, może zranić też rzucającego"),
            new("Explosion of Power", "Explosion of Power", false, "każdy do 5 stóp od ciebie dostaje 1k6 za rangę (Reflex)")
        ];

        // Te skutki zostają przy zaklinaczu, nawet gdy runa krwi leży na sojuszniku
        private static readonly string[] OwnBlood = ["Terraforming Trickery", "Reflect Harm", "Propelling Sorcery: krok", "Explosion of Power"];

        // ---------- katalog ----------

        private static CombatAction[] CasterFeats() =>
        [
            // ---------- zaklinacz ----------
            .. BloodEffects.Select(e => new CombatAction
            {
                Name = $"{BloodName}: {e.Name}", Requires = e.Source, Group = ActionGroup.Class, Cost = 0, Summary = $"Od teraz twoja magia krwi daje: {e.Summary}.",
                Available = u => KnownBlood(u).Count() > 1,
                Refusal = c => c.Unit.Memory.BloodChoice == e.Name ? "To już wybrany skutek." : null,
                Run = c =>
                {
                    c.Unit.Memory.BloodChoice = e.Name;
                    return new ActionResult(true, $"Magia krwi: {e.Summary}.");
                }
            }),
            Tap("wiedza", "arcane", ActionTarget.Enemy, 1000, "Wiedza o wrogu testem Arkanów.", c =>
                c.Encounter.Done(c.Encounter.RecallText(c.Unit, c.Target, 0, null, SkillName.Arcana)),
                c => c.Target != null && c.Unit.Memory.Recalled.Contains(c.Target) ? "Ta postać już próbowała." : null),
            Tap("krok", "divine", ActionTarget.None, 0, "Darmowy Step.", c =>
            {
                c.Unit.Actions.GrantFreeStep();
                return c.Encounter.Done($"{c.Unit.Name} daje się prowadzić krwi: darmowy krok.");
            }),
            Tap("mgła", "occult", ActionTarget.None, 0, "Dwa darmowe kroki.", c =>
            {
                c.Unit.Actions.GrantFreeStep();
                c.Unit.Actions.GrantFreeStep();
                return c.Encounter.Done($"{c.Unit.Name} otacza się mgłą: dwa darmowe kroki.");
            }),
            Tap("groźba", "primal", ActionTarget.Enemy, 30, "Demoralize testem Natury.", c =>
                c.Encounter.Done(c.Encounter.DemoralizeRoll(c.Unit, c.Target, SkillOf(c.Unit, SkillName.Nature, c.Target) - c.Encounter.SkillBonusFor(c.Unit, SkillName.Intimidation, "Demoralize", c.Target))),
                c => c.Target != null && c.Unit.Memory.Demoralized.Contains(c.Target) ? "Ten cel jest już uodporniony." : null),
            Feat("Anoint Ally", 1, StrikeNeed.None, c =>
            {
                c.Unit.Memory.Anointed = c.Target;
                return c.Encounter.Done($"{c.Unit.Name} rysuje runę krwi: {c.Target.Name} przejmuje magię krwi.");
            }, target: ActionTarget.Ally, range: 5, refusal: c => c.Target != null && (c.Target == c.Unit || c.Unit.Memory.Anointed == c.Target) ? "Wskaż innego sojusznika obok." : null),
            Feat("Bleed Out", 1, StrikeNeed.None, c => c.Encounter.BleedOut(c), range: 60, refusal: c => AfterSpell(c, t => t.Blood, "To zaklęcie nie poruszyło magii krwi.")),
            Spellshape("Split Shot"),
            Spellshape("Safeguard Spell"),
            Spellshape("Energy Fusion"),

            // ---------- wyrocznia ----------
            Cursed(MeddlingName, 0, c => c.Encounter.MeddleWithFutures(c), oncePerTurn: true),
            Cursed(ReachShape, 0, c => c.Encounter.Done($"{c.Unit.Name} sięga zaklęciem dalej."), c => c.Unit.Knows("Reach Spell") ? null : "Potrzebny jest Reach Spell.", feat: "Knowledge of Shapes"),
            Cursed(WidenShape, 0, c => c.Encounter.Done($"{c.Unit.Name} poszerza zaklęcie."), c => c.Unit.Knows("Widen Spell") ? null : "Potrzebny jest Widen Spell.", feat: "Knowledge of Shapes"),
            Cursed("Thousand Visions", 0, c =>
            {
                ActiveEffect visions = Timed("Thousand Visions", c.Unit, EffectEnd.SourceTurnStart, 10);
                visions.Modifiers.Add(new EffectModifier(VisionsKind, [], 1));
                c.Unit.AddEffect(visions);
                return c.Encounter.Done($"{c.Unit.Name} widzi tysiąc możliwych chwil.");
            }, c => c.Unit.HasModifier(VisionsKind) ? "Wizje już trwają." : null),
            Spellshape("Surging Might"),
            Cursed("Roll the Bones of Fate", 1, c => c.Encounter.RollTheBones(c), c => OncePerFight(c, "Roll the Bones of Fate")),
            Cursed("Trial by Skyfire", 1, c =>
            {
                ActiveEffect fire = Timed("Trial by Skyfire", c.Unit, EffectEnd.SourceTurnStart, 10);
                fire.Modifiers.Add(new EffectModifier("skyfire", [], 1));
                c.Unit.AddEffect(fire);
                return c.Encounter.Done($"{c.Unit.Name} ściąga ogień z nieba: na końcu każdej jego tury płoną wszyscy wokół.");
            }, c => c.Unit.HasModifier("skyfire") ? "Ogień już pada." : null),

            // ---------- bard ----------
            Spellshape("Harmonize"),
            Spellshape("Call and Response"),
            new CombatAction
            {
                Name = "Respond to the Call", Group = ActionGroup.Class, Concentrate = true, Summary = "Odpowiadasz na wezwanie barda: jego kompozycja trwa rundę dłużej.",
                Available = u => CallHeardBy(u) != null,
                Run = c => c.Encounter.RespondToCall(c)
            },
            Feat("Combat Reading", 1, StrikeNeed.None, c => c.Encounter.ReadCombatant(c), range: 1000, refusal: c =>
                c.Target != null && c.Unit.Memory.UsedThisFight.Contains("reading:" + c.Encounter._order.IndexOf(c.Target)) ? "Raz na walkę dla każdego celu."
                : c.Target != null && c.Encounter.ConcealmentDc(c.Unit, c.Target) > 0 ? "Cel musi być dobrze widoczny." : null),

            // ---------- druid ----------
            Spellshape("Snowdrift Spell"),
            Feat("Floral Restoration", 1, StrikeNeed.None, c =>
            {
                c.Player.Core.UseToday("Floral Restoration");
                bool focus = c.Player.Core.FocusSpent > 0;
                if (focus)
                    c.Player.Core.FocusSpent--;
                return c.Encounter.Done($"{c.Unit.Name} czerpie siły z roślin: {c.Encounter.HealUnit(c.Unit, Dice.Roll(Dice.DiceSize.D8, (c.Unit.Level + 1) / 2))} HP{(focus ? " i punkt skupienia" : "")}.");
            }, target: ActionTarget.None, refusal: c => c.Player.Core.UsedToday("Floral Restoration") > 0 ? "Raz na dzień."
                : c.Player.Core.FocusSpent == 0 && c.Unit.Health.CurrentHp == c.Unit.Health.MaxHp ? "Nie ma czego odzyskiwać." : null),
            .. new[] { "arcane", "divine", "occult" }.Select(tradition => Ward(MenhirName + tradition, "Raise Menhir", 2, 15, "Raise Menhir")),
            Feat("Grown of Oak", 2, StrikeNeed.None, c =>
            {
                Spell oak = SpellList.Named("Oaken Resilience");
                Cast cast = new() { Caster = c.Unit, Spell = oak, Rank = SpellSlots.HighestRank(c.Unit.Level) - 1, Actions = 2, Point = c.Unit.Position };
                RemoveWhere(c.Unit, e => e.Spell == oak);
                return c.Encounter.Done(c.Encounter.Resolve(cast, c.Unit));
            }, target: ActionTarget.None, refusal: c => c.Unit.Effects.Any(e => e.Spell?.Name == "Oaken Resilience") ? "Skóra jest już twarda jak dąb." : null),

            // ---------- wiedźma ----------
            Feat("Sympathetic Strike", 1, StrikeNeed.None, c =>
            {
                StrikeResult result = c.Encounter.MakeStrike(c.Unit, c.Target, ArmamentOf(c.Player), StrikeSpec.Plain);
                string text = result.Summary;
                if (result.Hit && !c.Target.IsOut)
                {
                    ActiveEffect link = Timed("Sympathetic Strike", c.Unit, EffectEnd.SourceTurnStart);
                    link.Modifiers.Add(new EffectModifier("sympathy", [], result.Critical ? 2 : 1));
                    c.Target.AddEffect(link);
                    text += $" {c.Target.Name} ma -{(result.Critical ? 2 : 1)} do rzutów przeciw heksom.";
                }
                return c.Encounter.Done(text);
            }, refusal: c => ArmamentOf(c.Player) == null ? "Potrzebny jest atak z Witch's Armaments." : c.Unit.Memory.UsedThisTurn.Contains("Sympathetic Strike") ? "Raz na rundę."
                : c.Target != null ? c.Encounter.StrikeRefusal(c.Unit, c.Target, ArmamentOf(c.Player)) : null),

            // ---------- mag ----------
            Ward(ArrayName, ArrayName, 1, 5, ArrayName),
            new CombatAction
            {
                Name = "Sustain Ward", Requires = $"Raise Menhir|{ArrayName}", Group = ActionGroup.Class, Concentrate = true, OncePerTurn = true, Summary = "Menhir albo krąg ochronny trwa o rundę dłużej.",
                Refusal = c => c.Encounter.WardOf(c.Unit) is not { } ward ? "Nie ma czego podtrzymywać." : ward.Turns > 1 ? "Osłona dopiero powstała albo jest już podtrzymana." : null,
                Run = c =>
                {
                    c.Encounter.WardOf(c.Unit).Turns++;
                    return c.Encounter.Done($"{c.Unit.Name} podtrzymuje osłonę.");
                }
            },
            Spellshape("Explosive Arrival", 0),
            Feat("Bond Conservation", 1, StrikeNeed.None, c =>
            {
                int rank = ConservedRank(c.Unit);
                c.Player.Core.SpellSlotsUsed[rank]--;
                return c.Encounter.Done($"{c.Unit.Name} oszczędza moc więzi: wraca slot rangi {rank}.");
            }, target: ActionTarget.None, refusal: c => AfterSpell(c) ?? (!c.Unit.Memory.UsedThisTurn.Contains("Drain Bonded Item") ? "Zaklęcie musi pochodzić z Drain Bonded Item w tej turze."
                : ConservedRank(c.Unit) == 0 ? "Nie ma zużytego slotu o dwie rangi niższego." : null))
        ];

        private static CombatAction Tap(string kind, string tradition, ActionTarget target, int range, string summary, Func<ActionContext, ActionResult> run, Func<ActionContext, string> refusal = null) => new()
        {
            Name = $"Tap into Blood: {kind}", Requires = "Tap into Blood", Group = ActionGroup.Class, Concentrate = true, Target = target, RangeFeet = range, Summary = $"Gdy działa twoja magia krwi: {summary}",
            Available = u => TraditionOf(u) == tradition,
            Refusal = c => c.Unit.Effects.Any(e => e.Name.StartsWith(BloodName)) ? refusal?.Invoke(c) : "Najpierw musi działać magia krwi.",
            Run = run
        };

        // Osłona przed zaklęciami stawiana na polu: menhir druida i krąg maga
        private static CombatAction Ward(string name, string feat, int cost, int radius, string summary) => new()
        {
            Name = name, Requires = feat, Group = ActionGroup.Class, Cost = cost, Target = ActionTarget.Cell, RangeFeet = 30, Manipulate = feat == ArrayName, Summary = FeatList.Summaries[summary],
            Refusal = c => feat == "Raise Menhir" ? OncePerFight(c, feat) : null,
            Cells = c => c.Encounter.Grid.AllCells().Where(p => !c.Encounter.Grid.IsSolid(p) && BattleGrid.DistanceFeet(c.Unit, p) <= 30 && (c.Unit.Covers(p) || c.Encounter.Grid.HasLineOfSight(c.Unit, p))
                && (feat == ArrayName || c.Encounter.UnitAt(p) == null && c.Encounter.Grid.IsPassable(p))),
            Run = c =>
            {
                Encounter e = c.Encounter;
                if (feat == "Raise Menhir")
                    c.Unit.Memory.UsedThisFight.Add(feat);
                foreach (ActiveZone old in e._zones.Where(z => z.Caster == c.Unit && IsWard(z)).ToList())
                    e.RemoveZone(old);
                ActiveZone ward = new()
                {
                    Name = name, Caster = c.Unit, Turns = 2,
                    EffectFor = () =>
                    {
                        ActiveEffect shelter = new() { Name = name, Source = c.Unit, FromArea = true };
                        shelter.Modifiers.Add(new EffectModifier("ward", [], feat == ArrayName ? 1 : 2));
                        return shelter;
                    }
                };
                foreach (GridPos cell in e.Grid.AllCells().Where(p => !e.Grid.IsSolid(p) && BattleGrid.DistanceFeet(c.Point, p) <= radius && (p == c.Point || e.Grid.HasLineOfSight(c.Point, p))))
                    ward.Cells.Add(cell);
                e._zones.Add(ward);
                e.RefreshAreas();
                return e.Done($"{c.Unit.Name} stawia osłonę: {name}.");
            }
        };

        private static bool IsWard(ActiveZone zone) => zone.Name == ArrayName || zone.Name.StartsWith(MenhirName);

        private ActiveZone WardOf(Combatant unit) => _zones.FirstOrDefault(z => z.Caster == unit && IsWard(z));

        // ---------- magia krwi ----------

        private static string TraditionOf(Combatant unit) => unit is PlayerCombatant player ? Spellcasting.Tradition(player.Core, player.ClassStats) : null;

        private static IEnumerable<BloodEffect> KnownBlood(Combatant unit) => BloodEffects.Where(e => unit.Knows(e.Source));

        // Skutek wybiera się przed rozstrzygnięciem zaklęcia. Bez wyboru gracza: wrogie zaklęcie dotyka wroga, inne pomaga zaklinaczowi.
        private static BloodEffect BloodFor(Combatant unit, bool hostile)
        {
            List<BloodEffect> known = KnownBlood(unit).ToList();
            return known.FirstOrDefault(e => e.Name == unit.Memory.BloodChoice) ?? known.FirstOrDefault(e => e.OnFoe == hostile && e.Source.StartsWith("Bloodline")) ?? known.FirstOrDefault(e => !e.OnFoe);
        }

        private string StirBlood(PlayerCombatant caster, Spell spell, SpellTrace trace)
        {
            if (!trace.OwnPower || !Spellcasting.IsBloodlineSpell(caster.Core, caster.ClassStats, spell) || BloodFor(caster, spell.IsHostile) is not BloodEffect effect)
                return "";
            // Wróg musi oblać rzut obronny albo zostać trafiony
            List<Combatant> foes = trace.Failed.Concat(trace.Overwhelmed).Concat(spell.HasSave ? [] : trace.Hurt).Where(h => !h.IsOut && h.Side != caster.Side).Distinct().ToList();
            Combatant foe = foes.Contains(trace.Target) ? trace.Target : foes.FirstOrDefault();
            if (effect.OnFoe && foe == null)
                return "";
            trace.Blood = true;
            string text = ApplyBlood(caster, effect, trace.Rank, foe);
            if (caster.Memory.BloodSovereign && caster.Health.CurrentHp > 2 * trace.Rank)
            {
                caster.Memory.BloodSovereign = false;
                caster.Health.TakeDamage(2 * trace.Rank);
                text += $" Blood Sovereignty, -{2 * trace.Rank} HP:{SecondBlood(caster, effect, trace.Rank, foe)}";
            }
            return text;
        }

        private string ApplyBlood(PlayerCombatant caster, BloodEffect effect, int rank, Combatant foe)
        {
            Combatant blessed = caster.Memory.Anointed is { IsOut: false } ally && !OwnBlood.Contains(effect.Name) ? ally : caster;
            Combatant bearer = effect.OnFoe ? foe : blessed;
            string header = $" {BloodName}, {effect.Name.Split(':')[0]}: ";
            string Modify(string stat, int value)
            {
                AddModifier(bearer, caster, $"{BloodName}: {effect.Name}", EffectEnd.SourceTurnStart, 1, stat, value, "status");
                return $"{header}{bearer.Name} {value:+0;-0} {StatName(stat)}.";
            }
            string Hurt(string type) => $"{header}{foe.Name}, obrażenia: {DealDamage(caster, foe, rank, type)}.";
            ActiveEffect Lasting()
            {
                ActiveEffect lasting = Timed($"{BloodName}: {effect.Name}", caster, EffectEnd.SourceTurnStart);
                bearer.AddEffect(lasting);
                return lasting;
            }

            switch (effect.Name)
            {
                case "Eerie Veil: wróg":
                    return Modify("will", -1);
                case "Eerie Veil: ty":
                    return Modify("will", 2);
                case "Divine Aura" or "Imperious Defense: rzuty":
                    return Modify("saves", 1);
                case "Corruption of Sin: wróg":
                    return Modify("ac", -1);
                case "Corruption of Sin: ty" or "Elemental Fury: ty":
                    return Modify("skill.intimidation", 2);
                case "Tongue of Flame: ty":
                    return Modify("skill.deception", 2);
                case "Cloak of Ribbons: występ":
                    return Modify("skill.performance", 2);
                case "Scaly Hide" or "Imperious Defense: AC":
                    return Modify("ac", 1);
                case "Tongue of Flame: wróg":
                    return Hurt("fire");
                case "Stolen Life: wróg":
                    return Hurt("void");
                case "Elemental Fury: wróg":
                    return Hurt(ElementOf(caster));
                case "Cloak of Ribbons: ukrycie":
                    Afflict(bearer, caster, $"{BloodName}: {effect.Name}", Condition.Concealed, 1, EffectEnd.SourceTurnStart, 1);
                    return $"{header}{bearer.Name} znika za wstęgami.";
                case "Stolen Life: ty":
                    ActiveEffect life = Timed($"{BloodName}: {effect.Name}", caster, EffectEnd.SourceTurnStart);
                    life.Modifiers.Add(new EffectModifier("temp", [], rank));
                    bearer.AddEffect(life);
                    return $"{header}{bearer.Name} zyskuje {rank} tymczasowych HP.";
                case "Terraforming Trickery":
                    ActiveZone rough = new() { Name = effect.Name, Caster = caster, Turns = 1, Zone = new SpellZone { Difficult = 1 } };
                    foreach (GridPos cell in Grid.AllCells().Where(p => !Grid.IsSolid(p) && !caster.Covers(p) && BattleGrid.DistanceFeet(caster, p) <= 5))
                        rough.Cells.Add(cell);
                    _zones.Add(rough);
                    return $"{header}trudny teren wokół {caster.Name}.";
                case "Reflect Harm":
                    Lasting().Modifiers.Add(new EffectModifier(ReflectKind, [], 1));
                    return $"{header}następne wrogie zaklęcie może wrócić do nadawcy.";
                case "Retributive Spite":
                    RemoveWhere(bearer, e => e.Modifiers.Any(m => m.Kind == "spite"));
                    ActiveEffect spite = new() { Name = $"{BloodName}: {effect.Name}", Source = caster, End = EffectEnd.Never, Rank = rank, Dc = caster.SpellDc };
                    spite.Modifiers.Add(new EffectModifier("spite", [], rank));
                    bearer.AddEffect(spite);
                    return $"{header}kto pierwszy zrani {bearer.Name}, pożałuje.";
                case "Propelling Sorcery: krok":
                    caster.Actions.GrantFreeStep();
                    return $"{header}darmowy krok.";
                case "Propelling Sorcery: wróg":
                    return $"{header}{foe.Name} przesunięty o {PushAway(caster, foe, 5)} stóp.";
                default:
                    string type = TraditionOf(caster) switch { "arcane" => "force", "divine" => "spirit", "occult" => "mental", _ => "fire" };
                    int amount = Dice.Roll(Dice.DiceSize.D6, rank);
                    IEnumerable<string> hit = _order.Where(o => o != caster && !o.IsOut && BattleGrid.DistanceFeet(o, caster) <= 5 && Grid.HasLineOfSight(caster, o)).ToList()
                        .Select(o => BasicSave(caster, o, SaveType.Reflex, caster.SpellDc, amount, type));
                    return $"{header}{string.Join("; ", hit.ToList().DefaultIfEmpty("nikogo nie ma obok"))}.";
            }
        }

        private static string ElementOf(PlayerCombatant caster)
        {
            return caster.Build.Choices.FirstOrDefault(c => c.Definition.Flag == "elementalBloodline")?.Value switch
            {
                "air" => "slashing", "fire" => "fire", "metal" => "piercing", _ => "bludgeoning"
            };
        }

        // Blood Rising: wrogie zaklęcie tej samej tradycji budzi magię krwi celu
        private void RiseBlood(Cast cast, Combatant unit)
        {
            if (cast.InArea || unit is not PlayerCombatant target || cast.Caster.Side == unit.Side || !unit.Knows("Blood Rising") || !cast.Spell.Traditions.Contains(TraditionOf(unit)) || !CanReact(unit, evenRestrained: true)
                || (BloodFor(unit, false)) is not BloodEffect effect)
                return;
            unit.Actions.UseReaction();
            Write($"{unit.Name}: Blood Rising!{ApplyBlood(target, effect, cast.Rank, cast.Caster)}{(unit.Knows("Blood Ascendancy") ? SecondBlood(target, effect, cast.Rank, cast.Caster) : "")}");
        }

        // Retributive Spite: pierwszy, kto zrani posiadacza
        private void Spite(Combatant source, Combatant target)
        {
            if (source == null || source == target || source.IsOut || source.Side == target.Side || target.Effects.FirstOrDefault(e => e.Modifiers.Any(m => m.Kind == "spite")) is not ActiveEffect spite)
                return;
            target.RemoveEffect(spite);
            _pending.Enqueue(() =>
            {
                if (!source.IsOut)
                    Write($"Retributive Spite: {BasicSave(spite.Source, source, SaveType.Will, spite.Dc, 4 * spite.Rank, "mental")}.");
            });
        }

        private void SwallowSpite(Combatant unit)
        {
            if (unit.Effects.FirstOrDefault(e => e.Modifiers.Any(m => m.Kind == "spite")) is not ActiveEffect spite)
                return;
            unit.RemoveEffect(spite);
            ActiveEffect life = Timed("Retributive Spite", unit, EffectEnd.SourceTurnStart);
            life.Modifiers.Add(new EffectModifier("temp", [], spite.Rank));
            unit.AddEffect(life);
        }

        private ActionResult BleedOut(ActionContext c)
        {
            SpellTrace trace = c.Unit.Memory.LastSpell;
            int attacks = c.Unit.Actions.AttacksThisTurn;
            RegisterAttack(c.Unit);
            Cast cast = new() { Caster = c.Unit, Spell = trace.Spell, Rank = trace.Rank, Attack = c.Player.SpellAttack, Dc = c.Player.SpellDc };
            (Check.Result roll, string text) = RollSpellAttack(cast, c.Target, attacks);
            if (roll?.Degree >= DegreeOfSuccess.Success)
            {
                Bleed(c.Target, trace.Rank.ToString());
                text += $", krwawienie {trace.Rank}";
            }
            return Done($"{c.Unit.Name} ciska resztką krwi: {text}.");
        }

        // ---------- moc zaklęć ----------

        // Dodatek do obrażeń albo leczenia z pierwszego uderzenia zaklęcia
        private static int PotencyFor(PlayerCombatant caster, Spell spell, int rank, bool ownPower)
        {
            int sorcery = ownPower && !spell.IsFocus && !spell.IsCantrip && caster.Knows("Sorcerous Potency") ? rank : 0;
            int sage = caster.HasModifier("sage") ? rank + caster.ModifierValue("sage") - 1 : 0;
            return Math.Max(sorcery, sage);
        }

        // Energy Fusion: drugie zaklęcie oddaje slot, a połowa obrażeń zmienia typ
        private void Fuse(Cast cast)
        {
            PlayerCombatant caster = cast.Hero;
            string own = cast.Spell.DamageAt(cast.Rank, cast.Actions, false, cast.Choice).Select(cast.DamageType).FirstOrDefault(IsEnergy);
            if (own == null)
                return;
            foreach (int rank in Enumerable.Range(1, cast.Rank).Reverse().Where(r => caster.Core.FreeSlots(r) > 0))
            {
                string other = Spellcasting.Known(caster.Core, caster.ClassStats).Where(s => !s.IsCantrip && !s.IsFocus && s.BaseRank <= rank)
                    .SelectMany(s => s.DamageAt(rank, s.Actions, false)).Select(d => d.Type).FirstOrDefault(t => IsEnergy(t) && t != own);
                if (other == null)
                    continue;
                caster.Core.SpellSlotsUsed[rank] = caster.Core.SpellSlotsUsed.GetValueOrDefault(rank) + 1;
                (cast.FusedType, cast.FusedAmount) = (other, rank);
                Write($"Energy Fusion: slot rangi {rank} dokłada obrażenia {DamageTypes.DisplayName(other)}.");
                return;
            }
        }

        private static bool IsEnergy(string type) => type != "force" && EnergyTypes.Contains(type);

        private static void Blend(Cast cast, List<DamagePart> parts)
        {
            int index = cast.FusedType == null ? -1 : parts.FindIndex(p => IsEnergy(p.Type) && p.Amount > 0);
            if (index < 0)
                return;
            int half = parts[index].Amount / 2;
            parts[index] = parts[index] with { Amount = parts[index].Amount - half };
            parts.Add(new DamagePart(half, cast.FusedType));
        }

        // Split Shot: ten sam rzut przeciw drugiemu celowi, połowa obrażeń i nic więcej
        private string SplitShot(Cast cast, Combatant first, Check.Result roll)
        {
            Spell spell = cast.Spell;
            if (_casting?.Shape != "Split Shot" || cast.InArea || spell.Duration != null || spell.TargetsAt(cast.Rank, cast.Actions) > 1)
                return "";
            Combatant second = _order.Where(o => o != first && o.Side == first.Side && !o.IsOut && SpellTargetRefusal(spell, o, cast.Rank, cast.Actions) == null)
                .OrderBy(o => BattleGrid.DistanceFeet(o, first)).FirstOrDefault();
            if (second == null)
                return "";
            Check.Result other = Check.Evaluate(roll.Natural, roll.Total, second.ArmorClass - (second.IsOffGuard ? 2 : 0));
            List<string> texts = new();
            double share = other.Degree switch { DegreeOfSuccess.CriticalSuccess => 1, DegreeOfSuccess.Success => 0.5, _ => 0 };
            DealParts(cast, second, spell.DamageAt(cast.Rank, cast.Actions, spell.Heals ? false : null, cast.Choice).Where(d => d.Healing != 1 && d.Persistent == 0), share, other.Degree == DegreeOfSuccess.CriticalSuccess, texts);
            return $"; Split Shot, {second.Name}: {DegreeName(other.Degree)}{string.Concat(texts.Select(t => ", " + t))}";
        }

        private static bool Widens(string shape) => shape is "Widen Spell" or WidenShape;

        // ---------- rzuty przeciw zaklęciom ----------

        // Premie z osłon, Divine Aegis, Educate Allies i kary z heksów
        private int CasterSaveModifier(Combatant unit, Spell spell, int circumstance)
        {
            bool divine = spell.Traits.Contains("divine") || spell.Traditions.Count == 1 && spell.Traditions[0] == "divine";
            int aegis = unit.Effects.Any(e => e.Name == "Divine Aegis") ? 1 : 0;
            circumstance = Math.Max(circumstance, divine ? 0 : aegis);
            if (spell.Traits.Any(PerformanceTraits.Contains))
            {
                EducateAllies(unit);
                circumstance = Math.Max(circumstance, unit.ModifierValue("educated"));
            }
            int ward = unit.Effects.Where(e => e.Name == ArrayName || e.Name.StartsWith(MenhirName) && spell.Traditions.Contains(e.Name[MenhirName.Length..]))
                .SelectMany(e => e.Modifiers).Select(m => m.Value).DefaultIfEmpty(0).Max();
            // Timeless Nature: choroby i magia pierwotna
            bool primal = spell.Traits.Contains("primal") || spell.Traditions.Count == 1 && spell.Traditions[0] == "primal";
            if (unit.Knows("Timeless Nature") && (primal || spell.Traits.Contains("disease")))
                ward = Math.Max(ward, 2);
            return circumstance - (divine ? aegis : 0) + ward - (spell.IsHex ? unit.ModifierValue("sympathy") : 0);
        }

        private void EducateAllies(Combatant unit)
        {
            Combatant bard = _order.FirstOrDefault(b => b != unit && b.Side == unit.Side && b.Knows("Educate Allies") && CanReact(b, evenRestrained: true)
                && unit.Effects.Any(e => e.Source == b && e.Spell?.IsComposition == true));
            if (bard == null)
                return;
            bard.Actions.UseReaction();
            foreach (Combatant ally in _order.Where(a => a.Side == bard.Side && (a == bard || a.Effects.Any(e => e.Source == bard && e.Spell?.IsComposition == true))))
            {
                ActiveEffect lesson = Timed("Educate Allies", bard, EffectEnd.SourceTurnStart);
                lesson.Modifiers.Add(new EffectModifier("educated", [], ally == bard ? 2 : 1));
                ally.AddEffect(lesson);
            }
            Write($"{bard.Name}: Educate Allies, sojusznicy są odporniejsi na sztuczki.");
        }

        // Divine Aegis: premia działa już na ten rzut i zostaje do następnej tury
        private Check.Result RaiseAegis(Combatant unit, Check.Result roll, Spell spell)
        {
            if (spell == null || !unit.Knows("Divine Aegis") || unit.Effects.Any(e => e.Name == "Divine Aegis") || spell.Traits.Contains("divine") || spell.Traditions.Count == 1 && spell.Traditions[0] == "divine"
                || !CanReact(unit, evenRestrained: true))
                return roll;
            Check.Result better = Check.Evaluate(roll.Natural, roll.Total + 1, roll.Dc);
            if (better.Degree <= roll.Degree)
                return roll;
            unit.Actions.UseReaction();
            ActiveEffect aegis = Timed("Divine Aegis", unit, EffectEnd.SourceTurnStart);
            aegis.Modifiers.Add(new EffectModifier("aegis", [], 1));
            unit.AddEffect(aegis);
            Write($"{unit.Name}: Divine Aegis poprawia rzut obronny.");
            return better;
        }

        // Irresistible Magic: premia do rzutów przeciw magii mniejsza o 1
        private static int Unwarded(Combatant caster, Combatant unit, SaveType save)
        {
            return caster.Knows("Irresistible Magic") && unit.SaveBonus(save, "magic") > unit.SaveBonus(save) ? -1 : 0;
        }

        // Counterspell: ten, kto zna to samo zaklęcie, poświęca slot, żeby je przerwać
        private string Counterspell(Combatant caster, Spell spell, int rank, int dc)
        {
            if (spell.IsCantrip || spell.IsFocus)
                return null;
            foreach (PlayerCombatant unit in _order.OfType<PlayerCombatant>().Where(u => u.Side != caster.Side && u.Knows("Counterspell (Prepared)") && u.Form == null && CanReact(u) && !caster.IsHiddenFrom(u)
                && Grid.HasLineOfSight(u, caster) && Spellcasting.Known(u.Core, u.ClassStats).Contains(spell)))
            {
                List<int> ranks = unit.Core.CastingRanks(spell, unit.ClassStats);
                if (ranks.Count == 0)
                    continue;
                // Najtańszy slot, któremu wystarczy zwykły sukces
                int used = ranks.Where(r => r + 1 >= rank).DefaultIfEmpty(ranks[0]).Min();
                unit.Actions.UseReaction();
                unit.Core.ConsumeSlot(spell, used, unit.ClassStats);
                Check.Result roll = Check.Roll(unit.SpellAttack, dc);
                int reach = roll.Degree switch { DegreeOfSuccess.CriticalSuccess => used + 3, DegreeOfSuccess.Success => used + 1, DegreeOfSuccess.Failure => used - 1, _ => 0 };
                if (reach >= rank)
                    return $"Counterspell! {unit.Name} przerywa {spell.Name}, które rzuca {caster.Name}.{TurnBack(unit, caster, spell, rank, dc)}";
                Write($"Counterspell! {unit.Name} nie zdołał przerwać {spell.Name}: {roll.Total} przeciw DC {roll.Dc}.");
            }
            return null;
        }

        // ---------- kompozycje ----------

        // Jedna kompozycja na turę i jedna naraz, chyba że któraś jest zharmonizowana
        private static string CompositionRefusal(Combatant bard, Spell spell)
        {
            return spell.IsComposition && bard.Memory.SangThisTurn && !bard.Knows("Symphony of the Muse") && bard.Memory.LastAction != "Harmonize" ? "W jednej turze można rzucić tylko jedną kompozycję." : null;
        }

        private void BeginComposition(PlayerCombatant bard, Spell spell, string shape)
        {
            if (!spell.IsComposition)
                return;
            bool harmonized = shape == "Harmonize";
            Spell kept = harmonized ? null : bard.Memory.Harmonized;
            // Symphony of the Muse: wcześniejsze kompozycje trwają dalej
            if (bard.Knows("Symphony of the Muse"))
            {
                bard.Memory.Call = shape == "Call and Response" && spell.IsCantrip && spell.Duration?.Rounds == 1 ? spell : null;
                return;
            }
            foreach (SustainedSpell old in _sustained.Where(s => s.Caster == bard && s.Spell.IsComposition && s.Spell != kept).ToList())
                EndSustained(old);
            foreach (Combatant unit in _order)
                RemoveWhere(unit, e => e.Source == bard && e.Spell?.IsComposition == true && e.Spell != kept);
            bard.Memory.Harmonized = harmonized ? spell : kept == spell ? null : kept;
            bard.Memory.SangThisTurn |= !harmonized;
            bard.Memory.Call = shape == "Call and Response" && spell.IsCantrip && spell.Duration?.Rounds == 1 ? spell : null;
        }

        private static ActiveEffect CallHeardBy(Combatant unit) => unit.Effects.FirstOrDefault(e => e.Source != unit && e.Spell != null && e.Source?.Memory.Call == e.Spell);

        private ActionResult RespondToCall(ActionContext c)
        {
            ActiveEffect call = CallHeardBy(c.Unit);
            foreach (ActiveEffect song in _order.SelectMany(u => u.Effects).Where(e => e.Source == call.Source && e.Spell == call.Spell).ToList())
                song.Turns++;
            call.Source.Memory.Call = null;
            return Done($"{c.Unit.Name} odpowiada na wezwanie: {call.Name} trwa rundę dłużej.");
        }

        private ActionResult ReadCombatant(ActionContext c)
        {
            c.Unit.Memory.UsedThisFight.Add("reading:" + _order.IndexOf(c.Target));
            int bonus = SkillOf(c.Unit, SkillName.Occultism, c.Target);
            Check.Result roll = Check.Roll(bonus, 10 + Math.Max(SkillOf(c.Target, SkillName.Deception), SkillOf(c.Target, SkillName.Stealth)));
            List<string> facts = new();
            if (c.Target is MonsterCombatant monster)
            {
                if (monster.Statblock.Weaknesses?.Count > 0)
                    facts.Add($"największa słabość: {monster.Statblock.Weaknesses.MaxBy(w => w.Value).Key}");
                if (monster.Statblock.Resistances?.Count > 0)
                    facts.Add($"największa odporność: {monster.Statblock.Resistances.MaxBy(w => w.Value).Type}");
            }
            facts.Add($"najsłabszy rzut: {Enum.GetValues<SaveType>().OrderBy(s => c.Target.SaveBonus(s)).First()}");
            int learned = roll.Degree switch { DegreeOfSuccess.CriticalSuccess => 2, DegreeOfSuccess.Success => 1, _ => 0 };
            string text = learned == 0 ? "nic nie wiadomo" : string.Join(", ", facts.Take(learned));
            return Done($"{c.Unit.Name} czyta ruchy {c.Target.Name}: {RollText(roll, bonus)}, {text}.");
        }

        // ---------- wyrocznia ----------

        private ActionResult MeddleWithFutures(ActionContext c)
        {
            bool strong = c.Player.Core.Cursebound >= 3;
            ActiveEffect fate = Timed(MeddlingName, c.Unit, EffectEnd.SourceTurnEnd);
            string spirit;
            switch (Dice.Roll(Dice.DiceSize.D4, 1))
            {
                case 1:
                    fate.Modifiers.Add(new EffectModifier("mod", ["attack"], 1, "status"));
                    fate.Modifiers.Add(new EffectModifier("mod", ["damage"], strong ? 6 : 2, "status"));
                    spirit = "wojownik, premia do ciosu";
                    break;
                case 2:
                    fate.Modifiers.Add(new EffectModifier("mod", ["skill", "perception"], strong ? 2 : 1, "status"));
                    spirit = "mistrz, premia do testu umiejętności";
                    break;
                case 3:
                    fate.Modifiers.Add(new EffectModifier("sage", [], strong ? 4 : 1));
                    spirit = "mędrzec, mocniejsze zaklęcie";
                    break;
                default:
                    fate.Modifiers.Add(new EffectModifier("mod", ["speed"], strong ? 20 : 10, "status"));
                    spirit = "wędrowiec, szybszy ruch";
                    break;
            }
            c.Unit.AddEffect(fate);
            c.Unit.Memory.FatedSteps = 2; // ta akcja i następna
            return Done($"{c.Unit.Name} pyta duchy o przyszłość: {spirit}. Premia dotyczy tylko następnej akcji.");
        }

        private void FadeFutures()
        {
            if (Current?.Memory.FatedSteps > 0 && --Current.Memory.FatedSteps == 0)
                RemoveWhere(Current, e => e.Name == MeddlingName);
        }

        private ActionResult RollTheBones(ActionContext c)
        {
            c.Unit.Memory.UsedThisFight.Add("Roll the Bones of Fate");
            int roll = Dice.Roll(Dice.DiceSize.D4, 1);
            void Touch(Combatant unit, string kind)
            {
                ActiveEffect fate = Timed("Roll the Bones of Fate", c.Unit, EffectEnd.SourceTurnStart, 100);
                fate.Modifiers.Add(new EffectModifier(kind, [], 1));
                unit.AddEffect(fate);
            }
            if (roll == 4)
            {
                List<Combatant> all = _order.Where(o => !o.IsOut && BattleGrid.DistanceFeet(o, c.Unit) <= 30).ToList();
                all.ForEach(o => Touch(o, "omen"));
                return Done($"{c.Unit.Name} rzuca kości losu: przeklęte możliwości. Następny atak każdego do 30 stóp ma dwa rzuty.");
            }
            string text = roll switch { 1 => "dobry znak", 2 => "zły znak", _ => "znaki mieszane" };
            if (roll != 2)
            {
                Touch(c.Unit, "fortune");
                text += $"; następny atak {c.Unit.Name} ma dwa rzuty";
            }
            if (roll != 1 && NearestVisibleFoe(c.Unit, 30) is Combatant foe)
            {
                Check.Result save = AbilitySave(c.Unit, foe, SaveType.Will, c.Player.SpellDc);
                if (save.Degree <= DegreeOfSuccess.Failure)
                    Touch(foe, "misfortune");
                text += $"; {foe.Name} {DegreeName(save.Degree)}{(save.Degree <= DegreeOfSuccess.Failure ? ", następny atak z gorszym wynikiem" : "")}";
            }
            return Done($"{c.Unit.Name} rzuca kości losu: {text}.");
        }

        // Szczęście i pech znoszą się nawzajem; omen rozstrzyga parzystość wyższego rzutu
        private static Check.Result Fated(Combatant attacker, Check.Result roll, int bonus, int dc)
        {
            ActiveEffect Find(string kind) => attacker.Effects.FirstOrDefault(e => e.Modifiers.Any(m => m.Kind == kind));
            ActiveEffect fortune = Find("fortune"), misfortune = Find("misfortune"), omen = fortune == null && misfortune == null ? Find("omen") : null;
            foreach (ActiveEffect used in new[] { fortune, misfortune, omen }.Where(e => e != null))
                attacker.RemoveEffect(used);
            if (omen == null && fortune == null == (misfortune == null))
                return roll;
            Check.Result second = Check.Roll(bonus, dc);
            bool better = fortune != null || omen != null && Math.Max(roll.Natural, second.Natural) % 2 == 0;
            bool higher = second.Degree > roll.Degree || second.Degree == roll.Degree && second.Total > roll.Total;
            return better == higher ? second : roll;
        }

        private void RainSkyfire(Combatant unit)
        {
            if (unit.IsOut || unit is not PlayerCombatant oracle || !unit.HasModifier("skyfire"))
                return;
            bool strong = oracle.Core.Cursebound >= 3;
            int amount = Dice.Roll(Dice.DiceSize.D6, strong ? 4 : 2);
            List<Combatant> burned = _order.Where(o => !o.IsOut && BattleGrid.DistanceFeet(o, unit) <= (strong ? 15 : 10) && (o == unit || Grid.HasLineOfSight(unit, o))).ToList();
            Write($"Trial by Skyfire: {string.Join("; ", burned.Select(o => BasicSave(unit, o, SaveType.Reflex, oracle.SpellDc, amount, "fire")))}.");
        }

        // ---------- druid, wiedźma i mag ----------

        private string CasterShape(PlayerCombatant caster, string shape, Spell spell, SpellTrace trace)
        {
            if (shape != "Snowdrift Spell" || !spell.Traits.Any(t => t is "air" or "water" or "cold") || spell.Traits.Contains("fire"))
                return "";
            Combatant target = trace.Target != caster && trace.Target != null ? trace.Target : trace.Hurt.FirstOrDefault(h => !h.IsOut);
            if (target == null)
                return "";
            ActiveZone snow = new() { Name = shape, Caster = caster, Turns = 1, Zone = new SpellZone { Difficult = 1 } };
            foreach (GridPos cell in Grid.AllCells().Where(p => !Grid.IsSolid(p) && BattleGrid.DistanceFeet(target, p) <= 5))
                snow.Cells.Add(cell);
            _zones.Add(snow);
            return $" Snowdrift Spell: śnieg wokół {target.Name}.";
        }

        private static StrikeOption ArmamentOf(PlayerCombatant unit) => unit == null ? null : UnarmedAttacks.StrikesFor(unit).FirstOrDefault(s => UnarmedAttacks.IsArmament(s.Weapon));

        // Witch's Charge: zaklęcia dotykowe sięgają podopiecznych z 30 stóp
        private int ChargeRange(Combatant caster, Combatant target, int range)
        {
            if (range > 5 || range <= 0 || target == caster || target.Side != caster.Side || caster is not PlayerCombatant witch || !witch.Knows("Witch's Charge"))
                return range;
            int count = witch.Knows("Witch's Communion") ? Math.Max(witch.Core.AbilityModifier(AbilityScore.Intelligence), 1) : 1;
            return _order.OfType<PlayerCombatant>().Where(a => a != caster && a.Side == caster.Side).OrderBy(a => a.Name).Take(count).Contains(target) ? 30 : range;
        }

        private string ArriveExplosively(Cast cast, Combatant creature)
        {
            if (_casting?.Shape != "Explosive Arrival")
                return "";
            string type = creature is MonsterCombatant monster ? new[] { "acid", "cold", "electricity", "sonic", "spirit" }.FirstOrDefault(monster.Statblock.Traits.Contains) ?? "fire" : "fire";
            int amount = Dice.Roll(Dice.DiceSize.D4, cast.Rank);
            List<string> hurt = _order.Where(o => o != creature && !o.IsOut && BattleGrid.DistanceFeet(o, creature) <= 10 && Grid.HasLineOfSight(creature, o)).ToList()
                .Select(o => $"{o.Name} {DealDamage(cast.Caster, o, amount, type)}").ToList();
            return hurt.Count == 0 ? "" : $", wybuch run: {string.Join(", ", hurt)}";
        }

        // Najwyższy zużyty slot o co najmniej dwie rangi niższy od ostatniego zaklęcia
        private static int ConservedRank(Combatant unit)
        {
            return unit is PlayerCombatant player && unit.Memory.LastSpell != null
                ? player.Core.SpellSlotsUsed.Where(s => s.Value > 0 && s.Key <= unit.Memory.LastSpell.Rank - 2).Select(s => s.Key).DefaultIfEmpty(0).Max() : 0;
        }

        // Knowledge is Power: krytyczny sukces wiedzy odsłania wroga na następny atak albo zaklęcie
        private static void Outwit(Combatant wizard, Combatant target)
        {
            target.AddEffect(new ActiveEffect
            {
                Name = "Knowledge is Power", Source = wizard, End = EffectEnd.SourceTurnStart, Turns = 10, SingleUse = true, EndsWhenStruck = true, AttackPenaltyToSource = 1,
                Modifiers = { new EffectModifier("mod", ["ac", "saves"], -1, "circumstance") }
            });
        }

        // Assured Knowledge: pewny wynik zamiast rzutu, gdy wystarczy na sukces
        private static Check.Result Assure(Combatant unit, SkillName skill, int bonus, int dc)
        {
            if (unit is PlayerCombatant player && unit.Knows("Assured Knowledge") && player.Core.GetSkillRank(skill, player.ClassStats) is var rank and > ProficiencyRank.Untrained)
            {
                int total = 10 + unit.Level + 2 * (int)rank;
                if (total >= dc)
                    return Check.Evaluate(10, total, dc);
            }
            return Check.Roll(bonus, dc);
        }
    }
}
