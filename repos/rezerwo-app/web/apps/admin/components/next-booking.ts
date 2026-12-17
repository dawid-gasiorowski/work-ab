import type { Booking } from "@rezerwo/api-client";

/**
 * The room's nearest booking: confirmed, not yet finished (an ongoing meeting counts),
 * with the earliest start. Cancelled bookings are ignored.
 */
export function nextBooking(bookings: readonly Booking[], roomId: string, now: number): Booking | undefined {
  let nearest: Booking | undefined;
  for (const booking of bookings) {
    if (booking.roomId !== roomId || booking.status !== "confirmed") continue;
    if (Date.parse(booking.endsAt) <= now) continue;
    if (!nearest || Date.parse(booking.startsAt) < Date.parse(nearest.startsAt)) nearest = booking;
  }
  return nearest;
}
