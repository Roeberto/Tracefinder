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

        public FeatStatus Status => FeatList.Summaries.ContainsKey(Name) || Spellcasting.GiftOf(Id) != null ? FeatStatus.Works : Live > 0 ? FeatStatus.PassiveEffects : FeatStatus.NotInGame;

        // Polski opis działania w grze, a dla pozostałych featów oryginalny tekst
        public string Summary => FeatList.Summaries.GetValueOrDefault(Name) ?? Spellcasting.GiftOf(Id) ?? Text;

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
            ["Aggressive Block"] = "Po bloku tarczą sąsiad twojego rozmiaru albo mniejszy cofa się o 5 stóp, a gdy nie ma gdzie, jest off-guard do początku twojej następnej tury. Działa samo.",
            ["Powerful Shove"] = "Aggressive Block działa na wrogów większych o dwa rozmiary, a wróg pchnięty na ścianę dostaje obrażenia równe twojej Sile.",
            ["Blade Brake"] = "Reakcja: z bronią wręcz w ręku nie dajesz się odepchnąć, a pchnięcie na 20 stóp i dalej przesuwa cię tylko o 5.",
            ["Shielded Stride"] = "Z podniesioną tarczą ruch na najwyżej połowę szybkości nie wyzwala reakcji.",
            ["Barreling Charge"] = "Dwie akcje: biegniesz przez pola wrogów (Atletyka przeciw Fortitude każdego z nich) i uderzasz. Nieudany rzut zatrzymuje cię przed wrogiem.",
            ["Overpowering Charge"] = "Barreling Charge rani mijanych wrogów o twoją Siłę, a przy krytycznym sukcesie podwójnie i są off-guard do końca twojej następnej tury.",
            ["Disarming Stance"] = "Postawa z jednoręczną bronią i pustą drugą ręką: +1 do Disarm, które działa też na wrogów większych o dwa rozmiary.",
            ["Furious Focus"] = "Vicious Swing bronią dwuręczną liczy się do MAP jak jeden atak.",
            ["Guardian's Deflection (Fighter)"] = "Reakcja: +2 do AC sojusznika w zasięgu twojej broni, gdy osłabia to trafienie. Wymaga jednoręcznej broni i pustej drugiej ręki.",
            ["Guardian's Deflection (Swashbuckler)"] = "Reakcja: +2 do AC sojusznika w zasięgu twojej broni, gdy osłabia to trafienie. Wymaga jednoręcznej broni i pustej drugiej ręki.",
            ["Reflexive Shield"] = "Podniesiona tarcza daje swoją premię także do rzutów na Reflex. Blok nadal działa tylko na ataki.",
            ["Disorienting Opening"] = "Wróg trafiony twoim Reactive Strike jest off-guard do początku twojej następnej tury.",
            ["Mobile Shot Stance"] = "Postawa: twoje strzały nie wyzwalają reakcji, a Reactive Strike możesz wykonać załadowaną bronią dystansową przeciw sąsiadowi.",
            ["Resounding Bravery"] = "Krytyczny sukces w rzucie na Will daje na minutę +1 do rzutów obronnych i tymczasowe HP równe połowie poziomu, a przeciw strachowi dwa razy tyle.",
            ["Sudden Leap"] = "Dwie akcje: skok obok wroga i cios wręcz. Dalej niż zwykły skok sięgasz rzutem na Atletykę, najwyżej na dwie swoje szybkości.",
            ["Crashing Slam"] = "Trafienie w Slam Down przewraca bez rzutu, jak krytyczny Trip. Broń dwuręczna zadaje przy tym obrażenia swoją kością.",
            ["Cut From the Air"] = "Reakcja: +4 do AC przeciw fizycznemu atakowi z dystansu, gdy dzięki temu chybi. Wymaga wolnej ręki albo broni wręcz.",
            ["Disarming Twist"] = "Press: cios jednoręczną bronią, który przy trafieniu działa też jak udany Disarm, a przy zwykłym pudle cel jest off-guard do końca tury.",
            ["Fearsome Brute"] = "Przeciw przestraszonym zadajesz obrażenia większe o podwojony poziom strachu, a mistrzowie Zastraszania o potrojony.",
            ["Flinging Charge"] = "Dwie akcje: rzut bronią z miejsca, a potem bieg pod cel. Trafiony jest off-guard wobec twojego następnego ciosu wręcz w tej turze.",
            ["Tactical Reflexes"] = "Druga reakcja w rundzie, tylko na Reactive Strike.",
            ["Adrenaline Rush"] = "W szale masz +1 do Escape. Udźwigu gra nie liczy.",
            ["Draconic Arrogance"] = "W szale +2 do rzutów obronnych przeciw emocjom.",
            ["Moment of Clarity"] = "Do końca tury możesz mimo szału używać akcji i zaklęć wymagających skupienia.",
            ["Supernatural Senses"] = "W szale test na trafienie niewyraźnego celu ma DC 3, a ukrytego 9.",
            ["Instinctive Strike"] = "W szale twoje ciosy wręcz nie wymagają testu na trafienie celu, którego nie widać.",
            ["Raging Athlete"] = "W szale przechodzisz przez wodę, skaczesz o 5 stóp dalej, a Long Jump jest łatwiejszy o 10. Wspinaczki gra nie ma.",
            ["Flamboyant Athlete"] = "Z panache przechodzisz przez wodę, skaczesz o 5 stóp dalej, a Long Jump jest łatwiejszy o 10. Wspinaczki gra nie ma.",
            ["Brutal Bully"] = "W szale udany Disarm, Grapple, Reposition, Shove i Trip zadaje obrażenia obuchowe równe twojej Sile.",
            ["Furious Bully"] = "W szale +2 do Atletyki w manewrach.",
            ["Inner Strength"] = "W szale: zmniejszasz swoje osłabienie (Enfeebled) o 1.",
            ["Come and Get Me"] = "Do końca szału jesteś off-guard i dostajesz +2 obrażeń, ale kto cię trafi, odsłania się przed tobą do końca twojej następnej tury, a cios w niego daje tymczasowe HP równe Kondycji (krytyczny podwójnie).",
            ["Share Rage"] = "Raz na szał: sojusznik do 30 stóp też wpada w szał, zachowując możliwość skupienia. Działa na członków drużyny.",
            ["Furious Sprint"] = "Dwie akcje w szale: bieg w linii prostej na odległość pięciu ruchów.",
            ["Great Cleave"] = "Gdy cios z Cleave powali wroga, uderzasz następnego obok niego, aż ktoś ustoi. Kolejne ciosy nie kosztują reakcji.",
            ["Resounding Blow"] = "Dwie akcje w szale: cios bronią obuchową ogłusza (Deafened) do początku twojej następnej tury, a krytyczny na minutę.",
            ["Silencing Strike"] = "W szale: po trafieniu Fortitude celu. Porażka oszałamia na 1, krytyczna na 3. Utrudnienia rzucania zaklęć gra nie liczy.",
            ["Tangle of Battle"] = "Reakcja w szale: po krytycznym trafieniu sąsiada próbujesz go od razu chwycić. Działa samo, gdy masz wolną rękę.",
            ["Dancing Leaf"] = "Skaczesz o 5 stóp dalej.",
            ["Water Step"] = "Możesz przechodzić po wodzie. Uproszczenie: możesz też na niej stanąć.",
            ["Projectile Snatching"] = "Udane Deflect Projectile od razu odrzuca pocisk w strzelca.",
            ["Winding Flow"] = "Raz na turę za jedną akcję: ruch i krok, a leżąc wstanie i ruch.",
            ["Monster Warden"] = "Gdy Monster Hunter daje drużynie premię, każdy ma też +2 do AC przeciw następnemu atakowi zdobyczy.",
            ["Hazard Finder"] = "+1 do wykrywania zagrożeń, do AC i do rzutów obronnych przeciw nim.",
            ["Trap Finder"] = "+1 do wykrywania pułapek, do AC i do rzutów obronnych przeciw nim.",
            ["Quick Draw"] = "Dobycie broni daje w tej turze darmowy Strike.",
            ["Brandishing Draw"] = "Dobycie broni daje w tej turze darmowy Strike. Finiszer nadal kosztuje akcję.",
            ["Penetrating Shot"] = "Dwie akcje: strzał przeszywa wroga stojącego przed zdobyczą i trafia oboje jednym rzutem. Liczy się jak dwa ataki.",
            ["Additional Recollection"] = "Udane Recall Knowledge o zdobyczy daje od razu test o innym widocznym wrogu.",
            ["Twin Distraction"] = "Gdy oba ciosy z Twin Feint zranią cel, rzuca na Will albo jest ogłupiony 1 do końca twojej następnej tury.",
            ["Watch Your Back"] = "Zastraszanie przeciw Will: na minutę cel ma -2 do Will przeciw strachowi, ale +2 do Percepcji.",
            ["Bullseye"] = "Następny rzut bronią w tej turze ma +1 i nie zważa na zasłonę ani na niewyraźny cel.",
            ["Sneak Adept"] = "Zwykła porażka przy skradaniu liczy się jak sukces.",
            ["Disarming Flair"] = "Disarm daje panache jak inne popisowe akcje.",
            ["Elegant Buckler"] = "Puklerz daje +2 do AC zamiast +1, a krytyczne pudło przeciw tobie, gdy jest podniesiony, daje panache do końca twojej następnej tury.",
            ["Flying Blade"] = "Precise Strike działa także przy rzucie bronią agile albo finesse w pierwszym przedziale zasięgu, również w finiszerach.",
            ["Focused Fascination"] = "Fascinating Performance fascynuje już przy zwykłym sukcesie.",
            ["Antagonize"] = "Strach wywołany twoim Demoralize nie spada poniżej 1, dopóki cel cię nie zaatakuje.",
            ["Finishing Follow-Through"] = "Finiszer, który powala cel, od razu przywraca panache.",
            ["Agile Maneuvers"] = "Kara za kolejny manewr to -4 i -8, a z panache i bronią agile -3 i -6.",
            ["Combination Finisher"] = "Kara za kolejny atak przy finiszerze to -4 i -8, a z bronią agile -3 i -6.",
            ["Precise Finisher"] = "Confident Finisher przy zwykłym pudle zadaje pełne obrażenia Precise Strike zamiast połowy.",
            ["Vexing Tumble"] = "Ruch na połowę szybkości z rzutem na Akrobatykę przeciw Reflex każdego wroga po drodze: sukces omija jego reakcje, a krytyczny odsłania go przed tobą do końca tury. Daje panache.",
            ["Twirling Throw"] = "Finiszer rzutem: bez kary za drugi i trzeci przedział zasięgu, a broń wraca do ręki, chyba że krytycznie chybisz.",
            ["Dastardly Dash"] = "Jedna akcja: podbiegasz na połowę szybkości i próbujesz przewrócić cel.",
            ["Derring-Do"] = "Mając panache, w popisowych akcjach rzucasz dwa razy i bierzesz lepszy wynik.",
            ["Reflexive Riposte"] = "Druga reakcja w rundzie, tylko na Opportune Riposte.",
            ["Targeting Finisher"] = "Finiszer z wyborem: ręka (Enfeebled 2), głowa (Stupefied 2) albo nogi (-10 stóp szybkości) do końca twojej następnej tury. Krytyczny zostawia słabszy skutek na minutę.",
            ["Buckler Dance"] = "Postawa: puklerz jest stale podniesiony.",
            ["Flashy Roll"] = "Reakcja: +2 do rzutu na Reflex, gdy to coś zmienia. Dodatkowego ruchu gra nie daje.",
            ["Soothing Vials"] = "Lecznicza fiolka daje też nowy rzut na Will z +1, żeby pozbyć się strachu, ucieczki, zdezorientowania, przejęcia albo otępienia.",
            ["Clotting Elixirs"] = "Leczniczy eliksir twojej roboty zatrzymuje krwawienie przy płaskim teście DC 10.",
            ["Improvise Admixture"] = "Raz dziennie: Crafting według twojego poziomu, żeby odzyskać do 3 fiolek.",
            ["Pernicious Poison"] = "Trucizna zadaje obrażenia równe swojemu poziomowi, nawet gdy cel zda pierwszy rzut (ale nie krytycznie).",
            ["Revivifying Mutagen"] = "Kończysz działanie mutagenu i odzyskujesz 1k6 HP za każde dwa poziomy.",
            ["Smoke Bomb"] = "Darmowy dodatek do następnej bomby twojej roboty: chmura dymu w promieniu 10 stóp ukrywa wszystkich przez minutę.",
            ["Healing Bomb"] = "Rzucasz Elixir of Life na 20 stóp: leczy cel, a stojących obok po trochu.",
            ["Invigorating Elixir"] = "Leczniczy eliksir twojej roboty próbuje też zdjąć niezdarność, osłabienie, mdłości albo otępienie. Raz na walkę dla każdej osoby, stan wybiera gra.",
            ["Improved Invigorating Elixir"] = "Invigorating Elixir zdejmuje także między innymi paraliż, spowolnienie, oślepienie, strach i zdezorientowanie. Uproszczenie: działają obie listy.",
            ["Regurgitate Mutagen"] = "Kończysz działanie mutagenu i plujesz kwasem na 30 stóp: 1k6 za każde dwa poziomy, Reflex. Porażka daje też mdłości.",
            ["Tenacious Toxins"] = "Twoje trucizny działają o rundę dłużej.",
            ["Efficient Alchemy (Alchemist)"] = "Rano przygotowujesz 6 + Inteligencja przedmiotów zamiast 4 + Inteligencja.",
            ["Advanced Efficient Alchemy"] = "Rano przygotowujesz 8 + Inteligencja przedmiotów, a od poziomu 16 dziesięć + Inteligencja.",
            ["Fortified Elixirs"] = "Kto jest pod działaniem odtrutki, może powtórzyć nieudany rzut przeciw truciźnie, ale odtrutka wtedy się kończy. Dzieje się to samo.",
            ["Debilitating Bomb"] = "Darmowy dodatek do następnej bomby twojej roboty: trafiony rzuca na Fortitude albo do początku twojej następnej tury jest olśniony, ogłuszony, off-guard lub wolniejszy o 5 stóp.",
            ["Greater Debilitating Bomb"] = "Debilitating Bomb może też dać niezdarność, osłabienie albo otępienie 1, a kara do szybkości to 10 stóp.",
            ["Directional Bombs"] = "Rozbryzg bomby leci stożkiem 15 stóp za cel, gdy tak trafi więcej wrogów niż swoich.",
            ["Sticky Poison"] = "Trucizna zostaje na broni przy płaskim teście: DC 17 po trafieniu, DC 5 po krytycznym pudle.",
            ["Pinpoint Poisoner"] = "Cel off-guard ma -2 do pierwszego rzutu przeciw twojej truciźnie.",
            ["Blowgun Poisoner"] = "Zatruta dmuchawka działa nawet bez zadania obrażeń, a po krytycznym trafieniu pierwszy rzut celu jest o stopień gorszy. Pozostawania w ukryciu gra nie liczy.",
            ["Mutant Physique"] = "Juggernaut Mutagen daje odporność na obrażenia fizyczne równą połowie poziomu, a Bestial Mutagen premię do Zastraszania. Pozostałych zmian gra nie liczy.",
            ["Known Weaknesses"] = "Devise a Stratagem daje darmowe Recall Knowledge o nowym celu; krytyczny sukces daje drużynie +1 do następnego ataku.",
            ["Takedown Expert"] = "Devise a Stratagem i Strategic Strike działają też z jednoręczną bronią z grupy club.",
            ["Athletic Strategist"] = "Wynik Devise a Stratagem może zastąpić rzut na Disarm, Grapple, Reposition, Shove albo Trip, z Inteligencją zamiast Siły.",
            ["Certain Stratagem"] = "Zwykłe pudło z Devise a Stratagem zadaje połowę obrażeń ze Strategic Strike.",
            ["Blood Rising"] = "Reakcja: wrogie zaklęcie twojej tradycji, rzucone na ciebie, budzi twoją magię krwi. Działa samo.",
            ["Tap into Blood"] = "Gdy działa magia krwi, robisz coś zależnego od tradycji: wiedza Arkanami, krok, dwa kroki albo Demoralize Naturą.",
            ["Anoint Ally"] = "Runa na sojuszniku obok: to on dostaje skutki twojej magii krwi.",
            ["Bleed Out"] = "Po zaklęciu, które poruszyło magię krwi: atak zaklęciem do 60 stóp, krwawienie równe randze zaklęcia.",
            ["Propelling Sorcery"] = "Nowy skutek magii krwi: darmowy krok albo przesunięcie celu o 5 stóp.",
            ["Explosion of Power"] = "Nowy skutek magii krwi: wybuch wokół ciebie, 1k6 za rangę zaklęcia. Rani też sojuszników.",
            ["Crossblooded Evolution"] = "Znasz też magię krwi drugiego rodu.",
            ["Split Shot"] = "Zmiana zaklęcia: atak na jeden cel trafia też drugiego najbliższego wroga za połowę obrażeń.",
            ["Safeguard Spell"] = "Zmiana zaklęcia: twoje zaklęcie obszarowe cię omija.",
            ["Energy Fusion"] = "Zmiana zaklęcia: oddajesz drugi slot, a zaklęcie zadaje więcej o jego rangę i połowę w innym typie energii.",
            ["Divine Evolution"] = "Dodatkowy slot najwyższej rangi na Heal albo Harm, raz na dzień.",
            ["Primal Evolution"] = "Dodatkowy slot najwyższej rangi na Summon Animal albo Summon Plant or Fungus, raz na dzień.",
            ["Advanced Bloodline"] = "Dostajesz zaawansowane zaklęcie rodu.",
            ["Divine Aegis"] = "Reakcja: +1 do rzutów przeciw magii innej niż niebiańska do następnej tury, ale -1 przeciw niebiańskiej. Działa sama, gdy zmieni wynik.",
            ["Meddling Futures"] = "Klątwa rośnie, a los daje premię do następnej akcji: ciosu, testu, zaklęcia albo ruchu.",
            ["Knowledge of Shapes"] = "Klątwa rośnie, a znane ci Reach Spell albo Widen Spell nic nie kosztuje.",
            ["Thousand Visions"] = "Klątwa rośnie, a przez minutę do 30 stóp nic się przed tobą nie ukryje. Dalej wszystko jest niewyraźne.",
            ["Gifted Power"] = "Dodatkowy slot najwyższej rangi na zaklęcie z twojego misterium, raz na dzień.",
            ["Advanced Revelation"] = "Dostajesz zaawansowane zaklęcie misterium.",
            ["Surging Might"] = "Zmiana zaklęcia: omija odporność na ducha, witalność i pustkę do wysokości twojego poziomu.",
            ["Water Walker"] = "Gdy działa twoja klątwa, chodzisz po wodzie.",
            ["Roll the Bones of Fate"] = "Klątwa rośnie, a kości dają dwa rzuty na następny atak tobie, najbliższemu wrogowi albo wszystkim. Raz na walkę.",
            ["Trial by Skyfire"] = "Klątwa rośnie, a przez minutę na końcu twojej tury 2k6 od ognia dostają wszyscy do 10 stóp, ty też. Od klątwy 3: 4k6 do 15 stóp.",
            ["Harmonize"] = "Zmiana zaklęcia: następna kompozycja nie kończy się przez kolejną, a w tej turze możesz rzucić jeszcze jedną.",
            ["Call and Response"] = "Zmiana zaklęcia: sojusznik objęty kompozycją może za akcję przedłużyć ją o rundę.",
            ["Combat Reading"] = "Okultyzm zdradza słabość, odporność albo najsłabszy rzut wroga. Raz na cel w walce.",
            ["Assured Knowledge"] = "Recall Knowledge ma pewny wynik 10 + biegłość, gdy to wystarcza.",
            ["Educate Allies"] = "Reakcja: sojusznicy objęci kompozycją dostają +1 z Well-Versed, a ty +2. Działa sama.",
            ["Snowdrift Spell"] = "Zmiana zaklęcia powietrza, wody albo zimna: śnieg wokół celu jest trudnym terenem.",
            ["Floral Restoration"] = "Raz na dzień odzyskujesz punkt skupienia i 1k8 HP na dwa poziomy.",
            ["Raise Menhir"] = "Menhir w promieniu 15 stóp daje wszystkim +2 do rzutów przeciw zaklęciom wybranej tradycji. Można go podtrzymać. Raz na walkę.",
            ["Grown of Oak"] = "Oaken Resilience na siebie bez slotu, o rangę niższe od najwyższej.",
            ["Call of the Wild"] = "Możesz rzucać Summon Animal i Summon Plant or Fungus ze swoich slotów.",
            ["Elemental Summons"] = "Możesz rzucać Summon Elemental ze swoich slotów.",
            ["Order Magic"] = "Dostajesz zaklęcie zakonu wybranego przy Order Explorer.",
            ["Witch's Armaments"] = "Masz atak bez broni: pazury 1k6, zęby 1k8 albo włosy 1k4.",
            ["Sympathetic Strike"] = "Cios z Witch's Armaments. Trafiony ma -1, a po krytyku -2 do rzutów przeciw twoim heksom.",
            ["Witch's Charge"] = "Zaklęcia dotykowe rzucasz na podopiecznego z 30 stóp. Jest nim pierwszy członek drużyny.",
            ["Witch's Communion"] = "Podopiecznych masz tylu, ile wynosi modyfikator Inteligencji.",
            ["Ceremonial Knife"] = "Raz na dzień, z nożem w ręku, rzucasz bez slotu zaklęcie rangi 1, a co dwa poziomy o rangę wyższej.",
            ["Rites of Convocation"] = "Możesz rzucać wybrane zaklęcie przywołujące ze swoich slotów.",
            ["Counterspell (Prepared)"] = "Reakcja: gdy wróg rzuca zaklęcie, które znasz, oddajesz slot i próbujesz je przerwać. Działa sama.",
            ["Spell Protection Array"] = "Krąg o promieniu 5 stóp daje wszystkim +1 do rzutów przeciw magii. Można go podtrzymać.",
            ["Irresistible Magic"] = "Premia wrogów do rzutów przeciw magii jest dla twoich zaklęć mniejsza o 1.",
            ["Explosive Arrival"] = "Darmowa zmiana zaklęcia: przywołana istota zjawia się w wybuchu, 1k4 za rangę każdemu do 10 stóp.",
            ["Linked Focus"] = "Drain Bonded Item oddaje też punkt skupienia.",
            ["Bond Conservation"] = "Po zaklęciu w turze z Drain Bonded Item odzyskujesz jeszcze slot o dwie rangi niższy.",
            ["Knowledge is Power (Wizard)"] = "Krytyczny sukces Recall Knowledge: cel ma -1 do AC i rzutów przy najbliższym ataku lub zaklęciu i -1 do ataku na ciebie.",
            ["Scroll Adept"] = "Dwa dodatkowe rzucenia dziennie: po jednym o dwie i trzy rangi niższym od najwyższej.",
            ["Advanced School Spell"] = "Dostajesz zaawansowane zaklęcie szkoły.",
            ["Person of Interest"] = "Raz na walkę wskazujesz cel. Przez minutę Devise a Stratagem przeciw niemu jest darmowe.",
            ["Suspect of Opportunity"] = "Reakcja: kto pierwszy cię zaatakuje, staje się celem Person of Interest. Działa samo.",
            ["Shared Stratagem"] = "Trafienie z Devise a Stratagem odsłania cel przed następnym atakiem najbliższego mu sojusznika.",
            ["Scalpel's Point"] = "Krytyczne trafienie z Devise a Stratagem bronią kłutą albo ciętą powoduje krwawienie 1k6.",
            ["Strategic Assessment"] = "Trafienie z Devise a Stratagem zdradza najsłabszy rzut obronny celu.",
            ["Connect the Dots"] = "Dwie akcje: Percepcja przeciw Will. Sukces daje najbliższemu celowi sojusznikowi +1 do następnego ataku (+2 od poziomu 9), a krytyczny do wszystkich do początku twojej następnej tury.",
            ["Defensive Stratagem"] = "Zamiast ataku z Devise a Stratagem masz +1 do AC i rzutów obronnych przeciw badanemu, ale nie możesz go atakować do początku swojej następnej tury.",
            ["Just One More Thing"] = "Po zwykłej porażce Feint albo Demoralize próbujesz jeszcze raz. Raz na cel w walce.",
            ["Ongoing Strategy"] = "Ciosy bez Devise a Stratagem też zadają dodatkowe obrażenia: tyle, ile masz kości Strategic Strike.",
            ["Nimble Reprisal"] = "Retributive Strike można wykonać bronią dystansową, a do wroga tuż za zasięgiem podchodzisz o krok.",
            ["Greater Cruelty"] = "Jak Cruelty, ale Touch of the Void daje niezdarność albo otępienie.",
            ["Greater Mercy"] = "Mercy zdejmuje więcej stanów, między innymi spowolnienie, wyczerpanie, unieruchomienie i zdezorientowanie.",
            ["Shield of Reckoning"] = "Gdy blokujesz tarczą cios w sojusznika, reakcja championa działa od razu i nic nie kosztuje.",
            ["Divine Castigation"] = "Twoje Heal i Harm ranią istoty przeciwnej strony (holy albo unholy) obrażeniami ducha, zamiast je leczyć.",
            ["Castigating Weapon"] = "Po zranieniu kogoś przez Divine Castigation twoje ciosy do końca tury zadają dodatkowe obrażenia ducha równe randze zaklęcia.",
            ["Sanctify Armament"] = "Na rundę broń dostaje twoją cechę holy albo unholy i +2k6 obrażeń ducha przeciw istotom przeciwnej strony.",
            ["Premonition of Avoidance"] = "Reakcja: +2 do rzutu obronnego przeciw zagrożeniu. Działa sama.",
            ["Shared Avoidance"] = "Premonition of Avoidance obejmuje sojuszników do 20 stóp, którzy rzucają przeciw temu samemu zagrożeniu.",
            ["Divine Rebuttal"] = "Reakcja: gdy sąsiad rzuca zaklęcie na sojusznika, uderzasz go bronią bóstwa. Trafienie daje sojusznikom +2 do rzutu, krytyczne +3.",
            ["Magic Hands"] = "Treat Wounds leczy kośćmi k10 zamiast k8 i dodaje twój poziom.",
            ["Zealous Rush"] = "Reakcja: po zaklęciu na siebie masz darmowy ruch, a po jednoakcyjnym dwa darmowe kroki.",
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
            ["Fascinating Performance"] = "Krytycznie udany występ (Perform) fascynuje wroga na rundę.",
            ["Assisting Shot"] = "Po wcześniejszym ataku: trafienie z dystansu daje najbliższemu atakowi sojusznika w ten cel +1, a krytyczne +2.",
            ["Sleek Reposition"] = "Po wcześniejszym ataku bronią finesse albo drzewcową: trafienie przestawia cel, a zwykła porażka zostawia go off-guard do końca tury.",
            ["Quick Reversal"] = "Gdy flankuje cię dwóch wrogów: po jednym ciosie w każdego z tą samą karą za kolejne ataki.",
            ["Rebounding Toss"] = "Dwie akcje: rzucona broń po trafieniu odbija się w drugiego wroga do 10 stóp dalej.",
            ["Shake it Off"] = "W szale: strach słabnie o 1, a rzut na Fortitude zmniejsza mdłości.",
            ["Renewed Vigor"] = "W szale: tymczasowe HP równe połowie poziomu i Kondycji, a po ataku w tej turze całemu poziomowi i Kondycji.",
            ["Thrash"] = "W szale: trzymany wróg dostaje obrażenia od Siły, specjalizacji i szału, z podstawowym rzutem na Fortitude.",
            ["Dragon's Rage Breath"] = "Dwie akcje w szale smoczego instynktu, raz na walkę: stożek 30 stóp, k6 obrażeń na poziom, podstawowy Reflex.",
            ["Spirits' Interference"] = "W szale: strzały w ciebie wymagają płaskiego testu DC 5.",
            ["Giant's Stature"] = "W szale: rośniesz, masz zasięg większy o 5 stóp i niezdarność 1.",
            ["Oversized Throw"] = "Dwie akcje w szale, z wolną ręką: rzucasz głazem za 1k10, a ze specjalizacją w broni 2k10 albo 3k10.",
            ["Disarming Assault"] = "W szale: po trafieniu wręcz od razu próbujesz rozbroić cel.",
            ["Follow-Up Assault"] = "W szale, zaraz po chybionym ciosie wręcz: ta sama broń bije celniej (+1) i mocniej.",
            ["Mage Hunter"] = "Dwie akcje w szale: cios wręcz w kogoś, kto rzucał zaklęcia, otępia go o 1, a krytyczny o 2.",
            ["Scouring Rage"] = "Wpadając w szał, ranisz wrogów w promieniu 20 stóp za tyle, ile wynosi twój poziom, z podstawowym rzutem na Fortitude.",
            ["Wounded Rage"] = "Reakcja: gdy odnosisz obrażenia, wpadasz w szał.",
            ["Scars of Steel"] = "Reakcja w szale, raz na dzień: krytyczny cios fizyczny traci tyle obrażeń, ile wynosi Kondycja i połowa poziomu.",
            ["Retreating Finisher"] = "Finiszer wręcz: przy zwykłej porażce dostajesz darmowy krok.",
            ["Vivacious Bravado"] = "Po zyskaniu panache w tej turze: tymczasowe HP równe poziomowi i Charyzmie do początku następnej tury.",
            ["After You"] = "Zawsze ruszasz ostatni, ale zaczynasz walkę z panache.",
            ["Swaggering Initiative"] = "+2 do inicjatywy, a gdy ruszasz pierwszy, zyskujesz panache.",
            ["Even the Odds"] = "Raz na walkę: gdy zaczynasz turę flankowany, masz panache do jej końca.",
            ["Clever Gambit"] = "Reakcja: po krytycznym trafieniu wroga, o którym przypomniałeś sobie wiedzę, dostajesz darmowy krok.",
            ["Whirling Throw"] = "Ciskasz trzymanym wrogiem na 10 stóp i 5 więcej za każdy punkt Siły. Im dalej poleci, tym więcej obrażeń.",
            ["Expand Aura"] = "Aura championa sięga 30 stóp do początku następnej tury, od poziomu 10 przez minutę, a od 16 do końca walki.",
            ["Desperate Prayer"] = "Raz na dzień, na początku tury bez punktów skupienia: dostajesz jeden punkt, ważny do końca tury.",
            ["Cast Down"] = "Następne Heal albo Harm, które zrani jeden cel, powala go. Krytyczna porażka rzutu spowalnia go też o 10 stóp.",
            ["Divine Weapon"] = "Po zaklęciu ze slotu: twoje ciosy zadają do końca tury dodatkowe 1k4 obrażeń duchowych.",
            ["Channel Smite"] = "Dwie akcje: trafienie wręcz przepuszcza przez cios Heal (nieumarli) albo Harm (pozostali). Slot przepada także przy pudle.",
            ["Restorative Strike"] = "Dwie akcje: leczysz się zaklęciem Heal i uderzasz wręcz, a po trafieniu tyle samo odzyskuje sojusznik obok celu.",
            ["Surging Focus"] = "Raz na dzień: gdy pada sojusznik, odzyskujesz punkt skupienia.",
            ["Deimatic Display"] = "Jeden test Zastraszania przeciw wszystkim wrogom w promieniu 30 stóp: +2 przeciw zwierzętom, grzybom i roślinom, -2 przeciw innym.",
            ["Current Spell"] = "Następne zaklęcie z cechą air albo water daje do początku następnej tury +1 do AC, a przeciw strzałom +2.",
            ["Energy Ablation"] = "Następne zaklęcie z obrażeniami od energii daje odporność na ten typ równą swojej randze do końca następnej tury.",
            ["Bespell Strikes"] = "Po zaklęciu innym niż sztuczka: twoje ciosy zadają do końca tury dodatkowe 1k6 obrażeń typu tego zaklęcia.",
            ["Energy Ward"] = "Po zaklęciu, które zadało obrażenia od energii: odporność na ten typ równa 4 i randze zaklęcia do początku następnej tury.",
            ["Diverting Vortex"] = "Po zaklęciu innym niż sztuczka: +1 do AC przeciw strzałom do początku następnej tury.",
            ["Oracular Warning"] = "Klątwa rośnie. Przed walką sojusznicy do 20 stóp dostają +2 do inicjatywy albo więcej i tymczasowe HP. Działa samo, gdy ktoś stoi blisko.",
            ["Whispers of Weakness"] = "Klątwa rośnie. Poznajesz słabości i najsłabszy rzut obronny celu, a najbliższy atak w niego dostaje +2.",
            ["Nudge the Scales"] = "Klątwa rośnie. Leczysz kogoś do 30 stóp, także nieumarłego, o 2 i podwojony poziom.",
            ["Foretell Harm"] = "Klątwa rośnie. Cel zraniony zaklęciem straci na początku swojej tury HP równe podwojonej randze.",
            ["Debilitating Dichotomy"] = "Klątwa rośnie. Ty i cel dostajecie dużo obrażeń psychicznych z podstawowym rzutem na Wolę, ale twój wynik jest o stopień lepszy.",
            ["The Dead Walk"] = "Klątwa rośnie. Od dwóch do czterech duchów atakuje najbliższych wrogów, każdy za 4k6 obrażeń duchowych.",
            ["Waters of Creation"] = "Klątwa rośnie. Drużyna w promieniu 15 stóp odzyskuje k6 HP za każde dwa poziomy, a przy klątwie 3 k8.",
            ["Analyze Weakness"] = "Po rozpoznaniu celu (Recall Knowledge): najbliższy Sneak Attack w tej turze zadaje dodatkowe 2k6, od poziomu 11 3k6, a od 17 4k6.",
            ["Predictable!"] = "Percepcja przeciw podstępom celu: +1 do AC przeciw niemu do początku następnej tury, przy krytycznym sukcesie +2, a przy krytycznej porażce -1.",
            ["Underhanded Assault"] = "Dwie akcje: podkradasz się do wroga, obok którego stoi sojusznik, i przy udanym Skradaniu bijesz go z zaskoczenia.",
            ["Shove Down"] = "Zaraz po udanym Shove za darmo próbujesz przewrócić odepchnięty cel.",
            ["Knockback Strike"] = "Dwie akcje: po trafieniu bez broni od razu odpychasz cel, z tą samą karą za kolejne ataki.",
            ["Sleeper Hold"] = "Atletyka przeciw trzymanemu wrogowi: sukces daje niezdarność 1, a krytyczny usypia, dopóki ktoś go nie zrani.",
            ["Cobra Envenom"] = "Raz na walkę w Cobra Stance: trafienie daje ciągłe obrażenia od trucizny, k4 za każdą kość broni.",
            ["Tangled Forest Stance"] = "Postawa: ciosy gałęzią za k8 (agile, finesse). Wróg obok, który chce odejść, musi zdać Reflex, inaczej traci ruch.",
            ["Courageous Advance"] = "Jeśli zaraz potem zaśpiewasz Courageous Anthem, jeden sojusznik reakcją podchodzi do wroga.",
            ["Courageous Assault"] = "Jeśli zaraz potem zaśpiewasz Courageous Anthem, jeden sojusznik reakcją uderza wręcz.",
            ["Defensive Coordination"] = "Jeśli zaraz potem zaśpiewasz Rallying Anthem, podnosisz tarczę, a jeden sojusznik może reakcją zrobić to samo.",
            ["Divine Infusion"] = "Następne Heal albo Harm, które uleczy jedną osobę, daje jej ciosom 1k6, od rangi 5 2k6, a od rangi 8 3k6 obrażeń do końca jej tury.",
            ["Martyr"] = "Następne Heal albo Harm, które uleczy jednego sojusznika, przekazuje mu też k8 twoich HP za każdą rangę.",
            ["Heroic Recovery"] = "Następne Heal na jedną osobę pomaga jej wstać i daje +1 do ataków i obrażeń oraz +5 stóp ruchu do końca jej tury.",
            ["Healing Transformation"] = "Następna przemiana leczy k6 HP za każdą rangę zaklęcia.",
            ["Thunderclap Spell"] = "Następne zaklęcie elektryczne z rzutem obronnym ogłusza na rundę tych, którym rzut się nie udał, a przy krytycznej porażce też przewraca.",
            ["Overwhelming Energy"] = "Następne zaklęcie przebija odporność na kwas, zimno, elektryczność, ogień i dźwięk do wysokości twojego poziomu.",
            ["Widen Spell"] = "Następne zaklęcie bez czasu trwania ma większy obszar: wybuch o 5 stóp, stożek i linia o 5 albo 10.",
            ["Mercy"] = "Następne Lay on Hands próbuje też zdjąć z leczonego jeden stan z wybranej przez ciebie grupy.",
            ["Cruelty"] = "Następne Touch of the Void, przed którym cel się nie obroni, osłabia go na minutę o 1, a przy krytycznej porażce o 2.",
            ["Quickened Casting"] = "Raz na dzień: następna sztuczka albo zaklęcie o dwie rangi słabsze od najwyższego slotu kosztuje o akcję mniej.",
            ["Overextending Feint"] = "Udany zwód przeciw celowi, który już jest off-guard, daje mu -2 do ataku na ciebie.",
            ["Distracting Feint"] = "Cel zwiedziony twoim zwodem ma też -2 do Percepcji i Reflex.",
            ["Brutal Beating"] = "Krytyczne trafienie, które zadało obrażenia, daje celowi strach 1.",
            ["Unbalancing Blow"] = "Po krytycznym trafieniu cel jest off-guard wobec ciebie do końca twojej następnej tury.",
            ["Dread Striker"] = "Przestraszeni wrogowie są off-guard wobec twoich ataków.",
            ["The Harder They Fall"] = "Udany Trip na celu off-guard zadaje 1k6 obrażeń, a krytyczny dodatkowo kości Sneak Attack.",
            ["Sly Disarm"] = "Rozbrajasz Złodziejstwem, gdy jest lepsze od Atletyki, a po sukcesie cel jest off-guard wobec twojego następnego ataku.",
            ["Sly Striker"] = "Trafienie w cel, który nie jest off-guard, zadaje dodatkowe 1k6, a od poziomu 14 2k6.",
            ["Nimble Strike"] = "Gdy Nimble Dodge zamieni cios wręcz w pudło, od razu oddajesz.",
            ["Nimble Roll"] = "Nimble Dodge działa też na rzuty Reflex.",
            ["Sidestep"] = "Reakcja: chybiony cios w ciebie trafia innego wroga obok, z nowym rzutem.",
            ["Precise Debilitations"] = "Debilitating Strike sprawia, że kolejne twoje ciosy w ten cel zadają dodatkowe 2k6 do końca następnej tury.",
            ["Vicious Debilitations"] = "Debilitating Strike daje celowi słabość 5 na typ obrażeń twojej broni.",
            ["Tactical Debilitations"] = "Debilitating Strike odbiera celowi reakcje.",
            ["Strong Arm"] = "Rzucana broń ma przedział zasięgu większy o 10 stóp.",
            ["Far Throw"] = "Kara za odległość przy rzucaniu bronią jest o połowę mniejsza.",
            ["Light Step"] = "Trudny teren cię nie spowalnia.",
            ["Scout's Warning"] = "Sojusznicy mają +1 do inicjatywy.",
            ["Blind-Fight"] = "Częściowo ukryci wrogowie nie utrudniają ci ataku, ukrytych trafiasz po płaskim teście DC 5 i nie jesteś wobec nich off-guard.",
            ["Crushing Grab"] = "Udany Grapple zadaje obrażenia równe twojej Sile.",
            ["Prevailing Position"] = "Reakcja: porzucasz postawę i dostajesz +4 do AC albo do rzutu Reflex.",
            ["Guarded Movement"] = "+4 do AC przeciw reakcjom, które wywołuje twój ruch.",
            ["Align Qi"] = "Raz na walkę: po zaklęciu mnicha odzyskujesz HP równe poziomowi i Mądrości.",
            ["Stumbling Feint"] = "W Stumbling Stance Flurry of Blows zaczyna się od darmowego zwodu, a po sukcesie cel jest off-guard na oba ciosy.",
            ["Martial Performance"] = "Gdy zranisz wroga ciosem, twoja pieśń bojowa trwa o rundę dłużej, raz na każde rzucenie.",
            ["Versatile Performance"] = "Zastraszasz występem, gdy jest lepszy od Zastraszania.",
            ["Well-Versed"] = "+1 do rzutów przeciw zaklęciom z iluzją, dźwiękiem, językiem albo obrazem.",
            ["Emotional Push"] = "Reakcja: wróg, który nie obroni się przed zaklęciem emocji, jest off-guard wobec twojego następnego ataku.",
            ["Reflexive Courage"] = "Reakcja pod wpływem Courageous Anthem: uderzasz wroga, który rusza się, strzela albo coś robi w twoim zasięgu.",
            ["Harming Hands"] = "Harm używa k10 zamiast k8.",
            ["Panic the Dead"] = "Nieumarły, który nie obroni się przed twoim Heal, ma strach 1, a po krytycznej porażce ucieka.",
            ["Cremate Undead"] = "Nieumarli zranieni przez Heal płoną: ciągłe obrażenia od ognia równe randze.",
            ["Sap Life"] = "Gdy Harm zrani kogoś żywego, odzyskujesz HP równe randze.",
            ["Void Siphon"] = "Krytyczna porażka przeciw twojemu Harm daje wyczerpanie 1.",
            ["Rapid Response"] = "Reakcja: gdy pada sojusznik, biegniesz do niego z szybkością większą o 10 stóp.",
            ["Shield of Faith"] = "Po zaklęciu domeny masz +1 do AC do początku następnej tury.",
            ["Replenishment of War"] = "Trafienie bronią bóstwa daje tymczasowe HP: połowę poziomu, a przy krytyku cały.",
            ["Emblazon Armament"] = "Symbol na broni daje +1 do obrażeń.",
            ["Deadly Simplicity"] = "Prosta broń twojego bóstwa ma kość obrażeń o stopień większą.",
            ["Selective Energy"] = "Heal i Harm na obszar omijają do pięciu osób: nie leczą wrogów i nie ranią swoich.",
            ["Reactive Strike"] = "Reakcja: uderzasz wroga, który rusza się, strzela albo coś robi w twoim zasięgu.",
            ["Shield Warden"] = "Podniesioną tarczą możesz blokować ciosy w sojusznika obok.",
            ["Brilliant Flash"] = "Flash of Grandeur sprawia też, że atakujący jest off-guard przez rundę.",
            ["Weight of Guilt"] = "Glimpse of Redemption daje rzucającym zaklęcia otępienie 2 zamiast osłabienia.",
            ["Iron Repercussions"] = "Wróg, który nie klęknie przed Iron Command, dostaje obrażenia ciągłe.",
            ["Vicious Vengeance"] = "Destructive Vengeance zadaje wrogowi o punkt więcej za każdą kość.",
            ["Ongoing Selfishness"] = "Po Selfish Shield masz połowę tej odporności do początku swojej tury.",
            ["Divine Health"] = "+2 do rzutów przeciw truciznom.",
            ["Aura of Courage"] = "Strach działa na ciebie o 1 słabiej, a na końcu twojej tury słabnie też u sojuszników w aurze.",
            ["Aura of Despair"] = "Wrogowie w aurze mają -1 przeciw strachowi, a ich strach nie spada poniżej 1.",
            ["Storm Retribution"] = "Reakcja: kto krytycznie trafi cię wręcz, dostaje Tempest Surge i może polecieć do tyłu. Zużywa punkt skupienia.",
            ["Monster Hunter"] = "Wyznaczając zdobycz, próbujesz ją rozpoznać. Krytyczny sukces daje drużynie +1 do następnego ataku.",
            ["Master Monster Hunter"] = "Premię z Monster Hunter daje też zwykły sukces.",
            ["Favored Prey"] = "Na początku walki za darmo wyznaczasz zdobycz, jeśli widzisz zwierzę, bestię, smoka, roślinę albo grzyb.",
            ["Snap Shot"] = "Reakcje atakiem możesz wykonać strzałem w sąsiada.",
            ["Far Shot"] = "Przedziały zasięgu twojej broni są dwa razy dłuższe.",
            ["Familiar"] = "Masz chowańca. Jego zdolności dobierają się same: punkt skupienia i leczenie raz na dzień, a potem dodatkowy slot, sztuczka albo dostarczanie zaklęć dotykowych.",
            ["Leshy Familiar"] = "Masz chowańca. Jego zdolności dobierają się same: punkt skupienia i leczenie raz na dzień, a potem dodatkowy slot, sztuczka albo dostarczanie zaklęć dotykowych.",
            ["Familiar Master Dedication"] = "Masz chowańca. Jego zdolności dobierają się same: punkt skupienia i leczenie raz na dzień, a potem dodatkowy slot, sztuczka albo dostarczanie zaklęć dotykowych.",
            ["Alchemical Familiar"] = "Masz chowańca. Raz na dzień leczy cię na rozkaz i przechowuje jedną dodatkową fiolkę.",
            ["Enhanced Familiar"] = "Chowaniec ma cztery zdolności zamiast dwóch.",
            ["Incredible Familiar"] = "Chowaniec ma sześć zdolności zamiast czterech.",
            ["Animal Companion"] = "Masz młode zwierzę, które walczy obok ciebie. Rozkaz kosztuje akcję i daje mu dwie: na atak, ruch albo wsparcie.",
            ["Animal Companion (Ranger)"] = "Masz młode zwierzę, które walczy obok ciebie na twój rozkaz i korzysta z twojej zdobyczy i Hunter's Edge.",
            ["Faithful Steed"] = "Masz młodego wierzchowca, który walczy obok ciebie. Rozkaz kosztuje akcję i daje mu dwie.",
            ["Beastmaster Dedication"] = "Masz młode zwierzę, które walczy obok ciebie na twój rozkaz.",
            ["Companion's Cry"] = "Rozkaz za dwie akcje: zwierzę ma trzy i atakuje wskazanego wroga.",
            ["Masterful Companion"] = "Zwierzę korzysta też z ulepszonego Hunter's Edge.",
            ["Mature Animal Companion (Druid)"] = "Zwierzę dojrzewa: ma lepsze cechy i rzuty, bije dwiema kośćmi, a bez rozkazu samo wykonuje jedną akcję.",
            ["Mature Animal Companion (Ranger)"] = "Zwierzę dojrzewa: ma lepsze cechy i rzuty, bije dwiema kośćmi, a bez rozkazu samo wykonuje jedną akcję.",
            ["Loyal Warhorse"] = "Zwierzę dojrzewa: ma lepsze cechy i rzuty, bije dwiema kośćmi, a bez rozkazu samo wykonuje jedną akcję.",
            ["Mature Beastmaster Companion"] = "Zwierzę dojrzewa: ma lepsze cechy i rzuty, bije dwiema kośćmi, a bez rozkazu samo wykonuje jedną akcję.",
            ["Incredible Companion (Druid)"] = "Zwierzę staje się zwinne albo dzikie: ma lepsze cechy, bije mocniej i zna manewr swojego gatunku.",
            ["Incredible Companion (Ranger)"] = "Zwierzę staje się zwinne albo dzikie: ma lepsze cechy, bije mocniej i zna manewr swojego gatunku.",
            ["Imposing Destrier"] = "Zwierzę staje się zwinne albo dzikie: ma lepsze cechy, bije mocniej i zna manewr swojego gatunku.",
            ["Incredible Beastmaster Companion"] = "Zwierzę staje się zwinne albo dzikie: ma lepsze cechy, bije mocniej i zna manewr swojego gatunku.",
            ["Specialized Companion (Druid)"] = "Zwierzę bije trzema kośćmi, celniej i ma mistrzowskie rzuty, a specjalizacja dodaje mu cechy, AC, siły albo szybkości.",
            ["Specialized Companion (Ranger)"] = "Zwierzę bije trzema kośćmi, celniej i ma mistrzowskie rzuty, a specjalizacja dodaje mu cechy, AC, siły albo szybkości.",
            ["Auspicious Mount"] = "Zwierzę bije trzema kośćmi, celniej i ma mistrzowskie rzuty, a specjalizacja dodaje mu cechy, AC, siły albo szybkości.",
            ["Specialized Beastmaster Companion"] = "Zwierzę bije trzema kośćmi, celniej i ma mistrzowskie rzuty, a specjalizacja dodaje mu cechy, AC, siły albo szybkości.",
            ["Side by Side (Druid)"] = "Gdy stoicie ze zwierzęciem obok tego samego wroga, zawsze go flankujecie.",
            ["Side by Side (Ranger)"] = "Gdy stoicie ze zwierzęciem obok tego samego wroga, zawsze go flankujecie.",
            ["Devoted Focus"] = "Refocus odnawia od razu wszystkie punkty skupienia.",
            ["Domain Focus"] = "Refocus odnawia od razu wszystkie punkty skupienia.",
            ["Primal Focus"] = "Refocus odnawia od razu wszystkie punkty skupienia.",
            ["Bloodline Focus"] = "Refocus odnawia od razu wszystkie punkty skupienia.",
            ["Hex Focus"] = "Refocus odnawia od razu wszystkie punkty skupienia.",
            ["Bonded Focus"] = "Refocus odnawia od razu wszystkie punkty skupienia.",
            ["Inspirational Focus"] = "Refocus odnawia od razu wszystkie punkty skupienia.",
            ["Meditative Focus"] = "Refocus odnawia od razu wszystkie punkty skupienia.",
            ["Warden's Focus"] = "Refocus odnawia od razu wszystkie punkty skupienia.",
            ["Untamed Form"] = "Zaklęcie skupienia: zamieniasz się w zwierzę. Kolejne featy dodają formy.",
            ["Insect Shape"] = "Untamed Form obejmuje też owady.",
            ["Ferocious Shape"] = "Untamed Form obejmuje też dinozaury.",
            ["Soaring Shape"] = "Untamed Form obejmuje też latające zwierzęta.",
            ["Elemental Shape"] = "Untamed Form obejmuje też żywiołaki.",
            ["Plant Shape"] = "Untamed Form obejmuje też rośliny.",
            ["Dragon Shape"] = "Untamed Form obejmuje też smoki.",
            ["Monstrosity Shape"] = "Untamed Form obejmuje też wielkie potwory.",

            // ---------- klasy walczące, poziomy 12-20 ----------
            ["Brutal Finish"] = "Po wcześniejszym ataku bronią dwuręczną: Strike z dodatkową kością (dwiema od poziomu 18), który rani też przy zwykłej porażce. Potem tura się kończy.",
            ["Dashing Strike"] = "Po wcześniejszym ataku, gdy obok stoi wróg: podbiegasz do innego i uderzasz.",
            ["Incredible Ricochet"] = "Po wcześniejszym ataku w ten sam cel: strzał, który omija zasłonę i ukrycie.",
            ["Desperate Finisher"] = "Po wykorzystaniu akcji: jeszcze jedna akcja z cechą press za darmo, ale do następnej tury nie masz reakcji.",
            ["Determination"] = "Raz na dzień: odrzucasz jeden stan albo próbujesz przełamać jedno zaklęcie, które na tobie ciąży.",
            ["Guiding Finish"] = "Po wcześniejszym ataku bronią jednoręczną: trafiony wróg przesuwa się o 10 stóp w twoim zasięgu, a przy zwykłej porażce o 5.",
            ["Two-Weapon Flurry"] = "Po wcześniejszym ataku: jeden Strike każdą z dwóch broni.",
            ["Overwhelming Blow"] = "Trzy akcje: Strike wręcz, w którym każde trafienie jest krytyczne. Tracisz potem akcję i jesteś off-guard do następnej tury.",
            ["Impossible Volley"] = "Trzy akcje, broń z cechą volley: strzał z karą -2 do każdego wroga w promieniu 10 stóp od celu.",
            ["Flinging Shove"] = "Aggressive Block i Brutish Shove odpychają dwa razy dalej, a Brutish Shove także przy zwykłej porażce, o 5 stóp.",
            ["Improved Dueling Riposte"] = "Dueling Riposte działa bez Dueling Parry, a co turę masz na nią osobną reakcję.",
            ["Improved Twin Riposte (Fighter)"] = "Twin Riposte działa bez Twin Parry, a co turę masz na nią osobną reakcję.",
            ["Improved Twin Riposte (Ranger)"] = "Twin Riposte działa bez Twin Parry, a co turę masz na nią osobną reakcję.",
            ["Guiding Riposte"] = "Udana Dueling Riposte przesuwa wroga o 10 stóp w twoim zasięgu.",
            ["Opening Stance"] = "Zaczynasz walkę w pierwszej postawie, na którą pozwala ekwipunek.",
            ["Savage Critical"] = "Bronią, którą władasz legendarnie, trafiasz krytycznie także przy 19 na kości.",
            ["Smash from the Air"] = "Cut From the Air odbija też ataki zaklęciami z dystansu.",
            ["Boundless Reprisals"] = "Na początku tury każdego wroga odzyskujesz reakcję.",
            ["Weapon Supremacy"] = "Co turę masz dodatkową akcję, tylko na Strike.",
            ["Dueling Dance (Fighter)"] = "Postawa z jedną bronią jednoręczną i wolną ręką: stałe +2 do AC jak z Dueling Parry.",
            ["Lunging Stance"] = "Postawa: Reactive Strike sięga o 5 stóp dalej.",
            ["Paragon's Guard"] = "Postawa: tarcza jest stale podniesiona.",
            ["Graceful Poise"] = "Postawa: Double Slice z lekką drugą bronią liczy się jako jeden atak do kary.",
            ["Multishot Stance"] = "Postawa: Double Shot ma karę -1 zamiast -2. Kończy się, gdy się ruszysz.",
            ["Twinned Defense (Fighter)"] = "Postawa z dwiema brońmi: stała premia do AC jak z Twin Parry.",
            ["Dragon's Rage Wings"] = "W szale: rozwijasz skrzydła i latasz do końca szału.",
            ["Embrace the Pain"] = "Reakcja w szale: łapiesz w chwyt wroga, który zranił cię wręcz. Działa sama, gdy masz wolną rękę.",
            ["Furious Grab"] = "W szale, po udanym Strike: trafiony wróg jest od razu w chwycie.",
            ["Predator's Pounce"] = "W szale, bez cięższego pancerza: podbiegasz i uderzasz za jedną akcję.",
            ["Spirit's Wrath"] = "W szale: duch atakuje wroga do 120 stóp za 4k8 i Kondycję, a przy krytyku go straszy.",
            ["Sunder Spell"] = "W szale: trafienie wręcz może zerwać z wroga jego zaklęcie. Raz na walkę dla każdego celu.",
            ["Titan's Stature"] = "Giant's Stature wydłuża zasięg o 10 stóp zamiast 5.",
            ["Unbalancing Sweep"] = "Trzy akcje w szale: Trip albo Shove na trzech wrogach z tą samą karą.",
            ["Awesome Blow"] = "Knockback to test Atletyki: sukces dodatkowo przewraca, a krytyczny odpycha dalej i rani.",
            ["Giant's Lunge"] = "W szale: ciosy wręcz sięgają 10 stóp do końca szału.",
            ["Impaling Thrust"] = "Dwie akcje w szale, broń kłująca: trafiony wróg wisi na broni, a gdy się uwolni, krwawi.",
            ["Vengeful Strike"] = "Reakcja pod działaniem Come and Get Me: oddajesz każdemu, kto trafi cię wręcz, a po krytyku za darmo.",
            ["Collateral Thrash"] = "Thrash rani też wroga stojącego obok trzymanego.",
            ["Whirlwind Toss"] = "W szale: kręcisz trzymanym wrogiem, obijasz nim sąsiadów i rzucasz go na 10 stóp.",
            ["Desperate Wrath"] = "Na początku tury przy połowie HP lub mniej: +2 do ataków, -1 do AC i rzutów obronnych, aż szał minie albo wrócisz do zdrowia.",
            ["Furious Vengeance"] = "Reakcja w szale: oddajesz wrogowi, który trafił cię krytycznie wręcz.",
            ["Penetrating Projectile"] = "Dwie akcje w szale: jeden kłujący pocisk trafia wszystkich na linii 30 stóp.",
            ["Shattering Blows"] = "W szale ciosy wręcz pomijają 5 twardości, a z Devastator 10.",
            ["Brutal Critical"] = "Krytyk wręcz: dodatkowa kość obrażeń i krwawienie za dwie kości.",
            ["Perfect Clarity"] = "Po włączeniu: pierwszy nieudany atak albo rzut na Wolę w szale przerzucasz z +2, a szał mija.",
            ["Vicious Evisceration"] = "Dwie akcje w szale: trafienie wręcz daje wyczerpanie 1, a krytyczne 2.",
            ["Annihilating Swing"] = "Dwie akcje: Strike wręcz, który pomija wszystkie odporności.",
            ["Contagious Rage"] = "Share Rage działa bez limitu na szał.",
            ["Unstoppable Juggernaut"] = "Odporność na wszystkie obrażenia, a w szale reakcja zostawia cię z 1 HP zamiast powalić.",
            ["Disrupt Qi"] = "Dwie akcje: trafienie bez broni daje ciągłe obrażenia od pustki, a dopóki trwają, osłabienie 1.",
            ["Dodging Roll"] = "Reakcja: odporność równa poziomowi na wybuch, przed którym broni Reflex. Działa sama.",
            ["Improved Knockback"] = "Shove odpycha o 5 stóp dalej (krytyczny o 10), a wróg rzucony na przeszkodę obrywa.",
            ["Ironblood Surge"] = "W Ironblood Stance: +1 do AC i odporność równa Sile do następnej tury.",
            ["Mountain Quake"] = "W Mountain Stance: wstrząs rani wszystkich w promieniu 20 stóp i przewraca. Potem 1k4 rundy przerwy.",
            ["Peerless Form"] = "+2 do rzutów na Fortitude i Wolę.",
            ["Reflexive Stance"] = "Zaczynasz walkę w pierwszej postawie, na którą pozwala ekwipunek.",
            ["Tangled Forest Rake"] = "W Tangled Forest Stance: trafienie przesuwa wroga o 10 stóp w twoim zasięgu.",
            ["Master of Many Styles"] = "Na początku tury przyjmujesz postawę za darmo.",
            ["One-Millimeter Punch"] = "One-Inch Punch odrzuca zranionego wroga, który nie obroni się Fortitude.",
            ["Shattering Strike (Monk)"] = "Dwie akcje: cios bez broni, który pomija odporności i połowę twardości.",
            ["Diamond Fists"] = "Ciosy bez broni mają forceful i deadly k10, a gdy już miały którąś z tych cech, także większą kość.",
            ["Swift River"] = "Na koniec tury otrząsasz się z jednego spowolnienia albo unieruchomienia.",
            ["Enduring Quickness"] = "Co turę masz dodatkową akcję, tylko na ruch.",
            ["Godbreaker"] = "Trzy akcje: trzymany wróg leci w górę po każdym z trzech ciosów, a na koniec spada.",
            ["Immortal Techniques"] = "Pierwsza postawa mnicha w turze daje 20 tymczasowych HP do następnej tury.",
            ["Impossible Technique"] = "Reakcja bez pancerza: wróg przerzuca trafienie w ciebie albo ty nieudany rzut obronny. Liczy się wynik lepszy dla ciebie.",
            ["Distracting Shot"] = "Krytyczny strzał w zdobycz albo dwa trafienia w turze: zdobycz jest off-guard do początku twojej następnej tury.",
            ["Greater Distracting Shot"] = "Każdy celny strzał w zdobycz daje off-guard, a krytyczny albo drugi na dłużej.",
            ["Double Prey"] = "Hunt Prey wyznacza też drugą zdobycz: poprzednią albo najbliższego widocznego wroga.",
            ["Triple Threat"] = "Hunt Prey wyznacza trzy zdobycze: wskazaną, poprzednie i najbliższych wrogów.",
            ["Second Sting"] = "Po wcześniejszym ataku dwiema brońmi: Strike w zdobycz, który przy zwykłej porażce zadaje stałe obrażenia drugiej broni.",
            ["Legendary Monster Hunter"] = "Monster Hunter daje drużynie +2 zamiast +1.",
            ["Warden's Reload"] = "Raz na turę po zaklęciu skupienia ładujesz broń za darmo.",
            ["Impossible Flurry"] = "Trzy akcje: po trzy ciosy każdą z dwóch broni, z wysoką karą.",
            ["Perfect Shot"] = "Trzy akcje, broń do ładowania: strzał w zdobycz z najwyższymi możliwymi obrażeniami. Potem tura się kończy.",
            ["Legendary Shot"] = "Strzał w zdobycz bez kary za zasięg aż do piątego przedziału.",
            ["Ultimate Skirmisher"] = "Nie działa na ciebie trudny teren ani pułapki, które odpala wejście na pole.",
            ["Bloody Debilitation"] = "Debilitating Strike daje krwawienie 3k6 zamiast zwykłego osłabienia.",
            ["Critical Debilitation"] = "Krytyczny cios z Debilitating Strike spowalnia, a nawet paraliżuje, jeśli wróg nie obroni się Fortitude.",
            ["Fantastic Leap"] = "Dwie akcje: skok do wroga i cios wręcz.",
            ["Preparation"] = "Dodatkowa reakcja do początku następnej tury.",
            ["Reactive Interference"] = "Reakcja: udaremniasz reakcyjny cios wroga, który stoi obok. Silniejszego trzeba przebić rzutem ataku.",
            ["Spring from the Shadows"] = "Z ukrycia: podbiegasz i uderzasz wroga, który cię nie widzi.",
            ["Defensive Roll"] = "Raz na walkę: cios, który by cię powalił, zadaje połowę obrażeń. Działa samo.",
            ["Instant Opening"] = "Wróg do 30 stóp jest wobec ciebie off-guard do końca twojej następnej tury.",
            ["Leave an Opening"] = "Krytyczny cios wręcz w odsłoniętego wroga pozwala sojusznikowi na Reactive Strike.",
            ["Stay Down!"] = "Reakcja: przytrzymujesz wroga, który próbuje wstać.",
            ["Cloud Step"] = "Chodzisz po wodzie.",
            ["Dispelling Slice"] = "Dwie akcje: Sneak Attack, który może zerwać z wroga zaklęcie.",
            ["Powerful Sneak"] = "Sneak Attack działa też na wrogów odpornych na obrażenia precyzyjne.",
            ["Hidden Paragon"] = "Raz na walkę: gdy znikniesz z oczu wszystkim wrogom, reakcja czyni cię niewidzialnym na minutę.",
            ["Impossible Striker"] = "Sneak Attack działa także na wrogów, którzy nie są off-guard.",
            ["Cheat Death"] = "Reakcja: zamiast paść zostajesz z 1 HP i zyskujesz panache, ale rośnie twoja zguba (doomed).",
            ["Get Used to Disappointment"] = "Na początku tury za darmo zastraszasz wroga, który w swojej turze cię chybił. Udane daje panache.",
            ["Mobile Finisher"] = "Finiszer: podbiegasz i uderzasz.",
            ["Flamboyant Leap"] = "Dwie akcje, finiszer: skok do wroga i cios.",
            ["Impossible Riposte"] = "Opportune Riposte działa też na wrogów poza zasięgiem i odbija ich pociski.",
            ["Perfect Finisher"] = "Finiszer z dwoma rzutami ataku, liczy się lepszy.",
            ["Deadly Grace"] = "Lekka i finezyjna broń wręcz dostaje deadly k8, a gdy ma już deadly, dwa razy więcej tych kości.",
            ["Felicitous Riposte"] = "Opportune Riposte ma dwa rzuty ataku, liczy się lepszy.",
            ["Revitalizing Finisher"] = "Finiszer: trafienie daje drużynie w promieniu 30 stóp tymczasowe HP równe połowie poziomu, a zwykła porażka tylko tobie.",
            ["Incredible Luck (Swashbuckler)"] = "Charmed Life to dwa rzuty obronne, liczy się lepszy.",
            ["Lethal Finisher"] = "Finiszer: zamiast Precise Strike nawet 18k6, zależnie od rzutu wroga na Fortitude.",
            ["Parry and Riposte"] = "Gdy parujesz, a wróg oberwał twoim ostatnim finiszerem, Opportune Riposte działa też po zwykłym chybieniu.",
            ["Illimitable Finisher"] = "Finiszer z darmowym krokiem: po trafieniu od razu drugi finiszer w ten sam cel albo sąsiada.",
            ["Inexhaustible Countermoves"] = "Na początku tury każdego wroga dostajesz osobną reakcję na Opportune Riposte.",
            ["Panache Paragon"] = "Co turę masz dodatkową akcję, tylko na popis dający panache."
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
