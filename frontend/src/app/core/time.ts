/**
 * Time display helpers. Scheduled times are stored as an exact UTC instant plus the IANA zone the user chose,
 * and are always shown in that zone with the zone named. Nothing is converted to the browser's own zone.
 */

const dateFmt = (zone: string) => new Intl.DateTimeFormat('en-US', { timeZone: zone, weekday: 'short', month: 'short', day: 'numeric' });
const timeFmt = (zone: string) => new Intl.DateTimeFormat('en-US', { timeZone: zone, hour: 'numeric', minute: '2-digit' });
const ymdFmt = (zone: string) => new Intl.DateTimeFormat('en-CA', { timeZone: zone, year: 'numeric', month: '2-digit', day: '2-digit' });

/** Valid IANA zone, or UTC if the id is unknown to this browser. */
export function safeZone(zone: string | null | undefined): string {
  if (!zone) return 'UTC';
  try {
    new Intl.DateTimeFormat('en-US', { timeZone: zone });
    return zone;
  } catch {
    return 'UTC';
  }
}

/** "GMT+5:30" for the zone at that instant. */
export function zoneOffsetLabel(iso: string, zone: string): string {
  const parts = new Intl.DateTimeFormat('en-US', { timeZone: safeZone(zone), timeZoneName: 'shortOffset' }).formatToParts(new Date(iso));
  return parts.find((p) => p.type === 'timeZoneName')?.value ?? '';
}

export interface ZonedDisplay {
  /** "Tomorrow", "Today" or "Sat, Dec 5" */
  day: string;
  /** "8:00 AM" */
  time: string;
  /** "Asia/Kolkata (GMT+5:30)" */
  zone: string;
}

export function formatInZone(iso: string, zone: string | null | undefined, now: Date = new Date()): ZonedDisplay {
  const z = safeZone(zone);
  const date = new Date(iso);
  const today = ymdFmt(z).format(now);
  const target = ymdFmt(z).format(date);
  const tomorrow = ymdFmt(z).format(new Date(now.getTime() + 24 * 3600 * 1000));

  const day = target === today ? 'Today' : target === tomorrow ? 'Tomorrow' : dateFmt(z).format(date);
  return { day, time: timeFmt(z).format(date), zone: `${z} (${zoneOffsetLabel(iso, z)})` };
}

/** Hour (0-23) in a zone, for greetings. */
export function hourInZone(zone: string | null | undefined, now: Date = new Date()): number {
  const h = new Intl.DateTimeFormat('en-US', { timeZone: safeZone(zone), hour: 'numeric', hourCycle: 'h23' }).format(now);
  return Number.parseInt(h, 10);
}

/** "Nov 27" for a yyyy-MM-dd date string, without any time zone shifting. */
export function shortDate(ymd: string): string {
  const [y, m, d] = ymd.split('-').map(Number);
  return new Intl.DateTimeFormat('en-US', { timeZone: 'UTC', month: 'short', day: 'numeric' }).format(new Date(Date.UTC(y, m - 1, d)));
}

// ---------- picking and converting wall-clock times ----------

const partsFmt = (zone: string) =>
  new Intl.DateTimeFormat('en-US', { timeZone: zone, hourCycle: 'h23', year: 'numeric', month: '2-digit', day: '2-digit', hour: '2-digit', minute: '2-digit', second: '2-digit' });

/** The clock reading in a zone at an instant. */
function wallParts(date: Date, zone: string) {
  const m: Record<string, number> = {};
  for (const p of partsFmt(zone).formatToParts(date)) if (p.type !== 'literal') m[p.type] = Number(p.value);
  return { y: m['year'], mo: m['month'], d: m['day'], h: m['hour'] % 24, mi: m['minute'], s: m['second'] };
}

const pad = (n: number) => String(n).padStart(2, '0');

/** yyyy-MM-dd of an instant as it falls in a zone. */
export function ymdInZone(when: string | Date, zone: string | null | undefined): string {
  return ymdFmt(safeZone(zone)).format(typeof when === 'string' ? new Date(when) : when);
}

/** The date and time to show in the pickers for an instant, read on the clock of a zone. */
export function localInputs(iso: string, zone: string | null | undefined): { date: string; time: string } {
  const p = wallParts(new Date(iso), safeZone(zone));
  return { date: `${p.y}-${pad(p.mo)}-${pad(p.d)}`, time: `${pad(p.h)}:${pad(p.mi)}` };
}

export type WallResult =
  | { ok: true; instant: Date }
  | { ok: false; reason: 'invalid' | 'gap' | 'ambiguous' };

/**
 * The exact instant for "this date and time on the clock in this zone". Says so (instead of guessing) when the
 * time doesn't exist (clocks skip forward) or happens twice (clocks go back). The server checks the same things.
 */
export function wallToInstant(date: string, time: string, zone: string): WallResult {
  const d = /^(\d{4})-(\d{2})-(\d{2})$/.exec(date);
  const t = /^(\d{2}):(\d{2})$/.exec(time);
  if (!d || !t) return { ok: false, reason: 'invalid' };
  const z = safeZone(zone);
  const wall = Date.UTC(+d[1], +d[2] - 1, +d[3], +t[1], +t[2]);
  if (Number.isNaN(wall)) return { ok: false, reason: 'invalid' };

  const offsetAt = (ms: number) => {
    const p = wallParts(new Date(ms), z);
    return Date.UTC(p.y, p.mo - 1, p.d, p.h, p.mi, p.s) - Math.floor(ms / 1000) * 1000;
  };
  const guesses = new Set([wall - offsetAt(wall - 86_400_000), wall - offsetAt(wall + 86_400_000)]);
  const fits = [...guesses].filter((ms) => offsetAt(ms) === wall - ms);
  if (fits.length === 0) return { ok: false, reason: 'gap' };
  if (fits.length > 1) return { ok: false, reason: 'ambiguous' };
  return { ok: true, instant: new Date(fits[0]) };
}

/** "7 PM" for 19. 24 is midnight. */
export function hourLabel(hour: number): string {
  return `${hour % 12 === 0 ? 12 : hour % 12} ${hour % 24 < 12 ? 'AM' : 'PM'}`;
}
