import React from "react";
import { fireEvent, render, screen, within } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import AdminPage from "../components/AdminPage";

afterEach(() => { vi.useRealTimers(); });

function roomsTable() {
  return within(screen.getByRole("heading", { name: "Sale biura" }).closest("section") as HTMLElement).getByRole("table");
}
function roomRow(name: string) { return within(roomsTable()).getByRole("row", { name: new RegExp(name) }); }
const findRoomRow = (name: string) => screen.findByText(name).then(() => roomRow(name));

describe("admin page", () => {
  it("shows the two manager screens", () => { render(<AdminPage />); expect(screen.getByRole("heading", { name: "Sale biura" })).toBeInTheDocument(); expect(screen.getByRole("heading", { name: "Rezerwacje biura" })).toBeInTheDocument(); });

  it("names the page header after what it shows", () => {
    render(<AdminPage />);
    expect(screen.getByRole("heading", { level: 1 }).textContent).toBe("Przegląd biura");
    expect(screen.queryByText("Panel administracyjny")).toBeNull();
    expect(screen.getByText("Panel office managera")).toBeInTheDocument();
    expect(screen.getByText("Sale i rezerwacje biura w Warszawie.")).toBeInTheDocument();
  });

  it("adds the next booking as the last rooms column, in the office time zone", async () => {
    vi.useFakeTimers({ toFake: ["Date"] });
    vi.setSystemTime(new Date("2026-11-23T08:00:00Z"));
    render(<AdminPage />);
    const wisla = await findRoomRow("Odra").then(() => roomRow("Wisła"));
    expect(within(roomsTable()).getAllByRole("columnheader").map((cell) => cell.textContent)).toEqual(["Sala", "Pojemność", "Stawka", "Wyposażenie", "Najbliższa rezerwacja"]);
    expect(within(wisla).getAllByRole("cell")[4].textContent).toMatch(/^23 lis\.?, 10:00–11:00$/);
    expect(within(roomRow("Warta")).getAllByRole("cell")[4]).toHaveTextContent("brak");

    fireEvent.click(screen.getByRole("button", { name: "Lizbona" }));
    const tejo = await findRoomRow("Sado").then(() => roomRow("Tejo"));
    expect(within(tejo).getAllByRole("cell")[4].textContent).toMatch(/^23 lis\.?, 13:00–14:30$/);
  });

  it("shows \"brak\" when every booking has already ended", async () => {
    vi.useFakeTimers({ toFake: ["Date"] });
    vi.setSystemTime(new Date("2026-12-17T08:00:00Z"));
    render(<AdminPage />);
    await findRoomRow("Odra");
    for (const name of ["Wisła", "Odra", "Warta", "Narew", "Pilica"]) {
      expect(within(roomRow(name)).getAllByRole("cell")[4]).toHaveTextContent("brak");
    }
  });
});
