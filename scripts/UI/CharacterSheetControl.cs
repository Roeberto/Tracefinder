using System.Collections.Generic;
using System.Linq;
using Godot;
using Tracefinder.Art;
using Tracefinder.Character;
using Tracefinder.Items;
using Tracefinder.World;

namespace Tracefinder.UI
{
    public partial class CharacterSheetControl : Control
    {
        private static readonly PackedScene SkillRowScene = GD.Load<PackedScene>("res://scenes/ui/SkillRow.tscn");

        private CharacterCore _character;
        private ClassStats _class;
        private readonly Dictionary<SkillName, SkillRow> _skillRows = new();

        private OptionPicker _picker;
        private TextureRect _portrait;

        public override void _Ready()
        {
            _picker = OptionPicker.AddTo(this);
            _character = GameSession.CurrentCharacter();
            _class = GameSession.CharacterClass;
            if (_character.Health.MaxHp == 0)
                _character.InitializeHealth(_class);

            bool inCampaign = GameSession.Campaign != null;
            Button back = GetNode<Button>("%MenuButton");
            back.Text = inCampaign ? "Wróć na mapę" : "Menu";
            back.Pressed += () => GetTree().ChangeSceneToFile(inCampaign ? "res://scenes/Exploration.tscn" : "res://scenes/MainMenu.tscn");
            // W kampanii HP i Hero Pointy zmieniają się tylko w grze, a nie ręcznie z arkusza
            foreach (string path in new[] { "%EditButton", "%RestButton", "%HeroPlus", "%HeroMinus", "%HealButton", "%DamageButton", "%HpAmount" })
                GetNode<Control>(path).Visible = !inCampaign;
            GetNode<Button>("%EditButton").Pressed += () => GetTree().ChangeSceneToFile("res://scenes/CharacterCreator.tscn");
            GetNode<Button>("%LevelUpButton").Pressed += () => GetTree().ChangeSceneToFile("res://scenes/LevelUp.tscn");
            GetNode<Button>("%RestButton").Pressed += () => Change(() => _character.Rest());
            GetNode<Button>("%HealButton").Pressed += () => Change(() => _character.Health.HealDamage(Amount()));
            GetNode<Button>("%DamageButton").Pressed += () => Change(() => _character.Health.TakeDamage(Amount()));
            GetNode<Button>("%HeroPlus").Pressed += () => Change(() => _character.Health.GainHeroPoint());
            GetNode<Button>("%HeroMinus").Pressed += () => Change(() => _character.Health.SpendHeroPoint());

            VBoxContainer skills = GetNode<VBoxContainer>("%SkillsList");
            foreach (SkillName skill in SkillCatalog.All)
            {
                SkillRow row = SkillRowScene.Instantiate<SkillRow>();
                skills.AddChild(row);
                _skillRows[skill] = row;
            }

            _portrait = GetNode<TextureRect>("%PortraitImage");
            _portrait.TextureFilter = TextureFilterEnum.Nearest;
            AppearanceEditor editor = AppearanceEditor.AddTo(this);
            Button look = new() { Name = "LookButton", Text = "Wygląd", ThemeTypeVariation = "DarkButton" };
            look.Pressed += () => editor.Open(_character, () => Change(() => CharacterStorage.SaveIfAlreadyStored(_character)));
            GetNode<Button>("%LevelUpButton").AddSibling(look);

            PartyTabs.AddTo(GetNode<Control>("Margin/Window"), () => GetTree().ReloadCurrentScene());
            Refresh();
        }

        private int Amount()
        {
            return (int)GetNode<SpinBox>("%HpAmount").Value;
        }

        private void Change(System.Action action)
        {
            action();
            Refresh();
        }

        private void Refresh()
        {
            string ancestry = _character.Ancestry?.Name ?? "Bez rodowodu";
            GetNode<Label>("%NameLabel").Text = _character.Name.Length > 0 ? _character.Name : "Bezimienny";
            GetNode<Label>("%PortraitLetter").Text = _character.Name.Length > 0 ? _character.Name.Substring(0, 1).ToUpperInvariant() : "?";
            GetNode<Label>("%SubtitleLabel").Text = _character.Background != null ? $"{ancestry} {_class.Name}, {_character.Background.Name}" : $"{ancestry} {_class.Name}";
            GetNode<Label>("%LevelLabel").Text = $"Poziom {_character.Level}\n{_character.Experience} z {Progression.ExperiencePerLevel} XP";
            _portrait.Texture = SpriteArt.Portrait(Looks.Of(_character));

            int pending = LevelUp.PendingChoices(_character, _class);
            GetNode<Button>("%LevelUpButton").Text = pending > 0 ? $"Rozwój ({pending})" : "Rozwój";

            foreach (AbilityScore ability in System.Enum.GetValues<AbilityScore>())
                GetNode<AbilityCard>($"%{ability}Card").SetValues(UiText.AbilityName(ability), _character.GetScore(ability), _character.AbilityModifier(ability));

            GetNode<Label>("%SpeedValue").Text = _character.SpeedFeet.ToString();
            GetNode<Label>("%HeroValue").Text = UiText.Pips(_character.Health.HeroPoints, HealthTracker.MaxHeroPoints);

            HealthTracker health = _character.Health;
            GetNode<Label>("%HpValue").Text = $"{health.CurrentHp} / {health.MaxHp}";
            ProgressBar bar = GetNode<ProgressBar>("%HpBar");
            bar.MaxValue = System.Math.Max(health.MaxHp, 1);
            bar.Value = health.CurrentHp;

            int level = _character.Level;
            GetNode<SaveRow>("%FortitudeRow").SetValues(_character.StatRank(_class, ProficiencyStat.Fortitude), "Fortitude", _character.ComputeFortitude(_class));
            GetNode<SaveRow>("%ReflexRow").SetValues(_character.StatRank(_class, ProficiencyStat.Reflex), "Reflex", _character.ComputeReflex(_class));
            GetNode<SaveRow>("%WillRow").SetValues(_character.StatRank(_class, ProficiencyStat.Will), "Will", _character.ComputeWill(_class));
            GetNode<SaveRow>("%PerceptionRow").SetValues(_character.StatRank(_class, ProficiencyStat.Perception), "Percepcja", _character.ComputePerception(_class));
            GetNode<Label>("%VisionLabel").Text = VisionText();

            FillProficiencies(level);
            foreach (KeyValuePair<SkillName, SkillRow> pair in _skillRows)
            {
                pair.Value.SetValues(
                    _character.GetSkillRank(pair.Key, _class),
                    UiText.AbilityShort(SkillCatalog.KeyAbilityFor(pair.Key)),
                    UiText.SkillName(pair.Key),
                    _character.ComputeSkillBonus(pair.Key, _class));
            }

            GetNode<Label>("%InitiativeValue").Text = UiText.Signed(_character.ComputeInitiative(_class));
            GetNode<Label>("%AcValue").Text = _character.ComputeMaxAc(_class).ToString();
            GetNode<Label>("%ClassDcValue").Text = _character.ComputeClassDc(_class).ToString();
            GetNode<Label>("%ConditionsLabel").Text = ConditionsText(health);

            FillActions();
            FillInventory();
            FillFeatures();
        }

        private string VisionText()
        {
            switch (_character.Ancestry?.Vision)
            {
                case Vision.Darkvision:
                    return "Widzenie w ciemności";
                case Vision.LowLight:
                    return "Widzenie w słabym świetle";
                default:
                    return "Zwykłe widzenie";
            }
        }

        private static string ConditionsText(HealthTracker health)
        {
            if (health.IsDead)
                return "Martwy";
            List<string> conditions = new();
            if (health.IsUnconscious)
                conditions.Add("Nieprzytomny");
            if (health.Dying > 0)
                conditions.Add($"Dying {health.Dying}");
            if (health.Wounded > 0)
                conditions.Add($"Wounded {health.Wounded}");
            return conditions.Count > 0 ? string.Join(", ", conditions) : "Brak aktywnych stanów";
        }

        private void FillProficiencies(int level)
        {
            VBoxContainer list = GetNode<VBoxContainer>("%ProficienciesList");
            Clear(list);
            AddRow(list, "Proste bronie", _character.StatRank(_class, ProficiencyStat.SimpleWeapons));
            AddRow(list, "Wojskowe bronie", _character.StatRank(_class, ProficiencyStat.MartialWeapons));
            AddRow(list, "Zaawansowane bronie", _character.StatRank(_class, ProficiencyStat.AdvancedWeapons));
            AddRow(list, "Ataki bez broni", _character.StatRank(_class, ProficiencyStat.UnarmedAttacks));
            AddRow(list, "Bez pancerza", _character.StatRank(_class, ProficiencyStat.Unarmored));
            AddRow(list, "Lekkie pancerze", _character.StatRank(_class, ProficiencyStat.LightArmor));
            AddRow(list, "Średnie pancerze", _character.StatRank(_class, ProficiencyStat.MediumArmor));
            AddRow(list, "Ciężkie pancerze", _character.StatRank(_class, ProficiencyStat.HeavyArmor));
            if (_class.SpellcastingProficiency != ProficiencyRank.Untrained)
                AddRow(list, "Zaklęcia", _character.StatRank(_class, ProficiencyStat.Spellcasting));
            AddRow(list, "Class DC", _character.StatRank(_class, ProficiencyStat.ClassDc));
        }

        private static void AddRow(VBoxContainer list, string title, ProficiencyRank rank)
        {
            HBoxContainer row = new();
            row.AddChild(new Label { Text = title, SizeFlagsHorizontal = SizeFlags.ExpandFill });
            row.AddChild(new Label { Text = rank.ToString() });
            list.AddChild(row);
        }

        private void FillActions()
        {
            VBoxContainer list = GetNode<VBoxContainer>("%ActionsList");
            Clear(list);
            CarriedWeapon weapon = _character.EquippedWeapon;
            if (weapon == null)
            {
                list.AddChild(new Label { Text = "Postać nie ma założonej broni. Załóż ją w zakładce Ekwipunek." });
                return;
            }

            int attack = _character.ComputeAttackBonus(weapon, _class);
            int damage = _character.ComputeDamageBonus(weapon.Template);
            string text = $"{weapon.Name}: atak {UiText.Signed(attack)}, obrażenia {UiText.DamageText(weapon.Template, damage, weapon.StrikingRune)} ({weapon.CurrentDamageType})";
            list.AddChild(new Label { Text = text, AutowrapMode = TextServer.AutowrapMode.WordSmart });

            string traits = UiText.TraitList(weapon.Template);
            if (traits.Length > 0)
                list.AddChild(new Label { Text = $"Cechy: {traits}", AutowrapMode = TextServer.AutowrapMode.WordSmart });

            list.AddChild(new Label { Text = "Kolejne ataki w turze mają karę MAP: -5 i -10, a przy Agile -4 i -8." });
            FillSpells(list);
        }

        private void FillSpells(VBoxContainer list)
        {
            List<Spell> spells = Spellcasting.FocusSpells(_character, _class).Concat(Spellcasting.Known(_character, _class)).Distinct().ToList();
            if (spells.Count == 0)
                return;

            list.AddChild(new HSeparator());
            list.AddChild(new Label { Text = $"Zaklęcia: atak {UiText.Signed(_character.ComputeSpellAttack(_class))}, DC {_character.ComputeSpellDc(_class)}" });
            List<string> slots = new();
            for (int rank = 1; rank <= SpellSlots.HighestRank(_character.Level); rank++)
                slots.Add($"ranga {rank}: {_character.FreeSlots(rank)}");
            int focus = Spellcasting.FocusPoints(_character, _class);
            if (focus > 0)
                slots.Add($"skupienie: {_character.FreeFocusPoints(_class)} z {focus}");
            if (_class.Name == ClassList.Cleric.Name)
                slots.Add($"Divine Font: {_character.FreeFontSlots(_class)}");
            list.AddChild(new Label { Text = "Wolne sloty: " + string.Join(", ", slots) });
            foreach (Spell spell in spells)
            {
                Button button = new() { Text = $"{spell.Name} ({SpellText.Rank(spell)}, {SpellText.Actions(spell)}){(spell.WorksInCombat ? "" : ", bez działania")}", Alignment = HorizontalAlignment.Left, ClipText = true };
                button.Pressed += () => _picker.Open(spell.Name, new[] { SpellText.EntryFor(spell) }, _ => { });
                list.AddChild(button);
            }
        }

        private void FillInventory()
        {
            VBoxContainer list = GetNode<VBoxContainer>("%InventoryList");
            Clear(list);
            list.AddChild(new Label { Text = $"Sakiewka: {UiText.Money(_character.Silver)}" });
            foreach (CarriedWeapon weapon in _character.Inventory)
            {
                HBoxContainer row = new();
                row.AddChild(new Label { Text = weapon.FullName, SizeFlagsHorizontal = SizeFlags.ExpandFill, AutowrapMode = TextServer.AutowrapMode.WordSmart });
                bool equipped = weapon == _character.EquippedWeapon;
                Button button = new() { Text = equipped ? "Założona" : "Załóż", Disabled = equipped };
                CarriedWeapon captured = weapon;
                bool off = weapon == _character.OffHandWeapon;
                if (off || _character.EquippedWeapon != null && _character.OffHandRefusal(weapon) == null)
                {
                    Button second = new() { Text = off ? "Odłóż" : "Druga ręka" };
                    second.Pressed += () => Change(() =>
                    {
                        _character.OffHandWeapon = off ? null : captured;
                        CharacterStorage.SaveIfAlreadyStored(_character);
                    });
                    row.AddChild(second);
                }
                button.Pressed += () => Change(() =>
                {
                    _character.Wield(captured);
                    CharacterStorage.SaveIfAlreadyStored(_character);
                });
                row.AddChild(button);
                list.AddChild(row);
            }

            foreach (Armor armor in _character.OwnedArmors)
            {
                HBoxContainer row = new();
                row.AddChild(new Label { Text = $"{armor.Name} (AC +{armor.AcBonus + (_character.ArmorRuneSets.GetValueOrDefault(armor.Name)?.Potency ?? 0)}, limit ZRĘ {armor.DexCap})", SizeFlagsHorizontal = SizeFlags.ExpandFill });
                bool worn = armor == _character.EquippedArmor;
                Button button = new() { Text = worn ? "Założony" : "Załóż", Disabled = worn };
                Armor captured = armor;
                button.Pressed += () => Change(() =>
                {
                    _character.EquippedArmor = captured;
                    CharacterStorage.SaveIfAlreadyStored(_character);
                });
                row.AddChild(button);
                list.AddChild(row);
            }

            if (_character.Handwraps != null)
                list.AddChild(new Label { Text = _character.Handwraps.FullName, AutowrapMode = TextServer.AutowrapMode.WordSmart });
            if (_character.HasShield)
            {
                HBoxContainer row = new();
                row.AddChild(new Label { Text = $"{_character.Shield.Name}: {_character.ShieldHp} z {_character.ShieldMaxHp} HP{(_character.ShieldInHand ? "" : ", schowana")}", SizeFlagsHorizontal = SizeFlags.ExpandFill, AutowrapMode = TextServer.AutowrapMode.WordSmart });
                Button stow = new() { Text = _character.ShieldStowed ? "Noś w ręku" : "Schowaj" };
                stow.Pressed += () => Change(() =>
                {
                    _character.ShieldStowed = !_character.ShieldStowed;
                    CharacterStorage.SaveIfAlreadyStored(_character);
                });
                row.AddChild(stow);
                list.AddChild(row);
            }
            GearRows.Fill(list, _character, _class, () => Change(() => CharacterStorage.SaveIfAlreadyStored(_character)));
            foreach (WornItem item in _character.Worn)
                list.AddChild(new Label { Text = $"{item.Name}: {ItemText.Bonuses(item)}", AutowrapMode = TextServer.AutowrapMode.WordSmart });
            if (_character.Goods.Count > 0)
                list.AddChild(new Label { Text = "Dobytek: " + string.Join(", ", _character.Goods.Select(g => $"{g.Key} x{g.Value}")), AutowrapMode = TextServer.AutowrapMode.WordSmart });
            foreach (string item in ShopControl.OwnedItems(_character))
                list.AddChild(new Label { Text = item, AutowrapMode = TextServer.AutowrapMode.WordSmart });
        }

        private void FillFeatures()
        {
            VBoxContainer list = GetNode<VBoxContainer>("%FeaturesList");
            Clear(list);
            CharacterBuild build = _character.Build(_class);
            BuildPanel panel = new(_picker, Refresh, false);
            foreach (CharacterOption option in build.Options.Where(o => o is not Feat and not Ancestry and not Background and not ClassData))
                panel.AddOption(list, option, "", build);
            list.AddChild(new HSeparator());
            list.AddChild(new Label { Text = "Featy", ThemeTypeVariation = "SideTitle" });
            foreach (Feat feat in build.Options.OfType<Feat>())
                panel.AddOption(list, feat, _character.Feats.Contains(feat) ? "" : " (nadany)", build);
            if (build.Lores.Count > 0)
                list.AddChild(new Label { Text = "Wiedza: " + string.Join(", ", build.Lores), AutowrapMode = TextServer.AutowrapMode.WordSmart });
        }

        private static void Clear(Node node)
        {
            foreach (Node child in node.GetChildren())
                child.QueueFree();
        }
    }
}
