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
using Xunit.Abstractions;

namespace Tracefinder.Tests
{
    public class PartyTests
    {
        private readonly ITestOutputHelper _output;

        public PartyTests(ITestOutputHelper output)
        {
            _output = output;
        }

        private static Campaign WithParty(int size)
        {
            Campaign c = Campaign.New(5, GameSession.ExampleCharacter());
            while (c.Party.Count < size)
                Assert.NotNull(c.Recruit(c.Recruits()[0]));
            return c;
        }

        private static EncounterPlan EmptyPlan => new(new List<Statblock>(), Threat.Low, null);

        private static void Kill(CharacterCore member)
        {
            member.Health.Restore(0, HealthTracker.MaxDying, 0, 0);
        }

        private static (int Hp, int Dying, int Wounded, int HeroPoints) State(CharacterCore m)
        {
            return (m.Health.CurrentHp, m.Health.Dying, m.Health.Wounded, m.Health.HeroPoints);
        }

        [Fact]
        public void RecruitingFillsPartyUpToFourOnlyInTown()
        {
            Campaign c = WithParty(4);
            Assert.Equal(4, c.Party.Select(m => m.Name).Distinct().Count());
            Assert.Empty(c.Recruits());
            Assert.Null(c.Recruit("Lis"));

            Campaign outside = WithParty(1);
            Assert.Null(outside.Recruit("Nieznany"));
            (int X, int Y) wild = outside.Distances((outside.X, outside.Y)).Keys.First(p => outside.SiteAt(p.X, p.Y) == null);
            outside.Travel(wild.X, wild.Y, out _);
            Assert.Empty(outside.Recruits());
        }

        [Fact]
        public void CompanionsAreCompleteCharactersAtPartyLevel()
        {
            foreach (string name in Companions.Names)
            {
                CharacterCore c = Companions.Create(name, 5);
                Assert.Equal(5, c.Level);
                Assert.NotNull(c.Background);
                Assert.NotNull(c.EquippedWeapon);
                Assert.Single(c.Feats);
                Assert.Equal(c.Health.MaxHp, c.Health.CurrentHp);
            }
        }

        [Fact]
        public void PartySharesPurseAlsoAfterLoading()
        {
            string dir = Path.Combine(Path.GetTempPath(), "tracefinder-tests-" + Guid.NewGuid());
            try
            {
                Campaign c = WithParty(3);
                c.Party[2].Silver -= 10;
                Assert.Equal(c.Hero.Silver, c.Party[1].Silver);
                Kill(c.Party[1]);

                CampaignRepository repo = new(Path.Combine(dir, "campaign.json"));
                repo.Save(c);
                Campaign loaded = repo.Load();
                Assert.Equal(c.Party.Select(m => m.Name), loaded.Party.Select(m => m.Name));
                Assert.Equal(c.Hero.Silver, loaded.Hero.Silver);
                Assert.True(loaded.Party[1].Health.IsDead);
                loaded.Party[1].Silver -= 7;
                Assert.Equal(c.Hero.Silver - 7, loaded.Hero.Silver);
            }
            finally
            {
                if (Directory.Exists(dir))
                    Directory.Delete(dir, true);
            }
        }

        [Fact]
        public void OldSaveWithoutCompanionsLoadsAsSoloHero()
        {
            CampaignSave old = WithParty(1).ToSave() with { Companions = null };
            Assert.Single(Campaign.FromSave(old).Party);
        }

        [Fact]
        public void WholePartyFightsOnSeparateSquares()
        {
            Campaign c = WithParty(4);
            Encounter e = c.BuildEncounter(EmptyPlan);
            Assert.Equal(4, e.Combatants.Select(u => u.Position).Distinct().Count());
            Assert.True(e.ExperienceMultiplier < Campaign.ExperienceMultiplier);
        }

        // Skład dla samotnego bohatera to stary balans kampanii, więc budżet sprawdzamy od dwóch osób
        [Theory]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(4)]
        public void SitePlansStayNearBudgetForPartySize(int size)
        {
            Campaign c = WithParty(size);
            foreach (Site site in c.Sites.Where(s => s.Kind != SiteKind.Town))
            {
                EncounterPlan plan = c.SitePlan(site);
                int xp = plan.Enemies.Sum(m => Rewards.ExperienceFor(site.Level + 1, m.Level));
                int budget = Rewards.Budget(plan.Threat, size);
                Assert.InRange(xp, budget - 20, budget + 20);
                Assert.InRange(plan.Enemies.Count, 2, 4);
            }
        }

        [Fact]
        public void FallenCompanionSkipsFightsUntilTownRest()
        {
            Campaign c = WithParty(2);
            Kill(c.Party[1]);
            Assert.Single(c.BuildEncounter(EmptyPlan).Combatants);
            c.Roller = new Random(1);
            bool rested = false;
            for (int i = 0; i < 40 && !rested; i++)
                rested = c.Camp() == null;
            Assert.True(rested);
            Assert.True(c.Party[1].Health.IsDead);
            c.RestInTown();
            Assert.False(c.Party[1].Health.IsDead);
            Assert.Equal(2, c.BuildEncounter(EmptyPlan).Combatants.Count);
        }

        [Fact]
        public void PartyGoesOnWhenHeroDies()
        {
            Campaign c = WithParty(2);
            Kill(c.Hero);
            Assert.Same(c.Party[1], ((PlayerCombatant)c.BuildEncounter(EmptyPlan).Combatants.Single()).Core);
            Assert.Equal(1, c.PartyLevel);
        }

        [Fact]
        public void VictoryWakesUnconsciousAndHeroPointSavesDead()
        {
            Campaign c = WithParty(4);
            c.Party[1].Health.Restore(0, 2, 0, 1);
            c.Party[2].Health.Restore(0, HealthTracker.MaxDying, 0, 1);
            Kill(c.Party[3]);
            c.ResolveVictory(EmptyPlan, 1);

            Assert.Equal((1, 0, 1, 1), State(c.Party[1]));
            Assert.Equal((1, 0, 1, 0), State(c.Party[2]));
            Assert.True(c.Party[3].Health.IsDead);
        }

        [Fact]
        public void OneHeroPointSavesWholePartyAfterDefeat()
        {
            Campaign c = WithParty(3);
            Kill(c.Hero);
            Kill(c.Party[1]);
            c.Party[2].Health.Restore(0, 2, 0, 1);
            Assert.True(c.HeroicRecovery());
            Assert.All(c.Party, m => Assert.Equal((1, 0, 1, 0), State(m)));
            Assert.False(c.CanRecover);
        }

        [Fact]
        public void BestMedicTreatsEveryWoundedMemberOnce()
        {
            Campaign c = WithParty(1);
            Assert.False(c.CanTreatWounds);
            c.Recruit("Dobrawa");
            c.Recruit("Lis");
            c.Hero.Health.TakeDamage(5);
            c.Party[2].Health.TakeDamage(3);
            Assert.True(c.CanTreatWounds);
            Assert.Equal(new[] { c.Hero, c.Party[2] }, c.TreatWounds().Select(r => r.Patient));
            Assert.False(c.CanTreatWounds);
        }

        // ---------- pomoc sojusznikom w walce ----------

        private static (Encounter Encounter, PlayerCombatant Healer, PlayerCombatant Friend) HealerFight()
        {
            Dice.SetSeed(3);
            CharacterCore cleric = Companions.Create("Dobrawa", 1);
            cleric.Feats.Add(FeatList.BattleMedicine);
            PlayerCombatant healer = new(cleric, ClassList.Cleric, new GridPos(1, 1));
            PlayerCombatant friend = new(Companions.Create("Bronisz", 1), ClassList.Fighter, new GridPos(2, 1));
            MonsterCombatant enemy = new(StatblockList.GoblinWarrior, new GridPos(9, 9));
            Encounter e = new(new BattleGrid(12, 12), new Combatant[] { healer, friend, enemy });
            e.Start();
            for (int i = 0; i < 3 && e.Current != healer; i++)
                e.EndTurn();
            Assert.Same(healer, e.Current);
            return (e, healer, friend);
        }

        [Fact]
        public void HealRevivesDyingAlly()
        {
            var (e, _, friend) = HealerFight();
            friend.Health.Restore(0, 1, 0, 0);
            Assert.Null(e.UnitAt(friend.Position));
            Assert.Same(friend, e.PatientAt(friend.Position));
            Assert.True(e.CastSpell(SpellList.Heal, friend).Success);
            Assert.False(friend.IsOut);
            Assert.Equal(1, friend.Health.Wounded);
        }

        [Fact]
        public void HealCannotRaiseTheDead()
        {
            var (e, _, friend) = HealerFight();
            friend.Health.Restore(0, HealthTracker.MaxDying, 0, 0);
            Assert.Null(e.PatientAt(friend.Position));
            Assert.False(e.CastSpell(SpellList.Heal, friend).Success);
            Assert.True(friend.Health.IsDead);
        }

        [Fact]
        public void BattleMedicineReachesAdjacentAllyOncePerPatient()
        {
            var (e, healer, friend) = HealerFight();
            friend.Health.TakeDamage(5);
            friend.Position = new GridPos(5, 5);
            Assert.False(e.UseBattleMedicine(friend).Success);
            friend.Position = new GridPos(2, 1);
            Assert.True(e.UseBattleMedicine(friend).Success);
            Assert.False(e.UseBattleMedicine(friend).Success);
            Assert.Null(e.BattleMedicineRefusal(healer));
        }

        [Fact]
        public void UnconsciousUnitFallsProne()
        {
            Dice.SetSeed(1);
            PlayerCombatant victim = new(Companions.Create("Mirosława", 1), ClassList.Wizard, new GridPos(1, 1));
            PlayerCombatant other = new(Companions.Create("Bronisz", 1), ClassList.Fighter, new GridPos(9, 9));
            MonsterCombatant ogre = new(MonsterFactory.Create(MonsterFactory.Ogre, 8), new GridPos(2, 1));
            Encounter e = new(new BattleGrid(12, 12), new Combatant[] { victim, other, ogre });
            e.Start();
            for (int i = 0; i < 30 && !victim.IsOut; i++)
            {
                if (e.Current == ogre)
                    EnemyAi.PlayTurn(e);
                else
                    e.EndTurn();
            }
            Assert.True(victim.IsOut);
            Assert.True(victim.IsProne);
        }

        // ---------- cała kampania drużyną ----------

        [Theory]
        [InlineData("Fighter", 1, 4)]
        [InlineData("Wizard", 3, 4)]
        [InlineData("Rogue", 6, 3)]
        [InlineData("Cleric", 4, 2)]
        public void BotFinishesCampaignWithParty(string className, int seed, int partySize)
        {
            CampaignBot bot = new(className, seed, partySize);
            bot.Play();
            _output.WriteLine(bot.Summary());
            Assert.Equal(partySize, bot.Campaign.Party.Count);
            Assert.True(bot.Campaign.Completed, bot.Summary());
        }
    }
}
