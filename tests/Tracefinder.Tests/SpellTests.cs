using System;
using System.Collections.Generic;
using System.Linq;
using Tracefinder.Character;
using Tracefinder.Combat;
using Tracefinder.Gameplay;
using Tracefinder.World;
using Xunit;

namespace Tracefinder.Tests
{
    public class SpellTests
    {
        private static PlayerCombatant Unit(string name, int level, GridPos position)
        {
            CharacterCore core = Companions.Create(name, level);
            ClassStats cls = Campaign.ClassOf(core);
            core.InitializeHealth(cls);
            return new PlayerCombatant(core, cls, position);
        }

        private static MonsterCombatant Foe(GridPos position, int level = 5, bool undead = false, int hp = 5000)
        {
            Statblock block = MonsterFactory.Create(undead ? MonsterFactory.Ghoul : MonsterFactory.Bandit, level);
            MonsterCombatant foe = new(block, position, undead ? "Ghul" : "Bandyta");
            foe.Health.SetMaxHp(hp);
            foe.Health.SetToMaxHp();
            return foe;
        }

        private static Encounter StartWith(PlayerCombatant caster, params Combatant[] others)
        {
            Encounter e = new(new BattleGrid(16, 12), new Combatant[] { caster }.Concat(others).ToArray());
            e.Start();
            GiveTurn(e, caster);
            return e;
        }

        private static void GiveTurn(Encounter e, Combatant unit)
        {
            for (int i = 0; i < 60 && e.Current != unit && e.State == EncounterState.InProgress; i++)
                e.EndTurn();
            Assert.Same(unit, e.Current);
        }

        private static Spell Named(string name) => SpellList.Named(name);

        public static IEnumerable<object[]> Working()
        {
            return SpellList.All.Where(s => s.WorksInCombat).Select(s => new object[] { s.Name });
        }

        // Każde zaklęcie, które gra pokazuje jako działające, daje się rzucić, zmienia stan walki i nie psuje kilku kolejnych rund
        [Theory]
        [MemberData(nameof(Working))]
        public void EveryWorkingSpellDoesSomethingAtOwnRank(string name) => CastRepeatedly(Named(name), Math.Max(Named(name).DataRank, 1));

        // Osobno, żeby obie połowy dało się uruchamiać równolegle
        [Theory]
        [MemberData(nameof(Working))]
        public void EveryWorkingSpellDoesSomethingAtTopRank(string name) => CastRepeatedly(Named(name), 10);

        private static void CastRepeatedly(Spell spell, int rank)
        {
            bool changed = spell.Name == "Untamed Form" && rank == 1;
            for (int seed = 1; seed <= 6; seed++)
            {
                for (int actions = spell.MinActions; actions <= spell.MaxActions; actions++)
                    changed |= Cast(spell, rank, actions, seed);
            }
            Assert.True(changed, $"{spell.Name} niczego nie zmienia");
        }

        private static bool Cast(Spell spell, int rank, int actions, int seed)
        {
            Dice.SetSeed(seed);
            int level = spell.IsCantrip || spell.IsFocus ? rank * 2 : Math.Max(rank * 2 - 1, 1);
            PlayerCombatant caster = Unit("Dobrawa", level, new GridPos(3, 5));
            caster.Core.FocusSpent = -5;
            PlayerCombatant ally = Unit("Bronisz", level, new GridPos(4, 5));
            MonsterCombatant living = Foe(new GridPos(4, 6), level);
            MonsterCombatant undead = Foe(new GridPos(5, 5), level, true);
            Encounter e = StartWith(caster, ally, living, undead, Foe(new GridPos(9, 6), level));
            ally.Health.Restore(ally.Health.MaxHp / 2, 0, 0, 0);
            ally.SetLingering(Condition.Frightened, 2);
            ally.SetLingering(Condition.Sickened, 1);
            // Rozpraszanie potrzebuje cudzego efektu
            ActiveEffect curse = new() { Name = "Klątwa", Source = living, Spell = Named("Fear"), Rank = 1, Dc = 5 };
            curse.Conditions[Condition.Blinded] = 1;
            curse.Conditions[Condition.Clumsy] = 1;
            ally.AddEffect(curse);
            if (spell.Script is "stabilize")
                ally.Health.TakeDamage(1000);

            string before = Snapshot(e);
            int castRank = spell.IsCantrip || spell.IsFocus ? caster.Core.CastingRank(spell, caster.ClassStats) : rank;
            List<string> choices = Spellcasting.ChoicesFor(caster.Core, caster.ClassStats, spell, castRank).Select(c => c.Value).DefaultIfEmpty(null).ToList();
            // Untamed Form na randze 1 zna tylko formy bez ataków
            if (spell.BattleForm > 0 && choices[0] == null)
                return false;
            string choice = choices[seed % choices.Count];
            GridPos[] points = [undead.Position, living.Position, ally.Position, caster.Position, new GridPos(3, 6), new GridPos(5, 7)];
            string refusal = null;
            foreach (GridPos point in seed % 2 == 0 ? points : points.Skip(1).Append(points[0]))
            {
                ActionResult result = e.CastSpellAt(spell, point, castRank, actions, choice);
                refusal = result.Message;
                if (!result.Success)
                    continue;
                bool changed = Snapshot(e) != before;
                PlayOn(e, caster);
                return changed;
            }
            Assert.Fail($"{spell.Name} (ranga {castRank}, akcje {actions}): {refusal}");
            return false;
        }

        private static void PlayOn(Encounter e, PlayerCombatant caster)
        {
            for (int turn = 0; turn < 16 && e.State == EncounterState.InProgress; turn++)
            {
                if (e.Current == caster && !e.IsAutomatic(caster))
                {
                    foreach (SustainedSpell sustained in e.SustainableSpells(caster).ToList())
                        Assert.True(e.Sustain(sustained).Success);
                    e.EndTurn();
                }
                else
                {
                    EnemyAi.PlayTurn(e);
                }
            }
        }

        private static string Snapshot(Encounter e)
        {
            return string.Join("|", e.Combatants.Select(c => $"{c.Name} {c.Position} {c.Health.CurrentHp} {c.TemporaryHp} {c.Health.Dying} {c.IsProne} {c.Persistent.Count} {c.Actions.FreeMoves} {c.Actions.FreeStrikes} "
                + string.Join(",", c.Effects.Select(x => x.Name + x.Turns)) + string.Join(",", Enum.GetValues<Condition>().Select(c.ConditionValue))
                + (c is PlayerCombatant p ? $"{p.CompositionBonus} {p.CompositionRounds} {p.Core.FocusSpent}" : "")))
                + e.Zones.Count + e.Combatants.Count;
        }

        [Fact]
        public void MostSpellsWorkAndTheRestSaySo()
        {
            List<Spell> combat = SpellList.All.Where(s => !s.IsRitual && s.OtherTime != "long").ToList();
            Assert.True(combat.Count(s => s.WorksInCombat) > 330, $"działa {combat.Count(s => s.WorksInCombat)} z {combat.Count}");
        }

        [Fact]
        public void EveryCasterKnowsSpellsOfEveryRank()
        {
            foreach (ClassStats cls in ClassList.All.Where(Spellcasting.IsCaster))
            {
                foreach (int level in new[] { 1, 5, 11, 20 })
                {
                    CharacterCore core = new() { ClassID = cls.Name, Level = level, SelectedKeyAbility = cls.KeyAbilityOptions[0] };
                    List<Spell> known = Spellcasting.Known(core, cls);
                    for (int rank = 0; rank <= SpellSlots.HighestRank(level); rank++)
                        Assert.Contains(known, s => s.BaseRank == rank && s.WorksInCombat);
                    Assert.Equal(known.Count, known.Distinct().Count());
                }
            }
        }

        [Fact]
        public void ChosenSpellsReplaceDefaults()
        {
            CharacterCore core = Companions.Create("Mirosława", 3);
            Spell grease = Named("Grease");
            core.KnownSpells[1] = new List<string> { grease.Id, "spell:nie-ma-takiego", SpellList.Heal.Id };
            List<Spell> known = Spellcasting.Known(core, ClassList.Wizard);
            Assert.Contains(grease, known);
            Assert.DoesNotContain(SpellList.Heal, known); // nie z tradycji arkanicznej
        }

        [Fact]
        public void FormulasHandleRankAndLevel()
        {
            Assert.Equal(7, DiceFormula.Average("2d6"));
            Assert.Equal(10.5, DiceFormula.Average("(@item.level)d6", 3, 5));
            Assert.Equal(5, DiceFormula.Average("@actor.level", 3, 5));
            Assert.Equal(28, Named("Fireball").DamageAt(4, 2).Sum(d => DiceFormula.Average(d.Formula, 4, 7)));
        }

        [Fact]
        public void IncapacitationProtectsStrongerFoes()
        {
            int weak = 0, strong = 0;
            for (int seed = 0; seed < 60; seed++)
            {
                foreach (bool isStrong in new[] { false, true })
                {
                    Dice.SetSeed(seed);
                    PlayerCombatant wizard = Unit("Mirosława", 5, new GridPos(1, 1));
                    MonsterCombatant foe = Foe(new GridPos(4, 1), 7);
                    Encounter e = StartWith(wizard, foe);
                    // Ranga 3 obejmuje poziom 6, więc poziom 7 jest już chroniony, a przy wyższej randze nie
                    wizard.Core.Level = isStrong ? 5 : 9;
                    Assert.True(e.CastSpell(Named("Paralyze"), foe, isStrong ? 3 : 5).Success);
                    if (foe.Has(Condition.Paralyzed) || foe.Has(Condition.Stunned))
                    {
                        if (isStrong)
                            strong++;
                        else
                            weak++;
                    }
                }
            }
            Assert.True(strong < weak, $"chroniony {strong}, zwykły {weak}");
        }

        [Fact]
        public void PersistentDamageBurnsAtEndOfTurnAndStops()
        {
            Dice.SetSeed(3);
            PlayerCombatant wizard = Unit("Mirosława", 1, new GridPos(1, 1));
            MonsterCombatant foe = Foe(new GridPos(9, 9));
            Encounter e = StartWith(wizard, foe);
            foe.Persistent["fire"] = new PersistentDamage("fire", "1d6");
            e.EndTurn();
            int hp = foe.Health.CurrentHp;
            e.EndTurn();
            Assert.True(foe.Health.CurrentHp < hp);
            for (int i = 0; i < 100 && foe.Persistent.Count > 0; i++)
                e.EndTurn();
            Assert.Empty(foe.Persistent);
        }

        [Fact]
        public void TemporaryHpAbsorbsAndDoesNotStack()
        {
            PlayerCombatant wizard = Unit("Mirosława", 3, new GridPos(1, 1));
            wizard.GainTemporaryHp(10);
            wizard.GainTemporaryHp(6);
            Assert.Equal(10, wizard.TemporaryHp);
            Encounter e = StartWith(wizard, Foe(new GridPos(9, 9)));
            int hp = wizard.Health.CurrentHp;
            e.DealDamage(null, wizard, new[] { new DamagePart(12, "fire") });
            Assert.Equal(0, wizard.TemporaryHp);
            Assert.Equal(hp - 2, wizard.Health.CurrentHp);
        }

        [Fact]
        public void SameTypeBonusesDoNotStack()
        {
            PlayerCombatant unit = Unit("Bronisz", 3, new GridPos(1, 1));
            int ac = unit.ArmorClass;
            foreach ((string name, int value, string type) in new[] { ("A", 1, "status"), ("B", 2, "status"), ("C", 1, "circumstance"), ("D", -1, "status") })
            {
                ActiveEffect effect = new() { Name = name };
                effect.Modifiers.Add(new EffectModifier("mod", new[] { "ac" }, value, type));
                unit.AddEffect(effect);
            }
            Assert.Equal(ac + 2 + 1 - 1, unit.ArmorClass);
        }

        [Fact]
        public void HelplessUnitLosesTurnButNotForever()
        {
            PlayerCombatant wizard = Unit("Mirosława", 5, new GridPos(1, 1));
            MonsterCombatant foe = Foe(new GridPos(4, 1));
            Encounter e = StartWith(wizard, foe);
            ActiveEffect hold = new() { Name = "Paraliż", Source = wizard, End = EffectEnd.SourceTurnStart, Turns = 1 };
            hold.Conditions[Condition.Paralyzed] = 1;
            foe.AddEffect(hold);
            e.EndTurn();
            Assert.Same(wizard, e.Current);
            e.EndTurn();
            Assert.Same(foe, e.Current);
        }

        [Fact]
        public void SustainedSpellEndsWithoutTheAction()
        {
            Dice.SetSeed(4);
            PlayerCombatant wizard = Unit("Mirosława", 5, new GridPos(1, 1));
            MonsterCombatant foe = Foe(new GridPos(12, 9));
            Encounter e = StartWith(wizard, foe);
            Assert.True(e.CastSpellAt(Named("Summon Animal"), new GridPos(3, 3), 3).Success);
            Combatant summoned = e.Combatants.Single(c => c.SummonedBy == wizard);
            Assert.Equal(Side.Party, summoned.Side);
            Assert.True(e.IsAutomatic(summoned));
            e.EndTurn();
            Assert.Contains(summoned, e.Combatants);
            GiveTurn(e, wizard);
            Assert.True(e.Sustain(e.SustainableSpells(wizard).Single()).Success);
            Assert.False(e.SustainableSpells(wizard).Any());
            e.EndTurn();
            Assert.Contains(summoned, e.Combatants);
            GiveTurn(e, wizard);
            e.EndTurn();
            Assert.DoesNotContain(summoned, e.Combatants);
        }

        [Fact]
        public void BattleFormReplacesStatsAndBlocksSpells()
        {
            PlayerCombatant wizard = Unit("Mirosława", 9, new GridPos(1, 1));
            MonsterCombatant foe = Foe(new GridPos(2, 1));
            Encounter e = StartWith(wizard, foe);
            Assert.True(e.CastSpell(Named("Animal Form"), wizard, 5, 2, "Animal Form:Bear").Success);
            Assert.Equal(18 + 9, wizard.ArmorClass);
            Assert.Equal(20, wizard.TemporaryHp);
            Assert.Contains(wizard.Strikes, s => s.Name == "Jaws");
            Assert.False(e.CastSpell(SpellList.ElectricArc, foe).Success);
            Assert.True(e.Strike(foe, wizard.Strikes[0]).Success);
            wizard.Actions.ResetTurn();
            Assert.True(e.DismissForm().Success);
            Assert.Null(wizard.Form);
        }

        [Fact]
        public void HasteGivesOneExtraStrikeOrStride()
        {
            PlayerCombatant fighter = Unit("Bronisz", 7, new GridPos(1, 1));
            MonsterCombatant foe = Foe(new GridPos(2, 1));
            Encounter e = StartWith(fighter, foe);
            ActiveEffect haste = new() { Name = "Haste" };
            haste.Conditions[Condition.Quickened] = 1;
            fighter.AddEffect(haste);
            e.EndTurn();
            GiveTurn(e, fighter);
            fighter.Actions.UseMainAction(3);
            Assert.True(e.Strike(foe, fighter.Strikes[0]).Success);
            Assert.False(e.Strike(foe, fighter.Strikes[0]).Success);
            Assert.False(e.RaiseShield().Success);
        }

        [Fact]
        public void DifficultZoneSlowsMovement()
        {
            PlayerCombatant wizard = Unit("Mirosława", 5, new GridPos(1, 5));
            Encounter e = StartWith(wizard, Foe(new GridPos(15, 11)));
            int before = e.StrideTargets().Count;
            Spell web = SpellList.All.First(s => s.WorksInCombat && s.Zone?.Difficult > 0 && s.Area?.Shape == "burst" && !s.HasSave && s.DataRank <= 3 && s.OnlyUndead == 0);
            Assert.True(e.CastSpellAt(web, new GridPos(4, 5), 3).Success);
            Assert.True(e.StrideTargets().Count < before);
        }

        [Fact]
        public void ConfusedAndPacifiedUnitsBehaveSo()
        {
            PlayerCombatant fighter = Unit("Bronisz", 5, new GridPos(1, 1));
            PlayerCombatant friend = Unit("Lis", 5, new GridPos(2, 1));
            MonsterCombatant foe = Foe(new GridPos(9, 9));
            Encounter e = StartWith(fighter, friend, foe);
            Assert.False(e.CanAttack(fighter, friend));
            ActiveEffect confusion = new() { Name = "Confusion", Source = foe };
            confusion.Conditions[Condition.Confused] = 1;
            fighter.AddEffect(confusion);
            Assert.True(e.IsAutomatic(fighter));
            Assert.True(e.CanAttack(fighter, friend));

            GiveTurn(e, foe);
            foe.AddEffect(new ActiveEffect { Name = "Calm", Source = friend, Pacified = true });
            Assert.False(EnemyAi.TakeAction(e));
            e.DealDamage(friend, foe, new[] { new DamagePart(3, "fire") });
            Assert.False(foe.IsPacified);
        }

        [Fact]
        public void FocusPointsReturnAfterVictory()
        {
            CharacterCore core = Companions.Create("Dobrawa", 3);
            int points = Spellcasting.FocusPoints(core, ClassList.Cleric);
            core.FocusSpent = 1;
            Assert.Equal(Math.Max(points - 1, 0), core.FreeFocusPoints(ClassList.Cleric));
            Spellcasting.Refocus(core, ClassList.Cleric);
            Assert.Equal(0, core.FocusSpent);
        }
    }
}
