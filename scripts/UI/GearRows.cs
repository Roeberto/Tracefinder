using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Tracefinder.Character;
using Tracefinder.Items;

namespace Tracefinder.UI
{
    // Wiersze wspólne dla sklepu i karty postaci: talizmany, zaklęcie w runie Spell Reservoir i ładunki laski
    public static class GearRows
    {
        public static void Fill(VBoxContainer list, CharacterCore core, ClassStats classStats, Action changed)
        {
            FillTalismans(list, core, classStats, changed);
            FillReservoirs(list, core, classStats, changed);
            if (Staff.Held(core) is CarriedWeapon staff && Spellcasting.IsCaster(classStats))
            {
                List<SpellItem> spells = Staff.Spells(core, classStats, staff);
                Note(list, $"{staff.Name}: ładunki {Staff.ChargesLeft(core, classStats)} z {Staff.MaxCharges(core, classStats)}. {(spells.Count == 0 ? "Żadnego z jej zaklęć nie ma na liście tej postaci." : string.Join(", ", spells.Select(s => s.Spell.IsCantrip ? s.Spell.Name : $"{s.Spell.Name} ({s.Rank})")))}");
            }
        }

        private static void FillTalismans(VBoxContainer list, CharacterCore core, ClassStats classStats, Action changed)
        {
            List<Talisman> stock = core.Talismans.Where(t => t.Value > 0).Select(t => ItemCatalog.FindTalisman(t.Key)).OrderBy(t => t.ItemLevel).ToList();
            List<TalismanSlot> slots = Talismans.Slots(core);
            if (stock.Count == 0 && slots.All(s => s.Current == null))
                return;
            list.AddChild(new Label { Text = "Talizmany", ThemeTypeVariation = "SideTitle" });
            if (stock.Count > 0)
                Note(list, "W torbie: " + string.Join(", ", stock.Select(t => $"{t.Name} x{core.Talismans[t.Name]}")));
            foreach (TalismanSlot slot in slots)
            {
                List<Talisman> fitting = stock.Where(t => t != slot.Current && slot.Fits(t)).ToList();
                if (fitting.Count == 0 && slot.Current == null)
                    continue;
                OptionButton option = Row(list, slot.Item, "Talisman" + slots.IndexOf(slot));
                option.AddItem(slot.Current?.Name ?? "Brak");
                foreach (Talisman talisman in fitting)
                {
                    option.AddItem(talisman.Name + (Talismans.SkillRefusal(core, classStats, talisman) == null ? "" : " (brak rangi)"));
                    option.SetItemTooltip(option.ItemCount - 1, ItemText.Summary(talisman));
                }
                if (slot.Current != null)
                    option.AddItem("Zdejmij");
                option.ItemSelected += index =>
                {
                    if (index == 0)
                        return;
                    if (index <= fitting.Count)
                        Talismans.Affix(core, slot, fitting[(int)index - 1]);
                    else
                        Talismans.Remove(core, slot);
                    changed();
                };
            }
            CheckBox held = new() { Name = "TalismansHeld", Text = "Oszczędzaj talizmany (nie odpalają same)", ButtonPressed = core.TalismansHeld };
            held.Toggled += on =>
            {
                core.TalismansHeld = on;
                changed();
            };
            list.AddChild(held);
        }

        private static void FillReservoirs(VBoxContainer list, CharacterCore core, ClassStats classStats, Action changed)
        {
            foreach (CarriedWeapon weapon in core.Inventory.Where(w => w.HasRune("reservoir")))
            {
                List<SpellItem> spells = SpellReservoir.Storable(core, classStats);
                OptionButton option = Row(list, $"Zaklęcie w {weapon.FullName}", "Reservoir" + core.Inventory.IndexOf(weapon));
                option.AddItem(SpellItem.Parse(weapon.StoredSpell) is SpellItem stored ? $"{stored.Spell.Name} ({stored.Rank})" : "Puste");
                if (weapon.StoredSpell != null)
                    option.AddItem("Uwolnij bez skutku");
                else
                    spells.ForEach(s => option.AddItem($"{s.Spell.Name} ({s.Rank}), zużywa slot"));
                option.ItemSelected += index =>
                {
                    if (index == 0)
                        return;
                    if (weapon.StoredSpell != null)
                        weapon.StoredSpell = null;
                    else
                        SpellReservoir.Store(core, classStats, weapon, spells[(int)index - 1]);
                    changed();
                };
            }
        }

        private static OptionButton Row(VBoxContainer list, string text, string name)
        {
            HBoxContainer row = new();
            row.AddChild(new Label { Text = text, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, AutowrapMode = TextServer.AutowrapMode.WordSmart });
            OptionButton option = new() { Name = name, ClipText = true, CustomMinimumSize = new Vector2(230, 0) };
            row.AddChild(option);
            list.AddChild(row);
            return option;
        }

        private static void Note(VBoxContainer list, string text) => list.AddChild(new Label { Text = text, AutowrapMode = TextServer.AutowrapMode.WordSmart });
    }
}
