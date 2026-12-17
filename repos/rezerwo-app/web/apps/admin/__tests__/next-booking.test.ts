import { describe, expect, it } from "vitest";
import type { Booking } from "@rezerwo/api-client";
import { nextBooking } from "../components/next-booking";

function booking(id: string, startsAt: string, endsAt: string, overrides: Partial<Booking> = {}): Booking {
  return { id, roomId: "1", roomName: "Wisła", office: "Warszawa", startsAt, endsAt, title: id, attendees: 2, status: "confirmed", ...overrides };
}

const now = Date.parse("2026-12-17T10:00:00Z");

describe("nextBooking", () => {
  it("returns undefined when the room has no upcoming confirmed booking", () => {
    expect(nextBooking([], "1", now)).toBeUndefined();
    expect(nextBooking([
      booking("past", "2026-12-17T08:00:00Z", "2026-12-17T09:00:00Z"),
      booking("cancelled", "2026-12-18T09:00:00Z", "2026-12-18T10:00:00Z", { status: "cancelled" }),
    ], "1", now)).toBeUndefined();
  });

  it("picks the earliest start even when bookings come unsorted", () => {
    const result = nextBooking([
      booking("later", "2026-12-19T09:00:00Z", "2026-12-19T10:00:00Z"),
      booking("sooner", "2026-12-18T09:00:00Z", "2026-12-18T10:00:00Z"),
      booking("latest", "2026-12-20T09:00:00Z", "2026-12-20T10:00:00Z"),
    ], "1", now);
    expect(result?.id).toBe("sooner");
  });

  it("keeps an ongoing meeting as the nearest booking", () => {
    const result = nextBooking([
      booking("upcoming", "2026-12-17T11:00:00Z", "2026-12-17T12:00:00Z"),
      booking("ongoing", "2026-12-17T09:30:00Z", "2026-12-17T10:30:00Z"),
    ], "1", now);
    expect(result?.id).toBe("ongoing");
  });

  it("skips a booking that has just ended and counts one starting right now", () => {
    expect(nextBooking([booking("ended", "2026-12-17T09:00:00Z", "2026-12-17T10:00:00Z")], "1", now)).toBeUndefined();
    expect(nextBooking([booking("starting", "2026-12-17T10:00:00Z", "2026-12-17T11:00:00Z")], "1", now)?.id).toBe("starting");
  });

  it("skips a cancelled earlier booking and returns the next confirmed one", () => {
    const result = nextBooking([
      booking("cancelled", "2026-12-18T09:00:00Z", "2026-12-18T10:00:00Z", { status: "cancelled" }),
      booking("confirmed", "2026-12-19T11:00:00Z", "2026-12-19T12:00:00Z"),
    ], "1", now);
    expect(result?.id).toBe("confirmed");
  });

  it("ignores bookings of other rooms", () => {
    const result = nextBooking([
      booking("other", "2026-12-18T09:00:00Z", "2026-12-18T10:00:00Z", { roomId: "2", roomName: "Odra" }),
      booking("own", "2026-12-19T09:00:00Z", "2026-12-19T10:00:00Z"),
    ], "1", now);
    expect(result?.id).toBe("own");
  });

  it("compares instants, not ISO strings", () => {
    const result = nextBooking([
      booking("plain", "2026-12-18T09:30:00Z", "2026-12-18T10:30:00Z"),
      booking("with-millis", "2026-12-18T09:00:00.000Z", "2026-12-18T10:00:00.000Z"),
    ], "1", now);
    expect(result?.id).toBe("with-millis");
  });
});
