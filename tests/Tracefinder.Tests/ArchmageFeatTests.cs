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
    // Featy z EncounterArchmageFeats: klasy czarujące, poziomy 12-20. Wartości z danych Foundry, packs/pf2e/feats.
    public class ArchmageFeatTests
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

        private static Spell Known(PlayerCombatant hero, string name)
        {
            Spell spell = SpellList.Named(name);
            for (int rank = 1; rank <= 5; rank++)
                hero.Core.KnownSpells.TryAdd(rank, new());
            hero.Core.KnownSpells[Math.Max(spell.BaseRank, 1)].Add(spell.Id);
            return spell;
        }

        private static ActionResult Cast(Encounter e, Spell spell, Combatant target, int? rank = null, int? actions = null)
        {
            ActionResult result = e.CastSpell(spell, target, rank, actions);
            Assert.True(result.Success, $"{spell.Name}: {result.Message}");
            return result;
        }

        private static bool HasKind(Combatant unit, string kind) => unit.Effects.Any(x => x.Modifiers.Any(m => m.Kind == kind));

        private static void Pick(PlayerCombatant hero, string feat, string value)
        {
            hero.Core.Choices[hero.Build.Choices.First(c => c.Owner.Name == feat).Key] = value;
        }

        private static void Spend(PlayerCombatant hero, int rank) => hero.Core.SpellSlotsUsed[rank] = 10;

        // ---------- sloty ----------

        [Theory]
        [InlineData("Bard", "Perfect Encore")]
        [InlineData("Druid", "Hierophant's Power")]
        [InlineData("Oracle", "Oracular Providence")]
        [InlineData("Sorcerer", "Bloodline Perfection")]
        [InlineData("Witch", "Patron's Truth")]
        [InlineData("Wizard", "Archwizard's Might")]
        public void CapstoneAddsTopSlot(string cls, string feat)
        {
            Assert.Equal(Hero(cls, 20, 5, 5).Core.FreeSlots(10) + 1, Hero(cls, 20, 5, 5, null, feat).Core.FreeSlots(10));
        }

        [Fact]
        public void SpellMasteryAddsFourSlots()
        {
            CharacterCore plain = Hero("Wizard", 20, 5, 5).Core, master = Hero("Wizard", 20, 5, 5, null, "Spell Mastery").Core;
            Assert.Equal(4, Enumerable.Range(1, 10).Sum(master.FreeSlots) - Enumerable.Range(1, 10).Sum(plain.FreeSlots));
        }

        [Theory]
        [InlineData("Bard", "Deep Lore", 18)]
        [InlineData("Sorcerer", "Greater Mental Evolution", 16)]
        public void WiderRepertoire(string cls, string feat, int level)
        {
            PlayerCombatant plain = Hero(cls, level, 5, 5), wide = Hero(cls, level, 5, 5, null, feat);
            for (int rank = 1; rank <= level / 2; rank++)
                Assert.Equal(Spellcasting.ChoiceCount(plain.Core, plain.ClassStats, rank) + 1, Spellcasting.ChoiceCount(wide.Core, wide.ClassStats, rank));
        }

        [Theory]
        [InlineData("Bard", "Studious Capacity", 16, 1)]
        [InlineData("Oracle", "Divine Effusion", 18, 2)]
        [InlineData("Sorcerer", "Greater Vital Evolution", 16, 2)]
        public void CastsWithoutSlots(string cls, string feat, int level, int uses)
        {
            PlayerCombatant hero = Hero(cls, level, 5, 5, null, feat);
            Spell fear = Known(hero, "Fear");
            for (int rank = 1; rank <= 10; rank++)
                Spend(hero, rank);
            Assert.Equal(uses == 2, hero.Core.CastingRanks(fear, hero.ClassStats).Contains(level / 2));
            for (int i = 0; i < uses; i++)
            {
                List<int> ranks = hero.Core.CastingRanks(fear, hero.ClassStats);
                Assert.NotEmpty(ranks);
                hero.Core.ConsumeSlot(fear, ranks[0], hero.ClassStats);
                Assert.DoesNotContain(ranks[0], hero.Core.CastingRanks(fear, hero.ClassStats));
            }
            Assert.Empty(hero.Core.CastingRanks(fear, hero.ClassStats));
        }

        [Fact]
        public void SiphonPowerPaysForPatronSpell()
        {
            PlayerCombatant hero = Hero("Witch", 16, 5, 5, null, "Siphon Power");
            Spell gift = Spellcasting.Granted(hero.Core, hero.ClassStats).First(s => !s.IsCantrip && !s.IsFocus && s.BaseRank <= 7);
            hero.Core.ConsumeSlot(gift, 7, hero.ClassStats);
            Assert.Equal(0, hero.Core.SpellSlotsUsed.GetValueOrDefault(7));
            hero.Core.ConsumeSlot(gift, 7, hero.ClassStats);
            Assert.Equal(1, hero.Core.SpellSlotsUsed.GetValueOrDefault(7));
        }

        [Fact]
        public void TrueShapeshifterCastsNatureIncarnate()
        {
            PlayerCombatant hero = Hero("Druid", 20, 5, 5, null, "True Shapeshifter");
            Encounter e = Fight(hero, Foe(12, 5));
            Spell nature = SpellList.Named("Nature Incarnate");
            Assert.Contains(nature, Spellcasting.Castable(hero.Core, hero.ClassStats));
            Cast(e, nature, hero);
            Assert.NotNull(hero.Form);
            Assert.Empty(hero.Core.CastingRanks(nature, hero.ClassStats));
        }

        [Fact]
        public void SuperiorBondDrainsTwice()
        {
            PlayerCombatant hero = Hero("Wizard", 14, 5, 5, null, "Superior Bond");
            Encounter e = Fight(hero, Foe(12, 5));
            hero.Core.SpellSlotsUsed[7] = 2;
            hero.Core.SpellSlotsUsed[5] = 2;
            Use(e, "Drain Bonded Item");
            Assert.Equal(1, hero.Core.SpellSlotsUsed[7]);
            Use(e, "Drain Bonded Item");
            Assert.Equal((1, 1), (hero.Core.SpellSlotsUsed[7], hero.Core.SpellSlotsUsed[5]));
            Refused(e, "Drain Bonded Item");
        }

        [Fact]
        public void RevelationsFocusRestoresAll()
        {
            PlayerCombatant hero = Hero("Oracle", 14, 5, 5, null, "Revelation's Focus");
            hero.Core.FocusSpent = 3;
            Spellcasting.Refocus(hero.Core, hero.ClassStats);
            Assert.Equal(0, hero.Core.FocusSpent);
        }

        [Theory]
        [InlineData("Druid", "Ley Line Conduit")]
        [InlineData("Sorcerer", "Bloodline Conduit")]
        [InlineData("Oracle", "Mystery Conduit")]
        public void ConduitSparesSlot(string cls, string feat)
        {
            PlayerCombatant hero = Hero(cls, 20, 5, 5, null, feat);
            Spell spell = Known(hero, "Force Barrage");
            MonsterCombatant foe = Foe(8, 5);
            Encounter e = Fight(hero, foe);
            Use(e, feat);
            Cast(e, spell, foe, 5, 1);
            Assert.Equal(0, hero.Core.SpellSlotsUsed.GetValueOrDefault(5));
            Cast(e, spell, foe, 5, 1);
            Assert.Equal(1, hero.Core.SpellSlotsUsed[5]);
            Assert.Equal(cls == "Oracle" ? 1 : 0, hero.Core.Cursebound);
            if (cls != "Oracle")
                Refused(e, feat);
        }

        // ---------- bard ----------

        [Fact]
        public void VigorousAnthemGivesHealth()
        {
            PlayerCombatant bard = Hero("Bard", 18, 5, 5, null, "Vigorous Anthem");
            PlayerCombatant ally = Hero("Fighter", 18, 6, 5, "Longsword");
            MonsterCombatant foe = Foe(7, 5);
            Encounter e = Fight(bard, ally, foe);
            Use(e, "Vigorous Anthem");
            Cast(e, SpellList.Named("Courageous Anthem"), bard);
            Assert.Equal((6, 6), (bard.TemporaryHp, ally.TemporaryHp));
        }

        [Fact]
        public void DiscordantVoiceAddsSound()
        {
            int Blow(params string[] feats)
            {
                PlayerCombatant bard = Hero("Bard", 18, 5, 5, null, feats);
                PlayerCombatant ally = Hero("Fighter", 18, 6, 5, "Longsword");
                MonsterCombatant foe = Foe(7, 5);
                Encounter e = Fight(bard, ally, foe);
                Cast(e, SpellList.Named("Courageous Anthem"), bard);
                ItemSetup.Return(e, ally);
                e.GmMove(foe, new GridPos(7, 5));
                int before = Lost(foe);
                Dice.SetSeed(6);
                e.Strike(foe, ally.Strikes[0]);
                return Lost(foe) - before;
            }
            Assert.InRange(Blow("Discordant Voice") - Blow(), 1, 12);
        }

        [Fact]
        public void OnslaughtRunsAndStrikes()
        {
            PlayerCombatant bard = Hero("Bard", 16, 5, 5, null, "Courageous Onslaught");
            PlayerCombatant ally = Hero("Fighter", 16, 6, 5, "Longsword");
            MonsterCombatant foe = Foe(9, 5);
            Encounter e = Fight(bard, ally, foe);
            ItemSetup.Return(e, bard);
            e.GmMove(foe, new GridPos(10, 5));
            e.GmMove(ally, new GridPos(6, 5));
            ally.Actions.RestoreReaction();
            Use(e, "Courageous Onslaught");
            Cast(e, SpellList.Named("Courageous Anthem"), bard);
            Assert.True(Logged(e, "Courageous Onslaught! Fighter rusza"));
            Assert.Equal(5, BattleGrid.DistanceFeet(ally, foe));
            Assert.Equal(0, ally.Actions.Reaction);
        }

        [Fact]
        public void SharedAssaultCallsSecondAlly()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant bard = Hero("Bard", 12, 5, 5, null, "Courageous Assault", "Shared Assault");
                PlayerCombatant ally = Hero("Fighter", 12, 7, 5, "Longsword"), other = Hero("Barbarian", 12, 9, 5, "Longsword");
                MonsterCombatant foe = Foe(8, 5);
                Encounter e = Fight(bard, ally, other, foe);
                e.GmMove(foe, new GridPos(8, 5));
                e.GmMove(ally, new GridPos(7, 5));
                e.GmMove(other, new GridPos(9, 5));
                ally.Actions.RestoreReaction();
                other.Actions.RestoreReaction();
                Use(e, "Courageous Assault");
                Cast(e, SpellList.Named("Courageous Anthem"), bard);
                return ally.Actions.Reaction == 0 && other.Actions.Reaction == 0;
            }, "Shared Assault");
        }

        [Fact]
        public void TriumphantInspirationIsFree()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant bard = Hero("Bard", 14, 5, 5, "Longsword", "Triumphant Inspiration");
                MonsterCombatant foe = Foe(6, 5);
                Encounter e = Fight(bard, foe);
                e.GmMove(foe, new GridPos(6, 5));
                Refused(e, "Triumphant Inspiration");
                e.Strike(foe, bard.Strikes[0]);
                if (bard.Memory.LastStrike?.Critical != true)
                    return false;
                Use(e, "Triumphant Inspiration");
                int left = bard.Actions.MainActions;
                Cast(e, SpellList.Named("Courageous Anthem"), bard);
                Assert.Equal(left, bard.Actions.MainActions);
                return true;
            }, "krytyk");
        }

        [Fact]
        public void EternalCompositionGivesOneFreeSong()
        {
            PlayerCombatant bard = Hero("Bard", 20, 5, 5, null, "Eternal Composition", "Symphony of the Muse");
            Encounter e = Fight(bard, Foe(12, 5));
            Spell anthem = SpellList.Named("Courageous Anthem");
            Assert.Equal(0, e.SpellCost(anthem, 1));
            Cast(e, anthem, bard);
            Assert.Equal(3, bard.Actions.MainActions);
            Cast(e, anthem, bard);
            Assert.Equal(2, bard.Actions.MainActions);
        }

        [Fact]
        public void SymphonyKeepsSongs()
        {
            foreach (bool symphony in new[] { true, false })
            {
                PlayerCombatant bard = Hero("Bard", 20, 5, 5, null, symphony ? ["Rallying Anthem", "Symphony of the Muse"] : ["Rallying Anthem"]);
                Encounter e = Fight(bard, Foe(12, 5));
                Cast(e, SpellList.Named("Courageous Anthem"), bard);
                Assert.Equal(symphony, e.CastSpell(SpellList.Named("Rallying Anthem"), bard).Success);
                Assert.Equal(symphony ? 2 : 1, bard.Effects.Where(x => x.Spell?.IsComposition == true).Select(x => x.Spell).Distinct().Count());
            }
        }

        [Fact]
        public void KnowledgeComesQuickly()
        {
            PlayerCombatant bard = Hero("Bard", 14, 5, 5, null, "True Hypercognition", "Enigma's Knowledge");
            MonsterCombatant[] foes = Enumerable.Range(0, 6).Select(i => Foe(12, i + 1, "Wróg " + i)).ToArray();
            Encounter e = Fight([bard, .. foes]);
            Use(e, "Recall Knowledge", foes[0].Position);
            Assert.Equal(3, bard.Actions.MainActions);
            Use(e, "True Hypercognition");
            Assert.Equal((2, 6), (bard.Actions.MainActions, bard.Memory.Recalled.Count));
            Refused(e, "True Hypercognition");
        }

        [Fact]
        public void EffortlessConcentrationSustainsForFree()
        {
            PlayerCombatant hero = Hero("Druid", 16, 5, 5, null, "Effortless Concentration");
            Spell flame = Known(hero, "Floating Flame");
            MonsterCombatant foe = Foe(8, 5);
            Encounter e = Fight(hero, foe);
            Refused(e, "Effortless Concentration");
            Cast(e, flame, foe);
            ItemSetup.Return(e, hero);
            Use(e, "Effortless Concentration");
            Assert.True(e.Sustain(e.SustainableSpells(hero).Single()).Success);
            Assert.Equal(3, hero.Actions.MainActions);
            ItemSetup.Return(e, hero);
            Assert.True(e.Sustain(e.SustainableSpells(hero).Single()).Success);
            Assert.Equal(2, hero.Actions.MainActions);
        }

        [Fact]
        public void ReverberateReturnsSound()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant bard = Hero("Bard", 12, 5, 5, null, "Reverberate");
                MonsterCombatant foe = Foe(8, 5);
                Encounter e = Fight(bard, foe);
                bard.Actions.RestoreReaction();
                int lost = e.DealDamage(foe, bard, [new DamagePart(100, "sonic")]);
                if (lost == 100)
                    return false;
                Assert.Contains(100 - lost, new[] { 24, 48 });
                Cast(e, SpellList.Named("Courageous Anthem"), bard);
                return Lost(foe) == 100 - lost && Logged(e, "Reverberate: Bandyta");
            }, "Reverberate");
        }

        [Fact]
        public void ResoundingFinaleEndsSong()
        {
            PlayerCombatant bard = Hero("Bard", 16, 5, 5, null, "Resounding Finale");
            PlayerCombatant ally = Hero("Fighter", 16, 6, 5);
            MonsterCombatant foe = Foe(8, 5);
            Encounter e = Fight(bard, ally, foe);
            Cast(e, SpellList.Named("Courageous Anthem"), bard);
            bard.Actions.RestoreReaction();
            Assert.Equal(84, e.DealDamage(foe, ally, [new DamagePart(100, "sonic")]));
            Assert.Equal(84, e.DealDamage(foe, bard, [new DamagePart(100, "sonic")]));
            Assert.DoesNotContain(ally.Effects, x => x.Name == "Courageous Anthem");
            e.EndTurn();
            Assert.Equal(100, e.DealDamage(foe, ally, [new DamagePart(100, "sonic")]));
        }

        // ---------- druid ----------

        [Theory]
        [InlineData(12, 2)]
        [InlineData(20, 4)]
        public void GarlandHurtsWhoStays(int level, int dice)
        {
            PlayerCombatant hero = Hero("Druid", level, 5, 5, null, "Garland Spell");
            Spell plant = SpellList.All.First(s => s.Traits.Contains("plant") && s.WorksInCombat && !s.IsFocus && !s.IsCantrip && s.IsHostile && s.Name == "Entangling Flora");
            Known(hero, plant.Name);
            MonsterCombatant foe = Foe(8, 5);
            Encounter e = Fight(hero, foe);
            Use(e, "Garland Spell");
            Cast(e, plant, foe, null, plant.MinActions);
            Assert.True(Logged(e, "Garland Spell: kolce"), plant.Name);
            ItemSetup.Return(e, foe);
            int before = Lost(foe);
            e.EndTurn();
            Assert.True(Logged(e, "Garland Spell: Bandyta"));
            Assert.InRange(Lost(foe) - before, dice, 6 * dice + 60);
            Assert.False(Logged(e, "Garland Spell: Druid"));
        }

        [Fact]
        public void PrimalAegisAndTimelessNature()
        {
            PlayerCombatant hero = Hero("Druid", 18, 5, 5, null, "Primal Aegis", "Timeless Nature");
            PlayerCombatant near = Hero("Fighter", 18, 6, 5), far = Hero("Fighter", 18, 20, 5);
            MonsterCombatant foe = Foe(8, 5);
            Encounter e = Fight(hero, near, far, foe);
            e.GmMove(far, new GridPos(20, 5));
            int wisdom = hero.Core.AbilityModifier(AbilityScore.Wisdom);
            Assert.Equal(50 - wisdom, e.DealDamage(foe, near, [new DamagePart(50, "fire")]));
            Assert.Equal(50, e.DealDamage(foe, near, [new DamagePart(50, "mental")]));
            Assert.Equal(50, e.DealDamage(foe, far, [new DamagePart(50, "cold")]));
        }

        // ---------- wyrocznia ----------

        [Fact]
        public void EpiphanyRaisesDyingOracle()
        {
            PlayerCombatant hero = Hero("Oracle", 12, 5, 5, null, "Epiphany at the Crossroads");
            PlayerCombatant ally = Hero("Fighter", 12, 6, 5);
            Encounter e = Fight(ally, hero, Foe(20, 5));
            hero.Health.TakeDamage(9000);
            Assert.True(hero.IsOut);
            ItemSetup.Return(e, hero);
            Assert.False(hero.IsOut);
            Assert.Equal((24, 1, false), (hero.Health.CurrentHp, hero.Health.Wounded, hero.IsProne));
            Assert.Equal(1, hero.Core.UsedToday("Epiphany at the Crossroads"));
        }

        [Fact]
        public void ForestallCurseHoldsOnce()
        {
            PlayerCombatant hero = Hero("Oracle", 20, 5, 5, null, "Forestall Curse", "Mystery Conduit");
            Encounter e = Fight(hero, Foe(12, 5));
            Use(e, "Forestall Curse");
            Use(e, "Mystery Conduit");
            Assert.Equal(0, hero.Core.Cursebound);
            Use(e, "Mystery Conduit");
            Assert.Equal(1, hero.Core.Cursebound);
            Refused(e, "Forestall Curse");
        }

        [Fact]
        public void LighterThanAirFliesWhileCursed()
        {
            PlayerCombatant hero = Hero("Oracle", 20, 5, 5, null, "Lighter than Air", "Mystery Conduit");
            Encounter e = Fight(hero, Foe(12, 5));
            Assert.False(HasKind(hero, "fly"));
            Use(e, "Mystery Conduit");
            Assert.True(HasKind(hero, "fly"));
        }

        [Fact]
        public void VoidAndVitalityCostsTwo()
        {
            PlayerCombatant hero = Hero("Oracle", 16, 5, 5, null, "Conduit of Void and Vitality");
            Spell heal = Known(hero, "Heal");
            Encounter e = Fight(hero, Foe(20, 5));
            hero.Health.TakeDamage(1000);
            Use(e, "Conduit of Void and Vitality");
            Assert.Equal(2, e.SpellCost(heal, 3));
            Cast(e, heal, hero, null, 3);
            Assert.Equal(1, hero.Actions.MainActions);
            Assert.True(Logged(e, "Conduit of Void and Vitality: Oracle +"));
        }

        [Fact]
        public void PortentousSpellFascinates()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Oracle", 16, 5, 5, null, "Portentous Spell");
                Spell fear = Known(hero, "Fear");
                MonsterCombatant foe = Foe(8, 5);
                Encounter e = Fight(hero, foe);
                Use(e, "Portentous Spell");
                Cast(e, fear, foe);
                return foe.Has(Condition.Fascinated);
            }, "zafascynowanie");
        }

        [Fact]
        public void BlazeLendsFocusThenBurns()
        {
            PlayerCombatant hero = Hero("Oracle", 20, 5, 5, null, "Blaze of Revelation");
            Encounter e = Fight(hero, Foe(20, 5));
            Refused(e, "Blaze of Revelation");
            hero.Core.Cursebound = 4;
            int points = Spellcasting.FocusPoints(hero.Core, hero.ClassStats);
            hero.Core.FocusSpent = points;
            Use(e, "Blaze of Revelation");
            Assert.Equal(1, hero.Core.FreeFocusPoints(hero.ClassStats));
            e.EndTurn();
            Assert.Equal(points, hero.Core.FocusSpent);
            ItemSetup.Return(e, hero);
            Assert.Equal(1, hero.Core.FreeFocusPoints(hero.ClassStats));
            for (int i = 0; i < 40 && hero.Memory.BlazeTurns > 0; i++)
                e.EndTurn();
            Assert.True(Logged(e, "Blaze of Revelation gaśnie"));
        }

        // ---------- zaklinacz ----------

        [Fact]
        public void BloodSovereigntyDoublesEffect()
        {
            PlayerCombatant hero = Hero("Sorcerer", 12, 5, 5, null, "Bloodline: Imperial", "Blood Sovereignty");
            Encounter e = Fight(hero, Foe(12, 5));
            Use(e, "Blood Sovereignty");
            Cast(e, SpellList.Named("Haste"), hero, 3);
            Assert.Equal(6, Lost(hero));
            Assert.Equal(2, hero.Effects.Count(x => x.Name.StartsWith("Blood Magic: Imperious")));
        }

        [Fact]
        public void BloodAscendancyAnswersTwice()
        {
            PlayerCombatant hero = Hero("Sorcerer", 14, 5, 5, null, "Bloodline: Imperial", "Blood Rising", "Blood Ascendancy");
            PlayerCombatant wizard = new Turncoat(Hero("Wizard", 10, 8, 5));
            Spell fear = Known(wizard, "Fear");
            Encounter e = Fight(wizard, hero);
            Cast(e, fear, hero);
            Assert.Equal(2, hero.Effects.Count(x => x.Name.StartsWith("Blood Magic: Imperious")));
        }

        [Fact]
        public void TerraformingRoughensGround()
        {
            PlayerCombatant hero = Hero("Sorcerer", 12, 5, 5, null, "Bloodline: Imperial", "Terraforming Trickery");
            Encounter e = Fight(hero, Foe(12, 5));
            Use(e, "Blood Magic: Terraforming Trickery");
            Cast(e, SpellList.Named("Haste"), hero);
            ActiveZone rough = e.Zones.Single(z => z.Name == "Terraforming Trickery");
            Assert.Equal((8, 1), (rough.Cells.Count, rough.Zone.Difficult));
        }

        [Fact]
        public void ReflectHarmWoundsCaster()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Sorcerer", 14, 5, 5, null, "Bloodline: Imperial", "Reflect Harm");
                PlayerCombatant wizard = new Turncoat(Hero("Wizard", 10, 8, 5));
                Spell barrage = Known(wizard, "Force Barrage");
                Encounter e = Fight(hero, wizard);
                Use(e, "Blood Magic: Reflect Harm");
                Cast(e, SpellList.Named("Haste"), hero);
                ItemSetup.Return(e, wizard);
                Cast(e, barrage, hero, 1, 1);
                Assert.False(HasKind(hero, "reflectharm"));
                e.EndTurn();
                return Lost(wizard) > 0 && (Lost(wizard) == Lost(hero) || Lost(wizard) == 2 * Lost(hero));
            }, "Reflect Harm");
        }

        [Fact]
        public void InterweaveDispelRemovesMagic()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Sorcerer", 14, 5, 5, null, "Interweave Dispel");
                Spell fear = Known(hero, "Fear");
                Known(hero, "Dispel Magic");
                MonsterCombatant foe = Foe(8, 5);
                Encounter e = Fight(hero, foe);
                foe.AddEffect(new ActiveEffect { Name = "Haste", Source = foe, Spell = SpellList.Named("Haste"), Rank = 3, Dc = 15, End = EffectEnd.Never });
                Use(e, "Interweave Dispel");
                Cast(e, fear, foe, 1);
                return !foe.Effects.Any(x => x.Name == "Haste") && hero.Core.SpellSlotsUsed.Values.Sum() == 2;
            }, "Interweave Dispel");
        }

        [Fact]
        public void ReflectSpellTurnsBack()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Wizard", 14, 5, 5, null, "Counterspell (Prepared)", "Reflect Spell");
                PlayerCombatant enemy = new Turncoat(Hero("Wizard", 10, 8, 5));
                Known(hero, "Fear");
                Spell fear = Known(enemy, "Fear");
                Encounter e = Fight(enemy, hero);
                hero.Actions.RestoreReaction();
                Cast(e, fear, hero, 1);
                return Logged(e, "Reflect Spell: Wizard") && enemy.Has(Condition.Frightened) && !hero.Has(Condition.Frightened);
            }, "Reflect Spell");
        }

        [Fact]
        public void SpellShroudHidesBothWays()
        {
            PlayerCombatant hero = Hero("Sorcerer", 14, 5, 5, null, "Bloodline: Imperial", "Spell Shroud");
            MonsterCombatant foe = Foe(12, 5);
            Encounter e = Fight(hero, foe);
            e.GmMove(foe, new GridPos(12, 5));
            Use(e, "Spell Shroud");
            Cast(e, SpellList.Named("Haste"), hero);
            Assert.True(hero.Has(Condition.Concealed));
            Assert.Equal((5, 5), (e.ConcealmentDc(foe, hero), e.ConcealmentDc(hero, foe)));
            ItemSetup.Return(e, hero);
            Assert.False(hero.Has(Condition.Concealed));
        }

        [Fact]
        public void ScintillatingAndForcibleAndDetonation()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Wizard", 16, 5, 5, null, "Scintillating Spell", "Forcible Energy", "Secondary Detonation Array");
                Spell fireball = Known(hero, "Fireball");
                MonsterCombatant foe = Foe(15, 5);
                Encounter e = Fight(hero, foe);
                Use(e, "Scintillating Spell");
                Cast(e, fireball, foe, 3);
                if (!foe.Has(Condition.Dazzled) && !foe.Has(Condition.Blinded))
                    return false;
                ItemSetup.Return(e, hero);
                e.GmMove(foe, new GridPos(15, 5));
                Use(e, "Forcible Energy");
                Cast(e, fireball, foe, 3);
                Assert.Equal(5, foe.Weakness("fire"));
                ItemSetup.Return(e, hero);
                Assert.Equal(5, foe.Weakness("fire"));
                e.GmMove(foe, new GridPos(15, 5));
                Use(e, "Secondary Detonation Array");
                Cast(e, fireball, foe, 3);
                Assert.Equal(9, e.Zones.Single(z => z.Name == "Secondary Detonation Array").Cells.Count);
                e.EndTurn();
                e.GmMove(foe, new GridPos(15, 5));
                foe.Actions.EndActions();
                ItemSetup.Return(e, hero);
                return Logged(e, "Secondary Detonation Array: Bandyta") && hero.Memory.Arrays.Count == 0;
            }, "zaklęcia ognia");
        }

        [Fact]
        public void EchoingSpellRepeatsWithoutSlot()
        {
            PlayerCombatant hero = Hero("Sorcerer", 18, 5, 5, null, "Echoing Spell");
            Spell barrage = Known(hero, "Force Barrage");
            MonsterCombatant foe = Foe(8, 5);
            Encounter e = Fight(hero, foe);
            Use(e, "Echoing Spell");
            Cast(e, barrage, foe, 4, 1);
            Assert.Equal(1, hero.Core.SpellSlotsUsed[4]);
            Spend(hero, 4);
            Assert.Contains(4, e.CastingRanks(hero, barrage));
            Cast(e, barrage, foe, 4, 1);
            Assert.Equal(10, hero.Core.SpellSlotsUsed[4]);
            Assert.False(e.CastSpell(barrage, foe, 4, 1).Success);
        }

        [Fact]
        public void EchoFadesAfterNextTurn()
        {
            PlayerCombatant hero = Hero("Sorcerer", 18, 5, 5, null, "Echoing Spell");
            Spell barrage = Known(hero, "Force Barrage");
            MonsterCombatant foe = Foe(8, 5);
            Encounter e = Fight(hero, foe);
            Use(e, "Echoing Spell");
            Cast(e, barrage, foe, 4, 1);
            ItemSetup.Return(e, hero);
            Assert.NotNull(hero.Memory.Echo);
            ItemSetup.Return(e, hero);
            Assert.Null(hero.Memory.Echo);
        }

        [Fact]
        public void SpellshapeMasteryIsFree()
        {
            PlayerCombatant hero = Hero("Wizard", 20, 5, 5, null, "Spellshape Mastery", "Forcible Energy", "Widen Spell");
            Encounter e = Fight(hero, Foe(8, 5));
            Use(e, "Forcible Energy");
            Use(e, "Widen Spell");
            Assert.Equal(3, hero.Actions.MainActions);
        }

        [Fact]
        public void SpiritualSpellsHurtGhosts()
        {
            int Barrage(params string[] feats)
            {
                PlayerCombatant hero = Hero("Sorcerer", 12, 5, 5, null, feats);
                Spell flame = Known(hero, "Fireball");
                MonsterCombatant ghost = Monster("Ghost Mage", 8, 5);
                Encounter e = Fight(hero, ghost);
                hero.Health.SetToMaxHp();
                Dice.SetSeed(3);
                Cast(e, flame, ghost, 3);
                return Lost(ghost);
            }
            Assert.True(Barrage("Greater Spiritual Evolution") > Barrage());
        }

        // ---------- wiedźma i mag ----------

        [Fact]
        public void CovenSpellAddsRank()
        {
            int Barrage(bool coven)
            {
                PlayerCombatant wizard = Hero("Wizard", 12, 5, 5);
                PlayerCombatant witch = Hero("Witch", 12, 6, 5, null, coven ? ["Coven Spell"] : []);
                Spell barrage = Known(wizard, "Force Barrage");
                MonsterCombatant foe = Foe(8, 5);
                Encounter e = Fight(wizard, witch, foe);
                witch.Actions.RestoreReaction();
                Dice.SetSeed(5);
                Cast(e, barrage, foe, 3, 1);
                Assert.Equal(coven ? 0 : 1, witch.Actions.Reaction);
                return Lost(foe);
            }
            Assert.Equal(3, Barrage(true) - Barrage(false));
        }

        [Fact]
        public void SplitHexTouchesTwo()
        {
            PlayerCombatant witch = Hero("Witch", 18, 5, 5, null, "Split Hex", "The Resentment");
            MonsterCombatant foe = Foe(8, 5), second = Foe(8, 6, "Drugi");
            Encounter e = Fight(witch, foe, second);
            Spell hex = Spellcasting.Castable(witch.Core, witch.ClassStats).First(s => s.IsHex && s.IsHostile && s.AreaAt(5, s.Actions) == null);
            Use(e, "Split Hex");
            string text = Cast(e, hex, foe).Message;
            Assert.Contains("Split Hex: Drugi", text);
            Assert.Equal(7, witch.Memory.LastSpell.Rank);
        }

        [Fact]
        public void HexMasterCastsManyAndCackleSustains()
        {
            foreach (bool master in new[] { false, true })
            {
                PlayerCombatant witch = Hero("Witch", 20, 5, 5, null, master ? ["The Resentment", "Cackle", "Hex Master"] : ["The Resentment", "Cackle"]);
                MonsterCombatant foe = Foe(8, 5);
                Encounter e = Fight(witch, foe);
                Spell hex = Spellcasting.Castable(witch.Core, witch.ClassStats).First(s => s.IsHex && s.IsSustained && s.IsHostile);
                Refused(e, "Cackle");
                Cast(e, hex, foe);
                Assert.Equal(master, e.CastSpell(hex, foe).Success);
                ItemSetup.Return(e, witch);
                Use(e, "Cackle");
                Assert.Equal((3, 1), (witch.Actions.MainActions, witch.Core.FocusSpent));
                Assert.Empty(e.SustainableSpells(witch));
            }
        }

        [Fact]
        public void SecondThoughtsPicksOther()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Wizard", 18, 5, 5, null, "Second Thoughts");
                Spell fear = Known(hero, "Fear");
                MonsterCombatant foe = Foe(8, 5, "Bandyta", 20), second = Foe(8, 6, "Drugi");
                Encounter e = Fight(hero, foe, second);
                hero.Actions.RestoreReaction();
                Cast(e, fear, foe, 1);
                if (hero.Memory.Echo == null)
                    return false;
                Spend(hero, 1);
                ItemSetup.Return(e, hero);
                Assert.False(e.CastSpell(fear, foe, 1).Success);
                Cast(e, fear, second, 1);
                Assert.Equal(10, hero.Core.SpellSlotsUsed[1]);
                return true;
            }, "Second Thoughts");
        }
    }
}
