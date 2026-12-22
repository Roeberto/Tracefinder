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
    // Rzeczy noszone i trzymane z mocami, specjalne różdżki, jednorazowe z akcją i zwykły dobytek
    public class GadgetTests
    {
        private static readonly GridPos Center = new(5, 5);

        private static WornItem Worn(string name) => ItemCatalog.File.Worn.First(w => w.Name == name);

        private static PlayerCombatant Hero(string className = "Fighter", int level = 20, params string[] worn)
        {
            PlayerCombatant hero = ItemSetup.Hero(className, level, Center, WeaponList.Longsword);
            hero.Core.Worn.AddRange(worn.Select(Worn));
            return hero;
        }

        private static ActionResult Use(Encounter e, string action, GridPos? at = null)
        {
            CombatAction found = Encounter.ActionNamed(action);
            Assert.True(found != null, "brak akcji " + action);
            Assert.True(found.Available(e.Current), action + " niedostępne");
            return e.UseAction(found, at ?? e.Current.Position);
        }

        public static IEnumerable<object[]> Powers => ItemCatalog.File.Worn.SelectMany(w => w.Activations.Select(a => new object[] { w.Name, a.Name }))
            .Concat(ItemCatalog.Consumables.SelectMany(c => c.Activations.Select(a => new object[] { c.Name, a.Name })));

        // Każda aktywacja użyta naprawdę, z limitem albo zużyciem przedmiotu
        [Theory]
        [MemberData(nameof(Powers))]
        public void EveryActivationWorks(string item, string power)
        {
            WornItem worn = ItemCatalog.File.Worn.FirstOrDefault(w => w.Name == item);
            Consumable once = worn == null ? ItemSetup.Item(item) : null;
            ItemActivation data = (worn?.Activations ?? once.Activations).First(a => a.Name == power);
            string className = worn?.ClassName ?? (worn?.IsWand == true && !data.Effect.Traditions.Contains("arcane") ? "Druid" : "Wizard");
            Dice.SetSeed(3);
            PlayerCombatant hero = Hero(className);
            if (worn != null)
                hero.Core.Worn.Add(worn);
            else
                hero.Core.AddItem(once);
            if (data.Script == "focus")
                hero.Core.FocusSpent = 1;
            MonsterCombatant foe = data.Script == "rattle" ? new MonsterCombatant(MonsterList.All.First(m => m.Traits.Contains("undead") && m.Level == 5 && m.SizeCode == "med" && m.FightsOnLand).ToStatblock(), new GridPos(7, 5), "Trup") : ItemSetup.Foe(7, 5, 5);
            Encounter e = ItemSetup.Begin(hero, foe);
            CombatAction action = Encounter.ActionNamed($"{power} ({item})");
            Assert.True(action != null && action.Available(hero), "brak akcji");
            int log = e.Log.Count;
            GridPos at = action.Target switch { ActionTarget.Cell => new GridPos(6, 5), ActionTarget.Enemy => foe.Position, _ => hero.Position };
            ActionResult result = e.UseAction(action, at);
            Assert.True(result.Success, result.Message);
            Assert.True(e.Log.Count > log);
            if (once != null)
                Assert.Equal(0, hero.Core.CountOf(once));
            else if (data.Limit != "will")
                Assert.False(e.UseAction(action, at).Success);
        }

        [Fact]
        public void EveryWornItemDoesSomething()
        {
            Assert.All(ItemCatalog.File.Worn, w => Assert.True(w.HasPowers || w.Apex != null, w.Name));
            string[] known = ["channel", "deflect", "deflect-often", "berserker", "doubling", "doubling-all", "luck", "alch-goggles", "swim", "preserving", "delaying", "sprouting", "immolation", "urn"];
            Assert.All(ItemCatalog.File.Worn.SelectMany(w => w.Rules), r => Assert.Contains(r, known));
        }

        [Fact]
        public void HurledLavaBurnsArea()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero();
                hero.Core.AddItem(ItemSetup.Item("Frozen Lava of Ka"));
                MonsterCombatant near = ItemSetup.Foe(14, 5, 1), next = ItemSetup.Foe(15, 6, 1);
                Encounter e = ItemSetup.Begin(hero, near, next);
                Use(e, "Hurl (Frozen Lava of Ka)", new GridPos(14, 5));
                Assert.Equal(hero.Health.MaxHp, hero.Health.CurrentHp);
                return near.Health.CurrentHp < near.Health.MaxHp && next.Health.CurrentHp < next.Health.MaxHp;
            }, "lawa nie wybucha");
        }

        [Fact]
        public void SmokeHidesEveryoneInside()
        {
            PlayerCombatant hero = Hero();
            hero.Core.AddItem(ItemSetup.Item("Lesser Smoke Ball"));
            MonsterCombatant foe = ItemSetup.Foe(9, 5);
            Encounter e = ItemSetup.Begin(hero, foe);
            Assert.True(Use(e, "Smash (Lesser Smoke Ball)", hero.Position).Success);
            Assert.True(hero.Has(Condition.Concealed));
            Assert.True(e.ConcealmentDc(foe, hero) > 0);
        }

        [Fact]
        public void AnimatedCorpseFightsForParty()
        {
            PlayerCombatant hero = Hero();
            hero.Core.AddItem(ItemSetup.Item("Dust of Corpse Animation"));
            Encounter e = ItemSetup.Begin(hero, ItemSetup.Foe(9, 5));
            Assert.True(Use(e, "Animate (Dust of Corpse Animation)", new GridPos(6, 5)).Success);
            Assert.Equal(2, e.Combatants.Count(c => c.Side == Side.Party));
        }

        [Fact]
        public void FumesPoisonThoseInside()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero();
                hero.Core.AddItem(ItemSetup.Item("Brimstone Fumes"));
                MonsterCombatant foe = ItemSetup.Foe(7, 5, 5);
                Encounter e = ItemSetup.Begin(hero, foe);
                Use(e, "Uncork (Brimstone Fumes)", foe.Position);
                return foe.Afflictions.Count == 1 && foe.Has(Condition.Enfeebled);
            }, "opary nie trują");
        }

        [Fact]
        public void EnergyCharmResists()
        {
            PlayerCombatant hero = Hero(worn: ["Charm of Fire Resistance"]);
            int bare = Hero().Resistance("fire");
            Assert.Equal(Math.Max(bare, 5), hero.Resistance("fire"));
        }

        [Fact]
        public void CloakPenaltyCountsBesideBonuses()
        {
            PlayerCombatant hero = Hero();
            int stealth = hero.SkillBonus(SkillName.Stealth), diplomacy = hero.SkillBonus(SkillName.Diplomacy);
            hero.Core.Worn.Add(Worn("Clandestine Cloak"));
            Assert.Equal(stealth + 1, hero.SkillBonus(SkillName.Stealth));
            Assert.Equal(diplomacy - 1, hero.SkillBonus(SkillName.Diplomacy));
        }

        [Fact]
        public void DoublingRingsCopyRunes()
        {
            PlayerCombatant hero = Hero(worn: ["Greater Doubling Rings"]);
            CarriedWeapon main = hero.Core.EquippedWeapon, off = new(WeaponList.Named("Shortsword"));
            main.PotencyRune = 2;
            main.StrikingRune = 1;
            main.PropertyRunes.Add(ItemCatalog.FindRune("Flaming"));
            hero.Core.Inventory.Add(off);
            hero.Core.OffHandWeapon = off;
            Assert.Contains(hero.Strikes, s => s.Carried == off);
            Assert.Equal((2, 1), (off.EffectivePotency, off.EffectiveStriking));
            Assert.Contains(off.ActiveRunes, r => r.Name == "Flaming");
            hero.Core.Worn.Clear();
            Assert.NotEmpty(hero.Strikes);
            Assert.Equal((0, 0), (off.EffectivePotency, off.EffectiveStriking));
        }

        [Fact]
        public void BracersTurnMissedArrow()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero(level: 5, worn: ["Bracers of Missile Deflection"]);
                MonsterCombatant archer = new(MonsterList.All.First(m => m.Level == 5 && m.ToStatblock().Strikes.Any(s => s.Weapon.Kind == WeaponKind.Ranged)).ToStatblock(), new GridPos(12, 5), "Łucznik");
                Encounter e = ItemSetup.Begin(hero, archer);
                ItemSetup.Return(e, archer);
                e.Strike(hero, archer.Strikes.First(s => s.Weapon.Kind == WeaponKind.Ranged));
                return e.Log.Any(l => l.Contains("Bracers of Missile Deflection")) && hero.Core.UsedToday("Bracers of Missile Deflection") == 1;
            }, "karwasze nie działają");
        }

        [Fact]
        public void BearCloakGivesNaturalWeaponsInRage()
        {
            PlayerCombatant hero = ItemSetup.Hero("Barbarian", 12, Center, null, "Giant Instinct");
            hero.Core.Worn.Add(Worn("Berserker's Cloak"));
            Encounter e = ItemSetup.Begin(hero, ItemSetup.Foe(6, 5));
            Assert.Equal(hero.IsRaging, hero.Strikes.Any(s => s.Name == "Szczęki niedźwiedzia"));
            if (!hero.IsRaging)
                Assert.True(e.UseAction(Encounter.ActionNamed("Rage")).Success);
            StrikeOption jaws = ItemSetup.StrikeOf(hero, "Szczęki niedźwiedzia");
            Assert.Equal((1, 1), (jaws.Wraps.PotencyRune, jaws.Wraps.StrikingRune));
            Assert.Contains(hero.Strikes, s => s.Name == "Pazury niedźwiedzia");
        }

        [Fact]
        public void DelayingStoneStopsDeathOnce()
        {
            PlayerCombatant hero = Hero(worn: ["Aeon Stone (Delaying)"]);
            PlayerCombatant friend = ItemSetup.Hero("Fighter", 20, new GridPos(2, 2), WeaponList.Longsword);
            Encounter e = ItemSetup.Begin(hero, ItemSetup.Foe(18, 12), friend);
            hero.Health.Restore(0, hero.Health.DyingLimit, 0, 0);
            Assert.True(hero.Health.IsDead);
            e.EndTurn();
            Assert.Contains(e.Log, l => l.Contains("powstrzymuje śmierć"));
            Assert.True(hero.Core.Goods.ContainsKey("Aeon Stone (Consumed)"));
            Assert.DoesNotContain(hero.Core.Worn, w => w.Follows("delaying"));
        }

        [Fact]
        public void AntimagicStopsSpells()
        {
            PlayerCombatant hero = Hero("Wizard");
            hero.Core.AddItem(ItemSetup.Item("Antimagic Oil"));
            Encounter e = ItemSetup.Begin(hero, ItemSetup.Foe(9, 5));
            Assert.True(e.UseItem(ItemSetup.Item("Antimagic Oil"), hero).Success);
            hero.Core.AddItem(ItemSetup.Item("Frozen Lava"));
            Assert.True(Use(e, "Hurl (Frozen Lava)", hero.Position).Success);
            Assert.Equal(hero.Health.MaxHp, hero.Health.CurrentHp);
        }

        [Fact]
        public void SilverSalveMarksStrikes()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero();
                hero.Core.AddItem(ItemSetup.Item("Silver Salve"));
                Statblock wolf = MonsterList.ByName("Werewolf");
                MonsterCombatant foe = new(wolf, new GridPos(6, 5), "Wilkołak");
                int weakness = foe.TagWeakness(["silver"]);
                Assert.True(weakness > 0);
                Encounter e = ItemSetup.Begin(hero, foe);
                e.UseItem(ItemSetup.Item("Silver Salve"), hero);
                Assert.True(hero.HasModifier("tag"));
                return e.Strike(foe, hero.Strikes[0]).Success && foe.Health.CurrentHp < foe.Health.MaxHp;
            }, "srebrna maść");
        }

        [Fact]
        public void ShardsFlyEachTurn()
        {
            PlayerCombatant hero = Hero("Wizard", worn: ["Wand of Shardstorm (ranga 5)"]);
            MonsterCombatant foe = ItemSetup.Foe(10, 5, 14);
            Encounter e = ItemSetup.Begin(hero, foe);
            Assert.True(Use(e, "Force Barrage, 1 akcja (Wand of Shardstorm (ranga 5))", foe.Position).Success);
            int before = foe.Health.CurrentHp;
            Assert.True(before < foe.Health.MaxHp);
            ItemSetup.Return(e, hero);
            Assert.True(foe.Health.CurrentHp < before);
            Assert.False(e.UseAction(Encounter.ActionNamed("Force Barrage, 3 akcje (Wand of Shardstorm (ranga 5))"), foe.Position).Success);
        }

        [Fact]
        public void WideningWandEnlargesArea()
        {
            Spell fireball = SpellList.Find("spell:fireball");
            SpellItem wand = SpellItem.Parse(new SpellItem(fireball, 3, true).Key);
            Assert.True(wand.Widened);
            PlayerCombatant hero = Hero("Wizard");
            hero.Core.Wands.Add(wand.Key);
            MonsterCombatant edge = ItemSetup.Foe(16, 5, 14);
            Encounter e = ItemSetup.Begin(hero, edge);
            GridPos point = new(11, 5);
            int plain = e.SpellCells(fireball, point, 3, 2).Count;
            Assert.True(e.AsWidened(true, () => e.SpellCells(fireball, point, 3, 2)).Count > plain);
            Assert.True(e.CastFromItem(wand, true, point).Success);
            Assert.Equal(0, hero.Actions.MainActions);
            Assert.Contains(e.Log, l => l.Contains(edge.Name));
            Assert.False(SpellItem.CanWiden(SpellList.Find("spell:web")));
        }

        [Fact]
        public void NetTanglesAndCanBeEscaped()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero(worn: ["Net"]);
                MonsterCombatant foe = ItemSetup.Foe(8, 5);
                Encounter e = ItemSetup.Begin(hero, foe);
                int speed = foe.SpeedFeet;
                Use(e, "Throw Net (Net)", foe.Position);
                Assert.Equal(foe.Health.MaxHp, foe.Health.CurrentHp);
                return foe.Has(Condition.OffGuard) && foe.SpeedFeet == speed - 10 && foe.Effects.Any(x => x.Name == "Net" && x.Escapable);
            }, "sieć");
        }

        [Fact]
        public void FocusItemNeedsItsClass()
        {
            CharacterCore fighter = Hero().Core;
            Assert.NotNull(Shop.WornRefusal(fighter, Worn("Helm Of Zeal")));
            Assert.Null(Shop.WornRefusal(Hero("Champion").Core, Worn("Helm Of Zeal")));
        }

        [Fact]
        public void HeldThingsDoNotUseInvestment()
        {
            CharacterCore core = Hero("Wizard").Core;
            core.Worn.AddRange(ItemCatalog.File.Worn.Where(w => w.IsInvested).Take(CharacterCore.MaxWornItems));
            Assert.NotNull(Shop.WornRefusal(core, ItemCatalog.File.Worn.Last(w => w.Slot == "worn")));
            Assert.Null(Shop.WornRefusal(core, Worn("Net")));
        }

        [Fact]
        public void GoodsAreBoughtSoldAndSaved()
        {
            CharacterCore core = Hero().Core;
            core.Silver = 10000;
            GoodsItem rope = ItemCatalog.FindGoods("Rope"), ruby = ItemCatalog.FindGoods("Ruby, large");
            Assert.True(Shop.BuyGoods(core, rope));
            Assert.Equal(10000 - rope.PriceSp, core.Silver);
            core.Goods[ruby.Name] = 1;
            int before = core.Silver;
            Assert.True(Shop.SellGoods(core, ruby));
            Assert.Equal(before + ruby.PriceSp, core.Silver);
            Assert.False(Shop.SellGoods(core, ruby));
            CharacterCore loaded = CharacterRepository.FromSave(CharacterRepository.ToSave(core));
            Assert.Equal(1, loaded.Goods[rope.Name]);
            Assert.False(Shop.BuyGoods(core, ItemCatalog.FindGoods("Mirror of Sorshen")));
        }

        [Fact]
        public void OilFlaskMayFailToIgnite()
        {
            bool lit = false, dark = false;
            for (int seed = 0; seed < 200 && !(lit && dark); seed++)
            {
                Dice.SetSeed(seed);
                PlayerCombatant hero = Hero();
                Consumable oil = ItemSetup.Item("Oil (1 pint)");
                hero.Core.AddItem(oil);
                MonsterCombatant foe = ItemSetup.Foe(8, 5);
                Encounter e = ItemSetup.Begin(hero, foe);
                e.ThrowBomb(oil, foe);
                lit |= foe.Health.CurrentHp < foe.Health.MaxHp;
                dark |= e.Log.Any(l => l.Contains("się nie zapala")) && foe.Health.CurrentHp == foe.Health.MaxHp;
            }
            Assert.True(lit && dark);
        }
    }
}
