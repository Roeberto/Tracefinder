using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Tracefinder.Character;
using Tracefinder.Items;
using Xunit;

namespace Tracefinder.Tests
{
    // Tworzenie i rozwój postaci na danych z Player Core i Player Core 2
    public class BuildTests
    {
        public static IEnumerable<object[]> ClassNames => ClassList.All.Select(c => new object[] { c.Name });

        private static CharacterCore New(string className, string ancestry = "Human", int level = 1)
        {
            ClassStats cls = ClassList.ByName(className);
            return new CharacterCore
            {
                Name = "Test",
                ClassID = className,
                Level = level,
                Ancestry = AncestryList.ByName(ancestry),
                SelectedKeyAbility = cls.KeyAbilityOptions[0],
                Strength = 16, Dexterity = 16, Constitution = 16, Intelligence = 16, Wisdom = 16, Charisma = 16
            };
        }

        private static Heritage HeritageOf(string name) => OptionData.Heritages.Single(h => h.Name == name);

        private static void Pick(CharacterCore c, string owner, string value)
        {
            ClassStats cls = ClassList.ByName(c.ClassID);
            BuildChoice choice = c.Build(cls).Choices.First(o => o.Owner.Name == owner && c.Build(cls).OptionsFor(o).Any(v => v.Value == value));
            Assert.True(LevelUp.Choose(c, cls, choice, value), $"{owner}: {value}");
        }

        private static Feat FeatNamed(string name) => FeatList.ByName(name) ?? throw new ArgumentException(name);

        private static string Pending(CharacterCore c, ClassStats cls)
        {
            string open = string.Join(", ", LevelUp.OpenChoices(c, cls).Select(o => $"{o.Key} ({string.Join("/", c.Build(cls).OptionsFor(o).Select(v => v.Value).Take(3))})"));
            return $"umiejętności {LevelUp.AvailableTrainings(c, cls)}, zwiększenia {LevelUp.AvailableSkillIncreases(c, cls)}, cechy {LevelUp.AvailableAttributeBoosts(c)}, wybory {open}";
        }

        [Fact]
        public void DataIsComplete()
        {
            Assert.Equal(16, ClassList.All.Count);
            Assert.Equal(16, AncestryList.All.Count);
            Assert.Equal(63, BackgroundList.All.Count);
            Assert.Equal(106, OptionData.Heritages.Count);
            Assert.True(FeatList.All.Count > 1800);
            Assert.Equal(FeatList.Summaries.Count, FeatList.All.Count(f => FeatList.Summaries.ContainsKey(f.Name)));
            Assert.All(FeatList.All.Where(f => FeatList.Summaries.ContainsKey(f.Name)), f => Assert.Equal(FeatStatus.Works, f.Status));
            // Feat, który tylko daje zaklęcie, też działa i sam się opisuje
            Assert.StartsWith("Daje zaklęcie", FeatList.ByName("Dirge of Doom").Summary);
            Assert.All(ClassList.All, c => Assert.All(c.Features, f => Assert.NotNull(f.Feature)));
        }

        // Rozwija postać każdej klasy do poziomu 20 i wydaje wszystko, co się należy
        [Theory]
        [MemberData(nameof(ClassNames))]
        public void EveryClassReachesLevelTwentyWithAllChoices(string className)
        {
            ClassStats cls = ClassList.ByName(className);
            CharacterCore c = New(className);
            c.Heritage = HeritageOf("Versatile Human");
            c.Background = BackgroundList.All.First();
            c.InitializeHealth(cls);
            for (int level = 1; level <= Progression.MaxLevel; level++)
            {
                c.Level = level;
                foreach (FeatCategory category in Enum.GetValues<FeatCategory>())
                {
                    while (LevelUp.AvailableFeatSlots(c, cls, category) > 0)
                    {
                        List<Feat> feats = LevelUp.AvailableFeats(c, cls, category);
                        Assert.NotEmpty(feats);
                        Assert.True(LevelUp.TakeFeat(c, cls, feats.OrderByDescending(f => f.Level).First(), category));
                        LevelUp.ChooseDefaults(c, cls);
                    }
                }
                foreach (AbilityScore ability in Enum.GetValues<AbilityScore>())
                    LevelUp.Boost(c, cls, ability);
                LevelUp.ChooseDefaults(c, cls);
                foreach (SkillName skill in SkillCatalog.All)
                    LevelUp.TrainSkill(c, cls, skill);
                foreach (SkillName skill in SkillCatalog.All)
                    while (LevelUp.IncreaseSkill(c, cls, skill)) { }
                Assert.True(LevelUp.PendingChoices(c, cls) == 0, $"poziom {level}: {Pending(c, cls)}");
            }
            Assert.True(c.Feats.Count >= 30);
            Assert.True(c.Health.MaxHp > 150);

            CharacterCore loaded = CharacterRepository.FromSave(CharacterRepository.ToSave(c));
            Assert.Equal(c.Feats, loaded.Feats);
            Assert.Equal(c.Choices, loaded.Choices);
            Assert.Equal(c.ComputeMaxHp(cls), loaded.ComputeMaxHp(cls));
            Assert.Equal(0, LevelUp.PendingChoices(loaded, cls));
            LevelUp.DropInvalidFeats(loaded, cls);
            Assert.Equal(c.Feats.Count, loaded.Feats.Count);
        }

        // Każdy feat i każda wartość wyboru muszą się dać policzyć bez błędu
        [Fact]
        public void EveryFeatAndHeritageCanBeEvaluated()
        {
            foreach (ClassStats cls in ClassList.All.Where(c => c.Name is "Fighter" or "Cleric"))
            {
                foreach (Feat feat in FeatList.All)
                {
                    CharacterCore c = New(cls.Name, level: 20);
                    c.Feats.Add(feat);
                    LevelUp.ChooseDefaults(c, cls);
                    c.ComputeMaxHp(cls);
                    Assert.True(c.HasFeat(feat));
                }
            }
            foreach (Heritage heritage in OptionData.Heritages)
            {
                CharacterCore c = New("Rogue", heritage.AncestryName ?? "Human", 10);
                c.Heritage = heritage;
                LevelUp.ChooseDefaults(c, ClassList.Rogue);
                Assert.True(c.HasOption(heritage.Name));
            }
        }

        [Fact]
        public void EveryChoiceOffersSomething()
        {
            foreach (ClassStats cls in ClassList.All)
            {
                CharacterCore c = New(cls.Name, level: 20);
                LevelUp.ChooseDefaults(c, cls);
                foreach (BuildChoice open in LevelUp.OpenChoices(c, cls))
                    Assert.Fail($"{cls.Name}: {open.Key} bez wyboru");
            }
        }

        [Fact]
        public void AttributePlanFollowsBoostRules()
        {
            CharacterCore c = New("Fighter", "Dwarf");
            c.Background = BackgroundList.All.Single(b => b.Name == "Warrior");
            AttributePlan plan = new();
            Assert.False(plan.CanAddAncestry(c, AbilityScore.Constitution));
            Assert.True(plan.CanAddAncestry(c, AbilityScore.Strength));
            plan.Ancestry.Add(AbilityScore.Strength);
            Assert.False(plan.CanAddAncestry(c, AbilityScore.Dexterity));

            plan.Background.Add(AbilityScore.Wisdom);
            Assert.False(plan.CanAddBackground(c, AbilityScore.Charisma));
            Assert.True(plan.CanAddBackground(c, AbilityScore.Strength));
            plan.Background.Add(AbilityScore.Strength);
            foreach (AbilityScore ability in new[] { AbilityScore.Strength, AbilityScore.Dexterity, AbilityScore.Constitution, AbilityScore.Wisdom })
            {
                Assert.True(plan.CanAddFree(ability));
                plan.Free.Add(ability);
            }
            Assert.True(plan.IsComplete(c));
            plan.Apply(c);
            // Krasnolud: +KON, +MĄD, -CHA
            Assert.Equal(new[] { 18, 12, 14, 10, 16, 8 }, new[] { c.Strength, c.Dexterity, c.Constitution, c.Intelligence, c.Wisdom, c.Charisma });

            plan.AlternateAncestry = true;
            plan.DropInvalid(c);
            Assert.True(plan.CanAddAncestry(c, AbilityScore.Charisma));
            Assert.Equal(10, plan.Score(c, AbilityScore.Charisma));
        }

        [Fact]
        public void FighterMasteryCoversOnlyChosenGroupUntilThirteen()
        {
            CharacterCore c = New("Fighter", level: 5);
            Pick(c, "Fighter Weapon Mastery", "bow");
            Assert.Equal(ProficiencyRank.Master, c.GetWeaponRank(WeaponList.Longbow, ClassList.Fighter));
            Assert.Equal(ProficiencyRank.Expert, c.GetWeaponRank(WeaponList.Longsword, ClassList.Fighter));
            c.Level = 13;
            Assert.Equal(ProficiencyRank.Master, c.GetWeaponRank(WeaponList.Longsword, ClassList.Fighter));
        }

        [Fact]
        public void WarpriestAndCloisteredClericDiffer()
        {
            CharacterCore c = New("Cleric", level: 7);
            Assert.Equal(ProficiencyRank.Expert, c.StatRank(ClassList.Cleric, ProficiencyStat.Spellcasting));
            Assert.Equal(ProficiencyRank.Untrained, c.StatRank(ClassList.Cleric, ProficiencyStat.MediumArmor));
            Pick(c, "Doctrine", "feature:warpriest");
            Assert.Equal(ProficiencyRank.Trained, c.StatRank(ClassList.Cleric, ProficiencyStat.Spellcasting));
            Assert.Equal(ProficiencyRank.Trained, c.StatRank(ClassList.Cleric, ProficiencyStat.MediumArmor));
            Assert.True(c.HasOption("Shield Block"));
        }

        [Fact]
        public void DeityGivesSkillWeaponAndFont()
        {
            CharacterCore c = New("Cleric");
            Pick(c, "Deity (Cleric)", "deity:asmodeus");
            Assert.Equal(ProficiencyRank.Trained, c.GetSkillRank(SkillName.Deception, ClassList.Cleric));
            BuildChoice font = c.Build(ClassList.Cleric).Choices.Single(o => o.Definition.Flag == "divineFont");
            Assert.Equal("harm", Assert.Single(c.Build(ClassList.Cleric).OptionsFor(font)).Value);
            Pick(c, "Divine Font", "harm");
            Assert.True(c.IsFontSpell(SpellList.Harm));
            Assert.False(c.IsFontSpell(SpellList.Heal));
        }

        [Fact]
        public void HeritageOpensFeatsOfSecondAncestry()
        {
            CharacterCore c = New("Fighter");
            bool Orc() => LevelUp.AvailableFeats(c, ClassList.Fighter, FeatCategory.Ancestry).Any(f => f.Traits.Contains("orc"));
            Assert.False(Orc());
            c.Heritage = HeritageOf("Dromaar");
            Assert.True(Orc());
        }

        [Fact]
        public void DedicationRules()
        {
            CharacterCore c = New("Fighter", level: 8);
            Feat wizard = FeatNamed("Wizard Dedication");
            Assert.DoesNotContain(FeatNamed("Fighter Dedication"), LevelUp.AvailableFeats(c, ClassList.Fighter, FeatCategory.Class));
            Assert.True(LevelUp.TakeFeat(c, ClassList.Fighter, wizard));
            Assert.Equal(ProficiencyRank.Trained, c.GetSkillRank(SkillName.Arcana, ClassList.Fighter));
            Assert.DoesNotContain(FeatNamed("Rogue Dedication"), LevelUp.AvailableFeats(c, ClassList.Fighter, FeatCategory.Class));
            Assert.True(LevelUp.TakeFeat(c, ClassList.Fighter, FeatNamed("Basic Arcana")));
            Assert.True(LevelUp.TakeFeat(c, ClassList.Fighter, FeatNamed("Arcane School Spell")));
            Assert.Contains(FeatNamed("Rogue Dedication"), LevelUp.AvailableFeats(c, ClassList.Fighter, FeatCategory.Class));
        }

        [Fact]
        public void PrerequisitesBlockFeats()
        {
            CharacterCore c = New("Fighter", level: 4);
            Feat recovery = FeatList.ContinualRecovery;
            Assert.DoesNotContain(recovery, LevelUp.AvailableFeats(c, ClassList.Fighter, FeatCategory.Skill));
            c.SkillIncreases[SkillName.Medicine] = ProficiencyRank.Expert;
            Assert.Contains(recovery, LevelUp.AvailableFeats(c, ClassList.Fighter, FeatCategory.Skill));
        }

        [Fact]
        public void SkillFeatFitsGeneralSlot()
        {
            CharacterCore c = New("Fighter", level: 3);
            Feat assurance = FeatNamed("Assurance");
            Assert.True(LevelUp.TakeFeat(c, ClassList.Fighter, assurance, FeatCategory.General));
            Assert.Equal(0, LevelUp.AvailableFeatSlots(c, ClassList.Fighter, FeatCategory.General));
            Assert.Equal(1, LevelUp.AvailableFeatSlots(c, ClassList.Fighter, FeatCategory.Skill));
            // Feat powtarzalny ma osobny wybór dla każdej kopii
            Assert.True(LevelUp.TakeFeat(c, ClassList.Fighter, assurance));
            Assert.Equal(2, LevelUp.OpenChoices(c, ClassList.Fighter).Count(o => o.Owner == assurance));
        }

        [Fact]
        public void OverlappingTrainingGivesAnotherSkill()
        {
            CharacterCore c = New("Rogue");
            int before = LevelUp.TrainedSkillLimit(c, ClassList.Rogue);
            c.Background = BackgroundList.All.First(b => b.TrainedSkill == SkillName.Stealth);
            Assert.Equal(before + 1, LevelUp.TrainedSkillLimit(c, ClassList.Rogue));
        }

        [Fact]
        public void ThiefAddsDexterityToFinesseDamageAndSpecializationScales()
        {
            CharacterCore c = New("Rogue");
            c.Strength = 10;
            c.Dexterity = 18;
            Assert.Equal(4, c.ComputeDamageBonus(WeaponList.Rapier));
            Assert.Equal(0, c.ComputeDamageBonus(WeaponList.Longsword));
            Pick(c, "Rogue's Racket", "feature:scoundrel");
            Assert.Equal(0, c.ComputeDamageBonus(WeaponList.Rapier));
            c.Level = 7;
            Assert.Equal(2, c.ComputeDamageBonus(WeaponList.Rapier));
            c.Level = 15;
            Assert.Equal(6, c.ComputeDamageBonus(WeaponList.Rapier));
        }

        [Fact]
        public void OldSaveMovesBonusFeatIntoChoice()
        {
            CharacterCore c = New("Fighter");
            c.Feats.AddRange(new[] { FeatList.NaturalAmbition, FeatList.ViciousSwing, FeatList.ReactiveShield });
            CharacterCore loaded = CharacterRepository.FromSave(CharacterRepository.ToSave(c) with { Choices = null });
            Assert.Equal(2, loaded.Feats.Count);
            Assert.True(loaded.HasFeat(FeatList.ReactiveShield));
            Assert.True(loaded.HasFeat(FeatList.ViciousSwing));
        }

        [Theory]
        [InlineData("ternary(gte(@actor.level,17),3,2)", 2)]
        [InlineData("max(1,floor(@actor.level/2))", 3)]
        [InlineData("2 + min(3,floor(@actor.level / 6))", 3)]
        [InlineData("clamp(-2,floor((@actor.level - 7) / 2),0)", 0)]
        [InlineData("-3 * (2 + 1)", -9)]
        public void FormulasFollowFoundrySyntax(string formula, int expected)
        {
            Assert.Equal(expected, OptionFormula.Evaluate(formula, _ => 7));
        }
    }
}
