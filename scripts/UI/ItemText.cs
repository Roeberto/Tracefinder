using System.Collections.Generic;
using System.Linq;
using Tracefinder.Character;
using Tracefinder.Combat;
using Tracefinder.Items;

namespace Tracefinder.UI
{
    // Opisy przedmiotów złożone z tych samych danych, z których korzysta walka
    public static class ItemText
    {
        private static string Escape(string text) => (text ?? "").Replace("[", "[lb]");

        private static string Dice(string formula) => formula.Replace('d', 'k');

        // Co przedmiot robi w grze, w jednym zdaniu
        public static string Summary(Consumable item)
        {
            List<string> parts = new();
            if (item.Bomb is BombData bomb)
            {
                if (bomb.Formula != null)
                    parts.Add($"{Dice(bomb.Formula)} obrażeń ({DamageTypes.DisplayName(bomb.Type)})");
                if (bomb.Splash > 0)
                    parts.Add($"rozbryzg {bomb.Splash}");
                if (bomb.Persistent != null)
                    parts.Add($"ciągłe {Dice(bomb.Persistent[0])} ({DamageTypes.DisplayName(bomb.Persistent[1])})");
                parts.AddRange(bomb.HitConditions.Select(ConditionText));
                if (bomb.SpeedPenalty != null)
                    parts.Add($"-{bomb.SpeedPenalty[0]} stóp szybkości");
                if (bomb.DeafeningDc > 0)
                    parts.Add($"głuchota (Fortitude DC {bomb.DeafeningDc})");
                if (bomb.OnlyUndead > 0)
                    parts.Add("tylko na nieumarłych");
                if (bomb.OnlyTrait != null)
                    parts.Add($"tylko na istoty {bomb.OnlyTrait}");
                return $"Bomba, atak {UiText.Signed(bomb.AttackBonus)}: {string.Join(", ", parts)}.";
            }
            if (item.IsPoison)
            {
                IEnumerable<string> stages = item.Stages.Select((s, i) => $"{i + 1}: {string.Join(", ", s.Damage.Select(d => $"{Dice(d[0])} ({DamageTypes.DisplayName(d[1])})").Concat(s.Conditions.Select(ConditionText)))}");
                return $"Trucizna na broń, Fortitude DC {item.Dc}. Etapy {string.Join("; ", stages)}.";
            }
            Spell effect = item.Effect;
            if (item.HealingFormula != null)
                parts.Add($"leczy {Dice(item.HealingFormula)}");
            if (item.SpellId != null)
                parts.Add($"działa jak {effect.Name}");
            else if (effect.Outcomes.GetValueOrDefault("all") is SpellOutcome outcome)
                parts.AddRange(outcome.Modifiers.Where(m => m.Kind != "breath" && int.TryParse(m.Value, out _))
                    .Select(m => Encounter.ModifierText(new EffectModifier(m.Kind, m.Stats, int.Parse(m.Value), m.BonusType, m.Type, m.Die))));
            if (effect.Outcomes.GetValueOrDefault("all")?.Modifiers.Find(m => m.Kind == "breath") is SpellModifier breath)
                parts.Add($"pozwala zionąć: {breath.Value}k6 ({DamageTypes.DisplayName(breath.Type)}), DC {breath.Stats[2]}");
            if (effect.Cures.Count > 0)
                parts.Add($"usuwa: {string.Join(", ", effect.Cures)}");
            parts.AddRange(item.Attacks.Select(a => $"atak {a.Name} {a.DiceNumber}k{(int.Parse(a.DamageDice.ToString()[1..]))}"));
            int rounds = item.Rounds > 0 ? item.Rounds : effect.Duration?.Rounds ?? 0;
            if (rounds > 0 && item.SpellId == null)
                parts.Add(rounds >= 100 ? "do końca walki" : $"rundy: {rounds}");
            return string.Join(", ", parts) + ".";
        }

        private static string ConditionText(object[] condition)
        {
            if (Conditions.Parse(condition[0].ToString()) is not Condition parsed)
                return condition[0].ToString();
            return Conditions.DisplayName(parsed) + (Conditions.HasValue(parsed) ? $" {condition[1]}" : "");
        }

        // Skutki run, których gra nie liczy, są wprost nazwane
        public static string Summary(Rune rune) => rune.Rule switch
        {
            "corrode" => "W grze działa dodatkowe k6 od kwasu; niszczenie pancerza przy krytyku nie.",
            "antimagic" => "W grze działa +1 do rzutów przeciw magii; reakcja rozpraszania nie.",
            _ => null
        };

        public static string Describe(ItemData item, string summary)
        {
            string text = $"[b]{Escape(item.Name)}[/b]  poziom {item.ItemLevel}, {UiText.Money(item.PriceSp)}\n";
            if (item.Traits.Count > 0)
                text += $"[i]{string.Join(", ", item.Traits)}[/i]\n";
            if (!string.IsNullOrEmpty(summary))
                text += $"\n{Escape(summary)}\n";
            return text + "\n" + Escape(item.Text);
        }

        public static string Describe(Equipment.Weapon weapon)
        {
            string hands = weapon.Handedness switch { WeaponHandedness.TwoHanded => "dwuręczna", WeaponHandedness.OneHanded => "jednoręczna", _ => "jedna ręka do noszenia, dwie do strzału" };
            string range = weapon.RangeIncrement.HasValue ? $", zasięg {weapon.RangeIncrement} stóp" : "";
            return $"[b]{Escape(weapon.Name)}[/b]  {UiText.Money(ShopCatalog.WeaponPriceSp(weapon))}\n[i]{weapon.Category}, {weapon.Group}, {hands}{range}[/i]\n"
                + $"Obrażenia {UiText.DamageText(weapon, 0)} ({weapon.DamageType})\nCechy: {UiText.TraitList(weapon)}\n{(weapon.Special == null ? "" : $"\nPoziom {weapon.ItemLevel}. {Escape(Summary(weapon.Special))}\n")}\n{Escape(weapon.Text)}";
        }

        // Talizmany z wyzwalaczem nie mają akcji, więc ich opis jest tutaj; v to liczby z danych
        private static string TriggerText(Talisman t) => t.Rule switch
        {
            "potency" => $"Pierwszy atak w turze: broń ma do końca tury premię +{t.Values[0]} i {t.Values[0] + 1} kości, jeśli jej runy są słabsze.",
            "claw" => "Krytyczne trafienie dostaje specjalizację krytyczną broni.",
            "wolf" => "Udany Trip zadaje obrażenia równe modyfikatorowi Siły.",
            "bane" => "Trafienie przez ukrytego wroga zdradza, gdzie jest.",
            "spike" => $"Rzut na złapanie się krawędzi zapadni: +{t.Values[0]}, a sukces jest krytyczny.",
            "beak" => $"Trafienie celu off-guard: +{t.Values[0]}k4 precyzyjnych, a po Sneak Attack także krwawienie.",
            "menuki" => "Od drugiego ataku w turze broń ma do końca walki cechy forceful i sweep.",
            "knot" => "Zraniony cel off-guard krwawi 1k6 i zostaje off-guard, dopóki krwawi.",
            "cabochon" => $"Reakcja: Shield Block niepodniesioną tarczą, twardość +{t.Values[0]}.",
            "basilisk" => $"Blok ataku wręcz: atakujący Fortitude DC {t.Values[0]} albo spowolnienie 1 na minutę.",
            "iron-medallion" => $"Rzut przeciw strachowi: +{t.Values[0]}, a porażka staje się sukcesem.",
            "coin" => "Początek walki: niewidzialność do końca pierwszej tury albo do ataku.",
            "eye" => "Rzut na inicjatywę: dwa razy, liczy się lepszy.",
            "balisse" => $"Zraniony niegodziwiec albo ktoś, kto już ranił drużynę: Wola DC {t.Values[0]} albo -2 do AC i rzutów i odporności mniejsze o {t.Values[1]}.",
            "fade" => "Reakcja po pudle wroga: niewidzialność do pierwszego ataku.",
            "mending" => "Cios, który zepsułby tarczę, nic jej nie robi, a tarcza jest naprawiona.",
            "coil" => $"Zraniony cel off-guard: Wola DC {t.Values[0]} albo ogłuszenie.",
            "viper" => $"Reakcja na ruch, manipulate albo strzał w zasięgu: Strike wręcz i jad (Fortitude DC {t.Values[0]}). Wymaga rangi Master.",
            "dispel" => $"Zraniony cel traci swoje najsilniejsze zaklęcie, jeśli uda się rozproszenie (+{t.Values[0]}, ranga {t.Values[1]}).",
            _ => ""
        };

        public static string Summary(Talisman talisman)
        {
            string place = talisman.AffixedTo switch { "armor" => "pancerz", "shield" => "tarcza", "shield-or-weapon" => "tarcza albo broń", "melee-weapon" => "broń wręcz", "metal-weapon" => "metalowa broń", _ => "broń" };
            string skill = talisman.Skill == null ? "" : $" Wymaga: {talisman.Skill[0]} ({talisman.Skill[1]}).";
            string effect = !talisman.WorksInCombat ? "Działa poza walką; skutek rozstrzyga GM." : talisman.IsTriggered || talisman.Cost < 0 ? TriggerText(talisman)
                : talisman.Rule == "orb" ? $"Akcja: broń do końca walki liczy się jako {(talisman.Values[1] > 0 ? "zimne żelazo, srebro, adamantyt albo dawnsilver" : "zimne żelazo albo srebro")}{(talisman.Values[0] > 0 ? $" (broń do poziomu {talisman.Values[0]})" : "")}."
                : Encounter.ActionNamed(talisman.Name)?.Summary;
            return $"Miejsce: {place}.{skill} {effect}";
        }

        // Runy, materiały i moce magicznego egzemplarza
        public static string Summary(SpecialItem item, bool armor = false)
        {
            List<string> lines = new();
            List<string> runes = new();
            if (item.FundamentalRunes[0] > 0)
                runes.Add($"+{item.FundamentalRunes[0]}");
            if (item.FundamentalRunes[1] > 0)
                runes.Add($"{(armor ? "resilient" : "striking")} {item.FundamentalRunes[1]}");
            runes.AddRange(item.PropertyRunes);
            runes.AddRange(item.Materials.Select(m => WeaponMaterial.Named(m)?.Label ?? m));
            if (runes.Count > 0)
                lines.Add(string.Join(", ", runes) + ".");
            lines.AddRange(item.Bonuses.Select(b => Encounter.ModifierText(new EffectModifier("mod", [b.Key], b.Value)) + "."));
            lines.AddRange(item.Resistances.Select(r => $"Odporność {r.Value} ({DamageTypes.DisplayName(r.Key)})."));
            lines.AddRange(item.Activations.Select(a => $"{a.Name}: {Encounter.ActionNamed($"{a.Name} ({item.Name})")?.Summary}"));
            if (item is WeaponData { IsStaff: true } staff)
                lines.AddRange(staff.StaffSpells.OrderBy(s => s.Key).Select(s => $"{(s.Key == 0 ? "Sztuczki" : $"Ranga {s.Key}")}: {string.Join(", ", s.Value.Select(id => SpellList.Find(id)?.Name).Where(n => n != null))}."));
            return string.Join("\n", lines);
        }

        public static string Bonuses(WornItem item)
        {
            List<string> parts = item.Bonuses.Select(b => Encounter.ModifierText(new EffectModifier("mod", [b.Key], b.Value))).ToList();
            if (item.Apex != null)
                parts.Add($"{UiText.AbilityName(item.Apex.Value)}: +1 do modyfikatora, najmniej +4");
            return string.Join(", ", parts) + ".";
        }
    }
}
