using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Tracefinder.Items;

namespace Tracefinder.Character
{
    // Wybór, który postać ma do podjęcia albo już podjęła
    public class BuildChoice
    {
        public CharacterOption Owner { get; init; }
        public string OwnerKey { get; init; }
        public OptionChoice Definition { get; init; }
        public string Key => $"{OwnerKey}/{Definition.Flag}";
        public string Selected { get; init; } // null, dopóki gracz nie wybrał
        public string Default { get; init; } // działa zamiast wyboru, żeby stare zapisy nie traciły zdolności
        public string Value => Selected ?? Default;
    }

    // Wszystko, co wynika z klasy, poziomu, rodowodu, dziedzictwa, tła i featów: posiadane opcje, rangi i premie.
    // Liczone od nowa po każdej zmianie postaci (CharacterCore.Build trzyma ostatni wynik).
    public class CharacterBuild
    {
        public static readonly IReadOnlyDictionary<string, ProficiencyStat> StatPaths = new Dictionary<string, ProficiencyStat>
        {
            ["perception"] = ProficiencyStat.Perception,
            ["save.fortitude"] = ProficiencyStat.Fortitude,
            ["save.reflex"] = ProficiencyStat.Reflex,
            ["save.will"] = ProficiencyStat.Will,
            ["classdc"] = ProficiencyStat.ClassDc,
            ["spellcasting"] = ProficiencyStat.Spellcasting,
            ["attack.simple"] = ProficiencyStat.SimpleWeapons,
            ["attack.martial"] = ProficiencyStat.MartialWeapons,
            ["attack.advanced"] = ProficiencyStat.AdvancedWeapons,
            ["attack.unarmed"] = ProficiencyStat.UnarmedAttacks,
            ["defense.unarmored"] = ProficiencyStat.Unarmored,
            ["defense.light"] = ProficiencyStat.LightArmor,
            ["defense.medium"] = ProficiencyStat.MediumArmor,
            ["defense.heavy"] = ProficiencyStat.HeavyArmor
        };

        private const int MaxPasses = 8;

        private record OwnedOption(CharacterOption Option, string Key, string Granter);

        private readonly CharacterCore _core;
        private readonly ClassStats _class;
        private List<OwnedOption> _owned = new();
        private List<BuildChoice> _choices = new();
        private HashSet<string> _rolls = new();
        private Dictionary<string, int> _ranks = new();
        private readonly HashSet<string> _names = new();
        private readonly Dictionary<string, int> _flat = new();
        private readonly Dictionary<string, int> _counters = new();
        private readonly List<(OptionEffect Effect, OwnedOption Owner)> _weaponEffects = new();
        private readonly List<string> _trainings = new();

        public IReadOnlyList<BuildChoice> Choices => _choices;
        public IEnumerable<CharacterOption> Options => _owned.Select(o => o.Option);
        public HashSet<string> AncestryTraits { get; } = new();
        public HashSet<string> Senses { get; } = new();
        public Dictionary<string, int> Resistances { get; } = new();
        public Dictionary<string, int> Movement { get; } = new(); // pływanie, wspinaczka itd.; "land" przepisany na -1
        public List<string> Traditions { get; } = new();
        public List<string> Lores { get; } = new();
        public int AncestryHitPoints { get; private set; }
        public CreatureSize Size { get; private set; } = CreatureSize.Medium;
        public Deity Deity { get; private set; }

        public CharacterBuild(CharacterCore core, ClassStats classStats)
        {
            _core = core;
            _class = classStats;

            // Warunki zależą od posiadanych opcji i rang, więc rozwijanie powtarza się do ustalenia wyniku
            string previous = null;
            for (int pass = 0; pass < MaxPasses; pass++)
            {
                Expand();
                CollectRolls();
                _ranks = ComputeRanks();
                string signature = Signature();
                if (signature == previous)
                    break;
                previous = signature;
            }
            CollectEffects();
        }

        // ---------- zapytania ----------

        public bool Has(string name) => _names.Contains(name);
        public bool HasId(string id) => _rolls.Contains(id);
        public bool HasRoll(string roll) => _rolls.Contains(roll);
        public int Flat(string path) => _flat.GetValueOrDefault(path);
        public ProficiencyRank Rank(string path) => (ProficiencyRank)Math.Clamp(_ranks.GetValueOrDefault(path), 0, 4);
        public ProficiencyRank Rank(SkillName skill) => Rank(SkillPath(skill));
        public static string SkillPath(SkillName skill) => "skill." + skill.ToString().ToLowerInvariant();

        // Ile razy ta sama umiejętność została wyszkolona z klasy, tła i podklasy; za każdy nadmiar gracz wybiera inną
        public int OverlappingTrainings => _trainings.Count - _trainings.Distinct().Count();

        public bool IsTrainedByBuild(SkillName skill) => _trainings.Contains(SkillPath(skill));

        public ProficiencyRank WeaponRank(Equipment.Weapon weapon)
        {
            int rank = _ranks.GetValueOrDefault("attack." + weapon.Category.ToString().ToLowerInvariant());
            foreach ((OptionEffect effect, OwnedOption owner) in _weaponEffects)
            {
                if (!OptionPredicate.Test(effect.Weapons, atom => WeaponAtom(weapon, Substitute(atom, owner)), _ => 0))
                    continue;
                int granted = effect.SameAs != null ? _ranks.GetValueOrDefault("attack." + effect.SameAs) : Formula(effect.Value, owner);
                if (effect.Max != null)
                    granted = Math.Min(granted, int.Parse(effect.Max));
                rank = Math.Max(rank, granted);
            }
            return (ProficiencyRank)Math.Clamp(rank, 0, 4);
        }

        public bool Meets(Requirement requirement)
        {
            return requirement.Any == null || requirement.Any.Any(Meets);
        }

        public bool Meets(Feat feat) => feat.Requirements.All(Meets);

        // Wartości, które można teraz wybrać. Etykiety pochodzą z danych, więc są po angielsku.
        public List<OptionValue> OptionsFor(BuildChoice choice)
        {
            OptionChoice definition = choice.Definition;
            switch (definition.Type)
            {
                case "skill":
                    return SkillCatalog.All
                        .Where(s => definition.MinRank == null || (int)Rank(s) >= definition.MinRank)
                        .Where(s => definition.ExactRank == null || (int)Rank(s) == definition.ExactRank)
                        .Select(s => new OptionValue { Value = s.ToString().ToLowerInvariant(), Label = s.ToString() }).ToList();
                case "save":
                    return new[] { "fortitude", "reflex", "will" }
                        .Where(s => definition.ExactRank == null || _ranks.GetValueOrDefault("save." + s) == definition.ExactRank)
                        .Select(s => new OptionValue { Value = s, Label = char.ToUpperInvariant(s[0]) + s.Substring(1) }).ToList();
                case "weaponGroup":
                    return Enum.GetValues<WeaponGroup>().Select(g => new OptionValue { Value = g.ToString().ToLowerInvariant(), Label = g.ToString() }).ToList();
                case "domain":
                    return (Deity?.Domains ?? new List<string>())
                        .Where(d => !_choices.Any(c => c.Definition.Type == "domain" && c.Selected == d))
                        .Select(d => new OptionValue { Value = d, Label = d }).ToList();
                case "lore":
                    return BackgroundList.All.SelectMany(b => b.Lores).Distinct().Except(Lores).OrderBy(l => l)
                        .Select(l => new OptionValue { Value = l, Label = l }).ToList();
            }

            if (definition.Trait != null)
            {
                return OptionData.Feats.Where(f => f.Level <= definition.MaxLevel && MatchesTrait(f, definition.Trait) && CanGain(f))
                    .Select(f => new OptionValue { Value = f.Id, Label = f.Name }).ToList();
            }
            OwnedOption owner = _owned.First(o => o.Key == choice.OwnerKey);
            return definition.Options
                .Where(o => Test(o.Condition, owner))
                .Where(o => OptionData.Find(o.Value) is not Feat feat || CanGain(feat))
                .ToList();
        }

        private bool MatchesTrait(Feat feat, string trait)
        {
            if (trait == "class")
                return _class != null && feat.IsForClass(_class);
            if (feat.Category != FeatCategory.Ancestry)
                return false;
            if (trait == "ancestry")
                return feat.IsForAncestry(this);
            return _choices.Any(c => c.Owner.Id == "feat:adopted-ancestry" && c.Value != null && feat.Traits.Contains(c.Value.Substring(c.Value.IndexOf(':') + 1)));
        }

        // Czy feat można teraz zdobyć, pomijając wolne miejsca
        public bool CanGain(Feat feat)
        {
            if (feat.Level > _core.Level || !Meets(feat))
                return false;
            if (_owned.Count(o => o.Option == feat) >= feat.MaxTaken)
                return false;
            if (!feat.Traits.Contains("dedication"))
                return true;
            // Dedykacja własnej klasy jest niedostępna, a kolejna wymaga dwóch featów z poprzedniego archetypu
            if (_class != null && feat.Slug == _class.Data.Slug + "-dedication")
                return false;
            return _owned.Select(o => o.Option).OfType<Feat>().Where(f => f.Traits.Contains("dedication"))
                .All(d => _owned.Select(o => o.Option).OfType<Feat>().Count(f => f.BelongsTo(d)) >= 2);
        }

        // ---------- rozwijanie ----------

        private void Expand()
        {
            _nextOwned = new List<OwnedOption>();
            _nextChoices = new List<BuildChoice>();
            if (_class != null)
            {
                Add(_class.Data, _class.Data.Id, null);
                foreach ((int level, CharacterOption feature) in _class.Features)
                {
                    if (level <= _core.Level)
                        Add(feature, feature.Id, null);
                }
            }
            Add(_core.Ancestry, _core.Ancestry?.Id, null);
            Add(_core.Heritage, _core.Heritage?.Id, null);
            Add(_core.Background, _core.Background?.Id, null);

            Dictionary<string, int> copies = new();
            foreach (Feat feat in _core.Feats)
            {
                int copy = copies[feat.Id] = copies.GetValueOrDefault(feat.Id) + 1;
                Add(feat, copy == 1 ? feat.Id : $"{feat.Id}#{copy}", null);
            }
            _owned = _nextOwned;
            _choices = _nextChoices;
        }

        private List<OwnedOption> _nextOwned;
        private List<BuildChoice> _nextChoices;

        private void Add(CharacterOption option, string key, string granter)
        {
            if (option == null || _nextOwned.Any(o => o.Key == key))
                return;
            OwnedOption owned = new(option, key, granter);
            _nextOwned.Add(owned);

            foreach (OptionChoice definition in option.Choices)
            {
                if (Test(definition.Condition, owned))
                {
                    BuildChoice choice = new() { Owner = option, OwnerKey = key, Definition = definition, Default = DefaultFor(option, definition), Selected = _core.Choices.GetValueOrDefault($"{key}/{definition.Flag}") };
                    _nextChoices.Add(choice);
                    if (choice.Value?.StartsWith("deity:") == true)
                        Add(OptionData.Find(choice.Value), choice.Value, option.Slug);
                }
            }
            foreach (OptionGrant grant in option.Grants)
            {
                if (!Test(grant.Condition, owned))
                    continue;
                string id = grant.Id ?? _nextChoices.FirstOrDefault(c => c.OwnerKey == key && c.Definition.Flag == grant.Choice)?.Value;
                Add(OptionData.Find(id), id, option.Slug);
            }
        }

        // Wybory z sensownym domyślnym działaniem: tak grała dotychczasowa wersja, więc stare zapisy ich nie tracą
        private string DefaultFor(CharacterOption option, OptionChoice definition)
        {
            if (definition.Flag == "focusSpell")
            {
                string harm = definition.Options.FirstOrDefault(o => o.Label == "Touch of the Void")?.Value;
                return harm != null && Deity?.Font.Contains("heal") == false ? harm : definition.Options.FirstOrDefault()?.Value;
            }
            switch (option.Id)
            {
                case "class:fighter":
                    return "athletics";
                case "feature:doctrine":
                    return "feature:cloistered-cleric";
                case "feature:divine-font":
                    return "heal";
                case "feature:rogues-racket":
                    return "feature:thief";
                case "background:scholar":
                    return "arcana";
                case "feature:fighter-weapon-mastery":
                case "feature:weapon-legend":
                    return _core.EquippedWeapon?.Template.Group.ToString().ToLowerInvariant();
                default:
                    return null;
            }
        }

        private void CollectRolls()
        {
            HashSet<string> rolls = new();
            foreach (OwnedOption owned in _owned)
                rolls.Add(owned.Option.Id.StartsWith("ancestryfeature:") ? "feature:" + owned.Option.Slug : owned.Option.Id);
            foreach (BuildChoice choice in _choices)
            {
                if (choice.Definition.Roll != null && choice.Value != null)
                    rolls.Add($"{choice.Definition.Roll}:{choice.Value.Substring(choice.Value.IndexOf(':') + 1)}");
            }
            Deity = _owned.Select(o => o.Option).OfType<Deity>().FirstOrDefault();
            if (Deity != null)
            {
                rolls.Add("deity");
                foreach (string font in Deity.Font)
                    rolls.Add($"deity:primary:font:{font}");
                foreach (string what in Deity.Sanctification.What)
                    rolls.Add($"deity:primary:sanctification:{Deity.Sanctification.Modal}:{what}");
            }
            if (_core.Ancestry?.Vision == Vision.LowLight)
                rolls.Add("self:low-light-vision:from-ancestry");
            if (_core.Ancestry?.Vision == Vision.Darkvision)
                rolls.Add("self:darkvision:from-ancestry");
            _rolls = rolls;
        }

        private Dictionary<string, int> ComputeRanks()
        {
            Dictionary<string, int> ranks = new();
            if (_class != null)
            {
                foreach (KeyValuePair<string, ProficiencyStat> pair in StatPaths)
                    ranks[pair.Key] = (int)_class.RankAt(pair.Value, _core.Level);
            }

            _trainings.Clear();
            foreach (SkillName skill in _class?.TrainedSkills ?? new List<SkillName>())
                _trainings.Add(SkillPath(skill));
            foreach (string skill in _core.Background?.SkillNames ?? new List<string>())
                _trainings.Add("skill." + skill);
            // Umiejętność bóstwa dostają klasy z cechą Deity (Kapłan, Czempion)
            foreach (string skill in Deity?.Skills ?? new List<string>())
                _trainings.Add("skill." + skill);

            foreach (OwnedOption owned in _owned)
            {
                foreach (OptionEffect effect in owned.Option.Effects)
                {
                    if (effect.Kind is not ("rank" or "rankAdd") || !Test(effect.Condition, owned))
                        continue;
                    string path = Substitute(effect.Path, owned);
                    if (path.Contains('@'))
                        continue;
                    int value = Formula(effect.Value, owned);
                    if (path.StartsWith("skill.") && value == 1 && owned.Option is not Feat && owned.Granter?.EndsWith("-dedication") != true)
                        _trainings.Add(path);
                    int current = ranks.GetValueOrDefault(path);
                    ranks[path] = effect.Kind == "rank" ? Math.Max(current, value) : current + value;
                }
            }

            foreach (string path in _trainings.Concat(_core.ExtraTrainedSkills.Select(SkillPath)))
                ranks[path] = Math.Max(ranks.GetValueOrDefault(path), 1);
            foreach (KeyValuePair<SkillName, ProficiencyRank> increase in _core.SkillIncreases)
                ranks[SkillPath(increase.Key)] = Math.Max(ranks.GetValueOrDefault(SkillPath(increase.Key)), (int)increase.Value);
            return ranks;
        }

        private string Signature()
        {
            StringBuilder text = new();
            foreach (OwnedOption owned in _owned)
                text.Append(owned.Key).Append('|');
            foreach (BuildChoice choice in _choices)
                text.Append(choice.Key).Append('=').Append(choice.Value).Append('|');
            foreach (KeyValuePair<string, int> rank in _ranks.OrderBy(r => r.Key, StringComparer.Ordinal))
                text.Append(rank.Key).Append(rank.Value);
            return text.ToString();
        }

        private void CollectEffects()
        {
            if (_core.Ancestry != null)
            {
                AncestryTraits.Add(_core.Ancestry.Slug);
                AncestryHitPoints = _core.Ancestry.HitPoints;
                Size = _core.Ancestry.Size;
                if (_core.Ancestry.Vision == Vision.LowLight)
                    Senses.Add("low-light-vision");
                if (_core.Ancestry.Vision == Vision.Darkvision)
                    Senses.Add("darkvision");
            }
            if (_core.Heritage is { AncestryName: null })
                AncestryTraits.Add(_core.Heritage.Slug);
            Lores.AddRange(_core.Background?.Lores ?? new List<string>());
            Lores.AddRange(_choices.Where(c => c.Definition.Type == "lore" && c.Value != null).Select(c => c.Value));

            foreach (OwnedOption owned in _owned)
            {
                _names.Add(owned.Option.Name);
                foreach (OptionEffect effect in owned.Option.Effects.Where(e => e.Kind == "counter" && Test(e.Condition, owned)))
                    _counters[effect.Path] = _counters.GetValueOrDefault(effect.Path) + Formula(effect.Value, owned);
            }
            foreach (OwnedOption owned in _owned)
            {
                foreach (OptionEffect effect in owned.Option.Effects)
                {
                    if (Test(effect.Condition, owned))
                        Apply(effect, owned);
                }
            }
        }

        private void Apply(OptionEffect effect, OwnedOption owned)
        {
            string path = effect.Path == null ? null : Substitute(effect.Path, owned);
            // Wybór, od którego zależy efekt, nie został jeszcze podjęty
            if (path?.Contains('@') == true)
                return;
            switch (effect.Kind)
            {
                case "flat":
                    int times = effect.Counter == null ? 1 : _counters.GetValueOrDefault(effect.Counter);
                    _flat[path] = _flat.GetValueOrDefault(path) + Formula(effect.Value, owned) * times;
                    break;
                case "weapon":
                    _weaponEffects.Add((effect, owned));
                    break;
                case "ancestryHp":
                    AncestryHitPoints = Math.Max(AncestryHitPoints, Formula(effect.Value, owned));
                    break;
                case "ancestryTrait":
                    AncestryTraits.Add(path.Substring(path.IndexOf(':') + 1));
                    break;
                case "sense":
                    Senses.Add(path);
                    break;
                case "resist":
                    Resistances[path] = Math.Max(Resistances.GetValueOrDefault(path), Formula(effect.Value, owned));
                    break;
                case "move":
                    Movement[path] = effect.Value == "land" ? -1 : Math.Max(Movement.GetValueOrDefault(path), Formula(effect.Value, owned));
                    break;
                case "size":
                    Size = path == "small" ? CreatureSize.Small : CreatureSize.Medium;
                    break;
                case "tradition":
                    if (!Traditions.Contains(path))
                        Traditions.Add(path);
                    break;
            }
        }

        // ---------- warunki ----------

        private bool Test(System.Text.Json.JsonElement? predicate, OwnedOption owner)
        {
            return OptionPredicate.Test(predicate, atom => Atom(Substitute(atom, owner), owner), text => Number(text));
        }

        private bool Atom(string atom, OwnedOption owner)
        {
            if (_rolls.Contains(atom))
                return true;
            if (atom.StartsWith("parent:granter:slug:"))
                return owner?.Granter == atom.Substring("parent:granter:slug:".Length);
            if (atom.StartsWith("tradition:"))
                return Traditions.Contains(atom.Substring("tradition:".Length));
            int split = atom.LastIndexOf(':');
            if (split > 0 && atom.Contains(":rank:") && int.TryParse(atom.Substring(split + 1), out int rank))
                return (int)Number(atom.Substring(0, split)) == rank;
            return false;
        }

        private double Number(string text)
        {
            if (text == "self:level")
                return _core.Level;
            string[] parts = text.Split(':');
            return parts.Length == 3 && parts[2] == "rank" ? _ranks.GetValueOrDefault($"{parts[0]}.{parts[1]}") : 0;
        }

        private bool WeaponAtom(Equipment.Weapon weapon, string atom)
        {
            if (atom == "deity:favored")
                return Deity != null && Deity.Weapons.Contains(Slugify(weapon.Name));
            if (atom == "item:melee")
                return weapon.Kind == WeaponKind.Melee;
            if (atom == "item:ranged")
                return weapon.Kind == WeaponKind.Ranged;
            string[] parts = atom.Split(':');
            if (parts.Length < 3)
                return false;
            return parts[1] switch
            {
                "base" => Slugify(weapon.Name) == parts[2] || parts[2] == "alchemical-bomb" && weapon.Group == WeaponGroup.Bomb,
                "category" => weapon.Category.ToString().ToLowerInvariant() == parts[2],
                "group" => weapon.Group.ToString().ToLowerInvariant() == parts[2],
                "trait" => weapon.TraitList != null && weapon.TraitList.Any(t => t is AncestralTrait own ? own.Name == parts[2] : t.GetType().Name.ToLowerInvariant() == parts[2].Replace("-", "") + "trait"),
                "usage" => parts[^1] == "2" && weapon.Handedness == WeaponHandedness.TwoHanded,
                _ => false
            };
        }

        private static string Slugify(string name) => name.ToLowerInvariant().Replace(' ', '-').Replace("'", "");

        // "@flag" albo "@flag.pole" zamienia na wartość wybraną w tej samej opcji; bez wyboru zostaje bez zmian
        private string Substitute(string text, OwnedOption owner)
        {
            int at = text.IndexOf('@');
            if (at < 0 || owner == null)
                return text;
            string name = text.Substring(at + 1);
            string property = null;
            int dot = name.IndexOf('.');
            if (dot >= 0)
            {
                property = name.Substring(dot + 1);
                name = name.Substring(0, dot);
            }
            BuildChoice choice = (_nextChoices ?? _choices).FirstOrDefault(c => c.OwnerKey == owner.Key && c.Definition.Flag == name);
            if (choice?.Value == null)
                return text;
            string value = choice.Value;
            if (property != null)
            {
                value = choice.Definition.Options?.FirstOrDefault(o => o.Value == choice.Value)?.Properties?.GetValueOrDefault(property);
                if (value == null)
                    return text;
            }
            return text.Substring(0, at) + value;
        }

        private int Formula(string text, OwnedOption owner)
        {
            if (text.StartsWith('@') && !text.StartsWith("@actor"))
                return int.TryParse(Substitute(text, owner), out int chosen) ? chosen : 0;
            return OptionFormula.Evaluate(text, Variable);
        }

        private double Variable(string name)
        {
            if (name == "@actor.level")
                return _core.Level;
            string[] parts = name.Split('.');
            if (parts.Length == 4 && parts[1] == "abilities")
            {
                foreach (AbilityScore ability in Enum.GetValues<AbilityScore>())
                {
                    if (ability.ToString().StartsWith(parts[2], StringComparison.OrdinalIgnoreCase))
                        return _core.AbilityModifier(ability);
                }
            }
            throw new FormatException($"Nieznana zmienna: {name}");
        }

        private bool Meets(RequirementOption option)
        {
            if (option.Level > _core.Level)
                return false;
            if (option.RankPath != null)
                return _ranks.GetValueOrDefault(option.RankPath) >= option.Value;
            if (option.Ability != null)
                return _core.AbilityModifier(Abilities.Parse(option.Ability)) >= option.Value;
            if (option.Has != null)
                return _rolls.Contains(option.Has);
            if (option.Trait != null)
                return _owned.Select(o => o.Option).OfType<Feat>().Count(f => f.Traits.Contains(option.Trait)) >= option.Value;
            if (option.Sense != null)
                return Senses.Contains(option.Sense.Replace(' ', '-')) || (option.Sense.StartsWith("low") && Senses.Contains("darkvision"));
            if (option.Roll != null)
                return _rolls.Contains(option.Roll);
            if (option.Tradition != null)
                return Traditions.Contains(option.Tradition);
            if (option.Lore)
                return option.Value <= 1 && Lores.Count > 0;
            if (option.MaxClassHp > 0)
                return _class != null && _class.HitPointsPerLevel <= option.MaxClassHp;
            return false;
        }
    }
}
