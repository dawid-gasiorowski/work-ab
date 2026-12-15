# REZ-101: mapa zależności zmiany początku tygodnia (v3)

Nowa reguła (z `.plans/REZ-101.md`): tydzień trwa od poniedziałku 06:00 czasu lokalnego biura (włącznie) do poniedziałku 06:00 w następnym tygodniu (wyłącznie). Granice liczy się osobno dla każdego biura. Rezerwacja należy do tygodnia według `starts_at_utc`. Liczone są tylko rezerwacje `confirmed`.

Metoda: każde repo przeanalizował osobny subagent (model haiku, tylko odczyt). Ich raporty zebrałem tutaj. Kluczowe twierdzenia sprawdziłem ręcznie w kodzie; oznaczenie [zweryfikowane] znaczy, że widziałem dany fragment sam. Nie czytaliśmy `.env`, `*.db`, `backup/` ani wcześniejszych wersji `REZ-101-impact*.md`. Nie uruchamialiśmy testów ani buildów. Kodu nie zmienialiśmy.

## Najważniejsze wnioski

1. Wszystkie trzy repo zakładają dziś, że tydzień zaczyna się w poniedziałek o 00:00 (północ lokalna albo UTC). Reguła 06:00 nie występuje w kodzie nigdzie.
2. `FinanceWeek` nie jest nowym helperem. To istniejąca zewnętrzna biblioteka binarna, której używa już trasa `GET /rooms/{id}/availability`. Zmiana jej zachowania dotknie trasy, której plan nie pozwala zmieniać.
3. `rezerwo-reports/definicje.md` i `raport_tygodniowy.py` liczą tydzień od poniedziałku 00:00. `tickets/REZ-100.md` wymaga, żeby licznik zgadzał się z raportem tygodniowym. Jeśli raport nie zmieni się razem z API, oba pokażą różne liczby.
4. W rezerwo-e2e przy nowym polu pęknie jeden test: `api-rooms.spec.ts`. Uruchamia się tylko wtedy, gdy ustawione jest `REZERWO_API_URL`.

---

## rezerwo-app

### Ustalenia

| Plik | Symbol | Skutek zmiany |
|---|---|---|
| `api/src/Rezerwo.Api/Rooms/RoomsController.cs:61-62` [zweryfikowane] | `Availability` → `FinanceWeek.LocalDay`, `FinanceWeek.FollowingMidnightUtc` | Okno dostępności korzysta z tej samej biblioteki. Zmiana semantyki `FinanceWeek` zmieni odpowiedź `/availability`, czego plan zabrania. |
| `api/src/Rezerwo.Api/Rezerwo.Api.csproj:8-10`, `api/lib/Rezerwo.Finance.Weeks.dll` | `FinanceWeek` | Biblioteka jest dostępna tylko jako DLL, bez źródeł, więc nie da się sprawdzić sygnatur. |
| `api/src/Rezerwo.Api/Rooms/RoomsController.cs:11-44` | `List` (`GET /rooms`) | Kontroler nie ma `TimeProvider`. SQL czyta `FROM rooms` bez JOIN do `offices`, więc nie zna strefy biura. Trzeba dodać zegar, strefę i zliczanie. |
| `RoomsController.cs:78-86` | `RoomRow` | Brak kolumny `time_zone`. Rekord i SQL wymagają rozszerzenia. |
| `RoomsController.cs:19, 25-43` | leniwy `Select` w `List` | Zapytanie per sala wewnątrz `Select` wykona się przy serializacji, już po zamknięciu połączenia `c`. Zliczanie trzeba zrobić przed zwróceniem wyniku. |
| `api/src/Rezerwo.Api/Rooms/RoomModels.cs:3-11` | `Room` | Rekord pozycyjny, używany tylko w `RoomsController.List`. Nowe pole zmienia konstruktor, ale inne trasy go nie używają. |
| `api/src/Rezerwo.Api/Rooms/OccupancyWindow.cs:5-12` [zweryfikowane] | `OccupancyWindow.ForOffice` | Druga, nieużywana definicja tygodnia: poniedziałek 00:00 lokalnie. Grozi duplikacją albo pomyłką przy ponownym użyciu. |
| `api/tests/Rezerwo.Api.Tests/OccupancyWindowTests.cs:9-17` | test `OccupancyWindow` | Sprawdza poniedziałek 00:00 w Warszawie (`2026-12-13T23:00:00Z`). Padnie, jeśli `ForOffice` zostanie dostosowane do 06:00. Trzeba zdecydować, co z tą klasą zrobić. |
| `api/src/Rezerwo.Api/Billing/BookingExportKey.cs:7-11` | klucz ISO week | Tydzień ISO liczony od północy, nieużywany. Eksporty są poza zakresem, ale definicja odbiega od nowej reguły. |
| `api/src/Rezerwo.Api/Maintenance/OccupancyCacheKey.cs:5-12` | bucket od `Epoch = 2025-01-06` | Liczony po dniach, bez godziny, nieużywany. |
| `web/apps/admin/components/occupancy-caption.ts:7-13` | poniedziałek w UTC (`getUTCDay`) | Nieużywany, niezgodny z regułą. UI jest poza zakresem. |
| `api/tests/Rezerwo.Api.Tests/ApiFactory.cs:16-18, 26-27` | `ApiFactory.Clock` (`FakeTimeProvider`, `2026-12-01T09:00:00Z`, wtorek) | Podstawa testów z planu. |
| `api/src/Rezerwo.Api/Infrastructure/SqliteExtensions.cs:13, 123-148` | seed | Seed liczy dane od `GetUtcNow()` w chwili startu hosta. Późniejsza zmiana `Clock` nie przegeneruje danych. 20 nadchodzących rezerwacji to dni 2-6 grudnia, godziny 09:00-16:00 UTC, sale 1-5. |
| `SqliteExtensions.cs:19-22, 46` | biura i sale | WAW `Europe/Warsaw` (sale 1-6, sala 6 nieaktywna), LIS `Europe/Lisbon` (sale 7-9). |
| `api/tests/Rezerwo.Api.Tests/HttpSmokeTests.cs:25-43` | test dostępności Lizbony | Sprawdza tylko status 200, więc nie wykryje zmiany okna `FinanceWeek`. |
| `web/packages/api-client/src/index.ts:48-52`, `index.test.ts:10-25` | `mapRoom` | Mapuje tylko znane pola. Nowe pole nie trafi do frontu, a test `toEqual` nie padnie. |
| `api/src/Rezerwo.Api/Billing/BillingService.cs:69-73, 96-102` | billing miesięczny UTC | Nie zależy od tygodnia. Bez wpływu. |

### Rozbieżności planu z kodem

- Plan mówi, że `FinanceWeek.LocalDay(now, zone)` „zwraca chwilę w UTC typu `DateTime`”. W `RoomsController.cs:61-62` wynik tej metody trafia jako `day` do `FollowingMidnightUtc(day, zone)`, czyli wygląda na dzień lokalny, a nie na chwilę w UTC. Krok 3 planu („bez dodatkowego przeliczania strefy”) może przez to dać złe granice.
- Plan traktuje `FinanceWeek` jak nowy element. W rzeczywistości to współdzielona zależność, z której korzysta już `/availability`.
- `Clock.AdjustTime`: subagent podał, że ta metoda nie istnieje. **To nieprawda.** Sprawdziłem pakiet `Microsoft.Extensions.TimeProvider.Testing` 9.10.0 (dokumentacja XML w lokalnym cache NuGet): ma `FakeTimeProvider.AdjustTime(DateTimeOffset)`, które według dokumentacji nie wpływa na timery. Cofnięcie zegara działa przez `AdjustTime`, a nie przez `SetUtcNow`, które przy cofnięciu rzuca wyjątek. Uwaga: seed nie przegeneruje się po zmianie zegara (patrz `SqliteExtensions.cs:13`).

### Przypuszczenia

- Sygnatury z DLL. Stringi w bibliotece (`DateOnly`, `DateTimeOffset`, `endExclusive`) sugerują, że `LocalDay` zwraca `DateOnly`, a `FollowingMidnightUtc` zwraca `DateTimeOffset`. Potwierdzenie wymaga dekompilacji.
- Przy domyślnym zegarze (`2026-12-01T09:00Z`) tydzień według planu to `2026-11-30T05:00Z`–`2026-12-07T05:00Z`. Wyliczone z seeda liczniki: sale 1-5 po 4, sale 7-9 po 0, sala 6 jest nieaktywna. Przesunięcie granicy z 00:00 na 06:00 nie zmienia tych liczb, bo wszystkie rezerwacje wypadają między 09:00 a 16:00 UTC. Testów nie uruchamialiśmy.
- Porównania `starts_at_utc` z granicami w SQLite są poprawne, jeśli każdy zapis używa tego samego formatu `DateTime` (Dapper/Microsoft.Data.Sqlite). Nie sprawdziliśmy typu kolumny w migracji.

---

## rezerwo-e2e

### Ustalenia

| Plik | Symbol | Skutek zmiany |
|---|---|---|
| `tests/api-rooms.spec.ts:13-22` [zweryfikowane] | test „GET /rooms zwraca uzgodniony zestaw pól sali” | Sprawdza ścisłą listę 7 kluczy (`toEqual`). Nowe pole `weekly_booking_count` sprawi, że test **padnie**. Trzeba dopisać klucz (po sortowaniu ląduje na końcu listy). Test nie sprawdza typu ani wartości. |
| `playwright.config.ts:23-25` | projekt `api` | Projekt powstaje tylko przy ustawionym `REZERWO_API_URL`. Domyślny przebieg nie uruchamia testu powyżej. |
| `playwright.config.ts:27-44`, `web/packages/api-client/src/index.ts:31, 76` | webServer, tryb mock | Domyślnie `apiMode = "mock"` i `getRooms()` zwraca `sampleRooms`. Testy `booking` i `admin` nie zależą od `/rooms`. |
| `tests/booking.spec.ts:17-25` | „completes the mock booking journey” | Używa `todayIso()`, czyli daty UTC z realnego zegara. Nie zależy od tygodnia. |
| `tests/admin-rooms.spec.ts:8-26` | „pokazuje sale biura i przełącza miasta” | Nie ma kolumn tygodniowych. Bez wpływu, dopóki UI się nie zmieni (UI jest poza zakresem). |
| `tests/fixtures/occupancy-response.ts:1-9` (nieużywany) | `bookings_in_week: 1` | Rezerwacje o `22:59:59Z` i `23:00:00Z` 13.12 leżą na starej granicy północy. Według nowej reguły oba wpadają do tygodnia 7.12 06:00–14.12 06:00 CET, więc wartość zmieniłaby się na 2. |
| `tests/support/booking-summary.ts:1-5` (nieużywany) | `ledgerBucket` | Tydzień od poniedziałku po dacie UTC, bez strefy i bez godziny. Niezgodny z regułą. |
| `tests/fixtures/admin-kpi.json:7` (nieużywany) | `nextGroupAt: "2027-01-04T00:00:00+01:00"` | Według nowej reguły powinno być 06:00 CET (`2027-01-04T05:00:00Z`). |
| `tests/fixtures/finance-csv.ts:1-11` (nieużywany) | dopasowanie po dacie | Bez granicy 06:00. Eksporty są poza zakresem. |
| `tests/fixtures/dashboard-calendar.ts`, `recurring-booking.ts` | `firstDayOfWeek: 1`, cykl WEEKLY | Nie dotyczą tygodnia finansowego. |
| `playwright.config.ts:8-45` | brak `timezoneId` i `clock` | Testy działają w strefie maszyny i na realnym czasie. Obecnie nie ma asercji tygodniowych, więc nie ma z tego powodu niestabilnych testów. |

Grep subagenta potwierdził, że żaden test nie importuje `tests/fixtures/*` ani `tests/support/*`.

### Luki

Żaden test e2e nie sprawdza wartości `weekly_booking_count`, granicy 06:00, Lizbony ani filtra `confirmed`.

### Przypuszczenia

- Repo nie ma konfiguracji CI, więc nie wiadomo, czy projekt `api` kiedykolwiek uruchamia się automatycznie.
- Skutek dla `occupancy-response.ts` (1 → 2) zakłada, że `occupancyAt` oznacza „teraz” serwera.
- Etykiety `2026-P52/P53/2027-P01` w `admin-kpi.json` wyglądają na numerację tygodni ISO. Nie sprawdziliśmy tego.

---

## rezerwo-reports

### Ustalenia

| Plik | Symbol | Skutek zmiany |
|---|---|---|
| `definicje.md:5-11` [zweryfikowane] | sekcje „Week”, „Bookings in a week” | Definiują tydzień od poniedziałku 00:00. Plik deklaruje, że inne systemy „should give the same results”. Według `tickets/REZ-100.md:34` licznik ma się zgadzać z raportem. Bez zmiany definicji API i raport rozjadą się w oknie pon. 00:00–06:00. |
| `definicje.md:23`, `README.md:14`, `raport_tygodniowy.py:72`, `tests/test_raport.py:91-98` | pole `bookings_in_week` | Ticket nazywa to pole `weekly_booking_count`. Niezgodność nazw do rozstrzygnięcia. Zmiana nazwy w raporcie złamie test JSON w `test_raport.py:91-98`. |
| `raport_tygodniowy.py:20-25` [zweryfikowane] | `_week_bounds` | Granice ustawione na `time.min` (00:00). Funkcja przyjmuje `date`, więc w poniedziałek między 00:00 a 06:00 lokalnie wybierze nowy tydzień, a powinna poprzedni. Potrzebna jest zmiana godziny i kotwicy. |
| `raport_tygodniowy.py:59-63` | `rows_for_report` | `now_utc.astimezone(zone).date()` gubi godzinę. Ten sam problem z kotwicą. |
| `raport_tygodniowy.py:88-93, 100`, `README.md:16` | `--tydzien` („dowolny dzień tygodnia”) | Data poniedziałku jest niejednoznaczna dla okna 00:00–06:00. Trzeba ustalić interpretację i zaktualizować README. |
| `raport_tygodniowy.py:37-48, 53, 57, 65-66` | filtry | `confirmed`, `starts_at_utc`, przedział półotwarty, tylko aktywne sale, zero dla sal bez rezerwacji: wszystko już zgodne z regułą. |
| `tests/test_raport.py:43-54` [zweryfikowane] | `test_report_shows_new_week_at_0030_on_monday_office_time` | Asercja `== 2` dla pon. 00:30 Warszawa. Według nowej reguły to wciąż poprzedni tydzień, więc wynik to 1 i test **padnie**. Nazwa testu też przestaje pasować. |
| `tests/test_raport.py:65-70` [zweryfikowane] | `test_boundary_and_dst_week_end_are_local_boundaries` (granica niedzieli) | Rezerwacja na pon. 00:00 (`2026-12-13T23:00Z`) wpada teraz do tygodnia 7.12. Wynik 2 zamiast 1, test **padnie**. |
| `tests/test_raport.py:72-75` [zweryfikowane] | ten sam test (DST, marzec) | Rezerwacja `2026-03-29T22:00Z` (pon. 00:00 CEST) wpada do tygodnia 23.03. Wynik 2 zamiast 1, test **padnie**. |
| `tests/test_raport.py:36-40, 57-62, 78-88` | anulowane, starts vs created, pusty raport | Zostają poprawne. |
| `sql/office_utilization.sql:1-8` | `date_trunc('week', … AT TIME ZONE …)` | Tydzień od północy. Składnia PostgreSQL, a tabela `booking_fact` nie istnieje w migracjach aplikacji. |
| `sql/manager_digest.sql:1-8` | `strftime('%w', :local_today)` | Kotwica po dniu, bez godziny. Tabela `room_occupancy_day` nie istnieje w aplikacji. |
| `sql/room_history.sql:1-6` | `strftime('%Y-P%W', …)` | Etykieta okresu po dniu, nie odda granicy 06:00. |
| `exports/finance_partition.py:4-9` | `partition_key` (`_EPOCH = 2025-01-06`) | Okresy 7-dniowe po dacie, bez strefy i godziny. Testy `tests/test_export_contract.py:6-8` się nie zmienią. Eksporty są poza zakresem. |
| `sql/data_freshness.sql`, `exports/rolling_activity.py` | okna kroczące 7 dni | Nie są tygodniem kalendarzowym. Bez wpływu. |

W rezerwo-reports nie ma konsumentów `GET /rooms`.

### Przypuszczenia

- Żaden loader w repo nie wczytuje plików `sql/*.sql`. Mogą to być nieużywane albo zewnętrzne definicje. Jeśli ktoś używa ich poza repo, staną się regresjami.
- Zachowanie `%W` w SQLite i brak `date_trunc` w SQLite subagent podał z pamięci, bez weryfikacji.
- Przejścia DST w Warszawie i Lizbonie nie wypadają w okolicy 06:00 lokalnie (wniosek z reguł DST, bez sprawdzenia w tzdata).

---

## Decyzje do podjęcia przed implementacją

1. Czy zmieniać `FinanceWeek`, które współdzieli `/availability`, czy liczyć granice 06:00 osobno dla `/rooms`?
2. Co zrobić z `OccupancyWindow` i jej testem: usunąć, dostosować, zostawić?
3. Czy `definicje.md` i `raport_tygodniowy.py` zmieniają się w REZ-101 (REZ-100 wymaga zgodności), czy w osobnym zadaniu?
4. Która nazwa pola obowiązuje: `weekly_booking_count` czy `bookings_in_week`?
5. Jak interpretować `--tydzien <poniedziałek>` w oknie 00:00–06:00?
