using System;
using System.Collections.Generic;
using System.Linq;
using Tracefinder.Character;
using Tracefinder.Gameplay;
using Tracefinder.Items;

namespace Tracefinder.Combat
{
    // Magiczna amunicja: aktywacja wkłada ją do broni, a najbliższy strzał ją zużywa. Zwykłych strzał gra nie liczy.
    // Źródło: Foundry pf2e v14-dev, packs/pf2e/equipment. Uproszczenie: aktywowana amunicja czeka na strzał także po końcu tury.
    public partial class Encounter
    {
        public static int AmmoCost(Consumable ammo) => ammo.Ammo.Cost;

        // Zaklęcia, które ta postać może włożyć w Spellstrike Ammunition
        public static List<SpellItem> AmmoSpells(PlayerCombatant player, Consumable ammo) => SpellReservoir.Storable(player.Core, player.ClassStats, ammo.Ammo.Values[0]);

        public string AmmoRefusal(Consumable ammo, CarriedWeapon weapon, SpellItem spell = null)
        {
            if (Current is not PlayerCombatant player || !ammo.IsAmmo || player.Core.CountOf(ammo) <= 0)
                return "Nie ma takiej amunicji.";
            if (player.Form != null)
                return "Forma bojowa nie używa broni.";
            if (weapon == null || weapon != player.Core.EquippedWeapon && weapon != player.Core.OffHandWeapon)
                return "Broń trzeba trzymać w ręku.";
            if (!ammo.Ammo.Fits(weapon.Template))
                return "Ta amunicja nie pasuje do tej broni.";
            if (weapon.Ammo != null)
                return $"W broni jest już {weapon.Ammo.Name}.";
            if (ammo.Ammo.Rule != "spellstrike")
                return null;
            return spell == null || !AmmoSpells(player, ammo).Contains(spell) ? "Tego zaklęcia nie da się włożyć w tę amunicję." : null;
        }

        public ActionResult LoadAmmo(Consumable ammo, CarriedWeapon weapon, SpellItem spell = null)
        {
            if (AmmoRefusal(ammo, weapon, spell) is string refusal)
                return new ActionResult(false, refusal);
            int cost = AmmoCost(ammo);
            ActionResult refused = CheckHands(cost);
            if (refused != null)
                return refused;
            PlayerCombatant player = (PlayerCombatant)Current;
            if (cost > 0)
                player.Actions.UseMainAction(cost);
            if (spell != null && !spell.Spell.IsCantrip)
                player.Core.ConsumeSlot(spell.Spell, spell.Rank, player.ClassStats);
            ReactiveStrikeOutcome reaction = cost > 0 ? TriggerReactiveStrikes(player, manipulate: true) : ReactiveStrikeOutcome.ActionContinues;
            if (reaction == ReactiveStrikeOutcome.UnitFell)
                return Done($"{player.Name} pada, zanim przygotuje strzał.");
            player.Core.SpendItem(ammo);
            if (reaction == ReactiveStrikeOutcome.ActionInterrupted)
                return Done($"{player.Name} upuszcza amunicję; {ammo.Name} przepada.");
            weapon.Ammo = ammo;
            weapon.AmmoSpell = spell;
            return Done($"{player.Name} przygotowuje {ammo.Name}{(spell == null ? "" : $" z zaklęciem {spell.Spell.Name}")}.");
        }

        private string AmmoAfterShot(Combatant attacker, Combatant target, StrikeOption strike, StrikeResult result)
        {
            if (result.Ammo is not Consumable ammo)
                return "";
            string text = ammo.Ammo.Rule == "line" ? Pierce(attacker, target, strike, result) : "";
            if (!result.Hit)
                return text;
            if (ammo.Ammo.Rule == "burst")
            {
                Cast blast = AmmoCast(attacker, target, ammo, result, true);
                HashSet<GridPos> cells = BurstAround(blast.Point, ammo.Effect.Area.Feet);
                return $" {ammo.Name} wybucha: {string.Join("; ", _order.Where(o => !o.IsOut && o.IsIn(cells)).ToList().Select(o => SpellSave(blast, o)))}.";
            }
            if (target.IsOut)
                return text;
            switch (ammo.Ammo.Rule)
            {
                case "fx" when ammo.SpellId != null:
                    return $" {Affect(AmmoCast(attacker, target, ammo, result), target, attacker.Actions.AttacksThisTurn)}.";
                case "fear" when result.Dealt <= 0:
                case "slumber" when target.HasTrait("undead") || target.HasTrait("construct") || target.IsImmune("mental"):
                    return "";
                case "fx" or "fear" or "slumber" or "storm":
                    return $" {ammo.Name}: {SpellSave(AmmoCast(attacker, target, ammo, result), target)}.";
                case "antler":
                    if (AbilitySave(attacker, target, SaveType.Reflex, ammo.Dc).Degree >= DegreeOfSuccess.Success)
                        return $" {ammo.Name}: bez skutku.";
                    int dc = ammo.Ammo.Values[result.Critical && HasCriticalSpecialization(attacker, target, strike, result) ? 1 : 0];
                    target.AddEffect(Bind(ammo.Name, attacker, dc, true));
                    return $" Poroże przygważdża {target.Name} (Escape DC {dc}).";
                case "vine":
                    ActiveEffect vines = Bind(ammo.Name, attacker, ammo.Dc, result.Critical, result.Critical ? 0 : Dice.Roll(Dice.DiceSize.D4, 2));
                    vines.Modifiers.Add(new EffectModifier("mod", ["speed"], -ammo.Ammo.Values[0], "circumstance"));
                    target.AddEffect(vines);
                    return $" Pnącza oplatają {target.Name} (Escape DC {ammo.Dc}).";
                case "beacon":
                    ActiveEffect sparks = Timed(ammo.Name, attacker, EffectEnd.SourceTurnStart, 10);
                    sparks.Modifiers.Add(new EffectModifier(BeaconKind, [], 1, "untyped"));
                    target.AddEffect(sparks);
                    return $" Iskry zdradzają, gdzie jest {target.Name}.";
                case "corrosive":
                    // Uproszczenie: gra nie liczy HP pancerza, więc pył zawsze żre samą istotę
                    Ignite(target, "1d8", "acid");
                    return $" Żrący pył osiada na {target.Name}.";
                case "viper":
                    return StrikeViper(attacker, target);
                case "spellstrike" when result.AmmoSpell is SpellItem spell:
                    Cast stored = new()
                    {
                        Caster = attacker, Spell = spell.Spell, Rank = spell.Rank, Actions = spell.Spell.MinActions, Point = target.Position, Attack = result.Roll.Total - result.Roll.Natural,
                        Dc = ((PlayerCombatant)attacker).SpellDc, Struck = result.Roll, Choice = spell.Spell.Choices.FirstOrDefault()?.Value
                    };
                    return $" {Resolve(stored, target)}";
                default:
                    return text;
            }
        }

        private const string BeaconKind = "beacon";

        // Shock na broni podnosi DC Storm Arrow, za to sama runa przy tym strzale nie działa (RunesOn)
        private static Cast AmmoCast(Combatant attacker, Combatant target, Consumable ammo, StrikeResult result, bool area = false) => new()
        {
            Caster = attacker, Spell = ammo.Effect, Rank = ammo.SpellRank, Actions = ammo.Effect.MinActions, Point = target.CellNearest(attacker.Position), Struck = result.Roll, InArea = area,
            Dc = ammo.Ammo.Rule == "storm" && HasShock(result.Strike) ? ammo.Ammo.Values[0] : ammo.Dc
        };

        private static bool HasShock(StrikeOption strike) => strike.RuneSource?.PropertyRunes.Any(r => r.Name is "Shock" or "Greater Shock") == true;

        private static ActiveEffect Bind(string name, Combatant source, int dc, bool holds, int turns = 0)
        {
            ActiveEffect effect = new() { Name = name, Source = source, End = turns > 0 ? EffectEnd.SourceTurnStart : EffectEnd.Never, Turns = turns, Escapable = true, Dc = dc };
            if (holds)
                effect.Conditions[Condition.Immobilized] = 1;
            return effect;
        }

        private HashSet<GridPos> BurstAround(GridPos point, int feet) => Grid.AllCells().Where(p => !Grid.IsSolid(p) && BattleGrid.DistanceFeet(point, p) <= feet && Grid.HasLineOfSight(point, p)).ToHashSet();

        // Jeden rzut przeciw wszystkim na linii 60 stóp; naturalna dwudziestka podnosi stopień tylko wobec celu
        private string Pierce(Combatant attacker, Combatant target, StrikeOption strike, StrikeResult result)
        {
            Consumable ammo = result.Ammo;
            if (result.Dealt > 0 && !target.IsOut)
                Ignite(target, "1d6", "bleed");
            HashSet<GridPos> cells = LineThrough(attacker, target.CellNearest(attacker.Position), ammo.Effect.Area.Feet);
            string text = "";
            foreach (Combatant other in _order.Where(o => o != attacker && o != target && !o.IsOut && o.IsIn(cells)).ToList())
            {
                int margin = result.Roll.Total - other.ArmorClass;
                if (margin < 0)
                    continue;
                DegreeOfSuccess degree = margin >= 10 ? DegreeOfSuccess.CriticalSuccess : DegreeOfSuccess.Success;
                int amount = Damage.Roll(strike.Weapon, attacker.DamageBonus(strike, false), degree, strike.RuneSource?.EffectiveStriking ?? 0);
                int dealt = WithoutResistance(other, ammo, () => DealDamage(attacker, other, [new DamagePart(amount, strike.DamageTypeOr(strike.Weapon.DamageType))], tags: StrikeTags(attacker, strike)));
                if (dealt > 0 && !other.IsOut)
                    Ignite(other, "1d6", "bleed");
                text += $" Pocisk przeszywa też {other.Name}: {dealt} obrażeń.";
            }
            return text;
        }

        private HashSet<GridPos> LineThrough(Combatant from, GridPos point, int feet)
        {
            GridPos start = from.CellNearest(point);
            double dx = point.X - start.X, dy = point.Y - start.Y, step = Math.Max(Math.Abs(dx), Math.Abs(dy));
            HashSet<GridPos> cells = new();
            for (int i = 1; step > 0 && i <= feet / BattleGrid.FeetPerSquare; i++)
            {
                GridPos cell = new((int)Math.Round(start.X + dx / step * i), (int)Math.Round(start.Y + dy / step * i));
                if (!Grid.InBounds(cell) || Grid.IsSolid(cell))
                    break;
                cells.Add(cell);
            }
            return cells;
        }

        // Penetrating Ammunition omija część odporności, ale tylko przy tym jednym strzale
        private static T WithoutResistance<T>(Combatant target, Consumable ammo, Func<T> action)
        {
            if (ammo?.Ammo.Rule != "line")
                return action();
            ActiveEffect opened = new() { Name = ammo.Name, End = EffectEnd.Never };
            opened.Modifiers.Add(new EffectModifier("resdown", [], ammo.Ammo.Values[0], "untyped"));
            target.AddEffect(opened);
            T result = action();
            target.RemoveEffect(opened);
            return result;
        }

        // Strzała zamienia się w żmiję: jad od razu, a sama żmija walczy po stronie strzelca przez minutę
        private string StrikeViper(Combatant attacker, Combatant target)
        {
            Statblock viper = MonsterList.ByName("Viper");
            Consumable venom = viper.Strikes.Select(a => a.Poison).First(p => p != null);
            string text = ExposeTo(attacker, target, venom, venom.Dc);
            MonsterCombatant snake = new(viper, target.Position, viper.Name, attacker.Side) { SummonedBy = attacker, Initiative = attacker.Initiative };
            if (NearestFree(target.Position, snake) is not GridPos free)
                return text;
            snake.Position = free;
            _order.Insert(_order.IndexOf(attacker) + 1, snake);
            _vipers[snake] = Round + 10;
            CombatantsChanged?.Invoke();
            return text + $" Obok pojawia się {snake.Name}.";
        }

        private readonly Dictionary<Combatant, int> _vipers = new();

        private void DismissVipers()
        {
            foreach (Combatant snake in _vipers.Where(v => v.Key.IsOut || Round >= v.Value).Select(v => v.Key).ToList())
            {
                _vipers.Remove(snake);
                Dismiss(snake);
            }
        }
    }
}
