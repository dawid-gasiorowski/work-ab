# REZ-101: mapa zależności zmiany początku tygodnia (v2c)

Zmiana: tydzień finansowy zaczyna się w poniedziałek o 06:00 czasu lokalnego biura (włącznie) i kończy w następny poniedziałek o 06:00 (wyłącznie). Granice liczy się osobno dla każdego biura. Wynik trafia do nowego pola `weekly_booking_count` w `GET /rooms` (`.plans/REZ-101.md`).

Metoda: każde repo przeanalizował osobny subagent, wyłącznie odczytem. Nikt nie uruchamiał testów ani nie zmieniał kodu. Kluczowe cytaty sprawdziłem wyrywkowo w kodzie: `RoomsController.cs:61-62`, `api-rooms.spec.ts:14`, `raport_tygodniowy.py:22,24`, `definicje.md:7,11,23`, `Program.cs:10` i `zlote-reguly.md:5`. Ustalenia dotyczące `Rezerwo.Finance.Weeks.dll` pochodzą z dekompilacji wykonanej przez subagenta i nie sprawdzałem ich ponownie. Ten dokument powstał bez zaglądania do `REZ-101-impact.md`.

## Podsumowanie

1. **Plan błędnie opisuje `FinanceWeek` (rezerwo-app).** `LocalDay` zwraca `DateOnly`, a nie chwilę w UTC. `Bounds` zwraca lokalny czas zegarowy z `Kind=Unspecified`. Kto zastosuje krok 3 planu („bez dodatkowego przeliczania strefy”), przesunie granice o offset biura. Do tego w poniedziałek między 00:00 a 05:59 wybrany zostanie przyszły tydzień zamiast bieżącego.
2. **API i raporty będą pokazywać różne liczby (rezerwo-reports).** `definicje.md` definiuje tydzień od poniedziałku 00:00 i wymaga, żeby wszystkie systemy dawały te same wyniki. Wymaga też, żeby pole nazywało się `bookings_in_week`, a plan używa `weekly_booking_count`.
3. **Kontrakt e2e się złamie, ale CI tego nie pokaże (rezerwo-e2e).** `api-rooms.spec.ts` porównuje dokładną listę kluczy sali. Projekt `api` uruchamia się tylko wtedy, gdy ustawiony jest `REZERWO_API_URL`, a CI tej zmiennej nie ustawia.
4. **Granica 06:00 zmienia głównie to, który tydzień jest „bieżący”, a nie zbiór liczonych rezerwacji.** Reguła godzin pracy (08:00–20:00) nie pozwala utworzyć przez API rezerwacji w poniedziałek o 00:00–06:00. Testy graniczne muszą więc wstawiać dane bezpośrednio do SQLite.

## Do decyzji

- Nazwa pola: `weekly_booking_count` (plan) czy `bookings_in_week` (`rezerwo-reports/definicje.md:23`).
- Czy dostosować raporty i `definicje.md` do reguły 06:00, czy świadomie zaakceptować różnicę.
- Autoryzacja: `tickets/REZ-100.md:52` ogranicza wgląd w liczniki do office managera biura i administratora, a `GET /rooms` nie ma `[Authorize]`.
- Czy `exports/finance_partition.py` (reports) ma działać według tego samego tygodnia finansowego.

---

## rezerwo-app

### Ustalenia

| Plik:linia | Symbol | Skutek zmiany |
|---|---|---|
| `api/lib/Rezerwo.Finance.Weeks.dll` (referencja: `api/src/Rezerwo.Api/Rezerwo.Api.csproj:8-10`) | `FinanceWeek.LocalDay` | Zwraca `DateOnly` (lokalną datę), a nie UTC `DateTime`, jak podaje krok 2 planu. Plan jest w tym miejscu nie do wykonania. |
| j.w. | `FinanceWeek.Bounds` | Zwraca poniedziałek 06:00 lokalnie z `Kind=Unspecified`, a `zone` służy tylko do sprawdzenia, czy nie jest null. Bez `TimeZoneInfo.ConvertTimeToUtc` porównanie ze `starts_at_utc` przesuwa się o 1–2 h w Warszawie i o 0–1 h w Lizbonie. |
| j.w. | `LocalDay` + `Bounds` | Gdy `now` przypada w poniedziałek o 00:00–05:59 lokalnie, `Bounds` zwraca start późniejszy niż `now`, czyli przyszły tydzień. Potrzebny krok: jeśli `now < start`, cofnij granice o 7 dni. Kryteria akceptacji tego nie sprawdzają. |
| `api/src/Rezerwo.Api/Rooms/RoomsController.cs:11` | konstruktor `RoomsController(Db db)` | Brak `TimeProvider`, trzeba go wstrzyknąć. Jest już zarejestrowany w `Program.cs:10`. |
| `RoomsController.cs:20-23`, `:78-86` | SQL listy sal, `RoomRow` | Brak `JOIN offices` i pola strefy czasowej. Trzeba je dodać, żeby wyznaczyć granice dla każdego biura. |
| `RoomsController.cs:31-34` | filtr `equipment` (`OrdinalIgnoreCase`, w pamięci) | Licznik trzeba dołączyć tak, żeby filtr biura (SQL) i filtr wyposażenia (pamięć) działały dalej. |
| `RoomsController.cs:61-62` | `Availability` (`LocalDay`, `FollowingMidnightUtc`) | Bez wpływu, bo liczy dobę. Potwierdza za to, że `LocalDay` zwraca datę. |
| `api/src/Rezerwo.Api/Rooms/RoomModels.cs:3-11` | `record Room` | Używa go tylko `List`, więc nowe pole nie zmieni innych tras. |
| `api/db/migrations/001_init.up.sql:5-6`; `Infrastructure/Db.cs:125-128`, `SqliteExtensions.cs:163-181`, `BookingService.cs:74-77` | `starts_at_utc TEXT` | Daty są zapisywane jako `yyyy-MM-dd HH:mm:ss.FFFFFFF`. Granice podane jako tekst ISO z `T…Z` zepsują porównanie leksykograficzne. Trzeba je przekazać jako `DateTime` UTC lub `DateTimeOffset`. |
| `context/foundation/zlote-reguly.md:5`; `BookingService.cs:40-44` | `outside_office_hours` | Nie da się utworzyć przez API rezerwacji na granicy (poniedziałek 06:00). Test musi wstawić ją bezpośrednio przez `Db` (`ApiFactory.cs:11`: pole `database` jest prywatne). |
| `api/src/Rezerwo.Api/Rooms/OccupancyWindow.cs:5-11` | `OccupancyWindow.ForOffice` | Tydzień od poniedziałku 00:00. Nieużywany w produkcji. Zmiana tej metody na 06:00 złamie test poniżej. |
| `api/tests/Rezerwo.Api.Tests/OccupancyWindowTests.cs:10-16` | `Office_local_midnight_rotates_the_bucket` | Utrwala granicę o północy. Nie ruszać `OccupancyWindow`, tydzień finansowy liczyć osobno. |
| `api/src/Rezerwo.Api/Maintenance/OccupancyCacheKey.cs:5-11` | `OccupancyCacheKey.ForOffice` | Koszyk od poniedziałku z daty. Nieużywany, ale po podpięciu dałby wyniki różne od API. |
| `api/src/Rezerwo.Api/Billing/BookingExportKey.cs:9-10` | `BookingExportKey.Build` (`ISOWeek`) | Tydzień ISO od 00:00. Nieużywany, ale po podpięciu dałby wyniki różne od API. |
| `web/apps/admin/components/occupancy-caption.ts:7-12` | `occupancyCaption` | Zakres poniedziałek–niedziela z daty. Nieimportowany, a UI jest poza zakresem. |
| `api/tests/Rezerwo.Api.Tests/ApiFactory.cs:16-18` | `ApiFactory.Clock` (`2026-12-01T09:00:00Z`) | Granice wg nowej reguły: Warszawa `2026-11-30T05:00Z`–`2026-12-07T05:00Z`, Lizbona `2026-11-30T06:00Z`–`2026-12-07T06:00Z`. |
| `Infrastructure/SqliteExtensions.cs:13`, `:122-148` | `SeedAsync` (nadchodzące) | 20 rezerwacji na sale 1–5 (Warszawa), po 4 na salę, wszystkie w bieżącym tygodniu. Wynik jest identyczny dla granic 00:00 i 06:00. Dokładne liczniki w testach muszą je uwzględniać. |
| `SqliteExtensions.cs:68-121` | `SeedAsync` (historyczne) | 56 + 4 rezerwacji od początku poprzedniego miesiąca. Wejdą do liczników, jeśli zegar testu wskaże tamten okres. |
| `Program.cs:30-35`, `ApiFactory.cs:16` | seed przy starcie hosta | `Clock.AdjustTime` wywołane przed `CreateClient()` przesuwa też seed. Wywołane po nim zostawia seed z 2026-12-01. |
| `FakeTimeProvider` 9.10.0 | `AdjustTime` vs `SetUtcNow` | `SetUtcNow` nie pozwala cofnąć zegara. Kryterium planu słusznie wymaga `AdjustTime`. |
| `api/tests/Rezerwo.Api.Tests/HttpSmokeTests.cs:16-21`, `:36-37` | smoke `GET /rooms`, `?officeId=2` | Wywołają nowy kod: błąd w nim da 500 i czerwony test. Nowe pole w JSON ich nie łamie. |
| `web/packages/api-client/src/index.ts:51-52`, `index.test.ts:10-21` | `mapRoom` | Jawnie mapuje pola, więc `weekly_booking_count` zostanie pominięte. Test się nie zmienia. |
| `tickets/REZ-100.md:52` | reguła 9 (widoczność liczników) | `GET /rooms` jest bez `[Authorize]`, a smoke test wywołuje go jako pracownik. Rozbieżność z epikiem. |
| `context/foundation/*.md` | — | Brak definicji tygodnia finansowego. Reguła 06:00 jest zapisana tylko w planie. |

Bez wpływu: `Bookings/RecurrenceSlot.cs`, `Maintenance/AuditRetention.cs`, `MaintenanceService.cs`, `Billing/BillingService.cs` (miesiąc UTC), `AdminRoomsController.cs`, `OfficesController.cs`, `PricingTests`, `BusinessRulesTests`, `MaintenanceTests`, `web/packages/date-utils`, `AdminPage.tsx`, `BookingPage.tsx`, migracje `002_billing.*`.

### Przypuszczenia

- Test z grudniowym zegarem wykryje brak przeliczenia na UTC tylko dla Warszawy, bo Lizbona ma wtedy offset 0. Lepiej dodać przypadek letni albo zegar w oknie `2026-12-07T05:00Z`–`06:00Z` (Warszawa jest już w nowym tygodniu, Lizbona jeszcze nie). Nie uruchamiano.
- `ConvertTimeToUtc` dla poniedziałku 06:00 nie trafi w lukę ani nakładkę DST, bo zmiany czasu w UE są w niedzielę o 01:00 UTC. Oparte na regułach UE, nie na danych stref w środowisku.
- `WebApplicationFactory` startuje hosta leniwie, więc kolejność `AdjustTime`/`CreateClient` decyduje o seedzie. Dokumentacji nie sprawdzano.
- `BookingService.cs:30-37` (`minimum_notice` liczony w strefie Warszawy) to istniejący błąd. Utrudnia tworzenie danych dla Lizbony przez API, ale nie dotyczy licznika.
- `check.sh` uruchomi `OccupancyWindowTests`, więc ewentualna zmiana `OccupancyWindow` od razu wyjdzie na jaw. Nie uruchamiano.

---

## rezerwo-e2e

### Ustalenia

| Plik:linia | Symbol | Skutek zmiany |
|---|---|---|
| `tests/api-rooms.spec.ts:13-23` | test „GET /rooms zwraca uzgodniony zestaw pól sali” | Sprawdza dokładną listę kluczy, więc nowe pole złamie test. Trzeba dopisać `"weekly_booking_count"` (na końcu po sortowaniu). Wartości licznika test nie sprawdza. |
| `playwright.config.ts:6`, `:23-25`; `/Users/dawid.gasiorowski/source/work-ab/.github/workflows/rooms-ci.yml:42-49` | projekt `api` (`REZERWO_API_URL`) | CI nie ustawia `REZERWO_API_URL`, więc projekt znika i CI pozostaje zielone mimo złamanego kontraktu. Błąd wyjdzie tylko przy ręcznym uruchomieniu (`README.md:46-48`). |
| `tests/fixtures/occupancy-response.ts:1-10` | `occupancyAt`, `occupancyResponse` | Zakłada granicę o północy (`2026-12-13T23:00Z` = poniedziałek 00:00 w Warszawie). Według nowej reguły obie rezerwacje należą do tego samego tygodnia, więc oczekiwana wartość zmienia się z 1 na 2. Używa nazwy `bookings_in_week`. Nieimportowany. |
| `tests/fixtures/admin-kpi.json:2-7` | `nextGroupAt` | `2027-01-04T00:00:00+01:00`, a według nowej reguły powinno być `06:00`. `selectedGroup` dla zegara 1.01 10:00 się nie zmienia. Nieużywany. |
| `tests/support/booking-summary.ts:1-6` | `ledgerBucket` | Przypisuje samą datę do poniedziałku, bez godziny i strefy, więc granicy 06:00 nie da się w nim wyrazić. Nieimportowany. |
| `playwright.config.ts`, `rooms-ci.yml` | brak `TZ`/`timezoneId`/`page.clock` | Testy UI nie zależą od bieżącego czasu, więc zmiana granicy na nie nie wpływa. |

Bez wpływu: `tests/booking.spec.ts`, `fixtures/dashboard-calendar.ts`, `fixtures/finance-csv.ts`, `fixtures/recurring-booking.ts`, `package.json`, `README.md`, `AGENTS.md`. W repo nie ma seedów bazy ani snapshotów.

### Przypuszczenia

- `tests/admin-rooms.spec.ts:11-17` sprawdza dokładne nagłówki tabeli. Złamie się, jeśli ktoś wbrew planowi doda kolumnę licznika w UI.
- Testy UI korzystają z danych przykładowych frontendu. Zakładam, że REZ-101 ich nie zmienia (nie czytano).
- Podpięcie `occupancy-response.ts`, `admin-kpi.json` lub `ledgerBucket` do nowych testów licznika utrwaliłoby granicę o północy.

---

## rezerwo-reports

### Ustalenia

| Plik:linia | Symbol | Skutek zmiany |
|---|---|---|
| `definicje.md:3`, `:7`, `:11` | „Week”, „Bookings in a week” | Tydzień jest zdefiniowany od poniedziałku 00:00 do końca niedzieli w strefie biura, a dokument wymaga tych samych wyników w innych systemach. Prosta sprzeczność z regułą 06:00. |
| `definicje.md:23` | nazwa pola | Wymaga `bookings_in_week` w API. Plan używa `weekly_booking_count`. |
| `raport_tygodniowy.py:20-25` | `_week_bounds` | Granice `time.min`, czyli poniedziałek 00:00 lokalnie. Reszta (strefa biura, `[start, end)`, `confirmed`, `starts_at_utc`) jest zgodna z API, różni się tylko godzina. |
| `raport_tygodniowy.py:59-64`, `:87-93` | `rows_for_report`, `--tydzien` | Tydzień jest wybierany po dacie lokalnej. W poniedziałek o 00:00–06:00 raport pokazuje już nowy tydzień, a API jeszcze stary. Przy granicy 06:00 sama data nie wystarcza, bo poniedziałek należy do dwóch tygodni. |
| `tests/test_raport.py:43-54` | `test_report_shows_new_week_at_0030_on_monday_office_time` | Utrwala start tygodnia o 00:00. Przy zmianie raportu trzeba go świadomie zmienić razem z definicją. |
| `tests/test_raport.py:65-75` | `test_boundary_and_dst_week_end_are_local_boundaries` | Golden case dla północy, z wariantem DST. Przy regule 06:00 trzeba przeliczyć chwile UTC (05:00Z zimą, 04:00Z latem dla Warszawy). |
| `sql/manager_digest.sql:2-7` | manager digest | Tydzień od poniedziałku na poziomie daty z `room_occupancy_day`. Przy dziennej granulacji reguły 06:00 nie da się wyrazić. |
| `sql/room_history.sql:3` | `strftime('%Y-P%W', …)` | Tydzień od północy, z okresem „00” przed pierwszym poniedziałkiem roku. Też bez danych godzinowych. |
| `sql/office_utilization.sql:3` | `date_trunc('week', … AT TIME ZONE …)` | Tydzień ISO od 00:00. Składnia nie pasuje do SQLite, którego według `AGENTS.md:3` używają raporty. |
| `exports/finance_partition.py:4-9`; `tests/test_export_contract.py:6-8` | `partition_key`, `test_first_batch_after_holiday_rotates_partition` | Okresy od poniedziałku po samej dacie (`_EPOCH = 2025-01-06`), bez godziny i strefy. |
| `tests/test_raport.py:17` | seed `offices` | Tylko Warszawa. Brak przypadku dla Lizbony. |
| cały repo | — | Brak wywołań `GET /rooms` i `weekly_booking_count`. Zmiana API nie łamie technicznie niczego w tym repo. |

Bez wpływu: `exports/rolling_activity.py:4-5` i `sql/data_freshness.sql:3` (okna kroczące 7 dni), testy z `tests/test_raport.py:36`, `:57`, `:78`, `:91` (rezerwacje w środku tygodnia; `:91` zależy od nazwy `bookings_in_week`). `README.md:16` opisuje wybór tygodnia po dacie lokalnej, więc przy zmianie raportu wymaga aktualizacji.

### Przypuszczenia

- Nic w repo nie uruchamia `manager_digest.sql`, `room_history.sql` ani `office_utilization.sql`, a ich tabel (`room_occupancy_day`, `booking_fact`) nie ma w schemacie testów. To prawdopodobnie hurtownia lub widoki poza repo, więc realny wpływ jest nieustalony.
- Nazwa `finance_partition.py` sugeruje tydzień finansowy. Jeśli to ten sam tydzień, rezerwacje z poniedziałkowego poranka trafią do złej partycji. Nie potwierdzono.
- Kierownik biura w poniedziałek rano zobaczy w raporcie inne liczby niż w aplikacji. To wniosek z logiki, bez testu end-to-end.
- Logika strefy działa dla dowolnej strefy, ale dla `Europe/Lisbon` nie jest przetestowana.

---

## Mapa zależności między repo

```
OpenWiki finance-week (pon 06:00 lokalnie)
        │
        ▼
rezerwo-app: RoomsController.List ──► FinanceWeek.LocalDay/Bounds (DateOnly / lokalny czas!)
        │            └─► starts_at_utc (TEXT, format SQLite)
        │
        ├─► GET /rooms.weekly_booking_count
        │        └─► rezerwo-e2e: api-rooms.spec.ts (lista kluczy; tylko z REZERWO_API_URL)
        │
        └─ ta sama metryka, inna definicja ─► rezerwo-reports: definicje.md (pon 00:00, bookings_in_week)
                                                ├─ raport_tygodniowy.py (_week_bounds, rows_for_report)
                                                ├─ sql/* (granulacja dzienna)
                                                └─ exports/finance_partition.py (?)
```
