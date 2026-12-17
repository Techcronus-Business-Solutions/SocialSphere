import { Component, DestroyRef, computed, effect, inject, signal, untracked } from '@angular/core';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { Subscription } from 'rxjs';
import { AccountStateService } from '../../core/account-state.service';
import { ApiService, errorMessage } from '../../core/api.service';
import { AuthService } from '../../core/auth.service';
import {
  addDays, addMonths, dayNumber, longDay, monthGrid, monthTitle, sameMonth, weekDays, weekTitle, WEEKDAYS, Ymd,
} from '../../core/calendar-grid';
import { CalendarWindow, Post, PostPublishResult, ScheduleInput, SocialPlatform } from '../../core/models';
import { ToastService } from '../../core/toast.service';
import { StudioStateService } from '../../core/studio-state.service';
import { formatInZone, localInputs, safeZone, ymdInZone, zoneOffsetLabel } from '../../core/time';
import { MediaImageComponent } from '../../shared/media-image.component';
import { PublishPanelComponent } from '../../shared/publish-panel.component';
import { ScheduleFormComponent, ScheduleValue } from '../../shared/schedule-form.component';

type View = 'month' | 'week' | 'list';
type StatusFilter = 'all' | 'scheduled' | 'published';

interface DayGroup {
  day: Ymd;
  posts: Post[];
}

const DATE_PARAM = /^\d{4}-\d{2}-\d{2}$/;
const CHIPS_PER_DAY = 3;

/**
 * Content Calendar. Month, week and list views of scheduled and published posts, drafts waiting for a date, and the
 * controls to schedule, reschedule or unschedule. Every day is a day in the workspace time zone, which is stated at
 * the top. A post scheduled in another zone is shown on the day it falls in here, and the zone it was chosen in is
 * shown next to it, so nothing is converted without saying so.
 */
@Component({
  selector: 'app-calendar-page',
  imports: [RouterLink, MatIconModule, MatProgressSpinnerModule, MediaImageComponent, ScheduleFormComponent, PublishPanelComponent],
  templateUrl: './calendar.page.html',
  styleUrl: './calendar.page.scss',
})
export class CalendarPage {
  private readonly api = inject(ApiService);
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  private readonly studio = inject(StudioStateService);
  private readonly accounts = inject(AccountStateService);
  private readonly toast = inject(ToastService);

  protected readonly weekdays = WEEKDAYS;
  protected readonly dayNumber = dayNumber;
  protected readonly longDay = longDay;
  protected readonly chipsPerDay = CHIPS_PER_DAY;

  protected readonly zone = computed(() => safeZone(this.auth.user()?.timeZone));
  /** Ticks every minute so "today" and "time has passed" stay right on a page left open. */
  private readonly now = signal(new Date());
  protected readonly today = computed(() => ymdInZone(this.now(), this.zone()));
  protected readonly zoneLabel = computed(() => `${this.zone()} (${zoneOffsetLabel(this.now().toISOString(), this.zone())})`);

  // ---------- what is shown ----------
  protected readonly view = signal<View>(typeof window !== 'undefined' && window.innerWidth < 700 ? 'list' : 'month');
  protected readonly anchor = signal<Ymd>(this.initialAnchor());
  protected readonly platform = signal<'all' | SocialPlatform>('all');
  protected readonly status = signal<StatusFilter>('all');

  protected readonly data = signal<CalendarWindow | null>(null);
  protected readonly loading = signal(true);
  protected readonly error = signal<string | null>(null);
  protected readonly notice = this.toast.slot('success');
  /** A link to show beside the notice (the live post on Facebook). */
  /** Keeps the publish result in the side panel after the post has moved to Published. */
  protected readonly justPublishedId = signal<string | null>(null);
  protected readonly system = this.accounts.system;

  private readonly range = computed(() => {
    const a = this.anchor();
    if (this.view() === 'week') {
      const days = weekDays(a);
      return { from: days[0], to: days[6] };
    }
    const grid = monthGrid(a);
    return { from: grid[0][0], to: grid[grid.length - 1][6] };
  });

  protected readonly weeks = computed<Ymd[][]>(() => (this.view() === 'week' ? [weekDays(this.anchor())] : monthGrid(this.anchor())));
  protected readonly title = computed(() => (this.view() === 'week' ? weekTitle(this.anchor()) : monthTitle(this.anchor())));

  protected readonly items = computed(() =>
    (this.data()?.items ?? []).filter((p) => {
      if (this.platform() !== 'all' && p.platform !== this.platform()) return false;
      const done = p.status === 'PublishedSimulated' || p.status === 'Published';
      return this.status() === 'all' || (this.status() === 'published' ? done : !done);
    }),
  );
  protected readonly drafts = computed(() => (this.data()?.drafts ?? []).filter((p) => this.platform() === 'all' || p.platform === this.platform()));

  protected readonly byDay = computed(() => {
    const zone = this.zone();
    const map = new Map<Ymd, Post[]>();
    for (const p of this.items()) {
      const day = ymdInZone(p.scheduledAtUtc!, zone);
      (map.get(day) ?? map.set(day, []).get(day)!).push(p);
    }
    return map;
  });

  /** The list view: only days of the month being looked at. */
  protected readonly listGroups = computed<DayGroup[]>(() =>
    [...this.byDay().entries()]
      .filter(([day]) => this.view() !== 'list' || sameMonth(day, this.anchor()))
      .sort(([a], [b]) => a.localeCompare(b))
      .map(([day, posts]) => ({ day, posts })),
  );
  protected readonly hasSample = computed(() => this.items().some((p) => p.isSample) || this.drafts().some((p) => p.isSample));

  // ---------- selection ----------
  private readonly selectedId = signal<string | null>(this.route.snapshot.queryParamMap.get('post'));
  protected readonly selected = computed(() => {
    const id = this.selectedId();
    if (!id) return null;
    const d = this.data();
    return d?.items.find((p) => p.id === id) ?? d?.drafts.find((p) => p.id === id) ?? null;
  });
  protected readonly rescheduling = signal(false);
  protected readonly working = signal(false);
  protected readonly panelError = this.toast.slot('error');

  protected readonly selectedWhen = computed(() => {
    const p = this.selected();
    return p?.scheduledAtUtc ? formatInZone(p.scheduledAtUtc, this.zone()) : null;
  });
  /** Where the post was scheduled, when that isn't the zone this calendar is shown in. */
  protected readonly selectedOwnTime = computed(() => {
    const p = this.selected();
    if (!p?.scheduledAtUtc || !p.scheduledTimeZone || safeZone(p.scheduledTimeZone) === this.zone()) return null;
    const w = formatInZone(p.scheduledAtUtc, p.scheduledTimeZone);
    return `${w.day} at ${w.time} · ${w.zone}`;
  });
  protected readonly selectedStart = computed<ScheduleValue>(() => {
    const p = this.selected();
    if (p?.scheduledAtUtc && p.scheduledTimeZone) return { ...localInputs(p.scheduledAtUtc, p.scheduledTimeZone), zone: safeZone(p.scheduledTimeZone) };
    const zone = this.zone();
    return { date: ymdInZone(new Date(this.now().getTime() + 24 * 3600 * 1000), zone), time: '09:00', zone };
  });
  protected readonly selectedBlocker = computed(() => {
    const p = this.selected();
    if (!p) return null;
    if (p.platform === 'Instagram' && !p.imageName) return 'Instagram posts need a picture. Open it in the composer to add one.';
    return null;
  });

  private loadRequest: Subscription | undefined;

  constructor() {
    const timer = setInterval(() => this.now.set(new Date()), 60_000);
    inject(DestroyRef).onDestroy(() => {
      clearInterval(timer);
      this.loadRequest?.unsubscribe();
    });

    effect(() => {
      const { from, to } = this.range();
      const zone = this.zone();
      untracked(() => this.load(from, to, zone));
    });
  }

  private initialAnchor(): Ymd {
    const fromUrl = this.route.snapshot.queryParamMap.get('date');
    if (fromUrl && DATE_PARAM.test(fromUrl) && !Number.isNaN(Date.parse(fromUrl))) return fromUrl;
    return ymdInZone(new Date(), this.auth.user()?.timeZone);
  }

  private load(from: Ymd, to: Ymd, zone: string): void {
    this.loadRequest?.unsubscribe();
    this.loading.set(true);
    this.error.set(null);
    this.loadRequest = this.api.calendar(from, to, zone).subscribe({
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

  protected reload(): void {
    const { from, to } = this.range();
    this.load(from, to, this.zone());
  }

  // ---------- moving around ----------
  protected previous(): void { this.step(-1); }
  protected next(): void { this.step(1); }

  private step(direction: 1 | -1): void {
    this.anchor.update((a) => (this.view() === 'week' ? addDays(a, 7 * direction) : addMonths(a, direction)));
  }

  protected goToday(): void { this.anchor.set(this.today()); }

  protected setView(v: View): void {
    this.view.set(v);
  }

  protected openWeek(day: Ymd): void {
    this.anchor.set(day);
    this.view.set('week');
  }

  protected inMonth(day: Ymd): boolean { return sameMonth(day, this.anchor()); }

  protected dayPosts(day: Ymd): Post[] { return this.byDay().get(day) ?? []; }

  protected cellLabel(day: Ymd): string {
    const n = this.dayPosts(day).length;
    return `${longDay(day)}${day === this.today() ? ', today' : ''}: ${n === 0 ? 'no posts' : n === 1 ? '1 post' : n + ' posts'}`;
  }

  // ---------- post details ----------
  protected timeOf(p: Post): string {
    return formatInZone(p.scheduledAtUtc!, this.zone()).time;
  }

  protected titleOf(p: Post): string {
    return (p.hook?.trim() || p.caption).trim();
  }

  protected isDone(p: Post): boolean {
    return p.status === 'PublishedSimulated' || p.status === 'Published';
  }

  /** Still marked Scheduled although its time has gone by. */
  protected isPast(p: Post): boolean {
    return p.status === 'Scheduled' && !!p.scheduledAtUtc && Date.parse(p.scheduledAtUtc) < this.now().getTime();
  }

  protected statusText(p: Post): string {
    return p.status === 'PublishedSimulated' ? 'Published (simulated)' : p.status === 'Published' ? 'Published' : p.status === 'Scheduled' ? 'Scheduled' : 'Draft';
  }

  protected chipLabel(p: Post): string {
    return `${p.platform} post${p.scheduledAtUtc ? ' at ' + this.timeOf(p) : ''}: ${this.titleOf(p)}. ${this.statusText(p)}.`;
  }

  protected snippet(p: Post): string {
    const t = p.fullText.trim();
    return t.length > 320 ? t.slice(0, 320).trimEnd() + '…' : t;
  }

  protected select(p: Post): void {
    this.selectedId.set(p.id);
    this.rescheduling.set(false);
    this.panelError.set(null);
    this.notice.set(null);
  }

  protected closePanel(): void {
    this.selectedId.set(null);
    this.rescheduling.set(false);
    this.panelError.set(null);
  }

  // ---------- changing a post ----------
  protected onPublished(r: PostPublishResult): void {
    this.justPublishedId.set(r.post.id);
    this.toast.show(
      r.result.simulated ? 'Published in simulation mode. Nothing was posted.' : 'Published live.',
      r.result.simulated ? 'info' : 'success',
      r.result.permalinkHint ? { label: 'View post', url: r.result.permalinkHint } : undefined,
    );
    this.reload();
  }

  protected schedule(value: ScheduleInput): void {
    const p = this.selected();
    if (!p || this.working()) return;
    this.working.set(true);
    this.panelError.set(null);
    this.notice.set(null);
    this.api.schedulePost(p.id, value).subscribe({
      next: (updated) => {
        this.working.set(false);
        this.rescheduling.set(false);
        const w = formatInZone(updated.scheduledAtUtc!, updated.scheduledTimeZone);
        this.notice.set(`${p.status === 'Draft' ? 'Scheduled' : 'Moved to'} ${w.day} at ${w.time} · ${w.zone}.`);
        this.reload();
      },
      error: (e) => {
        this.working.set(false);
        this.panelError.set(errorMessage(e));
      },
    });
  }

  protected unschedule(): void {
    const p = this.selected();
    if (!p || this.working()) return;
    this.working.set(true);
    this.panelError.set(null);
    this.notice.set(null);
    this.api.unschedulePost(p.id).subscribe({
      next: () => {
        this.working.set(false);
        this.rescheduling.set(false);
        this.notice.set('Taken off the calendar. It is a draft again.');
        this.reload();
      },
      error: (e) => {
        this.working.set(false);
        this.panelError.set(errorMessage(e));
      },
    });
  }

  protected duplicate(): void {
    const p = this.selected();
    if (!p || this.working()) return;
    this.working.set(true);
    this.panelError.set(null);
    this.api.duplicatePost(p.id).subscribe({
      next: (copy) => {
        this.working.set(false);
        this.studio.flash = 'Copy created. You are now editing the new draft.';
        void this.router.navigate(['/composer', copy.id]);
      },
      error: (e) => {
        this.working.set(false);
        this.panelError.set(errorMessage(e));
      },
    });
  }
}
