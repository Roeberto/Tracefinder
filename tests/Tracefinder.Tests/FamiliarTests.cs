using System;
using System.Linq;
using Tracefinder.Character;
using Tracefinder.Combat;
using Tracefinder.Items;
using Tracefinder.World;
using Xunit;

namespace Tracefinder.Tests
{
    // Chowaniec. Dane Foundry: packs/pf2e/familiar-abilities, class-features i Player Core s. 212.
    public class FamiliarTests
    {
        private static MonsterCombatant Foe(int x, int y, string name = "Bandyta")
        {
            MonsterCombatant foe = new(MonsterFactory.Create(MonsterFactory.Bandit, 1), new GridPos(x, y), name);
            foe.Health.SetMaxHp(5000);
            foe.Health.SetToMaxHp();
            return foe;
        }

        private static PlayerCombatant Hero(string cls, int level, params string[] options) => ItemSetup.Hero(cls, level, new GridPos(3, 5), null, options);

        private static Encounter Fight(params Combatant[] units)
        {
            Encounter e = new(new BattleGrid(20, 12), units);
            e.Start();
            for (int i = 0; i < 40 && e.Current != units[0]; i++)
                e.EndTurn();
            Assert.Equal(units[0], e.Current);
            return e;
        }

        private static ActionResult Use(Encounter e, string name) => e.UseAction(Encounter.AllActions.First(a => a.Name == name), null);

        [Theory]
        [InlineData("Witch", 1, 3, "")]
        [InlineData("Witch", 6, 6, "Enhanced Familiar")]
        [InlineData("Witch", 12, 9, "Enhanced Familiar,Incredible Familiar")]
        [InlineData("Sorcerer", 1, 2, "Familiar")]
        [InlineData("Fighter", 5, 0, "")]
        public void AbilityCountFollowsRules(string cls, int level, int count, string feats)
        {
            PlayerCombatant hero = Hero(cls, level, feats.Split(',', StringSplitOptions.RemoveEmptyEntries));
            Assert.Equal(count, Familiar.AbilityCount(hero.Core, hero.ClassStats));
        }

        [Fact]
        public void SpellBatteryAddsOneLowSlot()
        {
            PlayerCombatant with = Hero("Witch", 7, "Enhanced Familiar"), without = Hero("Sorcerer", 7);
            Assert.True(Familiar.Has(with.Core, with.ClassStats, FamiliarAbility.SpellBattery));
            Assert.Equal(1, Familiar.ExtraSlots(with.Core, with.ClassStats, 1));
            Assert.Equal(0, Familiar.ExtraSlots(with.Core, with.ClassStats, 2));
            Assert.Equal(SpellSlots.SlotsAt(7, 1, Spellcasting.SlotsPerRank(with.ClassStats)) + 1, with.Core.FreeSlots(1));
            Assert.Equal(0, Familiar.ExtraSlots(without.Core, without.ClassStats, 1));
        }

        [Fact]
        public void FocusAndHealingWorkOnceADay()
        {
            PlayerCombatant hero = Hero("Witch", 4);
            hero.Core.FocusSpent = 1;
            Encounter e = Fight(hero, Foe(12, 5));
            Assert.False(Use(e, "Restorative Familiar").Success);
            hero.Health.TakeDamage(20);
            int hp = hero.Health.CurrentHp;
            Assert.True(Use(e, "Restorative Familiar").Success);
            Assert.InRange(hero.Health.CurrentHp - hp, 2, 16);
            Assert.True(Use(e, "Familiar Focus").Success);
            Assert.Equal(0, hero.Core.FocusSpent);
            hero.Core.FocusSpent = 1;
            Assert.False(Use(e, "Familiar Focus").Success);
            hero.Core.Rest();
            Assert.Equal(0, hero.Core.UsedToday("Familiar Focus"));
        }

        [Fact]
        public void DeliveryCarriesTouchSpellForOneMoreAction()
        {
            PlayerCombatant hero = Hero("Witch", 1);
            PlayerCombatant friend = ItemSetup.Hero("Fighter", 1, new GridPos(7, 5));
            Encounter e = Fight(hero, friend, Foe(15, 5));
            Spell touch = SpellList.All.First(s => s.RangeFeet == 5 && s.Actions == 1);
            Assert.Equal(Familiar.Has(hero.Core, hero.ClassStats, FamiliarAbility.SpellDelivery) ? 25 : 5, e.SpellRange(touch));
            PlayerCombatant expert = Hero("Witch", 6, "Enhanced Familiar");
            Encounter other = Fight(expert, Foe(15, 5));
            Assert.Equal(25, other.SpellRange(touch));
            expert.Actions.UseMainAction(2);
            Assert.Equal(5, other.SpellRange(touch));
        }

        private static (PlayerCombatant, MonsterCombatant, Encounter) Hex(string patron, string hex, Action<PlayerCombatant, MonsterCombatant> prepare = null)
        {
            PlayerCombatant hero = Hero("Witch", 4, patron);
            Assert.True(hero.Knows(patron), patron);
            MonsterCombatant foe = Foe(5, 5);
            Encounter e = Fight(hero, foe);
            prepare?.Invoke(hero, foe);
            Spell spell = SpellList.Named(hex);
            ActionResult cast = e.CastSpell(spell, spell.IsHostile ? foe : hero);
            Assert.True(cast.Success, cast.Message);
            return (hero, foe, e);
        }

        [Fact]
        public void EveryPatronFamiliarReactsToHex()
        {
            (PlayerCombatant hero, _, _) = Hex("Faith's Flamekeeper", "Stoke the Heart");
            Assert.Equal(4, hero.TemporaryHp);

            (_, MonsterCombatant foe, _) = Hex("Spinner of Threads", "Nudge Fate");
            Assert.Equal(-1, foe.Bonus("ac"));

            (hero, foe, Encounter e) = Hex("The Inscribed One", "Discern Secrets");
            hero.Position = new GridPos(4, 5);
            Assert.True(e.IsFlanked(hero, foe));

            (_, foe, e) = Hex("Silence in Snow", "Clinging Ice");
            Assert.True(e.IsDifficult(foe.Position));
            Assert.False(e.IsDifficult(new GridPos(9, 5)));

            (_, foe, _) = Hex("Starless Shadow", "Shroud of Night", (_, f) => f.AddEffect(new ActiveEffect { Name = "test", End = EffectEnd.Never, Conditions = { [Condition.Dazzled] = 1 } }));
            Assert.Equal(1, foe.LingeringValue(Condition.Frightened));

            ActiveEffect slow = null;
            Hex("The Resentment", "Evil Eye", (h, f) =>
            {
                slow = new ActiveEffect { Name = "test", Source = h, End = EffectEnd.SourceTurnStart, Turns = 1, Conditions = { [Condition.Clumsy] = 1 } };
                f.AddEffect(slow);
            });
            Assert.Equal(2, slow.Turns);

            (hero, foe, _) = Hex("Wilding Steward", "Wilding Word", (h, f) => f.HiddenFrom[h] = true);
            Assert.Empty(foe.HiddenFrom);
        }

        [Fact]
        public void NudgeFateTurnsNarrowMissIntoHit()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Witch", 4, "Spinner of Threads");
                MonsterCombatant foe = Foe(4, 5);
                Encounter e = Fight(hero, foe);
                e.CastSpell(SpellList.Named("Nudge Fate"), hero);
                e.Strike(foe, hero.Strikes[0]);
                if (!e.Log.Any(l => l.StartsWith("Los się odwraca")))
                    return false;
                Assert.True(hero.Memory.LastStrike.Hit);
                Assert.False(hero.HasModifier("nudge"));
                return true;
            }, "Nudge Fate");
        }

        [Fact]
        public void DiscernSecretsGivesFreeKnowledgeOnceAMinute()
        {
            PlayerCombatant hero = Hero("Witch", 4, "The Inscribed One");
            MonsterCombatant foe = Foe(8, 5);
            Encounter e = Fight(hero, foe);
            int perception = hero.Perception;
            Spell spell = SpellList.Named("Discern Secrets");
            Assert.True(e.CastSpell(spell, hero) is { Success: true } cast, "rzucenie");
            Assert.Contains(foe, hero.Memory.Recalled);
            Assert.Equal(perception + 1, hero.Perception);
            Assert.Equal(2, hero.Actions.MainActions);
            Assert.NotNull(e.SpellTargetRefusal(spell, hero));
            // Bez podtrzymania premia znika
            for (int turn = 0; turn < 2; turn++)
            {
                e.EndTurn();
                while (e.Current != hero)
                    e.EndTurn();
            }
            Assert.Equal(perception, hero.Perception);
        }

        [Fact]
        public void NeedleOfVengeancePricksAttacker()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Witch", 4, "The Resentment", "Basic Lesson", "Lesson of Vengeance");
                MonsterCombatant foe = Foe(4, 5);
                Encounter e = Fight(hero, foe);
                Assert.True(e.CastSpell(SpellList.Named("Needle of Vengeance"), foe) is { Success: true } cast, "rzucenie");
                e.EndTurn();
                Assert.Equal(foe, e.Current);
                e.Strike(hero, foe.Strikes[0]);
                return foe.Health.CurrentHp is 5000 - 4 or 5000 - 8;
            }, "Needle of Vengeance");
        }

        [Fact]
        public void FreezingRimeMeltsNextTurn()
        {
            (PlayerCombatant hero, MonsterCombatant foe, Encounter e) = Hex("Silence in Snow", "Clinging Ice");
            GridPos icy = foe.Position;
            e.EndTurn();
            while (e.Current != hero)
                e.EndTurn();
            Assert.False(e.IsDifficult(icy));
        }
    }
}
