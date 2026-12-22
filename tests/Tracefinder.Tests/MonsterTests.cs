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
    public class MonsterTests
    {
        private static MonsterCombatant Monster(string name, int x = 6, int y = 5) => new(MonsterList.ByName(name) ?? throw new ArgumentException(name), new GridPos(x, y));

        private static PlayerCombatant Hero(int level = 5, int x = 5, int y = 5, int hp = 3000)
        {
            PlayerCombatant hero = ItemSetup.Hero("Fighter", level, new GridPos(x, y), WeaponList.Longsword);
            hero.Health.SetMaxHp(hp);
            hero.Health.SetToMaxHp();
            return hero;
        }

        [Fact]
        public void CatalogIsComplete()
        {
            Assert.Equal(482, MonsterList.All.Count);
            Assert.Equal(MonsterList.All.Count, MonsterList.All.Select(m => m.Name).Distinct().Count());
            foreach (MonsterData data in MonsterList.All)
            {
                Statblock s = MonsterList.StatblockOf(data);
                Assert.True(s.MaxHp > 0 && s.ArmorClass > 0, s.Name);
                Assert.All(s.Spells, k => Assert.True(k.Spell != null && k.Dc > 10, s.Name));
                Assert.All(s.Strikes, k => Assert.True(k.Weapon.DiceNumber > 0 || k.DamageBonus > 0, s.Name + " " + k.Name));
                Assert.All(s.Frenzy, f => Assert.Contains(s.Strikes, k => k.Name == f.Strike));
                Assert.All(s.Bursts, b => Assert.True(b.Dc > 10 && (b.Effect.Damage.Count > 0 || b.Effect.Outcomes.Count > 0), s.Name));
            }
        }

        [Fact]
        public void WolfHasValuesFromMonsterCore()
        {
            Statblock wolf = MonsterList.ByName("Wolf");
            Assert.Equal((1, 24, 15, 7, 6, 9, 5, 35), (wolf.Level, wolf.MaxHp, wolf.ArmorClass, wolf.Perception, wolf.Fortitude, wolf.Reflex, wolf.Will, wolf.SpeedFeet));
            MonsterStrike jaws = Assert.Single(wolf.Strikes);
            Assert.Equal((9, 2, 1), (jaws.AttackBonus, jaws.DamageBonus, jaws.Weapon.DiceNumber));
            Assert.Equal(["knockdown"], jaws.Effects);
            Assert.Equal("1d4", wolf.PackAttack);
        }

        [Fact]
        public void HitWithGrabHoldsAndConstrictCrushes()
        {
            ItemSetup.Eventually(() =>
            {
                MonsterCombatant python = Monster("Python");
                PlayerCombatant hero = Hero(1);
                Encounter e = ItemSetup.Begin(python, hero);
                Assert.False(e.UseFollowUp().Success);
                if (!e.Strike(hero, python.Strikes[0]).Message.Contains("obrażenia"))
                    return false;
                Assert.True(e.UseFollowUp().Success);
                if (python.Held != hero)
                    return false;
                Assert.Equal(1, python.Actions.MainActions);
                int attacks = python.Actions.AttacksThisTurn;
                Assert.Equal(1, attacks);
                ActionResult crush = e.UseConstrict();
                Assert.True(crush.Success, crush.Message);
                Assert.Contains("DC 17", crush.Message);
                return true;
            }, "Constrict");
        }

        [Fact]
        public void SizeLimitsManeuvers()
        {
            PlayerCombatant hero = Hero();
            hero.Core.EquippedWeapon = null;
            MonsterData giant = MonsterList.All.First(m => m.SizeCode == "huge" && m.FightsOnLand);
            MonsterCombatant foe = new(MonsterList.StatblockOf(giant), new GridPos(6, 5));
            Encounter e = ItemSetup.Begin(hero, foe);
            Assert.Contains("za duży", e.Trip(foe).Message);
            MonsterCombatant wolf = Monster("Wolf");
            e = ItemSetup.Begin(hero, wolf);
            Assert.True(e.Trip(wolf).Success);
        }

        [Fact]
        public void BreathHitsConeAndRecharges()
        {
            MonsterCombatant scamp = Monster("Air Scamp", 5, 5);
            PlayerCombatant near = Hero(1, 7, 5);
            PlayerCombatant behind = Hero(1, 2, 5);
            Encounter e = ItemSetup.Begin(scamp, near, behind);
            MonsterBurst breath = e.ReadyBurst(out GridPos aim);
            Assert.Equal("Sirocco Breath", breath.Effect.Name);
            ActionResult result = e.UseBurst(breath, near.Position);
            Assert.True(result.Success);
            Assert.Contains("DC 17", result.Message);
            Assert.Equal(behind.Health.MaxHp, behind.Health.CurrentHp);
            Assert.Null(e.ReadyBurst(out _));
            for (int i = 0; i < 5 && scamp.CooldownOf(breath) > 0; i++)
                ItemSetup.Return(e, scamp);
            Assert.Equal(0, scamp.CooldownOf(breath));
        }

        [Fact]
        public void FrightfulPresenceWorksOncePerCreature()
        {
            MonsterCombatant dragon = new(MonsterList.StatblockOf(MonsterList.All.First(m => m.FightsOnLand && m.Auras.Any(a => a.Name == "Frightful Presence"))), new GridPos(8, 5));
            PlayerCombatant hero = Hero();
            Encounter e = ItemSetup.Begin(hero, dragon);
            ItemSetup.Return(e, hero);
            ItemSetup.Return(e, hero);
            Assert.Single(e.Log, l => l.Contains("Frightful Presence") && l.StartsWith(hero.Name));
        }

        [Fact]
        public void ImmunitiesResistancesAndWeaknessesCount()
        {
            MonsterCombatant zombie = Monster("Zombie Shambler");
            Assert.True(zombie.Has(Condition.Slowed));
            Assert.True(zombie.CannotReact);
            Assert.Equal(5, zombie.Weakness("slashing"));
            Encounter e = ItemSetup.Begin(Hero(), zombie);
            Assert.Equal(6, e.DealDamage(null, zombie, [new DamagePart(1, "slashing")]));
            ActiveEffect hold = new() { Name = "test" };
            hold.Conditions[Condition.Paralyzed] = 1;
            zombie.AddEffect(hold);
            Assert.False(zombie.Has(Condition.Paralyzed));

            MonsterCombatant ghost = Monster("Ghost Commoner");
            Assert.Equal(5, ghost.Resistance("slashing"));
            Assert.Equal(0, ghost.Resistance("force"));
        }

        [Fact]
        public void FerocityKeepsMonsterStanding()
        {
            MonsterCombatant beast = new(MonsterList.StatblockOf(MonsterList.All.First(m => m.Ferocity > 0)), new GridPos(6, 5));
            Encounter e = ItemSetup.Begin(Hero(), beast);
            e.DealDamage(null, beast, [new DamagePart(5000, "untyped")]);
            Assert.Equal(1, beast.Health.CurrentHp);
            e.DealDamage(null, beast, [new DamagePart(5000, "untyped")]);
            Assert.True(beast.IsOut);
        }

        [Fact]
        public void RegenerationStopsAfterItsWeakness()
        {
            MonsterData data = MonsterList.All.First(m => m.Regeneration > 0 && m.RegenerationStoppedBy.Contains("fire"));
            MonsterCombatant troll = new(MonsterList.StatblockOf(data), new GridPos(18, 12));
            PlayerCombatant hero = Hero(5, 1, 1);
            Encounter e = ItemSetup.Begin(hero, troll);
            e.DealDamage(null, troll, [new DamagePart(40, "force")]);
            int hurt = troll.Health.CurrentHp;
            ItemSetup.Return(e, troll);
            Assert.Equal(Math.Min(hurt + data.Regeneration, troll.Health.MaxHp), troll.Health.CurrentHp);
            ItemSetup.Return(e, hero);
            e.DealDamage(null, troll, [new DamagePart(40, "force"), new DamagePart(1, "fire")]);
            hurt = troll.Health.CurrentHp;
            ItemSetup.Return(e, troll);
            Assert.Equal(hurt, troll.Health.CurrentHp);
        }

        [Fact]
        public void VenomousBitePoisons()
        {
            ItemSetup.Eventually(() =>
            {
                MonsterCombatant centipede = Monster("Giant Centipede");
                PlayerCombatant hero = Hero(1);
                Encounter e = ItemSetup.Begin(centipede, hero);
                e.Strike(hero, centipede.Strikes[0]);
                return hero.Afflictions.Any(a => a.Name == "Giant Centipede Venom" && a.Dc == 14);
            }, "jad");
        }

        [Fact]
        public void MonstersCastSpells()
        {
            MonsterData data = MonsterList.All.First(m => m.FightsOnLand && m.Spells.Any(s => s.Id == "spell:fireball" && s.Uses > 0));
            MonsterCombatant mage = new(MonsterList.StatblockOf(data), new GridPos(12, 5));
            PlayerCombatant hero = Hero(10);
            Encounter e = ItemSetup.Begin(mage, hero);
            MonsterSpell fireball = mage.Statblock.Spells.First(s => s.Spell.Name == "Fireball");
            ActionResult result = e.CastMonsterSpell(fireball, hero.Position);
            Assert.Contains($"DC {fireball.Dc}", result.Message);
            for (int i = 1; i < fireball.Uses; i++)
            {
                ItemSetup.Return(e, mage);
                e.CastMonsterSpell(fireball, hero.Position);
            }
            Assert.False(mage.CanCast(fireball));
        }

        [Fact]
        public void SummoningOffersRealCreatures()
        {
            PlayerCombatant wizard = ItemSetup.Hero("Wizard", 5, new GridPos(5, 5));
            Spell summon = SpellList.All.First(s => s.Name == "Summon Animal");
            List<OptionValue> choices = Spellcasting.ChoicesFor(wizard.Core, wizard.ClassStats, summon, 1);
            Assert.Contains(choices, c => c.Value == "Giant Rat");
            Assert.DoesNotContain(choices, c => MonsterList.ByName(c.Value).Level > -1);
        }

        [Theory]
        [InlineData(Biome.Plains)]
        [InlineData(Biome.Forest)]
        [InlineData(Biome.Mountains)]
        public void EncountersFitBudget(Biome biome)
        {
            for (int level = 1; level <= 20; level++)
            {
                for (int seed = 0; seed < 25; seed++)
                {
                    int size = 1 + seed % 4;
                    List<Statblock> enemies = MonsterFactory.ForBiome(new Random(seed), level, Threat.Moderate, biome, size);
                    Assert.InRange(enemies.Count, 1, 4);
                    if (enemies.Count > 1)
                        Assert.True(enemies.Sum(m => Rewards.ExperienceFor(level, m.Level)) <= Rewards.Budget(Threat.Moderate, size));
                }
            }
        }

        // Zdolności, które AI sama wybiera; każda musi się pokazać w walkach istot, które ją mają
        [Theory]
        [InlineData("Constrict")]
        [InlineData("Rend")]
        [InlineData("Draconic Frenzy")]
        [InlineData("Ferocity")]
        [InlineData("Frightful Presence")]
        [InlineData("Stench")]
        [InlineData("regeneruje")]
        [InlineData("nie puszcza")]
        [InlineData("Pack Attack")]
        [InlineData("Sneak Attack")]
        [InlineData(" rzuca ")]
        [InlineData("przewraca")]
        [InlineData("odpycha")]
        public void AiUsesAbility(string word)
        {
            bool Has(MonsterData m) => word switch
            {
                "Constrict" => m.Constrict != null, "Rend" => m.Rend != null, "Draconic Frenzy" => m.Frenzy.Length > 0, "Ferocity" => m.Ferocity > 0,
                "Frightful Presence" or "Stench" => m.Auras.Any(a => a.Name == word), "regeneruje" => m.Regeneration > 0, "nie puszcza" => m.Strikes.Any(s => s.Effects.Any(x => x.EndsWith("grab"))),
                "Pack Attack" => m.PackAttack != null, "Sneak Attack" => m.SneakAttack != null, " rzuca " => m.Spells.Count > 0,
                "przewraca" => m.Strikes.Any(s => s.Effects.Any(x => x.EndsWith("knockdown"))), _ => m.Strikes.Any(s => s.Effects.Any(x => x.EndsWith("push")))
            };
            List<MonsterData> owners = MonsterList.All.Where(m => m.FightsOnLand && Has(m)).ToList();
            ItemSetup.Eventually(() =>
            {
                MonsterData data = owners[Dice.Roll(Dice.DiceSize.D20, 1) % owners.Count];
                int level = Math.Clamp(data.Level, 1, 20);
                Encounter e = new(new BattleGrid(12, 9), [Hero(level, 4, 4), new MonsterCombatant(MonsterList.StatblockOf(data), new GridPos(5, 4), "A"), new MonsterCombatant(MonsterList.StatblockOf(data), new GridPos(5, 5), "B"), new MonsterCombatant(MonsterList.StatblockOf(data), new GridPos(4, 5), "C")]);
                e.Start();
                for (int turn = 0; turn < 24 && e.State == EncounterState.InProgress; turn++)
                    EnemyAi.PlayTurn(e);
                return e.Log.Any(l => l.Contains(word));
            }, word);
        }

        public static IEnumerable<object[]> Groups => Enumerable.Range(0, 12).Select(g => new object[] { g });

        // Każdy potwór naprawdę walczy z drużyną swojego poziomu
        [Theory]
        [MemberData(nameof(Groups))]
        public void EveryMonsterFights(int group)
        {
            List<MonsterData> all = MonsterList.All.ToList();
            for (int i = group; i < all.Count; i += 12)
            {
                MonsterData data = all[i];
                Dice.SetSeed(i);
                int level = Math.Clamp(data.Level, 1, 20);
                PlayerCombatant hero = Hero(level, 4, 4, 60 + 30 * level);
                PlayerCombatant ally = Hero(level, 4, 6, 60 + 30 * level);
                Encounter e = new(new BattleGrid(14, 10), [hero, ally, new MonsterCombatant(MonsterList.StatblockOf(data), new GridPos(7, 4), "Pierwszy"), new MonsterCombatant(MonsterList.StatblockOf(data), new GridPos(9, 6), "Drugi")]);
                e.Start();
                for (int turn = 0; turn < 40 && e.State == EncounterState.InProgress; turn++)
                {
                    Combatant unit = e.Current;
                    int steps = 0;
                    while (e.Current == unit && EnemyAi.TakeAction(e))
                        Assert.True(++steps < 40, data.Name + ": " + string.Join("\n", e.Log.TakeLast(5)));
                    if (e.Current == unit)
                        e.EndTurn();
                    Assert.All(e.Combatants, c => Assert.InRange(c.Health.CurrentHp, 0, c.Health.MaxHp));
                }
                Assert.True(e.Log.Any(l => l.StartsWith("Pierwszy") || l.StartsWith("Drugi")), data.Name);
            }
        }

        // Balans gry: samotny bohater spotyka wyraźnie słabsze potwory, a drużyna ma pełny budżet
        [Theory]
        [InlineData(5, 3)]
        [InlineData(8, 5)]
        [InlineData(12, 9)]
        public void SoloHeroMeetsWeakerMonsters(int level, int highest)
        {
            for (int seed = 0; seed < 60; seed++)
                Assert.All(MonsterFactory.ForBiome(new Random(seed), level, Threat.Severe, Biome.Forest), m => Assert.InRange(m.Level, -1, highest));
            Assert.Contains(Enumerable.Range(0, 60), seed => MonsterFactory.ForBiome(new Random(seed), level, Threat.Severe, Biome.Forest, 4).Any(m => m.Level > highest));
        }
    }
}
