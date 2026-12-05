import { Component, computed, input } from '@angular/core';

export interface Segment {
  kind: 'text' | 'tag' | 'url' | 'mention';
  value: string;
}

const TOKEN = /(#[\p{L}\p{N}_]+|@[\w.]+|https?:\/\/[^\s]+)/gu;

/** Splits post text into plain text, hashtags, mentions and URLs, without using innerHTML. */
export function tokenize(text: string): Segment[] {
  const out: Segment[] = [];
  let last = 0;
  for (const m of text.matchAll(TOKEN)) {
    const i = m.index ?? 0;
    if (i > last) out.push({ kind: 'text', value: text.slice(last, i) });
    const v = m[0];
    out.push({ kind: v.startsWith('#') ? 'tag' : v.startsWith('@') ? 'mention' : 'url', value: v });
    last = i + v.length;
  }
  if (last < text.length) out.push({ kind: 'text', value: text.slice(last) });
  return out;
}

/**
 * Renders post text with platform-styled hashtags/links.
 * `linksClickable=false` mimics Instagram, where caption URLs are plain text.
 */
@Component({
  selector: 'app-rich-text',
  template: `@for (s of segments(); track $index) {@switch (s.kind) {@case ('text') {<span>{{ s.value }}</span>}@case ('url') {@if (linksClickable()) {<a class="lnk" [href]="s.value" target="_blank" rel="noopener noreferrer">{{ s.value }}</a>} @else {<span>{{ s.value }}</span>}}@default {<span class="lnk">{{ s.value }}</span>}}}`,
  styles: `
    :host { white-space: pre-wrap; word-break: break-word; }
    .lnk { color: var(--link-color, #00376b); text-decoration: none; }
  `,
})
export class RichTextComponent {
  readonly text = input.required<string>();
  readonly linksClickable = input(true);
  readonly segments = computed(() => tokenize(this.text()));
}
