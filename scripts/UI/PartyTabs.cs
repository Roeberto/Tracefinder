using System;
using Godot;
using Tracefinder.Character;
using Tracefinder.World;

namespace Tracefinder.UI
{
    // Rząd przycisków do przełączania członka drużyny w arkuszu, rozwoju i sklepie
    public static class PartyTabs
    {
        public static void AddTo(Control window, Action onChanged, bool showPending = false)
        {
            Campaign campaign = GameSession.Campaign;
            if (campaign == null || campaign.Party.Count < 2)
                return;

            HBoxContainer row = new() { Name = "PartyTabs" };
            row.AddThemeConstantOverride("separation", 6);
            ButtonGroup group = new();
            for (int i = 0; i < campaign.Party.Count; i++)
            {
                int index = i;
                Button tab = new()
                {
                    Name = "Member" + i,
                    ToggleMode = true,
                    ButtonGroup = group,
                    ButtonPressed = campaign.Party[i] == GameSession.CurrentCharacter(),
                    Text = TabText(campaign.Party[i], showPending)
                };
                tab.Pressed += () =>
                {
                    GameSession.SelectedMember = index;
                    onChanged();
                };
                row.AddChild(tab);
            }
            window.AddChild(row);
            window.MoveChild(row, 1);
        }

        private static string TabText(CharacterCore member, bool showPending)
        {
            int pending = showPending ? LevelUp.PendingChoices(member, Campaign.ClassOf(member)) : 0;
            string suffix = pending > 0 ? $" ({pending})" : "";
            return $"{member.Name}, {member.ClassID}{suffix}";
        }

        // Pierwsza osoba z niewydanym rozwojem, żeby przycisk rozwoju prowadził od razu do niej
        public static void SelectFirstPending()
        {
            Campaign campaign = GameSession.Campaign;
            if (campaign == null)
                return;
            for (int i = 0; i < campaign.Party.Count; i++)
            {
                if (LevelUp.PendingChoices(campaign.Party[i], Campaign.ClassOf(campaign.Party[i])) > 0)
                {
                    GameSession.SelectedMember = i;
                    return;
                }
            }
        }

        public static int PendingInParty(Campaign campaign)
        {
            int pending = 0;
            foreach (CharacterCore member in campaign.Party)
                pending += LevelUp.PendingChoices(member, Campaign.ClassOf(member));
            return pending;
        }
    }
}
