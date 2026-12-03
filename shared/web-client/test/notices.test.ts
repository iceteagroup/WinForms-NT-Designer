import { beforeAll, describe, expect, it } from "vitest";
import { clip, connectionLostAction, errorText, Notices, noticeMaxLength, noticeMessage, noticeTarget, sameNoticeMs, setStatus } from "../src/notices";

/** A stand-in for an element: what the notices write of it without a browser. */
const fakeElement = () => {
  const element = {
    dataset: {} as Record<string, string>,
    hidden: true,
    children: [] as unknown[],
    attributes: {} as Record<string, string>,
    setAttribute: (name: string, value: string) => void (element.attributes[name] = value),
    addEventListener: () => undefined,
    replaceChildren: (...children: unknown[]) => void (element.children = children),
  };
  return element as unknown as HTMLElement & { children: { textContent?: string }[]; attributes: Record<string, string> };
};

// The page's part of a notice is a bar of two elements: the document makes stand-ins.
beforeAll(() => {
  (globalThis as { document?: unknown }).document ??= { createElement: () => fakeElement() };
});

describe("the page without a status line", () => {
  it("keeps its state where the tests read it, and shows nothing of it", () => {
    const page = fakeElement();
    setStatus("connecting", "Connecting to the designer server…", page);
    expect(page.dataset).toEqual({ status: "connecting", statusText: "Connecting to the designer server…" });
    setStatus("ready", "Form1.cs · 300×200 · 2 frames", page);
    expect(page.dataset["status"]).toBe("ready");
  });

  it("shows an error in the page in an IDE too, never as the IDE's notification", () => {
    expect(noticeTarget("error", true)).toBe("page");
    expect(noticeTarget("error", false)).toBe("page");
    // An info says what an IDE shows by itself (the file it opened): the page says it only alone.
    expect(noticeTarget("info", true)).toBe("none");
    expect(noticeTarget("info", false)).toBe("page");
    expect(noticeMessage("error", "No.")).toEqual({ type: "notice", severity: "error", message: "No." });
  });

  it("a hosted page's errors are a bar in the page, each with the state for the tests; the host is told nothing", () => {
    const page = fakeElement();
    const element = fakeElement();
    const notices = new Notices(element, page);
    const sent: unknown[] = [];
    notices.host = (message) => sent.push(message);
    notices.error(new Error("The control cannot be moved there."));
    expect(sent).toEqual([]);
    expect(page.dataset).toEqual({ status: "error", statusText: "The control cannot be moved there." });
    expect(element.hidden).toBe(false);
    expect(element.dataset["severity"]).toBe("error");
    expect(element.attributes["role"]).toBe("alert");
    expect(element.children[0]!.textContent).toBe("The control cannot be moved there.");
    // An info in an IDE: the state for the tests only; the error stays.
    notices.show("info", "Toolbox refreshed");
    expect(sent).toEqual([]);
    expect(page.dataset).toEqual({ status: "ready", statusText: "Toolbox refreshed" });
    expect(element.children[0]!.textContent).toBe("The control cannot be moved there.");
  });

  it("says nothing more once the connection is gone: the requests that fail with it are not notices", () => {
    const page = fakeElement();
    const notices = new Notices(fakeElement(), page);
    const sent: unknown[] = [];
    notices.host = (message) => sent.push(message);
    notices.mute();
    notices.error(new Error("The connection to the designer server closed (code 1006)."));
    notices.show("info", "Toolbox refreshed");
    expect(sent).toEqual([]);
    expect(page.dataset).toEqual({});
  });

  it("does not repeat a notice said a moment ago", () => {
    let now = 1000;
    const page = fakeElement();
    const element = fakeElement();
    const notices = new Notices(element, page, () => now);
    const shown = () => element.children[0]?.textContent;
    notices.show("error", "A");
    element.hidden = true;
    // The same again, in a loop: once.
    now += 100;
    notices.show("error", "A");
    now += sameNoticeMs - 200;
    notices.show("error", "A");
    expect(element.hidden).toBe(true);
    // Another one is shown at once; the first one again once its time is over.
    notices.show("error", "B");
    expect(shown()).toBe("B");
    expect(page.dataset["statusText"]).toBe("B");
    now = 1000 + sameNoticeMs;
    notices.show("error", "A");
    expect(shown()).toBe("A");
  });

  it("cuts a notice to 500 characters", () => {
    expect(clip("short", 10)).toBe("short");
    const cut = noticeMessage("error", "x".repeat(2000)) as { message: string };
    expect(cut.message.length).toBe(noticeMaxLength);
    expect(cut.message.endsWith("…")).toBe(true);
  });

  it("takes an error away when what it was about works again", () => {
    const element = fakeElement();
    const notices = new Notices(element, fakeElement());
    const sent: unknown[] = [];
    notices.host = (message) => sent.push(message);
    notices.error(new Error("The build failed."), "toolbox");
    // Something else that works says nothing of it.
    notices.ok("viewport");
    expect(element.hidden).toBe(false);
    notices.ok("toolbox");
    expect(element.hidden).toBe(true);
    // And the same failure, right after, is a new notice; the host was never told.
    notices.error(new Error("The build failed."), "toolbox");
    expect(element.hidden).toBe(false);
    expect(sent).toEqual([]);
  });

  it("comes back from a lost connection its host's way, or by a reload once the server answers", async () => {
    const calls: string[] = [];
    const reload = () => calls.push("reload");
    // A tool window's page can do nothing itself.
    const view = connectionLostAction(true, () => calls.push("restart"), () => Promise.resolve(true), reload);
    expect(view.label).toBeNull();
    expect(view.run).toBeUndefined();
    // A page whose host shows its status asks the host: no reload of the page alone.
    const hosted = connectionLostAction(false, () => calls.push("restart"), () => Promise.resolve(true), reload);
    expect(hosted.label).toBe("Restart the designer");
    await hosted.run!();
    expect(calls).toEqual(["restart"]);
    // Alone: a reload when the server answers, and why not when it does not.
    const gone = connectionLostAction(false, null, () => Promise.resolve(false), reload);
    expect(gone.label).toBe("Reload");
    expect(await gone.run!()).toBe("The designer server does not answer. Start it again, then reload.");
    expect(calls).toEqual(["restart"]);
    const there = connectionLostAction(false, null, () => Promise.resolve(true), reload);
    expect(await there.run!()).toBeUndefined();
    expect(calls).toEqual(["restart", "reload"]);
  });

  it("reads an error as its message", () => {
    expect(errorText(new Error("closed"))).toBe("closed");
    expect(errorText("refused")).toBe("refused");
  });
});
