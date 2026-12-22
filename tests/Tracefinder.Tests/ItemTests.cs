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
    // Wspólne przygotowanie walk do testów przedmiotów
    public static class ItemSetup
    {
        public static PlayerCombatant Hero(string className, int level, GridPos at, Equipment.Weapon weapon = null, params string[] options)
        {
            ClassStats cls = ClassList.ByName(className);
            CharacterCore core = new()
            {
                Name = className, ClassID = className, Level = level, Ancestry = AncestryList.ByName("Human"), SelectedKeyAbility = cls.KeyAbilityOptions[0],
                Strength = 18, Dexterity = 18, Constitution = 16, Intelligence = 16, Wisdom = 16, Charisma = 16
            };
            foreach (string feat in options.Where(o => FeatList.ByName(o) != null))
                core.Feats.Add(FeatList.ByName(feat));
            for (int i = 0; i < 80; i++)
            {
                BuildChoice open = LevelUp.OpenChoices(core, cls).FirstOrDefault(c => core.Build(cls).OptionsFor(c).Any());
                if (open == null)
                    break;
                List<OptionValue> values = core.Build(cls).OptionsFor(open);
                OptionValue value = values.FirstOrDefault(v => options.Contains(v.Label)) ?? values[0];
                if (!LevelUp.Choose(core, cls, open, value.Value))
                    break;
            }
            if (weapon != null)
            {
                core.EquippedWeapon = new CarriedWeapon(weapon);
                core.Inventory.Add(core.EquippedWeapon);
            }
            core.InitializeHealth(cls);
            return new PlayerCombatant(core, cls, at);
        }

        public static MonsterCombatant Foe(int x, int y, int level = 1, int hp = 5000, MonsterFamily kind = null, string name = "Bandyta")
        {
            MonsterCombatant foe = new(MonsterFactory.Create(kind ?? MonsterFactory.Bandit, level), new GridPos(x, y), name);
            foe.Health.SetMaxHp(hp);
            foe.Health.SetToMaxHp();
            return foe;
        }

        public static Encounter Begin(Combatant first, params Combatant[] others)
        {
            Encounter e = new(new BattleGrid(20, 14), new[] { first }.Concat(others).ToArray());
            e.Start();
            Return(e, first);
            return e;
        }

        public static void Return(Encounter e, Combatant unit)
        {
            if (e.Current == unit)
                e.EndTurn();
            for (int i = 0; i < 60 && e.Current != unit; i++)
                e.EndTurn();
            Assert.Same(unit, e.Current);
        }

        public static void Eventually(Func<bool> attempt, string what)
        {
            for (int seed = 0; seed < 200; seed++)
            {
                Dice.SetSeed(seed);
                if (attempt())
                    return;
            }
            Assert.Fail(what);
        }

        public static Consumable Item(string name) => ItemCatalog.Find(name) ?? throw new ArgumentException(name);

        public static StrikeOption StrikeOf(PlayerCombatant hero, string name) => hero.Strikes.First(s => s.Name == name);
    }

    // Każdy przedmiot z katalogu użyty naprawdę
    public class ItemCatalogTests
    {
        public static IEnumerable<object[]> Kinds => ItemCatalog.Consumables.Where(c => c.IsTaken || c.IsBomb || c.IsPoison).Select(c => c.Kind).Distinct().Select(k => new object[] { k });

        [Theory]
        [MemberData(nameof(Kinds))]
        public void EveryConsumableOfKindWorks(string kind)
        {
            foreach (Consumable item in ItemCatalog.Consumables.Where(c => c.Kind == kind))
            {
                Dice.SetSeed(7);
                PlayerCombatant hero = ItemSetup.Hero("Fighter", 5, new GridPos(5, 5), WeaponList.Longsword);
                MonsterCombatant foe = ItemSetup.Foe(7, 5, 1, 5000, item.Bomb?.OnlyUndead > 0 ? MonsterFactory.Ghoul : MonsterFactory.Bandit);
                if (item.Bomb?.OnlyTrait is string trait)
                    foe = new MonsterCombatant(MonsterList.StatblockOf(MonsterList.All.First(m => m.Traits.Contains(trait))), new GridPos(7, 5), trait);
                PlayerCombatant ally = ItemSetup.Hero("Fighter", 5, new GridPos(5, 6), WeaponList.Longsword);
                Encounter e = ItemSetup.Begin(hero, foe, ally);
                hero.Core.AddItem(item);
                hero.Health.TakeDamage(30);
                hero.SetLingering(Condition.Frightened, 1);
                foreach (Condition condition in new[] { Condition.Stupefied, Condition.Clumsy, Condition.Enfeebled, Condition.Confused, Condition.Sickened })
                    Give(ally, condition);
                ally.Health.TakeDamage(30);
                string before = State(ally);
                ActionResult result = item.IsBomb ? e.ThrowBomb(item, foe) : item.IsPoison ? e.ApplyPoison(item, hero.Core.EquippedWeapon) : e.UseItem(item, ally);
                Assert.True(result.Success, $"{item.Name}: {result.Message}");
                Assert.Equal(0, hero.Core.CountOf(item));
                if (!item.IsBomb && !item.IsPoison && !item.Effect.Cures.Any())
                    Assert.True(before != State(ally), $"{item.Name} nic nie zmienia: {result.Message}");
            }
        }

        private static void Give(Combatant unit, Condition condition)
        {
            ActiveEffect effect = new() { Name = condition.ToString(), Source = unit };
            effect.Conditions[condition] = 1;
            unit.AddEffect(effect);
        }

        private static string State(Combatant unit) => $"{unit.Health.CurrentHp}/{unit.TemporaryHp}/{unit.Effects.Count}/{string.Join(",", unit.Effects.Select(e => e.Name))}";

        [Fact]
        public void CatalogIsComplete()
        {
            Assert.Equal(97, WeaponList.All.Count);
            Assert.Equal(WeaponList.All.Count, WeaponList.All.Select(w => w.Name).Distinct().Count());
            Assert.Equal(77, ItemCatalog.File.Runes.Count);
            Assert.All(ItemCatalog.Consumables, c => Assert.True(c.IsBomb || c.IsPoison || c.IsAmmo || c.IsSnare || c.IsActivated || c.Effect != null, c.Name));
            foreach (string kind in new[] { "potency", "striking", "armor-potency", "resilient" })
                Assert.All(Enumerable.Range(1, 3), v => Assert.NotNull(ItemCatalog.FundamentalRune(kind, v)));
            Assert.All(ItemCatalog.File.Worn, w => Assert.True(w.HasPowers || w.Apex != null, w.Name));
        }

        [Fact]
        public void EveryWeaponStrikes()
        {
            foreach (Equipment.Weapon weapon in WeaponList.All)
            {
                Dice.SetSeed(3);
                PlayerCombatant hero = ItemSetup.Hero("Fighter", 5, new GridPos(5, 5), weapon);
                MonsterCombatant foe = ItemSetup.Foe(6, 5);
                Encounter e = ItemSetup.Begin(hero, foe);
                ActionResult result = e.Strike(foe, ItemSetup.StrikeOf(hero, weapon.Name));
                Assert.True(result.Success, $"{weapon.Name}: {result.Message}");
            }
        }

        [Fact]
        public void EveryWeaponPropertyRuneFitsSomethingAndIsUsed()
        {
            foreach (Rune rune in ItemCatalog.File.Runes.Where(r => r.Kind == "weapon"))
            {
                Equipment.Weapon weapon = WeaponList.All.FirstOrDefault(w => Shop.PropertyRefusal(new CarriedWeapon(w) { PotencyRune = 1 }, rune) == null);
                Assert.True(weapon != null, rune.Name);
                ItemSetup.Eventually(() =>
                {
                    PlayerCombatant hero = ItemSetup.Hero("Fighter", 10, new GridPos(5, 5), weapon);
                    hero.Core.EquippedWeapon.PotencyRune = 1;
                    hero.Core.EquippedWeapon.PropertyRunes.Add(rune);
                    MonsterCombatant foe = ItemSetup.Foe(6, 5, 1, 5000, MonsterFactory.Ghoul);
                    Encounter e = ItemSetup.Begin(hero, foe, ItemSetup.Foe(7, 5));
                    ActionResult result = e.Strike(foe, ItemSetup.StrikeOf(hero, weapon.Name));
                    Assert.True(result.Success, result.Message);
                    return result.Message.Contains("krytyczny sukces");
                }, rune.Name);
            }
        }
    }

    public class AlchemyTests
    {
        [Fact]
        public void SplashHitsNeighboursAlsoOnMiss()
        {
            Consumable bomb = ItemSetup.Item("Lesser Frost Vial");
            bool hit = false;
            bool missed = false;
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = ItemSetup.Hero("Fighter", 1, new GridPos(5, 5));
                MonsterCombatant foe = ItemSetup.Foe(8, 5);
                MonsterCombatant near = ItemSetup.Foe(9, 5, name: "Obok");
                MonsterCombatant far = ItemSetup.Foe(11, 5, name: "Dalej");
                Encounter e = ItemSetup.Begin(hero, foe, near, far);
                hero.Core.AddItem(bomb);
                string text = e.ThrowBomb(bomb, foe).Message;
                Assert.Equal(1, hero.Actions.MainActions);
                Assert.Equal(5000, far.Health.CurrentHp);
                if (text.Contains("krytyczna porażka"))
                {
                    Assert.Equal(5000, near.Health.CurrentHp);
                    Assert.Equal(5000, foe.Health.CurrentHp);
                    return false;
                }
                Assert.Equal(4999, near.Health.CurrentHp);
                if (text.Contains("porażka"))
                {
                    Assert.Equal(4999, foe.Health.CurrentHp);
                    missed = true;
                }
                else
                {
                    Assert.True(foe.Health.CurrentHp <= 4998);
                    Assert.Contains(foe.Effects, x => x.Name == bomb.Name);
                    hit = true;
                }
                return hit && missed;
            }, "rozbryzg");
        }

        [Fact]
        public void BomberSparesAlliesAndQuickBomberSavesAction()
        {
            for (int seed = 0; seed < 25; seed++)
            {
                Dice.SetSeed(seed);
                PlayerCombatant hero = ItemSetup.Hero("Alchemist", 5, new GridPos(5, 5), null, "Bomber", "Quick Bomber");
                Assert.True(hero.Knows("Bomber"));
                PlayerCombatant ally = ItemSetup.Hero("Fighter", 5, new GridPos(9, 5), WeaponList.Longsword);
                MonsterCombatant foe = ItemSetup.Foe(8, 5);
                Encounter e = ItemSetup.Begin(hero, foe, ally);
                Assert.True(e.ThrowVial(foe, "fire").Success);
                Assert.Equal(2, hero.Actions.MainActions);
                Assert.Equal(ally.Health.MaxHp, ally.Health.CurrentHp);
            }
        }

        [Fact]
        public void OnlyAlchemistThrowsVialsAndOnlyBomberChangesThem()
        {
            PlayerCombatant fighter = ItemSetup.Hero("Fighter", 1, new GridPos(5, 5));
            MonsterCombatant foe = ItemSetup.Foe(7, 5);
            Assert.False(ItemSetup.Begin(fighter, foe).ThrowVial(foe).Success);
            PlayerCombatant healer = ItemSetup.Hero("Alchemist", 1, new GridPos(5, 5), null, "Chirurgeon");
            Encounter e = ItemSetup.Begin(healer, ItemSetup.Foe(7, 5));
            Assert.False(e.ThrowVial(e.UnitAt(new GridPos(7, 5)), "cold").Success);
            healer.Health.TakeDamage(10);
            int before = healer.Health.CurrentHp;
            Assert.True(e.UseAction(Encounter.ActionNamed("Healing Vial"), healer.Position).Success);
            Assert.True(healer.Health.CurrentHp > before);
            Assert.False(e.UseAction(Encounter.ActionNamed("Healing Vial"), healer.Position).Success);
        }

        [Fact]
        public void QuickAlchemyUsesVialsUntilRest()
        {
            PlayerCombatant hero = ItemSetup.Hero("Alchemist", 1, new GridPos(5, 5), null, "Bomber");
            Encounter e = ItemSetup.Begin(hero, ItemSetup.Foe(15, 5));
            Consumable elixir = ItemSetup.Item("Minor Elixir of Life");
            int vials = Alchemy.VialsLeft(hero.Core);
            Assert.Equal(2 + hero.Core.AbilityModifier(AbilityScore.Intelligence), vials);
            Assert.False(e.QuickAlchemy(ItemSetup.Item("Major Elixir of Life")).Success);
            for (int i = 0; i < vials; i++)
            {
                if (hero.Actions.MainActions == 0)
                    ItemSetup.Return(e, hero);
                Assert.True(e.QuickAlchemy(elixir).Success);
            }
            ItemSetup.Return(e, hero);
            Assert.False(e.QuickAlchemy(elixir).Success);
            Assert.Equal(vials, hero.Core.CountOf(elixir));
            hero.Core.Rest();
            Assert.Equal(vials, Alchemy.VialsLeft(hero.Core));
            Assert.Equal(4 + hero.Core.AbilityModifier(AbilityScore.Intelligence), hero.Core.Infused.Values.Sum());
            hero.Core.Rest();
            Assert.Equal(4 + hero.Core.AbilityModifier(AbilityScore.Intelligence), hero.Core.Infused.Values.Sum());
        }

        [Fact]
        public void NewMutagenReplacesOldAndGivesClaws()
        {
            PlayerCombatant hero = ItemSetup.Hero("Fighter", 3, new GridPos(5, 5));
            MonsterCombatant foe = ItemSetup.Foe(6, 5);
            Encounter e = ItemSetup.Begin(hero, foe);
            Consumable bestial = ItemSetup.Item("Lesser Bestial Mutagen");
            Consumable jaws = ItemSetup.Item("Lesser Juggernaut Mutagen");
            hero.Core.AddItem(bestial);
            hero.Core.AddItem(jaws);
            int reflex = hero.SaveBonus(SaveType.Reflex);
            Assert.True(e.UseItem(bestial).Success);
            Assert.Equal(reflex - 2, hero.SaveBonus(SaveType.Reflex));
            Assert.All(bestial.Attacks, a => Assert.Contains(hero.Strikes, s => s.Weapon == a));
            Assert.True(e.Strike(foe, hero.Strikes.First(s => s.Weapon == bestial.Attacks[0])).Success);
            Assert.True(e.UseItem(jaws).Success);
            Assert.Equal(reflex, hero.SaveBonus(SaveType.Reflex));
            Assert.DoesNotContain(hero.Strikes, s => bestial.Attacks.Contains(s.Weapon));
        }

        [Fact]
        public void PoisonMovesThroughStagesAndEnds()
        {
            Consumable venom = ItemSetup.Item("Giant Centipede Venom");
            bool worsened = false;
            bool ended = false;
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = ItemSetup.Hero("Fighter", 5, new GridPos(5, 5), WeaponList.Rapier);
                MonsterCombatant foe = ItemSetup.Foe(6, 5);
                Encounter e = ItemSetup.Begin(hero, foe);
                hero.Core.AddItem(venom);
                CarriedWeapon blade = hero.Core.EquippedWeapon;
                Assert.True(e.ApplyPoison(venom, blade).Success);
                Assert.Equal(1, hero.Actions.MainActions);
                string text = e.Strike(foe, ItemSetup.StrikeOf(hero, "Rapier")).Message;
                Assert.Equal(text.Contains(", porażka"), blade.Poison != null);
                if (foe.Afflictions.Count == 0)
                    return false;
                Affliction poison = foe.Afflictions[0];
                int first = poison.Stage;
                for (int i = 0; i < 8 && foe.Afflictions.Count > 0; i++)
                {
                    ItemSetup.Return(e, hero);
                    worsened |= poison.Stage > first;
                }
                Assert.Empty(foe.Afflictions);
                Assert.DoesNotContain(foe.Effects, x => x.Name.StartsWith(venom.Name));
                ended = true;
                return worsened && ended;
            }, "etapy trucizny");
        }

        [Fact]
        public void PoisonIgnoresUndeadAndNeedsEdge()
        {
            Consumable venom = ItemSetup.Item("Black Adder Venom");
            PlayerCombatant hero = ItemSetup.Hero("Fighter", 5, new GridPos(5, 5), WeaponList.Warhammer);
            Encounter e = ItemSetup.Begin(hero, ItemSetup.Foe(6, 5));
            hero.Core.AddItem(venom);
            Assert.False(e.ApplyPoison(venom, hero.Core.EquippedWeapon).Success);
            Assert.Equal(1, hero.Core.CountOf(venom));
            for (int seed = 0; seed < 40; seed++)
            {
                Dice.SetSeed(seed);
                hero = ItemSetup.Hero("Fighter", 5, new GridPos(5, 5), WeaponList.Rapier);
                MonsterCombatant bones = ItemSetup.Foe(6, 5, 1, 5000, MonsterFactory.Ghoul);
                e = ItemSetup.Begin(hero, bones);
                hero.Core.EquippedWeapon.Poison = venom;
                hero.Core.EquippedWeapon.PoisonDc = 60;
                e.Strike(bones, ItemSetup.StrikeOf(hero, "Rapier"));
                Assert.Empty(bones.Afflictions);
            }
        }

        [Fact]
        public void EnergyBreathBurnsConeAndNeedsTime()
        {
            Dice.SetSeed(1);
            Consumable potion = ItemSetup.Item("Lesser Energy Breath Potion (Fire)");
            PlayerCombatant hero = ItemSetup.Hero("Fighter", 7, new GridPos(5, 5));
            MonsterCombatant foe = ItemSetup.Foe(7, 5);
            Encounter e = ItemSetup.Begin(hero, foe);
            CombatAction breath = Encounter.ActionNamed("Energy Breath");
            Assert.DoesNotContain(breath, e.KnownActions(hero));
            hero.Core.AddItem(potion);
            Assert.True(e.UseItem(potion).Success);
            ActionResult result = e.UseAction(breath, foe.Position);
            Assert.True(result.Success, result.Message);
            Assert.Contains("Bandyta", result.Message);
            Assert.False(e.UseAction(breath, foe.Position).Success);
        }
    }

    public class GearTests
    {
        [Fact]
        public void HealingPotionRaisesFallenAllyNextToHero()
        {
            PlayerCombatant hero = ItemSetup.Hero("Fighter", 1, new GridPos(5, 5));
            PlayerCombatant ally = ItemSetup.Hero("Fighter", 1, new GridPos(6, 5));
            PlayerCombatant distant = ItemSetup.Hero("Fighter", 1, new GridPos(9, 9));
            Encounter e = ItemSetup.Begin(hero, ally, distant, ItemSetup.Foe(15, 5));
            Consumable potion = ShopCatalog.Potions[0];
            hero.Core.AddItem(potion, 2);
            ally.Health.TakeDamage(ally.Health.CurrentHp);
            Assert.True(ally.IsOut);
            Assert.False(e.UseItem(potion, distant).Success);
            Assert.False(e.UseItem(potion, e.Combatants.First(c => c.Side == Side.Enemies)).Success);
            Assert.True(e.UseItem(potion, ally).Success);
            Assert.False(ally.IsOut);
            Assert.Equal(1, hero.Core.CountOf(potion));
        }

        [Fact]
        public void DoubleSliceKeepsPenaltyAndNeedsTwoWeapons()
        {
            PlayerCombatant hero = ItemSetup.Hero("Fighter", 4, new GridPos(5, 5), WeaponList.Longsword, "Double Slice", "Twin Parry");
            CarriedWeapon dagger = new(WeaponList.Dagger);
            hero.Core.Inventory.Add(dagger);
            MonsterCombatant foe = ItemSetup.Foe(6, 5);
            Encounter e = ItemSetup.Begin(hero, foe);
            CombatAction slice = Encounter.ActionNamed("Double Slice");
            Assert.Contains("dwie bronie", e.UseAction(slice, foe.Position).Message);
            Assert.True(e.EquipOffHand(dagger).Success);
            Assert.False(hero.Core.HasFreeHand);
            ActionResult result = e.UseAction(slice, foe.Position);
            Assert.True(result.Success, result.Message);
            Assert.Contains("(Longsword)", result.Message);
            Assert.Contains("(Dagger)", result.Message);
            Assert.Equal(2, hero.Actions.AttacksThisTurn);
            int sword = hero.AttackBonus(ItemSetup.StrikeOf(hero, "Longsword"), false);
            int knife = hero.AttackBonus(ItemSetup.StrikeOf(hero, "Dagger"), false);
            Assert.Contains($"+ {sword} =", result.Message);
            Assert.Contains($"+ {knife} =", result.Message.Split("(Dagger)")[1]);
            ItemSetup.Return(e, hero);
            int armor = hero.ArmorClass;
            Assert.True(e.UseAction(Encounter.ActionNamed("Twin Parry")).Success);
            Assert.Equal(armor + 1, hero.ArmorClass);
            hero.Core.Wield(new CarriedWeapon(WeaponList.Longbow));
            Assert.Null(hero.Core.OffHandWeapon);
        }

        [Fact]
        public void HandsDecideAboutShieldAndTwoHandedGrip()
        {
            CharacterCore core = GameSession.ExampleCharacter();
            core.HasShield = true;
            core.Wield(new CarriedWeapon(WeaponList.Longsword));
            Assert.True(core.ShieldInHand);
            Assert.False(core.HasFreeHand);
            core.Wield(new CarriedWeapon(WeaponList.Longbow));
            Assert.False(core.ShieldInHand);
            core.Wield(new CarriedWeapon(WeaponList.Named("Bastard Sword")));
            core.ShieldStowed = true;
            Assert.False(core.ShieldInHand);
            Assert.True(core.HasFreeHand);
        }

        [Fact]
        public void HandwrapsRunesWorkOnFists()
        {
            PlayerCombatant hero = ItemSetup.Hero("Monk", 5, new GridPos(5, 5));
            int plain = hero.AttackBonus(hero.Strikes[0], false);
            hero.Core.Handwraps = new CarriedWeapon(WeaponList.Handwraps) { PotencyRune = 1, StrikingRune = 1 };
            Assert.Equal(plain + 1, hero.AttackBonus(hero.Strikes[0], false));
            hero.Core.EquippedWeapon = new CarriedWeapon(WeaponList.Longsword);
            Assert.Null(ItemSetup.StrikeOf(hero, "Longsword").Wraps);
        }

        [Fact]
        public void ArmorRunesRaiseArmorAndSaves()
        {
            CharacterCore core = GameSession.ExampleCharacter();
            ClassStats cls = ClassList.ByName(core.ClassID);
            core.Level = 20;
            core.Silver = 10_000_000;
            Assert.True(Shop.BuyArmor(core, ShopCatalog.Armors.First(a => a.Name == "Chain Shirt")));
            int armor = core.ComputeMaxAc(cls);
            int will = core.ComputeWill(cls);
            Assert.False(Shop.BuyResilient(core));
            for (int i = 0; i < 3; i++)
            {
                Assert.True(Shop.BuyArmorPotency(core));
                Assert.True(Shop.BuyResilient(core));
            }
            Assert.False(Shop.BuyArmorPotency(core));
            Assert.Equal(armor + 3, core.ComputeMaxAc(cls));
            Assert.Equal(will + 3, core.ComputeWill(cls));
            Assert.True(Shop.BuyArmorProperty(core, ItemCatalog.FindRune("Fire-Resistant")));
            Assert.Equal(5, new PlayerCombatant(core, cls, new GridPos(1, 1)).Resistance("fire"));
            int before = core.Silver;
            Assert.True(Shop.BuyArmorProperty(core, ItemCatalog.FindRune("Greater Fire-Resistant")));
            Assert.Equal(before - 16500 + 4200, core.Silver);
            Assert.Single(core.EquippedArmorRunes.Properties);
        }

        [Fact]
        public void WeaponRunesCostDifferenceAndNeedRoom()
        {
            CharacterCore core = GameSession.ExampleCharacter();
            core.Level = 20;
            core.Silver = 10_000_000;
            CarriedWeapon weapon = core.EquippedWeapon;
            Rune flaming = ItemCatalog.FindRune("Flaming");
            Assert.False(Shop.BuyPropertyRune(core, weapon, flaming));
            Assert.True(Shop.BuyPotencyRune(core, weapon));
            int before = core.Silver;
            Assert.True(Shop.BuyPotencyRune(core, weapon));
            Assert.Equal(9350 - 350, before - core.Silver);
            Assert.True(Shop.BuyStrikingRune(core, weapon));
            Assert.True(Shop.BuyPropertyRune(core, weapon, flaming));
            Assert.True(Shop.BuyPropertyRune(core, weapon, ItemCatalog.FindRune("Frost")));
            Assert.False(Shop.BuyPropertyRune(core, weapon, ItemCatalog.FindRune("Shock")));
            CarriedWeapon next = new(WeaponList.Rapier);
            core.Inventory.Add(next);
            Assert.True(Shop.TransferRunes(core, weapon, next));
            Assert.Equal((2, 1, 2), (next.PotencyRune, next.StrikingRune, next.PropertyRunes.Count));
            Assert.Equal((0, 0, 0), (weapon.PotencyRune, weapon.StrikingRune, weapon.PropertyRunes.Count));
        }

        [Fact]
        public void WornItemsGiveBestBonusAndOneApex()
        {
            CharacterCore core = GameSession.ExampleCharacter();
            ClassStats cls = ClassList.ByName(core.ClassID);
            core.Level = 20;
            core.Silver = 100_000_000;
            List<WornItem> apex = ItemCatalog.File.Worn.Where(w => w.Apex != null && w.IsCommon).ToList();
            AbilityScore raised = apex[0].Apex.Value;
            int modifier = core.AbilityModifier(raised);
            Assert.True(Shop.BuyWorn(core, apex[0]));
            Assert.Equal(Math.Max(modifier + 1, 4), core.AbilityModifier(raised));
            Assert.False(Shop.BuyWorn(core, apex[1]));
            Assert.True(Shop.SellWorn(core, apex[0]));
            Assert.Equal(modifier, core.AbilityModifier(raised));

            WornItem skilled = ItemCatalog.File.Worn.First(w => w.IsCommon && w.Bonuses.Keys.Any(k => k == "skill.athletics"));
            int athletics = core.ComputeSkillBonus(SkillName.Athletics, cls);
            Assert.True(Shop.BuyWorn(core, skilled));
            Assert.Equal(athletics + skilled.Bonuses["skill.athletics"], core.ComputeSkillBonus(SkillName.Athletics, cls));
        }

        [Fact]
        public void ScrollIsSpentAndWandReturnsAfterRest()
        {
            PlayerCombatant hero = ItemSetup.Hero("Wizard", 5, new GridPos(5, 5));
            MonsterCombatant foe = ItemSetup.Foe(10, 5);
            Encounter e = ItemSetup.Begin(hero, foe);
            SpellItem fireball = new(SpellList.All.First(s => s.Name == "Fireball"), 3);
            int slots = hero.Core.FreeSlots(3);
            Assert.False(e.CastFromItem(fireball, false, foe.Position).Success);
            hero.Core.Scrolls[fireball.Key] = 1;
            hero.Core.Wands.Add(fireball.Key);
            Assert.True(e.CastFromItem(fireball, false, foe.Position).Success);
            Assert.Equal(0, hero.Core.Scrolls[fireball.Key]);
            ItemSetup.Return(e, hero);
            Assert.True(e.CastFromItem(fireball, true, foe.Position).Success);
            ItemSetup.Return(e, hero);
            Assert.False(e.CastFromItem(fireball, true, foe.Position).Success);
            Assert.Equal(slots, hero.Core.FreeSlots(3));
            hero.Core.Rest();
            Assert.Equal(0, hero.Core.UsedToday(fireball.Key));
            SpellItem heal = new(SpellList.Heal, 1);
            hero.Core.Scrolls[heal.Key] = 1;
            Assert.NotNull(e.SpellItemRefusal(heal, false));
        }

        [Fact]
        public void InvisibilityRuneWorksOncePerDay()
        {
            PlayerCombatant hero = ItemSetup.Hero("Fighter", 10, new GridPos(5, 5), WeaponList.Longsword);
            hero.Core.EquippedArmor = ShopCatalog.Armors.First(a => a.Name == "Chain Mail");
            hero.Core.ArmorRuneSets["Chain Mail"] = new ArmorRunes { Potency = 1 };
            hero.Core.ArmorRuneSets["Chain Mail"].Properties.Add(ItemCatalog.FindRune("Invisibility"));
            MonsterCombatant foe = ItemSetup.Foe(6, 5);
            Encounter e = ItemSetup.Begin(hero, foe);
            CombatAction vanish = Encounter.ActionNamed("Go Invisible");
            Assert.True(e.UseAction(vanish).Success);
            Assert.True(hero.Has(Condition.Invisible));
            Assert.False(e.UseAction(vanish).Success);
            e.Strike(foe, hero.Strikes[0]);
            Assert.False(hero.Has(Condition.Invisible));
        }

        [Fact]
        public void ExtendingRuneReachesFarTarget()
        {
            PlayerCombatant hero = ItemSetup.Hero("Fighter", 10, new GridPos(2, 5), WeaponList.Longsword);
            hero.Core.EquippedWeapon.PotencyRune = 1;
            hero.Core.EquippedWeapon.PropertyRunes.Add(ItemCatalog.FindRune("Extending"));
            MonsterCombatant foe = ItemSetup.Foe(12, 5);
            Encounter e = ItemSetup.Begin(hero, foe);
            Assert.False(e.Strike(foe, hero.Strikes[0]).Success);
            ActionResult result = e.UseAction(Encounter.ActionNamed("Extend"), foe.Position);
            Assert.True(result.Success, result.Message);
            Assert.Contains("(Longsword)", result.Message);
        }

        [Fact]
        public void FortificationTurnsSomeCriticalsIntoHits()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = ItemSetup.Hero("Fighter", 1, new GridPos(5, 5));
                hero.Core.EquippedArmor = ShopCatalog.Armors.First(a => a.Name == "Chain Mail");
                hero.Core.ArmorRuneSets["Chain Mail"] = new ArmorRunes { Potency = 1 };
                hero.Core.ArmorRuneSets["Chain Mail"].Properties.Add(ItemCatalog.FindRune("Greater Fortification"));
                MonsterCombatant foe = ItemSetup.Foe(6, 5, 10);
                Encounter e = ItemSetup.Begin(foe, hero);
                return e.Strike(hero, foe.Strikes[0]).Message.Contains("Fortification");
            }, "Fortification");
        }

        [Fact]
        public void GearSurvivesSaving()
        {
            CharacterCore core = GameSession.ExampleCharacter();
            core.Level = 10;
            core.Silver = 1_000_000;
            Shop.BuyPotencyRune(core, core.EquippedWeapon);
            Shop.BuyPropertyRune(core, core.EquippedWeapon, ItemCatalog.FindRune("Flaming"));
            CarriedWeapon dagger = new(WeaponList.Dagger);
            core.Inventory.Add(dagger);
            core.OffHandWeapon = dagger;
            Shop.BuyArmor(core, ShopCatalog.Armors.First(a => a.Name == "Chain Mail"));
            Shop.BuyArmorPotency(core);
            Shop.BuyArmorProperty(core, ItemCatalog.FindRune("Slick"));
            Shop.BuyShield(core, ShopCatalog.Shields.First(s => s.Name == "Wooden Shield"));
            Shop.BuyHandwraps(core);
            WornItem worn = ItemCatalog.File.Worn.First(w => Shop.IsOffered(w, core));
            Shop.BuyWorn(core, worn);
            SpellItem scroll = new(SpellList.Heal, 2);
            core.Scrolls[scroll.Key] = 2;
            core.Wands.Add(scroll.Key);
            core.UseToday(scroll.Key);
            core.ShieldStowed = true;

            string json = System.Text.Json.JsonSerializer.Serialize(CharacterRepository.ToSave(core));
            CharacterCore loaded = CharacterRepository.FromSave(System.Text.Json.JsonSerializer.Deserialize<CharacterSave>(json));
            Assert.Equal(core.EquippedWeapon.FullName, loaded.EquippedWeapon.FullName);
            Assert.Equal("Dagger", loaded.OffHandWeapon.Name);
            Assert.Equal(1, loaded.EquippedArmorRunes.Potency);
            Assert.Equal("Slick", loaded.EquippedArmorRunes.Properties.Single().Name);
            Assert.Equal("Wooden Shield", loaded.Shield.Name);
            Assert.True(loaded.ShieldStowed);
            Assert.Equal(1, loaded.Handwraps.PotencyRune);
            Assert.Same(worn, loaded.Worn.Single());
            Assert.Equal(2, loaded.Scrolls[scroll.Key]);
            Assert.Equal(1, loaded.UsedToday(scroll.Key));
        }
    }

    // Walki, w których postać używa losowych przedmiotów
    public class RandomItemTests
    {
        public static IEnumerable<object[]> Seeds => Enumerable.Range(0, 8).Select(s => new object[] { s });

        [Theory]
        [MemberData(nameof(Seeds))]
        public void RandomItemsNeverBreakFight(int group)
        {
            string[] classes = ["Alchemist", "Fighter", "Wizard", "Cleric", "Rogue", "Swashbuckler", "Monk", "Ranger"];
            for (int seed = group * 100; seed < group * 100 + 12; seed++)
                Play(classes[group], new[] { 1, 6, 12, 20 }[seed % 4], seed);
        }

        private static void Play(string className, int level, int seed)
        {
            Dice.SetSeed(seed);
            Random random = new(seed);
            PlayerCombatant hero = ItemSetup.Hero(className, level, new GridPos(4, 4), WeaponList.All[random.Next(WeaponList.All.Count)], "Double Slice", "Twin Takedown", "Twin Feint", "Dual Finisher", "Sticky Bomb", "Expanded Splash", "Snare Crafting", "Lightning Snares");
            CharacterCore core = hero.Core;
            PlayerCombatant ally = ItemSetup.Hero("Fighter", level, new GridPos(4, 5), WeaponList.Longsword);
            core.EquippedArmor = ShopCatalog.Armors[random.Next(ShopCatalog.Armors.Count)];
            ArmorRunes runes = core.ArmorRuneSets[core.EquippedArmor.Name] = new ArmorRunes { Potency = 3, Resilient = 1 };
            runes.Properties.AddRange(ItemCatalog.File.Runes.Where(r => r.Kind == "armor").OrderBy(_ => random.Next()).Take(3));
            foreach (CarriedWeapon weapon in new[] { core.EquippedWeapon, new CarriedWeapon(WeaponList.Dagger), core.Handwraps = new CarriedWeapon(WeaponList.Handwraps) })
            {
                weapon.PotencyRune = 3;
                weapon.StrikingRune = random.Next(4);
                weapon.PropertyRunes.AddRange(ItemCatalog.File.Runes.Where(r => Shop.PropertyRefusal(weapon, r) == null).OrderBy(_ => random.Next()).DistinctBy(r => r.Family).Take(3));
                if (weapon.Name == "Dagger" && random.Next(2) == 0)
                {
                    core.Inventory.Add(weapon);
                    core.OffHandWeapon = core.OffHandRefusal(weapon) == null ? weapon : null;
                }
            }
            foreach (Consumable item in ItemCatalog.Consumables.OrderBy(_ => random.Next()).Take(14))
                core.AddItem(item);
            // Co druga walka toczy się magicznym egzemplarzem, a na wszystkim wiszą losowe talizmany
            if (random.Next(2) == 0)
            {
                core.EquippedWeapon = new CarriedWeapon(WeaponList.Magic[random.Next(WeaponList.Magic.Count)]);
                core.Inventory.Add(core.EquippedWeapon);
                core.OffHandWeapon = null;
                if (core.EquippedWeapon.Template.HandsToAttack == 1)
                    core.TakeShield(ShopCatalog.Shields.Where(s => s.IsSpecial).OrderBy(_ => random.Next()).First());
            }
            foreach (TalismanSlot slot in Talismans.Slots(core))
            {
                if (ItemCatalog.Talismans.Where(slot.Fits).OrderBy(_ => random.Next()).FirstOrDefault() is Talisman talisman)
                    slot.Set(talisman);
            }
            foreach (int rank in Enumerable.Range(1, 9))
            {
                List<Spell> offered = SpellItem.Offered(core, hero.ClassStats, rank);
                if (offered.Count > 0)
                    core.Scrolls[new SpellItem(offered[random.Next(offered.Count)], rank).Key] = 1;
            }
            MonsterCombatant[] foes = [ItemSetup.Foe(6, 4, level, 90 + 30 * level), ItemSetup.Foe(7, 5, level, 90 + 30 * level, MonsterFactory.Ghoul, "Ghul")];
            Encounter e = new(new BattleGrid(12, 10), [hero, ally, .. foes]);
            e.Start();
            for (int step = 0; step < 160 && e.State == EncounterState.InProgress; step++)
            {
                if (e.Current != hero || e.IsAutomatic(hero))
                {
                    EnemyAi.PlayTurn(e);
                    continue;
                }
                List<Func<ActionResult>> moves = new();
                Combatant foe = foes.FirstOrDefault(f => !f.IsOut);
                foreach (Consumable item in ItemCatalog.Consumables.Where(c => core.CountOf(c) > 0))
                {
                    if (item.IsAmmo)
                    {
                        SpellItem spell = item.Ammo.Rule == "spellstrike" ? Encounter.AmmoSpells(hero, item).OrderBy(_ => random.Next()).FirstOrDefault() : null;
                        if (e.AmmoRefusal(item, core.EquippedWeapon, spell) == null && hero.Actions.MainActions >= Encounter.AmmoCost(item))
                            moves.Add(() => e.LoadAmmo(item, core.EquippedWeapon, spell));
                    }
                    else if (item.IsSnare)
                    {
                        GridPos spot = new(hero.Position.X + 1, hero.Position.Y);
                        if (e.SnareRefusal(item, spot) == null && hero.Actions.MainActions >= Encounter.SnareCost(hero, item))
                            moves.Add(() => e.SetSnare(item, spot));
                    }
                    else if (item.IsBomb && e.BombRefusal(item, foe) == null && hero.Actions.MainActions >= Encounter.BombCost(hero))
                        moves.Add(() => e.ThrowBomb(item, foe));
                    else if (item.IsPoison && e.PoisonRefusal(item, core.EquippedWeapon) == null && hero.Actions.MainActions >= Encounter.PoisonCost(hero))
                        moves.Add(() => e.ApplyPoison(item, core.EquippedWeapon));
                    else if (item.IsTaken && e.ItemRefusal(item, ally) == null)
                        moves.Add(() => e.UseItem(item, ally));
                    else if (item.IsTaken && e.ItemRefusal(item, hero) == null)
                        moves.Add(() => e.UseItem(item));
                }
                foreach (CombatAction action in e.KnownActions(hero).Where(a => a.Group == ActionGroup.Item || a.Need == StrikeNeed.TwoWeapons))
                {
                    GridPos? at = action.Target == ActionTarget.None ? null : e.ActionCells(action).OrderBy(_ => random.Next()).Select(p => (GridPos?)p).FirstOrDefault();
                    if (e.ActionUnavailable(action) == null && (at != null || action.Target == ActionTarget.None))
                        moves.Add(() => e.UseAction(action, at));
                }
                foreach (string key in core.Scrolls.Where(s => s.Value > 0).Select(s => s.Key).ToList())
                {
                    SpellItem scroll = SpellItem.Parse(key);
                    foreach (Combatant target in new Combatant[] { foe, hero, ally }.Where(t => t != null))
                        moves.Add(() => { e.CastFromItem(scroll, false, target.Position); return new ActionResult(true, "zwój"); });
                }
                if (Alchemy.Knows(core) && e.BombRefusal(ItemCatalog.VialFor(level), foe) == null && hero.Actions.MainActions >= Encounter.BombCost(hero))
                    moves.Add(() => e.ThrowVial(foe));
                bool canUseHands = !hero.IsOut && !hero.IsRestrained && hero.Actions.MainActions > 0;
                if (canUseHands && moves.Count > 0 && random.Next(4) > 0)
                {
                    ActionResult result = moves[random.Next(moves.Count)]();
                    Assert.True(result.Success, result.Message);
                }
                else if (!EnemyAi.TakeAction(e) || hero.Actions.MainActions == 0)
                {
                    if (e.Current == hero)
                        e.EndTurn();
                }
                Assert.All(e.Combatants, c => Assert.InRange(c.Health.CurrentHp, 0, c.Health.MaxHp));
                Assert.All(core.Potions.Values.Concat(core.Scrolls.Values), v => Assert.True(v >= 0));
            }
        }
    }
}
