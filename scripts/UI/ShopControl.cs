using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Tracefinder.Character;
using Tracefinder.Items;
using Tracefinder.World;

namespace Tracefinder.UI
{
    // Sklep: krótkie listy są od razu na ekranie, a długie katalogi otwierają się w oknie wyboru
    public partial class ShopControl : Control
    {
        private CharacterCore _hero;
        private ClassStats _class;
        private OptionPicker _picker;

        public override void _Ready()
        {
            _hero = GameSession.CurrentCharacter();
            _class = GameSession.CharacterClass;
            GetNode<Button>("%BackButton").Pressed += () => GetTree().ChangeSceneToFile("res://scenes/Exploration.tscn");
            PartyTabs.AddTo(GetNode<Control>("Margin/Window"), () =>
            {
                _hero = GameSession.CurrentCharacter();
                _class = GameSession.CharacterClass;
                GetNode<Label>("%ShopMessage").Text = "";
                Refresh();
            });
            _picker = OptionPicker.AddTo(this);
            Refresh();
        }

        private void Refresh()
        {
            GetNode<Label>("%MoneyLabel").Text = $"Sakiewka: {UiText.Money(_hero.Silver)}    AC {_hero.ComputeMaxAc(_class)}";
            FillArmor();
            FillWeapons();
            FillOther();
        }

        private void Apply(Func<bool> purchase)
        {
            GetNode<Label>("%ShopMessage").Text = purchase() ? "" : "Tego nie da się teraz kupić.";
            CampaignStorage.Save();
            Refresh();
        }

        private static void AddRow(VBoxContainer list, string text, string buttonText, bool enabled, Action pressed, string nodeName = null)
        {
            HBoxContainer row = new();
            row.AddChild(new Label { Text = text, SizeFlagsHorizontal = SizeFlags.ExpandFill, AutowrapMode = TextServer.AutowrapMode.WordSmart });
            Button button = new() { Text = buttonText, Disabled = !enabled, CustomMinimumSize = new Vector2(96, 0) };
            if (nodeName != null)
                button.Name = nodeName;
            button.Pressed += pressed;
            row.AddChild(button);
            list.AddChild(row);
        }

        private static void AddHeading(VBoxContainer list, string text)
        {
            list.AddChild(new HSeparator());
            list.AddChild(new Label { Text = text, ThemeTypeVariation = "SideTitle", AutowrapMode = TextServer.AutowrapMode.WordSmart });
        }

        private static void AddNote(VBoxContainer list, string text) => list.AddChild(new Label { Text = text, AutowrapMode = TextServer.AutowrapMode.WordSmart });

        // Przycisk otwierający katalog; zakup następuje po wybraniu pozycji w oknie
        private void AddCatalog(VBoxContainer list, string text, string nodeName, Func<IEnumerable<PickEntry>> entries, Func<string, bool> buy)
        {
            Button button = new() { Text = text, Name = nodeName };
            button.Pressed += () =>
            {
                List<PickEntry> all = entries().ToList();
                if (all.Count == 0)
                    GetNode<Label>("%ShopMessage").Text = "Sprzedawca nie ma teraz nic odpowiedniego.";
                else
                    _picker.Open(text.TrimEnd('.'), all, value => Apply(() => buy(value)));
            };
            list.AddChild(button);
        }

        private string Priced(string name, int level, int price)
        {
            string note = price > _hero.Silver ? ", za drogie" : "";
            return $"{name} ({(level > 0 ? $"poz. {level}, " : "")}{UiText.Money(price)}{note})";
        }

        private PickEntry Entry(ItemData item, string summary, int? price = null) => new(item.Name, Priced(item.Name, item.ItemLevel, price ?? item.PriceSp), ItemText.Describe(item, summary));

        // ---------- pancerz i tarcza ----------

        private void FillArmor()
        {
            VBoxContainer list = GetNode<VBoxContainer>("%ArmorList");
            Clear(list);
            AddRow(list, "Bez pancerza", _hero.EquippedArmor == null ? "Założony" : "Zdejmij", _hero.EquippedArmor != null, () => Apply(() =>
            {
                _hero.EquippedArmor = null;
                return true;
            }));

            foreach (Armor armor in ShopCatalog.Armors.Where(a => a.Special == null || _hero.OwnedArmors.Contains(a)))
            {
                Armor captured = armor;
                ProficiencyRank rank = _class.ArmorRankAt(armor.Category, _hero.Level);
                string note = rank == ProficiencyRank.Untrained ? ", brak biegłości" : "";
                string text = $"{armor.Name}: AC +{armor.AcBonus}, limit ZRĘ {armor.DexCap}, {ArmorPenalties(armor)}{note}, {UiText.Money(armor.PriceSp)}";
                string nodeName = "Armor" + armor.Name.Replace(" ", "").Replace("'", "");
                if (_hero.OwnedArmors.Contains(armor))
                {
                    bool worn = _hero.EquippedArmor == armor;
                    AddRow(list, text, worn ? "Założony" : "Załóż", !worn, () => Apply(() =>
                    {
                        _hero.EquippedArmor = captured;
                        return true;
                    }), nodeName);
                }
                else if (Shop.IsAvailable(armor.ItemLevel, _hero))
                {
                    AddRow(list, text, "Kup", _hero.Silver >= armor.PriceSp, () => Apply(() => Shop.BuyArmor(_hero, captured)), nodeName);
                }
            }
            AddCatalog(list, "Magiczne pancerze...", "BuyMagicArmor",
                () => ShopCatalog.Armors.Where(a => a.Special != null && !_hero.OwnedArmors.Contains(a) && Shop.IsOffered(a.Special, _hero)).Select(a => Entry(a.Special, $"AC +{a.AcBonus}, limit ZRĘ {a.DexCap}, {ArmorPenalties(a)}\n{ItemText.Summary(a.Special, true)}")),
                name => Shop.BuyArmor(_hero, ShopCatalog.Armors.First(a => a.Name == name)));
            FillArmorRunes(list);
        }

        // Skrócony opis kar pancerza w sklepie: testy, szybkość i wymagany modyfikator Siły.
        private static string ArmorPenalties(Armor armor)
        {
            return $"kary testów {armor.CheckPenalty}, szybkość {armor.SpeedPenalty} stóp, wymóg SIŁ {UiText.Signed(armor.StrengthRequired)}";
        }

        private void AddUpgrade(VBoxContainer list, string kind, int current, string text, bool possible, Func<bool> buy, string nodeName)
        {
            if (Shop.NextRune(kind, current) is not (Rune next, int price) || !Shop.IsAvailable(next.ItemLevel, _hero))
                return;
            AddRow(list, $"{next.Name}: {text}, {UiText.Money(price)}", "Kup", possible && _hero.Silver >= price, () => Apply(buy), nodeName);
        }

        private void FillArmorRunes(VBoxContainer list)
        {
            // Pierwsza runa pancerza pojawia się dopiero w towarze dla poziomu 4
            if (_hero.EquippedArmor == null || _hero.EquippedArmorRunes == null && !Shop.IsAvailable(ItemCatalog.FundamentalRune("armor-potency", 1).ItemLevel, _hero))
                return;
            ArmorRunes runes = _hero.EquippedArmorRunes;
            AddHeading(list, $"Runy pancerza ({_hero.EquippedArmor.Name})");
            if (runes?.Potency > 0)
                AddNote(list, $"Założone: potency +{runes.Potency}" + (runes.Resilient > 0 ? $", resilient +{runes.Resilient}" : "") + string.Concat(runes.Properties.Select(r => $", {r.Name}")));
            AddUpgrade(list, "armor-potency", runes?.Potency ?? 0, "premia do AC", true, () => Shop.BuyArmorPotency(_hero), "ArmorRunePotency");
            AddUpgrade(list, "resilient", runes?.Resilient ?? 0, "premia do rzutów obronnych", runes?.Potency > 0, () => Shop.BuyResilient(_hero), "ArmorRuneResilient");
            if (runes?.Potency > 0)
            {
                AddCatalog(list, "Runa właściwości pancerza...", "ArmorProperties",
                    () => ItemCatalog.File.Runes.Where(r => Shop.IsOffered(r, _hero) && Shop.ArmorPropertyRefusal(_hero, r) == null).Select(r => Entry(r, ItemText.Summary(r), Shop.PropertyPrice(runes.Properties, r))),
                    name => Shop.BuyArmorProperty(_hero, ItemCatalog.FindRune(name)));
            }
        }

        // ---------- broń ----------

        private void FillWeapons()
        {
            VBoxContainer list = GetNode<VBoxContainer>("%WeaponList");
            Clear(list);
            AddCatalog(list, "Kup broń...", "BuyWeapon",
                () => WeaponList.All.Where(w => w.IsCommon && Shop.IsAvailable(w.ItemLevel, _hero)).Select(w => new PickEntry(w.Name, WeaponLabel(w), ItemText.Describe(w))),
                name => Shop.BuyWeapon(_hero, WeaponList.Named(name)));
            AddCatalog(list, "Magiczna broń i laski...", "BuyMagicWeapon",
                () => WeaponList.Magic.Where(w => Shop.IsOffered(w.Special, _hero)).Select(w => new PickEntry(w.Name, WeaponLabel(w), ItemText.Describe(w))),
                name => Shop.BuyWeapon(_hero, WeaponList.Named(name)));
            foreach (CarriedWeapon weapon in _hero.Inventory)
            {
                CarriedWeapon captured = weapon;
                bool held = _hero.EquippedWeapon == weapon;
                bool off = _hero.OffHandWeapon == weapon;
                AddRow(list, $"{weapon.FullName}: {UiText.DamageText(weapon.Template, 0, weapon.StrikingRune)}", held ? "W ręku" : "Weź", !held, () => Apply(() =>
                {
                    _hero.Wield(captured);
                    return true;
                }), "Weapon" + weapon.Name.Replace(" ", ""));
                if (off || _hero.EquippedWeapon != null && _hero.OffHandRefusal(weapon) == null)
                {
                    AddRow(list, off ? "    w drugiej ręce" : "    do drugiej ręki", off ? "Odłóż" : "Weź", true, () => Apply(() =>
                    {
                        _hero.OffHandWeapon = off ? null : captured;
                        return true;
                    }));
                }
            }

            foreach (CarriedWeapon weapon in new[] { _hero.EquippedWeapon, _hero.OffHandWeapon, _hero.Handwraps }.Where(w => w != null))
                FillWeaponRunes(list, weapon, weapon == _hero.EquippedWeapon ? "" : weapon == _hero.OffHandWeapon ? "Off" : "Wraps");
            if (_hero.EquippedWeapon == null)
                AddNote(list, "Runy: najpierw weź broń do ręki.");
            WeaponData wraps = ItemCatalog.File.Handwraps;
            if (_hero.Handwraps == null && Shop.IsAvailable(wraps.ItemLevel, _hero))
                AddRow(list, $"{wraps.Name}: runy dla ataków bez broni, {UiText.Money(wraps.PriceSp)}", "Kup", _hero.Silver >= wraps.PriceSp, () => Apply(() => Shop.BuyHandwraps(_hero)), "BuyHandwraps");
        }

        private string WeaponLabel(Equipment.Weapon weapon)
        {
            string note = _hero.Build(_class).WeaponRank(weapon) == ProficiencyRank.Untrained ? ", brak biegłości" : "";
            return Priced($"{weapon.Name} {UiText.DamageText(weapon, 0, weapon.Special?.FundamentalRunes[1] ?? 0)}{note}", weapon.ItemLevel, ShopCatalog.WeaponPriceSp(weapon));
        }

        public static string GradeText(int grade) => grade switch { 1 => "low-grade", 2 => "standard-grade", _ => "high-grade" };

        private static string MaterialText(int grade) => "Broń z tego materiału trafia w słabości i omija część odporności potworów." + (grade < 3 ? $" Ten stopień utrzyma runy do poziomu {WeaponMaterial.MaxRuneLevel(grade)}." : "");

        private void FillWeaponRunes(VBoxContainer list, CarriedWeapon weapon, string suffix)
        {
            AddHeading(list, $"Runy: {weapon.FullName}");
            AddUpgrade(list, "potency", weapon.PotencyRune, "premia do ataku i miejsce na runę", true, () => Shop.BuyPotencyRune(_hero, weapon), "RunePotency" + suffix);
            AddUpgrade(list, "striking", weapon.StrikingRune, "dodatkowa kość obrażeń", weapon.PotencyRune > 0, () => Shop.BuyStrikingRune(_hero, weapon), "RuneStriking" + suffix);
            AddCatalog(list, "Materiał broni...", "Material" + suffix,
                () => WeaponMaterial.All.SelectMany(m => Enumerable.Range(1, 3).Select(g => (Material: m, Grade: g))).Where(o => Shop.MaterialPrice(weapon, o.Material, o.Grade) != null && Shop.MaterialRefusal(_hero, weapon, o.Material, o.Grade) == null)
                    .Select(o => new PickEntry($"{o.Material.Id}@{o.Grade}", Priced($"{o.Material.Label}, {GradeText(o.Grade)}", o.Material.Grades[o.Grade - 1].Value.Level, Shop.MaterialPrice(weapon, o.Material, o.Grade).Value), MaterialText(o.Grade))),
                key => Shop.BuyMaterial(_hero, weapon, WeaponMaterial.Named(key.Split('@')[0]), int.Parse(key.Split('@')[1])));
            if (weapon.PotencyRune > 0 && !weapon.TakesPropertyRunes)
                return;
            if (weapon.PotencyRune > 0)
            {
                AddCatalog(list, "Runa właściwości...", "Properties" + suffix,
                    () => ItemCatalog.File.Runes.Where(r => Shop.IsOffered(r, _hero) && Shop.PropertyRefusal(weapon, r) == null).Select(r => Entry(r, ItemText.Summary(r), Shop.PropertyPrice(weapon.PropertyRunes, r))),
                    name => Shop.BuyPropertyRune(_hero, weapon, ItemCatalog.FindRune(name)));
                return;
            }
            CarriedWeapon source = weapon == _hero.Handwraps ? null : _hero.Inventory.Where(w => w != weapon && w.PotencyRune > 0).OrderByDescending(Shop.TransferPrice).FirstOrDefault();
            if (source != null)
                AddRow(list, $"Przenieś runy z: {source.FullName}, {UiText.Money(Shop.TransferPrice(source))}", "Przenieś", _hero.Silver >= Shop.TransferPrice(source), () => Apply(() => Shop.TransferRunes(_hero, source, weapon)), "Transfer" + suffix);
        }

        // ---------- reszta ----------

        private void FillOther()
        {
            VBoxContainer list = GetNode<VBoxContainer>("%OtherList");
            Clear(list);
            foreach (Consumable potion in ShopCatalog.Potions.Where(p => Shop.IsAvailable(p.ItemLevel, _hero)))
            {
                Consumable captured = potion;
                string text = $"{potion.Name} ({potion.HealingFormula.Replace('d', 'k')} HP), masz {_hero.Potions.GetValueOrDefault(potion.Name)}, {UiText.Money(potion.PriceSp)}";
                AddRow(list, text, "Kup", _hero.Silver >= potion.PriceSp, () => Apply(() => Shop.BuyPotion(_hero, captured)), "Potion" + potion.Name.Replace(" ", ""));
            }
            AddCatalog(list, "Mikstury, eliksiry i oleje...", "BuyElixir", () => Consumables(c => c.IsTaken), BuyConsumable);
            AddCatalog(list, "Bomby i trucizny...", "BuyBomb", () => Consumables(c => c.IsBomb || c.IsPoison), BuyConsumable);
            AddCatalog(list, "Inne jednorazowe...", "BuyOnce", () => Consumables(c => c.IsActivated || c.QuickToSet > 0), BuyConsumable);
            AddCatalog(list, "Magiczna amunicja...", "BuyAmmo", () => Consumables(c => c.IsAmmo), BuyConsumable);
            if (_hero.HasOption("Snare Crafting"))
                AddCatalog(list, "Pułapki (snares)...", "BuySnare", () => Consumables(c => c.IsSnare && c.QuickToSet == 0), BuyConsumable);
            if (Spellcasting.IsCaster(_class))
            {
                AddCatalog(list, "Zwoje...", "BuyScroll", () => SpellItems(false), key => Shop.BuyScroll(_hero, SpellItem.Parse(key)));
                AddCatalog(list, "Różdżki...", "BuyWand", () => SpellItems(true), key => Shop.BuyWand(_hero, SpellItem.Parse(key)));
                AddCatalog(list, "Różdżki Widening...", "BuyWidening", () => SpellItems(true, true), key => Shop.BuyWand(_hero, SpellItem.Parse(key)));
            }

            AddCatalog(list, "Talizmany...", "BuyTalisman", () => ItemCatalog.Talismans.Where(t => Shop.IsOffered(t, _hero)).OrderBy(t => t.ItemLevel).ThenBy(t => t.Name).Select(t => Entry(t, ItemText.Summary(t))), name => Shop.BuyTalisman(_hero, ItemCatalog.FindTalisman(name)));
            GearRows.Fill(list, _hero, _class, () => Apply(() => true));

            FillShields(list);
            FillWorn(list);
            FillGoods(list);
            FillBag(list);
        }

        private IEnumerable<PickEntry> Consumables(Func<Consumable, bool> match)
        {
            return ItemCatalog.Consumables.Where(c => match(c) && Shop.IsOffered(c, _hero)).OrderBy(c => c.ItemLevel).ThenBy(c => c.Name).Select(c => Entry(c, ItemText.Summary(c)));
        }

        private bool BuyConsumable(string name) => Shop.BuyPotion(_hero, ItemCatalog.Find(name));

        private IEnumerable<PickEntry> SpellItems(bool wand, bool widened = false)
        {
            for (int rank = 1; rank <= (wand ? SpellSlots.MaxRank - 1 : SpellSlots.MaxRank); rank++)
            {
                int level = wand ? ShopCatalog.WandLevel(rank, widened) : ShopCatalog.ScrollLevel(rank);
                if (!Shop.IsAvailable(level, _hero))
                    yield break;
                int price = wand ? ShopCatalog.WandPriceSp(rank, widened) : ShopCatalog.ScrollPriceSp(rank);
                foreach (Spell spell in SpellItem.Offered(_hero, _class, rank).Where(s => !widened || SpellItem.CanWiden(s)))
                    yield return new PickEntry(new SpellItem(spell, rank, widened).Key, Priced($"{spell.Name}, ranga {rank}", level, price), SpellText.EntryFor(spell).Details);
            }
        }

        private void FillShields(VBoxContainer list)
        {
            AddHeading(list, "Tarcza");
            if (_hero.HasShield)
            {
                string state = !_hero.ShieldUsable ? "uszkodzona, odpoczynek w osadzie ją naprawi" : _hero.ShieldInHand ? "sprawna" : "nie w ręku, bo obie są zajęte";
                AddNote(list, $"{_hero.Shield.Name}: AC +{_hero.Shield.AcBonus}, twardość {_hero.ShieldHardness}, {_hero.ShieldHp} z {_hero.ShieldMaxHp} HP, {state}");
                if (Shop.TakesReinforcement(_hero))
                    AddUpgrade(list, "reinforcing", _hero.ShieldRune, "twardsza tarcza", true, () => Shop.BuyReinforcement(_hero), "ReinforceShield");
            }
            else
            {
                ShieldItem steel = ShopCatalog.SteelShield;
                AddRow(list, $"{steel.Name}: AC +{steel.AcBonus} po podniesieniu, {UiText.Money(steel.PriceSp)}", "Kup", _hero.Silver >= steel.PriceSp, () => Apply(() => Shop.BuyShield(_hero)), "BuyShield");
            }
            AddCatalog(list, "Inne tarcze...", "BuyOtherShield",
                () => ShopCatalog.Shields.Where(s => s != _hero.Shield && Shop.IsOffered(s, _hero)).Select(s => Entry(s, $"AC +{s.AcBonus}, twardość {s.Hardness}, {s.MaxHp} HP. Stara tarcza idzie w rozliczeniu za pół ceny.{(s.IsSpecial ? "\n" + ItemText.Summary(s) : "")}", Shop.ShieldPriceFor(_hero, s))),
                name => Shop.BuyShield(_hero, ShopCatalog.Shields.First(s => s.Name == name)));
        }

        private void FillWorn(VBoxContainer list)
        {
            AddHeading(list, $"Przedmioty noszone ({_hero.Worn.Count(w => w.IsInvested)} z {CharacterCore.MaxWornItems})");
            foreach (WornItem item in _hero.Worn)
            {
                WornItem captured = item;
                AddRow(list, $"{item.Name}: {ItemText.Bonuses(item)}", $"Sprzedaj ({UiText.Money(item.PriceSp / 2)})", true, () => Apply(() => Shop.SellWorn(_hero, captured)));
            }
            AddCatalog(list, "Kup przedmiot noszony...", "BuyWorn", () => WornOffer(w => w.IsInvested), BuyWornNamed);
            AddCatalog(list, "Kup przyrząd do ręki...", "BuyHeld", () => WornOffer(w => w.Slot == "held"), BuyWornNamed);
            if (Spellcasting.IsCaster(_class))
                AddCatalog(list, "Kup specjalną różdżkę...", "BuySpecialWand", () => WornOffer(w => w.IsWand && w.Activations.Any(a => SpellItem.CanUse(_hero, _class, a.Effect))), BuyWornNamed);
        }

        private bool BuyWornNamed(string name) => Shop.BuyWorn(_hero, ItemCatalog.File.Worn.First(w => w.Name == name));

        private IEnumerable<PickEntry> WornOffer(Func<WornItem, bool> match) =>
            ItemCatalog.File.Worn.Where(w => match(w) && Shop.IsOffered(w, _hero) && Shop.WornRefusal(_hero, w) == null).OrderBy(w => w.ItemLevel).Select(w => Entry(w, ItemText.Bonuses(w)));

        private void FillGoods(VBoxContainer list)
        {
            AddHeading(list, "Dobytek");
            foreach (GoodsItem item in _hero.Goods.Keys.OrderBy(n => n).Select(ItemCatalog.FindGoods).Where(g => g != null).ToList())
                AddRow(list, $"{item.Name} x{_hero.Goods[item.Name]}", $"Sprzedaj ({UiText.Money(item.SalePriceSp)})", true, () => Apply(() => Shop.SellGoods(_hero, item)));
            AddCatalog(list, "Narzędzia, ubrania, skarby...", "BuyGoods",
                () => ItemCatalog.File.Goods.Where(g => g.PriceSp > 0 && Shop.IsOffered(g, _hero)).Select(g => Entry(g, ItemText.Summary(g))), name => Shop.BuyGoods(_hero, ItemCatalog.FindGoods(name)));
        }

        private void FillBag(VBoxContainer list)
        {
            List<string> owned = OwnedItems(_hero);
            if (owned.Count == 0)
                return;
            AddHeading(list, "W torbie");
            AddNote(list, string.Join(", ", owned));
        }

        // Rzeczy zużywalne wraz ze zwojami, różdżkami i zapasem alchemika
        public static List<string> OwnedItems(CharacterCore core)
        {
            List<string> owned = core.Potions.Where(p => p.Value > 0).Select(p => $"{p.Key} x{p.Value}").ToList();
            owned.AddRange(core.Infused.Where(p => p.Value > 0).Select(p => $"{p.Key} x{p.Value} (do odpoczynku)"));
            owned.AddRange(core.Scrolls.Where(p => p.Value > 0).Select(p => $"{SpellItem.Parse(p.Key)?.ScrollName} x{p.Value}"));
            owned.AddRange(core.Wands.Select(key => $"{SpellItem.Parse(key)?.WandName}{(core.UsedToday(key) > 0 ? " (zużyta do odpoczynku)" : "")}"));
            return owned;
        }

        private static void Clear(Node node)
        {
            foreach (Node child in node.GetChildren())
            {
                node.RemoveChild(child);
                child.QueueFree();
            }
        }
    }
}
