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
    // Featy z EncounterCasterFeats: magia krwi, kompozycje i featy klas rzucających zaklęcia. Wartości z danych Foundry, packs/pf2e/feats.
    public class CasterFeatTests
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

        [Theory]
        [InlineData("Bloodline: Elemental", "Water", "Aqueous Orb")]
        [InlineData("Bloodline: Elemental", "Wood", "Wall of Thorns")]
        [InlineData("Bloodline: Draconic", "Occult Dragon", "Blood Vendetta")]
        [InlineData("Bloodline: Draconic", "Primal Dragon", "Shatter")]
        public void GiftsFollowBloodlineVariant(string bloodline, string variant, string gift)
        {
            PlayerCombatant hero = Hero("Sorcerer", 10, 5, 5, null, bloodline, variant);
            Assert.Contains(Spellcasting.Granted(hero.Core, hero.ClassStats), s => s.Name == gift);
        }

        // ---------- magia krwi ----------

        [Theory]
        [InlineData("Aberrant", "Phantom Pain", "Eerie Veil: wróg")]
        [InlineData("Demonic", "Fear", "Corruption of Sin: wróg")]
        [InlineData("Diabolic", "Floating Flame", "Tongue of Flame: wróg")]
        [InlineData("Undead", "Harm", "Stolen Life: wróg")]
        [InlineData("Elemental", "Fireball", "Elemental Fury: wróg")]
        public void BloodMagicTouchesFoe(string bloodline, string gift, string effect)
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Sorcerer", 10, 5, 5, null, "Bloodline: " + bloodline, "Fire");
                Spell spell = SpellList.Named(gift);
                MonsterCombatant foe = Foe(6, 5);
                Encounter e = Fight(hero, foe);
                Use(e, "Blood Magic: " + effect);
                string text = Cast(e, spell, foe).Message;
                return text.Contains("Blood Magic, " + effect.Split(':')[0]);
            }, bloodline);
        }

        [Theory]
        [InlineData("Angelic", "Heal", "Divine Aura")]
        [InlineData("Draconic", "Haste", "Scaly Hide")]
        [InlineData("Imperial", "Haste", "Imperious Defense: AC")]
        [InlineData("Imperial", "Haste", "Imperious Defense: rzuty")]
        [InlineData("Fey", "Laughing Fit", "Cloak of Ribbons: ukrycie")]
        [InlineData("Fey", "Laughing Fit", "Cloak of Ribbons: występ")]
        [InlineData("Undead", "Harm", "Stolen Life: ty")]
        [InlineData("Aberrant", "Stupefy", "Eerie Veil: ty")]
        [InlineData("Demonic", "Fear", "Corruption of Sin: ty")]
        [InlineData("Diabolic", "Floating Flame", "Tongue of Flame: ty")]
        [InlineData("Hag", "Blindness", "Retributive Spite")]
        public void BloodMagicHelpsSorcerer(string bloodline, string gift, string effect)
        {
            PlayerCombatant hero = Hero("Sorcerer", 10, 5, 5, null, "Bloodline: " + bloodline);
            Spell spell = SpellList.Named(gift);
            MonsterCombatant foe = Foe(8, 5);
            Encounter e = Fight(hero, foe);
            CombatAction choice = Encounter.ActionNamed("Blood Magic: " + effect);
            if (e.KnownActions(hero).Contains(choice))
                Use(e, choice.Name);
            hero.Health.TakeDamage(10);
            Cast(e, spell, spell.IsHostile && !spell.Heals || spell.Name == "Harm" ? foe : hero, null, spell.Heals ? 2 : null);
            Assert.Contains(hero.Effects, x => x.Name == "Blood Magic: " + effect);
        }

        [Fact]
        public void OnlyGiftsFromSlotsStirBlood()
        {
            PlayerCombatant hero = Hero("Sorcerer", 10, 5, 5, null, "Bloodline: Imperial");
            Encounter e = Fight(hero, Foe(8, 5));
            Cast(e, Known(hero, "Shield"), hero);
            Assert.DoesNotContain(hero.Effects, x => x.Name.StartsWith("Blood Magic"));
            Refused(e, "Bleed Out", new GridPos(8, 5));
        }

        [Fact]
        public void SorcerousPotencyAddsRankOnce()
        {
            PlayerCombatant hero = Hero("Sorcerer", 10, 5, 5, null, "Bloodline: Imperial");
            PlayerCombatant wizard = Hero("Wizard", 10, 5, 5);
            int Barrage(PlayerCombatant unit)
            {
                MonsterCombatant foe = Foe(8, 5);
                Encounter e = Fight(unit, foe);
                Known(unit, "Force Barrage");
                Dice.SetSeed(4);
                Cast(e, SpellList.Named("Force Barrage"), foe, 3, 1);
                return Lost(foe);
            }
            Assert.Equal(3, Barrage(hero) - Barrage(wizard));
        }

        [Fact]
        public void RetributiveSpitePunishesFirstWound()
        {
            PlayerCombatant hero = Hero("Sorcerer", 10, 5, 5, null, "Bloodline: Hag");
            MonsterCombatant foe = Foe(6, 5);
            Encounter e = Fight(hero, foe);
            Cast(e, SpellList.Named("Blindness"), foe);
            ItemSetup.Return(e, foe);
            for (int i = 0; i < 30 && Lost(hero) == 0; i++)
            {
                foe.Actions.ResetTurn();
                e.Strike(hero, foe.Strikes[0]);
            }
            Assert.True(Logged(e, "Retributive Spite:"));
            Assert.False(HasKind(hero, "spite"));

            PlayerCombatant calm = Hero("Sorcerer", 10, 5, 5, null, "Bloodline: Hag");
            MonsterCombatant far = Foe(15, 5);
            e = Fight(calm, far, Hero("Fighter", 10, 15, 6));
            Cast(e, SpellList.Named("Blindness"), SpellTarget(e, far));
            ItemSetup.Return(e, calm);
            Assert.True(calm.TemporaryHp > 0 || Lost(calm) > 0);
        }

        private static Combatant SpellTarget(Encounter e, Combatant far)
        {
            e.GmMove(far, new GridPos(9, 5));
            return far;
        }

        [Theory]
        [InlineData("Imperial", "wiedza", true)]
        [InlineData("Angelic", "krok", false)]
        [InlineData("Hag", "mgła", false)]
        [InlineData("Fey", "groźba", true)]
        public void TapIntoBloodDependsOnTradition(string bloodline, string kind, bool needsFoe)
        {
            PlayerCombatant hero = Hero("Sorcerer", 10, 5, 5, null, "Bloodline: " + bloodline, "Tap into Blood");
            MonsterCombatant foe = Foe(8, 5);
            Encounter e = Fight(hero, foe);
            CombatAction action = Encounter.ActionNamed("Tap into Blood: " + kind);
            Assert.Contains(action, e.KnownActions(hero));
            Assert.Single(e.KnownActions(hero), a => a.Name.StartsWith("Tap into Blood"));
            GridPos? at = needsFoe ? foe.Position : null;
            Refused(e, action.Name, at);
            hero.AddEffect(new ActiveEffect { Name = "Blood Magic: próba", Source = hero, Modifiers = { new EffectModifier("mod", ["ac"], 1, "status") } });
            Use(e, action.Name, at);
            Assert.Equal(kind == "krok" ? 1 : kind == "mgła" ? 2 : 0, hero.Actions.FreeSteps);
        }

        [Fact]
        public void AnointedAllyTakesBloodMagic()
        {
            PlayerCombatant hero = Hero("Sorcerer", 10, 5, 5, null, "Bloodline: Draconic", "Anoint Ally");
            PlayerCombatant ally = Hero("Fighter", 10, 5, 6);
            Encounter e = Fight(hero, ally, Foe(12, 5));
            Use(e, "Anoint Ally", ally.Position);
            int armor = ally.ArmorClass;
            Cast(e, SpellList.Named("Haste"), hero);
            Assert.Equal(armor + 1, ally.ArmorClass);
        }

        [Fact]
        public void BleedOutFollowsBloodMagic()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Sorcerer", 10, 5, 5, null, "Bloodline: Draconic", "Bleed Out");
                MonsterCombatant foe = Foe(9, 5);
                Encounter e = Fight(hero, foe);
                Refused(e, "Bleed Out", foe.Position);
                Cast(e, SpellList.Named("Haste"), hero, 3);
                Use(e, "Bleed Out", foe.Position);
                Assert.Equal(1, hero.Actions.AttacksThisTurn);
                return foe.Persistent.TryGetValue("bleed", out PersistentDamage bleed) && bleed.Formula == "3";
            }, "krwawienie");
        }

        [Fact]
        public void NewBloodMagicMovesAndExplodes()
        {
            PlayerCombatant hero = Hero("Sorcerer", 10, 5, 5, null, "Bloodline: Draconic", "Propelling Sorcery", "Explosion of Power");
            MonsterCombatant near = Foe(6, 5), far = Foe(9, 5, "Daleki");
            Encounter e = Fight(hero, near, far);
            Use(e, "Blood Magic: Explosion of Power");
            string text = Cast(e, SpellList.Named("Haste"), hero).Message;
            Assert.Contains("Bandyta", text);
            Assert.DoesNotContain("Daleki", text);
            ItemSetup.Return(e, hero);
            Use(e, "Blood Magic: Propelling Sorcery: krok");
            Cast(e, SpellList.Named("Haste"), hero);
            Assert.Equal(1, hero.Actions.FreeSteps);
            ItemSetup.Eventually(() =>
            {
                ItemSetup.Return(e, hero);
                hero.Core.SpellSlotsUsed.Clear();
                e.GmMove(far, new GridPos(8, 5));
                if (hero.Memory.BloodChoice != "Propelling Sorcery: wróg")
                    Use(e, "Blood Magic: Propelling Sorcery: wróg");
                return Cast(e, SpellList.Named("Fear"), far, 1).Message.Contains("przesunięty o 5 stóp");
            }, "przesunięcie");
        }

        [Fact]
        public void CrossbloodedLearnsOnlyBloodMagic()
        {
            PlayerCombatant hero = Hero("Sorcerer", 10, 5, 5, null, "Bloodline: Draconic", "Crossblooded Evolution");
            Pick(hero, "Crossblooded Evolution", "feature:bloodline-aberrant");
            Encounter e = Fight(hero, Foe(8, 5));
            Assert.True(hero.Knows("Bloodline: Draconic") && hero.Knows("Bloodline: Aberrant"));
            Assert.Contains(e.KnownActions(hero), a => a.Name == "Blood Magic: Eerie Veil: ty");
            Assert.DoesNotContain(Spellcasting.Granted(hero.Core, hero.ClassStats), s => s.Name == "Confusion");
            Assert.Contains(Spellcasting.Granted(hero.Core, hero.ClassStats), s => s.Name == "Haste");
        }

        [Fact]
        public void ChangingChoiceRebuildsCharacter()
        {
            PlayerCombatant hero = Hero("Sorcerer", 10, 5, 5, null, "Bloodline: Draconic");
            Pick(hero, "Bloodline", "feature:bloodline-hag");
            Assert.True(hero.Knows("Bloodline: Hag"));
            Assert.False(hero.Knows("Bloodline: Draconic"));
        }

        [Fact]
        public void BloodRisingAnswersSpell()
        {
            PlayerCombatant hero = Hero("Sorcerer", 10, 5, 5, null, "Bloodline: Draconic", "Blood Rising", "Arcane Dragon");
            PlayerCombatant wizard = new Turncoat(Hero("Wizard", 10, 8, 5));
            Spell fear = Known(wizard, "Fear");
            Encounter e = Fight(wizard, hero);
            Cast(e, fear, hero);
            Assert.True(Logged(e, "Blood Rising!"));
            Assert.Equal(0, hero.Actions.Reaction);
        }

        // ---------- zmiany zaklęć ----------

        [Fact]
        public void SplitShotHitsSecondFoe()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Sorcerer", 10, 5, 5, null, "Split Shot");
                Spell ray = Known(hero, "Ignition");
                MonsterCombatant foe = Foe(8, 5), second = Foe(8, 7, "Drugi");
                Encounter e = Fight(hero, foe, second);
                Use(e, "Split Shot");
                Cast(e, ray, foe);
                Assert.Equal(1, hero.Actions.AttacksThisTurn);
                Assert.DoesNotContain("fire", second.Persistent.Keys);
                return Lost(foe) > Lost(second) && Lost(second) > 0;
            }, "Split Shot");
        }

        [Fact]
        public void SafeguardSpellSparesCaster()
        {
            foreach (bool safe in new[] { false, true })
            {
                PlayerCombatant hero = Hero("Sorcerer", 10, 5, 5, null, "Safeguard Spell");
                Spell ball = Known(hero, "Fireball");
                Encounter e = Fight(hero, Foe(8, 5));
                if (safe)
                    Use(e, "Safeguard Spell");
                ActionResult cast = e.CastSpellAt(ball, new GridPos(6, 5));
                Assert.True(cast.Success, cast.Message);
                Assert.Equal(!safe, cast.Message.Contains("Sorcerer") && cast.Message.Split("Sorcerer").Length > 2);
            }
        }

        [Fact]
        public void EnergyFusionSpendsSecondSlot()
        {
            PlayerCombatant hero = Hero("Sorcerer", 10, 5, 5, null, "Energy Fusion");
            Spell ball = Known(hero, "Fireball");
            hero.Core.KnownSpells[2].Add(SpellList.Named("Acid Grip").Id);
            MonsterCombatant foe = Foe(9, 5);
            Encounter e = Fight(hero, foe);
            Use(e, "Energy Fusion");
            int before = hero.Core.SpellSlotsUsed.Values.Sum();
            Cast(e, ball, foe, 3);
            Assert.True(Logged(e, "Energy Fusion: slot"));
            Assert.Equal(before + 2, hero.Core.SpellSlotsUsed.Values.Sum());
        }

        [Theory]
        [InlineData("Sorcerer", "Divine Evolution", "Bloodline: Undead", "Heal")]
        [InlineData("Sorcerer", "Primal Evolution", "Bloodline: Fey", "Summon Animal")]
        public void EvolutionGivesOwnSlot(string cls, string feat, string bloodline, string name)
        {
            PlayerCombatant hero = Hero(cls, 10, 5, 5, null, bloodline, feat);
            Spell spell = SpellList.Named(name);
            hero.Core.SpellSlotsUsed[5] = 10;
            Assert.Equal(5, hero.Core.CastingRanks(spell, hero.ClassStats)[0]);
            hero.Core.ConsumeSlot(spell, 5, hero.ClassStats);
            Assert.DoesNotContain(5, hero.Core.CastingRanks(spell, hero.ClassStats));
            Assert.Equal(10, hero.Core.SpellSlotsUsed[5]);
            hero.Core.Rest();
            Assert.Contains(5, hero.Core.CastingRanks(spell, hero.ClassStats));
        }

        [Fact]
        public void ExtraDailyCastsHaveLimits()
        {
            PlayerCombatant oracle = Hero("Oracle", 10, 5, 5, null, "Flames", "Gifted Power");
            oracle.Core.SpellSlotsUsed[5] = 10;
            Assert.Contains(5, oracle.Core.CastingRanks(SpellList.Named("Fireball"), oracle.ClassStats));
            Assert.DoesNotContain(5, oracle.Core.CastingRanks(SpellList.Named("Harm"), oracle.ClassStats));

            PlayerCombatant witch = Hero("Witch", 10, 5, 5, "Dagger", "Ceremonial Knife");
            Spell fear = Known(witch, "Fear");
            for (int rank = 1; rank <= 5; rank++)
                witch.Core.SpellSlotsUsed[rank] = 10;
            Assert.Equal([3, 2, 1], witch.Core.CastingRanks(fear, witch.ClassStats));
            witch.Core.ConsumeSlot(fear, 3, witch.ClassStats);
            Assert.Empty(witch.Core.CastingRanks(fear, witch.ClassStats));

            PlayerCombatant wizard = Hero("Wizard", 10, 5, 5, null, "Scroll Adept");
            for (int rank = 1; rank <= 5; rank++)
                (wizard.Core.SpellSlotsUsed[rank], wizard.Core.CurriculumSlotsUsed[rank]) = (10, 10);
            Assert.Equal([3, 2], wizard.Core.CastingRanks(Known(wizard, "Fear"), wizard.ClassStats));
        }

        [Fact]
        public void SummonFeatsTeachSummons()
        {
            PlayerCombatant druid = Hero("Druid", 10, 5, 5, null, "Call of the Wild", "Elemental Summons");
            List<string> known = Spellcasting.Known(druid.Core, druid.ClassStats).Select(s => s.Name).ToList();
            Assert.Contains("Summon Animal", known);
            Assert.Contains("Summon Plant or Fungus", known);
            Assert.Contains("Summon Elemental", known);
            PlayerCombatant witch = Hero("Witch", 10, 5, 5, null, "Rites of Convocation");
            string tradition = Spellcasting.Tradition(witch.Core, witch.ClassStats);
            Assert.Contains(Spellcasting.Granted(witch.Core, witch.ClassStats), s => s.Summons != null && s.Traditions.Contains(tradition));
        }

        [Theory]
        [InlineData("Sorcerer", "Advanced Bloodline")]
        [InlineData("Oracle", "Advanced Revelation")]
        [InlineData("Wizard", "Advanced School Spell")]
        public void AdvancedFocusSpellsAreLearned(string cls, string feat)
        {
            PlayerCombatant plain = Hero(cls, 10, 5, 5), hero = Hero(cls, 10, 5, 5, null, feat);
            Assert.Equal(Spellcasting.FocusSpells(plain.Core, plain.ClassStats).Count + 1, Spellcasting.FocusSpells(hero.Core, hero.ClassStats).Count);
        }

        [Fact]
        public void OrderMagicOpensOrderSpell()
        {
            PlayerCombatant explorer = Hero("Druid", 10, 5, 5, null, "Leaf Order", "Order Explorer", "Storm Order");
            PlayerCombatant mage = Hero("Druid", 10, 5, 5, null, "Leaf Order", "Order Explorer", "Storm Order", "Order Magic");
            Pick(explorer, "Order Explorer", "feature:storm-order");
            Pick(mage, "Order Explorer", "feature:storm-order");
            Assert.DoesNotContain(Spellcasting.FocusSpells(explorer.Core, explorer.ClassStats), s => s.Name == "Tempest Surge");
            Assert.Contains(Spellcasting.FocusSpells(mage.Core, mage.ClassStats), s => s.Name == "Tempest Surge");
        }

        // ---------- wyrocznia ----------

        [Fact]
        public void DivineAegisHelpsAgainstArcane()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Oracle", 10, 5, 5, null, "Divine Aegis");
                PlayerCombatant wizard = new Turncoat(Hero("Wizard", 10, 8, 5));
                Spell fear = Known(wizard, "Fear");
                Encounter e = Fight(wizard, hero);
                Cast(e, fear, hero);
                return Logged(e, "Divine Aegis poprawia") && HasKind(hero, "aegis") && hero.Actions.Reaction == 0;
            }, "Divine Aegis");
        }

        [Fact]
        public void MeddlingFuturesLastsOneAction()
        {
            HashSet<string> seen = new();
            for (int seed = 0; seed < 40; seed++)
            {
                Dice.SetSeed(seed);
                PlayerCombatant hero = Hero("Oracle", 10, 5, 5, null, "Meddling Futures");
                Encounter e = Fight(hero, Foe(6, 5));
                Use(e, "Meddling Futures");
                Assert.Equal(1, hero.Core.Cursebound);
                ActiveEffect fate = hero.Effects.First(x => x.Name == "Meddling Futures");
                seen.Add(fate.Modifiers[0].Kind + string.Concat(fate.Modifiers[0].Stats));
                Assert.True(e.Strike(e.Combatants.First(c => c != hero), hero.Strikes[0]).Success);
                Assert.DoesNotContain(hero.Effects, x => x.Name == "Meddling Futures");
            }
            Assert.Equal(4, seen.Count);
        }

        [Fact]
        public void KnowledgeOfShapesIsFree()
        {
            PlayerCombatant hero = Hero("Oracle", 10, 2, 5, null, "Reach Spell", "Widen Spell", "Knowledge of Shapes");
            Spell fear = Known(hero, "Fear"), ball = Known(hero, "Fireball");
            MonsterCombatant foe = Foe(13, 5);
            Encounter e = Fight(hero, foe);
            Use(e, "Knowledge of Shapes: zasięg");
            Cast(e, fear, foe);
            Assert.Equal(1, hero.Actions.MainActions);
            ItemSetup.Return(e, hero);
            int cells = e.SpellCells(ball, foe.Position, 3, 2).Count;
            hero.Core.Cursebound = 0;
            Use(e, "Knowledge of Shapes: obszar");
            Assert.True(e.SpellCells(ball, foe.Position, 3, 2).Count > cells);
            Assert.Equal(3, hero.Actions.MainActions);
        }

        [Fact]
        public void ThousandVisionsSeeNearbyOnly()
        {
            PlayerCombatant hero = Hero("Oracle", 10, 2, 5, null, "Thousand Visions");
            MonsterCombatant near = Foe(5, 5), far = Foe(15, 5, "Daleki");
            Encounter e = Fight(hero, near, far);
            ActiveEffect veil = new() { Name = "Mgła", Source = near, End = EffectEnd.Never };
            veil.Conditions[Condition.Concealed] = 1;
            near.AddEffect(veil);
            Assert.Equal(5, e.ConcealmentDc(hero, near));
            Use(e, "Thousand Visions");
            Assert.Equal(0, e.ConcealmentDc(hero, near));
            Assert.Equal(11, e.ConcealmentDc(hero, far));
        }

        [Fact]
        public void SurgingMightPiercesResistance()
        {
            foreach (bool surging in new[] { false, true })
            {
                PlayerCombatant hero = Hero("Oracle", 10, 5, 5, null, "Surging Might");
                Spell harm = Known(hero, "Harm");
                MonsterCombatant foe = Foe(6, 5);
                foe.AddEffect(new ActiveEffect { Name = "Osłona", Source = foe, End = EffectEnd.Never, Modifiers = { new EffectModifier("res", ["void"], 1000) } });
                Encounter e = Fight(hero, foe);
                if (surging)
                    Use(e, "Surging Might");
                foe.Effects.First(x => x.Name == "Osłona").Modifiers[0] = new EffectModifier("res", ["void"], 10);
                Dice.SetSeed(2);
                Cast(e, harm, foe, 5, 1);
                _surged[surging] = Lost(foe);
            }
            Assert.True(_surged[true] > _surged[false]);
        }

        private readonly Dictionary<bool, int> _surged = new();

        [Fact]
        public void WaterWalkerNeedsCurse()
        {
            PlayerCombatant hero = Hero("Oracle", 10, 5, 5, null, "Water Walker", "Thousand Visions");
            Encounter e = Fight(hero, Foe(9, 5));
            Assert.False(HasKind(hero, "waterwalk"));
            Use(e, "Thousand Visions");
            Assert.True(HasKind(hero, "waterwalk"));
        }

        [Fact]
        public void BonesOfFateChangeNextAttack()
        {
            HashSet<string> seen = new();
            for (int seed = 0; seed < 60; seed++)
            {
                Dice.SetSeed(seed);
                PlayerCombatant hero = Hero("Oracle", 10, 5, 5, null, "Bones", "Roll the Bones of Fate");
                MonsterCombatant foe = Foe(6, 5);
                Encounter e = Fight(hero, foe);
                Use(e, "Roll the Bones of Fate");
                Refused(e, "Roll the Bones of Fate");
                seen.UnionWith(hero.Effects.Concat(foe.Effects).SelectMany(x => x.Modifiers).Select(m => m.Kind).Where(k => k is "fortune" or "misfortune" or "omen"));
                e.Strike(foe, hero.Strikes[0]);
                Assert.False(HasKind(hero, "fortune") || HasKind(hero, "omen"));
                ItemSetup.Return(e, foe);
                e.Strike(hero, foe.Strikes[0]);
                Assert.False(HasKind(foe, "misfortune") || HasKind(foe, "omen"));
            }
            Assert.Equal(3, seen.Count);
        }

        [Fact]
        public void SkyfireBurnsEveryoneNearby()
        {
            PlayerCombatant hero = Hero("Oracle", 10, 5, 5, null, "Cosmos", "Trial by Skyfire");
            MonsterCombatant near = Foe(7, 5), far = Foe(12, 5, "Daleki");
            Encounter e = Fight(hero, near, far);
            Use(e, "Trial by Skyfire");
            e.EndTurn();
            string rain = e.Log.First(l => l.StartsWith("Trial by Skyfire:"));
            Assert.Contains("Bandyta", rain);
            Assert.Contains("Oracle", rain);
            Assert.DoesNotContain("Daleki", rain);
        }

        // ---------- bard ----------

        private static readonly Spell Anthem = SpellList.Named("Courageous Anthem"), Rally = SpellList.Named("Rallying Anthem");

        [Fact]
        public void OneCompositionAtATime()
        {
            PlayerCombatant hero = Hero("Bard", 10, 5, 5, null, "Rallying Anthem", "Harmonize");
            Encounter e = Fight(hero, Foe(15, 5));
            Cast(e, Anthem, hero);
            Assert.False(e.CastSpell(Rally, hero).Success);
            ItemSetup.Return(e, hero);
            Cast(e, Rally, hero);
            Assert.DoesNotContain(hero.Effects, x => x.Spell == Anthem);
            ItemSetup.Return(e, hero);
            Use(e, "Harmonize");
            Cast(e, Anthem, hero);
            Cast(e, Rally, hero);
            Assert.Contains(hero.Effects, x => x.Spell == Anthem);
            Assert.Contains(hero.Effects, x => x.Spell == Rally);
        }

        [Fact]
        public void AllyAnswersCall()
        {
            PlayerCombatant hero = Hero("Bard", 10, 5, 5, null, "Call and Response");
            PlayerCombatant ally = Hero("Fighter", 10, 5, 6);
            Encounter e = Fight(hero, ally, Foe(15, 5));
            Use(e, "Call and Response");
            Cast(e, Anthem, hero);
            ItemSetup.Return(e, ally);
            Use(e, "Respond to the Call");
            Assert.DoesNotContain(e.KnownActions(ally), a => a.Name == "Respond to the Call");
            ItemSetup.Return(e, hero);
            Assert.Contains(ally.Effects, x => x.Spell == Anthem);
            ItemSetup.Return(e, hero);
            Assert.DoesNotContain(ally.Effects, x => x.Spell == Anthem);
        }

        [Fact]
        public void CombatReadingAndAssuredKnowledge()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Bard", 10, 5, 5, null, "Combat Reading");
                MonsterCombatant foe = Monster("Imp", 8, 5);
                Encounter e = Fight(hero, foe);
                string text = Use(e, "Combat Reading", foe.Position).Message;
                Refused(e, "Combat Reading", foe.Position);
                return text.Contains("największa");
            }, "Combat Reading");
            for (int seed = 0; seed < 30; seed++)
            {
                Dice.SetSeed(seed);
                PlayerCombatant hero = Hero("Bard", 10, 5, 5, null, "Assured Knowledge");
                hero.Core.SkillIncreases[SkillName.Society] = ProficiencyRank.Expert;
                hero.Core.SkillIncreases[SkillName.Nature] = ProficiencyRank.Expert;
                MonsterCombatant foe = Foe(8, 5, level: 5);
                Encounter e = Fight(hero, foe);
                Assert.Contains("najsłabszy rzut", Use(e, "Recall Knowledge", foe.Position).Message);
            }
        }

        [Fact]
        public void BardEducatesAllies()
        {
            PlayerCombatant bard = Hero("Bard", 10, 5, 5, null, "Well-Versed", "Educate Allies");
            PlayerCombatant ally = Hero("Fighter", 10, 5, 6);
            PlayerCombatant wizard = new Turncoat(Hero("Wizard", 10, 9, 5));
            Spell blast = Known(wizard, "Noise Blast");
            Encounter e = Fight(bard, ally, wizard);
            Cast(e, Anthem, bard);
            for (int i = 0; i < 6 && e.Current != wizard; i++)
                e.EndTurn();
            Cast(e, blast, ally);
            Assert.True(Logged(e, "Educate Allies"));
            Assert.Equal(1, ally.ModifierValue("educated"));
            Assert.Equal(2, bard.ModifierValue("educated"));
        }

        // ---------- druid ----------

        [Fact]
        public void SnowdriftSlowsGround()
        {
            PlayerCombatant hero = Hero("Druid", 10, 5, 5, null, "Storm Order", "Snowdrift Spell");
            Spell frost = Known(hero, "Frostbite");
            MonsterCombatant foe = Foe(9, 5);
            Encounter e = Fight(hero, foe);
            Use(e, "Snowdrift Spell");
            Cast(e, frost, foe);
            Assert.True(e.IsDifficult(new GridPos(10, 5)));
            ItemSetup.Return(e, hero);
            Assert.False(e.IsDifficult(new GridPos(10, 5)));
        }

        [Fact]
        public void DruidRestoresAndHardens()
        {
            PlayerCombatant hero = Hero("Druid", 10, 5, 5, null, "Leaf Order", "Floral Restoration", "Grown of Oak");
            Encounter e = Fight(hero, Foe(12, 5));
            Refused(e, "Floral Restoration");
            hero.Core.FocusSpent = 1;
            hero.Health.TakeDamage(100);
            Use(e, "Floral Restoration");
            Assert.Equal(0, hero.Core.FocusSpent);
            Assert.InRange(Lost(hero), 60, 95);
            Refused(e, "Floral Restoration");
            Use(e, "Grown of Oak");
            Assert.Equal(4, hero.Resistance("piercing"));
            Refused(e, "Grown of Oak");
        }

        [Fact]
        public void WardsHelpAgainstMagic()
        {
            int Resisted(string cls, string action, string feat)
            {
                int total = 0;
                for (int seed = 0; seed < 150; seed++)
                {
                    PlayerCombatant hero = Hero(cls, 10, 5, 5, null, feat);
                    PlayerCombatant wizard = new Turncoat(Hero("Wizard", 10, 9, 5));
                    Spell fear = Known(wizard, "Fear");
                    Encounter e = Fight(hero, wizard);
                    if (action != null)
                        Use(e, action, action.StartsWith("Raise") ? new GridPos(6, 6) : hero.Position);
                    ItemSetup.Return(e, wizard);
                    Dice.SetSeed(seed);
                    Cast(e, fear, hero);
                    total += hero.ConditionValue(Condition.Frightened);
                }
                return total;
            }
            Assert.True(Resisted("Druid", "Raise Menhir: arcane", "Raise Menhir") < Resisted("Druid", null, "Raise Menhir"));
            Assert.True(Resisted("Wizard", "Spell Protection Array", "Spell Protection Array") < Resisted("Wizard", null, "Spell Protection Array"));
        }

        [Fact]
        public void WardLastsWhileSustained()
        {
            PlayerCombatant hero = Hero("Druid", 10, 5, 5, null, "Raise Menhir");
            Encounter e = Fight(hero, Foe(15, 5));
            Refused(e, "Sustain Ward");
            Use(e, "Raise Menhir: occult", new GridPos(6, 6));
            Refused(e, "Sustain Ward");
            for (int i = 0; i < 3; i++)
            {
                ItemSetup.Return(e, hero);
                Use(e, "Sustain Ward");
            }
            ItemSetup.Return(e, hero);
            ItemSetup.Return(e, hero);
            Assert.False(HasKind(hero, "ward"));
        }

        // ---------- wiedźma ----------

        [Fact]
        public void SympatheticStrikeWeakensAgainstHexes()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Witch", 10, 5, 5, null, "Witch's Armaments", "Iron Teeth", "Sympathetic Strike");
                Assert.Contains(hero.Strikes, s => s.Name == "Iron Teeth");
                MonsterCombatant foe = Foe(6, 5);
                Encounter e = Fight(hero, foe);
                Use(e, "Sympathetic Strike", foe.Position);
                Refused(e, "Sympathetic Strike", foe.Position);
                return foe.ModifierValue("sympathy") == 1 && Lost(foe) > 0;
            }, "Sympathetic Strike");
        }

        [Fact]
        public void ChargeIsReachedFromAfar()
        {
            Spell guidance = SpellList.All.First(s => s.WorksInCombat && !s.IsHostile && !s.IsFocus && s.RangeAt(3, s.Actions) == 5 && s.Who == "ally" && s.BaseRank <= 3 && s.AreaAt(3, s.Actions) == null && !s.IsCantrip);
            foreach (bool knows in new[] { false, true })
            {
                PlayerCombatant hero = Hero("Witch", 10, 5, 5, null, knows ? ["Witch's Charge"] : []);
                hero.Core.KnownSpells[3] = [guidance.Id];
                PlayerCombatant ally = Hero("Fighter", 10, 10, 5), other = Hero("Rogue", 10, 10, 7);
                Encounter e = Fight(hero, ally, other, Foe(20, 5));
                Assert.Equal(knows, e.SpellTargetRefusal(guidance, ally) == null);
                Assert.NotNull(e.SpellTargetRefusal(guidance, other));
            }
        }

        // ---------- mag ----------

        [Fact]
        public void ExplosiveArrivalBurnsNeighbours()
        {
            PlayerCombatant hero = Hero("Wizard", 10, 5, 5, null, "Explosive Arrival");
            Spell summon = Known(hero, "Summon Animal");
            MonsterCombatant foe = Foe(10, 5);
            Encounter e = Fight(hero, foe);
            Use(e, "Explosive Arrival");
            Assert.Equal(3, hero.Actions.MainActions);
            ActionResult cast = e.CastSpellAt(summon, new GridPos(8, 5));
            Assert.True(cast.Success, cast.Message);
            Assert.True(Lost(foe) > 0);
        }

        [Fact]
        public void BondReturnsMore()
        {
            PlayerCombatant hero = Hero("Wizard", 10, 5, 5, null, "Linked Focus", "Bond Conservation");
            Spell fear = Known(hero, "Fear");
            Encounter e = Fight(hero, Foe(8, 5));
            (hero.Core.SpellSlotsUsed[5], hero.Core.SpellSlotsUsed[2], hero.Core.FocusSpent) = (1, 1, 1);
            Refused(e, "Bond Conservation");
            Use(e, "Drain Bonded Item");
            Assert.Equal(0, hero.Core.FocusSpent);
            Cast(e, fear, e.Combatants.First(c => c != hero), 5);
            Use(e, "Bond Conservation");
            Assert.Equal(0, hero.Core.SpellSlotsUsed[2]);
        }

        [Fact]
        public void KnowledgeIsPowerExposesFoe()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Wizard", 10, 5, 5, null, "Knowledge is Power (Wizard)");
                MonsterCombatant foe = Foe(6, 5);
                int armor = foe.ArmorClass;
                Encounter e = Fight(hero, foe);
                Use(e, "Recall Knowledge", foe.Position);
                if (!foe.Effects.Any(x => x.Name == "Knowledge is Power"))
                    return false;
                Assert.Equal(armor - 1, foe.ArmorClass);
                e.Strike(foe, hero.Strikes[0]);
                return foe.ArmorClass == armor;
            }, "Knowledge is Power");
        }

        [Fact]
        public void IrresistibleMagicCutsWard()
        {
            int Failures(params string[] feats)
            {
                int count = 0;
                for (int seed = 0; seed < 300; seed++)
                {
                    PlayerCombatant hero = Hero("Wizard", 10, 5, 5, null, feats);
                    Spell fear = Known(hero, "Fear");
                    MonsterCombatant foe = new(MonsterList.StatblockOf(MonsterList.All.First(m => m.MagicSaveBonus > 0 && m.Level is > 4 and < 10 && m.Immunities.Count == 0)), new GridPos(8, 5));
                    Encounter e = Fight(hero, foe);
                    Dice.SetSeed(seed);
                    Cast(e, fear, foe, 1);
                    count += foe.ConditionValue(Condition.Frightened);
                }
                return count;
            }
            Assert.True(Failures("Irresistible Magic") > Failures());
        }

        [Fact]
        public void CounterspellStopsKnownSpell()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Wizard", 10, 5, 5, null, "Counterspell (Prepared)");
                Known(hero, "Fear");
                PlayerCombatant enemy = new Turncoat(Hero("Wizard", 10, 8, 5));
                Spell fear = Known(enemy, "Fear");
                Encounter e = Fight(enemy, hero);
                Cast(e, fear, hero, 1);
                Assert.Equal(1, hero.Core.SpellSlotsUsed.Values.Sum() + hero.Core.CurriculumSlotsUsed.Values.Sum());
                return Logged(e, "przerywa Fear") && !hero.Has(Condition.Frightened);
            }, "Counterspell");
        }
    }
}
