using System.Collections.Generic;
using Tracefinder.Character;
using Tracefinder.Gameplay;
using Tracefinder.Items;

namespace Tracefinder.Combat
{
    // Wynik jednego Strike, z którego korzystają akcje i reakcje klasowe
    public sealed class StrikeResult
    {
        public Combatant Target { get; init; }
        public StrikeOption Strike { get; init; }
        public bool Thrown { get; init; }
        public Check.Result Roll { get; set; }
        public int Dealt { get; set; }
        public Consumable Ammo { get; set; } // magiczna amunicja zużyta tym strzałem
        public SpellItem AmmoSpell { get; set; }
        public bool OffGuard { get; set; }
        public bool SneakAttack { get; set; }
        public bool Stratagem { get; set; } // rzut z Devise a Stratagem
        public string Summary { get; set; } = "";

        // Bez rzutu nie ma trafienia: cel był niewidoczny albo atakujący padł
        public DegreeOfSuccess Degree => Roll?.Degree ?? DegreeOfSuccess.CriticalFailure;
        public bool Hit => Degree >= DegreeOfSuccess.Success;
        public bool Critical => Degree == DegreeOfSuccess.CriticalSuccess;
        public bool HitForDamage => Hit && Dealt > 0;
    }

    // Czym ten Strike różni się od zwykłego
    public sealed record StrikeSpec
    {
        public static readonly StrikeSpec Plain = new();

        public int ExtraDice { get; init; }
        public int AttackModifier { get; init; }
        public int DamageModifier { get; init; }
        public bool OffGuard { get; init; }
        public bool SeesConcealed { get; init; }
        public bool IgnoresLesserCover { get; init; }
        public bool IgnoresCover { get; init; }
        public bool IgnoresRange { get; init; } // drugi i trzeci przedział zasięgu bez kary
        public bool IsFinisher { get; init; }
        public bool IsReaction { get; init; }
        // Drugi cios z pary: odporność i słabość liczą się raz dla sumy obrażeń
        public bool SkipsResistance { get; init; }
        // Obrażenia przy zwykłej porażce
        public int GlancingDamage { get; init; }
        // Rozbryzg bomby: dochodzi do trafienia raz, bez podwajania
        public DamagePart Splash { get; init; }
        public bool NoDamage { get; init; }
        public Dice.DiceSize? FatalDie { get; init; }
        // Ten sam rzut k20 porównany z drugim celem (Swipe, Impaling Finisher)
        public int? Natural { get; init; }
        public bool UseHeroPoint { get; init; }
        // Atak liczony z podaną karą zamiast obecnej, gdy kara ma nie rosnąć między ciosami
        public int? AttacksBefore { get; init; }
        public bool CountsForPenalty { get; init; } = true;
        public bool HitsCritically { get; init; } // każde trafienie jest krytyczne
        public Dice.DiceSize? DeadlyDie { get; init; } // zastępuje deadly broni, gdy krytyk wypadł na kości
        public bool RollTwice { get; init; }
        public bool PiercesResistance { get; init; }
        public bool HalvesHardness { get; init; }
        public bool MaxDamage { get; init; }
        public bool Zealous { get; init; } // cios, który wzmacnia Instrument of Zeal
        public bool DoublesGrudge { get; init; } // Gruesome Strike
        public int BypassResistance { get; init; }
        public bool NoPrecise { get; init; } // finiszer bez Precise Strike
    }

    // Postawa: własny atak bez broni i premie na czas jej trwania
    public sealed record Stance(string Feat, Equipment.Weapon Weapon = null, bool Exclusive = false, bool NeedsNoArmor = true);

    // Co jednostka zrobiła w tej turze i co o niej pamięta walka
    public sealed class CombatMemory
    {
        // ---------- czyszczone na początku tury ----------
        public HashSet<Combatant> AttackedThisTurn { get; } = new();
        public Equipment.Weapon MissedWith { get; set; }
        public HashSet<CarriedWeapon> StruckWith { get; } = new();
        public bool UsedFlourish { get; set; }
        public bool UsedFinisher { get; set; }
        public bool Sought { get; set; }
        public bool UsedMaster { get; set; }
        public string LastAction { get; set; }
        public SpellTrace LastSpell { get; set; }
        public bool GainedPanache { get; set; }
        public bool PrayedFocus { get; set; }
        public bool FreeSong { get; set; } // Eternal Composition: darmowa kompozycja w tej turze
        public bool BloodSovereign { get; set; } // Blood Sovereignty: następna magia krwi da dwa skutki
        public Combatant Analyzed { get; set; }
        public Combatant Ordered { get; set; } // cel wskazany zwierzęciu w rozkazie
        public int MovedFeet { get; set; } // droga ostatniego Stride
        public Combatant Shoved { get; set; }
        public Combatant ReadFoe { get; set; }
        public int ReadBonus { get; set; }
        public HashSet<(Combatant, int, int)> Entangled { get; } = new();
        public StrikeResult LastStrike { get; set; }
        public int PreyHits { get; set; }
        public HashSet<string> UsedThisTurn { get; } = new();
        public HashSet<Combatant> Evaded { get; } = new(); // wrogowie, których reakcji ten ruch nie wyzwala
        public bool SpareReactive { get; set; } // Tactical Reflexes: druga reakcja, tylko na Reactive Strike
        public bool SpareRiposte { get; set; } // Reflexive Riposte
        public HashSet<string> SpareReactions { get; } = new(); // nazwy ripost, na które czeka osobna reakcja
        public HashSet<Combatant> Missed { get; } = new(); // kogo ta jednostka chybiła od początku swojej tury
        public HashSet<Combatant> ShotPrey { get; } = new();
        public HashSet<Combatant> FinishedFoes { get; } = new(); // zranieni finiszerem

        // ---------- do następnej własnej tury ----------
        public Combatant AidTarget { get; set; }
        public StrikeOption ReadiedStrike { get; set; }
        public int ReadiedPenaltyAttacks { get; set; }
        public Combatant StratagemTarget { get; set; }
        public int StratagemRoll { get; set; }
        public Combatant GuardedFrom { get; set; } // Defensive Stratagem
        public string Additive { get; set; } // dodatek do następnej bomby
        public (string Action, Combatant Target) FailedTalk { get; set; } // nieudany Feint albo Demoralize
        public bool SangThisTurn { get; set; } // zwykła kompozycja w tej turze
        public int FatedSteps { get; set; } // Meddling Futures: ile akcji jeszcze obejmuje
        public Combatant Provoker { get; set; } // kto ostatnio wywołał reakcję championa
        public bool Retaliates { get; set; } // Swift Retribution: przyspieszenie w następnej turze
        public bool PlansTwice { get; set; } // Just as Planned
        public bool ChannelsBlock { get; set; } // Channeling Block
        public bool Reckoning { get; set; } // Shield of Reckoning: reakcja championa po bloku za darmo

        // ---------- przez całą walkę ----------
        public Combatant Prey { get; set; }
        public List<Combatant> MorePrey { get; } = new(); // Double Prey i Triple Threat
        public bool Hunts(Combatant target) => target != null && (Prey == target || MorePrey.Contains(target));
        public bool HasLivingPrey => Prey is { IsOut: false } || MorePrey.Exists(p => !p.IsOut);
        public Dictionary<string, int> Cooldowns { get; } = new(); // ile własnych tur do ponownego użycia
        public HashSet<Combatant> Demoralized { get; } = new();
        public HashSet<Combatant> Recalled { get; } = new();
        public HashSet<Combatant> Identified { get; } = new();
        public HashSet<Combatant> SeenThroughDiversion { get; } = new();
        public HashSet<Combatant> MasterStruck { get; } = new();
        public HashSet<string> UsedThisFight { get; } = new();
        public SpellEcho Echo { get; set; } // zaklęcie do powtórzenia bez slotu
        public List<RunicArray> Arrays { get; } = new(); // kręgi czekające na wybuch
        public int BlazeTurns { get; set; } // ile tur potrwa jeszcze Blaze of Revelation
        public string BloodChoice { get; set; } // wybrany skutek magii krwi
        public Combatant Anointed { get; set; } // sojusznik z runą krwi
        public Spell Harmonized { get; set; } // kompozycja, której nie kończy następna
        public Spell Call { get; set; } // kompozycja czekająca na odpowiedź sojusznika
        public int RageCooldown { get; set; }
        public int DragonRoarCooldown { get; set; }
        public int BreathCooldown { get; set; }
        public bool Delayed { get; set; }
        public bool HasCastSpells { get; set; }
        public bool HarmedFoe { get; set; } // zranił już kogoś z przeciwnej strony (Balisse Feather)
        public int DiedRound { get; set; } // zero, gdy jednostka żyje
        public int MartyrRound { get; set; } // runda ostatniego bloku Martyr's Shield
        public CarriedWeapon Animated { get; set; } // broń z runą Animated, która walczy sama

        public void StartTurn()
        {
            AttackedThisTurn.Clear();
            StruckWith.Clear();
            SpareReactions.Clear();
            Missed.Clear();
            ShotPrey.Clear();
            FinishedFoes.Clear();
            UsedThisTurn.Clear();
            MissedWith = null;
            UsedFlourish = UsedFinisher = Sought = UsedMaster = false;
            LastAction = null;
            LastSpell = null;
            GainedPanache = FreeSong = BloodSovereign = false;
            Analyzed = Shoved = ReadFoe = null;
            Entangled.Clear();
            LastStrike = null;
            PreyHits = 0;
            AidTarget = null;
            ReadiedStrike = null;
            StratagemTarget = GuardedFrom = null;
            Additive = null;
            Reckoning = SangThisTurn = PlansTwice = ChannelsBlock = false;
            FatedSteps = 0;
            FailedTalk = default;
        }
    }
}
