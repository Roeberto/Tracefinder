using System;
using System.Collections.Generic;
using System.Linq;
using Tracefinder.Character;
using Tracefinder.Gameplay;
using Tracefinder.Items;

namespace Tracefinder.Combat
{
    // Trucizna działająca na jednostkę. Etap zmienia się po rzucie na końcu jej tury.
    public sealed class Affliction
    {
        public Consumable Item { get; init; }
        public Combatant Source { get; init; }
        public int Dc { get; init; }
        public int Stage { get; set; }
        public int RoundsLeft { get; set; }
        public ActiveEffect Effect { get; set; }
        public string Name => Item.Name;
    }

    // Przedmioty w walce: mikstury, eliksiry, mutageny, bomby, trucizny, zwoje, różdżki i runy.
    // Uproszczenie: wyjęcie mikstury, zwoju albo różdżki nie kosztuje osobnej akcji. Bomba kosztuje dwie (wyjęcie i Strike).
    public partial class Encounter
    {
        private const int VialRangeFeet = 20;
        private const int SplashFeet = 5;
        private const string InvisibilityKey = "rune:invisibility";

        // ---------- mikstury, eliksiry, oleje ----------

        public ActionResult DrinkPotion(Consumable potion) => UseItem(potion, Current);

        // Null oznacza, że przedmiot można teraz podać temu celowi; akcje sprawdza dopiero UseItem
        public string ItemRefusal(Consumable item, Combatant target)
        {
            if (Current is not PlayerCombatant player || player.Core.CountOf(item) <= 0)
                return "Nie ma takiego przedmiotu.";
            if (!item.IsTaken)
                return "Tego się nie pije.";
            if (player.Form != null)
                return "W formie bojowej to niemożliwe.";
            if (target == null)
                return "Na tym polu nie ma celu.";
            if (target.Side != player.Side)
                return "Przedmiot można podać tylko sobie i sojusznikom.";
            if (target.Health.IsDead || target.IsOut && item.HealingFormula == null)
                return "Temu celowi to już nie pomoże.";
            return BattleGrid.DistanceFeet(player, target) > 5 ? "Sojusznik musi stać obok." : null;
        }

        public ActionResult UseItem(Consumable item, Combatant target = null)
        {
            target ??= Current;
            ActionResult refused = CheckHands(1);
            if (refused != null)
                return refused;
            if (ItemRefusal(item, target) is string refusal)
                return new ActionResult(false, refusal);

            PlayerCombatant player = (PlayerCombatant)Current;
            bool drinks = target == player && item.Kind != "oil";
            player.Actions.UseMainAction(1);
            ReactiveStrikeOutcome reaction = TriggerReactiveStrikes(player, manipulate: true);
            if (reaction == ReactiveStrikeOutcome.UnitFell)
                return Done(drinks ? $"{player.Name} pada, zanim wypije miksturę." : $"{player.Name} pada, zanim użyje {item.Name}.");
            bool infused = player.Core.SpendItem(item);
            if (reaction == ReactiveStrikeOutcome.ActionInterrupted)
                return Done($"{player.Name} przerywa {(drinks ? "picie" : "podawanie")} {item.Name}; przedmiot przepada.");

            // Dwa mutageny naraz się wykluczają, zostaje nowszy
            if (item.IsMutagen)
                RemoveWhere(target, e => e.Item?.IsMutagen == true);
            Cast cast = new()
            {
                Caster = player, Item = item, Spell = item.Effect, Rank = item.SpellRank, Actions = 1, Point = target.Position, Dc = item.Dc,
                Choice = item.Effect.Choices.FirstOrDefault()?.Value
            };
            string text = Affect(cast, target, 0) + FieldBenefit(player, target, item, infused) + ElixirExtras(player, target, item, infused);
            player.Memory.LastAction = "Item";
            ActionResult result = Done($"{player.Name} {(drinks ? "pije" : target == player ? "używa" : "podaje")} {item.Name}: {text}.");
            ReportFallen();
            return result;
        }

        // Mutagenista i chirurg (odkrycie z poziomu 5) dokładają tymczasowe HP
        private static string FieldBenefit(PlayerCombatant player, Combatant target, Consumable item, bool infused)
        {
            int intelligence = Math.Max(player.Core.AbilityModifier(AbilityScore.Intelligence), 0);
            int gained = 0;
            if (item.IsMutagen && target == player && player.Knows("Mutagenist") && player.Memory.UsedThisFight.Add("mutagen-hp"))
                gained = intelligence + player.Level / 2;
            else if (infused && item.Traits.Contains("elixir") && item.Traits.Contains("healing") && player.Knows("Field Discovery (Chirurgeon)"))
                gained = intelligence;
            if (gained <= 0)
                return "";
            target.GainTemporaryHp(gained);
            return $", {gained} tymczasowych HP";
        }

        // ---------- bomby ----------

        private static StrikeOption BombStrike(PlayerCombatant player, Consumable bomb, string type)
        {
            int range = Math.Max(bomb.RangeFeet, player.Knows("Uncanny Bombs") ? 60 : player.Knows("Far Lobber") ? 30 : 0);
            CarriedWeapon weapon = bomb.AsWeapon(range);
            return new StrikeOption(bomb.Name, weapon.Template, weapon, null, type ?? bomb.Bomb.Type, FixedDice: true);
        }

        public static int BombCost(Combatant unit) => unit.Knows("Quick Bomber") && unit.Memory.Additive != MegaBomb ? 1 : 2;

        // Fiolkę bomber może zmienić na zimno, elektryczność albo ogień
        public static IReadOnlyList<string> VialTypes(Combatant unit) => unit.Knows("Bomber") ? ["acid", "cold", "electricity", "fire"] : ["acid"];

        public string BombRefusal(Consumable bomb, Combatant target)
        {
            if (Current is not PlayerCombatant player || !bomb.IsBomb)
                return "To nie jest bomba.";
            bool vial = bomb.Name == ItemCatalog.VersatileVials[0].Name;
            if (vial ? !Alchemy.Knows(player.Core) : player.Core.CountOf(bomb) <= 0)
                return "Nie ma takiej bomby.";
            if (player.Form != null)
                return "W formie bojowej to niemożliwe.";
            if (target != null && bomb.Bomb.OnlyUndead > 0 && !target.IsUndead)
                return $"{bomb.Name} działa tylko na nieumarłych.";
            if (target != null && bomb.Bomb.OnlyTrait != null && !target.HasTrait(bomb.Bomb.OnlyTrait))
                return $"{bomb.Name} rani tylko istoty z cechą {bomb.Bomb.OnlyTrait}.";
            if (target != null && player.Memory.Additive == MegaBomb && BattleGrid.DistanceFeet(player, target) > MegaBombFeet)
                return "Mega Bomb sięga najwyżej 60 stóp.";
            return StrikeRefusal(player, target, BombStrike(player, bomb, null));
        }

        public ActionResult ThrowVial(Combatant target, string type = "acid", bool useHeroPoint = false)
        {
            if (!VialTypes(Current).Contains(type))
                return new ActionResult(false, "Tej fiolki nie da się tak zmienić.");
            return ThrowBomb(ItemCatalog.VialFor(Current.Level), target, type, useHeroPoint);
        }

        public ActionResult ThrowBomb(Consumable bomb, Combatant target, string type = null, bool useHeroPoint = false)
        {
            ActionResult refused = CheckHands(BombCost(Current));
            if (refused != null)
                return refused;
            if (BombRefusal(bomb, target) is string refusal)
                return new ActionResult(false, refusal);

            PlayerCombatant player = (PlayerCombatant)Current;
            player.Actions.UseMainAction(BombCost(player));
            ReactiveStrikeOutcome reaction = TriggerReactiveStrikes(player, manipulate: true);
            if (reaction == ReactiveStrikeOutcome.UnitFell)
                return Done($"{player.Name} pada, zanim rzuci {bomb.Name}.");
            bool vial = player.Core.CountOf(bomb) <= 0;
            bool infused = vial || player.Core.SpendItem(bomb);
            string additive = infused ? player.Memory.Additive : null;
            if (infused)
                player.Memory.Additive = null;
            if (reaction == ReactiveStrikeOutcome.ActionInterrupted)
                return Done($"{player.Name} upuszcza {bomb.Name}; bomba przepada.");

            BombData data = bomb.Bomb;
            StrikeOption strike = BombStrike(player, bomb, type);
            string damageType = strike.EnergyType;
            int splash = SplashOf(player, bomb);
            if (additive == MegaBomb)
            {
                string blast = Detonate(player, target, bomb, strike, splash);
                AfterAttack();
                return Done($"{player.Name} rzuca {bomb.Name} jako Mega Bomb: {blast}.");
            }
            bool lit = data.IgnitionDc == 0 || Dice.Roll(Dice.DiceSize.D20, 1) >= data.IgnitionDc;
            StrikeResult result = MakeStrike(player, target, strike, new StrikeSpec
            {
                DamageModifier = bomb.FlatDamage,
                NoDamage = data.Formula == null || !lit,
                Splash = new DamagePart(splash, damageType),
                SeesConcealed = player.Knows("Uncanny Bombs") && ConcealmentDc(player, target) == ConcealedDc,
                BypassResistance = additive == ExploitiveBomb ? player.Level : 0,
                UseHeroPoint = useHeroPoint
            });
            string extra = lit || !result.Hit ? "" : " Oliwa się nie zapala.";
            // Rozbryzg nie działa tylko przy krytycznym pudle; bez rzutu nie było ataku
            if (result.Roll != null && result.Degree > DegreeOfSuccess.CriticalFailure && splash > 0)
                extra += Splash(player, target, bomb, splash, damageType, result.Hit);
            if (result.Hit && !target.IsOut)
                extra += BombEffects(player, target, bomb, result.Critical, infused);
            if (result.Roll != null)
                extra += AdditiveEffect(player, target, additive, result.Hit);
            player.Memory.LastAction = "Strike";
            return FinishStrike(player, result, extra);
        }

        private static int SplashOf(PlayerCombatant player, Consumable bomb)
        {
            int splash = bomb.Bomb.Splash;
            if (splash <= 0)
                return 0;
            int intelligence = player.Core.AbilityModifier(AbilityScore.Intelligence);
            if (player.Knows("Field Discovery (Bomber)"))
                splash = Math.Max(splash, Math.Max(intelligence, 1));
            return splash + (player.Knows("Expanded Splash") ? Math.Max(intelligence, 0) : 0);
        }

        private string Splash(PlayerCombatant player, Combatant target, Consumable bomb, int splash, string type, bool hit)
        {
            int feet = player.Knows("Expanded Splash") ? 2 * SplashFeet : SplashFeet;
            List<Combatant> near = _order.Where(c => c != target && !c.IsOut && BattleGrid.DistanceFeet(c, target) <= feet
                && Grid.HasLineOfSight(target, c)).ToList();
            near = AimSplash(player, target, near);
            // Bomber ogranicza rozbryzg do celu, gdy ucierpiałby ktoś swój
            if (player.Knows("Bomber") && near.Any(c => c.Side == player.Side))
                near.Clear();
            // Trafiony cel dostał rozbryzg razem z obrażeniami bomby
            if (!hit)
                near.Insert(0, target);
            List<string> texts = new();
            foreach (Combatant unit in near)
            {
                if (bomb.Bomb.OnlyUndead > 0 && !unit.IsUndead)
                    continue;
                int dealt = DealDamage(player, unit, splash, type);
                if (dealt > 0)
                    texts.Add($"{unit.Name} -{dealt}");
            }
            return texts.Count > 0 ? $" Rozbryzg: {string.Join(", ", texts)}." : "";
        }

        private string BombEffects(PlayerCombatant player, Combatant target, Consumable bomb, bool critical, bool infused)
        {
            BombData data = bomb.Bomb;
            List<string> texts = new();
            string persistent = data.Persistent?[0];
            string persistentType = data.Persistent?[1] ?? data.Type;
            if (player.Knows("Sticky Bomb") && data.Splash > 0)
                persistent = persistent == null ? data.Splash.ToString() : $"{persistent}+{data.Splash}";
            if (persistent != null && Ignite(target, persistent, persistentType))
                texts.Add($"obrażenia ciągłe ({DamageTypes.DisplayName(persistentType)})");
            foreach (object[] condition in critical && data.CriticalConditions != null ? data.CriticalConditions : data.HitConditions)
                texts.Add(ApplyItemCondition(player, target, bomb.Name, condition[0].ToString(), int.Parse(condition[1].ToString())));
            if (data.SpeedPenalty != null)
            {
                ActiveEffect slowed = new() { Name = bomb.Name, Source = player, End = EffectEnd.SourceTurnStart, Turns = data.SpeedPenalty[1], Escapable = data.EscapeDc > 0, Dc = data.EscapeDc };
                slowed.Modifiers.Add(new EffectModifier("mod", ["speed"], -data.SpeedPenalty[0], "item"));
                target.AddEffect(slowed);
                texts.Add($"-{data.SpeedPenalty[0]} stóp szybkości");
            }
            if (data.DeafeningDc > 0)
            {
                // Powerful Alchemy: zrobione samemu przedmioty używają Class DC
                int dc = infused && player.Knows("Powerful Alchemy") ? Math.Max(data.DeafeningDc, player.ClassDc) : data.DeafeningDc;
                if (AbilitySave(player, target, SaveType.Fortitude, dc).Degree <= DegreeOfSuccess.Failure)
                    texts.Add(ApplyItemCondition(player, target, bomb.Name, "deafened", 1, 10));
            }
            return texts.Count > 0 ? $" Skutki: {string.Join(", ", texts)}." : "";
        }

        // Stan z przedmiotu: strach i mdłości mijają same, reszta trwa do początku następnej tury używającego
        private string ApplyItemCondition(Combatant source, Combatant target, string name, string conditionName, int value, int rounds = 1)
        {
            if (Conditions.Parse(conditionName) is not Condition condition)
                return conditionName;
            if (Conditions.Lingers(condition))
                Inflict(target, condition, value);
            else
                Afflict(target, source, $"{name}: {Conditions.DisplayName(condition)}", condition, value, EffectEnd.SourceTurnStart, rounds);
            return Conditions.DisplayName(condition) + (Conditions.HasValue(condition) ? $" {value}" : "");
        }

        // Obrażenia ciągłe tego samego typu się nie sumują, zostają większe
        private static bool Ignite(Combatant target, string formula, string type)
        {
            if (target.IsOut || target.IsImmune(type))
                return false;
            if (!target.Persistent.TryGetValue(type, out PersistentDamage old) || DiceFormula.Average(old.Formula) < DiceFormula.Average(formula))
                target.Persistent[type] = new PersistentDamage(type, formula);
            return true;
        }

        private static void AddSplash(List<DamagePart> parts, DamagePart splash)
        {
            if (splash.Amount <= 0)
                return;
            // Rozbryzg łączy się z obrażeniami tego samego typu, więc odporność i słabość liczą się raz
            int same = parts.FindIndex(p => p.Type == splash.Type);
            if (same >= 0)
                parts[same] = parts[same] with { Amount = parts[same].Amount + splash.Amount };
            else
                parts.Add(splash);
        }

        // ---------- alchemik ----------

        public ActionResult QuickAlchemy(Consumable item)
        {
            ActionResult refused = CheckHands(1);
            if (refused != null)
                return refused;
            if (Current is not PlayerCombatant player || !Alchemy.Knows(player.Core))
                return new ActionResult(false, "Ta postać nie zna Quick Alchemy.");
            if (!Alchemy.Formulas(player.Core).Contains(item))
                return new ActionResult(false, "Tej receptury postać nie zna.");
            if (Alchemy.VialsLeft(player.Core) <= 0)
                return new ActionResult(false, "Brak fiolek; wrócą po odpoczynku.");

            player.Actions.UseMainAction(1);
            ReactiveStrikeOutcome reaction = TriggerReactiveStrikes(player, manipulate: true);
            if (reaction == ReactiveStrikeOutcome.UnitFell)
                return Done($"{player.Name} pada, zanim zmiesza składniki.");
            player.Core.UseToday(CharacterCore.VialKey);
            if (reaction == ReactiveStrikeOutcome.ActionInterrupted)
                return Done($"{player.Name} przerywa mieszanie; fiolka przepada.");
            int made = 1;
            // Double Brew: dwa przedmioty za dwie fiolki. Uproszczenie: oba takie same.
            if (player.Knows("Double Brew") && Alchemy.VialsLeft(player.Core) > 0)
            {
                player.Core.UseToday(CharacterCore.VialKey);
                made = 2;
            }
            player.Core.Infused[item.Name] = player.Core.Infused.GetValueOrDefault(item.Name) + made;
            return Done($"{player.Name} tworzy {item.Name}{(made > 1 ? " (2 sztuki)" : "")}.");
        }

        // Fiolka chirurga leczy tyle, ile kwasowa zadaje. Jedna osoba korzysta z niej raz na walkę (cecha coagulant to 10 minut).
        private static CombatAction HealingVial() => new()
        {
            Name = "Healing Vial", Requires = "Chirurgeon", Group = ActionGroup.Item, Target = ActionTarget.Patient, RangeFeet = VialRangeFeet, Manipulate = true,
            Summary = "Rzucasz sojusznikowi leczniczą fiolkę: odzyskuje tyle HP, ile fiolka zadaje obrażeń. Raz na walkę dla każdej osoby.",
            Refusal = c => c.Target == null ? null
                : c.Target.Health.IsDead || c.Target.IsUndead ? "Temu celowi to nie pomoże."
                : c.Target.Memory.UsedThisFight.Contains("coagulant") && !HalfDead(c) ? "Ta osoba już dziś z niej korzystała." : null,
            Run = c =>
            {
                c.Target.Memory.UsedThisFight.Add("coagulant");
                int healed = c.Encounter.HealUnit(c.Target, DiceFormula.Roll(ItemCatalog.VialFor(c.Unit.Level).Bomb.Formula), false);
                return c.Encounter.Done($"{c.Unit.Name} rzuca leczniczą fiolkę: {c.Target.Name} odzyskuje {healed} HP.{Soothe(c.Unit, c.Target)}");
            }
        };

        private static bool HalfDead(ActionContext c) => c.Unit.Knows("Advanced Vials (Chirurgeon)") && c.Target.Health.CurrentHp * 2 <= c.Target.Health.MaxHp;

        // ---------- trucizny ----------

        public static int PoisonCost(Combatant unit) => unit.Knows("Toxicologist") || unit.Knows("Poison Weapon") ? 1 : 2;

        public string PoisonRefusal(Consumable poison, CarriedWeapon weapon)
        {
            if (Current is not PlayerCombatant player || !poison.IsPoison || player.Core.CountOf(poison) <= 0)
                return "Nie ma takiej trucizny.";
            if (weapon == null || weapon != player.Core.EquippedWeapon && weapon != player.Core.OffHandWeapon)
                return "Trucizną pokrywa się broń trzymaną w ręku.";
            return weapon.Template.PossibleDamageTypes().Any(t => t != WeaponDamageType.Bludgeoning) ? null : "Trucizna wymaga broni kłutej albo ciętej.";
        }

        public ActionResult ApplyPoison(Consumable poison, CarriedWeapon weapon)
        {
            ActionResult refused = CheckHands(PoisonCost(Current));
            if (refused != null)
                return refused;
            if (PoisonRefusal(poison, weapon) is string refusal)
                return new ActionResult(false, refusal);

            PlayerCombatant player = (PlayerCombatant)Current;
            player.Actions.UseMainAction(PoisonCost(player));
            ReactiveStrikeOutcome reaction = TriggerReactiveStrikes(player, manipulate: true);
            if (reaction == ReactiveStrikeOutcome.UnitFell)
                return Done($"{player.Name} pada, zanim zatruje broń.");
            bool infused = player.Core.SpendItem(poison);
            if (reaction == ReactiveStrikeOutcome.ActionInterrupted)
                return Done($"{player.Name} rozlewa truciznę; przedmiot przepada.");
            // Double Poison. Uproszczenie: obie trucizny działają osobno, przy niższym z dwóch DC.
            if (player.Knows("Double Poison") && weapon.Poison is Consumable first && weapon.SecondPoison == null && Math.Max(first.ItemLevel, poison.ItemLevel) <= player.Level - 2)
            {
                weapon.SecondPoison = poison;
                weapon.PoisonDc = Math.Min(weapon.PoisonDc, infused && player.Knows("Powerful Alchemy") ? Math.Max(poison.Dc, player.ClassDc) : poison.Dc);
                return Done($"{player.Name} dokłada na {weapon.Name}: {poison.Name} (DC {weapon.PoisonDc}).");
            }
            weapon.SecondPoison = null;
            weapon.Poison = poison;
            weapon.PoisonDc = infused && player.Knows("Powerful Alchemy") ? Math.Max(poison.Dc, player.ClassDc) : poison.Dc;
            return Done($"{player.Name} pokrywa {weapon.Name}: {poison.Name} (DC {weapon.PoisonDc}).");
        }

        // Trucizna działa przy trafieniu z obrażeniami, a krytyczne pudło ją marnuje
        private string WeaponPoisonAfter(Combatant attacker, Combatant target, StrikeOption strike, StrikeResult result)
        {
            CarriedWeapon weapon = strike.Carried;
            bool blowgun = weapon?.Template.Name.Contains("Blowgun") == true && attacker.Knows("Blowgun Poisoner");
            if (weapon?.Poison == null || !result.HitForDamage && !(blowgun && result.Hit) && result.Degree != DegreeOfSuccess.CriticalFailure)
                return "";
            Consumable poison = weapon.Poison;
            // Sticky Poison: płaski test pozwala truciźnie zostać. Uproszczenie: po trafieniu zostaje bez limitu czasu.
            bool stays = attacker.Knows("Sticky Poison") && Dice.Roll(Dice.DiceSize.D20, 1) >= (result.Hit ? 17 : 5);
            Consumable second = weapon.SecondPoison;
            if (!stays)
                weapon.Poison = weapon.SecondPoison = null;
            string left = stays ? $" {poison.Name} zostaje na broni." : "";
            if (!result.Hit)
                return stays ? left : $" {poison.Name} spływa z ostrza.";
            int caught = result.OffGuard && attacker.Knows("Pinpoint Poisoner") ? 2 : 0;
            string text = target.IsOut ? "" : ExposeTo(attacker, target, poison, weapon.PoisonDc, caught, blowgun && result.Critical);
            if (second != null && !target.IsOut)
                text += ExposeTo(attacker, target, second, weapon.PoisonDc, caught, blowgun && result.Critical);
            return text + left;
        }

        private string ExposeTo(Combatant source, Combatant target, Consumable poison, int dc, int caught = 0, bool worse = false)
        {
            // Toksykolog zatruwa też odpornych, ale kwasem; tu wystarcza, że trucizna w ogóle działa
            bool toxic = poison.Traits.Contains("poison") || !poison.Traits.Contains("disease") && !poison.Traits.Contains("curse");
            if (toxic ? target.IsImmune("poison") : poison.Traits.Any(t => target.IsImmune(t) || target.HasImmunity(t)))
                return $" {target.Name} nie reaguje na {(toxic ? "truciznę" : poison.Name)}.";
            // Kara do pierwszego rzutu to po prostu wyższe DC
            DegreeOfSuccess degree = PoisonSave(source, target, poison, dc + caught);
            if (worse)
                degree = Check.Shift(degree, -1);
            if (degree == DegreeOfSuccess.Success && source?.Knows("Pernicious Poison") == true)
                return $" {poison.Name}: {DegreeName(degree)}, ale rozbryzg trucizny zadaje {DealDamage(source, target, poison.ItemLevel, "poison")}.";
            if (degree >= DegreeOfSuccess.Success)
                return $" {poison.Name}: {DegreeName(degree)}, bez skutku.";
            int stages = degree == DegreeOfSuccess.CriticalFailure ? 2 : 1;
            Affliction affliction = target.Afflictions.FirstOrDefault(a => a.Item == poison);
            if (affliction == null)
            {
                affliction = new Affliction { Item = poison, Source = source, Dc = dc, RoundsLeft = poison.MaxRounds + (source?.Knows("Tenacious Toxins") == true ? 1 : 0) };
                target.Afflictions.Add(affliction);
            }
            return " " + EnterStage(target, affliction, affliction.Stage + stages);
        }

        private DegreeOfSuccess PoisonSave(Combatant source, Combatant target, Consumable poison, int dc)
        {
            DegreeOfSuccess degree = ResistPoison(source, target, dc);
            return poison.Traits.Contains("incapacitation") && target.Level > Math.Max(poison.ItemLevel, source is MonsterCombatant ? source.Level : 0) ? Check.Shift(degree, 1) : degree;
        }

        private string EnterStage(Combatant target, Affliction affliction, int stage)
        {
            ClearStage(target, affliction);
            affliction.Stage = Math.Min(stage, affliction.Item.Stages.Count);
            PoisonStage current = affliction.Item.Stages[affliction.Stage - 1];
            ActiveEffect effect = new() { Name = $"{affliction.Name} ({affliction.Stage})", Source = affliction.Source, KeepsAsleep = true };
            List<string> texts = new();
            foreach (object[] data in current.Conditions)
            {
                if (Conditions.Parse(data[0].ToString()) is not Condition condition)
                    continue;
                int value = int.Parse(data[1].ToString());
                if (Conditions.Lingers(condition))
                    Inflict(target, condition, value);
                else
                    effect.Conditions[condition] = value;
                texts.Add(Conditions.DisplayName(condition) + (Conditions.HasValue(condition) ? $" {value}" : ""));
            }
            if (current.SpeedPenalty > 0)
            {
                effect.Modifiers.Add(new EffectModifier("mod", ["speed"], -current.SpeedPenalty, "status"));
                texts.Add($"-{current.SpeedPenalty} stóp szybkości");
            }
            if (!effect.IsEmpty)
            {
                target.AddEffect(effect);
                affliction.Effect = effect;
            }
            int dealt = DealDamage(null, target, current.Damage.Select(d => new DamagePart(DiceFormula.Roll(d[0]), d[1])).ToList());
            if (dealt > 0)
                texts.Insert(0, $"obrażenia: {dealt}");
            if (target.IsHelpless)
                target.Held?.BreakHold();
            return $"{affliction.Name}, etap {affliction.Stage}: {(texts.Count > 0 ? string.Join(", ", texts) : "bez skutku")}.";
        }

        private static void ClearStage(Combatant target, Affliction affliction)
        {
            if (affliction.Effect != null)
                target.RemoveEffect(affliction.Effect);
            affliction.Effect = null;
        }

        private void TickAfflictions(Combatant unit)
        {
            foreach (Affliction affliction in unit.Afflictions.ToList())
            {
                // Etap liczony w minutach i godzinach trwa do końca walki
                if (unit.IsOut || affliction.Item.Stages[affliction.Stage - 1].Long > 0)
                    continue;
                int stage = affliction.Stage;
                bool expired = --affliction.RoundsLeft <= 0;
                if (!expired)
                {
                    stage += PoisonSave(affliction.Source, unit, affliction.Item, affliction.Dc) switch
                    {
                        DegreeOfSuccess.CriticalSuccess => -2,
                        DegreeOfSuccess.Success => -1,
                        DegreeOfSuccess.Failure => 1,
                        _ => 2
                    };
                }
                if (expired || stage <= 0)
                {
                    ClearStage(unit, affliction);
                    unit.Afflictions.Remove(affliction);
                    Write($"{unit.Name}: {affliction.Name} przestaje działać.");
                    continue;
                }
                Write($"{unit.Name}: {EnterStage(unit, affliction, stage)}");
            }
        }

        // Uproszczenie: lek na truciznę działa zawsze, bez testu przeciwdziałania
        private static bool CurePoison(Combatant unit)
        {
            bool cured = unit.Afflictions.Count > 0 | unit.Persistent.Remove("poison");
            foreach (Affliction affliction in unit.Afflictions)
                ClearStage(unit, affliction);
            unit.Afflictions.Clear();
            return cured;
        }

        // ---------- zwoje i różdżki ----------

        public string SpellItemRefusal(SpellItem item, bool wand)
        {
            if (Current is not PlayerCombatant player)
                return "Ta jednostka nie używa zwojów.";
            if (wand ? !player.Core.Wands.Contains(item.Key) : player.Core.Scrolls.GetValueOrDefault(item.Key) <= 0)
                return "Nie ma takiego przedmiotu.";
            if (wand && player.Core.UsedToday(item.Key) > 0)
                return "Różdżka działa raz dziennie.";
            return SpellItem.CanUse(player.Core, player.ClassStats, item.Spell) ? null : "Tego zaklęcia nie ma na liście tej postaci.";
        }

        public ActionResult CastFromItem(SpellItem item, bool wand, GridPos point, int? actions = null, string choice = null)
        {
            if (SpellItemRefusal(item, wand) is string refusal)
                return new ActionResult(false, refusal);
            Combatant target = UnitAt(point) ?? (item.Spell.Heals ? PatientAt(point) : null);
            if (!item.Widened)
                return CastSpellAt(item.Spell, point, target, item.Rank, actions, choice, item, wand ? ItemSource.Wand : ItemSource.Scroll);
            // Wand of Widening: dodatkowa akcja, a obszar liczy się jak po Widen Spell
            if (Current.Actions.MainActions < item.Spell.Actions + 1)
                return new ActionResult(false, "Za mało akcji.");
            string before = Current.Memory.LastAction;
            Combatant caster = Current;
            caster.Memory.LastAction = "Widen Spell";
            ActionResult result = CastSpellAt(item.Spell, point, target, item.Rank, actions, choice, item, ItemSource.Wand);
            if (result.Success)
                caster.Actions.UseMainAction(1);
            else
                caster.Memory.LastAction = before;
            return result;
        }

        // Podgląd różdżki Widening: obszar i zasięg liczone tak, jakby zaklęcie było już poszerzone
        public T AsWidened<T>(bool widened, Func<T> look)
        {
            if (!widened || Current == null)
                return look();
            string before = Current.Memory.LastAction;
            Current.Memory.LastAction = "Widen Spell";
            T seen = look();
            Current.Memory.LastAction = before;
            return seen;
        }

        private enum ItemSource { Scroll, Wand, Staff }

        public string StaffRefusal(SpellItem spell) => Current is PlayerCombatant player ? Staff.Refusal(player.Core, player.ClassStats, spell) : "Ta jednostka nie używa lasek.";

        public ActionResult CastFromStaff(SpellItem spell, GridPos point, int? actions = null, string choice = null)
        {
            if (StaffRefusal(spell) is string refusal)
                return new ActionResult(false, refusal);
            Combatant target = UnitAt(point) ?? (spell.Spell.Heals ? PatientAt(point) : null);
            return CastSpellAt(spell.Spell, point, target, spell.Rank, actions, choice, spell, ItemSource.Staff);
        }

        // ---------- druga ręka ----------

        // Dobycie broni do drugiej ręki; null chowa ją za darmo
        public ActionResult EquipOffHand(CarriedWeapon weapon)
        {
            if (Current is not PlayerCombatant player)
                return new ActionResult(false, "Ta jednostka nie zmienia broni.");
            if (weapon == null)
            {
                player.Core.OffHandWeapon = null;
                return new ActionResult(true, "Druga ręka jest wolna.");
            }
            ActionResult refused = CheckHands(1);
            if (refused != null)
                return refused;
            if (player.Core.OffHandWeapon == weapon)
                return new ActionResult(false, "Ta broń jest już w drugiej ręce.");
            if (player.Core.OffHandRefusal(weapon) is string refusal)
                return new ActionResult(false, refusal);
            player.Actions.UseMainAction(1);
            ReactiveStrikeOutcome reaction = TriggerReactiveStrikes(player, manipulate: true);
            if (reaction == ReactiveStrikeOutcome.UnitFell)
                return Done($"{player.Name} pada, zanim dobędzie {weapon.Name}.");
            if (reaction == ReactiveStrikeOutcome.ActionInterrupted)
                return Done($"{player.Name} przerywa dobywanie {weapon.Name}.");
            player.Core.OffHandWeapon = weapon;
            player.ShieldRaised = false;
            return Done($"{player.Name} bierze do drugiej ręki {weapon.Name}.");
        }

        // Broń trzymana w drugiej ręce niż ta, którą wybrano
        private static StrikeOption OtherHand(Combatant unit, StrikeOption strike)
        {
            return unit.Strikes.FirstOrDefault(s => s.Carried != null && s.Carried != strike?.Carried && s.Weapon.Kind == WeaponKind.Melee);
        }

        private static bool HasParryWeapon(Combatant unit) => unit.Strikes.Any(s => s.Carried != null && s.Weapon.HasTrait<ParryTrait>());

        // Cios jedną bronią, potem drugą. sharedPenalty: oba z tą samą karą MAP, a drugi z -2, gdy broń nie jest agile.
        private ActionResult StrikeWithBoth(ActionContext c, bool sharedPenalty, bool secondOffGuard = false, bool separate = false)
        {
            int before = c.Unit.Actions.AttacksThisTurn;
            _twinHits = false;
            StrikeResult first = MakeStrike(c.Unit, c.Target, c.Strike, StrikeSpec.Plain);
            StrikeOption other = OtherHand(c.Unit, c.Strike);
            if (c.Unit.IsOut || other == null || StrikeRefusal(c.Unit, c.Target, other) != null)
                return FinishPair(c, first, null);
            StrikeResult second = MakeStrike(c.Unit, c.Target, other, new StrikeSpec
            {
                AttacksBefore = sharedPenalty ? before : null,
                AttackModifier = sharedPenalty && !other.Weapon.HasTrait<AgileTrait>() ? -2 : 0,
                OffGuard = secondOffGuard,
                SkipsResistance = !secondOffGuard && !separate && first.HitForDamage
            });
            if (sharedPenalty && c.Unit.Stance?.Feat == GracefulPoise && other.Weapon.HasTrait<AgileTrait>())
                c.Unit.Actions.ForgetAttack();
            _twinHits = first.HitForDamage && second.HitForDamage;
            return FinishPair(c, first, second);
        }

        private Combatant DualFinisherSecond(ActionContext c)
        {
            StrikeOption other = OtherHand(c.Unit, c.Strike);
            return _order.FirstOrDefault(o => o != c.Target && StrikeRefusal(c.Unit, o, other, true) == null);
        }

        private ActionResult DualFinisher(ActionContext c)
        {
            int before = c.Unit.Actions.AttacksThisTurn;
            Combatant next = DualFinisherSecond(c);
            StrikeOption other = OtherHand(c.Unit, c.Strike);
            StrikeResult first = MakeStrike(c.Unit, c.Target, c.Strike, new StrikeSpec { IsFinisher = true });
            StrikeResult second = null;
            if (!c.Unit.IsOut && StrikeRefusal(c.Unit, next, other, true) == null)
                second = MakeStrike(c.Unit, next, other, new StrikeSpec { IsFinisher = true, AttacksBefore = before, AttackModifier = other.Weapon.HasTrait<AgileTrait>() ? 0 : -2 });
            return FinishPair(c, first, second, c.Unit.IsOut ? "" : EndFinisher(c.Unit, first));
        }

        // Broń z cechą two-hand w jednej ręce, gdy druga jest wolna: gra sama łapie ją oburącz
        private static Dice.DiceSize? TwoHandDie(Combatant attacker, StrikeOption strike)
        {
            if (attacker is not PlayerCombatant player || strike.Carried == null || strike.Carried != player.Core.EquippedWeapon || !HasFreeHand(player))
                return null;
            return strike.Weapon.TraitList.OfType<TwoHandTrait>().FirstOrDefault()?.Die;
        }

        // ---------- runy ----------

        // Keen zamienia trafienie z 19 w krytyczne, a Fortification potrafi osłabić krytyczne trafienie
        private Check.Result AdjustCritical(Combatant attacker, Combatant target, StrikeOption strike, Check.Result roll, bool thrown, ref string extras)
        {
            bool sharp = strike.Weapon.PossibleDamageTypes().Any(t => t != WeaponDamageType.Bludgeoning);
            bool keen = strike.Weapon.Kind == WeaponKind.Melee && !thrown && sharp && strike.Carried != null
                && (strike.Carried.HasRune("keen") || attacker.HasModifier("keen"));
            if (keen && roll.Natural == 19 && roll.Degree == DegreeOfSuccess.Success)
            {
                roll = roll with { Degree = DegreeOfSuccess.CriticalSuccess };
                extras += " Ostrze Keen.";
            }
            if (roll.Natural == 19 && roll.Degree == DegreeOfSuccess.Success && attacker.Knows("Savage Critical") && IsLegendary(attacker, strike.Weapon))
            {
                roll = roll with { Degree = DegreeOfSuccess.CriticalSuccess };
                extras += " Savage Critical.";
            }
            if (roll.Degree == DegreeOfSuccess.CriticalSuccess && target.HasImmunity("critical-hits"))
            {
                extras += " Cel jest odporny na trafienia krytyczne.";
                return roll with { Degree = DegreeOfSuccess.Success };
            }
            if (roll.Degree != DegreeOfSuccess.CriticalSuccess || target is not PlayerCombatant { Form: null } player)
                return roll;
            Rune fortification = player.Core.ArmorProperties.FirstOrDefault(r => r.Rule == "fortification");
            if (fortification == null || Dice.Roll(Dice.DiceSize.D20, 1) < fortification.Value)
                return roll;
            TurnScaleViolet(player);
            extras += " Fortification: zwykłe trafienie.";
            return roll with { Degree = DegreeOfSuccess.Success };
        }

        // Hunter's Anthem gra na zdobycz łowcy jak runa Thundering
        private static IEnumerable<Rune> RunesOn(Combatant attacker, StrikeOption strike, Combatant target)
        {
            IEnumerable<Rune> runes = strike.RuneSource?.ActiveRunes ?? [];
            return strike.RuneSource?.Follows("anthem") == true && attacker.Memory.Hunts(target) ? runes.Append(ItemCatalog.FindRune("Thundering")) : runes;
        }

        private static IEnumerable<DamagePart> RuneDamage(Combatant attacker, StrikeOption strike, Combatant target, Consumable ammo = null)
        {
            foreach (Rune rune in RunesOn(attacker, strike, target).Where(r => ammo?.Ammo.Rule != "storm" || r.Rule != "arc"))
            {
                if (rune.Damage != null)
                    yield return new DamagePart(DiceFormula.Roll(rune.Damage[0]), rune.Damage[1], rune.IgnoresResistance > 0);
                if (rune.UndeadDamage != null && target.IsUndead)
                    yield return new DamagePart(DiceFormula.Roll(rune.UndeadDamage[0]), rune.UndeadDamage[1], rune.IgnoresResistance > 0);
            }
        }

        private string RunesAfterHit(Combatant attacker, Combatant target, StrikeOption strike, bool critical, StrikeResult result)
        {
            List<string> texts = new();
            foreach (Rune rune in RunesOn(attacker, strike, target).ToList())
            {
                if (rune.Rule == "shockwave")
                    texts.AddRange(RuneWave(attacker, target, 5, int.MaxValue, _ => strike.Weapon.DiceNumber + strike.RuneSource.EffectiveStriking, "bludgeoning"));
                if (critical && rune.Rule == "arc")
                    texts.AddRange(RuneWave(attacker, target, 10, 2, _ => DiceFormula.Roll(rune.Damage[0]), rune.Damage[1]));
                if (target.IsOut)
                    continue;
                if (rune.Persistent != null && Ignite(target, rune.Persistent[0], rune.Persistent[1])
                    | rune.UndeadPersistent != null && target.IsUndead && Ignite(target, rune.UndeadPersistent[0], rune.UndeadPersistent[1])
                    | critical && rune.CriticalPersistent != null && Ignite(target, rune.CriticalPersistent[0], rune.CriticalPersistent[1]))
                    texts.Add($"{rune.Name}: obrażenia ciągłe");
                if (!critical)
                    continue;
                if (rune.CriticalCondition is (string fear, int value))
                    texts.Add($"{rune.Name}: {ApplyItemCondition(attacker, target, rune.Name, fear, value)}");
                if (rune.CriticalSave is { } save && AbilitySave(attacker, target, save.Save, save.Dc).Degree <= DegreeOfSuccess.Failure)
                    texts.Add($"{rune.Name}: {ApplyRuneCondition(attacker, target, rune.Name, save.Condition, save.Value, save.Time)}");
                if (rune.Rule == "vorpal" && result.Roll.Natural == 20 && strike.Weapon.CanDeal(WeaponDamageType.Slashing) && CanReact(attacker))
                {
                    attacker.Actions.UseReaction();
                    if (AbilitySave(attacker, target, SaveType.Fortitude, rune.Value, true).Degree <= DegreeOfSuccess.Failure)
                    {
                        DealDamage(attacker, target, target.Health.CurrentHp + target.TemporaryHp + 1000, "untyped");
                        texts.Add("Vorpal: ścięcie głowy");
                    }
                }
            }
            return texts.Count > 0 ? $" {string.Join(", ", texts)}." : "";
        }

        private string ApplyRuneCondition(Combatant attacker, Combatant target, string name, string condition, int value, string time)
        {
            // „end” to koniec następnej tury atakującego, a nie początek
            if (time == "end" && Conditions.Parse(condition) is Condition parsed)
            {
                Afflict(target, attacker, name, parsed, value, EffectEnd.SourceTurnEnd, UntilNextTurnEnd(attacker));
                return $"{Conditions.DisplayName(parsed)} {value}";
            }
            return ApplyItemCondition(attacker, target, name, condition, value, time == "minute" ? 10 : 1);
        }

        // Obrażenia przeskakujące na wrogów obok trafionego
        private IEnumerable<string> RuneWave(Combatant attacker, Combatant target, int feet, int limit, Func<Combatant, int> amount, string type)
        {
            List<Combatant> near = _order.Where(c => c != target && c.Side != attacker.Side && !c.IsOut && BattleGrid.DistanceFeet(c, target) <= feet)
                .OrderBy(c => BattleGrid.DistanceFeet(c, target)).Take(limit).ToList();
            List<string> texts = new();
            foreach (Combatant unit in near)
            {
                int dealt = DealDamage(attacker, unit, amount(unit), type);
                if (dealt > 0)
                    texts.Add($"{unit.Name} -{dealt} ({DamageTypes.DisplayName(type)})");
            }
            return texts;
        }

        // Antimagic: +1 status do rzutów przeciw magii przez całą walkę
        private void ApplyArmorRunes()
        {
            foreach (PlayerCombatant player in _order.OfType<PlayerCombatant>().Where(p => p.Core.ArmorProperties.Any(r => r.Rule == "antimagic")))
                AddModifier(player, player, "Antimagic", EffectEnd.Never, 0, "saves.magic", 1, "status");
        }

        // Pełna płyta: przeciw obrażeniom obszarowym +3 zamiast Zręczności
        private static int BulwarkBonus(Combatant unit)
        {
            if (unit is not PlayerCombatant { Form: null } player || player.Core.EquippedArmor?.Bulwark != true)
                return 0;
            return Math.Max(3 - player.Core.AbilityModifier(AbilityScore.Dexterity), 0);
        }

        // ---------- akcje z przedmiotów ----------

        private static readonly Dictionary<string, Spell> BreathShapes = new();

        // Zionięcie z mikstury jako zaklęcie z podstawowym rzutem Reflex, żeby działały te same zasady obszaru
        private static Spell BreathSpell(EffectModifier breath)
        {
            string key = $"{breath.Stats[0]}{breath.Stats[1]}{breath.Type}{breath.Value}";
            if (!BreathShapes.TryGetValue(key, out Spell spell))
            {
                spell = new Spell
                {
                    Id = "item:breath", Name = "Energy Breath", ActionRange = [1, 1], Basic = 1, SaveName = "reflex", Traits = ["magical", breath.Type],
                    Area = new SpellArea { Shape = breath.Stats[0], Feet = int.Parse(breath.Stats[1]) },
                    Damage = [new SpellDamage { Formula = $"{breath.Value}d6", Type = breath.Type }]
                };
                BreathShapes[key] = spell;
            }
            return spell;
        }

        private static EffectModifier BreathOf(Combatant unit) => unit.ModifiersOf("breath").FirstOrDefault();

        // Pola, które obejmie zionięcie w stronę wskazanego pola; interfejs pokazuje je przed użyciem
        public HashSet<GridPos> BreathCells(GridPos point) => BreathOf(Current) is EffectModifier breath ? SpellCells(BreathSpell(breath), point, 1, 1) : new HashSet<GridPos>();

        private ActionResult Breathe(ActionContext c)
        {
            EffectModifier breath = BreathOf(c.Unit);
            Spell spell = BreathSpell(breath);
            Cast cast = new() { Caster = c.Player, Spell = spell, Rank = 1, Actions = 1, Point = c.Point, Dc = int.Parse(breath.Stats[2]), InArea = true };
            HashSet<GridPos> cells = SpellCells(spell, c.Point, 1, 1);
            List<string> texts = _order.Where(o => o != c.Unit && !o.IsOut && o.IsIn(cells)).ToList().Select(o => SpellSave(cast, o)).ToList();
            c.Unit.Memory.BreathCooldown = Dice.Roll(Dice.DiceSize.D4, 1);
            ActsHostile(c.Unit);
            return c.Encounter.Done($"{c.Unit.Name} zionie ({DamageTypes.DisplayName(breath.Type)}, DC {cast.Dc}): {(texts.Count > 0 ? string.Join("; ", texts) : "nikt nie jest w obszarze")}.");
        }

        private static Rune WeaponRune(Combatant unit, string rule) => unit is PlayerCombatant player
            ? new[] { player.Core.EquippedWeapon, player.Core.OffHandWeapon }.Where(w => w != null).SelectMany(w => w.PropertyRunes).FirstOrDefault(r => r.Rule == rule) : null;

        private static Rune InvisibilityRune(Combatant unit) => (unit as PlayerCombatant)?.Core.ArmorProperties.FirstOrDefault(r => r.Rule == "invisibility");

        private static StrikeOption ExtendingStrike(ActionContext c) => c.Unit.Strikes.FirstOrDefault(s => s.Carried?.HasRune("extending") == true);

        private static string ExtendRefusal(ActionContext c)
        {
            StrikeOption strike = ExtendingStrike(c);
            if (strike == null)
                return "Potrzebna jest broń z runą Extending.";
            if (c.Unit.IsPacified || c.Unit.Has(Condition.Fleeing))
                return $"{c.Unit.Name} nie może teraz atakować.";
            if (c.Unit.Memory.UsedFinisher)
                return AfterFinisher;
            int reach = strike.Carried.PropertyRunes.First(r => r.Rule == "extending").Value;
            return c.Target != null && BattleGrid.DistanceFeet(c.Unit, c.Target) > reach ? "Cel jest za daleko." : null;
        }

        private static CombatAction[] ItemActions() =>
        [
            HealingVial(),
            new()
            {
                Name = "Energy Breath", Group = ActionGroup.Item, Target = ActionTarget.Cell, Available = u => BreathOf(u) != null,
                Summary = "Zioniesz energią z wypitej mikstury; cele bronią się Reflexem. Potem przerwa 1k4 rund.",
                Refusal = c => c.Unit.Memory.BreathCooldown > 0 ? $"Zionięcie wróci za {c.Unit.Memory.BreathCooldown} rund." : null,
                Cells = c => c.Encounter.Grid.AllCells().Where(p => p != c.Unit.Position && BattleGrid.DistanceFeet(p, c.Unit) <= int.Parse(BreathOf(c.Unit).Stats[1])),
                Run = c => c.Encounter.Breathe(c)
            },
            new()
            {
                Name = "Extend", Group = ActionGroup.Item, Cost = 2, Target = ActionTarget.Enemy, RangeFeet = 120, Manipulate = true, Available = u => WeaponRune(u, "extending") != null,
                Summary = "Runa Extending: jeden Strike z zasięgiem 60 stóp, a przy większej runie 120.",
                Refusal = ExtendRefusal,
                Run = c =>
                {
                    StrikeOption strike = ExtendingStrike(c);
                    return c.Encounter.FinishStrike(c.Unit, c.Encounter.MakeStrike(c.Unit, c.Target, strike, StrikeSpec.Plain));
                }
            },
            new()
            {
                Name = "Go Invisible", Group = ActionGroup.Item, Concentrate = true, Available = u => InvisibilityRune(u) != null,
                Summary = "Runa Invisibility na pancerzu: znikasz na minutę albo do pierwszej wrogiej akcji.",
                Refusal = c => c.Player.Core.UsedToday(InvisibilityKey) >= InvisibilityRune(c.Unit).Value ? "Moc runy jest na dziś wyczerpana." : null,
                Run = c =>
                {
                    c.Player.Core.UseToday(InvisibilityKey);
                    ActiveEffect hidden = new() { Name = "Go Invisible", Source = c.Unit, End = EffectEnd.SourceTurnStart, Turns = 10, EndsOnHostility = true };
                    hidden.Conditions[Condition.Invisible] = 1;
                    c.Unit.AddEffect(hidden);
                    return c.Encounter.Done($"{c.Unit.Name} znika.");
                }
            },
            new()
            {
                Name = "Parry", Need = StrikeNeed.Parry, Available = HasParryWeapon, Summary = "Broń z cechą parry: +1 do AC do początku następnej tury.",
                Run = c =>
                {
                    AddModifier(c.Unit, c.Unit, "Parry", EffectEnd.SourceTurnStart, 1, "ac", 1, "circumstance");
                    return c.Encounter.Done($"{c.Unit.Name} paruje: +1 do AC.");
                }
            }
        ];

        private static CombatAction[] TwoWeaponFeats() =>
        [
            Feat("Double Slice", 2, StrikeNeed.TwoWeapons, c => c.Encounter.StrikeWithBoth(c, true)),
            Feat("Twin Takedown", 1, StrikeNeed.TwoWeapons, c => c.Encounter.StrikeWithBoth(c, false), flourish: true, prey: true),
            Feat("Twin Feint", 2, StrikeNeed.TwoWeapons, c => c.Encounter.TwinFeint(c)),
            Feat("Twin Parry", 1, StrikeNeed.TwoWeapons, c =>
            {
                int bonus = HasParryWeapon(c.Unit) ? 2 : 1;
                AddModifier(c.Unit, c.Unit, "Twin Parry", EffectEnd.SourceTurnStart, 1, "ac", bonus, "circumstance");
                return c.Encounter.Done($"{c.Unit.Name} zasłania się dwiema brońmi: +{bonus} do AC.");
            }, target: ActionTarget.None),
            new CombatAction
            {
                Name = "Dual Finisher", Requires = "Dual Finisher", Group = ActionGroup.Class, Target = ActionTarget.Enemy, Need = StrikeNeed.TwoWeapons, Finisher = true,
                Summary = FeatList.Summaries["Dual Finisher"], Run = c => c.Encounter.DualFinisher(c),
                Refusal = c => c.Target != null && c.Encounter.DualFinisherSecond(c) == null ? "Potrzebny jest drugi wróg w zasięgu." : null
            }
        ];
    }
}
