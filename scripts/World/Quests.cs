using System.Collections.Generic;
using System.Linq;
using Tracefinder.Character;

namespace Tracefinder.World
{
    public enum QuestKind
    {
        Hunt,
        Delivery,
        Challenge
    }

    // Sposób na wyzwanie: umiejętność i opis próby
    public record Approach(SkillName Skill, string Text);

    public record QuestScenario(string Key, QuestKind Kind, string Title, string Text, Approach[] Approaches = null, string Won = null, string Lost = null);

    // Zlecenie z tablicy w osadzie. Treść siedzi w scenariuszu, a tu jest tylko to, co trafia do zapisu.
    public class Quest
    {
        public string Id { get; init; }
        public string Scenario { get; init; }
        public string Town { get; init; }
        public int X { get; init; }
        public int Y { get; init; }
        public int Level { get; init; }
        public int Successes { get; set; }
        public int Failures { get; set; }
        public List<SkillName> Tried { get; init; } = new();

        private QuestScenario Data => QuestList.ByKey(Scenario);
        public QuestKind Kind => Data.Kind;
        public string Title => Data.Title;
        public string Text => Data.Text;
        public QuestScenario Story => Data;
        public IEnumerable<Approach> Approaches => (Data.Approaches ?? []).Where(a => !Tried.Contains(a.Skill));
    }

    // Własne scenariusze kampanii, nie pochodzą z podręcznika
    public static class QuestList
    {
        public static readonly IReadOnlyList<QuestScenario> All =
        [
            new("flock", QuestKind.Hunt, "Wybite stada", "Coś zabija owce na pastwiskach. Pasterze znaleźli legowisko, ale nikt nie chce tam iść."),
            new("road", QuestKind.Hunt, "Zamknięty trakt", "Od tygodnia żaden wóz nie wrócił tą drogą. Kupcy płacą za jej oczyszczenie."),
            new("mill", QuestKind.Hunt, "Nocne wycie", "Młynarz przysięga, że co noc coś krąży bliżej jego drzwi. Ślady prowadzą w dzicz."),
            new("hunters", QuestKind.Hunt, "Zaginieni myśliwi", "Trzech myśliwych nie wróciło na czas. Trzeba sprawdzić ich ostatnie obozowisko."),

            new("letter", QuestKind.Delivery, "List z pieczęcią", "Wójt prosi o doręczenie listu do rąk własnych. Pieczęć ma dotrzeć cała."),
            new("medicine", QuestKind.Delivery, "Leki na gorączkę", "W sąsiedniej osadzie szerzy się gorączka. Zielarka przygotowała skrzynkę leków."),
            new("bell", QuestKind.Delivery, "Serce dzwonu", "Ludwisarz odlał nowe serce dzwonu. Jest ciężkie, a kapliczka czeka."),
            new("seed", QuestKind.Delivery, "Ziarno na siew", "Ostatnie dobre ziarno musi zdążyć przed deszczem."),

            new("bridge", QuestKind.Challenge, "Zerwany most", "Powódź zerwała most, a po drugiej stronie utknęła rodzina z chorym dzieckiem.",
                [new(SkillName.Athletics, "Przepłyń rzekę z liną"), new(SkillName.Crafting, "Zbuduj tratwę z resztek mostu"), new(SkillName.Survival, "Znajdź bród w górze rzeki")],
                "Rodzina jest bezpieczna po właściwej stronie rzeki.", "Woda porwała linę. Rodzinę wyprowadzą dopiero ludzie z osady."),
            new("feud", QuestKind.Challenge, "Spór o studnię", "Dwie rodziny kłócą się o studnię i lada chwila sięgną po widły.",
                [new(SkillName.Diplomacy, "Zaproponuj podział dni"), new(SkillName.Society, "Przypomnij stare prawo gminne"), new(SkillName.Intimidation, "Każ wszystkim odłożyć widły")],
                "Obie rodziny piją z jednego wiadra, choć bez uśmiechu.", "Padły ciosy. Studnię zasypano, żeby nikt jej nie miał."),
            new("shrine", QuestKind.Challenge, "Milcząca kapliczka", "Kapliczka przestała odpowiadać na modlitwy, a świece gasną bez wiatru.",
                [new(SkillName.Religion, "Odpraw właściwy obrzęd"), new(SkillName.Occultism, "Wytrop obcą obecność"), new(SkillName.Arcana, "Zbadaj znaki pod ołtarzem")],
                "Świece znów płoną, a w środku jest cieplej niż na dworze.", "Cisza się pogłębiła. Kapłani zamknęli drzwi na klucz."),
            new("beast", QuestKind.Challenge, "Ranny niedźwiedź", "W starych wnykach utknął niedźwiedź. Jest zbyt groźny, żeby podejść, i zbyt chudy, żeby go zostawić.",
                [new(SkillName.Nature, "Uspokój zwierzę"), new(SkillName.Medicine, "Opatrz łapę"), new(SkillName.Thievery, "Otwórz zardzewiały zamek wnyków")],
                "Niedźwiedź odchodzi w las i ani razu się nie ogląda.", "Zwierzę wyrwało się razem z wnykami i zniknęło w gęstwinie."),
            new("ledger", QuestKind.Challenge, "Fałszywy poborca", "Ktoś zbiera podatki w imieniu wójta, choć wójt nikogo nie wysłał. Jego obóz jest niedaleko.",
                [new(SkillName.Deception, "Podaj się za jego wspólnika"), new(SkillName.Stealth, "Podkradnij się po księgę"), new(SkillName.Society, "Wytknij błędy w dokumentach")],
                "Księga i pieniądze wracają do osady.", "Poborca zwinął obóz, zanim ktokolwiek zdążył go zatrzymać."),
            new("tower", QuestKind.Challenge, "Światło na wieży", "Na ruinie wieży co noc pali się niebieskie światło. Dzieci zakładają się, kto tam wejdzie.",
                [new(SkillName.Acrobatics, "Wejdź po walących się schodach"), new(SkillName.Arcana, "Rozpoznaj zaklęcie z daleka"), new(SkillName.Athletics, "Wespnij się po murze")],
                "Stara latarnia maga gaśnie, a jej kryształ trafia do osady.", "Schody runęły. Światło pali się dalej, ale nikt już nie wejdzie na górę."),
            new("festival", QuestKind.Challenge, "Święto bez muzyki", "Grajkowie utknęli w drodze, a święto zaczyna się dziś. Goście już się nudzą.",
                [new(SkillName.Performance, "Wyjdź na scenę"), new(SkillName.Acrobatics, "Pokaż sztuczki na linie"), new(SkillName.Diplomacy, "Namów gości, żeby sami śpiewali")],
                "Tańce trwają do świtu.", "Goście rozeszli się przed zmrokiem."),
            new("mine", QuestKind.Challenge, "Zasypany szyb", "Strop w kopalni runął i z drugiej strony słychać stukanie.",
                [new(SkillName.Crafting, "Podeprzyj strop"), new(SkillName.Athletics, "Odrzuć głazy"), new(SkillName.Medicine, "Utrzymaj rannych przy życiu")],
                "Wszyscy górnicy wychodzą na światło dzienne.", "Udało się wyciągnąć tylko część górników. Szyb trzeba było zamknąć.")
        ];

        private static readonly Dictionary<string, QuestScenario> Keys = All.ToDictionary(s => s.Key);

        public static QuestScenario ByKey(string key) => key == null ? null : Keys.GetValueOrDefault(key);
    }
}
