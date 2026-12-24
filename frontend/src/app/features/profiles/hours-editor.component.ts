import { Component, computed, input, output } from '@angular/core';
import { MatIconModule } from '@angular/material/icon';

export type DayKey = 'mon' | 'tue' | 'wed' | 'thu' | 'fri' | 'sat' | 'sun';
export interface OpeningHours {
  always: boolean;
  days: Partial<Record<DayKey, [string, string][]>>;
}

export const DAYS: { key: DayKey; name: string }[] = [
  { key: 'mon', name: 'Monday' }, { key: 'tue', name: 'Tuesday' }, { key: 'wed', name: 'Wednesday' }, { key: 'thu', name: 'Thursday' }, { key: 'fri', name: 'Friday' }, { key: 'sat', name: 'Saturday' }, { key: 'sun', name: 'Sunday' },
];

export function readHours(value: string): OpeningHours {
  try {
    const h = JSON.parse(value) as OpeningHours;
    return { always: !!h.always, days: h.days ?? {} };
  } catch {
    return { always: false, days: {} };
  }
}

/** A week of opening hours: open or closed, one or two opening times a day, and a shortcut to copy a day to the others. */
@Component({
  selector: 'app-hours-editor',
  imports: [MatIconModule],
  template: `
    <label class="check always"><input type="checkbox" [checked]="hours().always" [disabled]="disabled()" (change)="emit({ always: $any($event.target).checked, days: hours().days })" /> Open 24 hours, every day</label>
    @if (!hours().always) {
      <ul>
        @for (d of days; track d.key) {
          @let spans = hours().days[d.key] ?? [];
          <li>
            <label class="day"><input type="checkbox" [checked]="spans.length > 0" [disabled]="disabled()" (change)="toggle(d.key, $any($event.target).checked)" [attr.aria-label]="'Open on ' + d.name" /><span>{{ d.name }}</span></label>
            @if (spans.length) {
              <div class="spans">
                @for (s of spans; track $index) {
                  <span class="span">
                    <input type="time" [value]="s[0]" [disabled]="disabled()" (change)="set(d.key, $index, 0, $any($event.target).value)" [attr.aria-label]="d.name + ' opens'" />
                    <span class="muted">to</span>
                    <input type="time" [value]="s[1]" [disabled]="disabled()" (change)="set(d.key, $index, 1, $any($event.target).value)" [attr.aria-label]="d.name + ' closes'" />
                    @if ($index === 1 && !disabled()) { <button type="button" class="icon" (click)="drop(d.key)" [attr.aria-label]="'Remove the second opening time on ' + d.name"><mat-icon aria-hidden="true">close</mat-icon></button> }
                  </span>
                }
                @if (!disabled()) {
                  @if (spans.length === 1) { <button type="button" class="link small" (click)="add(d.key)">Add a break</button> }
                  @if (d.key === firstOpen()) { <button type="button" class="link small" (click)="copy(d.key)">Copy to all open days</button> }
                }
              </div>
            } @else { <span class="muted small closed">Closed</span> }
          </li>
        }
      </ul>
    }
  `,
  styles: `
    :host { display: grid; gap: 10px; }
    .always { font-size: 0.9rem; }
    input[type='checkbox'] { width: 17px; height: 17px; accent-color: var(--primary); }
    ul { list-style: none; margin: 0; padding: 0; border: 1px solid var(--border); border-radius: 10px; }
    li { display: flex; gap: 8px 14px; align-items: center; padding: 8px 12px; flex-wrap: wrap; min-height: 50px; }
    li + li { border-top: 1px solid var(--border); }
    .day { display: flex; gap: 8px; align-items: center; width: 112px; font-size: 0.92rem; }
    .spans { display: flex; gap: 6px 12px; align-items: center; flex-wrap: wrap; }
    .span { display: inline-flex; gap: 6px; align-items: center; }
    input[type='time'] { font: inherit; padding: 6px 8px; border: 1px solid var(--border); border-radius: 8px; background: #fff; }
    .icon { border: none !important; padding: 4px !important; }
    mat-icon { font-size: 18px; width: 18px; height: 18px; }
  `,
})
export class HoursEditorComponent {
  readonly value = input.required<string>();
  readonly disabled = input(false);
  readonly changed = output<string>();

  protected readonly days = DAYS;
  protected readonly hours = computed(() => readHours(this.value()));
  protected readonly firstOpen = computed(() => {
    const open = DAYS.filter((d) => this.hours().days[d.key]?.length);
    return open.length > 1 ? open[0].key : null;
  });

  protected emit(h: OpeningHours): void {
    // Days in order and without empty ones, so the same hours are always the same text.
    const days: OpeningHours['days'] = {};
    for (const d of DAYS) if (h.days[d.key]?.length) days[d.key] = h.days[d.key];
    this.changed.emit(h.always ? '{"always":true,"days":{}}' : Object.keys(days).length ? JSON.stringify({ always: false, days }) : '');
  }

  private change(day: DayKey, spans: [string, string][]): void {
    this.emit({ always: false, days: { ...this.hours().days, [day]: spans } });
  }

  protected toggle(day: DayKey, open: boolean): void {
    // A day that opens takes the hours of another open day, which is usually right.
    const like = DAYS.map((d) => this.hours().days[d.key]).find((s) => s?.length) ?? [['09:00', '18:00']];
    this.change(day, open ? (like.map((s) => [...s]) as [string, string][]) : []);
  }

  protected set(day: DayKey, index: number, part: 0 | 1, time: string): void {
    const spans = (this.hours().days[day] ?? []).map((s) => [...s] as [string, string]);
    if (!spans[index] || !time) return;
    spans[index][part] = time;
    this.change(day, spans);
  }

  protected add(day: DayKey): void {
    const [first] = this.hours().days[day] ?? [];
    if (first) this.change(day, first[0] < '13:00' && first[1] > '15:00' ? [[first[0], '13:00'], ['15:00', first[1]]] : [first, ['19:00', '22:00']]);
  }

  protected drop(day: DayKey): void {
    const spans = this.hours().days[day] ?? [];
    if (spans.length === 2) this.change(day, [[spans[0][0], spans[1][1]]]);
  }

  protected copy(from: DayKey): void {
    const spans = this.hours().days[from] ?? [];
    const days = { ...this.hours().days };
    for (const d of DAYS) if (days[d.key]?.length) days[d.key] = spans.map((s) => [...s] as [string, string]);
    this.emit({ always: false, days });
  }
}
