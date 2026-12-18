import { describe, expect, it } from "vitest";
import { checkPalace, type Palace } from "../src/palace";
import { SAMPLE_PALACE } from "./helpers";

const clone = <T>(v: T): T => JSON.parse(JSON.stringify(v)) as T;
const sample = () => clone(SAMPLE_PALACE) as unknown as Palace & Record<string, unknown>;
const ok = (v: unknown) => {
  const r = checkPalace(v, "requested topic");
  if (!r.ok) throw new Error(r.reason);
  return r.palace;
};
const reason = (v: unknown) => {
  const r = checkPalace(v, "requested topic");
  return r.ok ? "ok" : r.reason;
};

describe("checkPalace", () => {
  it("accepts the shipped WWI palace unchanged in substance", () => {
    const p = ok(sample());
    expect(p.title).toBe(SAMPLE_PALACE.title);
    expect(p.ideas).toHaveLength(SAMPLE_PALACE.ideas.length);
    expect(p.ideas.map((i) => i.order)).toEqual([1, 2, 3, 4, 5, 6, 7]);
    expect(p.ideas[1]!.object.libraryKey).toBe("rope-knot");
    expect(p.ideas[0]!.recall.answers).toEqual(SAMPLE_PALACE.ideas[0]!.recall.answers);
  });

  it("needs 3 to 8 ideas", () => {
    const p = sample();
    expect(reason({ ...p, ideas: p.ideas.slice(0, 2) })).toMatch(/2 ideas/);
    expect(reason({ ...p, ideas: [...p.ideas, p.ideas[0], p.ideas[1]] })).toMatch(/9 ideas/);
    expect(reason({ ...p, ideas: p.ideas.slice(0, 3) })).toBe("ok");
    expect(reason({ ...p, ideas: "nope" })).toMatch(/no ideas/);
    expect(reason(null)).toMatch(/not an object/);
  });

  it("rejects orders outside 1-8 and ideas without title, summary or answers", () => {
    const bad = (mutate: (p: ReturnType<typeof sample>) => void) => {
      const p = sample();
      mutate(p);
      return reason(p);
    };
    expect(bad((p) => (p.ideas[0]!.order = 0))).toMatch(/order/);
    expect(bad((p) => (p.ideas[0]!.order = 9))).toMatch(/order/);
    expect(bad((p) => ((p.ideas[0] as unknown as Record<string, unknown>).order = "1"))).toMatch(/order/);
    expect(bad((p) => (p.ideas[0]!.title = "  "))).toMatch(/title or summary/);
    expect(bad((p) => (p.ideas[0]!.recall.answers = []))).toMatch(/recall answers/);
    expect(bad((p) => ((p.ideas[0] as unknown as Record<string, unknown>).object = null))).toMatch(/object or recall/);
  });

  it("renumbers stations 1..n in Claude's order", () => {
    const p = sample();
    p.ideas = p.ideas.slice(0, 4);
    p.ideas[0]!.order = 3;
    p.ideas[1]!.order = 3;
    p.ideas[2]!.order = 8;
    p.ideas[3]!.order = 1;
    const titles = [p.ideas[3]!.title, p.ideas[0]!.title, p.ideas[1]!.title, p.ideas[2]!.title];
    const out = ok(p);
    expect(out.ideas.map((i) => i.order)).toEqual([1, 2, 3, 4]);
    expect(out.ideas.map((i) => i.title)).toEqual(titles);
  });

  it("applies the schema limits Unity also applies: scale, tint, answers", () => {
    const p = sample();
    p.ideas[0]!.object.scale = 9;
    p.ideas[1]!.object.scale = 0;
    p.ideas[2]!.object.scale = 0.01;
    (p.ideas[3]!.object as unknown as Record<string, unknown>).scale = undefined;
    p.ideas[0]!.object.tint = "red";
    p.ideas[0]!.recall.answers = ["  Militarism ", "militarism", "ARMS RACE", "", "a", "b", "c", "d"];
    const out = ok(p);
    expect(out.ideas.map((i) => i.object.scale).slice(0, 4)).toEqual([2, 1, 0.2, 1]);
    expect(out.ideas[0]!.object.tint).toBeUndefined();
    expect(out.ideas[1]!.object.tint).toBe(SAMPLE_PALACE.ideas[1]!.object.tint);
    expect(out.ideas[0]!.recall.answers).toEqual(["militarism", "arms race", "a", "b", "c"]);
  });

  it("fills an empty title from the topic and keeps only known fields", () => {
    const p = sample() as Record<string, unknown>;
    p.title = "";
    p.topic = "";
    p.extra = "dropped";
    (p.ideas as Record<string, unknown>[])[0]!.extra = "dropped";
    const out = ok(p);
    expect(out.topic).toBe("requested topic");
    expect(out.title).toBe("requested topic");
    expect(Object.keys(out)).toEqual(["topic", "title", "ideas"]);
    expect(Object.keys(out.ideas[0]!)).toEqual(["order", "title", "summary", "object", "recall"]);
  });

  it("uses 'none' when libraryKey is empty", () => {
    const p = sample();
    p.ideas[0]!.object.libraryKey = "";
    expect(ok(p).ideas[0]!.object.libraryKey).toBe("none");
  });
});
