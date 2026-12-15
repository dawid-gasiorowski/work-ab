# REZ-101: Tygodniowa liczba rezerwacji sal (plan poprawiony, weryfikacja bez LSP)

Status: szkic poprawiony względem kodu C# i biblioteki `Rezerwo.Finance.Weeks`.
Źródła poprawek: kod w `api/src`, `api/tests`, dekompilacja `api/lib/Rezerwo.Finance.Weeks.dll`
(`ilspycmd`) oraz program testowy w katalogu tymczasowym. LSP nie był używany.

Ten plik łączy oba plany: `.plans/REZ-101.md` (część A) i `.plans/REZ-101-changes.md` (część B).
Pliki oryginalne nie zostały zmienione.

---

# Część A — plan (poprawiony `.plans/REZ-101.md`)

Zwracaj `weekly_booking_count` jako liczbę całkowitą dla każdej sali z `GET /rooms`.
Użyj typu `Room` dla tej trasy (`Room` jest używany tylko przez `RoomsController.List`).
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
(Tej reguły nie weryfikowałem ponownie — patrz „Czego nie potwierdziłem”.)

## Kroki implementacji

1. Pobierz bieżący czas: `var now = time.GetUtcNow();` (`TimeProvider` wstrzyknięty do `RoomsController`).
2. Dla każdego biura (`offices.time_zone`, np. `Europe/Warsaw`, `Europe/Lisbon`):
   1. `zone = TimeZoneInfo.FindSystemTimeZoneById(time_zone)`.
   2. `day = FinanceWeek.LocalDay(now, zone)` — zwraca **`DateOnly`**, lokalny dzień kalendarzowy biura (nie chwilę UTC).
   3. `(start, endExclusive) = FinanceWeek.Bounds(day, zone)` — zwraca **lokalne** `DateTime` (`Kind = Unspecified`): poniedziałek 06:00 i kolejny poniedziałek 06:00 czasu biura.
   4. Jeśli `now` jest wcześniej niż `start` po przeliczeniu na UTC (poniedziałek przed 06:00 lokalnie), użyj `Bounds(day.AddDays(-7), zone)` — to jeszcze poprzedni tydzień finansowy.
3. Przelicz **obie** granice na UTC osobno: `TimeZoneInfo.ConvertTimeToUtc(start, zone)` i `TimeZoneInfo.ConvertTimeToUtc(endExclusive, zone)`. Nie wyznaczaj końca jako `startUtc + 7 dni` (zmiana czasu w tygodniu).
4. Zlicz potwierdzone rezerwacje: `status='confirmed' AND starts_at_utc >= @start AND starts_at_utc < @end`, z parametrami typu `DateTime` UTC (jak `start = localStart.UtcDateTime` w `RoomsController.Availability`), a nie `DateTimeOffset`.
5. Zachowaj aktywne sale bez pasujących rezerwacji i zwróć dla nich zero (brak wiersza w liczniku → `0`).
6. Zmapuj wyniki na `Room` w `RoomsController.List`.

## Kryteria akceptacji

- Użyj `ApiFactory.Clock` i odizolowanych danych w SQLite (każdy `ApiFactory` ma własny plik bazy).
- Najpierw uruchom hosta (`CreateClient()` — wtedy działa seed z domyślnym zegarem `2026-12-01T09:00:00Z`), **dopiero potem** ustaw zegar przez `Clock.AdjustTime` na chwilę wcześniejszą niż domyślna, np. `2026-11-25T10:00:00Z` (tydzień 23–30 listopada, bez rezerwacji z seeda).
- Wstawiaj rezerwacje testowe bezpośrednio do bazy (np. przez `Db` z `app.Services`), bo granice tygodnia (06:00) są poza godzinami pracy biura 08:00–20:00 i `POST /bookings` je odrzuci.
- Sprawdź odpowiedź HTTP jako JSON (`JsonElement`), bez użycia nowego typu odpowiedzi C#.
- Sprawdź Warszawę i Lizbonę w chwili przypadającej między granicami ich tygodni.
- Dodaj rezerwacje na obu granicach tygodnia: w poniedziałek o 06:00 czasu lokalnego biura (początek) i w następny poniedziałek o 06:00 czasu lokalnego (koniec), przeliczone na UTC osobno dla Warszawy (`2026-11-23 05:00Z` / `2026-11-30 05:00Z`) i Lizbony (`2026-11-23 06:00Z` / `2026-11-30 06:00Z`).
- Rezerwacja potwierdzona na początku tygodnia jest uwzględniona, a na końcu nie.
- Rezerwacja, która tylko nachodzi na tydzień, bo zaczęła się przed nim, jest wyłączona z licznika.
- Rezerwacja anulowana nie jest uwzględniona. Sala bez pasujących rezerwacji nadal pojawia się na liście z licznikiem zero.
- Stały zegar daje osobne granice tygodnia dla Warszawy i Lizbony: rezerwacja o `2026-11-23 05:30Z` liczy się w sali warszawskiej, a w sali lizbońskiej nie.
- Zegar ustawiony na poniedziałek przed 06:00 czasu lokalnego (np. `2026-11-30T04:30:00Z` dla Warszawy) nadal liczy poprzedni tydzień.
- Nadal działają filtry `officeId` i `equipment`, drugi bez rozróżniania wielkości liter.
- Tylko `GET /rooms` zwraca nowe pole.
- Sprawdź dokładne identyfikatory sal i ich liczniki.

---

# Część B — lista zmian w plikach (poprawiony `.plans/REZ-101-changes.md`)

Ścieżki są podane względem katalogu głównego klonu warsztatowego.

## Zmień `repos/rezerwo-app/api/src/Rezerwo.Api/Rooms/RoomsController.cs`

- Dodaj `TimeProvider` do konstruktora podstawowego: `RoomsController(Db db, TimeProvider time)`.
- Rozszerz zapytanie w `List` o `JOIN offices o ON o.id=r.office_id` i kolumnę `o.time_zone`; dodaj `string time_zone` do rekordu `RoomRow` (obecnie go nie ma).
- Dla każdego biura: `FinanceWeek.LocalDay(now, zone)` → `DateOnly`; `FinanceWeek.Bounds(day, zone)` → lokalne granice; korekta o tydzień wstecz, gdy `now` < początek; przelicz obie granice przez `TimeZoneInfo.ConvertTimeToUtc(..., zone)`.
- Porównuj z `starts_at_utc` (`>= start`, `< end`, `status='confirmed'`), z parametrami `DateTime` UTC.
- Zaktualizuj istniejący typ odpowiedzi `Room` zwracany przez `List`; sale bez rezerwacji dostają `0`.
- Nie zmieniaj `Availability`.

## Zmień `repos/rezerwo-app/api/src/Rezerwo.Api/Rooms/RoomModels.cs`

Dodaj `int weekly_booking_count` do `Room`. Nie zmieniaj typów używanych przez pozostałe trasy (`Office`, `RoomRequest`).

## Dodaj `repos/rezerwo-app/api/tests/Rezerwo.Api.Tests/WeeklyRoomCountTests.cs`

Użyj `ApiFactory.Clock` (`AdjustTime` po uruchomieniu hosta) dla Warszawy i Lizbony. Wstaw rezerwacje bezpośrednio do SQLite. Sprawdź obie granice tygodnia, rezerwację zaczętą przed tygodniem, anulowane rezerwacje, różne granice dla obu biur, poniedziałek przed 06:00, liczniki zerowe i oba filtry sal.

---

# Poprawki i ich uzasadnienie

| # | Symbol | Było | Jest | Co w kodzie to uzasadnia |
|---|--------|------|------|--------------------------|
| 1 | `FinanceWeek.LocalDay` | „zwraca chwilę w UTC typu `DateTime`” | zwraca `DateOnly` (lokalny dzień) | Dekompilacja: `public static DateOnly LocalDay(DateTimeOffset instant, TimeZoneInfo zone) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, zone).DateTime);` |
| 2 | `FinanceWeek.Bounds` | w ogóle nie występował w planie; granice „wyznacz od niej” | użyj `Bounds(day, zone)` | Biblioteka ma `Bounds(DateOnly date, TimeZoneInfo zone)` → `(DateTime start, DateTime endExclusive)`: poniedziałek 06:00 i +7 dni. Dokładnie reguła z OpenWiki. |
| 3 | `FinanceWeek.Bounds` / `TimeZoneInfo.ConvertTimeToUtc` | „Użyj tych granic bez dodatkowego przeliczania strefy” | przelicz obie granice na UTC | `Bounds` zwraca `DateTime` z `Kind = Unspecified` (z `DateOnly.ToDateTime(new TimeOnly(6, 0))`), a parametr `zone` służy tylko do `ArgumentNullException.ThrowIfNull`. Sprawdzone: dla Warszawy i Lizbony wynik jest identyczny (`2026-11-23T06:00`). Bez przeliczenia granice byłyby błędne o 1–2 h i takie same dla obu biur. |
| 4 | `FinanceWeek.Bounds` | brak | korekta dla poniedziałku przed 06:00 | `Bounds` cofa do poniedziałku po samej dacie (`(0 - (date.DayOfWeek + 6)) % 7`). Sprawdzone: dla `2026-11-30T04:30Z` (Warszawa, pon. 05:30) `Bounds` daje start `2026-11-30 05:00Z`, czyli później niż `now`. |
| 5 | `RoomRow` | „pobierz strefę przez projekcję `RoomRow`” | dodaj `time_zone` i `JOIN offices` | `RoomRow` ma tylko `id, office_id, name, capacity, hourly_rate_minor, equipment, is_active`; zapytanie w `List` czyta tylko z `rooms`. Strefa jest w `offices.time_zone` (`001_init.up.sql`), tak jak w `Availability`. |
| 6 | `RoomsController` | „wstrzyknij `TimeProvider`” | doprecyzowanie: konstruktor podstawowy | Obecnie `RoomsController(Db db)`; `TimeProvider` jest zarejestrowany jako singleton w `Program.cs` i podmieniany na `FakeTimeProvider` w `ApiFactory`. |
| 7 | parametry SQL (`starts_at_utc`) | „porównaj bezpośrednio” | parametry `DateTime` UTC | `starts_at_utc` to `TEXT`. Sprawdzone: Microsoft.Data.Sqlite zapisuje `DateTime` jako `2026-11-23 05:00:00`, a `DateTimeOffset` jako `2026-11-23 05:00:00+00:00`. Przy porównaniu tekstów rezerwacja dokładnie na początku tygodnia nie spełniłaby `>=`. `Availability` też przekazuje `.UtcDateTime`. |
| 8 | `ApiFactory.Clock` / `SqliteExtensions.SeedAsync` | „ustaw zegar przez `AdjustTime` na wcześniejszą chwilę” | najpierw `CreateClient()`, potem `AdjustTime` | Seed działa przy starcie hosta (`Program.cs`) i używa `time.GetUtcNow()`; 20 „nadchodzących” rezerwacji ląduje w dniach `now+1…now+5`. Przy domyślnym zegarze (1.12) to tydzień 30.11–7.12, więc tydzień 23–30.11 jest wolny od rezerwacji z seeda. `AdjustTime` przed startem przesunęłoby seed do testowanego tygodnia. Sprawdzone: `FakeTimeProvider.AdjustTime` cofa zegar, a `SetUtcNow` wstecz rzuca `ArgumentOutOfRangeException`. |
| 9 | `BookingService` / złota reguła 3 | brak informacji, jak dodać rezerwacje | wstawianie bezpośrednio do SQLite | `BookingService` odrzuca rezerwacje poza `opens_at`–`closes_at` (08:00–20:00), a granice tygodnia są o 06:00. |
| 10 | `Room` | bez zmian merytorycznych | doprecyzowanie | `Room` jest tworzony tylko w `RoomsController.List`; `AdminRoomsController` zwraca `{ id }` lub `NoContent`, więc nowe pole nie zmieni odpowiedzi administracyjnych. |

# Czego nie potwierdziłem

- Treści reguły tygodnia w OpenWiki — zgodnie z `AGENTS.md` nie sprawdzałem jej z historii Git ani lokalnych kopii, a MCP OpenWiki nie był w tym zadaniu wywoływany. Przyjąłem regułę z pliku planu.
- Czy `SqliteDateTimeOffsetHandler` z `Db` (jego `SetValue` zamienia na `UtcDateTime`) działa też dla parametrów Dappera typu `DateTimeOffset`. Nie sprawdzałem tego; plan zaleca `DateTime`, które działa niezależnie od tego.
- Zachowania na tygodniach ze zmianą czasu (np. 26.10.2026) nie uruchamiałem. Wymóg osobnego przeliczenia obu granic wynika z logiki `ConvertTimeToUtc`, nie z testu.
- Nie budowałem ani nie uruchamiałem `./check.sh api` — zmieniłem tylko plan, a kod aplikacji pozostał bez zmian.
