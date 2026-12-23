using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;

using Tracefinder.Items;

namespace Tracefinder.Character
{
    public partial class CharacterCore
    {
        public const int DefaultSpeedFeet = 25;

        public int Level { get; set; } = 1; // poziom postaci
        public string Name { get; set; } = ""; // nazwa postaci
        public int Strength { get; set; } = 10;
        public int Dexterity { get; set; } = 10;
        public int Constitution { get; set; } = 10;
        public int Intelligence { get; set; } = 10;
        public int Wisdom { get; set; } = 10;
        public int Charisma { get; set; } = 10;
        public HealthTracker Health { get; set; } = new();
        public string ClassID { get; set; } = ""; // nazwa klasy postaci z ClassList
        public AbilityScore SelectedKeyAbility { get; set; }
        public List<SkillName> ExtraTrainedSkills = new(); //czy postać ma jeszcze jakieś dodatkowe wytrenowane skille
        public Dictionary<SkillName, ProficiencyRank> SkillIncreases = new(); // rangi podniesione przy awansach, ponad Trained
        public int SkillIncreasesUsed { get; set; } = 0;
        public List<AbilityScore> AttributeBoosts = new(); // wydane przyrosty cech, w kolejności wyboru
        public int Experience { get; set; } = 0;
        public Ancestry Ancestry { get; set; }
        public List<Feat> Feats = new();
        public List<CarriedWeapon> Inventory = new();
        public Armor EquippedArmor { get; set; }
        public Appearance CustomLook { get; set; } // null: wygląd wynika z imienia
        public Appearance Look => CustomLook ?? Appearance.Default(Name, Ancestry?.Name);
        public List<Armor> OwnedArmors = new();
        // Drużyna ma wspólną sakiewkę: towarzysze wskazują na ten sam obiekt co bohater
        public Purse Purse { get; set; } = new();
        public int Silver
        {
            get => Purse.Silver;
            set => Purse.Silver = value;
        }
        public Background Background { get; set; }
        public Heritage Heritage { get; set; }
        // Wybory wewnątrz opcji (podklasa, bóstwo, umiejętność z feata); klucz to BuildChoice.Key
        public Dictionary<string, string> Choices = new();
        public Dictionary<string, int> SkillFeatsInGeneralSlots = new(); // featy umiejętności wzięte na miejsca ogólne
        public AttributePlan AttributePlan { get; set; } // null dla postaci sprzed przyrostów
        public List<string> ExtraLanguages = new();
        public Dictionary<int, int> SpellSlotsUsed = new(); // ranga i ile slotów zużyto
        public int FontSlotsUsed { get; set; }
        public bool CompanionDown { get; set; } // zwierzę padło w walce i wróci po odpoczynku
        public bool BondedItemDrained { get; set; } // Drain Bonded Item działa raz na dzień
        public Dictionary<int, int> CurriculumSlotsUsed = new(); // dodatkowe sloty maga na zaklęcia z programu szkoły
        public Dictionary<int, List<string>> KnownSpells = new(); // wybrane zaklęcia według rangi miejsca, 0 to sztuczki
        public int FocusSpent { get; set; }
        public int Cursebound { get; set; } // klątwa wyroczni, zmniejsza ją tylko ponowne skupienie

        public int SpeedFeet
        {
            get
            {
                int speed = (Ancestry?.SpeedFeet ?? DefaultSpeedFeet) + Build(OwnClass).Flat("speed") + ItemBonus("speed") + (ShieldInHand ? Shield.SpeedPenalty : 0);
                if (EquippedArmor != null)
                {
                    int penalty = EquippedArmor.SpeedPenalty;
                    // Spełniony wymóg Siły zmniejsza karę o 5 stóp, ale nie zamienia jej w premię.
                    if (AbilityModifier(AbilityScore.Strength) >= EquippedArmor.StrengthRequired)
                        penalty = Math.Min(0, penalty + 5);
                    speed += penalty;
                }
                return Math.Max(5, speed);
            }
        }

        public bool HasFeat(Feat feat)
        {
            return HasOption(feat.Name);
        }

        // Dowolna posiadana opcja: feat, także nadany, cecha klasy albo podklasa
        public bool HasOption(string name)
        {
            return Build(OwnClass).Has(name);
        }

        public ClassStats OwnClass => ClassList.ByName(ClassID);

        private CharacterBuild _build;
        private int _buildKey;

        // Pola postaci są publiczne i zmienne, więc o aktualności wyniku decyduje skrót ich zawartości
        public CharacterBuild Build(ClassStats classStats)
        {
            HashCode hash = new();
            hash.Add(classStats);
            hash.Add(Level);
            hash.Add(Strength);
            hash.Add(Dexterity);
            hash.Add(Constitution);
            hash.Add(Intelligence);
            hash.Add(Wisdom);
            hash.Add(Charisma);
            hash.Add(Ancestry);
            hash.Add(Heritage);
            hash.Add(Background);
            hash.Add(EquippedWeapon?.Template);
            foreach (WornItem item in Worn)
                hash.Add(item);
            foreach (Feat feat in Feats)
                hash.Add(feat);
            foreach (SkillName skill in ExtraTrainedSkills)
                hash.Add((int)skill);
            foreach (KeyValuePair<SkillName, ProficiencyRank> increase in SkillIncreases)
            {
                hash.Add((int)increase.Key);
                hash.Add((int)increase.Value);
            }
            foreach (KeyValuePair<string, string> choice in Choices)
            {
                // Skrót całej pary liczyłby tylko klucz, więc zmiana wyboru nie odświeżałaby postaci.
                // Liczy się tożsamość napisu, nie treść: to o wiele szybsze, a równy, lecz nowy napis najwyżej przeliczy postać.
                hash.Add(RuntimeHelpers.GetHashCode(choice.Key));
                hash.Add(choice.Value == null ? 0 : RuntimeHelpers.GetHashCode(choice.Value));
            }

            int key = hash.ToHashCode();
            if (_build == null || key != _buildKey)
            {
                _build = new CharacterBuild(this, classStats);
                _buildKey = key;
            }
            return _build;
        }

        // Połączenie zmiennej postaci z clasą AbilityScore
        public int GetScore(AbilityScore ability)
        {
            switch(ability)
            {
                case AbilityScore.Strength:
                    return Strength;
                case AbilityScore.Dexterity:
                    return Dexterity;
                case AbilityScore.Constitution:
                    return Constitution;
                case AbilityScore.Intelligence:
                    return Intelligence;
                case AbilityScore.Wisdom:
                    return Wisdom;
                case AbilityScore.Charisma:
                    return Charisma;
                default:
                    throw new ArgumentException($"Unknown ability: {ability}");
            }

        }

        public void SetScore(AbilityScore ability, int value)
        {
            switch (ability)
            {
                case AbilityScore.Strength:
                    Strength = value;
                    break;
                case AbilityScore.Dexterity:
                    Dexterity = value;
                    break;
                case AbilityScore.Constitution:
                    Constitution = value;
                    break;
                case AbilityScore.Intelligence:
                    Intelligence = value;
                    break;
                case AbilityScore.Wisdom:
                    Wisdom = value;
                    break;
                case AbilityScore.Charisma:
                    Charisma = value;
                    break;
                default:
                    throw new ArgumentException($"Unknown ability: {ability}");
            }
        }

        // Wylicz jaki jest dodatek do AbilityScore zależnie od lvl i proficiency
        public int AbilityModifier(AbilityScore ability)
        {
            int modifier = ProficiencyMath.AbilityModifier(GetScore(ability));
            // Przedmiot apex: +1 do modyfikatora, a słabą cechę podnosi od razu do +4. Działa jeden na postać.
            WornItem apex = Worn.Find(w => w.Apex != null);
            return apex?.Apex == ability ? Math.Max(modifier + 1, 4) : modifier;
        }

        // Doomed obniża próg śmierci tylko na czas walki
        public void RestoreDyingLimit() => Health.DyingLimit = DyingLimit;

        private int DyingLimit => HealthTracker.MaxDying + Build(OwnClass).Flat("dyingMax");

        public int ComputeMaxHp(ClassStats classStats)
        {
            CharacterBuild build = Build(classStats);
            return build.AncestryHitPoints + (AbilityModifier(AbilityScore.Constitution) + classStats.HitPointsPerLevel) * Level + build.Flat("hp");
        }

        public int ComputeMaxAc(ClassStats classStats, int scales = 0)
        {
            int dexterity = AbilityModifier(AbilityScore.Dexterity);
            // Łuski z Drakeheart Mutagen zastępują słabszy pancerz i ograniczają ZRĘ do +2
            int item = Math.Max(ArmorItemBonus, scales);
            if (scales > 0)
                dexterity = Math.Min(dexterity, 2);
            if (EquippedArmor == null)
                return 10 + dexterity + Bonus(classStats, ProficiencyStat.Unarmored) + item;

            int capped = Math.Min(dexterity, EquippedArmor.DexCap);
            ProficiencyRank rank = Build(classStats).Rank("defense." + EquippedArmor.Category.ToString().ToLowerInvariant());
            return 10 + capped + ProficiencyMath.Bonus(rank, Level) + item;
        }

        public int ComputeClassDc(ClassStats classStats)
        {
            return 10 + AbilityModifier(SelectedKeyAbility) + Bonus(classStats, ProficiencyStat.ClassDc);
        }

        public int ComputeFortitude(ClassStats classStats)
        {
            return Bonus(classStats, ProficiencyStat.Fortitude) + AbilityModifier(AbilityScore.Constitution) + Build(classStats).Flat("save.fortitude") + ItemBonus("saves");
        }

        public int ComputeReflex(ClassStats classStats)
        {
            return Bonus(classStats, ProficiencyStat.Reflex) + AbilityModifier(AbilityScore.Dexterity) + Build(classStats).Flat("save.reflex") + ItemBonus("saves");
        }

        public int ComputeWill(ClassStats classStats)
        {
            return Bonus(classStats, ProficiencyStat.Will) + AbilityModifier(AbilityScore.Wisdom) + Build(classStats).Flat("save.will") + ItemBonus("saves");
        }

        public int ComputePerception(ClassStats classStats)
        {
            return Bonus(classStats, ProficiencyStat.Perception) + AbilityModifier(AbilityScore.Wisdom) + Build(classStats).Flat("perception") + ItemBonus("perception");
        }

        public int ComputeInitiative(ClassStats classStats)
        {
            return ComputePerception(classStats) + Build(classStats).Flat("initiative");
        }

        public int ComputeSpellAttack(ClassStats classStats)
        {
            // Zaklęcia skupienia klas bez slotów rosną z ich własną biegłością, którą dobrze oddaje Class DC
            ProficiencyRank rank = StatRank(classStats, ProficiencyStat.Spellcasting);
            if (!Spellcasting.IsCaster(classStats) && StatRank(classStats, ProficiencyStat.ClassDc) is ProficiencyRank own && own > rank)
                rank = own;
            return ProficiencyMath.Bonus(rank, Level) + AbilityModifier(Spellcasting.Ability(this, classStats));
        }

        public int ComputeSpellDc(ClassStats classStats)
        {
            return 10 + ComputeSpellAttack(classStats);
        }

        public int SneakAttackDice(ClassStats classStats)
        {
            if (classStats.Name != ClassList.Rogue.Name)
                return 0;
            if (Level >= 17)
                return 4;
            if (Level >= 11)
                return 3;
            return Level >= 5 ? 2 : 1;
        }

        public int FreeSlots(int rank)
        {
            return Math.Max(SpellSlots.SlotsAt(Level, rank, Spellcasting.SlotsPerRank(OwnClass)) + Familiar.ExtraSlots(this, OwnClass, rank) + Spellcasting.CapstoneSlots(this, OwnClass, rank) - SpellSlotsUsed.GetValueOrDefault(rank), 0);
        }

        // Jeden dodatkowy slot na rangę na zaklęcia z programu szkoły maga
        public int FreeCurriculumSlots(ClassStats classStats, int rank)
        {
            if (rank < 1 || rank >= SpellSlots.MaxRank || rank > SpellSlots.HighestRank(Level) || !Spellcasting.HasCurriculum(this, classStats))
                return 0;
            return Math.Max(1 - CurriculumSlotsUsed.GetValueOrDefault(rank), 0);
        }

        public int FreeFocusPoints(ClassStats classStats)
        {
            return Math.Max(Spellcasting.FocusPoints(this, classStats) - FocusSpent, 0);
        }

        public int FreeFontSlots(ClassStats classStats)
        {
            if (classStats.Name != ClassList.Cleric.Name)
                return 0;
            return Math.Max(SpellSlots.FontSlots(Level) - FontSlotsUsed, 0);
        }

        // Divine Font leczy albo rani, zależnie od wyboru
        public bool IsFontSpell(Spell spell)
        {
            return spell == (Build(OwnClass).HasRoll("divine-font:harm") ? SpellList.Harm : SpellList.Heal);
        }

        // Najwyższa wolna ranga dla zaklęcia. Zero oznacza, że nie ma czym rzucić.
        public int CastingRank(Spell spell, ClassStats classStats)
        {
            List<int> ranks = CastingRanks(spell, classStats);
            return ranks.Count > 0 ? ranks[0] : 0;
        }

        // Rangi, na których można teraz rzucić zaklęcie, od najwyższej
        public List<int> CastingRanks(Spell spell, ClassStats classStats)
        {
            List<int> ranks = new();
            if (spell.IsCantrip)
            {
                ranks.Add(SpellSlots.CantripRank(Level));
                return ranks;
            }
            if (spell.IsFocus)
            {
                if (FreeFocusPoints(classStats) > 0)
                    ranks.Add(SpellSlots.CantripRank(Level));
                return ranks;
            }
            bool curriculum = Spellcasting.IsCurriculum(this, classStats, spell);
            bool borrowed = Spellcasting.IsBorrowed(this, classStats, spell);
            int highest = SpellSlots.HighestRank(Level);
            for (int rank = highest; rank >= spell.BaseRank; rank--)
            {
                bool font = rank == highest && IsFontSpell(spell) && FreeFontSlots(classStats) > 0;
                if (borrowed)
                {
                    if (BonusSlotKey(spell, rank, classStats) != null)
                        ranks.Add(rank);
                    continue;
                }
                if (font || BonusSlotKey(spell, rank, classStats) != null || FreeSlots(rank) > 0 || (curriculum && FreeCurriculumSlots(classStats, rank) > 0))
                    ranks.Add(rank);
            }
            return ranks;
        }

        // Dodatkowe rzucenie raz na dzień z feata, ograniczone do niektórych zaklęć albo rang; null, gdy żadne nie pasuje
        private string BonusSlotKey(Spell spell, int rank, ClassStats classStats)
        {
            CharacterBuild build = Build(classStats);
            int highest = SpellSlots.HighestRank(Level);
            bool Free(string key, bool fits) => fits && UsedToday("slot:" + key) == 0;
            foreach (string feat in Spellcasting.EvolutionSpells.Keys)
            {
                if (build.Has(feat) && Free(feat, rank == highest && Spellcasting.EvolutionSpells[feat].Contains(spell.Name)))
                    return "slot:" + feat;
            }
            if (build.Has("Gifted Power") && Free("Gifted Power", rank == highest && Spellcasting.IsGranted(this, classStats, spell)))
                return "slot:Gifted Power";
            if (build.Has("Ceremonial Knife") && Free("Ceremonial Knife", rank <= Level / 2 - 2 && EquippedWeapon?.Template.Group == WeaponGroup.Knife))
                return "slot:Ceremonial Knife";
            // Siphon Power: zaklęcie od patrona albo z lekcji
            if (build.Has("Siphon Power") && Free("Siphon Power", rank < highest && Spellcasting.IsGranted(this, classStats, spell)))
                return "slot:Siphon Power";
            // Te działają dopiero, gdy na randze zabraknie zwykłych slotów
            bool reserves = build.Has("Studious Capacity") || build.Has("Divine Effusion") || build.Has("Greater Vital Evolution");
            if (reserves && FreeSlots(rank) <= 0)
            {
                if (build.Has("Studious Capacity") && Free("Studious Capacity", rank < highest))
                    return "slot:Studious Capacity";
                foreach (string feat in new[] { "Divine Effusion", "Greater Vital Evolution" })
                {
                    if (build.Has(feat) && Free(feat + rank, Enumerable.Range(1, SpellSlots.MaxRank).Sum(r => UsedToday($"slot:{feat}{r}")) < 2))
                        return $"slot:{feat}{rank}";
                }
            }
            return build.Has("Scroll Adept") && Free("Scroll Adept" + rank, rank == highest - 2 || rank == highest - 3) ? "slot:Scroll Adept" + rank : null;
        }

        public void ConsumeSlot(Spell spell, int rank, ClassStats classStats)
        {
            if (spell.IsCantrip)
                return;
            if (spell.IsFocus)
            {
                FocusSpent++;
                return;
            }
            if (BonusSlotKey(spell, rank, classStats) is string bonus)
            {
                UseToday(bonus);
                return;
            }
            if (rank == SpellSlots.HighestRank(Level) && IsFontSpell(spell) && FreeFontSlots(classStats) > 0)
            {
                FontSlotsUsed++;
                return;
            }
            if (Spellcasting.IsCurriculum(this, classStats, spell) && FreeCurriculumSlots(classStats, rank) > 0)
            {
                CurriculumSlotsUsed[rank] = CurriculumSlotsUsed.GetValueOrDefault(rank) + 1;
                return;
            }
            SpellSlotsUsed[rank] = SpellSlotsUsed.GetValueOrDefault(rank) + 1;
        }

        // Pełny odpoczynek: HP, stany i sloty zaklęć
        public void Rest()
        {
            Health.FullRest();
            RenewDailyItems();
            SpellSlotsUsed.Clear();
            CurriculumSlotsUsed.Clear();
            FontSlotsUsed = 0;
            BondedItemDrained = false;
            CompanionDown = false;
            FocusSpent = 0;
            Cursebound = 0;
        }

        private int Bonus(ClassStats classStats, ProficiencyStat stat)
        {
            return ProficiencyMath.Bonus(StatRank(classStats, stat), Level);
        }

        // Ranga z klasy, podklasy i featów razem
        public ProficiencyRank StatRank(ClassStats classStats, ProficiencyStat stat)
        {
            foreach (KeyValuePair<string, ProficiencyStat> path in CharacterBuild.StatPaths)
            {
                if (path.Value == stat)
                    return Build(classStats).Rank(path.Key);
            }
            return classStats.RankAt(stat, Level);
        }

        // Wyszkolenie z klasy, tła, podklasy, featów i własnego wyboru oraz zwiększenia z awansów
        public ProficiencyRank GetSkillRank(SkillName skill, ClassStats classStats)
        {
            return Build(classStats).Rank(skill);
        }

        // Cecha attack (np. manewry) wyłącza karę pancerza do testu umiejętności.
        public int ComputeSkillBonus(SkillName skill, ClassStats classStats, bool attackTrait = false)
        {
            ProficiencyRank rank = GetSkillRank(skill, classStats);
            int bonus = ProficiencyMath.Bonus(rank, Level);
            int bonusFromAbilityScore = AbilityModifier(SkillCatalog.KeyAbilityFor(skill));
            int armorPenalty = attackTrait ? 0 : ArmorCheckPenalty(skill);
            return bonus + bonusFromAbilityScore + armorPenalty + ItemBonus("skill." + skill.ToString().ToLowerInvariant());
        }

        // Escape: atak bez broni (pięść jest finesse), Akrobatyka albo Atletyka, co lepsze. Test ma cechę attack, więc bez kary pancerza.
        public int ComputeEscapeBonus(ClassStats classStats)
        {
            int unarmed = Bonus(classStats, ProficiencyStat.UnarmedAttacks)
                + Math.Max(AbilityModifier(AbilityScore.Strength), AbilityModifier(AbilityScore.Dexterity));
            return Math.Max(unarmed, Math.Max(
                ComputeSkillBonus(SkillName.Acrobatics, classStats, attackTrait: true) + ItemBonus("escape"),
                ComputeSkillBonus(SkillName.Athletics, classStats, attackTrait: true)));
        }

        // Kara pancerza dotyczy tylko testów umiejętności opartych na SIŁ i ZRĘ.
        private int ArmorCheckPenalty(SkillName skill)
        {
            if (EquippedArmor == null || EquippedArmor.CheckPenalty == 0)
                return 0;

            AbilityScore ability = SkillCatalog.KeyAbilityFor(skill);
            if (ability != AbilityScore.Strength && ability != AbilityScore.Dexterity)
                return 0;

            // Flexible nie obciąża Akrobatyki i Atletyki nawet bez wymaganej Siły.
            if (EquippedArmor.Flexible && (skill == SkillName.Acrobatics || skill == SkillName.Athletics))
                return 0;

            bool meetsStrength = AbilityModifier(AbilityScore.Strength) >= EquippedArmor.StrengthRequired;
            // Noisy utrzymuje karę do Skradania także przy spełnionym wymogu Siły.
            if (meetsStrength && !(EquippedArmor.Noisy && skill == SkillName.Stealth))
                return 0;

            return EquippedArmor.CheckPenalty;
        }

        public ProficiencyRank GetWeaponRank(Equipment.Weapon weapon, ClassStats classStats)
        {
            return Build(classStats).WeaponRank(weapon);
        }

        // Rzut bronią jest atakiem dystansowym, więc idzie ze ZRĘ nawet przy broni wręcz
        public AbilityScore AttackAbility(Equipment.Weapon weapon, bool thrown = false)
        {
            if (weapon.Kind == WeaponKind.Ranged || thrown)
                return AbilityScore.Dexterity;

            if (weapon.HasTrait<FinesseTrait>() && Dexterity > Strength)
                return AbilityScore.Dexterity;

            return AbilityScore.Strength;
        }

        public int ComputeAttackBonus(Equipment.Weapon weapon, ClassStats classStats, bool thrown = false)
        {
            int proficiencyBonus = ProficiencyMath.Bonus(GetWeaponRank(weapon, classStats), Level);
            return proficiencyBonus + AbilityModifier(AttackAbility(weapon, thrown));
        }

        public int ComputeAttackBonus(CarriedWeapon weapon, ClassStats classStats, bool thrown = false)
        {
            return ComputeAttackBonus(weapon.Template, classStats, thrown) + weapon.EffectivePotency;
        }

        // Wręcz i rzut dodają SIŁ. Propulsive daje połowę dodatniej SIŁ, a ujemną w całości.
        public int ComputeDamageBonus(Equipment.Weapon weapon, bool thrown = false)
        {
            return AbilityDamage(weapon, thrown) + WeaponSpecialization(weapon);
        }

        private int AbilityDamage(Equipment.Weapon weapon, bool thrown)
        {
            int strength = AbilityModifier(AbilityScore.Strength);
            // Thief: ZRĘ zamiast SIŁ przy ataku wręcz bronią finesse
            if (weapon.Kind == WeaponKind.Melee && !thrown && weapon.HasTrait<FinesseTrait>() && ClassID == ClassList.Rogue.Name && HasOption("Thief"))
                return Math.Max(strength, AbilityModifier(AbilityScore.Dexterity));

            // Oszczep i inna broń miotana jest dystansowa, ale dodaje Siłę jak rzut
            if (weapon.Kind == WeaponKind.Melee || thrown || weapon.HasTrait<ThrownTrait>())
                return strength;

            if (weapon.HasTrait<PropulsiveTrait>())
                return strength > 0 ? strength / 2 : strength;

            return 0;
        }

        // Weapon Specialization: 2, 3 albo 4 obrażenia przy randze Expert, Master i Legendary, a wersja Greater podwaja
        private int WeaponSpecialization(Equipment.Weapon weapon)
        {
            if (OwnClass == null || !HasOption("Weapon Specialization"))
                return 0;
            int rank = (int)GetWeaponRank(weapon, OwnClass);
            int bonus = rank >= 2 ? rank : 0;
            return HasOption("Greater Weapon Specialization") ? bonus * 2 : bonus;
        }

        // Dodaje doświadczenie i awansuje za każde pełne 1000 XP. Zwraca liczbę zdobytych poziomów.
        public int AddExperience(int amount, ClassStats classStats)
        {
            Experience += amount;
            int gained = 0;
            while (Experience >= Progression.ExperiencePerLevel && Level < Progression.MaxLevel)
            {
                Experience -= Progression.ExperiencePerLevel;
                Level++;
                gained++;
            }

            if (gained > 0)
                RefreshHealth(classStats);
            return gained;
        }

        // Po zmianie poziomu albo Kondycji: nowe maksimum, a różnica dochodzi do aktualnego HP
        public void RefreshHealth(ClassStats classStats)
        {
            Health.DyingLimit = DyingLimit;
            int oldMax = Health.MaxHp;
            Health.SetMaxHp(ComputeMaxHp(classStats));
            Health.HealDamage(Health.MaxHp - oldMax);
        }

        // Ustawia pełne HP. Bez tego świeża postać ma MaxHp i CurrentHp równe 0.
        public void InitializeHealth(ClassStats classStats)
        {
            Health.DyingLimit = DyingLimit;
            Health.SetMaxHp(ComputeMaxHp(classStats));
            Health.SetToMaxHp();
        }



    }


}
