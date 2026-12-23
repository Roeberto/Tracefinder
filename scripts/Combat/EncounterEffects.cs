using System;
using System.Collections.Generic;
using System.Linq;
using Tracefinder.Character;
using Tracefinder.Gameplay;
using Tracefinder.Items;

namespace Tracefinder.Combat
{
    // Obrażenia z typami, przebieg tury ze stanami, strefy zaklęć i aury
    public partial class Encounter
    {
        private const int PersistentRecoveryDc = 15;
        private const int ConcealedDc = 5;
        private const int HiddenDc = 11;

        // ---------- kto z kim walczy ----------

        // Kontrolowany bije dawnych sojuszników, zdezorientowany każdego
        public bool CanAttack(Combatant attacker, Combatant target)
        {
            if (target == attacker || target.IsOut || Separated(attacker, target))
                return false;
            return attacker.Has(Condition.Confused) || target.Side != attacker.EffectiveSide;
        }

        // Tury tych jednostek prowadzi gra: potworów (chyba że gra nimi GM), zwierząt i postaci, które nad sobą nie panują
        public bool IsAutomatic(Combatant unit) => unit.ActsOnItsOwn || unit is not PlayerCombatant && !GmControls(unit);

        // ---------- obrażenia ----------

        // Zwraca HP naprawdę stracone przez cel, po odpornościach, słabościach i tymczasowych HP
        public int DealDamage(Combatant source, Combatant target, IEnumerable<DamagePart> parts, bool critical = false, bool wake = true, bool skipResistance = false, IEnumerable<string> tags = null)
        {
            parts = QuellSound(source, target, parts);
            List<string> materials = tags?.ToList() ?? new List<string>();
            int special = materials.Count > 0 && !skipResistance ? target.TagWeakness(materials) : 0;
            int total = 0;
            int cutting = 0;
            foreach (DamagePart part in parts)
            {
                if (part.Amount <= 0 || target.IsImmune(part.Type))
                    continue;
                InterruptRegeneration(target, part.Type);
                // Słabość na materiał albo świętość liczy się raz na cios i nie sumuje się ze słabością na typ
                int weakness = Math.Max(target.Weakness(part.Type), special);
                special = 0;
                int resistance = Math.Max(Math.Max(target.Resistance(part.Type, materials), Math.Max(GearResistance(target, part.Type), Math.Max(SacredResistance(source, target, part.Type), AegisResistance(target, part.Type)))) - target.ModifierValue("resdown"), 0);
                int change = skipResistance ? 0 : weakness - (part.IgnoresResistance ? 0 : resistance);
                total += Math.Max(part.Amount + change, 0);
                if (part.Type is "piercing" or "slashing")
                    cutting += Math.Max(part.Amount + change, 0);
            }
            if (target is MonsterCombatant { Hardness: > 0 } construct)
                total -= HardnessAgainst(construct.Hardness, materials);
            if (total <= 0)
                return 0;

            total = AbsorbWithScars(target, total, critical && source != null, parts.Any(p => DamageTypes.IsPhysical(p.Type) && p.Type != "bleed"));
            total = AbsorbWithSalve(target, total, parts.Any(p => DamageTypes.IsPhysical(p.Type) && p.Type != "bleed"));
            total = TryForceShield(target, TryChampionReaction(source, target, total));
            if (total <= 0)
                return 0;
            int absorbed = target.AbsorbWithTemporaryHp(total);
            int lost = EndureBlow(target, SurviveBlow(target, total - absorbed, source != null && parts.Any(p => DamageTypes.IsPhysical(p.Type) && p.Type != "bleed")));
            if (lost > 0)
                target.Health.TakeDamage(lost, critical);
            if (parts.Any(p => p.Type == "fire") && Wields(target, "immolation"))
                Ignite(target, "1d10", "fire");
            if (parts.Any(p => p.Type == "void"))
                SproutLife(target);
            (target as MonsterCombatant)?.StrainArmor(critical);
            TryRupture(target, cutting);
            AnswerWound(target);
            TraceDamage(source, target, parts);
            if (_resolving != null && source == _resolving.Caster)
                MirrorHarm(source, target, total, parts.First().Type);
            Spite(source, target);
            if (source != null && source.Side != target.Side)
                source.Memory.HarmedFoe = true;

            if (wake && target.Has(Condition.Unconscious) && !target.Effects.Any(e => e.KeepsAsleep))
            {
                target.ClearCondition(Condition.Unconscious);
                Write($"{target.Name} budzi się.");
            }
            // Oczarowany albo uspokojony cel przestaje być bierny, gdy ktoś go zrani
            if (source != null && source.Side != target.Side)
                RemoveWhere(target, e => e.Pacified);
            return total;
        }

        private int DealDamage(Combatant source, Combatant target, int amount, string type, bool critical = false)
        {
            return DealDamage(source, target, new[] { new DamagePart(amount, type) }, critical);
        }

        // Zaklęcie Shield samo blokuje reakcją, po czym się kończy
        private int TryForceShield(Combatant target, int amount)
        {
            ActiveEffect shield = target.Effects.FirstOrDefault(e => e.Spell?.Script == "shield");
            if (shield == null || target.Actions.Reaction <= 0 || target.CannotReact)
                return amount;
            target.Actions.UseReaction();
            target.RemoveEffect(shield);
            int hardness = 5 * (1 + (shield.Rank - 1) / 2);
            Write($"{target.Name} zatrzymuje magiczną tarczą {Math.Min(hardness, amount)} obrażeń.");
            return Math.Max(amount - hardness, 0);
        }

        // Leczenie z premiami celu (Healer's Blessing, Angelic Halo)
        private int HealUnit(Combatant target, int amount, bool fromSpell = true)
        {
            if (fromSpell)
                amount = Math.Max(amount + target.ModifiersOf("heal").Select(m => m.Value).Where(v => v > 0).DefaultIfEmpty(0).Max() + target.ModifiersOf("heal").Select(m => m.Value).Where(v => v < 0).DefaultIfEmpty(0).Min(), 0);
            int before = target.Health.CurrentHp;
            target.Health.HealDamage(amount);
            MakeRoom(target);
            if (fromSpell && target.Health.CurrentHp > before)
                SproutLife(target);
            return target.Health.CurrentHp - before;
        }

        // Na polu powalonego ktoś mógł w tym czasie stanąć, więc ocucony wstaje na najbliższym wolnym
        private void MakeRoom(Combatant unit)
        {
            if (unit.IsOut || unit.SwallowedBy != null || !Occupants(unit, unit.Position).Any())
                return;
            if (NearestFree(unit.Position, unit) is GridPos free)
                unit.Position = free;
        }

        private static void RemoveWhere(Combatant unit, Func<ActiveEffect, bool> match)
        {
            foreach (ActiveEffect effect in unit.Effects.Where(match).ToList())
                unit.RemoveEffect(effect);
        }

        // Wroga akcja kończy zwykłą niewidzialność i Sanctuary
        private void ActsHostile(Combatant unit)
        {
            RemoveWhere(unit, e => e.EndsOnHostility);
        }

        // Dodatkowa kość broni z Runic Weapon, zamiast słabszej runy striking
        private static int BonusWeaponDice(Combatant attacker)
        {
            return attacker.ModifiersOf("dice").Where(m => m.Die == 0).Select(m => m.Value).DefaultIfEmpty(0).Max();
        }

        // Obrażenia ataku razem z dodatkowymi kośćmi z zaklęć i piętnem na celu; kości podwaja krytyk
        private static List<DamagePart> StrikeDamage(Combatant attacker, Combatant target, int amount, string type, bool critical)
        {
            List<DamagePart> parts = new() { new DamagePart(amount, type) };
            IEnumerable<EffectModifier> extra = attacker.ModifiersOf("dice").Where(m => m.Die > 0);
            if (attacker.Side != target.Side)
                extra = extra.Concat(target.ModifiersOf("brand"));
            foreach (EffectModifier dice in extra)
                parts.Add(new DamagePart(Dice.Roll(dice.Die, dice.Value) * (critical ? 2 : 1), dice.Type));
            if (IsDiscordant(attacker))
                parts.Add(new DamagePart(Dice.Roll(Dice.DiceSize.D6, 1) * (critical ? 2 : 1), "sonic"));
            return parts;
        }

        // Fire Shield, Vibrant Thorns i podobne ranią tego, kto trafi wręcz
        private string TakeThorns(Combatant attacker, Combatant target)
        {
            string text = "";
            foreach (EffectModifier thorns in target.ModifiersOf("thorns").ToList())
            {
                int dealt = DealDamage(target, attacker, Dice.Roll(thorns.Die, thorns.Value), thorns.Type);
                if (dealt > 0)
                    text += $" {attacker.Name} traci {dealt} HP ({DamageTypes.DisplayName(thorns.Type)}).";
            }
            return text;
        }

        // Sanctuary: atakujący musi zdać Will, inaczej traci akcję
        private string FailsSanctuary(Combatant attacker, Combatant target)
        {
            ActiveEffect sanctuary = target.Effects.FirstOrDefault(e => e.Modifiers.Any(m => m.Kind == "sanctuary"));
            if (sanctuary == null)
                return null;
            Check.Result roll = RollSave(attacker, sanctuary.Save, sanctuary.Dc, sanctuary.Spell, sanctuary.Rank);
            if (roll.Degree == DegreeOfSuccess.CriticalSuccess)
                target.RemoveEffect(sanctuary);
            return roll.Degree >= DegreeOfSuccess.Success ? null : $"{attacker.Name} nie potrafi podnieść ręki na {target.Name} (Sanctuary).";
        }

        // ---------- widoczność ----------

        // Płaski test, gdy celu nie widać dobrze. Zero oznacza, że test nie jest potrzebny.
        public int ConcealmentDc(Combatant attacker, Combatant target)
        {
            if (attacker.HasModifier("truesight") && !attacker.Has(Condition.Blinded) && !target.IsHiddenFrom(attacker))
                return attacker.Has(Condition.Dazzled) ? ConcealedDc : 0;
            // Thousand Visions: do 30 stóp nic się nie ukryje, a dalej wszystko się rozmywa
            if (attacker.HasModifier(VisionsKind))
                return BattleGrid.DistanceFeet(attacker, target) > 30 ? HiddenDc : SightDc(attacker, target) == HiddenDc ? ConcealedDc : 0;
            // Supernatural Senses: w szale węch pomaga trafić to, czego nie widać
            if (attacker.IsRaging && attacker.Knows("Supernatural Senses") && !target.HasModifier(BeaconKind))
                return SightDc(attacker, target) switch { ConcealedDc => 3, HiddenDc => 9, int dc => dc };
            return SightDc(attacker, target);
        }

        private int SightDc(Combatant attacker, Combatant target)
        {
            bool seesInvisible = attacker.HasModifier("see");
            // Cat's Eye Elixir: do 30 stóp ukryty jest tylko niewyraźny, a częściowo ukryty zwyczajnie widoczny
            // Blind-Fight działa tak samo, ale na każdą odległość
            bool catEye = attacker.Knows("Blind-Fight") || attacker.HasModifier("cateye") && BattleGrid.DistanceFeet(attacker, target) <= 30;
            if (attacker.HasModifier(EchoKind))
                return attacker.Has(Condition.Blinded) || target.IsHiddenFrom(attacker) || (target.Has(Condition.Invisible) || target.Has(Condition.Undetected)) && !seesInvisible ? ConcealedDc : 0;
            if (attacker.Has(Condition.Blinded) || target.IsHiddenFrom(attacker) || (target.Has(Condition.Invisible) || target.Has(Condition.Undetected)) && !seesInvisible)
                return catEye ? ConcealedDc : HiddenDc;
            // Iskry Beacon Shot zdradzają niewyraźny cel
            if (target.HasModifier(BeaconKind) && !attacker.Has(Condition.Dazzled))
                return 0;
            if (attacker.Has(Condition.Dazzled) || target.Has(Condition.Concealed) || target.Has(Condition.Invisible) || IsDazzledByCloak(attacker) || attacker.Effects.Any(e => e.Name == ShroudName))
                return catEye && !attacker.Has(Condition.Dazzled) ? 0 : ConcealedDc;
            return 0;
        }

        // Cloak of Colors olśniewa sąsiadów
        private bool IsDazzledByCloak(Combatant attacker)
        {
            return _order.Any(c => c.Side != attacker.Side && !c.IsOut && c.HasModifier("dazzle") && BattleGrid.DistanceFeet(c, attacker) <= 5);
        }

        // Null, gdy test się udał albo nie był potrzebny
        private string FailsConcealment(Combatant attacker, Combatant target)
        {
            int dc = ConcealmentDc(attacker, target);
            if (dc == 0)
                return null;
            int flat = Dice.Roll(Dice.DiceSize.D20, 1);
            // Eye of Fortune: dwa rzuty i lepszy wynik
            if (flat < dc && Wields(attacker, "luck"))
                flat = Math.Max(flat, Dice.Roll(Dice.DiceSize.D20, 1));
            return flat >= dc ? null : $"{attacker.Name} nie widzi dobrze celu {target.Name}: {flat} przeciw DC {dc}, atak chybia.";
        }

        // ---------- przebieg tury ----------

        // Zwraca false, gdy jednostka traci całą turę
        private bool StartUnitTurn(Combatant unit)
        {
            unit.Memory.StartTurn();
            if (unit.Memory.RageCooldown > 0)
                unit.Memory.RageCooldown--;
            if (unit.Memory.BreathCooldown > 0)
                unit.Memory.BreathCooldown--;
            if (unit.Memory.DragonRoarCooldown > 0)
                unit.Memory.DragonRoarCooldown--;
            // Revitalizing Rage: wystarczy jedna tura bez szału
            if (!unit.IsRaging && unit.Knows("Revitalizing Rage"))
                unit.Memory.RageCooldown = 0;
            ExpireAtSourceStart(unit);
            unit.Actions.ResetTurn();
            FulfillProphecies(unit);
            RemoveWhere(unit, e => e.End == EffectEnd.TargetTurnStart);
            if (unit.IsOut)
                return true;
            StartTurnFeats(unit);
            StartGearTurn(unit);
            StartMasterTurn(unit);
            StartDevotedTurn(unit);
            StartArchmageTurn(unit);

            int regeneration = unit.ModifierValue("regen");
            if (regeneration > 0 && HealUnit(unit, regeneration, false) is int healed && healed > 0)
                Write($"{unit.Name} odzyskuje {healed} HP.");
            if (unit is MonsterCombatant monster)
                StartMonsterTurn(monster);
            EnterMonsterAuras(unit);
            StartTurnInHazards(unit);
            TickSpiritLink(unit);
            foreach (ActiveZone zone in _zones.Where(z => z.Zone?.When == "start" && z.Contains(this, unit)).ToList())
                TriggerZone(zone, unit);
            ReportFallen();
            if (unit.IsOut)
                return true;

            if (unit.CannotReact)
                unit.Actions.UseReaction();
            // Quickstrike daje akcję tylko na atak; uproszczenie: tak jak Haste także na ruch
            if (unit.Has(Condition.Quickened) || unit is PlayerCombatant armed && (armed.Core.EquippedWeapon?.HasRune("quickstrike") == true || armed.Core.OffHandWeapon?.HasRune("quickstrike") == true))
                unit.Actions.GrantHaste();
            GrantQuickness(unit);
            if (unit.IsHelpless)
            {
                unit.Actions.UseMainAction(ActionTracker.MaxMainAction);
                Write($"{unit.Name} traci turę ({string.Join(", ", new[] { Condition.Paralyzed, Condition.Petrified, Condition.Unconscious }.Where(unit.Has).Select(Conditions.DisplayName))}).");
                return false;
            }

            // Akcje stracone przez ogłuszenie liczą się też na poczet spowolnienia
            int stunned = Math.Min(unit.LingeringValue(Condition.Stunned), ActionTracker.MaxMainAction);
            if (stunned > 0)
                unit.SetLingering(Condition.Stunned, unit.LingeringValue(Condition.Stunned) - stunned);
            int lost = Math.Max(stunned, unit.ConditionValue(Condition.Slowed));
            if (lost <= 0)
                return true;
            unit.Actions.UseMainAction(lost);
            Write($"{unit.Name} traci akcje: {Math.Min(lost, ActionTracker.MaxMainAction)}.");
            return unit.Actions.CanDoAnything;
        }

        private void FinishUnitTurn(Combatant unit)
        {
            if (!unit.IsOut)
            {
                // Po Delay obrażenia ciągłe zadziałały już przy odłożeniu tury
                if (!unit.Memory.Delayed)
                    TickPersistentDamage(unit);
                TickAfflictions(unit);
                DigestSwallowed(unit);
                foreach (ActiveZone zone in _zones.Where(z => z.Zone?.When == "end" && z.Contains(this, unit)).ToList())
                    TriggerZone(zone, unit);
                RainSkyfire(unit);
                RepeatSaves(unit);
                TryWake(unit);
                if (unit.LingeringValue(Condition.Frightened) is int fear && fear > (unit.Effects.Any(e => e.KeepsFear) || InDespair(unit) ? 1 : 0))
                    unit.SetLingering(Condition.Frightened, fear - 1);
                TryRecoverFromSickness(unit);
            }
            RemoveWhere(unit, e => e.End == EffectEnd.TargetTurnEnd && --e.Turns <= 0);
            foreach (Combatant other in _order)
                RemoveWhere(other, e => e.Source == unit && e.End == EffectEnd.SourceTurnEnd && --e.Turns <= 0);
            SettleWeapons(unit);
            if (!unit.IsOut)
                FightOnItsOwn(unit);
            EndUnsustained(unit);
            EndDiversion(unit);
            LosePrayer(unit);
            EncourageAllies(unit);
            FinishMasterTurn(unit);
            FinishArchmageTurn(unit);
            unit.Memory.Provoker = null;
            ReportFallen();
        }

        private void ExpireAtSourceStart(Combatant source)
        {
            foreach (Combatant unit in _order.ToList())
                RemoveWhere(unit, e => e.Source == source && e.End == EffectEnd.SourceTurnStart && !e.FromArea && --e.Turns <= 0);
            foreach (ActiveZone zone in _zones.Where(z => z.Caster == source).ToList())
            {
                if (--zone.Turns <= 0)
                    RemoveZone(zone);
            }
            foreach (SustainedSpell spell in _sustained.Where(s => s.Caster == source).ToList())
            {
                spell.IsNew = false;
                spell.SustainedThisTurn = false;
                if (--spell.Turns <= 0)
                    EndSustained(spell);
            }
        }

        private void TickPersistentDamage(Combatant unit)
        {
            foreach (PersistentDamage persistent in unit.Persistent.Values.ToList())
            {
                int amount = Math.Max(DiceFormula.Roll(persistent.Formula) - PersistentResistance(unit), 0);
                int dealt = DealDamage(null, unit, amount, persistent.Type);
                int flat = Dice.Roll(Dice.DiceSize.D20, 1);
                bool over = flat >= PersistentRecoveryDc || dealt == 0;
                if (over)
                {
                    unit.Persistent.Remove(persistent.Type);
                    if (persistent.Type == "bleed")
                        RemoveWhere(unit, e => e.Name == BleedDazzleName);
                }
                Write($"{unit.Name}: obrażenia ciągłe {dealt} ({DamageTypes.DisplayName(persistent.Type)}){(over ? ", ustają." : ".")}");
                if (unit.IsOut)
                    return;
            }
        }

        private void RepeatSaves(Combatant unit)
        {
            foreach (ActiveEffect effect in unit.Effects.Where(e => e.RepeatSave || e.Petrifies).ToList())
            {
                Check.Result roll = RollSave(unit, effect.Save, effect.Dc, effect.Spell, effect.Rank);
                if (effect.Petrifies)
                {
                    TickPetrification(unit, effect, roll.Degree);
                    continue;
                }
                bool paralyzed = effect.Conditions.ContainsKey(Condition.Paralyzed) && effect.Turns > 1 && roll.Degree == DegreeOfSuccess.Success;
                if (paralyzed)
                    effect.Turns--;
                else if (roll.Degree >= DegreeOfSuccess.Success)
                    unit.RemoveEffect(effect);
                Write($"{unit.Name} walczy z {effect.Name}: {DegreeName(roll.Degree)}{(unit.Effects.Contains(effect) ? "." : ", efekt mija.")}");
            }
        }

        // Petrify: porażka pogłębia spowolnienie, a przy trzech cel kamienieje
        private void TickPetrification(Combatant unit, ActiveEffect effect, DegreeOfSuccess degree)
        {
            int slowed = effect.Conditions.GetValueOrDefault(Condition.Slowed);
            slowed += degree >= DegreeOfSuccess.Success ? -1 : degree == DegreeOfSuccess.CriticalFailure ? 2 : 1;
            unit.RemoveEffect(effect);
            if (slowed <= 0)
            {
                Write($"{unit.Name} otrząsa się z kamienia.");
                return;
            }
            if (slowed >= ActionTracker.MaxMainAction)
            {
                ActiveEffect stone = new() { Name = effect.Name, Source = effect.Source, Spell = effect.Spell, Rank = effect.Rank };
                stone.Conditions[Condition.Petrified] = 1;
                unit.AddEffect(stone);
                Write($"{unit.Name} zamienia się w kamień.");
                return;
            }
            effect.Conditions[Condition.Slowed] = slowed;
            unit.AddEffect(effect);
            Write($"{unit.Name} kamienieje: spowolnienie {slowed}.");
        }

        // Zwykły sen przerywa hałas walki: test Percepcji przeciw DC zaklęcia na końcu tury
        private void TryWake(Combatant unit)
        {
            foreach (ActiveEffect sleep in unit.Effects.Where(e => e.Conditions.ContainsKey(Condition.Unconscious) && !e.KeepsAsleep).ToList())
            {
                if (Check.Roll(unit.Perception, sleep.Dc).Degree < DegreeOfSuccess.Success)
                    continue;
                unit.RemoveEffect(sleep);
                Write($"{unit.Name} budzi się.");
            }
        }

        // Uproszczenie: na końcu tury darmowa próba opanowania mdłości, zamiast akcji Retch
        private void TryRecoverFromSickness(Combatant unit)
        {
            int sickened = unit.LingeringValue(Condition.Sickened);
            if (sickened <= 0)
                return;
            DegreeOfSuccess degree = Check.Roll(unit.SaveBonus(SaveType.Fortitude), 15 + unit.Level).Degree;
            if (degree >= DegreeOfSuccess.Success)
                unit.SetLingering(Condition.Sickened, sickened - (degree == DegreeOfSuccess.CriticalSuccess ? 2 : 1));
        }

        // ---------- strefy i aury ----------

        private readonly List<ActiveZone> _zones = new();
        public IReadOnlyList<ActiveZone> Zones => _zones;

        public bool IsDifficult(GridPos pos)
        {
            return Grid[pos] == TerrainType.Difficult || _zones.Any(z => z.Zone?.Difficult > 0 && z.Covers(pos));
        }

        // Efekty aur i stref nakładają się i znikają wraz z położeniem jednostek
        private void RefreshAreas()
        {
            RefreshFormations();
            foreach (ActiveZone zone in _zones.Where(z => z.FollowsChampion))
                zone.AuraFeet = ChampionAura(zone.Caster);
            foreach (Combatant unit in _order.ToList())
            {
                RemoveWhere(unit, e => e.FromArea && !_zones.Any(z => z.Name == e.Name && z.Caster == e.Source && z.Grants(this, unit)));
                if (unit.IsOut)
                    continue;
                foreach (ActiveZone zone in _zones.Where(z => z.Grants(this, unit) && !unit.Effects.Any(e => e.FromArea && e.Name == z.Name && e.Source == z.Caster)))
                {
                    ActiveEffect effect = zone.EffectFor();
                    if (!effect.IsEmpty)
                        unit.AddEffect(effect);
                    foreach (Condition lingering in zone.Lingering.Where(c => !unit.Has(c)))
                        unit.SetLingering(lingering, 1);
                }
            }
        }

        private void RemoveZone(ActiveZone zone)
        {
            _zones.Remove(zone);
            RefreshAreas();
        }

        // Wejście w strefę podczas ruchu
        // Zwraca true, gdy zagrożenie zatrzymało jednostkę
        private bool EnterZones(Combatant unit)
        {
            foreach (ActiveZone zone in _zones.Where(z => (z.Zone?.When == "enter" || z.Zone?.AlsoOnEnter > 0) && z.Contains(this, unit)).ToList())
                TriggerZone(zone, unit);
            return EnterHazards(unit);
        }

        private void TriggerZone(ActiveZone zone, Combatant unit)
        {
            // Jedna strefa działa na jednostkę najwyżej raz na turę
            if (unit.IsOut || !zone.Affects(unit) || !zone.TriggeredThisTurn.Add((unit, Round, _turnIndex)))
                return;
            string text = AffectWithZone(zone, unit);
            if (text != null)
                Write($"{zone.Name}: {text}.");
            ReportFallen();
        }
    }

    // Obszar zaklęcia, który zostaje na mapie albo idzie za rzucającym
    public class ActiveZone
    {
        public string Name { get; init; }
        public Combatant Caster { get; init; }
        public Spell Spell { get; init; }
        public SpellZone Zone { get; init; }
        public int Rank { get; init; }
        public int Dc { get; init; }
        public int Turns { get; set; }
        public HashSet<GridPos> Cells { get; init; } = new();
        // Aura liczy odległość od rzucającego zamiast stałych pól
        public int AuraFeet { get; set; }
        public bool FollowsChampion { get; init; } // zasięg taki, jak aura championa
        public Func<Combatant, bool> Filter { get; init; } = _ => true;
        public Func<ActiveEffect> EffectFor { get; init; }
        public List<Condition> Lingering { get; } = new();
        // Aury z rzutem obronnym działają tylko na tych, którym się nie udał
        public HashSet<Combatant> FailedSave { get; init; }
        public HashSet<(Combatant, int, int)> TriggeredThisTurn { get; } = new();

        public bool Affects(Combatant unit) => Filter(unit);

        public bool Covers(GridPos pos)
        {
            return AuraFeet > 0 ? BattleGrid.DistanceFeet(Caster, pos) <= AuraFeet : Cells.Contains(pos);
        }

        public bool Contains(Encounter encounter, Combatant unit)
        {
            return unit.Cells.Any(Covers) && (AuraFeet == 0 || !Caster.IsOut && (unit == Caster || encounter.Grid.HasLineOfSight(Caster, unit)));
        }

        public bool Grants(Encounter encounter, Combatant unit)
        {
            return EffectFor != null && !unit.IsOut && Filter(unit) && Contains(encounter, unit) && (FailedSave == null || FailedSave.Contains(unit));
        }
    }

    // Zaklęcie, które trzeba co turę podtrzymywać akcją
    public class SustainedSpell
    {
        public Combatant Caster { get; init; }
        public Spell Spell { get; init; }
        public int Rank { get; init; }
        public string Choice { get; init; }
        public int Turns { get; set; }
        public bool IsNew { get; set; } = true;
        public bool SustainedThisTurn { get; set; }
        public ActiveZone Zone { get; set; }
        public Combatant Summoned { get; set; }
        public List<Combatant> Targets { get; } = new();
    }
}
