using System;
using System.Collections.Generic;
using System.Linq;
using Tracefinder.Character;
using Tracefinder.Combat;
using Tracefinder.Gameplay;
using Tracefinder.Items;

namespace Tracefinder.World
{
    // Teren starcia: z miejsca na mapie albo wskazany przez GM-a
    public enum GmGround
    {
        Map,
        Plains,
        Forest,
        Mountains,
        Settlement,
        Hall,
        Keep
    }

    // Wpis w składzie starcia: istota z Monster Core, korekta i liczba sztuk
    public record GmFoe(string Name, CreatureAdjustment Adjustment = CreatureAdjustment.None, int Count = 1);

    // Starcie przygotowane przez GM-a, zapisywane razem z kampanią
    public class GmEncounter
    {
        public string Name { get; init; }
        public List<GmFoe> Foes { get; init; } = new();
        public GmGround Ground { get; init; }
        // Nazwy zagrożeń z GM Core; miejsca na mapie wybiera gra
        public List<string> Hazards { get; init; } = new();
        // Null: skarb z tabeli GM Core za trudność starcia
        public int? Silver { get; init; }
    }

    // Trudność według GM Core. Threat jest puste, gdy starcie nie dobija do Low.
    public record EncounterRating(int Experience, Threat? Threat, bool BeyondExtreme);

    public enum GmStat
    {
        Skill,
        Perception,
        Fortitude,
        Reflex,
        Will
    }

    public record GmCheckResult(CharacterCore Member, int Bonus, Check.Result Roll);

    // Narzędzia GM-a poza walką: starcia, zlecenia, nagrody, świat i testy
    public partial class Campaign
    {
        public const int MaxGmFoes = 12;
        public const int MaxGmHazards = 4;

        private readonly List<GmEncounter> _gmEncounters = new();
        private readonly List<Quest> _postedQuests = new();

        public IReadOnlyList<GmEncounter> GmEncounters => _gmEncounters;
        // Zlecenia GM-a wywieszone w osadach, których drużyna jeszcze nie przyjęła
        public IReadOnlyList<Quest> PostedQuests => _postedQuests;
        // Bez losowych zasadzek w drodze i w obozie
        public bool AmbushesOff { get; set; }
        // Tury potworów w walce prowadzi GM
        public bool GmPlaysMonsters { get; set; }

        // ---------- starcia ----------

        // Istoty, które mają jak walczyć na lądzie
        public static IEnumerable<MonsterData> GmBestiary => MonsterList.All.Where(m => m.FightsOnLand && m.Strikes.Count > 0);

        public static List<Statblock> Muster(IEnumerable<GmFoe> foes)
        {
            return foes.Where(f => MonsterList.ByName(f.Name) != null)
                .SelectMany(f => Enumerable.Repeat(MonsterList.ByName(f.Name).Adjusted(f.Adjustment), Math.Max(f.Count, 0)))
                .Take(MaxGmFoes).ToList();
        }

        public EncounterRating RateEncounter(IEnumerable<GmFoe> foes, IEnumerable<string> hazards = null)
        {
            int total = Muster(foes).Sum(s => Rewards.ExperienceFor(PartyLevel, s.Level)) + HazardsNamed(hazards).Sum(h => Rewards.HazardExperienceFor(PartyLevel, h.Level, h.IsComplex));
            Threat? threat = null;
            foreach (Threat level in Enum.GetValues<Threat>())
            {
                if (total > 0 && total >= Rewards.Budget(level, FightingSize))
                    threat = level;
            }
            return new EncounterRating(total, threat, total > Rewards.Budget(Threat.Extreme, FightingSize));
        }

        // Zwraca powód odmowy albo null. Starcie o tej samej nazwie zostaje zastąpione.
        public string SaveGmEncounter(GmEncounter encounter)
        {
            if (string.IsNullOrWhiteSpace(encounter.Name))
                return "Starcie potrzebuje nazwy.";
            if (Muster(encounter.Foes).Count == 0)
                return "W starciu nie ma żadnego potwora.";
            if (encounter.Foes.Sum(f => f.Count) > MaxGmFoes)
                return $"W starciu zmieści się najwyżej {MaxGmFoes} potworów.";
            if (encounter.Hazards.Count > MaxGmHazards)
                return $"W starciu zmieszczą się najwyżej {MaxGmHazards} zagrożenia.";
            _gmEncounters.RemoveAll(e => e.Name == encounter.Name);
            _gmEncounters.Add(encounter);
            return null;
        }

        public bool RemoveGmEncounter(string name) => _gmEncounters.RemoveAll(e => e.Name == name) > 0;

        public EncounterPlan GmPlan(GmEncounter encounter, Quest quest = null)
        {
            List<Statblock> foes = Muster(encounter.Foes);
            if (foes.Count == 0)
                return null;
            return new EncounterPlan(foes, RateEncounter(encounter.Foes, encounter.Hazards).Threat ?? Threat.Low, null, quest, encounter.Ground, encounter.Silver, HazardsNamed(encounter.Hazards));
        }

        private static List<HazardData> HazardsNamed(IEnumerable<string> names) => (names ?? []).Select(HazardList.ByName).Where(h => h != null).Take(MaxGmHazards).ToList();

        // Zagrożenia stają na drodze między drużyną a wrogami, w równych odstępach
        private static void PlaceHazards(Encounter encounter, Location location, IReadOnlyList<HazardData> hazards)
        {
            if (hazards == null || hazards.Count == 0)
                return;
            List<GridPos> road = Movement.CheapestPath(location.Grid, location.PartySpawns[1], int.MaxValue / 2, location.EnemySpawns[0], _ => false, _ => false)?.Squares.ToList();
            if (road == null)
                return;
            for (int i = 0; i < hazards.Count; i++)
            {
                int middle = road.Count * (i + 1) / (hazards.Count + 1);
                foreach (GridPos pos in road.Skip(2).SkipLast(2).OrderBy(p => Math.Abs(road.IndexOf(p) - middle)))
                {
                    if (encounter.HazardAt(pos) == null && encounter.PlaceHazard(hazards[i], pos) != null)
                        break;
                }
            }
        }

        // Jedna prosta pułapka strzeże leża i twierdzy: najwyżej poziom drużyny. Wybór jest stały dla miejsca.
        private IReadOnlyList<HazardData> SiteHazards(Site site)
        {
            List<HazardData> fitting = HazardList.All.Where(h => h.Works && !h.IsComplex && h.Traits.Contains("trap") && h.Level <= PartyLevel && h.Level >= PartyLevel - 4).ToList();
            return fitting.Count == 0 ? [] : [fitting[(site.X * 31 + site.Y) % fitting.Count]];
        }

        // Losowe starcie z terenu, na którym stoi drużyna
        public EncounterPlan GmAmbush() => WildPlan();

        private Location GmLocation(GmGround ground)
        {
            return ground switch
            {
                GmGround.Hall or GmGround.Keep => LocationGenerator.GenerateInterior(WorldMap.LocationSeed(Seed, X, Y), Map[X, Y], ground == GmGround.Hall ? MapStyle.Hall : MapStyle.Keep),
                _ => LocationGenerator.Generate(Seed, X, Y, Enum.Parse<Biome>(ground.ToString()), around: new Surroundings(Geography.ClimateOf(X, Y)))
            };
        }

        // Miejsc startowych jest cztery, a liczniejsi wrogowie stają na najbliższych wolnych polach, z których da się dojść do drużyny
        private static List<GridPos> EnemyPlaces(Location location, int count)
        {
            List<GridPos> places = location.EnemySpawns.Take(count).ToList();
            if (count <= places.Count)
                return places;
            GridPos front = location.EnemySpawns[0];
            places.AddRange(Movement.Distances(location.Grid, [front], int.MaxValue / 2, 1)
                .Where(p => !places.Contains(p.Key) && p.Key.X > location.Grid.Width / 2)
                .OrderBy(p => p.Value).ThenBy(p => p.Key.Y).ThenBy(p => p.Key.X)
                .Select(p => p.Key).Take(count - places.Count));
            return places;
        }

        // ---------- zlecenia ----------

        // Zlecenie bez osady trafia od razu do drużyny, a z osadą wisi na jej tablicy. Zwraca powód odmowy albo null.
        public string AddGmQuest(Quest quest)
        {
            if (!quest.FromGm || string.IsNullOrEmpty(quest.Id) || _quests.Concat(_postedQuests).Any(q => q.Id == quest.Id))
                return "To zlecenie już istnieje.";
            if (!CanWalk(quest.X, quest.Y) || !Distances((StartTown.X, StartTown.Y)).ContainsKey((quest.X, quest.Y)))
                return "Do tego miejsca drużyna nie dojdzie.";
            Site target = SiteAt(quest.X, quest.Y);
            if (quest.Kind == QuestKind.Delivery && target?.Kind != SiteKind.Town)
                return "Przesyłkę można zanieść tylko do osady.";
            if (quest.Kind != QuestKind.Delivery && target != null)
                return "Na polu osady, leża i twierdzy nie da się umieścić zlecenia.";
            if (quest.Kind != QuestKind.Delivery && _quests.Concat(_postedQuests).Any(q => q.Kind != QuestKind.Delivery && q.X == quest.X && q.Y == quest.Y))
                return "Na tym polu jest już cel innego zlecenia.";
            if (quest.Kind == QuestKind.Challenge && quest.Skills.Distinct().Count() < 2)
                return "Wyzwanie potrzebuje co najmniej dwóch umiejętności.";
            if (quest.Town != null && _sites.All(s => s.Kind != SiteKind.Town || s.Name != quest.Town))
                return "Nie ma takiej osady.";
            (quest.Town == null ? _quests : _postedQuests).Add(quest);
            return null;
        }

        public bool RemoveGmQuest(string id) => _quests.RemoveAll(q => q.Id == id && q.FromGm) + _postedQuests.RemoveAll(q => q.Id == id) > 0;

        public string NextGmQuestId()
        {
            int number = 1;
            while (_quests.Concat(_postedQuests).Any(q => q.Id == $"gm/{number}"))
                number++;
            return $"gm/{number}";
        }

        // Rozlicza zlecenie bez rzutów i walki, gdy drużyna załatwiła sprawę inaczej
        public QuestOutcome GmFinishQuest(string id)
        {
            Quest quest = _quests.FirstOrDefault(q => q.Id == id);
            return quest == null ? null : FinishQuest(quest, quest.Kind == QuestKind.Challenge ? ModerateAccomplishment : MinorAccomplishment, "udane.");
        }

        // ---------- nagrody i stan drużyny ----------

        // Null oznacza całą żywą drużynę. Zwraca, ile poziomów przybyło.
        public int GmExperience(CharacterCore member, int amount)
        {
            if (amount <= 0)
                return 0;
            int gained = 0;
            foreach (CharacterCore one in member == null ? Living.ToList() : [member])
            {
                int levels = one.AddExperience(amount, ClassOf(one));
                for (int i = 0; i < levels; i++)
                    one.Health.GainHeroPoint();
                gained = Math.Max(gained, levels);
            }
            return gained;
        }

        public void GmSilver(int change) => Hero.Silver = Math.Max(Hero.Silver + change, 0);

        public static void GmHeroPoints(CharacterCore member, int count)
        {
            HealthTracker health = member.Health;
            health.Restore(health.CurrentHp, health.Dying, health.Wounded, count);
        }

        public static void GmWounded(CharacterCore member, int value)
        {
            HealthTracker health = member.Health;
            health.Restore(health.CurrentHp, health.Dying, value, health.HeroPoints);
        }

        // Leczenie podnosi też umarłych
        public static void GmHeal(CharacterCore member, int amount)
        {
            if (amount <= 0)
                return;
            HealthTracker health = member.Health;
            if (health.IsDead)
                health.Restore(amount, 0, health.Wounded, health.HeroPoints);
            else
                health.HealDamage(amount);
        }

        // Poza walką obrażenia nie zabijają: zostaje co najmniej 1 HP
        public static void GmHurt(CharacterCore member, int amount)
        {
            if (amount > 0 && member.Health.CurrentHp > 1)
                member.Health.TakeDamage(Math.Min(amount, member.Health.CurrentHp - 1));
        }

        // Przedmiot od GM-a: klucz to rodzaj i nazwa, np. "weapon:Longsword". Zwraca opis albo null, gdy się nie da.
        public static string GmGive(CharacterCore member, string key, int count = 1)
        {
            int split = key?.IndexOf(':') ?? -1;
            if (split < 0 || count < 1)
                return null;
            string name = key[(split + 1)..];
            switch (key[..split])
            {
                case "consumable" when ItemCatalog.Find(name) is Consumable item:
                    member.AddItem(item, count);
                    return $"{item.Name} x{count}";
                case "scroll" when SpellItem.Parse(name) is SpellItem scroll:
                    member.Scrolls[scroll.Key] = member.Scrolls.GetValueOrDefault(scroll.Key) + count;
                    return $"{scroll.ScrollName} x{count}";
                case "weapon" when WeaponList.Named(name) is Equipment.Weapon weapon:
                    CarriedWeapon carried = new(weapon);
                    member.Inventory.Add(carried);
                    member.EquippedWeapon ??= carried;
                    return weapon.Name;
                case "talisman" when ItemCatalog.FindTalisman(name) is Talisman talisman:
                    member.Talismans[talisman.Name] = member.Talismans.GetValueOrDefault(talisman.Name) + count;
                    return $"{talisman.Name} x{count}";
                case "material" when WeaponMaterial.Named(name.Split('@')[0]) is WeaponMaterial material && member.EquippedWeapon is CarriedWeapon held && int.TryParse(name.Split('@')[^1], out int grade)
                    && Shop.MaterialPrice(held, material, grade) != null:
                    held.Material = material.Id;
                    held.MaterialGrade = grade;
                    return held.FullName;
                case "armor" when ShopCatalog.Armors.FirstOrDefault(a => a.Name == name) is Armor armor && !member.OwnedArmors.Contains(armor):
                    member.OwnArmor(armor);
                    return armor.Name;
                case "shield" when ShopCatalog.Shields.FirstOrDefault(s => s.Name == name) is ShieldItem shield && member.Shield != shield:
                    member.TakeShield(shield);
                    return shield.Name;
                case "goods" when ItemCatalog.FindGoods(name) is GoodsItem goods:
                    member.Goods[goods.Name] = member.Goods.GetValueOrDefault(goods.Name) + count;
                    return $"{goods.Name} x{count}";
                case "worn" when ItemCatalog.File.Worn.FirstOrDefault(w => w.Name == name) is WornItem worn && Shop.WornRefusal(member, worn) == null:
                    member.Worn.Add(worn);
                    member.RefreshHealth(ClassOf(member));
                    return worn.Name;
                default:
                    return null;
            }
        }

        // ---------- świat ----------

        // Przenosi drużynę bez zasadzki po drodze
        public bool GmMoveParty(int x, int y)
        {
            if (!CanWalk(x, y))
                return false;
            X = x;
            Y = y;
            if (CurrentSite?.Kind == SiteKind.Town)
                DeliverQuests();
            return true;
        }

        // Leże można oczyścić bez walki albo zasiedlić od nowa. Twierdza kończy kampanię, więc zostaje do zdobycia.
        public bool GmSetCleared(Site site, bool cleared)
        {
            if (site?.Kind != SiteKind.Lair)
                return false;
            return cleared ? _cleared.Add((site.X, site.Y)) : _cleared.Remove((site.X, site.Y));
        }

        // ---------- testy na życzenie GM-a ----------

        public static int GmBonus(CharacterCore member, GmStat stat, SkillName skill)
        {
            ClassStats cls = ClassOf(member);
            return stat switch
            {
                GmStat.Skill => member.ComputeSkillBonus(skill, cls),
                GmStat.Perception => member.ComputePerception(cls),
                GmStat.Fortitude => member.ComputeFortitude(cls),
                GmStat.Reflex => member.ComputeReflex(cls),
                _ => member.ComputeWill(cls)
            };
        }

        // Null oznacza rzut każdej żywej osoby
        public IReadOnlyList<GmCheckResult> GmCheck(CharacterCore member, GmStat stat, SkillName skill, int dc)
        {
            return (member == null ? Living.ToList() : [member]).Select(m =>
            {
                int bonus = GmBonus(m, stat, skill);
                return new GmCheckResult(m, bonus, Check.Roll(bonus, dc));
            }).ToList();
        }
    }
}
