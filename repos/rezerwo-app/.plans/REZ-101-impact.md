# REZ-101: mapa wpływu zmiany początku tygodnia

Status: analiza bez zmian w kodzie. Testy nie były uruchamiane (`./check.sh` nie był wywołany).

## Co się zmienia

| | Dziś w kodzie i definicjach | Plan `.plans/REZ-101.md` |
|---|---|---|
| Początek tygodnia | poniedziałek 00:00 czasu lokalnego biura | poniedziałek 06:00 czasu lokalnego biura |
| Koniec (wyłączny) | następny poniedziałek 00:00 | następny poniedziałek 06:00 |
| Nazwa pola z licznikiem | `bookings_in_week` (`rezerwo-reports/definicje.md`) | `weekly_booking_count` |

Plan jako źródło reguły 06:00 podaje OpenWiki (`openwiki/week-policy.md`, sekcja `finance-week`). Nie weryfikowałem tego źródła. Zgodnie z `AGENTS.md` polityka tygodnia pochodzi wyłącznie z OpenWiki MCP.

## Najważniejsze wnioski

1. **Plan błędnie opisuje bibliotekę `FinanceWeek`.** `LocalDay` zwraca `DateOnly` (lokalną datę), a nie chwilę UTC. `Bounds` zwraca lokalny `DateTime` bez przeliczenia na UTC. Kroki 2–3 planu dają więc granice przesunięte o offset strefy.
2. **Test kontraktu w `rezerwo-e2e` wykryje nowe pole.** `tests/api-rooms.spec.ts` sprawdza dokładny zestaw kluczy `GET /rooms`. Po dodaniu pola ten test przestanie przechodzić w projekcie `api`.
3. **Dokumenty są ze sobą sprzeczne.** `rezerwo-reports/definicje.md` (00:00, `bookings_in_week`, „inne systemy powinny dawać te same wyniki”) i REZ-100 Story 1 („licznik i raport tygodniowy pokazują tę samą liczbę”) przeczą planowi (06:00, `weekly_booking_count`).
4. **Przy poprawnych danych liczniki się nie różnią.** Reguła 3 (godziny pracy 08:00–20:00) jest egzekwowana w `BookingService`, więc rezerwacja utworzona przez API nie zaczyna się między 00:00 a 06:00. Obie definicje różnią się w praktyce wyborem „bieżącego tygodnia” w poniedziałek między 00:00 a 06:00 czasu lokalnego. W tym oknie licznik z API pokaże poprzedni tydzień, a raport już nowy.
5. **`GET /rooms` nie wymaga autoryzacji**, a korzysta z niej aplikacja pracownika. Nowy licznik zobaczą pracownicy i klienci anonimowi, co narusza regułę 9 z REZ-100. Plan tego nie rozstrzyga.

---

## rezerwo-app

### Ustalenia (potwierdzone w kodzie)

| Plik | Symbol | Skutek zmiany |
|---|---|---|
| `api/lib/Rezerwo.Finance.Weeks.dll` (zdekompilowany `ilspycmd`) | `FinanceWeek.LocalDay(DateTimeOffset, TimeZoneInfo)` | Zwraca `DateOnly`, czyli lokalną datę. Plan (krok 2) i `REZ-101-changes.md` opisują ją jako „chwilę w UTC typu `DateTime`”. Kod napisany dosłownie według planu się nie skompiluje albo użyje złego typu. |
| j.w. | `FinanceWeek.Bounds(DateOnly, TimeZoneInfo)` | Zwraca `(start, endExclusive)` jako lokalne `DateTime` (poniedziałek 06:00 i +7 dni). Parametr `zone` jest tylko sprawdzany pod kątem `null` i nie służy do przeliczenia. Krok 3 planu („bez dodatkowego przeliczania strefy”) przesuwa granice o offset strefy: Warszawa +1 h zimą i +2 h latem, Lizbona 0 h zimą i +1 h latem. Trzeba przeliczyć `start` i `endExclusive` osobno przez `TimeZoneInfo.ConvertTimeToUtc(…, zone)`. |
| j.w. | `FinanceWeek.Bounds` | Przyjmuje tylko datę, bez godziny. Gdy `now` przypada w poniedziałek między 00:00 a 05:59 czasu lokalnego, `LocalDay` zwraca ten poniedziałek, a `Bounds` tydzień zaczynający się o 06:00 tego dnia, czyli w przyszłości. Bez korekty (np. `Bounds(day.AddDays(-7))`, gdy `now < start`) licznik pokaże następny tydzień. Plan i kryteria akceptacji nie obejmują tego okna. |
| `api/src/Rezerwo.Api/Rooms/RoomsController.cs:11` | konstruktor `RoomsController(Db db)` | Nie ma `TimeProvider`, więc trzeba go wstrzyknąć. Jest zarejestrowany jako singleton w `Program.cs:10`. |
| `RoomsController.cs:13-44` | `RoomsController.List` | Zapytanie nie łączy tabeli `offices`, więc nie ma `time_zone`. Trzeba rozszerzyć SQL i zliczyć rezerwacje (`status='confirmed'`, `starts_at_utc` w `[start, end)`). Filtr `equipment` działa w pamięci po zapytaniu (`StringComparer.OrdinalIgnoreCase`) i musi pozostać po zliczeniu. |
| `RoomsController.cs:78-86` | `file sealed record RoomRow` | Brakuje kolumny strefy czasowej. To typ lokalny dla pliku, więc zmiana nie wpływa na nic poza tym plikiem. |
| `api/src/Rezerwo.Api/Rooms/RoomModels.cs:3-11` | `Room` | Typ używany tylko przez `List` (grep w `api/src`). Dodanie pola nie zmienia innych tras. |
| `RoomsController.cs:46-75` | `RoomsController.Availability` | Używa `LocalDay` i `FollowingMidnightUtc`, czyli granic doby o północy, a nie tygodnia. Pozostaje bez zmian, jeśli nikt jej nie ruszy. |
| `api/src/Rezerwo.Api/Rooms/OccupancyWindow.cs` | `OccupancyWindow.ForOffice` | Tydzień od poniedziałku 00:00 czasu lokalnego. Nie jest używany w kodzie produkcyjnym, tylko w `tests/…/OccupancyWindowTests.cs:10-17`, który sprawdza granicę `2026-12-13T23:00:00Z` (poniedziałek 00:00 w Warszawie). Po ujednoliceniu na 06:00 ten test przestanie przechodzić. Dziś w API istnieją dwie definicje tygodnia. |
| `api/src/Rezerwo.Api/Maintenance/OccupancyCacheKey.cs` | `OccupancyCacheKey.ForOffice` | Kubełki 7-dniowe po dacie od epoki 2025-01-06 (poniedziałek), bez godziny. Nigdzie nieużywany. |
| `api/src/Rezerwo.Api/Billing/BookingExportKey.cs` | `BookingExportKey.Build` | Tydzień ISO po lokalnej dacie, czyli od północy. Nigdzie nieużywany. Billing grupuje po miesiącu (`BillingService.cs:72,102`). |
| `api/src/Rezerwo.Api/Bookings/RecurrenceSlot.cs` | `NextWeeklyOccurrence` | +7 dni, niezależne od początku tygodnia. Zmiana go nie dotyczy. |
| `api/src/Rezerwo.Api/Bookings/BookingService.cs:41-42,119-120` | walidacja `opens_at` / `closes_at` | Godziny pracy są egzekwowane przy tworzeniu i edycji. Seed ustawia oba biura na 08:00–20:00. Rezerwacja z API nie zacznie się przed 06:00, więc granica 06:00 i granica 00:00 przypisują ją do tego samego tygodnia. |
| `api/tests/Rezerwo.Api.Tests/ApiFactory.cs:16-18` | `ApiFactory.Clock` | Domyślnie `2026-12-01T09:00:00Z` (wtorek). |
| `api/src/Rezerwo.Api/Infrastructure/SqliteExtensions.cs:8-148` + `Program.cs:29-35` | `SeedAsync` | Seed jest liczony od zegara w chwili startu aplikacji. Przy domyślnym zegarze tworzy 20 potwierdzonych rezerwacji od 2 do 6 grudnia, o 09:00, 11:00, 13:00 i 15:00 UTC, po 4 na sale 1–5 (Warszawa), oraz historyczne rezerwacje z 1–14 listopada. W tygodniu 30.11 06:00 – 07.12 06:00 sale 1–5 mają więc po 4 rezerwacje, a sale Lizbony (7–9) mają 0. Przy granicy 00:00 wynik jest taki sam. Nowy test musi uwzględnić te rezerwacje w „dokładnych licznikach”. |
| `api/tests/Rezerwo.Api.Tests/HttpSmokeTests.cs:12-43` | `Seeded_http_endpoints_…`, `Lisbon_room_availability_…` | Czytają `/rooms` jako `JsonElement`, więc nowe pole ich nie zepsuje. Smoke test zawiedzie, jeśli `List` zacznie zwracać 500, np. przy błędnej strefie. |
| `api/src/Rezerwo.Api/Infrastructure/DevAuth/DevAuthenticationExtensions.cs:20` + `RoomsController.cs:10` | `AddAuthorization()` bez polityki domyślnej, brak `[Authorize]` | `GET /rooms` jest dostępne bez logowania. Licznik trafi do pracowników i klientów anonimowych. To jest sprzeczne z regułą 9 w `tickets/REZ-100.md`. |
| `web/packages/api-client/src/index.ts:48-53` | `ApiRoom`, `mapRoom` | Mapowanie pomija nieznane pola, więc UI (booking i admin) nie zmieni zachowania. `index.test.ts` też nie. |
| `web/apps/booking/components/BookingPage.tsx:50`, `web/apps/admin/components/AdminPage.tsx:20` | wywołania `getRooms()` | Obie aplikacje pobierają `/rooms`. Pole przyjdzie w odpowiedzi, ale nie zostanie wyświetlone. |
| `web/apps/admin/components/occupancy-caption.ts` | `occupancyCaption` | Podpis zakresu „pon.–niedz.” liczony po dacie. Nigdzie nieużywany. |

### Przypuszczenia (do weryfikacji)

| Plik | Symbol | Możliwy skutek | Jak sprawdzić |
|---|---|---|---|
| `RoomsController.cs` (nowy kod) | porównanie `starts_at_utc` z parametrem | `starts_at_utc` jest kolumną `TEXT`, a porównanie jest tekstowe. Jeśli test wstawi rezerwacje jako `"…T…Z"`, a parametr pójdzie jako `DateTime` w innym formacie tekstowym, granice mogą się rozjechać. Raport w `rezerwo-reports/raport_tygodniowy.py:12-17` celowo akceptuje oba formaty, co sugeruje, że w bazie występują oba. Nie sprawdziłem formatu, w jakim Microsoft.Data.Sqlite zapisuje `DateTime`, bo Context7 nie zwrócił tej biblioteki. | Test z rezerwacją na granicy wstawioną tak samo jak w seedzie i drugą wstawioną surowym ISO. |
| `ApiFactory.cs` + `Program.cs:29-35` | `Clock.AdjustTime` przed albo po `CreateClient()` | Kryterium „ustaw zegar wcześniej niż domyślna data”: jeśli zegar zostanie przestawiony przed pierwszym `CreateClient()`, seed przesunie się razem z nim. Jeśli po, seed zostanie na 2–6 grudnia. Zakładam, że `WebApplicationFactory` uruchamia host leniwie przy pierwszym `CreateClient()`. Nie potwierdziłem tego w dokumentacji ani nie sprawdziłem, czy `AdjustTime` pozwala cofać czas. | Krótki test z odczytem seedu po obu kolejnościach. |
| `RoomsController.cs` (nowy kod) | wyliczenie `end` | Jeśli koniec zostanie policzony jako `startUtc.AddDays(7)` zamiast przez przeliczenie lokalnego `endExclusive`, w tygodniach zmiany czasu (ostatnia niedziela marca i października, w Warszawie i Lizbonie) koniec przesunie się o 1 h. | Test z zegarem w tygodniu zmiany czasu. |
| nowy `WeeklyRoomCountTests.cs` | test Lizbony w grudniu | Zimą Lizbona ma offset 0, więc błąd z kroku 3 (brak przeliczenia na UTC) nie ujawni się dla Lizbony. Wykryje go tylko Warszawa. Zgodnie z kryteriami akceptacji test obejmuje obie strefy, więc błąd zostanie złapany, ale tylko przez asercje dla Warszawy. | Rozważyć dodatkowy przypadek letni. |
| biura z `opens_at` < 06:00 | `offices.opens_at` | Wniosek 4 zakłada godziny otwarcia ≥ 06:00. Nie sprawdziłem, czy istnieje ścieżka zmiany `opens_at`. Seed i migracje jej nie pokazują. | Przegląd `OfficesController` i `AdminRoomsController`. |

---

## rezerwo-e2e

### Ustalenia

| Plik | Symbol | Skutek zmiany |
|---|---|---|
| `tests/api-rooms.spec.ts` | test „GET /rooms zwraca uzgodniony zestaw pól sali” | Sprawdza **dokładnie** 7 kluczy (`capacity`, `equipment`, `hourly_rate_minor`, `id`, `is_active`, `name`, `office_id`). Nowe pole (`weekly_booking_count` albo `bookings_in_week`) spowoduje błąd testu. Test uruchamia się tylko przy ustawionym `REZERWO_API_URL` (`playwright.config.ts:22-24`), więc domyślne `npm test` tego nie pokaże. Zmiana kontraktu wymaga zmiany tego testu w tym samym zakresie prac. To jest uzasadniona zmiana kontraktu, a nie ukrywanie regresji. |
| `tests/admin-rooms.spec.ts`, `tests/booking.spec.ts` | testy UI | Działają na danych przykładowych (`apiMode` = `mock`), a `mapRoom` pomija nowe pole. Brak wpływu. |
| `tests/fixtures/occupancy-response.ts` | `occupancyAt`, `occupancyResponse` | Zakłada granicę o północy: `2026-12-13T23:00:00Z` (pon. 00:00 Warszawa) otwiera nowy tydzień i `bookings_in_week: 1`. Według reguły 06:00 obie rezerwacje źródłowe należą do tego samego tygodnia (07.12 06:00 – 14.12 06:00). Fixture nie jest importowany przez żaden test, więc dziś nic się nie zepsuje. Zapisuje jednak kontrakt „północ + `bookings_in_week`”. |
| `tests/fixtures/admin-kpi.json` | `nextGroupAt` | `2027-01-04T00:00:00+01:00`, czyli granica tygodnia o północy, z grupami ISO (`2026-P53`). Przy regule 06:00 byłoby to 06:00. Fixture nie jest używany. |
| `tests/fixtures/finance-csv.ts` | `financeCsv` | Tydzień oznaczony datą poniedziałku (`requestedDate` 2026-12-10 → `2026-12-07`). Etykieta pozostaje zgodna z obiema regułami. Fixture nie jest używany. |
| `tests/fixtures/dashboard-calendar.ts` | `firstDayOfWeek: 1` | Określa tylko dzień tygodnia, bez godziny. Brak wpływu. Fixture nie jest używany. |
| `tests/support/booking-summary.ts` | `ledgerBucket` | Wyznacza poniedziałek po dacie. Brak wpływu. Funkcja nie jest używana. |
| `tests/fixtures/recurring-booking.ts` | `weeklySeries` | Seria co 7 dni. Brak wpływu. |

### Przypuszczenia

- Nieużywane fixture'y (`occupancy-response.ts`, `admin-kpi.json`) wyglądają na przygotowanie pod przyszłe testy panelu managera (REZ-100 Story 1, „później”). Jeśli zostaną podłączone, będą oczekiwać granicy o północy i nazwy `bookings_in_week`. Przy regule 06:00 dadzą rozbieżności w poniedziałek między 00:00 a 06:00.

---

## rezerwo-reports

### Ustalenia

| Plik | Symbol | Skutek zmiany |
|---|---|---|
| `definicje.md` | sekcje „Week”, „Bookings in a week”, „Field name in other systems” | Tydzień od poniedziałku 00:00 do końca niedzieli. Pole w API i eksportach ma się nazywać `bookings_in_week`, a inne systemy mają dawać te same wyniki. Plan REZ-101 jest z tym sprzeczny w obu punktach. `tickets/REZ-100.md` (Story 1) zapowiada zgodność licznika z raportem. |
| `raport_tygodniowy.py:20-25` | `_week_bounds` | Granice od północy (`time.min`). Jeśli raport nie zostanie zmieniony, różnica wobec API wystąpi w praktyce tylko przy wyborze „bieżącego tygodnia” w poniedziałek między 00:00 a 06:00 (zob. wniosek 4) albo dla danych spoza godzin pracy. |
| `raport_tygodniowy.py:59-64` | `rows_for_report` (domyślne `local_day`) | Bieżący tydzień wyznacza po lokalnej dacie. Po przejściu na 06:00 ma ten sam problem co `FinanceWeek.Bounds`: poniedziałek przed 06:00 należy do poprzedniego tygodnia. |
| `raport_tygodniowy.py:87-93` | argument `--tydzien` | „Dowolny dzień tygodnia” jako data. Przy regule 06:00 poniedziałek należy do dwóch tygodni, więc sama data jest niejednoznaczna. |
| `tests/test_raport.py:43-54` | `test_report_shows_new_week_at_0030_on_monday_office_time` | Po przejściu raportu na 06:00 test przestanie przechodzić. O 00:30 w poniedziałek nadal trwa stary tydzień, więc licznik zostanie na 1, a test oczekuje 2. |
| `tests/test_raport.py:65-75` | `test_boundary_and_dst_week_end_are_local_boundaries` | Po przejściu na 06:00 test przestanie przechodzić. Rezerwacje `2026-12-13T22:59:59Z` i `23:00:00Z` należą wtedy do tego samego tygodnia (wynik 2 zamiast 1). To samo dotyczy pary z 29 marca (zmiana czasu). |
| `tests/test_raport.py:36-40, 57-62, 78-98` | pozostałe testy | Rezerwacje o 09:00 UTC w środku tygodnia albo w poniedziałek po 06:00 lokalnie dają ten sam wynik przy obu regułach. Brak wpływu. |
| `exports/finance_partition.py` + `tests/test_export_contract.py` | `partition_key` | Okresy 7-dniowe po dacie od 2025-01-06 (poniedziałek), bez godziny. Granica 06:00 nie da się wyrazić bez zmiany sygnatury (`date` → `datetime`). Dziś brak wpływu. |
| `sql/manager_digest.sql` | CTE `cutoff` | Poniedziałek wyznaczany po lokalnej dacie (`%w`), dane z `room_occupancy_day` agregowane po dniu. Granicy 06:00 nie da się wyrazić na danych dziennych. |
| `sql/room_history.sql` | `strftime('%Y-P%W', …)` | Numer tygodnia SQLite `%W` (od poniedziałku) po dniu. Ta sama uwaga co wyżej. |
| `sql/office_utilization.sql` | `date_trunc('week', … AT TIME ZONE …)` | Tydzień od poniedziałku 00:00. To składnia PostgreSQL, a nie SQLite. |
| `sql/*.sql` | tabele `room_occupancy_day`, `booking_fact`, `room_source` | Tych tabel nie ma w migracjach `rezerwo-app` (`001_init`, `002_billing`). Pliki nie są używane przez kod Pythona ani testy. Dziś nie wpływają na wyniki. |
| `exports/rolling_activity.py`, `sql/data_freshness.sql` | `last_week_activity`, `seen_last_week` | Ostatnie 7 dni kroczących, nie tydzień kalendarzowy. Brak wpływu. |

### Przypuszczenia

- Jeśli rozstrzygnięcie z OpenWiki (06:00) jest wiążące dla całego systemu, `definicje.md`, `_week_bounds` i dwa testy w `test_raport.py` wymagają zmiany. To osobne zadanie poza REZ-101. Jeśli reguła 06:00 dotyczy tylko „tygodnia finansowego”, a licznik w API ma być zgodny z raportem (REZ-100), to plan REZ-101 używa niewłaściwej definicji. Kod nie rozstrzyga tej kwestii.
- Pliki `sql/*.sql` wyglądają na definicje dla innego magazynu danych (PostgreSQL lub hurtownia). Gdyby kiedyś były uruchamiane, zachowają granicę dzienną lub północną.

---

## Decyzje potrzebne przed implementacją

1. Która definicja tygodnia obowiązuje licznik w `GET /rooms`: 06:00 (plan, OpenWiki) czy 00:00 (`definicje.md`, zgodność z raportem z REZ-100)?
2. Jak nazwać pole: `weekly_booking_count` (plan) czy `bookings_in_week` (`definicje.md`)?
3. Czy licznik może trafiać do pracowników i klientów anonimowych przez `GET /rooms` (reguła 9 z REZ-100)?
4. Poprawić kroki 2–3 planu i `REZ-101-changes.md`: `LocalDay` zwraca `DateOnly`, `Bounds` zwraca czas lokalny wymagający przeliczenia na UTC, a poniedziałek przed 06:00 wymaga korekty tygodnia.
5. Zaktualizować `rezerwo-e2e/tests/api-rooms.spec.ts` razem ze zmianą kontraktu.

## Metoda

- Przeczytane: `.plans/REZ-101.md`, `.plans/REZ-101-changes.md`, `tickets/REZ-100.md`, `tickets/REZ-101.md`, `context/foundation/zlote-reguly.md` i pliki wymienione w tabelach.
- Wyszukiwanie fraz `week`, `tydz`, `Monday`, `DayOfWeek`, `ISOWeek`, `strftime`, `date_trunc`, `weekday`, `FinanceWeek` we wszystkich trzech repozytoriach, bez `node_modules`, `bin` i `obj`.
- `Rezerwo.Finance.Weeks.dll` zdekompilowany przez `ilspycmd` (tylko odczyt).
- Nie czytałem `.env*`, plików `*.db` ani `backup/`. Nie sprawdzałem OpenWiki ani historii Git pod kątem polityki tygodnia.
- Nie uruchamiałem testów ani `./check.sh`. Skutki dla testów wynikają z analizy kodu i ręcznego przeliczenia granic.
