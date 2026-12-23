using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Tracefinder.Art;
using Tracefinder.Character;

namespace Tracefinder.UI
{
    // Okno wyglądu: z lewej ruszająca się postać, z prawej wszystkie cechy. Wygląd nie wpływa na zasady.
    public partial class AppearanceEditor : Control
    {
        private static readonly string[] HairNames = ["łysina", "krótkie", "nastroszone", "długie", "kucyk", "kok", "warkocze", "irokez", "kręcone", "do ramion"];
        private static readonly string[] BeardNames = ["bez zarostu", "kilkudniowy", "krótka broda", "długa broda", "splatana broda", "wąsy"];
        private static readonly string[] HeadgearNames = ["według klasy i pancerza", "nic", "hełm", "pełny hełm", "kaptur", "kapelusz maga", "czapka z piórem", "diadem", "korona", "rogaty hełm", "chusta", "słomkowy kapelusz"];
        private static readonly string[] OutfitNames = ["według pancerza", "tunika", "skóra", "kolczuga", "płyty", "szata", "futro", "łachmany"];
        private static readonly string[] BuildNames = ["szczupła", "zwykła", "krępa"];
        private static readonly (Motion Motion, string Name)[] Motions =
        [
            (Motion.Idle, "Stoi"), (Motion.Walk, "Idzie"), (Motion.Attack, "Uderza"), (Motion.Shoot, "Strzela"), (Motion.Cast, "Czaruje"), (Motion.Hurt, "Obrywa"), (Motion.Death, "Pada")
        ];
        private static readonly Facing[] Turns = [Facing.Down, Facing.Right, Facing.Up, Facing.Left];

        private FigurePreview _preview;
        private VBoxContainer _rows;
        private CharacterCore _core;
        private Appearance _before;
        private Action _done;

        public static AppearanceEditor AddTo(Control screen)
        {
            AppearanceEditor editor = new() { Name = "AppearanceEditor", Visible = false };
            screen.AddChild(editor);
            return editor;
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
            PanelContainer panel = new() { CustomMinimumSize = new Vector2(1180, 760) };
            center.AddChild(panel);
            HBoxContainer columns = new();
            columns.AddThemeConstantOverride("separation", 24);
            panel.AddChild(columns);

            VBoxContainer left = new() { CustomMinimumSize = new Vector2(440, 0) };
            left.AddThemeConstantOverride("separation", 10);
            columns.AddChild(left);
            Label title = new() { Text = "Wygląd", ThemeTypeVariation = "TitleLabel" };
            title.AddThemeFontSizeOverride("font_size", 26);
            left.AddChild(title);
            _preview = new FigurePreview { Name = "Preview", PixelSize = 9, SizeFlagsVertical = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(440, 440) };
            left.AddChild(_preview);

            HBoxContainer turns = new();
            left.AddChild(turns);
            AddButton(turns, "TurnLeft", "◀ Obróć", () => TurnBy(-1));
            AddButton(turns, "TurnRight", "Obróć ▶", () => TurnBy(1));
            HFlowContainer motions = new();
            left.AddChild(motions);
            foreach ((Motion motion, string name) in Motions)
                AddButton(motions, "Motion" + motion, name, () => _preview.Motion = motion);

            VBoxContainer right = new() { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            right.AddThemeConstantOverride("separation", 10);
            columns.AddChild(right);
            ScrollContainer scroll = new() { SizeFlagsVertical = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
            right.AddChild(scroll);
            _rows = new VBoxContainer { Name = "Rows", SizeFlagsHorizontal = SizeFlags.ExpandFill };
            _rows.AddThemeConstantOverride("separation", 12);
            scroll.AddChild(_rows);

            HBoxContainer buttons = new() { Alignment = BoxContainer.AlignmentMode.End };
            right.AddChild(buttons);
            AddButton(buttons, "Random", "Losuj", () => Set(Appearance.Random(new Random(), _core.Ancestry?.Name)));
            AddButton(buttons, "Cancel", "Anuluj", () =>
            {
                _core.CustomLook = _before;
                Visible = false;
            });
            AddButton(buttons, "Accept", "Gotowe", () =>
            {
                Visible = false;
                _done?.Invoke();
            });
        }

        private static Button AddButton(Container parent, string id, string text, Action action)
        {
            Button button = new() { Name = id, Text = text, SizeFlagsHorizontal = parent is HBoxContainer ? SizeFlags.ExpandFill : SizeFlags.Fill };
            button.Pressed += action;
            parent.AddChild(button);
            return button;
        }

        public void Open(CharacterCore core, Action done)
        {
            _core = core;
            _before = core.CustomLook;
            _done = done;
            _preview.Motion = Motion.Idle;
            _preview.Facing = Facing.Down;
            Visible = true;
            Set(core.Look);
        }

        private void TurnBy(int step)
        {
            _preview.Facing = Turns[(Array.IndexOf(Turns, _preview.Facing) + step + Turns.Length) % Turns.Length];
            _preview.Redraw();
        }

        private void Set(Appearance look)
        {
            _core.CustomLook = look;
            _preview.Look = Looks.Of(_core);
            Fill();
        }

        private void Fill()
        {
            foreach (Node child in _rows.GetChildren())
            {
                _rows.RemoveChild(child);
                child.QueueFree();
            }
            Appearance look = _core.Look;
            string ancestry = _core.Ancestry?.Name;
            Swatches("Skin", Appearance.GrowsHair(ancestry) ? "Skóra" : "Skóra, futro lub łuski", Appearance.SkinsFor(ancestry), look.Skin, i => look with { Skin = i });
            Swatches("Eyes", "Oczy", Appearance.EyeColors, look.Eyes, i => look with { Eyes = i });
            Choice("Build", "Sylwetka", BuildNames, (int)look.Build, i => look with { Build = (BuildStyle)i });
            if (Appearance.GrowsHair(ancestry))
            {
                Choice("Hair", "Włosy", HairNames, (int)look.Hair, i => look with { Hair = (HairStyle)i });
                Swatches("HairColor", "Kolor włosów", Appearance.HairColors, look.HairColor, i => look with { HairColor = i });
                Choice("Beard", "Zarost", BeardNames, (int)look.Beard, i => look with { Beard = (BeardStyle)i });
            }
            Choice("Headgear", "Nakrycie głowy", HeadgearNames, (int)look.Headgear, i => look with { Headgear = (HeadgearStyle)i });
            Choice("Outfit", "Strój", OutfitNames, (int)look.Outfit, i => look with { Outfit = (OutfitStyle)i });
            Swatches("MainColor", "Kolor stroju", Appearance.ClothColors, look.MainColor, i => look with { MainColor = i });
            Swatches("AccentColor", "Kolor dodatków", Appearance.ClothColors, look.AccentColor, i => look with { AccentColor = i });
            HBoxContainer extras = Row("Dodatki");
            Toggle(extras, "Cape", "peleryna", look.Cape, on => look with { Cape = on });
            Toggle(extras, "Scarf", "szal", look.Scarf, on => look with { Scarf = on });
        }

        private HBoxContainer Row(string title)
        {
            HBoxContainer row = new();
            row.AddThemeConstantOverride("separation", 8);
            row.AddChild(new Label { Text = title, CustomMinimumSize = new Vector2(190, 0) });
            _rows.AddChild(row);
            return row;
        }

        private void Choice(string id, string title, string[] names, int selected, Func<int, Appearance> change)
        {
            HBoxContainer row = Row(title);
            int Wrap(int index) => (index + names.Length) % names.Length;
            Button back = new() { Name = id + "Back", Text = "◀" };
            back.Pressed += () => Set(change(Wrap(selected - 1)));
            row.AddChild(back);
            OptionButton option = new() { Name = id, SizeFlagsHorizontal = SizeFlags.ExpandFill };
            foreach (string name in names)
                option.AddItem(name);
            option.Select(Mathf.Clamp(selected, 0, names.Length - 1));
            option.ItemSelected += index => Set(change((int)index));
            row.AddChild(option);
            Button next = new() { Name = id + "Next", Text = "▶" };
            next.Pressed += () => Set(change(Wrap(selected + 1)));
            row.AddChild(next);
        }

        private void Swatches(string id, string title, int[] colors, int selected, Func<int, Appearance> change)
        {
            HBoxContainer row = Row(title);
            HFlowContainer flow = new() { Name = id, SizeFlagsHorizontal = SizeFlags.ExpandFill };
            row.AddChild(flow);
            for (int i = 0; i < colors.Length; i++)
            {
                int index = i;
                StyleBoxFlat Box(int border) => new()
                {
                    BgColor = new Color(((uint)colors[index] << 8) | 0xff),
                    BorderColor = index == selected ? new Color("ffd58a") : new Color("1b1420"),
                    BorderWidthBottom = border, BorderWidthLeft = border, BorderWidthRight = border, BorderWidthTop = border
                };
                Button swatch = new() { Name = $"{id}{i}", CustomMinimumSize = new Vector2(36, 36) };
                foreach (string state in new[] { "normal", "hover", "pressed", "focus" })
                    swatch.AddThemeStyleboxOverride(state, Box(index == selected ? 5 : state == "hover" ? 4 : 2));
                swatch.Pressed += () => Set(change(index));
                flow.AddChild(swatch);
            }
        }

        private void Toggle(HBoxContainer row, string id, string text, bool on, Func<bool, Appearance> change)
        {
            CheckBox box = new() { Name = id, Text = text, ButtonPressed = on };
            box.Toggled += pressed => Set(change(pressed));
            row.AddChild(box);
        }
    }
}
