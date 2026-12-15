import React from "react";
import { render, screen, within } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import AdminPage from "../components/AdminPage";

describe("admin rooms table", () => {
  it("formats hourly rates from minor units (grosze) to złoty", async () => {
    render(<AdminPage />);
    const section = screen.getByRole("heading", { name: "Sale biura" }).closest("section");
    expect(section).not.toBeNull();
    const table = within(section as HTMLElement).getByRole("table");
    const row = await within(table).findByRole("row", { name: /Wisła/ });
    expect(within(row).getAllByRole("cell")[2]).toHaveTextContent("120 zł/h");
  });
});
