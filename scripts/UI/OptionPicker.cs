using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Godot;
using Tracefinder.Character;

namespace Tracefinder.UI
{
    public record PickEntry(string Value, string Name, string Details, FeatStatus? Status = null);

    // Okno wyboru z wyszukiwarką i opisem; listy mają nawet kilkaset pozycji, więc zwykły OptionButton nie wystarcza
    public partial class OptionPicker : Control
    {
        private Label _title;
        private LineEdit _search;
        private CheckBox _onlyWorking;
        private ItemList _list;
        private RichTextLabel _details;
        private Button _confirm;
        private List<PickEntry> _entries = new();
        private List<PickEntry> _shown = new();
        private Action<string> _onPick;

        public static OptionPicker AddTo(Control screen)
        {
            OptionPicker picker = new() { Name = "OptionPicker", Visible = false };
            screen.AddChild(picker);
            return picker;
        }

        public override void _Ready()
        {
            SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            ColorRect dim = new() { Color = new Color(0, 0, 0, 0.6f) };
            dim.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            AddChild(dim);

            CenterContainer center = new();
            center.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            AddChild(center);
            PanelContainer panel = new() { CustomMinimumSize = new Vector2(1280, 820) };
            center.AddChild(panel);
            VBoxContainer box = new();
            box.AddThemeConstantOverride("separation", 10);
            panel.AddChild(box);

            _title = new Label { ThemeTypeVariation = "TitleLabel" };
            _title.AddThemeFontSizeOverride("font_size", 26);
            box.AddChild(_title);

            HBoxContainer filters = new();
            box.AddChild(filters);
            _search = new LineEdit { Name = "Search", PlaceholderText = "Szukaj po nazwie, cesze lub opisie", SizeFlagsHorizontal = SizeFlags.ExpandFill };
            _search.TextChanged += _ => FillList();
            _search.TextSubmitted += _ => Confirm();
            filters.AddChild(_search);
            _onlyWorking = new CheckBox { Text = "Tylko z efektem w grze" };
            _onlyWorking.Toggled += _ => FillList();
            filters.AddChild(_onlyWorking);

            HBoxContainer columns = new() { SizeFlagsVertical = SizeFlags.ExpandFill };
            columns.AddThemeConstantOverride("separation", 14);
            box.AddChild(columns);
            _list = new ItemList { Name = "Items", CustomMinimumSize = new Vector2(470, 0), SizeFlagsVertical = SizeFlags.ExpandFill };
            Color ink = new(0.1f, 0.09f, 0.07f);
            foreach (string name in new[] { "font_color", "font_hovered_color" })
                _list.AddThemeColorOverride(name, ink);
            foreach (string name in new[] { "font_selected_color", "font_hovered_selected_color" })
                _list.AddThemeColorOverride(name, new Color(0.95f, 0.93f, 0.87f));
            _list.AddThemeStyleboxOverride("panel", new StyleBoxFlat { BgColor = new Color(0, 0, 0, 0.06f) });
            foreach (string name in new[] { "selected", "selected_focus", "hovered_selected", "hovered_selected_focus" })
                _list.AddThemeStyleboxOverride(name, new StyleBoxFlat { BgColor = new Color(0.36f, 0.07f, 0.06f) });
            _list.AddThemeStyleboxOverride("hovered", new StyleBoxFlat { BgColor = new Color(0, 0, 0, 0.1f) });
            _list.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
            _list.ItemSelected += index => ShowDetails((int)index);
            _list.ItemActivated += _ => Confirm();
            columns.AddChild(_list);
            _details = new RichTextLabel { BbcodeEnabled = true, SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
            // Motyw nie ma osobnego pogrubienia dla RichTextLabel
            _details.AddThemeFontOverride("bold_font", GetThemeFont("font", "SideTitle"));
            columns.AddChild(_details);

            HBoxContainer buttons = new() { Alignment = BoxContainer.AlignmentMode.End };
            buttons.AddThemeConstantOverride("separation", 10);
            box.AddChild(buttons);
            Button cancel = new() { Name = "Cancel", Text = "Anuluj", CustomMinimumSize = new Vector2(140, 38) };
            cancel.Pressed += () => Visible = false;
            buttons.AddChild(cancel);
            _confirm = new Button { Name = "Confirm", Text = "Wybierz", CustomMinimumSize = new Vector2(180, 38) };
            _confirm.Pressed += Confirm;
            buttons.AddChild(_confirm);
        }

        // _Input, bo pole wyszukiwania samo zjada Esc
        public override void _Input(InputEvent @event)
        {
            if (Visible && @event.IsActionPressed("ui_cancel"))
            {
                Visible = false;
                GetViewport().SetInputAsHandled();
            }
        }

        public void Open(string title, IEnumerable<PickEntry> entries, Action<string> onPick)
        {
            _title.Text = title;
            _entries = entries.ToList();
            _onPick = onPick;
            _search.Text = "";
            _onlyWorking.Visible = _entries.Any(e => e.Status != null);
            _onlyWorking.SetPressedNoSignal(false);
            FillList();
            Visible = true;
            _search.GrabFocus();
        }

        private void FillList()
        {
            string query = _search.Text.Trim();
            // Trafienia w nazwie przed trafieniami w opisie
            _shown = _entries
                .Where(e => !_onlyWorking.Visible || !_onlyWorking.ButtonPressed || e.Status != FeatStatus.NotInGame)
                .Where(e => query.Length == 0 || e.Name.Contains(query, StringComparison.OrdinalIgnoreCase) || e.Details.Contains(query, StringComparison.OrdinalIgnoreCase))
                // Najpierw nazwy zaczynające się od szukanego słowa (także po rodzaju: „Zwój: …”), potem reszta nazw, na końcu opisy
                .OrderByDescending(e => query.Length > 0 && (e.Name.StartsWith(query, StringComparison.OrdinalIgnoreCase) || e.Name.Contains(": " + query, StringComparison.OrdinalIgnoreCase)))
                .ThenByDescending(e => query.Length > 0 && e.Name.Contains(query, StringComparison.OrdinalIgnoreCase))
                .ToList();
            _list.Clear();
            foreach (PickEntry entry in _shown)
            {
                int index = _list.AddItem(entry.Name);
                _list.SetItemTooltipEnabled(index, false);
                if (entry.Status == FeatStatus.NotInGame)
                    _list.SetItemCustomFgColor(index, new Color(0.1f, 0.09f, 0.07f, 0.6f));
            }
            _confirm.Disabled = _shown.Count == 0;
            if (_shown.Count > 0)
            {
                _list.Select(0);
                ShowDetails(0);
            }
            else
            {
                _details.Text = "Nic nie pasuje do wyszukiwania.";
            }
        }

        private void ShowDetails(int index)
        {
            _details.Text = _shown[index].Details;
            _details.ScrollToLine(0);
        }

        private void Confirm()
        {
            int[] selected = _list.GetSelectedItems();
            if (selected.Length == 0)
                return;
            Visible = false;
            _onPick(_shown[selected[0]].Value);
        }

        // ---------- opisy ----------

        private static string Escape(string text) => text.Replace("[", "[lb]");

        public static string StatusText(FeatStatus status)
        {
            return status switch
            {
                FeatStatus.Works => "Działa w grze",
                FeatStatus.PassiveEffects => "W grze działają tylko efekty stałe",
                _ => "Na razie bez działania w grze"
            };
        }

        public static string Describe(CharacterOption option, CharacterBuild build)
        {
            StringBuilder text = new();
            text.Append("[b]").Append(Escape(option.Name)).Append("[/b]");
            if (option.Level > 0)
                text.Append($"  poziom {option.Level}");
            if (option is Feat { Actions: not null } active)
                text.Append(active.Actions switch { "reaction" => ", reakcja", "free" => ", darmowa akcja", "1" => ", 1 akcja", _ => $", {active.Actions} akcje" });
            text.Append('\n');
            if (option.Traits.Count > 0)
                text.Append("[i]").Append(string.Join(", ", option.Traits)).Append("[/i]\n");
            if (option is Feat feat)
            {
                foreach (Requirement requirement in feat.Requirements)
                {
                    string mark = requirement.Any == null ? "wymaganie opisowe, oceń samodzielnie" : build == null || build.Meets(requirement) ? "spełnione" : "niespełnione";
                    text.Append($"Wymaga: {Escape(requirement.Text)} ({mark})\n");
                }
                text.Append($"[color=#5c1210]{StatusText(feat.Status)}[/color]\n");
                if (feat.Status == FeatStatus.Works)
                    text.Append('\n').Append(Escape(feat.Summary)).Append('\n');
            }
            text.Append('\n').Append(Escape(option.Text));
            return text.ToString();
        }

        public static PickEntry EntryFor(CharacterOption option, CharacterBuild build)
        {
            string name = option is Feat feat ? $"{feat.Name}  ({feat.Level})" : option.Name;
            return new PickEntry(option.Id, name, Describe(option, build), (option as Feat)?.Status);
        }
    }
}
