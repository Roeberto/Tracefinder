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
    // Featy z EncounterMasterFeats: klasy walczące na poziomach 12-20. Wartości z danych Foundry, packs/pf2e/feats.
    public class MasterFeatTests
    {
        private static PlayerCombatant Hero(string cls, int level, int x, int y, string weapon = null, params string[] options)
        {
            PlayerCombatant hero = ItemSetup.Hero(cls, level, new GridPos(x, y), weapon == null ? null : WeaponList.All.First(w => w.Name == weapon), cls == "Barbarian" ? [.. options, "Fury Instinct"] : options);
            foreach (string feat in options.Where(o => FeatList.ByName(o) != null))
                Assert.True(hero.Knows(feat), feat);
            hero.Health.SetMaxHp(5000);
            hero.Health.SetToMaxHp();
            return hero;
        }

        private static MonsterCombatant Foe(int x, int y, string name = "Bandyta", int level = 1) => ItemSetup.Foe(x, y, level, 5000, null, name);

        private static MonsterCombatant Monster(string name, int x, int y)
        {
            MonsterCombatant foe = new(MonsterList.StatblockOf(MonsterList.All.First(m => m.Name == name)), new GridPos(x, y));
            foe.Health.SetMaxHp(5000);
            foe.Health.SetToMaxHp();
            return foe;
        }

        private sealed class Turncoat : PlayerCombatant
        {
            public Turncoat(PlayerCombatant hero) : base(hero.Core, hero.ClassStats, hero.Position) => Side = Side.Enemies;
        }

        private static Encounter Fight(params Combatant[] units)
        {
            Encounter e = new(new BattleGrid(24, 12), units);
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

        private static readonly GridPos Near = new(6, 5);

        // Jeden bohater na (5,5) i wróg obok
        private static (Encounter E, PlayerCombatant Hero, MonsterCombatant Foe) Duel(string cls, string weapon, params string[] options)
        {
            PlayerCombatant hero = Hero(cls, 20, 5, 5, weapon, options);
            MonsterCombatant foe = Foe(6, 5);
            return (Fight(hero, foe), hero, foe);
        }

        private static (Encounter E, PlayerCombatant Hero, MonsterCombatant Foe) Twins(string cls, string weapon, params string[] options)
        {
            PlayerCombatant hero = Hero(cls, 20, 5, 5, weapon, options);
            hero.Core.OffHandWeapon = new CarriedWeapon(WeaponList.All.First(w => w.Name == weapon));
            hero.Core.Inventory.Add(hero.Core.OffHandWeapon);
            MonsterCombatant foe = Foe(6, 5);
            return (Fight(hero, foe), hero, foe);
        }

        // Od Quick-Tempered szał zaczyna się z walką
        private static void Rage(Encounter e)
        {
            if (!e.Current.IsRaging)
                Use(e, "Rage");
        }

        private static void Panache(Combatant unit) => unit.AddEffect(new ActiveEffect { Name = Combatant.PanacheName, Source = unit, End = EffectEnd.Never });

        private static StrikeOption Fist(Combatant unit) => unit.Strikes.First(s => s.Weapon.HasTrait<UnarmedTrait>());

        // ---------- wojownik ----------

        [Fact]
        public void BrutalFinishHurtsOnFailureAndEndsTurn()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Fighter", 20, 5, 5, "Greatsword", "Brutal Finish");
                MonsterCombatant foe = ItemSetup.Foe(6, 5, 18);
                Encounter e = Fight(hero, foe);
                Refused(e, "Brutal Finish", Near);
                Assert.True(e.Strike(foe, hero.Strikes[0]).Success);
                int before = Lost(foe);
                Use(e, "Brutal Finish", Near);
                Assert.Equal(0, hero.Actions.MainActions);
                return hero.Memory.LastStrike.Degree == DegreeOfSuccess.Failure && Lost(foe) - before is >= 2 and <= 24;
            }, "Brutal Finish");
        }

        [Fact]
        public void DashingStrikeNeedsNeighbour()
        {
            PlayerCombatant hero = Hero("Fighter", 20, 5, 5, "Longsword", "Dashing Strike");
            MonsterCombatant near = Foe(6, 5), far = Foe(10, 5, "Zbój");
            Encounter e = Fight(hero, near, far);
            Assert.True(e.Strike(near, hero.Strikes[0]).Success);
            Refused(e, "Dashing Strike", Near);
            Use(e, "Dashing Strike", far.Position);
            Assert.Same(far, hero.Memory.LastStrike.Target);
        }

        [Fact]
        public void IncredibleRicochetNeedsEarlierShot()
        {
            PlayerCombatant hero = Hero("Fighter", 20, 5, 5, "Longbow", "Incredible Ricochet");
            MonsterCombatant one = Foe(12, 5), two = Foe(12, 8, "Zbój");
            Encounter e = Fight(hero, one, two);
            Assert.True(e.Strike(one, hero.Strikes[0]).Success);
            Refused(e, "Incredible Ricochet", two.Position);
            Use(e, "Incredible Ricochet", one.Position);
        }

        [Fact]
        public void DesperateFinisherGivesOnePress()
        {
            (Encounter e, PlayerCombatant hero, MonsterCombatant foe) = Duel("Fighter", "Longsword", "Desperate Finisher", "Exacting Strike");
            Refused(e, "Desperate Finisher");
            for (int i = 0; i < 3; i++)
                Assert.True(e.Strike(foe, hero.Strikes[0]).Success);
            Use(e, "Desperate Finisher");
            Assert.Equal(0, hero.Actions.Reaction);
            Assert.False(e.Strike(foe, hero.Strikes[0]).Success);
            Use(e, "Exacting Strike", Near);
            Refused(e, "Exacting Strike", Near);
        }

        [Fact]
        public void DeterminationShrugsOffConditionOncePerDay()
        {
            (Encounter e, PlayerCombatant hero, _) = Duel("Fighter", "Longsword", "Determination");
            Refused(e, "Determination");
            hero.SetLingering(Condition.Frightened, 3);
            Use(e, "Determination");
            Assert.Equal(0, hero.ConditionValue(Condition.Frightened));
            hero.SetLingering(Condition.Frightened, 2);
            Refused(e, "Determination");
        }

        [Fact]
        public void GuidingFinishMovesFoe()
        {
            ItemSetup.Eventually(() =>
            {
                (Encounter e, PlayerCombatant hero, MonsterCombatant foe) = Duel("Fighter", "Longsword", "Guiding Finish");
                Assert.True(e.Strike(foe, hero.Strikes[0]).Success);
                Use(e, "Guiding Finish", Near);
                return foe.Position != Near && BattleGrid.DistanceFeet(hero, foe) <= 5;
            }, "Guiding Finish");
        }

        [Fact]
        public void TwoWeaponFlurryStrikesTwice()
        {
            (Encounter e, PlayerCombatant hero, MonsterCombatant foe) = Twins("Fighter", "Shortsword", "Two-Weapon Flurry");
            Assert.True(e.Strike(foe, hero.Strikes[0]).Success);
            Use(e, "Two-Weapon Flurry", Near);
            Assert.Equal(3, hero.Actions.AttacksThisTurn);
            Assert.Equal(1, hero.Actions.MainActions);
        }

        [Fact]
        public void OverwhelmingBlowCritsAndStuns()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Fighter", 16, 5, 5, "Longsword", "Overwhelming Blow");
                MonsterCombatant foe = ItemSetup.Foe(6, 5, 18);
                Encounter e = Fight(hero, foe);
                Use(e, "Overwhelming Blow", Near);
                Assert.True(hero.IsOffGuard);
                Assert.Equal(1, hero.LingeringValue(Condition.Stunned));
                Assert.Equal(3, hero.Actions.AttacksThisTurn);
                Check.Result roll = hero.Memory.LastStrike.Roll;
                return roll.Natural < 20 && roll.Total >= roll.Dc && roll.Total < roll.Dc + 10 && hero.Memory.LastStrike.Critical;
            }, "Overwhelming Blow");
        }

        [Fact]
        public void ImpossibleVolleyHitsGroup()
        {
            PlayerCombatant hero = Hero("Fighter", 20, 1, 5, "Longbow", "Impossible Volley");
            MonsterCombatant one = Foe(12, 5), two = Foe(13, 6, "Zbój"), far = Foe(20, 10, "Rabuś");
            Encounter e = Fight(hero, one, two, far);
            Use(e, "Impossible Volley", one.Position);
            Assert.Equal(2, hero.Memory.AttackedThisTurn.Count);
            Assert.Equal(2, hero.Actions.AttacksThisTurn);
        }

        [Fact]
        public void FlingingShovePushesTwiceAsFar()
        {
            ItemSetup.Eventually(() =>
            {
                (Encounter e, PlayerCombatant hero, MonsterCombatant foe) = Duel("Fighter", "Greatsword", "Flinging Shove", "Brutish Shove");
                Assert.True(e.Strike(foe, hero.Strikes[0]).Success);
                Use(e, "Brutish Shove", Near);
                int moved = BattleGrid.DistanceFeet(foe.Position, Near);
                return hero.Memory.LastStrike.Degree == DegreeOfSuccess.CriticalSuccess ? moved == 20 : false;
            }, "Flinging Shove");
        }

        [Theory]
        [InlineData("Dueling Dance (Fighter)", "Longsword", false, 2)]
        [InlineData("Twinned Defense (Fighter)", "Shortsword", true, 1)]
        public void ParryStancesGiveArmor(string feat, string weapon, bool pair, int bonus)
        {
            (Encounter e, PlayerCombatant hero, _) = pair ? Twins("Fighter", weapon, feat) : Duel("Fighter", weapon, feat);
            int before = hero.ArmorClass;
            Use(e, feat);
            Assert.Equal(before + bonus, hero.ArmorClass);
            ItemSetup.Return(e, hero);
            Assert.Equal(before + bonus, hero.ArmorClass);
        }

        [Fact]
        public void ParagonsGuardKeepsShieldUp()
        {
            PlayerCombatant hero = Hero("Fighter", 20, 5, 5, "Longsword", "Paragon's Guard");
            Encounter e = Fight(hero, Foe(6, 5));
            Refused(e, "Paragon's Guard");
            hero.Core.TakeShield(ShopCatalog.SteelShield);
            Use(e, "Paragon's Guard");
            Assert.True(hero.ShieldRaised);
            ItemSetup.Return(e, hero);
            Assert.True(hero.ShieldRaised);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void LungingStanceReachesFurther(bool stance)
        {
            PlayerCombatant hero = Hero("Fighter", 20, 5, 5, "Longsword", "Lunging Stance");
            MonsterCombatant foe = Foe(7, 5);
            Encounter e = Fight(hero, foe);
            if (stance)
                Use(e, "Lunging Stance");
            ItemSetup.Return(e, foe);
            e.Stride(new GridPos(10, 5));
            Assert.Equal(stance, Logged(e, "Reactive Strike!"));
        }

        [Fact]
        public void GracefulPoiseCountsDoubleSliceOnce()
        {
            (Encounter e, PlayerCombatant hero, _) = Twins("Fighter", "Shortsword", "Graceful Poise", "Double Slice");
            Use(e, "Graceful Poise");
            Use(e, "Double Slice", Near);
            Assert.Equal(1, hero.Actions.AttacksThisTurn);
        }

        [Fact]
        public void MultishotStanceEndsOnMove()
        {
            PlayerCombatant hero = Hero("Fighter", 20, 5, 5, "Longbow", "Multishot Stance", "Double Shot");
            Encounter e = Fight(hero, Foe(14, 5), Foe(14, 7, "Zbój"));
            Use(e, "Multishot Stance");
            Assert.NotNull(hero.Stance);
            Use(e, "Double Shot", new GridPos(14, 5));
            ItemSetup.Return(e, hero);
            Assert.NotNull(hero.Stance);
            e.Stride(new GridPos(5, 7));
            Assert.Null(hero.Stance);
        }

        [Theory]
        [InlineData("Dueling Riposte", "Improved Dueling Riposte", "Longsword", false)]
        [InlineData("Twin Riposte", "Improved Twin Riposte (Fighter)", "Shortsword", true)]
        public void ImprovedRipostesNeedNoParry(string riposte, string improved, string weapon, bool pair)
        {
            ItemSetup.Eventually(() =>
            {
                (Encounter e, PlayerCombatant hero, MonsterCombatant foe) = pair ? Twins("Fighter", weapon, riposte, improved) : Duel("Fighter", weapon, riposte, improved);
                ItemSetup.Return(e, foe);
                e.Strike(hero, foe.Strikes[0]);
                return Logged(e, riposte + "!") && hero.Actions.Reaction == 1;
            }, improved);
        }

        [Fact]
        public void GuidingRiposteMovesFoe()
        {
            ItemSetup.Eventually(() =>
            {
                (Encounter e, PlayerCombatant hero, MonsterCombatant foe) = Duel("Fighter", "Longsword", "Dueling Riposte", "Improved Dueling Riposte", "Guiding Riposte");
                ItemSetup.Return(e, foe);
                e.Strike(hero, foe.Strikes[0]);
                return Logged(e, "prowadzi") && foe.Position != Near;
            }, "Guiding Riposte");
        }

        [Theory]
        [InlineData("Fighter", "Opening Stance", "Dueling Dance (Fighter)")]
        [InlineData("Monk", "Reflexive Stance", "Crane Stance")]
        public void StanceBeginsWithFight(string cls, string feat, string stance)
        {
            PlayerCombatant hero = Hero(cls, 20, 5, 5, cls == "Monk" ? null : "Longsword", feat, stance);
            Encounter e = new(new BattleGrid(24, 12), [hero, Foe(9, 5)]);
            e.Start();
            Assert.Equal(stance, hero.Stance?.Feat);
        }

        [Fact]
        public void SavageCriticalOnNineteen()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Fighter", 20, 5, 5, "Longsword", "Savage Critical");
                Assert.Equal(ProficiencyRank.Legendary, hero.Core.GetWeaponRank(hero.Strikes[0].Weapon, hero.ClassStats));
                Encounter e = Fight(hero, ItemSetup.Foe(6, 5, 20));
                Combatant foe = e.Combatants.First(c => c != hero);
                ActiveEffect shell = new() { Name = "Skorupa", Source = foe, End = EffectEnd.Never };
                shell.Modifiers.Add(new EffectModifier("mod", ["ac"], 45 - foe.ArmorClass));
                foe.AddEffect(shell);
                e.Strike(foe, hero.Strikes[0]);
                return hero.Memory.LastStrike.Roll is { Natural: 19 } && Logged(e, "Savage Critical");
            }, "Savage Critical");
        }

        [Fact]
        public void SmashFromTheAirStopsSpellAttack()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Fighter", 20, 5, 5, "Longsword", "Smash from the Air", "Cut From the Air");
                Turncoat mage = new(Hero("Wizard", 20, 12, 5));
                Encounter e = Fight(mage, hero);
                Spell ray = SpellList.Named("Ignition");
                mage.Core.KnownSpells.TryAdd(0, new());
                mage.Core.KnownSpells[0].Add(ray.Id);
                Assert.True(e.CastSpell(ray, hero).Success);
                return Logged(e, "odbija zaklęcie");
            }, "Smash from the Air");
        }

        [Fact]
        public void BoundlessReprisalsRestoresReaction()
        {
            (Encounter e, PlayerCombatant hero, MonsterCombatant foe) = Duel("Fighter", "Longsword", "Boundless Reprisals");
            hero.Actions.UseReaction();
            ItemSetup.Return(e, foe);
            Assert.Equal(1, hero.Actions.Reaction);
        }

        [Fact]
        public void PermanentQuickness()
        {
            (_, PlayerCombatant fighter, _) = Duel("Fighter", "Longsword", "Weapon Supremacy");
            Assert.Equal(1, fighter.Actions.FreeStrikes);
            (_, PlayerCombatant monk, _) = Duel("Monk", null, "Enduring Quickness");
            Assert.Equal(1, monk.Actions.FreeMoves);
            (Encounter e, PlayerCombatant rogue, MonsterCombatant foe) = Duel("Swashbuckler", "Rapier", "Panache Paragon", "Braggart");
            Use(e, "Demoralize", foe.Position);
            Assert.Equal(3, rogue.Actions.MainActions);
        }

        // ---------- barbarzyńca ----------

        [Theory]
        [InlineData("Dragon's Rage Wings", "fly")]
        [InlineData("Giant's Lunge", "giantlunge")]
        public void RageShapesEndWithRage(string feat, string kind)
        {
            PlayerCombatant hero = Hero("Barbarian", 20, 5, 5, "Longsword", feat);
            MonsterCombatant foe = Foe(7, 5);
            Encounter e = Fight(hero, foe);
            Rage(e);
            Use(e, feat);
            Assert.True(hero.HasModifier(kind));
            Assert.Equal(kind == "giantlunge", e.StrikeReach(hero, foe, hero.Strikes[0]).Refusal == null);
        }

        [Fact]
        public void EmbraceThePainGrabs()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Barbarian", 20, 5, 5, "Longsword", "Embrace the Pain");
                MonsterCombatant foe = ItemSetup.Foe(6, 5, 20);
                Encounter e = Fight(hero, foe);
                Rage(e);
                hero.AbsorbWithTemporaryHp(1000);
                ItemSetup.Return(e, foe);
                e.Strike(hero, foe.Strikes[0]);
                return hero.Held == foe && Logged(e, "Embrace the Pain!");
            }, "Embrace the Pain");
        }

        [Fact]
        public void FuriousGrabHoldsStruckFoe()
        {
            ItemSetup.Eventually(() =>
            {
                (Encounter e, PlayerCombatant hero, MonsterCombatant foe) = Duel("Barbarian", "Longsword", "Furious Grab");
                Rage(e);
                e.Strike(foe, hero.Strikes[0]);
                if (!hero.Memory.LastStrike.Hit)
                    return false;
                Use(e, "Furious Grab");
                return hero.Held == foe;
            }, "Furious Grab");
        }

        // Starszy feat, bez którego losowe walki prawie nigdy nie dają okazji
        [Fact]
        public void FollowUpAssaultAfterMiss()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Barbarian", 20, 5, 5, "Longsword", "Follow-Up Assault");
                MonsterCombatant foe = ItemSetup.Foe(6, 5, 20);
                Encounter e = Fight(hero, foe);
                Rage(e);
                Refused(e, "Follow-Up Assault", Near);
                e.Strike(foe, hero.Strikes[0]);
                if (hero.Memory.LastStrike.Hit)
                {
                    Refused(e, "Follow-Up Assault", Near);
                    return false;
                }
                int bonus = hero.AttackBonus(hero.Strikes[0], false);
                Use(e, "Follow-Up Assault", Near);
                Check.Result roll = hero.Memory.LastStrike.Roll;
                Assert.Equal(bonus - 5 + 1, roll.Total - roll.Natural);
                return hero.Memory.LastStrike.Hit;
            }, "Follow-Up Assault");
        }

        [Fact]
        public void PredatorsPounceRunsAndStrikes()
        {
            PlayerCombatant hero = Hero("Barbarian", 20, 5, 5, "Longsword", "Predator's Pounce");
            MonsterCombatant foe = Foe(9, 5);
            Encounter e = Fight(hero, foe);
            Rage(e);
            Use(e, "Predator's Pounce", foe.Position);
            Assert.Equal(2, hero.Actions.MainActions);
            Assert.Same(foe, hero.Memory.LastStrike.Target);
        }

        [Fact]
        public void SpiritsWrathHitsFromAfar()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Barbarian", 20, 1, 5, "Longsword", "Spirit's Wrath");
                MonsterCombatant foe = Foe(20, 5);
                Encounter e = Fight(hero, foe);
                Rage(e);
                Use(e, "Spirit's Wrath", foe.Position);
                return Lost(foe) >= 14 && foe.ConditionValue(Condition.Frightened) == 1;
            }, "Spirit's Wrath");
        }

        private static void Enchant(Combatant unit)
        {
            unit.AddEffect(new ActiveEffect { Name = "Haste", Source = unit, Spell = SpellList.Named("Haste"), Rank = 3, Dc = 15, End = EffectEnd.Never });
        }

        [Fact]
        public void SunderSpellOncePerTarget()
        {
            ItemSetup.Eventually(() =>
            {
                (Encounter e, _, MonsterCombatant foe) = Duel("Barbarian", "Longsword", "Sunder Spell");
                Rage(e);
                Enchant(foe);
                Use(e, "Sunder Spell", Near);
                Refused(e, "Sunder Spell", Near);
                return foe.Effects.All(x => x.Name != "Haste");
            }, "Sunder Spell");
        }

        [Fact]
        public void TitansStatureReachesFurther()
        {
            (Encounter e, PlayerCombatant hero, _) = Duel("Barbarian", "Longsword", "Giant's Stature", "Titan's Stature");
            Rage(e);
            Use(e, "Giant's Stature");
            Assert.Equal(10, hero.ModifierValue("reach"));
        }

        [Theory]
        [InlineData("Trip")]
        [InlineData("Shove")]
        public void UnbalancingSweepTriesThree(string manoeuvre)
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Barbarian", 20, 5, 5, null, "Unbalancing Sweep");
                Encounter e = Fight(hero, Foe(6, 5), Foe(5, 6, "Zbój"), Foe(4, 5, "Rabuś"));
                Rage(e);
                ItemSetup.Return(e, hero);
                Use(e, "Unbalancing Sweep: " + manoeuvre);
                Assert.Equal(3, hero.Actions.AttacksThisTurn);
                return manoeuvre == "Trip" ? e.Combatants.Count(c => c.IsProne && c != hero) == 3 : e.Combatants.Count(c => c != hero && BattleGrid.DistanceFeet(c, hero) > 5) == 3;
            }, manoeuvre);
        }

        [Fact]
        public void AwesomeBlowFlattens()
        {
            ItemSetup.Eventually(() =>
            {
                (Encounter e, PlayerCombatant hero, MonsterCombatant foe) = Duel("Barbarian", "Longsword", "Knockback", "Awesome Blow");
                Rage(e);
                e.Strike(foe, hero.Strikes[0]);
                if (!hero.Memory.LastStrike.Hit)
                    return false;
                Use(e, "Knockback");
                return foe.IsProne && BattleGrid.DistanceFeet(foe, hero) >= 10;
            }, "Awesome Blow");
        }

        [Fact]
        public void ImpaledFoeBleedsWhenFreed()
        {
            ItemSetup.Eventually(() =>
            {
                (Encounter e, PlayerCombatant hero, MonsterCombatant foe) = Duel("Barbarian", "Shortsword", "Impaling Thrust");
                Rage(e);
                Use(e, "Impaling Thrust", Near);
                if (hero.Held != foe)
                    return false;
                ItemSetup.Return(e, hero);
                ItemSetup.Return(e, hero);
                Assert.Same(foe, hero.Held);
                Assert.False(foe.Persistent.ContainsKey("bleed"));
                Assert.True(e.Strike(foe, hero.Strikes.First(s => s.Carried != null)).Success);
                Assert.Null(hero.Held);
                Assert.True(foe.Persistent.ContainsKey("bleed"));
                return true;
            }, "Impaling Thrust");
        }

        [Theory]
        [InlineData("Vengeful Strike")]
        [InlineData("Furious Vengeance")]
        public void BarbarianAnswersBlows(string feat)
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Barbarian", 20, 5, 5, "Longsword", feat, "Come and Get Me");
                MonsterCombatant foe = ItemSetup.Foe(6, 5, 20);
                Encounter e = Fight(hero, foe);
                Rage(e);
                if (feat == "Vengeful Strike")
                    Use(e, "Come and Get Me");
                ItemSetup.Return(e, foe);
                e.Strike(hero, foe.Strikes[0]);
                return Logged(e, feat + "!");
            }, feat);
        }

        [Fact]
        public void ThrashSpreadsAndThrows()
        {
            PlayerCombatant hero = Hero("Barbarian", 20, 5, 5, null, "Thrash", "Collateral Thrash", "Whirlwind Toss");
            MonsterCombatant held = Foe(6, 5), other = Foe(7, 5, "Zbój");
            Encounter e = Fight(hero, held, other);
            Rage(e);
            Refused(e, "Whirlwind Toss");
            hero.Hold(held, false);
            ItemSetup.Eventually(() =>
            {
                ItemSetup.Return(e, hero);
                Rage(e);
                hero.Hold(held, false);
                Use(e, "Thrash");
                return Lost(held) > 0 && Lost(other) > 0;
            }, "Collateral Thrash");
            other.Position = new GridPos(5, 7);
            ItemSetup.Return(e, hero);
            Rage(e);
            hero.Hold(held, false);
            Use(e, "Whirlwind Toss");
            Assert.Null(hero.Held);
            Assert.True(held.IsProne);
            Assert.True(BattleGrid.DistanceFeet(held, hero) >= 15);
        }

        [Fact]
        public void DesperateWrathWorksBelowHalf()
        {
            (Encounter e, PlayerCombatant hero, _) = Duel("Barbarian", "Longsword", "Desperate Wrath");
            Rage(e);
            ItemSetup.Return(e, hero);
            Refused(e, "Desperate Wrath");
            hero.AbsorbWithTemporaryHp(1000);
            hero.Health.TakeDamage(3000);
            int attack = hero.AttackBonus(hero.Strikes[0], false), armor = hero.ArmorClass;
            Use(e, "Desperate Wrath");
            Assert.Equal(attack + 2, hero.AttackBonus(hero.Strikes[0], false));
            Assert.Equal(armor - 1, hero.ArmorClass);
            hero.Health.HealDamage(3000);
            ItemSetup.Return(e, hero);
            Assert.Equal(attack, hero.AttackBonus(hero.Strikes[0], false));
        }

        [Fact]
        public void PenetratingProjectileHitsLine()
        {
            PlayerCombatant hero = Hero("Barbarian", 20, 5, 5, "Spear", "Penetrating Projectile");
            MonsterCombatant one = Foe(8, 5), two = Foe(10, 5, "Zbój"), aside = Foe(8, 9, "Rabuś");
            Encounter e = Fight(hero, one, two, aside);
            Rage(e);
            Use(e, "Penetrating Projectile", one.Position);
            Assert.Equal(new HashSet<Combatant> { one, two }, hero.Memory.AttackedThisTurn);
        }

        [Fact]
        public void HardnessYieldsToStrongBlows()
        {
            string name = MonsterList.All.First(m => MonsterList.StatblockOf(m) is { } s && new MonsterCombatant(s, new GridPos(6, 5)).Hardness >= 10).Name;
            int hardness = Monster(name, 6, 5).Hardness;
            int Dealt(string cls, string action, bool rage, params string[] feats)
            {
                PlayerCombatant hero = Hero(cls, 20, 5, 5, cls == "Monk" ? null : "Longsword", feats);
                MonsterCombatant golem = Monster(name, 6, 5);
                Encounter e = Fight(hero, golem);
                if (rage)
                    Rage(e);
                return e.DealDamage(hero, golem, [new DamagePart(100, "bludgeoning")], tags: action == null ? null : [action]);
            }
            int plain = Dealt("Barbarian", null, false);
            Assert.Equal(plain + 10, Dealt("Barbarian", "shatter-10", false));
            Assert.Equal(plain + 5, Dealt("Barbarian", "shatter-5", false));
            Assert.Equal(plain + hardness - hardness / 2, Dealt("Monk", "half-hardness", false));
        }

        [Fact]
        public void BrutalCriticalBleeds()
        {
            ItemSetup.Eventually(() =>
            {
                (Encounter e, PlayerCombatant hero, MonsterCombatant foe) = Duel("Barbarian", "Longsword", "Brutal Critical");
                e.Strike(foe, hero.Strikes[0]);
                if (!hero.Memory.LastStrike.Critical)
                    return false;
                Assert.Equal("2d8", foe.Persistent["bleed"].Formula);
                return true;
            }, "Brutal Critical");
        }

        [Fact]
        public void PerfectClarityBurnsRage()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Barbarian", 20, 5, 5, "Longsword", "Perfect Clarity");
                Encounter e = Fight(hero, ItemSetup.Foe(6, 5, 20));
                Rage(e);
                Use(e, "Perfect Clarity");
                e.Strike(e.Combatants.First(c => c != hero), hero.Strikes[0]);
                return Logged(e, "Perfect Clarity!") && !hero.IsRaging && !hero.HasModifier("perfectclarity");
            }, "Perfect Clarity");
        }

        [Fact]
        public void ViciousEviscerationDrains()
        {
            ItemSetup.Eventually(() =>
            {
                (Encounter e, _, MonsterCombatant foe) = Duel("Barbarian", "Longsword", "Vicious Evisceration");
                Rage(e);
                Use(e, "Vicious Evisceration", Near);
                return foe.ConditionValue(Condition.Drained) == 2;
            }, "Vicious Evisceration");
        }

        [Theory]
        [InlineData("Barbarian", "Annihilating Swing", "Longsword")]
        [InlineData("Monk", "Shattering Strike (Monk)", null)]
        public void ResistanceIsBypassed(string cls, string feat, string weapon)
        {
            ItemSetup.Eventually(() =>
            {
                (Encounter e, _, MonsterCombatant foe) = Duel(cls, weapon, feat);
                ActiveEffect hide = new() { Name = "Skóra", Source = foe, End = EffectEnd.Never };
                hide.Modifiers.Add(new EffectModifier("res", ["all"], 1000));
                foe.AddEffect(hide);
                Use(e, feat, Near);
                return Lost(foe) > 0;
            }, feat);
        }

        [Fact]
        public void ContagiousRageHasNoLimit()
        {
            PlayerCombatant hero = Hero("Barbarian", 20, 5, 5, "Longsword", "Share Rage", "Contagious Rage"), one = Hero("Rogue", 10, 5, 6), two = Hero("Rogue", 10, 5, 7);
            Encounter e = Fight(hero, one, two, Foe(12, 5));
            Rage(e);
            Use(e, "Share Rage", one.Position);
            Use(e, "Share Rage", two.Position);
            Assert.True(one.IsRaging && two.IsRaging);
        }

        [Theory]
        [InlineData("Barbarian", "Unstoppable Juggernaut")]
        [InlineData("Swashbuckler", "Cheat Death")]
        [InlineData("Rogue", "Defensive Roll")]
        public void SurvivesDeadlyBlow(string cls, string feat)
        {
            (Encounter e, PlayerCombatant hero, MonsterCombatant foe) = Duel(cls, "Longsword", feat);
            if (cls == "Barbarian")
                Rage(e);
            hero.AbsorbWithTemporaryHp(1000);
            hero.Health.TakeDamage(4900);
            e.DealDamage(foe, hero, [new DamagePart(150, "slashing")]);
            Assert.False(hero.IsOut);
            Assert.Equal(feat == "Defensive Roll" ? 25 : 1, hero.Health.CurrentHp);
            if (feat == "Cheat Death")
                Assert.True(hero.HasPanache && hero.LingeringValue(Condition.Doomed) == 1);
            if (cls == "Barbarian")
                Assert.True(!hero.IsRaging && hero.Health.Wounded == 2);
        }

        // ---------- mnich ----------

        [Fact]
        public void DisruptQiDrainsLife()
        {
            ItemSetup.Eventually(() =>
            {
                (Encounter e, _, MonsterCombatant foe) = Duel("Monk", null, "Disrupt Qi");
                Use(e, "Disrupt Qi", Near);
                return foe.Persistent.ContainsKey("void") && foe.ConditionValue(Condition.Enfeebled) == 1;
            }, "Disrupt Qi");
        }

        [Fact]
        public void DodgingRollResistsBlast()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Monk", 20, 5, 5, null, "Dodging Roll");
                Turncoat mage = new(Hero("Wizard", 20, 14, 5));
                Encounter e = Fight(mage, hero);
                Spell fireball = SpellList.Named("Fireball");
                mage.Core.KnownSpells.TryAdd(3, new());
                mage.Core.KnownSpells[3].Add(fireball.Id);
                Assert.True(e.CastSpell(fireball, hero, 3).Success);
                return Logged(e, "turla się") && hero.Effects.All(x => x.Name != "Dodging Roll");
            }, "Dodging Roll");
        }

        [Fact]
        public void ImprovedKnockbackSlamsFoeIntoAnother()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Monk", 20, 5, 5, null, "Improved Knockback");
                MonsterCombatant foe = Foe(6, 5), wall = Foe(8, 5, "Zbój");
                Encounter e = Fight(hero, foe, wall);
                Assert.True(e.Shove(foe).Success);
                return foe.Position == new GridPos(7, 5) && Lost(foe) > 0 && Lost(wall) > 0;
            }, "Improved Knockback");
        }

        [Fact]
        public void IronbloodSurgeHardens()
        {
            (Encounter e, PlayerCombatant hero, _) = Duel("Monk", null, "Ironblood Stance", "Ironblood Surge");
            Refused(e, "Ironblood Surge");
            Use(e, "Ironblood Stance");
            int armor = hero.ArmorClass;
            Use(e, "Ironblood Surge");
            Assert.Equal(armor + 1, hero.ArmorClass);
        }

        [Fact]
        public void MountainQuakeNeedsRest()
        {
            (Encounter e, PlayerCombatant hero, MonsterCombatant foe) = Duel("Monk", null, "Mountain Stance", "Mountain Quake");
            Use(e, "Mountain Stance");
            Use(e, "Mountain Quake");
            Refused(e, "Mountain Quake");
            ItemSetup.Eventually(() =>
            {
                ItemSetup.Return(e, hero);
                if (e.ActionUnavailable(Encounter.ActionNamed("Mountain Quake")) == null)
                    Use(e, "Mountain Quake");
                return foe.IsProne && Lost(foe) > 0;
            }, "Mountain Quake");
        }

        [Fact]
        public void PeerlessFormStrengthensSaves()
        {
            PlayerCombatant plain = Hero("Monk", 20, 5, 5), peerless = Hero("Monk", 20, 5, 6, null, "Peerless Form");
            Fight(plain, peerless, Foe(9, 9));
            Assert.Equal(plain.SaveBonus(SaveType.Will) + 2, peerless.SaveBonus(SaveType.Will));
            Assert.Equal(plain.SaveBonus(SaveType.Fortitude) + 2, peerless.SaveBonus(SaveType.Fortitude));
        }

        [Fact]
        public void TangledForestRakeMovesFoe()
        {
            ItemSetup.Eventually(() =>
            {
                (Encounter e, PlayerCombatant hero, MonsterCombatant foe) = Duel("Monk", null, "Tangled Forest Stance", "Tangled Forest Rake");
                Use(e, "Tangled Forest Stance");
                Use(e, "Tangled Forest Rake", Near);
                return foe.Position != Near && BattleGrid.DistanceFeet(foe, hero) <= 5;
            }, "Tangled Forest Rake");
        }

        [Fact]
        public void MasterOfManyStylesOpensForFree()
        {
            (Encounter e, PlayerCombatant hero, _) = Duel("Monk", null, "Crane Stance", "Tiger Stance", "Master of Many Styles", "Immortal Techniques");
            Use(e, "Crane Stance");
            Assert.Equal(3, hero.Actions.MainActions);
            Assert.Equal(20, hero.TemporaryHp);
            ItemSetup.Return(e, hero);
            e.Strike(e.Combatants.First(c => c != hero), Fist(hero));
            Use(e, "Tiger Stance");
            Assert.Equal(1, hero.Actions.MainActions);
        }

        [Fact]
        public void OneMillimeterPunchThrows()
        {
            ItemSetup.Eventually(() =>
            {
                (Encounter e, PlayerCombatant hero, MonsterCombatant foe) = Duel("Monk", null, "One-Inch Punch", "One-Millimeter Punch");
                Use(e, "One-Inch Punch", Near);
                return BattleGrid.DistanceFeet(foe, hero) >= 15;
            }, "One-Millimeter Punch");
        }

        [Fact]
        public void DiamondFistsHitHarderLater()
        {
            double Average(params string[] feats)
            {
                int total = 0;
                Dice.SetSeed(7);
                for (int i = 0; i < 60; i++)
                {
                    (Encounter e, PlayerCombatant hero, MonsterCombatant foe) = Duel("Monk", null, feats);
                    e.Strike(foe, Fist(hero));
                    e.Strike(foe, Fist(hero));
                    e.Strike(foe, Fist(hero));
                    total += Lost(foe);
                }
                return total / 60.0;
            }
            Assert.True(Average("Diamond Fists") > Average() + 3);
        }

        [Fact]
        public void SwiftRiverShedsSlowness()
        {
            (Encounter e, PlayerCombatant hero, MonsterCombatant foe) = Duel("Monk", null, "Swift River");
            ActiveEffect mud = new() { Name = "Błoto", Source = foe, End = EffectEnd.Never };
            mud.Conditions[Condition.Slowed] = 1;
            hero.AddEffect(mud);
            e.EndTurn();
            Assert.False(hero.Has(Condition.Slowed));
        }

        [Fact]
        public void GodbreakerNeedsHold()
        {
            ItemSetup.Eventually(() =>
            {
                (Encounter e, PlayerCombatant hero, MonsterCombatant foe) = Duel("Monk", null, "Godbreaker");
                Refused(e, "Godbreaker");
                hero.Hold(foe, false);
                Use(e, "Godbreaker");
                return Logged(e, "wbija Bandyta w ziemię") && Lost(foe) > 30;
            }, "Godbreaker");
        }

        [Fact]
        public void ImpossibleTechniqueRerolls()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Monk", 20, 5, 5, null, "Impossible Technique");
                MonsterCombatant foe = ItemSetup.Foe(6, 5, 20);
                Encounter e = Fight(foe, hero);
                e.Strike(hero, foe.Strikes[0]);
                return Logged(e, "Impossible Technique") && hero.Actions.Reaction == 0;
            }, "Impossible Technique");
        }

        // ---------- łowca ----------

        [Theory]
        [InlineData("Double Prey", 2)]
        [InlineData("Triple Threat", 3)]
        public void HuntsSeveralFoes(string feat, int count)
        {
            PlayerCombatant hero = Hero("Ranger", 20, 5, 5, "Longbow", feat);
            MonsterCombatant[] foes = [Foe(12, 5), Foe(14, 5, "Zbój"), Foe(16, 5, "Rabuś"), Foe(18, 5, "Łotr")];
            Encounter e = Fight([hero, .. foes]);
            Use(e, "Hunt Prey", foes[3].Position);
            Assert.True(hero.Memory.Hunts(foes[3]));
            Assert.Equal(count, foes.Count(hero.Memory.Hunts));
        }

        [Theory]
        [InlineData("Distracting Shot")]
        [InlineData("Greater Distracting Shot")]
        public void ShotsDistractPrey(string feat)
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Ranger", 20, 1, 5, "Longbow", feat);
                MonsterCombatant foe = ItemSetup.Foe(12, 5, feat == "Distracting Shot" ? 1 : 18);
                Encounter e = Fight(hero, foe);
                Use(e, "Hunt Prey", foe.Position);
                e.Strike(foe, hero.Strikes[0]);
                return hero.Memory.LastStrike.Hit && (feat == "Distracting Shot" || !hero.Memory.LastStrike.Critical) && foe.IsOffGuard;
            }, feat);
        }

        [Fact]
        public void SecondStingGrazes()
        {
            ItemSetup.Eventually(() =>
            {
                (Encounter e, PlayerCombatant hero, MonsterCombatant foe) = Twins("Ranger", "Shortsword", "Second Sting");
                ActiveEffect shell = new() { Name = "Skorupa", Source = foe, End = EffectEnd.Never };
                shell.Modifiers.Add(new EffectModifier("mod", ["ac"], 20));
                foe.AddEffect(shell);
                Use(e, "Hunt Prey", Near);
                e.Strike(foe, hero.Strikes[0]);
                int before = Lost(foe);
                Use(e, "Second Sting", Near);
                return hero.Memory.LastStrike.Degree == DegreeOfSuccess.Failure && Lost(foe) > before;
            }, "Second Sting");
        }

        [Fact]
        public void LegendaryMonsterHunterTeachesMore()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Ranger", 20, 5, 5, "Longbow", "Monster Hunter", "Master Monster Hunter", "Legendary Monster Hunter");
                Encounter e = Fight(hero, Foe(12, 5));
                int before = hero.AttackBonus(hero.Strikes[0], false);
                Use(e, "Hunt Prey", new GridPos(12, 5));
                return hero.AttackBonus(hero.Strikes[0], false) == before + 2;
            }, "Legendary Monster Hunter");
        }

        [Fact]
        public void ImpossibleFlurryMakesSixStrikes()
        {
            (Encounter e, PlayerCombatant hero, _) = Twins("Ranger", "Shortsword", "Impossible Flurry");
            Use(e, "Impossible Flurry", Near);
            Assert.Equal(6, hero.Actions.AttacksThisTurn);
        }

        [Fact]
        public void PerfectShotDealsMaximum()
        {
            HashSet<int> normal = new();
            for (int seed = 0; seed < 60; seed++)
            {
                Dice.SetSeed(seed);
                PlayerCombatant hero = Hero("Ranger", 20, 5, 5, "Heavy Crossbow", "Perfect Shot");
                MonsterCombatant foe = ItemSetup.Foe(12, 5, 18);
                Encounter e = Fight(hero, foe);
                hero.Memory.Prey = foe;
                Use(e, "Perfect Shot", foe.Position);
                Assert.Equal(0, hero.Actions.MainActions);
                if (hero.Memory.LastStrike.Degree == DegreeOfSuccess.Success)
                    normal.Add(hero.Memory.LastStrike.Dealt);
            }
            Assert.Single(normal);
        }

        [Fact]
        public void WardensReloadAfterFocusSpell()
        {
            PlayerCombatant hero = Hero("Ranger", 20, 5, 5, "Heavy Crossbow", "Initiate Warden", "Warden's Reload");
            MonsterCombatant foe = Foe(12, 5);
            Encounter e = Fight(hero, foe);
            Assert.True(e.Strike(foe, hero.Strikes[0]).Success);
            Refused(e, "Warden's Reload");
            Spell gift = SpellList.Named("Gravity Weapon");
            Assert.True(e.CastSpell(gift, hero).Success);
            Use(e, "Warden's Reload");
            Assert.True(hero.Core.EquippedWeapon.IsLoaded);
        }

        [Fact]
        public void LegendaryShotIgnoresRange()
        {
            int Total(params string[] feats)
            {
                PlayerCombatant hero = Hero("Ranger", 20, 0, 5, "Shortbow", feats);
                MonsterCombatant foe = Foe(38, 5);
                Encounter e = new(new BattleGrid(40, 12), [hero, foe]);
                e.Start();
                ItemSetup.Return(e, hero);
                hero.Memory.Prey = foe;
                e.Strike(foe, hero.Strikes[0]);
                return hero.Memory.LastStrike.Roll.Total - hero.Memory.LastStrike.Roll.Natural;
            }
            Assert.Equal(Total() + 6, Total("Legendary Shot"));
        }

        [Fact]
        public void UltimateSkirmisherIgnoresTerrain()
        {
            BattleGrid grid = new(12, 5);
            for (int y = 0; y < 5; y++)
                for (int x = 2; x < 8; x++)
                    grid[new GridPos(x, y)] = TerrainType.Difficult;
            PlayerCombatant hero = Hero("Ranger", 20, 1, 2, null, "Ultimate Skirmisher");
            Encounter e = new(grid, [hero, Foe(11, 4)]);
            e.Start();
            ItemSetup.Return(e, hero);
            Assert.True(e.Stride(new GridPos(1 + hero.SpeedFeet / 5, 2)).Success);
        }

        // ---------- łotrzyk ----------

        private static (Encounter E, PlayerCombatant Hero, MonsterCombatant Foe) Backstab(params string[] options)
        {
            (Encounter e, PlayerCombatant hero, MonsterCombatant foe) = Duel("Rogue", "Shortsword", options);
            foe.IsProne = true;
            return (e, hero, foe);
        }

        [Theory]
        [InlineData("Bloody Debilitation")]
        [InlineData("Critical Debilitation")]
        public void StrongerDebilitations(string feat)
        {
            ItemSetup.Eventually(() =>
            {
                (Encounter e, PlayerCombatant hero, MonsterCombatant foe) = Backstab(feat, "Debilitating Strike");
                Assert.True(hero.Knows("Debilitating Strike"));
                e.Strike(foe, hero.Strikes[0]);
                return feat == "Bloody Debilitation" ? foe.Persistent.ContainsKey("bleed") : foe.Has(Condition.Paralyzed) || foe.ConditionValue(Condition.Slowed) == 2;
            }, feat);
        }

        [Fact]
        public void FantasticLeapReachesFoe()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Rogue", 20, 5, 5, "Shortsword", "Fantastic Leap");
                MonsterCombatant foe = Foe(8, 5);
                Encounter e = Fight(hero, foe);
                Use(e, "Fantastic Leap", foe.Position);
                return hero.Memory.LastStrike?.Target == foe && BattleGrid.DistanceFeet(hero, foe) == 5;
            }, "Fantastic Leap");
        }

        [Fact]
        public void PreparationGivesSecondReaction()
        {
            (Encounter e, PlayerCombatant hero, MonsterCombatant foe) = Duel("Rogue", "Shortsword", "Preparation");
            Use(e, "Preparation");
            Assert.Equal(2, hero.Actions.Reaction);
            ItemSetup.Return(e, foe);
            Assert.Equal(2, hero.Actions.Reaction);
            ItemSetup.Return(e, hero);
            Assert.Equal(1, hero.Actions.Reaction);
        }

        [Fact]
        public void ReactiveInterferenceFoilsReaction()
        {
            PlayerCombatant rogue = Hero("Rogue", 20, 5, 5, "Shortsword", "Reactive Interference"), ally = Hero("Wizard", 20, 7, 5);
            Turncoat guard = new(Hero("Fighter", 20, 6, 5, "Longsword"));
            Encounter e = Fight(ally, rogue, guard);
            e.Stride(new GridPos(11, 5));
            Assert.True(Logged(e, "Reactive Interference!"));
            Assert.False(Logged(e, "Reactive Strike!"));
            Assert.Equal(0, rogue.Actions.Reaction);
        }

        [Fact]
        public void SpringFromTheShadowsNeedsHiding()
        {
            PlayerCombatant hero = Hero("Rogue", 20, 5, 5, "Shortsword", "Spring from the Shadows");
            MonsterCombatant foe = Foe(9, 5);
            Encounter e = Fight(hero, foe);
            Refused(e, "Spring from the Shadows", foe.Position);
            hero.HiddenFrom[foe] = false;
            Use(e, "Spring from the Shadows", foe.Position);
            Assert.True(hero.Memory.LastStrike.OffGuard);
        }

        [Fact]
        public void InstantOpeningUnbalances()
        {
            (Encounter e, PlayerCombatant hero, MonsterCombatant foe) = Duel("Rogue", "Shortsword", "Instant Opening");
            Use(e, "Instant Opening", Near);
            Refused(e, "Instant Opening", Near);
            Assert.True(e.IsOffGuardAgainst(hero, foe, hero.Strikes[0], false));
            Assert.False(foe.IsOffGuard);
        }

        [Fact]
        public void LeaveAnOpeningInvitesAlly()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Rogue", 20, 5, 5, "Shortsword", "Leave an Opening"), ally = Hero("Fighter", 20, 7, 5, "Longsword");
                MonsterCombatant foe = Foe(6, 5);
                Encounter e = Fight(hero, ally, foe);
                e.Strike(foe, hero.Strikes[0]);
                return Logged(e, "Reactive Strike! Fighter");
            }, "Leave an Opening");
        }

        [Fact]
        public void StayDownPinsRiser()
        {
            ItemSetup.Eventually(() =>
            {
                (Encounter e, _, MonsterCombatant foe) = Duel("Rogue", "Shortsword", "Stay Down!");
                foe.IsProne = true;
                ItemSetup.Return(e, foe);
                Assert.True(e.Stand().Success);
                return foe.IsProne && Encounter.IsPinned(foe) && !e.Stand().Success;
            }, "Stay Down!");
        }

        [Fact]
        public void CloudStepWalksOnWater()
        {
            BattleGrid grid = new(12, 5);
            for (int y = 0; y < 5; y++)
                grid[new GridPos(4, y)] = TerrainType.Water;
            PlayerCombatant hero = Hero("Rogue", 20, 2, 2, null, "Cloud Step");
            Encounter e = new(grid, [hero, Foe(11, 4)]);
            e.Start();
            ItemSetup.Return(e, hero);
            Assert.True(e.Stride(new GridPos(6, 2)).Success);
        }

        [Fact]
        public void DispellingSliceCutsMagic()
        {
            ItemSetup.Eventually(() =>
            {
                (Encounter e, _, MonsterCombatant foe) = Duel("Rogue", "Shortsword", "Dispelling Slice");
                Refused(e, "Dispelling Slice", Near);
                foe.IsProne = true;
                Enchant(foe);
                Use(e, "Dispelling Slice", Near);
                return foe.Effects.All(x => x.Name != "Haste");
            }, "Dispelling Slice");
        }

        [Theory]
        [InlineData("Powerful Sneak", true)]
        [InlineData("Impossible Striker", false)]
        public void SneakAttackAnywhere(string feat, bool immune)
        {
            string tough = MonsterList.All.First(m => MonsterList.StatblockOf(m).Immunities.Contains("precision") && MonsterList.StatblockOf(m).Level < 12).Name;
            bool Sneaks(params string[] feats)
            {
                for (int seed = 0; seed < 40; seed++)
                {
                    Dice.SetSeed(seed);
                    PlayerCombatant hero = Hero("Rogue", 20, 5, 5, "Shortsword", feats);
                    MonsterCombatant foe = immune ? Monster(tough, 6, 5) : Foe(6, 5);
                    foe.IsProne = immune;
                    Encounter e = Fight(hero, foe);
                    foe.IsProne = immune;
                    e.Strike(foe, hero.Strikes[0]);
                    if (hero.Memory.LastStrike.SneakAttack)
                        return true;
                }
                return false;
            }
            Assert.True(Sneaks(feat));
            Assert.False(Sneaks("Nimble Dodge"));
        }

        [Fact]
        public void HiddenParagonVanishes()
        {
            ItemSetup.Eventually(() =>
            {
                BattleGrid grid = new(20, 12);
                for (int y = 0; y < 12; y++)
                    grid[new GridPos(9, y)] = y == 5 ? TerrainType.Pillar : TerrainType.Floor;
                PlayerCombatant hero = Hero("Rogue", 20, 8, 5, "Shortsword", "Hidden Paragon");
                Encounter e = new(grid, [hero, Foe(14, 5)]);
                e.Start();
                ItemSetup.Return(e, hero);
                if (e.ActionUnavailable(Encounter.ActionNamed("Hide")) != null)
                    return false;
                Use(e, "Hide");
                return hero.Has(Condition.Invisible);
            }, "Hidden Paragon");
        }

        // ---------- zawadiaka ----------

        [Fact]
        public void MissInvitesMockery()
        {
            ItemSetup.Eventually(() =>
            {
                (Encounter e, PlayerCombatant hero, MonsterCombatant foe) = Duel("Swashbuckler", "Rapier", "Get Used to Disappointment");
                Refused(e, "Get Used to Disappointment", Near);
                ItemSetup.Return(e, foe);
                e.Strike(hero, foe.Strikes[0]);
                bool missed = foe.Memory.Missed.Contains(hero);
                ItemSetup.Return(e, hero);
                if (!missed)
                    return false;
                Use(e, "Get Used to Disappointment", Near);
                Assert.Equal(3, hero.Actions.MainActions);
                return hero.HasPanache && foe.ConditionValue(Condition.Frightened) > 0;
            }, "Get Used to Disappointment");
        }

        [Theory]
        [InlineData("Mobile Finisher", 9)]
        [InlineData("Flamboyant Leap", 8)]
        [InlineData("Perfect Finisher", 6)]
        [InlineData("Revitalizing Finisher", 6)]
        [InlineData("Lethal Finisher", 6)]
        [InlineData("Illimitable Finisher", 6)]
        public void FinishersSpendPanache(string feat, int x)
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Swashbuckler", 20, 5, 5, "Rapier", feat);
                MonsterCombatant foe = Foe(x, 5);
                Encounter e = Fight(hero, foe);
                Refused(e, feat, foe.Position);
                Panache(hero);
                Use(e, feat, foe.Position);
                if (hero.Memory.LastStrike == null)
                    return false;
                Assert.False(hero.HasPanache);
                Assert.True(hero.Memory.UsedFinisher);
                Assert.False(e.Strike(foe, hero.Strikes[0]).Success);
                return feat switch
                {
                    "Revitalizing Finisher" => hero.TemporaryHp == 10,
                    "Lethal Finisher" => Lost(foe) > 60 && Logged(e, "Śmiertelne pchnięcie"),
                    "Illimitable Finisher" => hero.Actions.AttacksThisTurn == 2,
                    _ => Lost(foe) > 0
                };
            }, feat);
        }

        [Fact]
        public void ImpossibleRiposteReturnsShot()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Swashbuckler", 20, 5, 5, "Rapier", "Impossible Riposte", "Felicitous Riposte");
                Turncoat archer = new(Hero("Wizard", 1, 12, 5, "Shortbow"));
                Encounter e = Fight(archer, hero);
                e.Strike(hero, archer.Strikes[0]);
                return Logged(e, "Impossible Riposte!") && Lost(archer) > 0;
            }, "Impossible Riposte");
        }

        [Fact]
        public void DeadlyGraceSharpensRapier()
        {
            double Average(params string[] feats)
            {
                int total = 0, crits = 0;
                Dice.SetSeed(3);
                while (crits < 60)
                {
                    (Encounter e, PlayerCombatant hero, MonsterCombatant foe) = Duel("Swashbuckler", "Rapier", feats);
                    e.Strike(foe, hero.Strikes[0]);
                    if (!hero.Memory.LastStrike.Critical)
                        continue;
                    crits++;
                    total += Lost(foe);
                }
                return total / 60.0;
            }
            Assert.True(Average("Deadly Grace") > Average() + 2);
        }

        [Fact]
        public void IncredibleLuckRollsTwice()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Swashbuckler", 20, 5, 5, "Rapier", "Charmed Life", "Incredible Luck (Swashbuckler)");
                Turncoat mage = new(Hero("Wizard", 20, 14, 5));
                Encounter e = Fight(mage, hero);
                Spell fireball = SpellList.Named("Fireball");
                mage.Core.KnownSpells.TryAdd(3, new());
                mage.Core.KnownSpells[3].Add(fireball.Id);
                Assert.True(e.CastSpell(fireball, hero, 3).Success);
                return Logged(e, "Charmed Life") && hero.Actions.Reaction == 0;
            }, "Incredible Luck");
        }

        [Fact]
        public void ParryAndRiposteOnPlainMiss()
        {
            ItemSetup.Eventually(() =>
            {
                (Encounter e, PlayerCombatant hero, MonsterCombatant foe) = Duel("Swashbuckler", "Rapier", "Parry and Riposte", "Extravagant Parry", "Perfect Finisher");
                Panache(hero);
                Use(e, "Extravagant Parry");
                Use(e, "Perfect Finisher", Near);
                ItemSetup.Return(e, foe);
                e.Strike(hero, foe.Strikes[0]);
                return foe.Memory.LastStrike.Degree == DegreeOfSuccess.Failure && Logged(e, "Opportune Riposte!");
            }, "Parry and Riposte");
        }

        [Fact]
        public void InexhaustibleCountermovesSpareReaction()
        {
            ItemSetup.Eventually(() =>
            {
                (Encounter e, PlayerCombatant hero, MonsterCombatant foe) = Duel("Swashbuckler", "Rapier", "Inexhaustible Countermoves");
                ItemSetup.Return(e, foe);
                e.Strike(hero, foe.Strikes[0]);
                return Logged(e, "Opportune Riposte!") && hero.Actions.Reaction == 1;
            }, "Inexhaustible Countermoves");
        }
    }
}
