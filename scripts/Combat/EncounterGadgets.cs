using System;
using System.Collections.Generic;
using System.Linq;
using Tracefinder.Character;
using Tracefinder.Gameplay;
using Tracefinder.Items;

namespace Tracefinder.Combat
{
    // Rzeczy noszone i trzymane, specjalne różdżki oraz jednorazowe z własną akcją.
    // Same akcje buduje PowerAction z EncounterGear; tu są zasady, których nie da się zapisać jako zaklęcie.
    public partial class Encounter
    {
        private const string BracersName = "Bracers of Missile Deflection";
        private const string SignetKind = "signet";
        private const string ShardsKind = "shards";
        private const int NetRangeFeet = 20;
        private const int TwineRangeFeet = 20;
        private const int MissileRangeFeet = 120;

        private static readonly Equipment.Weapon BracerClaws = Natural("Pazury karwaszy", Dice.DiceSize.D6, WeaponDamageType.Slashing, Trait.Unarmed, Trait.Agile, Trait.Finesse);
        private static readonly Equipment.Weapon BearJaws = Natural("Szczęki niedźwiedzia", Dice.DiceSize.D10, WeaponDamageType.Piercing, Trait.Unarmed);
        private static readonly Equipment.Weapon BearClaws = Natural("Pazury niedźwiedzia", Dice.DiceSize.D6, WeaponDamageType.Slashing, Trait.Unarmed, Trait.Agile);

        private static readonly Equipment.Weapon NetWeapon = new()
        {
            Name = "Net", Category = WeaponCategory.Simple, Group = WeaponGroup.Dart, Kind = WeaponKind.Ranged, Handedness = WeaponHandedness.OneHanded, DiceNumber = 1, DamageDice = Dice.DiceSize.D4, RangeIncrement = NetRangeFeet
        };
        private static readonly StrikeOption NetThrow = new(NetWeapon.Name, NetWeapon, null, null);

        private static Equipment.Weapon Natural(string name, Dice.DiceSize die, WeaponDamageType type, params WeaponTrait[] traits) => new()
        {
            Name = name, Category = WeaponCategory.Unarmed, Group = WeaponGroup.Brawling, Kind = WeaponKind.Melee, Handedness = WeaponHandedness.OneHanded, DiceNumber = 1, DamageDice = die, DamageType = type, TraitList = [.. traits]
        };

        // ---------- ataki i runy z noszonych rzeczy ----------

        // Runy płaszcza berserkera: indeks to jego stopień, a instynkt zwierzęcy ma o jeden więcej
        private static readonly CarriedWeapon[] CloakRunes = [null, Strengthened(1), Strengthened(2), Strengthened(3)];

        private static CarriedWeapon Strengthened(int grade)
        {
            CarriedWeapon runes = Built(0);
            runes.PotencyRune = runes.StrikingRune = grade;
            return runes;
        }

        private static int CloakGrade(PlayerCombatant unit) => unit.IsRaging && unit.Form == null ? unit.Core.ActiveGear.Where(g => g.Follows("berserker")).Select(g => g.Values[0]).DefaultIfEmpty(0).Max() : 0;

        public static IEnumerable<StrikeOption> CloakStrikes(PlayerCombatant unit)
        {
            if (CloakGrade(unit) is int grade && grade > 0)
            {
                yield return new StrikeOption(BearJaws.Name, BearJaws, null, null, Wraps: CloakRunes[grade]);
                yield return new StrikeOption(BearClaws.Name, BearClaws, null, null, Wraps: CloakRunes[grade]);
            }
        }

        // Płaszcz wzmacnia ataki zwierzęcego instynktu, o ile owijki nie są lepsze
        internal static StrikeOption Furred(PlayerCombatant unit, StrikeOption strike, int better)
        {
            int grade = CloakGrade(unit);
            return grade == 0 || strike.Wraps?.PotencyRune > grade + better ? strike : strike with { Wraps = CloakRunes[grade + better] };
        }

        internal static void MatchRings(CharacterCore core)
        {
            if (core.OffHandWeapon == null)
                return;
            core.OffHandWeapon.Mirror = core.HasTwoMeleeWeapons && core.GearFollows("doubling") ? core.EquippedWeapon : null;
            core.OffHandWeapon.MirrorsProperties = core.GearFollows("doubling-all");
            if (core.EquippedWeapon != null)
                core.EquippedWeapon.Mirror = null;
        }

        // ---------- zasady ciągłe ----------

        private static bool BracersReady(Combatant target)
        {
            if (target.IsOffGuard || !Wields(target, "deflect"))
                return false;
            return Wields(target, "deflect-often") ? !target.Memory.UsedThisFight.Contains(BracersName) : ((PlayerCombatant)target).Core.UsedToday(BracersName) == 0;
        }

        private static void SpendBracers(Combatant target)
        {
            target.Memory.UsedThisFight.Add(BracersName);
            ((PlayerCombatant)target).Core.UseToday(BracersName);
        }

        // Oil of Repulsion
        private string Repulse(Combatant attacker, Combatant target)
        {
            int dc = target.ModifierValue("repulse");
            if (dc <= 0 || attacker.IsOut)
                return "";
            DegreeOfSuccess degree = AbilitySave(target, attacker, SaveType.Fortitude, dc).Degree;
            if (degree >= DegreeOfSuccess.Success)
                return "";
            int pushed = PushAway(target, attacker, 10);
            attacker.IsProne |= degree == DegreeOfSuccess.CriticalFailure;
            return $" Olej odpycha: {attacker.Name}, {pushed} stóp{(degree == DegreeOfSuccess.CriticalFailure ? " i pada" : "")}.";
        }

        // Shielding Salve zatrzymuje część pierwszego ciosu i się kończy
        private int AbsorbWithSalve(Combatant target, int amount, bool physical)
        {
            int salve = target.ModifierValue("salve");
            if (salve <= 0 || !physical || amount <= 0)
                return amount;
            RemoveWhere(target, e => e.Modifiers.Any(m => m.Kind == "salve"));
            Write($"{target.Name}: maść zatrzymuje {Math.Min(salve, amount)} obrażeń.");
            return Math.Max(amount - salve, 0);
        }

        private static int PersistentResistance(Combatant unit) => unit is PlayerCombatant player && Wields(unit, "preserving") ? player.Core.ActiveGear.Where(g => g.Follows("preserving")).Max(g => g.Values[0]) : 0;

        // Oil of Revelation: pierwsza rana świeci i zdradza cel
        private string RevealByOil(Combatant attacker, Combatant target, StrikeResult result)
        {
            if (result.Dealt <= 0 || target.IsOut || !attacker.HasModifier("revelation"))
                return "";
            RemoveWhere(attacker, e => e.Modifiers.Any(m => m.Kind == "revelation"));
            ActiveEffect glow = Timed("Oil of Revelation", attacker, EffectEnd.SourceTurnStart, 10);
            glow.Modifiers.Add(new EffectModifier(BeaconKind, [], 1, "untyped"));
            target.AddEffect(glow);
            return " Rana świeci i zdradza cel.";
        }

        private static bool IsAntimagic(Combatant unit) => unit.HasModifier("antimagic");

        // Channel Protection Amulet: słabsze Harm dla żywych i Heal dla nieumarłych
        private static void SoftenChannel(Combatant unit, Spell spell, List<DamagePart> parts)
        {
            if (parts.Count == 0 || spell.Name != (unit.IsUndead ? "Heal" : "Harm") || !Wields(unit, "channel"))
                return;
            int less = ((PlayerCombatant)unit).Core.ActiveGear.Where(g => g.Follows("channel")).Max(g => g.Values[0]);
            parts[0] = parts[0] with { Amount = Math.Max(parts[0].Amount - less, 0) };
        }

        // Shadow Signet. Uproszczenie: gra sama wybiera słabszą z obrony Fortitude i Reflex, o ile jest gorsza od AC.
        private int ShadowedDefense(Combatant caster, Combatant target, int armorClass)
        {
            if (!caster.HasModifier(SignetKind))
                return armorClass;
            RemoveWhere(caster, e => e.Modifiers.Any(m => m.Kind == SignetKind));
            return Math.Min(armorClass, Math.Min(ManeuverDc(target, SaveType.Fortitude), ManeuverDc(target, SaveType.Reflex)));
        }

        // Aeon Stone (Sprouting): reakcja na leczenie zaklęciem albo ranę od void
        private void SproutLife(Combatant unit)
        {
            if (unit.IsOut || !Wields(unit, "sprouting") || unit.Memory.UsedThisFight.Contains("sprouting") || !CanReact(unit))
                return;
            unit.Memory.UsedThisFight.Add("sprouting");
            unit.Actions.UseReaction();
            int gained = ((PlayerCombatant)unit).Core.ActiveGear.First(g => g.Follows("sprouting")).Values[0];
            unit.GainTemporaryHp(gained);
            Write($"{unit.Name}: kamień aeon daje {gained} tymczasowych HP.");
        }

        // Aeon Stone (Delaying) cofa śmierć o krok i na stałe gaśnie
        private bool StoneDelaysDeath(Combatant unit)
        {
            if (!unit.Health.IsDead || unit is not PlayerCombatant player || player.Core.UsedToday("delaying") > 0 || player.Core.Worn.FirstOrDefault(w => w.Follows("delaying")) is not WornItem stone)
                return false;
            player.Core.UseToday("delaying");
            player.Core.Worn.Remove(stone);
            const string dull = "Aeon Stone (Consumed)";
            player.Core.Goods[dull] = player.Core.Goods.GetValueOrDefault(dull) + 1;
            player.Health.Restore(0, player.Health.DyingLimit - 1, player.Health.Wounded, player.Health.HeroPoints);
            Write($"{unit.Name}: kamień aeon powstrzymuje śmierć i gaśnie.");
            return true;
        }

        // ---------- skutki dokładane do zaklęcia z przedmiotu ----------

        private string AfterPower(Cast cast, Combatant target, ItemActivation power)
        {
            switch (power.After)
            {
                case "shards":
                    RemoveWhere(cast.Caster, e => e.Modifiers.Any(m => m.Kind == ShardsKind));
                    ActiveEffect storm = Timed("Wand of Shardstorm", cast.Caster, EffectEnd.SourceTurnStart, 11);
                    storm.Modifiers.Add(new EffectModifier(ShardsKind, [], cast.Rank, "untyped"));
                    cast.Caster.AddEffect(storm);
                    return "";
                case "overflow":
                    ActiveEffect life = Timed("Wand of Overflowing Life", cast.Caster, EffectEnd.SourceTurnStart, 2);
                    life.Modifiers.Add(new EffectModifier("regen", [], Dice.Roll(Dice.DiceSize.D8, cast.Rank), "untyped"));
                    cast.Caster.AddEffect(life);
                    return "";
                case "slaughter" when target is { IsOut: true, IsUndead: false }:
                    List<string> texts = _order.Where(o => o != target && !o.IsOut && BattleGrid.DistanceFeet(o, target) <= 20 && Grid.HasLineOfSight(o, target)).ToList()
                        .Select(o => $"{o.Name} {DealDamage(cast.Caster, o, power.Values[0], "void")}").ToList();
                    return texts.Count == 0 ? "" : $" Ciało wybucha energią: {string.Join(", ", texts)}.";
                default:
                    return "";
            }
        }

        // Odłamki lecą same na początku tury. Uproszczenie: wybierają najbliższych widocznych wrogów.
        private void ReleaseShards(Combatant unit)
        {
            int rank = unit.ModifierValue(ShardsKind);
            if (rank <= 0 || unit.IsOut)
                return;
            List<string> texts = new();
            for (int i = 0; i < (rank + 1) / 2; i++)
            {
                Combatant foe = _order.Where(o => CanAttack(unit, o) && BattleGrid.DistanceFeet(unit, o) <= MissileRangeFeet && Grid.HasLineOfSight(unit, o)).OrderBy(o => BattleGrid.DistanceFeet(unit, o)).FirstOrDefault();
                if (foe != null)
                    texts.Add($"{foe.Name} {DealDamage(unit, foe, Dice.Roll(Dice.DiceSize.D4, 1) + 1, "force")}");
            }
            if (texts.Count == 0)
                return;
            Write($"{unit.Name}: odłamki z różdżki, {string.Join(", ", texts)}.");
            ReportFallen();
            CheckVictory();
        }

        // Trucizna wziewna: chmura obejmuje każdego, także swoich. Uproszczenie: działa od razu, bez rundy zwłoki.
        private string ReleaseFumes(Cast cast, Consumable poison)
        {
            HashSet<GridPos> cells = SpellCells(cast.Spell, cast.Point, cast.Rank, cast.Actions);
            List<string> texts = _order.Where(o => !o.IsOut && o.IsIn(cells)).ToList().Select(o => ExposeTo(cast.Caster, o, poison, poison.Dc).Trim()).ToList();
            return texts.Count > 0 ? $"{cast.Caster.Name} wypuszcza opary. {string.Join(" ", texts)}" : $"{cast.Caster.Name} wypuszcza opary, ale nikogo nie sięgają.";
        }

        // ---------- aktywacje bez zaklęcia ----------

        // Null, gdy opis wynika z samego zaklęcia
        private static string GadgetSummary(ItemActivation power) => (power.Script ?? power.After) switch
        {
            "focus" => "Odzyskujesz 1 punkt skupienia.",
            "parry" => "+1 do AC do początku następnej tury. Wymaga wolnej ręki.",
            "signet" => "Następny atak zaklęciem w tej turze mierzy w najsłabszą z obron: AC, Fortitude albo Reflex.",
            "claws" => "Do końca walki masz pazury 1k6 (agile, finesse).",
            "twine" => $"Sznur przewraca wroga do {TwineRangeFeet} stóp: rzut +{power.Attack} przeciw Reflex.",
            "net" => $"Rzut siecią do {NetRangeFeet} stóp w cel najwyżej średni: off-guard i -10 stóp szybkości, a po krytycznym też unieruchomienie, aż się wyrwie (DC {power.Dc}).",
            "rattle" => "Demoralize przeciw wszystkim nieumarłym i nieświętym do 30 stóp, także bezrozumnym.",
            "shards" => $"Force Barrage, ranga {power.Rank}, a potem przez minutę co turę tyle pocisków, ile za jedną akcję.",
            "overflow" => $"Heal, ranga {power.Rank}, a na początku następnej tury leczy cię jeszcze raz.",
            "slaughter" => $"Execute, ranga {power.Rank}; ciało zabitego zadaje {power.Values[0]} obrażeń od void wszystkim do 20 stóp.",
            "fumes" => "Chmura trucizny na polach obok punktu do 10 stóp od ciebie; truje też swoich.",
            _ => null
        };

        private static string GadgetRefusal(ActionContext c, ItemData item, ItemActivation power)
        {
            PlayerCombatant player = c.Player;
            switch (power.Script)
            {
                case "focus":
                    int most = Spellcasting.FocusPoints(player.Core, player.ClassStats);
                    return most == 0 ? "Ta postać nie ma zaklęć skupienia." : player.Core.FreeFocusPoints(player.ClassStats) >= most ? "Punkty skupienia są pełne." : null;
                case "parry":
                    return !player.Core.HasFreeHand ? "Potrzebna wolna ręka." : c.Unit.CircumstanceBonus("ac") > 0 ? "Masz już taką albo lepszą osłonę." : null;
                case "signet":
                    return !Spellcasting.IsCaster(player.ClassStats) ? "Ta postać nie rzuca zaklęć." : c.Unit.HasModifier(SignetKind) ? "Sygnet już działa." : null;
                case "claws":
                    return c.Unit.HasModifier("claws") ? "Pazury są już wysunięte." : null;
                case "twine":
                    return c.Target == null ? null : c.Target.IsProne ? "Ten cel już leży." : TooFar(c, TwineRangeFeet);
                case "net":
                    return c.Target == null ? null : c.Target.Width > 1 ? "Ten cel jest za duży." : TooFar(c, NetRangeFeet) ?? c.Encounter.StrikeRefusal(c.Unit, c.Target, NetThrow);
                case "rattle":
                    return c.Encounter.HornHears(c.Unit).Any() ? null : "Nikt nie boi się tego rogu.";
                default:
                    return null;
            }
        }

        private static string TooFar(ActionContext c, int feet) => BattleGrid.DistanceFeet(c.Unit, c.Target) > feet || !c.Encounter.Grid.HasLineOfSight(c.Unit, c.Target) ? $"Cel musi być widoczny i do {feet} stóp." : null;

        private IEnumerable<Combatant> HornHears(Combatant unit) =>
            _order.Where(o => CanAttack(unit, o) && (o.IsUndead || o.HasTrait("unholy")) && !unit.Memory.Demoralized.Contains(o) && BattleGrid.DistanceFeet(unit, o) <= 30);

        private ActionResult RunGadget(ActionContext c, ItemData item, ItemActivation power)
        {
            PlayerCombatant player = c.Player;
            switch (power.Script)
            {
                case "focus":
                    player.Core.FocusSpent--;
                    return Done($"{item.Name}: {c.Unit.Name} odzyskuje punkt skupienia.");
                case "parry":
                    AddModifier(c.Unit, c.Unit, item.Name, EffectEnd.SourceTurnStart, 1, "ac", 1, "circumstance");
                    return Done($"{c.Unit.Name} zasłania się: {item.Name}, +1 do AC.");
                case "signet":
                    return Gain(c.Unit, power.Name, SignetKind, 1, "kieruje następne zaklęcie przez cienie");
                case "claws":
                    return Gain(c.Unit, power.Name, "claws", 100, "wysuwa pazury");
                case "twine":
                    Check.Result roll = Check.Roll(power.Attack, ManeuverDc(c.Target, SaveType.Reflex));
                    string text = $"{item.Name}: {roll.Natural} + {power.Attack} = {roll.Total} przeciw DC {roll.Dc}, {DegreeName(roll.Degree)}";
                    if (roll.Degree >= DegreeOfSuccess.Success)
                    {
                        c.Target.IsProne = true;
                        text += $", {c.Target.Name} pada";
                    }
                    if (roll.Degree == DegreeOfSuccess.CriticalSuccess)
                        text += $" i traci {DealDamage(c.Unit, c.Target, Dice.Roll(Dice.DiceSize.D6, 1), "bludgeoning")} HP";
                    ActsHostile(c.Unit);
                    ActionResult result = Done(text + ".");
                    AfterAttack();
                    return result;
                case "net":
                    ActionContext shot = new() { Encounter = this, Unit = c.Unit, Target = c.Target, Point = c.Point, Strike = NetThrow };
                    return StrikeAction(shot, new StrikeSpec { NoDamage = true }, hit => hit.Hit ? Entangle(c.Unit, c.Target, hit.Critical, power.Dc) : "");
                case "rattle":
                    ActsHostile(c.Unit);
                    return Done(string.Join(" ", HornHears(c.Unit).ToList().Select(foe => DemoralizeRoll(c.Unit, foe, 0))));
                default:
                    throw new InvalidOperationException($"Aktywacja bez działania: {power.Script}");
            }
        }

        private static string Entangle(Combatant source, Combatant target, bool tight, int dc)
        {
            ActiveEffect net = new() { Name = "Net", Source = source, End = EffectEnd.SourceTurnStart, Turns = 100, Dc = dc, Escapable = true };
            net.Conditions[Condition.OffGuard] = 1;
            if (tight)
                net.Conditions[Condition.Immobilized] = 1;
            net.Modifiers.Add(new EffectModifier("mod", ["speed"], -10, "circumstance"));
            target.AddEffect(net);
            return $" {target.Name} plącze się w sieci{(tight ? " i nie może się ruszyć" : "")}.";
        }
    }
}
