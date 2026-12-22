using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Tracefinder.Character;

namespace Tracefinder.UI
{
    // Lista wyborów i featów postaci, wspólna dla kreatora i ekranu rozwoju
    public class BuildPanel
    {
        private static readonly (FeatCategory Category, string Title)[] Categories =
        [
            (FeatCategory.Ancestry, "Rodowód"),
            (FeatCategory.Class, "Klasa i archetypy"),
            (FeatCategory.Skill, "Umiejętności"),
            (FeatCategory.General, "Ogólne")
        ];

        private readonly OptionPicker _picker;
        private readonly Action _onChanged;
        private readonly bool _canUndo; // tylko w kreatorze można oddać wybrany feat

        public BuildPanel(OptionPicker picker, Action onChanged, bool canUndo)
        {
            _picker = picker;
            _onChanged = onChanged;
            _canUndo = canUndo;
        }

        public void Fill(VBoxContainer list, CharacterCore core, ClassStats cls)
        {
            foreach (Node child in list.GetChildren())
            {
                list.RemoveChild(child);
                child.QueueFree();
            }
            CharacterBuild build = core.Build(cls);

            if (core.Heritage == null && core.Ancestry != null)
                AddRow(list, "PickHeritage", "Dziedzictwo", "wybierz", () => PickHeritage(core, cls));

            List<BuildChoice> choices = build.Choices.Where(c => c.Selected != null || c.Default != null || build.OptionsFor(c).Count > 0).ToList();
            if (choices.Count > 0)
                AddHeader(list, "Wybory klasy, pochodzenia i featów");
            // Najpierw to, co wymaga decyzji
            foreach (BuildChoice choice in choices.OrderBy(c => c.Selected != null ? 2 : c.Default != null ? 1 : 0))
            {
                BuildChoice captured = choice;
                string value = choice.Value == null ? "wybierz" : LabelOf(choice) + (choice.Selected == null ? " (domyślnie)" : "");
                // Podjętej decyzji poza kreatorem się nie zmienia
                Action change = _canUndo || choice.Selected == null ? () => PickChoice(core, cls, captured) : null;
                AddRow(list, "Choice_" + choice.Owner.Slug + "_" + choice.Definition.Flag, choice.Owner.Name + ChoiceSuffix(choice, choices), value, change);
            }

            FillSpells(list, core, cls);
            AddHeader(list, "Featy");
            foreach ((FeatCategory category, string title) in Categories)
            {
                int slots = LevelUp.AvailableFeatSlots(core, cls, category);
                if (slots == 0)
                    continue;
                FeatCategory captured = category;
                int count = LevelUp.AvailableFeats(core, cls, category).Count;
                AddRow(list, "PickFeat" + category, title, count == 0 ? "brak dostępnych" : $"wybierz (wolne: {slots})", count == 0 ? null : () => PickFeat(core, cls, captured, title));
            }
            foreach (Feat feat in core.Feats)
                AddFeat(list, core, cls, feat, build);
            foreach (Feat feat in build.Options.OfType<Feat>().Where(f => !core.Feats.Contains(f)).Distinct())
                AddOption(list, feat, " (nadany)", build);
        }

        // Miejsca na zaklęcia każdej rangi. Puste uzupełnia gra, a wybór można zmienić w każdej chwili.
        private void FillSpells(VBoxContainer list, CharacterCore core, ClassStats cls)
        {
            List<Spell> granted = Spellcasting.Granted(core, cls).Concat(Spellcasting.FocusSpells(core, cls)).Distinct().ToList();
            if (granted.Count == 0 && !Spellcasting.IsCaster(cls))
                return;
            AddHeader(list, "Zaklęcia");
            foreach (Spell spell in granted)
                AddRow(list, "Granted_" + spell.Id.Replace(":", "_"), $"{SpellText.Rank(spell)} (nadane)", spell.Name + (spell.WorksInCombat ? "" : ", bez działania"), () => _picker.Open(spell.Name, new[] { SpellText.EntryFor(spell) }, _ => { }));
            List<Spell> known = Spellcasting.Known(core, cls);
            for (int rank = 0; rank <= SpellSlots.HighestRank(core.Level); rank++)
            {
                List<Spell> chosen = Spellcasting.Chosen(core, cls, rank);
                List<Spell> all = chosen.Concat(Spellcasting.AutoPick(core, cls, rank, known.Where(s => granted.Contains(s) || chosen.Contains(s)).ToList())).ToList();
                for (int i = 0; i < Spellcasting.ChoiceCount(core, cls, rank); i++)
                {
                    int slot = i;
                    int capturedRank = rank;
                    string value = i < all.Count ? all[i].Name + (i < chosen.Count ? "" : " (domyślnie)") : "wybierz";
                    AddRow(list, $"Spell_{rank}_{i}", rank == 0 ? "sztuczka" : $"ranga {rank}", value, () => PickSpell(core, cls, capturedRank, slot, all, granted));
                }
            }
        }

        private void PickSpell(CharacterCore core, ClassStats cls, int rank, int slot, List<Spell> current, List<Spell> granted)
        {
            IEnumerable<PickEntry> entries = Spellcasting.Options(core, cls, rank)
                .Where(s => !granted.Contains(s) && (!current.Contains(s) || slot < current.Count && current[slot] == s))
                .OrderByDescending(s => s.WorksInCombat).ThenByDescending(s => s.DataRank).ThenBy(s => s.Name, StringComparer.Ordinal)
                .Select(SpellText.EntryFor);
            _picker.Open(rank == 0 ? "Sztuczka" : $"Zaklęcie na miejsce rangi {rank}", entries, id =>
            {
                List<string> ids = current.Select(s => s.Id).ToList();
                if (slot < ids.Count)
                    ids[slot] = id;
                else
                    ids.Add(id);
                core.KnownSpells[rank] = ids;
                _onChanged();
            });
        }

        private static string ChoiceSuffix(BuildChoice choice, List<BuildChoice> all)
        {
            bool several = all.Count(c => c.Owner == choice.Owner) > 1;
            return several && choice.Definition.Prompt.Length > 0 && choice.Definition.Prompt != choice.Owner.Name ? $": {choice.Definition.Prompt.TrimEnd('.')}" : "";
        }

        public static string LabelOf(BuildChoice choice)
        {
            OptionValue option = choice.Definition.Options?.FirstOrDefault(o => o.Value == choice.Value);
            if (option != null)
                return option.Label;
            CharacterOption granted = OptionData.Find(choice.Value);
            if (granted != null)
                return granted.Name;
            if (choice.Definition.Type == "skill" && Enum.TryParse(choice.Value, true, out SkillName skill))
                return UiText.SkillName(skill);
            return choice.Value;
        }

        private void PickHeritage(CharacterCore core, ClassStats cls)
        {
            CharacterBuild build = core.Build(cls);
            _picker.Open("Dziedzictwo", HeritagesFor(core.Ancestry).Select(h => OptionPicker.EntryFor(h, build)), id =>
            {
                core.Heritage = (Heritage)OptionData.Find(id);
                core.RefreshHealth(cls);
                _onChanged();
            });
        }

        // Najpierw dziedzictwa rodowodu, potem wspólne dla wszystkich
        public static IEnumerable<Heritage> HeritagesFor(Ancestry ancestry)
        {
            return OptionData.Heritages.Where(h => h.AncestryName == ancestry?.Name || h.AncestryName == null)
                .OrderBy(h => h.AncestryName == null).ThenBy(h => h.Name, StringComparer.Ordinal);
        }

        private void PickChoice(CharacterCore core, ClassStats cls, BuildChoice choice)
        {
            CharacterBuild build = core.Build(cls);
            IEnumerable<PickEntry> entries = build.OptionsFor(choice).Select(o =>
            {
                CharacterOption option = OptionData.Find(o.Value);
                if (option != null)
                    return OptionPicker.EntryFor(option, build);
                string label = choice.Definition.Type == "skill" && Enum.TryParse(o.Value, true, out SkillName skill) ? UiText.SkillName(skill) : o.Label;
                return new PickEntry(o.Value, label, OptionPicker.Describe(choice.Owner, build));
            });
            string prompt = choice.Definition.Prompt.Length > 0 ? choice.Definition.Prompt : "Wybierz";
            _picker.Open($"{choice.Owner.Name}: {prompt}", entries, value =>
            {
                LevelUp.Choose(core, cls, choice, value);
                if (_canUndo)
                    LevelUp.DropInvalidFeats(core, cls);
                _onChanged();
            });
        }

        private void PickFeat(CharacterCore core, ClassStats cls, FeatCategory category, string title)
        {
            CharacterBuild build = core.Build(cls);
            // Działające najpierw, potem od najwyższego poziomu
            IEnumerable<PickEntry> entries = LevelUp.AvailableFeats(core, cls, category)
                .OrderByDescending(f => f.Status).ThenByDescending(f => f.Level).ThenBy(f => f.Name, StringComparer.Ordinal)
                .Select(f => OptionPicker.EntryFor(f, build));
            _picker.Open($"Feat: {title}", entries, id =>
            {
                LevelUp.TakeFeat(core, cls, (Feat)OptionData.Find(id), category);
                _onChanged();
            });
        }

        private void AddFeat(VBoxContainer list, CharacterCore core, ClassStats cls, Feat feat, CharacterBuild build)
        {
            HBoxContainer row = AddOption(list, feat, "", build);
            if (!_canUndo)
                return;
            Button remove = new() { Text = "Usuń", Name = "Remove" };
            remove.Pressed += () =>
            {
                LevelUp.RemoveFeat(core, cls, feat);
                LevelUp.DropInvalidFeats(core, cls);
                _onChanged();
            };
            row.AddChild(remove);
        }

        // Posiadana opcja z opisem po kliknięciu
        public HBoxContainer AddOption(VBoxContainer list, CharacterOption option, string suffix, CharacterBuild build)
        {
            HBoxContainer row = new() { Name = "Owned_" + option.Slug };
            string status = option is Feat { Status: FeatStatus.NotInGame } ? ", bez działania" : "";
            Button name = new() { Text = option.Name + suffix + status, Alignment = HorizontalAlignment.Left, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, ClipText = true };
            name.Pressed += () => _picker.Open(option.Name, new[] { OptionPicker.EntryFor(option, build) }, _ => { });
            row.AddChild(name);
            list.AddChild(row);
            return row;
        }

        private static void AddHeader(VBoxContainer list, string text)
        {
            list.AddChild(new Label { Text = text, ThemeTypeVariation = "SideTitle" });
        }

        private static void AddRow(VBoxContainer list, string name, string label, string value, Action onPressed)
        {
            HBoxContainer row = new();
            row.AddChild(new Label { Text = label, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsStretchRatio = 1.2f, AutowrapMode = TextServer.AutowrapMode.WordSmart });
            Button button = new() { Name = name, Text = value, Disabled = onPressed == null, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, ClipText = true, TooltipText = value };
            if (onPressed != null)
                button.Pressed += onPressed;
            row.AddChild(button);
            list.AddChild(row);
        }
    }
}
