using System.Collections.Generic;
using System.Text.RegularExpressions;
using Godot;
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
            Grapple
        }

        private Encounter _encounter;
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

        private const double EnemyActionDelaySeconds = 0.45;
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

            GetNode<Button>("%StrideButton").Pressed += () => SetMode(Mode.Stride);
            GetNode<Button>("%StepButton").Pressed += () => SetMode(Mode.Step);
            GetNode<Button>("%StrikeButton").Pressed += () => SetMode(Mode.Strike);
            GetNode<Button>("%InteractButton").Pressed += OnInteract;
            GetNode<Button>("%ShieldButton").Pressed += () => Act(() => _encounter.RaiseShield());
            GetNode<Button>("%MedicineButton").Pressed += OnMedicine;
            GetNode<Button>("%SpellButton").Pressed += () => SetMode(Mode.Spell);
            GetNode<Button>("%TripButton").Pressed += () => SetMode(Mode.Trip);
            GetNode<Button>("%ShoveButton").Pressed += () => SetMode(Mode.Shove);
            GetNode<Button>("%DisarmButton").Pressed += () => SetMode(Mode.Disarm);
            GetNode<Button>("%GrappleButton").Pressed += () => SetMode(Mode.Grapple);
            GetNode<Button>("%EscapeButton").Pressed += () => Act(() => _encounter.Escape());
            GetNode<Button>("%CoverButton").Pressed += () => Act(() => _encounter.TakeCover());
            GetNode<Button>("%StandButton").Pressed += () => Act(() => _encounter.Stand());
            GetNode<Button>("%PotionButton").Pressed += OnDrink;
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
                ? $"[color=#1b6e2e][b]{match.Value}[/b][/color]"
                : $"[color=#8a1010][b]{match.Value}[/b][/color]");
            text = DamagePattern.Replace(text, "[b]$0[/b]");
            if (line.StartsWith("Tura:"))
                text = $"\n[color=#5e0000][b]{text}[/b][/color]";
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
            if (reward.LevelsGained > 0)
                AddLog($"Awans na poziom {GameSession.Campaign.PartyLevel}! Hero Point +{reward.LevelsGained}.");
            CampaignStorage.Save();
        }

        private void OnContinue()
        {
            bool won = _encounter.Winner == Tracefinder.Combat.Side.Party;
            if (!won || GameSession.Campaign.Completed)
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

        private bool IsPlayerTurn => _encounter.Current?.Side == Tracefinder.Combat.Side.Party;

        // Przeciwnicy działają sami, po jednej akcji, żeby gracz widział co się dzieje
        private async void RunEnemyTurns()
        {
            if (_enemyTurnRunning)
                return;
            _enemyTurnRunning = true;

            while (_encounter.Current?.Side == Tracefinder.Combat.Side.Enemies)
            {
                await ToSignal(GetTree().CreateTimer(EnemyActionDelaySeconds), SceneTreeTimer.SignalName.Timeout);
                if (!IsInstanceValid(this) || !IsInsideTree())
                    return;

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

        private void OnDrink()
        {
            OptionButton option = GetNode<OptionButton>("%PotionOption");
            if (option.Selected >= 0)
                Act(() => _encounter.DrinkPotion(ShopCatalog.Potions[option.GetItemId(option.Selected)]));
        }

        private void OnSwap()
        {
            OptionButton option = GetNode<OptionButton>("%SwapOption");
            if (option.Selected < 0 || _encounter.Current is not PlayerCombatant player)
                return;
            Act(() => _encounter.EquipWeapon(player.Core.Inventory[option.GetItemId(option.Selected)]));
            RebuildStrikeOptions();
            Refresh();
        }

        private Spell SelectedSpell()
        {
            OptionButton option = GetNode<OptionButton>("%SpellOption");
            if (_encounter.Current is not PlayerCombatant player || option.Selected < 0)
                return null;
            return SpellList.For(player.ClassStats)[option.Selected];
        }

        private void RebuildRanks()
        {
            OptionButton ranks = GetNode<OptionButton>("%RankOption");
            ranks.Clear();
            Spell spell = SelectedSpell();
            if (spell == null || _encounter.Current is not PlayerCombatant player)
                return;
            foreach (int rank in player.Core.CastingRanks(spell, player.ClassStats))
                ranks.AddItem(RankText(player, spell, rank), rank);
        }

        private static string RankText(PlayerCombatant player, Spell spell, int rank)
        {
            if (spell.IsCantrip)
                return "Sztuczka";
            bool font = spell.Name == SpellList.Heal.Name && rank == SpellSlots.HighestRank(player.Level) && player.Core.FreeFontSlots(player.ClassStats) > 0;
            int free = font ? player.Core.FreeFontSlots(player.ClassStats) : player.Core.FreeSlots(rank);
            return $"Ranga {rank} ({free})";
        }

        // Listy mikstur, broni i zaklęć zależą od postaci w turze i zmieniają się po ich użyciu
        private void RebuildActionLists()
        {
            // W turze przeciwnika listy zostają, żeby wybór zaklęcia i mikstury przetrwał do następnej tury
            if (_encounter.Current is not PlayerCombatant)
                return;

            OptionButton potions = GetNode<OptionButton>("%PotionOption");
            OptionButton swap = GetNode<OptionButton>("%SwapOption");
            OptionButton spells = GetNode<OptionButton>("%SpellOption");
            int chosenPotion = potions.Selected;
            int chosenSpell = spells.Selected;
            potions.Clear();
            swap.Clear();
            spells.Clear();

            if (_encounter.Current is PlayerCombatant player)
            {
                for (int i = 0; i < ShopCatalog.Potions.Count; i++)
                {
                    int count = player.Core.Potions.GetValueOrDefault(ShopCatalog.Potions[i].Name);
                    if (count > 0)
                        potions.AddItem($"{ShopCatalog.Potions[i].Name} x{count}", i);
                }
                for (int i = 0; i < player.Core.Inventory.Count; i++)
                {
                    CarriedWeapon weapon = player.Core.Inventory[i];
                    if (weapon != player.Core.EquippedWeapon)
                        swap.AddItem(weapon.Name, i);
                    else if (player.DisarmedWeapon == weapon.Template)
                        swap.AddItem($"{weapon.Name} (zmiana chwytu)", i);
                }
                foreach (Spell spell in SpellList.For(player.ClassStats))
                    spells.AddItem(spell.Name);
            }

            if (chosenPotion >= 0 && chosenPotion < potions.ItemCount)
                potions.Select(chosenPotion);
            if (chosenSpell >= 0 && chosenSpell < spells.ItemCount)
                spells.Select(chosenSpell);
            RebuildRanks();
        }

        private void OnStrikeChanged()
        {
            RebuildDamageOptions();
            Refresh();
        }

        private void OnCellClicked(GridPos pos)
        {
            if (!IsPlayerTurn)
                return;

            switch (_mode)
            {
                case Mode.Stride:
                    if (Report(_encounter.Stride(pos)))
                        _mode = Mode.None;
                    break;
                case Mode.Step:
                    if (Report(_encounter.Step(pos)))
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
                    // Heal może ocucić leżącego sojusznika, inne zaklęcia celują w stojących
                    Combatant spellTarget = SelectedSpell()?.Effect == SpellEffect.Heal ? _encounter.PatientAt(pos) : _encounter.UnitAt(pos);
                    OptionButton ranks = GetNode<OptionButton>("%RankOption");
                    if (spellTarget == null)
                    {
                        _message.Text = "Na tym polu nie ma celu.";
                    }
                    else if (SelectedSpell() != null && ranks.Selected >= 0 && Report(_encounter.CastSpell(SelectedSpell(), spellTarget, ranks.GetItemId(ranks.Selected))))
                    {
                        _mode = Mode.None;
                        RebuildRanks();
                    }
                    break;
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
            bool stuck = prone || held;
            if (!canAct || (stuck && _mode is Mode.Stride or Mode.Step) || restrained)
                _mode = Mode.None;
            if (_mode == Mode.Strike)
            {
                bool swing = GetNode<CheckBox>("%ViciousSwingCheck").ButtonPressed;
                if (strike == null || !unit.Actions.CanUseMainAction(swing ? 2 : 1))
                    _mode = Mode.None;
            }
            if (_mode == Mode.Spell)
            {
                Spell spell = SelectedSpell();
                if (spell == null || !unit.Actions.CanUseMainAction(spell.Actions) || GetNode<OptionButton>("%RankOption").ItemCount == 0)
                    _mode = Mode.None;
            }
            // Powalona postać nie może iść ani zrobić kroku, dopóki nie wstanie.
            SetButton("%StrideButton", canAct && !stuck, _mode == Mode.Stride);
            SetButton("%StepButton", canAct && !stuck, _mode == Mode.Step);
            SetButton("%StrikeButton", canAct && !restrained && strike != null, _mode == Mode.Strike);
            SetButton("%GrappleButton", canAct && !restrained, _mode == Mode.Grapple);
            Button escape = GetNode<Button>("%EscapeButton");
            escape.Visible = playerTurn && held;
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
            int second = AttackRules.MultipleAttackPenalty(1, strike.Weapon);
            int third = AttackRules.MultipleAttackPenalty(2, strike.Weapon);
            AddChip(chips, $"Strike {UiText.Signed(attack)}", StrikeChip);
            AddChip(chips, $"{UiText.Signed(attack + second)} (MAP {second})", StrikeChip);
            AddChip(chips, $"{UiText.Signed(attack + third)} (MAP {third})", StrikeChip);
            AddChip(chips, UiText.DamageText(strike.Weapon, unit.DamageBonus(strike, false), strike.Carried?.StrikingRune ?? 0), DamageChip);
        }

        private static void AddChip(HFlowContainer chips, string text, Color color)
        {
            StyleBoxFlat style = new() { BgColor = color, ContentMarginLeft = 6, ContentMarginRight = 6, ContentMarginTop = 1, ContentMarginBottom = 1 };
            style.SetCornerRadiusAll(2);
            PanelContainer chip = new();
            chip.AddThemeStyleboxOverride("panel", style);
            Label label = new() { Text = text };
            label.AddThemeColorOverride("font_color", new Color(0.96f, 0.95f, 0.9f));
            label.AddThemeFontSizeOverride("font_size", 13);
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

            OptionButton potions = GetNode<OptionButton>("%PotionOption");
            GetNode<HBoxContainer>("%PotionRow").Visible = player != null && potions.ItemCount > 0;
            GetNode<Button>("%PotionButton").Disabled = !canAct;

            OptionButton spells = GetNode<OptionButton>("%SpellOption");
            GetNode<VBoxContainer>("%SpellBox").Visible = player != null && spells.ItemCount > 0;
            Spell spell = SelectedSpell();
            OptionButton ranks = GetNode<OptionButton>("%RankOption");
            GetNode<Label>("%SpellInfo").Text = spell == null || player == null
                ? ""
                : $"{spell.Actions} akcje, {_encounter.SpellRange(spell)} stóp, DC {player.Core.ComputeSpellDc(player.ClassStats)}, atak {UiText.Signed(player.Core.ComputeSpellAttack(player.ClassStats))}. {spell.Summary}";
            SetButton("%SpellButton", spell != null && playerTurn && unit.Actions.CanUseMainAction(spell.Actions) && ranks.ItemCount > 0, _mode == Mode.Spell);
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
                states.Add($"{(unit.IsRestrained ? "restrained" : "grabbed")} ({unit.HeldBy.Name})");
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
            return states.Count == 0 ? "" : $"\nStany: {string.Join(", ", states)}";
        }

        private string StrikeInfo(Combatant unit, StrikeOption strike)
        {
            int map = AttackRules.MultipleAttackPenalty(unit.Actions.AttacksThisTurn, strike.Weapon);
            int attack = unit.AttackBonus(strike, false);
            string damage = UiText.DamageText(strike.Weapon, unit.DamageBonus(strike, false), strike.Carried?.StrikingRune ?? 0);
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
                        cells.Add(pos);
                    break;
                case Mode.Step:
                    foreach (GridPos pos in _encounter.StepTargets())
                        cells.Add(pos);
                    break;
                case Mode.Strike:
                    if (strike == null)
                        break;
                    foreach (Combatant other in _encounter.Combatants)
                    {
                        if (other.Side != unit.Side && !other.IsOut && _encounter.StrikeReach(unit, other, strike).Refusal == null)
                            cells.Add(other.Position);
                    }
                    break;
                case Mode.Spell:
                    Spell spell = SelectedSpell();
                    if (spell == null)
                        break;
                    foreach (Combatant other in _encounter.Combatants)
                    {
                        if (_encounter.SpellTargetRefusal(spell, other) == null)
                            cells.Add(other.Position);
                    }
                    break;
                case Mode.Medicine:
                    foreach (Combatant other in MedicineTargets())
                        cells.Add(other.Position);
                    break;
                case Mode.Trip:
                case Mode.Shove:
                case Mode.Disarm:
                case Mode.Grapple:
                    ManeuverType type = SelectedManeuver();
                    foreach (Combatant other in _encounter.Combatants)
                    {
                        if (other.Side != unit.Side && !other.IsOut && _encounter.ManeuverRefusal(type, other) == null)
                            cells.Add(other.Position);
                    }
                    break;
            }
        }

        private void FillInitiative()
        {
            VBoxContainer list = GetNode<VBoxContainer>("%InitiativeList");
            foreach (Node child in list.GetChildren())
            {
                list.RemoveChild(child);
                child.QueueFree();
            }

            // Drużyna z grupą wrogów to do ośmiu wierszy, więc wtedy każdy zajmuje jedną linię
            bool compact = _encounter.Combatants.Count > 5;
            list.AddThemeConstantOverride("separation", compact ? 0 : 4);
            foreach (Combatant combatant in _encounter.Combatants)
            {
                bool current = combatant == _encounter.Current;
                string state = combatant.Health.IsDead ? "martwy" : combatant.IsOut ? "nieprzytomny" : $"{combatant.Health.CurrentHp}/{combatant.Health.MaxHp}";
                Color color = combatant.IsOut ? new Color(0.5f, 0.5f, 0.52f) : current ? new Color(0.96f, 0.72f, 0.3f) : new Color(0.95f, 0.93f, 0.87f);

                HBoxContainer row = new();
                row.AddChild(new TextureRect
                {
                    Texture = MapArt.Token(combatant.Token),
                    CustomMinimumSize = compact ? new Vector2(24, 24) : new Vector2(38, 38),
                    ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                    StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                    Modulate = combatant.IsOut ? new Color(0.5f, 0.5f, 0.5f) : new Color(1, 1, 1)
                });
                Label name = new() { Text = compact ? $"{combatant.Name}  {state}" : $"{combatant.Name}\n{state}", SizeFlagsHorizontal = SizeFlags.ExpandFill, AutowrapMode = TextServer.AutowrapMode.WordSmart };
                name.AddThemeColorOverride("font_color", color);
                name.AddThemeFontSizeOverride("font_size", 14);
                row.AddChild(name);
                Label initiative = new() { Text = combatant.Initiative.ToString(), SizeFlagsVertical = SizeFlags.ShrinkCenter };
                initiative.AddThemeColorOverride("font_color", color);
                initiative.AddThemeFontSizeOverride("font_size", compact ? 15 : 20);
                row.AddChild(initiative);
                list.AddChild(row);
            }
        }
    }
}
