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
    // Magiczna amunicja załadowana i wystrzelona naprawdę
    public class AmmoTests
    {
        public static IEnumerable<object[]> Names => ItemCatalog.Consumables.Where(c => c.IsAmmo).Select(c => new object[] { c.Name });

        private static Equipment.Weapon WeaponFor(Consumable ammo) => WeaponList.All.First(w => ammo.Ammo.Fits(w) && w.IsCommon);

        private static (Encounter, PlayerCombatant, MonsterCombatant) Shoot(string name, string className = "Fighter", int level = 20, params Combatant[] others)
        {
            Consumable ammo = ItemSetup.Item(name);
            PlayerCombatant hero = ItemSetup.Hero(className, level, new GridPos(3, 5), WeaponFor(ammo));
            hero.Core.AddItem(ammo);
            MonsterCombatant foe = ItemSetup.Foe(8, 5, 1);
            Encounter e = ItemSetup.Begin(hero, [foe, .. others]);
            SpellItem spell = ammo.Ammo.Rule == "spellstrike" ? Encounter.AmmoSpells(hero, ammo).Last() : null;
            ActionResult loaded = e.LoadAmmo(ammo, hero.Core.EquippedWeapon, spell);
            Assert.True(loaded.Success, loaded.Message);
            Assert.Equal(0, hero.Core.CountOf(ammo));
            if (hero.Actions.MainActions == 0)
                ItemSetup.Return(e, hero);
            Assert.Same(ammo, hero.Core.EquippedWeapon.Ammo);
            Assert.True(e.Strike(foe, hero.Strikes.First(s => s.Carried == hero.Core.EquippedWeapon)).Success);
            Assert.Null(hero.Core.EquippedWeapon.Ammo);
            return (e, hero, foe);
        }

        [Theory]
        [MemberData(nameof(Names))]
        public void EveryAmmunitionIsSpentByOneShot(string name)
        {
            Dice.SetSeed(2);
            Shoot(name, name.StartsWith("Spellstrike") ? "Wizard" : "Fighter");
        }

        [Fact]
        public void HitsHaveTheirEffects()
        {
            void Works(string name, Func<Encounter, MonsterCombatant, bool> effect) => ItemSetup.Eventually(() =>
            {
                (Encounter e, _, MonsterCombatant foe) = Shoot(name);
                return effect(e, foe);
            }, name);

            Works("Antler Arrow", (_, f) => f.Has(Condition.Immobilized) && f.Effects.Any(x => x.Escapable && x.Dc is 10 or 15));
            Works("Vine Arrow", (_, f) => f.ModifierValue("mod") <= 0 && f.Effects.Any(x => x.Name == "Vine Arrow" && x.Escapable) && f.SpeedFeet == ItemSetup.Foe(1, 1).SpeedFeet - 10);
            Works("Beacon Shot", (_, f) => f.HasModifier("beacon"));
            Works("Slumber Arrow", (_, f) => f.Health.CurrentHp == f.Health.MaxHp && f.SpeedFeet < ItemSetup.Foe(1, 1).SpeedFeet);
            Works("Freezing Ammunition", (_, f) => f.Has(Condition.Slowed));
            Works("Terrifying Ammunition", (_, f) => f.LingeringValue(Condition.Frightened) > 0);
            Works("Corrosive Ammunition", (_, f) => f.Persistent.ContainsKey("acid"));
            Works("Viper Arrow", (e, f) => e.Combatants.Any(c => c.Name == "Viper" && c.Side == Side.Party));
            Works("Storm Arrow", (e, f) => e.Log.Any(l => l.Contains("Storm Arrow:")) && f.Effects.Count > 0);
            Works("Disintegration Bolt", (_, f) => f.Health.MaxHp - f.Health.CurrentHp > 60);
            Works("Stone Bullet", (_, f) => f.Has(Condition.Slowed) || f.Has(Condition.Petrified));
        }

        [Fact]
        public void ViperLeavesAfterMinute()
        {
            ItemSetup.Eventually(() =>
            {
                (Encounter e, PlayerCombatant hero, _) = Shoot("Viper Arrow");
                Combatant snake = e.Combatants.FirstOrDefault(c => c.Name == "Viper");
                if (snake == null)
                    return false;
                for (int i = 0; i < 11 && e.State == EncounterState.InProgress; i++)
                    ItemSetup.Return(e, hero);
                return !e.Combatants.Contains(snake);
            }, "żmija nie znika");
        }

        [Fact]
        public void AreaAmmunitionHitsNeighbours()
        {
            ItemSetup.Eventually(() =>
            {
                MonsterCombatant near = ItemSetup.Foe(9, 6, 1);
                Shoot("Greater Explosive Ammunition", others: near);
                return near.Health.CurrentHp < near.Health.MaxHp;
            }, "wybuch nie sięga sąsiada");
            ItemSetup.Eventually(() =>
            {
                MonsterCombatant behind = ItemSetup.Foe(11, 5, 1), aside = ItemSetup.Foe(11, 8, 1);
                Shoot("Penetrating Ammunition", others: [behind, aside]);
                Assert.Equal(aside.Health.MaxHp, aside.Health.CurrentHp);
                return behind.Persistent.ContainsKey("bleed");
            }, "pocisk nie przeszywa");
        }

        [Fact]
        public void SpellstrikeSpendsSlotAndCasts()
        {
            ItemSetup.Eventually(() =>
            {
                Consumable ammo = ItemSetup.Item("Spellstrike Ammunition (Type III)");
                PlayerCombatant mage = ItemSetup.Hero("Wizard", 9, new GridPos(3, 5), WeaponFor(ammo));
                mage.Core.AddItem(ammo);
                MonsterCombatant foe = ItemSetup.Foe(8, 5, 1);
                Encounter e = ItemSetup.Begin(mage, foe);
                SpellItem spell = Encounter.AmmoSpells(mage, ammo).First(s => !s.Spell.IsCantrip);
                Assert.True(spell.Rank <= 3);
                Assert.True(e.LoadAmmo(ammo, mage.Core.EquippedWeapon, spell).Success);
                e.Strike(foe, mage.Strikes.First(s => s.Carried == mage.Core.EquippedWeapon));
                return e.Log.Last(l => l.Contains(mage.Name)).Contains(spell.Spell.Name);
            }, "zaklęcie nie działa");
        }

        [Fact]
        public void WrongWeaponIsRefused()
        {
            PlayerCombatant hero = ItemSetup.Hero("Fighter", 5, new GridPos(3, 5), WeaponList.Longsword);
            Consumable ammo = ItemSetup.Item("Viper Arrow");
            hero.Core.AddItem(ammo);
            Encounter e = ItemSetup.Begin(hero, ItemSetup.Foe(8, 5));
            Assert.NotNull(e.AmmoRefusal(ammo, hero.Core.EquippedWeapon));
            Assert.NotNull(e.ItemRefusal(ammo, hero));
            Assert.Equal(1, hero.Core.CountOf(ammo));
        }
    }
}
