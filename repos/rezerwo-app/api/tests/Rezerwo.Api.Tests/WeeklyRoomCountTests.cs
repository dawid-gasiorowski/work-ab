using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Rezerwo.Api.Infrastructure;

namespace Rezerwo.Api.Tests;

// Finance week: Monday 06:00 office-local time (inclusive) to the next Monday 06:00 (exclusive),
// computed separately for each office time zone; confirmed bookings are assigned by starts_at_utc.
//
// The host is started (CreateClient) with the default factory clock 2026-12-01T09:00:00Z, so the
// seed creates 20 upcoming confirmed bookings on 2-6 Dec 2026 for rooms 1-5 (4 each, Warsaw),
// and historical bookings in November 1-20 2026 (outside every week tested here).
[TestFixture]
public sealed class WeeklyRoomCountTests
{
    // Monday 2026-11-30: Warsaw 06:30 CET (already the new week),
    // Lisbon 05:30 WET (still the previous week).
    private static readonly DateTimeOffset MondayMorning = DateTimeOffset.Parse("2026-11-30T05:30:00Z");

    // Warsaw week: 2026-11-30T05:00Z .. 2026-12-07T05:00Z.
    private static readonly DateTime WarsawWeekStart = Utc("2026-11-30T05:00:00Z");
    private static readonly DateTime WarsawWeekEnd = Utc("2026-12-07T05:00:00Z");

    // Lisbon week: 2026-11-23T06:00Z .. 2026-11-30T06:00Z.
    private static readonly DateTime LisbonWeekStart = Utc("2026-11-23T06:00:00Z");
    private static readonly DateTime LisbonWeekEnd = Utc("2026-11-30T06:00:00Z");

    [Test]
    public async Task Counts_confirmed_bookings_per_office_week_with_inclusive_start_and_exclusive_end()
    {
        using var app = new ApiFactory();
        using var client = CreateClient(app);
        app.Clock.AdjustTime(MondayMorning);
        await SeedScenario(app);

        var counts = await GetCounts(client, "/rooms");

        Assert.That(
            counts,
            Is.EquivalentTo(
                new Dictionary<int, int>
                {
                    [1] = 5, // 4 seeded + booking at the Warsaw week start
                    [2] = 4, // booking started before the week is excluded
                    [3] = 4, // cancelled booking is excluded
                    [4] = 4,
                    [5] = 4,
                    [7] = 1, // booking at the Lisbon week start; the one at the end is excluded
                    [8] = 0, // started before the week + cancelled
                    [9] = 0, // no bookings, still listed
                }
            )
        );
    }

    [Test]
    public async Task Monday_before_six_local_still_counts_the_previous_week()
    {
        using var app = new ApiFactory();
        using var client = CreateClient(app);
        // Monday 2026-11-30 05:30 CET in Warsaw: the previous finance week is still running.
        app.Clock.AdjustTime(DateTimeOffset.Parse("2026-11-30T04:30:00Z"));
        await InsertBooking(app, 1, Utc("2026-11-23T05:00:00Z")); // previous Warsaw week start
        await InsertBooking(app, 2, Utc("2026-11-30T05:00:00Z")); // next week start (exclusive end)
        await InsertBooking(app, 7, Utc("2026-11-23T06:00:00Z")); // Lisbon week start

        var counts = await GetCounts(client, "/rooms");

        Assert.That(
            counts,
            Is.EquivalentTo(
                new Dictionary<int, int>
                {
                    [1] = 1,
                    [2] = 0,
                    [3] = 0,
                    [4] = 0,
                    [5] = 0,
                    [7] = 1,
                    [8] = 0,
                    [9] = 0,
                }
            )
        );
    }

    [Test]
    public async Task Week_end_is_converted_separately_when_daylight_saving_starts()
    {
        using var app = new ApiFactory();
        using var client = CreateClient(app);
        // Warsaw week 2027-03-22 06:00 CET (05:00Z) .. 2027-03-29 06:00 CEST (04:00Z);
        // DST starts on Sunday 2027-03-28.
        app.Clock.AdjustTime(DateTimeOffset.Parse("2027-03-25T10:00:00Z"));
        await InsertBooking(app, 1, Utc("2027-03-22T05:00:00Z")); // week start, counted
        await InsertBooking(app, 2, Utc("2027-03-29T04:00:00Z")); // week end, excluded
        await InsertBooking(app, 3, Utc("2027-03-29T04:30:00Z")); // after the DST-aware end

        var counts = await GetCounts(client, "/rooms?officeId=1");

        Assert.That(
            counts,
            Is.EquivalentTo(
                new Dictionary<int, int>
                {
                    [1] = 1,
                    [2] = 0,
                    [3] = 0,
                    [4] = 0,
                    [5] = 0,
                }
            )
        );
    }

    [Test]
    public async Task Office_filter_keeps_working_and_returns_counts()
    {
        using var app = new ApiFactory();
        using var client = CreateClient(app);
        app.Clock.AdjustTime(MondayMorning);
        await SeedScenario(app);

        var counts = await GetCounts(client, "/rooms?officeId=2");

        Assert.That(
            counts,
            Is.EquivalentTo(new Dictionary<int, int> { [7] = 1, [8] = 0, [9] = 0 })
        );
    }

    [Test]
    public async Task Equipment_filter_is_case_insensitive_and_returns_counts()
    {
        using var app = new ApiFactory();
        using var client = CreateClient(app);
        app.Clock.AdjustTime(MondayMorning);
        await SeedScenario(app);

        var counts = await GetCounts(client, "/rooms?equipment=TABLICA");

        Assert.That(
            counts,
            Is.EquivalentTo(new Dictionary<int, int> { [1] = 5, [2] = 4, [3] = 4, [8] = 0 })
        );
    }

    [Test]
    public async Task Only_rooms_list_returns_weekly_booking_count()
    {
        using var app = new ApiFactory();
        using var client = CreateClient(app);
        app.Clock.AdjustTime(MondayMorning);

        var rooms = await client.GetFromJsonAsync<JsonElement[]>("/rooms");
        Assert.That(
            rooms!.All(r => r.GetProperty("weekly_booking_count").ValueKind == JsonValueKind.Number),
            Is.True
        );

        foreach (var path in new[] { "/offices", "/rooms/1/availability?date=2026-12-02", "/bookings?mine=true" })
        {
            var body = await client.GetStringAsync(path);
            Assert.That(body, Does.Not.Contain("weekly_booking_count"), path);
        }
    }

    [Test]
    public async Task Rooms_list_returns_the_agreed_room_contract()
    {
        // Mirrors rezerwo-e2e/tests/api-rooms.spec.ts, so a contract change fails ./check.sh api.
        using var app = new ApiFactory();
        using var client = CreateClient(app);

        var rooms = await client.GetFromJsonAsync<JsonElement[]>("/rooms");

        Assert.That(rooms, Is.Not.Empty);
        foreach (var room in rooms!)
        {
            var keys = room.EnumerateObject().Select(p => p.Name).OrderBy(k => k, StringComparer.Ordinal);
            Assert.That(
                keys,
                Is.EqualTo(
                    new[]
                    {
                        "capacity",
                        "equipment",
                        "hourly_rate_minor",
                        "id",
                        "is_active",
                        "name",
                        "office_id",
                        "weekly_booking_count",
                    }
                )
            );
            var count = room.GetProperty("weekly_booking_count");
            Assert.That(count.ValueKind, Is.EqualTo(JsonValueKind.Number));
            Assert.That(count.TryGetInt32(out var value) && value >= 0, Is.True);
        }
    }

    private static HttpClient CreateClient(ApiFactory app)
    {
        // CreateClient starts the host, which seeds the database with the default factory clock.
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Add("X-User-Id", "1");
        return client;
    }

    private static async Task SeedScenario(ApiFactory app)
    {
        // Warsaw
        await InsertBooking(app, 1, WarsawWeekStart);
        await InsertBooking(app, 1, WarsawWeekEnd);
        await InsertBooking(app, 2, WarsawWeekStart.AddHours(-1), hours: 3);
        await InsertBooking(app, 3, Utc("2026-12-01T10:00:00Z"), status: "cancelled");

        // Lisbon
        await InsertBooking(app, 7, LisbonWeekStart);
        await InsertBooking(app, 7, LisbonWeekEnd);
        await InsertBooking(app, 8, LisbonWeekStart.AddMinutes(-30), hours: 2);
        await InsertBooking(app, 8, Utc("2026-11-25T10:00:00Z"), status: "cancelled");
    }

    private static async Task<Dictionary<int, int>> GetCounts(HttpClient client, string path)
    {
        var rooms = await client.GetFromJsonAsync<JsonElement[]>(path);
        return rooms!.ToDictionary(
            r => r.GetProperty("id").GetInt32(),
            r => r.GetProperty("weekly_booking_count").GetInt32()
        );
    }

    // Inserted directly because week bounds (06:00) fall outside office hours accepted by POST /bookings.
    private static async Task InsertBooking(
        ApiFactory app,
        int roomId,
        DateTime start,
        string status = "confirmed",
        int hours = 1
    )
    {
        await using SqliteConnection c = app.Services.GetRequiredService<Db>().Open();
        await c.ExecuteAsync(
            "INSERT INTO bookings(room_id,organizer_id,cost_center_id,title,attendees_count,"
                + "starts_at_utc,ends_at_utc,status,cost_minor,cancellation_fee_minor,"
                + "created_at_utc,cancelled_at_utc) VALUES(@roomId,1,1,'REZ-101 test',1,@start,"
                + "@end,@status,1000,0,@created,@cancelled)",
            new
            {
                roomId,
                start,
                end = start.AddHours(hours),
                status,
                created = start.AddDays(-2),
                cancelled = status == "cancelled" ? start.AddHours(-1) : (DateTime?)null,
            }
        );
    }

    private static DateTime Utc(string value) =>
        DateTimeOffset.Parse(value).UtcDateTime;
}
