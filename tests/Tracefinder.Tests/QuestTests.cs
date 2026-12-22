using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Tracefinder.Character;
using Tracefinder.Combat;
using Tracefinder.Gameplay;
using Tracefinder.World;
using Xunit;

namespace Tracefinder.Tests
{
    // Zlecenia, praca, skradanie i gra po zakończeniu kampanii
    public class QuestTests
    {
        private static Campaign Start(int size = 1)
        {
            Campaign c = Campaign.New(5, GameSession.ExampleCharacter());
            c.Roller = new Random(7);
            while (c.Party.Count < size)
                Assert.NotNull(c.Recruit(c.Recruits()[0]));
            return c;
        }

        private static Quest Take(Campaign c, QuestKind kind)
        {
            Quest offer = c.QuestBoard().First(q => q.Kind == kind);
            Assert.True(c.AcceptQuest(offer.Id));
            return c.Quests.Single(q => q.Id == offer.Id);
        }

        // Na wielu światach każda osada ma trzy osiągalne zlecenia
        [Fact]
        public void EveryTownOffersReachableQuests()
        {
            for (int seed = 1; seed <= 12; seed++)
            {
                Campaign c = Campaign.New(seed * 31, GameSession.ExampleCharacter());
                Dictionary<(int X, int Y), int> reachable = c.Distances((c.X, c.Y));
                foreach (Site town in c.Sites.Where(s => s.Kind == SiteKind.Town).ToList())
                {
                    c.Travel(town.X, town.Y, out _);
                    IReadOnlyList<Quest> board = c.QuestBoard();
                    Assert.Equal(3, board.Count);
                    Assert.Equal(board.Select(q => (q.Id, q.X, q.Y, string.Join(",", q.Skills))), c.QuestBoard().Select(q => (q.Id, q.X, q.Y, string.Join(",", q.Skills))));
                    foreach (Quest q in board)
                    {
                        Assert.True(reachable.ContainsKey((q.X, q.Y)));
                        Assert.Equal(q.Kind == QuestKind.Delivery, c.SiteAt(q.X, q.Y) != null);
                        Assert.NotEqual((town.X, town.Y), (q.X, q.Y));
                        Assert.Equal(q.Kind == QuestKind.Challenge ? 3 : 0, q.Skills.Distinct().Count());
                    }
                }
            }
        }

        [Fact]
        public void DeliveryPaysOnArrivalAndChangesBoard()
        {
            Campaign c = Start();
            Site home = c.CurrentSite;
            Quest quest = Take(c, QuestKind.Delivery);
            Assert.DoesNotContain(c.QuestBoard(), q => q.Id == quest.Id);
            int silver = c.Hero.Silver;
            Assert.Equal(TravelEvent.EnteredSite, c.Travel(quest.X, quest.Y, out _));
            Assert.Empty(c.Quests);
            Assert.Equal(silver + c.QuestSilver(quest), c.Hero.Silver);
            Assert.Equal(10 * Campaign.ExperienceMultiplier, c.Hero.Experience);
            Assert.Single(c.TakeNews());
            Assert.Empty(c.TakeNews());
            c.Travel(home.X, home.Y, out _);
            Assert.Equal(3, c.QuestBoard().Count);
            Assert.DoesNotContain(c.QuestBoard(), q => q.Id == quest.Id);
        }

        [Fact]
        public void AbandonedQuestReturnsToBoard()
        {
            Campaign c = Start();
            Quest quest = Take(c, QuestKind.Hunt);
            Assert.False(c.AcceptQuest(quest.Id));
            Assert.True(c.AbandonQuest(quest.Id));
            Assert.Contains(c.QuestBoard(), q => q.Id == quest.Id);
            c.Travel(quest.X, quest.Y, out _);
            Assert.Empty(c.QuestBoard());
            Assert.False(c.AcceptQuest(quest.Id));
        }

        [Fact]
        public void HuntIsFoughtAtMarkedPlace()
        {
            Campaign c = Start(2);
            Quest quest = Take(c, QuestKind.Hunt);
            Assert.Null(c.QuestPlan(quest));
            Assert.Equal(TravelEvent.EnteredQuest, c.Travel(quest.X, quest.Y, out _));
            EncounterPlan plan = c.QuestPlan(c.QuestHere);
            Assert.NotEmpty(plan.Enemies);
            Assert.NotEmpty(c.BuildEncounter(plan).Combatants.OfType<MonsterCombatant>());
            VictoryReward reward = c.ResolveVictory(plan, c.PartyLevel);
            Assert.Contains(quest.Name, reward.QuestText);
            Assert.Empty(c.Quests);
            Assert.All(c.Party, m => Assert.True(m.Experience > 0));
        }

        [Fact]
        public void ChallengeEndsAfterTwoResults()
        {
            HashSet<bool> endings = new();
            for (int seed = 0; seed < 60; seed++)
            {
                Dice.SetSeed(seed);
                Campaign c = Start();
                Quest quest = Take(c, QuestKind.Challenge);
                SkillName first = quest.Approaches.First();
                Assert.Null(c.AttemptChallenge(quest, first));
                c.Travel(quest.X, quest.Y, out _);
                int silver = c.Hero.Silver, tries = 0;
                while (c.QuestHere != null)
                {
                    SkillName skill = quest.Approaches.First();
                    Assert.NotNull(c.AttemptChallenge(quest, skill));
                    Assert.Null(c.AttemptChallenge(quest, skill));
                    tries++;
                }
                Assert.InRange(tries, 1, 3);
                bool won = quest.Successes >= 2;
                Assert.Equal(won ? silver + c.QuestSilver(quest) : silver, c.Hero.Silver);
                Assert.Equal(won ? 30 * Campaign.ExperienceMultiplier : 0, c.Hero.Experience);
                endings.Add(won);
            }
            Assert.Equal(2, endings.Count);
        }

        [Theory]
        [InlineData(1, ProficiencyRank.Trained, DegreeOfSuccess.Success, 20)]
        [InlineData(5, ProficiencyRank.Expert, DegreeOfSuccess.CriticalSuccess, 200)]
        [InlineData(12, ProficiencyRank.Master, DegreeOfSuccess.Failure, 90)]
        [InlineData(16, ProficiencyRank.Legendary, DegreeOfSuccess.Success, 4000)]
        [InlineData(20, ProficiencyRank.Legendary, DegreeOfSuccess.CriticalSuccess, 30000)]
        [InlineData(9, ProficiencyRank.Trained, DegreeOfSuccess.CriticalFailure, 0)]
        public void IncomeFollowsPlayerCoreTable(int level, ProficiencyRank rank, DegreeOfSuccess degree, int copper)
        {
            Assert.Equal(copper, Campaign.IncomeCopper(level, rank, degree));
        }

        [Fact]
        public void WorkNeedsTradeTownAndTime()
        {
            Campaign c = Start();
            c.Recruit("Mirosława");
            Assert.True(c.CanWork);
            int silver = c.Hero.Silver;
            IReadOnlyList<WorkResult> results = c.Work();
            Assert.Contains(results, r => r.Worker.Name == "Mirosława" && r.Skill == SkillName.Crafting);
            Assert.Equal(silver + results.Sum(r => r.Silver), c.Hero.Silver);
            Assert.False(c.CanWork);
            Assert.Empty(c.Work());
        }

        [Fact]
        public void SneakingAvoidsSomeAmbushes()
        {
            int Count(bool sneaking, TravelEvent wanted)
            {
                Campaign c = Start();
                Dice.SetSeed(3);
                c.Sneaking = sneaking;
                List<(int X, int Y)> wild = c.Distances((c.X, c.Y)).Keys.Where(p => c.SiteAt(p.X, p.Y) == null).Take(60).ToList();
                return Enumerable.Range(0, 1500).Count(i =>
                {
                    (int x, int y) = wild[i % wild.Count];
                    TravelEvent happened = c.Travel(x, y, out EncounterPlan ambush);
                    Assert.Equal(happened == TravelEvent.Ambush, ambush != null);
                    return happened == wanted;
                });
            }
            Assert.Equal(0, Count(false, TravelEvent.Evaded));
            Assert.True(Count(true, TravelEvent.Evaded) > 0);
            Assert.True(Count(true, TravelEvent.Ambush) > 0);
        }

        [Fact]
        public void DismissedCompanionBringsSilverOnlyOnce()
        {
            Campaign c = Start();
            c.Recruit("Lis");
            int silver = c.Hero.Silver;
            Assert.False(c.Dismiss(c.Hero.Name));
            Assert.True(c.Dismiss("Lis"));
            Assert.Single(c.Party);
            c.Recruit("Lis");
            Assert.Equal(silver, c.Hero.Silver);
        }

        [Fact]
        public void GameGoesOnAfterTheFortress()
        {
            Campaign c = Start();
            Assert.False(c.ContinueAfterEnd());
            foreach (Site site in c.Sites.Where(s => s.Kind != SiteKind.Town).OrderBy(s => s.Kind).ToList())
                c.ResolveVictory(c.SitePlan(site), c.PartyLevel);
            Assert.True(c.ContinueAfterEnd());
            Quest quest = Take(c, QuestKind.Hunt);
            c.Travel(quest.X, quest.Y, out _);
            EncounterPlan plan = c.QuestPlan(quest);
            Assert.Equal(Threat.Severe, plan.Threat);
            Assert.False(c.ResolveVictory(plan, c.PartyLevel).CampaignComplete);
        }

        [Fact]
        public void SaveKeepsQuestsAndProgress()
        {
            string file = Path.Combine(Path.GetTempPath(), "tracefinder-quests-" + Guid.NewGuid() + ".json");
            try
            {
                Campaign c = Start(2);
                Quest quest = Take(c, QuestKind.Challenge);
                Take(c, QuestKind.Delivery);
                c.Travel(quest.X, quest.Y, out _);
                for (int seed = 0; quest.Tried.Count == 0 || c.QuestHere == null; seed++)
                {
                    Dice.SetSeed(seed);
                    c.AttemptChallenge(quest, quest.Approaches.First());
                    Assert.NotNull(c.QuestHere);
                }
                c.Sneaking = true;
                CampaignRepository repository = new(file);
                repository.Save(c);
                Campaign loaded = repository.Load();
                Assert.Equal(c.Quests.Select(q => (q.Id, q.X, q.Y, q.Level, q.Successes, q.Failures, q.Tried.Count)), loaded.Quests.Select(q => (q.Id, q.X, q.Y, q.Level, q.Successes, q.Failures, q.Tried.Count)));
                Assert.Equal(quest.Id, loaded.QuestHere.Id);
                Assert.True(loaded.Sneaking);
                Assert.Equal((c.StepsSinceWork, c.QuestsDone, c.Epilogue), (loaded.StepsSinceWork, loaded.QuestsDone, loaded.Epilogue));

                // Zapis sprzed zleceń też się wczytuje
                CampaignSave old = c.ToSave() with { Quests = null, BoardRounds = null, EverRecruited = null };
                Campaign restored = Campaign.FromSave(old);
                Assert.Empty(restored.Quests);
                Assert.Equal(2, restored.Party.Count);
            }
            finally
            {
                File.Delete(file);
            }
        }
    }
}
