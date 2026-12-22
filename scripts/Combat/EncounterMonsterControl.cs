using System;
using System.Collections.Generic;
using System.Linq;
using Tracefinder.Character;
using Tracefinder.Gameplay;

namespace Tracefinder.Combat
{
    // Ręczne sterowanie potworami przez GM-a: kto prowadzi turę i zdolności potwora jako zwykłe akcje z listy
    public partial class Encounter
    {
        // Tury potworów prowadzi GM zamiast EnemyAi. Reakcje nadal dzieją się same.
        public bool GmPlaysMonsters { get; set; }

        private (Combatant Unit, int Round) _handedOver;

        // Oddaje grze resztę tury obecnego potwora, bez zmiany ustawienia dla pozostałych
        public ActionResult GmHandOver()
        {
            if (Current is not MonsterCombatant monster || IsAutomatic(monster))
                return new ActionResult(false, "Teraz nie gra żaden potwór prowadzony przez GM-a.");
            _handedOver = (monster, Round);
            return new ActionResult(true, $"{monster.Name}: turę kończy gra.");
        }

        private bool GmControls(Combatant unit) => GmPlaysMonsters && unit is MonsterCombatant && _handedOver != (unit, Round);

        private static string FollowUpName(string effect)
        {
            string kind = effect.Replace("improved-", "") switch { "grab" => "Grab", "knockdown" => "Knockdown", _ => "Push" };
            return effect.StartsWith("improved") ? "Improved " + kind : kind;
        }

        private static CombatAction Ability(string name, int cost, string summary, Func<Encounter, string> refusal, Func<Encounter, ActionResult> run, bool attack = false) => new()
        {
            Name = name, Cost = cost, Group = ActionGroup.Monster, PaysItself = true, Summary = summary,
            Refusal = c => Hindered(c.Unit, attack) ?? refusal(c.Encounter), Run = c => run(c.Encounter)
        };

        private static CombatAction TargetedAbility(string name, int cost, string summary, Func<Encounter, Combatant, string> refusal, Func<Encounter, Combatant, ActionResult> run) => new()
        {
            Name = name, Cost = cost, Group = ActionGroup.Monster, PaysItself = true, Summary = summary, Target = ActionTarget.Enemy,
            Refusal = c => Hindered(c.Unit, true) ?? (c.Target == null ? null : refusal(c.Encounter, c.Target)), Run = c => run(c.Encounter, c.Target)
        };

        private static string Hindered(Combatant unit, bool attack)
        {
            if (unit.IsPacified)
                return $"{unit.Name} nie może teraz atakować.";
            return attack && unit.IsRestrained ? "Skrępowana jednostka może tylko próbować się wyrwać." : null;
        }

        // Zdolności ze statblocku, także te chwilowo niedostępne
        private static List<CombatAction> MonsterActions(MonsterCombatant monster)
        {
            Statblock block = monster.Statblock;
            List<CombatAction> actions = new();
            foreach (string effect in monster.Strikes.Select(s => s.Monster.Effects.FirstOrDefault()).Where(e => e != null).Distinct())
            {
                actions.Add(Ability(FollowUpName(effect), effect.StartsWith("improved") ? 0 : 1, "Zaraz po trafieniu tym atakiem: test Atletyki przeciw trafionemu celowi.",
                    e => monster.FollowUp.Target != null && monster.FollowUp.Effect != effect ? "Ostatni cios tego nie umożliwia." : e.FollowUpRefusal(), e => e.UseFollowUp(), true));
            }
            if (block.Strikes.Any(s => s.Effects.Any(x => x.EndsWith("grab"))))
                actions.Add(Ability("Keep Hold", 1, "Trzymany cel zostaje w uścisku także na następną turę, bez testu.", e => e.KeepHoldRefusal(), e => e.KeepHold()));
            foreach (MonsterBurst burst in block.Bursts)
            {
                string recharge = $"DC {burst.Dc}, ponownie za {burst.Recharge} rund.";
                actions.Add(AreaAction(burst.Effect.Name, burst.Effect, 1, recharge,
                    () => monster.CooldownOf(burst) is int left and > 0 ? $"Gotowe za {left} rund." : null, (e, point) => e.UseBurst(burst, point)));
            }
            foreach (MonsterSpell known in block.Spells)
            {
                string uses = $"Ranga {known.Rank}, DC {known.Dc}{(known.Uses > 0 ? $", użyć na dzień: {known.Uses}" : "")}.";
                // To samo zaklęcie bywa znane na dwóch rangach
                string name = block.Spells.Count(k => k.Spell == known.Spell) > 1 ? $"{known.Spell.Name} (ranga {known.Rank}{(known.Uses > 0 ? "" : ", bez limitu")})" : known.Spell.Name;
                actions.Add(AreaAction(name, known.Spell, known.Rank, uses,
                    () => monster.CanCast(known) ? null : "To zaklęcie jest już zużyte.", (e, point) => e.CastMonsterSpell(known, point)));
            }
            if (block.Constrict.Formula != null)
                actions.Add(Ability("Constrict", 1, $"Zgniata trzymany cel: {block.Constrict.Formula}, Fortitude DC {block.Constrict.Dc}. Raz na turę.", e => e.ConstrictRefusal(), e => e.UseConstrict()));
            if (block.Swallow != null)
                actions.Add(Ability(SwallowName, 1, "Połyka trzymany cel: Atletyka przeciw Refleksowi. Liczy się jako atak.", e => e.SwallowRefusal(), e => e.UseSwallow(), true));
            if (block.Rend != null)
                actions.Add(Ability("Rend", 1, $"Po dwóch trafieniach z rzędu w ten sam cel ({block.Rend}) zadaje obrażenia jeszcze raz.", e => e.RendRefusal(), e => e.UseRend(), true));
            if (block.Frenzy.Count > 0)
                actions.Add(TargetedAbility("Draconic Frenzy", 2, $"Seria ataków: {string.Join(", ", block.Frenzy.Select(f => f.Count > 1 ? $"{f.Count}x {f.Strike}" : f.Strike))}.",
                    (e, foe) => e.FrenzyStrikes(monster, foe).Count < 2 ? "Cel jest poza zasięgiem." : null, (e, foe) => e.UseFrenzy(foe)));
            if (block.Trample != null)
                actions.Add(Ability("Trample", 3, $"Przebiega przez wrogów na drodze, Reflex DC {block.Trample.Dc}. Drogę wybiera gra.",
                    e => e.PlanTrample().Victims.Count == 0 ? "Nie ma kogo stratować." : null, e => e.UseTrample(), true));
            if (monster.Knack("impaling-charge") != null || monster.Knack("pounce") != null)
            {
                bool impaling = monster.Knack("impaling-charge") != null;
                actions.Add(TargetedAbility(impaling ? "Impaling Charge" : "Pounce", impaling ? 2 : 1, impaling ? "Stride i cios rogiem, który nadziewa trafiony cel." : "Stride i cios wręcz na końcu ruchu.",
                    (e, foe) => e.ChargeRefusal(foe), (e, foe) => e.UseCharge(foe)));
            }
            if (monster.Knack("speed-surge") != null || monster.Knack("gallop") != null)
            {
                bool surge = monster.Knack("speed-surge") != null;
                actions.Add(Ability(surge ? "Speed Surge" : "Gallop", surge ? 1 : 2, surge ? "Dwa ruchy za jedną akcję, trzy razy na dzień. Potem wskaż pola przyciskiem Stride." : "Dwa ruchy z szybkością większą o 10 stóp. Potem wskaż pola przyciskiem Stride.",
                    e => e.DashRefusal(), e => e.UseDash()));
            }
            if (monster.Knack("lunging-bite") != null)
                actions.Add(TargetedAbility("Lunging Bite", 2, $"Atak paszczą z zasięgiem {LungeFeet} stóp.",
                    (_, foe) => BattleGrid.DistanceFeet(monster, foe) > LungeFeet ? "Cel jest poza zasięgiem." : null, (e, foe) => e.UseLungingBite(foe)));
            if (monster.Knack("thrash") != null)
                actions.Add(Ability("Thrash", 2, "Po jednym ciosie w każdego wroga w zasięgu, z tą samą karą MAP.", e => e.ThrashTargets() == 0 ? "Nikogo nie ma w zasięgu." : null, e => e.UseThrash(), true));
            if (monster.Knack("terrifying-croak") is int croak)
                actions.Add(Ability("Terrifying Croak", 1, $"Strach 1 u wrogów w promieniu {CroakFeet} stóp, Will DC {croak}. Raz na walkę.", e => e.CroakRefusal(), e => e.UseCroak()));
            if (block.Area is { } area)
                actions.Add(Ability(area.Name, area.Actions, $"Emanacja {area.RadiusFeet} stóp, DC {area.Dc}, przerwa 1d4 rund.",
                    e => monster.RoundsUntilRecharge > 0 ? $"Gotowe za {monster.RoundsUntilRecharge} rund." : e.AreaAbilityTargets().Count == 0 ? "Brak celu w zasięgu zdolności." : null, e => e.UseAreaAbility()));
            if (monster.DisarmedWeaponDropped)
                actions.Add(Ability("Recover Weapon", 1, "Podnosi wytrąconą broń.", _ => null, e => e.RecoverWeapon(), true));
            return actions;
        }

        // Zionięcie albo zaklęcie: cel, pole lub samo rzucenie, zależnie od kształtu obszaru
        private static CombatAction AreaAction(string name, Spell spell, int rank, string numbers, Func<string> spent, Func<Encounter, GridPos, ActionResult> run)
        {
            int cost = spell.Actions;
            bool atPoint = TargetsPoint(spell, rank, cost);
            bool atFoe = !atPoint && NeedsTarget(spell, rank, cost);
            return new CombatAction
            {
                Name = name, Cost = cost, Group = ActionGroup.Monster, PaysItself = true, Summary = numbers, Spell = spell, SpellRank = rank,
                Target = atPoint ? ActionTarget.Cell : atFoe ? ActionTarget.Enemy : ActionTarget.None,
                Cells = atPoint ? c => c.Encounter.Grid.AllCells().Where(p => c.Encounter.SpellPointRefusal(spell, p, rank, cost) == null) : null,
                Preview = atPoint ? (e, point) => e.SpellPointRefusal(spell, point, rank, cost) == null ? e.SpellCells(spell, point, rank, cost) : [] : null,
                Refusal = c => Hindered(c.Unit, false) ?? spent() ?? (c.Target == null ? null : c.Encounter.SpellTargetRefusal(spell, c.Target, rank, cost)),
                Run = c => run(c.Encounter, c.Point)
            };
        }
    }
}
