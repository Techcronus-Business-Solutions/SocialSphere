import { Component, computed, effect, inject, input, model, output, signal, untracked } from '@angular/core';
import { MatIconModule } from '@angular/material/icon';
import { AccountStateService } from '../core/account-state.service';
import { ApiService } from '../core/api.service';
import { AuthService } from '../core/auth.service';
import { addDays } from '../core/calendar-grid';
import { LiveOutcomeService, Target } from '../core/live-outcome.service';
import { BestTime, ScheduleInput, SocialPlatform } from '../core/models';
import { formatInZone, hourLabel, safeZone, wallToInstant, ymdInZone } from '../core/time';
import { zoneOptions } from '../core/time-zones';
import { GoesLiveComponent } from './goes-live.component';

export interface ScheduleValue {
  date: string;
  time: string;
  zone: string;
}

/**
 * Date, time and time zone for scheduling a post. The time is always read on the clock of the chosen zone and the
 * form says what that means in plain words ("Dec 10 at 9:30 AM in Asia/Kolkata (GMT+5:30)"), including what it is on
 * the workspace calendar when the zone differs. Nothing is converted behind the user's back. With real statistics turned on, it
 * also offers the times of day at which this account's own posts did best. It also says whether the post will really go out then:
 * nobody is there to ask when its time comes, so text from the sample writer is confirmed here.
 */
@Component({
  selector: 'app-schedule-form',
  imports: [MatIconModule, GoesLiveComponent],
  template: `
    <form class="stack" (submit)="submit($event)" novalidate>
      <div class="grid">
        <label class="field">
          Date
          <input type="date" [value]="date()" [min]="minDate()" (input)="date.set($any($event.target).value)" required />
        </label>
        <label class="field">
          Time
          <input type="time" [value]="time()" (input)="time.set($any($event.target).value)" required />
        </label>
        <label class="field zone">
          Time zone
          <select [value]="zone()" (change)="zone.set($any($event.target).value)">
            @for (z of zones(); track z.value) { <option [value]="z.value" [selected]="z.value === zone()">{{ z.label }}</option> }
          </select>
        </label>
      </div>

      @if (ideas().length) {
        <div class="ideas small">
          <span class="muted">Your {{ platform() }} posts do best</span>
          @for (t of ideas(); track t.time) { <button type="button" (click)="use(t.time)" [class.on]="time() === t.time" [attr.aria-pressed]="time() === t.time">{{ t.label }}</button> }
        </div>
      }

      <p class="summary small" [class.bad]="!result().ok" role="status" aria-live="polite">
        <mat-icon aria-hidden="true">{{ result().ok ? 'schedule' : 'info' }}</mat-icon>
        <span>{{ result().text }}@if (result().other; as o) { <br /><span class="muted">{{ o }}</span> }</span>
      </p>

      @if (outcome().asks) {
        <label class="check read">
          <input type="checkbox" [checked]="confirmed()" (change)="confirmed.set($any($event.target).checked)" [disabled]="busy()" />
          <span>I’ve read this {{ what() === 'story' ? 'story' : 'text' }} and want it posted <strong>live</strong>. It came from our sample writer, so without this it is practice only.</span>
        </label>
      }
      <app-goes-live [targets]="targets()" [confirmed]="confirmed()" [what]="what()" hint="Tick the box above to post it for real." />

      @if (error(); as e) { <div class="alert bad small" role="alert">{{ e }}</div> }

      <div class="row">
        <button type="submit" class="primary" [disabled]="busy() || !result().ok">
          <mat-icon aria-hidden="true">event_available</mat-icon>{{ busy() ? 'Saving…' : submitLabel() + (outcome().waiting && !outcome().live.length ? ' (practice)' : '') }}
        </button>
        @if (cancellable()) { <button type="button" (click)="cancelled.emit()" [disabled]="busy()">Cancel</button> }
      </div>
    </form>
  `,
  styles: `
    .grid { display: grid; grid-template-columns: 1fr 1fr; gap: 12px; }
    .zone { grid-column: 1 / -1; }
    .ideas { display: flex; gap: 8px; align-items: center; flex-wrap: wrap; }
    .ideas button { padding: 4px 12px; border-radius: 999px; font-size: 0.85rem; }
    .ideas button.on { border-color: var(--brand-violet); background: #f1eafe; }
    .summary { display: flex; gap: 8px; align-items: flex-start; margin: 0; padding: 10px 12px; border-radius: 8px; background: #f8f9fb; border: 1px solid var(--border); }
    .summary.bad { background: var(--warn-bg); border-color: #f5dfa6; color: #6d4700; }
    .summary mat-icon { font-size: 18px; width: 18px; height: 18px; flex: none; margin-top: 1px; }
    .read { align-items: flex-start; cursor: pointer; }
    .read input { width: 18px; height: 18px; flex: none; margin-top: 2px; accent-color: var(--primary); }
    button mat-icon { font-size: 18px; width: 18px; height: 18px; }
  `,
})
export class ScheduleFormComponent {
  private readonly auth = inject(AuthService);
  private readonly api = inject(ApiService);
  private readonly accounts = inject(AccountStateService);
  private readonly outcomes = inject(LiveOutcomeService);

  /** Where the pickers start. Read again whenever it changes. */
  readonly initial = input.required<ScheduleValue>();
  readonly submitLabel = input('Schedule post');
  readonly busy = input(false);
  readonly error = input<string | null>(null);
  readonly cancellable = input(false);
  /** The channel the post goes to, for the best times. */
  readonly platform = input<SocialPlatform | null>(null);
  /** Every channel it goes to and whose words go there, to say whether it will really be posted. */
  readonly targets = input<readonly Target[]>([]);
  readonly what = input<'post' | 'story'>('post');
  /** The person's tick on "I've read this text and want it posted live". */
  readonly confirmed = model(false);

  readonly submitted = output<ScheduleInput>();
  readonly cancelled = output<void>();

  protected readonly date = signal('');
  protected readonly time = signal('');
  protected readonly zone = signal('UTC');

  protected readonly outcome = computed(() => this.outcomes.of(this.targets(), this.confirmed(), this.what()));

  private readonly workspaceZone = computed(() => safeZone(this.auth.user()?.timeZone));
  protected readonly zones = computed(() => zoneOptions(this.workspaceZone(), this.initial().zone, this.zone()));
  protected readonly minDate = computed(() => ymdInZone(new Date(), this.zone()));

  protected readonly result = computed<{ ok: boolean; text: string; other?: string }>(() => {
    const zone = this.zone();
    if (!this.date() || !this.time()) return { ok: false, text: 'Choose a date and a time.' };
    const when = wallToInstant(this.date(), this.time(), zone);
    if (!when.ok) {
      return {
        ok: false,
        text:
          when.reason === 'gap' ? `That time doesn't exist in ${zone} on that day: the clocks skip forward. Pick another time.`
          : when.reason === 'ambiguous' ? `That time happens twice in ${zone}: the clocks go back. Pick a time before or after it.`
          : 'Choose a valid date and time.',
      };
    }
    if (when.instant.getTime() < Date.now() + 60_000) return { ok: false, text: 'That time has already passed. Pick a time in the future.' };

    const iso = when.instant.toISOString();
    const here = formatInZone(iso, zone);
    const home = this.workspaceZone();
    const other = zone === home ? undefined : `On your calendar (${home}) that is ${formatInZone(iso, home).day} at ${formatInZone(iso, home).time}.`;
    return { ok: true, text: `${here.day} at ${here.time} in ${here.zone}.`, other };
  });

  private readonly best = signal<BestTime[]>([]);
  /** The middle of each good part of the day: "from 6 to 9 PM" becomes a button for 7 PM. */
  protected readonly ideas = computed(() => this.best().slice(0, 2).map((b) => ({ time: `${String(b.fromHour + 1).padStart(2, '0')}:00`, label: `around ${hourLabel(b.fromHour + 1)}` })));

  constructor() {
    effect(() => {
      const v = this.initial();
      this.date.set(v.date);
      this.time.set(v.time);
      this.zone.set(v.zone);
    });
    effect(() => {
      const platform = this.platform();
      const real = !!platform && this.accounts.has(platform, 'insights');
      untracked(() => {
        this.best.set([]);
        if (real) this.api.analytics(30, platform).subscribe({ next: (a) => { if (this.platform() === platform) this.best.set(a.bestTimes); }, error: () => undefined });
      });
    });
  }

  /** The best times are on the workspace's clock. A time that has passed today means tomorrow. */
  protected use(time: string): void {
    const zone = this.workspaceZone();
    this.zone.set(zone);
    this.time.set(time);
    const today = ymdInZone(new Date(), zone);
    const when = wallToInstant(this.date() || today, time, zone);
    if (!this.date() || (when.ok && when.instant.getTime() < Date.now() + 60_000)) this.date.set(addDays(today, 1));
  }

  protected submit(event: Event): void {
    event.preventDefault();
    if (!this.result().ok || this.busy()) return;
    this.submitted.emit({ scheduledLocal: `${this.date()}T${this.time()}`, timeZone: this.zone(), ...(this.outcome().asks ? { confirmDemoText: this.confirmed() } : {}) });
  }
}
