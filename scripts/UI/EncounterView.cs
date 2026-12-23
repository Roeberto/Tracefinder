using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Godot;
using Tracefinder.Art;
using Tracefinder.Character;
using Tracefinder.Combat;
using Tracefinder.Gameplay;
using Tracefinder.Items;
using Tracefinder.World;

namespace Tracefinder.UI
{
    public partial class EncounterView : Control
    {
        private enum Mode
        {
            None,
            Stride,
            Step,
            Strike,
            Spell,
            Trip,
            Shove,
            Disarm,
            Medicine,
            Technique,
            Item,
            Grapple
        }

        private Encounter _encounter;
        private OptionPicker _picker;
        private List<Spell> _spells = new();
        private BattleGridView _grid;
        private OptionButton _strikeOption;
        private OptionButton _damageOption;
        private RichTextLabel _log;
        private Label _message;
        private Mode _mode;
        private Combatant _shownUnit;
        private Equipment.Weapon _shownDisarmed;
        private bool _enemyTurnRunning;
        private EncounterPlan _plan;
        private int _levelBeforeFight;

        private const double EnemyActionDelaySeconds = 0.25;
        private const int SwapOffHand = 1000;
        private static readonly Regex DegreePattern = new("krytyczny sukces|krytyczna porażka|sukces|porażka");
        private static readonly Regex DamagePattern = new(@"obrażenia: \d+");
        private static readonly Color StrikeChip = new(0.11f, 0.17f, 0.42f);
        private static readonly Color DamageChip = new(0.45f, 0.03f, 0.03f);
        private static readonly string[] HotbarButtons =
        {
            "%StrideButton", "%StepButton", "%StrikeButton", "%InteractButton", "%ShieldButton",
            "%MedicineButton", "%EndTurnButton", "%TripButton", "%ShoveButton", "%DisarmButton"
        };

        public override void _Ready()
        {
            _grid = GetNode<BattleGridView>("%GridView");
            _strikeOption = GetNode<OptionButton>("%StrikeOption");
            _damageOption = GetNode<OptionButton>("%DamageTypeOption");
            _log = GetNode<RichTextLabel>("%LogText");
            _message = GetNode<Label>("%MessageLabel");

            BuildGmPanel();
            _picker = OptionPicker.AddTo(this);
            CharacterCore character = GameSession.CurrentCharacter();
            ClassStats classStats = GameSession.CharacterClass;
            if (character.Health.MaxHp == 0)
                character.InitializeHealth(classStats);
            _plan = GameSession.PendingPlan;
            GameSession.PendingPlan = null;
            if (_plan == null && character.Health.IsUnconscious)
                character.Health.FullRest();
            _levelBeforeFight = GameSession.Campaign?.PartyLevel ?? character.Level;
            Location location;
            if (_plan != null && GameSession.Campaign != null)
            {
                location = GameSession.Campaign.LocationFor(_plan);
                _encounter = GameSession.Campaign.BuildEncounter(_plan, location);
            }
            else
            {
                location = LocationGenerator.Generate(GameSession.WorldSeed, 0, 0, Biome.Forest);
                _encounter = GameSession.CreateEncounter(location, character, classStats);
            }

            _encounter.LogAdded += AddLog;
            _encounter.Start();
            _grid.Location = location;
            _grid.Encounter = _encounter;
            _grid.CellClicked += OnCellClicked;
            _grid.PreviewAt = SpellPreview;
            _encounter.CombatantsChanged += _grid.TrackUnits;

            GetNode<Button>("%StrideButton").Pressed += () => SetMode(Mode.Stride);
            GetNode<Button>("%StepButton").Pressed += () => SetMode(Mode.Step);
            GetNode<Button>("%StrikeButton").Pressed += () => SetMode(Mode.Strike);
            GetNode<Button>("%InteractButton").Pressed += OnInteract;
            GetNode<Button>("%ShieldButton").Pressed += () => Act(() => _encounter.RaiseShield());
            GetNode<Button>("%MedicineButton").Pressed += OnMedicine;
            GetNode<Button>("%SpellButton").Pressed += OnSpell;
            GetNode<Button>("%SpellListButton").Pressed += OnSpellList;
            GetNode<OptionButton>("%RankOption").ItemSelected += _ => { RebuildSpellChoices(); Refresh(); };
            GetNode<OptionButton>("%ActionsOption").ItemSelected += _ => Refresh();
            GetNode<OptionButton>("%ChoiceOption").ItemSelected += _ => Refresh();
            GetNode<Button>("%DismissFormButton").Pressed += () => Act(() => _encounter.DismissForm());
            GetNode<Button>("%TechniqueButton").Pressed += OnTechnique;
            GetNode<Button>("%TechniqueListButton").Pressed += OnTechniqueList;
            GetNode<OptionButton>("%TechniqueOption").ItemSelected += _ => { _mode = Mode.None; Refresh(); };
            GetNode<Button>("%TripButton").Pressed += () => SetMode(Mode.Trip);
            GetNode<Button>("%ShoveButton").Pressed += () => SetMode(Mode.Shove);
            GetNode<Button>("%DisarmButton").Pressed += () => SetMode(Mode.Disarm);
            GetNode<Button>("%GrappleButton").Pressed += () => SetMode(Mode.Grapple);
            GetNode<Button>("%EscapeButton").Pressed += () => Act(() => _encounter.Escape());
            GetNode<Button>("%CoverButton").Pressed += () => Act(() => _encounter.TakeCover());
            GetNode<Button>("%StandButton").Pressed += () => Act(() => _encounter.Stand());
            GetNode<Button>("%PotionButton").Pressed += OnUseItem;
            GetNode<Button>("%ItemListButton").Pressed += OnItemList;
            GetNode<OptionButton>("%PotionOption").ItemSelected += _ => { _mode = Mode.None; Refresh(); };
            GetNode<Button>("%SwapButton").Pressed += OnSwap;
            GetNode<OptionButton>("%SpellOption").ItemSelected += _ => { RebuildRanks(); Refresh(); };
            GetNode<Button>("%EndTurnButton").Pressed += OnEndTurn;
            GetNode<Button>("%BackButton").Pressed += () => GetTree().ChangeSceneToFile("res://scenes/MainMenu.tscn");
            GetNode<Button>("%LevelUpButton").Pressed += () =>
            {
                PartyTabs.SelectFirstPending();
                GetTree().ChangeSceneToFile("res://scenes/LevelUp.tscn");
            };
            GetNode<Button>("%ContinueButton").Pressed += OnContinue;
            _encounter.Finished += OnFinished;
            _strikeOption.ItemSelected += _ => OnStrikeChanged();
            _damageOption.ItemSelected += _ => Refresh();

            Refresh();
            RunEnemyTurns();
        }

        // Wyniki rzutów w kolorach, a początek tury jako nagłówek wpisu
        private void AddLog(string line)
        {
            string sound = Sound.ForLogLine(line);
            if (sound != null)
                Sound.Play(this, sound);

            string text = line.Replace("[", "[lb]");
            text = DegreePattern.Replace(text, match => match.Value.Contains("sukces")
                ? $"[color={UiPalette.Good}][b]{match.Value}[/b][/color]"
                : $"[color={UiPalette.Bad}][b]{match.Value}[/b][/color]");
            text = DamagePattern.Replace(text, "[b]$0[/b]");
            if (line.StartsWith("Tura:"))
                text = $"\n[color={UiPalette.Heading}][b]{text}[/b][/color]";
            _log.AppendText(text + "\n");
        }

        private void OnFinished()
        {
            CharacterCore character = GameSession.CurrentCharacter();
            bool won = _encounter.Winner == Tracefinder.Combat.Side.Party;
            if (_plan != null && GameSession.Campaign != null)
                FinishCampaignFight(won);
            else
                CharacterStorage.SaveIfAlreadyStored(character);

            GetNode<Button>("%LevelUpButton").Visible = won && (GameSession.Campaign != null
                ? PartyTabs.PendingInParty(GameSession.Campaign)
                : LevelUp.PendingChoices(character, GameSession.CharacterClass)) > 0;
        }

        // Porażki nie zapisujemy, żeby autozapis sprzed walki pozostał do wczytania
        private void FinishCampaignFight(bool won)
        {
            Button next = GetNode<Button>("%ContinueButton");
            next.Visible = true;
            if (!won)
                return;

            VictoryReward reward = GameSession.Campaign.ResolveVictory(_plan, _levelBeforeFight);
            foreach (CharacterCore member in GameSession.Campaign.Party)
            {
                if (member.Health.IsDead)
                    AddLog($"{member.Name} nie żyje. Kapłan w osadzie może przywrócić życie.");
            }
            string line = $"Łup: {UiText.Money(reward.Silver)}";
            if (reward.Potion != null)
                line += $" i {reward.Potion.Name}";
            AddLog(line + ".");
            if (reward.QuestText != null)
                AddLog(reward.QuestText);
            if (reward.LevelsGained > 0)
                AddLog($"Awans na poziom {GameSession.Campaign.PartyLevel}! Hero Point +{reward.LevelsGained}.");
            CampaignStorage.Save();
        }

        private void OnContinue()
        {
            bool won = _encounter.Winner == Tracefinder.Combat.Side.Party;
            if (!won || GameSession.Campaign.Completed && !GameSession.Campaign.Epilogue)
            {
                GameSession.EndingVictory = won;
                GetTree().ChangeSceneToFile("res://scenes/Ending.tscn");
                return;
            }
            GetTree().ChangeSceneToFile("res://scenes/Exploration.tscn");
        }

        // Pola podświetlone dla obecnej akcji, do testów interfejsu bez okna
        public Godot.Collections.Array<Vector2I> HighlightedCells()
        {
            Godot.Collections.Array<Vector2I> cells = new();
            foreach (GridPos pos in _grid.Highlighted)
                cells.Add(new Vector2I(pos.X, pos.Y));
            return cells;
        }

        public Vector2I GridSize()
        {
            return new Vector2I(_encounter.Grid.Width, _encounter.Grid.Height);
        }

        // Przywołane istoty i postacie pod wpływem stanów (np. dezorientacja) prowadzi gra
        private bool IsPlayerTurn => _encounter.Current != null && !_encounter.IsAutomatic(_encounter.Current);

        // Przeciwnicy działają sami, po jednej akcji, żeby gracz widział co się dzieje
        private async void RunEnemyTurns()
        {
            if (_enemyTurnRunning)
                return;
            _enemyTurnRunning = true;

            while (_encounter.Current != null && !IsPlayerTurn)
            {
                await ToSignal(GetTree().CreateTimer(EnemyActionDelaySeconds), SceneTreeTimer.SignalName.Timeout);
                // Następna akcja dopiero, gdy poprzednia skończy się na mapie
                for (int i = 0; i < 240 && IsInstanceValid(this) && IsInsideTree() && _grid.Busy; i++)
                    await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                if (!IsInstanceValid(this) || !IsInsideTree())
                    return;

                // GM mógł w tym czasie przejąć potwora
                if (IsPlayerTurn)
                    break;
                Combatant unit = _encounter.Current;
                if (unit != null && !EnemyAi.TakeAction(_encounter) && _encounter.Current == unit)
                    _encounter.EndTurn();
                Refresh();
            }

            _enemyTurnRunning = false;
            Refresh();
        }

        // Klawisze 1-9 i 0 odpowiadają miejscom na pasku akcji
        public override void _UnhandledKeyInput(InputEvent @event)
        {
            if (@event is not InputEventKey { Pressed: true, Echo: false } key)
                return;

            int slot = key.Keycode == Key.Key0 ? 9 : (int)(key.Keycode - Key.Key1);
            if (slot < 0 || slot >= HotbarButtons.Length)
                return;

            Button button = GetNode<Button>(HotbarButtons[slot]);
            if (button.Visible && !button.Disabled)
                button.EmitSignal(BaseButton.SignalName.Pressed);
        }

        private StrikeOption SelectedStrike()
        {
            Combatant unit = _encounter.Current;
            if (unit == null || unit.Strikes.Count == 0 || _strikeOption.Selected < 0 || _strikeOption.Selected >= unit.Strikes.Count)
                return null;
            return unit.Strikes[_strikeOption.Selected];
        }

        private WeaponDamageType? SelectedDamageType()
        {
            return _damageOption.Selected >= 0 ? (WeaponDamageType)_damageOption.GetItemId(_damageOption.Selected) : null;
        }

        private void SetMode(Mode mode)
        {
            _mode = _mode == mode ? Mode.None : mode;
            _message.Text = "";
            Refresh();
        }

        private void OnEndTurn()
        {
            if (!IsPlayerTurn)
                return;
            _encounter.EndTurn();
            _mode = Mode.None;
            _message.Text = "";
            Refresh();
            RunEnemyTurns();
        }

        private void OnInteract()
        {
            StrikeOption strike = SelectedStrike();
            if (strike?.Carried != null)
                Report(_encounter.Reload(strike.Carried));
            Refresh();
        }

        private void Act(System.Func<ActionResult> action)
        {
            Report(action());
            RebuildActionLists();
            Refresh();
        }

        private List<Combatant> MedicineTargets()
        {
            List<Combatant> targets = new();
            foreach (Combatant other in _encounter.Combatants)
            {
                if (_encounter.BattleMedicineRefusal(other) == null)
                    targets.Add(other);
            }
            return targets;
        }

        // Gdy opatrzyć można tylko siebie, wybór celu jest zbędny
        private void OnMedicine()
        {
            List<Combatant> targets = MedicineTargets();
            if (targets.Count == 1 && targets[0] == _encounter.Current)
                Act(() => _encounter.UseBattleMedicine());
            else
                SetMode(Mode.Medicine);
        }

        private void OnSwap()
        {
            OptionButton option = GetNode<OptionButton>("%SwapOption");
            if (option.Selected < 0 || _encounter.Current is not PlayerCombatant player)
                return;
            // Numery od SwapOffHand wzwyż oznaczają drugą rękę
            int id = option.GetItemId(option.Selected);
            CarriedWeapon weapon = player.Core.Inventory[id % SwapOffHand];
            Act(() => id < SwapOffHand ? _encounter.EquipWeapon(weapon) : _encounter.EquipOffHand(player.Core.OffHandWeapon == weapon ? null : weapon));
            RebuildStrikeOptions();
            Refresh();
        }

        private Spell SelectedSpell()
        {
            OptionButton option = GetNode<OptionButton>("%SpellOption");
            if (_encounter.Current is not PlayerCombatant || option.Selected < 0 || option.Selected >= _spells.Count)
                return null;
            return _spells[option.Selected];
        }

        private void RebuildRanks()
        {
            OptionButton ranks = GetNode<OptionButton>("%RankOption");
            ranks.Clear();
            Spell spell = SelectedSpell();
            if (spell == null || _encounter.Current is not PlayerCombatant player)
                return;
            foreach (int rank in _encounter.CastingRanks(player, spell))
                ranks.AddItem(RankText(player, spell, rank), rank);
            RebuildSpellChoices();
        }

        // Liczba akcji i wariant pokazują się tylko przy zaklęciach, które je mają
        private void RebuildSpellChoices()
        {
            OptionButton actions = GetNode<OptionButton>("%ActionsOption");
            OptionButton choices = GetNode<OptionButton>("%ChoiceOption");
            Spell spell = SelectedSpell();
            string chosen = SelectedChoice();
            actions.Clear();
            choices.Clear();
            if (spell != null && _encounter.Current is PlayerCombatant player)
            {
                for (int cost = spell.MinActions; cost <= spell.MaxActions && spell.MinActions != spell.MaxActions; cost++)
                    actions.AddItem($"Akcje: {cost}", cost);
                if (actions.ItemCount > 0)
                    actions.Select(actions.GetItemIndex(spell.Actions));
                foreach (OptionValue option in Spellcasting.ChoicesFor(player.Core, player.ClassStats, spell, SelectedRank()))
                {
                    choices.AddItem(option.Label ?? option.Value);
                    choices.SetItemMetadata(choices.ItemCount - 1, option.Value);
                    if (option.Value == chosen)
                        choices.Select(choices.ItemCount - 1);
                }
            }
            actions.Visible = actions.ItemCount > 0;
            choices.Visible = choices.ItemCount > 0;
        }

        private int SelectedRank()
        {
            OptionButton ranks = GetNode<OptionButton>("%RankOption");
            return ranks.Selected >= 0 ? ranks.GetItemId(ranks.Selected) : 1;
        }

        private int SelectedActions()
        {
            OptionButton actions = GetNode<OptionButton>("%ActionsOption");
            return actions.Selected >= 0 ? actions.GetItemId(actions.Selected) : SelectedSpell()?.Actions ?? 2;
        }

        private string SelectedChoice()
        {
            OptionButton choices = GetNode<OptionButton>("%ChoiceOption");
            return choices.Selected >= 0 ? choices.GetItemMetadata(choices.Selected).AsString() : null;
        }

        // Zaklęcia na siebie i wokół siebie działają od razu, pozostałe czekają na wskazanie pola
        private void OnSpell()
        {
            Spell spell = SelectedSpell();
            if (spell == null)
                return;
            if (Encounter.NeedsTarget(spell, SelectedRank(), SelectedActions()))
                SetMode(Mode.Spell);
            else
                Act(() => _encounter.CastSpell(spell, _encounter.Current, SelectedRank(), SelectedActions(), SelectedChoice()));
        }

        private void OnSpellList()
        {
            _picker.Open("Zaklęcia", _spells.ConvertAll(SpellText.EntryFor), id =>
            {
                GetNode<OptionButton>("%SpellOption").Select(_spells.FindIndex(s => s.Id == id));
                RebuildRanks();
                Refresh();
            });
        }

        // ---------- akcje z listy ----------

        private List<CombatAction> _techniques = new();
        // Każda jednostka pamięta swój ostatni wybór
        private Combatant _techniqueOwner;
        private readonly Dictionary<Combatant, string> _chosenTechnique = new();

        private CombatAction SelectedTechnique()
        {
            OptionButton option = GetNode<OptionButton>("%TechniqueOption");
            return option.Selected >= 0 && option.Selected < _techniques.Count ? _techniques[option.Selected] : null;
        }

        private static string GroupName(ActionGroup group) => group switch
        {
            ActionGroup.Class => "Klasa i featy",
            ActionGroup.Stance => "Postawa",
            ActionGroup.Skill => "Umiejętność",
            ActionGroup.Item => "Przedmiot",
            ActionGroup.Monster => "Zdolność potwora",
            _ => "Podstawowa"
        };

        // Najpierw akcje klasy, bo są najczęściej używane
        private void RebuildTechniques(Combatant unit)
        {
            if (_techniqueOwner != null && SelectedTechnique() is CombatAction last)
                _chosenTechnique[_techniqueOwner] = last.Name;
            _techniqueOwner = unit;
            string chosen = _chosenTechnique.GetValueOrDefault(unit);
            OptionButton option = GetNode<OptionButton>("%TechniqueOption");
            option.Clear();
            int Order(ActionGroup group) => group switch { ActionGroup.Class or ActionGroup.Monster => 0, ActionGroup.Stance => 1, ActionGroup.Skill => 2, _ => 3 };
            _techniques = System.Linq.Enumerable.ToList(System.Linq.Enumerable.OrderBy(_encounter.KnownActions(unit), a => Order(a.Group)));
            foreach (CombatAction action in _techniques)
                option.AddItem($"{action.Name} ({action.CostText})");
            int restored = _techniques.FindIndex(a => a.Name == chosen);
            if (restored >= 0)
                option.Select(restored);
        }

        // Akcje bez celu działają od razu, pozostałe czekają na wskazanie pola
        private void OnTechnique()
        {
            CombatAction action = SelectedTechnique();
            if (action == null || !IsPlayerTurn)
                return;
            if (action.Target != ActionTarget.None)
                SetMode(Mode.Technique);
            else
                UseTechnique(action, null);
        }

        private bool UseTechnique(CombatAction action, GridPos? point)
        {
            Combatant unit = _encounter.Current;
            bool used = Report(_encounter.UseAction(action, point, SelectedStrike()));
            if (used)
            {
                RebuildStrikeOptions();
                RebuildActionLists();
            }
            _mode = used ? Mode.None : _mode;
            Refresh();
            // Ready i Delay oddają turę
            if (_encounter.Current != unit)
                RunEnemyTurns();
            return used;
        }

        private void OnTechniqueList()
        {
            _picker.Open("Akcje", _techniques.ConvertAll(a => new PickEntry(a.Name, $"{a.Name} ({a.CostText})", $"{GroupName(a.Group)}. {Describe(a)}")), name =>
            {
                GetNode<OptionButton>("%TechniqueOption").Select(_techniques.FindIndex(a => a.Name == name));
                _mode = Mode.None;
                Refresh();
            });
        }

        private static string Describe(CombatAction action)
        {
            return action.Spell == null ? action.Summary : $"{action.Summary} {SpellText.Summary(action.Spell, action.SpellRank, action.Cost)}";
        }

        private void RefreshTechnique(Combatant unit)
        {
            GetNode<VBoxContainer>("%TechniqueBox").Visible = unit != null;
            CombatAction action = SelectedTechnique();
            if (unit == null || action == null)
                return;
            string refusal = _encounter.ActionUnavailable(action, SelectedStrike());
            GetNode<Label>("%TechniqueInfo").Text = refusal ?? Describe(action);
            SetButton("%TechniqueButton", refusal == null, _mode == Mode.Technique);
        }

        private IEnumerable<GridPos> SpellPreview(GridPos pos)
        {
            if (_mode == Mode.Item)
                return SelectedItem() is { Preview: not null } item && item.Refusal(pos) == null ? item.Preview(pos) : new List<GridPos>();
            // Duży stwór: miejsce, które zajmie po ruchu
            if (_mode is Mode.Stride or Mode.Step && _encounter.Current is { Width: > 1 } big && _grid.Highlighted.Contains(pos))
                return BattleGrid.Square(_encounter.AnchorFor(big, pos, _mode == Mode.Step), big.Width);
            if (_mode == Mode.Technique && SelectedTechnique()?.Name == "Energy Breath")
                return _encounter.BreathCells(pos);
            if (_mode == Mode.Technique && SelectedTechnique()?.Preview is { } preview)
                return preview(_encounter, pos);
            Spell spell = _mode == Mode.Spell ? SelectedSpell() : null;
            if (spell == null || _encounter.SpellPointRefusal(spell, pos, SelectedRank(), SelectedActions()) != null)
                return new List<GridPos>();
            return _encounter.SpellCells(spell, pos, SelectedRank(), SelectedActions());
        }

        private void RefreshSustained(PlayerCombatant player, bool canAct)
        {
            VBoxContainer list = GetNode<VBoxContainer>("%SustainList");
            foreach (Node child in list.GetChildren())
            {
                list.RemoveChild(child);
                child.QueueFree();
            }
            if (player == null)
                return;
            foreach (SustainedSpell sustained in _encounter.SustainableSpells(player))
            {
                SustainedSpell captured = sustained;
                Button button = new() { Text = $"Podtrzymaj: {sustained.Spell.Name}", Disabled = !canAct, ClipText = true };
                button.Pressed += () => Act(() => _encounter.Sustain(captured));
                list.AddChild(button);
            }
        }

        private static string RankText(PlayerCombatant player, Spell spell, int rank)
        {
            if (spell.IsCantrip)
                return "Sztuczka";
            if (spell.IsFocus)
                return $"Skupienie ({player.Core.FreeFocusPoints(player.ClassStats)})";
            bool font = player.Core.IsFontSpell(spell) && rank == SpellSlots.HighestRank(player.Level) && player.Core.FreeFontSlots(player.ClassStats) > 0;
            int free = font ? player.Core.FreeFontSlots(player.ClassStats) : player.Core.FreeSlots(rank);
            if (!font && Spellcasting.IsCurriculum(player.Core, player.ClassStats, spell))
                free += player.Core.FreeCurriculumSlots(player.ClassStats, rank);
            return $"Ranga {rank} ({free})";
        }

        // Listy mikstur, broni i zaklęć zależą od postaci w turze i zmieniają się po ich użyciu
        private void RebuildActionLists()
        {
            if (IsPlayerTurn && _encounter.Current is not PlayerCombatant)
                RebuildTechniques(_encounter.Current);
            // W turze przeciwnika listy zostają, żeby wybór zaklęcia i mikstury przetrwał do następnej tury
            if (_encounter.Current is not PlayerCombatant)
                return;

            OptionButton swap = GetNode<OptionButton>("%SwapOption");
            OptionButton spells = GetNode<OptionButton>("%SpellOption");
            string chosenSpell = SelectedSpell()?.Id;
            swap.Clear();
            spells.Clear();

            if (_encounter.Current is PlayerCombatant player)
            {
                RebuildItems(player);
                for (int i = 0; i < player.Core.Inventory.Count; i++)
                {
                    CarriedWeapon weapon = player.Core.Inventory[i];
                    if (weapon != player.Core.EquippedWeapon)
                        swap.AddItem(weapon.Name, i);
                    else if (player.DisarmedWeapon == weapon.Template)
                        swap.AddItem($"{weapon.Name} (zmiana chwytu)", i);
                    if (weapon == player.Core.OffHandWeapon)
                        swap.AddItem($"Odłóż z drugiej ręki: {weapon.Name}", i + SwapOffHand);
                    else if (player.Core.EquippedWeapon != null && player.Core.OffHandRefusal(weapon) == null)
                        swap.AddItem($"Druga ręka: {weapon.Name}", i + SwapOffHand);
                }
                RebuildTechniques(player);
                _spells = Spellcasting.Castable(player.Core, player.ClassStats);
                foreach (Spell spell in _spells)
                    spells.AddItem($"{spell.Name} ({SpellText.Rank(spell)})");
            }

            int restored = _spells.FindIndex(s => s.Id == chosenSpell);
            if (restored >= 0)
                spells.Select(restored);
            RebuildRanks();
        }

        private void OnStrikeChanged()
        {
            RebuildDamageOptions();
            Refresh();
        }

        private void OnCellClicked(GridPos pos)
        {
            if (GmClick(pos) || !IsPlayerTurn)
                return;

            switch (_mode)
            {
                case Mode.Stride:
                    if (Report(_encounter.Stride(_encounter.AnchorFor(_encounter.Current, pos))))
                        _mode = Mode.None;
                    break;
                case Mode.Step:
                    if (Report(_encounter.Step(_encounter.AnchorFor(_encounter.Current, pos, step: true))))
                        _mode = Mode.None;
                    break;
                case Mode.Strike:
                    Combatant target = _encounter.UnitAt(pos);
                    StrikeOption strike = SelectedStrike();
                    if (target == null)
                        _message.Text = "Na tym polu nie ma celu.";
                    else if (strike != null)
                        Report(_encounter.Strike(
                            target,
                            strike,
                            SelectedDamageType(),
                            GetNode<CheckBox>("%ViciousSwingCheck").ButtonPressed,
                            GetNode<CheckBox>("%HeroPointCheck").ButtonPressed));
                    break;
                case Mode.Spell:
                    if (SelectedSpell() is Spell chosen && GetNode<OptionButton>("%RankOption").ItemCount > 0
                        && Report(_encounter.CastSpellAt(chosen, pos, SelectedRank(), SelectedActions(), SelectedChoice())))
                    {
                        _mode = Mode.None;
                        RebuildActionLists();
                    }
                    break;
                case Mode.Technique:
                    if (SelectedTechnique() is CombatAction technique)
                        UseTechnique(technique, pos);
                    return;
                case Mode.Item:
                    UseSelectedItem(pos);
                    return;
                case Mode.Medicine:
                    Combatant patient = _encounter.PatientAt(pos);
                    if (patient == null)
                        _message.Text = "Na tym polu nie ma celu.";
                    else if (Report(_encounter.UseBattleMedicine(patient)))
                        _mode = Mode.None;
                    break;
                case Mode.Trip:
                case Mode.Shove:
                case Mode.Disarm:
                case Mode.Grapple:
                    Combatant maneuverTarget = _encounter.UnitAt(pos);
                    if (maneuverTarget == null)
                    {
                        _message.Text = "Na tym polu nie ma celu.";
                    }
                    else if (Report(UseManeuver(maneuverTarget)))
                    {
                        _mode = Mode.None;
                    }
                    break;
                default:
                    _message.Text = "Najpierw wybierz akcję.";
                    break;
            }
            Refresh();
        }

        private ManeuverType SelectedManeuver()
        {
            return _mode switch
            {
                Mode.Trip => ManeuverType.Trip,
                Mode.Shove => ManeuverType.Shove,
                Mode.Grapple => ManeuverType.Grapple,
                _ => ManeuverType.Disarm
            };
        }

        private ActionResult UseManeuver(Combatant target)
        {
            return SelectedManeuver() switch
            {
                ManeuverType.Trip => _encounter.Trip(target),
                ManeuverType.Shove => _encounter.Shove(target),
                ManeuverType.Grapple => _encounter.Grapple(target),
                _ => _encounter.Disarm(target)
            };
        }

        private bool Report(ActionResult result)
        {
            _message.Text = result.Success ? "" : result.Message;
            return result.Success;
        }

        private void RebuildStrikeOptions()
        {
            _strikeOption.Clear();
            _damageOption.Clear();
            Combatant unit = _encounter.Current;
            if (unit == null)
                return;
            foreach (StrikeOption strike in unit.Strikes)
                _strikeOption.AddItem(strike.Name);
            RebuildDamageOptions();
        }

        private void RebuildDamageOptions()
        {
            _damageOption.Clear();
            StrikeOption strike = SelectedStrike();
            if (strike == null)
                return;

            foreach (WeaponDamageType type in strike.Weapon.PossibleDamageTypes())
            {
                bool usable = strike.Carried == null || strike.Carried.CanStrikeWith(type);
                if (usable)
                    _damageOption.AddItem(Encounter.DamageTypeName(type), (int)type);
            }
        }

        private void Refresh()
        {
            Combatant unit = _encounter.Current;
            // Zmiana liczby ataków oznacza wytrącenie broni, więc listy trzeba odświeżyć także w tej samej turze.
            bool disarmChanged = unit != null && _shownDisarmed != unit.DisarmedWeapon;
            if (unit != _shownUnit || (unit != null && _strikeOption.ItemCount != unit.Strikes.Count) || disarmChanged)
            {
                _shownUnit = unit;
                _shownDisarmed = unit?.DisarmedWeapon;
                RebuildStrikeOptions();
                RebuildActionLists();
            }

            GetNode<Label>("%RoundLabel").Text = $"Runda {_encounter.Round}";
            FillInitiative();
            FillGmUnits();

            bool active = unit != null;
            GetNode<Label>("%ActiveName").Text = active ? unit.Name : FinishedText();
            GetNode<Label>("%ActiveStats").Text = active
                ? $"HP {unit.Health.CurrentHp}/{unit.Health.MaxHp}, AC {unit.ArmorClass}, szybkość {unit.SpeedFeet} stóp{StateText(unit)}"
                : _encounter.ExperienceAwarded > 0 ? $"Zdobyte doświadczenie: {_encounter.ExperienceAwarded} XP" : "";
            GetNode<Label>("%ActionsLabel").Text = active ? UiText.Pips(unit.Actions.MainActions, ActionTracker.MaxMainAction) : "";

            StrikeOption strike = SelectedStrike();
            GetNode<Label>("%StrikeInfo").Text = strike == null ? "" : StrikeInfo(unit, strike);
            FillStrikeChips(unit, strike);

            bool playerTurn = IsPlayerTurn;
            bool canAct = playerTurn && unit.Actions.CanUseMainAction(1);
            bool prone = active && unit.IsProne;
            if (!playerTurn)
                _mode = Mode.None;
            // Tryb, którego przycisku nie da się teraz użyć, nie może zostać podświetlony.
            // Powalenie blokuje tylko ruch; atak i manewry wciąż kosztują akcję i są dozwolone.
            bool held = active && unit.IsHeld;
            bool restrained = active && unit.IsRestrained;
            bool stuck = active && (prone || unit.CannotMove);
            bool canMove = playerTurn && unit.Actions.CanMove;
            bool canStrike = playerTurn && unit.Actions.CanStrike;
            bool canStep = playerTurn && unit.Actions.CanStep;
            if ((!canAct && !(canMove && _mode is Mode.Stride) && !(canStep && _mode is Mode.Step) && _mode != Mode.Technique && !(canStrike && _mode is Mode.Strike)) || (stuck && _mode is Mode.Stride or Mode.Step) || restrained)
                _mode = Mode.None;
            if (_mode == Mode.Strike)
            {
                bool swing = GetNode<CheckBox>("%ViciousSwingCheck").ButtonPressed;
                if (strike == null || (swing ? !unit.Actions.CanUseMainAction(2) : !canStrike))
                    _mode = Mode.None;
            }
            if (_mode == Mode.Technique && (SelectedTechnique() is not CombatAction chosen || _encounter.ActionUnavailable(chosen, strike) != null))
                _mode = Mode.None;
            if (_mode == Mode.Spell)
            {
                Spell spell = SelectedSpell();
                if (spell == null || !unit.Actions.CanUseMainAction(_encounter.SpellCost(spell, SelectedActions())) || GetNode<OptionButton>("%RankOption").ItemCount == 0)
                    _mode = Mode.None;
            }
            // Powalona postać nie może iść ani zrobić kroku, dopóki nie wstanie.
            SetButton("%StrideButton", canMove && !stuck, _mode == Mode.Stride);
            SetButton("%StepButton", canStep && !stuck, _mode == Mode.Step);
            SetButton("%StrikeButton", canStrike && !restrained && strike != null, _mode == Mode.Strike);
            SetButton("%GrappleButton", canAct && !restrained, _mode == Mode.Grapple);
            Button escape = GetNode<Button>("%EscapeButton");
            bool snared = active && unit.CannotMove && System.Linq.Enumerable.Any(unit.Effects, e => e.Escapable);
            escape.Visible = playerTurn && (held || snared);
            escape.Disabled = !canAct || (active && unit.EscapeBlocked);
            GetNode<Button>("%CoverButton").Disabled = !playerTurn || _encounter.TakeCoverRefusal() != null;
            SetButton("%TripButton", canAct && !restrained, _mode == Mode.Trip);
            SetButton("%ShoveButton", canAct && !restrained, _mode == Mode.Shove);
            SetButton("%DisarmButton", canAct && !restrained, _mode == Mode.Disarm);
            Button stand = GetNode<Button>("%StandButton");
            stand.Visible = playerTurn && prone;
            stand.Disabled = !canAct || held;
            stand.Modulate = new Color(1, 1, 1);
            GetNode<Button>("%EndTurnButton").Disabled = !playerTurn;

            Button interact = GetNode<Button>("%InteractButton");
            interact.Visible = strike?.Carried != null && !strike.Carried.IsLoaded;
            interact.Disabled = !playerTurn || (strike?.Carried != null && !unit.Actions.CanUseMainAction(strike.Carried.ActionsToReady));

            RefreshClassActions(unit, playerTurn, canAct);

            _strikeOption.Disabled = !playerTurn;
            _damageOption.Disabled = !playerTurn;

            UpdateHighlights(unit, strike);
            _grid.QueueRedraw();
        }

        // Paski z premiami ataku jak na arkuszu: kolejne ataki z karą MAP i obrażenia
        private void FillStrikeChips(Combatant unit, StrikeOption strike)
        {
            HFlowContainer chips = GetNode<HFlowContainer>("%StrikeChips");
            foreach (Node child in chips.GetChildren())
            {
                chips.RemoveChild(child);
                child.QueueFree();
            }
            if (strike == null || unit == null)
                return;

            int attack = unit.AttackBonus(strike, false);
            int second = Encounter.PenaltyFor(unit, null, strike.Weapon.HasTrait<AgileTrait>(), 1);
            int third = Encounter.PenaltyFor(unit, null, strike.Weapon.HasTrait<AgileTrait>(), 2);
            AddChip(chips, $"Strike {UiText.Signed(attack)}", StrikeChip);
            AddChip(chips, $"{UiText.Signed(attack + second)} (MAP {second})", StrikeChip);
            AddChip(chips, $"{UiText.Signed(attack + third)} (MAP {third})", StrikeChip);
            AddChip(chips, UiText.DamageText(strike.Weapon, unit.DamageBonus(strike, false), strike.FixedDice ? 0 : strike.RuneSource?.EffectiveStriking ?? 0) + (strike.EnergyType != null ? $" ({DamageTypes.DisplayName(strike.EnergyType)})" : ""), DamageChip);
        }

        private static void AddChip(HFlowContainer chips, string text, Color color)
        {
            StyleBoxFlat style = new() { BgColor = color, ContentMarginLeft = 6, ContentMarginRight = 6, ContentMarginTop = 1, ContentMarginBottom = 1 };
            style.SetCornerRadiusAll(2);
            PanelContainer chip = new();
            chip.AddThemeStyleboxOverride("panel", style);
            Label label = new() { Text = text };
            label.AddThemeColorOverride("font_color", new Color(0.96f, 0.95f, 0.9f));
            label.AddThemeFontSizeOverride("font_size", 19);
            chip.AddChild(label);
            chips.AddChild(chip);
        }

        private void RefreshClassActions(Combatant unit, bool playerTurn, bool canAct)
        {
            PlayerCombatant player = playerTurn ? unit as PlayerCombatant : null;

            CheckBox swing = GetNode<CheckBox>("%ViciousSwingCheck");
            swing.Visible = player?.HasViciousSwing ?? false;
            swing.Disabled = player == null || !player.Actions.CanUseMainAction(2);
            if (swing.Disabled)
                swing.SetPressedNoSignal(false);

            CheckBox hero = GetNode<CheckBox>("%HeroPointCheck");
            hero.Visible = player != null && player.Health.HeroPoints > 0;
            if (!hero.Visible)
                hero.SetPressedNoSignal(false);

            Button shield = GetNode<Button>("%ShieldButton");
            shield.Visible = player?.HasShield ?? false;
            SetButton("%ShieldButton", canAct && player != null && !player.ShieldRaised, false);

            Button medicine = GetNode<Button>("%MedicineButton");
            medicine.Visible = player != null && player.Core.HasFeat(FeatList.BattleMedicine);
            SetButton("%MedicineButton", canAct && medicine.Visible && MedicineTargets().Count > 0, _mode == Mode.Medicine);

            OptionButton swap = GetNode<OptionButton>("%SwapOption");
            GetNode<HBoxContainer>("%SwapRow").Visible = player != null && swap.ItemCount > 0;
            GetNode<Button>("%SwapButton").Disabled = !canAct;

            RefreshItems(player);

            OptionButton spells = GetNode<OptionButton>("%SpellOption");
            GetNode<VBoxContainer>("%SpellBox").Visible = player != null && spells.ItemCount > 0;
            Spell spell = SelectedSpell();
            OptionButton ranks = GetNode<OptionButton>("%RankOption");
            RefreshSustained(player, canAct);
            RefreshTechnique(playerTurn ? unit : null);
            bool transformed = player?.Form != null;
            GetNode<Button>("%DismissFormButton").Visible = transformed;
            GetNode<Button>("%DismissFormButton").Disabled = !canAct;
            GetNode<Label>("%SpellInfo").Text = spell == null || player == null
                ? ""
                : $"DC {player.SpellDc}, atak {UiText.Signed(player.SpellAttack)}, {SpellText.Summary(spell, SelectedRank(), SelectedActions(), SelectedChoice())}";
            SetButton("%SpellButton", spell != null && !transformed && playerTurn && unit.Actions.CanUseMainAction(_encounter.SpellCost(spell, SelectedActions())) && ranks.ItemCount > 0, _mode == Mode.Spell);
        }

        private void SetButton(string path, bool enabled, bool pressedLook)
        {
            Button button = GetNode<Button>(path);
            button.Disabled = !enabled;
            button.Modulate = pressedLook && enabled ? new Color(1.5f, 1.25f, 0.7f) : new Color(1, 1, 1);
        }

        private string FinishedText()
        {
            return _encounter.Winner == Tracefinder.Combat.Side.Party ? "Zwycięstwo" : "Porażka";
        }

        // Stany jednostki dopisane do etykiety informacji; "furia" tylko dla potworów z tą zdolnością.
        private static string StateText(Combatant unit)
        {
            List<string> states = new();
            if (unit.IsProne)
                states.Add("leży");
            if (unit.IsHeld)
                states.Add($"{(unit.SwallowedBy != null ? "połknięcie" : unit.IsRestrained ? "restrained" : "grabbed")} ({unit.Holder.Name})");
            if (unit.Swallowed.Count > 0)
                states.Add($"w środku: {string.Join(", ", unit.Swallowed.Select(s => s.Name))}");
            if (unit.Held != null)
                states.Add($"trzyma: {unit.Held.Name}");
            if (unit.TakingCover)
                states.Add("kryje się");
            if (unit.DisarmedWeaponDropped)
                states.Add("broń wytrącona");
            else if (unit.DisarmedWeapon != null)
                states.Add("broń nadwyrężona (-2)");
            if (unit is MonsterCombatant monster && monster.IsEnraged)
                states.Add("furia");
            if (unit.HiddenFrom.Count > 0)
                states.Add($"ukrycie przed: {string.Join(", ", System.Linq.Enumerable.Select(unit.HiddenFrom.Keys, c => c.Name))}");
            if (unit.Memory.Prey is { IsOut: false } prey)
                states.Add($"zdobycz: {string.Join(", ", System.Linq.Enumerable.Select(System.Linq.Enumerable.Prepend(unit.Memory.MorePrey, prey), p => p.Name))}");
            if (unit.Memory.StratagemTarget != null)
                states.Add($"plan ataku: {unit.Memory.StratagemTarget.Name} ({unit.Memory.StratagemRoll})");
            if (unit.Memory.AidTarget != null)
                states.Add($"pomoc dla: {unit.Memory.AidTarget.Name}");
            if (unit.Memory.ReadiedStrike != null)
                states.Add("czeka z ciosem");
            if (unit.TemporaryHp > 0)
                states.Add($"tymczasowe HP {unit.TemporaryHp}");
            foreach (Condition condition in System.Enum.GetValues<Condition>())
            {
                int value = unit.ConditionValue(condition);
                if (value > 0)
                    states.Add(Conditions.DisplayName(condition) + (Conditions.HasValue(condition) ? $" {value}" : ""));
            }
            foreach (PersistentDamage persistent in unit.Persistent.Values)
                states.Add($"obrażenia ciągłe ({DamageTypes.DisplayName(persistent.Type)})");
            foreach (Affliction affliction in unit.Afflictions)
                states.Add($"{affliction.Name}, etap {affliction.Stage}");
            foreach (ActiveEffect effect in unit.Effects)
                states.Add($"{effect.Name} ({effect.DurationText})");
            return states.Count == 0 ? "" : $"\nStany: {string.Join(", ", states)}";
        }

        private string StrikeInfo(Combatant unit, StrikeOption strike)
        {
            int map = Encounter.PenaltyFor(unit, null, strike.Weapon.HasTrait<AgileTrait>(), unit.Actions.AttacksThisTurn);
            int attack = unit.AttackBonus(strike, false);
            string damage = UiText.DamageText(strike.Weapon, unit.DamageBonus(strike, false), strike.FixedDice ? 0 : strike.RuneSource?.EffectiveStriking ?? 0);
            if (strike.Carried != null && !strike.Carried.IsLoaded)
                return "Broń trzeba przygotować.";
            string traits = UiText.TraitList(strike.Weapon);
            string text = $"Atak {UiText.Signed(attack + map)} (MAP {map}), obrażenia {damage}";
            return traits.Length > 0 ? $"{text}\n{traits}" : text;
        }

        private void UpdateHighlights(Combatant unit, StrikeOption strike)
        {
            HashSet<GridPos> cells = _grid.Highlighted;
            cells.Clear();
            if (unit == null)
                return;

            switch (_mode)
            {
                case Mode.Stride:
                    foreach (GridPos pos in _encounter.StrideTargets().Keys)
                        cells.UnionWith(BattleGrid.Square(pos, unit.Width));
                    break;
                case Mode.Step:
                    foreach (GridPos pos in _encounter.StepTargets())
                        cells.UnionWith(BattleGrid.Square(pos, unit.Width));
                    break;
                case Mode.Strike:
                    if (strike == null)
                        break;
                    foreach (Combatant other in _encounter.Combatants)
                    {
                        if (_encounter.CanAttack(unit, other) && _encounter.StrikeReach(unit, other, strike).Refusal == null)
                            cells.UnionWith(other.Cells);
                    }
                    break;
                case Mode.Spell:
                    Spell spell = SelectedSpell();
                    if (spell == null)
                        break;
                    if (Encounter.TargetsPoint(spell, SelectedRank(), SelectedActions()))
                    {
                        foreach (GridPos pos in _encounter.Grid.AllCells())
                        {
                            if (_encounter.SpellPointRefusal(spell, pos, SelectedRank(), SelectedActions()) == null)
                                cells.Add(pos);
                        }
                        break;
                    }
                    foreach (Combatant other in _encounter.Combatants)
                    {
                        if (_encounter.SpellTargetRefusal(spell, other, SelectedRank(), SelectedActions()) == null)
                            cells.UnionWith(other.Cells);
                    }
                    break;
                case Mode.Technique:
                    if (SelectedTechnique() is CombatAction technique)
                        cells.UnionWith(_encounter.ActionCells(technique, strike));
                    break;
                case Mode.Item:
                    if (SelectedItem() is { Refusal: not null } item)
                        cells.UnionWith(System.Linq.Enumerable.Where(_encounter.Grid.AllCells(), p => item.Refusal(p) == null));
                    break;
                case Mode.Medicine:
                    foreach (Combatant other in MedicineTargets())
                        cells.UnionWith(other.Cells);
                    break;
                case Mode.Trip:
                case Mode.Shove:
                case Mode.Disarm:
                case Mode.Grapple:
                    ManeuverType type = SelectedManeuver();
                    foreach (Combatant other in _encounter.Combatants)
                    {
                        if (other.Side != unit.Side && !other.IsOut && _encounter.ManeuverRefusal(type, other) == null)
                            cells.UnionWith(other.Cells);
                    }
                    break;
            }
        }

        private void FillInitiative()
        {
            HFlowContainer list = GetNode<HFlowContainer>("%InitiativeList");
            foreach (Node child in list.GetChildren())
            {
                list.RemoveChild(child);
                child.QueueFree();
            }

            // Kolejka w jednym rzędzie; przy tłumie zostają same portrety z paskiem życia
            bool compact = _encounter.Combatants.Count > 6;
            foreach (Combatant combatant in _encounter.Combatants)
            {
                bool current = combatant == _encounter.Current;
                string state = combatant.Health.IsDead ? "martwy" : combatant.IsOut ? "nieprzytomny" : $"{combatant.Health.CurrentHp}/{combatant.Health.MaxHp}";
                Color side = combatant.Side == Tracefinder.Combat.Side.Party ? new Color("6fae5a") : new Color("c8503c");
                StyleBoxFlat frame = new() { BgColor = new Color("212842"), BorderColor = current ? UiPalette.Accent : side };
                frame.SetBorderWidthAll(3);
                frame.SetContentMarginAll(4);
                PanelContainer card = new()
                {
                    TooltipText = $"{combatant.Name}, inicjatywa {combatant.Initiative}, {state}\n" + (combatant is MonsterCombatant creature ? UiText.MonsterInfo(creature.Statblock) : "") + StateText(combatant).Trim(),
                    MouseFilter = MouseFilterEnum.Stop,
                    Modulate = combatant.IsOut ? new Color(0.55f, 0.55f, 0.6f) : new Color(1, 1, 1)
                };
                card.AddThemeStyleboxOverride("panel", frame);
                HBoxContainer row = new() { MouseFilter = MouseFilterEnum.Ignore };
                card.AddChild(row);
                VBoxContainer face = new() { MouseFilter = MouseFilterEnum.Ignore };
                face.AddThemeConstantOverride("separation", 2);
                row.AddChild(face);
                face.AddChild(new TextureRect
                {
                    Texture = SpriteArt.Portrait(Looks.Of(combatant)),
                    TextureFilter = TextureFilterEnum.Nearest,
                    CustomMinimumSize = new Vector2(48, 48),
                    ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                    StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                    MouseFilter = MouseFilterEnum.Ignore
                });
                face.AddChild(new ProgressBar
                {
                    MaxValue = System.Math.Max(combatant.Health.MaxHp, 1),
                    Value = combatant.Health.CurrentHp,
                    ShowPercentage = false,
                    CustomMinimumSize = new Vector2(48, 9),
                    MouseFilter = MouseFilterEnum.Ignore
                });
                if (!compact)
                {
                    Label name = new() { Text = $"{combatant.Name}\n{state}", VerticalAlignment = VerticalAlignment.Center };
                    name.AddThemeColorOverride("font_color", current ? UiPalette.Accent : UiPalette.Text);
                    row.AddChild(name);
                }
                list.AddChild(card);
            }
        }
    }
}
