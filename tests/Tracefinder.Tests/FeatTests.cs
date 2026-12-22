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
    // Featy powyżej poziomu 1, wymagania i zgodność starszych featów z danymi Foundry
    public class FeatTests
    {
        private static PlayerCombatant Unit(string companion, int level, GridPos position, params Feat[] feats)
        {
            CharacterCore core = Companions.Create(companion, level);
            foreach (Feat feat in feats.Where(f => !core.HasFeat(f)))
                core.Feats.Add(feat);
            ClassStats cls = Campaign.ClassOf(core);
            core.InitializeHealth(cls);
            return new PlayerCombatant(core, cls, position);
        }

        private static MonsterCombatant Foe(GridPos position, int level = 5, bool elite = false)
        {
            return new MonsterCombatant(MonsterFactory.Create(MonsterFactory.Bandit, level, elite), position);
        }

        // Kończy tury, aż przyjdzie kolej wskazanej jednostki
        private static Encounter StartWith(Combatant first, params Combatant[] others)
        {
            Encounter e = new(new BattleGrid(14, 14), others.Prepend(first));
            e.Start();
            for (int i = 0; i < 10 && e.Current != first; i++)
                e.EndTurn();
            Assert.Same(first, e.Current);
            return e;
        }

        private static bool Offered(CharacterCore c, Feat feat)
        {
            return LevelUp.AvailableFeats(c, Campaign.ClassOf(c), feat.Category).Contains(feat);
        }

        [Fact]
        public void HigherFeatNeedsSlotGainedAtThatLevel()
        {
            CharacterCore c = Companions.Create("Bronisz", 1);
            c.Feats.Add(FeatList.NaturalAmbition);
            Assert.False(Offered(c, FeatList.Lunge));
            c.Level = 2;
            Assert.True(Offered(c, FeatList.Lunge));
            // Slot z poziomu 2 zajęty, a dodatkowy slot z Natural Ambition mieści tylko feat poziomu 1
            Assert.True(LevelUp.TakeFeat(c, ClassList.Fighter, FeatList.Lunge));
            c.Level = 7;
            Assert.False(Offered(c, FeatList.QuickShieldBlock));
            c.Level = 8;
            Assert.True(Offered(c, FeatList.QuickShieldBlock));
        }

        [Fact]
        public void ContinualRecoveryNeedsExpertMedicineAndShortensBreak()
        {
            CharacterCore c = Companions.Create("Dobrawa", 3);
            Assert.False(Offered(c, FeatList.ContinualRecovery));
            Assert.True(LevelUp.IncreaseSkill(c, ClassList.Cleric, SkillName.Medicine));
            Assert.True(Offered(c, FeatList.ContinualRecovery));

            Campaign campaign = Campaign.New(5, c);
            c.Health.TakeDamage(20);
            campaign.TreatWounds();
            c.Health.Restore(1, 0, 0, 0);
            (int X, int Y) next = campaign.Distances((campaign.X, campaign.Y)).First(p => p.Value == 1).Key;
            campaign.Travel(next.X, next.Y, out _);
            Assert.False(campaign.CanTreatWounds);
            c.Feats.Add(FeatList.ContinualRecovery);
            Assert.True(campaign.CanTreatWounds);
        }

        [Fact]
        public void DiehardMovesDeathToDyingFive()
        {
            CharacterCore c = Companions.Create("Bronisz", 3);
            Assert.True(LevelUp.TakeFeat(c, ClassList.Fighter, FeatList.Diehard));
            c.Health.Restore(0, 4, 0, 0);
            Assert.False(c.Health.IsDead);
            Assert.False(CharacterRepository.FromSave(CharacterRepository.ToSave(c)).Health.IsDead);
            c.Health.IncreaseDying();
            Assert.True(c.Health.IsDead);
        }

        [Fact]
        public void LungeExtendsOwnStrikesOnly()
        {
            PlayerCombatant fighter = Unit("Bronisz", 2, new GridPos(2, 2), FeatList.Lunge, FeatList.ViciousSwing);
            MonsterCombatant foe = Foe(new GridPos(4, 2));
            Encounter e = StartWith(fighter, foe);
            Assert.False(e.Strike(foe, fighter.Strikes[0], viciousSwing: true).Success);
            Assert.True(e.Strike(foe, fighter.Strikes[0]).Success);
            e.EndTurn();
            Assert.NotNull(e.StrikeReach(fighter, foe, fighter.Strikes[0]).Refusal);
        }

        [Fact]
        public void MobilityHidesShortStrideFromReactions()
        {
            foreach (bool mobile in new[] { false, true })
            {
                Dice.SetSeed(4);
                PlayerCombatant rogue = Unit("Lis", 2, new GridPos(2, 2), mobile ? [FeatList.Mobility] : []);
                MonsterCombatant elite = Foe(new GridPos(3, 2), -1, true);
                Encounter e = StartWith(rogue, elite);
                Assert.True(e.Stride(new GridPos(1, 2)).Success);
                Assert.Equal(mobile ? 1 : 0, elite.Actions.Reaction);
            }
        }

        [Fact]
        public void GangUpFlanksFromAnySideForBothPartners()
        {
            foreach (bool gang in new[] { false, true })
            {
                PlayerCombatant rogue = Unit("Lis", 6, new GridPos(4, 5), gang ? [FeatList.GangUp] : []);
                PlayerCombatant fighter = Unit("Bronisz", 6, new GridPos(5, 4));
                MonsterCombatant foe = Foe(new GridPos(5, 5));
                Encounter e = StartWith(rogue, fighter, foe);
                Assert.Equal(gang, e.IsFlanked(rogue, foe));
                Assert.Equal(gang, e.IsFlanked(fighter, foe));
                fighter.Position = new GridPos(9, 9);
                Assert.False(e.IsFlanked(rogue, foe));
            }
        }

        [Fact]
        public void OpportuneBackstabFollowsAllyHitOncePerRound()
        {
            Dice.SetSeed(2);
            PlayerCombatant fighter = Unit("Bronisz", 12, new GridPos(4, 5));
            PlayerCombatant rogue = Unit("Lis", 12, new GridPos(5, 4), FeatList.OpportuneBackstab);
            MonsterCombatant foe = Foe(new GridPos(5, 5), 8);
            Encounter e = StartWith(fighter, rogue, foe);
            bool hit = false;
            for (int i = 0; i < 3 && !hit; i++)
            {
                Assert.True(e.Strike(foe, fighter.Strikes[0]).Success);
                hit = e.Log.Any(l => l.StartsWith("Opportune Backstab!"));
                Assert.Equal(hit ? 0 : 1, rogue.Actions.Reaction);
            }
            Assert.True(hit);
        }

        [Fact]
        public void QuickShieldBlockRefreshesEveryTurn()
        {
            PlayerCombatant fighter = Unit("Bronisz", 8, new GridPos(4, 5), FeatList.QuickShieldBlock);
            Encounter e = StartWith(fighter, Foe(new GridPos(9, 9)));
            Assert.True(fighter.ExtraBlockReady);
            fighter.ExtraBlockReady = false;
            e.EndTurn();
            e.EndTurn();
            Assert.True(fighter.ExtraBlockReady);
        }

        [Fact]
        public void ReactiveShieldIgnoresRangedHits()
        {
            for (int seed = 0; seed < 60; seed++)
            {
                Dice.SetSeed(seed);
                PlayerCombatant fighter = Unit("Bronisz", 1, new GridPos(4, 5), FeatList.ReactiveShield);
                fighter.Core.HasShield = true;
                fighter.Core.ShieldHp = ShopCatalog.ShieldMaxHp;
                MonsterCombatant archer = new(MonsterFactory.Create(MonsterFactory.Poacher, 1), new GridPos(9, 5));
                Encounter e = StartWith(archer, fighter);
                e.Strike(fighter, archer.Strikes[0]);
                Assert.False(fighter.ShieldRaised);
            }
        }

        [Fact]
        public void ReachSpellCostsAnAction()
        {
            PlayerCombatant wizard = Unit("Mirosława", 2, new GridPos(0, 0), FeatList.ReachSpell);
            MonsterCombatant foe = Foe(new GridPos(10, 0));
            Encounter e = StartWith(wizard, foe);
            Assert.True(e.CastSpell(SpellList.ElectricArc, foe).Success);
            Assert.Equal(0, wizard.Actions.MainActions);

            foe.Position = new GridPos(5, 0);
            e = StartWith(wizard, foe);
            Assert.True(e.CastSpell(SpellList.ElectricArc, foe).Success);
            Assert.Equal(1, wizard.Actions.MainActions);
            Assert.Equal(30, e.SpellRange(SpellList.ElectricArc));
        }

        [Fact]
        public void HealingHandsRollsTenSidedDice()
        {
            HashSet<int> healed = new();
            for (int seed = 0; seed < 80; seed++)
            {
                Dice.SetSeed(seed);
                PlayerCombatant cleric = Unit("Dobrawa", 1, new GridPos(1, 1), FeatList.HealingHands);
                Encounter e = StartWith(cleric, Foe(new GridPos(9, 9)));
                cleric.Health.SetMaxHp(100);
                cleric.Health.Restore(1, 0, 0, 0);
                e.CastSpell(SpellList.Heal, cleric);
                healed.Add(cleric.Health.CurrentHp - 1 - SpellList.Heal.Flat);
            }
            Assert.Equal(Enumerable.Range(1, 10), healed.OrderBy(h => h));
        }

        [Fact]
        public void CommunalHealingAlsoHelpsMostWounded()
        {
            PlayerCombatant cleric = Unit("Dobrawa", 3, new GridPos(1, 1), FeatList.CommunalHealing);
            PlayerCombatant first = Unit("Bronisz", 3, new GridPos(2, 1));
            PlayerCombatant second = Unit("Lis", 3, new GridPos(1, 2));
            Encounter e = StartWith(cleric, first, second, Foe(new GridPos(12, 12)));
            cleric.Health.TakeDamage(1);
            first.Health.Restore(1, 0, 0, 0);
            second.Health.Restore(5, 0, 0, 0);
            int clericHp = cleric.Health.CurrentHp;
            Assert.True(e.CastSpell(SpellList.Heal, first, 2).Success);
            Assert.Equal(7, second.Health.CurrentHp);
            Assert.Equal(clericHp, cleric.Health.CurrentHp);
        }

        [Fact]
        public void NewSpellsFollowRankAndVoidSparesUndead()
        {
            CharacterCore wizard = Companions.Create("Mirosława", 1);
            Assert.Empty(wizard.CastingRanks(SpellList.SuddenBolt, ClassList.Wizard));
            wizard.Level = 3;
            Assert.Equal(2, wizard.CastingRank(SpellList.SuddenBolt, ClassList.Wizard));

            PlayerCombatant cleric = Unit("Dobrawa", 1, new GridPos(1, 1));
            MonsterCombatant ghoul = new(MonsterFactory.Create(MonsterFactory.Ghoul, 1), new GridPos(3, 1));
            MonsterCombatant bandit = Foe(new GridPos(4, 1), 1);
            Encounter e = StartWith(cleric, ghoul, bandit);
            Assert.NotNull(e.SpellTargetRefusal(SpellList.VoidWarp, ghoul));
            Assert.Null(e.SpellTargetRefusal(SpellList.VoidWarp, bandit));
        }
    }
}
