// Where the design surface is on the page. The form's visible frame is shown 10 CSS pixels from the design area's
// corner, so the surface's origin (design point 0, 0) is not the overlay's corner: it is moved by the view's
// scroll, which the overlay records (data-scroll, CSS pixels).
import type { Page } from "@playwright/test";

/** The overlay's box with x and y at the surface's origin (design point 0, 0 at zoom 1); width and height the overlay's. */
export async function designBox(page: Page): Promise<{ x: number; y: number; width: number; height: number }> {
  const overlay = page.locator("#overlay");
  const box = (await overlay.boundingBox())!;
  const [scrollX, scrollY] = ((await overlay.getAttribute("data-scroll")) ?? "0,0").split(",").map(Number);
  return { x: box.x - scrollX!, y: box.y - scrollY!, width: box.width, height: box.height };
}

/** The view's scroll in CSS pixels (subtract it from a design point times the zoom to get the overlay's CSS pixels). */
export async function viewScroll(page: Page): Promise<{ x: number; y: number }> {
  const [x, y] = ((await page.locator("#overlay").getAttribute("data-scroll")) ?? "0,0").split(",").map(Number);
  return { x: x!, y: y! };
}
