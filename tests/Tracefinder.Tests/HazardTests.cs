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
    public class HazardTests
    {
        private static PlayerCombatant Hero(int x, int y, string cls = "Rogue", int level = 5, int hp = 3000)
        {
            PlayerCombatant hero = ItemSetup.Hero(cls, level, new GridPos(x, y), WeaponList.Longsword);
            hero.Health.SetMaxHp(hp);
            hero.Health.SetToMaxHp();
            return hero;
        }

        private static (Encounter E, PlayerCombatant Hero, Hazard Trap) Setup(string name, bool found = false, int heroX = 2, int level = 5, string cls = "Rogue")
        {
            PlayerCombatant hero = Hero(heroX, 5, cls, level);
            Encounter e = ItemSetup.Begin(hero, ItemSetup.Foe(18, 12));
            Hazard trap = e.PlaceHazard(HazardList.ByName(name), new GridPos(8, 5), found);
            Assert.NotNull(trap);
            return (e, hero, trap);
        }

        // Bohater stoi: gra tylko potwór
        private static void PlayOnly(Encounter e, Combatant unit)
        {
            if (e.Current == unit)
                EnemyAi.PlayTurn(e);
            else
                e.EndTurn();
        }

        public static IEnumerable<object[]> Working() => HazardList.All.Where(h => h.Works).Select(h => new object[] { h.Name });

        [Fact]
        public void CatalogIsComplete()
        {
            Assert.Equal(32, HazardList.All.Count);
            Assert.Equal(19, HazardList.All.Count(h => h.Works));
            Assert.All(HazardList.All, h => Assert.True(h.Disables.Count > 0 && h.Texts.Length > 0 && h.StealthDc >= 10, h.Name));
            HazardData pit = HazardList.ByName("Hidden Pit");
            Assert.Equal((0, 10, 12, 3, 18), (pit.Level, pit.ArmorClass, pit.MaxHp, pit.Hardness, pit.StealthDc));
            Assert.Equal(new HazardDisable(SkillName.Thievery, 12, ProficiencyRank.Untrained), Assert.Single(pit.Disables));
        }

        // Każde działające zagrożenie uruchamia się od wejścia i choć raz coś robi
        [Theory]
        [MemberData(nameof(Working))]
        public void EveryHazardFires(string name)
        {
            ItemSetup.Eventually(() =>
            {
                (Encounter e, PlayerCombatant hero, Hazard trap) = Setup(name);
                e.GmMove(hero, new GridPos(trap.Cells.Min(c => c.X) - 1, 5));
                int hp = hero.Health.CurrentHp, units = e.Combatants.Count;
                Assert.False(trap.Fired);
                Assert.True(e.Step(new GridPos(hero.Position.X + 1, 5)).Success);
                Assert.True(trap.Fired && trap.Found, name);
                for (int i = 0; i < 4 && trap.Running; i++)
                    e.EndTurn();
                return hero.Health.CurrentHp < hp || hero.Effects.Count > 0 || hero.IsProne || hero.ConditionValue(Condition.Drained) > 0 || e.Combatants.Count > units;
            }, name + " nic nie robi");
        }

        [Fact]
        public void PitStopsRunnerUntilEscape()
        {
            ItemSetup.Eventually(() =>
            {
                (Encounter e, PlayerCombatant hero, Hazard trap) = Setup("Hidden Pit", heroX: 5);
                Assert.True(e.Stride(new GridPos(10, 5)).Success);
                if (!hero.CannotMove)
                    return false;
                Assert.True(trap.Cells.Contains(hero.Position) && hero.IsProne);
                Assert.Equal(2990, hero.Health.CurrentHp);
                for (int i = 0; i < 40 && hero.CannotMove; i++)
                {
                    if (!e.Escape().Success)
                    {
                        e.EndTurn();
                        ItemSetup.Return(e, hero);
                    }
                }
                Assert.False(hero.CannotMove);
                return true;
            }, "nikt nie wpadł do dołu");
        }

        [Fact]
        public void KnownHazardIsAvoided()
        {
            (Encounter e, PlayerCombatant hero, Hazard trap) = Setup("Spear Launcher", found: true, heroX: 6);
            Assert.True(e.Stride(new GridPos(10, 5)).Success);
            Assert.False(trap.Fired);
            Assert.Equal(new GridPos(10, 5), hero.Position);
        }

        [Fact]
        public void MonstersKnowHazards()
        {
            PlayerCombatant hero = Hero(3, 5);
            MonsterCombatant foe = ItemSetup.Foe(12, 5);
            Encounter e = ItemSetup.Begin(foe, hero);
            Hazard trap = e.PlaceHazard(HazardList.ByName("Hidden Pit"), new GridPos(8, 5));
            for (int i = 0; i < 6; i++)
                PlayOnly(e, foe);
            Assert.False(trap.Fired);
            Assert.True(BattleGrid.DistanceFeet(foe, hero) <= 5);
        }

        // Korytarz szeroki na jedno pole: potwór nie stoi bez końca przed pułapką
        [Fact]
        public void MonsterCrossesHazardWhenThereIsNoOtherWay()
        {
            BattleGrid grid = new(20, 14);
            for (int y = 0; y < 14; y++)
            {
                if (y != 5)
                    grid[new GridPos(8, y)] = TerrainType.Wall;
            }
            PlayerCombatant hero = Hero(3, 5);
            MonsterCombatant foe = ItemSetup.Foe(12, 5);
            Encounter e = new(grid, [foe, hero]);
            Hazard trap = e.PlaceHazard(HazardList.ByName("Spear Launcher"), new GridPos(8, 5));
            e.Start();
            for (int i = 0; i < 10 && !trap.Fired; i++)
                PlayOnly(e, foe);
            Assert.True(trap.Fired);
        }

        [Fact]
        public void ShoveIntoHazardFiresIt()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = ItemSetup.Hero("Fighter", 10, new GridPos(5, 5));
                MonsterCombatant foe = ItemSetup.Foe(6, 5);
                Encounter e = ItemSetup.Begin(hero, foe);
                Hazard trap = e.PlaceHazard(HazardList.ByName("Hidden Pit"), new GridPos(7, 5));
                e.Shove(foe);
                return trap.Fired && trap.Cells.Contains(foe.Position);
            }, "nikogo nie zepchnięto");
        }

        [Fact]
        public void SearchBeforeFightNeedsRank()
        {
            ItemSetup.Eventually(() =>
            {
                Encounter e = new(new BattleGrid(20, 14), [Hero(2, 5, level: 20), ItemSetup.Foe(18, 12)]);
                Hazard pit = e.PlaceHazard(HazardList.ByName("Hidden Pit"), new GridPos(8, 5));
                e.Start();
                return pit.Found;
            }, "nikt nie zauważa dołu");
            Assert.True(HazardList.ByName("Dance Of Death").StealthRank == ProficiencyRank.Master);
        }

        [Fact]
        public void SeekFindsHazardNearby()
        {
            ItemSetup.Eventually(() =>
            {
                (Encounter e, _, Hazard trap) = Setup("Hidden Pit", heroX: 5, level: 20);
                Assert.True(e.UseAction(Encounter.ActionNamed("Seek")).Success);
                return trap.Found;
            }, "Seek nie znajduje dołu");
        }

        [Fact]
        public void DisablingTakesTwoActionsAndGivesExperience()
        {
            CombatAction disable = Encounter.ActionNamed("Disable a Device");
            ItemSetup.Eventually(() =>
            {
                (Encounter e, PlayerCombatant hero, Hazard trap) = Setup("Hidden Pit", heroX: 7);
                Assert.DoesNotContain(disable, e.KnownActions(hero));
                Assert.NotNull(e.ActionUnavailable(disable));
                trap = e.GmRevealHazard(trap).Success ? trap : null;
                Assert.Contains(disable, e.KnownActions(hero));
                Assert.True(e.UseAction(disable, trap.Position).Success);
                Assert.Equal(1, hero.Actions.MainActions);
                if (!trap.Disabled)
                    return false;
                Assert.True(e.Stride(trap.Position).Success);
                Assert.False(trap.Fired);
                e.GmEndFight();
                int foes = Rewards.ExperienceFor(5, 1);
                Assert.Equal(foes + Rewards.HazardExperienceFor(5, 0, false), e.ExperienceAwarded);
                return true;
            }, "nikt nie rozbraja dołu");
            Assert.Equal((8, 40, 150, 0), (Rewards.HazardExperienceFor(5, 5, false), Rewards.HazardExperienceFor(5, 5, true), Rewards.HazardExperienceFor(1, 9, true), Rewards.HazardExperienceFor(9, 1, true)));
        }

        [Fact]
        public void SmashingBreaksAtHalfHpOrFires()
        {
            CombatAction smash = Encounter.ActionNamed("Smash Hazard");
            bool fired = false, broken = false;
            ItemSetup.Eventually(() =>
            {
                (Encounter e, _, Hazard trap) = Setup("Spear Launcher", found: true, heroX: 7, cls: "Fighter");
                Assert.Equal([trap.Position], e.ActionCells(smash));
                Assert.True(e.UseAction(smash, trap.Position).Success);
                fired |= trap.Fired && !trap.Disabled;
                for (int i = 0; i < 40 && !trap.Disabled; i++)
                {
                    if (!e.UseAction(smash, trap.Position).Success)
                    {
                        e.EndTurn();
                        ItemSetup.Return(e, e.Combatants.OfType<PlayerCombatant>().First());
                    }
                }
                broken |= trap.Disabled && trap.Body.Health.CurrentHp * 2 <= trap.Data.MaxHp;
                return fired && broken;
            }, "nie da się zepsuć pułapki");
        }

        [Fact]
        public void ComplexHazardRunsUntilDisabled()
        {
            (Encounter e, PlayerCombatant hero, Hazard fire) = Setup("Eternal Flame", heroX: 5);
            e.Step(new GridPos(6, 5));
            Assert.True(fire.Running);
            int hp = hero.Health.CurrentHp;
            for (int i = 0; i < 10; i++)
                e.EndTurn();
            Assert.True(hero.Health.CurrentHp < hp);
            Assert.True(fire.Running);
        }

        [Fact]
        public void SummonedGuestLeavesWithoutExperience()
        {
            (Encounter e, PlayerCombatant hero, Hazard rune) = Setup("Summoning Rune", heroX: 5);
            e.Step(new GridPos(6, 5));
            Combatant guest = Assert.Single(e.Combatants, c => c.GivesNoExperience);
            Assert.Equal(1, guest.Level);
            for (int i = 0; i < 60 && e.Combatants.Contains(guest); i++)
                e.EndTurn();
            Assert.DoesNotContain(guest, e.Combatants);
        }

        [Fact]
        public void GmEncounterCarriesHazards()
        {
            Campaign campaign = Campaign.New(777, ItemSetup.Hero("Fighter", 5, new GridPos(0, 0), WeaponList.Longsword).Core);
            GmEncounter draft = new() { Name = "Dół", Foes = [new GmFoe("Wolf")], Hazards = ["Hidden Pit", "Spinning Blade Pillar"], Ground = GmGround.Hall };
            Assert.Null(campaign.SaveGmEncounter(draft));
            GmEncounter saved = Assert.Single(Campaign.FromSave(campaign.ToSave()).GmEncounters);
            EncounterPlan plan = campaign.GmPlan(saved);
            Encounter e = campaign.BuildEncounter(plan, campaign.LocationFor(plan));
            Assert.Equal(["Hidden Pit", "Spinning Blade Pillar"], e.Hazards.Select(h => h.Name));
            Assert.True(campaign.RateEncounter(saved.Foes, saved.Hazards).Experience > campaign.RateEncounter(saved.Foes).Experience);
        }

        [Fact]
        public void LairsHaveOneTrap()
        {
            Campaign campaign = Campaign.New(777, ItemSetup.Hero("Fighter", 3, new GridPos(0, 0), WeaponList.Longsword).Core);
            foreach (Site site in campaign.Sites.Where(s => s.Kind is SiteKind.Lair or SiteKind.Fortress))
            {
                EncounterPlan plan = campaign.SitePlan(site);
                HazardData trap = Assert.Single(plan.Hazards);
                Assert.True(trap.Works && trap.Level <= 3);
                Assert.Single(campaign.BuildEncounter(plan, campaign.LocationFor(plan)).Hazards);
            }
        }

        // Losowe walki na mapie pełnej zagrożeń: nic się nie wywraca i nikt nie staje na kimś
        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(4)]
        public void FightsWithHazardsFinish(int group)
        {
            List<HazardData> all = HazardList.All.ToList();
            for (int seed = 0; seed < 40; seed++)
            {
                Dice.SetSeed(group * 100 + seed);
                Encounter e = new(new BattleGrid(20, 14), [Hero(2, 4, "Fighter", 6, 150), Hero(2, 7, "Rogue", 6, 120), ItemSetup.Foe(17, 4, 5, 90), ItemSetup.Foe(17, 7, 5, 90, name: "Zbój")]);
                for (int i = 0; i < 5; i++)
                    e.PlaceHazard(all[(seed * 5 + i + group) % all.Count], new GridPos(5 + 2 * i, 3 + (seed + i * 3) % 7));
                e.Start();
                for (int turn = 0; turn < 400 && e.State == EncounterState.InProgress; turn++)
                {
                    EnemyAi.PlayTurn(e);
                    List<Combatant> standing = e.Combatants.Where(c => !c.IsOut).ToList();
                    Assert.Equal(standing.Sum(c => c.Cells.Count()), standing.SelectMany(c => c.Cells).Distinct().Count());
                }
                Assert.Equal(EncounterState.Finished, e.State);
            }
        }
    }
}
