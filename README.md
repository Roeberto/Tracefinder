Tracefinder

Gra 2D top-down tworzona w Godot Engine 4.7 (.NET / C#).

Turowe RPG na zasadach Pathfinder 2e. Tworzysz bohatera jednej z szesnastu klas, wędrujesz po świecie generowanym z ziarna, walczysz na siatce, kupujesz sprzęt w osadach, niszczysz trzy leża i pokonujesz Władcę Popiołów w Popielnej Twierdzy.

Zaklęcia, sztuczki i zaklęcia skupienia pochodzą z Player Core i Player Core 2. Wybierasz je w kreatorze i na ekranie rozwoju, a okno wyboru mówi, które działają w walce.

W walce, oprócz ruchu, ataków i zaklęć, działa ponad 70 akcji z listy: podstawowe (np. Ready, Aid, Delay), umiejętności (np. Hide, Feint, Demoralize), klasowe (np. Rage, Hunt Prey, Flurry of Blows, finiszery) i postawy. Lista pokazuje, dlaczego danej akcji nie da się teraz użyć.

Sklep w osadzie sprzedaje broń, pancerze, tarcze, runy, mikstury, eliksiry, bomby, trucizny, zwoje, różdżki i przedmioty noszone. Zużywalne przedmioty działają w walce, a alchemik codziennie przygotowuje własne.

Chodzenie: strzałki lub WASD. Gra zapisuje się sama, a Kontynuuj w menu wczytuje ostatni stan.

Wymagania
Godot Engine 4.7.2 – wersja .NET (zwykły build bez .NET nie uruchomi tego projektu)
.NET SDK 10.0

Na Fedorze:

sudo dnf install dotnet-sdk-10.0

Godota w wersji .NET pobierz ze strony godotengine.org/download/linux — plik oznaczony jako „Godot Engine – .NET".

Uruchomienie
bash
git clone <adres-repozytorium>
cd tracefinder

Następnie:

Otwórz projekt w Godocie (Import → wskaż project.godot)
Kliknij przycisk Build (ikona młotka w prawym górnym rogu) — projekty C# wymagają kompilacji przed pierwszym uruchomieniem
Uruchom grę klawiszem F5, zaczyna się od menu głównego (scenes/MainMenu.tscn)

Testy

Testy zasad, walki i generatora świata nie wymagają Godota:

dotnet test tests/Tracefinder.Tests
