using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using Rezerwo.Api.Infrastructure;

namespace Rezerwo.Api.Tests;

[TestFixture]
public sealed class RoomsWeeklyBookingCountTests
{
    private const string Field = "weekly_booking_count";

    // Warsaw rooms: 1-5 active, 6 inactive. Lisbon rooms: 7-9.
    [Test]
    public async Task One_instant_falls_in_new_week_in_Warsaw_and_previous_week_in_Lisbon()
    {
        using var app = new ApiFactory();
        using var client = CreateClient(app);
        await ReplaceBookings(
            app,
            // Warsaw: week started 2026-12-07 06:00 CET = 05:00Z.
            Booking(1, "2026-12-04T09:00:00Z", "2026-12-04T10:00:00Z"),
            Booking(1, "2026-12-07T08:00:00Z", "2026-12-07T09:00:00Z"),
            // Lisbon: week starts 2026-12-07 06:00 WET = 06:00Z, still the previous week.
            Booking(7, "2026-12-04T10:00:00Z", "2026-12-04T11:00:00Z"),
            Booking(7, "2026-11-30T06:00:00Z", "2026-11-30T07:00:00Z"),
            Booking(7, "2026-12-07T09:00:00Z", "2026-12-07T10:00:00Z")
        );
        app.Clock.AdjustTime(DateTimeOffset.Parse("2026-12-07T05:30:00Z"));

        var counts = await Counts(client, "/rooms");

        Assert.That(
            counts,
            Is.EqualTo(
                new Dictionary<int, int>
                {
                    [1] = 1, [2] = 0, [3] = 0, [4] = 0, [5] = 0,
                    [7] = 2, [8] = 0, [9] = 0,
                }
            )
        );
    }

    // Week 2026-03-23..2026-03-30 contains the DST change (29 March).
    // Warsaw: start 06:00 CET = 05:00Z, end 06:00 CEST = 04:00Z.
    // Lisbon: start 06:00 WET = 06:00Z, end 06:00 WEST = 05:00Z.
    [TestCase("2026-03-25T12:00:00Z", 2, 2)]
    [TestCase("2026-03-23T04:59:59Z", 1, 1)]
    [TestCase("2026-03-23T05:00:00Z", 2, 1)]
    [TestCase("2026-03-23T06:00:00Z", 2, 2)]
    [TestCase("2026-03-30T03:59:59Z", 2, 2)]
    [TestCase("2026-03-30T04:00:00Z", 1, 2)]
    [TestCase("2026-03-30T05:00:00Z", 1, 1)]
    public async Task Dst_week_boundaries_are_converted_to_utc_separately(
        string now,
        int warsawCount,
        int lisbonCount
    )
    {
        using var app = new ApiFactory();
        using var client = CreateClient(app);
        await ReplaceBookings(
            app,
            Booking(1, "2026-03-23T04:59:00Z", "2026-03-23T05:30:00Z"),
            Booking(1, "2026-03-23T05:00:00Z", "2026-03-23T05:30:00Z"),
            Booking(1, "2026-03-30T03:59:00Z", "2026-03-30T04:30:00Z"),
            Booking(1, "2026-03-30T04:00:00Z", "2026-03-30T04:30:00Z"),
            Booking(7, "2026-03-23T05:59:00Z", "2026-03-23T06:30:00Z"),
            Booking(7, "2026-03-23T06:00:00Z", "2026-03-23T06:30:00Z"),
            Booking(7, "2026-03-30T04:59:00Z", "2026-03-30T05:30:00Z"),
            Booking(7, "2026-03-30T05:00:00Z", "2026-03-30T05:30:00Z")
        );
        app.Clock.AdjustTime(DateTimeOffset.Parse(now));

        var counts = await Counts(client, "/rooms");

        Assert.That(counts[1], Is.EqualTo(warsawCount), "Warsaw room 1");
        Assert.That(counts[7], Is.EqualTo(lisbonCount), "Lisbon room 7");
    }

    [Test]
    public async Task Cancelled_bookings_and_bookings_starting_before_the_week_are_not_counted()
    {
        using var app = new ApiFactory();
        using var client = CreateClient(app);
        await ReplaceBookings(
            app,
            // Warsaw week: 2026-12-07T05:00Z .. 2026-12-14T05:00Z.
            Booking(2, "2026-12-08T09:00:00Z", "2026-12-08T10:00:00Z"),
            Booking(2, "2026-12-08T11:00:00Z", "2026-12-08T12:00:00Z", "cancelled"),
            Booking(2, "2026-12-07T04:00:00Z", "2026-12-07T06:00:00Z"),
            Booking(3, "2026-12-09T09:00:00Z", "2026-12-09T10:00:00Z", "cancelled")
        );
        app.Clock.AdjustTime(DateTimeOffset.Parse("2026-12-09T12:00:00Z"));

        var counts = await Counts(client, "/rooms?officeId=1");

        Assert.That(
            counts,
            Is.EqualTo(new Dictionary<int, int> { [1] = 0, [2] = 1, [3] = 0, [4] = 0, [5] = 0 })
        );
    }

    [Test]
    public async Task Office_and_case_insensitive_equipment_filters_still_apply()
    {
        using var app = new ApiFactory();
        using var client = CreateClient(app);
        await ReplaceBookings(
            app,
            Booking(2, "2026-12-08T09:00:00Z", "2026-12-08T10:00:00Z"),
            Booking(2, "2026-12-09T09:00:00Z", "2026-12-09T10:00:00Z"),
            Booking(4, "2026-12-08T09:00:00Z", "2026-12-08T10:00:00Z"),
            Booking(8, "2026-12-08T09:00:00Z", "2026-12-08T10:00:00Z"),
            Booking(9, "2026-12-10T09:00:00Z", "2026-12-10T10:00:00Z")
        );
        app.Clock.AdjustTime(DateTimeOffset.Parse("2026-12-09T12:00:00Z"));

        Assert.That(
            await Counts(client, "/rooms?equipment=TABLICA"),
            Is.EqualTo(new Dictionary<int, int> { [1] = 0, [2] = 2, [3] = 0, [8] = 1 })
        );
        Assert.That(
            await Counts(client, "/rooms?officeId=2"),
            Is.EqualTo(new Dictionary<int, int> { [7] = 0, [8] = 1, [9] = 1 })
        );
        Assert.That(
            await Counts(client, "/rooms?officeId=1&equipment=Wideokonferencja"),
            Is.EqualTo(new Dictionary<int, int> { [1] = 0, [2] = 2, [4] = 1 })
        );
    }

    [Test]
    public async Task Weekly_booking_count_is_only_in_rooms_list()
    {
        using var app = new ApiFactory();
        using var client = CreateClient(app);
        await ReplaceBookings(app, Booking(1, "2026-12-01T10:00:00Z", "2026-12-01T11:00:00Z"));
        app.Clock.AdjustTime(DateTimeOffset.Parse("2026-12-01T09:00:00Z"));

        var rooms = await client.GetFromJsonAsync<JsonElement[]>("/rooms");
        Assert.That(rooms!.All(r => r.TryGetProperty(Field, out _)), Is.True);

        var availability = await client.GetStringAsync("/rooms/1/availability?date=2026-12-01");
        var slots = JsonSerializer.Deserialize<JsonElement[]>(availability)!;
        Assert.That(slots, Is.Not.Empty);
        Assert.That(availability, Does.Not.Contain(Field));

        using var admin = app.CreateClient();
        admin.DefaultRequestHeaders.Add("X-User-Id", "9");
        using var created = await admin.PostAsJsonAsync(
            "/admin/rooms",
            new { officeId = 1, name = "Nowa", capacity = 4, hourlyRateMinor = 4000, equipment = new[] { "tablica" } }
        );
        created.EnsureSuccessStatusCode();
        Assert.That(await created.Content.ReadAsStringAsync(), Does.Not.Contain(Field));

        Assert.That(await client.GetStringAsync("/offices"), Does.Not.Contain(Field));
        Assert.That(await client.GetStringAsync("/bookings?mine=true"), Does.Not.Contain(Field));
    }

    [Test]
    public async Task Rooms_list_returns_equipment_and_active_flag()
    {
        using var app = new ApiFactory();
        using var client = CreateClient(app);

        var rooms = (await client.GetFromJsonAsync<JsonElement[]>("/rooms?officeId=1"))!
            .ToDictionary(r => r.GetProperty("id").GetInt32());

        Assert.That(
            rooms[1].GetProperty("equipment").EnumerateArray().Select(e => e.GetString()),
            Is.EqualTo(new[] { "projektor", "wideokonferencja", "tablica" })
        );
        // A room stored with an empty equipment list is returned as null.
        Assert.That(rooms[5].GetProperty("equipment").ValueKind, Is.EqualTo(JsonValueKind.Null));
        Assert.That(rooms.Values.All(r => r.GetProperty("is_active").GetBoolean()), Is.True);
    }

    [Test]
    public async Task Availability_returns_only_bookings_overlapping_the_office_day_in_start_order()
    {
        using var app = new ApiFactory();
        using var client = CreateClient(app);
        // Warsaw day 2026-12-01: 2026-11-30T23:00Z .. 2026-12-01T23:00Z.
        await ReplaceBookings(
            app,
            Booking(1, "2026-11-30T10:00:00Z", "2026-11-30T11:00:00Z"),
            Booking(1, "2026-12-01T12:00:00Z", "2026-12-01T13:00:00Z"),
            Booking(1, "2026-11-30T22:30:00Z", "2026-11-30T23:30:00Z"),
            Booking(1, "2026-12-01T08:00:00Z", "2026-12-01T09:00:00Z"),
            Booking(1, "2026-12-01T23:00:00Z", "2026-12-02T00:00:00Z")
        );

        var slots = await client.GetFromJsonAsync<JsonElement[]>(
            "/rooms/1/availability?date=2026-12-01"
        );

        Assert.That(
            slots!.Select(s => DateTime.Parse(s.GetProperty("startsAtUtc").GetString()!)),
            Is.EqualTo(
                new[]
                {
                    new DateTime(2026, 11, 30, 22, 30, 0),
                    new DateTime(2026, 12, 1, 8, 0, 0),
                    new DateTime(2026, 12, 1, 12, 0, 0),
                }
            )
        );
    }

    [TestCase("2026-03-23T04:59:59.9999999Z", 0)]
    [TestCase("2026-03-23T05:00:00Z", 1)]
    [TestCase("2026-03-23 05:00:00", 1)]
    [TestCase("2026-03-23T06:00:00+01:00", 1)]
    [TestCase("2026-03-30T03:59:59.9999999Z", 1)]
    [TestCase("2026-03-30T04:00:00Z", 0)]
    [TestCase("2026-03-30T06:00:00+02:00", 0)]
    public async Task Stored_timestamps_are_compared_as_instants(string start, int expected)
    {
        using var app = new ApiFactory();
        using var client = CreateClient(app);
        await ReplaceBookings(
            app,
            new { room = 1, start, end = "2026-03-30T08:00:00Z", status = "confirmed" }
        );
        app.Clock.AdjustTime(DateTimeOffset.Parse("2026-03-25T12:00:00Z"));

        var counts = await Counts(client, "/rooms?officeId=1");

        Assert.That(counts[1], Is.EqualTo(expected));
    }

    private static HttpClient CreateClient(ApiFactory app)
    {
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Add("X-User-Id", "1");
        return client;
    }

    private static async Task<Dictionary<int, int>> Counts(HttpClient client, string path)
    {
        var rooms = await client.GetFromJsonAsync<JsonElement[]>(path);
        return rooms!.ToDictionary(
            r => r.GetProperty("id").GetInt32(),
            r => r.GetProperty(Field).GetInt32()
        );
    }

    private static object Booking(
        int room,
        string startsAtUtc,
        string endsAtUtc,
        string status = "confirmed"
    ) =>
        new
        {
            room,
            start = DateTimeOffset.Parse(startsAtUtc).UtcDateTime,
            end = DateTimeOffset.Parse(endsAtUtc).UtcDateTime,
            status,
        };

    private static async Task ReplaceBookings(ApiFactory app, params object[] bookings)
    {
        await using var c = app.Services.GetRequiredService<Db>().Open();
        await c.ExecuteAsync("DELETE FROM bookings");
        await c.ExecuteAsync(
            "INSERT INTO bookings(room_id,organizer_id,cost_center_id,title,attendees_count,"
                + "starts_at_utc,ends_at_utc,status,cost_minor,created_at_utc) "
                + "VALUES(@room,1,1,'Test',1,@start,@end,@status,0,@start)",
            bookings
        );
    }
}
