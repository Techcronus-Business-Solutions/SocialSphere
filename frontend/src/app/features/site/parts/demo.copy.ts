/**
 * The words behind the hero demo. This is a small sample writer that runs in the browser (nothing is sent anywhere):
 * it picks a kind of post from the idea and fills in a short template. It is labeled "Example" wherever it shows.
 * In the app itself the draft is written by the AI from the full brief.
 */
export type Kind = 'menu' | 'sale' | 'opening' | 'event' | 'general';
export type Platform = 'instagram' | 'facebook';

export interface Seg {
  cls: 'hook' | 'cap' | 'cta' | 'tags';
  text: string;
}

export interface Example {
  label: string;
  icon: string;
  idea: string;
}

export const DEFAULT_BUSINESS = 'Maple & Bean Coffee';

export const EXAMPLES: Example[] = [
  { label: 'New menu', icon: 'restaurant_menu', idea: 'Our new autumn menu: pumpkin cortado, maple oat latte and spiced chai' },
  { label: 'Weekend sale', icon: 'sell', idea: 'Weekend sale: 20% off everything in the shop, Saturday and Sunday only' },
  { label: 'Workshop', icon: 'palette', idea: 'A hands-on latte art workshop this Saturday at 10am, six seats left' },
  { label: 'Grand opening', icon: 'storefront', idea: 'We are opening our second shop on Main Street this Friday' },
];

const RULES: [Kind, RegExp][] = [
  ['sale', /\b(sale|discount|deal|deals|offer|promo|clearance|coupon|black friday)\b|\d+\s*%/i],
  ['opening', /\b(open|opens|opening|launch|launching|launches|coming soon|now open)\b|new (shop|store|location|branch|studio)/i],
  ['event', /\b(event|workshop|class|course|webinar|meet ?up|tasting|session|talk|party|festival|live)\b/i],
  ['menu', /\b(menu|dish|dishes|recipe|coffee|latte|brunch|special|specials|flavou?rs?|seasonal|autumn|winter|spring|summer|food|drinks?|bake|baked|cake)\b/i],
];

export function classify(idea: string): Kind {
  for (const [kind, rule] of RULES) if (rule.test(idea)) return kind;
  return 'general';
}

interface Pack {
  hook: string;
  follow: string;
  cta: string;
  tags: string[];
}

const PACKS: Record<Kind, Pack> = {
  menu: { hook: 'Something is brewing.', follow: 'We tested every recipe for weeks, and it is finally ready for you.', cta: 'Stop by this week and tell us your favourite.', tags: ['newmenu', 'freshlymade'] },
  sale: { hook: 'This weekend only.', follow: 'It won’t last, so pick your favourites early.', cta: 'Tap the link in our bio to shop the sale.', tags: ['weekendsale', 'shopsmall'] },
  event: { hook: 'Save the date.', follow: 'Bring a friend, ask anything and leave with something you made.', cta: 'Places are limited. Message us to reserve yours.', tags: ['workshop', 'learnsomethingnew'] },
  opening: { hook: 'We’re opening our doors.', follow: 'Thank you for every visit, share and kind word that got us here.', cta: 'Come and say hello. We’d love to meet you.', tags: ['grandopening', 'shoplocal'] },
  general: { hook: 'Here’s something worth sharing.', follow: 'We’d love to hear what you think.', cta: 'Tell us in the comments.', tags: ['smallbusiness', 'community'] },
};

/** Tidies what the visitor typed so it reads as a sentence: one line, capital first letter, no trailing punctuation. */
export function tidy(raw: string): string {
  let s = raw.replace(/\s+/g, ' ').trim();
  if (s.length > 150) {
    s = s.slice(0, 150);
    const cut = s.lastIndexOf(' ');
    if (cut > 60) s = s.slice(0, cut);
  }
  s = s.replace(/[\s.!?…:;,\-–—]+$/u, '');
  return s ? s.charAt(0).toUpperCase() + s.slice(1) : '';
}

export function businessTag(business: string): string {
  return business.toLowerCase().replace(/[^a-z0-9]+/g, '').slice(0, 24);
}

/** The pieces of a draft, in the order they appear in the post, written for one platform. */
export function build(idea: string, platform: Platform, business: string): { kind: Kind; segs: Seg[] } {
  const kind = classify(idea);
  const p = PACKS[kind];
  const line = tidy(idea);
  const own = businessTag(business);
  if (platform === 'instagram') {
    const tags = [...p.tags, ...(own ? [own] : [])].map((t) => `#${t}`).join(' ');
    return {
      kind,
      segs: [
        { cls: 'hook', text: p.hook },
        { cls: 'cap', text: `${line}. ${p.follow}` },
        { cls: 'cta', text: p.cta },
        { cls: 'tags', text: tags },
      ],
    };
  }
  return {
    kind,
    segs: [
      { cls: 'cap', text: `${p.hook} ${line}. ${p.follow}` },
      { cls: 'cta', text: p.cta },
      { cls: 'tags', text: `#${p.tags[0]}` },
    ],
  };
}

/** Characters in the finished post, counting the blank line between paragraphs. */
export function length(segs: Seg[]): number {
  return segs.reduce((n, s) => n + s.text.length, 0) + Math.max(0, segs.length - 1) * 2;
}
