import { StickerKind, StoryBackground, StoryElement, StorySlide } from './models';

/** The same limits the server enforces, so the editor can say "full" before the server has to. */
export const STORY_LIMITS = { elementsPerSlide: 12, stickersPerSlide: 4, text: 280, question: 120, option: 40, label: 40, url: 500 };

/** The colour schemes the AI writer uses. Picking one here gives a slide the same look. */
export interface StoryTheme { name: string; label: string; from: string; to: string; angle: number; text: string }
export const STORY_THEMES: StoryTheme[] = [
  { name: 'sunset', label: 'Sunset', from: '#ea580c', to: '#be185d', angle: 160, text: '#ffffff' },
  { name: 'ocean', label: 'Ocean', from: '#0369a1', to: '#4338ca', angle: 165, text: '#ffffff' },
  { name: 'forest', label: 'Forest', from: '#15803d', to: '#064e3b', angle: 170, text: '#ffffff' },
  { name: 'berry', label: 'Berry', from: '#7c3aed', to: '#be185d', angle: 150, text: '#ffffff' },
  { name: 'midnight', label: 'Midnight', from: '#0f172a', to: '#3730a3', angle: 165, text: '#ffffff' },
  { name: 'cream', label: 'Cream', from: '#fef3c7', to: '#fdba74', angle: 160, text: '#3b2410' },
  { name: 'coffee', label: 'Coffee', from: '#78350f', to: '#451a03', angle: 170, text: '#ffffff' },
  { name: 'mint', label: 'Mint', from: '#99f6e4', to: '#bef264', angle: 160, text: '#134e4a' },
];

export const TEXT_COLORS = ['#ffffff', '#111111', '#fde047', '#fb7185', '#38bdf8', '#4ade80'];

export const STICKER_KINDS: { kind: StickerKind; label: string; icon: string; hint: string }[] = [
  { kind: 'poll', label: 'Poll', icon: 'poll', hint: 'Two answers people tap' },
  { kind: 'quiz', label: 'Quiz', icon: 'quiz', hint: '2 to 4 answers, one right' },
  { kind: 'question', label: 'Question box', icon: 'help', hint: 'People type a reply' },
  { kind: 'slider', label: 'Emoji slider', icon: 'tune', hint: 'Slide to react' },
  { kind: 'link', label: 'Link', icon: 'link', hint: 'A button that opens a web address' },
];

export function newId(prefix: 's' | 'e'): string {
  const bytes = new Uint8Array(4);
  crypto.getRandomValues(bytes);
  return prefix + Array.from(bytes, (b) => b.toString(16).padStart(2, '0')).join('');
}

export function themeBackground(name: string): StoryBackground {
  const t = STORY_THEMES.find((x) => x.name === name) ?? STORY_THEMES[0];
  return { type: 'gradient', color: t.from, from: t.from, to: t.to, angle: t.angle, theme: t.name };
}

export function blankSlide(theme = 'berry'): StorySlide {
  return { id: newId('s'), background: themeBackground(theme), elements: [] };
}

/** Which of black or white reads better on the colour. */
export function contrastOn(hex: string | null | undefined): string {
  const m = /^#([0-9a-f]{6})$/i.exec(hex ?? '');
  if (!m) return '#111111';
  const n = parseInt(m[1], 16);
  const lin = (c: number) => (c /= 255) <= 0.03928 ? c / 12.92 : Math.pow((c + 0.055) / 1.055, 2.4);
  const lum = 0.2126 * lin((n >> 16) & 255) + 0.7152 * lin((n >> 8) & 255) + 0.0722 * lin(n & 255);
  return lum > 0.4 ? '#111111' : '#ffffff';
}

export function newText(text = 'Your text', y = 0.4): StoryElement {
  return { id: newId('e'), type: 'text', x: 0.1, y, w: 0.8, text, fontSize: 0.07, color: '#ffffff', weight: 800, align: 'center', style: 'plain' };
}

export function newSticker(kind: StickerKind, y = 0.6): StoryElement {
  const base: StoryElement = { id: newId('e'), type: 'sticker', kind, x: 0.1, y, w: 0.8 };
  switch (kind) {
    case 'poll': return { ...base, question: 'Which do you prefer?', options: ['Option A', 'Option B'] };
    case 'quiz': return { ...base, question: 'Test your guess', options: ['Answer A', 'Answer B', 'Answer C'], correctIndex: 0 };
    case 'question': return { ...base, question: 'Ask me anything', y: Math.min(y, 0.62) };
    case 'slider': return { ...base, question: 'How much do you love it?', emoji: '😍', w: 0.7, x: 0.15 };
    case 'link': return { ...base, label: 'Learn more', url: 'https://', w: 0.6, x: 0.2 };
  }
}

/**
 * A top edge for something new that doesn't land right on top of what is already on the slide:
 * the preferred spot if it is free, otherwise the nearest free step below it, then above it.
 */
export function freeY(existing: StoryElement[], preferred: number, step = 0.12): number {
  const free = (y: number) => existing.every((e) => Math.abs(e.y - y) >= step);
  const tries: number[] = [preferred];
  for (let y = preferred + step; y <= 0.7; y += step) tries.push(y);
  for (let y = preferred - step; y >= 0.08; y -= step) tries.push(y);
  return round3(tries.find(free) ?? preferred);
}

function round3(n: number): number {
  return Math.round(n * 1000) / 1000;
}

/** A short name for an element, for screen readers and the "selected" label. */
export function describeElement(e: StoryElement): string {
  if (e.type === 'text') return `Text: ${(e.text ?? '').slice(0, 40)}`;
  const names: Record<StickerKind, string> = { poll: 'Poll', quiz: 'Quiz', question: 'Question box', slider: 'Emoji slider', link: 'Link' };
  return `${names[e.kind as StickerKind] ?? 'Sticker'}: ${(e.question ?? e.label ?? '').slice(0, 40)}`;
}

export function clamp(v: number, min: number, max: number): number {
  return Math.min(Math.max(v, min), max);
}
