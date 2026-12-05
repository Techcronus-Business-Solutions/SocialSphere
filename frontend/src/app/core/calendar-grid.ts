/** Calendar date arithmetic on plain yyyy-MM-dd strings. No time zones are involved, so nothing can shift by a day. */
export type Ymd = string;

const utc = (ymd: Ymd) => {
  const [y, m, d] = ymd.split('-').map(Number);
  return new Date(Date.UTC(y, m - 1, d));
};
const toYmd = (d: Date): Ymd => d.toISOString().slice(0, 10);

export const addDays = (ymd: Ymd, n: number): Ymd => {
  const d = utc(ymd);
  d.setUTCDate(d.getUTCDate() + n);
  return toYmd(d);
};

/** First day of the month n months away. */
export const addMonths = (ymd: Ymd, n: number): Ymd => {
  const d = utc(ymd);
  return toYmd(new Date(Date.UTC(d.getUTCFullYear(), d.getUTCMonth() + n, 1)));
};

export const startOfMonth = (ymd: Ymd): Ymd => ymd.slice(0, 8) + '01';
export const endOfMonth = (ymd: Ymd): Ymd => addDays(addMonths(ymd, 1), -1);
export const sameMonth = (a: Ymd, b: Ymd): boolean => a.slice(0, 7) === b.slice(0, 7);

/** The Sunday on or before a date. */
export const weekStart = (ymd: Ymd): Ymd => addDays(ymd, -utc(ymd).getUTCDay());

export const weekDays = (ymd: Ymd): Ymd[] => Array.from({ length: 7 }, (_, i) => addDays(weekStart(ymd), i));

/** Whole weeks (Sunday to Saturday) that cover the month. */
export function monthGrid(ymd: Ymd): Ymd[][] {
  const first = weekStart(startOfMonth(ymd));
  const last = addDays(weekStart(endOfMonth(ymd)), 6);
  const weeks: Ymd[][] = [];
  for (let day = first; day <= last; day = addDays(day, 7)) weeks.push(Array.from({ length: 7 }, (_, i) => addDays(day, i)));
  return weeks;
}

const fmt = (opts: Intl.DateTimeFormatOptions) => new Intl.DateTimeFormat('en-US', { timeZone: 'UTC', ...opts });
const monthFmt = fmt({ month: 'long', year: 'numeric' });
const rangeFmt = fmt({ month: 'short', day: 'numeric' });
const longFmt = fmt({ weekday: 'long', month: 'long', day: 'numeric' });
const weekdayFmt = fmt({ weekday: 'short' });

export const monthTitle = (ymd: Ymd): string => monthFmt.format(utc(ymd));
export const weekTitle = (ymd: Ymd): string => {
  const days = weekDays(ymd);
  return `${rangeFmt.format(utc(days[0]))} – ${rangeFmt.format(utc(days[6]))}, ${utc(days[6]).getUTCFullYear()}`;
};
export const longDay = (ymd: Ymd): string => longFmt.format(utc(ymd));
export const dayNumber = (ymd: Ymd): number => Number(ymd.slice(8, 10));
export const WEEKDAYS: string[] = weekDays('2026-11-29').map((d) => weekdayFmt.format(utc(d)));
