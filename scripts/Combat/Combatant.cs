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
    public record StrikeOption(string Name, Equipment.Weapon Weapon, CarriedWeapon Carried, MonsterStrike Monster, string EnergyType = null, CarriedWeapon Wraps = null, bool FixedDice = false)
    {
        // Runy z broni, z owijek przy ataku bez broni albo premia z bomby
        public CarriedWeapon RuneSource => Carried ?? Wraps;

        // Typ obrażeń, którego broń nie zna, np. ogień żywiołaka
        public string DamageTypeOr(WeaponDamageType type) => EnergyType ?? type.ToString().ToLowerInvariant();
    }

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
                if (SwallowedBy != null && value != SwallowedBy.Position)
                    LeaveBelly();
                Moved?.Invoke(value);
                foreach (Combatant inside in Swallowed)
                    inside.Position = value;
            }
        }
        // Bok zajmowanego kwadratu w polach; Position to jego lewy górny róg. Mniejszy niż z rozmiaru, gdy stwór się przeciska.
        public int Width { get; set; } = 1;
        public IEnumerable<GridPos> Cells => BattleGrid.Square(Position, Width);
        public bool Covers(GridPos pos) => pos.X >= Position.X && pos.Y >= Position.Y && pos.X < Position.X + Width && pos.Y < Position.Y + Width;
        public bool Overlaps(GridPos position, int width) => BattleGrid.DistanceFeet(Position, Width, position, width) == 0;
        public bool IsIn(HashSet<GridPos> cells) => Cells.Any(cells.Contains);
        // Własne pole najbliższe podanemu, np. początek stożka
        public GridPos CellNearest(GridPos pos) => new(Math.Clamp(pos.X, Position.X, Position.X + Width - 1), Math.Clamp(pos.Y, Position.Y, Position.Y + Width - 1));

        // Player Core s. 421: Large 10 stóp, Huge 15, Gargantuan 20
        public static int SpaceOf(CreatureSize size) => size switch
        {
            CreatureSize.Large => 2,
            CreatureSize.Huge => 3,
            CreatureSize.Gargantuan => 4,
            _ => 1
        };

        public int Initiative { get; set; }
        public ActionTracker Actions { get; } = new();
        public CombatMemory Memory { get; } = new();

        // Przed kim ta jednostka jest ukryta. Wartość true: dzięki odwróceniu uwagi, więc do końca tury także bez osłony.
        public Dictionary<Combatant, bool> HiddenFrom { get; } = new();
        public bool IsHiddenFrom(Combatant observer) => HiddenFrom.ContainsKey(observer);

        // Cecha klasy, podklasa albo feat; potwory ich nie mają
        public virtual bool Knows(string option) => false;
        public Stance Stance => Effects.Select(e => e.Stance).FirstOrDefault(s => s != null);
        public bool IsRaging => Effects.Any(e => e.Name == RageName);
        public bool HasPanache => Effects.Any(e => e.Name == PanacheName);
        public const string RageName = "Rage";
        public const string PanacheName = "Panache";
        public bool ShieldRaised { get; set; }
        public bool HasActed { get; set; }
        // Istota przywołana przez zagrożenie liczy się w XP samego zagrożenia
        public bool GivesNoExperience { get; set; }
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
        public bool IsHeld => Holder != null;
        // Swallow Whole: połknięty dzieli pole z potworem i jest pochwycony, choć paszcza jest już wolna
        public Combatant SwallowedBy { get; private set; }
        public List<Combatant> Swallowed { get; } = new();
        public Combatant Holder => HeldBy ?? SwallowedBy;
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

        public void EnterBelly(Combatant eater)
        {
            Position = eater.Position;
            SwallowedBy = eater;
            eater.Swallowed.Add(this);
        }

        public void LeaveBelly()
        {
            SwallowedBy?.Swallowed.Remove(this);
            SwallowedBy = null;
            foreach (ActiveEffect inside in Effects.Where(e => e.Name == Encounter.SwallowName).ToList())
                RemoveEffect(inside);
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
        public abstract IReadOnlyList<StrikeOption> Strikes { get; }

        // Wartości z karty, bez efektów i stanów z walki
        public abstract int BaseSpeedFeet { get; }
        public abstract int BaseArmorClass { get; }
        public abstract int BasePerception { get; }
        public abstract int BaseAttackBonus(StrikeOption strike, bool thrown);
        public abstract int BaseDamageBonus(StrikeOption strike, bool thrown);
        public abstract int BaseSaveBonus(SaveType save);

        public int SpeedFeet => Math.Max(BaseSpeedFeet + Bonus("speed"), BattleGrid.FeetPerSquare);
        public int ArmorClass => BaseArmorClass + Bonus("ac");
        public int Perception => BasePerception + Bonus("perception");

        public int AttackBonus(StrikeOption strike, bool thrown)
        {
            return BaseAttackBonus(strike, thrown) + BonusWithItem(ItemAttackBonus(strike), AttackStats(strike, thrown));
        }

        private string[] AttackStats(StrikeOption strike, bool thrown)
        {
            List<string> stats = ["attack", IsRangedAttack(strike, thrown) ? "attack.ranged" : "attack.melee"];
            if (strike.Weapon.HasTrait<UnarmedTrait>())
                stats.Add("attack.unarmed");
            if (UsesDexterity(strike, thrown))
                stats.Add("attack.dexterity");
            return stats.ToArray();
        }

        protected virtual bool UsesDexterity(StrikeOption strike, bool thrown) => false;

        public int DamageBonus(StrikeOption strike, bool thrown)
        {
            return BaseDamageBonus(strike, thrown) + Bonus("damage", IsRangedAttack(strike, thrown) ? "damage.ranged" : "damage.melee");
        }

        // against: przed czym jest rzut, np. mental, poison, fear albo magic
        public int SaveBonus(SaveType save, params string[] against)
        {
            string name = save.ToString().ToLowerInvariant();
            // Reflexive Shield: podniesiona tarcza pomaga też w rzucie na Reflex
            int shielded = save == SaveType.Reflex && ShieldRaised && HasShield && Knows("Reflexive Shield")
                ? Math.Max(ShieldAcBonus - Math.Max(CircumstanceBonus("saves"), CircumstanceBonus("reflex")), 0) : 0;
            return shielded + BaseSaveBonus(save) + InnateSaveBonus(against) + Bonus(["saves", name, .. against.Select(a => "saves." + a)]);
        }

        private static bool IsRangedAttack(StrikeOption strike, bool thrown) => thrown || strike.Weapon.Kind == WeaponKind.Ranged;

        // Premia przedmiotu już wliczona w wartość bazową; większa z zaklęcia ją zastępuje, a nie dodaje się
        protected virtual int ItemAttackBonus(StrikeOption strike) => 0;
        protected virtual int ItemArmorBonus => 0;
        protected virtual int OwnItemBonus(string stat) => 0;

        // ---------- efekty i stany ----------

        public List<ActiveEffect> Effects { get; } = new();
        public Dictionary<string, PersistentDamage> Persistent { get; } = new();
        private readonly Dictionary<Condition, int> _lingering = new();
        public int TemporaryHp { get; private set; }
        private ActiveEffect _temporaryHpSource;

        // Przywołana istota znika razem z zaklęciem i nie liczy się do wyniku walki
        public Combatant SummonedBy { get; init; }

        public int ConditionValue(Condition condition)
        {
            int value = _lingering.GetValueOrDefault(condition);
            foreach (ActiveEffect effect in Effects)
                value = Math.Max(value, effect.Conditions.GetValueOrDefault(condition));
            return value;
        }

        public bool Has(Condition condition) => ConditionValue(condition) > 0;

        public int LingeringValue(Condition condition) => _lingering.GetValueOrDefault(condition);

        public void SetLingering(Condition condition, int value)
        {
            if (value > 0 && Shrugs(condition))
                return;
            if (value <= 0)
                _lingering.Remove(condition);
            else
                _lingering[condition] = value;
        }

        // Zdejmuje stan niezależnie od źródła; pozostałe skutki tego samego efektu zostają
        public bool ClearCondition(Condition condition)
        {
            bool had = Has(condition);
            _lingering.Remove(condition);
            foreach (ActiveEffect effect in Effects.ToList())
            {
                if (effect.Conditions.Remove(condition) && effect.IsEmpty)
                    RemoveEffect(effect);
            }
            return had;
        }

        public void AddEffect(ActiveEffect effect)
        {
            if (effect.Conditions.Keys.Where(Shrugs).ToList() is { Count: > 0 } shrugged)
            {
                foreach (Condition condition in shrugged)
                    effect.Conditions.Remove(condition);
                if (effect.IsEmpty)
                    return;
            }
            foreach (ActiveEffect same in Effects.Where(e => e.Name == effect.Name && e.End == effect.End && e.Source == effect.Source && e.FromArea == effect.FromArea).ToList())
                RemoveEffect(same);
            Effects.Add(effect);
            int temporary = effect.Modifiers.Where(m => m.Kind == "temp").Select(m => m.Value).DefaultIfEmpty(0).Max();
            GainTemporaryHp(temporary, effect);
        }

        public void RemoveEffect(ActiveEffect effect)
        {
            Effects.Remove(effect);
            if (_temporaryHpSource == effect)
            {
                TemporaryHp = 0;
                _temporaryHpSource = null;
            }
        }

        // Tymczasowe HP się nie sumują, zostaje większa pula
        public void GainTemporaryHp(int amount, ActiveEffect source = null)
        {
            if (amount <= TemporaryHp)
                return;
            TemporaryHp = amount;
            _temporaryHpSource = source;
        }

        public int AbsorbWithTemporaryHp(int amount)
        {
            int absorbed = Math.Min(amount, TemporaryHp);
            TemporaryHp -= absorbed;
            return absorbed;
        }

        public IEnumerable<EffectModifier> ModifiersOf(string kind) => Effects.SelectMany(e => e.Modifiers).Where(m => m.Kind == kind);
        public int ModifierValue(string kind) => ModifiersOf(kind).Select(m => m.Value).DefaultIfEmpty(0).Max();
        public bool HasModifier(string kind) => ModifiersOf(kind).Any();

        // Premie i kary jednego rodzaju się nie sumują: liczy się największa premia i największa kara każdego typu
        public int Bonus(params string[] stats) => BonusWithItem(stats.Contains("ac") ? ItemArmorBonus : stats.Select(OwnItemBonus).DefaultIfEmpty(0).Max(), stats);

        // Najwyższa premia sytuacyjna z efektów; zasłona i tarcza nie sumują się z nią
        public int CircumstanceBonus(string stat)
        {
            return ModifiersOf("mod").Where(m => m.BonusType == "circumstance" && m.Stats.Contains(stat)).Select(m => m.Value).DefaultIfEmpty(0).Max() is int best && best > 0 ? best : 0;
        }

        private int BonusWithItem(int ownItemBonus, params string[] stats)
        {
            List<EffectModifier> matching = ModifiersOf("mod").Where(m => m.Stats.Any(stats.Contains)).ToList();
            int total = 0;
            foreach (string type in new[] { "status", "circumstance", "item" })
            {
                List<int> values = matching.Where(m => m.BonusType == type).Select(m => m.Value).ToList();
                int best = Math.Max(values.DefaultIfEmpty(0).Max(), 0);
                int worst = Math.Min(values.DefaultIfEmpty(0).Min(), 0);
                if (type == "status")
                    worst = Math.Min(worst, -Conditions.WorstPenalty(this, stats));
                if (type == "item")
                    best = Math.Max(best - ownItemBonus, 0);
                if (type == "circumstance" && stats.Contains("speed") && HasModifier("free"))
                    worst = 0;
                total += best + worst;
            }
            return total + matching.Where(m => m.BonusType == "untyped").Sum(m => m.Value);
        }

        // Efekt na jeden rzut (Guidance, Weapon Surge) kończy się po teście, do którego się liczył
        public void SpendSingleUse(params string[] stats)
        {
            foreach (ActiveEffect effect in Effects.Where(e => e.SingleUse && e.Modifiers.Any(m => m.Stats.Any(stats.Contains))).ToList())
                RemoveEffect(effect);
        }

        protected virtual IReadOnlyDictionary<string, int> OwnResistances => null;

        public virtual int Resistance(string type)
        {
            int own = OwnResistances?.Where(r => DamageTypes.Covers(r.Key, type)).Select(r => r.Value).DefaultIfEmpty(0).Max() ?? 0;
            return Math.Max(own, ModifiersOf("res").Where(m => m.Stats.Any(s => DamageTypes.Covers(s, type))).Select(m => m.Value).DefaultIfEmpty(0).Max());
        }

        public virtual int Weakness(string type)
        {
            return ModifiersOf("weak").Where(m => m.Stats.Any(s => DamageTypes.Covers(s, type))).Select(m => m.Value).DefaultIfEmpty(0).Max();
        }

        // Energia życia nie rani żywych, a pustka, trucizna i krwawienie nie ranią nieumarłych
        public virtual bool IsImmune(string type)
        {
            if (IsUndead ? type is "void" or "poison" or "bleed" : type == "vitality")
                return true;
            return ModifiersOf("imm").Any(m => m.Stats.Any(s => DamageTypes.Covers(s, type)));
        }

        // Kontrolowany walczy po stronie tego, kto go kontroluje
        public Side EffectiveSide => Has(Condition.Controlled) ? (Side == Side.Party ? Side.Enemies : Side.Party) : Side;

        public bool IsHelpless => Has(Condition.Paralyzed) || Has(Condition.Petrified) || Has(Condition.Unconscious);
        public bool CannotMove => IsHeld || Has(Condition.Immobilized) || Has(Condition.Grabbed) || Has(Condition.Restrained);
        public bool IsOffGuard => IsProne || IsHeld || OffGuardUntilNextTurn || IsHelpless || Has(Condition.OffGuard) || Has(Condition.Blinded)
            || Has(Condition.Confused) || Has(Condition.Grabbed) || Has(Condition.Restrained);
        // Tych stanów nie kontroluje gracz: jednostkę prowadzi gra
        public bool ActsOnItsOwn => Has(Condition.Confused) || Has(Condition.Fleeing) || Has(Condition.Controlled);
        public bool IsPacified => Effects.Any(e => e.Pacified);
        public bool CannotReact => IsHelpless || Has(Condition.Stunned) || Effects.Any(e => e.NoReactions);

        public virtual CreatureSize Size => CreatureSize.Medium;
        public virtual bool Flies => false;
        // Odporność na stany i rodzaje efektów, np. fear-effects, precision, paralyzed
        public virtual bool HasImmunity(string name) => false;
        public virtual bool HasTrait(string trait) => false;

        // Słabość na materiał albo świętość ciosu, a nie na typ obrażeń
        public virtual int TagWeakness(IReadOnlyCollection<string> tags) => ModifiersOf("weak").Where(m => m.Stats.Any(tags.Contains)).Select(m => m.Value).DefaultIfEmpty(0).Max();
        // Odporność, którą niektóre materiały omijają
        public virtual int Resistance(string type, IReadOnlyCollection<string> tags) => Math.Max(Resistance(type), ModifiersOf("res").Where(m => m.Stats.Any(tags.Contains)).Select(m => m.Value).DefaultIfEmpty(0).Max());
        protected virtual bool Shrugs(Condition condition) => false;
        protected virtual int InnateSaveBonus(IReadOnlyCollection<string> against) => 0;

        public virtual string Token => "bandit";
        public virtual int InitiativeBonus => Perception;
        public virtual bool IsUndead => false;
        public virtual bool HasReactiveStrike => false;
        public virtual bool HasShieldBlock => false;
        public virtual bool HasShield => false;
        public virtual int ShieldAcBonus => ShopCatalog.ShieldAcBonus;
        public virtual int ShieldHardness => ShopCatalog.ShieldHardness;
        // Trucizny, które właśnie działają na jednostkę
        public List<Affliction> Afflictions { get; } = new();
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
        // Jeden heks na turę; kompozycje wzmocnione przez Lingering i Fortissimo Composition
        public bool UsedHex { get; set; }
        public int CompositionRounds { get; set; }
        public int CompositionBonus { get; set; }
        public ClassStats ClassStats => _classStats;
        public CharacterBuild Build => _core.Build(_classStats);
        public override bool Knows(string option) => Build.Has(option);
        public int ClassDc => _core.ComputeClassDc(_classStats);
        public AnimalCompanion Companion => AnimalCompanion.Of(_core, _classStats);
        public bool HasCompanion => Companion != null;

        public override HealthTracker Health => _core.Health;
        public override int Level => _core.Level;
        public FormStats Form => Effects.Select(e => e.Form).FirstOrDefault(f => f != null);
        public override int BaseSpeedFeet => Form?.SpeedFeet ?? _core.SpeedFeet;
        public override int BaseArmorClass => Form != null ? Form.ArmorClass + Level
            : _core.ComputeMaxAc(_classStats, ModifierValue("armor")) - (Stance?.Feat == "Mountain Stance" ? Math.Max(_core.AbilityModifier(AbilityScore.Dexterity) - (Knows("Mountain Stronghold") ? 1 : 0), 0) : 0);
        public override int BasePerception => _core.ComputePerception(_classStats);
        public override int InitiativeBonus => _core.ComputeInitiative(_classStats);
        protected override int ItemAttackBonus(StrikeOption strike) => strike.RuneSource?.EffectivePotency ?? 0;
        protected override bool UsesDexterity(StrikeOption strike, bool thrown) => strike.Monster == null && _core.AttackAbility(strike.Weapon, thrown) == AbilityScore.Dexterity;
        protected override int OwnItemBonus(string stat) => stat is "fortitude" or "reflex" or "will" ? _core.ItemBonus("saves") : _core.ItemBonus(stat);
        protected override int ItemArmorBonus => Form != null ? 0 : Math.Max(_core.ArmorItemBonus, ModifierValue("armor"));
        protected override IReadOnlyDictionary<string, int> OwnResistances
        {
            get
            {
                Dictionary<string, int> own = _core.Build(_classStats).Resistances;
                List<(string Type, int Value)> runes = _core.ArmorProperties.Where(r => r.Resistance != null).Select(r => r.Resistance.Value)
                    .Concat(_core.ActiveGear.SelectMany(g => g.Resistances).Select(r => (r.Key, r.Value))).ToList();
                if (runes.Count == 0)
                    return own;
                Dictionary<string, int> all = new(own);
                foreach ((string type, int value) in runes)
                    all[type] = Math.Max(all.GetValueOrDefault(type), value);
                return all;
            }
        }
        public int SpellAttack => _core.ComputeSpellAttack(_classStats) + Bonus("spell");
        public int SpellDc => _core.ComputeSpellDc(_classStats) + Bonus("spell");
        public int SkillBonus(SkillName skill, bool attackTrait = false) =>
            _core.ComputeSkillBonus(skill, _classStats, attackTrait) + Bonus("skill", "skill." + skill.ToString().ToLowerInvariant());
        public override CreatureSize Size => Build.Size;
        public override string Token => _classStats.Token;
        public override bool HasReactiveStrike => _core.Build(_classStats).Has("Reactive Strike");
        public override bool HasShieldBlock => _core.Build(_classStats).Has("Shield Block");
        public override bool HasShield => _core.ShieldUsable && _core.ShieldInHand;
        public override int ShieldAcBonus => (_core.Shield?.AcBonus ?? 0) + (HasBuckler && Knows("Elegant Buckler") ? 1 : 0);
        public bool HasBuckler => HasShield && _core.Shield?.Name.Contains("Buckler") == true;
        public override int ShieldHardness => _core.ShieldHardness;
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
                if (Form is FormStats form)
                {
                    return form.Strikes.Select(s => new StrikeOption(s.Name, s.Weapon, null, new MonsterStrike(s.Name, s.Attack, s.Weapon, s.Flat),
                        Enum.TryParse(s.Type, true, out WeaponDamageType _) ? null : s.Type)).ToList();
                }
                return UnarmedAttacks.StrikesFor(this);
            }
        }

        public override int BaseAttackBonus(StrikeOption strike, bool thrown)
        {
            if (strike.Monster != null)
                return strike.Monster.AttackBonus > 0 ? strike.Monster.AttackBonus : OwnAttackBonus();
            if (strike.Carried == null)
                return _core.ComputeAttackBonus(strike.Weapon, _classStats, thrown) + (strike.Wraps?.EffectivePotency ?? 0);
            return _core.ComputeAttackBonus(strike.Carried, _classStats, thrown) + DisarmPenalty(strike.Weapon);
        }

        public override int BaseDamageBonus(StrikeOption strike, bool thrown)
        {
            return strike.Monster?.DamageBonus ?? _core.ComputeDamageBonus(strike.Weapon, thrown);
        }

        private int OwnAttackBonus()
        {
            return _core.EquippedWeapon != null ? _core.ComputeAttackBonus(_core.EquippedWeapon, _classStats)
                : _core.ComputeAttackBonus(BattleFormList.All[0].Ranks.Values.First().Strikes[0].Weapon, _classStats);
        }

        public override int BaseSaveBonus(SaveType save)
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

        public MonsterCombatant(Statblock statblock, GridPos position, string name = null, Side side = Side.Enemies)
        {
            _statblock = statblock;
            Name = name ?? statblock.Name;
            Side = side;
            Width = SpaceOf(statblock.Size);
            Position = position;
            _health.SetMaxHp(statblock.MaxHp);
            _health.SetToMaxHp();
            ThrownAmmoLeft = statblock.ThrownAmmo;
            foreach (MonsterStrike strike in statblock.Strikes)
                _strikes.Add(new StrikeOption(strike.Name, strike.Weapon, null, strike, strike.DamageType));
            if (statblock.AlwaysSlowed)
            {
                ActiveEffect slow = new() { Name = "Slow", Source = this, NoReactions = true };
                slow.Conditions[Condition.Slowed] = 1;
                AddEffect(slow);
            }
        }

        public Statblock Statblock => _statblock;

        // ---------- pamięć zdolności z Monster Core ----------

        private readonly Dictionary<MonsterBurst, int> _cooldowns = new();
        private readonly Dictionary<MonsterSpell, int> _spent = new();
        private readonly HashSet<(MonsterAura, Combatant)> _withstood = new();

        public (Combatant Target, string Effect) FollowUp { get; set; }
        public (Combatant Target, int Hits, StrikeOption Strike) RendTarget { get; set; }
        public bool HasConstricted { get; set; }
        public bool HasCast { get; private set; }
        public bool RegenerationStopped { get; set; }
        public int FerocityUses { get; set; }

        public void StartTurn()
        {
            foreach (MonsterBurst burst in _cooldowns.Keys.ToList())
                _cooldowns[burst] = Math.Max(_cooldowns[burst] - 1, 0);
            FollowUp = default;
            RendTarget = default;
            HasConstricted = false;
            HasCast = false;
        }

        public int CooldownOf(MonsterBurst burst) => _cooldowns.GetValueOrDefault(burst);
        public void StartCooldown(MonsterBurst burst, int rounds) => _cooldowns[burst] = rounds;

        // Zwraca false, gdy nic się nie ładowało
        public bool RechargeAll()
        {
            List<MonsterBurst> waiting = _cooldowns.Where(c => c.Value > 0 && c.Key.Recharge.Contains('d')).Select(c => c.Key).ToList();
            waiting.ForEach(b => _cooldowns[b] = 0);
            return waiting.Count > 0;
        }

        public bool CanCast(MonsterSpell spell) => spell.Uses == 0 || _spent.GetValueOrDefault(spell) < spell.Uses;

        public void SpendSpell(MonsterSpell spell)
        {
            _spent[spell] = _spent.GetValueOrDefault(spell) + 1;
            HasCast = true;
        }

        public bool Withstood(MonsterAura aura, Combatant unit) => _withstood.Contains((aura, unit));
        public void Withstand(MonsterAura aura, Combatant unit) => _withstood.Add((aura, unit));

        public int AthleticsBonus => (_statblock.Athletics ?? _statblock.Level + 5) + Bonus("skill", "skill.athletics");
        public override CreatureSize Size => _statblock.Size;
        public override bool Flies => _statblock.Flies;

        // ---------- odporności ----------

        public override bool HasImmunity(string name) => _statblock.Immunities.Contains(name);
        public override bool HasTrait(string trait) => _statblock.Traits.Contains(trait);
        public override int TagWeakness(IReadOnlyCollection<string> tags) => Math.Max(base.TagWeakness(tags), _statblock.Weaknesses?.Where(w => tags.Contains(w.Key)).Select(w => w.Value).DefaultIfEmpty(0).Max() ?? 0);
        public override int Resistance(string type, IReadOnlyCollection<string> tags)
        {
            int own = _statblock.Resistances.Where(r => DamageTypes.Covers(r.Type, type) && !r.Except.Contains(type) && !r.Except.Any(tags.Contains)).Select(r => r.Value).DefaultIfEmpty(0).Max();
            return Math.Max(own, ModifiersOf("res").Where(m => m.Stats.Any(s => DamageTypes.Covers(s, type) || tags.Contains(s))).Select(m => m.Value).DefaultIfEmpty(0).Max());
        }

        public override bool IsImmune(string type) => base.IsImmune(type) || _statblock.Immunities.Contains(type);

        public override int Resistance(string type)
        {
            int own = _statblock.Resistances.Where(r => DamageTypes.Covers(r.Type, type) && !r.Except.Contains(type)).Select(r => r.Value).DefaultIfEmpty(0).Max();
            return Math.Max(own, base.Resistance(type));
        }

        public override int Weakness(string type)
        {
            int own = _statblock.Weaknesses?.Where(w => DamageTypes.Covers(w.Key, type)).Select(w => w.Value).DefaultIfEmpty(0).Max() ?? 0;
            return Math.Max(own, base.Weakness(type));
        }

        protected override int InnateSaveBonus(IReadOnlyCollection<string> against) => against.Contains("magic") ? _statblock.MagicSaveBonus : 0;

        protected override bool Shrugs(Condition condition)
        {
            IReadOnlyList<string> immunities = _statblock?.Immunities;
            if (immunities == null || immunities.Count == 0)
                return false;
            return condition switch
            {
                Condition.Unconscious => immunities.Contains("sleep") || immunities.Contains("unconscious"),
                Condition.Frightened or Condition.Fleeing => immunities.Contains("fear-effects") || immunities.Contains("emotion") || immunities.Contains("mental"),
                Condition.Confused or Condition.Controlled or Condition.Fascinated or Condition.Stupefied when immunities.Contains("mental") => true,
                Condition.Blinded or Condition.Dazzled when immunities.Contains("visual") => true,
                _ => immunities.Contains(condition.ToString().ToLowerInvariant())
            };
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
        public override int BaseSpeedFeet => _statblock.SpeedFeet;
        public override int BaseArmorClass => ArmorBroken ? _statblock.ConstructArmor.BrokenArmorClass : _statblock.ArmorClass;
        public bool ArmorBroken { get; private set; }
        public int Hardness => ArmorBroken ? 0 : _statblock.ConstructArmor.Hardness;

        // Pancerz konstruktu pęka od krytyka i poniżej połowy HP
        public void StrainArmor(bool critical)
        {
            if (Hardness > 0 && (critical && !HasImmunity("critical-hits") || Health.CurrentHp * 2 < Health.MaxHp))
                ArmorBroken = true;
        }

        private readonly Dictionary<string, int> _knacksUsed = new();
        public int? Knack(string name) => _statblock.Knacks.TryGetValue(name, out int value) ? value : null;
        public int Uses(string name) => _knacksUsed.GetValueOrDefault(name);
        public void Use(string name) => _knacksUsed[name] = Uses(name) + 1;
        public override int BasePerception => _statblock.Perception;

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

        public override int BaseAttackBonus(StrikeOption strike, bool thrown)
        {
            int bonus = strike.Monster.AttackBonus + DisarmPenalty(strike.Weapon);
            return bonus + (IsEnraged ? EnragedAttackBonus : 0);
        }

        public override int BaseDamageBonus(StrikeOption strike, bool thrown)
        {
            return strike.Monster.DamageBonus;
        }

        public override int BaseSaveBonus(SaveType save)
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
