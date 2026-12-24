import { NgTemplateOutlet } from '@angular/common';
import { Component, DestroyRef, computed, effect, inject, signal, untracked } from '@angular/core';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatTooltipModule } from '@angular/material/tooltip';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import type { ChartConfiguration, Plugin } from 'chart.js';
import { Observable } from 'rxjs';
import { ApiService, errorMessage } from '../../core/api.service';
import { Analytics, AnalyticsDays, MetricTotals, PLATFORMS, PostKind, SocialPlatform, TopPost } from '../../core/models';
import { formatInZone, hourLabel, shortDate } from '../../core/time';
import { ChartComponent } from '../../shared/chart/chart.component';
import { ChartTheme, compactNumber, prefersReducedMotion, readChartTheme } from '../../shared/chart/chart-theme';
import { MediaImageComponent } from '../../shared/media-image.component';
import { RemoteImageComponent } from '../../shared/remote-image.component';
import { ToastService } from '../../core/toast.service';
import { StatsChannelsComponent } from './stats-channels.component';

type MetricKey = 'reach' | 'impressions' | 'engagements' | 'followersGained' | 'clicks';

const REACH = { key: 'reach' as const, label: 'Reach', unit: 'people reached' };
const ENGAGEMENTS = { key: 'engagements' as const, label: 'Engagements', unit: 'interactions' };
const FOLLOWERS = { key: 'followersGained' as const, label: 'Followers gained', unit: 'new followers' };
const VIEWS = { key: 'impressions' as const, label: 'Views', unit: 'times your content was shown' };
const CLICKS = { key: 'clicks' as const, label: 'Clicks', unit: 'link clicks' };

/** Facebook and Instagram report views for every day, but clicks only for some things, so real numbers show views instead. */
const SAMPLE_METRICS: { key: MetricKey; label: string; unit: string }[] = [REACH, ENGAGEMENTS, FOLLOWERS, CLICKS];
const REAL_METRICS: { key: MetricKey; label: string; unit: string }[] = [REACH, VIEWS, ENGAGEMENTS, FOLLOWERS];

const KINDS: Record<PostKind, string | null> = { photo: null, album: 'Several pictures', video: 'Video', reel: 'Reel', story: 'Story', text: 'Text only' };

const DAY_OPTIONS: AnalyticsDays[] = [7, 14, 30];
const WEEKDAY_SHORT: Record<string, string> = {
  Monday: 'Mon', Tuesday: 'Tue', Wednesday: 'Wed', Thursday: 'Thu', Friday: 'Fri', Saturday: 'Sat', Sunday: 'Sun',
};

interface Delta {
  tone: 'up' | 'down' | 'flat';
  icon: string;
  text: string;
  /** The full sentence for screen readers. */
  spoken: string;
}

interface Kpi {
  key: string;
  label: string;
  value: string;
  detail: string;
  delta: Delta | null;
}

const num = (n: number) => new Intl.NumberFormat('en-US').format(Math.round(n));
const pct = (rate: number) => `${(rate * 100).toFixed(1)}%`;

/**
 * Analytics: reach, engagement and follower trends for the last 7, 14 or 30 days, a weekday pattern, the posts that
 * did best and the times of day that worked, with a table view of every chart. The numbers come from the connected accounts;
 * until there are any, sample numbers are labeled as sample wherever they appear.
 */
@Component({
  selector: 'app-analytics-page',
  imports: [RouterLink, MatIconModule, MatProgressSpinnerModule, MatTooltipModule, ChartComponent, MediaImageComponent, RemoteImageComponent, StatsChannelsComponent, NgTemplateOutlet],
  templateUrl: './analytics.page.html',
  styleUrl: './analytics.page.scss',
})
export class AnalyticsPage {
  private readonly api = inject(ApiService);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);

  protected readonly dayOptions = DAY_OPTIONS;
  protected readonly platformOptions = PLATFORMS;
  private readonly toast = inject(ToastService);
  private timer: ReturnType<typeof setTimeout> | null = null;
  protected readonly metrics = computed(() => (this.real() ? REAL_METRICS : SAMPLE_METRICS));
  /** The numbers come from a connected account. */
  protected readonly real = computed(() => { const a = this.data(); return !!a && !a.isSample && (a.hasData || a.topPosts.length > 0); });

  protected readonly days = signal<AnalyticsDays>(this.initialDays());
  protected readonly platform = signal<SocialPlatform | null>(this.initialPlatform());
  protected readonly metric = signal<MetricKey>('reach');
  protected readonly view = signal<'charts' | 'tables'>('charts');

  protected readonly data = signal<Analytics | null>(null);
  protected readonly loading = signal(true);
  protected readonly error = signal<string | null>(null);
  private seq = 0;

  protected readonly metricInfo = computed(() => this.metrics().find((m) => m.key === this.metric()) ?? REACH);

  constructor() {
    effect(() => {
      const days = this.days();
      const platform = this.platform();
      untracked(() => this.load(days, platform));
    });
    inject(DestroyRef).onDestroy(() => { if (this.timer) clearTimeout(this.timer); });
  }

  // ------------------------------------------------------------------ loading and filters

  private initialDays(): AnalyticsDays {
    const n = Number(this.route.snapshot.queryParamMap.get('days'));
    return (DAY_OPTIONS as number[]).includes(n) ? (n as AnalyticsDays) : 30;
  }

  private initialPlatform(): SocialPlatform | null {
    const p = this.route.snapshot.queryParamMap.get('platform');
    return PLATFORMS.find((x) => x === p) ?? null;
  }

  protected load(days = this.days(), platform = this.platform()): void {
    const mine = ++this.seq;
    this.loading.set(true);
    this.error.set(null);
    this.api.analytics(days, platform).subscribe({
      next: (a) => {
        if (mine !== this.seq) return;
        const was = this.data()?.updating;
        this.data.set(a);
        this.loading.set(false);
        if (a.updating) this.lookAgain();
        else if (was) this.toast.show(a.channels.some((c) => c.note) ? 'Updated. See the note next to the account.' : 'Your numbers are up to date.', 'success');
      },
      error: (e) => {
        if (mine !== this.seq) return;
        this.error.set(errorMessage(e));
        this.loading.set(false);
      },
    });
  }

  /** New numbers are on their way: look again every couple of seconds until they are here. */
  private lookAgain(): void {
    if (this.timer) return;
    this.timer = setTimeout(() => {
      this.timer = null;
      const mine = this.seq;
      this.api.analytics(this.days(), this.platform()).subscribe({
        next: (a) => {
          if (mine !== this.seq) return;
          this.data.set(a);
          if (a.updating) this.lookAgain();
          else this.toast.show(a.channels.some((c) => c.note) ? 'Updated. See the note next to the account.' : 'Your numbers are up to date.', 'success');
        },
        error: () => this.lookAgain(),
      });
    }, 2500);
  }

  protected update(): void {
    this.api.updateStats().subscribe({
      next: () => { this.data.update((a) => (a ? { ...a, updating: true } : a)); this.lookAgain(); },
      error: (e) => this.toast.show(errorMessage(e), 'error'),
    });
  }

  protected setDays(d: AnalyticsDays): void {
    if (d === this.days()) return;
    this.days.set(d);
    this.syncUrl();
  }

  protected setPlatform(p: SocialPlatform | null): void {
    if (p === this.platform()) return;
    this.platform.set(p);
    this.syncUrl();
  }

  private syncUrl(): void {
    void this.router.navigate([], {
      relativeTo: this.route,
      queryParams: { days: this.days() === 30 ? null : this.days(), platform: this.platform() },
      queryParamsHandling: 'merge',
      replaceUrl: true,
    });
  }

  // ------------------------------------------------------------------ labels

  protected readonly rangeLabel = computed(() => {
    const a = this.data();
    return a ? `${shortDate(a.from)} – ${shortDate(a.to)}` : '';
  });

  protected readonly previousLabel = computed(() => {
    const a = this.data();
    return a?.previousFrom && a.previousTo ? `${shortDate(a.previousFrom)} – ${shortDate(a.previousTo)}` : null;
  });

  /** How many days ago the newest numbers are, when they are older than yesterday. */
  protected readonly staleNote = computed(() => {
    const a = this.data();
    if (!a?.isStale || !a.latestDataDate) return null;
    const today = new Intl.DateTimeFormat('en-CA', { timeZone: a.timeZone, year: 'numeric', month: '2-digit', day: '2-digit' }).format(new Date());
    const ago = Math.round((Date.parse(today) - Date.parse(a.latestDataDate)) / 86_400_000);
    return `The newest numbers are from ${shortDate(a.latestDataDate)}, ${ago} days ago.`;
  });

  // ------------------------------------------------------------------ KPI tiles

  protected readonly kpis = computed<Kpi[]>(() => {
    const a = this.data();
    if (!a?.hasData) return [];
    const t = a.totals;
    const c = a.changes;
    const vs = `vs previous ${a.days} days`;
    const percent = (label: string, v: number | null | undefined) => this.percentDelta(label, v, a.days);
    return [
      { key: 'reach', label: 'Reach', value: num(t.reach), detail: vs, delta: c ? percent('Reach', c.reachPercent) : null },
      ...(this.real() ? [{ key: 'views', label: 'Views', value: num(t.impressions), detail: vs, delta: c ? percent('Views', c.impressionsPercent) : null }] : []),
      {
        key: 'rate', label: 'Engagement rate', value: pct(t.engagementRate), detail: vs,
        delta: c ? this.pointsDelta(c.engagementRatePoints, a.days) : null,
      },
      { key: 'engagements', label: 'Engagements', value: num(t.engagements), detail: vs, delta: c ? percent('Engagements', c.engagementsPercent) : null },
      { key: 'followers', label: 'Followers gained', value: num(t.followersGained), detail: vs, delta: c ? percent('Followers gained', c.followersGainedPercent) : null },
      ...(this.real() ? [] : [{ key: 'clicks', label: 'Clicks', value: num(t.clicks), detail: vs, delta: c ? percent('Clicks', c.clicksPercent) : null }]),
    ];
  });

  private percentDelta(label: string, v: number | null | undefined, days: number): Delta | null {
    if (v === null || v === undefined) return null;
    if (Math.abs(v) < 0.05) return { tone: 'flat', icon: 'trending_flat', text: 'No change', spoken: `${label}: no change compared with the previous ${days} days` };
    const up = v > 0;
    const text = `${Math.abs(v).toFixed(1)}%`;
    return { tone: up ? 'up' : 'down', icon: up ? 'arrow_upward' : 'arrow_downward', text, spoken: `${label}: ${up ? 'up' : 'down'} ${text} compared with the previous ${days} days` };
  }

  private pointsDelta(v: number | null | undefined, days: number): Delta | null {
    if (v === null || v === undefined) return null;
    if (Math.abs(v) < 0.05) return { tone: 'flat', icon: 'trending_flat', text: 'No change', spoken: `Engagement rate: no change compared with the previous ${days} days` };
    const up = v > 0;
    const text = `${Math.abs(v).toFixed(1)} pts`;
    return { tone: up ? 'up' : 'down', icon: up ? 'arrow_upward' : 'arrow_downward', text, spoken: `Engagement rate: ${up ? 'up' : 'down'} ${text} compared with the previous ${days} days` };
  }

  // ------------------------------------------------------------------ trend chart

  /** The platforms that have points, in the app's usual order, each with one value per date. */
  private readonly trend = computed(() => {
    const a = this.data();
    if (!a?.hasData) return null;
    const key = this.metric();
    const dates = [...new Set(a.daily.map((p) => p.date))].sort();
    const series = PLATFORMS.filter((pl) => a.daily.some((p) => p.platform === pl)).map((pl) => {
      const byDate = new Map(a.daily.filter((p) => p.platform === pl).map((p) => [p.date, p[key]]));
      return { platform: pl, values: dates.map((d) => byDate.get(d) ?? 0) };
    });
    const totals = dates.map((_, i) => series.reduce((sum, s) => sum + s.values[i], 0));
    return { dates, series, totals };
  });

  protected readonly legend = computed(() => {
    const t = this.trend();
    const theme = readChartTheme();
    return (t?.series ?? []).map((s) => ({ platform: s.platform, color: theme.platform[s.platform] }));
  });

  protected readonly trendSummary = computed(() => {
    const t = this.trend();
    const a = this.data();
    if (!t || !a) return '';
    const info = this.metricInfo();
    const total = t.totals.reduce((x, y) => x + y, 0);
    const peak = t.totals.indexOf(Math.max(...t.totals));
    return `Line chart of daily ${info.label.toLowerCase()} from ${shortDate(a.from)} to ${shortDate(a.to)}. Total ${num(total)} ${info.unit}. Highest day ${shortDate(t.dates[peak])} with ${num(t.totals[peak])}. The table view lists every day.`;
  });

  protected readonly trendConfig = computed<ChartConfiguration<'line'> | null>(() => {
    const t = this.trend();
    const info = this.metricInfo();
    if (!t) return null;
    const theme = readChartTheme();
    const single = t.series.length === 1;
    const max = Math.max(...t.series.flatMap((s) => s.values), 0);
    const compact = max >= 10_000;
    const last = t.dates.length - 1;
    const narrow = typeof window !== 'undefined' && window.innerWidth < 640;
    return {
      type: 'line',
      data: {
        labels: t.dates.map((d) => shortDate(d)),
        datasets: t.series.map((s) => ({
          label: s.platform,
          data: s.values,
          borderColor: theme.platform[s.platform],
          backgroundColor: single ? withAlpha(theme.platform[s.platform], 0.1) : theme.platform[s.platform],
          fill: single,
          borderWidth: 2,
          tension: 0.25,
          borderJoinStyle: 'round',
          borderCapStyle: 'round',
          // A dot on the newest day, a ring of surface color so it reads where lines cross.
          pointRadius: (ctx) => (ctx.dataIndex === last ? 4 : 0),
          pointBackgroundColor: theme.platform[s.platform],
          pointBorderColor: theme.surface,
          pointBorderWidth: 2,
          pointHoverRadius: 5,
          pointHoverBorderWidth: 2,
          pointHitRadius: 12,
        })),
      },
      options: {
        responsive: true,
        maintainAspectRatio: false,
        animation: prefersReducedMotion() ? false : { duration: 250 },
        interaction: { mode: 'index', intersect: false },
        layout: { padding: { top: 8, right: 10 } },
        scales: {
          x: {
            grid: { display: false },
            border: { color: theme.grid },
            ticks: { color: theme.axisText, maxRotation: 0, autoSkip: true, maxTicksLimit: narrow ? 5 : 8, font: { size: 12 } },
          },
          y: {
            beginAtZero: true,
            grace: '6%',
            border: { display: false },
            grid: { color: theme.grid, lineWidth: 1 },
            ticks: { color: theme.axisText, maxTicksLimit: 5, font: { size: 12 }, callback: (v) => compactNumber(Number(v), compact) },
          },
        },
        plugins: {
          legend: { display: false },
          tooltip: tooltipStyle<'line'>(theme, {
            title: (items) => (items.length ? longDate(t.dates[items[0].dataIndex]) : ''),
            label: (ctx) => `${ctx.dataset.label}: ${num(ctx.parsed.y ?? 0)}`,
            footer: (items) => (items.length > 1 ? `Both platforms: ${num(items.reduce((s, i) => s + (i.parsed.y ?? 0), 0))}` : ''),
          }),
        },
      },
      plugins: [crosshair(theme)],
    } satisfies ChartConfiguration<'line'>;
  });

  protected readonly trendRows = computed(() => {
    const t = this.trend();
    if (!t) return [];
    return t.dates.map((d, i) => ({ date: longDate(d), values: t.series.map((s) => s.values[i]), total: t.totals[i] }));
  });

  // ------------------------------------------------------------------ weekday chart

  private readonly bestWeekday = computed(() => {
    const a = this.data();
    if (!a?.hasData) return -1;
    let best = -1;
    a.weekdays.forEach((w, i) => {
      if (w.daysCounted > 0 && (best < 0 || w.averageReach > a.weekdays[best].averageReach)) best = i;
    });
    return best;
  });

  protected readonly weekdayNote = computed(() => {
    const a = this.data();
    if (!a?.hasData) return '';
    const counts = a.weekdays.map((w) => w.daysCounted).filter((n) => n > 0);
    const lo = Math.min(...counts);
    const hi = Math.max(...counts);
    const basis = lo === 1 && hi === 1 ? 'Each weekday here is a single day, so treat it as a snapshot. Choose 14 or 30 days for a steadier picture.' : `Each weekday is an average of ${lo === hi ? lo : `${lo} to ${hi}`} days.`;
    return `${basis} What you posted on a day and when your audience is online both shape these numbers, so they point to a pattern rather than prove a cause.`;
  });

  protected readonly weekdaySummary = computed(() => {
    const a = this.data();
    const i = this.bestWeekday();
    if (!a || i < 0) return '';
    const w = a.weekdays[i];
    return `Column chart of average daily reach for each day of the week. ${w.day} is highest at ${num(w.averageReach)}. The table view lists every day.`;
  });

  protected readonly weekdayConfig = computed<ChartConfiguration<'bar'> | null>(() => {
    const a = this.data();
    const best = this.bestWeekday();
    if (!a?.hasData || best < 0) return null;
    const theme = readChartTheme();
    const accent = a.platform ? theme.platform[a.platform] : theme.all;
    const max = Math.max(...a.weekdays.map((w) => w.averageReach));
    const compact = max >= 10_000;
    return {
      type: 'bar',
      data: {
        labels: a.weekdays.map((w) => WEEKDAY_SHORT[w.day] ?? w.day.slice(0, 3)),
        datasets: [{
          label: 'Average daily reach',
          data: a.weekdays.map((w) => w.averageReach),
          backgroundColor: a.weekdays.map((_, i) => (i === best ? accent : theme.quiet)),
          maxBarThickness: 24,
          borderRadius: { topLeft: 4, topRight: 4 },
          borderSkipped: 'bottom',
        }],
      },
      options: {
        responsive: true,
        maintainAspectRatio: false,
        animation: prefersReducedMotion() ? false : { duration: 250 },
        layout: { padding: { top: 22 } },
        scales: {
          x: { grid: { display: false }, border: { color: theme.grid }, ticks: { color: theme.axisText, font: { size: 12 } } },
          y: {
            beginAtZero: true,
            border: { display: false },
            grid: { color: theme.grid, lineWidth: 1 },
            ticks: { color: theme.axisText, maxTicksLimit: 5, font: { size: 12 }, callback: (v) => compactNumber(Number(v), compact) },
          },
        },
        plugins: {
          legend: { display: false },
          tooltip: tooltipStyle<'bar'>(theme, {
            title: (items) => (items.length ? a.weekdays[items[0].dataIndex].day : ''),
            label: (ctx) => {
              const w = a.weekdays[ctx.dataIndex];
              return w.daysCounted ? `Average reach: ${num(w.averageReach)}` : 'No days counted';
            },
            footer: (items) => {
              const w = a.weekdays[items[0].dataIndex];
              return w.daysCounted ? `Engagement rate ${pct(w.engagementRate)} · ${w.daysCounted} ${w.daysCounted === 1 ? 'day' : 'days'} counted` : '';
            },
          }, false),
        },
      },
      plugins: [valueOnBar(best, theme)],
    } satisfies ChartConfiguration<'bar'>;
  });

  // ------------------------------------------------------------------ engagement mix and platforms

  protected readonly anyOn = computed(() => (this.data()?.channels ?? []).some((c) => c.on));
  protected readonly mixTotal = computed(() => { const m = this.data()?.mix; return m ? m.likes + m.comments + m.shares + m.saves : 0; });
  protected readonly mix = computed(() => {
    const a = this.data();
    const total = this.mixTotal();
    if (!a || total === 0) return [];
    const theme = readChartTheme();
    const color = a.platform ? theme.platform[a.platform] : theme.all;
    return [
      { label: 'Likes', count: a.mix.likes },
      { label: 'Saves', count: a.mix.saves },
      { label: 'Shares', count: a.mix.shares },
      { label: 'Comments', count: a.mix.comments },
    ]
      .sort((x, y) => y.count - x.count)
      .map((m) => ({ ...m, share: (m.count / total) * 100, color, text: `${num(m.count)} ${m.label.toLowerCase()}, ${((m.count / total) * 100).toFixed(1)}% of reactions` }));
  });

  /** "6 PM to 9 PM: 45% more reactions than your average post". */
  protected readonly bestTimes = computed(() => (this.data()?.bestTimes ?? []).map((b) => ({ when: `${hourLabel(b.fromHour)} to ${hourLabel(b.toHour)}`, lift: Math.round(b.lift), posts: b.posts })));

  protected readonly platformRows = computed(() => {
    const a = this.data();
    if (!a?.hasData || a.platforms.length < 2) return [];
    const theme = readChartTheme();
    const total = a.totals.reach || 1;
    return a.platforms.map((p) => ({
      platform: p.platform,
      color: theme.platform[p.platform],
      reach: num(p.totals.reach),
      share: (p.totals.reach / total) * 100,
      rate: pct(p.totals.engagementRate),
      followers: (p.totals.followersGained < 0 ? '−' : '+') + num(Math.abs(p.totals.followersGained)),
      change: this.reachChange(p.totals, p.previous),
    }));
  });

  private reachChange(now: MetricTotals, before: MetricTotals | null): string | null {
    if (!before || before.reach === 0) return null;
    const v = ((now.reach - before.reach) / before.reach) * 100;
    return Math.abs(v) < 0.05 ? 'No change' : `${v > 0 ? 'Up' : 'Down'} ${Math.abs(v).toFixed(1)}%`;
  }

  // ------------------------------------------------------------------ top posts

  protected readonly topPosts = computed(() => {
    const a = this.data();
    if (!a) return [];
    return a.topPosts.map((p) => ({
      post: p,
      title: this.postTitle(p),
      key: p.remoteId ?? p.postId,
      when: formatInZone(p.publishedAtUtc, a.timeZone).day,
      picture: p.remoteId && !p.imageName && p.kind !== 'text' ? this.pictureOf(p.remoteId) : null,
      // A dash where the channel gives no number: reach right after posting, saves on Facebook, clicks on Instagram.
      rate: p.metrics.reach ? pct(p.metrics.engagementRate) : '–',
      reach: p.remoteId && !p.metrics.reach ? '–' : num(p.metrics.reach),
      engagements: num(p.metrics.engagements),
      saves: p.remoteId && p.platform === 'Facebook' ? '–' : num(p.metrics.saves),
      clicks: p.remoteId && p.platform === 'Instagram' ? '–' : num(p.metrics.clicks),
      traits: [KINDS[p.kind], p.imageName && !p.remoteId ? 'Picture' : null, p.hasCallToAction ? 'Call to action' : null, p.hashtagCount ? `${p.hashtagCount} ${p.hashtagCount === 1 ? 'hashtag' : 'hashtags'}` : null].filter((x): x is string => !!x),
    }));
  });

  /** One loader per picture, so the table doesn't fetch it again each time it is drawn. */
  private readonly loaders = new Map<string, () => Observable<Blob>>();
  private pictureOf(id: string): () => Observable<Blob> {
    let load = this.loaders.get(id);
    if (!load) this.loaders.set(id, (load = () => this.api.remotePostPicture(id)));
    return load;
  }

  private postTitle(p: TopPost): string {
    const text = (p.hook ?? p.caption).trim() || (p.kind === 'story' ? 'Story' : 'A post without text');
    return text.length > 90 ? `${text.slice(0, 87).trimEnd()}…` : text;
  }

  protected readonly noPostsNote = computed(() => {
    const a = this.data();
    if (!a || a.topPosts.length > 0) return null;
    if (a.publishedPosts === 0) return 'No posts were published in this period.';
    return 'The posts published in this period have no numbers yet.';
  });

  // ------------------------------------------------------------------ helpers for the template

  protected readonly num = num;
  protected readonly pct = pct;
  protected readonly short = shortDate;
}

// ---------- chart helpers ----------

function longDate(ymd: string): string {
  const [y, m, d] = ymd.split('-').map(Number);
  return new Intl.DateTimeFormat('en-US', { timeZone: 'UTC', weekday: 'short', month: 'short', day: 'numeric' }).format(new Date(Date.UTC(y, m - 1, d)));
}

function withAlpha(hex: string, alpha: number): string {
  const n = hex.replace('#', '');
  if (n.length !== 6) return hex;
  const [r, g, b] = [0, 2, 4].map((i) => Number.parseInt(n.slice(i, i + 2), 16));
  return `rgba(${r}, ${g}, ${b}, ${alpha})`;
}

type TooltipCallbacks<T extends 'line' | 'bar'> = NonNullable<NonNullable<NonNullable<ChartConfiguration<T>['options']>['plugins']>['tooltip']>['callbacks'];

type TooltipOptionsFor<T extends 'line' | 'bar'> = NonNullable<NonNullable<NonNullable<ChartConfiguration<T>['options']>['plugins']>['tooltip']>;

function tooltipStyle<T extends 'line' | 'bar'>(theme: ChartTheme, callbacks: TooltipCallbacks<T>, showSwatch = true): TooltipOptionsFor<T> {
  return {
    backgroundColor: theme.surface,
    titleColor: theme.ink,
    bodyColor: theme.ink,
    footerColor: theme.axisText,
    borderColor: theme.grid,
    borderWidth: 1,
    padding: 10,
    boxPadding: 4,
    cornerRadius: 8,
    usePointStyle: true,
    displayColors: showSwatch,
    titleFont: { weight: 'bold' as const },
    footerFont: { weight: 'normal' as const },
    callbacks,
  } as unknown as TooltipOptionsFor<T>;
}

/** A hairline under the pointer so the day being read is clear. */
function crosshair(theme: ChartTheme): Plugin<'line'> {
  return {
    id: 'crosshair',
    beforeDatasetsDraw(chart) {
      const active = chart.tooltip?.getActiveElements();
      if (!active?.length) return;
      const x = active[0].element.x;
      const { top, bottom } = chart.chartArea;
      const ctx = chart.ctx;
      ctx.save();
      ctx.strokeStyle = theme.quiet;
      ctx.lineWidth = 1;
      ctx.beginPath();
      ctx.moveTo(x, top);
      ctx.lineTo(x, bottom);
      ctx.stroke();
      ctx.restore();
    },
  };
}

/** The number on the tip of the one highlighted column. The rest stay quiet and are read from the axis or tooltip. */
function valueOnBar(index: number, theme: ChartTheme): Plugin<'bar'> {
  return {
    id: 'valueOnBar',
    afterDatasetsDraw(chart) {
      const bar = chart.getDatasetMeta(0).data[index];
      const value = chart.data.datasets[0].data[index];
      if (!bar || typeof value !== 'number') return;
      const ctx = chart.ctx;
      ctx.save();
      ctx.fillStyle = theme.ink;
      ctx.font = '600 12px "Segoe UI", system-ui, sans-serif';
      ctx.textAlign = 'center';
      ctx.textBaseline = 'bottom';
      ctx.fillText(num(value), bar.x, bar.y - 6);
      ctx.restore();
    },
  };
}
