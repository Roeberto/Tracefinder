using System;
using System.Collections.Generic;
using System.Linq;
using Tracefinder.Character;
using Tracefinder.Gameplay;
using Tracefinder.Items;

namespace Tracefinder.Combat
{
    public enum Side
    {
        Party,
        Enemies
    }

    // Monster jest ustawiony tylko dla potworów, Carried tylko dla postaci gracza
    public record StrikeOption(string Name, Equipment.Weapon Weapon, CarriedWeapon Carried, MonsterStrike Monster);

    // Wspólny widok jednostki w walce, dzięki czemu Encounter nie rozróżnia postaci gracza i potwora
    public abstract class Combatant
    {
        public string Name { get; protected init; } = "";
        public Side Side { get; protected init; }
        // Kolejne pola ruchu, żeby interfejs mógł pokazać drogę, a nie tylko jej koniec
        public event Action<GridPos> Moved;
        private GridPos _position;
        public GridPos Position
        {
            get => _position;
            set
            {
                if (_position == value)
                    return;
                _position = value;
                // Ruch kończy Take Cover, zrywa własny chwyt i uwalnia z cudzego (uproszczenie: także ruch wymuszony)
                TakingCover = false;
                Held?.BreakHold();
                BreakHold();
                Moved?.Invoke(value);
            }
        }
        public int Initiative { get; set; }
        public ActionTracker Actions { get; } = new();
        public bool ShieldRaised { get; set; }
        public bool HasActed { get; set; }
        public bool UsedBattleMedicine { get; set; }

        // Stany walki trwają tylko w obrębie Encounter; Combatant powstaje na nowo w każdej walce.
        public bool IsProne { get; set; }
        // Krytyczna porażka Disarm: off-guard przeciw wszystkiemu do początku własnej następnej tury.
        public bool OffGuardUntilNextTurn { get; set; }
        // Broń objęta Disarm: przy sukcesie dostaje -2 do ataków, przy krytycznym sukcesie wypada.
        public Equipment.Weapon DisarmedWeapon { get; set; }
        public bool DisarmedWeaponDropped { get; set; }
        // Egzemplarz gracza potrzebny, żeby EquipWeapon/RecoverWeapon mogły go dobyć ponownie.
        public CarriedWeapon DisarmedCarriedWeapon { get; set; }

        // Grapple: kto trzyma tę jednostkę i kogo ona trzyma. Uproszczenie: jedna jednostka trzyma najwyżej jedną.
        public Combatant HeldBy { get; private set; }
        public Combatant Held { get; private set; }
        public bool IsRestrained { get; private set; }
        public bool IsHeld => HeldBy != null;
        // Ile końców tury trzymającego chwyt jeszcze przetrwa
        public int HoldTurnsLeft { get; set; }
        // Krytyczna porażka Escape blokuje kolejne próby do następnej tury
        public bool EscapeBlocked { get; set; }

        // Take Cover trwa do ruchu, ataku albo utraty przytomności. CoverFeature: osłania ściana, filar albo zwykła zasłona, a nie samo leżenie.
        public bool TakingCover { get; set; }
        public bool CoverFeature { get; set; }

        public void Hold(Combatant target, bool restrained)
        {
            if (Held != target)
                Held?.BreakHold();
            if (target.HeldBy != this)
                target.BreakHold();
            Held = target;
            target.HeldBy = this;
            target.IsRestrained = restrained;
            // Koniec obecnej tury i koniec następnej
            target.HoldTurnsLeft = 2;
        }

        // Uwalnia tę jednostkę z chwytu
        public void BreakHold()
        {
            if (HeldBy != null)
                HeldBy.Held = null;
            HeldBy = null;
            IsRestrained = false;
            HoldTurnsLeft = 0;
        }

        // Kara -2 do ataków wytrąconą bronią. Uproszczenie: porównujemy wzorzec broni.
        protected int DisarmPenalty(Equipment.Weapon weapon)
        {
            return DisarmedWeapon != null && weapon == DisarmedWeapon ? -2 : 0;
        }

        public abstract HealthTracker Health { get; }
        public abstract int Level { get; }
        public abstract int SpeedFeet { get; }
        public abstract int ArmorClass { get; }
        public abstract int Perception { get; }
        public abstract IReadOnlyList<StrikeOption> Strikes { get; }
        public abstract int AttackBonus(StrikeOption strike, bool thrown);
        public abstract int DamageBonus(StrikeOption strike, bool thrown);
        public abstract int SaveBonus(SaveType save);

        public virtual string Token => "bandit";
        public virtual int InitiativeBonus => Perception;
        public virtual bool IsUndead => false;
        public virtual bool HasReactiveStrike => false;
        public virtual bool HasShieldBlock => false;
        public virtual bool HasShield => false;
        public virtual bool HasViciousSwing => false;
        public virtual bool HasNimbleDodge => false;
        public virtual bool HasReactiveShield => false;
        public virtual bool HasLunge => false;
        public virtual bool HasQuickShieldBlock => false;
        public virtual bool HasMobility => false;
        public virtual bool HasGangUp => false;
        public virtual bool HasOpportuneBackstab => false;
        // Dodatkowa reakcja z Quick Shield Block, odnawiana na początku tury
        public bool ExtraBlockReady { get; set; }
        public virtual int SneakAttackDice => 0;
        // Elita potrafi używać manewrów w AI; zwykłe jednostki nie.
        public virtual bool UsesManeuvers => false;
        // Zdolności Władcy Popiołów; własny balans kampanii, nie dane PF2e.
        public virtual Statblock.AreaAbility AreaAbility => null;
        public virtual bool HasAshWard => false;
        public virtual int EnragedAttackBonus => 0;

        public bool IsOut => Health.IsUnconscious;
    }

    public class PlayerCombatant : Combatant
    {
        private readonly CharacterCore _core;
        private readonly ClassStats _classStats;

        public PlayerCombatant(CharacterCore core, ClassStats classStats, GridPos position)
        {
            _core = core;
            _classStats = classStats;
            Name = core.Name;
            Side = Side.Party;
            Position = position;
            if (core.Health.MaxHp == 0)
                core.InitializeHealth(classStats);
        }

        public CharacterCore Core => _core;
        public ClassStats ClassStats => _classStats;

        public override HealthTracker Health => _core.Health;
        public override int Level => _core.Level;
        public override int SpeedFeet => _core.SpeedFeet;
        public override int ArmorClass => _core.ComputeMaxAc(_classStats);
        public override int Perception => _core.ComputePerception(_classStats);
        public override int InitiativeBonus => _core.ComputeInitiative(_classStats);
        public override string Token => _classStats.Name.ToLowerInvariant();
        public override bool HasReactiveStrike => _classStats.Name == ClassList.Fighter.Name;
        public override bool HasShieldBlock => _classStats.Name == ClassList.Fighter.Name;
        public override bool HasShield => _core.ShieldUsable;
        public override bool HasViciousSwing => _core.HasFeat(FeatList.ViciousSwing);
        public override bool HasNimbleDodge => _core.HasFeat(FeatList.NimbleDodge);
        public override bool HasReactiveShield => _core.HasFeat(FeatList.ReactiveShield);
        public override bool HasLunge => _core.HasFeat(FeatList.Lunge);
        public override bool HasQuickShieldBlock => _core.HasFeat(FeatList.QuickShieldBlock);
        public override bool HasMobility => _core.HasFeat(FeatList.Mobility);
        public override bool HasGangUp => _core.HasFeat(FeatList.GangUp);
        public override bool HasOpportuneBackstab => _core.HasFeat(FeatList.OpportuneBackstab);
        public override int SneakAttackDice => _core.SneakAttackDice(_classStats);

        public void DamageShield(int amount)
        {
            _core.ShieldHp = Math.Max(_core.ShieldHp - amount, 0);
        }

        // Zwraca liczbę zdobytych poziomów
        public int AwardExperience(int amount)
        {
            return _core.AddExperience(amount, _classStats);
        }

        public override IReadOnlyList<StrikeOption> Strikes
        {
            get
            {
                List<StrikeOption> strikes = new();
                if (_core.EquippedWeapon != null)
                    strikes.Add(new StrikeOption(_core.EquippedWeapon.Name, _core.EquippedWeapon.Template, _core.EquippedWeapon, null));
                return strikes;
            }
        }

        public override int AttackBonus(StrikeOption strike, bool thrown)
        {
            return _core.ComputeAttackBonus(strike.Carried, _classStats, thrown) + DisarmPenalty(strike.Weapon);
        }

        public override int DamageBonus(StrikeOption strike, bool thrown)
        {
            return _core.ComputeDamageBonus(strike.Weapon, thrown);
        }

        public override int SaveBonus(SaveType save)
        {
            switch (save)
            {
                case SaveType.Fortitude:
                    return _core.ComputeFortitude(_classStats);
                case SaveType.Reflex:
                    return _core.ComputeReflex(_classStats);
                default:
                    return _core.ComputeWill(_classStats);
            }
        }
    }

    public class MonsterCombatant : Combatant
    {
        private readonly Statblock _statblock;
        private readonly HealthTracker _health = new() { DiesAtZeroHp = true };
        private readonly List<StrikeOption> _strikes = new();

        public MonsterCombatant(Statblock statblock, GridPos position, string name = null)
        {
            _statblock = statblock;
            Name = name ?? statblock.Name;
            Side = Side.Enemies;
            Position = position;
            _health.SetMaxHp(statblock.MaxHp);
            _health.SetToMaxHp();
            ThrownAmmoLeft = statblock.ThrownAmmo;
            foreach (MonsterStrike strike in statblock.Strikes)
                _strikes.Add(new StrikeOption(strike.Name, strike.Weapon, null, strike));
        }

        // Pozostała amunicja do rzutu bronią z cechą Thrown; tylko do odczytu poza walką.
        public int ThrownAmmoLeft { get; private set; }

        public void SpendThrownAmmo()
        {
            if (ThrownAmmoLeft > 0)
                ThrownAmmoLeft--;
        }

        public override HealthTracker Health => _health;
        public override int Level => _statblock.Level;
        public override int SpeedFeet => _statblock.SpeedFeet;
        public override int ArmorClass => _statblock.ArmorClass;
        public override int Perception => _statblock.Perception;

        // Wytrącona broń znika z opcji ataku do czasu RecoverWeapon.
        public override IReadOnlyList<StrikeOption> Strikes =>
            DisarmedWeaponDropped && DisarmedWeapon != null
                ? _strikes.Where(s => s.Weapon != DisarmedWeapon).ToList()
                : _strikes;
        public override string Token => _statblock.Token;
        public override bool IsUndead => _statblock.IsUndead;
        public override bool HasReactiveStrike => _statblock.HasReactiveStrike;
        public override bool UsesManeuvers => _statblock.UsesManeuvers;
        public override Statblock.AreaAbility AreaAbility => _statblock.Area;
        public override bool HasAshWard => _statblock.AshWard;
        public override int EnragedAttackBonus => _statblock.EnragedAttackBonus;

        // 0 oznacza, że zdolność obszarowa jest gotowa. Po użyciu licznik spada na starcie tury potwora.
        public int RoundsUntilRecharge { get; set; }

        public bool IsEnraged =>
            EnragedAttackBonus > 0 && _health.CurrentHp > 0 && _health.CurrentHp * 2 <= _health.MaxHp;

        public override int AttackBonus(StrikeOption strike, bool thrown)
        {
            int bonus = strike.Monster.AttackBonus + DisarmPenalty(strike.Weapon);
            return bonus + (IsEnraged ? EnragedAttackBonus : 0);
        }

        public override int DamageBonus(StrikeOption strike, bool thrown)
        {
            return strike.Monster.DamageBonus;
        }

        public override int SaveBonus(SaveType save)
        {
            switch (save)
            {
                case SaveType.Fortitude:
                    return _statblock.Fortitude;
                case SaveType.Reflex:
                    return _statblock.Reflex;
                default:
                    return _statblock.Will;
            }
        }
    }
}
