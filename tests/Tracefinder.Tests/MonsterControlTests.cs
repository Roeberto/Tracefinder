using System;
using System.Collections.Generic;
using System.Linq;
using Tracefinder.Character;
using Tracefinder.Combat;
using Tracefinder.Gameplay;
using Tracefinder.Items;
using Tracefinder.World;
using Xunit;

namespace Tracefinder.Tests
{
    public class MonsterControlTests
    {
        private const int Groups = 8;

        private static MonsterCombatant Monster(string name, int x = 6, int y = 5) => new(MonsterList.ByName(name) ?? throw new ArgumentException(name), new GridPos(x, y));

        private static PlayerCombatant Hero(int x, int y, int hp = 3000)
        {
            PlayerCombatant hero = ItemSetup.Hero("Fighter", 5, new GridPos(x, y), WeaponList.Longsword);
            hero.Health.SetMaxHp(hp);
            hero.Health.SetToMaxHp();
            return hero;
        }

        private static Encounter Begin(Combatant first, params Combatant[] others)
        {
            Encounter e = ItemSetup.Begin(first, others);
            e.GmPlaysMonsters = true;
            return e;
        }

        private static CombatAction Action(Encounter e, string name) => e.KnownActions(e.Current).Single(a => a.Name == name);

        [Fact]
        public void GmTakesOverMonsterTurns()
        {
            MonsterCombatant wolf = Monster("Wolf");
            PlayerCombatant hero = Hero(5, 5);
            Encounter e = ItemSetup.Begin(wolf, hero);
            Assert.True(e.IsAutomatic(wolf));
            Assert.False(e.GmHandOver().Success);
            e.GmPlaysMonsters = true;
            Assert.False(e.IsAutomatic(wolf));

            wolf.AddEffect(Panic(wolf));
            Assert.True(e.IsAutomatic(wolf));
        }

        private static ActiveEffect Panic(Combatant unit)
        {
            ActiveEffect panic = new() { Name = "Panika", Source = unit, End = EffectEnd.Never };
            panic.Conditions[Condition.Confused] = 1;
            return panic;
        }

        [Fact]
        public void HandOverLastsOneTurn()
        {
            MonsterCombatant wolf = Monster("Wolf");
            PlayerCombatant hero = Hero(5, 5);
            Encounter e = Begin(wolf, hero);
            Assert.True(e.GmHandOver().Success);
            Assert.True(e.IsAutomatic(wolf));
            EnemyAi.PlayTurn(e);
            e.EndTurn();
            Assert.Same(wolf, e.Current);
            Assert.False(e.IsAutomatic(wolf));
        }

        [Fact]
        public void SettingIsSavedWithCampaign()
        {
            Campaign campaign = Campaign.New(7, ItemSetup.Hero("Fighter", 1, new GridPos(0, 0), WeaponList.Longsword).Core);
            campaign.GmPlaysMonsters = true;
            Assert.True(Campaign.FromSave(campaign.ToSave()).GmPlaysMonsters);
        }

        [Fact]
        public void KnockdownNeedsHitAndCostsOneAction()
        {
            ItemSetup.Eventually(() =>
            {
                MonsterCombatant wolf = Monster("Wolf");
                PlayerCombatant hero = Hero(5, 5);
                Encounter e = Begin(wolf, hero);
                CombatAction knockdown = Action(e, "Knockdown");
                Assert.NotNull(e.ActionUnavailable(knockdown));
                e.Strike(hero, wolf.Strikes[0]);
                if (wolf.FollowUp.Target == null)
                    return false;
                Assert.Equal(2, wolf.Actions.MainActions);
                Assert.True(e.UseAction(knockdown).Success);
                Assert.Equal(1, wolf.Actions.MainActions);
                Assert.NotNull(e.ActionUnavailable(knockdown));
                return hero.IsProne;
            }, "wilk nie przewrócił celu");
        }

        [Fact]
        public void BreathIsAimedAndThenRecharges()
        {
            MonsterData data = MonsterList.All.First(m => MonsterList.StatblockOf(m).Bursts.Any(b => b.Effect.Area?.Shape == "cone"));
            MonsterCombatant dragon = Monster(data.Name, 4, 5);
            PlayerCombatant hero = Hero(4 + dragon.Width, 5);
            Encounter e = Begin(dragon, hero);
            MonsterBurst burst = dragon.Statblock.Bursts.First(b => b.Effect.Area?.Shape == "cone");
            CombatAction breath = Action(e, burst.Effect.Name);
            Assert.Equal(ActionTarget.Cell, breath.Target);
            Assert.Contains(hero.Position, breath.Preview(e, hero.Position));
            Assert.False(e.UseAction(breath).Success);
            Assert.Equal(3, dragon.Actions.MainActions);
            Assert.True(e.UseAction(breath, hero.Position).Success);
            Assert.Equal(3 - burst.Effect.Actions, dragon.Actions.MainActions);
            Assert.True(dragon.CooldownOf(burst) > 0);
            Assert.NotNull(e.ActionUnavailable(breath));
        }

        [Fact]
        public void PacifiedMonsterCannotUseAbilities()
        {
            MonsterCombatant python = Monster("Python");
            PlayerCombatant hero = Hero(5, 5);
            Encounter e = Begin(python, hero);
            python.Hold(hero, false);
            Assert.Null(e.ActionUnavailable(Action(e, "Constrict")));
            python.AddEffect(new ActiveEffect { Name = "Calm", Source = hero, End = EffectEnd.Never, Pacified = true });
            Assert.NotNull(e.ActionUnavailable(Action(e, "Constrict")));
        }

        [Fact]
        public void AbilityNamesAreUnique()
        {
            Encounter e = Begin(Monster("Wolf"), Hero(5, 5));
            foreach (MonsterData data in MonsterList.All)
            {
                List<string> names = e.KnownActions(Monster(data.Name)).Select(a => a.Name).ToList();
                Assert.True(names.Count == names.Distinct().Count(), $"{data.Name}: {string.Join(", ", names.GroupBy(n => n).Where(g => g.Count() > 1).Select(g => g.Key))}");
            }
        }

        public static IEnumerable<object[]> AllGroups() => Enumerable.Range(0, Groups).Select(g => new object[] { g });

        // Losowa gra każdym potworem: to, co interfejs pokazuje jako dostępne, musi się udać i kosztować tyle, ile podaje
        [Theory]
        [MemberData(nameof(AllGroups))]
        public void EveryMonsterCanBePlayedByHand(int group)
        {
            Random random = new(group);
            for (int i = group; i < MonsterList.All.Count; i += Groups)
            {
                MonsterCombatant monster = Monster(MonsterList.All[i].Name, 8, 5);
                PlayerCombatant hero = Hero(7, 5), other = Hero(12, 9);
                Encounter e = Begin(monster, hero, other);
                HashSet<string> used = new();
                for (int step = 0; step < 120 && e.State == EncounterState.InProgress; step++)
                {
                    if (e.IsAutomatic(e.Current) || e.Current != monster)
                    {
                        e.EndTurn();
                        continue;
                    }
                    List<CombatAction> open = e.KnownActions(monster).Where(a => e.ActionUnavailable(a) == null).ToList();
                    List<CombatAction> fresh = open.Where(a => a.Group == ActionGroup.Monster && !used.Contains(a.Name)).OrderBy(_ => random.Next()).ToList();
                    CombatAction chosen = null;
                    GridPos? at = null;
                    // Pola liczy się tylko dla wylosowanej akcji, bo to najwolniejsza część
                    bool Pick(CombatAction action)
                    {
                        List<GridPos> cells = action.Target == ActionTarget.None ? [monster.Position] : e.ActionCells(action);
                        if (cells.Count == 0)
                            return false;
                        chosen = action;
                        at = action.Target == ActionTarget.None ? null : cells[random.Next(cells.Count)];
                        return true;
                    }
                    if (!fresh.Any(Pick))
                    {
                        if (random.Next(2) == 0 && monster.Actions.CanStrike && monster.Strikes.Any(s => e.Strike(hero, s).Success))
                            continue;
                        if (!open.OrderBy(_ => random.Next()).Any(Pick))
                        {
                            e.EndTurn();
                            continue;
                        }
                    }
                    int before = monster.Actions.MainActions;
                    ActionResult result = e.UseAction(chosen, at);
                    Assert.True(result.Success, $"{monster.Name}, {chosen.Name}: {result.Message}");
                    if (chosen.Group == ActionGroup.Monster && e.Current == monster && !monster.IsOut)
                        Assert.True(before - chosen.Cost == monster.Actions.MainActions, $"{monster.Name}, {chosen.Name}: koszt {chosen.Cost}, było {before}, jest {monster.Actions.MainActions}");
                    used.Add(chosen.Name);
                    Assert.True(e.Combatants.Where(c => c != monster && !c.IsOut && c.SwallowedBy == null).All(c => monster.IsOut || !monster.Cells.Intersect(c.Cells).Any()), $"{monster.Name}, {chosen.Name}: stoi na innej jednostce");
                    Assert.True(monster.Cells.All(p => e.Grid.InBounds(p) && e.Grid.IsPassable(p)), $"{monster.Name}, {chosen.Name}: stoi poza mapą");
                }
                // Wszystko, co nie wymaga szczęścia w kościach ani miejsca, musiało się przydać
                foreach (CombatAction action in e.KnownActions(monster).Where(a => a.Spell != null && a.Target == ActionTarget.Cell && a.Cost <= 3))
                    Assert.True(used.Contains(action.Name) || monster.IsOut || e.State != EncounterState.InProgress, $"{monster.Name}: nieużyte {action.Name}");
            }
        }
    }
}
