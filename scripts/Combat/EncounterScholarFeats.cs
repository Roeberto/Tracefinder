using System;
using System.Collections.Generic;
using System.Linq;
using Tracefinder.Character;
using Tracefinder.Gameplay;
using Tracefinder.Items;

namespace Tracefinder.Combat
{
    // Featy alchemika, śledczego, championa i kapłana do 10 poziomu. Źródło: dane Foundry, packs/pf2e/feats.
    public partial class Encounter
    {
        private const string FreeStratagem = "Devise a Stratagem (Person of Interest)";
        private const string SuspectName = "Person of Interest";
        private const string ZealKind = "zeal";
        private const string SanctifyKind = "sanctify";
        private const string AdmixtureKey = "admixture";
        private const int HealingBombFeet = 20;

        // Premonition of Avoidance działa na cały rzut przeciw zagrożeniu, także sojuszników
        private (Combatant Seer, Combatant Hazard, int Round, int Turn) _premonition;

        // ---------- katalog ----------

        private static CombatAction[] ScholarFeats() =>
        [
            // ---------- alchemik ----------
            Feat("Improvise Admixture", 1, StrikeNeed.None, c =>
            {
                int bonus = SkillOf(c.Unit, SkillName.Crafting);
                Check.Result roll = Check.Roll(bonus, LevelDc(c.Unit.Level));
                int gained = Math.Min((int)roll.Degree, c.Player.Core.UsedToday(CharacterCore.VialKey));
                c.Player.Core.UseToday(AdmixtureKey);
                c.Player.Core.DailyUses[CharacterCore.VialKey] = c.Player.Core.UsedToday(CharacterCore.VialKey) - gained;
                return c.Encounter.Done($"{c.Unit.Name} miesza resztki: {RollText(roll, bonus)}. Fiolki: +{gained}.");
            }, concentrate: true, target: ActionTarget.None, refusal: c => c.Player.Core.UsedToday(AdmixtureKey) > 0 ? "Raz dziennie."
                : c.Player.Core.UsedToday(CharacterCore.VialKey) > 0 ? null : "Fiolki są pełne."),
            Feat("Revivifying Mutagen", 1, StrikeNeed.None, c =>
            {
                RemoveWhere(c.Unit, e => e.Item?.IsMutagen == true);
                return c.Encounter.Done($"{c.Unit.Name} spala mutagen i odzyskuje {c.Encounter.HealUnit(c.Unit, Dice.Roll(Dice.DiceSize.D6, Math.Max(c.Unit.Level / 2, 1)))} HP.");
            }, concentrate: true, target: ActionTarget.None, refusal: c => HasMutagen(c.Unit) ? null : NoMutagen),
            new CombatAction
            {
                Name = "Regurgitate Mutagen", Requires = "Regurgitate Mutagen", Group = ActionGroup.Class, Target = ActionTarget.Enemy, RangeFeet = 30, Manipulate = true, Summary = FeatList.Summaries["Regurgitate Mutagen"],
                Refusal = c => HasMutagen(c.Unit) ? null : NoMutagen,
                Run = c =>
                {
                    RemoveWhere(c.Unit, e => e.Item?.IsMutagen == true);
                    Check.Result save = c.Encounter.AbilitySave(c.Unit, c.Target, SaveType.Reflex, DcOf(c.Unit));
                    int dealt = c.Encounter.DealDamage(c.Unit, c.Target, Healing.HalvedOrScaled(Dice.Roll(Dice.DiceSize.D6, Math.Max(c.Unit.Level / 2, 1)), save.Degree), "acid");
                    if (save.Degree <= DegreeOfSuccess.Failure && !c.Target.IsOut)
                        Inflict(c.Target, Condition.Sickened, save.Degree == DegreeOfSuccess.CriticalFailure ? 2 : 1);
                    return c.Encounter.Done($"{c.Unit.Name} pluje kwasem w {c.Target.Name}: {DegreeName(save.Degree)}, {dealt} HP.");
                }
            },
            new CombatAction
            {
                Name = "Healing Bomb", Requires = "Healing Bomb", Group = ActionGroup.Class, Target = ActionTarget.Patient, RangeFeet = HealingBombFeet, Manipulate = true, Summary = FeatList.Summaries["Healing Bomb"],
                Refusal = c => BestElixir(c.Player) == null ? "Potrzebny jest Elixir of Life."
                    : c.Target != null && (c.Target.Health.IsDead || c.Target.IsUndead) ? "Temu celowi to nie pomoże." : null,
                Run = c => c.Encounter.ThrowElixir(c)
            },
            Additive("Smoke Bomb", "Smoke Bomb", "Smoke Bomb"),
            Additive("Debilitating Bomb: olśnienie", "Debilitating Bomb", "Debilitating Bomb"),
            Additive("Debilitating Bomb: ogłuszenie", "Debilitating Bomb", "Debilitating Bomb"),
            Additive("Debilitating Bomb: off-guard", "Debilitating Bomb", "Debilitating Bomb"),
            Additive("Debilitating Bomb: szybkość", "Debilitating Bomb", "Debilitating Bomb"),
            Additive("Debilitating Bomb: niezdarność", "Greater Debilitating Bomb", "Greater Debilitating Bomb"),
            Additive("Debilitating Bomb: osłabienie", "Greater Debilitating Bomb", "Greater Debilitating Bomb"),
            Additive("Debilitating Bomb: otępienie", "Greater Debilitating Bomb", "Greater Debilitating Bomb"),

            // ---------- śledczy ----------
            Feat(SuspectName, 1, StrikeNeed.None, c =>
            {
                c.Unit.Memory.UsedThisFight.Add(SuspectName);
                c.Encounter.MarkSuspect(c.Unit, c.Target);
                return c.Encounter.Done($"{c.Unit.Name} bierze na celownik: {c.Target.Name}.");
            }, range: 1000, refusal: c => c.Unit.Memory.UsedThisFight.Contains(SuspectName) ? "Raz na walkę." : null),
            new CombatAction
            {
                Name = FreeStratagem, Requires = SuspectName, Group = ActionGroup.Class, Cost = 0, Target = ActionTarget.Enemy, RangeFeet = 1000, Concentrate = true, OncePerTurn = true, Summary = FeatList.Summaries[SuspectName],
                Refusal = c => c.Unit.Memory.UsedThisTurn.Contains("Devise a Stratagem") ? "Raz na turę."
                    : c.Target != null && !IsSuspect(c.Unit, c.Target) ? "Ten cel nie jest podejrzany (Person of Interest)."
                    : c.Encounter._order.Any(o => !o.IsOut && IsSuspect(c.Unit, o)) ? null : "Najpierw wskaż podejrzanego (Person of Interest).",
                Run = c =>
                {
                    c.Unit.Memory.UsedThisTurn.Add("Devise a Stratagem");
                    return c.Encounter.DeviseStratagem(c);
                }
            },
            Feat("Defensive Stratagem", 0, StrikeNeed.None, c =>
            {
                c.Unit.Memory.GuardedFrom = c.Unit.Memory.StratagemTarget;
                c.Unit.Memory.StratagemTarget = null;
                return c.Encounter.Done($"{c.Unit.Name} rezygnuje z ataku i pilnuje się przed: {c.Unit.Memory.GuardedFrom.Name}.");
            }, target: ActionTarget.None, refusal: c => c.Unit.Memory.StratagemTarget == null ? "Najpierw użyj Devise a Stratagem." : null),
            Feat("Connect the Dots", 2, StrikeNeed.None, c => c.Encounter.ConnectDots(c), concentrate: true, range: 1000, refusal: c =>
                c.Encounter.PartnerFor(c.Unit, c.Target) == null ? "Nie widać sojusznika, który by na tym skorzystał."
                : c.Target != null && c.Target.Memory.UsedThisFight.Contains("Connect the Dots") ? "Ten cel nie da się już na to nabrać." : null),
            Feat("Just One More Thing", 1, StrikeNeed.None, c =>
            {
                (string action, Combatant target) = c.Unit.Memory.FailedTalk;
                c.Unit.Memory.UsedThisFight.Add("more-thing:" + c.Encounter._order.IndexOf(target));
                if (action == "Demoralize")
                    return c.Encounter.Done("Just One More Thing: " + c.Encounter.DemoralizeRoll(c.Unit, target, 0));
                return c.Encounter.Feint(new ActionContext { Encounter = c.Encounter, Unit = c.Unit, Target = target, Point = target.Position }, false);
            }, target: ActionTarget.None, refusal: c =>
                c.Unit.Memory.FailedTalk.Target is not { IsOut: false } target || c.Unit.Memory.LastAction != c.Unit.Memory.FailedTalk.Action ? "Ostatnią akcją musi być nieudany Feint albo Demoralize."
                : c.Unit.Memory.UsedThisFight.Contains("more-thing:" + c.Encounter._order.IndexOf(target)) ? "Na tym celu to już nie zadziała." : null),

            // ---------- champion i kapłan ----------
            CruelShape("Greater Cruelty: niezdarność"),
            CruelShape("Greater Cruelty: otępienie"),
            Feat("Sanctify Armament", 1, StrikeNeed.None, c =>
            {
                RemoveWhere(c.Unit, e => e.Name == "Sanctify Armament");
                ActiveEffect blessing = Timed("Sanctify Armament", c.Unit, c.Unit.Knows("Lasting Armament") ? EffectEnd.Never : EffectEnd.SourceTurnStart);
                blessing.Modifiers.Add(new EffectModifier("tag", [SanctityOf(c.Player)], 1));
                blessing.Modifiers.Add(new EffectModifier(SanctifyKind, [], 2));
                c.Unit.AddEffect(blessing);
                return c.Encounter.Done($"{c.Unit.Name} poświęca broń.");
            }, target: ActionTarget.None, refusal: c => SanctityOf(c.Player) == null ? "Postać nie ma cechy holy ani unholy." : null)
        ];

        private const string NoMutagen = "Potrzebny jest działający mutagen.";

        // Dodatek do następnej bomby zrobionej samemu, najwyżej jeden naraz
        private static CombatAction Additive(string name, string feat, string summary, int cost = 0) => new()
        {
            Name = name, Requires = feat, Group = ActionGroup.Class, Cost = cost, Manipulate = cost > 0, Summary = FeatList.Summaries[summary],
            Refusal = c => c.Unit.Memory.Additive == name ? "Ten dodatek jest już przygotowany." : null,
            Run = c =>
            {
                c.Unit.Memory.Additive = name;
                return c.Encounter.Done($"{c.Unit.Name} dosypuje dodatek do następnej bomby: {name}.");
            }
        };

        private static CombatAction CruelShape(string name) => new()
        {
            Name = name, Requires = "Greater Cruelty", Group = ActionGroup.Class, Concentrate = true, Summary = FeatList.Summaries["Greater Cruelty"],
            Run = c => c.Encounter.Done($"{c.Unit.Name} przygotowuje zaklęcie: {name}.")
        };

        // ---------- alchemik ----------

        private static bool HasMutagen(Combatant unit) => unit.Effects.Any(e => e.Item?.IsMutagen == true);

        private static Consumable BestElixir(PlayerCombatant unit) =>
            ItemCatalog.Consumables.Where(i => i.Name.EndsWith("Elixir of Life") && unit.Core.CountOf(i) > 0).OrderByDescending(i => i.ItemLevel).FirstOrDefault();

        private ActionResult ThrowElixir(ActionContext c)
        {
            Consumable elixir = BestElixir(c.Player);
            bool infused = c.Player.Core.SpendItem(elixir);
            Cast cast = new() { Caster = c.Player, Item = elixir, Spell = elixir.Effect, Rank = elixir.SpellRank, Actions = 1, Point = c.Target.Position, Dc = elixir.Dc };
            string text = Affect(cast, c.Target, 0) + FieldBenefit(c.Player, c.Target, elixir, infused) + ElixirExtras(c.Player, c.Target, elixir, infused);
            int splash = int.Parse(elixir.HealingFormula.Split('d')[0]);
            List<string> near = _order.Where(u => u != c.Target && !u.IsOut && !u.IsUndead && BattleGrid.DistanceFeet(u, c.Target) <= SplashFeet && Grid.HasLineOfSight(c.Target, u))
                .Select(u => $"{u.Name} +{HealUnit(u, splash, false)}").ToList();
            return Done($"{c.Unit.Name} rzuca {elixir.Name} w {c.Target.Name}: {text}.{(near.Count > 0 ? $" Obok: {string.Join(", ", near)}." : "")}");
        }

        // Clotting Elixirs, Invigorating Elixir i Mutant Physique
        private static string ElixirExtras(PlayerCombatant player, Combatant target, Consumable item, bool infused)
        {
            if (item.IsMutagen && player == target && player.Knows("Mutant Physique"))
                return Mutate(player, item) + Innervate(player, item);
            if (item.IsMutagen && player == target)
                return Innervate(player, item);
            if (!infused || !item.Traits.Contains("elixir") || !item.Traits.Contains("healing"))
                return "";
            string text = "";
            if (player.Knows("Clotting Elixirs") && target.Persistent.ContainsKey("bleed") && Dice.Roll(Dice.DiceSize.D20, 1) >= 10)
            {
                target.Persistent.Remove("bleed");
                text += ", krwawienie ustaje";
            }
            if (!player.Knows("Invigorating Elixir"))
                return text;
            // Uproszczenie: Improved Invigorating Elixir daje obie listy, a stan wybiera gra
            IEnumerable<Condition> cures = Invigorated.Concat(player.Knows("Improved Invigorating Elixir") ? MoreInvigorated : []).Concat(player.Knows("Supreme Invigorating Elixir") ? [Condition.Petrified, Condition.Stunned] : []);
            Condition? ailment = cures.Where(target.Has).OrderByDescending(target.ConditionValue).Select(a => (Condition?)a).FirstOrDefault();
            if (ailment == null || !target.Memory.UsedThisFight.Add("invigorated"))
                return text;
            if (Check.Roll(player.ClassDc - 10 + (player.Knows("Supreme Invigorating Elixir") ? 2 : 0), LevelDc(player.Level)).Degree < DegreeOfSuccess.Success)
                return text + $", {Conditions.DisplayName(ailment.Value)} zostaje";
            target.ClearCondition(ailment.Value);
            return text + $", {Conditions.DisplayName(ailment.Value)} mija";
        }

        private static readonly Condition[] Invigorated = [Condition.Clumsy, Condition.Enfeebled, Condition.Sickened, Condition.Stupefied];
        private static readonly Condition[] MoreInvigorated =
            [Condition.Paralyzed, Condition.Confused, Condition.Controlled, Condition.Slowed, Condition.Blinded, Condition.Fleeing, Condition.Frightened, Condition.Drained, Condition.Deafened];

        private static string Mutate(PlayerCombatant player, Consumable item)
        {
            ActiveEffect mutagen = player.Effects.LastOrDefault(e => e.Item == item);
            if (mutagen != null && item.Name.EndsWith("Juggernaut Mutagen"))
            {
                mutagen.Modifiers.Add(new EffectModifier("res", ["physical"], player.Level / 2));
                return $", odporność na obrażenia fizyczne {player.Level / 2}";
            }
            if (mutagen == null || !item.Name.EndsWith("Bestial Mutagen"))
                return "";
            int bonus = mutagen.Modifiers.Where(m => m.Stats.Contains("skill.athletics")).Select(m => m.Value).DefaultIfEmpty(0).Max();
            mutagen.Modifiers.Add(new EffectModifier("mod", ["skill.intimidation"], bonus, "item"));
            return $", +{bonus} do Zastraszania";
        }

        // Dodatek działa po rzucie bombą zrobioną przez alchemika
        private string AdditiveEffect(PlayerCombatant player, Combatant target, string additive, bool hit)
        {
            if (additive == "Smoke Bomb")
            {
                ActiveZone smoke = new()
                {
                    Name = "Smoke Bomb", Caster = player, Turns = 10,
                    EffectFor = () =>
                    {
                        ActiveEffect veil = new() { Name = "Smoke Bomb", Source = player, FromArea = true };
                        veil.Conditions[Condition.Concealed] = 1;
                        return veil;
                    }
                };
                foreach (GridPos cell in Grid.AllCells().Where(p => !Grid.IsSolid(p) && BattleGrid.DistanceFeet(target, p) <= 10 && Grid.HasLineOfSight(target.CellNearest(p), p)))
                    smoke.Cells.Add(cell);
                _zones.Add(smoke);
                RefreshAreas();
                return " Bomba spowija okolicę dymem.";
            }
            if (additive == null || !additive.StartsWith("Debilitating") || !hit || target.IsOut)
                return "";
            Check.Result save = AbilitySave(player, target, SaveType.Fortitude, player.ClassDc);
            if (save.Degree >= (player.Knows("Perfect Debilitation") ? DegreeOfSuccess.CriticalSuccess : DegreeOfSuccess.Success))
                return " Debilitating Bomb: cel się opiera.";
            string kind = additive.Split(": ")[1];
            if (kind.StartsWith("szybkość"))
                AddModifier(target, player, "Debilitating Bomb", EffectEnd.SourceTurnStart, 1, "speed", kind.EndsWith("15") ? -15 : player.Knows("Greater Debilitating Bomb") ? -10 : -5, "status");
            else
                Afflict(target, player, "Debilitating Bomb", kind.Replace(" 2", "") switch
                {
                    "olśnienie" => Condition.Dazzled, "ogłuszenie" => Condition.Deafened, "off-guard" => Condition.OffGuard,
                    "niezdarność" => Condition.Clumsy, "osłabienie" => Condition.Enfeebled, _ => Condition.Stupefied
                }, kind.EndsWith(" 2") ? 2 : 1, EffectEnd.SourceTurnStart, 1);
            return $" Debilitating Bomb: {kind}.";
        }

        // Directional Bombs: rozbryzg stożkiem, gdy trafi więcej wrogów niż swoich w porównaniu ze zwykłym
        private List<Combatant> AimSplash(PlayerCombatant player, Combatant target, List<Combatant> usual)
        {
            if (!player.Knows("Directional Bombs"))
                return usual;
            int feet = player.Knows("Expanded Splash") ? 20 : 15;
            int Worth(List<Combatant> units) => units.Sum(u => u.Side == player.Side ? -2 : 1);
            List<Combatant> best = usual;
            for (int dx = -1; dx <= 1; dx++)
            {
                for (int dy = -1; dy <= 1; dy++)
                {
                    if (dx == 0 && dy == 0)
                        continue;
                    List<Combatant> hit = _order.Where(u => u != target && !u.IsOut && BattleGrid.DistanceFeet(u, target) <= feet && Grid.HasLineOfSight(target, u) && InCone(target, u, dx, dy)).ToList();
                    if (Worth(hit) > Worth(best))
                        best = hit;
                }
            }
            return best;
        }

        private static bool InCone(Combatant origin, Combatant unit, int dx, int dy)
        {
            return unit.Cells.Any(cell =>
            {
                GridPos from = origin.CellNearest(cell);
                double x = cell.X - from.X, y = cell.Y - from.Y;
                return (x * dx + y * dy) / Math.Sqrt((x * x + y * y) * (dx * dx + dy * dy)) >= 0.7071 - 1e-6;
            });
        }

        // Mutagenista po krytycznej porażce na Fortitude poświęca mutagen, żeby rzucić jeszcze raz
        private Check.Result Metabolize(Combatant unit, SaveType save, Check.Result roll)
        {
            if (save != SaveType.Fortitude || roll.Degree > DegreeOfSuccess.CriticalFailure || !unit.Knows("Field Discovery (Mutagenist)") || !HasMutagen(unit))
                return roll;
            RemoveWhere(unit, e => e.Item?.IsMutagen == true);
            Write($"{unit.Name} spala mutagen i rzuca na Fortitude jeszcze raz.");
            return Check.Roll(roll.Total - roll.Natural, roll.Dc);
        }

        // Fortified Elixirs: odtrutka oddaje swoje działanie za powtórkę rzutu
        private DegreeOfSuccess ResistPoison(Combatant source, Combatant target, int dc)
        {
            DegreeOfSuccess degree = AbilitySave(source, target, SaveType.Fortitude, dc, false, "poison").Degree;
            ActiveEffect antidote = target.Effects.FirstOrDefault(e => e.Item?.Name.EndsWith("Antidote") == true && e.Source?.Knows("Fortified Elixirs") == true);
            if (degree >= DegreeOfSuccess.Success || antidote == null)
                return degree;
            target.RemoveEffect(antidote);
            Write($"{target.Name}: odtrutka daje drugą szansę.");
            return AbilitySave(source, target, SaveType.Fortitude, dc, false, "poison").Degree;
        }

        // Soothing Vials: uleczony fiolką próbuje otrząsnąć się z jednego skutku na umysł
        private static string Soothe(Combatant alchemist, Combatant target)
        {
            Condition? worry = !alchemist.Knows("Soothing Vials") ? null
                : new[] { Condition.Controlled, Condition.Confused, Condition.Fleeing, Condition.Frightened, Condition.Stupefied }.Where(target.Has).Select(c => (Condition?)c).FirstOrDefault();
            if (worry == null || Check.Roll(target.SaveBonus(SaveType.Will, "mental") + 1, LevelDc(target.Level)).Degree < DegreeOfSuccess.Success)
                return "";
            target.ClearCondition(worry.Value);
            return $" Mija: {Conditions.DisplayName(worry.Value)}.";
        }

        // ---------- śledczy ----------

        private void MarkSuspect(Combatant unit, Combatant target) =>
            target.AddEffect(new ActiveEffect { Name = SuspectName, Source = unit, End = EffectEnd.SourceTurnStart, Turns = 10 });

        private static bool IsSuspect(Combatant unit, Combatant target) => target.Effects.Any(e => e.Name == SuspectName && e.Source == unit);

        private static bool FitsStratagem(Combatant attacker, Equipment.Weapon weapon, bool ranged)
        {
            return ranged && weapon.Kind == WeaponKind.Ranged || weapon.HasTrait<AgileTrait>() || weapon.HasTrait<FinesseTrait>()
                || attacker.Knows("Takedown Expert") && weapon.Group == WeaponGroup.Club && weapon.HandsToAttack == 1;
        }

        private static int StrategicDice(int level) => 1 + Steps(level, 5, 9, 13, 17);

        // Known Weaknesses: krytyczne rozpoznanie daje drużynie +1 do następnego ataku
        private string StudySubject(Combatant unit, Combatant target)
        {
            if (!unit.Knows("Known Weaknesses") || unit.Memory.Recalled.Contains(target))
                return "";
            string text = " " + RecallText(unit, target, 0, degree =>
            {
                if (degree < DegreeOfSuccess.CriticalSuccess)
                    return;
                foreach (Combatant ally in _order.Where(a => a.Side == unit.Side && !a.IsOut))
                    GuideStrikes(unit, ally, "Known Weaknesses", 1, true);
            });
            return text;
        }

        // Uproszczenie: premia dotyczy następnego ataku na kogokolwiek
        private static void GuideStrikes(Combatant source, Combatant ally, string name, int bonus, bool once)
        {
            ActiveEffect lesson = new() { Name = name, Source = source, End = EffectEnd.SourceTurnStart, Turns = 1, SingleUse = once };
            lesson.Modifiers.Add(new EffectModifier("mod", ["attack"], bonus, "circumstance"));
            ally.AddEffect(lesson);
        }

        private Combatant PartnerFor(Combatant unit, Combatant target)
        {
            return _order.Where(a => a != unit && a.Side == unit.Side && !a.IsOut && !a.Memory.UsedThisFight.Contains("Connect the Dots") && Grid.HasLineOfSight(unit, a))
                .OrderBy(a => target == null ? 0 : BattleGrid.DistanceFeet(a, target)).FirstOrDefault();
        }

        private ActionResult ConnectDots(ActionContext c)
        {
            Combatant ally = PartnerFor(c.Unit, c.Target);
            c.Target.Memory.UsedThisFight.Add("Connect the Dots");
            ally.Memory.UsedThisFight.Add("Connect the Dots");
            int bonus = c.Unit.Perception;
            Check.Result roll = Check.Roll(bonus, 10 + c.Target.SaveBonus(SaveType.Will));
            string text = $"{c.Unit.Name} kojarzy fakty o {c.Target.Name}: {RollText(roll, bonus)}.";
            if (roll.Degree >= DegreeOfSuccess.Success)
            {
                int guided = c.Unit.Level >= 9 ? 2 : 1;
                GuideStrikes(c.Unit, ally, "Connect the Dots", guided, roll.Degree == DegreeOfSuccess.Success);
                text += $" {ally.Name}: +{guided} do ataków.";
            }
            else if (roll.Degree == DegreeOfSuccess.CriticalFailure)
                Afflict(c.Unit, c.Unit, "Connect the Dots", Condition.Stupefied, 1, EffectEnd.SourceTurnEnd, 2);
            return Done(text);
        }

        // Skutki ataku z Devise a Stratagem i reakcja na pierwszy cios podejrzanego
        private string AfterStratagem(Combatant attacker, Combatant target, StrikeOption strike, StrikeResult result)
        {
            if (target.Knows("Suspect of Opportunity") && attacker.Side != target.Side && !target.IsOut && !IsSuspect(target, attacker) && CanReact(target) && target.Memory.UsedThisFight.Add(SuspectName))
            {
                target.Actions.UseReaction();
                MarkSuspect(target, attacker);
                return $" {target.Name} bierze {attacker.Name} na celownik.";
            }
            if (!result.Stratagem || attacker is not PlayerCombatant)
                return "";
            WeaponDamageType type = strike.Carried?.CurrentDamageType ?? strike.Weapon.DamageType;
            if (result.Degree == DegreeOfSuccess.Failure && attacker.Knows("Certain Stratagem"))
                return $" Certain Stratagem: {DealDamage(attacker, target, Math.Max(Dice.Roll(Dice.DiceSize.D6, StrategicDice(attacker.Level)) / 2, 1), strike.DamageTypeOr(type))} obrażeń.";
            if (!result.Hit)
                return "";
            string text = "";
            if (attacker.Knows("Strategic Assessment"))
            {
                SaveType weakest = Enum.GetValues<SaveType>().OrderBy(s => target.SaveBonus(s)).First();
                text += $" Strategic Assessment: najsłabszy rzut {weakest}.";
            }
            if (target.IsOut)
                return text;
            if (result.Critical && attacker.Knows("Scalpel's Point") && type != WeaponDamageType.Bludgeoning)
            {
                Bleed(target, "1d6");
                text += " Scalpel's Point: krwawienie.";
            }
            if (attacker.Knows(DidacticName))
            {
                foreach (Combatant pupil in _order.Where(a => a != attacker && a.Side == attacker.Side && !a.IsOut).Take(10))
                    target.AddEffect(new ActiveEffect { Name = $"{DidacticName} ({_order.IndexOf(pupil)})", Source = attacker, End = EffectEnd.SourceTurnStart, Turns = 1, OffGuardTo = pupil, EndsWhenStruck = true });
                return text + " Didactic Strike: drużyna widzi lukę w obronie celu.";
            }
            if (attacker.Knows("Shared Stratagem") && _order.Where(a => a != attacker && a.Side == attacker.Side && !a.IsOut).OrderBy(a => BattleGrid.DistanceFeet(a, target)).FirstOrDefault() is Combatant ally)
            {
                target.AddEffect(new ActiveEffect { Name = "Shared Stratagem", Source = attacker, End = EffectEnd.SourceTurnStart, Turns = 1, OffGuardTo = ally, EndsWhenStruck = true });
                text += $" {ally.Name} widzi lukę w obronie celu.";
            }
            return text;
        }

        // Athletic Strategist: manewr zamiast ciosu, z Inteligencją w miejscu Siły
        private static Check.Result PlannedManeuver(Combatant unit, Combatant target, string action, int bonus, int dc)
        {
            if (target == null || unit is not PlayerCombatant player || unit.Memory.StratagemTarget != target || !unit.Knows("Athletic Strategist") || action is not ("Trip" or "Grapple" or "Shove" or "Disarm" or "Reposition"))
                return null;
            bonus += Math.Max(player.Core.AbilityModifier(AbilityScore.Intelligence) - player.Core.AbilityModifier(AbilityScore.Strength), 0);
            unit.Memory.StratagemTarget = null;
            return Check.Evaluate(unit.Memory.StratagemRoll, unit.Memory.StratagemRoll + bonus, dc);
        }

        // ---------- champion ----------

        // Nimble Reprisal: krok w stronę wroga, który jest tuż za zasięgiem
        private void StepIntoReach(Combatant champion, Combatant foe)
        {
            if (!champion.Knows("Nimble Reprisal") || champion.CannotMove || champion.IsProne || ReadyMeleeStrike(champion, foe)?.Carried != null)
                return;
            int reach = champion.Strikes.Where(s => s.Carried != null && s.Weapon.Kind == WeaponKind.Melee).Select(s => AttackRules.MeleeReachFeet(s.Weapon)).DefaultIfEmpty(0).Max();
            GridPos? step = reach == 0 ? null : Grid.AllCells().Where(p => FeetFrom(champion, p, champion) <= 5 && p != champion.Position && BattleGrid.DistanceFeet(champion.Position, p) <= 5
                && CanStand(champion, p) && FeetFrom(champion, p, foe) <= reach).Select(p => (GridPos?)p).FirstOrDefault();
            if (step is GridPos to)
                MoveAlong(champion, [champion.Position, to], true);
        }

        private bool IsUrged(Combatant mover) => _order.Any(c => c != mover && c.Side == mover.Side && !c.IsOut && c.Knows("Blessed Swiftness") && BattleGrid.DistanceFeet(c, mover) <= ChampionAura(c));

        // ---------- kapłan ----------

        // Strona, po której postać stanęła przy wyborze bóstwa
        private static string SanctityOf(PlayerCombatant unit) => unit == null ? null : unit.Build.HasRoll("sanctification:holy") ? "holy" : unit.Build.HasRoll("sanctification:unholy") ? "unholy" : null;

        private static bool Opposes(string sanctity, Combatant target) => sanctity != null && target.HasTrait(sanctity == "holy" ? "unholy" : "holy");

        // Divine Castigation: Heal i Harm ranią istoty przeciwnej strony obrażeniami ducha
        private static bool Castigates(Combatant caster, Spell spell, Combatant target)
        {
            return FontSpells.Contains(spell) && caster.Knows("Divine Castigation") && target.Side != caster.Side && HealsTarget(spell, target) && Opposes(SanctityOf(caster as PlayerCombatant), target);
        }

        private static void ChargeCastigation(Cast cast)
        {
            if (!cast.Caster.Knows("Castigating Weapon"))
                return;
            RemoveWhere(cast.Caster, e => e.Name == "Castigating Weapon");
            ActiveEffect zeal = Timed("Castigating Weapon", cast.Caster, EffectEnd.SourceTurnEnd);
            zeal.Modifiers.Add(new EffectModifier("tag", [SanctityOf(cast.Caster as PlayerCombatant)], 1));
            zeal.Modifiers.Add(new EffectModifier(ZealKind, [], cast.Rank));
            cast.Caster.AddEffect(zeal);
        }

        private static IEnumerable<DamagePart> ZealDamage(Combatant attacker, Combatant target)
        {
            if (attacker.ModifierValue(ZealKind) is int zeal && zeal > 0)
                yield return new DamagePart(zeal, "spirit");
            if (attacker.HasModifier(SanctifyKind) && Opposes(SanctityOf(attacker as PlayerCombatant), target))
                yield return new DamagePart(Dice.Roll(Dice.DiceSize.D6, 2), "spirit");
        }

        // Premie okolicznościowe do rzutu obronnego zależne od tego, kto go wymusza
        private int SaveInsight(Combatant source, Combatant target)
        {
            int insight = TrapSense(source, target);
            if (source == null || !_hazards.Any(h => h.Body == source))
                return insight;
            (Combatant Seer, Combatant Hazard, int Round, int Turn) now = (_premonition.Seer, source, Round, _turnIndex);
            bool shared = _premonition == now && (_premonition.Seer == target || _premonition.Seer.Knows("Shared Avoidance") && BattleGrid.DistanceFeet(_premonition.Seer, target) <= 20);
            if (!shared && CanReact(target) && target.Knows("Premonition of Avoidance"))
            {
                target.Actions.UseReaction();
                _premonition = (target, source, Round, _turnIndex);
                Write($"{target.Name} przeczuwa zagrożenie.");
                shared = true;
            }
            return shared ? Math.Max(insight, 2) : insight;
        }

        // Divine Rebuttal: kapłan obok rzucającego wrogą magię uderza bronią bóstwa i osłania sojuszników
        private int Rebuke(Cast cast, Combatant unit)
        {
            if (cast.Caster == null || cast.Caster.Side == unit.Side)
                return 0;
            if (cast.Rebuttal is int known)
                return known;
            PlayerCombatant cleric = _order.OfType<PlayerCombatant>().FirstOrDefault(p => p != unit && p.Side == unit.Side && p.Knows("Divine Rebuttal") && CanReact(p)
                && BattleGrid.DistanceFeet(p, cast.Caster) <= 5 && ReadyMeleeStrike(p, cast.Caster) is StrikeOption s && IsFavored(p, s.Weapon));
            StrikeResult result = cleric == null ? null : ReactionStrike(cleric, cast.Caster, "Divine Rebuttal");
            cast.Rebuttal = result?.Critical == true ? 3 : result?.Hit == true ? 2 : 0;
            return cast.Rebuttal.Value;
        }

        // Zealous Rush: ruch po zaklęciu na siebie. Uproszczenie: 10 stóp to dwa darmowe kroki.
        private string Rush(PlayerCombatant caster, Spell spell, SpellTrace trace)
        {
            if (!caster.Knows("Zealous Rush") || spell.Actions < 1 || spell.IsHostile || spell.AreaAt(trace.Rank, spell.Actions) != null || trace.Target != null && trace.Target != caster || !CanReact(caster))
                return "";
            caster.Actions.UseReaction();
            if (spell.Actions >= 2)
                caster.Actions.GrantFreeMoves(1);
            else
            {
                caster.Actions.GrantFreeStep();
                caster.Actions.GrantFreeStep();
            }
            return " Zealous Rush: darmowy ruch.";
        }
    }
}
