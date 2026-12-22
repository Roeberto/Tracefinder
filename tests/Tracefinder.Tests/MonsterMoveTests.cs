using System;
using System.Linq;
using Tracefinder.Character;
using Tracefinder.Combat;
using Tracefinder.Gameplay;
using Tracefinder.Items;
using Xunit;

namespace Tracefinder.Tests
{
    // Połykanie, tratowanie, szarże i reakcje obronne z Monster Core
    public class MonsterMoveTests
    {
        private static MonsterCombatant Monster(string name, int x = 6, int y = 5) => new(MonsterList.ByName(name) ?? throw new ArgumentException(name), new GridPos(x, y));

        private static PlayerCombatant Hero(int x = 5, int y = 5, Equipment.Weapon weapon = null, string cls = "Fighter", int level = 5)
        {
            PlayerCombatant hero = ItemSetup.Hero(cls, level, new GridPos(x, y), weapon ?? WeaponList.Longsword);
            hero.Health.SetMaxHp(5000);
            hero.Health.SetToMaxHp();
            return hero;
        }

        private static Encounter Fight(Combatant first, params Combatant[] others)
        {
            Encounter e = new(new BattleGrid(24, 12), new[] { first }.Concat(others).ToArray());
            e.Start();
            PassTo(e, first);
            return e;
        }

        private static void PassTo(Encounter e, Combatant unit)
        {
            for (int i = 0; i < 40 && e.Current != unit; i++)
                e.EndTurn();
            Assert.Equal(unit, e.Current);
        }

        // Tyranozaur, który już kogoś połknął
        private static (MonsterCombatant, PlayerCombatant, Encounter) Swallowed(Equipment.Weapon weapon = null, string cls = "Fighter", params Combatant[] others)
        {
            for (int i = 0; i < 300; i++)
            {
                MonsterCombatant rex = Monster("Tyrannosaurus");
                PlayerCombatant hero = Hero(weapon: weapon, cls: cls);
                Encounter e = Fight(rex, others.Prepend(hero).ToArray());
                rex.Hold(hero, false);
                Assert.Null(e.SwallowRefusal());
                Assert.True(e.UseSwallow().Success);
                if (hero.SwallowedBy == rex)
                    return (rex, hero, e);
            }
            throw new InvalidOperationException("Nie udało się nikogo połknąć.");
        }

        [Fact]
        public void EverySwallowerAndTramplerHasCompleteData()
        {
            Assert.Equal(21, MonsterList.All.Count(m => m.Swallow != null));
            Assert.Equal(19, MonsterList.All.Count(m => m.Trample != null));
            foreach (Statblock s in MonsterList.All.Select(MonsterList.StatblockOf))
            {
                if (s.Swallow != null)
                    Assert.True(s.Swallow.Rupture > 0 && s.Swallow.Damage.Count > 0 && s.Swallow.Damage.All(d => DiceFormula.Roll(d.Formula) > 0), s.Name);
                if (s.Trample != null)
                    Assert.Contains(s.Strikes, k => k.Name.Equals(s.Trample.Strike, StringComparison.OrdinalIgnoreCase));
                if (s.Knacks.ContainsKey("impaling-charge"))
                    Assert.Contains(s.Strikes, k => k.Name == "Horn");
                if (s.Knacks.ContainsKey("lunging-bite") || s.Knacks.ContainsKey("sinful-bite"))
                    Assert.Contains(s.Strikes, k => k.Name == "Jaws");
            }
        }

        [Fact]
        public void SwallowedUnitIsCutOffFromTheFight()
        {
            PlayerCombatant friend = Hero(8, 8);
            (MonsterCombatant rex, PlayerCombatant hero, Encounter e) = Swallowed(null, "Fighter", friend);
            Assert.Equal(rex.Position, hero.Position);
            Assert.True(hero.Health.CurrentHp < hero.Health.MaxHp);
            Assert.Null(rex.Held);
            Assert.True(hero.IsHeld && hero.CannotMove && hero.IsOffGuard);
            Assert.Same(rex, e.UnitAt(rex.Position));
            Assert.False(e.CanAttack(rex, hero));
            Assert.True(e.CanAttack(hero, rex));
            // W środku jest miejsce na jedną ofiarę największego rozmiaru
            rex.Hold(friend, false);
            Assert.NotNull(e.SwallowRefusal());
            friend.BreakHold();

            // Potwór niesie ofiarę ze sobą
            rex.Position = new GridPos(12, 5);
            Assert.Equal(rex.Position, hero.Position);
            Assert.Same(rex, hero.SwallowedBy);

            PassTo(e, hero);
            Assert.Equal(2, hero.Actions.MainActions);
            int hp = hero.Health.CurrentHp;
            e.EndTurn();
            Assert.True(hero.Health.CurrentHp < hp);
        }

        [Fact]
        public void OnlyLightWeaponsFitInside()
        {
            (MonsterCombatant rex, PlayerCombatant hero, Encounter e) = Swallowed();
            StrikeOption sword = hero.Strikes.First(s => s.Weapon == WeaponList.Longsword);
            StrikeOption fist = hero.Strikes.First(s => s.Weapon.Category == WeaponCategory.Unarmed);
            Assert.NotNull(e.StrikeReach(hero, rex, sword).Refusal);
            Assert.Null(e.StrikeReach(hero, rex, fist).Refusal);
            (rex, hero, e) = Swallowed(WeaponList.Dagger);
            Assert.Null(e.StrikeReach(hero, rex, hero.Strikes.First(s => s.Weapon == WeaponList.Dagger)).Refusal);
        }

        [Fact]
        public void EscapeRuptureAndDeathSetTheVictimFree()
        {
            ItemSetup.Eventually(() =>
            {
                (_, PlayerCombatant hero, Encounter e) = Swallowed();
                PassTo(e, hero);
                e.Escape();
                if (hero.SwallowedBy != null)
                    return false;
                Assert.False(hero.IsHeld);
                Assert.Same(hero, e.UnitAt(hero.Position));
                Assert.DoesNotContain(hero.Effects, x => x.Name == Encounter.SwallowName);
                return true;
            }, "ucieczka");

            (MonsterCombatant rex, PlayerCombatant cut, Encounter fight) = Swallowed();
            fight.DealDamage(null, rex, [new DamagePart(25, "slashing")]);
            fight.DealDamage(null, rex, [new DamagePart(60, "bludgeoning")]);
            Assert.Same(rex, cut.SwallowedBy);
            fight.DealDamage(null, rex, [new DamagePart(26, "slashing")]);
            Assert.Null(cut.SwallowedBy);
            Assert.NotEqual(rex.Position, cut.Position);
            Assert.Empty(rex.Swallowed);

            PlayerCombatant friend = Hero(7, 5);
            (rex, cut, fight) = Swallowed(null, "Fighter", friend, Monster("Wolf", 20, 10));
            PassTo(fight, friend);
            rex.Health.TakeDamage(rex.Health.CurrentHp - 1);
            ItemSetup.Eventually(() =>
            {
                if (fight.Current != friend || !friend.Actions.CanUseMainAction(1))
                    PassTo(fight, friend);
                fight.Strike(rex, friend.Strikes[0]);
                if (!rex.IsOut)
                    fight.EndTurn();
                return rex.IsOut;
            }, "śmierć potwora");
            Assert.Null(cut.SwallowedBy);
        }

        [Fact]
        public void SwallowedCasterHealsSelfAndBurnsMonster()
        {
            (MonsterCombatant rex, PlayerCombatant cleric, Encounter e) = Swallowed(null, "Cleric");
            PassTo(e, cleric);
            Assert.Same(cleric, e.SpellTargetAt(SpellList.Heal, cleric.Position));
            Assert.Same(cleric, e.PatientAt(cleric.Position));
            Spell hostile = SpellList.All.First(s => s.IsCantrip && s.IsHostile && s.WorksInCombat && s.RangeFeet > 0 && s.Area == null);
            Assert.Same(rex, e.SpellTargetAt(hostile, cleric.Position));
        }

        [Fact]
        public void TrampleHitsEveryoneOnTheWay()
        {
            MonsterCombatant mammoth = Monster("Mammoth", 2, 5);
            PlayerCombatant a = Hero(5, 5), b = Hero(8, 5), away = Hero(20, 11);
            Encounter e = Fight(mammoth, a, b, away);
            (var path, var victims) = e.PlanTrample();
            Assert.Equal([a, b], victims.OrderBy(v => v.Position.X));
            Assert.Null(e.UnitAt(path[^1]));
            Assert.True(e.UseTrample().Success);
            Assert.Equal(0, mammoth.Actions.MainActions);
            Assert.Equal(path[^1], mammoth.Position);
            Assert.Equal(away.Health.MaxHp, away.Health.CurrentHp);
            ItemSetup.Eventually(() =>
            {
                MonsterCombatant other = Monster("Mammoth", 2, 5);
                PlayerCombatant c = Hero(5, 5), d = Hero(8, 5);
                Fight(other, c, d).UseTrample();
                return c.Health.CurrentHp < 5000 && d.Health.CurrentHp < 5000;
            }, "tratowanie");
        }

        [Fact]
        public void PounceMovesAndStrikesForOneAction()
        {
            MonsterCombatant tiger = Monster("Tiger", 2, 5);
            PlayerCombatant hero = Hero(6, 5);
            Encounter e = Fight(tiger, hero);
            Assert.True(e.UseCharge(hero).Success);
            Assert.True(BattleGrid.DistanceFeet(tiger, hero) <= 5);
            Assert.Equal((2, 1), (tiger.Actions.MainActions, tiger.Actions.AttacksThisTurn));
        }

        [Fact]
        public void ImpalingChargeKeepsHold()
        {
            ItemSetup.Eventually(() =>
            {
                MonsterCombatant dragon = Monster("Horned Dragon (Young)", 2, 5);
                PlayerCombatant hero = Hero(7, 5);
                Encounter e = Fight(dragon, hero);
                Assert.True(e.UseCharge(hero).Success);
                if (hero.HeldBy != dragon)
                    return false;
                Assert.False(e.UseCharge(hero).Success);
                for (int i = 0; i < 6; i++)
                    e.EndTurn();
                return hero.HeldBy == dragon;
            }, "nadzianie");
        }

        [Fact]
        public void DashGivesTwoMovesAndSurgeIsLimited()
        {
            MonsterCombatant horse = Monster("Riding Horse", 1, 5);
            Encounter e = Fight(horse, Hero(22, 5));
            int speed = horse.SpeedFeet;
            Assert.True(e.UseDash().Success);
            Assert.Equal((1, 2, speed + 10), (horse.Actions.MainActions, horse.Actions.FreeMoves, horse.SpeedFeet));

            MonsterCombatant drake = Monster("River Drake", 1, 5);
            e = Fight(drake, Hero(22, 5));
            Assert.True(e.UseDash().Success && e.UseDash().Success && e.UseDash().Success);
            PassTo(e, drake);
            e.EndTurn();
            PassTo(e, drake);
            Assert.False(e.UseDash().Success);
        }

        [Fact]
        public void ThrashStrikesEveryoneWithSamePenalty()
        {
            MonsterCombatant worm = Monster("Cave Worm");
            PlayerCombatant[] heroes = [Hero(5, 5), Hero(7, 5), Hero(6, 6), Hero(20, 11)];
            Encounter e = Fight(worm, heroes);
            Assert.Equal(3, e.ThrashTargets());
            Assert.True(e.UseThrash().Success);
            Assert.Equal((1, 3), (worm.Actions.MainActions, worm.Actions.AttacksThisTurn));
        }

        [Fact]
        public void LungingBiteReachesTwentyFeet()
        {
            MonsterCombatant dragon = Monster("Mirage Dragon (Young)", 2, 5);
            PlayerCombatant near = Hero(6, 5), far = Hero(8, 5);
            Encounter e = Fight(dragon, near, far);
            Assert.False(e.UseLungingBite(far).Success);
            Assert.True(e.UseLungingBite(near).Success);
            Assert.Equal(1, dragon.Actions.MainActions);
        }

        [Fact]
        public void CroakFrightensOnce()
        {
            ItemSetup.Eventually(() =>
            {
                MonsterCombatant scout = Monster("Boggard Scout");
                PlayerCombatant hero = Hero(level: 1);
                Encounter e = Fight(scout, hero);
                Assert.True(e.UseCroak().Success);
                Assert.False(e.UseCroak().Success);
                return hero.LingeringValue(Condition.Frightened) == 1;
            }, "Terrifying Croak");
        }

        [Fact]
        public void ConstructArmorBreaksBelowHalf()
        {
            MonsterCombatant armor = Monster("Animated Armor");
            Encounter e = Fight(armor, Hero());
            int intact = armor.ArmorClass, hp = armor.Health.CurrentHp;
            e.DealDamage(null, armor, [new DamagePart(8, "bludgeoning")]);
            Assert.Equal(hp, armor.Health.CurrentHp);
            e.DealDamage(null, armor, [new DamagePart(10, "bludgeoning")]);
            Assert.Equal((hp - 1, intact), (armor.Health.CurrentHp, armor.ArmorClass));
            e.DealDamage(null, armor, [new DamagePart(10, "bludgeoning")], critical: true);
            Assert.Equal((hp - 2, 13), (armor.Health.CurrentHp, armor.ArmorClass));
            e.DealDamage(null, armor, [new DamagePart(3, "bludgeoning")]);
            Assert.Equal(hp - 5, armor.Health.CurrentHp);
        }

        [Fact]
        public void FormationNeedsTwoNeighbours()
        {
            MonsterCombatant first = Monster("Hobgoblin Soldier", 10, 5), second = Monster("Hobgoblin Soldier", 11, 5), third = Monster("Hobgoblin Soldier", 11, 6);
            PlayerCombatant hero = Hero(2, 5);
            Encounter e = Fight(hero, first, second, third);
            e.Stride(new GridPos(3, 5));
            Assert.Equal(first.BaseArmorClass + 1, first.ArmorClass);
            third.Position = new GridPos(20, 10);
            e.Stride(new GridPos(4, 5));
            Assert.Equal(first.BaseArmorClass, first.ArmorClass);
        }

        [Fact]
        public void AllAroundVisionPreventsFlanking()
        {
            foreach ((string name, bool flanked) in new[] { ("Medusa", false), ("Wolf", true) })
            {
                MonsterCombatant monster = Monster(name);
                PlayerCombatant left = Hero(5, 5), right = Hero(7, 5);
                Encounter e = Fight(left, right, monster);
                Assert.Equal(flanked, e.IsFlanked(left, monster));
            }
        }

        // Każda reakcja obronna smoków zdarza się naprawdę i zużywa reakcję
        [Theory]
        [InlineData("Conspirator Dragon (Young)", "unika dzięki Retract Body")]
        [InlineData("Adamantine Dragon (Young)", "Resilient Form: zwykłe trafienie")]
        [InlineData("Empyreal Dragon (Young)", "Divine Deflection osłabia cios")]
        [InlineData("Diabolic Dragon (Young)", "Hell's Sting")]
        [InlineData("Mirage Dragon (Young)", "Blask łusek myli cios")]
        public void DragonsDefendThemselves(string name, string sign)
        {
            ItemSetup.Eventually(() =>
            {
                MonsterCombatant dragon = Monster(name);
                PlayerCombatant hero = Hero(level: 12);
                Encounter e = Fight(hero, dragon);
                e.Strike(dragon, hero.Strikes[0]);
                if (!e.Log.Any(l => l.Contains(sign)))
                    return false;
                Assert.Equal(0, dragon.Actions.Reaction);
                return true;
            }, name);
        }

        [Theory]
        [InlineData("Wrathspawn", "Sinful Bite")]
        [InlineData("Cave Worm", "połyka")]
        [InlineData("Tyrannosaurus", "połyka")]
        [InlineData("Mammoth", "tratuje")]
        [InlineData("Tiger", "Pounce")]
        [InlineData("Horned Dragon (Young)", "Impaling Charge")]
        [InlineData("Mirage Dragon (Young)", "Lunging Bite")]
        [InlineData("Riding Horse", "się rozpędza")]
        [InlineData("Boggard Warrior", "Terrifying Croak")]
        [InlineData("Mukradi", "Thrash")]
        public void AiUsesTheAbility(string name, string sign)
        {
            ItemSetup.Eventually(() =>
            {
                MonsterCombatant monster = Monster(name, 2, 5);
                bool close = name is "Cave Worm" or "Tyrannosaurus" or "Wrathspawn" or "Mukradi";
                int x = close ? 3 : name == "Riding Horse" ? 20 : name.EndsWith("Dragon (Young)") ? 7 : 6;
                Encounter e = Fight(monster, Hero(x, 5), Hero(x, 6));
                // Smoki zaczynają od zionięcia, a tu chodzi o to, co robią bez niego
                foreach (MonsterBurst burst in monster.Statblock.Bursts)
                    monster.StartCooldown(burst, 9);
                for (int turn = 0; turn < 3 && e.State == EncounterState.InProgress; turn++)
                {
                    if (e.Current is MonsterCombatant)
                        EnemyAi.PlayTurn(e);
                    PassTo(e, monster);
                }
                return e.Log.Any(l => l.Contains(sign));
            }, name + ": " + sign);
        }
    }
}
