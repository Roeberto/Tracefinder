using System;
using System.Collections.Generic;
using System.Linq;
using Tracefinder.Character;
using Tracefinder.Combat;
using Tracefinder.Gameplay;
using Tracefinder.Items;

namespace Tracefinder.Tests
{
    // Rozsądny gracz w walce: leczy rannych, dobija najsłabszych, flankuje, liczy opłacalność zaklęć i nie marnuje trzeciej akcji.
    // Bez tego pomiary trudności zaniżałyby siłę bohaterów.
    public static class HeroTactics
    {
        private static readonly string[] Openers = ["Rage", "Hunt Prey", "Devise a Stratagem"];
        private static readonly string[] FirstAttacks = ["Flurry of Blows", "Twin Takedown", "Hunted Shot", "Double Slice", "Slam Down", "Intimidating Strike", "Snagging Strike"];
        private static readonly string[] Finishers = ["Bleeding Finisher", "Stunning Finisher", "Confident Finisher"];

        public static void PlayTurn(Encounter e, PlayerCombatant hero)
        {
            for (int i = 0; i < 12 && e.Current == hero && e.State == EncounterState.InProgress && hero.Actions.CanDoAnything; i++)
            {
                if (!Act(e, hero))
                    break;
            }
            if (e.Current == hero && e.State == EncounterState.InProgress)
                e.EndTurn();
        }

        private static bool Act(Encounter e, PlayerCombatant hero)
        {
            if (hero.IsPacified || hero.IsRestrained || hero.Has(Condition.Fleeing) || !hero.Actions.CanUseMainAction(1))
                return EnemyAi.TakeAction(e);
            if (hero.IsProne && !hero.IsHeld)
                return e.Stand().Success;
            if (Rescue(e, hero))
                return true;

            List<Combatant> foes = e.Combatants.Where(c => e.CanAttack(hero, c)).ToList();
            if (foes.Count == 0)
                return EnemyAi.TakeAction(e);
            if (Openers.Any(name => UseOn(e, hero, name, foes)))
                return true;

            (StrikeOption strike, Combatant target) = BestStrike(e, hero, foes);
            double strikeValue = target == null ? 0 : Math.Min(Encounter.ExpectedDamage(hero, target, strike, false), target.Health.CurrentHp);
            if (hero.Actions.CanUseMainAction(2) && Cast(e, hero, foes, strikeValue * 1.6))
                return true;

            if (target != null)
            {
                if (hero.HasPanache && Finishers.Any(name => UseAt(e, name, target)))
                    return true;
                bool melee = strike.Weapon.Kind == WeaponKind.Melee;
                if (hero.Actions.AttacksThisTurn == 0)
                {
                    // Łotrzyk bez flankowania najpierw zwodzi
                    if (melee && hero.ClassStats.Name == "Rogue" && !target.IsOffGuard && !Flanked(e, hero, hero.Position, target) && !hero.Memory.UsedThisTurn.Contains("Feint") && UseAt(e, "Feint", target))
                        return true;
                    if (FirstAttacks.Any(name => UseAt(e, name, target)))
                        return true;
                }
                // Od trzeciego ataku lepiej się osłonić, zastraszyć albo cofnąć
                if (hero.Actions.AttacksThisTurn < 2)
                    return e.Strike(target, strike).Success;
                if (Defend(e, hero, target))
                    return true;
                return e.Strike(target, strike).Success;
            }

            if (hero.Actions.CanUseMainAction(2) && foes.OrderBy(f => f.Health.CurrentHp).Any(f => UseAt(e, "Sudden Charge", f)))
                return true;
            if (Spellcasting.IsCaster(hero.ClassStats) && foes.Any(f => BattleGrid.DistanceFeet(f.Position, hero.Position) <= 40))
                return Defend(e, hero, foes.OrderBy(f => BattleGrid.DistanceFeet(f.Position, hero.Position)).First());
            return Approach(e, hero, foes) || EnemyAi.TakeAction(e);
        }

        // Pomoc: najpierw powaleni, potem ciężko ranni, na końcu mikstura dla siebie
        private static bool Rescue(Encounter e, PlayerCombatant hero)
        {
            List<Combatant> hurt = e.Combatants.Where(c => c.Side == hero.Side && !c.Health.IsDead && (c.IsOut || c.Health.CurrentHp < c.Health.MaxHp * 0.45))
                .OrderBy(c => c.IsOut ? 0 : 1).ThenBy(c => (double)c.Health.CurrentHp / c.Health.MaxHp).ToList();
            if (hurt.Count == 0)
                return false;
            foreach (Combatant patient in hurt)
            {
                foreach (Spell spell in Spellcasting.Castable(hero.Core, hero.ClassStats).Where(s => s.Heals && s.WorksInCombat && hero.Core.CastingRank(s, hero.ClassStats) > 0))
                {
                    int actions = Math.Min(spell.MaxActions, 2);
                    if (hero.Actions.CanUseMainAction(actions) && actions >= spell.MinActions && e.SpellTargetRefusal(spell, patient, null, actions) == null && e.CastSpell(spell, patient, null, actions).Success)
                        return true;
                }
            }
            if (hero.Health.CurrentHp >= hero.Health.MaxHp * 0.45)
                return false;
            Consumable potion = ShopCatalog.Potions.LastOrDefault(p => hero.Core.Potions.GetValueOrDefault(p.Name) > 0);
            return potion != null && e.DrinkPotion(potion).Success;
        }

        // Dobija tego, kogo zabije najszybciej
        private static (StrikeOption, Combatant) BestStrike(Encounter e, PlayerCombatant hero, List<Combatant> foes)
        {
            return foes.SelectMany(f => hero.Strikes.Where(s => (s.Carried == null || s.Weapon.Kind != WeaponKind.Ranged || s.Carried.CanFire) && e.StrikeReach(hero, f, s) is { Refusal: null, Thrown: false })
                    .Select(s => (Strike: s, Foe: f, Turns: f.Health.CurrentHp / Encounter.ExpectedDamage(hero, f, s, false))))
                .OrderBy(o => o.Turns).Select(o => (o.Strike, o.Foe)).FirstOrDefault();
        }

        private static bool Cast(Encounter e, PlayerCombatant hero, List<Combatant> foes, double worthMoreThan)
        {
            double danger = foes.Sum(f => f.Health.CurrentHp) / Math.Max(1.0, hero.Health.MaxHp);
            Spell best = null;
            GridPos aim = default;
            foreach (Spell spell in Spellcasting.Castable(hero.Core, hero.ClassStats).Where(s => s.IsHostile && s.WorksInCombat && !s.Heals && hero.Actions.CanUseMainAction(s.Actions)))
            {
                int rank = hero.Core.CastingRank(spell, hero.ClassStats);
                double average = rank > 0 ? Spellcasting.AverageDamage(spell, rank) : 0;
                if (average <= 0)
                    continue;
                bool area = spell.AreaAt(rank, spell.Actions) != null;
                foreach (GridPos point in foes.Select(f => f.Position).Append(hero.Position).Distinct())
                {
                    Combatant aimed = foes.FirstOrDefault(f => f.Position == point);
                    if (area ? e.SpellPointRefusal(spell, point, rank) != null && Encounter.NeedsTarget(spell, rank, spell.Actions) : aimed == null || e.SpellTargetRefusal(spell, aimed, rank) != null)
                        continue;
                    double value = 0;
                    HashSet<GridPos> cells = area ? e.SpellCells(spell, point, rank, spell.Actions) : [point];
                    foreach (Combatant unit in e.Combatants.Where(c => !c.IsOut && cells.Contains(c.Position)))
                    {
                        if (unit == hero && spell.AreaAt(rank, spell.Actions) is { Shape: "emanation" })
                            continue;
                        double dealt = Math.Min(average * Chance(hero, spell, unit), unit.Health.CurrentHp);
                        value += unit.Side == hero.Side ? -2 * dealt : dealt;
                    }
                    // Sloty oszczędza na groźniejsze starcia
                    if (!spell.IsCantrip && danger < 1)
                        value *= 0.6;
                    if (value > worthMoreThan)
                        (best, aim, worthMoreThan) = (spell, point, value);
                }
            }
            return best != null && e.CastSpellAt(best, aim).Success;
        }

        // Średni mnożnik obrażeń
        private static double Chance(PlayerCombatant hero, Spell spell, Combatant target)
        {
            if (spell.HasSave && Enum.TryParse(spell.SaveName, true, out SaveType save))
            {
                double fail = Math.Clamp((hero.SpellDc - 1 - target.SaveBonus(save, "magic")) / 20.0, 0.05, 0.95);
                double criticalFail = Math.Clamp((hero.SpellDc - 10 - target.SaveBonus(save, "magic")) / 20.0, 0.05, 0.95);
                double criticalSuccess = Math.Clamp((11 - hero.SpellDc + target.SaveBonus(save, "magic")) / 20.0, 0.05, 0.95);
                return fail + criticalFail + (1 - fail - criticalSuccess) * 0.5;
            }
            if (spell.Attack == 0)
                return 1;
            double hit = Math.Clamp((21 + hero.SpellAttack - target.ArmorClass) / 20.0, 0.05, 0.95);
            return hit + Math.Clamp((11 + hero.SpellAttack - target.ArmorClass) / 20.0, 0.05, 0.95);
        }

        private static bool Defend(Encounter e, PlayerCombatant hero, Combatant foe)
        {
            if (hero.HasShield && !hero.ShieldRaised && e.RaiseShield().Success)
                return true;
            if (hero.Core.GetSkillRank(SkillName.Intimidation, hero.ClassStats) != ProficiencyRank.Untrained && !hero.Memory.UsedThisTurn.Contains("Demoralize") && UseAt(e, "Demoralize", foe))
                return true;
            int distance = BattleGrid.DistanceFeet(hero.Position, foe.Position);
            // Rzucający trzyma się z dala, a walczący wręcz zostaje
            if (!Spellcasting.IsCaster(hero.ClassStats) || distance > 25)
                return false;
            if (distance <= 5)
                return e.StepTargets().Where(p => BattleGrid.DistanceFeet(p, foe.Position) > distance).Take(1).Any(p => e.Step(p).Success);
            GridPos away = e.StrideTargets().Keys.OrderByDescending(p => Math.Min(BattleGrid.DistanceFeet(p, foe.Position), 30)).FirstOrDefault(hero.Position);
            return BattleGrid.DistanceFeet(away, foe.Position) > distance && e.Stride(away).Success;
        }

        // Podejście do najsłabszego wroga w zasięgu ruchu, najlepiej na pole, z którego się flankuje
        private static bool Approach(Encounter e, PlayerCombatant hero, List<Combatant> foes)
        {
            if (hero.CannotMove || hero.Strikes.All(s => s.Weapon.Kind == WeaponKind.Ranged))
                return false;
            Dictionary<GridPos, int> reachable = e.StrideTargets();
            var spots = foes.SelectMany(f => reachable.Where(p => BattleGrid.DistanceFeet(p.Key, f.Position) <= 5).Select(p => (p.Key, p.Value, Foe: f)));
            (GridPos cell, _, Combatant foe) = spots.OrderBy(s => s.Foe.Health.CurrentHp).ThenByDescending(s => Flanked(e, hero, s.Key, s.Foe)).ThenBy(s => s.Value).FirstOrDefault();
            return foe != null && e.Stride(cell).Success;
        }

        private static bool Flanked(Encounter e, Combatant hero, GridPos from, Combatant foe)
        {
            GridPos opposite = new(2 * foe.Position.X - from.X, 2 * foe.Position.Y - from.Y);
            return e.Combatants.Any(c => c.Side == hero.Side && c != hero && !c.IsOut && c.Position == opposite);
        }

        private static bool UseAt(Encounter e, string name, Combatant target)
        {
            CombatAction action = Encounter.ActionNamed(name);
            return action.Target == ActionTarget.None
                ? e.ActionUnavailable(action) == null && e.UseAction(action).Success
                : e.ActionRefusal(action, target.Position) == null && e.UseAction(action, target.Position).Success;
        }

        private static bool UseOn(Encounter e, PlayerCombatant hero, string name, List<Combatant> foes)
        {
            if (hero.Memory.UsedThisTurn.Contains(name) || name == "Hunt Prey" && hero.Memory.Prey is { IsOut: false })
                return false;
            return UseAt(e, name, foes.OrderBy(f => BattleGrid.DistanceFeet(f.Position, hero.Position)).First());
        }
    }
}
