using System.Text.Json;
using Dapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Rezerwo.Api.Infrastructure;
using Rezerwo.Finance.Weeks;

namespace Rezerwo.Api.Rooms;

[ApiController, Route("rooms")]
public class RoomsController(Db db, TimeProvider time) : ControllerBase
{
    private static readonly TimeOnly FinanceWeekStartTime = new(6, 0);

    [HttpGet]
    public async Task<IEnumerable<Room>> List(
        [FromQuery] int? officeId,
        [FromQuery] string? equipment
    )
    {
        await using var c = db.Open();
        var rows = await c.QueryAsync<RoomRow>(
            "SELECT r.id,r.office_id,r.name,r.capacity,r.hourly_rate_minor,r.equipment,r.is_active,"
                + "o.time_zone FROM rooms r JOIN offices o ON o.id=r.office_id "
                + "WHERE (@officeId IS NULL OR r.office_id=@officeId) AND r.is_active=1",
            new { officeId }
        );
        var now = time.GetUtcNow();
        var weeklyCounts = new Dictionary<int, int>();
        foreach (var zoneId in rows.Select(r => r.time_zone).Distinct())
        {
            var (start, end) = CurrentFinanceWeekUtc(
                now,
                TimeZoneInfo.FindSystemTimeZoneById(zoneId)
            );
            var counts = await c.QueryAsync<(int roomId, int count)>(
                "SELECT b.room_id,COUNT(*) FROM bookings b "
                    + "JOIN rooms r ON r.id=b.room_id JOIN offices o ON o.id=r.office_id "
                    + "WHERE o.time_zone=@zoneId AND b.status='confirmed' "
                    + "AND b.starts_at_utc >= @start AND b.starts_at_utc < @end "
                    + "GROUP BY b.room_id",
                new { zoneId, start, end }
            );
            foreach (var (roomId, count) in counts)
                weeklyCounts[roomId] = count;
        }
        return rows.Select(r => new
            {
                r,
                Equipment = JsonSerializer.Deserialize<string[]>(r.equipment ?? "[]")
                    ?? Array.Empty<string>(),
            })
            .Where(r =>
                equipment is null
                || r.Equipment.Contains(equipment, StringComparer.OrdinalIgnoreCase)
            )
            .Select(r => new Room(
                r.r.id,
                r.r.office_id,
                r.r.name,
                r.r.capacity,
                r.r.hourly_rate_minor,
                r.Equipment.Length > 0 ? r.Equipment : null,
                r.r.is_active != 0,
                weeklyCounts.GetValueOrDefault(r.r.id)
            ))
            .ToList();
    }

    // Finance week: Monday 06:00 local time (inclusive) to the next Monday 06:00 (exclusive),
    // in the office time zone. Each bound is converted to UTC separately because a DST change
    // can fall inside the week. Returned as UTC DateTime to match how starts_at_utc is stored.
    private static (DateTime Start, DateTime End) CurrentFinanceWeekUtc(
        DateTimeOffset now,
        TimeZoneInfo zone
    )
    {
        var day = FinanceWeek.LocalDay(now, zone);
        var monday = day.AddDays(-((7 + (int)day.DayOfWeek - (int)DayOfWeek.Monday) % 7));
        var start = TimeZoneInfo.ConvertTimeToUtc(monday.ToDateTime(FinanceWeekStartTime), zone);
        if (now.UtcDateTime < start)
        {
            monday = monday.AddDays(-7);
            start = TimeZoneInfo.ConvertTimeToUtc(monday.ToDateTime(FinanceWeekStartTime), zone);
        }
        var end = TimeZoneInfo.ConvertTimeToUtc(
            monday.AddDays(7).ToDateTime(FinanceWeekStartTime),
            zone
        );
        return (start, end);
    }

    [HttpGet("{id:int}/availability")]
    public async Task<IActionResult> Availability(int id, [FromQuery] DateOnly date)
    {
        await using var c = db.Open();
        var zoneId = await c.ExecuteScalarAsync<string>(
            "SELECT o.time_zone FROM rooms r JOIN offices o ON o.id=r.office_id WHERE r.id=@id",
            new { id }
        );
        if (zoneId is null)
            return new NotFoundResult();
        var zone = TimeZoneInfo.FindSystemTimeZoneById(zoneId);
        var localStart = new DateTimeOffset(
            date.ToDateTime(TimeOnly.MinValue),
            zone.GetUtcOffset(date.ToDateTime(TimeOnly.MinValue))
        ).ToUniversalTime();
        var day = FinanceWeek.LocalDay(localStart, zone);
        var localEnd = FinanceWeek.FollowingMidnightUtc(day, zone);
        var rows = await c.QueryAsync<object>(
            "SELECT starts_at_utc startsAtUtc,ends_at_utc endsAtUtc FROM bookings "
                + "WHERE room_id=@id AND status='confirmed' AND starts_at_utc < @end "
                + "AND ends_at_utc > @start ORDER BY starts_at_utc",
            new
            {
                id,
                start = localStart.UtcDateTime,
                end = localEnd.UtcDateTime,
            }
        );
        return Ok(rows);
    }
}

file sealed record RoomRow(
    int id,
    int office_id,
    string name,
    int capacity,
    int hourly_rate_minor,
    string? equipment,
    int is_active,
    string time_zone
);
