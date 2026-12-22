using System;
using System.Collections.Generic;
using System.Linq;

namespace Tracefinder.World
{
    // Co daje odpowiedź: Hero Point towarzyszowi albo bohaterowi, albo przedmiot do plecaka
    public enum TalkGift
    {
        CompanionHeroPoint,
        HeroHeroPoint,
        Item
    }

    public record TalkReply(string Text, string Answer, TalkGift Gift);

    public record Talk(string Id, string Companion, string Title, string Text, Func<Campaign, bool> Ready, TalkReply[] Replies);

    // Rozmowy z towarzyszami, po trzy na osobę, w miarę postępów kampanii. Własna treść, nie z podręcznika.
    public static class Conversations
    {
        private static readonly Func<Campaign, bool> Early = c => c.FightsWon >= 2;
        private static readonly Func<Campaign, bool> Middle = c => c.LairsCleared >= 1;
        private static readonly Func<Campaign, bool> Late = c => c.FortressOpen;

        public static readonly IReadOnlyList<Talk> All =
        [
            new("bronisz-1", "Bronisz", "Stary miecz", "Bronisz ostrzy miecz dłużej, niż trzeba. „Służyłem kiedyś w straży. Odszedłem, gdy kazali nam bronić bramy, a nie ludzi”.", Early,
            [
                new("„Tu bronimy ludzi”.", "„Wiem. Dlatego jeszcze tu siedzę”.", TalkGift.CompanionHeroPoint),
                new("„Naucz mnie czegoś ze straży”.", "Do późna ćwiczycie jedną zasłonę, aż wychodzi bez myślenia.", TalkGift.HeroHeroPoint)
            ]),
            new("bronisz-2", "Bronisz", "Imiona", "Bronisz wycina coś na drzewcu. To imiona ludzi, których nie zdążył ocalić. „Po leżu dopisałem dwa. Mogło być więcej”.", Middle,
            [
                new("„Wytnij też tych, których ocaliłeś”.", "Długo milczy, a potem zaczyna od drugiej strony drzewca.", TalkGift.CompanionHeroPoint),
                new("„Pokaż mi te imiona”.", "Czytacie je razem na głos. Lżej się po tym śpi.", TalkGift.HeroHeroPoint)
            ]),
            new("bronisz-3", "Bronisz", "Przed twierdzą", "„Znam takie mury” — mówi Bronisz, patrząc na dym nad twierdzą. „Pierwszy przez bramę zwykle nie wraca. Pójdę pierwszy”.", Late,
            [
                new("„Wejdziemy razem”.", "„To rozkaz? Dobrze. Lubię takie rozkazy”.", TalkGift.CompanionHeroPoint),
                new("„Weź to na drogę powrotną”.", "Bronisz oddaje ci swój zapas: „Mnie wystarczy tarcza z przodu”.", TalkGift.Item)
            ]),

            new("miroslawa-1", "Mirosława", "Notatki", "Mirosława zapisuje przebieg każdej walki. „Trzy zaklęcia, dwa trafienia, jedno głupie szczęście. To ostatnie muszę policzyć dokładniej”.", Early,
            [
                new("„Szczęścia nie da się policzyć”.", "„Jeszcze nie” — odpowiada i podkreśla coś dwa razy.", TalkGift.HeroHeroPoint),
                new("„Pokaż, gdzie mogło pójść lepiej”.", "Rysuje cały plan walki od nowa. Tym razem wygrywacie szybciej.", TalkGift.CompanionHeroPoint)
            ]),
            new("miroslawa-2", "Mirosława", "Zamknięta księga", "Ma księgę, której nigdy nie otwiera przy ludziach. „Mój mistrz spłonął od zaklęcia z tej strony. Chcę wiedzieć, w którym słowie się pomylił”.", Middle,
            [
                new("„Przeczytajmy ją razem”.", "Błąd był w trzecim słowie. Mirosława zamyka księgę i pierwszy raz oddycha spokojnie.", TalkGift.CompanionHeroPoint),
                new("„Nie musisz tego wiedzieć dziś”.", "„Masz rację. Dziś wolę coś uwarzyć”. Podaje ci fiolkę.", TalkGift.Item)
            ]),
            new("miroslawa-3", "Mirosława", "Popiół", "Mirosława przesypuje popiół między palcami. „On nie włada ogniem, tylko tym, co po nim zostaje. To zła wiadomość dla niego, bo ja znam się na ogniu”.", Late,
            [
                new("„Co mam robić, gdy uniesie ręce?”", "„Biec w bok, a nie w tył”. Powtarzacie to, aż nogi zapamiętają.", TalkGift.HeroHeroPoint),
                new("„Ufam twojej wiedzy”.", "Udaje, że poprawia kapelusz, żeby ukryć uśmiech.", TalkGift.CompanionHeroPoint)
            ]),

            new("dobrawa-1", "Dobrawa", "Czyste bandaże", "Dobrawa gotuje bandaże w garnku po zupie. „W szpitalu polowym mieliśmy osobny garnek. Na początku”.", Early,
            [
                new("„Pomogę ci je suszyć”.", "Pracujecie w ciszy. Na koniec dostajesz coś z jej torby.", TalkGift.Item),
                new("„Jak to wytrzymujesz?”", "„Liczę tych, którzy wstali”. Mówi to tak, jakby liczyła także ciebie.", TalkGift.CompanionHeroPoint)
            ]),
            new("dobrawa-2", "Dobrawa", "Pytanie bez odpowiedzi", "„Leczyłam dziś ręce, które wczoraj zadawały rany” — mówi Dobrawa. „Nie wiem, czy mój bóg jest z tego zadowolony. Nie zapytałam”.", Middle,
            [
                new("„Zapytaj”.", "Modli się krótko. „Milczy. Ale jakoś życzliwie”.", TalkGift.CompanionHeroPoint),
                new("„Dobrze, że tu jesteś”.", "„To też się liczy” — mówi i sprawdza ci puls, tak na wszelki wypadek.", TalkGift.HeroHeroPoint)
            ]),
            new("dobrawa-3", "Dobrawa", "Ostatnia noc", "Dobrawa rozdziela zapasy na równe części, a potem jeszcze raz, bo za pierwszym razem jej część wyszła najmniejsza.", Late,
            [
                new("„Podziel jeszcze raz, równo”.", "Wzdycha, ale dokłada sobie jedną porcję.", TalkGift.CompanionHeroPoint),
                new("„Co powiesz, gdy wrócimy?”", "„Że zupa stygnie”. To najlepsza obietnica, jaką znasz.", TalkGift.HeroHeroPoint)
            ]),

            new("lis-1", "Lis", "Cudza sakiewka", "Lis podrzuca sakiewkę, której wczoraj na pewno nie było. „Znalazłem. Leżała w kieszeni pewnego poborcy”.", Early,
            [
                new("„Oddaj ją ludziom z osady”.", "Rano pod trzema progami leżą monety. Lis twierdzi, że nic o tym nie wie.", TalkGift.CompanionHeroPoint),
                new("„Pokaż, jak to zrobiłeś”.", "Po godzinie wyciągasz mu z kieszeni flakonik. „Zatrzymaj. Zasłużone”.", TalkGift.Item)
            ]),
            new("lis-2", "Lis", "Prawdziwe imię", "„Lis to nie imię, tylko ogłoszenie o nagrodzie” — mówi. „W jednym mieście wisi do dziś. Nawet podobny”.", Middle,
            [
                new("„Dla nas jesteś Lisem”.", "„Dobrze. Tamten drugi i tak miał gorszych przyjaciół”.", TalkGift.CompanionHeroPoint),
                new("„Ile wynosi nagroda?”", "Śmieje się tak długo, że gaśnie ognisko. Humor zostaje ci do rana.", TalkGift.HeroHeroPoint)
            ]),
            new("lis-3", "Lis", "Zamek bez klucza", "Lis ogląda trzy klucze do twierdzy. „Pierwszy raz w życiu wchodzę gdzieś z kluczem. Czuję się nieswojo”.", Late,
            [
                new("„Możesz spróbować wytrychem”.", "„Kuszące”. Chowa wytrych, ale prostuje plecy.", TalkGift.CompanionHeroPoint),
                new("„Co będzie potem?”", "„Potem? Uczciwa praca. Tydzień, może dwa”. Oddaje ci coś ze swoich skrytek.", TalkGift.Item)
            ])
        ];

        public static Talk ById(string id) => All.FirstOrDefault(t => t.Id == id);
    }
}
