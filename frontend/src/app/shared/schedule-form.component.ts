import { Component, computed, effect, inject, input, output, signal } from '@angular/core';
import { MatIconModule } from '@angular/material/icon';
import { AuthService } from '../core/auth.service';
import { ScheduleInput } from '../core/models';
import { formatInZone, safeZone, wallToInstant, ymdInZone } from '../core/time';
import { zoneOptions } from '../core/time-zones';

export interface ScheduleValue {
  date: string;
  time: string;
  zone: string;
}

/**
 * Date, time and time zone for scheduling a post. The time is always read on the clock of the chosen zone and the
 * form says what that means in plain words ("Dec 10 at 9:30 AM in Asia/Kolkata (GMT+5:30)"), including what it is on
 * the workspace calendar when the zone differs. Nothing is converted behind the user's back.
 */
@Component({
  selector: 'app-schedule-form',
  imports: [MatIconModule],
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

      <p class="summary small" [class.bad]="!result().ok" role="status" aria-live="polite">
        <mat-icon aria-hidden="true">{{ result().ok ? 'schedule' : 'info' }}</mat-icon>
        <span>{{ result().text }}@if (result().other; as o) { <br /><span class="muted">{{ o }}</span> }</span>
      </p>

      @if (error(); as e) { <div class="alert bad small" role="alert">{{ e }}</div> }

      <div class="row">
        <button type="submit" class="primary" [disabled]="busy() || !result().ok">
          <mat-icon aria-hidden="true">event_available</mat-icon>{{ busy() ? 'Saving…' : submitLabel() }}
        </button>
        @if (cancellable()) { <button type="button" (click)="cancelled.emit()" [disabled]="busy()">Cancel</button> }
      </div>
    </form>
  `,
  styles: `
    .grid { display: grid; grid-template-columns: 1fr 1fr; gap: 12px; }
    .zone { grid-column: 1 / -1; }
    .summary { display: flex; gap: 8px; align-items: flex-start; margin: 0; padding: 10px 12px; border-radius: 8px; background: #f8f9fb; border: 1px solid var(--border); }
    .summary.bad { background: var(--warn-bg); border-color: #f5dfa6; color: #6d4700; }
    .summary mat-icon { font-size: 18px; width: 18px; height: 18px; flex: none; margin-top: 1px; }
    button mat-icon { font-size: 18px; width: 18px; height: 18px; }
  `,
})
export class ScheduleFormComponent {
  private readonly auth = inject(AuthService);

  /** Where the pickers start. Read again whenever it changes. */
  readonly initial = input.required<ScheduleValue>();
  readonly submitLabel = input('Schedule post');
  readonly busy = input(false);
  readonly error = input<string | null>(null);
  readonly cancellable = input(false);

  readonly submitted = output<ScheduleInput>();
  readonly cancelled = output<void>();

  protected readonly date = signal('');
  protected readonly time = signal('');
  protected readonly zone = signal('UTC');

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

  constructor() {
    effect(() => {
      const v = this.initial();
      this.date.set(v.date);
      this.time.set(v.time);
      this.zone.set(v.zone);
    });
  }

  protected submit(event: Event): void {
    event.preventDefault();
    if (!this.result().ok || this.busy()) return;
    this.submitted.emit({ scheduledLocal: `${this.date()}T${this.time()}`, timeZone: this.zone() });
  }
}
