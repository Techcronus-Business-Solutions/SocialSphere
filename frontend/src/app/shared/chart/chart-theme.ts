import { SocialPlatform } from '../../core/models';

/**
 * Colors for the charts, read from the CSS custom properties in styles.scss so there is one place to change them.
 * Each platform keeps its color in every chart (color follows the entity, never its rank), and the same two colors
 * are named in the legend, so no chart depends on color alone.
 */
export interface ChartTheme {
  surface: string;
  grid: string;
  axisText: string;
  ink: string;
  platform: Record<SocialPlatform, string>;
  /** Marks for all platforms together. */
  all: string;
  /** Bars that give context rather than the answer. */
  quiet: string;
}

export function readChartTheme(): ChartTheme {
  const css = typeof document === 'undefined' ? null : getComputedStyle(document.documentElement);
  const v = (name: string, fallback: string) => css?.getPropertyValue(name).trim() || fallback;
  return {
    surface: v('--surface', '#ffffff'),
    grid: v('--chart-grid', '#e8ebef'),
    axisText: v('--chart-axis', '#5d6673'),
    ink: v('--text', '#1b1f24'),
    platform: { Instagram: v('--series-instagram', '#257de0'), Facebook: v('--series-facebook', '#f47230') },
    all: v('--series-all', '#3d4b5c'),
    quiet: v('--chart-quiet', '#c9d0d9'),
  };
}

export function prefersReducedMotion(): boolean {
  return typeof matchMedia === 'function' && matchMedia('(prefers-reduced-motion: reduce)').matches;
}

/** 1,234 below ten thousand, 12.3K above, so one axis never mixes styles. */
export function compactNumber(n: number, reachesCompact: boolean): string {
  if (!reachesCompact) return new Intl.NumberFormat('en-US').format(n);
  return new Intl.NumberFormat('en-US', { notation: 'compact', maximumFractionDigits: 1 }).format(n);
}
