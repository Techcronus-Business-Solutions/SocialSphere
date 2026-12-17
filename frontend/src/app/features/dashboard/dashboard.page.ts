import { DecimalPipe } from '@angular/common';
import { Component, computed, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatTooltipModule } from '@angular/material/tooltip';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { ApiService, errorMessage } from '../../core/api.service';
import { AuthService } from '../../core/auth.service';
import { Dashboard, DashboardPost } from '../../core/models';
import { ToastService } from '../../core/toast.service';
import { formatInZone, hourInZone, safeZone, shortDate, zoneOffsetLabel } from '../../core/time';

interface Bar {
  x: number;
  y: number;
  h: number;
  w: number;
  recent: boolean;
  label: string;
}

const CHART_W = 560;
const CHART_H = 150;

/** The signed-in user's overview: counts, the next scheduled post and a reach/engagement summary. */
@Component({
  selector: 'app-dashboard-page',
  imports: [DecimalPipe, RouterLink, MatButtonModule, MatIconModule, MatProgressSpinnerModule, MatTooltipModule],
  templateUrl: './dashboard.page.html',
  styleUrl: './dashboard.page.scss',
})
export class DashboardPage {
  private readonly api = inject(ApiService);
  protected readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  private readonly toast = inject(ToastService);

  protected readonly data = signal<Dashboard | null>(null);
  protected readonly loading = signal(true);
  protected readonly error = signal<string | null>(null);

  protected readonly confirmReset = signal(false);
  protected readonly resetting = signal(false);
  protected readonly notice = this.toast.slot('success');

  protected readonly zone = computed(() => safeZone(this.data()?.timeZone ?? this.auth.user()?.timeZone));
  protected readonly zoneLabel = computed(() => `${this.zone()} (${zoneOffsetLabel(new Date().toISOString(), this.zone())})`);

  protected readonly greeting = computed(() => {
    const h = hourInZone(this.zone());
    const part = h < 12 ? 'Good morning' : h < 18 ? 'Good afternoon' : 'Good evening';
    const first = this.auth.user()?.displayName.split(' ')[0];
    return first ? `${part}, ${first}` : part;
  });

  protected readonly next = computed(() => this.data()?.nextScheduled ?? null);

  /** Bars for the last 14 days of reach: the older week is muted, the latest week is highlighted. */
  protected readonly bars = computed<Bar[]>(() => {
    const daily = this.data()?.performance?.daily ?? [];
    if (daily.length === 0) return [];
    const max = Math.max(...daily.map((d) => d.reach), 1);
    const slot = CHART_W / daily.length;
    const w = slot * 0.66;
    return daily.map((d, i) => {
      const h = Math.max(2, (d.reach / max) * (CHART_H - 8));
      return {
        x: i * slot + (slot - w) / 2,
        y: CHART_H - h,
        h,
        w,
        recent: i >= daily.length - 7,
        label: `${shortDate(d.date)}: ${d.reach.toLocaleString('en-US')} reach, ${d.engagements.toLocaleString('en-US')} engagements`,
      };
    });
  });
  protected readonly chartW = CHART_W;
  protected readonly chartH = CHART_H;

  protected readonly chartSummary = computed(() => {
    const p = this.data()?.performance;
    if (!p) return '';
    return `Daily reach from ${shortDate(p.daily[0].date)} to ${shortDate(p.daily[p.daily.length - 1].date)}. ` +
      `Last 7 days: ${p.reach.toLocaleString('en-US')}. Previous 7 days: ${p.previousReach.toLocaleString('en-US')}. Sample analytics.`;
  });

  protected readonly maxReachDay = computed(() => Math.max(...(this.data()?.performance?.daily.map((d) => d.reach) ?? [0])));

  /** True once, right after someone creates an account (the register page sends them here with ?welcome=1). */
  protected readonly welcome = signal(this.route.snapshot.queryParamMap.get('welcome') === '1');

  constructor() {
    if (this.welcome()) {
      // Take the flag out of the address so a refresh doesn't show the welcome again.
      void this.router.navigate([], { relativeTo: this.route, queryParams: { welcome: null }, queryParamsHandling: 'merge', replaceUrl: true });
    }
    this.load();
  }

  protected load(): void {
    this.loading.set(true);
    this.error.set(null);
    this.api.dashboard().subscribe({
      next: (d) => {
        this.data.set(d);
        this.loading.set(false);
      },
      error: (e) => {
        this.error.set(errorMessage(e));
        this.loading.set(false);
      },
    });
  }

  protected when(post: DashboardPost) {
    return post.scheduledAtUtc ? formatInZone(post.scheduledAtUtc, post.scheduledTimeZone ?? this.zone()) : null;
  }

  protected sameZone(post: DashboardPost): boolean {
    return !post.scheduledTimeZone || post.scheduledTimeZone === this.zone();
  }

  protected excerpt(post: DashboardPost, max = 120): string {
    const text = post.caption.trim();
    return text.length > max ? text.slice(0, max).trimEnd() + '…' : text;
  }

  protected change(value: number | null): { text: string; tone: 'up' | 'down' | 'flat'; label: string } | null {
    if (value === null) return null;
    const tone = value > 0 ? 'up' : value < 0 ? 'down' : 'flat';
    const text = `${value > 0 ? '▲' : value < 0 ? '▼' : '–'} ${Math.abs(value).toFixed(1)}%`;
    const label = `${value > 0 ? 'Up' : value < 0 ? 'Down' : 'No change,'} ${Math.abs(value).toFixed(1)}% versus the previous 7 days`;
    return { text, tone, label };
  }

  protected percent(rate: number): string {
    return `${(rate * 100).toFixed(1)}%`;
  }

  protected share(platformReach: number): number {
    const total = this.data()?.performance?.reach ?? 0;
    return total > 0 ? Math.round((platformReach / total) * 100) : 0;
  }

  protected shortDay(ymd: string): string {
    return shortDate(ymd);
  }

  protected resetDemo(): void {
    this.resetting.set(true);
    this.notice.set(null);
    this.api.resetDemoData().subscribe({
      next: () => {
        this.resetting.set(false);
        this.confirmReset.set(false);
        this.notice.set('Demo data was reset to its original sample content.');
        this.load();
      },
      error: (e) => {
        this.resetting.set(false);
        this.error.set(errorMessage(e));
      },
    });
  }
}
