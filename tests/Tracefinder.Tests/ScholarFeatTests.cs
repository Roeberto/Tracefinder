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
    // Featy z EncounterScholarFeats: alchemik, śledczy, champion i kapłan. Wartości z danych Foundry, packs/pf2e/feats.
    public class ScholarFeatTests
    {
        private static PlayerCombatant Hero(string cls, int level, int x, int y, string weapon = null, params string[] options)
        {
            PlayerCombatant hero = ItemSetup.Hero(cls, level, new GridPos(x, y), weapon == null ? null : WeaponList.All.First(w => w.Name == weapon), options);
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

        private static ActionResult Use(Encounter e, string name, GridPos? at = null)
        {
            ActionResult result = e.UseAction(Encounter.ActionNamed(name), at);
            Assert.True(result.Success, $"{name}: {result.Message}");
            return result;
        }

        private static void Refused(Encounter e, string name, GridPos? at = null) => Assert.False(e.UseAction(Encounter.ActionNamed(name), at).Success, name);

        private static bool Logged(Encounter e, string text) => e.Log.Any(l => l.Contains(text));

        private static int Lost(Combatant unit) => unit.Health.MaxHp - unit.Health.CurrentHp;

        private static Consumable Give(PlayerCombatant hero, string name, int count = 3)
        {
            Consumable item = ItemSetup.Item(name);
            hero.Core.Infused[item.Name] = count;
            return item;
        }

        private static Spell Known(PlayerCombatant hero, string name)
        {
            Spell spell = SpellList.Named(name);
            for (int rank = 1; rank <= 5; rank++)
                hero.Core.KnownSpells.TryAdd(rank, new());
            hero.Core.KnownSpells[Math.Max(spell.BaseRank, 1)].Add(spell.Id);
            return spell;
        }

        private static string Throw(Encounter e, Consumable bomb, Combatant target)
        {
            ActionResult result = e.ThrowBomb(bomb, target);
            Assert.True(result.Success, result.Message);
            return result.Message;
        }

        // ---------- alchemik ----------

        [Fact]
        public void ImproviseAdmixtureRestoresVialsOnce()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Alchemist", 10, 5, 5, null, "Improvise Admixture");
                Encounter e = Fight(hero, Foe(12, 5));
                Refused(e, "Improvise Admixture");
                hero.Core.DailyUses[CharacterCore.VialKey] = 4;
                int before = Alchemy.VialsLeft(hero.Core);
                Use(e, "Improvise Admixture");
                Refused(e, "Improvise Admixture");
                Assert.InRange(Alchemy.VialsLeft(hero.Core) - before, 0, 3);
                return Alchemy.VialsLeft(hero.Core) == before + 2;
            }, "fiolki");
        }

        [Fact]
        public void MutagensCanBeSpent()
        {
            PlayerCombatant hero = Hero("Alchemist", 10, 5, 5, null, "Revivifying Mutagen", "Regurgitate Mutagen", "Mutant Physique");
            Consumable juggernaut = Give(hero, "Lesser Juggernaut Mutagen");
            Consumable bestial = Give(hero, "Lesser Bestial Mutagen");
            MonsterCombatant foe = Foe(8, 5);
            Encounter e = Fight(hero, foe);
            Refused(e, "Revivifying Mutagen");
            int threat = hero.SkillBonus(SkillName.Intimidation);
            Assert.True(e.UseItem(bestial).Success);
            Assert.Equal(threat + 1, hero.SkillBonus(SkillName.Intimidation));
            Assert.True(e.UseItem(juggernaut).Success);
            Assert.Equal(threat, hero.SkillBonus(SkillName.Intimidation));
            Assert.Equal(5, hero.Resistance("slashing"));
            Assert.Equal(0, hero.Resistance("fire"));
            hero.Health.TakeDamage(100);
            Use(e, "Revivifying Mutagen");
            Assert.InRange(Lost(hero), 70, 95);
            Assert.Equal(0, hero.Resistance("slashing"));
            ItemSetup.Return(e, hero);
            Refused(e, "Regurgitate Mutagen", foe.Position);
            e.UseItem(juggernaut);
            Use(e, "Regurgitate Mutagen", foe.Position);
            Assert.DoesNotContain(hero.Effects, x => x.Item?.IsMutagen == true);
        }

        [Fact]
        public void HealingBombHealsAtRange()
        {
            PlayerCombatant hero = Hero("Alchemist", 10, 5, 5, null, "Healing Bomb");
            PlayerCombatant hurt = Hero("Fighter", 10, 8, 5), near = Hero("Fighter", 10, 9, 5);
            Encounter e = Fight(hero, hurt, near, Foe(15, 5));
            Refused(e, "Healing Bomb", hurt.Position);
            Give(hero, "Lesser Elixir of Life");
            hurt.Health.TakeDamage(100);
            near.Health.TakeDamage(100);
            Use(e, "Healing Bomb", hurt.Position);
            Assert.InRange(Lost(hurt), 100 - 24, 100 - 9);
            Assert.Equal(97, Lost(near));
            Assert.Equal(2, hero.Core.Infused["Lesser Elixir of Life"]);
        }

        [Fact]
        public void HealingElixirsClotAndInvigorate()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Alchemist", 10, 5, 5, null, "Clotting Elixirs", "Invigorating Elixir", "Improved Invigorating Elixir");
                Consumable elixir = Give(hero, "Lesser Elixir of Life");
                Encounter e = Fight(hero, Foe(15, 5));
                hero.Persistent["bleed"] = new PersistentDamage("bleed", "1d6");
                hero.SetLingering(Condition.Frightened, 2);
                e.UseItem(elixir);
                return !hero.Persistent.ContainsKey("bleed") && !hero.Has(Condition.Frightened);
            }, "eliksir");
        }

        [Theory]
        [InlineData("olśnienie", Condition.Dazzled)]
        [InlineData("ogłuszenie", Condition.Deafened)]
        [InlineData("off-guard", Condition.OffGuard)]
        [InlineData("szybkość", null)]
        [InlineData("niezdarność", Condition.Clumsy)]
        [InlineData("osłabienie", Condition.Enfeebled)]
        [InlineData("otępienie", Condition.Stupefied)]
        public void DebilitatingBombHinders(string kind, Condition? harm)
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Alchemist", 10, 5, 5, null, "Debilitating Bomb", "Greater Debilitating Bomb");
                Consumable bomb = Give(hero, "Lesser Acid Flask");
                MonsterCombatant foe = Foe(8, 5);
                int speed = foe.SpeedFeet;
                Encounter e = Fight(hero, foe);
                Use(e, $"Debilitating Bomb: {kind}");
                Assert.Equal(3, hero.Actions.MainActions);
                Throw(e, bomb, foe);
                Assert.Null(hero.Memory.Additive);
                return harm is Condition c ? foe.Has(c) : foe.SpeedFeet == speed - 10;
            }, kind);
        }

        [Fact]
        public void SmokeBombConcealsArea()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Alchemist", 10, 5, 5, null, "Smoke Bomb");
                Consumable bomb = Give(hero, "Lesser Acid Flask");
                MonsterCombatant foe = Foe(9, 5), far = Foe(16, 5, "Daleki");
                Encounter e = Fight(hero, foe, far);
                Use(e, "Smoke Bomb");
                Throw(e, bomb, foe);
                return foe.Has(Condition.Concealed) && !far.Has(Condition.Concealed) && !hero.Has(Condition.Concealed);
            }, "dym");
        }

        [Fact]
        public void DirectionalBombsReachBehindTarget()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Alchemist", 10, 5, 5, null, "Directional Bombs");
                Consumable bomb = Give(hero, "Lesser Acid Flask");
                MonsterCombatant foe = Foe(8, 5), behind = Foe(11, 5, "Drugi"), side = Foe(8, 9, "Bok");
                PlayerCombatant ally = Hero("Fighter", 10, 7, 5);
                Encounter e = Fight(hero, ally, foe, behind, side);
                Throw(e, bomb, foe);
                Assert.Equal(0, Lost(ally));
                return Lost(behind) > 0 && Lost(side) == 0;
            }, "stożek");
        }

        private static (Encounter, PlayerCombatant, MonsterCombatant, CarriedWeapon) Poisoner(string weapon, params string[] feats)
        {
            PlayerCombatant hero = Hero("Alchemist", 10, 5, 5, weapon, feats);
            MonsterCombatant foe = Foe(6, 5);
            Encounter e = Fight(hero, foe);
            CarriedWeapon held = hero.Core.EquippedWeapon;
            held.Poison = ItemSetup.Item("Giant Centipede Venom");
            held.PoisonDc = 17;
            return (e, hero, foe, held);
        }

        [Fact]
        public void PoisonFeatsWork()
        {
            ItemSetup.Eventually(() =>
            {
                (Encounter e, PlayerCombatant hero, MonsterCombatant foe, _) = Poisoner("Dagger", "Pernicious Poison");
                e.Strike(foe, hero.Strikes[0]);
                return Logged(e, "rozbryzg trucizny zadaje 1");
            }, "Pernicious Poison");
            ItemSetup.Eventually(() =>
            {
                (Encounter e, PlayerCombatant hero, MonsterCombatant foe, CarriedWeapon held) = Poisoner("Dagger", "Sticky Poison");
                e.Strike(foe, hero.Strikes[0]);
                return Logged(e, "zostaje na broni") && held.Poison != null;
            }, "Sticky Poison");
            ItemSetup.Eventually(() =>
            {
                (Encounter e, PlayerCombatant hero, MonsterCombatant foe, _) = Poisoner("Dagger", "Tenacious Toxins");
                e.Strike(foe, hero.Strikes[0]);
                return foe.Afflictions.Any(a => a.RoundsLeft == 7);
            }, "Tenacious Toxins");
        }

        [Fact]
        public void PinpointPoisonerLowersFirstSave()
        {
            int Poisoned(params string[] feats)
            {
                int count = 0;
                for (int seed = 0; seed < 300; seed++)
                {
                    Dice.SetSeed(seed);
                    (Encounter e, PlayerCombatant hero, MonsterCombatant foe, _) = Poisoner("Dagger", feats);
                    foe.IsProne = true;
                    Dice.SetSeed(seed);
                    e.Strike(foe, hero.Strikes[0]);
                    count += foe.Afflictions.Count;
                }
                return count;
            }
            Assert.True(Poisoned("Pinpoint Poisoner") > Poisoned());
        }

        [Fact]
        public void FortifiedElixirGivesSecondChance()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Alchemist", 10, 5, 5, null, "Fortified Elixirs");
                Consumable antidote = Give(hero, "Lesser Antidote");
                PlayerCombatant rogue = new Turncoat(Hero("Rogue", 10, 6, 5, "Dagger"));
                rogue.Core.EquippedWeapon.Poison = ItemSetup.Item("Giant Centipede Venom");
                rogue.Core.EquippedWeapon.PoisonDc = 25;
                Encounter e = Fight(hero, rogue);
                e.UseItem(antidote);
                ItemSetup.Return(e, rogue);
                e.Strike(hero, rogue.Strikes[0]);
                return Logged(e, "drugą szansę") && !hero.Effects.Any(x => x.Item == antidote);
            }, "odtrutka");
        }

        [Fact]
        public void EfficientAlchemyMakesMoreItems()
        {
            int Made(params string[] feats)
            {
                PlayerCombatant hero = Hero("Alchemist", 10, 5, 5, null, feats);
                hero.Core.Infused.Clear();
                Alchemy.Prepare(hero.Core);
                return hero.Core.Infused.Values.Sum();
            }
            int usual = Made();
            Assert.Equal(usual + 2, Made("Efficient Alchemy (Alchemist)"));
            Assert.Equal(usual + 4, Made("Efficient Alchemy (Alchemist)", "Advanced Efficient Alchemy"));
        }

        [Fact]
        public void SoothingVialsCalm()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Alchemist", 10, 5, 5, null, "Chirurgeon", "Soothing Vials");
                Encounter e = Fight(hero, Foe(15, 5));
                hero.SetLingering(Condition.Frightened, 2);
                hero.Health.TakeDamage(50);
                Use(e, "Healing Vial", hero.Position);
                return !hero.Has(Condition.Frightened);
            }, "Soothing Vials");
        }

        // ---------- śledczy ----------

        [Fact]
        public void PersonOfInterestMakesStratagemFree()
        {
            PlayerCombatant hero = Hero("Investigator", 10, 5, 5, "Rapier", "Person of Interest", "Defensive Stratagem");
            MonsterCombatant foe = Foe(6, 5), other = Foe(8, 5, "Drugi");
            Encounter e = Fight(hero, foe, other);
            string free = "Devise a Stratagem (Person of Interest)";
            Refused(e, free, foe.Position);
            Use(e, "Person of Interest", foe.Position);
            Refused(e, "Person of Interest", foe.Position);
            Refused(e, free, other.Position);
            Use(e, free, foe.Position);
            Assert.Equal(2, hero.Actions.MainActions);
            Refused(e, "Devise a Stratagem", foe.Position);
            Assert.Equal(foe, hero.Memory.StratagemTarget);

            int reflex = hero.SaveBonus(SaveType.Reflex);
            Use(e, "Defensive Stratagem");
            Assert.False(e.Strike(foe, hero.Strikes[0]).Success);
            Assert.True(e.Strike(other, hero.Strikes[0]).Success || BattleGrid.DistanceFeet(hero, other) > 5);
            ItemSetup.Return(e, foe);
            e.Strike(hero, foe.Strikes[0]);
            Assert.Contains($"AC {hero.ArmorClass + 1}", e.Log.Last(l => l.Contains("atakuje")));
            Assert.Equal(reflex, hero.SaveBonus(SaveType.Reflex));
            ItemSetup.Return(e, hero);
            Assert.True(e.Strike(foe, hero.Strikes[0]).Success);
        }

        [Fact]
        public void SuspectOfOpportunityReacts()
        {
            PlayerCombatant hero = Hero("Investigator", 10, 5, 5, "Rapier", "Person of Interest", "Suspect of Opportunity");
            MonsterCombatant foe = Foe(6, 5);
            Encounter e = Fight(hero, foe);
            ItemSetup.Return(e, foe);
            e.Strike(hero, foe.Strikes[0]);
            Assert.True(Logged(e, "na celownik"));
            ItemSetup.Return(e, hero);
            Use(e, "Devise a Stratagem (Person of Interest)", foe.Position);
            Assert.Equal(3, hero.Actions.MainActions);
        }

        private static void Plan(Encounter e, PlayerCombatant hero, Combatant foe, int natural)
        {
            Use(e, "Devise a Stratagem", foe.Position);
            hero.Memory.StratagemRoll = natural;
        }

        [Fact]
        public void StratagemHitsHaveExtras()
        {
            Dice.SetSeed(1);
            PlayerCombatant hero = Hero("Investigator", 10, 5, 5, "Rapier", "Shared Stratagem", "Scalpel's Point", "Strategic Assessment");
            PlayerCombatant ally = Hero("Fighter", 10, 7, 5, "Longsword");
            MonsterCombatant foe = Foe(6, 5);
            Encounter e = Fight(hero, ally, foe);
            Plan(e, hero, foe, 20);
            e.Strike(foe, hero.Strikes[0]);
            Assert.True(foe.Persistent.ContainsKey("bleed"));
            Assert.True(Logged(e, "najsłabszy rzut"));
            Assert.Contains(foe.Effects, x => x.OffGuardTo == ally);
            ItemSetup.Return(e, ally);
            e.Strike(foe, ally.Strikes[0]);
            Assert.DoesNotContain(foe.Effects, x => x.OffGuardTo == ally);
        }

        [Fact]
        public void CertainStratagemHurtsOnMiss()
        {
            Dice.SetSeed(1);
            PlayerCombatant hero = Hero("Investigator", 10, 5, 5, "Rapier", "Certain Stratagem");
            MonsterCombatant foe = Foe(6, 5, level: 12);
            Encounter e = Fight(hero, foe);
            Plan(e, hero, foe, 5);
            e.Strike(foe, hero.Strikes[0]);
            Assert.InRange(Lost(foe), 1, 9);
            Assert.True(Logged(e, "Certain Stratagem"));
        }

        [Fact]
        public void AthleticStrategistPlansManeuver()
        {
            PlayerCombatant hero = Hero("Investigator", 10, 5, 5, null, "Athletic Strategist");
            MonsterCombatant foe = Foe(6, 5);
            Encounter e = Fight(hero, foe);
            Plan(e, hero, foe, 20);
            Assert.True(e.Trip(foe).Success);
            Assert.True(foe.IsProne);
            Assert.Null(hero.Memory.StratagemTarget);
        }

        [Fact]
        public void TakedownExpertUsesClubs()
        {
            foreach (bool knows in new[] { false, true })
            {
                PlayerCombatant hero = Hero("Investigator", 10, 5, 5, "Club", knows ? ["Takedown Expert"] : []);
                MonsterCombatant foe = Foe(6, 5);
                Encounter e = Fight(hero, foe);
                Plan(e, hero, foe, 19);
                e.Strike(foe, hero.Strikes.First(s => s.Weapon.Name == "Club"));
                Assert.Equal(knows, Logged(e, "Strategic Strike"));
            }
        }

        [Fact]
        public void KnownWeaknessesGuideParty()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Investigator", 10, 5, 5, "Rapier", "Known Weaknesses");
                PlayerCombatant ally = Hero("Fighter", 10, 7, 5, "Longsword");
                MonsterCombatant foe = Foe(6, 5);
                Encounter e = Fight(hero, ally, foe);
                Use(e, "Devise a Stratagem", foe.Position);
                Assert.Contains(foe, hero.Memory.Recalled);
                return hero.CircumstanceBonus("attack") == 1 && ally.CircumstanceBonus("attack") == 1;
            }, "Known Weaknesses");
        }

        [Fact]
        public void ConnectTheDotsHelpsAlly()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Investigator", 10, 5, 5, "Rapier", "Connect the Dots");
                PlayerCombatant ally = Hero("Fighter", 10, 7, 5, "Longsword");
                MonsterCombatant foe = Foe(6, 5);
                Encounter e = Fight(hero, ally, foe);
                Use(e, "Connect the Dots", foe.Position);
                ItemSetup.Return(e, hero);
                Refused(e, "Connect the Dots", foe.Position);
                return Logged(e, "+2 do ataków");
            }, "Connect the Dots");
        }

        [Fact]
        public void JustOneMoreThingRepeatsFailure()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Investigator", 10, 5, 5, "Rapier", "Just One More Thing");
                MonsterCombatant foe = Foe(6, 5, level: 8);
                Encounter e = Fight(hero, foe);
                Refused(e, "Just One More Thing");
                Use(e, "Demoralize", foe.Position);
                if (hero.Memory.FailedTalk.Target == null)
                {
                    Refused(e, "Just One More Thing");
                    return false;
                }
                Use(e, "Just One More Thing");
                Refused(e, "Just One More Thing");
                return foe.Has(Condition.Frightened);
            }, "Just One More Thing");
        }

        [Fact]
        public void OngoingStrategyAddsFlatDamage()
        {
            int Hit(params string[] feats)
            {
                Dice.SetSeed(5);
                PlayerCombatant hero = Hero("Investigator", 10, 5, 5, "Rapier", feats);
                MonsterCombatant foe = Foe(6, 5);
                Encounter e = Fight(hero, foe);
                foe.IsProne = true;
                Dice.SetSeed(9);
                e.Strike(foe, hero.Strikes[0]);
                Assert.True(Lost(foe) > 0);
                return Lost(foe) / (Logged(e, "krytyczny sukces") ? 2 : 1);
            }
            Assert.Equal(3, Hit("Ongoing Strategy") - Hit());
        }

        // ---------- champion ----------

        [Fact]
        public void NimbleReprisalStepsCloser()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant champion = Hero("Champion", 10, 4, 5, "Longsword", "Justice", "Nimble Reprisal");
                PlayerCombatant ally = Hero("Wizard", 10, 7, 5);
                MonsterCombatant foe = Foe(6, 5);
                Encounter e = Fight(foe, champion, ally);
                e.Strike(ally, foe.Strikes[0]);
                return Logged(e, "Retributive Strike!") && BattleGrid.DistanceFeet(champion, foe) == 5;
            }, "krok");
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant champion = Hero("Champion", 10, 3, 5, "Shortbow", "Justice", "Nimble Reprisal");
                PlayerCombatant ally = Hero("Wizard", 10, 5, 6);
                MonsterCombatant foe = Foe(6, 5);
                Encounter e = Fight(foe, champion, ally);
                e.Strike(ally, foe.Strikes[0]);
                return e.Log.Any(l => l.StartsWith("Retributive Strike!") && l.Contains("Shortbow"));
            }, "strzał");
        }

        [Fact]
        public void ShieldOfReckoningDoesBoth()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant champion = Hero("Champion", 10, 5, 5, "Longsword", "Justice", "Shield Block", "Shield Warden", "Shield of Reckoning");
                champion.Core.TakeShield(ShopCatalog.SteelShield);
                PlayerCombatant ally = Hero("Wizard", 10, 5, 6);
                MonsterCombatant foe = Foe(6, 5, level: 9);
                Encounter e = Fight(champion, foe, ally);
                e.RaiseShield();
                ItemSetup.Return(e, foe);
                e.Strike(ally, foe.Strikes[0]);
                return Logged(e, "blokuje tarczą") && Logged(e, "Retributive Strike!");
            }, "blok i reakcja");
        }

        [Fact]
        public void GreaterCrueltyHinders()
        {
            foreach ((string kind, Condition harm) in new[] { ("niezdarność", Condition.Clumsy), ("otępienie", Condition.Stupefied) })
            {
                ItemSetup.Eventually(() =>
                {
                    PlayerCombatant hero = Hero("Champion", 10, 5, 5, "Longsword", "Desecration", "Cruelty", "Greater Cruelty");
                    Spell touch = Known(hero, "Touch of the Void");
                    MonsterCombatant foe = Foe(6, 5);
                    Encounter e = Fight(hero, foe);
                    Use(e, $"Greater Cruelty: {kind}");
                    ActionResult cast = e.CastSpell(touch, foe);
                    Assert.True(cast.Success, cast.Message);
                    return foe.Has(harm);
                }, kind);
            }
        }

        // ---------- kapłan ----------

        private static PlayerCombatant HolyCleric(params string[] feats)
        {
            PlayerCombatant hero = Hero("Cleric", 10, 5, 5, "Longsword", ["Iomedae", "Holy", .. feats]);
            Assert.True(hero.Build.HasRoll("sanctification:holy"));
            return hero;
        }

        [Fact]
        public void DivineCastigationHurtsFiends()
        {
            MonsterCombatant spared = Monster("Imp", 7, 5);
            PlayerCombatant plain = HolyCleric();
            Assert.False(Fight(plain, spared).CastSpell(Known(plain, "Heal"), spared, 1, 2).Success);
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = HolyCleric("Divine Castigation", "Castigating Weapon");
                MonsterCombatant fiend = Monster("Imp", 7, 5), bandit = Foe(8, 5);
                Encounter e = Fight(hero, fiend, bandit);
                Assert.False(e.CastSpell(Known(hero, "Heal"), bandit, 1, 2).Success);
                ActionResult cast = e.CastSpell(SpellList.Heal, fiend, 1, 2);
                Assert.True(cast.Success, cast.Message);
                return Lost(fiend) > 0 && hero.Effects.Any(x => x.Name == "Castigating Weapon");
            }, "Divine Castigation");
        }

        [Fact]
        public void SanctifyArmamentHurtsOpposed()
        {
            int Hit(bool blessed, bool fiend)
            {
                Dice.SetSeed(3);
                PlayerCombatant hero = HolyCleric("Sanctify Armament");
                MonsterCombatant foe = fiend ? Monster("Hell Hound", 6, 5) : Foe(6, 5);
                Encounter e = Fight(hero, foe);
                if (blessed)
                    Use(e, "Sanctify Armament");
                int total = 0;
                for (int seed = 0; seed < 40; seed++)
                {
                    hero.Actions.ResetTurn();
                    Dice.SetSeed(seed);
                    int before = Lost(foe);
                    e.Strike(foe, hero.Strikes[0]);
                    total += Lost(foe) - before;
                }
                return total;
            }
            Assert.True(Hit(true, true) > Hit(false, true) + 40);
            Assert.Equal(Hit(false, false), Hit(true, false));
        }

        [Fact]
        public void PremonitionHelpsAgainstHazards()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Cleric", 10, 5, 5, null, "Premonition of Avoidance", "Shared Avoidance");
                Encounter e = Fight(hero, Foe(18, 5));
                HazardData data = HazardList.All.First(h => h.Name == "Hidden Pit");
                Hazard pit = e.PlaceHazard(data, new GridPos(6, 5), true);
                e.GmFireHazard(pit, hero);
                return Logged(e, "przeczuwa zagrożenie") && hero.Actions.Reaction == 0;
            }, "przeczucie");
        }

        [Fact]
        public void DivineRebuttalStrikesCaster()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = HolyCleric("Divine Rebuttal");
                PlayerCombatant ally = Hero("Fighter", 10, 9, 5);
                PlayerCombatant wizard = new Turncoat(Hero("Wizard", 10, 6, 5));
                Spell fear = Known(wizard, "Fear");
                Encounter e = Fight(wizard, hero, ally);
                Assert.True(e.CastSpell(fear, ally).Success);
                return Logged(e, "Divine Rebuttal!") && Lost(wizard) > 0;
            }, "Divine Rebuttal");
        }

        [Fact]
        public void MagicHandsImproveTreatWounds()
        {
            int Healed(params string[] feats)
            {
                int total = 0;
                for (int seed = 0; seed < 50; seed++)
                {
                    Dice.SetSeed(seed);
                    PlayerCombatant hero = Hero("Cleric", 10, 5, 5, null, feats);
                    hero.Core.SkillIncreases[SkillName.Medicine] = ProficiencyRank.Trained;
                    hero.Health.TakeDamage(1000);
                    Dice.SetSeed(seed);
                    total += Healing.TreatWounds(hero.Core, hero.ClassStats).Healed;
                }
                return total;
            }
            Assert.True(Healed("Healing Hands", "Magic Hands") > Healed("Healing Hands") + 300);
        }

        [Fact]
        public void ZealousRushMovesAfterSelfSpell()
        {
            PlayerCombatant hero = Hero("Cleric", 10, 5, 5, null, "Zealous Rush");
            Spell shield = Known(hero, "Shield");
            Encounter e = Fight(hero, Foe(15, 5));
            ActionResult cast = e.CastSpell(shield, hero);
            Assert.True(cast.Success, cast.Message);
            Assert.Equal(2, hero.Actions.FreeSteps);
            Assert.Equal(0, hero.Actions.Reaction);
        }
    }
}
