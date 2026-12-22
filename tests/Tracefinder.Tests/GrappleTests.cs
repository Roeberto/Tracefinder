using System;
using System.Linq;
using Tracefinder.Character;
using Tracefinder.Combat;
using Tracefinder.Gameplay;
using Tracefinder.Items;
using Tracefinder.World;
using Xunit;

namespace Tracefinder.Tests
{
    // Grapple, stany grabbed i restrained, Escape oraz Take Cover
    public class GrappleTests
    {
        private static (Encounter E, PlayerCombatant Hero, MonsterCombatant Foe) Fight(int seed = 1, int foeLevel = 1, bool ranged = false)
        {
            Dice.SetSeed(seed);
            CharacterCore core = Companions.Create("Bronisz", 5);
            PlayerCombatant hero = new(core, ClassList.Fighter, new GridPos(5, 5));
            MonsterCombatant foe = new(MonsterFactory.Create(ranged ? MonsterFactory.Poacher : MonsterFactory.Bandit, foeLevel), new GridPos(6, 5));
            Encounter e = new(new BattleGrid(12, 12), new Combatant[] { hero, foe });
            e.Start();
            Until(e, hero);
            return (e, hero, foe);
        }

        private static void Until(Encounter e, Combatant unit)
        {
            for (int i = 0; i < 3 && e.Current != unit; i++)
                e.EndTurn();
            Assert.Same(unit, e.Current);
        }

        // Szuka ziarna, przy którym Grapple kończy się wskazanym stopniem sukcesu
        private static (Encounter E, PlayerCombatant Hero, MonsterCombatant Foe) Grappled(DegreeOfSuccess degree)
        {
            string name = $", {Encounter.DegreeName(degree)}.";
            for (int seed = 0; seed < 300; seed++)
            {
                var fight = Fight(seed, 4);
                if (fight.E.Grapple(fight.Foe).Message.Contains(name))
                    return fight;
            }
            throw new InvalidOperationException("Nie znaleziono ziarna.");
        }

        [Fact]
        public void SuccessGrabsAndCriticalRestrains()
        {
            var (_, hero, foe) = Grappled(DegreeOfSuccess.Success);
            Assert.Same(hero, foe.HeldBy);
            Assert.Same(foe, hero.Held);
            Assert.False(foe.IsRestrained);
            Assert.Equal(1, hero.Actions.AttacksThisTurn);

            Assert.True(Grappled(DegreeOfSuccess.CriticalSuccess).Foe.IsRestrained);
        }

        [Fact]
        public void FailureReleasesHeldTargetAndCriticalFailureDropsAttacker()
        {
            for (int seed = 0; seed < 300; seed++)
            {
                var (e, hero, foe) = Fight(seed, 4);
                hero.Hold(foe, false);
                string message = e.Grapple(foe).Message;
                if (!message.Contains("porażka"))
                    continue;
                Assert.False(foe.IsHeld);
                Assert.Null(hero.Held);
                Assert.Equal(message.Contains("krytyczna porażka"), hero.IsProne);
            }
        }

        [Fact]
        public void HeldTargetCannotMoveAndIsOffGuard()
        {
            var (e, hero, foe) = Fight();
            hero.Hold(foe, false);
            Assert.True(e.IsOffGuardAgainst(hero, foe, hero.Strikes[0], false));
            Until(e, foe);
            Assert.True(foe.IsHeld);
            Assert.Empty(e.StrideTargets());
            Assert.Empty(e.StepTargets());
            Assert.False(e.Stride(new GridPos(7, 5)).Success);
            Assert.False(e.Step(new GridPos(7, 5)).Success);
            foe.IsProne = true;
            Assert.False(e.Stand().Success);
            Assert.True(foe.Actions.CanUseMainAction(3));
        }

        [Fact]
        public void RestrainedTargetCanOnlyEscape()
        {
            var (e, hero, foe) = Fight();
            hero.Hold(foe, true);
            Until(e, foe);
            Assert.False(e.Strike(hero, foe.Strikes[0]).Success);
            Assert.NotNull(e.ManeuverRefusal(ManeuverType.Trip, hero));
            Assert.True(e.Escape().Success);
        }

        [Fact]
        public void HoldLastsUntilEndOfHoldersNextTurn()
        {
            var (e, hero, foe) = Fight();
            hero.Hold(foe, false);
            e.EndTurn();
            Assert.True(foe.IsHeld);
            e.EndTurn();
            Assert.Same(hero, e.Current);
            Assert.True(foe.IsHeld);
            e.EndTurn();
            Assert.False(foe.IsHeld);
        }

        [Fact]
        public void MovingOrFallingHolderLetsGo()
        {
            var (e, hero, foe) = Fight();
            hero.Hold(foe, false);
            Assert.True(e.Step(new GridPos(4, 5)).Success);
            Assert.False(foe.IsHeld);

            (e, hero, foe) = Fight(2, 12);
            hero.Hold(foe, false);
            hero.Health.Restore(1, 0, 0, 0);
            Until(e, foe);
            for (int i = 0; i < 3 && !hero.IsOut; i++)
                e.Strike(hero, foe.Strikes[0]);
            Assert.True(hero.IsOut);
            Assert.False(foe.IsHeld);
        }

        [Fact]
        public void EscapeFreesOnSuccessAndBlocksAfterCriticalFailure()
        {
            bool freed = false, blocked = false;
            for (int seed = 0; seed < 300 && !(freed && blocked); seed++)
            {
                var (e, hero, foe) = Fight(seed, 3);
                foe.Hold(hero, false);
                string message = e.Escape().Message;
                Assert.Equal(1, hero.Actions.AttacksThisTurn);
                Assert.Equal(message.Contains("sukces"), !hero.IsHeld);
                freed |= !hero.IsHeld;
                if (message.Contains("krytyczna porażka"))
                {
                    blocked = true;
                    Assert.False(e.Escape().Success);
                    Assert.Equal(2, hero.Actions.MainActions);
                }
            }
            Assert.True(freed && blocked);
        }

        [Fact]
        public void ManipulateInGrabNeedsFlatCheck()
        {
            Consumable potion = ShopCatalog.Potions[0];
            int lost = 0;
            for (int seed = 0; seed < 100; seed++)
            {
                var (e, hero, foe) = Fight(seed);
                hero.Core.Potions[potion.Name] = 1;
                hero.Health.Restore(1, 0, 0, 0);
                foe.Hold(hero, false);
                Assert.True(e.DrinkPotion(potion).Success);
                Assert.Equal(0, hero.Core.Potions[potion.Name]);
                if (hero.Health.CurrentHp == 1)
                    lost++;
            }
            // Rzut 1-4 na k20 to 20%
            Assert.InRange(lost, 8, 35);
        }

        [Fact]
        public void GrappleNeedsFreeHandUnlessAlreadyHolding()
        {
            var (e, hero, foe) = Fight();
            hero.Core.HasShield = true;
            hero.Core.ShieldHp = ShopCatalog.ShieldMaxHp;
            Assert.NotNull(e.ManeuverRefusal(ManeuverType.Grapple, foe));
            hero.Hold(foe, false);
            Assert.Null(e.ManeuverRefusal(ManeuverType.Grapple, foe));
        }

        [Fact]
        public void HeldMonsterFightsBackAndRestrainedOneEscapes()
        {
            var (e, hero, foe) = Fight();
            hero.Hold(foe, false);
            Until(e, foe);
            Assert.True(EnemyAi.TakeAction(e));
            Assert.Contains("atakuje", e.Log.Last(l => l.StartsWith(foe.Name)));

            (e, hero, foe) = Fight(3);
            hero.Hold(foe, true);
            Until(e, foe);
            Assert.True(EnemyAi.TakeAction(e));
            Assert.Contains(e.Log, l => l.Contains("wyrywa się"));
        }

        // ---------- Take Cover ----------

        [Fact]
        public void TakeCoverNeedsFeatureOrProneAndEndsOnMoveOrAttack()
        {
            var (e, hero, foe) = Fight(1, 8);
            Assert.False(e.TakeCover().Success);
            e.Grid[new GridPos(4, 4)] = TerrainType.Wall;
            Assert.True(e.TakeCover().Success);
            Assert.False(e.TakeCover().Success);
            Assert.True(e.Strike(foe, hero.Strikes[0]).Success);
            Assert.False(foe.IsOut);
            Assert.False(hero.TakingCover);
            Assert.True(e.TakeCover().Success);
            Assert.False(hero.Actions.CanUseMainAction(1));
            hero.Position = new GridPos(5, 6);
            Assert.False(hero.TakingCover);
        }

        [Theory]
        [InlineData(false, false, "")]
        [InlineData(true, false, "(+2)")]
        [InlineData(false, true, "(+4)")]
        public void TakeCoverRaisesArmorAgainstShots(bool wallNearby, bool prone, string expected)
        {
            var (e, hero, foe) = Fight(1, 1, true);
            foe.Position = new GridPos(10, 5);
            if (wallNearby)
                e.Grid[new GridPos(4, 4)] = TerrainType.Wall;
            hero.IsProne = prone;
            Assert.Equal(expected.Length > 0, e.TakeCover().Success);
            Until(e, foe);
            string shot = e.Strike(hero, foe.Strikes[0]).Message;
            Assert.Equal(expected.Length > 0, shot.Contains("zasłonę"));
            Assert.Contains(expected, shot);
        }

        [Fact]
        public void PillarWithTakeCoverGivesGreaterCover()
        {
            var (e, hero, foe) = Fight(1, 1, true);
            foe.Position = new GridPos(10, 5);
            e.Grid[new GridPos(7, 5)] = TerrainType.Pillar;
            Assert.True(e.TakeCover().Success);
            Until(e, foe);
            Assert.Contains("(+4)", e.Strike(hero, foe.Strikes[0]).Message);
        }
    }
}
