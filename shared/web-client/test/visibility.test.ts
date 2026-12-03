import { describe, expect, it } from "vitest";
import { hiddenViewport, PageVisibility, type VisibilitySource } from "../src/visibility";

/** A document whose visibility the test sets. */
class FakeDocument implements VisibilitySource {
  visibilityState = "visible";
  private readonly listeners: (() => void)[] = [];

  addEventListener(_type: "visibilitychange", listener: () => void): void {
    this.listeners.push(listener);
  }

  become(state: string): void {
    this.visibilityState = state;
    for (const listener of this.listeners) {
      listener();
    }
  }
}

describe("the page's visibility", () => {
  it("tells the server when the page is hidden, and sets the viewports again when it is shown", () => {
    const doc = new FakeDocument();
    const said: string[] = [];
    const visibility = new PageVisibility(doc, () => said.push("hidden"));
    visibility.onShown(() => said.push("designer"));
    visibility.onShown(() => said.push("editor"));
    visibility.start();
    expect(said).toEqual([]);
    expect(visibility.hidden).toBe(false);

    doc.become("hidden");
    expect(said).toEqual(["hidden"]);
    expect(visibility.hidden).toBe(true);

    // The designer's viewport first: it is what tells the server that the page is shown.
    doc.become("visible");
    expect(said).toEqual(["hidden", "designer", "editor"]);
    expect(visibility.hidden).toBe(false);
  });

  it("says each change once", () => {
    const doc = new FakeDocument();
    let hidden = 0;
    let shown = 0;
    const visibility = new PageVisibility(doc, () => hidden++);
    visibility.onShown(() => shown++);
    visibility.start();

    doc.become("hidden");
    doc.become("hidden");
    doc.become("visible");
    doc.become("visible");
    doc.become("hidden");
    expect({ hidden, shown }).toEqual({ hidden: 2, shown: 1 });
  });

  it("says nothing before the page has asked for what it shows first, and then what it is", () => {
    const doc = new FakeDocument();
    const said: string[] = [];
    const visibility = new PageVisibility(doc, () => said.push("hidden"));
    visibility.onShown(() => said.push("shown"));

    // A page that begins hidden (a designer started again while the workstation is locked): its first viewport
    // goes out all the same.
    doc.become("hidden");
    expect(said).toEqual([]);
    expect(visibility.hidden).toBe(false);

    visibility.start();
    expect(said).toEqual(["hidden"]);
    expect(visibility.hidden).toBe(true);

    doc.become("visible");
    expect(said).toEqual(["hidden", "shown"]);
  });

  it("a page that was shown all along is told nothing at its start", () => {
    const doc = new FakeDocument();
    const said: string[] = [];
    const visibility = new PageVisibility(doc, () => said.push("hidden"));
    visibility.onShown(() => said.push("shown"));
    visibility.start();
    doc.become("visible");
    expect(said).toEqual([]);
  });

  it("the viewport that says hidden has no size", () => {
    expect(hiddenViewport(7, 1.5, 2)).toEqual({ documentId: 7, zoom: 2, dpr: 1.5, scrollX: 0, scrollY: 0, width: 0, height: 0 });
    expect(hiddenViewport(7, 1)).toMatchObject({ zoom: 1, width: 0, height: 0 });
  });
});
