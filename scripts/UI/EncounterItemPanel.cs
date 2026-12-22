using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Tracefinder.Character;
using Tracefinder.Combat;
using Tracefinder.Gameplay;
using Tracefinder.Items;

namespace Tracefinder.UI
{
    // Przedmioty na ekranie walki: jedna lista ze wszystkim, czego postać w turze może użyć
    public partial class EncounterView
    {
        // Use bez Refusal działa od razu, a z nim czeka na wskazanie pola
        private sealed class ItemUse
        {
            public string Key { get; init; }
            public string Label { get; init; }
            public string Details { get; init; }
            public int Cost { get; init; } = 1;
            public Func<GridPos, string> Refusal { get; init; }
            public Func<GridPos, ActionResult> Use { get; init; }
            public Func<GridPos, IEnumerable<GridPos>> Preview { get; init; }
        }

        private List<ItemUse> _items = new();

        private ItemUse SelectedItem()
        {
            OptionButton option = GetNode<OptionButton>("%PotionOption");
            return option.Selected >= 0 && option.Selected < _items.Count ? _items[option.Selected] : null;
        }

        private void RebuildItems(PlayerCombatant player)
        {
            OptionButton option = GetNode<OptionButton>("%PotionOption");
            string chosen = SelectedItem()?.Key;
            option.Clear();
            _items = ItemUses(player).ToList();
            foreach (ItemUse item in _items)
                option.AddItem(item.Label);
            int restored = _items.FindIndex(i => i.Key == chosen);
            if (restored >= 0)
                option.Select(restored);
        }

        private IEnumerable<ItemUse> ItemUses(PlayerCombatant player)
        {
            CharacterCore core = player.Core;
            bool allies = _encounter.Combatants.Count(c => c.Side == player.Side) > 1;
            foreach (string name in core.Potions.Keys.Union(core.Infused.Keys))
            {
                if (ItemCatalog.Find(name) is not Consumable item || core.CountOf(item) <= 0)
                    continue;
                string label = $"{item.Name} x{core.CountOf(item)}";
                string details = ItemText.Describe(item, ItemText.Summary(item));
                // Rzeczy z własną akcją są na liście akcji, w grupie przedmiotów
                if (item.IsActivated)
                    continue;
                if (item.IsBomb)
                {
                    yield return new ItemUse
                    {
                        Key = name, Label = label, Details = details, Cost = Encounter.BombCost(player),
                        Refusal = p => _encounter.BombRefusal(item, _encounter.UnitAt(p)), Use = p => _encounter.ThrowBomb(item, _encounter.UnitAt(p), null, UsesHeroPoint())
                    };
                }
                else if (item.IsAmmo)
                {
                    foreach (CarriedWeapon weapon in new[] { core.EquippedWeapon, core.OffHandWeapon }.Where(w => w != null && item.Ammo.Fits(w.Template)))
                    {
                        if (item.Ammo.Rule != "spellstrike")
                            yield return new ItemUse { Key = name + weapon.Name, Label = $"{label} do {weapon.Name}", Details = details, Cost = Encounter.AmmoCost(item), Use = _ => _encounter.LoadAmmo(item, weapon) };
                        else
                        {
                            foreach (SpellItem spell in Encounter.AmmoSpells(player, item))
                                yield return new ItemUse { Key = name + weapon.Name + spell.Key, Label = $"{label}: {spell.Spell.Name} ({spell.Rank})", Details = details, Cost = Encounter.AmmoCost(item), Use = _ => _encounter.LoadAmmo(item, weapon, spell) };
                        }
                    }
                }
                else if (item.IsSnare)
                {
                    if (Encounter.SnareCost(player, item) > 0)
                        yield return new ItemUse { Key = name, Label = label, Details = details, Cost = Encounter.SnareCost(player, item), Refusal = p => _encounter.SnareRefusal(item, p), Use = p => _encounter.SetSnare(item, p) };
                }
                else if (item.IsPoison)
                {
                    foreach (CarriedWeapon weapon in new[] { core.EquippedWeapon, core.OffHandWeapon }.Where(w => w != null && _encounter.PoisonRefusal(item, w) == null))
                        yield return new ItemUse { Key = name + weapon.Name, Label = $"{label} na {weapon.Name}", Details = details, Cost = Encounter.PoisonCost(player), Use = _ => _encounter.ApplyPoison(item, weapon) };
                }
                else
                {
                    yield return new ItemUse
                    {
                        Key = name, Label = label, Details = details,
                        Refusal = allies ? p => _encounter.ItemRefusal(item, _encounter.PatientAt(p)) : null,
                        Use = p => _encounter.UseItem(item, allies ? _encounter.PatientAt(p) : player)
                    };
                }
            }
            foreach (string key in core.Scrolls.Where(s => s.Value > 0).Select(s => s.Key))
                yield return SpellUse(player, SpellItem.Parse(key), "scroll");
            foreach (string key in core.Wands.Where(w => core.UsedToday(w) == 0))
                yield return SpellUse(player, SpellItem.Parse(key), "wand");
            foreach (SpellItem spell in Staff.Spells(core, player.ClassStats, Staff.Held(core)).Where(s => s.Spell.WorksInCombat && _encounter.StaffRefusal(s) == null))
                yield return SpellUse(player, spell, "staff");
            if (!Alchemy.Knows(core))
                yield break;

            Consumable vial = ItemCatalog.VialFor(player.Level);
            foreach (string type in Encounter.VialTypes(player))
            {
                yield return new ItemUse
                {
                    Key = "vial" + type, Label = $"Fiolka ({DamageTypes.DisplayName(type)})", Details = "Szybka fiolka: bomba bez limitu, rośnie z poziomem alchemika.\n\n" + ItemText.Summary(vial),
                    Cost = Encounter.BombCost(player), Refusal = p => _encounter.BombRefusal(vial, _encounter.UnitAt(p)), Use = p => _encounter.ThrowVial(_encounter.UnitAt(p), type, UsesHeroPoint())
                };
            }
            if (Alchemy.VialsLeft(core) <= 0)
                yield break;
            foreach (Consumable formula in Alchemy.Formulas(core).OrderByDescending(f => f.ItemLevel).ThenBy(f => f.Name))
                yield return new ItemUse { Key = "make" + formula.Name, Label = $"Stwórz: {formula.Name}", Details = $"Quick Alchemy, zostało fiolek: {Alchemy.VialsLeft(core)}.\n\n{ItemText.Describe(formula, ItemText.Summary(formula))}", Use = _ => _encounter.QuickAlchemy(formula) };
        }

        private ItemUse SpellUse(PlayerCombatant player, SpellItem item, string source)
        {
            Spell spell = item.Spell;
            int cost = spell.Actions;
            string choice = Spellcasting.ChoicesFor(player.Core, player.ClassStats, spell, item.Rank).FirstOrDefault()?.Value;
            bool aimed = Encounter.NeedsTarget(spell, item.Rank, cost);
            bool atPoint = Encounter.TargetsPoint(spell, item.Rank, cost);
            string Refuse(GridPos pos) => _encounter.AsWidened(item.Widened, () => RefusalAt(pos));
            string RefusalAt(GridPos pos)
            {
                if (atPoint)
                    return _encounter.SpellPointRefusal(spell, pos, item.Rank, cost);
                Combatant target = _encounter.SpellTargetAt(spell, pos) ?? _encounter.PatientAt(pos);
                return target == null ? "Na tym polu nie ma celu." : _encounter.SpellTargetRefusal(spell, target, item.Rank, cost);
            }
            return new ItemUse
            {
                Key = source + item.Key,
                Label = source switch
                {
                    "wand" => item.WandName,
                    "staff" => $"Laska: {spell.Name}{(spell.IsCantrip ? "" : $" ({item.Rank}), ładunki {Staff.ChargesLeft(player.Core, player.ClassStats)}")}",
                    _ => $"{item.ScrollName} x{player.Core.Scrolls[item.Key]}"
                },
                Details = SpellText.EntryFor(spell).Details,
                Cost = cost + (item.Widened ? 1 : 0),
                Refusal = aimed ? Refuse : null,
                Use = p => source == "staff" ? _encounter.CastFromStaff(item, p, null, choice) : _encounter.CastFromItem(item, source == "wand", p, null, choice),
                Preview = aimed ? p => _encounter.AsWidened(item.Widened, () => _encounter.SpellCells(spell, p, item.Rank, cost)) : null
            };
        }

        private bool UsesHeroPoint() => GetNode<CheckBox>("%HeroPointCheck").ButtonPressed;

        private void OnUseItem()
        {
            ItemUse item = SelectedItem();
            if (item == null || !IsPlayerTurn)
                return;
            if (item.Refusal != null)
                SetMode(Mode.Item);
            else
                UseSelectedItem(_encounter.Current.Position);
        }

        private void UseSelectedItem(GridPos pos)
        {
            if (SelectedItem() is ItemUse item && Report(item.Use(pos)))
            {
                _mode = Mode.None;
                RebuildStrikeOptions();
                RebuildActionLists();
            }
            Refresh();
        }

        private void OnItemList()
        {
            _picker.Open("Przedmioty", _items.Select(i => new PickEntry(i.Key, i.Label, i.Details)), key =>
            {
                GetNode<OptionButton>("%PotionOption").Select(_items.FindIndex(i => i.Key == key));
                _mode = Mode.None;
                Refresh();
            });
        }

        private void RefreshItems(PlayerCombatant player)
        {
            ItemUse item = SelectedItem();
            GetNode<HBoxContainer>("%PotionRow").Visible = player != null && item != null;
            if (player == null || item == null)
                return;
            bool enough = player.Actions.CanUseMainAction(item.Cost);
            if (!enough && _mode == Mode.Item)
                _mode = Mode.None;
            SetButton("%PotionButton", enough, _mode == Mode.Item);
            GetNode<Button>("%PotionButton").Text = item.Cost > 1 ? $"Użyj ({item.Cost})" : "Użyj";
        }
    }
}
