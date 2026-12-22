using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Tracefinder.Gameplay;

namespace Tracefinder.Character
{
    public enum SaveType
    {
        Fortitude,
        Reflex,
        Will
    }

    // Skrócony opis tego, czym zaklęcie działa; szczegóły są w danych zaklęcia
    public enum SpellEffect
    {
        AttackRoll,
        BasicSave,
        AutoHit,
        Heal,
        Effect
    }

    public class SpellDamage
    {
        [JsonPropertyName("f")] public string Formula { get; init; }
        [JsonPropertyName("t")] public string Type { get; init; } = "untyped";
        [JsonPropertyName("p")] public int Persistent { get; init; }
        [JsonPropertyName("sp")] public int Splash { get; init; }
        [JsonPropertyName("h")] public int Healing { get; init; } // 1 leczy, 2 leczy żywych albo rani resztę
        [JsonPropertyName("m")] public int AddsModifier { get; init; }
    }

    public class SpellCondition
    {
        [JsonPropertyName("c")] public string Name { get; init; }
        [JsonPropertyName("v")] public int Value { get; init; }
        [JsonPropertyName("r")] public int Rounds { get; init; } // ujemne: rzut kością o tylu ścianach
        [JsonPropertyName("u")] public string Until { get; init; } // ts/te: początek/koniec tury celu, cs/ce: rzucającego
    }

    public class SpellModifier
    {
        [JsonPropertyName("k")] public string Kind { get; init; }
        [JsonPropertyName("s")] public List<string> Stats { get; init; } = new();
        [JsonPropertyName("v")] public string Value { get; init; } = "0";
        [JsonPropertyName("b")] public string BonusType { get; init; } = "untyped";
        [JsonPropertyName("t")] public string Type { get; init; }
        [JsonPropertyName("d")] public int Die { get; init; }
        [JsonPropertyName("r")] public int Rounds { get; init; }
        [JsonPropertyName("u")] public string Until { get; init; }
    }

    // Skutek jednego stopnia sukcesu (albo "all", gdy zaklęcie nie wymaga rzutu)
    public class SpellOutcome
    {
        [JsonPropertyName("x")] public double? Multiplier { get; init; }
        [JsonPropertyName("c")] public List<SpellCondition> Conditions { get; init; } = new();
        [JsonPropertyName("m")] public List<SpellModifier> Modifiers { get; init; } = new();
        [JsonPropertyName("dm")] public List<SpellDamage> Damage { get; init; } = new();
        [JsonPropertyName("push")] public int Push { get; init; }
        [JsonPropertyName("pull")] public int Pull { get; init; }
        [JsonPropertyName("r")] public int Rounds { get; init; }
        [JsonPropertyName("nr")] public int NoReactions { get; init; }
        [JsonPropertyName("rs")] public int RepeatSave { get; init; }
        [JsonPropertyName("reveal")] public int Reveal { get; init; }
        [JsonPropertyName("kill")] public int Kill { get; init; }
    }

    public class SpellArea
    {
        [JsonPropertyName("t")] public string Shape { get; init; }
        [JsonPropertyName("v")] public int Feet { get; init; }
    }

    public class SpellDuration
    {
        [JsonPropertyName("r")] public int Rounds { get; init; }
        [JsonPropertyName("u")] public string Until { get; init; }
        [JsonPropertyName("s")] public int Sustained { get; init; }
    }

    public class SpellHeightening
    {
        [JsonPropertyName("n")] public int Every { get; init; } = 1;
        [JsonPropertyName("dm")] public List<string> Damage { get; init; } = new();
        [JsonPropertyName("ar")] public int AreaFeet { get; init; }
    }

    // Zmiany od konkretnej rangi w górę
    public class SpellAtRank
    {
        [JsonPropertyName("dm")] public List<SpellDamage> Damage { get; init; }
        [JsonPropertyName("ar")] public SpellArea Area { get; init; }
        [JsonPropertyName("rg")] public int? RangeFeet { get; init; }
        [JsonPropertyName("nt")] public int? Targets { get; init; }
        [JsonPropertyName("dr")] public int? Rounds { get; init; }
        [JsonPropertyName("nw")] public int NoWaking { get; init; }
        [JsonPropertyName("nh")] public int SurvivesHostility { get; init; }
    }

    public class SpellVariant
    {
        [JsonPropertyName("n")] public string Name { get; init; }
        [JsonPropertyName("a")] public int[] Actions { get; init; }
        [JsonPropertyName("rg")] public int? RangeFeet { get; init; }
        [JsonPropertyName("ar")] public SpellArea Area { get; init; }
        [JsonPropertyName("dm")] public List<SpellDamage> Damage { get; init; }
        [JsonPropertyName("nosave")] public int NoSave { get; init; }
        [JsonPropertyName("hdm")] public List<string> HeightenedDamage { get; init; }
    }

    // Obszar, który zostaje na mapie
    public class SpellZone
    {
        [JsonPropertyName("dt")] public int Difficult { get; init; }
        [JsonPropertyName("at")] public string When { get; init; } // start, end albo enter
        [JsonPropertyName("enter")] public int AlsoOnEnter { get; init; }
        [JsonPropertyName("nosave")] public int NoSave { get; init; }
        [JsonPropertyName("c")] public List<string> Conditions { get; init; } = new();
        [JsonPropertyName("dm")] public List<SpellDamage> Damage { get; init; }
    }

    // Zaklęcie z danych Foundry (data/options/spells.json). Skrócone nazwy pól opisuje notatki/narzedzia/gen_spells.py.
    public class Spell
    {
        [JsonPropertyName("id")] public string Id { get; init; } = "";
        [JsonPropertyName("n")] public string Name { get; init; } = "";
        [JsonPropertyName("l")] public int DataRank { get; init; }
        [JsonPropertyName("k")] public string Kind { get; init; } = "slot";
        [JsonPropertyName("tr")] public List<string> Traits { get; init; } = new();
        [JsonPropertyName("td")] public List<string> Traditions { get; init; } = new();
        [JsonPropertyName("r")] public string Rarity { get; init; } = "common";
        [JsonPropertyName("d")] public string Text { get; init; } = "";
        [JsonPropertyName("a")] public int[] ActionRange { get; init; }
        [JsonPropertyName("o")] public string OtherTime { get; init; } // reaction, free albo long
        [JsonPropertyName("tg")] public string TargetText { get; init; } = "";
        [JsonPropertyName("rt")] public string RangeText { get; init; } = "";
        [JsonPropertyName("rg")] public int DataRangeFeet { get; init; }
        [JsonPropertyName("req")] public string Requirements { get; init; }
        [JsonPropertyName("ar")] public SpellArea Area { get; init; }
        [JsonPropertyName("w")] public string Who { get; init; } = "any";
        [JsonPropertyName("nt")] public int Targets { get; init; } = 1;
        [JsonPropertyName("nta")] public int TargetPerAction { get; init; }
        [JsonPropertyName("sv")] public string SaveName { get; init; }
        [JsonPropertyName("bs")] public int Basic { get; init; }
        [JsonPropertyName("at")] public int Attack { get; init; }
        [JsonPropertyName("dm")] public List<SpellDamage> Damage { get; init; } = new();
        [JsonPropertyName("extra")] public SpellDamage UndeadDamage { get; init; }
        [JsonPropertyName("du")] public SpellDuration Duration { get; init; }
        [JsonPropertyName("hi")] public SpellHeightening Heightening { get; init; }
        [JsonPropertyName("hl")] public Dictionary<int, SpellAtRank> AtRank { get; init; } = new();
        [JsonPropertyName("res")] public Dictionary<string, SpellOutcome> Outcomes { get; init; } = new();
        [JsonPropertyName("opts")] public List<OptionValue> Choices { get; init; } = new();
        [JsonPropertyName("var")] public List<SpellVariant> Variants { get; init; } = new();
        [JsonPropertyName("zone")] public SpellZone Zone { get; init; }
        [JsonPropertyName("cure")] public List<string> Cures { get; init; } = new();
        [JsonPropertyName("hc")] public Dictionary<int, List<string>> CuresAtRank { get; init; } = new();
        [JsonPropertyName("script")] public string Script { get; init; }
        [JsonPropertyName("info")] public string GameNote { get; init; }
        [JsonPropertyName("np")] public int NotPlayable { get; init; }
        [JsonPropertyName("form")] public int BattleForm { get; init; }
        [JsonPropertyName("summon")] public string Summons { get; init; }
        [JsonPropertyName("aura")] public int Aura { get; init; }
        [JsonPropertyName("grow")] public int AuraGrowthFeet { get; init; }
        [JsonPropertyName("rep")] public JsonElement RepeatData { get; init; }
        [JsonPropertyName("next")] public int SingleUse { get; init; }
        [JsonPropertyName("hostile")] public int EndsOnHostility { get; init; }
        [JsonPropertyName("pacify")] public int Pacifies { get; init; }
        [JsonPropertyName("notself")] public int SparesCaster { get; init; }
        [JsonPropertyName("later")] public int OnlyZone { get; init; }
        [JsonPropertyName("leech")] public double Leech { get; init; }
        [JsonPropertyName("leecht")] public string LeechType { get; init; }
        [JsonPropertyName("tele")] public int TeleportFeet { get; init; }
        [JsonPropertyName("esc")] public int Escapable { get; init; }
        [JsonPropertyName("ed")] public int EscapeDc { get; init; } // gdy wyrwać się jest łatwiej albo trudniej, niż obronić
        [JsonPropertyName("rs")] public int RepeatSave { get; init; }
        [JsonPropertyName("floor")] public int KeepsCondition { get; init; }
        [JsonPropertyName("petrify")] public int Petrifies { get; init; }
        [JsonPropertyName("undead")] public int OnlyUndead { get; init; }
        [JsonPropertyName("wall")] public int Wall { get; init; }

        public bool IsCantrip => Kind == "cantrip";
        public bool IsFocus => Kind == "focus";
        public bool IsRitual => Kind == "ritual";
        public bool IsComposition => Traits.Contains("composition");
        public bool IsHex => Traits.Contains("hex");
        // 0 dla sztuczek: bez slotu, siła rośnie z poziomem postaci
        public int BaseRank => IsCantrip ? 0 : DataRank;
        public bool IsReaction => OtherTime == "reaction";
        public bool IsManipulate => Traits.Contains("manipulate");
        public bool RepeatsOnSustain => RepeatData.ValueKind != JsonValueKind.Undefined;
        // Podtrzymanie powtarza same obrażenia na dotychczasowym celu, a nie wybiera nowego
        public bool RepeatsDamageOnly => RepeatData.ValueKind == JsonValueKind.String;
        public bool IsSustained => Duration?.Sustained > 0;

        public int MinActions => OtherTime == "free" ? 0 : ActionRange?[0] ?? 0;
        public int MaxActions => OtherTime == "free" ? 0 : ActionRange?[1] ?? 0;
        // Zaklęcia o zmiennej liczbie akcji domyślnie kosztują dwie
        public int Actions => Math.Clamp(2, MinActions, MaxActions);

        public SaveType Save => SaveName switch
        {
            "fortitude" => SaveType.Fortitude,
            "will" => SaveType.Will,
            _ => SaveType.Reflex
        };
        public bool HasSave => SaveName != null;
        public bool Heals => Damage.Any(d => d.Healing > 0);

        public SpellEffect Effect
        {
            get
            {
                if (Heals)
                    return SpellEffect.Heal;
                if (Attack > 0)
                    return SpellEffect.AttackRoll;
                if (HasSave)
                    return SpellEffect.BasicSave;
                return Damage.Count > 0 ? SpellEffect.AutoHit : SpellEffect.Effect;
            }
        }

        public int BurstFeet => Area is { Shape: "burst" or "cube" or "cylinder" } ? Area.Feet : 0;
        public int RangeFeet => RangeAt(Math.Max(DataRank, 1), Actions);

        // Czy rzucenie zaklęcia w walce coś daje; pozostałe są w grze tylko do poznania i opisu
        public bool WorksInCombat
        {
            get
            {
                if (IsRitual || NotPlayable > 0 || OtherTime is "reaction" or "long" || MaxActions == 0 && OtherTime != "free")
                    return false;
                if (Summons != null || BattleForm > 0 || Script != null)
                    return true;
                if (Who == "none")
                    return false;
                return Damage.Count > 0 || Cures.Count > 0 || Zone != null || Outcomes.Values.Any(o =>
                    o.Conditions.Count > 0 || o.Modifiers.Count > 0 || o.Damage.Count > 0 || o.Push > 0 || o.Pull > 0 || o.NoReactions > 0);
            }
        }

        // Zaklęcie wrogie rzuca się na przeciwników, pozostałe na siebie i sojuszników
        public bool IsHostile
        {
            get
            {
                if (Who is "self" or "ally" or "allies")
                    return Heals && HasSave && Who != "self";
                return Who is "enemy" or "enemies" || Attack > 0 || HasSave || Damage.Any(d => d.Healing == 0) || Script == "force-barrage";
            }
        }

        public bool AffectsArea(int actions) => AreaAt(Math.Max(DataRank, 1), actions) != null;

        private SpellVariant VariantFor(int actions)
        {
            return Variants.FirstOrDefault(v => v.Actions != null && actions >= v.Actions[0] && actions <= v.Actions[1]);
        }

        private IEnumerable<SpellAtRank> Upgrades(int rank)
        {
            return AtRank.Where(p => p.Key <= rank).OrderByDescending(p => p.Key).Select(p => p.Value);
        }

        public int RangeAt(int rank, int actions)
        {
            return VariantFor(actions)?.RangeFeet ?? Upgrades(rank).FirstOrDefault(u => u.RangeFeet != null)?.RangeFeet ?? DataRangeFeet;
        }

        public SpellArea AreaAt(int rank, int actions)
        {
            SpellArea area = VariantFor(actions)?.Area ?? Upgrades(rank).FirstOrDefault(u => u.Area != null)?.Area ?? Area;
            int growth = Heightening == null ? 0 : Heightening.AreaFeet * Steps(rank);
            return area == null || growth == 0 ? area : new SpellArea { Shape = area.Shape, Feet = area.Feet + growth };
        }

        public int TargetsAt(int rank, int actions)
        {
            if (TargetPerAction > 0)
                return Math.Max(actions, 1);
            return Upgrades(rank).FirstOrDefault(u => u.Targets != null)?.Targets ?? Targets;
        }

        public int RoundsAt(int rank) => Upgrades(rank).FirstOrDefault(u => u.Rounds != null)?.Rounds ?? Duration?.Rounds ?? 0;
        public bool BreaksOnHostility(int rank) => EndsOnHostility > 0 && !Upgrades(rank).Any(u => u.SurvivesHostility > 0);
        public bool KeepsAsleep(int rank) => Upgrades(rank).Any(u => u.NoWaking > 0);

        private int Steps(int rank) => Math.Max(rank - Math.Max(DataRank, 1), 0) / Math.Max(Heightening?.Every ?? 1, 1);

        // Obrażenia (albo leczenie) po podniesieniu rangi. healsTarget wybiera wariant leczący tam, gdzie zaklęcie ma dwa.
        public List<SpellDamage> DamageAt(int rank, int actions, bool? healsTarget = null, string variant = null)
        {
            SpellVariant chosen = Variants.FirstOrDefault(v => v.Name != null && v.Name == variant)
                ?? Variants.FirstOrDefault(v => v.Damage != null && healsTarget != null
                    && (v.Actions == null || actions >= v.Actions[0] && actions <= v.Actions[1])
                    && v.Damage.Any(d => d.Healing > 0) == healsTarget.Value)
                ?? (healsTarget == null ? VariantFor(actions) : null);
            List<SpellDamage> parts = chosen?.Damage ?? Upgrades(rank).FirstOrDefault(u => u.Damage != null)?.Damage ?? Damage;
            List<string> growth = chosen?.HeightenedDamage ?? Heightening?.Damage;
            int steps = Steps(rank);
            if (steps == 0 || growth == null)
                return parts;
            return parts.Select((part, i) => i >= growth.Count ? part : new SpellDamage
            {
                Formula = $"{part.Formula}+{string.Join("+", Enumerable.Repeat(growth[i], steps))}",
                Type = part.Type,
                Persistent = part.Persistent,
                Splash = part.Splash,
                Healing = part.Healing,
                AddsModifier = part.AddsModifier
            }).ToList();
        }
    }

    public static class SpellList
    {
        public static readonly IReadOnlyList<Spell> All = OptionData.Load<Spell>("spells");
        private static readonly Dictionary<string, Spell> ById = All.ToDictionary(s => s.Id);

        public static readonly Spell TelekineticProjectile = Named("Telekinetic Projectile");
        public static readonly Spell ElectricArc = Named("Electric Arc");
        public static readonly Spell DivineLance = Named("Divine Lance");
        public static readonly Spell ForceBarrage = Named("Force Barrage");
        public static readonly Spell Fireball = Named("Fireball");
        public static readonly Spell Heal = Named("Heal");
        public static readonly Spell Harm = Named("Harm");
        public static readonly Spell Frostbite = Named("Frostbite");
        public static readonly Spell VoidWarp = Named("Void Warp");

        public static Spell Find(string id) => id == null ? null : ById.GetValueOrDefault(id);

        public static Spell Named(string name)
        {
            return All.FirstOrDefault(s => s.Name == name) ?? throw new ArgumentException($"Nie ma zaklęcia {name}.");
        }
    }

    // Tabela slotów sprawdzona w Archives of Nethys dla poziomów 1, 2, 3 i 5, reszta według tego samego wzoru
    public static class SpellSlots
    {
        public const int MaxRank = 10;

        public static int HighestRank(int level)
        {
            return Math.Min((level + 1) / 2, MaxRank);
        }

        // perRank: ile slotów ma pełna ranga, 3 u większości klas, 4 u zaklinacza i wyroczni
        public static int SlotsAt(int level, int rank, int perRank = 3)
        {
            int highest = HighestRank(level);
            if (rank < 1 || rank > highest)
                return 0;
            if (rank == MaxRank)
                return 1;
            if (rank < highest)
                return perRank;
            return level % 2 == 1 ? perRank - 1 : perRank;
        }

        // Divine Font: 4 sloty na Heal, 5 od poziomu 5 i 6 od poziomu 15, na najwyższej randze
        public static int FontSlots(int level)
        {
            if (level >= 15)
                return 6;
            return level >= 5 ? 5 : 4;
        }

        public static int CantripRank(int level)
        {
            return HighestRank(level);
        }
    }
}
