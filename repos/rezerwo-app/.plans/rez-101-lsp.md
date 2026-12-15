# REZ-101: Tygodniowa liczba rezerwacji sal (plan poprawiony, weryfikacja przez LSP C#)

Status: szkic poprawiony względem kodu C# i typów biblioteki `Rezerwo.Finance.Weeks`.
Pliki oryginalne `.plans/REZ-101.md` i `.plans/REZ-101-changes.md` nie zostały zmienione.
Ten plik łączy oba plany: część A (`REZ-101.md`) i część B (`REZ-101-changes.md`),
a potem wypisuje poprawki z symbolem i uzasadnieniem.

## Źródła weryfikacji

Sygnatury pochodzą z serwera C# LSP, uruchamianego poleceniem
`docker compose -f ../../compose.yml exec -T dotnet csharp-definition PLIK WIERSZ KOLUMNA [metody]`:

| Zapytanie (plik:wiersz:kolumna) | Wynik LSP |
|---|---|
| `api/src/Rezerwo.Api/Rooms/RoomsController.cs:61:19 metody` | `public static class FinanceWeek`; metody: `FollowingMidnightUtc(DateOnly day, TimeZoneInfo zone)`, `LocalDay(DateTimeOffset instant, TimeZoneInfo zone)`, `Bounds(DateOnly date, TimeZoneInfo zone)` |
| `api/src/Rezerwo.Api/Rooms/RoomsController.cs:61:31` | `public static DateOnly LocalDay(DateTimeOffset instant, TimeZoneInfo zone)` |
| `api/src/Rezerwo.Api/Rooms/RoomsController.cs:62:36` | `public static DateTimeOffset FollowingMidnightUtc(DateOnly day, TimeZoneInfo zone)` |
| `api/tests/Rezerwo.Api.Tests/ApiFactory.cs:16:12 metody` | `public class FakeTimeProvider : TimeProvider`; metody m.in. `SetUtcNow`, `Advance`, `AdjustTime(DateTimeOffset value)` |

Pozostałe fakty pochodzą z kodu w `api/src`, `api/tests` i `api/db/migrations`.

---

# Część A — plan (poprawiony `.plans/REZ-101.md`)

Zwracaj `weekly_booking_count` jako liczbę całkowitą dla każdej sali z `GET /rooms`.
Użyj typu `Room` dla tej trasy. `Room` jest tworzony tylko w `RoomsController.List`, więc nowe pole nie trafi do innych tras.
Zachowaj aktywne sale bez pasujących rezerwacji. Zwracaj dla nich zero.
Zachowaj filtr biura i filtr wyposażenia bez rozróżniania wielkości liter.
Nie zmieniaj odpowiedzi administracyjnych, odpowiedzi o dostępności ani innych tras.
Interfejs użytkownika, wykresy i eksporty są poza zakresem.

## Reguła tygodnia

Pobierz bieżący czas z `TimeProvider`.
Wyznacz bieżący tydzień osobno w strefie czasowej każdego biura.
Zlicz potwierdzone rezerwacje, których początek przypada od początku tygodnia włącznie do końca tygodnia wyłącznie.

## Otwarte pytanie (rozstrzygnięte)

Pytanie: kiedy zaczyna się i kończy tydzień finansowy w każdym biurze?

Reguła:

- Tydzień zaczyna się w poniedziałek o 06:00 czasu lokalnego biura (włącznie).
- Tydzień kończy się przed 06:00 czasu lokalnego w następny poniedziałek (koniec wyłączny).
- Granice wyznaczaj w strefie czasowej każdego biura osobno.
- Potwierdzone rezerwacje przypisuj do tygodnia według ich czasu rozpoczęcia.

Źródło: OpenWiki, wiki `workshop`, strona `openwiki/week-policy.md`, sekcja `finance-week` („Finance week”).
Tej reguły nie weryfikowałem ponownie w OpenWiki; przeniesiona bez zmian.

## Jak aplikacja dziś wyznacza granice dnia i tygodnia

- `OccupancyWindow.ForOffice(DateTimeOffset now, TimeZoneInfo zone)`: lokalna data biura,
  cofnięcie do poniedziałku, granice poniedziałek 00:00 – następny poniedziałek 00:00 czasu lokalnego,
  każda przeliczona osobno przez `TimeZoneInfo.ConvertTimeToUtc`. To tydzień od **północy**, nie od 06:00.
  Klasa jest używana tylko w `OccupancyWindowTests`.
- `RoomsController.Availability`: `FinanceWeek.LocalDay(localStart, zone)` daje `DateOnly`,
  a `FinanceWeek.FollowingMidnightUtc(day, zone)` daje `DateTimeOffset` następnej lokalnej północy.
  To granice **dnia**, nie tygodnia. Parametry SQL są przekazywane jako `.UtcDateTime`.
- `FinanceWeek.Bounds(DateOnly, TimeZoneInfo)` nie jest nigdzie wywoływana. Typu zwracanego i semantyki nie potwierdziłem (patrz niżej).
- Żaden istniejący kod nie wyznacza tygodnia od poniedziałku 06:00. Trzeba to zrobić w REZ-101.

## Kroki implementacji

1. Wstrzyknij `TimeProvider` do `RoomsController` i pobierz `now = time.GetUtcNow()` (`DateTimeOffset`).
2. Dla każdej strefy biura (`offices.time_zone`, np. `Europe/Warsaw`, `Europe/Lisbon`):
   1. `zone = TimeZoneInfo.FindSystemTimeZoneById(time_zone)`, tak jak w `Availability` i `BookingService`.
   2. `FinanceWeek.LocalDay(now, zone)` zwraca **`DateOnly`**, czyli lokalny dzień kalendarzowy, a nie chwilę UTC.
      Sam dzień nie wystarcza: w poniedziałek przed 06:00 lokalnie trwa jeszcze **poprzedni** tydzień finansowy.
   3. Wyznacz lokalny początek tygodnia: poniedziałek tego dnia (jak w `OccupancyWindow.ForOffice`) o 06:00.
      Jeśli `now` jest wcześniej niż ten początek po przeliczeniu na UTC, cofnij początek o 7 dni.
      Koniec to początek + 7 dni lokalnie (poniedziałek 06:00).
   4. Przelicz **obie** lokalne granice na UTC osobno przez `TimeZoneInfo.ConvertTimeToUtc(…, zone)`.
      Nie licz końca jako `startUtc + 7 dni`, bo w tygodniu może wypaść zmiana czasu
      (np. 29.03.2027: Warszawa 06:00 = 04:00Z zamiast 05:00Z).
   5. Nie używaj `FinanceWeek.FollowingMidnightUtc` jako końca tygodnia: zwraca północ następnego dnia.
      `FinanceWeek.Bounds` użyj tylko po potwierdzeniu, co zwraca.
3. Zlicz potwierdzone rezerwacje warunkiem `status='confirmed' AND starts_at_utc >= @start AND starts_at_utc < @end`.
   Granice przekaż jako `DateTime` UTC (`.UtcDateTime`), tak jak w `RoomsController.Availability` i `SqliteExtensions.InsertBooking`.
   Kolumna `starts_at_utc` jest typu `TEXT`, więc SQLite porównuje tekst i format parametru musi być taki sam jak przy zapisie.
4. Zachowaj aktywne sale bez pasujących rezerwacji i zwróć dla nich zero (np. `LEFT JOIN` z licznikiem lub domyślne 0 w mapowaniu).
5. Zmapuj wyniki na `Room` w `RoomsController.List`.

## Kryteria akceptacji

- Użyj `ApiFactory.Clock` (`FakeTimeProvider`) i odizolowanych danych w SQLite (każdy `ApiFactory` tworzy osobny plik bazy).
- Ustaw zegar przez `Clock.AdjustTime` na chwilę wcześniejszą niż domyślna data w fabryce (`2026-12-01T09:00:00Z`).
  Wywołaj `AdjustTime` **przed** `CreateClient()`. `Program` wywołuje `SeedAsync` przy starcie hosta z bieżącym `TimeProvider`, więc dane startowe zależą od tej chwili.
- Proponowana chwila: `2026-11-30T05:30:00Z` (poniedziałek).
  - Warszawa: 06:30 CET, tydzień od `2026-11-30T05:00Z` do `2026-12-07T05:00Z`.
  - Lizbona: 05:30 WET, jeszcze tydzień od `2026-11-23T06:00Z` do `2026-11-30T06:00Z`.
- Sprawdź odpowiedź HTTP jako JSON (`JsonElement`, jak w `HttpSmokeTests`), bez użycia nowego typu odpowiedzi C#.
- Sprawdź Warszawę i Lizbonę w chwili przypadającej między granicami ich tygodni.
- Dodaj rezerwacje na obu granicach tygodnia: w poniedziałek o 06:00 czasu lokalnego biura (początek) i w następny poniedziałek o 06:00 czasu lokalnego (koniec), przeliczone na UTC osobno dla Warszawy i Lizbony.
  Zapisuj je jako `DateTime` UTC, w tym samym formacie co `SqliteExtensions.InsertBooking`.
- Rezerwacja potwierdzona na początku tygodnia jest uwzględniona, a na końcu nie.
- Rezerwacja, która tylko nachodzi na tydzień, bo zaczęła się przed nim, jest wyłączona z licznika.
- Rezerwacja anulowana nie jest uwzględniona. Sala bez pasujących rezerwacji nadal pojawia się na liście z licznikiem zero.
- Stały zegar daje osobne granice tygodnia dla Warszawy i Lizbony.
- Nadal działają filtry `officeId` i `equipment`, drugi bez rozróżniania wielkości liter.
- Tylko `GET /rooms` zwraca nowe pole.
- Sprawdź dokładne identyfikatory sal i ich liczniki z uwzględnieniem danych startowych z `SqliteExtensions.SeedAsync`.
  Dla chwili `2026-11-30T05:30:00Z` seed tworzy 20 nadchodzących potwierdzonych rezerwacji od 1 do 5.12.2026 (09:00–15:00 UTC).
  To daje bazowo po 4 rezerwacje w tygodniu dla sal 1–5 (Warszawa) i 0 dla sal 7–9 (Lizbona).
  Sala 6 jest nieaktywna i nie pojawia się na liście. Rezerwacje historyczne są w październiku 2026, poza tygodniem.

---

# Część B — lista zmian w plikach (poprawiony `.plans/REZ-101-changes.md`)

Ścieżki są podane względem katalogu głównego klonu warsztatowego.

## Zmień `repos/rezerwo-app/api/src/Rezerwo.Api/Rooms/RoomsController.cs`

Wstrzyknij `TimeProvider` do `RoomsController`: dziś konstruktor ma tylko `Db db`.
Rozszerz zapytanie w `List` o `JOIN offices` i kolumnę `o.time_zone`, a projekcję `RoomRow` (`file sealed record`) o `string time_zone`.
Dziś `RoomRow` nie ma strefy, a zapytanie nie łączy `offices`.
Wywołaj `FinanceWeek.LocalDay(now, zone)`, które zwraca `DateOnly` (lokalny dzień biura), a nie chwilę `DateTime` w UTC.
Od tego dnia wyznacz lokalny poniedziałek 06:00. Jeśli `now` jest przed nim, cofnij się o tydzień.
Obie granice przelicz na UTC osobno przez `TimeZoneInfo.ConvertTimeToUtc` i porównaj z `starts_at_utc` jako `DateTime` UTC.
Nie używaj `FinanceWeek.FollowingMidnightUtc` jako końca tygodnia.
Zaktualizuj istniejący typ odpowiedzi `Room` zwracany przez `List`. Nie zmieniaj `Availability`.

## Zmień `repos/rezerwo-app/api/src/Rezerwo.Api/Rooms/RoomModels.cs`

Dodaj `int weekly_booking_count` do `Room`. Nie zmieniaj typów używanych przez pozostałe trasy (`Office`, `RoomRequest`).

## Dodaj `repos/rezerwo-app/api/tests/Rezerwo.Api.Tests/WeeklyRoomCountTests.cs`

Ustaw `Clock.AdjustTime` przed `CreateClient()` na stałą chwilę, np. `2026-11-30T05:30:00Z`, w której Warszawa jest już w nowym tygodniu, a Lizbona jeszcze w poprzednim.
Sprawdź obie granice tygodnia, rezerwację zaczętą przed tygodniem, anulowane rezerwacje, liczniki zerowe i oba filtry sal.
W oczekiwanych licznikach uwzględnij rezerwacje z `SeedAsync`.

---

# Poprawki z uzasadnieniem

| # | Gdzie | Było | Jest | Symbol i uzasadnienie z kodu |
|---|---|---|---|---|
| 1 | A, krok 2; B, `RoomsController.cs` | `LocalDay` „zwraca chwilę w UTC typu `DateTime`” | Zwraca `DateOnly`, czyli lokalny dzień | `Rezerwo.Finance.Weeks.FinanceWeek.LocalDay`: LSP pokazuje `public static DateOnly LocalDay(DateTimeOffset instant, TimeZoneInfo zone)`. |
| 2 | A, krok 3 | „Użyj granic bez dodatkowego przeliczania strefy” | Obie lokalne granice przelicz na UTC osobno przez `TimeZoneInfo.ConvertTimeToUtc` | `DateOnly` nie ma strefy ani godziny. Lokalne 06:00 trzeba przeliczyć tak jak w `OccupancyWindow.ForOffice`. Stały offset psuje tydzień ze zmianą czasu. |
| 3 | A, krok 2 | Brak przypadku poniedziałku przed 06:00 | Jeśli `now` jest przed lokalnym poniedziałkiem 06:00, użyj poprzedniego tygodnia | `LocalDay` zwraca dzień kalendarzowy od północy. Ten sam mechanizm w `Availability` z `FollowingMidnightUtc` oraz `OccupancyWindow.ForOffice` liczą od 00:00, a reguła tygodnia zaczyna się o 06:00. |
| 4 | A, krok 2 | (brak) | Nie używaj `FollowingMidnightUtc` jako końca tygodnia | `FinanceWeek.FollowingMidnightUtc(DateOnly, TimeZoneInfo)` zwraca `DateTimeOffset` następnej północy. W `RoomsController.Availability` wyznacza koniec dnia. |
| 5 | A, krok 3 | Porównanie bez określenia typu | Parametry jako `DateTime` UTC | `bookings.starts_at_utc` ma typ `TEXT` (`001_init.up.sql`). `SqliteExtensions.InsertBooking` zapisuje `DateTime`, `Availability` przekazuje `.UtcDateTime`, a `Db.SqliteDateTimeOffsetHandler.SetValue` też zamienia na `UtcDateTime`. |
| 6 | B, `RoomsController.cs` | „Pobierz strefę przez projekcję `RoomRow`” | Dodaj `JOIN offices`, `o.time_zone` i pole w `RoomRow` | `RoomRow` ma dziś pola `id…is_active` bez strefy. SQL w `List` czyta tylko z `rooms`. |
| 7 | B, `RoomsController.cs` | Wstrzyknięcie bez kontekstu | Konstruktor ma dziś tylko `Db` | `public class RoomsController(Db db)`. `TimeProvider` jest zarejestrowany w `Program` jako singleton, a w testach podmieniany na `ApiFactory.Clock`. |
| 8 | A, kryteria; B, test | `AdjustTime` bez kolejności | `AdjustTime` przed `CreateClient()` | `Program` wywołuje `db.SeedAsync(TimeProvider)` przy budowie hosta. `SeedAsync` używa `time.GetUtcNow()`. `FakeTimeProvider.AdjustTime(DateTimeOffset)` istnieje (LSP). |
| 9 | A, kryteria | „Dokładne liczniki” bez danych startowych | Uwzględnij seed i podaj bazowe liczniki | `SeedAsync` tworzy 20 potwierdzonych rezerwacji od `now.Date + 1` do `now.Date + 5` dla sal `i % 5 + 1` (1–5, Warszawa), a historyczne w poprzednim miesiącu. |
| 10 | A, kryteria | Chwila „między granicami” bez przykładu | `2026-11-30T05:30:00Z` z wyliczonymi granicami | Strefy biur z seedu: `Europe/Warsaw`, `Europe/Lisbon`. Poniedziałek 06:00 to 05:00Z w Warszawie i 06:00Z w Lizbonie. Chwila jest wcześniejsza niż `ApiFactory.Clock` (`2026-12-01T09:00:00Z`). |
| 11 | A, wstęp; B, `RoomModels.cs` | — | Doprecyzowanie: `Room` jest tworzony tylko w `List`; typ pola `int` | Jedyne użycia `Room` to `RoomsController.List` i `RoomModels.cs`. |

# Czego nie potwierdziłem

- **`FinanceWeek.Bounds(DateOnly date, TimeZoneInfo zone)`**: LSP podał tylko nazwę i parametry z listy metod.
  Nie znam typu zwracanego ani tego, czy zwraca granice 00:00 czy 06:00, lokalne czy UTC.
  Żaden kod tego nie wywołuje, a narzędzie `csharp-definition` pokazuje tylko wiersz deklaracji symbolu wskazanego w istniejącym pliku.
  Plik `.plans/rez-101-without-lsp.md` (dekompilacja `ilspycmd`) twierdzi, że zwraca lokalne `DateTime` poniedziałek 06:00 – poniedziałek 06:00. Nie sprawdziłem tego przez LSP.
- **Ciała metod `FinanceWeek`**: LSP pokazał tylko sygnatury. Zachowanie `LocalDay` („lokalny dzień kalendarzowy”) wnioskuję z typu `DateOnly` i użycia w `Availability`, a nie z kodu.
- **Reguła tygodnia 06:00** nie była ponownie sprawdzana w OpenWiki.
- **Format tekstowy `DateTime` w Microsoft.Data.Sqlite**: nie sprawdzałem dokładnego formatu. Zalecenie opiera się wyłącznie na spójności z istniejącym zapisem i odczytem w kodzie.
- **`FakeTimeProvider.AdjustTime` przy cofaniu czasu**: LSP potwierdza tylko, że metoda istnieje. Dokumentacja (Context7, DeepWiki dotnet/extensions) mówi, że zmienia bieżący czas bez wyzwalania timerów. Nie widziałem tam wprost informacji o cofaniu czasu.
- Nie uruchamiałem `./check.sh`, bo zmieniony został tylko plik planu.
