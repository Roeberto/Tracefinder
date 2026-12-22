using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Tracefinder.Character;
using Tracefinder.World;

namespace Tracefinder.UI
{
    // Zlecenia, praca i skradanie na mapie świata
    public partial class ExplorationView
    {
        private const float TextWidth = 520f;

        private VBoxContainer _questLog;
        private VBoxContainer _questBox;
        private Button _sneak;
        private float _walkSpeed;

        private void BuildQuestControls(VBoxContainer info)
        {
            _questLog = new VBoxContainer { Name = "QuestLog" };
            info.AddChild(_questLog);
            _questBox = new VBoxContainer { Name = "QuestBox" };
            GetNode<VBoxContainer>("Hud/Root/SitePanel/Body/Box").AddChild(_questBox);

            _walkSpeed = (float)_player.Get("Speed");
            _sneak = new Button { Name = "SneakCheck", ToggleMode = true, TooltipText = "Marsz w połowie szybkości. Przy zasadzce drużyna może się prześlizgnąć: Skradanie przeciw Percepcji wrogów.", ButtonPressed = _campaign.Sneaking };
            _sneak.FocusMode = Control.FocusModeEnum.None;
            _sneak.Toggled += SetSneaking;
            GetNode<HBoxContainer>("Hud/Root/Hotbar/Row").AddChild(_sneak);
            SetSneaking(_campaign.Sneaking);

            Button gm = new() { Name = "GmButton", Text = "GM", FocusMode = Control.FocusModeEnum.None, TooltipText = "Narzędzia GM-a: starcia, zlecenia, nagrody, świat i testy" };
            gm.Pressed += () =>
            {
                CampaignStorage.Save();
                Leave("res://scenes/GameMaster.tscn");
            };
            GetNode<HBoxContainer>("Hud/Root/Hotbar/Row").AddChild(gm);
        }

        private void SetSneaking(bool sneaking)
        {
            _campaign.Sneaking = sneaking;
            _sneak.Text = sneaking ? "Skradanie: tak" : "Skradanie: nie";
            _player.Set("Speed", sneaking ? _walkSpeed / 2 : _walkSpeed);
        }

        private static Label Paragraph(string text) => new() { Text = text, AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(TextWidth, 0) };

        private static void AddButton(Container parent, string name, string text, Action pressed, bool enabled = true)
        {
            Button button = new() { Name = name, Text = text, Disabled = !enabled };
            button.Pressed += pressed;
            parent.AddChild(button);
        }

        private void ShowNews()
        {
            IReadOnlyList<string> news = _campaign.TakeNews();
            if (news.Count > 0)
                _message.Text = string.Join("\n", news);
        }

        private void Report(string text)
        {
            CampaignStorage.Save();
            _message.Text = text;
            Refresh();
        }

        private void RefreshQuests(Site site)
        {
            Clear(_questLog);
            foreach (Quest quest in _campaign.Quests)
            {
                HBoxContainer row = new();
                row.AddChild(new Label { Text = $"Zlecenie: {quest.Name}, {_campaign.QuestGoal(quest)}", ThemeTypeVariation = "LightLabel" });
                AddButton(row, "Abandon" + quest.Kind, "Porzuć", () =>
                {
                    _campaign.AbandonQuest(quest.Id);
                    Report($"Zlecenie porzucone: {quest.Name}.");
                });
                _questLog.AddChild(row);
            }

            Clear(_questBox);
            if (site?.Kind == SiteKind.Town)
                ShowTown();
            else if (site == null && _campaign.QuestHere is Quest here)
                ShowQuest(here);
        }

        private void ShowTown()
        {
            bool room = _campaign.Quests.Count < Campaign.MaxActiveQuests;
            IReadOnlyList<Quest> board = _campaign.QuestBoard();
            if (board.Count > 0)
                _questBox.AddChild(new Label { Text = room ? "Tablica zleceń:" : $"Tablica zleceń (najwyżej {Campaign.MaxActiveQuests} naraz):" });
            foreach (Quest offer in board)
            {
                if (!string.IsNullOrWhiteSpace(offer.Text))
                    _questBox.AddChild(Paragraph(offer.Text));
                AddButton(_questBox, "Accept" + offer.Kind, $"{offer.Name}: {_campaign.QuestGoal(offer)}, {UiText.Money(_campaign.QuestSilver(offer))}", () =>
                {
                    if (_campaign.AcceptQuest(offer.Id))
                        Report($"Przyjęte zlecenie: {offer.Name}. Cel jest zaznaczony na mapie.");
                }, room);
            }

            HFlowContainer town = new();
            _questBox.AddChild(town);
            AddButton(town, "WorkButton", "Pracuj przez tydzień", OnWork, _campaign.CanWork);
            foreach (CharacterCore member in _campaign.Party.Skip(1))
                AddButton(town, "Dismiss" + member.Name, $"Odpraw: {member.Name}", () => ConfirmDismiss(member.Name));
        }

        private void ShowQuest(Quest quest)
        {
            GetNode<Control>("%SitePanel").Visible = true;
            GetNode<Label>("%SiteName").Text = quest.Name;
            GetNode<Label>("%SiteDescription").Text = quest.Text ?? (quest.Kind == QuestKind.Challenge ? "Dwa sukcesy przed dwiema porażkami, każda umiejętność raz." : "Tu czekają przeciwnicy.");
            GetNode<Button>("%ShopButton").Visible = false;
            Button action = GetNode<Button>("%SiteActionButton");
            action.Visible = quest.Kind == QuestKind.Hunt;
            action.Disabled = false;
            action.Text = "Zaatakuj";
            foreach (SkillName skill in quest.Approaches)
            {
                CharacterCore best = _campaign.BestAt(skill);
                AddButton(_questBox, "Try" + skill, $"{UiText.SkillName(skill)} ({best.Name} {_campaign.SkillBonusOf(best, skill):+0;-0})", () =>
                {
                    if (_campaign.AttemptChallenge(quest, skill) is QuestOutcome outcome)
                        Report(outcome.Text);
                });
            }
        }

        private void OnWork()
        {
            IReadOnlyList<WorkResult> results = _campaign.Work();
            Report("Tydzień pracy: " + string.Join(", ", results.Select(r => $"{r.Worker.Name} ({r.Skill}) {UiText.Money(r.Silver)}")) + ".");
        }

        private void ConfirmDismiss(string name)
        {
            ConfirmationDialog dialog = new()
            {
                Name = "DismissDialog", Title = "Odprawa", DialogText = $"{name} odejdzie razem ze swoim sprzętem. Odprawić?", OkButtonText = "Tak", CancelButtonText = "Nie"
            };
            dialog.Confirmed += () =>
            {
                if (_campaign.Dismiss(name))
                    Report($"{name} opuszcza drużynę.");
                dialog.QueueFree();
            };
            dialog.Canceled += dialog.QueueFree;
            AddChild(dialog);
            dialog.PopupCentered();
        }

        // Pola celów zleceń, do testów interfejsu bez okna
        public Godot.Collections.Dictionary<string, Vector2I> QuestCells()
        {
            Godot.Collections.Dictionary<string, Vector2I> cells = new();
            foreach (Quest quest in _campaign.Quests)
                cells[quest.Kind.ToString()] = new Vector2I(quest.X, quest.Y);
            return cells;
        }
    }
}
