using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Tracefinder.Character;
using Tracefinder.Combat;
using Tracefinder.Gameplay;
using Tracefinder.Items;
using Tracefinder.World;
using Xunit;

namespace Tracefinder.Tests
{
    // Narzędzia GM-a: starcia, zlecenia, nagrody, świat, testy i wpływ na walkę
    public class GameMasterTests
    {
        private static Campaign Start(int size = 1)
        {
            Campaign c = Campaign.New(5, GameSession.ExampleCharacter());
            c.Roller = new Random(7);
            while (c.Party.Count < size)
                Assert.NotNull(c.Recruit(c.Recruits()[0]));
            return c;
        }

        private static GmEncounter Wolves(int count = 2, GmGround ground = GmGround.Hall, int? silver = null)
        {
            return new GmEncounter { Name = "Próba", Foes = [new("Wolf", CreatureAdjustment.None, count)], Ground = ground, Silver = silver };
        }

        private static (int X, int Y) Wild(Campaign c) => c.Distances((c.X, c.Y)).Keys.First(p => c.SiteAt(p.X, p.Y) == null);

        private static Encounter Fight(Campaign c, int foes = 2)
        {
            Encounter e = c.BuildEncounter(c.GmPlan(Wolves(foes)));
            e.Start();
            return e;
        }

        // Wartości z Monster Core, AoN Rules ID 3262
        [Theory]
        [InlineData(-1, 1, 10)]
        [InlineData(0, 2, 10)]
        [InlineData(1, 2, 10)]
        [InlineData(4, 5, 15)]
        [InlineData(5, 6, 20)]
        [InlineData(20, 21, 30)]
        public void EliteFollowsMonsterCore(int level, int adjusted, int hp)
        {
            Statblock plain = MonsterList.StatblockOf(MonsterList.All.First(m => m.Level == level && m.Strikes.Count > 0));
            Statblock elite = plain.Adjusted(CreatureAdjustment.Elite);
            Assert.Equal((adjusted, plain.MaxHp + hp, plain.ArmorClass + 2, plain.Will + 2), (elite.Level, elite.MaxHp, elite.ArmorClass, elite.Will));
            Assert.Equal(plain.Strikes[0].AttackBonus + 2, elite.Strikes[0].AttackBonus);
            Assert.Equal(plain.Strikes[0].DamageBonus + 2, elite.Strikes[0].DamageBonus);
            Assert.Same(plain, plain.Adjusted(CreatureAdjustment.None));
            Assert.NotEqual(plain, plain with { });
        }

        [Theory]
        [InlineData(1, -1, 10)]
        [InlineData(3, 2, 15)]
        [InlineData(6, 5, 20)]
        [InlineData(21, 20, 30)]
        public void WeakFollowsMonsterCore(int level, int adjusted, int hp)
        {
            Statblock plain = MonsterList.StatblockOf(MonsterList.All.First(m => m.Level == level && m.MaxHp > hp));
            Statblock weak = plain.Adjusted(CreatureAdjustment.Weak);
            Assert.Equal((adjusted, plain.MaxHp - hp, plain.ArmorClass - 2), (weak.Level, weak.MaxHp, weak.ArmorClass));
        }

        [Fact]
        public void RatingUsesBudgetOfParty()
        {
            Campaign c = Start(4);
            string first = Campaign.GmBestiary.First(m => m.Level == 1).Name;
            EncounterRating Rate(int count) => c.RateEncounter([new GmFoe(first, CreatureAdjustment.None, count)]);
            Assert.Equal(new EncounterRating(40, null, false), Rate(1));
            Assert.Equal(new EncounterRating(80, Threat.Moderate, false), Rate(2));
            Assert.Equal(new EncounterRating(120, Threat.Severe, false), Rate(3));
            Assert.Equal(new EncounterRating(160, Threat.Extreme, false), Rate(4));
            Assert.True(Rate(5).BeyondExtreme);
        }

        [Fact]
        public void EncounterNeedsNameAndKnownFoes()
        {
            Campaign c = Start();
            Assert.NotNull(c.SaveGmEncounter(new GmEncounter { Name = " ", Foes = [new("Wolf")] }));
            Assert.NotNull(c.SaveGmEncounter(new GmEncounter { Name = "a", Foes = [new("Nikt")] }));
            Assert.NotNull(c.SaveGmEncounter(Wolves(Campaign.MaxGmFoes + 1)));
            Assert.Null(c.SaveGmEncounter(Wolves(1)));
            Assert.Null(c.SaveGmEncounter(Wolves(3)));
            Assert.Equal(3, Assert.Single(c.GmEncounters).Foes[0].Count);
            Assert.True(c.RemoveGmEncounter("Próba"));
        }

        // Dwunastu wrogów, także ogromnych, stoi osobno i na wolnych polach na każdym terenie
        [Theory]
        [InlineData("Wolf")]
        [InlineData("Tyrannosaurus")]
        public void CrowdFitsOnEveryGround(string foe)
        {
            Campaign c = Start(4);
            foreach (GmGround ground in Enum.GetValues<GmGround>())
            {
                EncounterPlan plan = c.GmPlan(new GmEncounter { Name = "Tłum", Foes = [new(foe, CreatureAdjustment.Elite, Campaign.MaxGmFoes)], Ground = ground });
                Encounter e = c.BuildEncounter(plan);
                Assert.Equal(Campaign.MaxGmFoes + 4, e.Combatants.Count);
                List<GridPos> cells = e.Combatants.SelectMany(u => u.Cells).ToList();
                Assert.Equal(cells.Count, cells.Distinct().Count());
                Assert.All(cells, p => Assert.True(e.Grid.IsPassable(p)));
            }
        }

        [Fact]
        public void PlannedSilverReplacesTreasure()
        {
            Campaign c = Start();
            Assert.Equal(123, c.ResolveVictory(c.GmPlan(Wolves(silver: 123)), 1).Silver);
            Assert.Equal(0, c.ResolveVictory(c.GmPlan(Wolves(silver: 0)), 1).Silver);
            Assert.True(c.ResolveVictory(c.GmPlan(Wolves()), 1).Silver > 0);
        }

        [Fact]
        public void GmHuntUsesGivenFoesAndRewards()
        {
            Campaign c = Start();
            (int x, int y) = Wild(c);
            Quest quest = new()
            {
                Id = c.NextGmQuestId(), FromGm = true, Kind = QuestKind.Hunt, Title = "Moje", X = x, Y = y, Level = 1,
                Silver = 77, Experience = 1050, HeroPoint = true, Item = ItemCatalog.Consumables[0].Name, Encounter = Wolves(2, silver: 0)
            };
            Assert.Null(c.AddGmQuest(quest));
            Assert.NotNull(c.AddGmQuest(quest));
            Assert.Equal(TravelEvent.EnteredQuest, c.Travel(x, y, out _));
            EncounterPlan plan = c.QuestPlan(c.QuestHere);
            Assert.All(plan.Enemies, e => Assert.Equal("Wolf", e.Name));
            int silver = c.Hero.Silver, had = c.Hero.CountOf(ItemCatalog.Consumables[0]);
            c.Roller = new Random(1);
            VictoryReward reward = c.ResolveVictory(plan, 1);
            Assert.Equal(silver + 77, c.Hero.Silver);
            Assert.Equal((2, 50), (c.Hero.Level, c.Hero.Experience));
            Assert.True(c.Hero.CountOf(ItemCatalog.Consumables[0]) > had);
            Assert.Contains("Moje", reward.QuestText);
            Assert.Empty(c.Quests);
        }

        [Fact]
        public void PostedQuestWaitsOnBoardAndReturnsWhenAbandoned()
        {
            Campaign c = Start();
            (int x, int y) = Wild(c);
            int before = c.QuestBoard().Count;
            Quest quest = new() { Id = c.NextGmQuestId(), FromGm = true, Kind = QuestKind.Challenge, Town = c.CurrentSite.Name, X = x, Y = y, Level = 1, Dc = 1, Skills = [SkillName.Athletics, SkillName.Nature] };
            Assert.Null(c.AddGmQuest(quest));
            Assert.Empty(c.Quests);
            Assert.Equal(before + 1, c.QuestBoard().Count);
            Assert.True(c.AcceptQuest(quest.Id));
            Assert.Equal(before, c.QuestBoard().Count);
            Assert.True(c.AbandonQuest(quest.Id));
            Assert.True(c.AcceptQuest(quest.Id));
            c.Travel(x, y, out _);
            Assert.NotNull(c.AttemptChallenge(quest, SkillName.Athletics));
            if (c.QuestHere != null)
                c.AttemptChallenge(quest, SkillName.Nature);
            Assert.Equal(1, c.QuestsDone);
            Assert.Empty(c.PostedQuests);
        }

        [Fact]
        public void BadGmQuestsAreRefused()
        {
            Campaign c = Start();
            (int x, int y) = Wild(c);
            Site lair = c.Sites.First(s => s.Kind == SiteKind.Lair);
            Quest Make(QuestKind kind, int px, int py, params SkillName[] skills) => new() { Id = "gm/x", FromGm = true, Kind = kind, X = px, Y = py, Level = 1, Skills = skills.ToList() };
            Assert.NotNull(c.AddGmQuest(Make(QuestKind.Delivery, x, y)));
            Assert.NotNull(c.AddGmQuest(Make(QuestKind.Hunt, lair.X, lair.Y)));
            Assert.NotNull(c.AddGmQuest(Make(QuestKind.Hunt, -1, 0)));
            Assert.NotNull(c.AddGmQuest(Make(QuestKind.Challenge, x, y, SkillName.Arcana)));
            Assert.Null(c.AddGmQuest(Make(QuestKind.Hunt, x, y)));
            Assert.True(c.RemoveGmQuest("gm/x"));
        }

        [Fact]
        public void FinishedByGmPaysReward()
        {
            Campaign c = Start();
            (int x, int y) = Wild(c);
            Quest quest = new() { Id = "gm/1", FromGm = true, Kind = QuestKind.Hunt, X = x, Y = y, Level = 1, Silver = 5, Experience = 40 };
            c.AddGmQuest(quest);
            int silver = c.Hero.Silver;
            Assert.Null(c.GmFinishQuest("gm/9"));
            Assert.NotNull(c.GmFinishQuest("gm/1"));
            Assert.Equal((silver + 5, 40), (c.Hero.Silver, c.Hero.Experience));
        }

        [Fact]
        public void GrantsChangeParty()
        {
            Campaign c = Start(2);
            CharacterCore friend = c.Party[1];
            Assert.Equal(1, c.GmExperience(null, 1200));
            Assert.All(c.Party, m => Assert.Equal((2, 200), (m.Level, m.Experience)));
            Assert.Equal(0, c.GmExperience(friend, 100));
            Assert.Equal((200, 300), (c.Hero.Experience, friend.Experience));
            c.GmSilver(-1000000);
            Assert.Equal(0, friend.Silver);

            Campaign.GmHeroPoints(friend, 9);
            Assert.Equal(HealthTracker.MaxHeroPoints, friend.Health.HeroPoints);
            Campaign.GmHurt(friend, 9999);
            Assert.Equal(1, friend.Health.CurrentHp);
            friend.Health.TakeDamage(9999);
            friend.Health.Restore(0, HealthTracker.MaxDying, 0, 0);
            Assert.True(friend.Health.IsDead);
            Campaign.GmHeal(friend, 5);
            Assert.Equal((5, false), (friend.Health.CurrentHp, friend.Health.IsDead));
            Campaign.GmWounded(friend, 2);
            Assert.Equal(2, friend.Health.Wounded);
        }

        [Fact]
        public void EveryItemKindCanBeGiven()
        {
            CharacterCore hero = Start().Hero;
            Assert.All(ItemCatalog.Consumables, i => Assert.NotNull(Campaign.GmGive(hero, "consumable:" + i.Name, 2)));
            Assert.All(WeaponList.All, w => Assert.NotNull(Campaign.GmGive(hero, "weapon:" + w.Name)));
            Assert.All(ShopCatalog.Armors.Where(a => !hero.OwnedArmors.Contains(a)).ToList(), a => Assert.NotNull(Campaign.GmGive(hero, "armor:" + a.Name)));
            Assert.All(ShopCatalog.Shields.Where(s => s != hero.Shield).ToList(), s => Assert.NotNull(Campaign.GmGive(hero, "shield:" + s.Name)));
            Assert.NotNull(Campaign.GmGive(hero, "worn:" + ItemCatalog.File.Worn[0].Name));
            Assert.Null(Campaign.GmGive(hero, "worn:" + ItemCatalog.File.Worn[0].Name));
            Assert.NotNull(Campaign.GmGive(hero, "scroll:" + new SpellItem(SpellList.Fireball, 3).Key));
            Assert.Null(Campaign.GmGive(hero, "weapon:Nic"));
            Assert.Null(Campaign.GmGive(hero, "Nic"));
        }

        [Fact]
        public void WorldObeysGm()
        {
            Campaign c = Start();
            c.AmbushesOff = true;
            List<(int X, int Y)> wild = c.Distances((c.X, c.Y)).Keys.Where(p => c.SiteAt(p.X, p.Y) == null).Take(50).ToList();
            for (int i = 0; i < 1000; i++)
            {
                (int x, int y) = wild[i % wild.Count];
                Assert.Equal(TravelEvent.None, c.Travel(x, y, out _));
            }
            for (int i = 0; i < 50; i++)
                Assert.Null(c.Camp());
            Assert.NotEmpty(c.GmAmbush().Enemies);

            foreach (Site lair in c.Sites.Where(s => s.Kind == SiteKind.Lair).ToList())
                Assert.True(c.GmSetCleared(lair, true));
            Assert.True(c.FortressOpen);
            Assert.True(c.GmSetCleared(c.Sites.First(s => s.Kind == SiteKind.Lair), false));
            Assert.False(c.FortressOpen);
            Assert.False(c.GmSetCleared(c.Sites.First(s => s.Kind == SiteKind.Fortress), true));
            Assert.False(c.GmMoveParty(-1, -1));
            Assert.True(c.GmMoveParty(c.StartTown.X, c.StartTown.Y));
            Assert.Equal(c.StartTown, c.CurrentSite);
        }

        [Fact]
        public void CheckRollsForChosenOrAll()
        {
            Campaign c = Start(3);
            Assert.Equal(3, c.GmCheck(null, GmStat.Perception, default, 15).Count);
            GmCheckResult one = Assert.Single(c.GmCheck(c.Hero, GmStat.Skill, SkillName.Athletics, 15));
            Assert.Equal(c.SkillBonusOf(c.Hero, SkillName.Athletics), one.Bonus);
            Assert.Equal(one.Roll.Natural + one.Bonus, one.Roll.Total);
        }

        [Fact]
        public void SaveKeepsGmWork()
        {
            string file = Path.Combine(Path.GetTempPath(), "tracefinder-gm-" + Guid.NewGuid() + ".json");
            try
            {
                Campaign c = Start();
                (int x, int y) = Wild(c);
                c.SaveGmEncounter(Wolves(3, GmGround.Keep, 50));
                c.AddGmQuest(new Quest { Id = "gm/1", FromGm = true, Kind = QuestKind.Hunt, Title = "T", Text = "Opis", Town = c.CurrentSite.Name, X = x, Y = y, Level = 3, Silver = 9, Encounter = Wolves(1) });
                c.AmbushesOff = true;
                CampaignRepository repository = new(file);
                repository.Save(c);
                Campaign loaded = repository.Load();
                GmEncounter encounter = Assert.Single(loaded.GmEncounters);
                Assert.Equal((GmGround.Keep, 50, new GmFoe("Wolf", CreatureAdjustment.None, 3)), (encounter.Ground, encounter.Silver, encounter.Foes[0]));
                Quest quest = Assert.Single(loaded.PostedQuests);
                Assert.Equal(("T", "Opis", 9, "Wolf"), (quest.Title, quest.Text, quest.Silver, quest.Encounter.Foes[0].Name));
                Assert.True(loaded.AmbushesOff);
            }
            finally
            {
                File.Delete(file);
            }
        }

        // ---------- walka ----------

        [Fact]
        public void HurtingAndHealingWorkForBothSides()
        {
            Campaign c = Start(2);
            Encounter e = Fight(c);
            Combatant wolf = e.Combatants.First(u => u.Side == Side.Enemies);
            Combatant hero = e.Combatants.First(u => u.Side == Side.Party);
            int hp = hero.Health.CurrentHp;
            Assert.True(e.GmHurt(hero, 3).Success);
            Assert.Equal(hp - 3, hero.Health.CurrentHp);
            Assert.True(e.GmHeal(hero, 1).Success);
            Assert.True(e.GmHurt(wolf, 999).Success);
            Assert.True(wolf.IsOut);
            Assert.False(e.GmHurt(wolf, 1).Success);
            Assert.True(e.GmHeal(wolf, 5).Success);
            Assert.Equal((5, false), (wolf.Health.CurrentHp, wolf.IsOut));
            Assert.Equal(EncounterState.InProgress, e.State);
        }

        // Kto padł w swojej turze, oddaje ją następnemu, a padnięcie ostatniego kończy walkę
        [Fact]
        public void KillingActiveUnitPassesTurn()
        {
            Encounter e = Fight(Start(2), 3);
            while (e.State == EncounterState.InProgress && e.Combatants.Any(u => u.Side == Side.Enemies && !u.IsOut))
            {
                Combatant before = e.Current;
                if (before.Side == Side.Party)
                {
                    e.EndTurn();
                    continue;
                }
                e.GmHurt(before, 999);
                Assert.NotEqual(before, e.Current);
            }
            Assert.Equal(Side.Party, e.Winner);
        }

        [Fact]
        public void EveryConditionGoesOnAndOff()
        {
            foreach (Condition condition in Encounter.GmConditions)
            {
                Encounter e = Fight(Start(2));
                Combatant hero = e.Combatants.First(u => u is PlayerCombatant);
                bool Active() => condition == Condition.Prone ? hero.IsProne : hero.Has(condition);
                int limit = hero.Health.DyingLimit;
                Assert.True(e.GmSetCondition(hero, condition, 2).Success, condition.ToString());
                Assert.True(Active(), condition.ToString());
                Assert.True(e.GmSetCondition(hero, condition, 0).Success, condition.ToString());
                Assert.False(Active(), condition.ToString());
                Assert.False(e.GmSetCondition(hero, condition, 0).Success);
                Assert.Equal(limit, hero.Health.DyingLimit);
            }
            Encounter fight = Fight(Start());
            Assert.False(fight.GmSetCondition(fight.Combatants[0], Condition.Grabbed, 1).Success);
        }

        [Fact]
        public void ConditionValueCanBeLowered()
        {
            Encounter e = Fight(Start());
            Combatant hero = e.Combatants.First(u => u is PlayerCombatant);
            e.GmSetCondition(hero, Condition.Doomed, 3);
            e.GmSetCondition(hero, Condition.Doomed, 1);
            Assert.Equal((1, HealthTracker.MaxDying - 1), (hero.ConditionValue(Condition.Doomed), hero.Health.DyingLimit));
        }

        // Posiłki i odejścia nie gubią kolejki: każdy działa dokładnie raz na rundę
        [Fact]
        public void ReinforcementsJoinAndLeave()
        {
            for (int seed = 0; seed < 40; seed++)
            {
                Dice.SetSeed(seed);
                Encounter e = Fight(Start(2));
                Combatant acting = e.Current;
                Assert.True(e.GmAdd(MonsterList.ByName("Tyrannosaurus"), Side.Enemies).Success);
                Assert.True(e.GmAdd(MonsterList.ByName("Wolf"), Side.Party).Success);
                Assert.Equal(acting, e.Current);
                Assert.True(e.Combatants.First(u => u.Name == "Tyrannosaurus").Position.X > e.Grid.Width / 2);
                List<GridPos> cells = e.Combatants.SelectMany(u => u.Cells).ToList();
                Assert.Equal(cells.Count, cells.Distinct().Count());
                Assert.Equal(e.Combatants.Count, e.Combatants.Select(u => u.Name).Distinct().Count());

                e.EndTurn();
                while (e.Current != e.Combatants[0])
                    e.EndTurn();
                HashSet<Combatant> acted = new();
                int round = e.Round;
                while (e.Round == round)
                {
                    Assert.True(acted.Add(e.Current));
                    e.EndTurn();
                }
                Assert.Equal(e.Combatants.Count, acted.Count);

                foreach (Combatant foe in e.Combatants.Where(u => u.Side == Side.Enemies).ToList())
                {
                    Assert.True(e.GmRemove(foe).Success);
                    Assert.DoesNotContain(foe, e.Combatants);
                }
                Assert.Equal((Side.Party, 0), (e.Winner, e.ExperienceAwarded));
            }
        }

        [Fact]
        public void MovingChecksRoom()
        {
            Encounter e = Fight(Start(2));
            Combatant hero = e.Combatants.First(u => u is PlayerCombatant), wolf = e.Combatants.First(u => u.Side == Side.Enemies);
            Assert.False(e.GmMove(hero, wolf.Position).Success);
            GridPos free = e.Grid.AllCells().First(p => e.Grid.IsPassable(p) && e.UnitAt(p) == null);
            Assert.True(e.GmMove(hero, free).Success);
            Assert.Equal(free, hero.Position);
        }

        [Fact]
        public void EndingFightPaysExperience()
        {
            Campaign c = Start();
            Encounter e = Fight(c);
            Assert.True(e.GmEndFight().Success);
            Assert.Equal((Side.Party, EncounterState.Finished), (e.Winner, e.State));
            Assert.True(c.Hero.Experience > 0 || c.Hero.Level > 1);
            Assert.False(e.GmEndFight().Success);
            Assert.False(e.GmHurt(e.Combatants[0], 1).Success);
        }
    }
}
