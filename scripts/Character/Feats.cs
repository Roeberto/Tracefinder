using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace Tracefinder.Character
{
    public enum FeatCategory
    {
        Ancestry,
        Class,
        Skill,
        General
    }

    // Czy wybór feata coś zmienia w tej grze
    public enum FeatStatus
    {
        NotInGame, // tylko opis
        PassiveEffects, // działają efekty stałe: rangi, HP, szybkość, nadane opcje
        Works // działa w całości, także w walce
    }

    // Dane z systemu PF2e dla Foundry VTT (gałąź v14-dev)
    public class Feat : CharacterOption
    {
        [JsonPropertyName("c")] public string CategoryName { get; init; }
        [JsonPropertyName("pre")] public List<Requirement> Requirements { get; init; } = new();
        [JsonPropertyName("act")] public string Actions { get; init; } // 1, 2, 3, reaction, free albo null
        [JsonPropertyName("max")] public int MaxTaken { get; init; } = 1;
        [JsonPropertyName("r")] public string Rarity { get; init; }
        [JsonPropertyName("live")] public int Live { get; init; }

        public FeatCategory Category => CategoryName switch
        {
            "ancestry" => FeatCategory.Ancestry,
            "class" => FeatCategory.Class,
            "skill" => FeatCategory.Skill,
            _ => FeatCategory.General
        };

        public FeatStatus Status => FeatList.Summaries.ContainsKey(Name) ? FeatStatus.Works : Live > 0 ? FeatStatus.PassiveEffects : FeatStatus.NotInGame;

        // Polski opis działania w grze, a dla pozostałych featów oryginalny tekst
        public string Summary => FeatList.Summaries.GetValueOrDefault(Name) ?? Text;

        public bool IsArchetype => Traits.Contains("archetype");

        public bool IsForClass(ClassStats classStats)
        {
            return Category == FeatCategory.Class && !IsArchetype && Traits.Contains(classStats.Data.Slug);
        }

        public bool IsForAncestry(CharacterBuild build)
        {
            return Category == FeatCategory.Ancestry && Traits.Exists(build.AncestryTraits.Contains);
        }

        // Feat archetypu wymaga jego dedykacji, bezpośrednio albo przez inny feat
        public bool BelongsTo(Feat dedication)
        {
            return BelongsTo(dedication.Id, 0);
        }

        private bool BelongsTo(string dedicationId, int depth)
        {
            if (depth > 6 || Traits.Contains("dedication"))
                return false;
            foreach (Requirement requirement in Requirements)
            {
                foreach (RequirementOption option in requirement.Any ?? new List<RequirementOption>())
                {
                    if (option.Has == dedicationId || (OptionData.Find(option.Has) is Feat feat && feat.IsArchetype && feat.BelongsTo(dedicationId, depth + 1)))
                        return true;
                }
            }
            return false;
        }
    }

    public static class FeatList
    {
        // Featy, których działanie w grze jest zaprogramowane
        public static readonly IReadOnlyDictionary<string, string> Summaries = new Dictionary<string, string>
        {
            ["Shield Block"] = "Reakcja: podniesiona tarcza pochłania część obrażeń z ataku fizycznego i sama się przy tym niszczy.",
            ["Vicious Swing"] = "Atak wręcz za dwie akcje z dodatkową kością obrażeń. Liczy się jak dwa ataki do MAP.",
            ["Reactive Shield"] = "Reakcja: podnosisz tarczę, gdy dzięki temu atak wręcz by chybił.",
            ["Nimble Dodge"] = "Reakcja: +2 do AC, gdy dzięki temu atak by chybił.",
            ["Reach Spell"] = "Dodatkowa akcja zwiększa zasięg zaklęcia o 30 stóp. Zużywa się sama, gdy cel jest dalej niż zwykły zasięg.",
            ["Healing Hands"] = "Heal używa k10 zamiast k8.",
            ["Toughness"] = "Dodatkowe HP równe poziomowi postaci.",
            ["Fleet"] = "Szybkość większa o 5 stóp.",
            ["Incredible Initiative"] = "Premia +2 do inicjatywy.",
            ["Battle Medicine"] = "Raz na walkę dla każdego pacjenta: opatrujesz siebie albo sąsiada jedną akcją. Wymaga wyszkolenia w Medycynie.",
            ["Natural Ambition"] = "Dodatkowy feat klasowy.",
            ["General Training"] = "Dodatkowy feat ogólny.",
            ["Lunge"] = "Strike bronią wręcz sięga o 5 stóp dalej.",
            ["Quick Shield Block"] = "Dodatkowa reakcja co turę, tylko na Shield Block.",
            ["Mobility"] = "Stride na najwyżej połowę szybkości nie wyzwala reakcji.",
            ["Gang Up"] = "Flankujesz z sojusznikiem, który sięga celu, niezależnie od ustawienia.",
            ["Opportune Backstab"] = "Reakcja: Strike w przeciwnika, którego sojusznik właśnie trafił wręcz.",
            ["Communal Healing"] = "Heal leczy też drugą, najbardziej ranną osobę w zasięgu o rangę zaklęcia.",
            ["Diehard"] = "Giniesz dopiero przy Dying 5.",
            ["Continual Recovery"] = "Rany można opatrywać znacznie częściej. Wymaga eksperta w Medycynie.",
            ["Exacting Strike"] = "Po wcześniejszym ataku: Strike, który przy zwykłej porażce nie zwiększa kary za kolejne ataki.",
            ["Snagging Strike"] = "Z wolną ręką: po trafieniu cel jest off-guard do początku twojej następnej tury.",
            ["Sudden Charge"] = "Dwie akcje: biegniesz na podwójną szybkość i uderzasz wręcz.",
            ["Defensive Advance"] = "Dwie akcje: podnosisz tarczę, podchodzisz i uderzasz wręcz.",
            ["Combat Assessment"] = "Strike wręcz, a po trafieniu darmowe przypomnienie sobie wiedzy o celu.",
            ["Intimidating Strike"] = "Dwie akcje: Strike wręcz, który po zadaniu obrażeń wywołuje strach 1, a przy krytycznym trafieniu 2.",
            ["Brutish Shove"] = "Po wcześniejszym ataku bronią dwuręczną: trafienie odpycha cel o 5 stóp, a cel traci obronę nawet przy zwykłej porażce.",
            ["Combat Grab"] = "Po wcześniejszym ataku, z wolną ręką: trafienie od razu łapie cel w chwyt.",
            ["Dueling Parry"] = "Z jednoręczną bronią i pustą drugą ręką: +2 do AC do początku następnej tury.",
            ["Dueling Riposte"] = "Reakcja: podczas Dueling Parry uderzasz wroga, który krytycznie chybił wręcz.",
            ["Double Slice"] = "Dwie akcje, po broni wręcz w każdej ręce: dwa ciosy w jeden cel z tą samą karą za kolejne ataki.",
            ["Twin Takedown"] = "Po broni wręcz w każdej ręce: za jedną akcję cios każdą z nich w zdobycz.",
            ["Twin Feint"] = "Dwie akcje, po broni wręcz w każdej ręce: dwa ciosy, przy drugim cel jest off-guard.",
            ["Twin Parry"] = "Po broni wręcz w każdej ręce: +1 do AC do początku następnej tury, z bronią parry +2.",
            ["Twin Riposte"] = "Reakcja przy działającym Twin Parry: gdy wróg krytycznie chybi, oddajesz cios.",
            ["Dual Finisher"] = "Finiszer dwiema brońmi: po jednym ciosie w dwóch różnych wrogów.",
            ["Quick Bomber"] = "Wyjęcie i rzut bombą albo fiolką kosztuje razem jedną akcję zamiast dwóch.",
            ["Far Lobber"] = "Bomby mają przedział zasięgu 30 stóp zamiast 20.",
            ["Expanded Splash"] = "Rozbryzg bomby sięga 10 stóp i zadaje dodatkowo tyle, ile wynosi modyfikator INT.",
            ["Sticky Bomb"] = "Trafiona bombą istota dostaje obrażenia ciągłe równe rozbryzgowi.",
            ["Poison Weapon"] = "Pokrycie broni trucizną kosztuje jedną akcję zamiast dwóch.",
            ["Double Shot"] = "Dwie akcje: dwa strzały z karą -2, każdy w inny cel.",
            ["Triple Shot"] = "Double Shot może trafić dwa razy w ten sam cel.",
            ["Dual-Handed Assault"] = "Raz na turę: Strike jednoręczną bronią trzymaną na chwilę oburącz, mocniejszy o liczbę kości obrażeń.",
            ["Parting Shot"] = "Dwie akcje: odskakujesz o krok i strzelasz, a cel jest off-guard.",
            ["Slam Down"] = "Dwie akcje: Strike wręcz, a po trafieniu próba przewrócenia celu bez większej kary.",
            ["Swipe"] = "Dwie akcje: jeden rzut ataku wręcz przeciw dwóm sąsiadującym wrogom.",
            ["Advantageous Assault"] = "Po wcześniejszym ataku: mocniejszy cios w powalonego albo trzymanego wroga, który rani także przy zwykłej porażce.",
            ["Dazing Blow"] = "Po wcześniejszym ataku: cios w trzymanego wroga, który może go ogłuszyć.",
            ["Shatter Defenses"] = "Po wcześniejszym ataku: trafiony przestraszony wróg jest off-guard, póki się boi.",
            ["Incredible Aim"] = "Dwie akcje: strzał z premią +2, na który nie działa ukrycie w mgle.",
            ["Positioning Assault"] = "Dwie akcje: trafienie bronią dwuręczną przestawia cel o 5 stóp.",
            ["Certain Strike"] = "Po wcześniejszym ataku: Strike wręcz, który przy zwykłej porażce zadaje stałą część obrażeń.",
            ["Debilitating Shot"] = "Dwie akcje: strzał, który spowalnia cel na jego następną turę.",
            ["Whirlwind Strike"] = "Trzy akcje: atak wręcz na każdego wroga w zasięgu z tą samą karą.",
            ["Point Blank Stance"] = "Postawa: bez kary volley, a inna broń dystansowa zadaje +2 obrażeń na pierwszym przedziale zasięgu.",
            ["Disruptive Stance"] = "Postawa: Reactive Strike działa także na akcje wymagające skupienia i przerywa akcję przy zwykłym trafieniu.",
            ["Raging Intimidation"] = "W szale można zastraszać (Demoralize).",
            ["Raging Thrower"] = "Szał wzmacnia też broń rzucaną.",
            ["Furious Finish"] = "W szale: Strike mocniejszy o liczbę pozostałych rund szału. Potem szał mija i przychodzi zmęczenie.",
            ["Cleave"] = "Reakcja w szale: po powaleniu wroga uderzasz jego sąsiada.",
            ["No Escape"] = "Reakcja w szale: ruszasz za wrogiem, który odchodzi.",
            ["Terrifying Howl"] = "W szale: zastraszasz każdego wroga w promieniu 30 stóp.",
            ["Knockback"] = "W szale, po udanym Strike: odpychasz trafionego o 5 stóp.",
            ["You're Next"] = "Reakcja: po powaleniu wroga zastraszasz następnego z premią +2.",
            ["Tumble Behind (Rogue)"] = "Udane Tumble Through odsłania wroga na twój następny atak.",
            ["Tumble Behind (Swashbuckler)"] = "Udane Tumble Through odsłania wroga na twój następny atak.",
            ["Head Stomp"] = "Cios bez broni w leżącego: otępienie i off-guard do końca twojej następnej tury.",
            ["Twist the Knife"] = "Po ciosie wręcz ze Sneak Attackiem cel zaczyna krwawić.",
            ["Skirmish Strike"] = "Raz na turę: Strike i darmowy krok po nim.",
            ["Reactive Pursuit"] = "Reakcja: ruszasz za wrogiem, który odchodzi, bez wyzwalania reakcji.",
            ["Flashy Dodge"] = "Reakcja: +2 do AC, gdy dzięki temu atak by chybił, a unik daje panache.",
            ["Extravagant Parry"] = "Parujesz bronią: +1 do AC, a z wolną ręką +2. Chybienie wroga daje panache.",
            ["Goading Feint"] = "Zwód, po którym cel ma -2 do ataków na ciebie.",
            ["Unbalancing Finisher"] = "Finiszer: trafiony cel jest off-guard do końca twojej następnej tury.",
            ["Impaling Finisher"] = "Finiszer: jeden rzut przeciw wrogowi obok i drugiemu, który stoi tuż za nim.",
            ["Bleeding Finisher"] = "Finiszer bronią tnącą albo kłutą: trafiony cel mocno krwawi.",
            ["Stunning Finisher"] = "Finiszer: trafiony cel traci reakcję albo zostaje ogłuszony, zależnie od rzutu na Fortitude.",
            ["Stumbling Finisher"] = "Finiszer: trafienie odpycha cel o 5 stóp, a krytyczne o 10.",
            ["Charmed Life"] = "Reakcja: +2 do rzutu obronnego, gdy to poprawia jego wynik.",
            ["Divine Grace"] = "Reakcja: +2 do rzutu obronnego przeciw zaklęciu, gdy to poprawia jego wynik.",
            ["Crane Stance"] = "Postawa bez pancerza: ciosy skrzydłem żurawia (1k6), +1 do AC i dłuższe skoki.",
            ["Dragon Stance"] = "Postawa bez pancerza: kopnięcia smoczego ogona (1k10).",
            ["Mountain Stance"] = "Postawa bez pancerza: ciężkie ciosy (1k8), +4 do AC zamiast Zręczności, trudniej cię przewrócić.",
            ["Stumbling Stance"] = "Postawa: chwiejne ciosy (1k8), lepsze zwody, a kto cię trafi, odsłania się przed tobą.",
            ["Tiger Stance"] = "Postawa bez pancerza: pazury (1k8), krwawienie przy krytycznym trafieniu i krok na 10 stóp.",
            ["Wolf Stance"] = "Postawa bez pancerza: wilcze szczęki (1k8), mocniejsze przeciw odsłoniętym.",
            ["Cobra Stance"] = "Postawa: kły kobry (1k4, deadly d10), +1 do Fortitude i odporność na truciznę.",
            ["Ironblood Stance"] = "Postawa bez pancerza: żelazne zamachy (1k8) i odporność na wszystkie obrażenia.",
            ["Stunning Blows"] = "Flurry of Blows w jeden cel może go ogłuszyć.",
            ["Stand Still"] = "Reakcja: uderzasz wroga, który rusza się w twoim zasięgu, a krytyczne trafienie zatrzymuje go.",
            ["One-Inch Punch"] = "Dwie akcje: cios bez broni z dodatkową kością obrażeń.",
            ["Tiger Slash"] = "Dwie akcje w Tiger Stance: pazury z dwiema dodatkowymi kośćmi, które odpychają cel.",
            ["Wolf Drag"] = "Dwie akcje w Wolf Stance: trafienie powala cel, a krytyczne jest dużo mocniejsze.",
            ["Mountain Stronghold"] = "W Mountain Stance: +2 do AC do początku następnej tury.",
            ["Crane Flutter"] = "Reakcja w Crane Stance: +3 do AC, gdy dzięki temu atak by chybił, i cios w odpowiedzi.",
            ["Dragon Roar"] = "W Dragon Stance: ryk budzi strach we wrogach w promieniu 15 stóp.",
            ["Flying Kick"] = "Dwie akcje: skok i cios bez broni.",
            ["Deflect Projectile"] = "Reakcja: +4 do AC przeciw strzałowi, gdy dzięki temu chybi. Wymaga wolnej ręki.",
            ["Hunted Shot"] = "Raz na turę: dwa strzały w zdobycz za jedną akcję.",
            ["Hunter's Aim"] = "Dwie akcje: strzał w zdobycz z premią +2, z pominięciem mniejszej zasłony i mgły.",
            ["Deadly Aim"] = "Raz na turę: strzał w zdobycz z karą -2 do trafienia i dużo większymi obrażeniami.",
            ["Disrupt Prey"] = "Reakcja: uderzasz zdobycz, która rusza się albo sięga po coś w twoim zasięgu.",
            ["Smite"] = "Do początku następnej tury twoje ciosy w wybranego wroga są mocniejsze.",
            ["Raise Symbol"] = "+2 do rzutów obronnych do początku następnej tury.",
            ["Agile Grace"] = "Kara za kolejne ataki bronią agile to -3 i -6.",
            ["Kip Up"] = "Wstajesz bez wydawania akcji i bez wyzwalania reakcji.",
            ["Nimble Crawl"] = "Czołgasz się na połowę szybkości, a mistrz Akrobatyki na całą.",
            ["Swift Sneak"] = "Skradasz się z pełną szybkością.",
            ["Powerful Leap"] = "Skok (Leap) dłuższy o 5 stóp.",
            ["Battle Cry"] = "Na początku walki od razu zastraszasz najbliższego wroga.",
            ["Terrified Retreat"] = "Krytyczne zastraszenie słabszego wroga zmusza go do ucieczki.",
            ["Steady Spellcasting"] = "Gdy reakcja ma przerwać zaklęcie, płaski test DC 15 pozwala je dokończyć.",
            ["One for All"] = "Pomagając (Aid), możesz użyć Dyplomacji i zyskać panache.",
            ["Bon Mot"] = "Dyplomacja przeciw Woli: cel ma -2 do Percepcji i Woli, a przy krytycznym sukcesie -3.",
            ["Dirty Trick"] = "Złodziejstwo przeciw Reflex: cel jest niezdarny przez rundę, a przy krytycznym sukcesie całą walkę.",
            ["Fascinating Performance"] = "Krytycznie udany występ (Perform) fascynuje wroga na rundę."
        };

        public static readonly IReadOnlyList<Feat> All = OptionData.Feats;

        public static readonly Feat ViciousSwing = ByName("Vicious Swing");
        public static readonly Feat ReactiveShield = ByName("Reactive Shield");
        public static readonly Feat NimbleDodge = ByName("Nimble Dodge");
        public static readonly Feat ReachSpell = ByName("Reach Spell");
        public static readonly Feat HealingHands = ByName("Healing Hands");
        public static readonly Feat Toughness = ByName("Toughness");
        public static readonly Feat Fleet = ByName("Fleet");
        public static readonly Feat IncredibleInitiative = ByName("Incredible Initiative");
        public static readonly Feat BattleMedicine = ByName("Battle Medicine");
        public static readonly Feat NaturalAmbition = ByName("Natural Ambition");
        public static readonly Feat GeneralTraining = ByName("General Training");
        public static readonly Feat Lunge = ByName("Lunge");
        public static readonly Feat QuickShieldBlock = ByName("Quick Shield Block");
        public static readonly Feat Mobility = ByName("Mobility");
        public static readonly Feat GangUp = ByName("Gang Up");
        public static readonly Feat OpportuneBackstab = ByName("Opportune Backstab");
        public static readonly Feat CommunalHealing = ByName("Communal Healing");
        public static readonly Feat Diehard = ByName("Diehard");
        public static readonly Feat ContinualRecovery = ByName("Continual Recovery");

        // Null dla nieznanej nazwy
        public static Feat ByName(string name)
        {
            return All.FirstOrDefault(f => f.Name == name);
        }
    }

    // Harmonogramy z Player Core, sprawdzone w Archives of Nethys
    public static class Progression
    {
        public const int ExperiencePerLevel = 1000;
        public const int MaxLevel = 20;

        private static readonly int[] AttributeLevels = [5, 10, 15, 20];

        public static bool GrantsClassFeat(int level, ClassStats classStats)
        {
            return classStats.Data.ClassFeats.Contains(level);
        }

        public static bool GrantsSkillIncrease(int level, ClassStats classStats)
        {
            return classStats.Data.SkillIncreases.Contains(level);
        }

        public static bool GrantsAttributeBoosts(int level)
        {
            return System.Array.IndexOf(AttributeLevels, level) >= 0;
        }

        // Poziomy, na których postać dostała miejsca na featy tej kategorii
        public static List<int> FeatLevels(FeatCategory category, int level, ClassStats classStats)
        {
            List<int> levels = category switch
            {
                FeatCategory.Ancestry => classStats.Data.AncestryFeats,
                FeatCategory.Class => classStats.Data.ClassFeats,
                FeatCategory.Skill => classStats.Data.SkillFeats,
                _ => classStats.Data.GeneralFeats
            };
            return levels.Where(l => l <= level).ToList();
        }

        public static int FeatSlots(FeatCategory category, int level, ClassStats classStats)
        {
            return FeatLevels(category, level, classStats).Count;
        }
    }
}
