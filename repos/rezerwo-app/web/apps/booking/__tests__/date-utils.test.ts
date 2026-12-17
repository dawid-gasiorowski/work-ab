import { describe, expect, it } from "vitest";
import { formatBookingRange, formatBookingTime, formatDate, formatOfficeSlot, toOfficeDate } from "@rezerwo/date-utils";
describe("booking date utilities", () => {
  it("formats the selected calendar date in long Polish form", () => { expect(formatDate("2026-12-17")).toBe("17 grudnia 2026"); });
  it("formats a booking time and range", () => {
    expect(formatBookingTime("2026-01-15T13:00:00.000Z")).toMatch(/13:00|14:00/);
    expect(formatBookingRange("2026-01-15T13:00:00.000Z", "2026-01-15T14:30:00.000Z")).toMatch(/13:00|14:00/);
  });
  it("converts a timestamp to the office calendar date", () => { expect(toOfficeDate("2026-01-15T23:30:00.000Z", "Europe/Warsaw")).toBe("2026-01-16"); });
  it("formats a booking slot in the office time zone, not the browser's", () => {
    expect(formatOfficeSlot("2026-12-18T09:00:00Z", "2026-12-18T10:00:00Z", "Europe/Warsaw")).toMatch(/^18 gru\.?, 10:00–11:00$/);
    expect(formatOfficeSlot("2026-12-18T10:00:00Z", "2026-12-18T11:00:00Z", "Europe/Lisbon")).toMatch(/^18 gru\.?, 10:00–11:00$/);
  });
  it("uses the office calendar day across UTC midnight and daylight saving time", () => {
    expect(formatOfficeSlot("2026-01-15T23:30:00Z", "2026-01-16T00:30:00Z", "Europe/Warsaw")).toMatch(/^16 sty\.?, 00:30–01:30$/);
    expect(formatOfficeSlot("2026-07-01T08:00:00Z", "2026-07-01T09:00:00Z", "Europe/Warsaw")).toMatch(/^1 lip\.?, 10:00–11:00$/);
    expect(formatOfficeSlot("2026-07-01T08:00:00Z", "2026-07-01T09:00:00Z", "Europe/Lisbon")).toMatch(/^1 lip\.?, 09:00–10:00$/);
  });
});
