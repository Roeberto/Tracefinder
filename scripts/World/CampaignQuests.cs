using System;
using System.Collections.Generic;
using System.Linq;
using Tracefinder.Character;
using Tracefinder.Gameplay;
using Tracefinder.Items;

namespace Tracefinder.World
{
    // Rozliczenie zlecenia albo próby
    public record QuestOutcome(string Text, int Silver, int Experience, int LevelsGained);

    public record WorkResult(CharacterCore Worker, SkillName Skill, DegreeOfSuccess Degree, int Silver);

    // Zlecenia, praca i skradanie, czyli wszystko poza walką
    public partial class Campaign
    {
        public const int MaxActiveQuests = 3;
        public const int StepsBetweenJobs = 12;
        // Earn Income pozwala zostać przy zadaniu na kolejne dni bez nowego rzutu; w grze praca trwa zawsze tydzień
        private const int WorkDays = 7;
        private const int NearestQuestSteps = 4;
        private const int FarthestQuestSteps = 9;
        // Dwa sukcesy przed dwiema porażkami; krytyczne liczą się podwójnie. Własna zasada, nie PF2e.
        private const int NeededResults = 2;
        private const int ChallengeSkills = 3;

        // GM Core s. 56: XP za małe i średnie osiągnięcie
        private const int MinorAccomplishment = 10;
        private const int ModerateAccomplishment = 30;

        // Player Core s. 228, Income Earned, w miedziakach na dzień: porażka, Trained, Expert, Master, Legendary. Ostatni wiersz to krytyk na poziomie 20.
        private static readonly int[][] Income =
        [
            [1, 5, 5, 5, 5], [2, 20, 20, 20, 20], [4, 30, 30, 30, 30], [8, 50, 50, 50, 50], [10, 70, 80, 80, 80], [20, 90, 100, 100, 100], [30, 150, 200, 200, 200],
            [40, 200, 250, 250, 250], [50, 250, 300, 300, 300], [60, 300, 400, 400, 400], [70, 400, 500, 600, 600], [80, 500, 600, 800, 800], [90, 600, 800, 1000, 1000],
            [100, 700, 1000, 1500, 1500], [150, 800, 1500, 2000, 2000], [200, 1000, 2000, 2800, 2800], [250, 1300, 2500, 3600, 4000], [300, 1500, 3000, 4500, 5500],
            [400, 2000, 4500, 7000, 9000], [600, 3000, 6000, 10000, 13000], [800, 4000, 7500, 15000, 20000], [800, 5000, 9000, 17500, 30000]
        ];

        private readonly List<Quest> _quests = new();
        private readonly Dictionary<string, int> _boardRounds = new();
        private readonly HashSet<string> _everRecruited = new();
        private readonly List<string> _news = new();

        public IReadOnlyList<Quest> Quests => _quests;
        public int QuestsDone { get; private set; }
        public int StepsSinceWork { get; private set; } = StepsBetweenJobs;
        // Avoid Notice: ostrożny marsz w połowie szybkości, z szansą ominięcia zasadzki
        public bool Sneaking { get; set; }
        // Gra po pokonaniu Władcy Popiołów
        public bool Epilogue { get; private set; }

        private int ExperienceFor(int award) => award * PartyExperienceMultipliers[Math.Clamp(FightingSize, 1, MaxPartySize) - 1];

        public bool ContinueAfterEnd()
        {
            if (!Completed)
                return false;
            Epilogue = true;
            return true;
        }

        // Komunikaty z podróży, np. o doręczonej przesyłce. Odczytanie je czyści.
        public IReadOnlyList<string> TakeNews()
        {
            List<string> news = _news.ToList();
            _news.Clear();
            return news;
        }

        // ---------- zlecenia ----------

        // Po jednym zleceniu każdego rodzaju. Tablica zmienia się dopiero po rozliczeniu zlecenia z tej osady.
        public IReadOnlyList<Quest> QuestBoard()
        {
            Site town = CurrentSite;
            if (town?.Kind != SiteKind.Town)
                return Array.Empty<Quest>();

            int round = _boardRounds.GetValueOrDefault(town.Name);
            Random random = new(WorldMap.LocationSeed(Seed + 977 * (round + 1), town.X, town.Y));
            List<(int X, int Y)> wild = Distances((town.X, town.Y))
                .Where(p => p.Value is >= NearestQuestSteps and <= FarthestQuestSteps && SiteAt(p.Key.X, p.Key.Y) == null)
                .Select(p => p.Key).OrderBy(p => p.Y).ThenBy(p => p.X).ToList();
            List<Site> otherTowns = _sites.Where(s => s.Kind == SiteKind.Town && s != town).ToList();
            List<Quest> offers = new();
            foreach (QuestKind kind in Enum.GetValues<QuestKind>())
            {
                List<SkillName> skills = kind == QuestKind.Challenge ? Enum.GetValues<SkillName>().OrderBy(_ => random.Next()).Take(ChallengeSkills).ToList() : new();
                int spot = random.Next(int.MaxValue);
                if (kind == QuestKind.Delivery ? otherTowns.Count == 0 : wild.Count == 0)
                    continue;
                (int x, int y) = kind == QuestKind.Delivery ? (otherTowns[spot % otherTowns.Count].X, otherTowns[spot % otherTowns.Count].Y) : wild[spot % wild.Count];
                offers.Add(new Quest { Id = $"{town.Name}/{round}/{kind}", Kind = kind, Town = town.Name, X = x, Y = y, Level = PartyLevel, Skills = skills });
            }
            List<Quest> open = offers.Where(o => _quests.All(q => q.Id != o.Id && (q.X != o.X || q.Y != o.Y || o.Kind == QuestKind.Delivery))).ToList();
            open.AddRange(_postedQuests.Where(q => q.Town == town.Name));
            return open;
        }

        public bool AcceptQuest(string id)
        {
            if (_quests.Count >= MaxActiveQuests || QuestBoard().FirstOrDefault(q => q.Id == id) is not Quest offer)
                return false;
            _quests.Add(offer);
            _postedQuests.Remove(offer);
            return true;
        }

        // Porzucone zlecenie wraca na tablicę
        public bool AbandonQuest(string id)
        {
            Quest quest = _quests.FirstOrDefault(q => q.Id == id);
            if (quest == null)
                return false;
            _quests.Remove(quest);
            if (quest.FromGm && quest.Town != null)
                _postedQuests.Add(quest);
            return true;
        }

        // Cel zlecenia na obecnym polu; przesyłki rozliczają się same po wejściu do osady
        public Quest QuestHere => _quests.FirstOrDefault(q => q.Kind != QuestKind.Delivery && q.X == X && q.Y == Y);

        public int QuestSilver(Quest quest)
        {
            if (quest.Silver is int promised)
                return promised;
            int silver = Rewards.TreasureGp(quest.Level, Threat.Low) * ShopCatalog.SilverPerGold;
            return quest.Kind == QuestKind.Challenge ? silver : silver / 2;
        }

        // Dokąd i po co idzie drużyna
        public string QuestGoal(Quest quest)
        {
            return quest.Kind == QuestKind.Delivery ? $"zanieś do osady {SiteAt(quest.X, quest.Y)?.Name}" : quest.Kind == QuestKind.Hunt ? "pokonaj potwory" : "pomóż na miejscu";
        }

        private void DeliverQuests()
        {
            foreach (Quest quest in _quests.Where(q => q.Kind == QuestKind.Delivery && q.X == X && q.Y == Y).ToList())
                _news.Add(FinishQuest(quest, MinorAccomplishment, "Przesyłka dotarła.").Text);
        }

        public EncounterPlan QuestPlan(Quest quest)
        {
            if (quest?.Kind != QuestKind.Hunt || quest != QuestHere)
                return null;
            if (quest.Encounter != null)
                return GmPlan(quest.Encounter, quest);
            Threat threat = Epilogue ? Threat.Severe : Threat.Moderate;
            return new EncounterPlan(MonsterFactory.ForBiome(Roller, PartyLevel, threat, Map[X, Y], FightingSize), threat, null, quest);
        }

        private QuestOutcome FinishQuest(Quest quest, int award, string result)
        {
            Close(quest);
            QuestsDone++;
            int silver = QuestSilver(quest);
            Hero.Silver += silver;
            (int experience, int levels) = Award(quest.Experience ?? ExperienceFor(award));
            // Średnie osiągnięcie daje zwykle także Hero Point (GM Core s. 56)
            bool heroPoint = quest.FromGm ? quest.HeroPoint : award >= ModerateAccomplishment;
            Consumable item = ItemCatalog.Find(quest.Item);
            if (item != null)
                Hero.AddItem(item);
            if (heroPoint)
            {
                foreach (CharacterCore member in Living)
                    member.Health.GainHeroPoint();
            }
            return new QuestOutcome($"{quest.Name}: {result} Nagroda: {silver / ShopCatalog.SilverPerGold} gp i {experience} XP{(item != null ? $", {item.Name}" : "")}{(heroPoint ? " oraz Hero Point dla każdego" : "")}.", silver, experience, levels);
        }

        private void Close(Quest quest)
        {
            _quests.Remove(quest);
            if (!quest.FromGm)
                _boardRounds[quest.Town] = _boardRounds.GetValueOrDefault(quest.Town) + 1;
        }

        private (int Experience, int Levels) Award(int experience)
        {
            int before = PartyLevel;
            foreach (CharacterCore member in Living)
                member.AddExperience(experience, ClassOf(member));
            int levels = PartyLevel - before;
            for (int i = 0; i < levels; i++)
            {
                foreach (CharacterCore member in Living)
                    member.Health.GainHeroPoint();
            }
            return (experience, levels);
        }

        // Próbę podejmuje ten, kto radzi sobie najlepiej
        public CharacterCore BestAt(SkillName skill) => Living.OrderByDescending(m => m.ComputeSkillBonus(skill, ClassOf(m))).First();

        public int SkillBonusOf(CharacterCore member, SkillName skill) => member.ComputeSkillBonus(skill, ClassOf(member));

        // Jedna próba w wyzwaniu. Zwraca null, gdy to podejście nie jest już dostępne.
        public QuestOutcome AttemptChallenge(Quest quest, SkillName skill)
        {
            if (quest == null || quest != QuestHere || quest.Kind != QuestKind.Challenge || !quest.Approaches.Contains(skill))
                return null;

            CharacterCore member = BestAt(skill);
            int bonus = SkillBonusOf(member, skill);
            Check.Result roll = Check.Roll(bonus, quest.CheckDc);
            quest.Tried.Add(skill);
            int weight = roll.Degree is DegreeOfSuccess.CriticalSuccess or DegreeOfSuccess.CriticalFailure ? 2 : 1;
            if (roll.Degree >= DegreeOfSuccess.Success)
                quest.Successes += weight;
            else
                quest.Failures += weight;

            string text = $"{member.Name}, {skill}: {roll.Natural} + {bonus} = {roll.Total} przeciw DC {roll.Dc}, {(roll.Degree >= DegreeOfSuccess.Success ? "udało się" : "nie udało się")}. ";
            if (quest.Successes >= NeededResults)
            {
                QuestOutcome done = FinishQuest(quest, ModerateAccomplishment, "udane.");
                return done with { Text = text + done.Text };
            }
            if (quest.Failures >= NeededResults)
            {
                Close(quest);
                return new QuestOutcome($"{text}{quest.Name}: nieudane.", 0, 0, 0);
            }
            return new QuestOutcome($"{text}Sukcesy {quest.Successes} z {NeededResults}, porażki {quest.Failures} z {NeededResults}.", 0, 0, 0);
        }

        // ---------- praca w osadzie ----------

        public bool CanWork => CurrentSite?.Kind == SiteKind.Town && StepsSinceWork >= StepsBetweenJobs && Living.Any(m => TradeOf(m) != null);

        // Earn Income: Crafting albo Performance, tylko dla wyszkolonych. Lore gra nie śledzi.
        private static SkillName? TradeOf(CharacterCore member)
        {
            ClassStats cls = ClassOf(member);
            return new[] { SkillName.Crafting, SkillName.Performance }
                .Where(s => member.GetSkillRank(s, cls) != ProficiencyRank.Untrained)
                .OrderByDescending(s => member.ComputeSkillBonus(s, cls))
                .Select(s => (SkillName?)s).FirstOrDefault();
        }

        public static int IncomeCopper(int level, ProficiencyRank rank, DegreeOfSuccess degree)
        {
            int task = Math.Clamp(level, 0, 20);
            return degree switch
            {
                DegreeOfSuccess.CriticalFailure => 0,
                DegreeOfSuccess.Failure => Income[task][0],
                DegreeOfSuccess.Success => Income[task][(int)rank],
                _ => Income[task + 1][(int)rank]
            };
        }

        public IReadOnlyList<WorkResult> Work()
        {
            if (!CanWork)
                return Array.Empty<WorkResult>();
            StepsSinceWork = 0;
            List<WorkResult> results = new();
            foreach (CharacterCore member in Living)
            {
                if (TradeOf(member) is not SkillName trade)
                    continue;
                Check.Result roll = Check.Roll(SkillBonusOf(member, trade), Check.LevelDc(member.Level));
                int silver = IncomeCopper(member.Level, member.GetSkillRank(trade, ClassOf(member)), roll.Degree) * WorkDays / 10;
                results.Add(new WorkResult(member, trade, roll.Degree, silver));
            }
            Hero.Silver += results.Sum(r => r.Silver);
            return results;
        }

        // ---------- skradanie ----------

        // Uproszczenie: jeden rzut najgorzej skradającej się osoby przeciw najwyższej Percepcji wrogów
        private bool SneaksPast(EncounterPlan ambush)
        {
            int bonus = Living.Min(m => SkillBonusOf(m, SkillName.Stealth));
            Check.Result roll = Check.Roll(bonus, 10 + ambush.Enemies.Max(e => e.Perception));
            bool hidden = roll.Degree >= DegreeOfSuccess.Success;
            string enemies = string.Join(", ", ambush.Enemies.Select(e => e.Name).Distinct());
            if (hidden)
                _news.Add($"Udało się ominąć wrogów ({enemies}): Skradanie {roll.Total} przeciw DC {roll.Dc}.");
            return hidden;
        }

        // ---------- towarzysze ----------

        // Odprawiony towarzysz zabiera swój sprzęt, a po ponownym werbunku zaczyna od nowego
        public bool Dismiss(string name)
        {
            if (CurrentSite?.Kind != SiteKind.Town)
                return false;
            return _party.RemoveAll(m => m != Hero && m.Name == name) > 0;
        }
    }
}
