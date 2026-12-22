using System;
using System.Collections.Generic;
using System.Linq;
using Tracefinder.Character;
using Tracefinder.Gameplay;
using Tracefinder.Items;

namespace Tracefinder.Combat
{
    // Talizmany w walce. Te z wyzwalaczem odpalają same przy pierwszej okazji (chyba że gracz je oszczędza), pozostałe są akcjami.
    // Źródło: Foundry pf2e v14-dev, packs/pf2e/equipment.
    public partial class Encounter
    {
        private const string KnotName = "Murderer's Knot";
        private const string EchoKind = "echo"; // Mummified Bat
        private const string WaterWalkKind = "waterwalk";
        private const string NimbleKind = "nimble"; // Feather Step Stone
        private const string FullSneakKind = "fullsneak"; // Onyx Panther

        // Zmiana testu przez talizman na czas jednej akcji
        private sealed record Charm(Combatant Unit, int Bonus = 0, bool Lifts = false, int ShoveFeet = 0, bool ByAcrobatics = false);

        private Charm _charm;

        private int CharmBonus(Combatant unit) => _charm?.Unit == unit ? _charm.Bonus : 0;

        // Sukces staje się krytyczny, a krytyczna porażka zwykłą
        private Check.Result Charmed(Combatant unit, Check.Result roll)
        {
            if (_charm?.Unit != unit || !_charm.Lifts)
                return roll;
            return roll.Degree switch
            {
                DegreeOfSuccess.Success => roll with { Degree = DegreeOfSuccess.CriticalSuccess },
                DegreeOfSuccess.CriticalFailure => roll with { Degree = DegreeOfSuccess.Failure },
                _ => roll
            };
        }

        private T WithCharm<T>(Charm charm, Func<T> action)
        {
            _charm = charm;
            try
            {
                return action();
            }
            finally
            {
                _charm = null;
            }
        }

        // Premia z przedmiotu nie sumuje się z tą, którą postać już ma
        private static int ItemBonusOver(PlayerCombatant player, SkillName skill, int bonus) => Math.Max(bonus - player.Core.ItemBonus("skill." + skill.ToString().ToLowerInvariant()), 0);

        // ---------- kto ma talizman i kiedy odpala ----------

        private static IEnumerable<(Talisman Talisman, CarriedWeapon Weapon)> AffixedTo(PlayerCombatant player)
        {
            CharacterCore core = player.Core;
            foreach (CarriedWeapon weapon in new[] { core.EquippedWeapon, core.OffHandWeapon, core.Handwraps }.Where(w => w?.Talisman != null))
                yield return (weapon.Talisman, weapon);
            if (core.EquippedArmorRunes?.Talisman is Talisman armor)
                yield return (armor, null);
            if (core.HasShield && core.ShieldInHand && core.ShieldTalisman != null)
                yield return (core.ShieldTalisman, null);
        }

        // Talizman z wyzwalaczem gotowy do użycia; weapon zawęża do tego na wskazanej broni
        private static Talisman ReadyTalisman(Combatant unit, string rule, CarriedWeapon weapon = null)
        {
            if (unit is not PlayerCombatant { Form: null } player || player.Core.TalismansHeld)
                return null;
            return AffixedTo(player).Where(a => a.Talisman.Rule == rule && (weapon == null || a.Weapon == weapon)).Select(a => a.Talisman)
                .FirstOrDefault(t => Talismans.SkillRefusal(player.Core, player.ClassStats, t) == null);
        }

        private static void SpendTalisman(PlayerCombatant player, Talisman talisman)
        {
            CharacterCore core = player.Core;
            CarriedWeapon weapon = AffixedTo(player).FirstOrDefault(a => a.Talisman == talisman).Weapon;
            if (weapon != null)
                weapon.Talisman = null;
            else if (core.EquippedArmorRunes?.Talisman == talisman)
                core.EquippedArmorRunes.Talisman = null;
            else if (core.ShieldTalisman == talisman)
                core.ShieldTalisman = null;
        }

        // Odpala i zużywa talizman; null, gdy postać go nie ma
        private Talisman Trigger(Combatant unit, string rule, CarriedWeapon weapon = null)
        {
            Talisman talisman = ReadyTalisman(unit, rule, weapon);
            if (talisman == null || unit.IsOut)
                return null;
            SpendTalisman((PlayerCombatant)unit, talisman);
            Write($"{unit.Name}: talizman {talisman.Name} działa i się zużywa.");
            return talisman;
        }

        // ---------- przed rzutem ataku ----------

        private void ChargeWeapon(Combatant attacker, Combatant target, StrikeOption strike, StrikeSpec spec, int attacksBefore)
        {
            if (strike.RuneSource is not CarriedWeapon weapon || attacker is not PlayerCombatant)
                return;
            // Uproszczenie: w grze nie ma oświetlenia, więc Gloom Blade budzi się, gdy cel nie widzi atakującego
            if (weapon.Follows("gloom"))
                weapon.BoostedRunes = attacker.IsHiddenFrom(target) ? 2 : 0;
            if (spec.IsReaction)
                return;
            if (ReadyTalisman(attacker, "potency", weapon) is Talisman crystal && attacksBefore == 0 && (crystal.Values[0] > weapon.EffectivePotency || crystal.Values[0] > weapon.EffectiveStriking))
                weapon.BoostedRunes = Trigger(attacker, "potency", weapon).Values[0];
            if (attacksBefore > 0 && !weapon.HasTigerGrip && Trigger(attacker, "menuki", weapon) != null)
                weapon.HasTigerGrip = true;
        }

        // Potency Crystal działa do końca tury
        private static void SettleWeapons(Combatant unit)
        {
            if (unit is PlayerCombatant player)
            {
                foreach (CarriedWeapon weapon in player.Core.Inventory.Append(player.Core.Handwraps).Where(w => w != null))
                    weapon.BoostedRunes = 0;
            }
            RemoveWhere(unit, e => e.Name == KnotName && !unit.Persistent.ContainsKey("bleed"));
        }

        // ---------- po trafieniu ----------

        private int BeakDamage(Combatant attacker, Combatant target, StrikeOption strike, StrikeResult result)
        {
            if (!result.OffGuard || strike.RuneSource == null || target.HasImmunity("precision") || Trigger(attacker, "beak", strike.RuneSource) is not Talisman beak)
                return 0;
            if (result.SneakAttack)
                Ignite(target, $"{beak.Values[0]}d4", "bleed");
            return Dice.Roll(Dice.DiceSize.D4, beak.Values[0]);
        }

        private string TalismansAfterHit(Combatant attacker, Combatant target, StrikeOption strike, StrikeResult result)
        {
            CarriedWeapon weapon = strike.RuneSource;
            string text = "";
            if (attacker.IsHiddenFrom(target) && Trigger(target, "bane") != null)
            {
                attacker.HiddenFrom.Remove(target);
                text += $" {target.Name} wyczuwa, gdzie jest {attacker.Name}.";
            }
            if (weapon == null || result.Dealt <= 0 || target.IsOut)
                return text;
            if (result.OffGuard && !target.IsImmune("bleed") && Trigger(attacker, "knot", weapon) != null)
            {
                Ignite(target, attacker.Knows("Twist the Knife") && attacker.SneakAttackDice > 0 ? $"{attacker.SneakAttackDice}d6" : "1d6", "bleed");
                Afflict(target, attacker, KnotName, Condition.OffGuard, 1, EffectEnd.Never, 0);
                text += $" {target.Name} krwawi i jest off-guard, dopóki krwawienie nie ustanie.";
            }
            if (result.OffGuard && Trigger(attacker, "coil", weapon) is Talisman coil)
            {
                DegreeOfSuccess degree = AbilitySave(attacker, target, SaveType.Will, coil.Values[0]).Degree;
                if (degree <= DegreeOfSuccess.Failure)
                    Inflict(target, Condition.Stunned, degree == DegreeOfSuccess.CriticalFailure ? 2 : 1);
                text += $" Dazing Coil: {DegreeName(degree)}.";
            }
            if (!target.HasTrait("holy") && (target.HasTrait("unholy") || target.Memory.HarmedFoe) && Trigger(attacker, "balisse", weapon) is Talisman feather)
            {
                DegreeOfSuccess degree = AbilitySave(attacker, target, SaveType.Will, feather.Values[0]).Degree;
                if (degree <= DegreeOfSuccess.Failure)
                {
                    ActiveEffect light = Timed(feather.Name, attacker, EffectEnd.SourceTurnEnd, UntilNextTurnEnd(attacker));
                    light.Modifiers.Add(new EffectModifier("mod", ["ac", "saves"], -2, "status"));
                    light.Modifiers.Add(new EffectModifier("resdown", [], feather.Values[1], "untyped"));
                    target.AddEffect(light);
                }
                text += $" {feather.Name}: {DegreeName(degree)}.";
            }
            if (Dispellable(target, false) != null && Trigger(attacker, "dispel", weapon) is Talisman sliver)
                text += $" {Dispel(new Cast { Caster = attacker, Attack = sliver.Values[0], Rank = sliver.Values[1] }, target)}.";
            return text;
        }

        private void TalismansAfterMiss(Combatant target)
        {
            if (!target.Has(Condition.Invisible) && CanReact(target) && Trigger(target, "fade") != null)
            {
                target.Actions.UseReaction();
                Vanish(target, "Fade Band", EffectEnd.SourceTurnStart, 100, true);
            }
        }

        // Invisibility z drugiej rangi kończy wroga akcja, z czwartej nie
        private static void Vanish(Combatant unit, string name, EffectEnd end, int turns, bool fragile)
        {
            ActiveEffect hidden = new() { Name = name, Source = unit, End = end, Turns = turns, EndsOnHostility = fragile };
            hidden.Conditions[Condition.Invisible] = 1;
            unit.AddEffect(hidden);
        }

        // Uproszczenie: Vanishing Coin odpala na początku walki u każdego wyszkolonego w Skradaniu, bez wyboru umiejętności na inicjatywę
        private void UseOpeningTalismans()
        {
            foreach (PlayerCombatant player in _order.OfType<PlayerCombatant>().ToList())
            {
                if (Trigger(player, "coin") != null)
                    Vanish(player, "Vanishing Coin", EffectEnd.SourceTurnEnd, 1, true);
            }
        }

        // ---------- rzuty obronne i tarcza ----------

        // Iron Medallion: +2 do rzutu przeciw strachowi, porażka staje się sukcesem, a krytyczna porażka zwykłą
        private Talisman BraceAgainstFear(Combatant unit, SaveType save, bool fear)
        {
            if (!fear || save != SaveType.Will || Trigger(unit, "iron-medallion") is not Talisman medallion)
                return null;
            AddModifier(unit, unit, medallion.Name, EffectEnd.SourceTurnStart, 10, "saves.fear", medallion.Values[0], "status");
            return medallion;
        }

        private static Check.Result Steadied(Talisman medallion, Check.Result roll) => medallion == null ? roll : roll.Degree switch
        {
            DegreeOfSuccess.Failure => roll with { Degree = DegreeOfSuccess.Success },
            DegreeOfSuccess.CriticalFailure => roll with { Degree = DegreeOfSuccess.Failure },
            _ => roll
        };

        // Swift Block Cabochon: blok tarczą, której nikt nie podniósł, z większą twardością
        private int CabochonHardness(Combatant target)
        {
            if (target is not PlayerCombatant { HasShield: true } || CanBlock(target) || !CanReact(target) || Trigger(target, "cabochon") is not Talisman cabochon)
                return 0;
            target.ShieldRaised = true;
            return cabochon.Values[0];
        }

        private string PetrifyAttacker(Combatant blocker, Combatant attacker, bool melee)
        {
            if (!melee || attacker == null || attacker.IsOut || Trigger(blocker, "basilisk") is not Talisman eye)
                return "";
            DegreeOfSuccess degree = AbilitySave(blocker, attacker, SaveType.Fortitude, eye.Values[0]).Degree;
            if (degree <= DegreeOfSuccess.Failure)
                Afflict(attacker, blocker, eye.Name, Condition.Slowed, 1, EffectEnd.SourceTurnStart, 10);
            return $" Basilisk Eye: {attacker.Name} {DegreeName(degree)}.";
        }

        // ---------- Viper's Fang ----------

        private static readonly Consumable ViperVenom = new()
        {
            Name = "Viper Fang Venom", Kind = "poison", ItemLevel = 14, Dc = 32, MaxRounds = 4, Traits = ["poison"],
            Stages = [new PoisonStage { Damage = [["3d10", "poison"]], Conditions = [["enfeebled", 1]] }]
        };

        // Uproszczenie: kto ma też Reactive Strike, najpierw zużywa talizman, a reakcja mu zostaje
        private bool HasViperFang(Combatant unit, Combatant mover)
        {
            return unit is PlayerCombatant player && ReadyMeleeStrike(unit, mover)?.RuneSource is CarriedWeapon weapon && ReadyTalisman(unit, "viper", weapon) != null
                && player.Core.GetWeaponRank(weapon.Template, player.ClassStats) >= ProficiencyRank.Master;
        }

        private StrikeResult ViperStrike(Combatant unit, Combatant mover)
        {
            Talisman fang = Trigger(unit, "viper", ReadyMeleeStrike(unit, mover).RuneSource);
            StrikeResult result = ReactionStrike(unit, mover, fang.Name, free: unit.HasReactiveStrike);
            if (result is { Hit: true } && !mover.IsOut)
                Write($"{fang.Name}:{ExposeTo(unit, mover, ViperVenom, fang.Values[0])}");
            return result;
        }

        // ---------- talizmany uruchamiane akcją ----------

        private static readonly (string Id, string Label)[] OrbMetals = [("cold-iron", "zimne żelazo"), ("silver", "srebro"), ("adamantine", "adamantyt"), ("dawnsilver", "dawnsilver")];

        private static IEnumerable<CombatAction> TalismanActions()
        {
            foreach (Talisman talisman in ItemCatalog.Talismans.Where(t => t.WorksInCombat && !t.IsTriggered && t.Cost >= 0))
            {
                if (talisman.Rule != "orb")
                {
                    yield return TalismanAction(talisman);
                    continue;
                }
                foreach ((string id, string label) in OrbMetals.Where(m => talisman.Values[1] > 0 || m.Id is "cold-iron" or "silver"))
                {
                    yield return Charge(talisman, $"{talisman.Name}: {label}", $"Do końca walki broń liczy się jako {label}. Talizman się zużywa.", c => OrbRefusal(c.Player, talisman), (c, _) =>
                    {
                        CarriedWeapon weapon = AffixedTo(c.Player).First(a => a.Talisman == talisman).Weapon;
                        return () =>
                        {
                            weapon.BorrowedMaterial = id;
                            return c.Encounter.Done($"{c.Unit.Name}: {weapon.Name} zamienia się w {label}.");
                        };
                    });
                }
            }
        }

        private static string OrbRefusal(PlayerCombatant player, Talisman orb)
        {
            CarriedWeapon weapon = AffixedTo(player).First(a => a.Talisman == orb).Weapon;
            int highest = weapon.PropertyRunes.Select(r => r.ItemLevel).Append(ItemCatalog.FundamentalRune("potency", weapon.PotencyRune)?.ItemLevel ?? 0)
                .Append(ItemCatalog.FundamentalRune("striking", weapon.StrikingRune)?.ItemLevel ?? 0).Append(weapon.Template.ItemLevel).Max();
            return orb.Values[0] > 0 && highest > orb.Values[0] ? $"Działa tylko na broń do poziomu {orb.Values[0]}." : null;
        }

        // Wspólna otoczka: kto ma talizman, warunki i zużycie. prepare zbiera to, co trzeba wiedzieć przed zużyciem.
        private static CombatAction Charge(Talisman talisman, string name, string summary, Func<ActionContext, string> refusal, Func<ActionContext, Talisman, Func<ActionResult>> prepare,
            ActionTarget target = ActionTarget.None, int range = 0, bool press = false, Func<ActionContext, IEnumerable<GridPos>> cells = null)
        {
            return new CombatAction
            {
                Name = name, Group = ActionGroup.Item, Cost = talisman.Cost, Target = target, RangeFeet = range, Press = press, Cells = cells, Summary = summary,
                Manipulate = talisman.Rule is "ampoule" or "gallows" or "equalizer" or "cudgel", Concentrate = talisman.Rule is not ("ampoule" or "gallows" or "equalizer" or "cudgel"),
                Available = u => u is PlayerCombatant { Form: null } player && AffixedTo(player).Any(a => a.Talisman == talisman),
                Refusal = c => Talismans.SkillRefusal(c.Player.Core, c.Player.ClassStats, talisman) ?? refusal?.Invoke(c),
                Run = c =>
                {
                    Func<ActionResult> run = prepare(c, talisman);
                    SpendTalisman(c.Player, talisman);
                    return run();
                }
            };
        }

        private static CombatAction TalismanAction(Talisman talisman)
        {
            int[] v = talisman.Values;
            CombatAction Simple(string summary, Func<ActionContext, ActionResult> run, Func<ActionContext, string> refusal = null) =>
                Charge(talisman, talisman.Name, summary + " Talizman się zużywa.", refusal, (c, _) => () => run(c));
            CombatAction Aimed(string summary, ActionTarget target, int range, Func<ActionContext, ActionResult> run, Func<ActionContext, string> refusal = null, Func<ActionContext, IEnumerable<GridPos>> cells = null) =>
                Charge(talisman, talisman.Name, summary + " Talizman się zużywa.", refusal, (c, _) => () => run(c), target, range, false, cells);
            CombatAction Striking(string summary, Func<ActionContext, ActionResult> run, bool press = false, bool twoHanded = false) =>
                Charge(talisman, talisman.Name, summary + " Talizman się zużywa.", c => CharmedStrikeRefusal(c, talisman, twoHanded), (c, _) =>
                {
                    ActionContext armed = Armed(c, talisman, twoHanded);
                    return () => run(armed);
                }, ActionTarget.Enemy, 0, press);

            switch (talisman.Rule)
            {
                case "bull":
                    return Aimed($"Shove z +{v[0]} z przedmiotu, na {v[1]} stóp przy sukcesie i {v[2]} przy krytycznym.", ActionTarget.Enemy, 0,
                        c => c.Encounter.WithCharm(new Charm(c.Unit, ItemBonusOver(c.Player, SkillName.Athletics, v[0]), ShoveFeet: v[1]), () => c.Encounter.Shove(c.Target, true)),
                        c => c.Target == null ? null : c.Encounter.FreeManeuverRefusal(ManeuverType.Shove, c.Target));
                case "angel":
                    return Aimed("Pierwsza pomoc: umierający od razu odzyskuje 1 HP albo krwawienie ustaje.", ActionTarget.Patient, 5, c => c.Encounter.AngelAid(c, v[0]),
                        c => c.Target == null || c.Target.Health.Dying > 0 && !c.Target.Health.IsDead || c.Target.Persistent.ContainsKey("bleed") ? null : "Ta osoba nie umiera ani nie krwawi.");
                case "ampoule":
                    return Simple("Do końca tury chodzisz po wodzie.", c => c.Encounter.Gain(c.Unit, talisman.Name, WaterWalkKind, 1, "może chodzić po wodzie"));
                case "opal":
                    return Aimed("Feint, w którym sukces jest krytyczny, a krytyczna porażka zwykła.", ActionTarget.Enemy, 5, c => c.Encounter.WithCharm(new Charm(c.Unit, Lifts: true), () => c.Encounter.Feint(c, false)));
                case "panther":
                    return Aimed($"Sneak na pełną szybkość z +{v[0]} z przedmiotu; do końca tury skradasz się tak szybko, jak chodzisz.", ActionTarget.Cell, 0, c =>
                    {
                        c.Encounter.Gain(c.Unit, talisman.Name, FullSneakKind, 1, null);
                        return c.Encounter.WithCharm(new Charm(c.Unit, ItemBonusOver(c.Player, SkillName.Stealth, v[0])), () => c.Encounter.Sneak(c));
                    }, c => c.Unit.HiddenFrom.Count > 0 ? null : "Najpierw trzeba się ukryć.", c => c.Unit.IsProne || c.Unit.CannotMove ? [] : c.Encounter.ReachableFor(c.Unit, c.Unit.SpeedFeet).Keys);
                case "feather":
                    return Simple("Do końca tury nie zwalnia cię trudny teren.", c => c.Encounter.Gain(c.Unit, talisman.Name, NimbleKind, 1, "nie zważa na trudny teren"));
                case "fear-gem":
                    return Striking("Strike wręcz, po którym zraniony cel się boi.", c => c.Encounter.StrikeAction(c, StrikeSpec.Plain, result =>
                    {
                        if (result.Dealt <= 0 || c.Target.IsOut || c.Target.IsImmune("mental"))
                            return "";
                        Inflict(c.Target, Condition.Frightened, (result.Critical ? 2 : 1) + (c.Unit.Knows("Intimidating Strike") ? 1 : 0));
                        return $" Strach {c.Target.ConditionValue(Condition.Frightened)}.";
                    }));
                case "grasshopper":
                    return Aimed($"Skok na odległość do {v[0]} stóp.", ActionTarget.Cell, 0, c => c.Encounter.Done(c.Encounter.Jump(c.Unit, c.Point) ?? $"{c.Unit.Name} skacze daleko."), null, c => c.Encounter.JumpCells(c.Unit, v[0]));
                case "shark":
                    return Simple("Escape Akrobatyką, w którym sukces jest krytyczny; przy porażce trzymający puszcza cię albo rani się o zęby.", c => c.Encounter.SharkEscape(c, v[0]),
                        c => c.Unit.EscapeBlocked ? "Kolejna próba dopiero w następnej turze." : c.Unit.IsHeld || c.Unit.Effects.Any(e => e.Escapable) ? null : "Nikt nie trzyma tej jednostki.");
                case "iron-cube":
                    return Striking("Strike wręcz, a po zranieniu Trip; przewrócony cel dostaje dodatkowe obrażenia obuchowe.", c => c.Encounter.CubeStrike(c));
                case "trophy":
                    return Simple($"Demoralize przeciw {v[0]} najbliższym wrogom naraz.", c => c.Encounter.TrophyRoar(c.Unit, v[0]), c => c.Encounter.Frightenable(c.Unit).Any() ? null : "Nie ma kogo zastraszyć.");
                case "gallows":
                    return Striking("Strike wręcz w sąsiada, który do końca tury jest off-guard.", c =>
                    {
                        c.Encounter.Afflict(c.Target, c.Unit, talisman.Name, Condition.OffGuard, 1, EffectEnd.SourceTurnEnd, 1);
                        return c.Encounter.StrikeAction(c, new StrikeSpec { OffGuard = true });
                    });
                case "bauble":
                    return Simple("Wrogowie w zasięgu tej broni są off-guard do początku twojej następnej tury.", c => c.Encounter.DrawAttention(c, talisman));
                case "bat":
                    return Simple("Przez minutę niewyraźne cele trafiasz bez testu, a ukryte z testem DC 5; ukryci wrogowie nie zaskakują cię.", c => c.Encounter.Gain(c.Unit, talisman.Name, EchoKind, 10, "wyczuwa drgania"));
                case "equalizer":
                    return Striking("Certain Strike: po wcześniejszym ataku cios, który przy porażce zadaje stałą część obrażeń.", c => c.Encounter.StrikeAction(c, new StrikeSpec
                    {
                        GlancingDamage = Math.Max(c.Unit.DamageBonus(c.Strike, false), 0) + (c.Unit.Knows("Certain Strike") ? Dice.Roll(c.Strike.Weapon.DamageDice, c.Strike.Weapon.DiceNumber + (c.Strike.RuneSource?.EffectiveStriking ?? 0)) : 0)
                    }), press: true);
                case "cudgel":
                    return Striking("Brutal Finish: po wcześniejszym ataku cios bronią dwuręczną z dodatkową kością; porażka też rani, a tura się kończy.", c =>
                    {
                        int dice = c.Unit.Level >= 18 ? 2 : 1;
                        if (c.Unit.Knows("Brutal Finish"))
                            dice++;
                        ActionResult result = c.Encounter.StrikeAction(c, new StrikeSpec { ExtraDice = dice, GlancingDamage = Dice.Roll(c.Strike.Weapon.DamageDice, dice) });
                        c.Unit.Actions.UseMainAction(ActionTracker.MaxMainAction);
                        return result;
                    }, press: true, twoHanded: true);
                case "navette":
                    return Simple("Determination: kończy jeden dokuczliwy stan albo próbuje rozproszyć wrogie zaklęcie. Raz dziennie.", c =>
                    {
                        c.Player.Core.UseToday("navette");
                        return c.Encounter.Done($"{c.Unit.Name}: {c.Encounter.ShakeOff(c.Unit, v[0], v[1])}.");
                    }, c => c.Player.Core.UsedToday("navette") > 0 ? "Raz dziennie." : HasAilment(c.Unit) ? null : "Nic tej postaci nie dolega.");
                case "ghost-dust":
                    return Simple("Znikasz na minutę, także gdy atakujesz, i możesz za darmo się przesunąć.", c =>
                    {
                        Vanish(c.Unit, talisman.Name, EffectEnd.SourceTurnStart, 10, false);
                        c.Unit.Actions.GrantFreeMoves(1);
                        return c.Encounter.Done($"{c.Unit.Name} znika w pyle.");
                    });
                default:
                    throw new InvalidOperationException($"Talizman bez działania: {talisman.Name}");
            }
        }

        private ActionResult Gain(Combatant unit, string name, string kind, int turns, string text)
        {
            ActiveEffect effect = Timed(name, unit, turns == 1 ? EffectEnd.TargetTurnEnd : EffectEnd.SourceTurnStart, turns);
            effect.Modifiers.Add(new EffectModifier(kind, [], 1, "untyped"));
            unit.AddEffect(effect);
            return text == null ? null : Done($"{unit.Name} {text}.");
        }

        // Cios wręcz z talizmanu: najpierw bronią, na której wisi, a jeśli się nie nada, to inną
        private static ActionContext Armed(ActionContext c, Talisman talisman, bool twoHanded)
        {
            CarriedWeapon weapon = AffixedTo(c.Player).FirstOrDefault(a => a.Talisman == talisman).Weapon;
            StrikeOption strike = c.Unit.Strikes.Where(s => s.Weapon.Kind == WeaponKind.Melee && (!twoHanded || s.Carried != null && s.Weapon.HandsToAttack == 2))
                .OrderByDescending(s => s.RuneSource == weapon).ThenByDescending(s => c.Target != null && c.Encounter.StrikeRefusal(c.Unit, c.Target, s, true) == null).FirstOrDefault();
            return new ActionContext { Encounter = c.Encounter, Unit = c.Unit, Target = c.Target, Point = c.Point, Strike = strike };
        }

        private static string CharmedStrikeRefusal(ActionContext c, Talisman talisman, bool twoHanded)
        {
            if (c.Unit.IsRestrained)
                return "Skrępowana jednostka może tylko próbować się wyrwać.";
            ActionContext armed = Armed(c, talisman, twoHanded);
            if (armed.Strike == null)
                return NeedText(twoHanded ? StrikeNeed.TwoHanded : StrikeNeed.Melee);
            if (c.Unit.Memory.UsedFinisher)
                return AfterFinisher;
            return c.Target == null ? null : c.Encounter.StrikeRefusal(c.Unit, c.Target, armed.Strike, true)
                ?? (talisman.Rule == "gallows" && BattleGrid.DistanceFeet(c.Unit, c.Target) > 5 ? "Cel musi stać obok." : null);
        }

        private ActionResult AngelAid(ActionContext c, int bonus)
        {
            bool dying = c.Target.Health.Dying > 0;
            int medicine = SkillOf(c.Unit, SkillName.Medicine) + ItemBonusOver(c.Player, SkillName.Medicine, bonus);
            Check.Result roll = Check.Roll(medicine, 15 + (dying ? c.Target.Health.Dying : 0));
            string text = $"{c.Unit.Name} ratuje {c.Target.Name}: {RollText(roll, medicine)}.";
            if (roll.Degree < DegreeOfSuccess.Success)
                return Done(text);
            if (dying)
                HealUnit(c.Target, 1, false);
            else
                c.Target.Persistent.Remove("bleed");
            return Done(text + (dying ? $" {c.Target.Name} odzyskuje przytomność." : " Krwawienie ustaje."));
        }

        private ActionResult SharkEscape(ActionContext c, int bonus)
        {
            Combatant holder = c.Unit.Holder;
            ActionResult result = WithCharm(new Charm(c.Unit, ItemBonusOver(c.Player, SkillName.Acrobatics, bonus), Lifts: true, ByAcrobatics: true), () => Escape(true));
            if (holder == null || c.Unit.Holder != holder || c.Unit.SwallowedBy != null)
                return result;
            // Wybór trzymającego: puszcza, gdy zęby mogłyby go powalić
            if (holder.Health.CurrentHp <= 16)
            {
                c.Unit.BreakHold();
                Write($"{holder.Name} puszcza, zanim wyrosną zęby.");
            }
            else
                Write($"Rekinie zęby ranią {holder.Name}: {DealDamage(c.Unit, holder, Dice.Roll(Dice.DiceSize.D8, 2), "piercing")} obrażeń.");
            return result;
        }

        // Oba ataki idą z tą samą karą, która rośnie dopiero po nich
        private ActionResult CubeStrike(ActionContext c)
        {
            StrikeResult result = MakeStrike(c.Unit, c.Target, c.Strike, new StrikeSpec { CountsForPenalty = false });
            ActionResult done = FinishStrike(c.Unit, result);
            if (result.Dealt > 0 && !c.Target.IsOut && !c.Unit.IsOut && State == EncounterState.InProgress)
            {
                bool wasProne = c.Target.IsProne;
                ActionResult trip = Trip(c.Target, true);
                if (!trip.Success)
                    RegisterAttack(c.Unit);
                else if (c.Target.IsProne && !wasProne && !c.Target.IsOut)
                {
                    Dice.DiceSize die = c.Unit.Knows("Slam Down") && c.Strike.Weapon.DamageDice > Dice.DiceSize.D6 ? c.Strike.Weapon.DamageDice : Dice.DiceSize.D6;
                    Write($"Iron Cube wbija {c.Target.Name} w ziemię: {DealDamage(c.Unit, c.Target, Dice.Roll(die, 2), "bludgeoning")} obrażeń.");
                }
            }
            else
                RegisterAttack(c.Unit);
            RegisterAttack(c.Unit);
            return done;
        }

        private List<Combatant> Frightenable(Combatant unit) => _order.Where(o => CanAttack(unit, o) && !unit.Memory.Demoralized.Contains(o) && BattleGrid.DistanceFeet(unit, o) <= 30 && Grid.HasLineOfSight(unit, o))
            .OrderBy(o => BattleGrid.DistanceFeet(unit, o)).ToList();

        private ActionResult TrophyRoar(Combatant unit, int limit)
        {
            int natural = Dice.Roll(Dice.DiceSize.D20, 1);
            return Done(string.Join(" ", Frightenable(unit).Take(limit).Select(foe => DemoralizeRoll(unit, foe, 0, natural)).ToList()));
        }

        // Uproszczenie: liczą się wrogowie, którzy są w zasięgu w chwili uruchomienia
        private ActionResult DrawAttention(ActionContext c, Talisman bauble)
        {
            Equipment.Weapon weapon = c.Unit.Strikes.FirstOrDefault(s => s.RuneSource != null && s.Weapon.Kind == WeaponKind.Melee)?.Weapon ?? UnarmedAttacks.FistOf(c.Unit);
            List<Combatant> foes = _order.Where(o => CanAttack(c.Unit, o) && !o.IsImmune("mental") && BattleGrid.DistanceFeet(c.Unit, o) <= AttackRules.MeleeReachFeet(weapon)).ToList();
            foreach (Combatant foe in foes)
                Afflict(foe, c.Unit, bauble.Name, Condition.OffGuard, 1, EffectEnd.SourceTurnStart, 1);
            return Done(foes.Count > 0 ? $"{string.Join(", ", foes.Select(f => f.Name))}: off-guard." : "Nikogo nie ma w zasięgu.");
        }

        // ---------- Determination ----------

        private static readonly Condition[] Ailments = [Condition.Stunned, Condition.Frightened, Condition.Sickened, Condition.Drained];

        private static ActiveEffect HostileEffect(Combatant unit) => unit.Effects.Where(e => e.Source != null && e.Source.Side != unit.Side && !e.FromArea).OrderByDescending(e => e.Rank).FirstOrDefault();

        private static bool HasAilment(Combatant unit) => HostileEffect(unit) != null || Ailments.Any(c => unit.LingeringValue(c) > 0);

        private string ShakeOff(Combatant unit, int modifier, int rank)
        {
            ActiveEffect effect = HostileEffect(unit);
            if (effect == null || effect.Spell != null && Ailments.Any(c => unit.LingeringValue(c) > 0))
            {
                Condition condition = Ailments.First(c => unit.LingeringValue(c) > 0);
                unit.SetLingering(condition, 0);
                return $"{Conditions.DisplayName(condition)} mija";
            }
            if (effect.Spell != null)
                return Dispel(new Cast { Caster = unit, Attack = modifier, Rank = rank }, unit);
            unit.RemoveEffect(effect);
            return $"{effect.Name} mija";
        }
    }
}
