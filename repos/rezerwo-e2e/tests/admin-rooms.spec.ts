import { test, expect } from "@playwright/test";

test("pokazuje sale biura i przełącza miasta", async ({ page }) => {
  await page.goto("/");

  await expect(page.getByRole("heading", { level: 1 })).toHaveText("Przegląd biura");

  await expect(page.getByRole("heading", { name: "Sale biura" })).toBeVisible();

  const roomsTable = page.locator("section.card").filter({
    has: page.getByRole("heading", { name: "Sale biura" }),
  }).getByRole("table");
  await expect(roomsTable.getByRole("columnheader")).toHaveText([
    "Sala",
    "Pojemność",
    "Stawka",
    "Wyposażenie",
    "Najbliższa rezerwacja",
  ]);
  await expect(roomsTable.getByRole("row")).toHaveCount(6);
  for (const room of ["Wisła", "Odra", "Warta", "Narew", "Pilica"]) {
    await expect(roomsTable.getByRole("row", { name: new RegExp(room) })).toBeVisible();
  }

  const wisla = roomsTable.getByRole("row", { name: /Wisła/ });
  await expect(wisla.getByRole("cell").nth(2)).toHaveText("120 zł/h");

  await page.getByRole("button", { name: "Lizbona" }).click();
  await expect(roomsTable.getByRole("row")).toHaveCount(4);
  for (const room of ["Tejo", "Douro", "Sado"]) {
    await expect(roomsTable.getByRole("row", { name: new RegExp(room) })).toBeVisible();
  }
});
