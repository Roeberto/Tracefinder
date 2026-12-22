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
    // Featy z EncounterClassFeats. Wartości z danych Foundry, packs/pf2e/feats.
    public class SupportFeatTests
    {
        private static readonly Equipment.Weapon Rapier = WeaponList.All.First(w => w.Name == "Rapier");
        private static readonly Equipment.Weapon Mace = WeaponList.All.First(w => w.Name == "Mace");
        private static readonly Equipment.Weapon Shortbow = WeaponList.All.First(w => w.Name == "Shortbow");

        private static MonsterCombatant Foe(int x, int y, string name = "Bandyta", int hp = 5000)
        {
            MonsterCombatant foe = new(MonsterFactory.Create(MonsterFactory.Bandit, 1), new GridPos(x, y), name);
            foe.Health.SetMaxHp(hp);
            foe.Health.SetToMaxHp();
            return foe;
        }

        private static MonsterCombatant Undead(int x, int y)
        {
            MonsterData data = MonsterList.All.First(m => m.Traits.Contains("undead") && m.Level == 1);
            MonsterCombatant foe = new(MonsterList.StatblockOf(data), new GridPos(x, y), "Trup");
            foe.Health.SetMaxHp(5000);
            foe.Health.SetToMaxHp();
            return foe;
        }

        private static PlayerCombatant Hero(string cls, int level, int x, int y, Equipment.Weapon weapon = null, params string[] options)
        {
            PlayerCombatant hero = ItemSetup.Hero(cls, level, new GridPos(x, y), weapon, options);
            foreach (string feat in options.Where(o => FeatList.ByName(o) != null))
                Assert.True(hero.Knows(feat), feat);
            return hero;
        }

        private static Encounter Fight(params Combatant[] units)
        {
            Encounter e = new(new BattleGrid(20, 12), units);
            e.Start();
            Until(e, units[0]);
            return e;
        }

        private static void Until(Encounter e, Combatant unit)
        {
            for (int i = 0; i < 40 && e.Current != unit; i++)
                e.EndTurn();
            Assert.Equal(unit, e.Current);
        }

        private static ActionResult Use(Encounter e, string name, GridPos? at = null)
        {
            ActionResult result = e.UseAction(Encounter.AllActions.First(a => a.Name == name), at);
            Assert.True(result.Success, $"{name}: {result.Message}");
            return result;
        }

        private static Spell Known(PlayerCombatant hero, string name)
        {
            Spell spell = SpellList.Named(name);
            for (int rank = 1; rank <= 9; rank++)
            {
                if (!hero.Core.KnownSpells.ContainsKey(rank))
                    hero.Core.KnownSpells[rank] = new();
            }
            hero.Core.KnownSpells[Math.Max(spell.BaseRank, 1)].Add(spell.Id);
            return spell;
        }

        private static void Cast(Encounter e, Spell spell, Combatant target, int? rank = null, int? actions = null)
        {
            ActionResult result = e.CastSpell(spell, target, rank, actions);
            Assert.True(result.Success, result.Message);
        }

        // ---------- silnik ----------

        [Fact]
        public void RevivedAllyDoesNotShareSquare()
        {
            PlayerCombatant cleric = Hero("Cleric", 5, 3, 5);
            PlayerCombatant fallen = Hero("Fighter", 5, 5, 5);
            MonsterCombatant foe = Foe(8, 5);
            Encounter e = Fight(cleric, fallen, foe);
            fallen.Health.TakeDamage(fallen.Health.CurrentHp);
            Assert.True(fallen.IsOut);
            foe.Position = fallen.Position;
            // Na zajętym polu Heal na punkt trafiłby w stojącego, dlatego cel jest podany wprost
            Cast(e, Known(cleric, "Heal"), fallen, 1, 2);
            Assert.False(fallen.IsOut);
            Assert.NotEqual(foe.Position, fallen.Position);
            Assert.Equal(5, BattleGrid.DistanceFeet(foe.Position, fallen.Position));
        }

        [Fact]
        public void SneakKeepsHeroHiddenBehindCover()
        {
            ItemSetup.Eventually(() =>
            {
                BattleGrid grid = new(20, 12);
                grid[new GridPos(5, 4)] = grid[new GridPos(5, 5)] = grid[new GridPos(5, 6)] = TerrainType.Pillar;
                PlayerCombatant hero = Hero("Rogue", 10, 4, 5, Rapier);
                MonsterCombatant foe = Foe(12, 5);
                Encounter e = new(grid, [hero, foe]);
                e.Start();
                Until(e, hero);
                CombatAction sneak = Encounter.AllActions.First(a => a.Name == "Sneak");
                Assert.False(e.UseAction(sneak, new GridPos(4, 6)).Success);
                Use(e, "Hide");
                if (!hero.IsHiddenFrom(foe))
                    return false;
                Use(e, "Sneak", new GridPos(4, 6));
                Assert.Equal(new GridPos(4, 6), hero.Position);
                return hero.IsHiddenFrom(foe);
            }, "Sneak");
        }

        // ---------- łotrzyk ----------

        [Fact]
        public void ShoveDownFollowsSuccessfulShove()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Rogue", 8, 3, 5, null, "Shove Down");
                MonsterCombatant foe = Foe(4, 5);
                Encounter e = Fight(hero, foe);
                CombatAction down = Encounter.AllActions.First(a => a.Name == "Shove Down");
                Assert.False(e.UseAction(down, null).Success);
                Assert.True(e.Shove(foe).Success);
                if (foe.Position == new GridPos(4, 5))
                {
                    Assert.False(e.UseAction(down, null).Success);
                    return false;
                }
                int actions = hero.Actions.MainActions;
                Use(e, "Shove Down");
                Assert.Equal(actions, hero.Actions.MainActions);
                Assert.Equal(2, hero.Actions.AttacksThisTurn);
                return foe.IsProne;
            }, "Shove Down");
        }

        [Fact]
        public void AnalyzeWeaknessAddsDiceOnce()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Rogue", 8, 3, 5, Rapier, "Analyze Weakness");
                MonsterCombatant foe = Foe(4, 5);
                Encounter e = Fight(hero, foe);
                hero.Memory.Identified.Add(foe);
                foe.SetLingering(Condition.Frightened, 1);
                foe.IsProne = true;
                Use(e, "Analyze Weakness", foe.Position);
                e.Strike(foe, hero.Strikes[0]);
                if (hero.Memory.LastStrike is not { Hit: true })
                    return false;
                Assert.Null(hero.Memory.Analyzed);
                Assert.Contains(e.Log, l => l.Contains("Analyze Weakness."));
                return true;
            }, "Analyze Weakness");
        }

        [Fact]
        public void PredictableChangesArmorAgainstTarget()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Rogue", 8, 3, 5, Rapier, "Predictable!");
                Encounter e = Fight(hero, Foe(4, 5));
                Use(e, "Predictable!", new GridPos(4, 5));
                return hero.Memory.ReadBonus == 2;
            }, "Predictable!");
        }

        [Fact]
        public void LightStepIgnoresDifficultTerrain()
        {
            BattleGrid grid = new(20, 12);
            for (int y = 0; y < 12; y++)
                grid[new GridPos(4, y)] = grid[new GridPos(5, y)] = TerrainType.Difficult;
            int Reach(params string[] feats)
            {
                PlayerCombatant hero = Hero("Rogue", 8, 3, 5, Rapier, feats);
                Encounter e = new(grid, [hero, Foe(18, 11)]);
                e.Start();
                Until(e, hero);
                return e.StrideTargets().Keys.Max(p => p.X);
            }
            Assert.Equal(Reach() + 2, Reach("Light Step"));
        }

        [Fact]
        public void HarderTheyFallHurtsOnPlainSuccess()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Rogue", 8, 3, 5, null, "The Harder They Fall");
                MonsterCombatant foe = Foe(4, 5);
                foe.AddEffect(new ActiveEffect { Name = "test", End = EffectEnd.Never, Conditions = { [Condition.OffGuard] = 1 } });
                Encounter e = Fight(hero, foe);
                string text = e.Trip(foe).Message;
                if (!foe.IsProne || text.Contains("krytyczny"))
                    return false;
                Assert.InRange(5000 - foe.Health.CurrentHp, 1, 6);
                return true;
            }, "zwykły sukces z obrażeniami");
        }

        [Fact]
        public void SidestepRedirectsMissToNeighbour()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Rogue", 12, 5, 5, Rapier, "Sidestep");
                MonsterCombatant left = Foe(4, 5, "Lewy"), right = Foe(5, 4, "Prawy");
                Encounter e = Fight(hero, left, right);
                Until(e, left);
                hero.Actions.RestoreReaction();
                e.Strike(hero, left.Strikes[0]);
                return e.Log.Any(l => l.StartsWith("Sidestep!")) && hero.Actions.Reaction == 0;
            }, "Sidestep");
        }

        // ---------- mnich ----------

        [Fact]
        public void SleeperHoldPutsHeldFoeToSleep()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Monk", 10, 3, 5, null, "Sleeper Hold");
                MonsterCombatant foe = Foe(4, 5);
                Encounter e = Fight(hero, foe);
                hero.Hold(foe, false);
                Use(e, "Sleeper Hold");
                return foe.Has(Condition.Unconscious);
            }, "Sleeper Hold");
        }

        [Fact]
        public void KnockbackStrikePushesWithoutExtraPenalty()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Monk", 6, 3, 5, null, "Knockback Strike");
                MonsterCombatant foe = Foe(4, 5);
                Encounter e = Fight(hero, foe);
                Use(e, "Knockback Strike", foe.Position);
                Assert.Equal(1, hero.Actions.AttacksThisTurn);
                Assert.Equal(1, hero.Actions.MainActions);
                return foe.Position.X > 4;
            }, "Knockback Strike");
        }

        [Fact]
        public void TangledForestHoldsLeavingFoe()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Monk", 10, 3, 5, null, "Tangled Forest Stance");
                MonsterCombatant foe = Foe(4, 5);
                Encounter e = Fight(hero, foe);
                Use(e, "Tangled Forest Stance");
                Assert.Equal("Lashing Branch", hero.Strikes.First(s => s.Weapon.Name == "Lashing Branch").Weapon.Name);
                Until(e, foe);
                e.Stride(new GridPos(8, 5));
                return foe.Position == new GridPos(4, 5) && e.Log.Any(l => l.Contains("oplata"));
            }, "Tangled Forest Stance");
        }

        [Fact]
        public void PrevailingPositionLeavesStance()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Monk", 10, 3, 5, null, "Tiger Stance", "Prevailing Position");
                MonsterCombatant foe = Foe(4, 5);
                Encounter e = Fight(hero, foe);
                Use(e, "Tiger Stance");
                Until(e, foe);
                foe.AddEffect(new ActiveEffect { Name = "test", End = EffectEnd.Never, Modifiers = { new EffectModifier("mod", ["attack"], 12, "status") } });
                e.Strike(hero, foe.Strikes[0]);
                return hero.Stance == null && hero.Actions.Reaction == 0;
            }, "Prevailing Position");
        }

        // ---------- bard ----------

        [Fact]
        public void CourageousAssaultLetsAllyStrike()
        {
            PlayerCombatant bard = Hero("Bard", 8, 3, 5, null, "Courageous Assault");
            PlayerCombatant friend = Hero("Fighter", 8, 5, 5, WeaponList.Longsword);
            Encounter e = Fight(bard, friend, Foe(6, 5));
            friend.Actions.RestoreReaction();
            Use(e, "Courageous Assault");
            Cast(e, SpellList.Named("Courageous Anthem"), bard);
            Assert.Contains(e.Log, l => l.Contains("Courageous Assault"));
            Assert.Equal(0, friend.Actions.Reaction);
        }

        [Fact]
        public void QuickenedCastingSavesOneActionOncePerDay()
        {
            PlayerCombatant bard = Hero("Bard", 10, 3, 5, null, "Quickened Casting");
            MonsterCombatant foe = Foe(6, 5);
            Encounter e = Fight(bard, foe);
            Spell spell = Known(bard, "Force Barrage");
            bard.Actions.UseMainAction(2);
            Assert.False(e.CastSpell(spell, foe, 1, 2).Success);
            Use(e, "Quickened Casting");
            Cast(e, spell, foe, 1, 2);
            Assert.Equal(0, bard.Actions.MainActions);
            Until(e, foe);
            Until(e, bard);
            Assert.False(e.UseAction(Encounter.AllActions.First(a => a.Name == "Quickened Casting"), null).Success);
        }

        [Fact]
        public void QuickenedCastingIgnoresStrongSpells()
        {
            PlayerCombatant bard = Hero("Bard", 10, 3, 5, null, "Quickened Casting");
            MonsterCombatant foe = Foe(6, 5);
            Encounter e = Fight(bard, foe);
            Spell spell = Known(bard, "Force Barrage");
            Use(e, "Quickened Casting");
            Cast(e, spell, foe, 5, 2);
            Assert.Equal(1, bard.Actions.MainActions);
        }

        // ---------- kapłan ----------

        [Fact]
        public void HealFeatsPunishUndead()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Cleric", 10, 3, 5, Mace, "Panic the Dead", "Cremate Undead");
                MonsterCombatant foe = Undead(5, 5);
                Encounter e = Fight(hero, foe);
                Cast(e, Known(hero, "Heal"), foe, 3, 2);
                if (!foe.Persistent.ContainsKey("fire"))
                    return false;
                return foe.LingeringValue(Condition.Frightened) == 1 || foe.HasImmunity("mental");
            }, "Panic the Dead i Cremate Undead");
        }

        [Fact]
        public void SapLifeHealsCaster()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Cleric", 10, 3, 5, Mace, "Sap Life");
                MonsterCombatant foe = Foe(5, 5);
                Encounter e = Fight(hero, foe);
                hero.Health.TakeDamage(20);
                int before = hero.Health.CurrentHp;
                Cast(e, Known(hero, "Harm"), foe, 3, 2);
                if (foe.Health.CurrentHp == 5000)
                    return false;
                Assert.Equal(before + 3, hero.Health.CurrentHp);
                return true;
            }, "Sap Life");
        }

        [Fact]
        public void SelectiveEnergySparesFriendsAndSkipsFoes()
        {
            PlayerCombatant hero = Hero("Cleric", 10, 5, 5, Mace, "Selective Energy");
            PlayerCombatant friend = Hero("Fighter", 10, 6, 5, WeaponList.Longsword);
            MonsterCombatant foe = Foe(5, 7);
            Encounter e = Fight(hero, friend, foe);
            foe.Health.TakeDamage(500);
            friend.Health.TakeDamage(30);
            int hurt = foe.Health.CurrentHp, low = friend.Health.CurrentHp;
            Cast(e, Known(hero, "Heal"), hero, 3, 3);
            Assert.Equal(hurt, foe.Health.CurrentHp);
            Assert.True(friend.Health.CurrentHp > low);
        }

        [Theory]
        [InlineData(1, 1)]
        [InlineData(5, 2)]
        public void DivineInfusionEmpowersHealedAlly(int rank, int dice)
        {
            PlayerCombatant hero = Hero("Cleric", 10, 3, 5, Mace, "Divine Infusion");
            PlayerCombatant friend = Hero("Fighter", 10, 4, 5, WeaponList.Longsword);
            Encounter e = Fight(hero, friend, Foe(8, 5));
            friend.Health.TakeDamage(60);
            Use(e, "Divine Infusion");
            Cast(e, Known(hero, "Heal"), friend, rank, 1);
            EffectModifier bonus = Assert.Single(friend.ModifiersOf("dice"));
            Assert.Equal((dice, 6, "vitality"), (bonus.Value, bonus.Die, bonus.Type));
            Until(e, friend);
            Assert.NotEmpty(friend.ModifiersOf("dice"));
            e.EndTurn();
            Assert.Empty(friend.ModifiersOf("dice"));
        }

        [Fact]
        public void MartyrNeverDropsCaster()
        {
            PlayerCombatant hero = Hero("Cleric", 10, 3, 5, Mace, "Martyr");
            PlayerCombatant friend = Hero("Fighter", 10, 4, 5, WeaponList.Longsword);
            Encounter e = Fight(hero, friend, Foe(8, 5));
            friend.Health.TakeDamage(friend.Health.CurrentHp - 1);
            hero.Health.TakeDamage(hero.Health.CurrentHp - 2);
            Use(e, "Martyr");
            Cast(e, Known(hero, "Heal"), friend, 5, 1);
            Assert.Equal(1, hero.Health.CurrentHp);
        }

        // ---------- champion, druid, łowca ----------

        [Fact]
        public void ShieldWardenBlocksForNeighbour()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Fighter", 8, 3, 5, WeaponList.Longsword, "Shield Warden");
                hero.Core.HasShield = true;
                PlayerCombatant friend = Hero("Wizard", 8, 4, 5);
                MonsterCombatant foe = Foe(5, 5);
                Encounter e = Fight(hero, friend, foe);
                e.RaiseShield();
                Until(e, foe);
                hero.ShieldRaised = true;
                hero.Actions.RestoreReaction();
                e.Strike(friend, foe.Strikes[0]);
                return e.Log.Any(l => l.Contains("osłaniając"));
            }, "Shield Warden");
        }

        [Fact]
        public void AuraOfCourageWeakensFear()
        {
            PlayerCombatant hero = Hero("Champion", 8, 3, 5, WeaponList.Longsword, "Aura of Courage");
            PlayerCombatant friend = Hero("Fighter", 8, 4, 5, WeaponList.Longsword);
            Encounter e = Fight(hero, friend, Foe(9, 5));
            friend.SetLingering(Condition.Frightened, 3);
            e.EndTurn();
            Assert.Equal(2, friend.LingeringValue(Condition.Frightened));
        }

        [Fact]
        public void FarShotDoublesIncrement()
        {
            PlayerCombatant plain = Hero("Ranger", 4, 0, 5, Shortbow), far = Hero("Ranger", 4, 0, 6, Shortbow, "Far Shot");
            MonsterCombatant foe = Foe(10, 5);
            Encounter e = Fight(plain, far, foe);
            Assert.Equal(e.StrikeReach(plain, foe, plain.Strikes[0]).RangeIncrement * 2, e.StrikeReach(far, foe, far.Strikes[0]).RangeIncrement);
        }

        [Fact]
        public void FavoredPreyPicksAnimalAtStart()
        {
            PlayerCombatant hero = Hero("Ranger", 4, 3, 5, WeaponList.Longsword, "Favored Prey");
            MonsterData data = MonsterList.All.First(m => m.Traits.Contains("animal") && m.Level == 1);
            MonsterCombatant wolf = new(MonsterList.StatblockOf(data), new GridPos(8, 5), "Zwierz");
            Encounter e = new(new BattleGrid(20, 12), [hero, Foe(6, 5), wolf]);
            e.Start();
            Assert.Equal(wolf, hero.Memory.Prey);
        }

        [Fact]
        public void WidenSpellReachesFurther()
        {
            PlayerCombatant hero = Hero("Druid", 8, 3, 5, null, "Widen Spell");
            Encounter e = Fight(hero, Foe(15, 11));
            Spell spell = Known(hero, "Breathe Fire");
            int before = e.SpellCells(spell, new GridPos(4, 5), 1, 2).Count;
            Use(e, "Widen Spell");
            Assert.True(e.SpellCells(spell, new GridPos(4, 5), 1, 2).Count > before);
        }

        [Fact]
        public void StormRetributionAnswersCriticalHit()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Druid", 8, 3, 5, null, "Storm Order", "Storm Retribution");
                MonsterCombatant foe = Foe(4, 5);
                Encounter e = Fight(hero, foe);
                int focus = hero.Core.FreeFocusPoints(hero.ClassStats);
                Until(e, foe);
                hero.Actions.RestoreReaction();
                hero.AddEffect(new ActiveEffect { Name = "test", End = EffectEnd.Never, Modifiers = { new EffectModifier("mod", ["ac"], -20, "status") } });
                e.Strike(hero, foe.Strikes[0]);
                if (!e.Log.Any(l => l.StartsWith("Storm Retribution!")))
                    return false;
                Assert.Equal(focus - 1, hero.Core.FreeFocusPoints(hero.ClassStats));
                return true;
            }, "Storm Retribution");
        }
    }
}
