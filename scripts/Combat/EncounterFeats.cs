using System;
using System.Collections.Generic;
using System.Linq;
using Tracefinder.Character;
using Tracefinder.Gameplay;
using Tracefinder.Items;

namespace Tracefinder.Combat
{
    // Ślad ostatniego zaklęcia, z którego korzystają featy działające zaraz po rzuceniu
    public sealed class SpellTrace
    {
        public Spell Spell { get; init; }
        public int Rank { get; init; }
        public List<string> Types { get; } = new();
        public List<Combatant> Hurt { get; } = new();
        public HashSet<Combatant> Failed { get; } = new(); // zwykła porażka rzutu obronnego
        public HashSet<Combatant> Overwhelmed { get; } = new(); // krytyczna porażka rzutu obronnego
        public List<Combatant> Healed { get; } = new();
        public Combatant Target { get; init; }
        public int Actions { get; init; }
        public GridPos Point { get; init; }
        public bool OwnPower { get; init; } // ze slotu albo punktu skupienia, a nie z przedmiotu
        public bool Blood { get; set; } // poruszyło magię krwi
        public string Shape { get; init; } // akcja tuż przed zaklęciem, która je zmienia
    }

    // Kolejne featy klas i klątwa wyroczni. Źródło: dane Foundry, packs/pf2e/{feats,class-features,conditions}.
    public partial class Encounter
    {
        private const string CurseName = "Klątwa wyroczni";
        private static readonly string[] EnergyTypes = ["acid", "cold", "electricity", "fire", "force", "sonic", "vitality", "void"];
        private static readonly string[] RageBound = ["Spirits' Interference", "Giant's Stature", InviteName, "Dragon's Rage Wings", "Giant's Lunge", "Perfect Clarity", WrathName];
        private static readonly Spell RageBreath = new() { Name = "Dragon's Rage Breath", Area = new SpellArea { Shape = "cone", Feet = 30 } };

        // ---------- katalog ----------

        private static string AfterSpell(ActionContext c, Func<SpellTrace, bool> fits = null, string otherwise = null)
        {
            if (c.Unit.Memory.LastAction != "Spell" || c.Unit.Memory.LastSpell == null)
                return "Ostatnią akcją musi być zaklęcie inne niż sztuczka.";
            return fits == null || fits(c.Unit.Memory.LastSpell) ? null : otherwise;
        }

        private static string OncePerFight(ActionContext c, string name) => c.Unit.Memory.UsedThisFight.Contains(name) ? "Raz na walkę." : null;

        private static bool IsMeleeWeaponWith(StrikeOption strike, Func<Equipment.Weapon, bool> fits) => strike != null && fits(strike.Weapon);

        // Akcja z cechą cursebound: po użyciu klątwa rośnie, a przy najwyższej wartości nie da się jej użyć
        private static CombatAction Cursed(string name, int cost, Func<ActionContext, ActionResult> run, Func<ActionContext, string> refusal = null, ActionTarget target = ActionTarget.None, int range = 0, bool oncePerTurn = false, bool concentrate = false, string feat = null)
        {
            return new CombatAction
            {
                Name = name, Requires = feat ?? name, Group = ActionGroup.Class, Cost = cost, Target = target, RangeFeet = range, OncePerTurn = oncePerTurn, Concentrate = concentrate, Summary = FeatList.Summaries[feat ?? name],
                Refusal = c => c.Player.Core.Cursebound >= MaxCurse(c.Player) ? "Klątwa jest już na najwyższym poziomie." : refusal?.Invoke(c),
                Run = c =>
                {
                    ActionResult result = run(c);
                    c.Encounter.DeepenCurse(c.Player);
                    return result;
                }
            };
        }

        // Zmiana następnego zaklęcia: sprawdza ją dopiero rzucanie, po nazwie ostatniej akcji
        private static CombatAction Spellshape(string name, int cost = 1)
        {
            return new CombatAction
            {
                Name = name, Requires = name, Group = ActionGroup.Class, Cost = cost, Concentrate = true, Shapes = true, Summary = FeatList.Summaries[name],
                Run = c => c.Encounter.Done($"{c.Unit.Name} przygotowuje zaklęcie: {name}.")
            };
        }

        private static CombatAction FreeAfterSpell(string name, Func<ActionContext, ActionResult> run, Func<ActionContext, string> refusal)
        {
            return new CombatAction { Name = name, Requires = name, Group = ActionGroup.Class, Cost = 0, OncePerTurn = true, Summary = FeatList.Summaries[name], Refusal = refusal, Run = run };
        }

        private static CombatAction[] MoreClassFeats() =>
        [
            // ---------- wojownik ----------
            Feat("Assisting Shot", 1, StrikeNeed.Ranged, c => c.Encounter.StrikeAction(c, StrikeSpec.Plain, r =>
            {
                if (r.Hit && !c.Target.IsOut)
                    Mark(c.Target, c.Unit, "Assisting Shot", r.Critical ? 2 : 1, EffectEnd.SourceTurnStart);
                return "";
            }), press: true),
            Feat("Sleek Reposition", 1, StrikeNeed.Melee, c => c.Encounter.StrikeAction(c, StrikeSpec.Plain, r =>
            {
                if (r.Hit && !c.Target.IsOut && c.Target.Size <= c.Unit.Size)
                    return $" Przesunięcie: {c.Encounter.MoveWithinReach(c.Unit, c.Target, r.Critical ? 10 : 5, AttackRules.MeleeReachFeet(c.Strike.Weapon))} stóp.";
                if (r.Degree == DegreeOfSuccess.Failure && r.Roll != null)
                    c.Encounter.Afflict(c.Target, c.Unit, "Sleek Reposition", Condition.OffGuard, 1, EffectEnd.SourceTurnEnd, 1);
                return "";
            }), press: true, refusal: c => IsMeleeWeaponWith(c.Strike, w => w.HasTrait<FinesseTrait>() || w.Group == WeaponGroup.Polearm) ? null : "Potrzebna jest broń finesse albo drzewcowa."),
            Feat("Quick Reversal", 1, StrikeNeed.Melee, c => c.Encounter.QuickReversal(c), flourish: true, press: true, refusal: c =>
            {
                List<Combatant> flankers = c.Encounter.FlankersInReach(c);
                return flankers.Count < 2 ? "Musi cię flankować co najmniej dwóch wrogów w zasięgu." : c.Target != null && !flankers.Contains(c.Target) ? "Ten wróg cię nie flankuje." : null;
            }),
            Feat("Rebounding Toss", 2, StrikeNeed.Any, c => c.Encounter.ReboundingToss(c), flourish: true, refusal: c =>
                !IsMeleeWeaponWith(c.Strike, w => w.HasTrait<ThrownTrait>()) ? "Potrzebna jest broń do rzucania."
                : c.Target != null && BattleGrid.DistanceFeet(c.Unit, c.Target) <= 5 ? "Cel musi stać dalej, żeby broń odbiła się po rzucie." : null),

            // ---------- barbarzyńca ----------
            Feat("Shake it Off", 1, StrikeNeed.None, c =>
            {
                c.Unit.SetLingering(Condition.Frightened, Math.Max(c.Unit.LingeringValue(Condition.Frightened) - 1, 0));
                c.Encounter.ShakeSickness(c.Unit);
                return c.Encounter.Done($"{c.Unit.Name} otrząsa się: strach {c.Unit.ConditionValue(Condition.Frightened)}, mdłości {c.Unit.ConditionValue(Condition.Sickened)}.");
            }, rage: true, concentrate: true, target: ActionTarget.None, refusal: c =>
                c.Unit.LingeringValue(Condition.Frightened) + c.Unit.LingeringValue(Condition.Sickened) > 0 ? null : "Nie ma się z czego otrząsnąć."),
            Feat("Renewed Vigor", 1, StrikeNeed.None, c =>
            {
                int amount = (c.Unit.Actions.AttacksThisTurn > 0 ? c.Unit.Level : c.Unit.Level / 2) + c.Player.Core.AbilityModifier(AbilityScore.Constitution);
                c.Unit.GainTemporaryHp(amount, c.Unit.Effects.First(e => e.Name == Combatant.RageName));
                return c.Encounter.Done($"{c.Unit.Name} odzyskuje wigor: tymczasowe HP {c.Unit.TemporaryHp}.");
            }, rage: true, concentrate: true, target: ActionTarget.None),
            Feat("Thrash", 1, StrikeNeed.Unarmed, c => c.Encounter.Thrash(c, false), rage: true, target: ActionTarget.None, refusal: c => c.Unit.Held == null ? "Trzeba kogoś trzymać." : null),
            Feat("Dragon's Rage Breath", 2, StrikeNeed.None, c => c.Encounter.RageBreathAt(c), rage: true, concentrate: true, range: 30, refusal: c =>
                !c.Unit.Knows("Dragon Instinct") ? "Potrzebny jest Dragon Instinct." : OncePerFight(c, "Dragon's Rage Breath")),
            Feat("Spirits' Interference", 1, StrikeNeed.None, c =>
            {
                ActiveEffect spirits = Timed("Spirits' Interference", c.Unit, EffectEnd.SourceTurnStart, Math.Max(c.Encounter.RageRoundsLeft(c.Unit), 1));
                spirits.Modifiers.Add(new EffectModifier("interference", [], 5));
                c.Unit.AddEffect(spirits);
                return c.Encounter.Done($"{c.Unit.Name} otacza się duchami, które odchylają strzały.");
            }, rage: true, target: ActionTarget.None, refusal: c => c.Unit.HasModifier("interference") ? "Duchy już krążą." : null),
            Feat("Giant's Stature", 1, StrikeNeed.None, c =>
            {
                ActiveEffect giant = Timed("Giant's Stature", c.Unit, EffectEnd.SourceTurnStart, Math.Max(c.Encounter.RageRoundsLeft(c.Unit), 1));
                giant.Modifiers.Add(new EffectModifier("reach", [], c.Unit.Knows("Titan's Stature") ? 10 : 5));
                giant.Conditions[Condition.Clumsy] = 1;
                c.Unit.AddEffect(giant);
                return c.Encounter.Done($"{c.Unit.Name} rośnie: zasięg większy o {giant.Modifiers[0].Value} stóp.");
            }, rage: true, target: ActionTarget.None, refusal: c => c.Unit.Effects.Any(e => e.Name == "Giant's Stature") ? "Ta postać już urosła." : null),
            Feat("Oversized Throw", 2, StrikeNeed.None, c => c.Encounter.OversizedThrow(c), rage: true, range: 120, refusal: c => HasFreeHand(c.Player) ? null : "Potrzebna jest wolna ręka."),
            Feat("Disarming Assault", 1, StrikeNeed.Melee, c =>
            {
                ActionResult struck = c.Encounter.StrikeAction(c, StrikeSpec.Plain);
                if (c.Unit.Memory.LastStrike is not { Hit: true } || c.Target.IsOut || c.Unit.IsOut || c.Encounter.State != EncounterState.InProgress)
                    return struck;
                ActionResult disarm = c.Encounter.Disarm(c.Target, true);
                return disarm.Success ? new ActionResult(true, struck.Message + " " + disarm.Message) : struck;
            }, rage: true, flourish: true),
            Feat("Follow-Up Assault", 1, StrikeNeed.Melee, c =>
            {
                // Pożyczone cechy backswing i forceful
                int forceful = c.Strike.Weapon.HasTrait<ForcefulTrait>() ? 0 : Math.Min(c.Unit.Actions.AttacksThisTurn, 2) * DiceOf(c.Strike);
                return c.Encounter.StrikeAction(c, new StrikeSpec { AttackModifier = 1, DamageModifier = forceful });
            }, rage: true, refusal: c => c.Unit.Memory.LastAction == "Strike" && c.Unit.Memory.MissedWith is { } missed && missed == c.Strike?.Weapon ? null : "Poprzednią akcją musi być chybiony Strike tą samą bronią."),
            Feat("Mage Hunter", 2, StrikeNeed.Melee, c => c.Encounter.StrikeAction(c, StrikeSpec.Plain, r =>
            {
                if (r.HitForDamage)
                    c.Encounter.Afflict(c.Target, c.Unit, "Mage Hunter", Condition.Stupefied, r.Critical ? 2 : 1, EffectEnd.SourceTurnStart, 1);
                return "";
            }), rage: true, refusal: c => c.Target == null || c.Target.Memory.HasCastSpells ? null : "Ten cel nie rzucił jeszcze zaklęcia."),

            // ---------- zawadiaka i mnich ----------
            FinisherAction("Retreating Finisher", c => c.Encounter.Finisher(c, r =>
            {
                if (r.Degree != DegreeOfSuccess.Failure || r.Roll == null)
                    return "";
                c.Unit.Actions.GrantFreeStep();
                return " Darmowy krok.";
            }), c => c.Strike?.Weapon.Kind == WeaponKind.Ranged ? "Potrzebna jest broń wręcz." : null),
            Feat("Vivacious Bravado", 1, StrikeNeed.None, c =>
            {
                ActiveEffect bravado = Timed("Vivacious Bravado", c.Unit, EffectEnd.SourceTurnStart);
                bravado.Modifiers.Add(new EffectModifier("temp", [], c.Unit.Level + c.Player.Core.AbilityModifier(AbilityScore.Charisma)));
                c.Unit.AddEffect(bravado);
                return c.Encounter.Done($"{c.Unit.Name} nabiera animuszu: tymczasowe HP {c.Unit.TemporaryHp}.");
            }, target: ActionTarget.None, refusal: c => c.Unit.Memory.GainedPanache ? null : "W tej turze trzeba najpierw zyskać panache."),
            Feat("Whirling Throw", 1, StrikeNeed.None, c => c.Encounter.WhirlingThrow(c), target: ActionTarget.None, refusal: c =>
                c.Unit.Memory.UsedFinisher ? AfterFinisher : c.Unit.Held == null ? "Trzeba kogoś trzymać." : null),

            // ---------- champion, kapłan i druid ----------
            Feat("Expand Aura", 1, StrikeNeed.None, c =>
            {
                ActiveEffect aura = c.Unit.Level >= 16 ? Timed("Expand Aura", c.Unit, EffectEnd.Never, 0) : Timed("Expand Aura", c.Unit, EffectEnd.SourceTurnStart, c.Unit.Level >= 10 ? 10 : 1);
                aura.Modifiers.Add(new EffectModifier("championaura", [], 30));
                c.Unit.AddEffect(aura);
                return c.Encounter.Done($"{c.Unit.Name} rozszerza aurę do 30 stóp.");
            }, concentrate: true, target: ActionTarget.None, refusal: c => c.Unit.HasModifier("championaura") ? "Aura jest już rozszerzona." : null),
            FreeAfterSpell("Desperate Prayer", c =>
            {
                c.Player.Core.UseToday("Desperate Prayer");
                c.Player.Core.FocusSpent--;
                c.Unit.Memory.PrayedFocus = true;
                return c.Encounter.Done($"{c.Unit.Name} błaga o pomoc i dostaje punkt skupienia na tę turę.");
            }, c => c.Player.Core.UsedToday("Desperate Prayer") > 0 ? "Raz na dzień." : c.Player.Core.FreeFocusPoints(c.Player.ClassStats) > 0 || c.Player.Core.FocusSpent <= 0 ? "Działa dopiero bez punktów skupienia."
                : c.Unit.Memory.LastAction != null ? "Tylko na początku tury." : null),
            Spellshape("Cast Down"),
            FreeAfterSpell("Divine Weapon", c => c.Encounter.ChargeWeapon(c, "Divine Weapon", 4, "spirit"),
                c => AfterSpell(c, t => !t.Spell.IsFocus, "Potrzebne jest zaklęcie ze slotu.")),
            Feat("Channel Smite", 2, StrikeNeed.Melee, c => c.Encounter.ChannelSmite(c), refusal: c =>
                c.Target == null ? FontSpells.Any(s => c.Player.Core.CastingRanks(s, c.Player.ClassStats).Count > 0) ? null : "Brak zaklęć Heal i Harm." : SmiteSpell(c) == null ? "Brak zaklęcia, które rani ten cel." : null),
            Feat("Restorative Strike", 2, StrikeNeed.Melee, c => c.Encounter.RestorativeStrike(c), refusal: c => SelfHeal(c.Player) == null ? "Brak zaklęcia, które cię uleczy." : null),
            Feat("Deimatic Display", 1, StrikeNeed.None, c => c.Encounter.DeimaticDisplay(c), target: ActionTarget.None,
                refusal: c => c.Encounter.DisplayTargets(c.Unit).Any() ? null : "W zasięgu nie ma nikogo, kogo da się jeszcze zastraszyć."),
            Spellshape("Current Spell"),

            // ---------- czarodziej i zaklinacz ----------
            Spellshape("Energy Ablation"),
            FreeAfterSpell("Bespell Strikes", c => c.Encounter.ChargeWeapon(c, "Bespell Strikes", 6, c.Unit.Memory.LastSpell.Types.FirstOrDefault() ?? "force"), c => AfterSpell(c)),
            FreeAfterSpell("Energy Ward", c =>
            {
                string type = c.Unit.Memory.LastSpell.Types.First(EnergyTypes.Contains);
                ResistUntil(c.Unit, "Energy Ward", type, 4 + c.Unit.Memory.LastSpell.Rank, EffectEnd.SourceTurnStart, 1);
                return c.Encounter.Done($"{c.Unit.Name} zamienia resztki zaklęcia w osłonę: odporność {4 + c.Unit.Memory.LastSpell.Rank} na obrażenia {DamageTypes.DisplayName(type)}.");
            }, c => AfterSpell(c, t => t.Types.Any(EnergyTypes.Contains), "Zaklęcie musi zadać obrażenia od energii.")),
            Feat("Diverting Vortex", 1, StrikeNeed.None, c =>
            {
                AddModifier(c.Unit, c.Unit, "Diverting Vortex", EffectEnd.SourceTurnStart, 1, "ac.ranged", 1, "status");
                return c.Encounter.Done($"{c.Unit.Name} otacza się wirem: +1 do AC przeciw strzałom.");
            }, target: ActionTarget.None, refusal: c => AfterSpell(c)),

            // ---------- wyrocznia ----------
            Cursed("Whispers of Weakness", 1, c => c.Encounter.WhispersOfWeakness(c), c =>
                c.Target != null && c.Unit.Memory.UsedThisFight.Contains("whispers:" + c.Encounter._order.IndexOf(c.Target)) ? "Raz na walkę dla każdego celu." : null, ActionTarget.Enemy, 60),
            Cursed("Nudge the Scales", 1, c => c.Encounter.Done($"{c.Unit.Name} przechyla szalę: {c.Target.Name} odzyskuje {c.Encounter.HealUnit(c.Target, 2 * (1 + c.Unit.Level))} HP."),
                c => c.Target == null || c.Target.Health.CurrentHp < c.Target.Health.MaxHp && !c.Target.Health.IsDead ? null : "Ten cel nie potrzebuje leczenia.", ActionTarget.Patient, 30),
            Cursed("Foretell Harm", 0, c => c.Encounter.ForetellHarm(c), c =>
                AfterSpell(c, t => t.Hurt.Any(h => !h.IsOut && !c.Unit.Memory.UsedThisFight.Contains("harm:" + c.Encounter._order.IndexOf(h))), "Zaklęcie musi zranić kogoś, komu jeszcze nie wróżono."), oncePerTurn: true),
            Cursed("Debilitating Dichotomy", 2, c => c.Encounter.DebilitatingDichotomy(c), target: ActionTarget.Enemy, range: 30, concentrate: true),
            Cursed("The Dead Walk", 2, c => c.Encounter.TheDeadWalk(c), c => c.Encounter.NearestVisibleFoe(c.Unit, 35) == null ? "Duchy nie mają kogo dosięgnąć." : null),
            Cursed("Waters of Creation", 2, c =>
            {
                Dice.DiceSize die = c.Player.Core.Cursebound >= 3 ? Dice.DiceSize.D8 : Dice.DiceSize.D6;
                int amount = Dice.Roll(die, c.Unit.Level / 2);
                // Uproszczenie: fala omija wrogów, bo gracz ustawiłby się tak samo
                IEnumerable<string> healed = c.Encounter._order.Where(o => o.Side == c.Unit.Side && !o.IsUndead && !o.Health.IsDead && BattleGrid.DistanceFeet(o, c.Unit) <= 15)
                    .ToList().Select(o => $"{o.Name} +{c.Encounter.HealUnit(o, amount)} HP");
                return c.Encounter.Done($"{c.Unit.Name} rozlewa wody stworzenia: {string.Join(", ", healed.ToList())}.");
            })
        ];

        // ---------- wspólne ----------

        private SpellTrace _casting; // zaklęcie gracza w trakcie rozstrzygania

        private void TraceDamage(Combatant source, Combatant target, IEnumerable<DamagePart> parts)
        {
            if (_casting == null || source?.Memory.LastSpell != _casting)
                return;
            _casting.Types.AddRange(parts.Select(p => p.Type));
            if (target != source && !_casting.Hurt.Contains(target))
                _casting.Hurt.Add(target);
        }

        // Podstawowy rzut obronny: krytyczny sukces nic, sukces połowa, krytyczna porażka podwójnie
        private string BasicSave(Combatant source, Combatant target, SaveType save, int dc, int amount, string type)
        {
            Check.Result roll = AbilitySave(source, target, save, dc);
            bool critical = roll.Degree == DegreeOfSuccess.CriticalFailure;
            int dealt = DealDamage(source, target, (int)(amount * BasicMultiplier(roll.Degree)), type, critical);
            return $"{target.Name} {DegreeName(roll.Degree)}, obrażenia: {dealt} ({DamageTypes.DisplayName(type)})";
        }

        private static void ResistUntil(Combatant unit, string name, string type, int value, EffectEnd end, int turns)
        {
            ActiveEffect ward = Timed(name, unit, end, turns);
            ward.Modifiers.Add(new EffectModifier("res", [type], value));
            unit.AddEffect(ward);
        }

        // Znak na celu: najbliższy atak uprawnionej osoby dostaje premię, po czym znak znika
        private static void Mark(Combatant target, Combatant source, string name, int value, EffectEnd end)
        {
            ActiveEffect mark = Timed(name, source, end);
            mark.Modifiers.Add(new EffectModifier(name == "Assisting Shot" ? "assist" : "whisper", [], value));
            target.AddEffect(mark);
        }

        // Premie ze znaków: sytuacyjna od sojusznika i statusowa z własnych szeptów
        private static (int Circumstance, int Status) UseMarks(Combatant attacker, Combatant target)
        {
            ActiveEffect assist = target.Effects.FirstOrDefault(e => e.Source != attacker && e.Source?.Side == attacker.Side && e.Modifiers.Any(m => m.Kind == "assist"));
            ActiveEffect whisper = target.Effects.FirstOrDefault(e => e.Source == attacker && e.Modifiers.Any(m => m.Kind == "whisper"));
            if (assist != null)
                target.RemoveEffect(assist);
            if (whisper != null)
                target.RemoveEffect(whisper);
            return (assist?.Modifiers[0].Value ?? 0, whisper?.Modifiers[0].Value ?? 0);
        }

        private static void ShedRage(Combatant unit) => RemoveWhere(unit, e => e.Name == Combatant.RageName || RageBound.Contains(e.Name));

        private void ShakeSickness(Combatant unit)
        {
            int sickened = unit.LingeringValue(Condition.Sickened);
            if (sickened <= 0)
                return;
            // DC źródła mdłości nie jest zapamiętane, więc takie samo jak przy teście na końcu tury
            DegreeOfSuccess degree = Check.Roll(unit.SaveBonus(SaveType.Fortitude), 15 + unit.Level).Degree;
            unit.SetLingering(Condition.Sickened, Math.Max(sickened - (int)degree, 0));
        }

        // ---------- ciosy ----------

        private List<Combatant> FlankersInReach(ActionContext c)
        {
            return c.Strike == null ? new() : _order.Where(f => CanAttack(c.Unit, f) && IsFlanked(f, c.Unit) && StrikeRefusal(c.Unit, f, c.Strike, true) == null).ToList();
        }

        private ActionResult QuickReversal(ActionContext c)
        {
            int before = c.Unit.Actions.AttacksThisTurn;
            Combatant other = FlankersInReach(c).First(f => f != c.Target);
            StrikeResult first = MakeStrike(c.Unit, c.Target, c.Strike, new StrikeSpec { AttacksBefore = before });
            StrikeResult second = c.Unit.IsOut || other.IsOut ? null : MakeStrike(c.Unit, other, c.Strike, new StrikeSpec { AttacksBefore = before, CountsForPenalty = false });
            return FinishPair(c, first, second);
        }

        private ActionResult ReboundingToss(ActionContext c)
        {
            int before = c.Unit.Actions.AttacksThisTurn;
            StrikeResult first = MakeStrike(c.Unit, c.Target, c.Strike, new StrikeSpec { AttacksBefore = before });
            Combatant second = _order.Where(o => o != c.Target && CanAttack(c.Unit, o) && BattleGrid.DistanceFeet(o, c.Target) <= 10 && Grid.HasLineOfSight(c.Target, o))
                .OrderBy(o => BattleGrid.DistanceFeet(o, c.Target)).FirstOrDefault();
            StrikeResult next = first.Hit && !c.Unit.IsOut && second != null ? MakeStrike(c.Unit, second, c.Strike, new StrikeSpec { AttacksBefore = before }) : null;
            return FinishPair(c, first, next);
        }

        private ActionResult OversizedThrow(ActionContext c)
        {
            CharacterBuild build = c.Player.Build;
            Equipment.Weapon boulder = new()
            {
                Name = "Głaz", Category = WeaponCategory.Simple, Kind = WeaponKind.Ranged, Group = WeaponGroup.Sling, DamageDice = Dice.DiceSize.D10,
                DiceNumber = build.Has("Greater Weapon Specialization") ? 3 : build.Has("Weapon Specialization") ? 2 : 1,
                DamageType = WeaponDamageType.Bludgeoning, RangeIncrement = 20, Handedness = WeaponHandedness.OneHanded, TraitList = [Trait.Thrown(20)]
            };
            StrikeResult result = MakeStrike(c.Unit, c.Target, new StrikeOption("głaz", boulder, null, null, FixedDice: true), StrikeSpec.Plain);
            return FinishStrike(c.Unit, result);
        }

        private ActionResult RageBreathAt(ActionContext c)
        {
            c.Unit.Memory.UsedThisFight.Add("Dragon's Rage Breath");
            string type = DragonDamage(c.Player) ?? "fire";
            int amount = Dice.Roll(Dice.DiceSize.D6, c.Unit.Level);
            HashSet<GridPos> cells = SpellCells(RageBreath, c.Target.Position, 1, 2);
            List<string> texts = _order.Where(o => o != c.Unit && !o.IsOut && o.IsIn(cells)).ToList()
                .Select(o => BasicSave(c.Unit, o, SaveType.Reflex, c.Player.ClassDc, amount, type)).ToList();
            ActsHostile(c.Unit);
            return Done($"{c.Unit.Name} zieje smoczym gniewem: {string.Join("; ", texts)}.");
        }

        private string ScouringRage(PlayerCombatant unit)
        {
            string type = unit.Knows("Dragon Instinct") ? DragonDamage(unit) ?? "fire" : unit.Knows("Spirit Instinct") ? "spirit" : unit.Strikes.FirstOrDefault()?.DamageTypeOr(unit.Strikes[0].Weapon.DamageType) ?? "bludgeoning";
            List<string> texts = Watchers(unit).Where(f => BattleGrid.DistanceFeet(f, unit) <= 20).ToList()
                .Select(f => BasicSave(unit, f, SaveType.Fortitude, unit.ClassDc, unit.Level, type)).ToList();
            return texts.Count > 0 ? $" Scouring Rage: {string.Join("; ", texts)}." : "";
        }

        private ActionResult WhirlingThrow(ActionContext c)
        {
            Combatant target = c.Unit.Held;
            int difference = Math.Clamp((int)c.Unit.Size - (int)target.Size, -2, 2) * 2;
            int bonus = SkillOf(c.Unit, SkillName.Athletics, target) + difference + PenaltyFor(c.Unit, target, false, c.Unit.Actions.AttacksThisTurn);
            RegisterAttack(c.Unit);
            Check.Result roll = Check.Roll(bonus, ManeuverDc(target, SaveType.Fortitude));
            string text = $"{c.Unit.Name} ciska {target.Name}: {RollText(roll, bonus)}.";
            if (roll.Degree >= DegreeOfSuccess.Success)
            {
                int strength = c.Player.Core.AbilityModifier(AbilityScore.Strength);
                int reach = Math.Max(10 + 5 * strength, 5);
                target.BreakHold();
                int thrown = PushAway(c.Unit, target, reach);
                // Przeszkoda na drodze: liczy się pełna odległość rzutu
                int counted = thrown >= 10 && thrown < reach ? reach : thrown;
                int dealt = DealDamage(c.Unit, target, Math.Max(strength, 0) + (counted >= 10 ? Dice.Roll(Dice.DiceSize.D6, counted / 10) : 0), "bludgeoning");
                if (roll.Degree == DegreeOfSuccess.CriticalSuccess)
                    target.IsProne = true;
                text += $" Lot na {thrown} stóp, obrażenia: {dealt} (obuchowe).";
            }
            else if (roll.Degree == DegreeOfSuccess.CriticalFailure)
            {
                target.BreakHold();
                text += $" {target.Name} wyrywa się.";
            }
            return Done(text);
        }

        private IEnumerable<Combatant> DisplayTargets(Combatant unit)
        {
            return Watchers(unit).Where(f => BattleGrid.DistanceFeet(unit, f) <= 30 && !unit.Memory.Demoralized.Contains(f));
        }

        private ActionResult DeimaticDisplay(ActionContext c)
        {
            int natural = Dice.Roll(Dice.DiceSize.D20, 1);
            List<string> texts = DisplayTargets(c.Unit).ToList().Select(f =>
            {
                bool wild = f is MonsterCombatant m && m.Statblock.Traits.Any(t => t is "animal" or "fungus" or "plant");
                return DemoralizeRoll(c.Unit, f, wild ? 2 : -2, natural);
            }).ToList();
            return Done(string.Join(" ", texts));
        }

        // ---------- zaklęcia ----------

        // Uproszczenie: energia obejmuje wszystkie ciosy do końca tury, a nie jedną wskazaną broń
        private ActionResult ChargeWeapon(ActionContext c, string name, int die, string type)
        {
            ActiveEffect charge = Timed(name, c.Unit, EffectEnd.SourceTurnEnd);
            charge.Modifiers.Add(new EffectModifier("dice", [], 1, Type: type, Die: die));
            c.Unit.AddEffect(charge);
            return Done($"{c.Unit.Name} ładuje broń: +1k{die} ({DamageTypes.DisplayName(type)}) do końca tury.");
        }

        private static readonly Spell[] FontSpells = [SpellList.Heal, SpellList.Named("Harm")];

        private static Spell SmiteSpell(ActionContext c)
        {
            Spell spell = FontSpells[c.Target.IsUndead ? 0 : 1];
            return c.Player.Core.CastingRanks(spell, c.Player.ClassStats).Count > 0 ? spell : null;
        }

        private static Spell SelfHeal(PlayerCombatant unit)
        {
            Spell spell = FontSpells[unit.IsUndead ? 1 : 0];
            return unit.Core.CastingRanks(spell, unit.ClassStats).Count > 0 ? spell : null;
        }

        private ActionResult ChannelSmite(ActionContext c)
        {
            Spell spell = SmiteSpell(c);
            int rank = c.Player.Core.CastingRanks(spell, c.Player.ClassStats)[0];
            c.Player.Core.ConsumeSlot(spell, rank, c.Player.ClassStats);
            return StrikeAction(c, StrikeSpec.Plain, r =>
            {
                if (!r.Hit)
                    return Rebound(c.Player, c.Target, spell, rank);
                if (c.Target.IsOut)
                    return "";
                int dealt = DealDamage(c.Unit, c.Target, Dice.Roll(Dice.DiceSize.D8, rank) * (r.Critical ? 2 : 1), c.Target.IsUndead ? "vitality" : "void", r.Critical);
                return $" {spell.Name} rangi {rank} przepływa przez cios: {dealt} obrażeń.";
            });
        }

        private ActionResult RestorativeStrike(ActionContext c)
        {
            Spell spell = SelfHeal(c.Player);
            int rank = c.Player.Core.CastingRanks(spell, c.Player.ClassStats)[0];
            c.Player.Core.ConsumeSlot(spell, rank, c.Player.ClassStats);
            int amount = Dice.Roll(c.Unit.Knows("Healing Hands") && spell == SpellList.Heal ? Dice.DiceSize.D10 : Dice.DiceSize.D8, rank);
            string healed = $"{c.Unit.Name} odzyskuje {HealUnit(c.Unit, amount)} HP. ";
            StrikeResult result = MakeStrike(c.Unit, c.Target, c.Strike, StrikeSpec.Plain);
            string extra = "";
            if (result.Hit && !c.Unit.IsOut)
            {
                Combatant ally = _order.Where(o => o != c.Unit && o.Side == c.Unit.Side && !o.Health.IsDead && o.IsUndead == c.Unit.IsUndead && o.Health.CurrentHp < o.Health.MaxHp
                    && BattleGrid.DistanceFeet(o, c.Target) <= 5).OrderBy(o => (double)o.Health.CurrentHp / o.Health.MaxHp).FirstOrDefault();
                if (ally != null)
                    extra = $" {ally.Name} odzyskuje {HealUnit(ally, amount)} HP.";
            }
            result.Summary = healed + result.Summary;
            return FinishStrike(c.Unit, result, extra);
        }

        // Skutek zmiany zaklęcia, wybranej tuż przed rzuceniem
        private string ApplySpellshape(PlayerCombatant caster, string shape, Spell spell, SpellTrace trace)
        {
            switch (shape)
            {
                case "Cast Down" when FontSpells.Contains(spell) && trace.Hurt.Count == 1 && !trace.Hurt[0].IsOut:
                    Combatant fallen = trace.Hurt[0];
                    fallen.IsProne = true;
                    if (trace.Overwhelmed.Contains(fallen))
                        AddModifier(fallen, caster, shape, EffectEnd.SourceTurnStart, 10, "speed", -10, "status");
                    return $" Cast Down: {fallen.Name} pada na ziemię.";
                case "Current Spell" when spell.Traits.Contains("air") || spell.Traits.Contains("water"):
                    ActiveEffect current = Timed(shape, caster, EffectEnd.SourceTurnStart);
                    current.Modifiers.Add(new EffectModifier("mod", ["ac"], 1, "circumstance"));
                    current.Modifiers.Add(new EffectModifier("mod", ["ac.ranged"], 1));
                    caster.AddEffect(current);
                    return " Current Spell: +1 do AC, a przeciw strzałom +2.";
                case "Energy Ablation" when spell.DamageAt(trace.Rank, spell.Actions, false).Select(d => d.Type).FirstOrDefault(EnergyTypes.Contains) is string type:
                    ResistUntil(caster, shape, type, trace.Rank, EffectEnd.SourceTurnEnd, 2);
                    return $" Energy Ablation: odporność {trace.Rank} na obrażenia {DamageTypes.DisplayName(type)}.";
                default:
                    return ApplySupportShape(caster, shape, spell, trace);
            }
        }

        // ---------- wyrocznia ----------

        private static int MaxCurse(Combatant unit) => unit.Knows("Extreme Curse") ? 4 : unit.Knows("Major Curse") ? 3 : 2;

        private void DeepenCurse(PlayerCombatant unit)
        {
            if (unit.Memory.LastAction == "Forestall Curse")
            {
                Write($"{unit.Name}: klątwa powstrzymana.");
                return;
            }
            unit.Core.Cursebound = Math.Min(unit.Core.Cursebound + 1, MaxCurse(unit));
            ApplyCurse(unit);
            Write($"{unit.Name}: klątwa {unit.Core.Cursebound}.");
        }

        private static bool Suffers(Combatant unit, string curse) => unit is PlayerCombatant { Core.Cursebound: > 0 } && unit.Knows(curse);

        // Skutki klątwy zależą od tajemnicy i rosną razem z jej wartością. Zmniejsza ją tylko ponowne skupienie.
        private static void ApplyCurse(PlayerCombatant unit)
        {
            RemoveWhere(unit, e => e.Name == CurseName);
            int value = unit.Core.Cursebound;
            if (value <= 0)
                return;
            ActiveEffect curse = Timed(CurseName, unit, EffectEnd.Never, 0);
            if (unit.Knows("Lighter than Air"))
            {
                curse.Modifiers.Add(new EffectModifier("fly", [], unit.BaseSpeedFeet));
                if (value >= 3)
                    curse.Modifiers.Add(new EffectModifier("mod", ["speed"], 10, "status"));
            }
            void Modify(int amount, params string[] stats) => curse.Modifiers.Add(new EffectModifier("mod", stats, amount, "status"));
            void Weak(params string[] types) => curse.Modifiers.Add(new EffectModifier("weak", types, value >= 3 ? 5 + unit.Level : 2));
            if (unit.Knows("Curse of Ancestral Meddling"))
                curse.Conditions[Condition.Clumsy] = value;
            if (unit.Knows("Curse of the Sky's Call"))
                curse.Conditions[Condition.Enfeebled] = value;
            if (unit.Knows("Curse of Engulfing Flames"))
                unit.Persistent["fire"] = new PersistentDamage("fire", value.ToString());
            if (unit.Knows("Curse of Outpouring Life"))
                curse.Modifiers.Add(new EffectModifier("heal", [], -unit.Level * value, "status"));
            if (unit.Knows("Curse of Torrential Knowledge"))
            {
                Modify(-value, "perception", "will");
                if (value >= 4)
                    curse.Conditions[Condition.Stupefied] = 1;
            }
            if (unit.Knows("Curse of Inclement Headwinds"))
            {
                Weak("electricity");
                if (value >= 2)
                    curse.Modifiers.Add(new EffectModifier("mod", ["attack.ranged"], -2, "circumstance"));
                if (value >= 4)
                    Modify(-10, "speed");
            }
            if (unit.Knows("Curse of the Living Death"))
            {
                Weak("vitality", "void");
                if (value >= 2)
                    Modify(value >= 4 ? -2 : -1, "fortitude");
            }
            if (unit.Knows("Curse of the Mortal Warrior"))
            {
                curse.Modifiers.Add(new EffectModifier("spellweak", [], value >= 3 ? unit.Level : 2));
                if (value >= 2)
                    Modify(value >= 4 ? -2 : -1, "saves.magic");
            }
            if (unit.Knows("Water Walker"))
                curse.Modifiers.Add(new EffectModifier(WaterWalkKind, [], 1));
            if (!curse.IsEmpty)
                unit.AddEffect(curse);
        }

        private ActionResult WhispersOfWeakness(ActionContext c)
        {
            c.Unit.Memory.UsedThisFight.Add("whispers:" + _order.IndexOf(c.Target));
            Mark(c.Target, c.Unit, "Whispers of Weakness", 2, EffectEnd.SourceTurnEnd);
            SaveType weakest = Enum.GetValues<SaveType>().OrderBy(s => c.Target.SaveBonus(s)).First();
            string weak = c.Target is MonsterCombatant { Statblock.Weaknesses.Count: > 0 } monster ? $"słabości: {string.Join(", ", monster.Statblock.Weaknesses.Select(w => $"{w.Key} {w.Value}"))}" : "brak słabości";
            return Done($"{c.Unit.Name} słyszy szepty o {c.Target.Name}: {weak}, najsłabszy rzut {weakest}. Najbliższy atak +2.");
        }

        private ActionResult ForetellHarm(ActionContext c)
        {
            SpellTrace trace = c.Unit.Memory.LastSpell;
            Combatant target = trace.Hurt.First(h => !h.IsOut && !c.Unit.Memory.UsedThisFight.Contains("harm:" + _order.IndexOf(h)));
            c.Unit.Memory.UsedThisFight.Add("harm:" + _order.IndexOf(target));
            ActiveEffect doom = Timed("Foretell Harm", c.Unit, EffectEnd.TargetTurnStart);
            doom.Modifiers.Add(new EffectModifier("foretold", [], 2 * trace.Rank, Type: trace.Types.FirstOrDefault() ?? "spirit"));
            target.AddEffect(doom);
            return Done($"{c.Unit.Name} przepowiada nieszczęście: {target.Name} straci {2 * trace.Rank} HP na początku swojej tury.");
        }

        private void FulfillProphecies(Combatant unit)
        {
            foreach (ActiveEffect doom in unit.Effects.Where(e => e.Name == "Foretell Harm").ToList())
            {
                unit.RemoveEffect(doom);
                Write($"Przepowiednia się spełnia: {unit.Name} traci {DealDamage(doom.Source, unit, doom.Modifiers[0].Value, doom.Modifiers[0].Type)} HP.");
            }
        }

        private ActionResult DebilitatingDichotomy(ActionContext c)
        {
            int amount = Dice.Roll(Dice.DiceSize.D6, 3 * Math.Max((c.Unit.Level - 2) / 2, 1));
            List<string> texts = new();
            foreach (Combatant victim in new[] { c.Target, c.Unit })
            {
                Check.Result roll = AbilitySave(c.Unit, victim, SaveType.Will, c.Player.SpellDc, against: "mental");
                if (victim == c.Unit)
                    roll = roll with { Degree = Check.Shift(roll.Degree, 1) };
                int dealt = DealDamage(c.Unit, victim, (int)(amount * BasicMultiplier(roll.Degree)), "mental", roll.Degree == DegreeOfSuccess.CriticalFailure);
                if (victim == c.Target && roll.Degree == DegreeOfSuccess.CriticalFailure && !victim.IsOut)
                    Inflict(victim, Condition.Stunned, 1);
                texts.Add($"{victim.Name} {DegreeName(roll.Degree)}, obrażenia: {dealt} (psychiczne)");
            }
            ActsHostile(c.Unit);
            return Done($"{c.Unit.Name} odsłania sprzeczność: {string.Join("; ", texts)}.");
        }

        // Uproszczenie: duchy uderzają od razu i znikają, więc nie flankują
        private ActionResult TheDeadWalk(ActionContext c)
        {
            int warriors = Math.Clamp(1 + c.Player.Core.Cursebound, 2, 4);
            List<string> texts = new();
            for (int i = 0; i < warriors && NearestVisibleFoe(c.Unit, 35) is Combatant foe; i++)
            {
                Check.Result roll = Check.Roll(c.Player.SpellAttack, foe.ArmorClass - (foe.IsOffGuard ? 2 : 0));
                int dealt = roll.Degree >= DegreeOfSuccess.Success
                    ? DealDamage(c.Unit, foe, Dice.Roll(Dice.DiceSize.D6, 4) * (roll.Degree == DegreeOfSuccess.CriticalSuccess ? 2 : 1), "spirit", roll.Degree == DegreeOfSuccess.CriticalSuccess) : 0;
                texts.Add($"{foe.Name} {DegreeName(roll.Degree)}{(dealt > 0 ? $", obrażenia: {dealt} (duchowe)" : "")}");
            }
            ActsHostile(c.Unit);
            return Done($"{c.Unit.Name} wzywa poległych wojowników: {string.Join("; ", texts)}.");
        }

        // ---------- początek walki i tury ----------

        // Premie do inicjatywy i zdolności używane tuż przed nią
        private void PrepareInitiative()
        {
            PrepareClassFeats();
            foreach (PlayerCombatant cursed in _order.OfType<PlayerCombatant>())
                ApplyCurse(cursed);
            foreach (PlayerCombatant oracle in _order.OfType<PlayerCombatant>().Where(u => u.Knows("Oracular Warning") && u.Core.Cursebound < MaxCurse(u)).ToList())
            {
                List<Combatant> warned = _order.Where(o => o != oracle && o.Side == oracle.Side && !o.IsOut && BattleGrid.DistanceFeet(o, oracle) <= 20).ToList();
                if (warned.Count == 0)
                    continue;
                int bonus = Math.Max(oracle.Core.Cursebound + 1, 2);
                foreach (Combatant ally in warned)
                {
                    ActiveEffect warning = Timed("Oracular Warning", oracle, EffectEnd.SourceTurnStart, 10);
                    warning.Modifiers.Add(new EffectModifier("temp", [], oracle.Level / 2));
                    warning.Modifiers.Add(new EffectModifier("initiative", [], bonus));
                    ally.AddEffect(warning);
                }
                Write($"{oracle.Name} ostrzega drużynę: +{bonus} do inicjatywy.");
                DeepenCurse(oracle);
            }
        }

        private static int InitiativeRoll(Combatant unit)
        {
            // After You: postać z wyboru rusza ostatnia
            if (unit.Knows("After You") && unit.Knows("Panache"))
                return 0;
            int natural = Dice.Roll(Dice.DiceSize.D20, 1);
            // Eye of Apprehension: dwa rzuty, liczy się lepszy
            if (ReadyTalisman(unit, "eye") is Talisman eye)
            {
                SpendTalisman((PlayerCombatant)unit, eye);
                natural = Math.Max(natural, Dice.Roll(Dice.DiceSize.D20, 1));
            }
            return natural + unit.InitiativeBonus + unit.ModifierValue("initiative") + (unit.Knows("Swaggering Initiative") ? 2 : 0);
        }

        private void SwaggerIn()
        {
            foreach (Combatant unit in _order)
            {
                if (unit.Knows("After You") || unit == _order[0] && unit.Knows("Swaggering Initiative"))
                    GainPanache(unit);
            }
        }

        private void StartTurnFeats(Combatant unit)
        {
            SwallowSpite(unit);
            // Płomienie wyroczni gasną tylko razem z klątwą
            if (Suffers(unit, "Curse of Engulfing Flames"))
                unit.Persistent["fire"] = new PersistentDamage("fire", ((PlayerCombatant)unit).Core.Cursebound.ToString());
            if (unit.Knows("Even the Odds") && !unit.HasPanache && unit.Knows("Panache") && Watchers(unit).Any(f => IsFlanked(f, unit)) && unit.Memory.UsedThisFight.Add("even-the-odds"))
            {
                GainPanache(unit, true);
                foreach (ActiveEffect panache in unit.Effects.Where(e => e.Name == Combatant.PanacheName))
                    panache.Turns = 1;
                Write($"{unit.Name} uśmiecha się w okrążeniu: panache do końca tury.");
            }
        }

        // Niewykorzystany punkt z Desperate Prayer przepada
        private static void LosePrayer(Combatant unit)
        {
            if (unit is PlayerCombatant player && unit.Memory.PrayedFocus && player.Core.FreeFocusPoints(player.ClassStats) > 0)
                player.Core.FocusSpent++;
            unit.Memory.PrayedFocus = false;
        }

        // Kapłan odzyskuje punkt skupienia, gdy pada sojusznik
        private void SurgeFocus(Combatant fallen)
        {
            foreach (PlayerCombatant cleric in _order.OfType<PlayerCombatant>().Where(u => u != fallen && u.Side == fallen.Side && !u.IsOut && u.Knows("Surging Focus") && u.Core.FocusSpent > 0 && u.Core.UsedToday("Surging Focus") == 0))
            {
                cleric.Core.UseToday("Surging Focus");
                cleric.Core.FocusSpent--;
                Write($"{cleric.Name}: Surging Focus przywraca punkt skupienia.");
            }
        }

        // Scars of Steel i Wounded Rage: odpowiedź barbarzyńcy na ranę
        private int AbsorbWithScars(Combatant target, int total, bool critical, bool physical)
        {
            if (!critical || !physical || !target.IsRaging || !target.Knows("Scars of Steel") || !CanReact(target, evenRestrained: true) || target is not PlayerCombatant player || player.Core.UsedToday("Scars of Steel") > 0)
                return total;
            player.Core.UseToday("Scars of Steel");
            target.Actions.UseReaction();
            int resisted = Math.Max(player.Core.AbilityModifier(AbilityScore.Constitution) + target.Level / 2, 0);
            Write($"{target.Name} napina mięśnie: odporność {resisted}.");
            return Math.Max(total - resisted, 0);
        }

        private void AnswerWound(Combatant target)
        {
            if (target is not PlayerCombatant player || !target.Knows("Wounded Rage") || !target.Knows("Rage") || target.IsRaging || target.Has(Condition.Fatigued))
                return;
            _pending.Enqueue(() =>
            {
                if (player.IsOut || player.IsRaging || !CanReact(player, evenRestrained: true))
                    return;
                player.Actions.UseReaction();
                Write("Wounded Rage! " + EnterRage(player));
            });
        }
    }
}
