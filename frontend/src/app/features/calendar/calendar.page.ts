import { Component, DestroyRef, computed, effect, inject, linkedSignal, signal, untracked } from '@angular/core';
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
import { LiveOutcomeService, Target, sameTimeConfirmed, wordsOf } from '../../core/live-outcome.service';
import { CalendarStory, CalendarWindow, Post, PostPublishResult, PostStatus, ScheduleInput, SocialPlatform } from '../../core/models';
import { ToastService } from '../../core/toast.service';
import { StudioStateService } from '../../core/studio-state.service';
import { formatInZone, localInputs, safeZone, wallToInstant, ymdInZone, zoneOffsetLabel } from '../../core/time';
import { GoesLiveComponent } from '../../shared/goes-live.component';
import { MediaImageComponent } from '../../shared/media-image.component';
import { PublishPanelComponent } from '../../shared/publish-panel.component';
import { ScheduleFormComponent, ScheduleValue } from '../../shared/schedule-form.component';

type View = 'month' | 'week' | 'list';
type StatusFilter = 'all' | 'scheduled' | 'published';

/** Something on the calendar: a post, or a story (which can go to both channels at once). */
interface Entry {
  id: string;
  kind: 'post' | 'story';
  platforms: SocialPlatform[];
  at: string;
  title: string;
  status: PostStatus;
  image: string | null;
  post: Post | null;
  story: CalendarStory | null;
}

interface DayGroup {
  day: Ymd;
  entries: Entry[];
}

const fromPost = (p: Post): Entry => ({ id: p.id, kind: 'post', platforms: [p.platform], at: p.scheduledAtUtc!, title: (p.hook?.trim() || p.caption).trim(), status: p.status, image: p.imageName, post: p, story: null });
const fromStory = (s: CalendarStory): Entry => ({ id: s.id, kind: 'story', platforms: s.channels, at: s.atUtc, title: s.title, status: s.status, image: s.frameName, post: null, story: s });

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
  imports: [RouterLink, MatIconModule, MatProgressSpinnerModule, MediaImageComponent, ScheduleFormComponent, PublishPanelComponent, GoesLiveComponent],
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
  private readonly outcomes = inject(LiveOutcomeService);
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

  protected readonly items = computed<Entry[]>(() => {
    const d = this.data();
    if (!d) return [];
    const only = this.platform();
    return [...d.items.map(fromPost), ...(d.stories ?? []).map(fromStory)]
      .filter((e) => only === 'all' || e.platforms.includes(only))
      .filter((e) => this.status() === 'all' || (this.status() === 'published') === this.isDone(e))
      .sort((a, b) => a.at.localeCompare(b.at));
  });
  protected readonly drafts = computed(() => (this.data()?.drafts ?? []).filter((p) => this.platform() === 'all' || p.platform === this.platform()));

  protected readonly byDay = computed(() => {
    const zone = this.zone();
    const map = new Map<Ymd, Entry[]>();
    for (const e of this.items()) {
      const day = ymdInZone(e.at, zone);
      (map.get(day) ?? map.set(day, []).get(day)!).push(e);
    }
    return map;
  });

  /** The list view: only days of the month being looked at. */
  protected readonly listGroups = computed<DayGroup[]>(() =>
    [...this.byDay().entries()]
      .filter(([day]) => this.view() !== 'list' || sameMonth(day, this.anchor()))
      .sort(([a], [b]) => a.localeCompare(b))
      .map(([day, entries]) => ({ day, entries })),
  );
  protected readonly hasSample = computed(() => this.items().some((e) => e.post?.isSample) || this.drafts().some((p) => p.isSample));

  // ---------- selection ----------
  private readonly selectedId = signal<string | null>(this.route.snapshot.queryParamMap.get('post'));
  protected readonly selected = computed(() => {
    const id = this.selectedId();
    if (!id) return null;
    const d = this.data();
    return d?.items.find((p) => p.id === id) ?? d?.drafts.find((p) => p.id === id) ?? null;
  });
  protected readonly selectedStory = computed(() => {
    const id = this.selectedId();
    return (id && this.data()?.stories?.find((s) => s.id === id)) || null;
  });
  protected readonly storyWhen = computed(() => { const s = this.selectedStory(); return s ? formatInZone(s.atUtc, this.zone()) : null; });
  protected readonly rescheduling = signal(false);
  protected readonly working = signal(false);
  protected readonly panelError = this.toast.slot('error');

  protected readonly selectedWhen = computed(() => {
    const p = this.selected();
    return p?.scheduledAtUtc ? formatInZone(p.scheduledAtUtc, this.zone()) : null;
  });
  /** Where the post or story that is open goes, and whose words go there. */
  protected readonly goesTo = computed<Target[]>(() => {
    const p = this.selected();
    const s = this.selectedStory();
    return p ? [{ platform: p.platform, words: wordsOf(p) }] : s ? s.channels.map((platform) => ({ platform, words: wordsOf(s) })) : [];
  });
  /** "I've read this text and want it posted live", for text from the sample writer. */
  protected readonly readIt = linkedSignal(() => this.selected()?.liveConfirmed ?? false);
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
    return { date: this.droppedOn() ?? ymdInZone(new Date(this.now().getTime() + 24 * 3600 * 1000), zone), time: '09:00', zone };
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

  protected dayEntries(day: Ymd): Entry[] { return this.byDay().get(day) ?? []; }

  protected cellLabel(day: Ymd): string {
    const n = this.dayEntries(day).length;
    return `${longDay(day)}${day === this.today() ? ', today' : ''}: ${n === 0 ? 'nothing planned' : n === 1 ? '1 post' : n + ' posts'}`;
  }

  // ---------- details ----------
  protected timeOf(e: Entry): string {
    return formatInZone(e.at, this.zone()).time;
  }

  protected titleOf(p: Post): string {
    return (p.hook?.trim() || p.caption).trim();
  }

  protected isDone(e: { status: PostStatus }): boolean {
    return e.status === 'PublishedSimulated' || e.status === 'Published';
  }

  /** Still marked Scheduled although its time has gone by. */
  protected isPast(e: { status: PostStatus; at?: string; scheduledAtUtc?: string | null; atUtc?: string }): boolean {
    const at = e.at ?? e.atUtc ?? e.scheduledAtUtc;
    return e.status === 'Scheduled' && !!at && Date.parse(at) < this.now().getTime() - 90_000;
  }

  /** Scheduled for an account that posts live, but with sample text nobody confirmed: it would only be practised. */
  protected heldBack(e: Entry): boolean {
    const x = e.post ?? e.story!;
    return e.status === 'Scheduled' && !this.isPast(e) && this.outcomes.heldBack(e.platforms.map((platform) => ({ platform, words: wordsOf(x) })), x.liveConfirmed);
  }

  protected statusText(e: { status: PostStatus }): string {
    return { PublishedSimulated: 'Practice publish', Published: 'Published', Scheduled: 'Scheduled', Publishing: 'Being published', Draft: 'Draft' }[e.status];
  }

  protected chipLabel(e: Entry): string {
    return `${e.platforms.join(' and ')} ${e.kind} at ${this.timeOf(e)}: ${e.title}. ${this.heldBack(e) ? 'Scheduled, practice only' : this.statusText(e)}.${this.canDrag(e) ? ' Can be dragged to another day.' : ''}`;
  }

  protected snippet(p: Post): string {
    const t = p.fullText.trim();
    return t.length > 320 ? t.slice(0, 320).trimEnd() + '…' : t;
  }

  protected select(p: { id: string }): void {
    this.selectedId.set(p.id);
    this.droppedOn.set(null);
    this.rescheduling.set(false);
    this.panelError.set(null);
    this.notice.set(null);
  }

  protected closePanel(): void {
    this.selectedId.set(null);
    this.rescheduling.set(false);
    this.panelError.set(null);
  }

  // ---------- dragging to another day ----------
  protected readonly dropDay = signal<Ymd | null>(null);
  /** A draft was dropped on this day: the schedule form starts there. */
  private readonly droppedOn = signal<Ymd | null>(null);
  private dragged: { entry: Entry | null; draft: Post | null } | null = null;

  protected canDrag(e: Entry): boolean {
    return e.kind === 'post' && e.status === 'Scheduled';
  }

  protected dragStart(event: DragEvent, entry: Entry | null, draft: Post | null): void {
    this.dragged = { entry, draft };
    event.dataTransfer?.setData('text/plain', entry?.id ?? draft?.id ?? '');
    if (event.dataTransfer) event.dataTransfer.effectAllowed = 'move';
  }

  protected dragOver(event: DragEvent, day: Ymd): void {
    if (!this.dragged || day < this.today()) return;
    event.preventDefault();
    if (this.dropDay() !== day) this.dropDay.set(day);
  }

  protected dragEnd(): void {
    this.dragged = null;
    this.dropDay.set(null);
  }

  /** A scheduled post keeps its time of day. A draft opens in the panel with the day filled in, so a time can be chosen. */
  protected drop(event: DragEvent, day: Ymd): void {
    event.preventDefault();
    const what = this.dragged;
    this.dragEnd();
    if (!what || day < this.today()) return;
    if (what.draft) {
      this.select(what.draft);
      this.droppedOn.set(day);
      return;
    }
    const p = what.entry!.post!;
    if (ymdInZone(p.scheduledAtUtc!, this.zone()) === day || this.working()) return;
    const when = wallToInstant(day, localInputs(p.scheduledAtUtc!, this.zone()).time, this.zone());
    if (!when.ok || when.instant.getTime() < Date.now() + 60_000) {
      this.panelError.set('That time has already passed on this day. Open the post to choose another time.');
      return;
    }
    // The post stays in the time zone it was scheduled in.
    const own = safeZone(p.scheduledTimeZone);
    const local = localInputs(when.instant.toISOString(), own);
    this.selectedId.set(p.id);
    this.move(p, { scheduledLocal: `${local.date}T${local.time}`, timeZone: own });
  }

  // ---------- changing a post ----------
  protected onPublished(r: PostPublishResult): void {
    this.justPublishedId.set(r.post.id);
    if (r.result?.success)
      this.toast.show(
        r.result.simulated ? 'Practice publish. Nothing was posted.' : 'Published live.',
        r.result.simulated ? 'info' : 'success',
        r.result.permalinkHint ? { label: 'View post', url: r.result.permalinkHint } : undefined,
      );
    this.reload();
  }

  protected schedule(value: ScheduleInput): void {
    const p = this.selected();
    if (p && !this.working()) this.move(p, value);
  }

  /** "I've read it, post it live" on a post that is already scheduled: the same time, now for real. */
  protected confirmLive(): void {
    const p = this.selected();
    if (p && !this.working()) this.move(p, sameTimeConfirmed(p));
  }

  private move(p: Post, value: ScheduleInput): void {
    this.working.set(true);
    this.panelError.set(null);
    this.notice.set(null);
    this.api.schedulePost(p.id, value).subscribe({
      next: (updated) => {
        this.working.set(false);
        this.rescheduling.set(false);
        this.droppedOn.set(null);
        const w = formatInZone(updated.scheduledAtUtc!, updated.scheduledTimeZone);
        const practice = this.outcomes.of([{ platform: updated.platform, words: wordsOf(updated) }], updated.liveConfirmed).live.length === 0;
        const what = p.status === 'Draft' ? 'Scheduled for' : updated.scheduledAtUtc === p.scheduledAtUtc && !practice ? 'It goes live' : 'Moved to';
        this.notice.set(`${what} ${w.day} at ${w.time} · ${w.zone}.${practice ? ' Practice only: nothing will be posted.' : ''}`);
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
