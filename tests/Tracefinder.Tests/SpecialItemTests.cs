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
    // Talizmany, magiczna broń, pancerze, tarcze, laski, runy i materiały użyte w prawdziwej walce
    public class SpecialItemTests
    {
        private static readonly Armor Leather = ShopCatalog.Armors.First(a => a.Name == "Leather Armor");

        private static PlayerCombatant Hero(string className = "Fighter", int level = 20, Equipment.Weapon weapon = null)
        {
            PlayerCombatant hero = ItemSetup.Hero(className, level, new GridPos(5, 5), weapon ?? WeaponList.Longsword);
            foreach (SkillName skill in Enum.GetValues<SkillName>())
                hero.Core.SkillIncreases[skill] = ProficiencyRank.Master;
            return hero;
        }

        // Postać po stronie wrogów, żeby ktoś umiał rzucić zaklęcie albo strzelić do drużyny
        private sealed class Rival : PlayerCombatant
        {
            public Rival(PlayerCombatant of) : base(of.Core, of.ClassStats, of.Position) => Side = Side.Enemies;
        }

        private static void Wear(CharacterCore core, Armor armor)
        {
            core.OwnArmor(armor);
            core.EquippedArmor = armor;
        }

        private static ShieldItem Shield(string name) => ShopCatalog.Shields.First(s => s.Name == name);

        // Daje talizman i przyczepia go na pierwszym pasującym przedmiocie
        private static void Affix(PlayerCombatant hero, Talisman talisman)
        {
            CharacterCore core = hero.Core;
            if (core.EquippedArmor == null)
                Wear(core, Leather);
            if (talisman.FitsShield && !talisman.FitsWeapon(core.EquippedWeapon.Template))
                core.TakeShield(ShopCatalog.SteelShield);
            core.Talismans[talisman.Name] = 1;
            TalismanSlot slot = Talismans.Slots(core).FirstOrDefault(s => s.Fits(talisman));
            Assert.True(slot != null && Talismans.Affix(core, slot, talisman), talisman.Name);
            Assert.Equal(0, core.Talismans[talisman.Name]);
        }

        private static bool Spent(PlayerCombatant hero) => Talismans.Slots(hero.Core).All(s => s.Current == null);

        private static StrikeOption First(Combatant unit) => unit.Strikes.First(s => s.Weapon.Kind == WeaponKind.Melee);

        // Różne chwile walki; przynajmniej w jednej akcja ma być możliwa
        private static readonly Action<Encounter, PlayerCombatant, MonsterCombatant, PlayerCombatant>[] Moments =
        [
            (_, _, _, _) => { },
            (_, h, f, _) => h.HiddenFrom[f] = false,
            (_, h, f, _) => f.Hold(h, false),
            (_, _, _, a) => a.Health.TakeDamage(a.Health.CurrentHp),
            (_, h, _, _) => h.SetLingering(Condition.Frightened, 2),
            (e, h, f, _) => e.Strike(f, First(h)),
            (e, h, _, _) => e.RaiseShield(),
            (e, h, f, _) => e.GmSetCondition(h, Condition.Dazzled, 1)
        ];

        private static bool UseAnywhere(CombatAction action, Func<PlayerCombatant> make, out Encounter fight, out PlayerCombatant hero, out string last)
        {
            fight = null;
            hero = null;
            last = "";
            foreach (Action<Encounter, PlayerCombatant, MonsterCombatant, PlayerCombatant> moment in Moments)
            {
                for (int seed = 0; seed < 12; seed++)
                {
                    Dice.SetSeed(seed);
                    hero = make();
                    MonsterCombatant foe = ItemSetup.Foe(6, 5, 1);
                    PlayerCombatant ally = ItemSetup.Hero("Cleric", 5, new GridPos(5, 6));
                    fight = ItemSetup.Begin(hero, foe, ally);
                    moment(fight, hero, foe, ally);
                    if (!fight.KnownActions(hero).Contains(action))
                    {
                        last = "brak na liście";
                        break;
                    }
                    last = fight.ActionUnavailable(action) ?? last;
                    if (fight.ActionUnavailable(action) != null)
                        continue;
                    GridPos? at = null;
                    if (action.Target != ActionTarget.None)
                    {
                        List<GridPos> cells = fight.ActionCells(action).ToList();
                        if (cells.Count == 0)
                            continue;
                        at = cells.Contains(foe.Position) ? foe.Position : cells[0];
                    }
                    ActionResult result = fight.UseAction(action, at);
                    Assert.True(result.Success, $"{action.Name}: {result.Message}");
                    return true;
                }
            }
            return false;
        }

        public static IEnumerable<object[]> Charges => ItemCatalog.Talismans.Where(t => t.WorksInCombat && !t.IsTriggered && t.Cost >= 0).Select(t => new object[] { t.Name });

        [Theory]
        [MemberData(nameof(Charges))]
        public void EveryActivatedTalismanWorksOnce(string name)
        {
            Talisman talisman = ItemCatalog.FindTalisman(name);
            List<CombatAction> actions = Encounter.AllActions.Where(a => a.Name == name || a.Name.StartsWith(name + ":")).ToList();
            Assert.NotEmpty(actions);
            foreach (CombatAction action in actions)
            {
                Assert.True(UseAnywhere(action, () =>
                {
                    PlayerCombatant hero = Hero("Fighter", 20, name == "Iron Cudgel" ? WeaponList.Named("Greatsword") : null);
                    Affix(hero, talisman);
                    return hero;
                }, out Encounter e, out PlayerCombatant used, out string last), $"{action.Name}: {last}");
                Assert.True(Spent(used), action.Name);
                Assert.DoesNotContain(action, e.KnownActions(used));
            }
        }

        // ---------- talizmany z wyzwalaczem ----------

        private static MonsterCombatant Beast(string name, int hp = 5000)
        {
            MonsterCombatant foe = new(MonsterList.ByName(name), new GridPos(6, 5), name);
            foe.Health.SetMaxHp(hp);
            foe.Health.SetToMaxHp();
            return foe;
        }

        // Powtarza sytuację, aż talizman odpali, i sprawdza skutek
        private static void Fires(string talisman, Action<Encounter, PlayerCombatant, MonsterCombatant> play, Func<Encounter, PlayerCombatant, MonsterCombatant, bool> effect,
            Func<PlayerCombatant> hero = null, Func<MonsterCombatant> foe = null)
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant h = hero?.Invoke() ?? Hero();
                Affix(h, ItemCatalog.FindTalisman(talisman));
                MonsterCombatant f = foe?.Invoke() ?? ItemSetup.Foe(6, 5, 1);
                Encounter e = ItemSetup.Begin(h, f);
                play(e, h, f);
                return Spent(h) && e.Log.Any(l => l.Contains($"talizman {talisman} działa")) && effect(e, h, f);
            }, talisman + " nie działa");
        }

        private static void Hit(Encounter e, PlayerCombatant h, MonsterCombatant f) => Assert.True(e.Strike(f, First(h)).Success);

        private static void HitOffGuard(Encounter e, PlayerCombatant h, MonsterCombatant f)
        {
            f.IsProne = true;
            Hit(e, h, f);
        }

        private static void FoeHits(Encounter e, PlayerCombatant h, MonsterCombatant f)
        {
            ItemSetup.Return(e, f);
            e.Strike(h, First(f));
        }

        [Theory]
        [InlineData("Potency Crystal", 1)]
        [InlineData("Greater Potency Crystal", 2)]
        [InlineData("Major Potency Crystal", 3)]
        public void PotencyCrystalBoostsOneTurn(string name, int potency)
        {
            Fires(name, Hit, (e, h, _) =>
            {
                CarriedWeapon weapon = h.Core.EquippedWeapon;
                Assert.Equal((potency, potency), (weapon.EffectivePotency, weapon.EffectiveStriking));
                e.EndTurn();
                return weapon.EffectivePotency == 0 && weapon.EffectiveStriking == 0;
            });
        }

        [Fact]
        public void HeldTalismansStayPut()
        {
            PlayerCombatant hero = Hero();
            Affix(hero, ItemCatalog.FindTalisman("Potency Crystal"));
            hero.Core.TalismansHeld = true;
            Encounter e = ItemSetup.Begin(hero, ItemSetup.Foe(6, 5));
            Hit(e, hero, (MonsterCombatant)e.Combatants.First(c => c is MonsterCombatant));
            Assert.False(Spent(hero));
        }

        [Fact]
        public void OffenceTalismansFire()
        {
            Fires("Predator's Claw", (e, h, f) => Hit(e, h, f), (_, _, f) => f.IsOffGuard, () => Hero("Wizard"));
            Fires("Wolf Fang", (e, _, f) => e.Trip(f), (e, _, f) => f.IsProne && e.Log.Any(l => l.Contains("Wolf Fang:")));
            Fires("Bloodseeker Beak", HitOffGuard, (_, _, f) => f.Health.CurrentHp < f.Health.MaxHp);
            Fires("Greater Bloodseeker Beak", HitOffGuard, (_, _, f) => f.Persistent.ContainsKey("bleed"), () => Hero("Rogue", 20, WeaponList.Named("Shortsword")));
            Fires("Tiger Menuki", (e, h, f) =>
            {
                Hit(e, h, f);
                Hit(e, h, f);
            }, (_, h, _) => h.Core.EquippedWeapon.HasTigerGrip);
            Fires("Murderer's Knot", HitOffGuard, (_, _, f) => f.Persistent.ContainsKey("bleed") && f.Effects.Any(x => x.Name == "Murderer's Knot"));
            Fires("Dazing Coil", HitOffGuard, (e, _, _) => e.Log.Any(l => l.Contains("Dazing Coil")));
            Fires("Balisse Feather", Hit, (_, _, f) => f.HasModifier("resdown"), null, () => Beast("Imp"));
            Fires("Greater Balisse Feather", Hit, (_, _, f) => f.ModifierValue("resdown") == 10, null, () => Beast("Imp"));
            Fires("Dispelling Sliver", (e, h, f) =>
            {
                ActiveEffect magic = new() { Name = "Haste", Source = f, Spell = SpellList.Find("spell:haste"), Rank = 1, End = EffectEnd.SourceTurnStart, Turns = 10 };
                f.AddEffect(magic);
                Hit(e, h, f);
            }, (_, _, f) => f.Effects.All(x => x.Name != "Haste"));
        }

        [Fact]
        public void DefenceTalismansFire()
        {
            Fires("Hunter's Bane", (e, h, f) =>
            {
                f.HiddenFrom[h] = true;
                FoeHits(e, h, f);
            }, (_, h, f) => !f.IsHiddenFrom(h), null, () => ItemSetup.Foe(6, 5, 14));
            Fires("Swift Block Cabochon", FoeHits, (_, h, _) => h.ShieldRaised, null, () => ItemSetup.Foe(6, 5, 14));
            Fires("Basilisk Eye", (e, h, f) =>
            {
                e.RaiseShield();
                FoeHits(e, h, f);
            }, (_, _, f) => f.Has(Condition.Slowed), null, () => ItemSetup.Foe(6, 5, 14));
            Fires("Mending Lattice", (e, h, f) =>
            {
                h.Core.ShieldHp = h.Core.ShieldMaxHp / 2 + 1;
                e.RaiseShield();
                FoeHits(e, h, f);
            }, (_, h, _) => h.Core.ShieldHp == h.Core.ShieldMaxHp, () =>
            {
                PlayerCombatant h = Hero("Fighter", 20, WeaponList.Named("Whip"));
                h.Core.TakeShield(ShopCatalog.SteelShield);
                return h;
            }, () => ItemSetup.Foe(6, 5, 12));
            Fires("Fade Band", FoeHits, (_, h, _) => h.Has(Condition.Invisible));
            Fires("Viper's Fang", (e, h, f) =>
            {
                ItemSetup.Return(e, f);
                e.Stride(new GridPos(9, 5));
            }, (e, _, _) => e.Log.Any(l => l.Contains("Viper's Fang:")));
        }

        [Fact]
        public void OpeningTalismansFire()
        {
            Fires("Vanishing Coin", (_, _, _) => { }, (_, _, _) => true);
            PlayerCombatant watcher = Hero();
            Affix(watcher, ItemCatalog.FindTalisman("Eye of Apprehension"));
            ItemSetup.Begin(watcher, ItemSetup.Foe(6, 5));
            Assert.True(Spent(watcher));
        }

        [Fact]
        public void SaviorSpikeHelpsAtThePit()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Fighter", 3);
                Affix(hero, ItemCatalog.FindTalisman("Savior Spike"));
                Encounter e = ItemSetup.Begin(hero, ItemSetup.Foe(12, 10));
                HazardData pit = HazardList.All.First(h => h.Name == "Hidden Pit");
                Assert.True(e.GmPlaceHazard(pit, new GridPos(8, 5), false).Success);
                Assert.True(e.GmFireHazard(e.Hazards.First(), hero).Success);
                return Spent(hero);
            }, "Savior Spike nie działa");
        }

        [Fact]
        public void IronMedallionTurnsFearAside()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Fighter", 3);
                Affix(hero, ItemCatalog.FindTalisman("Iron Medallion"));
                PlayerCombatant witch = new Rival(ItemSetup.Hero("Wizard", 19, new GridPos(8, 5)));
                witch.Core.Scrolls[new SpellItem(SpellList.Find("spell:fear"), 1).Key] = 1;
                Encounter e = ItemSetup.Begin(hero, witch);
                ItemSetup.Return(e, witch);
                Assert.True(e.CastFromItem(SpellItem.Parse(witch.Core.Scrolls.Keys.First()), false, hero.Position).Success);
                return Spent(hero) && hero.LingeringValue(Condition.Frightened) <= 1;
            }, "Iron Medallion nie działa");
        }

        [Fact]
        public void EveryTriggeredTalismanIsCovered()
        {
            string[] tested = ["potency", "claw", "wolf", "beak", "menuki", "knot", "coil", "balisse", "dispel", "bane", "cabochon", "basilisk", "mending", "fade", "viper", "coin", "eye", "spike", "iron-medallion"];
            Assert.Equal(tested.Order(), ItemCatalog.Talismans.Where(t => t.WorksInCombat && (t.IsTriggered || t.Cost < 0)).Select(t => t.Rule).Distinct().Order());
        }

        // ---------- moce magicznych egzemplarzy ----------

        private static void Take(PlayerCombatant hero, string name)
        {
            if (WeaponList.Magic.FirstOrDefault(w => w.Name == name) is Equipment.Weapon weapon)
            {
                hero.Core.EquippedWeapon = new CarriedWeapon(weapon);
                hero.Core.Inventory.Add(hero.Core.EquippedWeapon);
            }
            else if (ShopCatalog.Armors.FirstOrDefault(a => a.Name == name) is Armor armor)
                Wear(hero.Core, armor);
            else
                hero.Core.TakeShield(Shield(name));
        }

        private static IEnumerable<SpecialItem> Everything => WeaponList.Magic.Select(w => (SpecialItem)w.Special).Concat(ShopCatalog.Armors.Where(a => a.Special != null).Select(a => (SpecialItem)a.Special)).Concat(ShopCatalog.Shields.Where(s => s.IsSpecial));

        public static IEnumerable<object[]> Powers => Everything.Where(i => i.Activations.Count > 0).Select(i => new object[] { i.Name });

        [Theory]
        [MemberData(nameof(Powers))]
        public void EveryActivationWorks(string name)
        {
            SpecialItem item = Everything.First(i => i.Name == name);
            foreach (ItemActivation power in item.Activations)
            {
                CombatAction action = Encounter.ActionNamed($"{power.Name} ({name})");
                Assert.True(UseAnywhere(action, () =>
                {
                    PlayerCombatant hero = Hero(name == "Chaplain's Cudgel" ? "Cleric" : "Fighter");
                    Take(hero, name);
                    return hero;
                }, out Encounter e, out PlayerCombatant used, out string last), $"{action.Name}: {last}");
                if (power.Limit is "day" or "fight")
                    Assert.NotNull(e.ActionRefusal(action, used.Position));
            }
        }

        public static IEnumerable<object[]> Names => Everything.Select(i => new object[] { i.Name });

        // Każdy egzemplarz przechodzi kilka tur walki i zapis bez błędu
        [Theory]
        [MemberData(nameof(Names))]
        public void EveryItemSurvivesFightAndSave(string name)
        {
            Dice.SetSeed(name.Length);
            PlayerCombatant hero = Hero(name.Contains("Staff") ? "Wizard" : "Fighter", 14);
            Take(hero, name);
            hero.Health.SetToMaxHp();
            Encounter e = ItemSetup.Begin(hero, ItemSetup.Foe(6, 5, 10));
            for (int turn = 0; turn < 6 && !hero.IsOut; turn++)
            {
                if (hero.HasShield)
                    e.RaiseShield();
                Combatant foe = e.Combatants.First(c => c.Side != hero.Side);
                foreach (StrikeOption strike in hero.Strikes.ToList())
                    e.Strike(foe, strike);
                e.EndTurn();
                for (int i = 0; i < 6 && e.Current != hero && e.State == EncounterState.InProgress; i++)
                    EnemyAi.PlayTurn(e);
            }
            CharacterCore loaded = CharacterRepository.FromSave(CharacterRepository.ToSave(hero.Core));
            Assert.Equal(hero.Core.EquippedWeapon?.FullName, loaded.EquippedWeapon?.FullName);
            Assert.Equal(hero.Core.EquippedArmor?.Name, loaded.EquippedArmor?.Name);
            Assert.Equal(hero.Core.Shield?.Name, loaded.Shield?.Name);
            Assert.False(string.IsNullOrWhiteSpace(Everything.First(i => i.Name == name).Text));
        }

        private static void Rule(string item, Action<Encounter, PlayerCombatant, MonsterCombatant> play, Func<Encounter, PlayerCombatant, MonsterCombatant, bool> effect, string className = "Fighter", Func<MonsterCombatant> foe = null)
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant h = Hero(className);
                Take(h, item);
                MonsterCombatant f = foe?.Invoke() ?? ItemSetup.Foe(6, 5, 1);
                Encounter e = ItemSetup.Begin(h, f);
                play(e, h, f);
                return effect(e, h, f);
            }, item + ": zasada nie działa");
        }

        private static void WithItem(Encounter e, PlayerCombatant h, MonsterCombatant f) => e.Strike(f, h.Strikes.First(s => s.Carried == h.Core.EquippedWeapon));

        private static void RaiseAndSuffer(Encounter e, PlayerCombatant h, MonsterCombatant f)
        {
            Assert.True(e.RaiseShield().Success);
            FoeHits(e, h, f);
        }

        [Fact]
        public void WeaponRulesWork()
        {
            Rule("Bloodletting Kukri", WithItem, (_, h, f) => f.Persistent.ContainsKey("bleed") && h.TemporaryHp > 0);
            Rule("Serpent Dagger", WithItem, (_, h, _) => h.Core.UsedToday("serpent-venom") == 1);
            Rule("Retribution Axe", (e, h, f) => FoeHits(e, h, f), (_, _, f) => f.Effects.Any(x => x.Name == "Retribution Axe"), foe: () => ItemSetup.Foe(6, 5, 14));
            Rule("Sky Hammer", WithItem, (e, h, _) => e.Log.Any(l => l.Contains("Comet Fall")));
            Rule("Gloom Blade", (e, h, f) =>
            {
                h.HiddenFrom[f] = true;
                WithItem(e, h, f);
            }, (e, _, _) => e.Log.Any(l => l.Contains("Gloom Blade.")));
            Rule("Chalice of Justice", WithItem, (_, h, f) => f.Health.CurrentHp < f.Health.MaxHp && h.Core.EquippedWeapon.DamageTags.Contains("silver"));
        }

        [Fact]
        public void ShieldRulesWork()
        {
            Rule("Forge Warden", RaiseAndSuffer, (e, _, f) => e.Log.Any(l => l.Contains("Forge Fires")) && f.Health.CurrentHp < f.Health.MaxHp, foe: () => ItemSetup.Foe(6, 5, 14));
            Rule("Indestructible Shield", RaiseAndSuffer, (e, h, _) => e.Log.Any(l => l.Contains("blokuje tarczą")) && h.Core.ShieldHp == h.Core.ShieldMaxHp, foe: () => ItemSetup.Foe(6, 5, 16));
            Rule("Exploding Shield", (e, h, f) =>
            {
                h.Core.ShieldHp = h.Core.ShieldMaxHp / 2 + 1;
                RaiseAndSuffer(e, h, f);
            }, (e, _, _) => e.Log.Any(l => l.Contains("wybucha")), foe: () => ItemSetup.Foe(6, 5, 20));
            Rule("Spined Shield", (e, h, f) => e.Strike(f, ItemSetup.StrikeOf(h, "Wystrzelony kolec")), (_, h, _) => h.Core.UsedToday("spines") == 1, foe: () => ItemSetup.Foe(9, 5, 1));
        }

        [Fact]
        public void ShieldsGuardNeighbours()
        {
            foreach (string name in new[] { "Martyr's Shield", "Lodestone Shield" })
            {
                bool ranged = name.StartsWith("Lodestone");
                ItemSetup.Eventually(() =>
                {
                    PlayerCombatant guard = Hero();
                    guard.Core.TakeShield(Shield(name));
                    PlayerCombatant ally = ItemSetup.Hero("Wizard", 5, new GridPos(5, 6));
                    PlayerCombatant archer = new Rival(ItemSetup.Hero("Fighter", 12, new GridPos(ranged ? 10 : 6, 6), WeaponList.Named(ranged ? "Shortbow" : "Longsword")));
                        Encounter e = ItemSetup.Begin(guard, ally, archer);
                    Assert.True(e.RaiseShield().Success);
                    ItemSetup.Return(e, archer);
                    e.Strike(ally, archer.Strikes.First(s => s.Carried != null));
                    return ranged ? e.Log.Any(l => l.Contains("ściąga pocisk")) && ally.Health.CurrentHp == ally.Health.MaxHp : guard.Memory.MartyrRound > 0;
                }, name);
            }
        }

        [Fact]
        public void ReflectingShieldTurnsSpellBack()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant guard = Hero();
                guard.Core.TakeShield(Shield("Reflecting Shield"));
                PlayerCombatant witch = new Rival(ItemSetup.Hero("Wizard", 5, new GridPos(8, 5)));
                witch.Core.Scrolls[new SpellItem(SpellList.Find("spell:fear"), 1).Key] = 1;
                Encounter e = ItemSetup.Begin(guard, witch);
                Assert.True(e.RaiseShield().Success);
                ItemSetup.Return(e, witch);
                e.CastFromItem(SpellItem.Parse(witch.Core.Scrolls.Keys.First()), false, guard.Position);
                return witch.LingeringValue(Condition.Frightened) > 0;
            }, "zaklęcie nie wraca");
        }

        [Fact]
        public void ArmorRulesWork()
        {
            Rule("Medusa Armor", FoeHits, (_, h, _) => h.Has(Condition.Petrified), foe: () => ItemSetup.Foe(6, 5, 20));
            Rule("Unholy Plate", (e, h, f) => e.Strike(f, ItemSetup.StrikeOf(h, "Rogi hełmu")), (e, _, _) => e.Log.Any(l => l.Contains("Rogi:")));
            Rule("Impenetrable Scale", FoeHits, (_, h, _) => h.Core.UsedToday("violet-scales") > 0, foe: () => ItemSetup.Foe(6, 5, 20));
            Rule("Life-Saver Mail", (e, h, _) =>
            {
                h.Health.TakeDamage(h.Health.CurrentHp);
                while (!h.Health.IsDead)
                    h.Health.IncreaseDying();
                e.EndTurn();
            }, (_, h, _) => !h.Health.IsDead && h.Health.CurrentHp > 0);
        }

        // ---------- laski ----------

        [Fact]
        public void StaffSpendsCharges()
        {
            PlayerCombatant mage = Hero("Wizard", 9);
            Take(mage, "Greater Staff of Fire");
            MonsterCombatant foe = ItemSetup.Foe(9, 5, 5);
            Encounter e = ItemSetup.Begin(mage, foe);
            Assert.Equal(5, Staff.ChargesLeft(mage.Core, mage.ClassStats));
            List<SpellItem> spells = Staff.Spells(mage.Core, mage.ClassStats, mage.Core.EquippedWeapon);
            SpellItem fireball = spells.First(s => s.Spell.Name == "Fireball"), ignition = spells.First(s => s.Spell.IsCantrip);
            Assert.Equal(5, ignition.Rank);
            Assert.True(e.CastFromStaff(fireball, foe.Position).Success);
            Assert.Equal(2, Staff.ChargesLeft(mage.Core, mage.ClassStats));
            ItemSetup.Return(e, mage);
            Assert.NotNull(e.StaffRefusal(fireball));
            Assert.True(e.CastFromStaff(ignition, foe.Position).Success);
            Assert.Equal(2, Staff.ChargesLeft(mage.Core, mage.ClassStats));
            Take(mage, "Staff of Fire");
            Assert.NotNull(e.StaffRefusal(ignition with { }));
            Assert.Empty(Staff.Spells(Hero().Core, ClassList.ByName("Fighter"), mage.Core.EquippedWeapon));
        }

        public static IEnumerable<object[]> Staves => WeaponList.Magic.Where(w => w.Special.IsStaff).Select(w => new object[] { w.Name });

        [Theory]
        [MemberData(nameof(Staves))]
        public void EveryStaffHasUser(string name)
        {
            WeaponData staff = WeaponList.Magic.First(w => w.Name == name).Special;
            Assert.All(staff.StaffSpells.Values.SelectMany(v => v), id => Assert.NotNull(SpellList.Find(id)));
            Assert.Contains(new[] { "Wizard", "Cleric", "Druid", "Bard" }, c => Staff.Spells(Hero(c).Core, ClassList.ByName(c), new CarriedWeapon(WeaponList.Named(name))).Count > 0);
        }

        // ---------- materiały i runy ----------

        [Fact]
        public void MaterialHitsWeakness()
        {
            MonsterCombatant foe = Beast("Imp");
            Assert.True(foe.TagWeakness(["cold-iron"]) > 0 || foe.TagWeakness(["silver"]) > 0 || foe.TagWeakness(["holy"]) > 0);
            MonsterData fey = MonsterList.All.First(m => m.Weaknesses.Any(w => w[0].ToString() == "cold-iron"));
            int plain = Damage(null), iron = Damage("cold-iron");
            Assert.Equal(MonsterList.StatblockOf(fey).Weaknesses["cold-iron"], iron - plain);

            int Damage(string material)
            {
                Dice.SetSeed(3);
                PlayerCombatant hero = Hero();
                hero.Core.EquippedWeapon.Material = material;
                MonsterCombatant target = Beast(fey.Name);
                Encounter e = ItemSetup.Begin(hero, target);
                Dice.SetSeed(11);
                Hit(e, hero, target);
                Assert.True(target.Health.CurrentHp < target.Health.MaxHp);
                return target.Health.MaxHp - target.Health.CurrentHp;
            }
        }

        [Fact]
        public void ShopSellsSpecialThings()
        {
            CharacterCore core = Hero("Fighter", 12).Core;
            core.Silver = 10_000_000;
            CarriedWeapon weapon = core.EquippedWeapon;
            WeaponMaterial silver = WeaponMaterial.Named("silver");
            Assert.True(Shop.BuyMaterial(core, weapon, silver, 2));
            Assert.Equal(silver.Id, weapon.Material);
            Assert.True(Shop.BuyTalisman(core, ItemCatalog.FindTalisman("Wolf Fang")));
            Assert.False(Shop.BuyTalisman(core, ItemCatalog.FindTalisman("Dispelling Sliver")));
            Assert.True(Shop.BuyWeapon(core, WeaponList.Named("Bloodletting Kukri")) == WeaponList.Named("Bloodletting Kukri").IsCommon);
            Assert.True(Shop.BuyWeapon(core, WeaponList.Named("Retribution Axe")));
            CarriedWeapon axe = core.Inventory.Last();
            Assert.Equal(1, axe.PotencyRune);
            Assert.NotNull(Shop.PropertyRefusal(axe, ItemCatalog.FindRune("Flaming")));
            Assert.True(Shop.BuyArmor(core, ShopCatalog.Armors.First(a => a.Name == "Onslaught Hide")));
            Assert.True(core.ArmorRuneSets["Onslaught Hide"].Potency > 0);
            core.TakeShield(ShopCatalog.SteelShield);
            int before = core.ShieldHardness;
            Assert.True(Shop.BuyReinforcement(core));
            Assert.True(core.ShieldHardness > before && core.ShieldMaxHp > ShopCatalog.SteelShield.MaxHp);

            TalismanSlot slot = Talismans.Slots(core).First(s => s.Fits(ItemCatalog.FindTalisman("Potency Crystal")));
            core.Talismans["Potency Crystal"] = 1;
            Assert.True(Talismans.Affix(core, slot, ItemCatalog.FindTalisman("Potency Crystal")));
            CharacterCore loaded = CharacterRepository.FromSave(CharacterRepository.ToSave(core));
            Assert.Equal("silver", loaded.EquippedWeapon.Material);
            Assert.Equal(core.ShieldRune, loaded.ShieldRune);
            Assert.Equal(1, loaded.Talismans["Wolf Fang"]);
            Assert.Contains(Talismans.Slots(loaded), s => s.Current?.Name == "Potency Crystal");
        }

        [Fact]
        public void ReservoirStoresAndReleasesSpell()
        {
            PlayerCombatant mage = Hero("Wizard", 9);
            CarriedWeapon weapon = mage.Core.EquippedWeapon;
            weapon.PotencyRune = 1;
            weapon.PropertyRunes.Add(ItemCatalog.FindRune("Spell Reservoir"));
            SpellItem spell = SpellReservoir.Storable(mage.Core, mage.ClassStats).First();
            Assert.True(SpellReservoir.Store(mage.Core, mage.ClassStats, weapon, spell));
            Assert.False(SpellReservoir.Store(mage.Core, mage.ClassStats, weapon, spell));
            Assert.Equal(spell.Key, CharacterRepository.FromSave(CharacterRepository.ToSave(mage.Core)).EquippedWeapon.StoredSpell);
        }

        [Theory]
        [InlineData("Animated")]
        [InlineData("Shifting")]
        [InlineData("Size-Changing")]
        [InlineData("Winged")]
        [InlineData("Greater Winged")]
        public void NewRunesHaveWorkingActions(string name)
        {
            Rune rune = ItemCatalog.FindRune(name);
            PlayerCombatant Make()
            {
                PlayerCombatant hero = Hero("Fighter", 20, WeaponList.Named("Longsword"));
                Wear(hero.Core, Leather);
                if (Shop.PropertyRefusal(new CarriedWeapon(WeaponList.Longsword) { PotencyRune = 3 }, rune) == null)
                {
                    hero.Core.EquippedWeapon.PotencyRune = 3;
                    hero.Core.EquippedWeapon.PropertyRunes.Add(rune);
                }
                else
                    hero.Core.ArmorRuneSets[Leather.Name] = new ArmorRunes { Potency = 3, Properties = { rune } };
                return hero;
            }
            PlayerCombatant bare = Hero();
            Wear(bare.Core, Leather);
            List<CombatAction> before = ItemSetup.Begin(bare, ItemSetup.Foe(6, 5)).KnownActions(bare).ToList();
            PlayerCombatant armed = Make();
            List<CombatAction> added = ItemSetup.Begin(armed, ItemSetup.Foe(6, 5)).KnownActions(armed).Except(before).ToList();
            Assert.NotEmpty(added);
            Assert.True(added.Any(a => UseAnywhere(a, Make, out _, out _, out _)), name);
        }

        [Fact]
        public void EveryGroupHasGrievousEffect()
        {
            foreach (Equipment.Weapon weapon in WeaponList.All.Where(w => w.IsCommon).GroupBy(w => w.Group).Select(g => g.First()))
            {
                ItemSetup.Eventually(() =>
                {
                    PlayerCombatant hero = Hero("Fighter", 20, weapon);
                    hero.Core.EquippedWeapon.PotencyRune = 3;
                    hero.Core.EquippedWeapon.PropertyRunes.Add(ItemCatalog.FindRune("Grievous"));
                    MonsterCombatant foe = ItemSetup.Foe(6, 5, 1);
                    Encounter e = ItemSetup.Begin(hero, foe, ItemSetup.Foe(6, 6, 1));
                    WithItem(e, hero, foe);
                    return hero.Memory.LastStrike?.Critical == true;
                }, weapon.Name);
            }
        }
    }
}
