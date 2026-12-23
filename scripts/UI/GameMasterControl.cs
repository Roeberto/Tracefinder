using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Tracefinder.Character;
using Tracefinder.Gameplay;
using Tracefinder.Items;
using Tracefinder.World;

namespace Tracefinder.UI
{
    // Narzędzia GM-a: drużyna, starcia, zlecenia, świat i testy. Zakładki są budowane w kodzie i odświeżane po każdej zmianie.
    public partial class GameMasterControl : Control
    {
        private const int MaxNumber = 1000000;
        private static readonly string[] TabNames = ["Drużyna", "Starcia", "Zlecenia", "Świat", "Testy"];
        private static readonly (string Name, int Shift)[] Difficulties =
            [("Zwykły", 0), ("Niezwykle łatwy (-10)", -10), ("Bardzo łatwy (-5)", -5), ("Łatwy (-2)", -2), ("Trudny (+2)", 2), ("Bardzo trudny (+5)", 5), ("Niezwykle trudny (+10)", 10)];

        private Campaign _campaign;
        private OptionPicker _picker;
        private Label _message;
        private VBoxContainer _body;
        private static int _tab;

        // Do kogo odnoszą się działania na drużynie i testy; null to wszyscy
        private CharacterCore _target;
        private int _amount = 10;
        private int _count = 1;

        // Szkice przeżywają odświeżenie, a gotowe starcie i zlecenie powstaje dopiero po zatwierdzeniu
        private string _encounterName = "";
        private GmGround _ground;
        private bool _ownSilver;
        private int _encounterSilver;
        private readonly List<GmFoe> _foes = new();
        private readonly List<string> _hazards = new();

        private QuestKind _kind;
        private string _title = "";
        private string _text = "";
        private int _questLevel;
        private int _difficulty;
        private readonly HashSet<SkillName> _skills = new();
        private string _questEncounter;
        private int _questSilver;
        private int _questExperience;
        private bool _questHeroPoint;
        private string _questItem;
        private string _questTown;
        private (int X, int Y) _cell;

        private GmStat _stat;
        private SkillName _skill;
        private int _dc = 15;
        private string _results = "";

        public override void _Ready()
        {
            _campaign = GameSession.Campaign;
            if (_campaign == null)
            {
                GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://scenes/MainMenu.tscn");
                return;
            }
            _cell = (_campaign.X, _campaign.Y);
            _questLevel = _campaign.PartyLevel;

            MarginContainer margin = new();
            margin.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            foreach (string side in new[] { "left", "top", "right", "bottom" })
                margin.AddThemeConstantOverride("margin_" + side, 24);
            AddChild(margin);
            VBoxContainer window = new();
            window.AddThemeConstantOverride("separation", 0);
            margin.AddChild(window);

            PanelContainer header = new() { ThemeTypeVariation = "TealBar" };
            window.AddChild(header);
            HBoxContainer bar = new();
            bar.AddThemeConstantOverride("separation", 10);
            header.AddChild(bar);
            Label title = new() { Text = "Narzędzia GM-a", ThemeTypeVariation = "LightTitle", SizeFlagsHorizontal = SizeFlags.ExpandFill };
            title.AddThemeFontSizeOverride("font_size", 38);
            bar.AddChild(title);
            ButtonGroup group = new();
            for (int i = 0; i < TabNames.Length; i++)
            {
                int index = i;
                Button tab = new() { Name = "Tab" + i, Text = TabNames[i], ToggleMode = true, ButtonGroup = group, ButtonPressed = i == _tab, CustomMinimumSize = new Vector2(120, 0) };
                tab.Pressed += () =>
                {
                    _tab = index;
                    Say("");
                };
                bar.AddChild(tab);
            }
            AddButton(bar, "BackButton", "Wróć na mapę", () => GetTree().ChangeSceneToFile("res://scenes/Exploration.tscn"));

            PanelContainer panel = new() { SizeFlagsVertical = SizeFlags.ExpandFill };
            window.AddChild(panel);
            VBoxContainer content = new();
            content.AddThemeConstantOverride("separation", 10);
            panel.AddChild(content);
            _message = new Label { Name = "GmMessage", ThemeTypeVariation = "SideTitle", AutowrapMode = TextServer.AutowrapMode.WordSmart };
            content.AddChild(_message);
            ScrollContainer scroll = new() { SizeFlagsVertical = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
            content.AddChild(scroll);
            _body = new VBoxContainer { Name = "GmBody", SizeFlagsHorizontal = SizeFlags.ExpandFill };
            _body.AddThemeConstantOverride("separation", 10);
            scroll.AddChild(_body);

            _picker = OptionPicker.AddTo(this);
            Refresh();
        }

        // ---------- klocki interfejsu ----------

        private void Say(string text)
        {
            _message.Text = text;
            CampaignStorage.Save();
            Refresh();
        }

        private void Refresh()
        {
            foreach (Node child in _body.GetChildren())
            {
                _body.RemoveChild(child);
                child.QueueFree();
            }
            switch (_tab)
            {
                case 0:
                    ShowParty();
                    break;
                case 1:
                    ShowEncounters();
                    break;
                case 2:
                    ShowQuests();
                    break;
                case 3:
                    ShowWorld();
                    break;
                default:
                    ShowChecks();
                    break;
            }
        }

        private static Button AddButton(Container parent, string name, string text, Action pressed, bool enabled = true)
        {
            Button button = new() { Name = name, Text = text, Disabled = !enabled, SizeFlagsVertical = SizeFlags.ShrinkCenter };
            button.Pressed += pressed;
            parent.AddChild(button);
            return button;
        }

        private static HFlowContainer Row(Container parent, string text = null)
        {
            HFlowContainer row = new();
            row.AddThemeConstantOverride("h_separation", 10);
            row.AddThemeConstantOverride("v_separation", 6);
            parent.AddChild(row);
            if (text != null)
                row.AddChild(new Label { Text = text, CustomMinimumSize = new Vector2(150, 0), SizeFlagsVertical = SizeFlags.ShrinkCenter });
            return row;
        }

        private void Heading(Container parent, string text)
        {
            parent.AddChild(new HSeparator());
            parent.AddChild(new Label { Text = text, ThemeTypeVariation = "SideTitle" });
        }

        private static void Note(Container parent, string text) => parent.AddChild(new Label { Text = text, AutowrapMode = TextServer.AutowrapMode.WordSmart, SizeFlagsHorizontal = SizeFlags.ExpandFill });

        private static SpinBox Number(Container parent, string name, int value, int min, int max, Action<int> changed, string suffix = "")
        {
            SpinBox box = new() { Name = name, MinValue = min, MaxValue = max, Value = value, Suffix = suffix, CustomMinimumSize = new Vector2(130, 0) };
            box.ValueChanged += v => changed((int)v);
            parent.AddChild(box);
            return box;
        }

        private static void Choice<T>(Container parent, string name, IReadOnlyList<(string Text, T Value)> options, T chosen, Action<T> changed)
        {
            OptionButton button = new() { Name = name };
            for (int i = 0; i < options.Count; i++)
            {
                button.AddItem(options[i].Text);
                if (EqualityComparer<T>.Default.Equals(options[i].Value, chosen))
                    button.Select(i);
            }
            button.ItemSelected += index => changed(options[(int)index].Value);
            parent.AddChild(button);
        }

        private static LineEdit TextField(Container parent, string name, string value, string hint, float width, Action<string> changed)
        {
            LineEdit field = new() { Name = name, Text = value, PlaceholderText = hint, CustomMinimumSize = new Vector2(width, 0) };
            field.TextChanged += text => changed(text);
            parent.AddChild(field);
            return field;
        }

        private void TargetChoice(Container parent)
        {
            List<(string, CharacterCore)> options = [("Cała drużyna", null), .. _campaign.Party.Select(m => (m.Name, m))];
            Choice(parent, "TargetOption", options, _target, member => _target = member);
        }

        private IEnumerable<CharacterCore> Targets => _target == null ? _campaign.Party : [_target];
        private string TargetName => _target?.Name ?? "Drużyna";

        // ---------- drużyna ----------

        private void ShowParty()
        {
            foreach (CharacterCore m in _campaign.Party)
            {
                string state = m.Health.IsDead ? "nie żyje" : $"HP {m.Health.CurrentHp}/{m.Health.MaxHp}";
                Note(_body, $"{m.Name}, {m.ClassID}, poziom {m.Level}, XP {m.Experience}/{Progression.ExperiencePerLevel}, {state}, Hero Points {m.Health.HeroPoints}, Wounded {m.Health.Wounded}");
            }
            Note(_body, $"Sakiewka: {UiText.Money(_campaign.Hero.Silver)}");

            Heading(_body, "Nagrody i stan");
            TargetChoice(Row(_body, "Dla kogo"));
            HFlowContainer amount = Row(_body, "Ile");
            Number(amount, "AmountInput", _amount, 0, MaxNumber, v => _amount = v);
            AddButton(amount, "GiveXp", "Dodaj XP", () =>
            {
                int levels = _campaign.GmExperience(_target, _amount);
                Say($"{TargetName}: +{_amount} XP{(levels > 0 ? $", awans o {levels}" : "")}.");
            });
            AddButton(amount, "HealHp", "Ulecz HP", () => ForTargets(m => Campaign.GmHeal(m, _amount), $"leczenie {_amount} HP"));
            AddButton(amount, "HurtHp", "Zrań", () => ForTargets(m => Campaign.GmHurt(m, _amount), $"obrażenia {_amount} HP"));
            AddButton(amount, "SetHeroPoints", "Ustaw Hero Points", () => ForTargets(m => Campaign.GmHeroPoints(m, _amount), $"Hero Points {Math.Min(_amount, HealthTracker.MaxHeroPoints)}"));
            AddButton(amount, "SetWounded", "Ustaw Wounded", () => ForTargets(m => Campaign.GmWounded(m, Math.Min(_amount, 3)), $"Wounded {Math.Min(_amount, 3)}"));
            AddButton(amount, "GiveGold", "Dodaj gp", () => ChangeMoney(_amount));
            AddButton(amount, "TakeGold", "Zabierz gp", () => ChangeMoney(-_amount));
            HFlowContainer rest = Row(_body, "Odpoczynek");
            AddButton(rest, "RestParty", "Pełny odpoczynek wszystkich, także poległych", () =>
            {
                _campaign.RestInTown();
                Say("Drużyna w pełni odpoczęła.");
            });
            Note(_body, "Poza walką „Zrań” zostawia co najmniej 1 HP. Stany nadaje się w walce, przyciskiem GM przy liczniku rund.");

            Heading(_body, "Przedmioty");
            HFlowContainer items = Row(_body, "Liczba sztuk");
            Number(items, "CountInput", _count, 1, 99, v => _count = v);
            CharacterCore receiver = _target ?? _campaign.Hero;
            AddButton(items, "GiveItem", $"Daj przedmiot ({receiver.Name})...", () => _picker.Open("Przedmiot od GM-a", AllItems(), key =>
            {
                string given = Campaign.GmGive(receiver, key, _count);
                Say(given == null ? "Tego nie da się teraz dać: przedmiot jest już noszony albo jego miejsce jest zajęte." : $"{receiver.Name} dostaje: {given}.");
            }));
            Note(_body, "Broń, pancerz, tarcza i przedmioty noszone trafiają po jednej sztuce. Nowa tarcza zastępuje starą.");
        }

        private void ForTargets(Action<CharacterCore> change, string what)
        {
            foreach (CharacterCore member in Targets.ToList())
                change(member);
            Say($"{TargetName}: {what}.");
        }

        private void ChangeMoney(int gold)
        {
            _campaign.GmSilver(gold * ShopCatalog.SilverPerGold);
            Say($"Sakiewka: {UiText.Money(_campaign.Hero.Silver)}.");
        }

        private static IEnumerable<PickEntry> AllItems()
        {
            PickEntry Entry(string kind, string label, ItemData item, string summary) => new($"{kind}:{item.Name}", $"{label}: {item.Name} ({item.ItemLevel})", ItemText.Describe(item, summary));
            foreach (Consumable item in ItemCatalog.Consumables.OrderBy(c => c.ItemLevel).ThenBy(c => c.Name))
                yield return Entry("consumable", "Zużywalny", item, ItemText.Summary(item));
            foreach (Talisman talisman in ItemCatalog.Talismans.OrderBy(t => t.ItemLevel).ThenBy(t => t.Name))
                yield return Entry("talisman", "Talizman", talisman, ItemText.Summary(talisman));
            foreach (Equipment.Weapon weapon in WeaponList.All.Concat(WeaponList.Magic))
                yield return new PickEntry("weapon:" + weapon.Name, weapon.Special == null ? "Broń: " + weapon.Name : $"Magiczna broń: {weapon.Name} ({weapon.ItemLevel})", ItemText.Describe(weapon));
            foreach (WeaponMaterial material in WeaponMaterial.All)
            {
                for (int grade = 1; grade <= 3; grade++)
                {
                    if (material.Grades[grade - 1] is (int level, _))
                        yield return new PickEntry($"material:{material.Id}@{grade}", $"Materiał broni w ręku: {material.Label}, {ShopControl.GradeText(grade)} ({level})", "Broń, którą postać trzyma, zmienia materiał.");
                }
            }
            foreach (Armor armor in ShopCatalog.Armors)
                yield return new PickEntry("armor:" + armor.Name, "Pancerz: " + armor.Name, $"AC +{armor.AcBonus}, limit ZRĘ {armor.DexCap}, poziom {armor.ItemLevel}" + (armor.Special == null ? "" : $"\n{ItemText.Summary(armor.Special, true)}\n\n{armor.Special.Text}"));
            foreach (ShieldItem shield in ShopCatalog.Shields)
                yield return Entry("shield", "Tarcza", shield, $"AC +{shield.AcBonus}, twardość {shield.Hardness}, {shield.MaxHp} HP{(shield.IsSpecial ? "\n" + ItemText.Summary(shield) : "")}");
            foreach (WornItem worn in ItemCatalog.File.Worn.OrderBy(w => w.ItemLevel).ThenBy(w => w.Name))
                yield return Entry("worn", "Noszony", worn, ItemText.Bonuses(worn));
            foreach (GoodsItem goods in ItemCatalog.File.Goods)
                yield return Entry("goods", goods.Kind, goods, ItemText.Summary(goods));
            foreach (Spell spell in SpellList.All.Where(s => !s.IsCantrip && !s.IsFocus && !s.IsRitual && s.WorksInCombat).OrderBy(s => s.DataRank).ThenBy(s => s.Name))
            {
                SpellItem scroll = new(spell, spell.DataRank);
                yield return new PickEntry("scroll:" + scroll.Key, scroll.ScrollName, SpellText.EntryFor(spell).Details);
            }
        }

        // ---------- starcia ----------

        public static IEnumerable<PickEntry> Bestiary()
        {
            return Campaign.GmBestiary.OrderBy(m => m.Level).ThenBy(m => m.Name).Select(m =>
            {
                Statblock s = MonsterList.StatblockOf(m);
                return new PickEntry(m.Name, $"{m.Name} ({m.Level})", $"[b]{m.Name}[/b]\nHP {s.MaxHp}, AC {s.ArmorClass}, szybkość {s.SpeedFeet} stóp, rozmiar {s.Size}\nFort {UiText.Signed(s.Fortitude)}, Ref {UiText.Signed(s.Reflex)}, Will {UiText.Signed(s.Will)}, Percepcja {UiText.Signed(s.Perception)}\n{UiText.MonsterInfo(s)}");
            });
        }

        // Zagrożenia bez mechaniki GM może postawić w walce jako znacznik i rozstrzygnąć sam
        public static IEnumerable<PickEntry> HazardEntries(bool workingOnly)
        {
            IEnumerable<HazardData> snares = workingOnly ? [] : ItemCatalog.Consumables.Where(c => c.IsSnare).Select(c => HazardList.ByName(c.Name));
            return HazardList.All.Where(h => h.Works || !workingOnly).Concat(snares).Select(h => new PickEntry(h.Name, $"{h.Name} ({h.Level}{(h.IsComplex ? ", złożone" : "")})",
                $"[b]{h.Name}[/b]\n{(h.Works ? "" : "Tylko znacznik na mapie: skutki rozstrzyga GM.\n")}Wykrycie DC {h.StealthDc} ({h.StealthRank}){(h.CanBeBroken ? $", AC {h.ArmorClass}, HP {h.MaxHp}, twardość {h.Hardness}" : "")}\n"
                + $"Rozbrajanie: {string.Join(", ", h.Disables.Select(d => $"{UiText.SkillName(d.Skill)} DC {d.Dc} ({d.Rank})"))}{(h.DisableSuccesses > 1 ? $", sukcesów: {h.DisableSuccesses}" : "")}\n{h.Description}\n{string.Join("\n", h.Texts.Select(t => $"[b]{t[0]}[/b] {t[1]}"))}"));
        }

        public static readonly IReadOnlyList<(string, CreatureAdjustment)> Adjustments =
            [("zwykły", CreatureAdjustment.None), ("elite", CreatureAdjustment.Elite), ("weak", CreatureAdjustment.Weak)];

        private static readonly IReadOnlyList<(string, GmGround)> Grounds =
        [
            ("Teren z mapy", GmGround.Map), ("Równina", GmGround.Plains), ("Las", GmGround.Forest), ("Góry", GmGround.Mountains),
            ("Osada", GmGround.Settlement), ("Sala", GmGround.Hall), ("Twierdza", GmGround.Keep)
        ];

        private GmEncounter Draft() => new() { Name = _encounterName.Trim(), Foes = _foes.ToList(), Hazards = _hazards.ToList(), Ground = _ground, Silver = _ownSilver ? _encounterSilver * ShopCatalog.SilverPerGold : null };

        private string RatingText(IEnumerable<GmFoe> foes, IEnumerable<string> hazards)
        {
            EncounterRating rating = _campaign.RateEncounter(foes, hazards);
            return $"{rating.Experience} XP, {(rating.BeyondExtreme ? "ponad Extreme" : rating.Threat?.ToString() ?? "Trivial")}";
        }

        private void ShowEncounters()
        {
            HFlowContainer head = Row(_body, "Nowe starcie");
            TextField(head, "EncounterName", _encounterName, "Nazwa", 320, t => _encounterName = t);
            Choice(head, "GroundOption", Grounds, _ground, g => _ground = g);
            CheckBox own = new() { Name = "OwnSilver", Text = "Własny skarb:", ButtonPressed = _ownSilver };
            own.Toggled += on => _ownSilver = on;
            head.AddChild(own);
            Number(head, "EncounterSilver", _encounterSilver, 0, MaxNumber, v => _encounterSilver = v, "gp");

            for (int i = 0; i < _foes.Count; i++)
            {
                int index = i;
                GmFoe foe = _foes[i];
                HFlowContainer row = Row(_body);
                row.AddChild(new Label { Text = $"{foe.Name}, poziom {MonsterList.ByName(foe.Name).Adjusted(foe.Adjustment).Level}", CustomMinimumSize = new Vector2(360, 0), SizeFlagsVertical = SizeFlags.ShrinkCenter });
                Number(row, "FoeCount" + i, foe.Count, 1, Campaign.MaxGmFoes, v =>
                {
                    _foes[index] = _foes[index] with { Count = v };
                    ShowRating();
                }, "szt.");
                Choice(row, "FoeAdjustment" + i, Adjustments, foe.Adjustment, a =>
                {
                    _foes[index] = _foes[index] with { Adjustment = a };
                    Refresh();
                });
                AddButton(row, "FoeRemove" + i, "Usuń", () =>
                {
                    _foes.RemoveAt(index);
                    Refresh();
                });
            }

            for (int i = 0; i < _hazards.Count; i++)
            {
                int index = i;
                HFlowContainer row = Row(_body);
                row.AddChild(new Label { Text = $"Zagrożenie: {_hazards[i]}, poziom {HazardList.ByName(_hazards[i]).Level}", CustomMinimumSize = new Vector2(360, 0), SizeFlagsVertical = SizeFlags.ShrinkCenter });
                AddButton(row, "HazardRemove" + i, "Usuń", () =>
                {
                    _hazards.RemoveAt(index);
                    Refresh();
                });
            }

            _body.AddChild(new Label { Name = "RatingLabel", ThemeTypeVariation = "SideTitle" });
            ShowRating();
            HFlowContainer actions = Row(_body);
            AddButton(actions, "AddFoe", "Dodaj potwora...", () => _picker.Open("Monster Core", Bestiary(), name =>
            {
                _foes.Add(new GmFoe(name));
                Refresh();
            }));
            AddButton(actions, "AddHazard", "Dodaj zagrożenie...", () => _picker.Open("Zagrożenia z GM Core", HazardEntries(true), name =>
            {
                if (_hazards.Count >= Campaign.MaxGmHazards)
                {
                    Say($"W starciu zmieszczą się najwyżej {Campaign.MaxGmHazards} zagrożenia.");
                    return;
                }
                _hazards.Add(name);
                Refresh();
            }));
            AddButton(actions, "SaveEncounter", "Zapisz starcie", () => Say(_campaign.SaveGmEncounter(Draft()) ?? "Starcie zapisane."));
            AddButton(actions, "FightDraft", "Walcz teraz", () => Fight(_campaign.GmPlan(Draft())));
            AddButton(actions, "ClearDraft", "Wyczyść", () =>
            {
                _foes.Clear();
                _hazards.Clear();
                _encounterName = "";
                Refresh();
            });
            AddButton(actions, "RandomFight", "Losowe starcie z terenu", () => Fight(_campaign.GmAmbush()));

            Heading(_body, "Zapisane starcia");
            if (_campaign.GmEncounters.Count == 0)
                Note(_body, "Jeszcze żadnego. Zapisane starcie można też podpiąć pod zlecenie.");
            foreach (GmEncounter saved in _campaign.GmEncounters)
            {
                HFlowContainer row = Row(_body);
                row.AddChild(new Label { Text = $"{saved.Name}: {string.Join(", ", saved.Foes.Select(f => $"{f.Count}x {f.Name}{(f.Adjustment == CreatureAdjustment.None ? "" : f.Adjustment == CreatureAdjustment.Elite ? " elite" : " weak")}").Concat(saved.Hazards))} ({RatingText(saved.Foes, saved.Hazards)})", SizeFlagsVertical = SizeFlags.ShrinkCenter });
                AddButton(row, "FightSaved", "Walcz teraz", () => Fight(_campaign.GmPlan(saved)));
                AddButton(row, "EditSaved", "Edytuj", () =>
                {
                    (_encounterName, _ground, _ownSilver, _encounterSilver) = (saved.Name, saved.Ground, saved.Silver != null, (saved.Silver ?? 0) / ShopCatalog.SilverPerGold);
                    _foes.Clear();
                    _foes.AddRange(saved.Foes);
                    _hazards.Clear();
                    _hazards.AddRange(saved.Hazards);
                    Refresh();
                });
                AddButton(row, "RemoveSaved", "Usuń", () =>
                {
                    _campaign.RemoveGmEncounter(saved.Name);
                    Say($"Usunięte starcie: {saved.Name}.");
                });
            }
        }

        private void ShowRating()
        {
            int count = _foes.Sum(f => f.Count);
            _body.GetNode<Label>("RatingLabel").Text = $"Trudność dla drużyny na poziomie {_campaign.PartyLevel}: {RatingText(_foes, _hazards)}. Potworów: {count} z najwyżej {Campaign.MaxGmFoes}.";
        }

        private void Fight(EncounterPlan plan)
        {
            if (plan == null || !_campaign.Living.Any())
            {
                Say(plan == null ? "Najpierw dodaj potwora." : "Nie ma kto walczyć.");
                return;
            }
            CampaignStorage.Save();
            GameSession.PendingPlan = plan;
            GetTree().ChangeSceneToFile("res://scenes/Encounter.tscn");
        }

        // ---------- zlecenia ----------

        private WorldMapCanvas MapPicker(Container parent)
        {
            WorldMapCanvas map = new() { Name = "GmMap", Map = _campaign.Map, Campaign = _campaign, Marked = _cell, CustomMinimumSize = new Vector2(780, 520) };
            map.CellClicked += (x, y) => PickCell(x, y);
            parent.AddChild(map);
            return map;
        }

        public void PickCell(int x, int y)
        {
            _cell = (x, y);
            Refresh();
        }

        private string CellText()
        {
            string place = _campaign.SiteAt(_cell.X, _cell.Y)?.Name ?? WorldMapCanvas.NameFor(_campaign.Map[_cell.X, _cell.Y]);
            return $"Wybrane pole: {_cell.X}, {_cell.Y} ({place}). Kliknij mapę, żeby je zmienić.";
        }

        private void ShowQuests()
        {
            HBoxContainer columns = new();
            columns.AddThemeConstantOverride("separation", 24);
            _body.AddChild(columns);
            VBoxContainer form = new() { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            form.AddThemeConstantOverride("separation", 8);
            columns.AddChild(form);
            VBoxContainer side = new();
            columns.AddChild(side);
            MapPicker(side);
            Note(side, CellText());

            HFlowContainer kind = Row(form, "Rodzaj");
            Choice(kind, "KindOption", Enum.GetValues<QuestKind>().Select(k => (Quest.NameOf(k), k)).ToList(), _kind, k =>
            {
                _kind = k;
                Refresh();
            });
            TextField(kind, "QuestTitle", _title, "Tytuł", 380, t => _title = t);
            TextEdit text = new() { Name = "QuestText", Text = _text, PlaceholderText = "Opis dla graczy", CustomMinimumSize = new Vector2(0, 90), WrapMode = TextEdit.LineWrappingMode.Boundary };
            text.TextChanged += () => _text = text.Text;
            form.AddChild(text);
            Choice(Row(form, "Kto zleca"), "TownOption", [("Od razu dla drużyny", null), .. _campaign.Sites.Where(s => s.Kind == SiteKind.Town).Select(s => ("Tablica: " + s.Name, s.Name))], _questTown, t => _questTown = t);

            if (_kind == QuestKind.Hunt)
                Choice(Row(form, "Starcie"), "EncounterOption", [("Losowe z terenu", null), .. _campaign.GmEncounters.Select(e => (e.Name, e.Name))], _questEncounter, e => _questEncounter = e);
            if (_kind == QuestKind.Challenge)
            {
                HFlowContainer dc = Row(form, "Poziom i trudność");
                Number(dc, "QuestLevel", _questLevel, 0, 20, v =>
                {
                    _questLevel = v;
                    Refresh();
                });
                Choice(dc, "DifficultyOption", Difficulties.Select(d => (d.Name, d.Shift)).ToList(), _difficulty, d =>
                {
                    _difficulty = d;
                    Refresh();
                });
                dc.AddChild(new Label { Text = $"DC {Check.LevelDc(_questLevel) + _difficulty}", SizeFlagsVertical = SizeFlags.ShrinkCenter });
                HFlowContainer skills = Row(form);
                foreach (SkillName skill in Enum.GetValues<SkillName>())
                {
                    CheckBox box = new() { Name = "Skill" + skill, Text = UiText.SkillName(skill), ButtonPressed = _skills.Contains(skill) };
                    box.Toggled += on => _ = on ? _skills.Add(skill) : _skills.Remove(skill);
                    skills.AddChild(box);
                }
                Note(form, "Dwa sukcesy przed dwiema porażkami, każda umiejętność raz.");
            }

            HFlowContainer reward = Row(form, "Nagroda");
            Number(reward, "QuestSilver", _questSilver, 0, MaxNumber, v => _questSilver = v, "gp");
            Number(reward, "QuestExperience", _questExperience, 0, MaxNumber, v => _questExperience = v, "XP");
            CheckBox hero = new() { Name = "QuestHeroPoint", Text = "Hero Point", ButtonPressed = _questHeroPoint };
            hero.Toggled += on => _questHeroPoint = on;
            reward.AddChild(hero);
            AddButton(reward, "QuestItem", _questItem == null ? "Przedmiot..." : _questItem, () => _picker.Open("Przedmiot w nagrodę", AllItems().Where(i => i.Value.StartsWith("consumable:")), key =>
            {
                _questItem = key["consumable:".Length..];
                Refresh();
            }));
            if (_questItem != null)
                AddButton(reward, "QuestItemClear", "Bez przedmiotu", () =>
                {
                    _questItem = null;
                    Refresh();
                });
            AddButton(Row(form), "AddQuest", "Dodaj zlecenie", AddQuest);

            Heading(form, "Zlecenia w grze");
            foreach (Quest quest in _campaign.Quests.Concat(_campaign.PostedQuests).ToList())
            {
                bool active = _campaign.Quests.Contains(quest);
                HFlowContainer row = Row(form);
                row.AddChild(new Label { Text = $"{quest.Name}, pole {quest.X}, {quest.Y}, {(active ? "przyjęte" : "tablica: " + quest.Town)}", SizeFlagsVertical = SizeFlags.ShrinkCenter });
                if (active)
                    AddButton(row, "FinishQuest", "Zalicz", () => Say(_campaign.GmFinishQuest(quest.Id)?.Text ?? "Tego zlecenia już nie ma."));
                if (quest.FromGm)
                    AddButton(row, "RemoveQuest", "Usuń", () =>
                    {
                        _campaign.RemoveGmQuest(quest.Id);
                        Say($"Usunięte zlecenie: {quest.Name}.");
                    });
            }
        }

        private void AddQuest()
        {
            Quest quest = new()
            {
                Id = _campaign.NextGmQuestId(), FromGm = true, Kind = _kind, Title = _title.Trim(), Text = string.IsNullOrWhiteSpace(_text) ? null : _text.Trim(), Town = _questTown,
                X = _cell.X, Y = _cell.Y, Level = _questLevel, Dc = _kind == QuestKind.Challenge ? Check.LevelDc(_questLevel) + _difficulty : null,
                Skills = _kind == QuestKind.Challenge ? _skills.OrderBy(s => s).ToList() : new List<SkillName>(),
                Silver = _questSilver * ShopCatalog.SilverPerGold, Experience = _questExperience, HeroPoint = _questHeroPoint, Item = _questItem,
                Encounter = _kind == QuestKind.Hunt ? _campaign.GmEncounters.FirstOrDefault(e => e.Name == _questEncounter) : null
            };
            string refusal = _campaign.AddGmQuest(quest);
            if (refusal == null)
                (_title, _text) = ("", "");
            Say(refusal ?? $"Dodane zlecenie: {quest.Name}.");
        }

        // ---------- świat ----------

        private void ShowWorld()
        {
            HBoxContainer columns = new();
            columns.AddThemeConstantOverride("separation", 24);
            _body.AddChild(columns);
            VBoxContainer controls = new() { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            controls.AddThemeConstantOverride("separation", 10);
            columns.AddChild(controls);
            MapPicker(columns);

            Note(controls, CellText());
            AddButton(Row(controls), "MoveParty", "Przenieś tu drużynę", () =>
            {
                bool moved = _campaign.GmMoveParty(_cell.X, _cell.Y);
                Say(moved ? $"Drużyna jest na polu {_cell.X}, {_cell.Y}." : "Na tym polu nie da się stanąć.");
            }, _campaign.CanWalk(_cell.X, _cell.Y));
            CheckBox ambushes = new() { Name = "AmbushCheck", Text = "Losowe zasadzki w drodze i w obozie", ButtonPressed = !_campaign.AmbushesOff };
            ambushes.Toggled += on =>
            {
                _campaign.AmbushesOff = !on;
                CampaignStorage.Save();
            };
            controls.AddChild(ambushes);

            Heading(controls, "Leża");
            foreach (Site lair in _campaign.Sites.Where(s => s.Kind == SiteKind.Lair))
            {
                bool cleared = _campaign.IsCleared(lair);
                HFlowContainer row = Row(controls);
                row.AddChild(new Label { Text = $"{lair.Name}, pole {lair.X}, {lair.Y}: {(cleared ? "oczyszczone" : "zajęte")}", CustomMinimumSize = new Vector2(420, 0), SizeFlagsVertical = SizeFlags.ShrinkCenter });
                AddButton(row, "ToggleLair", cleared ? "Zasiedl od nowa" : "Oznacz jako oczyszczone", () =>
                {
                    _campaign.GmSetCleared(lair, !cleared);
                    Say($"{lair.Name}: {(cleared ? "znów zajęte" : "oczyszczone")}.");
                });
            }
        }

        // ---------- testy ----------

        private void ShowChecks()
        {
            HFlowContainer who = Row(_body, "Kto rzuca");
            TargetChoice(who);
            Choice(who, "StatOption", [("Umiejętność", GmStat.Skill), ("Percepcja", GmStat.Perception), ("Fortitude", GmStat.Fortitude), ("Reflex", GmStat.Reflex), ("Will", GmStat.Will)], _stat, s =>
            {
                _stat = s;
                Refresh();
            });
            if (_stat == GmStat.Skill)
                Choice(who, "SkillOption", Enum.GetValues<SkillName>().Select(s => (UiText.SkillName(s), s)).ToList(), _skill, s => _skill = s);

            HFlowContainer dc = Row(_body, "DC");
            Number(dc, "DcInput", _dc, 0, 60, v => _dc = v);
            AddButton(dc, "RollCheck", "Rzuć", () =>
            {
                string what = _stat == GmStat.Skill ? UiText.SkillName(_skill) : _stat == GmStat.Perception ? "Percepcja" : _stat.ToString();
                string lines = string.Join("\n", _campaign.GmCheck(_target, _stat, _skill, _dc).Select(r => $"{r.Member.Name}, {what}: {r.Roll.Natural} {UiText.Signed(r.Bonus)} = {r.Roll.Total} przeciw DC {_dc}, {DegreeText(r.Roll.Degree)}"));
                _results = lines + (_results == "" ? "" : "\n\n" + _results);
                Refresh();
            });
            HFlowContainer level = Row(_body, "DC z poziomu");
            Number(level, "LevelInput", _questLevel, 0, 20, v => _questLevel = v);
            Choice(level, "CheckDifficulty", Difficulties.Select(d => (d.Name, d.Shift)).ToList(), _difficulty, d => _difficulty = d);
            AddButton(level, "UseLevelDc", "Ustaw", () => SetDc(Check.LevelDc(_questLevel) + _difficulty));
            HFlowContainer simple = Row(_body, "Proste DC");
            foreach ((string name, int value) in new[] { ("Untrained", 10), ("Trained", 15), ("Expert", 20), ("Master", 30), ("Legendary", 40) })
                AddButton(simple, "Dc" + value, $"{name} {value}", () => SetDc(value));

            Heading(_body, "Wyniki");
            Label results = new() { Name = "Results", Text = _results == "" ? "Jeszcze bez rzutów." : _results };
            _body.AddChild(results);
        }

        private void SetDc(int dc)
        {
            _dc = dc;
            Refresh();
        }

        public static string DegreeText(DegreeOfSuccess degree)
        {
            return degree switch
            {
                DegreeOfSuccess.CriticalSuccess => "krytyczny sukces",
                DegreeOfSuccess.Success => "sukces",
                DegreeOfSuccess.Failure => "porażka",
                _ => "krytyczna porażka"
            };
        }
    }
}
