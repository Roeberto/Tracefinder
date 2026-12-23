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
    // Featy z EncounterDevotedFeats: alchemik, śledczy, champion i kapłan, poziomy 12-20. Wartości z danych Foundry, packs/pf2e/feats.
    public class DevotedFeatTests
    {
        private static PlayerCombatant Hero(string cls, int level, int x, int y, string weapon = null, params string[] options)
        {
            PlayerCombatant hero = ItemSetup.Hero(cls, level, new GridPos(x, y), weapon == null ? null : WeaponList.All.First(w => w.Name == weapon), options);
            foreach (string feat in options.Where(o => FeatList.ByName(o) != null))
                Assert.True(hero.Knows(feat), feat);
            hero.Health.SetMaxHp(5000);
            hero.Health.SetToMaxHp();
            return hero;
        }

        private static MonsterCombatant Foe(int x, int y, string name = "Bandyta", int level = 1) => ItemSetup.Foe(x, y, level, 5000, null, name);

        private static MonsterCombatant Monster(string name, int x, int y)
        {
            MonsterCombatant foe = new(MonsterList.StatblockOf(MonsterList.All.First(m => m.Name == name)), new GridPos(x, y));
            foe.Health.SetMaxHp(5000);
            foe.Health.SetToMaxHp();
            return foe;
        }

        private sealed class Turncoat : PlayerCombatant
        {
            public Turncoat(PlayerCombatant hero) : base(hero.Core, hero.ClassStats, hero.Position) => Side = Side.Enemies;
        }

        private static Encounter Fight(params Combatant[] units)
        {
            Encounter e = new(new BattleGrid(24, 12), units);
            e.Start();
            ItemSetup.Return(e, units[0]);
            return e;
        }

        private static ActionResult Use(Encounter e, string name, GridPos? at = null)
        {
            ActionResult result = e.UseAction(Encounter.ActionNamed(name), at);
            Assert.True(result.Success, $"{name}: {result.Message}");
            return result;
        }

        private static void Refused(Encounter e, string name, GridPos? at = null) => Assert.False(e.UseAction(Encounter.ActionNamed(name), at).Success, name);

        private static bool Logged(Encounter e, string text) => e.Log.Any(l => l.Contains(text));

        private static int Lost(Combatant unit) => unit.Health.MaxHp - unit.Health.CurrentHp;

        private static Consumable Give(PlayerCombatant hero, string name, int count = 3)
        {
            Consumable item = ItemSetup.Item(name);
            hero.Core.Infused[item.Name] = count;
            return item;
        }

        private static Spell Known(PlayerCombatant hero, string name)
        {
            Spell spell = SpellList.Named(name);
            for (int rank = 1; rank <= 10; rank++)
                hero.Core.KnownSpells.TryAdd(rank, new());
            hero.Core.KnownSpells[Math.Max(spell.BaseRank, 1)].Add(spell.Id);
            return spell;
        }

        private static string Throw(Encounter e, Consumable bomb, Combatant target)
        {
            ActionResult result = e.ThrowBomb(bomb, target);
            Assert.True(result.Success, result.Message);
            return result.Message;
        }

        private static ActionResult Cast(Encounter e, Spell spell, Combatant target, int? rank = null, int? actions = null)
        {
            ActionResult result = e.CastSpell(spell, target, rank, actions);
            Assert.True(result.Success, result.Message);
            return result;
        }

        private static readonly Spell Harm = SpellList.Named("Harm"), Hands = SpellList.Named("Lay on Hands");

        private static PlayerCombatant Champion(string cause, int x, int y, params string[] options) 
        {
            PlayerCombatant hero = Hero("Champion", 20, x, y, "Longsword", [cause, .. cause == "Desecration" ? new[] { "Urgathoa", "Unholy" } : [], .. options]);
            // Złe sprawy odblokowuje dopiero bóstwo, a pomocnik wybiera sprawę wcześniej
            BuildChoice open = hero.Build.Choices.First(c => c.Owner.Name == "Cause");
            hero.Core.Choices[open.Key] = hero.Build.OptionsFor(open).First(v => v.Label == cause).Value;
            Assert.True(hero.Knows(cause), cause);
            return hero;
        }

        private static PlayerCombatant Shielded(PlayerCombatant hero)
        {
            hero.Core.TakeShield(ShopCatalog.SteelShield);
            return hero;
        }

        private static PlayerCombatant Cleric(params string[] options) => Hero("Cleric", 20, 5, 5, "Longsword", options);

        private static void Kill(Combatant unit)
        {
            unit.Health.Restore(0, 9, 0, 0);
            Assert.True(unit.Health.IsDead);
        }

        // ---------- champion ----------

        // Wróg bije sojusznika albo championa, a ten odpowiada reakcją i dostaje swoją turę
        private static (Encounter E, PlayerCombatant Hero, MonsterCombatant Foe, PlayerCombatant Ally)? Provoked(string cause, bool self, params string[] feats)
        {
            PlayerCombatant champion = Champion(cause, 5, 5, feats), ally = Hero("Wizard", 10, 5, 6);
            MonsterCombatant foe = Foe(6, 5, level: 14);
            Encounter e = Fight(champion, foe, ally);
            ItemSetup.Return(e, foe);
            e.Strike(self ? champion : ally, foe.Strikes[0]);
            if (champion.Memory.Provoker != foe)
                return null;
            ItemSetup.Return(e, champion);
            return (e, champion, foe, ally);
        }

        [Fact]
        public void BlessedCounterstrikeOpensFoe()
        {
            PlayerCombatant calm = Champion("Justice", 5, 5, "Blessed Counterstrike");
            MonsterCombatant idle = Foe(6, 5);
            Refused(Fight(calm, idle), "Blessed Counterstrike", idle.Position);
            ItemSetup.Eventually(() =>
            {
                if (Provoked("Justice", false, "Blessed Counterstrike", "Instrument of Zeal") is not var (e, hero, foe, _))
                    return false;
                Use(e, "Blessed Counterstrike", foe.Position);
                Refused(e, "Blessed Counterstrike", foe.Position);
                return hero.Memory.LastStrike.Critical && foe.Has(Condition.Slowed) && foe.Effects.Any(x => x.Modifiers.Any(m => m.Kind == "strikeweak" && m.Value == 10));
            }, "Blessed Counterstrike");
        }

        [Fact]
        public void CounterstrikeWeaknessAddsDamage()
        {
            int Hit(bool open)
            {
                Dice.SetSeed(3);
                PlayerCombatant hero = Champion("Justice", 5, 5), ally = Hero("Fighter", 10, 6, 6, "Longsword");
                MonsterCombatant foe = Foe(6, 5);
                Encounter e = Fight(ally, hero, foe);
                if (open)
                {
                    ActiveEffect effect = new() { Name = "Blessed Counterstrike", Source = hero, End = EffectEnd.Never };
                    effect.Modifiers.Add(new EffectModifier("strikeweak", [], 10));
                    foe.AddEffect(effect);
                }
                Dice.SetSeed(9);
                e.Strike(foe, ally.Strikes[0]);
                return Lost(foe);
            }
            Assert.True(Hit(false) > 0);
            Assert.Equal(10, Hit(true) - Hit(false));
        }

        [Fact]
        public void GruesomeStrikeAndSlaughter()
        {
            ItemSetup.Eventually(() =>
            {
                if (Provoked("Desecration", true, "Gruesome Strike", "Instrument of Slaughter") is not var (e, hero, foe, _))
                    return false;
                Use(e, "Gruesome Strike", foe.Position);
                Refused(e, "Gruesome Strike", foe.Position);
                return hero.Memory.LastStrike.Critical && foe.Has(Condition.Drained) && foe.Persistent.TryGetValue("bleed", out PersistentDamage bleed) && bleed.Formula == "2d8";
            }, "Gruesome Strike");
            PlayerCombatant calm = Champion("Desecration", 5, 5, "Gruesome Strike");
            MonsterCombatant idle = Foe(6, 5);
            Refused(Fight(calm, idle), "Gruesome Strike", idle.Position);
        }

        [Fact]
        public void SwiftRetributionQuickens()
        {
            ItemSetup.Eventually(() => Provoked("Justice", false, "Swift Retribution") is var (_, hero, _, _) && hero.Actions.HasteActions == 1, "Swift Retribution");
        }

        [Fact]
        public void DivineReflexesGiveSpareReaction()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant champion = Champion("Justice", 5, 5, "Divine Reflexes"), ally = Hero("Wizard", 10, 5, 6);
                MonsterCombatant foe = Foe(6, 5, level: 14);
                Encounter e = Fight(champion, foe, ally);
                ItemSetup.Return(e, foe);
                Assert.Contains("Divine Reflexes", champion.Memory.SpareReactions);
                e.Strike(ally, foe.Strikes[0]);
                return champion.Memory.Provoker == foe && champion.Actions.Reaction == 1 && champion.Memory.SpareReactions.Count == 0;
            }, "Divine Reflexes");
        }

        [Fact]
        public void ChampionAurasProtectAllies()
        {
            PlayerCombatant champion = Champion("Justice", 5, 5, "Aura of Determination", "Aura of Life", "Aura of Righteousness", "Aura of Faith", "Iomedae", "Holy");
            PlayerCombatant near = Hero("Fighter", 10, 6, 6, "Longsword"), far = Hero("Fighter", 10, 15, 5, "Longsword");
            Encounter e = Fight(champion, near, far, Foe(20, 5));
            Assert.Equal(near.SaveBonus(SaveType.Will) + 1, near.SaveBonus(SaveType.Will, "mental"));
            Assert.Equal(far.SaveBonus(SaveType.Will), far.SaveBonus(SaveType.Will, "mental"));
            Assert.Equal(5, near.Resistance("void"));
            Assert.Equal(0, far.Resistance("void"));
            Assert.Equal(5, near.Resistance("slashing", ["unholy"]));
            Assert.Equal(0, near.Resistance("slashing", ["holy"]));
        }

        [Fact]
        public void AuraOfFaithMakesStrikesHoly()
        {
            int Hit(params string[] feats)
            {
                Dice.SetSeed(3);
                PlayerCombatant champion = Champion("Justice", 5, 5, ["Iomedae", "Holy", .. feats]), ally = Hero("Fighter", 10, 6, 6, "Longsword");
                MonsterCombatant fiend = Monster("Imp", 6, 5);
                Encounter e = Fight(ally, champion, fiend);
                fiend.IsProne = true;
                Dice.SetSeed(9);
                e.Strike(fiend, ally.Strikes[0]);
                return Lost(fiend);
            }
            Assert.True(Hit() > 0);
            Assert.True(Hit("Aura of Faith") > Hit());
        }

        [Fact]
        public void DivineWallSlowsFoes()
        {
            int Cost(params string[] feats)
            {
                Dice.SetSeed(3);
                PlayerCombatant champion = Shielded(Champion("Justice", 5, 5, feats));
                MonsterCombatant foe = Foe(6, 5);
                Encounter e = Fight(foe, champion);
                return e.StrideTargets().Count;
            }
            Assert.True(Cost("Divine Wall") < Cost());
        }

        [Fact]
        public void ShieldOfGraceSplitsWound()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant champion = Shielded(Champion("Desecration", 5, 5, "Shield Block", "Shield Warden", "Shield of Grace")), ally = Hero("Wizard", 10, 5, 6);
                MonsterCombatant foe = Foe(6, 5, level: 14);
                Encounter e = Fight(champion, foe, ally);
                e.RaiseShield();
                ItemSetup.Return(e, foe);
                e.Strike(ally, foe.Strikes[0]);
                return Logged(e, "przejmuje") && Lost(champion) > 0 && Lost(ally) - Lost(champion) is 0 or 1;
            }, "Shield of Grace");
        }

        [Fact]
        public void RejuvenatingTouchRenewsEveryTurn()
        {
            PlayerCombatant champion = Champion("Justice", 5, 5, "Rejuvenating Touch"), ally = Hero("Wizard", 10, 5, 6);
            Encounter e = Fight(champion, ally, Foe(20, 5));
            ally.Health.TakeDamage(100);
            Cast(e, Hands, ally);
            Assert.Equal(10, ally.TemporaryHp);
            ally.AbsorbWithTemporaryHp(10);
            ItemSetup.Return(e, ally);
            Assert.Equal(10, ally.TemporaryHp);
            for (int i = 0; i < 11; i++)
                ItemSetup.Return(e, ally);
            Assert.Equal(0, ally.TemporaryHp);
        }

        [Fact]
        public void UltimateMercyRaisesFallen()
        {
            PlayerCombatant champion = Champion("Justice", 5, 5, "Ultimate Mercy"), ally = Hero("Wizard", 10, 5, 6);
            Encounter e = Fight(champion, ally, Foe(20, 5));
            Refused(e, "Ultimate Mercy");
            Kill(ally);
            e.EndTurn();
            ItemSetup.Return(e, champion);
            Use(e, "Ultimate Mercy");
            Assert.False(ally.IsOut);
            Assert.Equal(61, ally.Health.CurrentHp);
            Assert.Equal(1, ally.Health.Wounded);

            Kill(ally);
            for (int i = 0; i < 3; i++)
                ItemSetup.Return(e, champion);
            Refused(e, "Ultimate Mercy");
        }

        [Fact]
        public void AfflictionMercyCuresPoison()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant champion = Champion("Justice", 5, 5, "Mercy", "Affliction Mercy"), ally = Hero("Wizard", 10, 5, 6);
                Encounter e = Fight(champion, ally, Foe(20, 5));
                ally.Afflictions.Add(new Affliction { Item = ItemSetup.Item("Giant Centipede Venom"), Source = null, Dc = 17, RoundsLeft = 6, Stage = 1 });
                Use(e, "Mercy");
                Cast(e, Hands, ally);
                return ally.Afflictions.Count == 0;
            }, "Affliction Mercy");
        }

        [Fact]
        public void SacredDefenderEndures()
        {
            int Taken(string attacker, params string[] feats)
            {
                PlayerCombatant champion = Champion("Justice", 5, 5, ["Iomedae", "Holy", .. feats]);
                MonsterCombatant foe = Monster(attacker, 6, 5);
                Encounter e = Fight(champion, foe);
                return e.DealDamage(foe, champion, [new DamagePart(50, "slashing")]);
            }
            Assert.Equal(5, Taken("Goblin Warrior") - Taken("Goblin Warrior", "Sacred Defender"));
            Assert.Equal(10, Taken("Imp") - Taken("Imp", "Sacred Defender"));
            for (int seed = 0; seed < 80; seed++)
            {
                Dice.SetSeed(seed);
                PlayerCombatant champion = Champion("Justice", 5, 5, "Sacred Defender");
                MonsterCombatant weak = Foe(6, 5);
                Encounter e = Fight(weak, champion);
                e.Strike(champion, weak.Strikes[0]);
                Assert.False(weak.Memory.LastStrike?.Hit == true);
            }
        }

        [Fact]
        public void ShieldParagonKeepsShieldUp()
        {
            PlayerCombatant champion = Shielded(Champion("Justice", 5, 5, "Shield Paragon"));
            Encounter e = Fight(champion, Foe(20, 5));
            Assert.True(champion.ShieldRaised);
            ItemSetup.Return(e, champion);
            Assert.True(champion.ShieldRaised);
        }

        [Fact]
        public void SwiftParagonEscortsAllies()
        {
            bool Provokes(params string[] feats)
            {
                Dice.SetSeed(3);
                PlayerCombatant champion = Champion("Justice", 5, 7, feats), ally = Hero("Wizard", 10, 5, 6);
                Turncoat guard = new(Hero("Fighter", 10, 6, 6, "Longsword"));
                Encounter e = Fight(ally, champion, guard);
                e.Stride(new GridPos(3, 6));
                return Logged(e, "Reactive Strike!");
            }
            Assert.True(Provokes());
            Assert.False(Provokes("Swift Paragon"));
            PlayerCombatant swift = Champion("Justice", 5, 5, "Swift Paragon");
            Encounter own = Fight(swift, Foe(20, 5));
            ItemSetup.Return(own, swift);
            Assert.Equal(1, swift.Actions.FreeMoves);
        }

        // ---------- kapłan ----------

        [Fact]
        public void HealShapesHelpMore()
        {
            PlayerCombatant hero = Cleric("Defensive Recovery", "Ebb and Flow", "Echoing Channel"), ally = Hero("Fighter", 10, 6, 5), second = Hero("Fighter", 10, 5, 7);
            Known(hero, "Heal");
            MonsterCombatant undead = ItemSetup.Foe(8, 5, 5, 5000, MonsterFactory.Ghoul);
            Encounter e = Fight(hero, ally, second, undead);
            void Wound()
            {
                foreach (Combatant unit in new[] { ally, second })
                {
                    unit.Health.SetToMaxHp();
                    unit.Health.TakeDamage(1000);
                }
                ItemSetup.Return(e, hero);
            }
            Wound();
            int armor = ally.ArmorClass;
            Use(e, "Defensive Recovery");
            Cast(e, SpellList.Heal, ally, 8, 1);
            Assert.Equal(armor + 2, ally.ArmorClass);

            Wound();
            Use(e, "Ebb and Flow");
            int before = Lost(undead);
            Cast(e, SpellList.Heal, ally, 8, 2);
            Assert.True(Lost(ally) < 1000);
            Assert.Contains(e.Log, l => l.Contains("Ebb and Flow: " + undead.Name));

            Wound();
            Use(e, "Echoing Channel");
            Cast(e, SpellList.Heal, ally, 8, 2);
            Assert.True(Lost(ally) < 1000 && Lost(second) < 1000);
        }

        [Fact]
        public void SpellshapeChannelIsFree()
        {
            PlayerCombatant hero = Cleric("Spellshape Channel", "Defensive Recovery");
            Encounter e = Fight(hero, Foe(20, 5));
            Use(e, "Defensive Recovery");
            Assert.Equal(3, hero.Actions.MainActions);
        }

        [Fact]
        public void FastChannelSavesAction()
        {
            foreach (bool fast in new[] { false, true })
            {
                PlayerCombatant hero = Cleric(fast ? ["Healing Font", "Fast Channel"] : ["Healing Font"]);
                Encounter e = Fight(hero, Hero("Fighter", 10, 6, 5), Foe(20, 5));
                Assert.Equal(fast ? 2 : 3, e.SpellCost(SpellList.Heal, 3));
                Assert.True(e.CastSpell(SpellList.Heal, null, null, 3).Success);
                Assert.Equal(fast ? 1 : 0, hero.Actions.MainActions);
                Assert.Equal(fast, e.CastSpell(SpellList.Heal, hero, null, 1).Success);
            }
        }

        [Fact]
        public void ChannelingBlockHardensShield()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Shielded(Cleric("Shield Block", "Channeling Block", "Healing Font"));
                MonsterCombatant foe = Foe(6, 5, level: 20);
                Encounter e = Fight(hero, foe);
                Refused(e, "Channeling Block");
                e.RaiseShield();
                Use(e, "Channeling Block");
                int spent = hero.Core.FontSlotsUsed;
                ItemSetup.Return(e, foe);
                e.Strike(hero, foe.Strikes[0]);
                return Logged(e, "Channeling Block: twardość") && hero.Core.FontSlotsUsed == spent + 1;
            }, "Channeling Block");
        }

        [Fact]
        public void EmblazonAntimagicGuardsAgainstSpells()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Shielded(Cleric("Shield Block", "Emblazon Armament", "Emblazon Antimagic"));
                Turncoat mage = new(Hero("Wizard", 20, 8, 5));
                Known(mage, "Fireball");
                Encounter e = Fight(hero, mage);
                e.RaiseShield();
                ItemSetup.Return(e, mage);
                Assert.True(e.CastSpellAt(SpellList.Named("Fireball"), hero.Position).Success);
                return Logged(e, "blokuje tarczą");
            }, "Emblazon Antimagic");
        }

        [Fact]
        public void SappingSymbolAndInviolable()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Cleric("Raise Symbol", "Sapping Symbol", "Inviolable");
                MonsterCombatant foe = Foe(6, 5, level: 18);
                Encounter e = Fight(hero, foe);
                Use(e, "Raise Symbol");
                ItemSetup.Return(e, foe);
                e.Strike(hero, foe.Strikes[0]);
                return foe.Has(Condition.Enfeebled) && Lost(foe) is >= 3 and <= 18;
            }, "Sapping Symbol");
        }

        [Fact]
        public void SharedReplenishmentReachesAlly()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Cleric("Iomedae", "Replenishment of War", "Shared Replenishment"), ally = Hero("Fighter", 10, 5, 6);
                MonsterCombatant foe = Foe(6, 5);
                Encounter e = Fight(hero, ally, foe);
                hero.GainTemporaryHp(50);
                e.Strike(foe, hero.Strikes[0]);
                return ally.TemporaryHp is 10 or 20;
            }, "Shared Replenishment");
        }

        [Fact]
        public void DeitysProtectionFollowsDomainSpell()
        {
            PlayerCombatant hero = Cleric("Iomedae", "Domain Initiate", "Deity's Protection");
            PlayerCombatant ally = Hero("Fighter", 10, 6, 5);
            Encounter e = Fight(hero, ally, Foe(7, 6));
            Spell domain = SpellList.All.First(s => s.IsFocus && s.Traits.Contains("cleric") && s.WorksInCombat && !s.IsHostile && s.Area == null && s.Script == null && s.Actions >= 1);
            Assert.True(e.CastSpell(domain, hero).Success || e.CastSpell(domain, ally).Success, domain.Name);
            Assert.Equal(10, hero.Resistance("fire"));
        }

        [Fact]
        public void LastingArmamentLasts()
        {
            foreach (bool lasting in new[] { false, true })
            {
                PlayerCombatant hero = Cleric(lasting ? ["Iomedae", "Holy", "Sanctify Armament", "Lasting Armament"] : ["Iomedae", "Holy", "Sanctify Armament"]);
                Encounter e = Fight(hero, Foe(20, 5));
                Use(e, "Sanctify Armament");
                ItemSetup.Return(e, hero);
                Assert.Equal(lasting, hero.Effects.Any(x => x.Name == "Sanctify Armament"));
            }
        }

        [Fact]
        public void PremonitionOfClarityIsShared()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Cleric("Premonition of Clarity", "Shared Clarity"), ally = Hero("Fighter", 10, 5, 6);
                Turncoat mage = new(Hero("Wizard", 20, 8, 5));
                Spell fear = Known(mage, "Fear");
                Encounter e = Fight(hero, ally, mage);
                ItemSetup.Return(e, mage);
                Assert.True(e.CastSpell(fear, hero, 9).Success);
                return Logged(e, $"{hero.Name}: Premonition of Clarity") && Logged(e, $"{ally.Name}: Premonition of Clarity");
            }, "Shared Clarity");
        }

        [Fact]
        public void EternalAurasSurroundCleric()
        {
            PlayerCombatant hero = Cleric("Eternal Blessing"), ally = Hero("Fighter", 10, 7, 5, "Longsword"), far = Hero("Fighter", 10, 12, 5, "Longsword");
            Encounter e = Fight(hero, ally, far, Foe(20, 5));
            for (int i = 0; i < 12; i++)
                ItemSetup.Return(e, hero);
            Assert.Equal(far.AttackBonus(far.Strikes[0], false) + 1, ally.AttackBonus(ally.Strikes[0], false));
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant dread = Cleric("Eternal Bane");
                MonsterCombatant foe = Foe(7, 5);
                int before = foe.AttackBonus(foe.Strikes[0], false);
                Encounter fight = Fight(dread, foe);
                ItemSetup.Return(fight, foe);
                return Logged(fight, "Eternal Bane: ") && foe.AttackBonus(foe.Strikes[0], false) == before - 1;
            }, "Eternal Bane");
        }

        [Fact]
        public void ReboundingSmiteFindsAnother()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Cleric("Harmful Font", "Channel Smite", "Rebounding Smite");
                Known(hero, "Harm");
                MonsterCombatant foe = Foe(6, 5, level: 20), other = Foe(5, 6, "Zbój");
                Encounter e = Fight(hero, foe, other);
                Use(e, "Channel Smite", foe.Position);
                return !hero.Memory.LastStrike.Hit && Lost(other) > 0 && Lost(foe) == 0;
            }, "Rebounding Smite");
        }

        [Fact]
        public void ResurrectionistKeepsHealing()
        {
            PlayerCombatant hero = Cleric("Healing Font", "Resurrectionist"), ally = Hero("Fighter", 10, 5, 6);
            Encounter e = Fight(hero, ally, Foe(20, 5));
            ally.Health.TakeDamage(5000);
            Assert.True(ally.Health.Dying > 0);
            Cast(e, SpellList.Heal, ally, null, 2);
            int healed = ally.Health.CurrentHp;
            ItemSetup.Return(e, ally);
            Assert.Equal(healed + 5, ally.Health.CurrentHp);
        }

        [Fact]
        public void AvatarAnswersCriticalHit()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Cleric("Iomedae", "Avatar's Protection");
                Known(hero, "Avatar");
                MonsterCombatant foe = Foe(6, 5, level: 20);
                Encounter e = Fight(hero, foe);
                hero.Health.TakeDamage(3000);
                ItemSetup.Return(e, foe);
                e.Strike(hero, foe.Strikes[0]);
                return hero.Form != null && !foe.Memory.LastStrike.Critical && hero.Core.FreeSlots(10) == 0;
            }, "Avatar's Protection");
        }

        [Fact]
        public void MakerOfMiraclesAddsSlot()
        {
            Assert.Equal(1, Cleric("Avatar's Protection").Core.FreeSlots(10));
            Assert.Equal(2, Cleric("Maker of Miracles").Core.FreeSlots(10));
        }

        // ---------- śledczy ----------

        [Fact]
        public void EmpiricistsEyeAndDidacticStrikeHelpTeam()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Investigator", 20, 5, 5, "Rapier", "Shared Stratagem", "Didactic Strike", "Empiricist's Eye");
                PlayerCombatant one = Hero("Fighter", 10, 7, 5, "Longsword"), two = Hero("Fighter", 10, 6, 6, "Longsword");
                MonsterCombatant foe = Foe(6, 5);
                Encounter e = Fight(hero, one, two, foe);
                Use(e, "Empiricist's Eye", foe.Position);
                Assert.Equal(2, foe.Effects.Count(x => x.OffGuardTo != null));
                Use(e, "Devise a Stratagem", foe.Position);
                hero.Memory.StratagemRoll = 15;
                e.Strike(foe, hero.Strikes[0]);
                Assert.Equal(2, foe.Effects.Count(x => x.Name.StartsWith("Didactic Strike")));
                ItemSetup.Return(e, one);
                e.Strike(foe, one.Strikes[0]);
                return Logged(e, "Didactic Strike.") && foe.Effects.Count(x => x.Name.StartsWith("Didactic Strike")) == 1;
            }, "Didactic Strike");
        }

        [Fact]
        public void ForesightTurnsHitIntoMiss()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Investigator", 20, 5, 5, "Rapier", "Foresee Danger");
                hero.Core.Dexterity = 10;
                MonsterCombatant foe = Foe(6, 5, level: 14);
                Encounter e = Fight(foe, hero);
                e.Strike(hero, foe.Strikes[0]);
                return Logged(e, "unika dzięki Foresee Danger") && Lost(hero) == 0 && hero.Actions.Reaction == 0;
            }, "Foresee Danger");
        }

        [Fact]
        public void JustAsPlannedRollsTwice()
        {
            int Total(bool planned)
            {
                int sum = 0;
                for (int seed = 0; seed < 60; seed++)
                {
                    Dice.SetSeed(seed);
                    PlayerCombatant hero = Hero("Investigator", 12, 5, 5, "Rapier", "Just as Planned");
                    MonsterCombatant foe = Foe(6, 5);
                    Encounter e = Fight(hero, foe);
                    if (planned)
                    {
                        Use(e, "Just as Planned");
                        Refused(e, "Just as Planned");
                    }
                    Use(e, "Devise a Stratagem", foe.Position);
                    sum += hero.Memory.StratagemRoll;
                }
                return sum;
            }
            Assert.True(Total(true) > Total(false) + 60);
        }

        [Fact]
        public void KnowledgeFeatsStudyMany()
        {
            PlayerCombatant hero = Hero("Investigator", 20, 5, 5, "Rapier", "Reason Rapidly", "Just the Facts");
            MonsterCombatant one = Foe(6, 5), two = Foe(7, 5, "Zbój"), three = Foe(8, 5, "Rabuś");
            Encounter e = Fight(hero, one, two, three);
            Use(e, "Recall Knowledge", one.Position);
            Assert.Equal(3, hero.Actions.MainActions);
            Use(e, "Reason Rapidly");
            Assert.Equal(2, hero.Actions.MainActions);
            Assert.Equal(3, hero.Memory.Recalled.Count);
            Refused(e, "Reason Rapidly");
        }

        [Theory]
        [InlineData("niezdarność", Condition.Clumsy)]
        [InlineData("otępienie", Condition.Stupefied)]
        public void SurgicalShockDisorients(string kind, Condition harm)
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Hero("Investigator", 20, 5, 5, "Rapier", "Forensic Medicine", "Surgical Shock");
                MonsterCombatant foe = Foe(6, 5);
                Encounter e = Fight(hero, foe);
                Use(e, $"Surgical Shock: {kind}", foe.Position);
                if (!foe.Has(harm))
                    return false;
                Assert.InRange(foe.ConditionValue(harm), 2, 3);
                Assert.Equal(1, hero.Actions.AttacksThisTurn);
                Refused(e, $"Surgical Shock: {kind}", foe.Position);
                return true;
            }, kind);
        }

        [Fact]
        public void StrategicBypassIgnoresResistance()
        {
            int Hit(params string[] feats)
            {
                Dice.SetSeed(3);
                PlayerCombatant hero = Hero("Investigator", 20, 5, 5, "Rapier", feats);
                MonsterCombatant foe = Foe(6, 5);
                Encounter e = Fight(hero, foe);
                ActiveEffect hide = new() { Name = "skóra", Source = foe, End = EffectEnd.Never };
                hide.Modifiers.Add(new EffectModifier("res", ["physical"], 10));
                foe.AddEffect(hide);
                Use(e, "Devise a Stratagem", foe.Position);
                hero.Memory.StratagemRoll = 10;
                Dice.SetSeed(9);
                e.Strike(foe, hero.Strikes[0]);
                return Lost(foe);
            }
            PlayerCombatant sample = Hero("Investigator", 20, 5, 5, "Rapier", "Strategic Bypass");
            Assert.Equal(sample.Core.AbilityModifier(AbilityScore.Intelligence), Hit("Strategic Bypass") - Hit());
        }

        // ---------- alchemik ----------

        private static PlayerCombatant Alchemist(params string[] feats) => Hero("Alchemist", 20, 5, 5, "Dagger", feats);

        [Fact]
        public void UncannyBombsFlyFar()
        {
            foreach (bool uncanny in new[] { false, true })
            {
                PlayerCombatant hero = Alchemist(uncanny ? ["Uncanny Bombs"] : []);
                Consumable bomb = Give(hero, "Lesser Acid Flask", 60);
                int misses = 0;
                MonsterCombatant foe = Foe(16, 5);
                ActiveEffect mist = new() { Name = "mgła", Source = foe, End = EffectEnd.Never };
                mist.Conditions[Condition.Concealed] = 1;
                foe.AddEffect(mist);
                Encounter e = Fight(hero, foe);
                for (int i = 0; i < 40; i++)
                {
                    if (Throw(e, bomb, foe).Contains("nie widzi dobrze"))
                        misses++;
                    ItemSetup.Return(e, hero);
                }
                Assert.Equal(uncanny, misses == 0);
            }
        }

        [Fact]
        public void SupremeElixirCuresStun()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Alchemist("Invigorating Elixir", "Improved Invigorating Elixir", "Supreme Invigorating Elixir");
                Consumable elixir = Give(hero, "Minor Elixir of Life");
                Encounter e = Fight(hero, Foe(20, 5));
                hero.SetLingering(Condition.Stunned, 2);
                Assert.True(e.UseItem(elixir, hero).Success);
                return !hero.Has(Condition.Stunned);
            }, "Supreme Invigorating Elixir");
        }

        [Fact]
        public void DoublePoisonHoldsTwo()
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Alchemist("Double Poison");
                Consumable one = Give(hero, "Giant Centipede Venom"), two = Give(hero, "Black Adder Venom");
                MonsterCombatant foe = Foe(6, 5);
                Encounter e = Fight(hero, foe);
                CarriedWeapon held = hero.Core.EquippedWeapon;
                Assert.True(e.ApplyPoison(one, held).Success);
                ItemSetup.Return(e, hero);
                Assert.True(e.ApplyPoison(two, held).Success);
                Assert.Same(one, held.Poison);
                Assert.Same(two, held.SecondPoison);
                ItemSetup.Return(e, hero);
                e.Strike(foe, hero.Strikes[0]);
                return foe.Afflictions.Count == 2 && held.Poison == null && held.SecondPoison == null;
            }, "Double Poison");
        }

        [Fact]
        public void MutantInnervationHelpsManySkills()
        {
            PlayerCombatant hero = Alchemist("Mutant Innervation");
            Consumable mutagen = Give(hero, "Greater Cognitive Mutagen");
            Encounter e = Fight(hero, Foe(20, 5));
            Assert.True(e.UseItem(mutagen, hero).Success);
            Assert.True(hero.Bonus("skill.medicine") > 0);
        }

        [Theory]
        [InlineData("osłabienie 2", Condition.Enfeebled)]
        [InlineData("otępienie 2", Condition.Stupefied)]
        [InlineData("szybkość 15", null)]
        public void TrueDebilitatingBombHindersMore(string kind, Condition? harm)
        {
            ItemSetup.Eventually(() =>
            {
                PlayerCombatant hero = Alchemist("Debilitating Bomb", "Greater Debilitating Bomb", "True Debilitating Bomb", "Perfect Debilitation");
                Consumable bomb = Give(hero, "Lesser Acid Flask");
                MonsterCombatant foe = Foe(7, 5);
                Encounter e = Fight(hero, foe);
                int speed = foe.SpeedFeet;
                Use(e, $"Debilitating Bomb: {kind}");
                Throw(e, bomb, foe);
                return harm is Condition condition ? foe.ConditionValue(condition) == 2 : foe.SpeedFeet == speed - 15;
            }, kind);
        }

        [Fact]
        public void ExploitiveBombIgnoresResistance()
        {
            int Hit(bool exploit)
            {
                Dice.SetSeed(3);
                PlayerCombatant hero = Alchemist("Exploitive Bomb");
                Consumable bomb = Give(hero, "Greater Alchemist's Fire");
                MonsterCombatant foe = Foe(7, 5);
                Encounter e = Fight(hero, foe);
                ActiveEffect hide = new() { Name = "skóra", Source = foe, End = EffectEnd.Never };
                hide.Modifiers.Add(new EffectModifier("res", ["fire"], 5));
                foe.AddEffect(hide);
                if (exploit)
                    Use(e, "Exploitive Bomb");
                Dice.SetSeed(9);
                Throw(e, bomb, foe);
                return Lost(foe);
            }
            Assert.True(Hit(false) > 0);
            Assert.Equal(5, Hit(true) - Hit(false));
        }

        [Fact]
        public void MegaBombBlastsEveryone()
        {
            PlayerCombatant hero = Alchemist("Mega Bomb", "Quick Bomber");
            Consumable bomb = Give(hero, "Greater Alchemist's Fire");
            MonsterCombatant one = Foe(14, 5), two = Foe(18, 5, "Zbój"), far = Foe(22, 5, "Rabuś");
            Encounter e = Fight(hero, one, two, far);
            Use(e, "Mega Bomb");
            Assert.False(e.ThrowBomb(bomb, two).Success);
            Assert.Contains("Mega Bomb", Throw(e, bomb, one));
            Assert.Equal(0, hero.Actions.MainActions);
            Assert.Equal(0, Lost(hero));
            Assert.Equal(0, Lost(far));
            Assert.Contains(e.Log, l => l.Contains(one.Name) && l.Contains(two.Name));
        }

        [Fact]
        public void MiracleWorkerRaisesFallen()
        {
            PlayerCombatant hero = Alchemist("Miracle Worker"), ally = Hero("Wizard", 10, 5, 6);
            Consumable elixir = Give(hero, "Major Elixir of Life");
            Encounter e = Fight(hero, ally, Foe(20, 5));
            Refused(e, "Miracle Worker");
            Kill(ally);
            e.EndTurn();
            ItemSetup.Return(e, hero);
            Use(e, "Miracle Worker");
            Assert.Equal(1, ally.Health.CurrentHp);
            Assert.Equal(2, hero.Core.CountOf(elixir));
            Kill(ally);
            Refused(e, "Miracle Worker");
        }

        [Fact]
        public void AlchemicalRevivificationCheatsDeath()
        {
            foreach (bool drunk in new[] { false, true })
            {
                PlayerCombatant hero = Alchemist("Alchemical Revivification");
                Consumable mutagen = Give(hero, "Lesser Cognitive Mutagen");
                Encounter e = Fight(hero, Hero("Fighter", 10, 5, 6), Foe(20, 5));
                if (drunk)
                    Assert.True(e.UseItem(mutagen, hero).Success);
                Kill(hero);
                e.EndTurn();
                Assert.Equal(drunk, !hero.Health.IsDead);
                Assert.Equal(drunk, hero.Health.CurrentHp > 10);
            }
        }
    }
}
