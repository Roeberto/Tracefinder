using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using Tracefinder.Gameplay;
using Tracefinder.Items;

namespace Tracefinder.Character
{
    public class MonsterStrikeData
    {
        [JsonPropertyName("n")] public string Name { get; init; }
        [JsonPropertyName("b")] public int AttackBonus { get; init; }
        [JsonPropertyName("rg")] public int? RangeIncrement { get; init; }
        [JsonPropertyName("mx")] public int MaxRange { get; init; }
        [JsonPropertyName("re")] public int? Reach { get; init; }
        [JsonPropertyName("tr")] public List<string> Traits { get; init; } = new();
        [JsonPropertyName("dm")] public string[] Damage { get; init; }
        [JsonPropertyName("x")] public object[][] Extra { get; init; } = [];
        [JsonPropertyName("e")] public List<string> Effects { get; init; } = new();
        [JsonPropertyName("po")] public Consumable Poison { get; init; }
    }

    // Wpis z data/options/monsters.json (Monster Core)
    public class MonsterData
    {
        public class ConstrictData
        {
            [JsonPropertyName("f")] public string Formula { get; init; }
            [JsonPropertyName("t")] public string Type { get; init; }
            [JsonPropertyName("dc")] public int Dc { get; init; }
        }

        public class SwallowData
        {
            [JsonPropertyName("sz")] public string Size { get; init; }
            [JsonPropertyName("dm")] public string[][] Damage { get; init; }
            [JsonPropertyName("rup")] public int Rupture { get; init; }
            [JsonPropertyName("fast")] public int Fast { get; init; }
        }

        public class TrampleData
        {
            [JsonPropertyName("sz")] public string Size { get; init; }
            [JsonPropertyName("st")] public string Strike { get; init; }
            [JsonPropertyName("dc")] public int Dc { get; init; }
        }

        public class AuraData
        {
            [JsonPropertyName("n")] public string Name { get; init; }
            [JsonPropertyName("v")] public int Feet { get; init; }
            [JsonPropertyName("sv")] public string Save { get; init; }
            [JsonPropertyName("dc")] public int Dc { get; init; }
        }

        public class BurstData
        {
            [JsonPropertyName("fx")] public Spell Effect { get; init; }
            [JsonPropertyName("dc")] public int Dc { get; init; }
            [JsonPropertyName("cd")] public string Recharge { get; init; }
        }

        public class SpellData
        {
            [JsonPropertyName("id")] public string Id { get; init; }
            [JsonPropertyName("k")] public int Rank { get; init; }
            [JsonPropertyName("u")] public int Uses { get; init; }
            [JsonPropertyName("dc")] public int Dc { get; init; }
            [JsonPropertyName("at")] public int Attack { get; init; }
        }

        [JsonPropertyName("n")] public string Name { get; init; }
        [JsonPropertyName("l")] public int Level { get; init; }
        [JsonPropertyName("hp")] public int MaxHp { get; init; }
        [JsonPropertyName("ac")] public int ArmorClass { get; init; }
        [JsonPropertyName("pc")] public int Perception { get; init; }
        [JsonPropertyName("fo")] public int Fortitude { get; init; }
        [JsonPropertyName("re")] public int Reflex { get; init; }
        [JsonPropertyName("wi")] public int Will { get; init; }
        [JsonPropertyName("sp")] public int SpeedFeet { get; init; }
        [JsonPropertyName("fly")] public int FlySpeedFeet { get; init; }
        [JsonPropertyName("sz")] public string SizeCode { get; init; }
        [JsonPropertyName("tr")] public List<string> Traits { get; init; } = new();
        [JsonPropertyName("r")] public string Rarity { get; init; } = "common";
        [JsonPropertyName("ath")] public int Athletics { get; init; }
        [JsonPropertyName("imm")] public List<string> Immunities { get; init; } = new();
        [JsonPropertyName("weak")] public object[][] Weaknesses { get; init; } = [];
        [JsonPropertyName("res")] public object[][] Resistances { get; init; } = [];
        [JsonPropertyName("rs")] public int ReactiveStrike { get; init; }
        [JsonPropertyName("sa")] public int[] SneakAttack { get; init; }
        [JsonPropertyName("pack")] public string PackAttack { get; init; }
        [JsonPropertyName("fer")] public int Ferocity { get; init; }
        [JsonPropertyName("reg")] public int Regeneration { get; init; }
        [JsonPropertyName("regoff")] public List<string> RegenerationStoppedBy { get; init; } = new();
        [JsonPropertyName("con")] public ConstrictData Constrict { get; init; }
        [JsonPropertyName("aura")] public List<AuraData> Auras { get; init; } = new();
        [JsonPropertyName("mag")] public int MagicSaveBonus { get; init; }
        [JsonPropertyName("slow")] public int AlwaysSlowed { get; init; }
        [JsonPropertyName("rend")] public string Rend { get; init; }
        [JsonPropertyName("frz")] public object[][] Frenzy { get; init; } = [];
        [JsonPropertyName("mom")] public int RechargesOnCritical { get; init; }
        [JsonPropertyName("ab")] public List<BurstData> Bursts { get; init; } = new();
        [JsonPropertyName("sl")] public List<SpellData> Spells { get; init; } = new();
        [JsonPropertyName("swal")] public SwallowData Swallow { get; init; }
        [JsonPropertyName("tramp")] public TrampleData Trample { get; init; }
        [JsonPropertyName("ca")] public int[] ConstructArmor { get; init; }
        [JsonPropertyName("sting")] public object[] Sting { get; init; }
        [JsonPropertyName("kn")] public Dictionary<string, int> Knacks { get; init; } = new();
        [JsonPropertyName("o")] public string[][] OtherAbilities { get; init; } = [];
        [JsonPropertyName("st")] public List<MonsterStrikeData> Strikes { get; init; } = new();
        [JsonPropertyName("tk")] public string Token { get; init; }

        // Bez nóg i skrzydeł potwór nie ma jak walczyć na lądzie
        public bool FightsOnLand => FlySpeedFeet > 0 || SpeedFeet >= 10 && !Traits.Contains("aquatic");

        private static string Text(object[] data, int index) => data[index].ToString();

        public Statblock ToStatblock() => new()
        {
            Name = Name,
            Level = Level,
            MaxHp = MaxHp,
            ArmorClass = ArmorClass,
            Perception = Perception,
            Fortitude = Fortitude,
            Reflex = Reflex,
            Will = Will,
            // Lot zastępuje chód; uproszczenie: wysokości na mapie nie ma, liczy się tylko omijanie trudnego terenu
            SpeedFeet = Math.Max(SpeedFeet, FlySpeedFeet),
            Flies = FlySpeedFeet > 0 && FlySpeedFeet >= SpeedFeet,
            IsUndead = Traits.Contains("undead"),
            HasReactiveStrike = ReactiveStrike > 0,
            Token = Token,
            Size = SizeCode switch
            {
                "tiny" => CreatureSize.Tiny, "sm" => CreatureSize.Small, "lg" => CreatureSize.Large, "huge" => CreatureSize.Huge, "grg" => CreatureSize.Gargantuan, _ => CreatureSize.Medium
            },
            Traits = Traits,
            Rarity = Rarity,
            Athletics = Athletics,
            MagicSaveBonus = MagicSaveBonus,
            Immunities = Immunities,
            Resistances = Resistances.Select(r => new MonsterResistance(Text(r, 0), int.Parse(Text(r, 1)), r.Skip(2).Select(e => e.ToString()).ToList())).ToList(),
            Weaknesses = Weaknesses.GroupBy(w => Text(w, 0)).ToDictionary(g => g.Key, g => g.Max(w => int.Parse(Text(w, 1)))),
            SneakAttack = SneakAttack == null ? default : (SneakAttack[0], SneakAttack[1]),
            PackAttack = PackAttack,
            Ferocity = Ferocity > 0,
            Regeneration = Regeneration,
            RegenerationStoppedBy = RegenerationStoppedBy,
            Constrict = Constrict == null ? default : (Constrict.Formula, Constrict.Type, Constrict.Dc),
            Auras = Auras.Select(a => new MonsterAura(a.Name, a.Feet, Enum.Parse<SaveType>(a.Save, true), a.Dc)).ToList(),
            Bursts = Bursts.Select(b => new MonsterBurst(b.Effect, b.Dc, b.Recharge)).ToList(),
            Spells = Spells.Select(s => new MonsterSpell(SpellList.Find(s.Id), s.Rank, s.Uses, s.Dc, s.Attack)).ToList(),
            Frenzy = Frenzy.Select(f => (Text(f, 0), int.Parse(Text(f, 1)))).ToList(),
            Rend = Rend,
            RechargesOnCritical = RechargesOnCritical > 0,
            AlwaysSlowed = AlwaysSlowed > 0,
            Swallow = Swallow == null ? null : new MonsterSwallow(Enum.Parse<CreatureSize>(Swallow.Size, true), Swallow.Damage.Select(d => new MonsterDamage(d[0], d[1], false)).ToList(), Swallow.Rupture, Swallow.Fast > 0),
            Trample = Trample == null ? null : new MonsterTrample(Enum.Parse<CreatureSize>(Trample.Size, true), Trample.Strike, Trample.Dc),
            ConstructArmor = ConstructArmor == null ? default : (ConstructArmor[0], ConstructArmor[1]),
            Sting = Sting == null ? default : (Text(Sting, 0), int.Parse(Text(Sting, 1))),
            Knacks = Knacks,
            OtherAbilities = OtherAbilities.Select(o => (o[0], o[1])).ToList(),
            // Rzut bronią wręcz: tyle razy, ile potwór zwykle ma zapasowych sztuk
            ThrownAmmo = Strikes.Any(s => s.RangeIncrement == null && s.Traits.Any(t => t.StartsWith("thrown"))) ? 2 : 0,
            Strikes = Strikes.Select(ToStrike).ToList()
        };

        internal static MonsterStrike ToStrike(MonsterStrikeData data)
        {
            string formula = data.Damage[0];
            int sign = formula.IndexOfAny(['+', '-']);
            int flat = sign > 0 ? int.Parse(formula[sign..]) : formula.Contains('d') ? 0 : int.Parse(formula);
            string[] dice = (sign > 0 ? formula[..sign] : formula).Split('d');
            bool known = Enum.TryParse(data.Damage[1], true, out WeaponDamageType type);
            bool ranged = data.RangeIncrement != null || data.MaxRange > 0;
            bool unarmed = data.Traits.Contains("unarmed");
            Equipment.Weapon weapon = new()
            {
                Name = data.Name,
                Category = unarmed ? WeaponCategory.Unarmed : WeaponCategory.Martial,
                Group = WeaponGroupOf(data.Name, unarmed),
                Kind = ranged ? WeaponKind.Ranged : WeaponKind.Melee,
                Handedness = WeaponHandedness.OneHanded,
                DiceNumber = dice.Length == 2 ? int.Parse(dice[0]) : 0,
                DamageDice = dice.Length == 2 ? Dice.SizeOf(int.Parse(dice[1])) : Dice.DiceSize.D4,
                DamageType = known ? type : WeaponDamageType.Bludgeoning,
                RangeIncrement = data.RangeIncrement ?? (data.MaxRange > 0 ? data.MaxRange : null),
                ReachFeet = data.Reach,
                TraitList = data.Traits.Select(WeaponList.TraitFor).Where(t => t != null).ToList()
            };
            return new MonsterStrike(data.Name, data.AttackBonus, weapon, flat)
            {
                DamageType = known ? null : data.Damage[1],
                Extra = data.Extra.Select(x => new MonsterDamage(Text(x, 0), Text(x, 1), x.Length > 2)).ToList(),
                Effects = data.Effects,
                Poison = data.Poison,
                MaxRangeFeet = data.MaxRange
            };
        }

        // Grupa decyduje, czy broń da się wytrącić; statblock jej nie podaje
        private static WeaponGroup WeaponGroupOf(string name, bool unarmed)
        {
            if (unarmed)
                return WeaponGroup.Brawling;
            Equipment.Weapon same = WeaponList.All.FirstOrDefault(w => w.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            return same?.Group ?? WeaponGroup.Brawling;
        }
    }

    public static class MonsterList
    {
        private static readonly Dictionary<MonsterData, Statblock> Made = new();
        private static List<MonsterData> _all;

        public static IReadOnlyList<MonsterData> All => _all ??= OptionData.Load<MonsterData>("monsters");

        public static Statblock ByName(string name) => StatblockOf(All.FirstOrDefault(m => m.Name == name));

        // Statblock jest niezmienny, więc wszystkie walki dzielą jeden egzemplarz
        public static Statblock StatblockOf(MonsterData data)
        {
            if (data == null)
                return null;
            lock (Made)
            {
                if (!Made.TryGetValue(data, out Statblock statblock))
                    Made[data] = statblock = data.ToStatblock();
                return statblock;
            }
        }
    }
}
