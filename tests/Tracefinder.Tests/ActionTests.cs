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
    public class ActionTests
    {
        private static readonly string[] CatalogFeats = Encounter.AllActions.SelectMany(a => (a.Requires ?? "").Split('|')).Concat(
        [
            "Agile Grace", "Stand Still", "Disrupt Prey", "Cleave", "No Escape", "You're Next", "Reactive Pursuit", "Flashy Dodge", "Crane Flutter", "Deflect Projectile", "Charmed Life",
            "Divine Grace", "Dueling Riposte", "Stunning Blows", "Triple Shot", "Raging Thrower", "Raging Intimidation", "Terrified Retreat", "Battle Cry", "Nimble Crawl", "Swift Sneak", "Powerful Leap",
            // Bierne featy z EncounterArchmageFeats
            "Perfect Encore", "Hierophant's Power", "Oracular Providence", "Bloodline Perfection", "Patron's Truth", "Archwizard's Might", "Spell Mastery", "Deep Lore", "Greater Mental Evolution", "Studious Capacity", "Divine Effusion", "Greater Vital Evolution", "Siphon Power", "True Shapeshifter", "Superior Bond", "Revelation's Focus", "Greater Revelation", "Domain Fluency", "Enigma's Knowledge", "Reverberate", "Shared Assault", "Resounding Finale", "Discordant Voice", "Eternal Composition", "Symphony of the Muse", "Timeless Nature", "Primal Aegis", "Epiphany at the Crossroads", "Lighter than Air", "Blood Ascendancy", "Greater Spiritual Evolution", "Terraforming Trickery", "Reflect Harm", "Reflect Spell", "Spellshape Mastery", "Coven Spell", "Hex Master", "Second Thoughts",
            // Bierne featy z EncounterDevotedFeats
            "Uncanny Bombs", "Supreme Invigorating Elixir", "Double Poison", "Mutant Innervation", "Perfect Debilitation", "Alchemical Revivification", "Foresee Danger", "Strategic Bypass", "Didactic Strike", "Just the Facts", "Affliction Mercy", "Aura of Faith", "Divine Wall", "Aura of Determination", "Aura of Life", "Aura of Righteousness", "Divine Reflexes", "Instrument of Slaughter", "Instrument of Zeal", "Shield of Grace", "Rejuvenating Touch", "Swift Retribution", "Sacred Defender", "Shield Paragon", "Swift Paragon", "Emblazon Antimagic", "Sapping Symbol", "Shared Replenishment", "Deity's Protection", "Fast Channel", "Lasting Armament", "Premonition of Clarity", "Eternal Bane", "Eternal Blessing", "Rebounding Smite", "Resurrectionist", "Inviolable", "Shared Clarity", "Avatar's Protection", "Maker of Miracles", "Spellshape Channel",
            // Bierne featy z EncounterMasterFeats
            "Flinging Shove", "Improved Dueling Riposte", "Improved Twin Riposte (Fighter)", "Improved Twin Riposte (Ranger)", "Guiding Riposte", "Opening Stance", "Savage Critical", "Smash from the Air", "Boundless Reprisals", "Weapon Supremacy", "Embrace the Pain", "Titan's Stature", "Awesome Blow", "Vengeful Strike", "Collateral Thrash", "Furious Vengeance", "Shattering Blows", "Brutal Critical", "Contagious Rage", "Unstoppable Juggernaut", "Dodging Roll", "Improved Knockback", "Peerless Form", "Reflexive Stance", "Master of Many Styles", "One-Millimeter Punch", "Diamond Fists", "Swift River", "Enduring Quickness", "Immortal Techniques", "Impossible Technique", "Distracting Shot", "Greater Distracting Shot", "Double Prey", "Triple Threat", "Legendary Monster Hunter", "Legendary Shot", "Ultimate Skirmisher", "Bloody Debilitation", "Critical Debilitation", "Reactive Interference", "Defensive Roll", "Leave an Opening", "Stay Down!", "Cloud Step", "Powerful Sneak", "Hidden Paragon", "Impossible Striker", "Cheat Death", "Impossible Riposte", "Deadly Grace", "Felicitous Riposte", "Incredible Luck (Swashbuckler)", "Parry and Riposte", "Inexhaustible Countermoves", "Panache Paragon",
            // Bierne featy z EncounterClassFeats
            "Overextending Feint", "Distracting Feint", "Brutal Beating", "Unbalancing Blow", "Dread Striker", "The Harder They Fall", "Sly Disarm", "Sly Striker", "Nimble Dodge", "Nimble Strike", "Nimble Roll", "Sidestep",
            "Precise Debilitations", "Vicious Debilitations", "Tactical Debilitations", "Strong Arm", "Far Throw", "Light Step", "Scout's Warning", "Blind-Fight", "Crushing Grab", "Prevailing Position", "Guarded Movement",
            "Align Qi", "Stumbling Feint", "Martial Performance", "Versatile Performance", "Well-Versed", "Emotional Push", "Reflexive Courage", "Harming Hands", "Panic the Dead", "Cremate Undead", "Sap Life", "Void Siphon",
            "Rapid Response", "Shield of Faith", "Replenishment of War", "Emblazon Armament", "Deadly Simplicity", "Selective Energy", "Shield Warden", "Brilliant Flash", "Weight of Guilt", "Iron Repercussions", "Vicious Vengeance",
            "Ongoing Selfishness", "Divine Health", "Aura of Courage", "Aura of Despair", "Storm Retribution", "Monster Hunter", "Master Monster Hunter", "Favored Prey", "Snap Shot", "Far Shot"
        ]).Where(n => FeatList.ByName(n) != null).Distinct().ToArray();

        private static CharacterCore Core(string className, int level, int seed = 0, params string[] feats)
        {
            ClassStats cls = ClassList.ByName(className);
            CharacterCore core = new()
            {
                Name = className, ClassID = className, Level = level, Ancestry = AncestryList.ByName("Human"), SelectedKeyAbility = cls.KeyAbilityOptions[0],
                Strength = 18, Dexterity = 18, Constitution = 16, Intelligence = 16, Wisdom = 16, Charisma = 16
            };
            foreach (string feat in feats)
                core.Feats.Add(FeatList.ByName(feat) ?? throw new ArgumentException(feat));
            for (int i = 0; i < 80; i++)
            {
                BuildChoice open = LevelUp.OpenChoices(core, cls).FirstOrDefault(c => core.Build(cls).OptionsFor(c).Any());
                if (open == null)
                    break;
                List<OptionValue> options = core.Build(cls).OptionsFor(open).ToList();
                if (!LevelUp.Choose(core, cls, open, options[seed % options.Count].Value))
                    break;
            }
            return core;
        }

        private static PlayerCombatant Hero(string className, int level, GridPos at, Equipment.Weapon weapon = null, int seed = 0, params string[] feats)
        {
            CharacterCore core = Core(className, level, seed, feats);
            if (weapon != null)
            {
                core.EquippedWeapon = new CarriedWeapon(weapon);
            }
            ClassStats cls = ClassList.ByName(className);
            core.InitializeHealth(cls);
            return new PlayerCombatant(core, cls, at);
        }

        private static MonsterCombatant Foe(int x, int y, int level = 1, int hp = 5000, string name = "Bandyta")
        {
            MonsterCombatant foe = new(MonsterFactory.Create(MonsterFactory.Bandit, level), new GridPos(x, y), name);
            foe.Health.SetMaxHp(hp);
            foe.Health.SetToMaxHp();
            return foe;
        }

        private static Encounter Begin(Combatant first, params Combatant[] others) => BeginOn(new BattleGrid(16, 12), first, others);

        private static Encounter BeginOn(BattleGrid grid, Combatant first, params Combatant[] others)
        {
            Encounter e = new(grid, new[] { first }.Concat(others).ToArray());
            e.Start();
            for (int i = 0; i < 60 && e.Current != first; i++)
                e.EndTurn();
            Assert.Same(first, e.Current);
            return e;
        }

        private static ActionResult Use(Encounter e, string name, Combatant target = null) => e.UseAction(Encounter.ActionNamed(name), target?.Position);

        // Powtarza próbę z kolejnymi ziarnami, aż warunek zajdzie
        private static void Eventually(Func<bool> attempt, string what)
        {
            for (int seed = 0; seed < 150; seed++)
            {
                Dice.SetSeed(seed);
                if (attempt())
                    return;
            }
            Assert.Fail(what);
        }

        [Fact]
        public void RageGivesHpAndDamageButBlocksConcentration()
        {
            PlayerCombatant hero = Hero("Barbarian", 1, new GridPos(2, 2), WeaponList.Longsword);
            MonsterCombatant foe = Foe(3, 2);
            Encounter e = Begin(hero, foe);
            // Quick-Tempered: szał zaczyna się razem z walką
            Assert.True(hero.IsRaging);
            Assert.False(Use(e, "Rage").Success);
            Assert.Contains("szale", Use(e, "Recall Knowledge", foe).Message);
            Assert.False(Use(e, "Demoralize", foe).Success);
        }

        [Fact]
        public void HeavyArmorDelaysRageAndItGivesTemporaryHp()
        {
            PlayerCombatant hero = Hero("Barbarian", 1, new GridPos(2, 2), WeaponList.Longsword);
            hero.Core.EquippedArmor = ShopCatalog.Armors.First(a => a.Category == ArmorCategory.Heavy);
            Encounter e = Begin(hero, Foe(12, 2));
            Assert.False(hero.IsRaging);
            Assert.True(Use(e, "Rage").Success);
            Assert.Equal(1 + 3, hero.TemporaryHp);
            Assert.Equal(2, hero.Actions.MainActions);
        }

        [Fact]
        public void SeekFindsHiddenFoe()
        {
            Eventually(() =>
            {
                BattleGrid grid = new(16, 12);
                grid[new GridPos(3, 2)] = TerrainType.Pillar;
                PlayerCombatant hero = Hero("Fighter", 5, new GridPos(2, 2), WeaponList.Longsword);
                MonsterCombatant foe = Foe(6, 2);
                Encounter e = BeginOn(grid, hero, foe);
                foe.HiddenFrom[hero] = false;
                Assert.True(Use(e, "Seek").Success);
                return !foe.IsHiddenFrom(hero);
            }, "wypatrywanie nigdy nie działa");
        }

        [Fact]
        public void FirstAidStabilizesAndStopsBleeding()
        {
            Eventually(() =>
            {
                PlayerCombatant hero = Hero("Cleric", 5, new GridPos(2, 2), WeaponList.Dagger);
                PlayerCombatant ally = Hero("Rogue", 5, new GridPos(2, 3), WeaponList.Rapier);
                Encounter e = Begin(hero, ally, Foe(14, 10));
                Assert.False(Use(e, "Stabilize", ally).Success);
                ally.Health.TakeDamage(ally.Health.CurrentHp);
                ActionResult aid = Use(e, "Stabilize", ally); Assert.True(aid.Success, aid.Message);
                return ally.Health.Dying == 0 && !ally.Health.IsDead;
            }, "nie da się ustabilizować");
            Eventually(() =>
            {
                PlayerCombatant hero = Hero("Cleric", 5, new GridPos(2, 2), WeaponList.Dagger);
                Encounter e = Begin(hero, Foe(14, 10));
                Assert.False(Use(e, "Stop Bleeding", hero).Success);
                hero.Persistent["bleed"] = new PersistentDamage("bleed", "1d4");
                Assert.True(Use(e, "Stop Bleeding", hero).Success);
                return !hero.Persistent.ContainsKey("bleed");
            }, "nie da się zatamować krwi");
        }

        private static readonly string[] NeedSetup = ["Brutish Shove", "Dazing Blow", "Positioning Assault", "Hunted Shot", "Hunter's Aim", "Deadly Aim", "Head Stomp",
            // Te mają testy w ClassFeatTests
            "Knockback", "Shake it Off", "Thrash", "Mage Hunter", "Whirling Throw", "Desperate Prayer", "Divine Weapon", "Bespell Strikes", "Energy Ward", "Diverting Vortex", "Foretell Harm", "Vivacious Bravado", "Shove Down", "Sleeper Hold", "Sneak"];

        private static readonly Equipment.Weapon Greatsword = new()
        {
            Name = "Greatsword", Category = WeaponCategory.Martial, Group = WeaponGroup.Sword, Kind = WeaponKind.Melee, Handedness = WeaponHandedness.TwoHanded,
            DamageDice = Dice.DiceSize.D12, DiceNumber = 1, DamageType = WeaponDamageType.Slashing, TraitList = []
        };

        [Theory]
        [InlineData("Brutish Shove", "Fighter", true)]
        [InlineData("Positioning Assault", "Fighter", true)]
        [InlineData("Dazing Blow", "Fighter", false)]
        [InlineData("Head Stomp", "Rogue", false)]
        [InlineData("Hunted Shot", "Ranger", false)]
        [InlineData("Hunter's Aim", "Ranger", false)]
        [InlineData("Deadly Aim", "Ranger", false)]
        public void SituationalFeatsNeedTheirSituation(string name, string className, bool twoHanded)
        {
            Dice.SetSeed(3);
            Equipment.Weapon weapon = twoHanded ? Greatsword : className == "Ranger" ? WeaponList.Shortbow : WeaponList.Rapier;
            PlayerCombatant hero = Hero(className, 10, new GridPos(2, 2), weapon, 0, name);
            MonsterCombatant foe = Foe(3, 2);
            Encounter e = Begin(hero, foe);
            CombatAction action = Encounter.ActionNamed(name);
            // Broń dwuręczna spełnia warunek Positioning Assault od razu
            if (name != "Positioning Assault")
                Assert.False(Use(e, name, foe).Success);
            hero.Hold(foe, false);
            foe.IsProne = true;
            hero.Memory.Prey = foe;
            if (action.Press)
                Assert.True(e.Strike(foe, hero.Strikes[0]).Success);
            ActionResult result = Use(e, name, foe);
            Assert.True(result.Success, result.Message);
        }

        [Fact]
        public void OnlyRightClassKnowsItsActions()
        {
            PlayerCombatant hero = Hero("Fighter", 1, new GridPos(2, 2), WeaponList.Longsword);
            Encounter e = Begin(hero, Foe(3, 2));
            Assert.DoesNotContain(e.KnownActions(hero), a => a.Name is "Rage" or "Flurry of Blows" or "Hunt Prey");
            Assert.Contains(e.KnownActions(hero), a => a.Name == "Demoralize");
            Assert.False(Use(e, "Rage").Success);
            Assert.Equal(3, hero.Actions.MainActions);
        }

        [Fact]
        public void FlurryIsTwoStrikesForOneActionOncePerTurn()
        {
            PlayerCombatant hero = Hero("Monk", 1, new GridPos(2, 2));
            MonsterCombatant foe = Foe(3, 2);
            Encounter e = Begin(hero, foe);
            Assert.True(Use(e, "Flurry of Blows", foe).Success);
            Assert.Equal(2, hero.Actions.MainActions);
            Assert.Equal(2, hero.Actions.AttacksThisTurn);
            Assert.False(Use(e, "Flurry of Blows", foe).Success);
        }

        [Fact]
        public void DemoralizeFrightensOncePerTarget()
        {
            Eventually(() =>
            {
                PlayerCombatant hero = Hero("Fighter", 5, new GridPos(2, 2), WeaponList.Longsword);
                MonsterCombatant foe = Foe(4, 2);
                Encounter e = Begin(hero, foe);
                Assert.True(Use(e, "Demoralize", foe).Success);
                Assert.False(Use(e, "Demoralize", foe).Success);
                return foe.ConditionValue(Condition.Frightened) > 0;
            }, "zastraszanie nigdy nie działa");
        }

        [Fact]
        public void FeintOpensTargetOnlyToFeinterForOneAttack()
        {
            Eventually(() =>
            {
                PlayerCombatant hero = Hero("Swashbuckler", 5, new GridPos(2, 2), WeaponList.Rapier);
                PlayerCombatant ally = Hero("Fighter", 5, new GridPos(2, 1), WeaponList.Longsword);
                MonsterCombatant foe = Foe(3, 2);
                Encounter e = Begin(hero, foe, ally);
                Assert.True(Use(e, "Feint", foe).Success);
                StrikeOption rapier = hero.Strikes[0];
                if (!foe.Effects.Any(x => x.Name == "Feint" && x.EndsWhenStruck))
                    return false;
                Assert.True(e.IsOffGuardAgainst(hero, foe, rapier, false));
                Assert.False(e.IsOffGuardAgainst(ally, foe, ally.Strikes[0], false));
                Assert.True(e.Strike(foe, rapier).Success);
                Assert.False(e.IsOffGuardAgainst(hero, foe, rapier, false));
                return true;
            }, "zwód nigdy nie działa");
        }

        [Fact]
        public void FinisherNeedsPanacheAndEndsAttacks()
        {
            PlayerCombatant hero = Hero("Swashbuckler", 1, new GridPos(2, 2), WeaponList.Rapier);
            MonsterCombatant foe = Foe(3, 2);
            Encounter e = Begin(hero, foe);
            Assert.False(Use(e, "Confident Finisher", foe).Success);
            hero.AddEffect(new ActiveEffect { Name = Combatant.PanacheName, Source = hero, End = EffectEnd.Never });
            Assert.True(Use(e, "Confident Finisher", foe).Success);
            Assert.False(hero.HasPanache);
            Assert.False(e.Strike(foe, hero.Strikes[0]).Success);
            Assert.Equal(2, hero.Actions.MainActions);
        }

        [Fact]
        public void StratagemReplacesTheRoll()
        {
            PlayerCombatant hero = Hero("Investigator", 1, new GridPos(2, 2), WeaponList.Rapier);
            MonsterCombatant foe = Foe(3, 2);
            Encounter e = Begin(hero, foe);
            Assert.True(Use(e, "Devise a Stratagem", foe).Success);
            hero.Memory.StratagemRoll = 20;
            ActionResult strike = e.Strike(foe, hero.Strikes[0]);
            Assert.Contains(": 20 +", strike.Message);
            Assert.Contains("Strategic Strike", strike.Message);
            Assert.False(Use(e, "Devise a Stratagem", foe).Success);
        }

        [Fact]
        public void HiddenHeroIsHarderToHitAndRevealedByStriking()
        {
            Eventually(() =>
            {
                BattleGrid grid = new(16, 12);
                grid[new GridPos(3, 2)] = TerrainType.Pillar;
                PlayerCombatant hero = Hero("Rogue", 5, new GridPos(2, 2), WeaponList.Shortbow);
                MonsterCombatant foe = Foe(6, 2);
                Encounter e = BeginOn(grid, hero, foe);
                Assert.True(Use(e, "Hide").Success);
                if (!hero.IsHiddenFrom(foe))
                    return false;
                Assert.True(e.IsOffGuardAgainst(hero, foe, hero.Strikes[0], false));
                Assert.True(e.Strike(foe, hero.Strikes[0]).Success);
                Assert.False(hero.IsHiddenFrom(foe));
                return true;
            }, "nie da się ukryć");
        }

        [Fact]
        public void DelayMovesTurnAfterNextUnit()
        {
            PlayerCombatant hero = Hero("Fighter", 1, new GridPos(2, 2), WeaponList.Longsword);
            MonsterCombatant foe = Foe(12, 2);
            Encounter e = new(new BattleGrid(16, 12), new Combatant[] { hero, foe });
            Eventually(() =>
            {
                e = new(new BattleGrid(16, 12), new Combatant[] { hero, foe });
                e.Start();
                return e.Current == hero && e.Round == 1;
            }, "bohater nigdy nie zaczyna");
            Assert.True(Use(e, "Delay").Success);
            Assert.Same(foe, e.Current);
            e.EndTurn();
            Assert.Same(hero, e.Current);
            Assert.Equal(1, e.Round);
            Assert.Equal(3, hero.Actions.MainActions);
            Assert.False(Use(e, "Delay").Success);
            e.EndTurn();
            Assert.Equal(2, e.Round);
        }

        [Fact]
        public void ReadiedStrikeHitsApproachingFoe()
        {
            PlayerCombatant hero = Hero("Fighter", 1, new GridPos(2, 2), WeaponList.Longsword);
            MonsterCombatant foe = Foe(6, 2);
            Encounter e = Begin(hero, foe);
            Assert.True(Use(e, "Ready").Success);
            Assert.Same(foe, e.Current);
            Assert.True(e.Stride(new GridPos(3, 2)).Success);
            Assert.Equal(0, hero.Actions.Reaction);
            Assert.Null(hero.Memory.ReadiedStrike);
        }

        [Fact]
        public void AidIsSpentOnAllysAttack()
        {
            PlayerCombatant hero = Hero("Fighter", 1, new GridPos(2, 2), WeaponList.Longsword);
            PlayerCombatant ally = Hero("Rogue", 1, new GridPos(4, 2), WeaponList.Rapier);
            MonsterCombatant foe = Foe(3, 2);
            Encounter e = Begin(hero, ally, foe);
            Assert.True(Use(e, "Aid", ally).Success);
            while (e.Current != ally)
                e.EndTurn();
            Assert.Contains("pomaga", e.Strike(foe, ally.Strikes[0]).Message);
            Assert.Equal(0, hero.Actions.Reaction);
        }

        [Fact]
        public void TumbleThroughEndsBehindFoe()
        {
            Eventually(() =>
            {
                PlayerCombatant hero = Hero("Rogue", 5, new GridPos(2, 2), WeaponList.Rapier);
                MonsterCombatant foe = Foe(3, 2);
                Encounter e = Begin(hero, foe);
                Assert.True(Use(e, "Tumble Through", foe).Success);
                return hero.Position == new GridPos(4, 2);
            }, "nie da się przejść");
        }

        [Fact]
        public void StanceChangesAttackAndArmor()
        {
            PlayerCombatant hero = Hero("Monk", 1, new GridPos(2, 2), null, 0, "Crane Stance", "Tiger Stance");
            Encounter e = Begin(hero, Foe(3, 2));
            int before = hero.ArmorClass;
            Assert.True(Use(e, "Crane Stance").Success);
            Assert.Equal(before + 1, hero.ArmorClass);
            Assert.Equal("Crane Wing", Assert.Single(hero.Strikes).Name);
            Assert.Contains("jedną postawę", Use(e, "Tiger Stance").Message);
        }

        [Fact]
        public void SuddenChargeCoversTwoStrides()
        {
            PlayerCombatant hero = Hero("Fighter", 1, new GridPos(1, 2), WeaponList.Longsword, 0, "Sudden Charge");
            MonsterCombatant foe = Foe(10, 2);
            Encounter e = Begin(hero, foe);
            Assert.True(Use(e, "Sudden Charge", foe).Success);
            Assert.Equal(5, BattleGrid.DistanceFeet(hero.Position, foe.Position));
            Assert.Equal(1, hero.Actions.MainActions);
            Assert.Equal(1, hero.Actions.AttacksThisTurn);
        }

        [Fact]
        public void PressNeedsEarlierAttack()
        {
            PlayerCombatant hero = Hero("Fighter", 1, new GridPos(2, 2), WeaponList.Longsword, 0, "Exacting Strike");
            MonsterCombatant foe = Foe(3, 2);
            Encounter e = Begin(hero, foe);
            Assert.False(Use(e, "Exacting Strike", foe).Success);
            Assert.True(e.Strike(foe, hero.Strikes[0]).Success);
            Assert.True(Use(e, "Exacting Strike", foe).Success);
        }

        [Theory]
        [InlineData(0, false, 0)]
        [InlineData(1, false, -3)]
        [InlineData(2, false, -6)]
        [InlineData(1, true, -2)]
        [InlineData(5, true, -4)]
        public void FlurryEdgeLowersPenalty(int attacks, bool agile, int expected)
        {
            PlayerCombatant hero = null;
            for (int seed = 0; seed < 12 && hero?.Knows("Flurry") != true; seed++)
                hero = Hero("Ranger", 1, new GridPos(2, 2), WeaponList.Shortbow, seed);
            Assert.True(hero.Knows("Flurry"));
            MonsterCombatant foe = Foe(3, 2);
            Assert.True(Encounter.PenaltyFor(hero, foe, agile, attacks) == AttackRules.MultipleAttackPenalty(attacks, agile));
            hero.Memory.Prey = foe;
            Assert.Equal(expected, Encounter.PenaltyFor(hero, foe, agile, attacks));
        }

        [Fact]
        public void ChampionProtectsAlly()
        {
            string[] texts = ["Retributive Strike", "Glimpse of Redemption", "Liberating Step", "Flash of Grandeur"];
            Eventually(() =>
            {
                PlayerCombatant champion = Hero("Champion", 1, new GridPos(2, 2), WeaponList.Longsword);
                PlayerCombatant ally = Hero("Rogue", 1, new GridPos(3, 3), WeaponList.Rapier);
                MonsterCombatant foe = Foe(3, 2);
                Encounter e = Begin(champion, ally, foe);
                List<string> log = new();
                e.LogAdded += log.Add;
                e.EndTurn();
                for (int i = 0; i < 12 && e.State == EncounterState.InProgress; i++)
                {
                    if (e.Current == foe && ally.Health.CurrentHp > 0)
                    {
                        foreach (int _ in Enumerable.Range(0, 3))
                            e.Strike(ally, foe.Strikes[0]);
                    }
                    if (log.Any(l => texts.Any(l.Contains)))
                        return true;
                    if (e.State == EncounterState.InProgress)
                        e.EndTurn();
                }
                return false;
            }, "champion nie reaguje");
        }

        [Fact]
        public void DrainBondedItemReturnsSlotOncePerDayAndIsSaved()
        {
            PlayerCombatant hero = Hero("Wizard", 5, new GridPos(2, 2), WeaponList.Dagger);
            Encounter e = Begin(hero, Foe(9, 2));
            Assert.False(Use(e, "Drain Bonded Item").Success);
            hero.Core.SpellSlotsUsed[3] = 1;
            hero.Core.SpellSlotsUsed[1] = 2;
            Assert.True(Use(e, "Drain Bonded Item").Success);
            Assert.Equal(0, hero.Core.SpellSlotsUsed[3]);
            Assert.False(Use(e, "Drain Bonded Item").Success);
            hero.Core.Rest();
            Assert.False(hero.Core.BondedItemDrained);
        }

        [Fact]
        public void EveryActionHasPolishSummary()
        {
            Assert.All(Encounter.AllActions, a => Assert.False(string.IsNullOrWhiteSpace(a.Summary), a.Name));
            Assert.Equal(Encounter.AllActions.Count, Encounter.AllActions.Select(a => a.Name).Distinct().Count());
        }

        // ---------- losowe walki ----------

        private static readonly Equipment.Weapon[] Arms = [WeaponList.Longsword, WeaponList.Rapier, WeaponList.Shortbow, WeaponList.Dagger, null];

        private static void PlayRandomly(string className, int level, int seed, HashSet<string> used)
        {
            Dice.SetSeed(seed);
            Random random = new(seed);
            BattleGrid grid = new(12, 10);
            grid[new GridPos(4, 4)] = TerrainType.Pillar;
            grid[new GridPos(7, 5)] = TerrainType.Difficult;
            PlayerCombatant hero = Hero(className, level, new GridPos(3, 4), Arms[seed % Arms.Length], seed, CatalogFeats);
            hero.Core.HasShield = seed % 4 == 1;
            hero.Core.SpellSlotsUsed[1] = 1;
            if (Alchemy.Knows(hero.Core))
            {
                hero.Core.Infused["Lesser Elixir of Life"] = 3;
                hero.Core.DailyUses[CharacterCore.VialKey] = 2;
            }
            if (seed % 3 == 0)
                hero.Core.EquippedArmor = ShopCatalog.Armors.First(a => a.Category == ArmorCategory.Heavy);
            PlayerCombatant ally = Hero(ClassList.All[seed % ClassList.All.Count].Name, level, new GridPos(3, 6), Arms[(seed + 1) % Arms.Length], seed + 1);
            MonsterCombatant[] foes = [Foe(5, 4, level, 60 + 25 * level), Foe(6, 4, level, 60 + 25 * level, "Zbój"), Foe(5, 7, level, 60 + 25 * level, "Rabuś")];
            Encounter e = new(grid, [hero, ally, .. foes]);
            e.Start();
            for (int step = 0; step < 220 && e.State == EncounterState.InProgress; step++)
            {
                Combatant unit = e.Current;
                if (unit != hero || e.IsAutomatic(hero))
                {
                    EnemyAi.PlayTurn(e);
                    continue;
                }
                List<(CombatAction Action, GridPos? At)> moves = new();
                foreach (CombatAction action in e.KnownActions(hero).Where(a => e.ActionUnavailable(a) == null))
                {
                    if (action.Target == ActionTarget.None)
                        moves.Add((action, null));
                    else
                        moves.AddRange(e.ActionCells(action).OrderBy(_ => random.Next()).Take(1).Select(p => (action, (GridPos?)p)));
                }
                int pick = random.Next(moves.Count + 3);
                if (pick < moves.Count)
                {
                    // Częściej to, czego jeszcze nie było
                    (CombatAction chosen, GridPos? at) = moves.Where(m => !used.Contains(m.Action.Name)).DefaultIfEmpty(moves[pick]).First();
                    int actions = hero.Actions.MainActions;
                    ActionResult result = e.UseAction(chosen, at);
                    Assert.True(result.Success, $"{chosen.Name}: {result.Message}");
                    Assert.False(string.IsNullOrWhiteSpace(result.Message), chosen.Name);
                    used.Add(chosen.Name);
                }
                else if (!EnemyAi.TakeAction(e) || hero.Actions.MainActions == 0)
                {
                    if (e.Current == hero)
                        e.EndTurn();
                }
                Assert.InRange(hero.Actions.MainActions, 0, 4);
                Assert.All(e.Combatants, c => Assert.InRange(c.Health.CurrentHp, 0, c.Health.MaxHp));
                List<Combatant> standing = e.Combatants.Where(c => !c.IsOut && c.SwallowedBy == null).ToList();
                foreach (IGrouping<GridPos, (GridPos Pos, Combatant Unit)> shared in standing.SelectMany(c => c.Cells.Select(p => (Pos: p, Unit: c))).GroupBy(c => c.Pos))
                {
                    Assert.True(shared.Count() == 1, $"{shared.Key}: {string.Join(", ", shared.Select(s => $"{s.Unit.Name} {s.Unit.Position} bok {s.Unit.Width}"))}\n{string.Join("\n", e.Log.TakeLast(6))}");
                    Assert.True(grid.IsPassable(shared.Key) || shared.First().Unit.Flies || shared.First().Unit.HasModifier("fly"), $"{shared.Key} {shared.First().Unit.Name}");
                }
            }
        }

        public static IEnumerable<object[]> ClassesAndLevels => ClassList.All.SelectMany(c => new[] { 1, 10, 20 }.Select(l => new object[] { c.Name, l }));

        [Theory]
        [MemberData(nameof(ClassesAndLevels))]
        public void RandomActionsNeverBreakFight(string className, int level)
        {
            for (int seed = 0; seed < 10; seed++)
                PlayRandomly(className, level, seed, new HashSet<string>());
        }

        // Części są niezależne: każda szuka co ósmej akcji, więc razem obejmują wszystkie
        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(4)]
        [InlineData(5)]
        [InlineData(6)]
        [InlineData(7)]
        public void EveryActionGetsUsedSomewhere(int part)
        {
            // Te wymagają rzadkich okoliczności albo ekwipunku i mają własne testy
            HashSet<string> expected = Encounter.AllActions.Select(a => a.Name).Except(["Seek", "Stabilize", "Stop Bleeding", "Healing Vial", "Inner Strength", "Share Rage", "Penetrating Shot", "Buckler Dance", "Twist the Knife", "Revivifying Mutagen", "Regurgitate Mutagen", "Advantageous Assault", "Bleed Out", "Sympathetic Strike", "Bond Conservation",
                // Te mają testy w MasterFeatTests
                "Brutal Finish", "Determination", "Impossible Volley", "Furious Grab", "Whirlwind Toss", "Warden's Reload", "Perfect Shot", "Graceful Poise", "Twinned Defense (Fighter)", "Penetrating Projectile", "Impaling Thrust", "Desperate Wrath", "Follow-Up Assault",
                // Testy w DevotedFeatTests i ArchmageFeatTests
                "Triumphant Inspiration", "Blaze of Revelation", "Cackle", "Effortless Concentration", "Blessed Counterstrike", "Gruesome Strike", "Ultimate Mercy", "Miracle Worker", "Channeling Block", "Mega Bomb",
                // Test w MartialFeatTests
                "Twirling Throw"]).Except(Encounter.AllActions.Where(a => a.Available != null || a.OnHazard || a.Need == StrikeNeed.TwoWeapons).Select(a => a.Name)).Except(NeedSetup).Where((_, i) => i % 8 == part).ToHashSet();
            // Walka wybiera najpierw to, czego jeszcze nie było, więc cudze akcje liczą się jako znane
            HashSet<string> used = Encounter.AllActions.Select(a => a.Name).Except(expected).ToHashSet();
            for (int seed = 0; seed < 400 && !expected.IsSubsetOf(used); seed++)
                PlayRandomly(ClassList.All[seed % ClassList.All.Count].Name, seed / ClassList.All.Count % 2 == 0 ? 10 : 20, seed, used);
            string missing = string.Join(", ", expected.Except(used));
            Assert.True(missing == "", missing);
        }
    }
}
