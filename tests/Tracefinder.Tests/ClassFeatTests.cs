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
    // Featy klasowe z EncounterFeats i klątwa wyroczni. Wartości z danych Foundry, packs/pf2e/{feats,class-features}.
    public class ClassFeatTests
    {
        private static MonsterCombatant Foe(int x, int y, string name = "Bandyta", int hp = 5000)
        {
            MonsterCombatant foe = new(MonsterFactory.Create(MonsterFactory.Bandit, 1), new GridPos(x, y), name);
            foe.Health.SetMaxHp(hp);
            foe.Health.SetToMaxHp();
            return foe;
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
            CombatAction action = Encounter.AllActions.First(a => a.Name == name);
            ActionResult result = e.UseAction(action, at);
            Assert.True(result.Success, $"{name}: {result.Message}");
            return result;
        }

        private static string Refused(Encounter e, string name, GridPos? at = null)
        {
            ActionResult result = e.UseAction(Encounter.AllActions.First(a => a.Name == name), at);
            Assert.False(result.Success, name);
            return result.Message;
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

        // ---------- barbarzyńca ----------

        [Fact]
        public void RageFeatsNeedRage()
        {
            PlayerCombatant hero = ItemSetup.Hero("Barbarian", 8, new GridPos(3, 3), WeaponList.Longsword, "Renewed Vigor", "Spirits' Interference", "Giant's Stature");
            Encounter e = Fight(hero, Foe(5, 3));
            if (!hero.IsRaging)
            {
                Assert.Contains("szale", Refused(e, "Renewed Vigor"));
                Use(e, "Rage");
            }
            hero.AbsorbWithTemporaryHp(1000);
            Use(e, "Renewed Vigor");
            Assert.Equal(4 + hero.Core.AbilityModifier(AbilityScore.Constitution), hero.TemporaryHp);
        }

        [Fact]
        public void GiantsStatureExtendsReachAndEndsWithRage()
        {
            PlayerCombatant hero = ItemSetup.Hero("Barbarian", 8, new GridPos(3, 3), WeaponList.Longsword, "Giant's Stature", "Furious Finish");
            Encounter e = Fight(hero, Foe(5, 3));
            if (!hero.IsRaging)
                Use(e, "Rage");
            Assert.NotNull(e.StrikeReach(hero, e.Combatants.First(c => c != hero), hero.Strikes[0]).Refusal);
            Use(e, "Giant's Stature");
            Assert.Null(e.StrikeReach(hero, e.Combatants.First(c => c != hero), hero.Strikes[0]).Refusal);
            Assert.Equal(1, hero.ConditionValue(Condition.Clumsy));
            Use(e, "Furious Finish", new GridPos(5, 3));
            Assert.Equal(0, hero.ModifierValue("reach"));
        }

        [Fact]
        public void ScouringRageHurtsNearbyFoesOnly()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = ItemSetup.Hero("Barbarian", 8, new GridPos(3, 3), WeaponList.Longsword, "Scouring Rage");
                MonsterCombatant near = Foe(6, 3, "Bliski"), far = Foe(12, 3, "Daleki");
                Encounter e = Fight(hero, near, far);
                if (!hero.IsRaging)
                    Use(e, "Rage");
                Assert.Equal(5000, far.Health.CurrentHp);
                Assert.Contains(5000 - near.Health.CurrentHp, new[] { 0, 4, 8, 16 });
                return near.Health.CurrentHp == 4992;
            }, "porażka zadaje obrażenia równe poziomowi");
        }

        [Fact]
        public void WoundedRageAnswersDamage()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = ItemSetup.Hero("Barbarian", 5, new GridPos(3, 3), WeaponList.Longsword, "Wounded Rage");
                MonsterCombatant foe = Foe(4, 3);
                Encounter e = Fight(hero, foe);
                // Quick-Tempered zaczyna walkę w szale
                hero.Effects.RemoveAll(x => x.Name == Combatant.RageName);
                e.EndTurn();
                e.Strike(hero, foe.Strikes[0]);
                return hero.IsRaging && hero.Actions.Reaction == 0;
            }, "Wounded Rage");
        }

        [Fact]
        public void ScarsOfSteelWorksOnceADay()
        {
            PlayerCombatant hero = ItemSetup.Hero("Barbarian", 8, new GridPos(3, 3), WeaponList.Longsword, "Scars of Steel");
            MonsterCombatant foe = Foe(4, 3);
            Encounter e = Fight(hero, foe);
            if (!hero.IsRaging)
                Use(e, "Rage");
            hero.AbsorbWithTemporaryHp(1000);
            int resisted = 4 + hero.Core.AbilityModifier(AbilityScore.Constitution);
            Assert.Equal(20 - resisted, e.DealDamage(foe, hero, [new DamagePart(20, "slashing")], true));
            hero.Actions.RestoreReaction();
            Assert.Equal(20, e.DealDamage(foe, hero, [new DamagePart(20, "slashing")], true));
        }

        [Fact]
        public void MageHunterNeedsACaster()
        {
            PlayerCombatant hero = ItemSetup.Hero("Barbarian", 8, new GridPos(3, 3), WeaponList.Longsword, "Mage Hunter");
            MonsterCombatant foe = Foe(4, 3);
            Encounter e = Fight(hero, foe);
            if (!hero.IsRaging)
                Use(e, "Rage");
            Assert.Contains("nie rzucił", Refused(e, "Mage Hunter", foe.Position));
            foe.Memory.HasCastSpells = true;
            Use(e, "Mage Hunter", foe.Position);
        }

        [Fact]
        public void DragonBreathHitsConeOnce()
        {
            PlayerCombatant hero = ItemSetup.Hero("Barbarian", 8, new GridPos(3, 5), WeaponList.Longsword, "Dragon Instinct", "Dragon's Rage Breath");
            Assert.True(hero.Knows("Dragon Instinct"));
            MonsterCombatant ahead = Foe(6, 5, "Przed"), behind = Foe(0, 5, "Za");
            Encounter e = Fight(hero, ahead, behind);
            if (!hero.IsRaging)
                Use(e, "Rage");
            string text = Use(e, "Dragon's Rage Breath", ahead.Position).Message;
            Assert.Contains("Przed", text);
            Assert.Equal(5000, behind.Health.CurrentHp);
            e.EndTurn();
            Until(e, hero);
            Assert.Contains("Raz na walkę", Refused(e, "Dragon's Rage Breath", ahead.Position));
        }

        [Fact]
        public void ShakeItOffAndThrash()
        {
            PlayerCombatant hero = ItemSetup.Hero("Barbarian", 8, new GridPos(3, 3), WeaponList.Longsword, "Shake it Off", "Thrash");
            MonsterCombatant foe = Foe(4, 3);
            Encounter e = Fight(hero, foe);
            if (!hero.IsRaging)
                Use(e, "Rage");
            Assert.Contains("otrząsnąć", Refused(e, "Shake it Off"));
            hero.SetLingering(Condition.Frightened, 2);
            Use(e, "Shake it Off");
            Assert.Equal(1, hero.ConditionValue(Condition.Frightened));
            Assert.Contains("trzymać", Refused(e, "Thrash"));
            hero.Hold(foe, false);
            Assert.Contains("Bandyta", Use(e, "Thrash").Message);
        }

        [Fact]
        public void KnockbackPushesAfterHit()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = ItemSetup.Hero("Barbarian", 8, new GridPos(3, 3), WeaponList.Longsword, "Knockback");
                MonsterCombatant foe = Foe(4, 3);
                Encounter e = Fight(hero, foe);
                if (!hero.IsRaging)
                    Use(e, "Rage");
                e.Strike(foe, hero.Strikes[0]);
                if (hero.Memory.LastStrike is not { Hit: true })
                    return false;
                Use(e, "Knockback");
                Assert.Equal(new GridPos(5, 3), foe.Position);
                return true;
            }, "Knockback");
        }

        [Fact]
        public void DivineWeaponAndDivertingVortexFollowASpell()
        {
            PlayerCombatant hero = ItemSetup.Hero("Cleric", 8, new GridPos(3, 5), null, "Divine Weapon", "Diverting Vortex");
            Encounter e = Fight(hero, Foe(4, 5));
            Spell spell = Known(hero, "Force Barrage");
            Assert.True(e.CastSpell(spell, e.Combatants.First(c => c != hero), 1, 1).Success);
            Use(e, "Divine Weapon");
            Assert.Equal(("spirit", 4), (hero.ModifiersOf("dice").Single().Type, hero.ModifiersOf("dice").Single().Die));
            Assert.True(e.CastSpell(spell, e.Combatants.First(c => c != hero), 1, 1).Success);
            Use(e, "Diverting Vortex");
            Assert.Equal(1, hero.Bonus("ac.ranged"));
        }

        // ---------- wojownik, zawadiaka, mnich ----------

        [Fact]
        public void AssistingShotHelpsOnlyAllies()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant archer = ItemSetup.Hero("Fighter", 4, new GridPos(3, 3), WeaponList.All.First(w => w.Name == "Shortbow"), "Assisting Shot");
                PlayerCombatant friend = ItemSetup.Hero("Fighter", 4, new GridPos(7, 3), WeaponList.Longsword);
                MonsterCombatant foe = Foe(8, 3);
                Encounter e = Fight(archer, friend, foe);
                e.Strike(foe, archer.Strikes[0]);
                Use(e, "Assisting Shot", foe.Position);
                if (!foe.Effects.Any(x => x.Name == "Assisting Shot"))
                    return false;
                // Własny strzał znaku nie zużywa, a cios sojusznika tak
                e.Strike(foe, archer.Strikes[0]);
                Assert.Contains(foe.Effects, x => x.Name == "Assisting Shot");
                e.EndTurn();
                if (e.Current != friend)
                    return false;
                e.Strike(foe, friend.Strikes[0]);
                Assert.DoesNotContain(foe.Effects, x => x.Name == "Assisting Shot");
                return true;
            }, "Assisting Shot");
        }

        [Fact]
        public void QuickReversalStrikesBothFlankers()
        {
            PlayerCombatant hero = ItemSetup.Hero("Fighter", 5, new GridPos(5, 5), WeaponList.Longsword, "Quick Reversal");
            MonsterCombatant left = Foe(4, 5, "Lewy"), right = Foe(6, 5, "Prawy");
            Encounter e = Fight(hero, left, right);
            e.Strike(left, hero.Strikes[0]);
            string text = Use(e, "Quick Reversal", left.Position).Message;
            Assert.Contains("Lewy", text);
            Assert.Contains("Prawy", text);
            Assert.Equal(2, hero.Actions.AttacksThisTurn);
        }

        [Fact]
        public void AfterYouGoesLastWithPanache()
        {
            for (int i = 0; i < 10; i++)
            {
                PlayerCombatant hero = ItemSetup.Hero("Swashbuckler", 3, new GridPos(5, 5), WeaponList.All.First(w => w.Name == "Rapier"), "After You");
                Encounter e = new(new BattleGrid(12, 9), [hero, Foe(8, 5, "A"), Foe(8, 6, "B")]);
                e.Start();
                Assert.Equal(hero, e.Combatants[^1]);
                Assert.True(hero.HasPanache);
            }
        }

        [Fact]
        public void EvenTheOddsLastsOneTurn()
        {
            PlayerCombatant hero = ItemSetup.Hero("Swashbuckler", 5, new GridPos(5, 5), WeaponList.All.First(w => w.Name == "Rapier"), "Even the Odds");
            Encounter e = Fight(hero, Foe(4, 5, "A"), Foe(6, 5, "B"));
            Assert.True(hero.HasPanache);
            e.EndTurn();
            Assert.False(hero.HasPanache);
            Until(e, hero);
            Assert.False(hero.HasPanache);
        }

        [Fact]
        public void WhirlingThrowSendsHeldFoeFlying()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = ItemSetup.Hero("Monk", 8, new GridPos(3, 5), null, "Whirling Throw");
                MonsterCombatant foe = Foe(4, 5);
                Encounter e = Fight(hero, foe);
                hero.Hold(foe, false);
                Use(e, "Whirling Throw");
                if (foe.Position == new GridPos(4, 5))
                    return false;
                // Siła 4: 10 + 20 stóp, 3k6 + 4
                Assert.Equal(new GridPos(10, 5), foe.Position);
                Assert.InRange(5000 - foe.Health.CurrentHp, 7, 22);
                Assert.Null(hero.Held);
                return true;
            }, "Whirling Throw");
        }

        // ---------- zaklęcia ----------

        [Fact]
        public void FeatsAfterSpellNeedTheSpellFirst()
        {
            PlayerCombatant hero = ItemSetup.Hero("Sorcerer", 8, new GridPos(3, 5), null, "Bespell Strikes", "Energy Ward", "Diverting Vortex");
            MonsterCombatant foe = Foe(4, 5);
            Encounter e = Fight(hero, foe);
            Assert.Contains("Ostatnią akcją", Refused(e, "Energy Ward"));
            Spell spell = Known(hero, "Breathe Fire");
            ItemSetup.Eventually(() =>
            {
                Until(e, hero);
                hero.Core.SpellSlotsUsed.Clear();
                ActionResult cast = e.CastSpellAt(spell, foe.Position, 3);
                Assert.True(cast.Success, cast.Message);
                bool hurt = hero.Memory.LastSpell.Hurt.Count > 0;
                if (hurt)
                {
                    Use(e, "Energy Ward");
                    Assert.Equal(4 + 3, hero.Resistance("fire"));
                }
                e.EndTurn();
                return hurt;
            }, "Breathe Fire rani");
        }

        [Fact]
        public void BespellStrikesAddsSpellDamageType()
        {
            PlayerCombatant hero = ItemSetup.Hero("Wizard", 5, new GridPos(3, 5), null, "Bespell Strikes");
            Encounter e = Fight(hero, Foe(4, 5));
            Spell spell = Known(hero, "Force Barrage");
            Assert.True(e.CastSpell(spell, e.Combatants.First(c => c != hero), 1, 1).Success);
            Use(e, "Bespell Strikes");
            EffectModifier dice = Assert.Single(hero.ModifiersOf("dice"));
            Assert.Equal(("force", 6, 1), (dice.Type, dice.Die, dice.Value));
            e.EndTurn();
            Assert.Empty(hero.ModifiersOf("dice"));
        }

        [Fact]
        public void ChannelSmiteSpendsSlotEvenOnMiss()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = ItemSetup.Hero("Cleric", 5, new GridPos(3, 5), WeaponList.All.First(w => w.Name == "Mace"), "Channel Smite");
                Known(hero, "Harm");
                int before = hero.Core.CastingRanks(SpellList.Named("Harm"), hero.ClassStats).Count;
                Assert.True(before > 0);
                MonsterCombatant foe = Foe(4, 5);
                Encounter e = Fight(hero, foe);
                int spent = hero.Core.FontSlotsUsed + hero.Core.SpellSlotsUsed.Values.Sum();
                string text = Use(e, "Channel Smite", foe.Position).Message;
                Assert.Equal(spent + 1, hero.Core.FontSlotsUsed + hero.Core.SpellSlotsUsed.Values.Sum());
                return text.Contains("przepływa przez cios");
            }, "Channel Smite trafia");
        }

        [Fact]
        public void DesperatePrayerPointIsLostAtTurnEnd()
        {
            PlayerCombatant hero = ItemSetup.Hero("Champion", 3, new GridPos(3, 5), WeaponList.Longsword, "Desperate Prayer");
            int pool = Spellcasting.FocusPoints(hero.Core, hero.ClassStats);
            Assert.True(pool > 0);
            hero.Core.FocusSpent = pool;
            Encounter e = Fight(hero, Foe(9, 5));
            Use(e, "Desperate Prayer");
            Assert.Equal(1, hero.Core.FreeFocusPoints(hero.ClassStats));
            e.EndTurn();
            Assert.Equal(0, hero.Core.FreeFocusPoints(hero.ClassStats));
            Until(e, hero);
            Assert.Contains("Raz na dzień", Refused(e, "Desperate Prayer"));
        }

        // ---------- wyrocznia ----------

        private static PlayerCombatant Oracle(string mystery, int level, params string[] feats) => ItemSetup.Hero("Oracle", level, new GridPos(3, 5), null, [mystery, .. feats]);

        [Fact]
        public void CurseGrowsToLimitAndFadesWithRefocus()
        {
            PlayerCombatant hero = Oracle("Ancestors", 5, "Whispers of Weakness");
            Encounter e = Fight(hero, Foe(6, 5, "A"), Foe(7, 5, "B"), Foe(8, 5, "C"));
            Use(e, "Whispers of Weakness", new GridPos(6, 5));
            Assert.Equal(1, hero.Core.Cursebound);
            Assert.Equal(1, hero.ConditionValue(Condition.Clumsy));
            Use(e, "Whispers of Weakness", new GridPos(7, 5));
            Assert.Equal(2, hero.ConditionValue(Condition.Clumsy));
            Assert.Contains("najwyższym", Refused(e, "Whispers of Weakness", new GridPos(8, 5)));
            Spellcasting.Refocus(hero.Core, hero.ClassStats);
            Assert.Equal(1, hero.Core.Cursebound);
            hero.Core.Rest();
            Assert.Equal(0, hero.Core.Cursebound);
        }

        [Theory]
        [InlineData(5, 2)]
        [InlineData(11, 3)]
        [InlineData(17, 4)]
        public void CurseLimitGrowsWithLevel(int level, int limit)
        {
            PlayerCombatant hero = Oracle("Lore", level, "Whispers of Weakness");
            hero.Core.Cursebound = limit - 1;
            Encounter e = Fight(hero, Foe(6, 5, "A"), Foe(7, 5, "B"));
            Use(e, "Whispers of Weakness", new GridPos(6, 5));
            Assert.Contains("najwyższym", Refused(e, "Whispers of Weakness", new GridPos(7, 5)));
        }

        [Fact]
        public void EveryMysteryHasItsCurse()
        {
            (string Mystery, Func<PlayerCombatant, PlayerCombatant, bool> Holds)[] curses =
            [
                ("Ancestors", (hero, clean) => hero.ConditionValue(Condition.Clumsy) == 3),
                ("Cosmos", (hero, clean) => hero.ConditionValue(Condition.Enfeebled) == 3),
                ("Lore", (hero, clean) => hero.SaveBonus(SaveType.Will) == clean.SaveBonus(SaveType.Will) - 3 && hero.Perception == clean.Perception - 3),
                ("Tempest", (hero, clean) => hero.Weakness("electricity") == 5 + 11 && hero.Bonus("attack.ranged") == -2),
                ("Bones", (hero, clean) => hero.Weakness("void") == 5 + 11 && hero.Weakness("vitality") == 5 + 11 && hero.SaveBonus(SaveType.Fortitude) == clean.SaveBonus(SaveType.Fortitude) - 1),
                ("Battle", (hero, clean) => hero.ModifierValue("spellweak") == 11 && hero.SaveBonus(SaveType.Will, "magic") == clean.SaveBonus(SaveType.Will, "magic") - 1),
                ("Life", (hero, clean) => hero.ModifiersOf("heal").Single().Value == -33),
                ("Flames", (hero, clean) => hero.Persistent["fire"].Formula == "3")
            ];
            foreach ((string mystery, Func<PlayerCombatant, PlayerCombatant, bool> holds) in curses)
            {
                PlayerCombatant hero = Oracle(mystery, 11), clean = Oracle(mystery, 11);
                Assert.True(hero.Knows(mystery), mystery);
                hero.Core.Cursebound = 3;
                Fight(hero, Foe(9, 5));
                Assert.True(holds(hero, clean), mystery);
            }
        }

        [Fact]
        public void ForetoldHarmComesAtTurnStart()
        {
            PlayerCombatant hero = Oracle("Flames", 5, "Foretell Harm");
            MonsterCombatant foe = Foe(4, 5);
            Encounter e = Fight(hero, foe);
            Spell spell = Known(hero, "Force Barrage");
            Assert.True(e.CastSpell(spell, foe, 1, 1).Success);
            Use(e, "Foretell Harm");
            int before = foe.Health.CurrentHp;
            e.EndTurn();
            Assert.Equal(before - 2, foe.Health.CurrentHp);
        }

        [Fact]
        public void OracularWarningNeedsCompany()
        {
            PlayerCombatant alone = Oracle("Battle", 6, "Oracular Warning");
            Fight(alone, Foe(9, 5));
            Assert.Equal(0, alone.Core.Cursebound);

            PlayerCombatant hero = Oracle("Battle", 6, "Oracular Warning"), friend = ItemSetup.Hero("Fighter", 6, new GridPos(4, 5), WeaponList.Longsword);
            Fight(hero, friend, Foe(9, 5));
            Assert.Equal(1, hero.Core.Cursebound);
            Assert.Equal(2, friend.ModifierValue("initiative"));
            Assert.Equal(3, friend.TemporaryHp);
        }

        [Fact]
        public void NudgeTheScalesHealsFixedAmount()
        {
            PlayerCombatant hero = Oracle("Life", 5, "Nudge the Scales");
            PlayerCombatant friend = ItemSetup.Hero("Fighter", 5, new GridPos(6, 5), WeaponList.Longsword);
            friend.Health.TakeDamage(20);
            Encounter e = Fight(hero, friend, Foe(15, 5));
            int before = friend.Health.CurrentHp;
            Use(e, "Nudge the Scales", friend.Position);
            Assert.Equal(before + 12, friend.Health.CurrentHp);
        }

        [Fact]
        public void CurseSurvivesSave()
        {
            string folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "tracefinder-curse-" + Guid.NewGuid());
            CharacterRepository repository = new(folder);
            CharacterCore core = Oracle("Life", 5).Core;
            core.Name = "Wyrocznia";
            core.Cursebound = 2;
            repository.Save(core);
            Assert.Equal(2, repository.Load("Wyrocznia").Cursebound);
        }
    }
}
