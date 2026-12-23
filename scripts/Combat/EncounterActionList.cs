using System;
using System.Collections.Generic;
using System.Linq;
using Tracefinder.Character;
using Tracefinder.Gameplay;
using Tracefinder.Items;

namespace Tracefinder.Combat
{
    // Spis akcji dostępnych w walce poza ruchem, Strike, manewrami i zaklęciami, które mają własne przyciski.
    // Opis akcji z feata jest ten sam co w oknie wyboru featów (FeatList.Summaries).
    public partial class Encounter
    {
        public static IReadOnlyList<CombatAction> AllActions => ActionCatalog.All;

        // Osobna klasa, bo katalog korzysta z pól statycznych z innych plików Encounter, a te muszą już być gotowe
        private static class ActionCatalog
        {
            internal static readonly IReadOnlyList<CombatAction> All = BuildActions();
        }

        private static List<CombatAction> BuildActions()
        {
            List<CombatAction> actions = [.. BasicActions(), .. SkillActions(), .. ClassActions(), .. FighterFeats(), .. OtherFeats(), .. MoreClassFeats(), .. SupportClassFeats(), .. MartialFeats(), .. ScholarFeats(), .. CasterFeats(), .. CompanionActions(), .. FamiliarActions(), .. FinisherActions(), .. TwoWeaponFeats(), .. ItemActions(), .. HazardActions(), .. TalismanActions(), .. GearActions()];
            foreach (Stance stance in UnarmedAttacks.Stances)
            {
                actions.Add(new CombatAction
                {
                    Name = stance.Feat, Requires = stance.Feat, Group = ActionGroup.Stance, Summary = FeatList.Summaries[stance.Feat],
                    Refusal = c => StanceRefusal(c, stance),
                    Run = c =>
                    {
                        c.Unit.Memory.UsedThisTurn.Add("stance");
                        return c.Encounter.EnterStance(c, stance);
                    }
                });
            }
            return actions;
        }

        private static CombatAction[] BasicActions() =>
        [
            new()
            {
                Name = "Seek", Summary = "Wypatrujesz ukrytych wrogów i zagrożeń: Percepcja przeciw ich Skradaniu.",
                // Odmowa zdradzałaby graczowi, że nic tu nie ma
                Refusal = c => c.Unit is PlayerCombatant ? null : c.Encounter.SeekRefusal(c.Unit), Run = c => c.Encounter.Seek(c)
            },
            new()
            {
                Name = "Ready", Cost = 2, Need = StrikeNeed.Any, Concentrate = true,
                Summary = "Kończysz turę i czekasz: gdy wróg wejdzie w zasięg, uderzasz reakcją. Kara za kolejne ataki zostaje.",
                Run = c => c.Encounter.Ready(c)
            },
            new()
            {
                Name = "Delay", Cost = 0, Summary = "Odkładasz turę i działasz po następnej jednostce. Tylko na początku tury.",
                Refusal = c => c.Encounter.DelayRefusal(c.Unit), Run = c => c.Encounter.Delay(c)
            },
            new()
            {
                Name = "Aid", Target = ActionTarget.Ally, RangeFeet = 60,
                Summary = "Szykujesz pomoc: przy najbliższym ataku sojusznika reakcją rzucasz przeciw DC 15 i dajesz mu premię do trafienia.",
                Run = c =>
                {
                    c.Unit.Memory.AidTarget = c.Target;
                    return c.Encounter.Done($"{c.Unit.Name} szykuje się, żeby pomóc: {c.Target.Name}.");
                }
            },
            new()
            {
                Name = "Drop Prone", Summary = "Padasz na ziemię: gorsze ataki i off-guard, ale leżąc możesz kryć się przed strzałami.",
                Refusal = c => c.Unit.IsProne ? "Ta jednostka już leży." : null,
                Run = c =>
                {
                    c.Unit.IsProne = true;
                    return c.Encounter.Done($"{c.Unit.Name} pada na ziemię.");
                }
            },
            new()
            {
                Name = "Crawl", Target = ActionTarget.Cell, Summary = "Czołgasz się 5 stóp bez wstawania.",
                Refusal = c => c.Unit.IsProne ? null : "Czołgać się można tylko leżąc.",
                Preview = Footprint, Cells = c => c.Encounter.CrawlCells(c.Unit), Run = c => c.Encounter.Crawl(c)
            },
            new()
            {
                Name = "Leap", Target = ActionTarget.Cell, Summary = "Skok o 10 stóp (15 przy szybkości 30) nad wodą i trudnym terenem.",
                Preview = Footprint, Cells = c => c.Encounter.JumpCells(c.Unit, LeapFeet(c.Unit)), Run = c =>
                {
                    int feet = BattleGrid.DistanceFeet(c.Unit, c.Point);
                    return c.Encounter.Done(c.Encounter.Jump(c.Unit, c.Point) ?? $"{c.Unit.Name} skacze {feet} stóp.");
                }
            },
            new()
            {
                Name = "Long Jump", Cost = 2, Target = ActionTarget.Cell, Summary = "Daleki skok: Atletyka przeciw DC 15, na odległość równą wynikowi, najwyżej szybkość.",
                Preview = Footprint, Cells = c => c.Encounter.JumpCells(c.Unit, c.Unit.SpeedFeet), Run = c => c.Encounter.LongJump(c)
            }
        ];

        private static CombatAction[] SkillActions() =>
        [
            new()
            {
                Name = "Demoralize", Group = ActionGroup.Skill, Target = ActionTarget.Enemy, RangeFeet = 30, Concentrate = true,
                Summary = "Zastraszanie przeciw Woli: strach 1, przy krytycznym sukcesie 2. Raz na walkę dla każdego celu.",
                Refusal = c => c.Target != null && c.Unit.Memory.Demoralized.Contains(c.Target) ? "Ten cel jest już odporny na zastraszanie." : null,
                Run = c => c.Encounter.Done(c.Encounter.DemoralizeRoll(c.Unit, c.Target, 0))
            },
            new()
            {
                Name = "Feint", Group = ActionGroup.Skill, Target = ActionTarget.Enemy, RangeFeet = 5,
                Summary = "Oszustwo przeciw Percepcji: cel jest off-guard wobec twojego następnego ataku wręcz.",
                Run = c => c.Encounter.Feint(c, false)
            },
            new()
            {
                Name = "Goading Feint", Requires = "Goading Feint", Group = ActionGroup.Skill, Target = ActionTarget.Enemy, RangeFeet = 5, Summary = FeatList.Summaries["Goading Feint"],
                Run = c => c.Encounter.Feint(c, true)
            },
            new()
            {
                Name = "Create a Diversion", Group = ActionGroup.Skill,
                Summary = "Oszustwo przeciw Percepcji każdego wroga: do końca tury albo do pierwszego działania jesteś przed nim ukryty.",
                Refusal = c => c.Encounter.Watchers(c.Unit).Any(f => !c.Unit.IsHiddenFrom(f)) ? null : "Nikt cię teraz nie widzi.",
                Run = c => c.Encounter.CreateDiversion(c)
            },
            new()
            {
                Name = "Hide", Group = ActionGroup.Skill, Summary = "Skradanie przeciw Percepcji: znikasz z oczu wrogom, przed którymi masz zasłonę.",
                Refusal = c => c.Encounter.HideRefusal(c.Unit), Run = c => c.Encounter.Hide(c)
            },
            new()
            {
                Name = "Sneak", Group = ActionGroup.Skill, Target = ActionTarget.Cell, Summary = "Ruch na połowę szybkości bez utraty ukrycia, jeśli kończysz za zasłoną.",
                Refusal = c => c.Unit.HiddenFrom.Count > 0 ? null : "Najpierw trzeba się ukryć.",
                Cells = c => c.Encounter.SneakCells(c.Unit), Run = c => c.Encounter.Sneak(c)
            },
            new()
            {
                Name = "Tumble Through", Group = ActionGroup.Skill, Target = ActionTarget.Enemy, RangeFeet = 60,
                Summary = "Akrobatyka przeciw Reflex: przechodzisz przez pole wroga na jego drugą stronę.",
                Refusal = c => c.Unit.IsProne || c.Unit.CannotMove ? "Ta jednostka nie może się teraz ruszyć." : c.Target != null && c.Encounter.TumblePath(c.Unit, c.Target) == null ? "Nie da się przejść przez pole tego wroga." : null,
                Run = c => c.Encounter.TumbleThrough(c)
            },
            new()
            {
                Name = "Reposition", Group = ActionGroup.Skill, Target = ActionTarget.Enemy, RangeFeet = 15,
                Summary = "Atak: Atletyka przeciw Fortitude, przestawiasz cel o 5 albo 10 stóp w swoim zasięgu.",
                Refusal = c => c.Unit.Memory.UsedFinisher ? AfterFinisher : c.Target == null ? null : c.Encounter.ManeuverRefusal(ManeuverType.Reposition, c.Target),
                Run = c => c.Encounter.RepositionRoll(c.Unit, c.Target)
            },
            new()
            {
                Name = "Recall Knowledge", Group = ActionGroup.Skill, Target = ActionTarget.Enemy, RangeFeet = 120, Concentrate = true,
                Summary = "Przypominasz sobie wiedzę o wrogu: AC, HP i najsłabszy rzut obronny. Jedna próba na wroga.",
                Refusal = c => c.Target != null && c.Unit.Memory.Recalled.Contains(c.Target) ? "O tym wrogu nic więcej sobie nie przypomnisz." : null,
                Run = c => c.Encounter.RecallKnowledge(c)
            },
            new()
            {
                Name = "Stabilize", Group = ActionGroup.Skill, Cost = 2, Target = ActionTarget.Patient, RangeFeet = 5, Manipulate = true,
                Summary = "Pierwsza pomoc: Medycyna przeciw DC 15 + Dying, umierający przestaje umierać.",
                Refusal = c => c.Target != null && c.Target.Health.Dying == 0 ? "Ta osoba nie umiera." : null, Run = c => c.Encounter.Stabilize(c)
            },
            new()
            {
                Name = "Stop Bleeding", Group = ActionGroup.Skill, Cost = 2, Target = ActionTarget.Patient, RangeFeet = 5, Manipulate = true,
                Summary = "Pierwsza pomoc: Medycyna przeciw DC 15, a po sukcesie szansa na zatamowanie krwawienia.",
                Refusal = c => c.Target != null && !c.Target.Persistent.ContainsKey("bleed") ? "Ta osoba nie krwawi." : null, Run = c => c.Encounter.StopBleeding(c)
            },
            new()
            {
                Name = "Bon Mot", Requires = "Bon Mot", Group = ActionGroup.Skill, Target = ActionTarget.Enemy, RangeFeet = 30, Concentrate = true, Summary = FeatList.Summaries["Bon Mot"],
                Refusal = c => c.Target?.Effects.Any(e => e.Name == "Bon Mot") == true ? "Ten cel już jest rozproszony." : null, Run = c => c.Encounter.BonMot(c)
            },
            new()
            {
                Name = "Dirty Trick", Requires = "Dirty Trick", Group = ActionGroup.Skill, Target = ActionTarget.Enemy, RangeFeet = 5, Manipulate = true, Summary = FeatList.Summaries["Dirty Trick"],
                Refusal = c => c.Unit.Memory.UsedFinisher ? AfterFinisher : c.Player == null || HasFreeHand(c.Player) ? null : NeedText(StrikeNeed.FreeHand), Run = c => c.Encounter.DirtyTrick(c)
            },
            new()
            {
                Name = "Perform", Requires = "Fascinating Performance|Battledancer", Group = ActionGroup.Skill, Target = ActionTarget.Enemy, RangeFeet = 60, Concentrate = true,
                Summary = "Występy przeciw Woli wroga. Tancerz bitewny zyskuje panache, a Fascinating Performance przy krytycznym sukcesie fascynuje cel. Raz na walkę dla każdego celu.",
                Refusal = c => c.Target != null && c.Unit.Memory.UsedThisFight.Contains("perform:" + c.Encounter._order.IndexOf(c.Target)) ? "Ten cel już widział występ." : null,
                Run = c => c.Encounter.Perform(c)
            }
        ];

        private static CombatAction[] ClassActions() =>
        [
            new()
            {
                Name = "Rage", Requires = "Rage", Group = ActionGroup.Class, Summary = "Szał na minutę: tymczasowe HP i mocniejsze ciosy wręcz, ale bez akcji wymagających skupienia.",
                Refusal = c => c.Unit.IsRaging ? "Szał już trwa." : c.Unit.Has(Condition.Fatigued) ? "Zmęczona postać nie wpadnie w szał." : null,
                Run = c => c.Encounter.Done(c.Encounter.EnterRage(c.Player))
            },
            new()
            {
                Name = "Hunt Prey", Requires = "Hunt Prey", Group = ActionGroup.Class, Target = ActionTarget.Enemy, RangeFeet = 1000, Concentrate = true,
                Summary = "Wyznaczasz zdobycz: przeciw niej działa przewaga łowcy, a strzał na drugi przedział zasięgu nie ma kary.",
                Refusal = c => c.Target != null && c.Unit.Memory.Prey == c.Target ? "To już jest twoja zdobycz." : null,
                Run = c =>
                {
                    c.Unit.Memory.Prey = c.Target;
                    c.Unit.Memory.PreyHits = 0;
                    return c.Encounter.Done($"{c.Unit.Name} wybiera zdobycz: {c.Target.Name}.{c.Encounter.StudyPrey(c.Unit, c.Target)}", stealthy: true);
                }
            },
            new()
            {
                Name = "Devise a Stratagem", Requires = "Devise a Stratagem", Group = ActionGroup.Class, Target = ActionTarget.Enemy, RangeFeet = 1000, Concentrate = true, OncePerTurn = true,
                Summary = "Rzucasz k20 z góry: ten wynik zastąpi rzut pierwszego Strike w ten cel, z Inteligencją do trafienia i dodatkowymi kośćmi obrażeń.",
                Run = c => c.Encounter.DeviseStratagem(c)
            },
            new()
            {
                Name = "Flurry of Blows", Requires = "Flurry of Blows", Group = ActionGroup.Class, Target = ActionTarget.Enemy, Need = StrikeNeed.Unarmed, Flourish = true,
                Summary = "Dwa ciosy bez broni za jedną akcję, raz na turę.", Run = c => c.Encounter.FlurryOfBlows(c)
            },
            new()
            {
                Name = "Drain Bonded Item", Cost = 0, Requires = "Arcane Bond", Group = ActionGroup.Class, Summary = "Raz na dzień odzyskujesz najwyższy zużyty slot zaklęcia.",
                Refusal = c => c.Player.Core.BondedItemDrained ? "Przedmiot więzi odzyska moc po odpoczynku." : c.Player.Core.SpellSlotsUsed.Values.Any(v => v > 0) ? null : "Żaden slot nie jest jeszcze zużyty.",
                Run = c => c.Encounter.DrainBondedItem(c)
            }
        ];

        private static CombatAction Feat(string name, int cost, StrikeNeed need, Func<ActionContext, ActionResult> run, bool flourish = false, bool press = false, bool rage = false, bool prey = false,
            bool concentrate = false, Func<ActionContext, string> refusal = null, ActionTarget target = ActionTarget.Enemy, int range = 0)
        {
            return new CombatAction
            {
                Name = name, Requires = name, Group = ActionGroup.Class, Cost = cost, Need = need, Target = target, RangeFeet = range, Flourish = flourish, Press = press, RageOnly = rage,
                OnPrey = prey, Concentrate = concentrate, Refusal = refusal, Run = run, Summary = FeatList.Summaries[name]
            };
        }

        private static CombatAction[] FighterFeats() =>
        [
            Feat("Exacting Strike", 1, StrikeNeed.Any, c => c.Encounter.StrikeAction(c, StrikeSpec.Plain, r =>
            {
                if (r.Degree == DegreeOfSuccess.Failure && r.Roll != null)
                    c.Unit.Actions.ForgetAttack();
                return "";
            }), press: true),
            Feat("Snagging Strike", 1, StrikeNeed.FreeHand, c => c.Encounter.StrikeAction(c, StrikeSpec.Plain, r =>
            {
                if (r.Hit)
                    c.Encounter.Afflict(c.Target, c.Unit, "Snagging Strike", Condition.OffGuard, 1, EffectEnd.SourceTurnStart, 1);
                return "";
            })),
            Feat("Sudden Charge", 2, StrikeNeed.Melee, c => c.Encounter.Charge(c, 2), flourish: true, refusal: c => c.Encounter.ChargeRefusal(c, 2), range: 1000),
            Feat("Defensive Advance", 2, StrikeNeed.Melee, c =>
            {
                c.Unit.ShieldRaised = true;
                return c.Encounter.Charge(c, 1);
            }, flourish: true, refusal: c => c.Unit.HasShield ? c.Encounter.ChargeRefusal(c, 1) : "Potrzebna jest tarcza.", range: 1000),
            Feat("Combat Assessment", 1, StrikeNeed.Melee, c => c.Encounter.StrikeAction(c, StrikeSpec.Plain, r =>
            {
                c.Unit.Memory.UsedThisFight.Add("assessed:" + c.Encounter._order.IndexOf(c.Target));
                return r.Hit && !c.Target.IsOut && !c.Unit.Memory.Recalled.Contains(c.Target) ? " " + c.Encounter.RecallKnowledge(c, r.Critical ? 2 : 0).Message : "";
            }), refusal: c => c.Target != null && c.Unit.Memory.UsedThisFight.Contains("assessed:" + c.Encounter._order.IndexOf(c.Target)) ? "Ten cel już został oceniony." : null),
            Feat("Intimidating Strike", 2, StrikeNeed.Melee, c => c.Encounter.StrikeAction(c, StrikeSpec.Plain, r =>
            {
                if (r.HitForDamage && !c.Target.IsImmune("mental"))
                    Inflict(c.Target, Condition.Frightened, r.Critical ? 2 : 1);
                return "";
            })),
            Feat("Brutish Shove", 1, StrikeNeed.TwoHanded, c => c.Encounter.StrikeAction(c, StrikeSpec.Plain, r => c.Encounter.ShoveAfterHit(c, r)), press: true),
            Feat("Combat Grab", 1, StrikeNeed.FreeHand, c => c.Encounter.StrikeAction(c, StrikeSpec.Plain, r => c.Encounter.HoldAfterHit(c, r)), press: true),
            Feat("Dueling Parry", 1, StrikeNeed.OneHanded, c =>
            {
                AddModifier(c.Unit, c.Unit, "Dueling Parry", EffectEnd.SourceTurnStart, 1, "ac", 2, "circumstance");
                return c.Encounter.Done($"{c.Unit.Name} zasłania się bronią: +2 do AC.");
            }, target: ActionTarget.None),
            Feat("Double Shot", 2, StrikeNeed.Ranged, c => c.Encounter.DoubleShot(c), flourish: true, refusal: c => ReloadRefusal(c)
                ?? (c.Target != null && c.Encounter.SecondShotTarget(c.Unit, c.Target, c.Strike) == null ? "Potrzebny jest drugi cel w zasięgu." : null)),
            Feat("Dual-Handed Assault", 1, StrikeNeed.OneHanded, c => c.Encounter.StrikeAction(c, new StrikeSpec { DamageModifier = c.Strike.Weapon.HasTrait<TwoHandTrait>() ? 2 * DiceOf(c.Strike) : DiceOf(c.Strike) }), flourish: true),
            Feat("Parting Shot", 2, StrikeNeed.Ranged, c => c.Encounter.PartingShot(c), refusal: c => c.Target != null && c.Encounter.RetreatSquare(c) == null ? "Nie ma dokąd odskoczyć." : null),
            Feat("Slam Down", 2, StrikeNeed.Melee, c => c.Encounter.SlamDown(c), flourish: true),
            Feat("Swipe", 2, StrikeNeed.Melee, c => c.Encounter.StrikeBoth(c, c.Encounter.SwipeSecond(c.Unit, c.Target, c.Strike), false), flourish: true,
                refusal: c => c.Target != null && c.Encounter.SwipeSecond(c.Unit, c.Target, c.Strike) == null ? "Obok celu nie ma drugiego wroga w zasięgu." : null),
            Feat("Advantageous Assault", 1, StrikeNeed.Melee, c =>
            {
                int extra = DiceOf(c.Strike) + (c.Strike.Weapon.HandsToAttack == 2 ? 2 : 0);
                return c.Encounter.StrikeAction(c, new StrikeSpec { DamageModifier = extra, GlancingDamage = extra });
            }, press: true, refusal: c => c.Target == null || c.Target.IsProne || c.Target.IsHeld ? null : "Cel musi leżeć albo być w chwycie."),
            Feat("Dazing Blow", 1, StrikeNeed.Melee, c => c.Encounter.StrikeAction(c, StrikeSpec.Plain, r => c.Encounter.DazingSave(c, r)), press: true,
                refusal: c => c.Unit.Held == null || c.Target != null && c.Unit.Held != c.Target ? "Ten cios działa tylko na wroga, którego trzymasz." : null),
            Feat("Shatter Defenses", 1, StrikeNeed.Melee, c => c.Encounter.StrikeAction(c, StrikeSpec.Plain, r =>
            {
                // Uproszczenie: strach mija najwyżej po tylu turach, ile wynosi, więc tyle samo trwa off-guard
                if (r.HitForDamage && !c.Target.IsOut)
                    c.Encounter.Afflict(c.Target, c.Unit, "Shatter Defenses", Condition.OffGuard, 1, EffectEnd.TargetTurnEnd, Math.Max(c.Target.ConditionValue(Condition.Frightened), 1));
                return "";
            }), press: true, refusal: c => c.Target == null || c.Target.Has(Condition.Frightened) ? null : "Cel musi się bać."),
            Feat("Incredible Aim", 2, StrikeNeed.Ranged, c => c.Encounter.StrikeAction(c, new StrikeSpec { AttackModifier = 2, SeesConcealed = !c.Target.IsHiddenFrom(c.Unit) }), concentrate: true),
            Feat("Positioning Assault", 2, StrikeNeed.TwoHanded, c => c.Encounter.StrikeAction(c, StrikeSpec.Plain, r =>
                r.Hit && !c.Target.IsOut ? $" Przesunięcie: {c.Encounter.MoveWithinReach(c.Unit, c.Target, 5, AttackRules.MeleeReachFeet(c.Strike.Weapon))} stóp." : ""), flourish: true),
            Feat("Certain Strike", 1, StrikeNeed.Melee, c => c.Encounter.StrikeAction(c, new StrikeSpec { GlancingDamage = Math.Max(c.Unit.DamageBonus(c.Strike, false), 0) }), press: true),
            Feat("Debilitating Shot", 2, StrikeNeed.Ranged, c => c.Encounter.StrikeAction(c, StrikeSpec.Plain, r =>
            {
                if (r.HitForDamage)
                    c.Encounter.Afflict(c.Target, c.Unit, "Debilitating Shot", Condition.Slowed, 1, EffectEnd.TargetTurnEnd, 1);
                return "";
            }), flourish: true),
            Feat("Whirlwind Strike", 3, StrikeNeed.Melee, c => c.Encounter.WhirlwindStrike(c), flourish: true, target: ActionTarget.None,
                refusal: c => c.Encounter._order.Any(o => c.Encounter.StrikeRefusal(c.Unit, o, c.Strike, true) == null) ? null : "Nikogo nie ma w zasięgu.")
        ];

        private static string ReloadRefusal(ActionContext c) => (c.Strike?.Weapon.ActionsToReload ?? 0) > 0 ? "Ta broń za wolno się ładuje." : null;

        private static string LastStrikeRefusal(ActionContext c)
        {
            return c.Unit.Memory.LastAction == "Strike" && c.Unit.Memory.LastStrike is { Hit: true } last && !last.Target.IsOut ? null : "Ostatnią akcją musi być udany Strike.";
        }

        private static CombatAction[] OtherFeats() =>
        [
            Feat("Furious Finish", 1, StrikeNeed.Any, c => c.Encounter.FuriousFinish(c), rage: true),
            Feat("Knockback", 1, StrikeNeed.None, c =>
            {
                Combatant target = c.Unit.Memory.LastStrike.Target;
                return c.Encounter.Done($"{c.Unit.Name} odrzuca {target.Name}.{c.Encounter.PushText(c.Unit, target, 5)}");
            }, rage: true, target: ActionTarget.None, refusal: LastStrikeRefusal),
            Feat("Terrifying Howl", 1, StrikeNeed.None, c => c.Encounter.TerrifyingHowl(c), rage: true, target: ActionTarget.None, refusal: c =>
                c.Encounter.Watchers(c.Unit).Any(f => BattleGrid.DistanceFeet(c.Unit, f) <= 30 && !c.Unit.Memory.Demoralized.Contains(f)) ? null : "W zasięgu nie ma nikogo, kogo da się jeszcze zastraszyć."),
            Feat("Smite", 1, StrikeNeed.None, c =>
            {
                foreach (Combatant foe in c.Encounter._order)
                    RemoveWhere(foe, e => e.Name == "Smite" && e.Source == c.Unit);
                ActiveEffect smite = Timed("Smite", c.Unit, EffectEnd.SourceTurnStart, 1);
                bool master = c.Player.Strikes.Any(s => c.Player.Core.GetWeaponRank(s.Weapon, c.Player.ClassStats) >= ProficiencyRank.Master);
                smite.SourceDamage = (master ? 4 : 3, null);
                c.Target.AddEffect(smite);
                return c.Encounter.Done($"{c.Unit.Name} skupia gniew na {c.Target.Name}.");
            }, concentrate: true, range: 1000),
            Feat("Raise Symbol", 1, StrikeNeed.None, c =>
            {
                AddModifier(c.Unit, c.Unit, "Raise Symbol", EffectEnd.SourceTurnStart, 1, "saves", 2, "circumstance");
                return c.Encounter.Done($"{c.Unit.Name} wznosi symbol wiary: +2 do rzutów obronnych.");
            }, target: ActionTarget.None),
            Feat("Kip Up", 0, StrikeNeed.None, c =>
            {
                c.Unit.IsProne = false;
                return c.Encounter.Done($"{c.Unit.Name} zrywa się na nogi.");
            }, target: ActionTarget.None, refusal: c => !c.Unit.IsProne ? "Ta jednostka już stoi." : c.Unit.CannotMove ? "Ta jednostka nie może się teraz ruszyć." : null),
            Feat("Flying Kick", 2, StrikeNeed.Unarmed, c => c.Encounter.FlyingKick(c), range: 25,
                refusal: c => c.Target != null && c.Encounter.KickLanding(c) == null ? "Nie da się doskoczyć do tego celu." : null),
            Feat("Dragon Roar", 1, StrikeNeed.None, c => c.Encounter.DragonRoar(c), target: ActionTarget.None,
                refusal: c => c.Unit.Stance?.Feat != "Dragon Stance" ? "Potrzebna jest Dragon Stance." : c.Unit.Memory.DragonRoarCooldown > 0 ? "Ryk trzeba odczekać." : null),
            Feat("Mountain Stronghold", 1, StrikeNeed.None, c =>
            {
                AddModifier(c.Unit, c.Unit, "Mountain Stronghold", EffectEnd.SourceTurnStart, 1, "ac", 2, "circumstance");
                return c.Encounter.Done($"{c.Unit.Name} trwa jak góra: +2 do AC.");
            }, target: ActionTarget.None, refusal: c => c.Unit.Stance?.Feat == "Mountain Stance" ? null : "Potrzebna jest Mountain Stance."),
            Feat("One-Inch Punch", 2, StrikeNeed.Unarmed, c => c.Encounter.StrikeAction(c, new StrikeSpec { ExtraDice = 1 + Steps(c.Unit.Level, 10, 18) })),
            Feat("Tiger Slash", 2, StrikeNeed.Stance, c => c.Encounter.StrikeAction(c, new StrikeSpec { ExtraDice = c.Unit.Level >= 14 ? 3 : 2 }, r =>
            {
                if (r.Critical && r.Dealt > 0)
                    Bleed(c.Target, $"1d4+{Math.Max(c.Player.Core.AbilityModifier(AbilityScore.Strength), 0)}");
                return c.Encounter.ShoveAfterHit(c, r, true);
            }), refusal: c => c.Unit.Stance?.Feat == "Tiger Stance" ? null : "Potrzebna jest Tiger Stance."),
            Feat("Wolf Drag", 2, StrikeNeed.Stance, c => c.Encounter.StrikeAction(c, new StrikeSpec { FatalDie = Dice.DiceSize.D12 }, r =>
            {
                if (r.Hit && !c.Target.IsOut)
                    c.Target.IsProne = true;
                return r.Hit ? $" {c.Target.Name} pada na ziemię." : "";
            }), refusal: c => c.Unit.Stance?.Feat == "Wolf Stance" ? null : "Potrzebna jest Wolf Stance."),
            Feat("Hunted Shot", 1, StrikeNeed.Ranged, c =>
            {
                (StrikeResult first, StrikeResult second) = c.Encounter.StrikeTwice(c);
                return c.Encounter.FinishPair(c, first, second);
            }, flourish: true, prey: true, refusal: ReloadRefusal),
            Feat("Hunter's Aim", 2, StrikeNeed.Ranged, c => c.Encounter.StrikeAction(c, new StrikeSpec { AttackModifier = 2, IgnoresLesserCover = true, SeesConcealed = !c.Target.IsHiddenFrom(c.Unit) }), prey: true, concentrate: true),
            Feat("Deadly Aim", 1, StrikeNeed.Ranged, c => c.Encounter.StrikeAction(c, new StrikeSpec { AttackModifier = -2, DamageModifier = 4 + 2 * Steps(c.Unit.Level, 11, 15) }), flourish: true, prey: true),
            Feat("Head Stomp", 1, StrikeNeed.Unarmed, c => c.Encounter.StrikeAction(c, StrikeSpec.Plain, r =>
            {
                if (r.Hit)
                {
                    c.Encounter.Afflict(c.Target, c.Unit, "Head Stomp", Condition.Stupefied, r.Critical ? 2 : 1, EffectEnd.SourceTurnEnd, 2);
                    c.Encounter.Afflict(c.Target, c.Unit, "Head Stomp (obrona)", Condition.OffGuard, 1, EffectEnd.SourceTurnEnd, 2);
                }
                return "";
            }), refusal: c => c.Target == null || c.Target.IsProne ? null : "Cel musi leżeć."),
            Feat("Skirmish Strike", 1, StrikeNeed.Any, c => c.Encounter.StrikeAction(c, StrikeSpec.Plain, _ =>
            {
                c.Unit.Actions.GrantFreeStep();
                return " Darmowy krok.";
            }), flourish: true),
            Feat("Twist the Knife", 1, StrikeNeed.None, c =>
            {
                Combatant target = c.Unit.Memory.LastStrike.Target;
                Bleed(target, $"{c.Unit.SneakAttackDice}");
                return c.Encounter.Done($"{c.Unit.Name} przekręca ostrze, {target.Name} krwawi.");
            }, target: ActionTarget.None, refusal: c => LastStrikeRefusal(c) ?? (c.Unit.Memory.LastStrike is { SneakAttack: true, Dealt: > 0, Thrown: false } last && last.Strike.Weapon.Kind == WeaponKind.Melee ? null : "Ostatni cios musi być Sneak Attackiem wręcz.")),
            Feat("Extravagant Parry", 1, StrikeNeed.Melee, c =>
            {
                int bonus = HasFreeHand(c.Player) || c.Strike.Weapon.HasTrait<ParryTrait>() ? 2 : 1;
                AddModifier(c.Unit, c.Unit, "Extravagant Parry", EffectEnd.SourceTurnStart, 1, "ac", bonus, "circumstance");
                return c.Encounter.Done($"{c.Unit.Name} paruje z fantazją: +{bonus} do AC.");
            }, target: ActionTarget.None, refusal: c => c.Strike?.Weapon.HandsToAttack == 2 ? "Potrzebna jest broń jednoręczna." : null)
        ];

        private static CombatAction FinisherAction(string name, Func<ActionContext, ActionResult> run, Func<ActionContext, string> refusal = null, string summary = null)
        {
            return new CombatAction
            {
                Name = name, Requires = name, Group = ActionGroup.Class, Target = ActionTarget.Enemy, Need = StrikeNeed.Precise, Finisher = true, Run = run, Refusal = refusal,
                Summary = summary ?? FeatList.Summaries[name]
            };
        }

        private static string DamageRefusal(ActionContext c, params WeaponDamageType[] types)
        {
            return c.Strike != null && types.Contains(c.Strike.Carried?.CurrentDamageType ?? c.Strike.Weapon.DamageType) ? null : "Ta broń zadaje niewłaściwy typ obrażeń.";
        }

        private static CombatAction[] FinisherActions() =>
        [
            FinisherAction("Confident Finisher", c => c.Encounter.Finisher(c, halfOnMiss: true),
                summary: "Finiszer: Strike z kośćmi Precise Strike, a przy zwykłej porażce połowa tych obrażeń. Zużywa panache i kończy ataki w turze."),
            FinisherAction("Unbalancing Finisher", c => c.Encounter.Finisher(c, r =>
            {
                if (r.HitForDamage)
                    c.Encounter.Afflict(c.Target, c.Unit, "Unbalancing Finisher", Condition.OffGuard, 1, EffectEnd.SourceTurnEnd, 2);
                return "";
            })),
            FinisherAction("Impaling Finisher", c => c.Encounter.StrikeBoth(c, c.Encounter.BehindOf(c.Unit, c.Target), true), c =>
                DamageRefusal(c, WeaponDamageType.Bludgeoning, WeaponDamageType.Piercing)
                ?? (c.Target != null && BattleGrid.DistanceFeet(c.Unit, c.Target) > 5 ? "Cel musi stać obok." : null)),
            FinisherAction("Bleeding Finisher", c => c.Encounter.Finisher(c, r =>
            {
                if (r.Hit)
                    Bleed(c.Target, $"{2 + Steps(c.Unit.Level, 5, 9, 13, 17)}d6");
                return "";
            }), c => DamageRefusal(c, WeaponDamageType.Slashing, WeaponDamageType.Piercing)),
            FinisherAction("Stunning Finisher", c => c.Encounter.Finisher(c, r => c.Encounter.StunningFinisher(c, r))),
            FinisherAction("Stumbling Finisher", c => c.Encounter.Finisher(c, r => c.Encounter.ShoveAfterHit(c, r, true)))
        ];
    }
}
