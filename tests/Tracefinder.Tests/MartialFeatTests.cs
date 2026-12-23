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
    // Featy z EncounterMartialFeats. Wartości z danych Foundry, packs/pf2e/feats.
    public class MartialFeatTests
    {
        private static Equipment.Weapon Arm(string name) => WeaponList.All.First(w => w.Name == name);

        private static PlayerCombatant Hero(string cls, int level, int x, int y, string weapon = null, params string[] options)
        {
            PlayerCombatant hero = ItemSetup.Hero(cls, level, new GridPos(x, y), weapon == null ? null : Arm(weapon), options);
            foreach (string feat in options.Where(o => FeatList.ByName(o) != null))
                Assert.True(hero.Knows(feat), feat);
            hero.Health.SetMaxHp(5000);
            hero.Health.SetToMaxHp();
            return hero;
        }

        private static MonsterCombatant Foe(int x, int y, int hp = 5000, string name = "Bandyta") => ItemSetup.Foe(x, y, 1, hp, null, name);

        private static Encounter Fight(params Combatant[] units) => On(new BattleGrid(24, 12), units);

        private static Encounter On(BattleGrid grid, params Combatant[] units)
        {
            Encounter e = new(grid, units);
            e.Start();
            ItemSetup.Return(e, units[0]);
            return e;
        }

        private static ActionResult Use(Encounter e, string name, GridPos? at = null, StrikeOption strike = null)
        {
            ActionResult result = e.UseAction(Encounter.ActionNamed(name), at, strike);
            Assert.True(result.Success, $"{name}: {result.Message}");
            return result;
        }

        private static void Refused(Encounter e, string name, GridPos? at = null) => Assert.False(e.UseAction(Encounter.ActionNamed(name), at).Success, name);

        private static bool Logged(Encounter e, string text) => e.Log.Any(l => l.Contains(text));

        private static int Lost(Combatant unit) => unit.Health.MaxHp - unit.Health.CurrentHp;

        private static void Panache(Combatant unit) => unit.AddEffect(new ActiveEffect { Name = Combatant.PanacheName, Source = unit, End = EffectEnd.Never });

        // ---------- tarcza ----------

        private static (Encounter, PlayerCombatant, MonsterCombatant) Shielded(BattleGrid grid, params string[] feats)
        {
            PlayerCombatant hero = Hero("Fighter", 10, 5, 5, "Longsword", feats);
            hero.Core.TakeShield(ShopCatalog.SteelShield);
            MonsterCombatant foe = Foe(6, 5);
            Encounter e = On(grid, hero, foe);
            Assert.True(e.RaiseShield().Success);
            ItemSetup.Return(e, foe);
            return (e, hero, foe);
        }

        [Fact]
        public void AggressiveBlockPushesOrUnbalances()
        {
            ItemSetup.Eventually(() =>
            {
                (Encounter e, PlayerCombatant hero, MonsterCombatant foe) = Shielded(new BattleGrid(24, 12), "Aggressive Block");
                e.Strike(hero, foe.Strikes[0]);
                return Logged(e, "napiera tarczą") && foe.Position == new GridPos(7, 5);
            }, "odepchnięcie");
            ItemSetup.Eventually(() =>
            {
                BattleGrid grid = new(24, 12);
                for (int y = 0; y < 12; y++)
                    grid[new GridPos(7, y)] = TerrainType.Wall;
                (Encounter e, PlayerCombatant hero, MonsterCombatant foe) = Shielded(grid, "Aggressive Block", "Powerful Shove");
                e.Strike(hero, foe.Strikes[0]);
                return Logged(e, "traci równowagę") && foe.Position == new GridPos(6, 5) && foe.Has(Condition.OffGuard) && Lost(foe) == 4;
            }, "ściana");
        }

        [Fact]
        public void ReflexiveShieldAddsToReflexOnlyWhenRaised()
        {
            PlayerCombatant hero = Hero("Fighter", 10, 5, 5, "Longsword", "Reflexive Shield");
            hero.Core.TakeShield(ShopCatalog.SteelShield);
            Encounter e = Fight(hero, Foe(12, 5));
            int before = hero.SaveBonus(SaveType.Reflex), will = hero.SaveBonus(SaveType.Will);
            e.RaiseShield();
            Assert.Equal(before + 2, hero.SaveBonus(SaveType.Reflex));
            Assert.Equal(will, hero.SaveBonus(SaveType.Will));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ShieldedStrideAvoidsReactions(bool raised)
        {
            int provoked = 0;
            for (int seed = 0; seed < 5; seed++)
            {
                Dice.SetSeed(seed);
                PlayerCombatant hero = Hero("Fighter", 10, 5, 5, "Longsword", "Shielded Stride");
                hero.Core.TakeShield(ShopCatalog.SteelShield);
                PlayerCombatant rival = Rival(6, 5);
                Encounter e = Fight(hero, rival);
                if (raised)
                    e.RaiseShield();
                Assert.True(e.Stride(new GridPos(3, 5)).Success);
                provoked += Logged(e, "Reactive Strike!") ? 1 : 0;
            }
            Assert.Equal(raised ? 0 : 5, provoked);
        }

        // Wojownik po stronie wrogów, bo bandyta nie ma Reactive Strike
        private static PlayerCombatant Rival(int x, int y, params string[] feats)
        {
            return new Turncoat(Hero("Fighter", 5, x, y, "Longsword", feats));
        }

        private sealed class Turncoat : PlayerCombatant
        {
            public Turncoat(PlayerCombatant hero) : base(hero.Core, hero.ClassStats, hero.Position) => Side = Side.Enemies;
        }

        [Fact]
        public void BucklerDanceKeepsBucklerRaised()
        {
            PlayerCombatant hero = Hero("Swashbuckler", 10, 5, 5, "Rapier", "Buckler Dance", "Elegant Buckler");
            Encounter e = Fight(hero, Foe(12, 5));
            Refused(e, "Buckler Dance");
            hero.Core.TakeShield(ShopCatalog.Shields.First(s => s.Name == "Buckler"));
            int before = hero.ArmorClass;
            Use(e, "Buckler Dance");
            Assert.True(hero.ShieldRaised);
            Assert.Equal(2, hero.ShieldAcBonus);
            ItemSetup.Return(e, hero);
            Assert.True(hero.ShieldRaised);
            Assert.Equal(before, hero.ArmorClass - hero.CircumstanceBonus("ac"));
        }

        // ---------- wojownik ----------

        [Fact]
        public void BarrelingChargeRunsThroughEnemies()
        {
            ItemSetup.Eventually(() =>
            {
                BattleGrid grid = BattleGrid.Parse("############", "............", "############");
                PlayerCombatant hero = Hero("Fighter", 10, 1, 1, "Longsword", "Barreling Charge", "Overpowering Charge");
                MonsterCombatant barrier = Foe(3, 1, name: "Zawada"), target = Foe(6, 1);
                Encounter e = On(grid, hero, barrier, target);
                Use(e, "Barreling Charge", target.Position);
                Assert.True(hero.Position.X is 2 or 5);
                if (hero.Position.X == 2)
                    return false;
                Assert.True(Lost(barrier) is 4 or 8, $"{Lost(barrier)}");
                Assert.Equal(Lost(barrier) == 8, barrier.Has(Condition.OffGuard));
                Assert.Equal(1, hero.Actions.MainActions);
                return Lost(target) > 0;
            }, "szarża");
        }

        [Fact]
        public void SuddenLeapLandsNextToTargetOverWater()
        {
            ItemSetup.Eventually(() =>
            {
                BattleGrid grid = BattleGrid.Parse("############", ".~~~........", "############");
                PlayerCombatant hero = Hero("Fighter", 10, 0, 1, "Longsword", "Sudden Leap");
                MonsterCombatant foe = Foe(5, 1);
                Encounter e = On(grid, hero, foe);
                Use(e, "Sudden Leap", foe.Position);
                return hero.Position == new GridPos(4, 1) && Lost(foe) > 0;
            }, "skok");
        }

        [Fact]
        public void DisarmingTwistDisarmsOnHit()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Fighter", 10, 5, 5, "Longsword", "Disarming Twist");
                MonsterCombatant foe = Foe(6, 5);
                Encounter e = Fight(hero, foe);
                Refused(e, "Disarming Twist", foe.Position);
                e.Strike(foe, hero.Strikes[0]);
                Use(e, "Disarming Twist", foe.Position);
                return foe.DisarmedWeapon != null;
            }, "rozbrojenie");
        }

        [Fact]
        public void DisarmingStanceNeedsFreeHand()
        {
            PlayerCombatant hero = Hero("Fighter", 10, 5, 5, "Greatsword", "Disarming Stance");
            Encounter e = Fight(hero, Foe(6, 5));
            Refused(e, "Disarming Stance");
            PlayerCombatant other = Hero("Fighter", 10, 5, 5, "Longsword", "Disarming Stance");
            e = Fight(other, Foe(6, 5));
            Use(e, "Disarming Stance");
            Assert.Equal("Disarming Stance", other.Stance?.Feat);
        }

        [Theory]
        [InlineData("Greatsword", 1)]
        [InlineData("Longsword", 2)]
        public void FuriousFocusCountsOnceForTwoHanders(string weapon, int attacks)
        {
            Dice.SetSeed(3);
            PlayerCombatant hero = Hero("Fighter", 10, 5, 5, weapon, "Vicious Swing", "Furious Focus");
            MonsterCombatant foe = Foe(6, 5);
            Encounter e = Fight(hero, foe);
            if (weapon == "Longsword")
                hero.Core.TakeShield(ShopCatalog.SteelShield);
            Assert.True(e.Strike(foe, hero.Strikes[0], viciousSwing: true).Success);
            Assert.Equal(attacks, hero.Actions.AttacksThisTurn);
        }

        [Fact]
        public void CrashingSlamKnocksDownWithoutRoll()
        {
            int hits = 0;
            for (int seed = 0; seed < 25; seed++)
            {
                Dice.SetSeed(seed);
                PlayerCombatant hero = Hero("Fighter", 10, 5, 5, "Greatsword", "Slam Down", "Crashing Slam");
                MonsterCombatant foe = Foe(6, 5);
                Encounter e = Fight(hero, foe);
                Use(e, "Slam Down", foe.Position);
                Assert.Equal(2, hero.Actions.AttacksThisTurn);
                Assert.Equal(Lost(foe) > 0, foe.IsProne);
                hits += foe.IsProne ? 1 : 0;
            }
            Assert.True(hits > 10);
        }

        [Fact]
        public void FearsomeBruteScalesWithFear()
        {
            int Hit(int fear)
            {
                Dice.SetSeed(11);
                PlayerCombatant hero = Hero("Fighter", 10, 5, 5, "Longsword", "Fearsome Brute");
                MonsterCombatant foe = Foe(6, 5);
                foe.SetLingering(Condition.OffGuard, 1);
                Encounter e = Fight(hero, foe);
                foe.SetLingering(Condition.Frightened, fear);
                Dice.SetSeed(21);
                e.Strike(foe, hero.Strikes[0]);
                return Lost(foe);
            }
            int extra = Hit(1) - Hit(0);
            Assert.True(extra is 2 or 4, $"{Hit(0)} {Hit(1)}");
        }

        [Fact]
        public void FlingingChargeThrowsThenCloses()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Fighter", 10, 2, 5, "Javelin", "Flinging Charge");
                MonsterCombatant foe = Foe(7, 5);
                Encounter e = Fight(hero, foe);
                Use(e, "Flinging Charge", foe.Position);
                Assert.Equal(5, BattleGrid.DistanceFeet(hero, foe));
                return Lost(foe) > 0 && foe.Effects.Any(x => x.Name == "Flinging Charge");
            }, "rzut");
        }

        [Fact]
        public void TacticalReflexesGiveSecondReactiveStrike()
        {
            int Reactions(params string[] feats)
            {
                Dice.SetSeed(2);
                PlayerCombatant hero = Hero("Fighter", 10, 5, 5, "Longsword", feats);
                MonsterCombatant first = Foe(6, 5), second = Foe(4, 5, name: "Drugi"), third = Foe(5, 4, name: "Trzeci");
                Encounter e = Fight(hero, first, second, third);
                for (e.EndTurn(); e.Current != hero; e.EndTurn())
                {
                    GridPos at = e.Current.Position;
                    Assert.True(e.Stride(new GridPos(at.X + (e.Current == second ? -2 : 2), at.Y)).Success);
                }
                return e.Log.Count(l => l.StartsWith("Reactive Strike!"));
            }
            Assert.Equal(1, Reactions());
            Assert.Equal(2, Reactions("Tactical Reflexes"));
        }

        [Fact]
        public void DisorientingOpeningUnbalances()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Fighter", 10, 5, 5, "Longsword", "Disorienting Opening");
                MonsterCombatant foe = Foe(6, 5);
                Encounter e = Fight(hero, foe);
                ItemSetup.Return(e, foe);
                e.Stride(new GridPos(8, 5));
                return Lost(foe) > 0 && foe.Has(Condition.OffGuard);
            }, "off-guard");
        }

        [Fact]
        public void MobileShotStanceShootsWithoutProvoking()
        {
            PlayerCombatant hero = Hero("Fighter", 10, 5, 5, "Shortbow", "Mobile Shot Stance");
            PlayerCombatant rival = Rival(6, 5);
            Encounter e = Fight(hero, rival);
            Use(e, "Mobile Shot Stance");
            Assert.True(e.Strike(rival, hero.Strikes.First(s => s.Weapon.Name == "Shortbow")).Success);
            Assert.False(Logged(e, "Reactive Strike!"));
            ItemSetup.Return(e, rival);
            rival.IsProne = false;
            ActionResult moved = e.Stride(new GridPos(9, 5));
            Assert.True(moved.Success, moved.Message);
            Assert.Contains(e.Log, l => l.StartsWith("Reactive Strike!") && l.Contains("Shortbow"));
        }

        [Fact]
        public void BladeBrakeStopsPush()
        {
            PlayerCombatant hero = Hero("Fighter", 10, 5, 5, "Longsword", "Blade Brake");
            MonsterCombatant foe = Foe(6, 5);
            Encounter e = Fight(hero, foe);
            Assert.Equal(0, e.PushAway(foe, hero, 10));
            Assert.Equal(new GridPos(5, 5), hero.Position);
            Assert.Equal(10, e.PushAway(foe, hero, 10)); // reakcja już zużyta
            ItemSetup.Return(e, hero);
            Assert.Equal(5, e.PushAway(foe, hero, 20));
        }

        [Fact]
        public void CutFromTheAirAndDeflectionTurnHitsIntoMisses()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Fighter", 10, 5, 5, "Longsword", "Cut From the Air");
                PlayerCombatant archer = new Turncoat(Hero("Fighter", 10, 12, 5, "Shortbow"));
                Encounter e = Fight(archer, hero);
                e.Strike(hero, archer.Strikes.First(s => s.Weapon.Name == "Shortbow"));
                return Logged(e, "Cut From the Air") && Lost(hero) == 0;
            }, "strzał");
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant guard = Hero("Fighter", 10, 5, 5, "Longsword", "Guardian's Deflection (Fighter)");
                PlayerCombatant ally = Hero("Wizard", 10, 5, 6);
                PlayerCombatant rival = Rival(6, 6);
                Encounter e = Fight(rival, guard, ally);
                e.Strike(ally, rival.Strikes[0]);
                return Logged(e, "odbija cios wymierzony") && Lost(ally) == 0 && guard.Actions.Reaction == 0;
            }, "osłona sojusznika");
        }

        // ---------- barbarzyńca ----------

        [Fact]
        public void MomentOfClarityAllowsConcentration()
        {
            PlayerCombatant hero = Hero("Barbarian", 10, 5, 5, "Greataxe", "Moment of Clarity");
            Encounter e = Fight(hero, Foe(6, 5));
            if (!hero.IsRaging)
                Use(e, "Rage");
            Refused(e, "Demoralize", new GridPos(6, 5));
            Use(e, "Moment of Clarity");
            Use(e, "Demoralize", new GridPos(6, 5));
            ItemSetup.Return(e, hero);
            Refused(e, "Demoralize", new GridPos(6, 5));
        }

        [Fact]
        public void BullyFeatsHelpManeuversInRage()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Barbarian", 10, 5, 5, null, "Brutal Bully", "Furious Bully");
                MonsterCombatant foe = Foe(6, 5);
                Encounter e = Fight(hero, foe);
                if (!hero.IsRaging)
                    Use(e, "Rage");
                e.Shove(foe);
                return Lost(foe) == 4 && Logged(e, "Brutal Bully");
            }, "Brutal Bully");
        }

        [Fact]
        public void InnerStrengthReducesEnfeebled()
        {
            PlayerCombatant hero = Hero("Barbarian", 10, 5, 5, "Greataxe", "Inner Strength");
            Encounter e = Fight(hero, Foe(6, 5));
            if (!hero.IsRaging)
                Use(e, "Rage");
            Refused(e, "Inner Strength");
            hero.SetLingering(Condition.Enfeebled, 2);
            Use(e, "Inner Strength");
            Assert.Equal(1, hero.ConditionValue(Condition.Enfeebled));
        }

        [Fact]
        public void ComeAndGetMeTradesDefence()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Barbarian", 10, 5, 5, "Greataxe", "Come and Get Me");
                MonsterCombatant foe = Foe(6, 5);
                Encounter e = Fight(hero, foe);
                if (!hero.IsRaging)
                    Use(e, "Rage");
                Use(e, "Come and Get Me");
                Assert.True(hero.IsOffGuard);
                ItemSetup.Return(e, foe);
                e.Strike(hero, foe.Strikes[0]);
                bool opened = foe.Effects.Any(x => x.OffGuardTo == hero);
                ItemSetup.Return(e, hero);
                e.Strike(foe, hero.Strikes[0]);
                return opened && Logged(e, "tymczasowych HP.");
            }, "Come and Get Me");
        }

        [Fact]
        public void ShareRageKeepsConcentration()
        {
            PlayerCombatant hero = Hero("Barbarian", 10, 5, 5, "Greataxe", "Share Rage");
            PlayerCombatant ally = Hero("Fighter", 10, 5, 6, "Longsword");
            Encounter e = Fight(hero, ally, Foe(9, 5));
            if (!hero.IsRaging)
                Use(e, "Rage");
            Use(e, "Share Rage", ally.Position);
            Assert.True(ally.IsRaging);
            Refused(e, "Share Rage", ally.Position);
            ItemSetup.Return(e, ally);
            Use(e, "Seek");
        }

        [Fact]
        public void FuriousSprintGoesStraight()
        {
            BattleGrid grid = new(40, 5);
            PlayerCombatant hero = Hero("Barbarian", 10, 0, 2, "Greataxe", "Furious Sprint");
            Encounter e = On(grid, hero, Foe(39, 4));
            if (!hero.IsRaging)
                Use(e, "Rage");
            List<GridPos> cells = e.ActionCells(Encounter.ActionNamed("Furious Sprint"));
            int far = Math.Min(hero.SpeedFeet, 39);
            Assert.Contains(new GridPos(far, 2), cells);
            Assert.DoesNotContain(new GridPos(3, 3), cells);
            Use(e, "Furious Sprint", new GridPos(far, 2));
            Assert.Equal(new GridPos(far, 2), hero.Position);
        }

        [Fact]
        public void GreatCleaveChainsKills()
        {
            int Fallen(params string[] feats)
            {
                int best = 0;
                for (int seed = 0; seed < 40; seed++)
                {
                    Dice.SetSeed(seed);
                    PlayerCombatant hero = Hero("Barbarian", 10, 5, 5, "Greataxe", feats);
                    MonsterCombatant[] foes = [Foe(6, 4, 1), Foe(6, 5, 1, "B"), Foe(6, 6, 1, "C"), Foe(5, 6, 1, "D"), Foe(20, 5, 1, "E")];
                    Encounter e = Fight([hero, .. foes]);
                    if (!hero.IsRaging)
                        Use(e, "Rage");
                    e.Strike(foes[0], hero.Strikes[0]);
                    best = Math.Max(best, foes.Count(f => f.IsOut));
                }
                return best;
            }
            Assert.Equal(2, Fallen("Cleave"));
            Assert.Equal(4, Fallen("Cleave", "Great Cleave"));
        }

        [Fact]
        public void BlowsDeafenAndStun()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Barbarian", 10, 5, 5, "Mace", "Resounding Blow");
                MonsterCombatant foe = Foe(6, 5);
                Encounter e = Fight(hero, foe);
                if (!hero.IsRaging)
                    Use(e, "Rage");
                Use(e, "Resounding Blow", foe.Position);
                return foe.Has(Condition.Deafened);
            }, "Resounding Blow");
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Barbarian", 10, 5, 5, "Mace", "Silencing Strike");
                MonsterCombatant foe = ItemSetup.Foe(6, 5, 10);
                Encounter e = Fight(hero, foe);
                if (!hero.IsRaging)
                    Use(e, "Rage");
                Use(e, "Silencing Strike", foe.Position);
                return foe.Has(Condition.Stunned);
            }, "Silencing Strike");
        }

        [Fact]
        public void TangleOfBattleGrabsAfterCritical()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Barbarian", 10, 5, 5, "Mace", "Tangle of Battle");
                MonsterCombatant foe = Foe(6, 5);
                Encounter e = Fight(hero, foe);
                if (!hero.IsRaging)
                    Use(e, "Rage");
                e.Strike(foe, hero.Strikes[0]);
                return hero.Held == foe && hero.Actions.Reaction == 0;
            }, "chwyt");
        }

        [Fact]
        public void SensesHelpAgainstHiddenFoes()
        {
            PlayerCombatant hero = Hero("Barbarian", 10, 5, 5, "Greataxe", "Supernatural Senses");
            MonsterCombatant foe = Foe(6, 5);
            Encounter e = Fight(hero, foe);
            hero.Effects.RemoveAll(x => x.Name == Combatant.RageName);
            foe.HiddenFrom[hero] = true;
            Assert.Equal(11, e.ConcealmentDc(hero, foe));
            Use(e, "Rage");
            Assert.Equal(9, e.ConcealmentDc(hero, foe));
        }

        // ---------- mnich, łowca, łotrzyk ----------

        [Fact]
        public void WindingFlowMovesAndSteps()
        {
            PlayerCombatant hero = Hero("Monk", 10, 5, 5, null, "Winding Flow");
            Encounter e = Fight(hero, Foe(15, 5));
            Use(e, "Winding Flow");
            Assert.True(e.Stride(new GridPos(8, 5)).Success);
            Assert.True(e.Step(new GridPos(9, 5)).Success);
            Assert.Equal(2, hero.Actions.MainActions);
            Refused(e, "Winding Flow");
            ItemSetup.Return(e, hero);
            hero.IsProne = true;
            Use(e, "Winding Flow");
            Assert.False(hero.IsProne);
            Assert.True(e.Stride(new GridPos(8, 5)).Success);
            Assert.Equal(2, hero.Actions.MainActions);
        }

        [Fact]
        public void ProjectileSnatchingThrowsBack()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Monk", 10, 5, 5, null, "Deflect Projectile", "Projectile Snatching");
                PlayerCombatant archer = new Turncoat(Hero("Fighter", 10, 9, 5, "Shortbow"));
                Encounter e = Fight(archer, hero);
                e.Strike(hero, archer.Strikes.First(s => s.Weapon.Name == "Shortbow"));
                return Logged(e, "Projectile Snatching!") && Lost(archer) > 0;
            }, "odrzucony pocisk");
        }

        [Fact]
        public void WaterStepCrossesWater()
        {
            BattleGrid grid = BattleGrid.Parse("############", ".~~~........", "############");
            PlayerCombatant plain = Hero("Monk", 10, 0, 1);
            Assert.False(On(grid, plain, Foe(9, 1)).StrideTargets().ContainsKey(new GridPos(4, 1)));
            PlayerCombatant hero = Hero("Monk", 10, 0, 1, null, "Water Step");
            Assert.True(On(grid, hero, Foe(9, 1)).StrideTargets().ContainsKey(new GridPos(4, 1)));
        }

        [Theory]
        [InlineData("Ranger", "Quick Draw")]
        [InlineData("Swashbuckler", "Brandishing Draw")]
        public void DrawingGivesFreeStrike(string cls, string feat)
        {
            PlayerCombatant hero = Hero(cls, 10, 5, 5, null, feat);
            CarriedWeapon blade = new(Arm("Shortsword"));
            hero.Core.Inventory.Add(blade);
            MonsterCombatant foe = Foe(6, 5);
            Encounter e = Fight(hero, foe);
            Assert.True(e.EquipWeapon(blade).Success);
            Assert.True(e.Strike(foe, hero.Strikes.First(s => s.Weapon.Name == "Shortsword")).Success);
            Assert.Equal(2, hero.Actions.MainActions);
        }

        [Fact]
        public void PenetratingShotHitsBoth()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Ranger", 10, 2, 5, "Shortbow", "Penetrating Shot");
                MonsterCombatant screen = Foe(5, 5, name: "Zasłona"), prey = Foe(8, 5);
                Encounter e = Fight(hero, screen, prey);
                Refused(e, "Penetrating Shot", prey.Position);
                if (hero.Memory.Prey != prey)
                    Use(e, "Hunt Prey", prey.Position);
                Use(e, "Penetrating Shot", prey.Position);
                Assert.Equal(2, hero.Actions.AttacksThisTurn);
                return Lost(screen) > 0 && Lost(prey) > 0;
            }, "przestrzał");
        }

        [Fact]
        public void TrapFinderDefendsAgainstHazards()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Rogue", 10, 5, 5, "Rapier", "Trap Finder");
                PlayerCombatant other = Hero("Rogue", 10, 5, 7, "Rapier");
                Encounter e = Fight(hero, other, Foe(18, 5));
                Hazard trap = e.PlaceHazard(HazardList.All.First(h => h.Name == "Spear Launcher"), new GridPos(8, 5), true);
                e.GmFireHazard(trap, hero);
                e.GmFireHazard(trap, other);
                int Ac(string log) => int.Parse(System.Text.RegularExpressions.Regex.Match(log, @"AC (\d+)").Groups[1].Value);
                List<string> shots = e.Log.Where(l => l.Contains("AC ")).ToList();
                return shots.Count == 2 && Ac(shots[0]) == Ac(shots[1]) + 1;
            }, "premia do AC");
        }

        [Fact]
        public void TwinDistractionStupefies()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Rogue", 10, 5, 5, "Shortsword", "Twin Feint", "Twin Distraction");
                CarriedWeapon second = new(Arm("Shortsword"));
                hero.Core.Inventory.Add(second);
                hero.Core.OffHandWeapon = second;
                MonsterCombatant foe = Foe(6, 5);
                Encounter e = Fight(hero, foe);
                Use(e, "Twin Feint", foe.Position);
                return foe.Has(Condition.Stupefied);
            }, "ogłupienie");
        }

        [Fact]
        public void WatchYourBackLowersWillAgainstFear()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Rogue", 10, 5, 5, "Rapier", "Watch Your Back");
                MonsterCombatant foe = Foe(9, 5);
                Encounter e = Fight(hero, foe);
                int fear = foe.SaveBonus(SaveType.Will, "fear"), will = foe.SaveBonus(SaveType.Will), eyes = foe.Perception;
                Use(e, "Watch Your Back", foe.Position);
                return foe.SaveBonus(SaveType.Will, "fear") == fear - 2 && foe.SaveBonus(SaveType.Will) == will && foe.Perception == eyes + 2;
            }, "Watch Your Back");
        }

        [Fact]
        public void BullseyeIsSpentOnThrow()
        {
            PlayerCombatant hero = Hero("Rogue", 10, 5, 5, "Dagger", "Bullseye");
            MonsterCombatant foe = Foe(7, 5);
            Encounter e = Fight(hero, foe);
            Use(e, "Bullseye");
            Refused(e, "Bullseye");
            Assert.True(e.Strike(foe, hero.Strikes.First(s => s.Weapon.Name == "Dagger")).Success);
            Assert.DoesNotContain(hero.Effects, x => x.Name == "Bullseye");
        }

        // ---------- zawadiaka ----------

        [Fact]
        public void PenaltiesAreLighter()
        {
            PlayerCombatant hero = Hero("Swashbuckler", 10, 5, 5, "Rapier", "Agile Maneuvers", "Combination Finisher");
            MonsterCombatant foe = Foe(6, 5);
            Fight(hero, foe);
            hero.Effects.RemoveAll(x => x.Name == Combatant.PanacheName);
            StrikeSpec finisher = new() { IsFinisher = true };
            Assert.Equal(0, Encounter.ManeuverPenalty(hero, foe, false));
            hero.Actions.RegisterAttack();
            Assert.Equal(-4, Encounter.ManeuverPenalty(hero, foe, false));
            Panache(hero);
            Assert.Equal(-4, Encounter.ManeuverPenalty(hero, foe, false));
            Assert.Equal(-3, Encounter.ManeuverPenalty(hero, foe, true));
            Assert.Equal(-8, Encounter.FinisherPenalty(hero, foe, false, 2, finisher));
            Assert.Equal(-6, Encounter.FinisherPenalty(hero, foe, true, 3, finisher));
            Assert.Equal(-10, Encounter.FinisherPenalty(hero, foe, false, 2, StrikeSpec.Plain));
        }

        [Fact]
        public void AntagonizeHoldsFear()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Swashbuckler", 10, 5, 5, "Rapier", "Antagonize");
                MonsterCombatant foe = Foe(6, 5);
                Encounter e = Fight(hero, foe);
                Use(e, "Demoralize", foe.Position);
                if (!foe.Has(Condition.Frightened))
                    return false;
                for (int i = 0; i < 3; i++)
                    ItemSetup.Return(e, hero);
                Assert.Equal(1, foe.ConditionValue(Condition.Frightened));
                ItemSetup.Return(e, foe);
                e.Strike(hero, foe.Strikes[0]);
                e.EndTurn();
                Assert.Equal(0, foe.ConditionValue(Condition.Frightened));
                return true;
            }, "strach");
        }

        [Fact]
        public void FinishingFollowThroughKeepsPanache()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Swashbuckler", 10, 5, 5, "Rapier", "Finishing Follow-Through");
                MonsterCombatant foe = Foe(6, 5, 1);
                Encounter e = Fight(hero, foe, Foe(15, 5));
                Panache(hero);
                Use(e, "Confident Finisher", foe.Position);
                return foe.IsOut && hero.HasPanache;
            }, "panache");
        }

        [Theory]
        [InlineData("ręka", Condition.Enfeebled)]
        [InlineData("głowa", Condition.Stupefied)]
        [InlineData("nogi", null)]
        public void TargetingFinisherHinders(string part, Condition? harm)
        {
            foreach (bool critical in new[] { false, true })
            {
                ItemSetup.Eventually(() =>
                {
                    PlayerCombatant hero = Hero("Swashbuckler", 10, 5, 5, "Rapier", "Targeting Finisher");
                    MonsterCombatant foe = Foe(6, 5);
                    int speed = foe.SpeedFeet;
                    Encounter e = Fight(hero, foe);
                    Panache(hero);
                    Use(e, $"Targeting Finisher: {part}", foe.Position);
                    int Worth() => harm is Condition c ? foe.ConditionValue(c) : (speed - foe.SpeedFeet) / 5;
                    if (Worth() == 0 || Logged(e, "krytyczny sukces") != critical)
                        return false;
                    Assert.Equal(2, Worth());
                    ItemSetup.Return(e, hero);
                    Assert.Equal(2, Worth());
                    e.EndTurn();
                    Assert.Equal(critical ? 1 : 0, Worth());
                    return true;
                }, part);
            }
        }

        [Fact]
        public void VexingTumbleSlipsPastReactions()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Swashbuckler", 10, 5, 5, "Rapier", "Vexing Tumble");
                PlayerCombatant rival = Rival(6, 5);
                Encounter e = Fight(hero, rival);
                hero.Effects.RemoveAll(x => x.Name == Combatant.PanacheName);
                Use(e, "Vexing Tumble", new GridPos(4, 5));
                bool critical = rival.Effects.Any(x => x.OffGuardTo == hero);
                if (critical)
                    Assert.False(Logged(e, "Reactive Strike!"));
                return critical && hero.HasPanache && hero.Position == new GridPos(4, 5);
            }, "Vexing Tumble");
        }

        [Fact]
        public void DastardlyDashTripsForOneAction()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Swashbuckler", 10, 5, 5, "Rapier", "Dastardly Dash");
                MonsterCombatant foe = Foe(8, 5);
                Encounter e = Fight(hero, foe);
                Use(e, "Dastardly Dash", foe.Position);
                Assert.Equal(2, hero.Actions.MainActions);
                Assert.Equal(5, BattleGrid.DistanceFeet(hero, foe));
                return foe.IsProne;
            }, "Dastardly Dash");
        }

        [Fact]
        public void ThrownWeaponsServeFinishers()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Swashbuckler", 10, 5, 5, "Dagger", "Flying Blade", "Twirling Throw");
                MonsterCombatant foe = Foe(8, 5);
                Encounter e = Fight(hero, foe);
                Refused(e, "Twirling Throw", foe.Position);
                Panache(hero);
                Use(e, "Twirling Throw", foe.Position);
                // Same kości Precise Strike na 10 poziomie to co najmniej 3k6
                return Lost(foe) >= 15 && !hero.HasPanache;
            }, "Twirling Throw");
        }

        [Fact]
        public void DisarmingFlairGivesPanache()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Swashbuckler", 10, 5, 5, "Rapier", "Disarming Flair");
                MonsterCombatant foe = Foe(6, 5);
                Encounter e = Fight(hero, foe);
                hero.Effects.RemoveAll(x => x.Name == Combatant.PanacheName);
                Assert.True(e.Disarm(foe).Success);
                return foe.DisarmedWeapon != null && hero.HasPanache;
            }, "Disarming Flair");
        }

        [Fact]
        public void ReflexiveRiposteSparesReaction()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Swashbuckler", 10, 5, 5, "Rapier", "Reflexive Riposte");
                MonsterCombatant foe = Foe(6, 5);
                Encounter e = Fight(hero, foe);
                ItemSetup.Return(e, foe);
                e.Strike(hero, foe.Strikes[0]);
                return Logged(e, "Opportune Riposte!") && hero.Actions.Reaction == 1 && !hero.Memory.SpareRiposte;
            }, "Reflexive Riposte");
        }

        [Fact]
        public void TwistTheKnifeBleedsAfterSneakAttack()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Rogue", 10, 5, 5, "Rapier", "Twist the Knife");
                MonsterCombatant foe = Foe(6, 5);
                Encounter e = Fight(hero, foe);
                Refused(e, "Twist the Knife");
                foe.IsProne = true;
                e.Strike(foe, hero.Strikes[0]);
                if (Lost(foe) == 0)
                    return false;
                Use(e, "Twist the Knife");
                return foe.Persistent.ContainsKey("bleed");
            }, "krwawienie");
        }

        // ---------- premie stałe ----------

        [Fact]
        public void RageHelpsAgainstEmotionsAndHolds()
        {
            PlayerCombatant hero = Hero("Barbarian", 10, 5, 5, "Greataxe", "Draconic Arrogance", "Adrenaline Rush", "Raging Athlete");
            Encounter e = Fight(hero, Foe(15, 5));
            hero.Effects.RemoveAll(x => x.Name == Combatant.RageName);
            int calm = hero.SaveBonus(SaveType.Will, "emotion"), plain = hero.SaveBonus(SaveType.Will), escape = hero.Bonus("escape");
            int leap = e.ActionCells(Encounter.ActionNamed("Leap")).Max(p => BattleGrid.DistanceFeet(hero.Position, p));
            Use(e, "Rage");
            Assert.Equal(calm + 2, hero.SaveBonus(SaveType.Will, "emotion"));
            Assert.Equal(plain, hero.SaveBonus(SaveType.Will));
            Assert.Equal(escape + 1, hero.Bonus("escape"));
            Assert.Equal(leap + 5, e.ActionCells(Encounter.ActionNamed("Leap")).Max(p => BattleGrid.DistanceFeet(hero.Position, p)));
        }

        private static Turncoat Caster(string spell, int x, int y)
        {
            PlayerCombatant wizard = Hero("Wizard", 10, x, y);
            for (int rank = 1; rank <= 5; rank++)
                wizard.Core.KnownSpells.TryAdd(rank, new());
            Spell known = SpellList.Named(spell);
            wizard.Core.KnownSpells[Math.Max(known.BaseRank, 1)].Add(known.Id);
            return new Turncoat(wizard);
        }

        [Fact]
        public void ResoundingBraveryDoublesAgainstFear()
        {
            ItemSetup.Eventually(() =>
            {
                Turncoat wizard = Caster("Fear", 9, 5);
                PlayerCombatant hero = Hero("Fighter", 10, 5, 5, "Longsword", "Resounding Bravery");
                Encounter e = Fight(wizard, hero);
                int before = hero.SaveBonus(SaveType.Fortitude);
                ActionResult cast = e.CastSpell(SpellList.Named("Fear"), hero);
                Assert.True(cast.Success, cast.Message);
                if (!hero.Effects.Any(x => x.Name == "Resounding Bravery"))
                    return false;
                Assert.Equal(before + 2, hero.SaveBonus(SaveType.Fortitude));
                Assert.Equal(10, hero.TemporaryHp);
                return true;
            }, "Resounding Bravery");
        }

        [Fact]
        public void FlashyRollImprovesReflexSave()
        {
            ItemSetup.Eventually(() =>
            {
                Turncoat wizard = Caster("Fireball", 12, 5);
                PlayerCombatant hero = Hero("Swashbuckler", 10, 5, 5, "Rapier", "Flashy Roll");
                Encounter e = Fight(wizard, hero);
                ActionResult cast = e.CastSpell(SpellList.Named("Fireball"), hero);
                Assert.True(cast.Success, cast.Message);
                return Logged(e, "Flashy Roll") && hero.Actions.Reaction == 0;
            }, "Flashy Roll");
        }

        [Fact]
        public void MonsterWardenProtectsOnce()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Ranger", 10, 5, 5, "Shortsword", "Monster Hunter", "Monster Warden");
                PlayerCombatant ally = Hero("Fighter", 10, 5, 6, "Longsword");
                MonsterCombatant foe = Foe(6, 5);
                Encounter e = Fight(hero, ally, foe);
                if (hero.Memory.Prey != foe)
                    Use(e, "Hunt Prey", foe.Position);
                if (!ally.Effects.Any(x => x.Name == "Monster Warden"))
                    return false;
                ItemSetup.Return(e, foe);
                e.Strike(ally, foe.Strikes[0]);
                Assert.Contains($"AC {ally.ArmorClass + 2}", e.Log.Last(l => l.Contains("atakuje")));
                Assert.DoesNotContain(ally.Effects, x => x.Name == "Monster Warden");
                Assert.Contains(hero.Effects, x => x.Name == "Monster Warden");
                return true;
            }, "Monster Warden");
        }

        [Fact]
        public void AdditionalRecollectionChecksSecondFoe()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Ranger", 10, 5, 5, "Shortsword", "Additional Recollection");
                MonsterCombatant foe = Foe(6, 5), other = Foe(9, 5, name: "Drugi");
                Encounter e = Fight(hero, foe, other);
                if (hero.Memory.Prey != foe)
                    Use(e, "Hunt Prey", foe.Position);
                Use(e, "Recall Knowledge", foe.Position);
                return hero.Memory.Recalled.Contains(other);
            }, "Additional Recollection");
        }

        [Fact]
        public void ElegantBucklerRewardsFumble()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Swashbuckler", 10, 5, 5, "Rapier", "Elegant Buckler");
                hero.Core.TakeShield(ShopCatalog.Shields.First(s => s.Name == "Buckler"));
                MonsterCombatant foe = Foe(6, 5);
                Encounter e = Fight(hero, foe);
                e.RaiseShield();
                ItemSetup.Return(e, foe);
                hero.Effects.RemoveAll(x => x.Name == Combatant.PanacheName);
                hero.Actions.UseReaction(); // bez riposty, która też daje panache
                e.Strike(hero, foe.Strikes[0]);
                return Logged(e, "krytyczna porażka") && hero.HasPanache;
            }, "Elegant Buckler");
        }

        [Fact]
        public void PreciseFinisherDealsFullDamageOnMiss()
        {
            int Missed(params string[] feats)
            {
                int total = 0;
                for (int seed = 0; seed < 60; seed++)
                {
                    Dice.SetSeed(seed);
                    PlayerCombatant hero = Hero("Swashbuckler", 10, 5, 5, "Rapier", feats);
                    MonsterCombatant foe = ItemSetup.Foe(6, 5, 12);
                    Encounter e = Fight(hero, foe);
                    Panache(hero);
                    Dice.SetSeed(seed);
                    Use(e, "Confident Finisher", foe.Position);
                    if (e.Log.Any(l => l.Contains(": porażka") || l.Contains("— porażka") || l.Contains(" porażka")))
                        total += Lost(foe);
                }
                return total;
            }
            int half = Missed(), full = Missed("Precise Finisher");
            Assert.True(half > 0 && full > half * 1.7, $"{half} {full}");
        }

        [Fact]
        public void InstinctiveStrikeNeedsNoSight()
        {
            for (int seed = 0; seed < 20; seed++)
            {
                Dice.SetSeed(seed);
                PlayerCombatant hero = Hero("Barbarian", 10, 5, 5, "Greataxe", "Instinctive Strike");
                MonsterCombatant foe = Foe(6, 5);
                Encounter e = Fight(hero, foe);
                if (!hero.IsRaging)
                    Use(e, "Rage");
                foe.HiddenFrom[hero] = true;
                Assert.True(e.Strike(foe, hero.Strikes[0]).Success);
                Assert.True(Logged(e, "przeciw AC") || Logged(e, "AC "), string.Join("\n", e.Log.TakeLast(3)));
            }
        }
    }
}
