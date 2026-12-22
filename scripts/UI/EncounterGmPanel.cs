using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Tracefinder.Character;
using Tracefinder.Combat;
using Tracefinder.World;

namespace Tracefinder.UI
{
    // Panel GM-a na ekranie walki, chowany przyciskiem przy liczniku rund
    public partial class EncounterView
    {
        private VBoxContainer _gmBox;
        private PanelContainer _gmPanel;
        private OptionButton _gmUnit;
        private OptionButton _gmCondition;
        private OptionButton _gmAdjustment;
        private OptionButton _gmSide;
        private SpinBox _gmAmount;
        private Label _gmMessage;
        private Button _gmMove;
        private OptionButton _gmHazard;
        private CheckBox _gmHidden;
        private HazardData _gmPlacing;
        private List<Hazard> _gmHazards = new();
        private List<Combatant> _gmUnits = new();

        private void BuildGmPanel()
        {
            Button toggle = new() { Name = "GmToggle", Text = "GM", ToggleMode = true, FocusMode = FocusModeEnum.None, TooltipText = "Narzędzia GM-a: obrażenia, stany, posiłki i koniec walki" };
            GetNode<HBoxContainer>("Root/Sidebar/Tracker/Box/Head").AddChild(toggle);
            _gmPanel = new PanelContainer { Name = "GmPanel", Visible = false };
            VBoxContainer sidebar = GetNode<VBoxContainer>("Root/Sidebar");
            sidebar.AddChild(_gmPanel);
            sidebar.MoveChild(_gmPanel, 1);
            _gmBox = new VBoxContainer();
            _gmPanel.AddChild(_gmBox);
            toggle.Toggled += on =>
            {
                _gmPanel.Visible = on;
                _gmMove.ButtonPressed = false;
                _gmPlacing = null;
                _grid.ShowHidden = on;
                _grid.QueueRedraw();
                FillGmUnits();
            };

            _gmUnit = new OptionButton { Name = "GmUnit", ClipText = true, SizeFlagsHorizontal = SizeFlags.ExpandFill };
            _gmBox.AddChild(_gmUnit);
            HFlowContainer health = GmRow();
            _gmAmount = new SpinBox { Name = "GmAmount", MinValue = 1, MaxValue = 999, Value = 5 };
            health.AddChild(_gmAmount);
            GmButton(health, "GmHurt", "Zrań", () => GmAct(u => _encounter.GmHurt(u, (int)_gmAmount.Value)));
            GmButton(health, "GmHeal", "Ulecz", () => GmAct(u => _encounter.GmHeal(u, (int)_gmAmount.Value)));

            HFlowContainer conditions = GmRow();
            _gmCondition = new OptionButton { Name = "GmCondition" };
            foreach (Condition condition in Encounter.GmConditions)
                _gmCondition.AddItem($"{Conditions.DisplayName(condition)} ({condition})", (int)condition);
            conditions.AddChild(_gmCondition);
            GmButton(conditions, "GmSetCondition", "Nadaj", () => GmAct(u => _encounter.GmSetCondition(u, (Condition)_gmCondition.GetSelectedId(), Math.Min((int)_gmAmount.Value, 4))));
            GmButton(conditions, "GmClearCondition", "Zdejmij", () => GmAct(u => _encounter.GmSetCondition(u, (Condition)_gmCondition.GetSelectedId(), 0)));

            HFlowContainer place = GmRow();
            _gmMove = new Button { Name = "GmMove", Text = "Przesuń", ToggleMode = true, TooltipText = "Włącz, a potem kliknij pole na mapie" };
            place.AddChild(_gmMove);
            GmButton(place, "GmRemove", "Usuń z walki", () => GmAct(u => _encounter.GmRemove(u)));
            GmButton(place, "GmEndFight", "Zakończ wygraną", () => GmAct(_ => _encounter.GmEndFight()));

            HFlowContainer play = GmRow();
            CheckBox control = new() { Name = "GmPlaysMonsters", Text = "Potworami gra GM", ButtonPressed = GameSession.Campaign?.GmPlaysMonsters ?? false, TooltipText = "Tury potworów prowadzisz tymi samymi przyciskami co bohaterów. Reakcje dzieją się same." };
            control.Toggled += on =>
            {
                _encounter.GmPlaysMonsters = on;
                if (GameSession.Campaign != null)
                    GameSession.Campaign.GmPlaysMonsters = on;
                GmAct(_ => new ActionResult(true, on ? "Tury potworów prowadzi GM." : "Tury potworów prowadzi gra."));
            };
            play.AddChild(control);
            GmButton(play, "GmHandOver", "Dokończ turę za mnie", () => GmAct(_ => _encounter.GmHandOver()));
            GmButton(play, "GmAbilities", "Opisy zdolności...", ShowAbilities);

            HFlowContainer reinforcements = GmRow();
            _gmAdjustment = new OptionButton { Name = "GmAdjustment" };
            foreach ((string text, CreatureAdjustment _) in GameMasterControl.Adjustments)
                _gmAdjustment.AddItem(text);
            reinforcements.AddChild(_gmAdjustment);
            _gmSide = new OptionButton { Name = "GmSide" };
            _gmSide.AddItem("wróg");
            _gmSide.AddItem("sojusznik");
            reinforcements.AddChild(_gmSide);
            GmButton(reinforcements, "GmAdd", "Dodaj potwora...", () => _picker.Open("Monster Core", GameMasterControl.Bestiary(), name =>
            {
                Statblock statblock = MonsterList.ByName(name).Adjusted(GameMasterControl.Adjustments[_gmAdjustment.Selected].Item2);
                GmAct(_ => _encounter.GmAdd(statblock, _gmSide.Selected == 0 ? Tracefinder.Combat.Side.Enemies : Tracefinder.Combat.Side.Party));
            }));

            HFlowContainer hazards = GmRow();
            GmButton(hazards, "GmPlaceHazard", "Dodaj zagrożenie...", () => _picker.Open("Zagrożenia z GM Core", GameMasterControl.HazardEntries(false), name =>
            {
                _gmPlacing = HazardList.ByName(name);
                _gmMessage.Text = $"{name}: kliknij pole na mapie.";
            }));
            _gmHidden = new CheckBox { Name = "GmHidden", Text = "ukryte", ButtonPressed = true };
            hazards.AddChild(_gmHidden);
            _gmHazard = new OptionButton { Name = "GmHazard", ClipText = true, CustomMinimumSize = new Vector2(150, 0) };
            hazards.AddChild(_gmHazard);
            GmButton(hazards, "GmFireHazard", "Uruchom", () => HazardAct((h, u) => _encounter.GmFireHazard(h, u)));
            GmButton(hazards, "GmRevealHazard", "Ujawnij", () => HazardAct((h, _) => _encounter.GmRevealHazard(h)));
            GmButton(hazards, "GmRemoveHazard", "Usuń", () => HazardAct((h, _) => _encounter.GmRemoveHazard(h)));

            _gmMessage = new Label { Name = "GmMessage", AutowrapMode = TextServer.AutowrapMode.WordSmart, Text = "Kliknij jednostkę na mapie albo wybierz ją z listy. Liczba to też wartość stanu." };
            _gmBox.AddChild(_gmMessage);
        }

        // Zdolności, których gra nie wykonuje: GM rozstrzyga je sam i wpisuje skutki tym panelem
        private void ShowAbilities()
        {
            if (GmSelected() is not MonsterCombatant monster || monster.Statblock.OtherAbilities.Count == 0)
            {
                _gmMessage.Text = "Ta jednostka nie ma zdolności do rozstrzygnięcia przez GM-a.";
                return;
            }
            _picker.Open($"{monster.Name}: zdolności do rozstrzygnięcia przez GM-a", monster.Statblock.OtherAbilities.Select(o => new PickEntry(o.Name, o.Name, o.Text)), name => _gmMessage.Text = $"{monster.Name}: {name}");
        }

        private HFlowContainer GmRow()
        {
            HFlowContainer row = new();
            _gmBox.AddChild(row);
            return row;
        }

        private static void GmButton(Container parent, string name, string text, Action pressed)
        {
            Button button = new() { Name = name, Text = text };
            button.Pressed += pressed;
            parent.AddChild(button);
        }

        // Lista obejmuje też leżących, żeby dało się ich podnieść
        private void FillGmUnits()
        {
            if (_gmPanel is not { Visible: true })
                return;
            FillGmHazards();
            Combatant chosen = GmSelected() ?? _encounter.Current;
            _gmUnits = _encounter.Combatants.ToList();
            _gmUnit.Clear();
            foreach (Combatant unit in _gmUnits)
                _gmUnit.AddItem($"{unit.Name}, HP {unit.Health.CurrentHp}/{unit.Health.MaxHp}");
            if (_gmUnits.Contains(chosen))
                _gmUnit.Select(_gmUnits.IndexOf(chosen));
        }

        private void FillGmHazards()
        {
            Hazard chosen = SelectedHazard();
            _gmHazards = _encounter.Hazards.ToList();
            _gmHazard.Clear();
            foreach (Hazard hazard in _gmHazards)
                _gmHazard.AddItem(hazard.Name + (hazard.Disabled ? " (rozbrojone)" : hazard.Found ? "" : " (ukryte)"));
            if (_gmHazards.Contains(chosen))
                _gmHazard.Select(_gmHazards.IndexOf(chosen));
            foreach (string name in new[] { "GmFireHazard", "GmRevealHazard", "GmRemoveHazard" })
                _gmHazard.GetParent().GetNode<Button>(name).Disabled = _gmHazards.Count == 0;
        }

        private Hazard SelectedHazard() => _gmHazard.Selected >= 0 && _gmHazard.Selected < _gmHazards.Count ? _gmHazards[_gmHazard.Selected] : null;

        // Uruchomione zagrożenie działa na jednostkę wybraną na górze panelu
        private void HazardAct(Func<Hazard, Combatant, ActionResult> change)
        {
            if (SelectedHazard() is Hazard hazard)
                GmAct(unit => change(hazard, unit));
        }

        private Combatant GmSelected() => _gmUnit.Selected >= 0 && _gmUnit.Selected < _gmUnits.Count ? _gmUnits[_gmUnit.Selected] : null;

        private void GmAct(Func<Combatant, ActionResult> change)
        {
            if (GmSelected() is not Combatant unit)
                return;
            _gmMessage.Text = change(unit).Message;
            RebuildActionLists();
            Refresh();
            RunEnemyTurns();
        }

        // Zwraca true, gdy kliknięcie należało do GM-a
        private bool GmClick(GridPos pos)
        {
            if (!_gmPanel.Visible)
                return false;
            if (_gmPlacing is HazardData placing)
            {
                _gmPlacing = null;
                GmAct(_ => _encounter.GmPlaceHazard(placing, pos, !_gmHidden.ButtonPressed));
                return true;
            }
            if (_gmMove.ButtonPressed)
            {
                _gmMove.ButtonPressed = false;
                GmAct(u => _encounter.GmMove(u, pos));
                return true;
            }
            if (_mode != Mode.None || _encounter.UnitAt(pos) is not Combatant unit || !_gmUnits.Contains(unit))
                return false;
            _gmUnit.Select(_gmUnits.IndexOf(unit));
            return true;
        }
    }
}
