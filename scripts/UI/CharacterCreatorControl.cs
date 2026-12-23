using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Tracefinder.Art;
using Tracefinder.Character;
using Tracefinder.Items;
using Tracefinder.World;

namespace Tracefinder.UI
{
    // Tworzenie postaci poziomu 1. Formularz pracuje od razu na szkicu postaci, więc wszystkie liczby są prawdziwe.
    public partial class CharacterCreatorControl : Control
    {
        private static readonly string[] CommonLanguages =
            ["common", "draconic", "dwarven", "elven", "fey", "gnomish", "goblin", "halfling", "jotun", "orcish", "sakvroth"];

        private CharacterRepository _repository;
        private CharacterCore _core;
        private FigurePreview _figure;
        private OptionPicker _picker;
        private BuildPanel _build;
        private LineEdit _name;
        private OptionButton _weapon;
        private Label _message;
        private ClassStats Class => ClassList.ByName(_core.ClassID);

        public override void _Ready()
        {
            _repository = new CharacterRepository(ProjectSettings.GlobalizePath("user://characters"));
            _name = GetNode<LineEdit>("%NameInput");
            _weapon = GetNode<OptionButton>("%WeaponOption");
            _message = GetNode<Label>("%ErrorLabel");
            _picker = OptionPicker.AddTo(this);
            _build = new BuildPanel(_picker, Refresh, true);
            AddLookPanel();

            foreach (Equipment.Weapon weapon in StartingWeapons)
                _weapon.AddItem(weapon.Name);
            _weapon.ItemSelected += index =>
            {
                SetWeapon((int)index);
                Refresh();
            };
            _name.TextChanged += text =>
            {
                _core.Name = text.Trim();
                ShowMessage("");
            };

            GetNode<Button>("%AncestryButton").Pressed += PickAncestry;
            GetNode<Button>("%HeritageButton").Pressed += PickHeritage;
            GetNode<Button>("%BackgroundButton").Pressed += PickBackground;
            GetNode<Button>("%ClassButton").Pressed += PickClass;
            GetNode<Button>("%LanguageButton").Pressed += PickLanguage;
            GetNode<OptionButton>("%KeyAbilityOption").ItemSelected += index =>
            {
                _core.SelectedKeyAbility = KeyAbilities()[(int)index];
                OnBasicsChanged();
            };
            GetNode<CheckBox>("%AlternateBoosts").Toggled += pressed =>
            {
                Plan.AlternateAncestry = pressed;
                Plan.Ancestry.Clear();
                OnBasicsChanged();
            };
            GetNode<Button>("%SaveButton").Pressed += Save;
            GetNode<Button>("%SheetButton").Pressed += OpenSheet;
            GetNode<Button>("%StartButton").Pressed += OnStart;
            GetNode<Button>("%BackButton").Pressed += () => GetTree().ChangeSceneToFile("res://scenes/MainMenu.tscn");
            GetNode<Button>("%NewCharacterButton").Pressed += () => Edit(GameSession.StarterCharacter());

            RefreshSavedList();
            // Formularz opisuje postać poziomu 1, więc rozwiniętej postaci nie wolno przez niego przepuścić
            CharacterCore current = GameSession.PendingHero ?? GameSession.Character;
            Edit(current is { Level: 1 } ? current : GameSession.StarterCharacter());
        }

        private AttributePlan Plan => _core.AttributePlan;

        // Ruszająca się postać obok podstawowych wyborów i wejście do edytora wyglądu
        private void AddLookPanel()
        {
            AppearanceEditor editor = AppearanceEditor.AddTo(this);
            HBoxContainer row = new();
            row.AddThemeConstantOverride("separation", 10);
            _figure = new FigurePreview { Name = "Figure", PixelSize = 3, CustomMinimumSize = new Vector2(120, 126) };
            row.AddChild(_figure);
            VBoxContainer side = new() { SizeFlagsHorizontal = SizeFlags.ExpandFill, Alignment = BoxContainer.AlignmentMode.Center };
            row.AddChild(side);
            Button look = new() { Name = "LookButton", Text = "Wygląd postaci" };
            look.Pressed += () => editor.Open(_core, Refresh);
            side.AddChild(look);
            Button random = new() { Name = "RandomLookButton", Text = "Losuj wygląd" };
            random.Pressed += () =>
            {
                _core.CustomLook = Appearance.Random(new Random(), _core.Ancestry?.Name);
                Refresh();
            };
            side.AddChild(random);
            Node box = GetNode("Margin/Window/Body/Columns/Left/Basics/Stack/Body/Box");
            box.AddChild(row);
            box.MoveChild(row, 0);
        }

        // Edycja pracuje na kopii, żeby porzucone zmiany nie trafiły do postaci
        private void Edit(CharacterCore source)
        {
            _core = CharacterRepository.FromSave(CharacterRepository.ToSave(source));
            // Postać sprzed przyrostów cech zaczyna rozdawanie od nowa
            _core.AttributePlan ??= new AttributePlan();
            _core.CustomLook ??= _core.Look; // inaczej wygląd zmieniałby się przy wpisywaniu imienia
            _name.Text = _core.Name;
            int weapon = StartingWeapons.FindIndex(w => w.Name == _core.EquippedWeapon?.Name);
            _weapon.Select(Math.Max(weapon, 0));
            if (weapon < 0)
                SetWeapon(0);
            OnBasicsChanged();
        }

        // Rzadsza broń jest tylko w danych, nie w kreatorze
        private static readonly List<Equipment.Weapon> StartingWeapons = WeaponList.All.Where(w => w.ItemLevel == 0).Where(w => w.IsCommon).ToList();

        private void SetWeapon(int index)
        {
            _core.Inventory.Clear();
            _core.EquippedWeapon = new CarriedWeapon(StartingWeapons[index]);
            _core.Inventory.Add(_core.EquippedWeapon);
        }

        // Rodowód, tło, klasa albo cechy się zmieniły: usuwa wybory, które przestały pasować
        private void OnBasicsChanged()
        {
            if (_core.Heritage?.AncestryName != null && _core.Heritage.AncestryName != _core.Ancestry?.Name)
                _core.Heritage = null;
            List<AbilityScore> keys = KeyAbilities();
            if (!keys.Contains(_core.SelectedKeyAbility))
                _core.SelectedKeyAbility = keys[0];
            Plan.DropInvalid(_core);
            Plan.Apply(_core);
            LevelUp.DropInvalidFeats(_core, Class);
            DropInvalidSkills();
            Refresh();
        }

        private void DropInvalidSkills()
        {
            CharacterBuild build = _core.Build(Class);
            _core.ExtraTrainedSkills.RemoveAll(build.IsTrainedByBuild);
            int limit = LevelUp.TrainedSkillLimit(_core, Class);
            if (_core.ExtraTrainedSkills.Count > limit)
                _core.ExtraTrainedSkills.RemoveRange(limit, _core.ExtraTrainedSkills.Count - limit);
            if (_core.ExtraLanguages.Count > LanguageLimit())
                _core.ExtraLanguages.RemoveRange(LanguageLimit(), _core.ExtraLanguages.Count - LanguageLimit());
        }

        private List<AbilityScore> KeyAbilities()
        {
            IEnumerable<AbilityScore> extra = _core.Build(Class).Options.OfType<ClassFeature>().SelectMany(f => f.KeyAbilities).Select(Abilities.Parse);
            return Class.KeyAbilityOptions.Concat(extra).Distinct().ToList();
        }

        // ---------- okna wyboru ----------

        private void PickAncestry()
        {
            _picker.Open("Rodowód", AncestryList.All.Select(a => new PickEntry(a.Name, a.Name, AncestryText(a))), name =>
            {
                _core.Ancestry = AncestryList.ByName(name);
                _core.ExtraLanguages.Clear();
                OnBasicsChanged();
            });
        }

        private static string AncestryText(Ancestry a)
        {
            string boosts = string.Join(", ", a.Boosts.Select(UiText.AbilityName).Concat(Enumerable.Repeat("dowolna", a.FreeBoosts)));
            string flaw = a.Flaw == null ? "" : $"\nSkaza: {UiText.AbilityName(a.Flaw.Value)}";
            return $"[b]{a.Name}[/b]\nHP {a.HitPoints}, szybkość {a.SpeedFeet} stóp\nPrzyrosty: {boosts}{flaw}\nJęzyki: {string.Join(", ", a.Languages)}\n\n{a.Text.Replace("[", "[lb]")}";
        }

        private void PickHeritage()
        {
            CharacterBuild build = _core.Build(Class);
            _picker.Open("Dziedzictwo", BuildPanel.HeritagesFor(_core.Ancestry).Select(h => OptionPicker.EntryFor(h, build)), id =>
            {
                _core.Heritage = (Heritage)OptionData.Find(id);
                OnBasicsChanged();
            });
        }

        private void PickBackground()
        {
            _picker.Open("Tło", BackgroundList.All.Select(b => new PickEntry(b.Name, b.Name, OptionPicker.Describe(b, null))), name =>
            {
                _core.Background = BackgroundList.All.First(b => b.Name == name);
                OnBasicsChanged();
            });
        }

        private void PickClass()
        {
            _picker.Open("Klasa", ClassList.All.Select(c => new PickEntry(c.Name, c.Name, ClassText(c))), name =>
            {
                _core.ClassID = name;
                _core.SelectedKeyAbility = Class.KeyAbilityOptions[0];
                OnBasicsChanged();
            });
        }

        private static string ClassText(ClassStats c)
        {
            string features = string.Join("\n", c.Features.GroupBy(f => f.Level).Select(g => $"{g.Key}: {string.Join(", ", g.Select(f => f.Feature.Name))}"));
            return $"[b]{c.Name}[/b]\nHP na poziom: {c.HitPointsPerLevel} + KON\nCecha kluczowa: {string.Join(" albo ", c.KeyAbilityOptions.Select(UiText.AbilityName))}\n\n{c.Data.Text.Replace("[", "[lb]")}\n\n[b]Zdolności według poziomu[/b]\n{features}";
        }

        private int LanguageLimit()
        {
            return Math.Max(_core.AbilityModifier(AbilityScore.Intelligence), 0) + (_core.Ancestry?.ExtraLanguages ?? 0) + _core.Build(Class).Flat("languages");
        }

        private void PickLanguage()
        {
            IEnumerable<string> known = (_core.Ancestry?.Languages ?? new List<string>()).Concat(_core.ExtraLanguages);
            IEnumerable<string> offered = (_core.Ancestry?.AdditionalLanguages ?? new List<string>()).Concat(CommonLanguages).Distinct().Except(known).OrderBy(l => l);
            if (_core.ExtraLanguages.Count >= LanguageLimit())
            {
                // Lista jest pełna: kliknięcie czyści ją do ponownego wyboru
                _core.ExtraLanguages.Clear();
                Refresh();
                return;
            }
            _picker.Open("Dodatkowy język", offered.Select(l => new PickEntry(l, l, "Języki nie mają jeszcze zastosowania w grze.")), language =>
            {
                _core.ExtraLanguages.Add(language);
                Refresh();
            });
        }

        // ---------- odświeżanie ----------

        private void Refresh()
        {
            ClassStats cls = Class;
            Plan.Apply(_core);
            _core.InitializeHealth(cls);

            GetNode<Button>("%AncestryButton").Text = _core.Ancestry?.Name ?? "wybierz";
            GetNode<Button>("%HeritageButton").Text = _core.Heritage?.Name ?? "wybierz";
            GetNode<Button>("%BackgroundButton").Text = _core.Background?.Name ?? "wybierz";
            GetNode<Button>("%ClassButton").Text = cls.Name;
            _figure.Look = Looks.Of(_core);
            GetNode<Button>("%LanguageButton").Text = _core.ExtraLanguages.Count >= LanguageLimit() && LanguageLimit() > 0 ? "Wybierz języki od nowa" : $"Dodaj język ({_core.ExtraLanguages.Count} z {LanguageLimit()})";
            GetNode<Button>("%LanguageButton").Disabled = LanguageLimit() == 0;
            GetNode<Label>("%LanguageLabel").Text = "Języki: " + string.Join(", ", (_core.Ancestry?.Languages ?? new List<string>()).Concat(_core.ExtraLanguages));

            OptionButton key = GetNode<OptionButton>("%KeyAbilityOption");
            List<AbilityScore> keys = KeyAbilities();
            key.Clear();
            foreach (AbilityScore ability in keys)
                key.AddItem(UiText.AbilityName(ability));
            key.Select(keys.IndexOf(_core.SelectedKeyAbility));
            GetNode<CheckBox>("%AlternateBoosts").SetPressedNoSignal(Plan.AlternateAncestry);

            FillBoosts();
            FillSkills();
            _build.Fill(GetNode<VBoxContainer>("%ChoicesList"), _core, cls);

            GetNode<Label>("%HpValue").Text = _core.Health.MaxHp.ToString();
            GetNode<Label>("%AcValue").Text = _core.ComputeMaxAc(cls).ToString();
            GetNode<Label>("%SpeedValue").Text = $"{_core.SpeedFeet}";
            GetNode<Label>("%ClassDcValue").Text = _core.ComputeClassDc(cls).ToString();
            GetNode<Label>("%FortitudeValue").Text = UiText.Signed(_core.ComputeFortitude(cls));
            GetNode<Label>("%ReflexValue").Text = UiText.Signed(_core.ComputeReflex(cls));
            GetNode<Label>("%WillValue").Text = UiText.Signed(_core.ComputeWill(cls));
            GetNode<Label>("%PerceptionValue").Text = UiText.Signed(_core.ComputePerception(cls));
            GetNode<Label>("%AttackValue").Text = UiText.Signed(_core.ComputeAttackBonus(_core.EquippedWeapon, cls));
            ShowMessage(Missing() ?? "");
        }

        // Wiersz na cechę, kolumna na źródło przyrostu
        private void FillBoosts()
        {
            GridContainer grid = GetNode<GridContainer>("%BoostGrid");
            Clear(grid);
            foreach (string title in new[] { "", $"Rodowód {Plan.Ancestry.Count}/{Plan.AncestryChoices(_core.Ancestry)}", $"Tło {Plan.Background.Count}/{AttributePlan.BackgroundChoices(_core.Background)}", "Klasa", $"Dowolne {Plan.Free.Count}/{AttributePlan.FreeCount}", "Wynik" })
                grid.AddChild(new Label { Text = title, ThemeTypeVariation = "SideTitle", HorizontalAlignment = HorizontalAlignment.Center, SizeFlagsHorizontal = SizeFlags.ExpandFill });

            foreach (AbilityScore ability in Enum.GetValues<AbilityScore>())
            {
                AbilityScore captured = ability;
                grid.AddChild(new Label { Text = UiText.AbilityName(ability) });
                bool fixedBoost = !Plan.AlternateAncestry && _core.Ancestry?.Boosts.Contains(ability) == true;
                bool flaw = !Plan.AlternateAncestry && _core.Ancestry?.Flaw == ability;
                AddBoost(grid, $"Ancestry{ability}", Plan.Ancestry, ability, Plan.CanAddAncestry(_core, captured), fixedBoost ? "+2" : flaw ? "-2" : null);
                AddBoost(grid, $"Background{ability}", Plan.Background, ability, Plan.CanAddBackground(_core, captured), null);
                grid.AddChild(new Label { Text = _core.SelectedKeyAbility == ability ? "+2" : "", HorizontalAlignment = HorizontalAlignment.Center });
                AddBoost(grid, $"Free{ability}", Plan.Free, ability, Plan.CanAddFree(captured), null);
                grid.AddChild(new Label { Name = $"Score{ability}", Text = $"{_core.GetScore(ability)} ({UiText.Signed(_core.AbilityModifier(ability))})", HorizontalAlignment = HorizontalAlignment.Center });
            }
        }

        private void AddBoost(GridContainer grid, string name, List<AbilityScore> chosen, AbilityScore ability, bool canAdd, string fixedText)
        {
            bool active = chosen.Contains(ability);
            // Stały przyrost albo skaza rodowodu; skazę można wyrównać dowolnym przyrostem
            string text = active ? "+2" : fixedText ?? "";
            if (active && fixedText != null)
                text = "0";
            Button button = new() { Name = name, Text = text, ToggleMode = true, Disabled = !active && !canAdd, SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 32) };
            button.SetPressedNoSignal(active);
            button.Pressed += () =>
            {
                if (!chosen.Remove(ability))
                    chosen.Add(ability);
                OnBasicsChanged();
            };
            grid.AddChild(button);
        }

        private void FillSkills()
        {
            ClassStats cls = Class;
            CharacterBuild build = _core.Build(cls);
            int limit = LevelUp.TrainedSkillLimit(_core, cls);
            GetNode<Label>("%SkillsTitle").Text = $"UMIEJĘTNOŚCI (dodatkowe {_core.ExtraTrainedSkills.Count} z {limit})";
            GridContainer list = GetNode<GridContainer>("%SkillsList");
            Clear(list);
            foreach (SkillName skill in SkillCatalog.All)
            {
                bool own = _core.ExtraTrainedSkills.Contains(skill);
                bool trained = _core.GetSkillRank(skill, cls) != ProficiencyRank.Untrained;
                SkillName captured = skill;
                CheckBox box = new()
                {
                    Name = $"Skill{skill}",
                    Text = $"{UiText.SkillName(skill)} ({UiText.AbilityShort(SkillCatalog.KeyAbilityFor(skill))}) {UiText.Signed(_core.ComputeSkillBonus(skill, cls))}",
                    Disabled = !own && (trained || LevelUp.AvailableTrainings(_core, cls) == 0),
                    SizeFlagsHorizontal = SizeFlags.ExpandFill
                };
                box.SetPressedNoSignal(trained);
                box.Toggled += _ =>
                {
                    if (!_core.ExtraTrainedSkills.Remove(captured))
                        LevelUp.TrainSkill(_core, cls, captured);
                    LevelUp.DropInvalidFeats(_core, cls);
                    Refresh();
                };
                list.AddChild(box);
            }
            GetNode<Label>("%LoreLabel").Text = build.Lores.Count > 0 ? "Wiedza: " + string.Join(", ", build.Lores) : "";
        }

        // ---------- zapis ----------

        // Czego brakuje, żeby zagrać; pozostałe wybory można dokończyć na ekranie rozwoju
        private string Blocking()
        {
            if (_core.Heritage == null)
                return "Wybierz dziedzictwo.";
            if (_core.Background == null)
                return "Wybierz tło.";
            return Plan.IsComplete(_core) ? null : "Rozdaj wszystkie przyrosty cech.";
        }

        private string Missing()
        {
            string blocking = Blocking();
            if (blocking != null)
                return blocking;
            int pending = LevelUp.PendingChoices(_core, Class);
            return pending > 0 ? $"Zostało wyborów: {pending}. Możesz je dokończyć też później, na ekranie rozwoju." : null;
        }

        private bool Ready(string purpose)
        {
            _core.Name = _name.Text.Trim();
            string error = CharacterRepository.FileNameFor(_core.Name).Length == 0 ? $"Wpisz nazwę postaci, żeby {purpose}." : Blocking();
            if (error != null)
                ShowMessage(error);
            return error == null;
        }

        private void OnStart()
        {
            if (!Ready("rozpocząć przygodę"))
                return;
            GameSession.PendingHero = _core;
            GetTree().ChangeSceneToFile("res://scenes/WorldMap.tscn");
        }

        private void Save()
        {
            if (!Ready("ją zapisać"))
                return;
            // Formularz tworzy postać poziomu 1, więc nie może nadpisać już rozwiniętej
            CharacterCore existing = _repository.Load(_core.Name);
            if (existing != null && existing.Level > 1)
            {
                ShowMessage($"Postać {_core.Name} ma już poziom {existing.Level}. Wybierz inną nazwę.");
                return;
            }
            _repository.Save(_core);
            GameSession.Character = _core;
            RefreshSavedList();
            ShowMessage($"Zapisano postać {_core.Name}.");
        }

        private void OpenSheet()
        {
            _core.Name = _name.Text.Trim();
            GameSession.Character = _core;
            GetTree().ChangeSceneToFile("res://scenes/CharacterSheet.tscn");
        }

        private void RefreshSavedList()
        {
            HFlowContainer list = GetNode<HFlowContainer>("%CharacterNames");
            Clear(list);
            foreach (string name in _repository.ListNames())
            {
                Button button = new() { Text = name };
                string captured = name;
                button.Pressed += () => LoadCharacter(captured);
                list.AddChild(button);
            }
        }

        private void LoadCharacter(string name)
        {
            CharacterCore core = _repository.Load(name);
            if (core == null)
            {
                ShowMessage($"Nie udało się wczytać postaci {name}.");
                return;
            }
            if (core.Level > 1)
            {
                GameSession.Character = core;
                GetTree().ChangeSceneToFile("res://scenes/CharacterSheet.tscn");
                return;
            }
            Edit(core);
            ShowMessage($"Wczytano postać {name}.");
        }

        private static void Clear(Node node)
        {
            foreach (Node child in node.GetChildren())
            {
                node.RemoveChild(child);
                child.QueueFree();
            }
        }

        private void ShowMessage(string text)
        {
            _message.Text = text;
        }
    }
}
