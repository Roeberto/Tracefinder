using System;
using System.Collections.Generic;
using System.Linq;
using Tracefinder.Character;
using Tracefinder.Combat;
using Tracefinder.Gameplay;
using Tracefinder.Items;

namespace Tracefinder.World
{
    public enum SiteKind
    {
        Town,
        Lair,
        Fortress
    }

    public enum TravelEvent
    {
        None,
        Blocked,
        Ambush,
        EnteredSite,
        EnteredQuest,
        Evaded
    }

    public record Site(SiteKind Kind, int X, int Y, string Name, int Level, string Description);

    public record EncounterPlan(IReadOnlyList<Statblock> Enemies, Threat Threat, Site Site, Quest Quest = null, GmGround Ground = GmGround.Map, int? Silver = null, IReadOnlyList<HazardData> Hazards = null);

    public record VictoryReward(int Silver, int LevelsGained, Consumable Potion, bool CampaignComplete, string QuestText = null);

    public record TreatmentResult(CharacterCore Patient, HealingResult Result);

    // Przebieg gry: bohater, świat, miejsca do odwiedzenia i postęp. Bez zależności od Godota, żeby dało się ją zagrać w testach.
    public partial class Campaign
    {
        // Wartości balansu kampanii dla jednej postaci, nie pochodzą z PF2e. Zasady liczą XP tak samo dla każdej drużyny,
        // co przy jednym bohaterze dałoby awans co kilkadziesiąt walk. Mnożnik skraca to do kilku walk na poziom. Skarb to wartość z tabeli GM Core za starcie.
        public const int ExperienceMultiplier = 15;
        // Budżet starcia rośnie z drużyną, a XP dostaje każdy, więc mnożnik maleje, żeby tempo awansu było podobne
        private static readonly int[] PartyExperienceMultipliers = { ExperienceMultiplier, 7, 5, 4 };
        public const int MaxPartySize = 4;
        public const int TreasureMultiplier = 1;
        public const int PotionDropPercent = 25;
        public const int CampAmbushPercent = 25;
        public const int StepsBetweenAmbushes = 6;
        public const int StepsBetweenTreatments = 5;
        // Continual Recovery: 10 minut zamiast godziny
        public const int StepsBetweenContinualTreatments = 1;
        public const int MinimumLand = 200;
        public const int LairCount = 3;
        public const int TownCount = 4;
        private const int MinimumSiteSpacing = 6;

        private static readonly string[] TownNames = { "Ostrów", "Brzezina", "Wilcze Pole", "Stary Bród", "Kamienna Dolina", "Jarzębina" };
        private static readonly (string Name, string Boss, int Level, MonsterFamily Family, MonsterFamily Minion, string Token, MapStyle Style)[] LairData =
        {
            ("Karczma Rozbójników", "Herszt Wrona", 2, MonsterFactory.Bandit, MonsterFactory.Poacher, "boss_crow", MapStyle.Hall),
            ("Gniazdo w Starym Lesie", "Królowa Pająków", 3, MonsterFactory.Spider, MonsterFactory.Wolf, "boss_spider", MapStyle.Outdoor),
            ("Warownia Ogrów", "Wódz Ogrów Murg", 4, MonsterFactory.Ogre, MonsterFactory.Orc, "boss_ogre", MapStyle.Keep)
        };
        private const string FortressName = "Popielna Twierdza";
        private const string FortressBoss = "Władca Popiołów";
        private const int FortressLevel = 6;

        private readonly HashSet<(int X, int Y)> _cleared = new();
        private readonly List<Site> _sites = new();
        private readonly List<CharacterCore> _party = new();

        public int Seed { get; }
        public WorldMap Map { get; }
        // Krainy, rzeki i drogi; wynikają z ziarna, więc nie ma ich w zapisie
        public Geography Geography { get; }
        // Hero to postać stworzona przez gracza, zawsze pierwsza na liście
        public CharacterCore Hero => _party[0];
        public IReadOnlyList<CharacterCore> Party => _party;
        // Polegli czekają na wskrzeszenie w osadzie i nie biorą udziału w walkach
        public IEnumerable<CharacterCore> Living => _party.Where(m => !m.Health.IsDead);
        public int PartyLevel => _party.Any(m => !m.Health.IsDead) ? Living.Max(m => m.Level) : Hero.Level;
        private int FightingSize => Math.Max(Living.Count(), 1);
        public int X { get; private set; }
        public int Y { get; private set; }
        public int FightsWon { get; private set; }
        public int Defeats { get; private set; }
        public int StepsTaken { get; private set; }
        public int StepsSinceFight { get; private set; }
        public int StepsSinceTreatment { get; private set; } = StepsBetweenTreatments;
        public bool Completed { get; private set; }

        // Nie zależy od zapisu: po wczytaniu gry zasadzka nie może powtórzyć się w nieskończoność, bo inaczej gracz by utknął
        public Random Roller { get; set; } = new();

        public IReadOnlyList<Site> Sites => _sites;
        public ClassStats HeroClass => ClassOf(Hero);

        public static ClassStats ClassOf(CharacterCore member)
        {
            return ClassList.ByName(member.ClassID) ?? ClassList.Fighter;
        }

        public Site CurrentSite => SiteAt(X, Y);
        public Site StartTown => _sites.First(s => s.Kind == SiteKind.Town);
        public int LairsCleared => _sites.Count(s => s.Kind == SiteKind.Lair && IsCleared(s));
        public bool FortressOpen => LairsCleared == LairCount;

        private Campaign(int seed, CharacterCore hero)
        {
            Seed = seed;
            _party.Add(hero);
            Map = WorldMap.Generate(seed);
            PlaceSites();
            Geography = new Geography(Map, _sites);
            X = StartTown.X;
            Y = StartTown.Y;
        }

        // Ziarno z małym lądem albo bez miejsca na wszystkie lokacje przechodzi na następne, więc każda gra da się ukończyć
        public static Campaign New(int seed, CharacterCore hero)
        {
            int playable = FindPlayableSeed(seed);
            hero.Silver = ShopCatalog.StartingSilver;
            hero.Health.GainHeroPoint();
            return new Campaign(playable, hero);
        }

        public static int FindPlayableSeed(int seed)
        {
            int current = seed;
            while (LargestLand(WorldMap.Generate(current)).Count < MinimumLand)
                current++;
            return current;
        }

        // Imiona wolnych towarzyszy. Werbować można tylko w osadzie, gdy w drużynie jest miejsce.
        public IReadOnlyList<string> Recruits()
        {
            if (CurrentSite?.Kind != SiteKind.Town || _party.Count >= MaxPartySize)
                return Array.Empty<string>();
            return Companions.Names.Where(name => _party.All(m => m.Name != name)).ToList();
        }

        // Towarzysz dołącza na poziomie drużyny i dorzuca do sakiewki własne startowe srebro
        public CharacterCore Recruit(string name)
        {
            if (!Recruits().Contains(name))
                return null;

            CharacterCore companion = Companions.Create(name, PartyLevel);
            companion.Experience = Hero.Experience;
            companion.Purse = Hero.Purse;
            // Srebro wnosi tylko przy pierwszym werbunku
            if (_everRecruited.Add(name))
                Hero.Silver += ShopCatalog.StartingSilver;
            companion.Health.GainHeroPoint();
            _party.Add(companion);
            return companion;
        }

        public Site SiteAt(int x, int y)
        {
            return _sites.FirstOrDefault(s => s.X == x && s.Y == y);
        }

        public bool IsCleared(Site site)
        {
            return _cleared.Contains((site.X, site.Y));
        }

        public bool CanWalk(int x, int y)
        {
            return x >= 0 && y >= 0 && x < Map.Width && y < Map.Height && WorldMap.IsVisitable(Map[x, y]);
        }

        public string Objective()
        {
            if (Completed)
                return Epilogue ? "Władca Popiołów został pokonany. Na tablicach w osadach są kolejne zlecenia." : "Władca Popiołów został pokonany.";
            if (FortressOpen)
                return $"Wszystkie klucze zdobyte. Idź do miejsca: {FortressName}.";
            return $"Zniszcz trzy leża i zdobądź klucze do twierdzy ({LairsCleared} z {LairCount}).";
        }

        // Wejście na nowe pole mapy. Zwraca, co się stało, a przy zasadzce plan walki przez out.
        public TravelEvent Travel(int x, int y, out EncounterPlan ambush)
        {
            ambush = null;
            if (!CanWalk(x, y))
                return TravelEvent.Blocked;
            if (x == X && y == Y)
                return TravelEvent.None;

            X = x;
            Y = y;
            StepsTaken++;
            StepsSinceFight++;
            StepsSinceTreatment++;
            StepsSinceWork++;

            if (CurrentSite != null)
            {
                DeliverQuests();
                return TravelEvent.EnteredSite;
            }
            if (QuestHere != null)
                return TravelEvent.EnteredQuest;

            if (!AmbushesOff && StepsSinceFight >= StepsBetweenAmbushes && Roller.Next(100) < AmbushPercent(Map[x, y]))
            {
                ambush = WildPlan();
                if (Sneaking && SneaksPast(ambush))
                {
                    ambush = null;
                    StepsSinceFight = 0;
                    return TravelEvent.Evaded;
                }
                return TravelEvent.Ambush;
            }
            return TravelEvent.None;
        }

        private static int AmbushPercent(Biome biome)
        {
            switch (biome)
            {
                case Biome.Forest:
                    return 12;
                case Biome.Mountains:
                    return 15;
                case Biome.Settlement:
                    return 3;
                default:
                    return 8;
            }
        }

        private static Threat WildThreat(Biome biome)
        {
            switch (biome)
            {
                case Biome.Forest:
                    return Threat.Moderate;
                case Biome.Mountains:
                    return Threat.Severe;
                default:
                    return Threat.Low;
            }
        }

        private EncounterPlan WildPlan()
        {
            Biome biome = Map[X, Y];
            Threat threat = WildThreat(biome);
            List<Statblock> enemies = MonsterFactory.ForBiome(Roller, PartyLevel, threat, biome, FightingSize);
            return new EncounterPlan(enemies, threat, null);
        }

        public EncounterPlan SitePlan(Site site)
        {
            if (site.Kind == SiteKind.Lair)
            {
                var data = LairData.First(l => l.Name == site.Name);
                List<Statblock> lair = new() { MonsterFactory.Create(data.Family, site.Level + BossLevelBonus, true, data.Boss, data.Token) };
                foreach (int level in GuardLevels(site.Level, site.Level - 1))
                    lair.Add(MonsterFactory.Create(data.Minion, level));
                return new EncounterPlan(lair, Threat.Severe, site, Hazards: SiteHazards(site));
            }

            List<Statblock> fortress = new() { MonsterFactory.CreateAshLord(FortressLevel + BossLevelBonus, FortressBoss, "boss_ash") };
            int guardLevel = FightingSize > 2 ? FortressLevel : FortressLevel - 1;
            foreach (int level in GuardLevels(FortressLevel, guardLevel))
                fortress.Add(MonsterFactory.Create(MonsterFactory.AshArcher, level));
            return new EncounterPlan(fortress, Threat.Extreme, site, Hazards: SiteHazards(site));
        }

        // Skład leży pod samotnego bohatera jest stały. Dla drużyny boss i obstawa rosną mniej więcej
        // o korektę budżetu z GM Core (30 XP za postać przy Severe, 40 przy Extreme).
        private int BossLevelBonus => FightingSize / 2;

        private IEnumerable<int> GuardLevels(int siteLevel, int guardLevel)
        {
            return FightingSize == 1
                ? new[] { siteLevel - 3 }
                : Enumerable.Repeat(guardLevel, Math.Min(FightingSize, 3));
        }

        public static MapStyle StyleOf(Site site) => site.Kind switch
        {
            SiteKind.Fortress => MapStyle.Keep,
            SiteKind.Lair => LairData.First(l => l.Name == site.Name).Style,
            _ => MapStyle.Outdoor
        };

        // Klimat, droga i rzeka z pola, na którym toczy się walka
        private Surroundings Around => new(Geography.ClimateOf(X, Y), Geography.RoadsAt(X, Y) != Links.None, Geography.RiversAt(X, Y) != Links.None);

        // Zwykłe starcia toczą się na terenie z mapy, a leża i twierdza mają własne wnętrza
        public Location LocationFor(EncounterPlan plan)
        {
            if (plan.Ground != GmGround.Map)
                return GmLocation(plan.Ground);
            MapStyle style = plan.Site == null ? MapStyle.Outdoor : StyleOf(plan.Site);

            if (style == MapStyle.Outdoor)
            {
                Biome biome = plan.Site != null ? Biome.Forest : Map[X, Y];
                return LocationGenerator.Generate(Seed, X, Y, biome, around: Around);
            }
            return LocationGenerator.GenerateInterior(WorldMap.LocationSeed(Seed, X, Y), Map[X, Y], style);
        }

        public Encounter BuildEncounter(EncounterPlan plan)
        {
            return BuildEncounter(plan, LocationFor(plan));
        }

        public Encounter BuildEncounter(EncounterPlan plan, Location location)
        {
            int[] spawnOrder = { 1, 2, 0, 3 };
            List<Combatant> units = new();
            foreach (CharacterCore member in Living)
            {
                // Nieprzytomny, który wyszedł już z Dying, budzi się przed następną walką z 1 HP
                if (member.Health.IsUnconscious)
                    member.Health.HealDamage(1);
                units.Add(new PlayerCombatant(member, ClassOf(member), location.PartySpawns[spawnOrder[units.Count]]));
            }
            int partySize = units.Count;
            List<GridPos> places = EnemyPlaces(location, plan.Enemies.Count);
            for (int i = 0; i < plan.Enemies.Count && i < places.Count; i++)
            {
                Statblock enemy = plan.Enemies[i];
                string name = plan.Enemies.Count(e => e.Name == enemy.Name) > 1 ? $"{enemy.Name} {i + 1}" : enemy.Name;
                units.Add(new MonsterCombatant(enemy, places[i], name));
            }
            Encounter encounter = new(location.Grid, units) { ExperienceMultiplier = PartyExperienceMultipliers[Math.Clamp(partySize, 1, MaxPartySize) - 1], GmPlaysMonsters = GmPlaysMonsters };
            PlaceHazards(encounter, location, plan.Hazards);
            return encounter;
        }

        public VictoryReward ResolveVictory(EncounterPlan plan, int levelBeforeFight)
        {
            FightsWon++;
            StepsSinceFight = 0;

            int silver = plan.Silver ?? Rewards.TreasureGp(levelBeforeFight, plan.Threat) * ShopCatalog.SilverPerGold * TreasureMultiplier;
            Hero.Silver += silver;

            Consumable potion = null;
            if (Roller.Next(100) < PotionDropPercent)
            {
                potion = FoundItem();
                Hero.AddItem(potion);
            }

            QuestOutcome quest = plan.Quest != null && _quests.Contains(plan.Quest) ? FinishQuest(plan.Quest, MinorAccomplishment, "Okolica jest bezpieczna.") : null;
            // Hero Pointy za awans ze zlecenia są już przyznane
            int levels = Math.Max(PartyLevel - levelBeforeFight, 0);
            int unpaid = levels - (quest?.LevelsGained ?? 0);
            foreach (CharacterCore member in _party)
            {
                TendAfterVictory(member);
                for (int i = 0; i < unpaid && !member.Health.IsDead; i++)
                    member.Health.GainHeroPoint();
            }

            if (plan.Site != null)
            {
                _cleared.Add((plan.Site.X, plan.Site.Y));
                if (plan.Site.Kind == SiteKind.Fortress)
                    Completed = true;
            }
            return new VictoryReward(silver, levels, potion, Completed && !Epilogue, quest?.Text);
        }

        // Połowa znalezisk to mikstury leczenia, a reszta dowolny zwykły przedmiot zużywalny z poziomu drużyny (własna zasada, nie PF2e)
        private Consumable FoundItem()
        {
            int level = Math.Max(PartyLevel, 1);
            if (Roller.Next(2) == 0)
                return ShopCatalog.Potions.Last(p => p.ItemLevel <= level);
            List<Consumable> fitting = ItemCatalog.Consumables.Where(c => c.IsCommon && c.ItemLevel <= level && c.ItemLevel >= level - 3).ToList();
            return fitting[Roller.Next(fitting.Count)];
        }

        // Po wygranej drużyna cuci nieprzytomnych. Umarłego ratują jego Hero Pointy, a bez nich czeka na wskrzeszenie w osadzie.
        private static void TendAfterVictory(CharacterCore member)
        {
            Spellcasting.Refocus(member, ClassOf(member));
            HealthTracker health = member.Health;
            if (!health.IsUnconscious)
                return;
            if (!health.IsDead)
                health.HealDamage(1);
            else if (health.SpendAllHeroPointsToSurvive())
            {
                health.IncreaseWounded();
            }
        }

        // Hero Pointy za uniknięcie śmierci: drużyna budzi się ranna w najbliższej osadzie. Wystarczy, że ma je jedna osoba.
        public bool HeroicRecovery()
        {
            if (!CanRecover)
                return false;

            Defeats++;
            foreach (CharacterCore member in _party)
            {
                if (!member.Health.SpendAllHeroPointsToSurvive())
                    member.Health.Restore(1, 0, member.Health.Wounded, 0);
                member.Health.IncreaseWounded();
            }
            StepsSinceFight = 0;
            Site town = NearestTown();
            X = town.X;
            Y = town.Y;
            DeliverQuests();
            return true;
        }

        public bool CanRecover => _party.Any(m => m.Health.HeroPoints > 0);

        public Site NearestTown()
        {
            return _sites.Where(s => s.Kind == SiteKind.Town).OrderBy(s => Math.Abs(s.X - X) + Math.Abs(s.Y - Y)).First();
        }

        // Odpoczynek w osadzie jest bezpieczny, kowal naprawia przy tym tarcze, a kapłan przywraca poległych (własna zasada kampanii, nie PF2e)
        public void RestInTown()
        {
            foreach (CharacterCore member in _party)
            {
                member.Rest();
                if (member.HasShield)
                    member.ShieldHp = member.ShieldMaxHp;
            }
        }

        // Obóz w dziczy leczy tak samo, ale może przerwać go zasadzka. Wtedy odpoczynku nie ma, a zwraca się plan walki.
        public EncounterPlan Camp()
        {
            if (!AmbushesOff && Roller.Next(100) < CampAmbushPercent)
                return WildPlan();
            foreach (CharacterCore member in Living)
                member.Rest();
            return null;
        }

        public bool CanTreatWounds =>
            Living.Any(m => m.Health.CurrentHp < m.Health.MaxHp)
            && Medic != null
            && StepsSinceTreatment >= (Medic.HasFeat(FeatList.ContinualRecovery) ? StepsBetweenContinualTreatments : StepsBetweenTreatments);

        // Rany opatruje najlepszy medyk w drużynie
        private CharacterCore Medic => Living
            .Where(m => m.GetSkillRank(SkillName.Medicine, ClassOf(m)) != ProficiencyRank.Untrained)
            .OrderByDescending(m => m.ComputeSkillBonus(SkillName.Medicine, ClassOf(m)))
            .FirstOrDefault();

        // Odporność po Treat Wounds dotyczy pacjenta, więc w jednym postoju można opatrzyć każdego rannego po razie
        public IReadOnlyList<TreatmentResult> TreatWounds()
        {
            CharacterCore medic = Medic;
            if (medic == null)
                return Array.Empty<TreatmentResult>();

            StepsSinceTreatment = 0;
            return Living
                .Where(m => m.Health.CurrentHp < m.Health.MaxHp)
                .ToList()
                .Select(m => new TreatmentResult(m, Healing.TreatWounds(medic, ClassOf(medic), m.Health)))
                .ToList();
        }

        // ---------- układ świata ----------

        private void PlaceSites()
        {
            Random random = new(Seed);
            List<(int X, int Y)> land = LargestLand(Map);
            (int X, int Y) start = land
                .OrderBy(c => Map[c.X, c.Y] == Biome.Settlement ? 0 : 1)
                .ThenBy(c => Math.Abs(c.X - Map.Width / 2) + Math.Abs(c.Y - Map.Height / 2))
                .First();
            Dictionary<(int X, int Y), int> distance = Distances(start);
            List<(int X, int Y)> ordered = distance.OrderBy(p => p.Value).ThenBy(p => p.Key.Y).ThenBy(p => p.Key.X).Select(p => p.Key).ToList();
            int farthest = distance[ordered[^1]];

            List<string> townNames = TownNames.OrderBy(_ => random.Next()).ToList();
            AddSite(SiteKind.Town, start, townNames[0], 0, "Bezpieczne miejsce: sklep i odpoczynek.");

            // Twierdza na końcu świata, leża po drodze do niej, coraz dalej
            AddSite(SiteKind.Fortress, ordered[^1], FortressName, FortressLevel, $"Siedziba: {FortressBoss}. Wejście wymaga trzech kluczy z leży. Zalecany poziom: {FortressLevel + 1}.");
            double[] lairDepth = { 0.3, 0.55, 0.8 };
            for (int i = 0; i < LairCount; i++)
            {
                var data = LairData[i];
                (int X, int Y) tile = FarEnough(ordered, distance, (int)(farthest * lairDepth[i]));
                AddSite(SiteKind.Lair, tile, data.Name, data.Level, $"{data.Boss} i obstawa. Zalecany poziom: {data.Level + 1}.");
            }

            for (int i = 1; i < TownCount; i++)
            {
                (int X, int Y) tile = ordered
                    .Where(c => Map[c.X, c.Y] == Biome.Settlement && IsFree(c))
                    .OrderBy(c => random.Next())
                    .DefaultIfEmpty(FarEnough(ordered, distance, farthest * i / TownCount))
                    .First();
                AddSite(SiteKind.Town, tile, townNames[i], 0, "Bezpieczne miejsce: sklep i odpoczynek.");
            }
        }

        private (int X, int Y) FarEnough(List<(int X, int Y)> ordered, Dictionary<(int X, int Y), int> distance, int wanted)
        {
            return ordered
                .Where(IsFree)
                .OrderBy(c => Math.Abs(distance[c] - wanted))
                .First();
        }

        private bool IsFree((int X, int Y) cell)
        {
            return _sites.All(s => Math.Abs(s.X - cell.X) + Math.Abs(s.Y - cell.Y) >= MinimumSiteSpacing);
        }

        private void AddSite(SiteKind kind, (int X, int Y) tile, string name, int level, string description)
        {
            _sites.Add(new Site(kind, tile.X, tile.Y, name, level, description));
        }

        public Dictionary<(int X, int Y), int> Distances((int X, int Y) from)
        {
            Dictionary<(int X, int Y), int> distance = new() { [from] = 0 };
            Queue<(int X, int Y)> queue = new();
            queue.Enqueue(from);
            while (queue.Count > 0)
            {
                (int X, int Y) cell = queue.Dequeue();
                foreach ((int X, int Y) next in Neighbors(cell))
                {
                    if (CanWalk(next.X, next.Y) && !distance.ContainsKey(next))
                    {
                        distance[next] = distance[cell] + 1;
                        queue.Enqueue(next);
                    }
                }
            }
            return distance;
        }

        private static IEnumerable<(int X, int Y)> Neighbors((int X, int Y) cell)
        {
            yield return (cell.X + 1, cell.Y);
            yield return (cell.X - 1, cell.Y);
            yield return (cell.X, cell.Y + 1);
            yield return (cell.X, cell.Y - 1);
        }

        private static List<(int X, int Y)> LargestLand(WorldMap map)
        {
            HashSet<(int X, int Y)> seen = new();
            List<(int X, int Y)> best = new();
            for (int y = 0; y < map.Height; y++)
            {
                for (int x = 0; x < map.Width; x++)
                {
                    if (!WorldMap.IsVisitable(map[x, y]) || seen.Contains((x, y)))
                        continue;

                    List<(int X, int Y)> region = new();
                    Queue<(int X, int Y)> queue = new();
                    queue.Enqueue((x, y));
                    seen.Add((x, y));
                    while (queue.Count > 0)
                    {
                        (int X, int Y) cell = queue.Dequeue();
                        region.Add(cell);
                        foreach ((int X, int Y) next in Neighbors(cell))
                        {
                            bool inside = next.X >= 0 && next.Y >= 0 && next.X < map.Width && next.Y < map.Height;
                            if (inside && WorldMap.IsVisitable(map[next.X, next.Y]) && seen.Add(next))
                                queue.Enqueue(next);
                        }
                    }
                    if (region.Count > best.Count)
                        best = region;
                }
            }
            return best;
        }

        // ---------- zapis ----------

        public CampaignSave ToSave()
        {
            return new CampaignSave(
                Seed, CharacterRepository.ToSave(Hero), X, Y,
                _cleared.Select(c => new[] { c.X, c.Y }).ToList(),
                FightsWon, Defeats, StepsTaken, StepsSinceFight, StepsSinceTreatment, Completed,
                _party.Skip(1).Select(CharacterRepository.ToSave).ToList(),
                _quests.ToList(), new Dictionary<string, int>(_boardRounds), _everRecruited.ToList(), QuestsDone, StepsSinceWork, Sneaking, Epilogue,
                _postedQuests.ToList(), _gmEncounters.ToList(), AmbushesOff, GmPlaysMonsters);
        }

        public static Campaign FromSave(CampaignSave save)
        {
            Campaign campaign = new(save.Seed, CharacterRepository.FromSave(save.Hero))
            {
                X = save.X,
                Y = save.Y,
                FightsWon = save.FightsWon,
                Defeats = save.Defeats,
                StepsTaken = save.StepsTaken,
                StepsSinceFight = save.StepsSinceFight,
                StepsSinceTreatment = save.StepsSinceTreatment,
                Completed = save.Completed,
                QuestsDone = save.QuestsDone,
                StepsSinceWork = save.StepsSinceWork,
                Sneaking = save.Sneaking,
                Epilogue = save.Epilogue,
                AmbushesOff = save.AmbushesOff,
                GmPlaysMonsters = save.GmPlaysMonsters
            };
            foreach (CharacterSave companionSave in (save.Companions ?? new List<CharacterSave>()).Take(MaxPartySize - 1))
            {
                CharacterCore companion = CharacterRepository.FromSave(companionSave);
                companion.Purse = campaign.Hero.Purse;
                campaign._party.Add(companion);
            }
            foreach (int[] cell in save.Cleared ?? new List<int[]>())
                campaign._cleared.Add((cell[0], cell[1]));
            // Wyzwanie ze starszego zapisu nie ma listy umiejętności, więc przepada
            campaign._quests.AddRange((save.Quests ?? new List<Quest>()).Where(q => q.Kind != QuestKind.Challenge || q.Skills.Count > 0));
            campaign._postedQuests.AddRange(save.PostedQuests ?? new List<Quest>());
            campaign._gmEncounters.AddRange(save.GmEncounters ?? new List<GmEncounter>());
            foreach (KeyValuePair<string, int> round in save.BoardRounds ?? new Dictionary<string, int>())
                campaign._boardRounds[round.Key] = round.Value;
            campaign._everRecruited.UnionWith(save.EverRecruited ?? campaign._party.Skip(1).Select(m => m.Name).ToList());
            return campaign;
        }
    }

    public record CampaignSave(
        int Seed,
        CharacterSave Hero,
        int X,
        int Y,
        List<int[]> Cleared,
        int FightsWon,
        int Defeats,
        int StepsTaken,
        int StepsSinceFight,
        int StepsSinceTreatment,
        bool Completed,
        List<CharacterSave> Companions = null,
        List<Quest> Quests = null,
        Dictionary<string, int> BoardRounds = null,
        List<string> EverRecruited = null,
        int QuestsDone = 0,
        int StepsSinceWork = Campaign.StepsBetweenJobs,
        bool Sneaking = false,
        bool Epilogue = false,
        List<Quest> PostedQuests = null,
        List<GmEncounter> GmEncounters = null,
        bool AmbushesOff = false,
        bool GmPlaysMonsters = false);
}
