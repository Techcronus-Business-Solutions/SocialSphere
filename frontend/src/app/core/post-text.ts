/**
 * The one rule for turning a post's parts into the text that gets published: hook, caption, call to action
 * and hashtags, each separated by a blank line. The backend (PostText.Compose) uses the same rule, so what the
 * composer previews is what is stored and, later, published.
 */
export function composeText(hook: string | null | undefined, caption: string, callToAction: string | null | undefined, hashtags: readonly string[]): string {
  return [hook, caption, callToAction, hashtags.join(' ')]
    .map((p) => (p ?? '').trim())
    .filter((p) => p.length > 0)
    .join('\n\n');
}

const MAX_TAG_LENGTH = 60;

/** One "#", letters, digits and underscores only. Returns null when nothing usable is left. */
export function normalizeHashtag(raw: string): string | null {
  const core = raw.trim().replace(/^#+/, '').replace(/[^\p{L}\p{N}_]/gu, '').slice(0, MAX_TAG_LENGTH);
  return core ? '#' + core : null;
}

/** Splits pasted or typed text ("#a #b, c") into clean, unique hashtags, ignoring case when comparing. */
export function parseHashtags(input: string, existing: readonly string[] = [], max = 30): string[] {
  const seen = new Set(existing.map((t) => t.toLowerCase()));
  const out: string[] = [];
  for (const piece of input.split(/[\s,]+/)) {
    const tag = normalizeHashtag(piece);
    if (!tag || seen.has(tag.toLowerCase())) continue;
    if (existing.length + out.length >= max) break;
    seen.add(tag.toLowerCase());
    out.push(tag);
  }
  return out;
}

/** Number of UTF-16 code units, which is what the backend counts and what JavaScript's length reports. */
export const textLength = (s: string): number => s.length;
