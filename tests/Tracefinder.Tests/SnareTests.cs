using System;
using System.Collections.Generic;
using System.Linq;
using Tracefinder.Character;
using Tracefinder.Combat;
using Tracefinder.Gameplay;
using Tracefinder.Items;
using Xunit;

namespace Tracefinder.Tests
{
    // Pułapki stawiane przez postać: każda ustawiona i uruchomiona przez wroga
    public class SnareTests
    {
        public static IEnumerable<object[]> Names => ItemCatalog.Consumables.Where(c => c.IsSnare).Select(c => new object[] { c.Name });

        private static (Encounter, PlayerCombatant, MonsterCombatant) Set(string name, params string[] feats)
        {
            PlayerCombatant hero = ItemSetup.Hero("Ranger", 12, new GridPos(5, 5), WeaponList.Longsword);
            foreach (string feat in feats.Length > 0 ? feats : ["Snare Crafting", "Lightning Snares"])
                hero.Core.Feats.Add(FeatList.ByName(feat));
            Consumable snare = ItemSetup.Item(name);
            hero.Core.AddItem(snare);
            MonsterCombatant foe = ItemSetup.Foe(9, 5, 5);
            Encounter e = ItemSetup.Begin(hero, foe);
            ActionResult set = e.SetSnare(snare, new GridPos(6, 5));
            Assert.True(set.Success, set.Message);
            Assert.Equal(0, hero.Core.CountOf(snare));
            return (e, hero, foe);
        }

        [Theory]
        [MemberData(nameof(Names))]
        public void EverySnareFiresOnFoe(string name)
        {
            ItemSetup.Eventually(() =>
            {
                (Encounter e, PlayerCombatant hero, MonsterCombatant foe) = Set(name);
                int actions = hero.Actions.MainActions;
                Assert.Equal(2, actions);
                ItemSetup.Return(e, foe);
                Assert.False(e.IsRisky(foe, new GridPos(6, 5)));
                Assert.True(e.Stride(new GridPos(6, 5)).Success);
                Hazard hazard = e.Hazards.Single();
                Assert.True(hazard.Fired, name);
                return foe.Health.CurrentHp < foe.Health.MaxHp || foe.Effects.Count > 0 || foe.IsProne || foe.LingeringValue(Condition.Sickened) > 0;
            }, name + " nic nie robi");
        }

        [Fact]
        public void PartyWalksAroundOwnSnare()
        {
            (Encounter e, PlayerCombatant hero, _) = Set("Spike Snare");
            Assert.True(e.IsRisky(hero, new GridPos(6, 5)));
            Assert.True(e.Stride(new GridPos(7, 5)).Success);
            Assert.False(e.Hazards.Single().Fired);
        }

        [Fact]
        public void SlowCraftersCannotSetSnareInFight()
        {
            PlayerCombatant hero = ItemSetup.Hero("Ranger", 5, new GridPos(5, 5), WeaponList.Longsword, "Snare Crafting");
            Assert.Equal(0, Encounter.SnareCost(hero, ItemSetup.Item("Spike Snare")));
            hero.Core.AddItem(ItemSetup.Item("Spike Snare"));
            Encounter e = ItemSetup.Begin(hero, ItemSetup.Foe(9, 5));
            Assert.False(e.SetSnare(ItemSetup.Item("Spike Snare"), new GridPos(6, 5)).Success);
            hero.Core.Feats.Add(FeatList.ByName("Snare Crafting"));
            hero.Core.Feats.Add(FeatList.ByName("Snare Genius"));
            Assert.Equal(3, Encounter.SnareCost(ItemSetup.Begin(new PlayerCombatant(hero.Core, hero.ClassStats, new GridPos(5, 5)), ItemSetup.Foe(9, 5)).Current, ItemSetup.Item("Spike Snare")));
        }

        [Fact]
        public void TripSnareSparesBigCreatures()
        {
            (Encounter e, _, _) = Set("Trip Snare");
            MonsterCombatant ogre = new(MonsterList.ByName("Ogre Warrior"), new GridPos(12, 8), "Ogr");
            Assert.True(ogre.Width > 1);
            Hazard hazard = e.Hazards.Single();
            Assert.True(e.GmAdd(MonsterList.ByName("Ogre Warrior"), Side.Enemies).Success);
            Combatant added = e.Combatants.Last(c => c.Width > 1);
            Assert.True(e.GmMove(added, new GridPos(6, 5)).Success || e.GmMove(added, new GridPos(6, 4)).Success);
            Assert.False(hazard.Fired);
        }

        [Fact]
        public void GmCanPlaceSnare()
        {
            PlayerCombatant hero = ItemSetup.Hero("Ranger", 5, new GridPos(5, 5), WeaponList.Longsword);
            Encounter e = ItemSetup.Begin(hero, ItemSetup.Foe(12, 5));
            HazardData snare = HazardList.ByName("Biting Snare");
            Assert.Equal(Check.LevelDc(4), snare.StealthDc);
            Assert.True(e.GmPlaceHazard(snare, new GridPos(6, 5), false).Success);
            Assert.True(e.Stride(new GridPos(6, 5)).Success);
            Assert.True(e.Hazards.Single().Fired);
        }
    }
}
