// Checks Claude's palace before it goes to the app, applying the limits from
// design/palace.schema.json that structured outputs cannot enforce (they are stripped
// from the schema we send). Mirrors ClaudePalaceClient.Check in the Unity app, and
// rebuilds the object from known fields only.

export interface PalaceObject {
  libraryKey: string;
  why: string;
  generatePrompt: string;
  tint?: string;
  scale: number;
}

export interface Idea {
  order: number;
  title: string;
  summary: string;
  object: PalaceObject;
  recall: { answers: string[] };
}

export interface Palace {
  topic: string;
  title: string;
  ideas: Idea[];
}

export const MIN_IDEAS = 3;
export const MAX_IDEAS = 8;
const MAX_ANSWERS = 5;
const TINT = /^#[0-9A-Fa-f]{6}$/;

export type PalaceCheck = { ok: true; palace: Palace } | { ok: false; reason: string };

const isObject = (v: unknown): v is Record<string, unknown> => v !== null && typeof v === "object" && !Array.isArray(v);
const str = (v: unknown): string | undefined => (typeof v === "string" ? v : undefined);

export function checkPalace(value: unknown, requestedTopic: string): PalaceCheck {
  if (!isObject(value)) return { ok: false, reason: "palace is not an object" };
  const ideasIn = value.ideas;
  if (!Array.isArray(ideasIn)) return { ok: false, reason: "palace has no ideas" };
  if (ideasIn.length < MIN_IDEAS || ideasIn.length > MAX_IDEAS)
    return { ok: false, reason: `palace has ${ideasIn.length} ideas (expected ${MIN_IDEAS}-${MAX_IDEAS})` };

  const ideas: Idea[] = [];
  for (const [i, raw] of ideasIn.entries()) {
    if (!isObject(raw) || !isObject(raw.object) || !isObject(raw.recall))
      return { ok: false, reason: `idea ${i + 1} is missing its object or recall answers` };
    const order = raw.order;
    if (typeof order !== "number" || !Number.isInteger(order) || order < 1 || order > MAX_IDEAS)
      return { ok: false, reason: `idea ${i + 1} has order ${String(order)} (expected 1-${MAX_IDEAS})` };
    const title = str(raw.title)?.trim();
    const summary = str(raw.summary)?.trim();
    if (!title || !summary) return { ok: false, reason: `idea ${i + 1} has no title or summary` };

    const answersIn = raw.recall.answers;
    const answers = Array.isArray(answersIn)
      ? answersIn.filter((a): a is string => typeof a === "string").map((a) => a.trim().toLowerCase()).filter((a) => a !== "")
      : [];
    if (answers.length === 0) return { ok: false, reason: `idea ${i + 1} has no recall answers` };

    const obj = raw.object;
    const scaleIn = typeof obj.scale === "number" && Number.isFinite(obj.scale) ? obj.scale : 0;
    const tint = str(obj.tint);
    ideas.push({
      order,
      title,
      summary,
      object: {
        libraryKey: str(obj.libraryKey)?.trim() || "none",
        why: str(obj.why) ?? "",
        generatePrompt: str(obj.generatePrompt) ?? "",
        ...(tint !== undefined && TINT.test(tint) ? { tint } : {}),
        scale: scaleIn <= 0 ? 1 : Math.min(2, Math.max(0.2, scaleIn)),
      },
      recall: { answers: [...new Set(answers)].slice(0, MAX_ANSWERS) },
    });
  }

  // Stations are placed by order: keep Claude's sequence, numbered 1..n with no gaps or repeats.
  ideas.sort((a, b) => a.order - b.order);
  ideas.forEach((idea, i) => (idea.order = i + 1));

  const topic = str(value.topic)?.trim() || requestedTopic;
  const title = str(value.title)?.trim() || topic;
  return { ok: true, palace: { topic, title, ideas } };
}
