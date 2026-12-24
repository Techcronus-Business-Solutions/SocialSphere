import { Component, inject, input, output, signal } from '@angular/core';
import { MatIconModule } from '@angular/material/icon';
import { ApiService, errorMessage } from '../../core/api.service';
import { AuthService } from '../../core/auth.service';
import { ProfileSuggestRequest, Suggestions, TONES, Tone } from '../../core/models';
import { ToastService } from '../../core/toast.service';

/** What was typed last time, so it doesn't have to be typed again for the next text. */
const last = { about: '', place: '', action: '', tone: 'friendly' as Tone, emojis: true };

/** "Write it with AI" for a profile text: a few words about the business in, three ready texts out. Nothing changes until one is chosen. */
@Component({
  selector: 'app-text-ideas',
  imports: [MatIconModule],
  template: `
    @if (!open()) {
      <button type="button" class="start" (click)="open.set(true)"><mat-icon aria-hidden="true">auto_awesome</mat-icon>Write it with AI</button>
    } @else {
      <div class="box" role="group" aria-label="Write it with AI">
        <div class="head"><strong>Write it with AI</strong><button type="button" class="link small" (click)="open.set(false)">Close</button></div>
        <label class="field">What does your business do?
          <input type="text" maxlength="300" [value]="about()" (input)="about.set($any($event.target).value)" placeholder="e.g. A family bakery with fresh bread, cakes to order and good coffee" />
        </label>
        <div class="two">
          <label class="field">Where <input type="text" maxlength="100" [value]="place()" (input)="place.set($any($event.target).value)" placeholder="e.g. Ahmedabad" /></label>
          @if (forBio()) { <label class="field">What should people do? <input type="text" maxlength="100" [value]="action()" (input)="action.set($any($event.target).value)" placeholder="e.g. Order on WhatsApp" /></label> }
          <label class="field">Tone
            <select [value]="tone()" (change)="tone.set($any($event.target).value)">@for (t of tones; track t.value) { <option [value]="t.value" [selected]="t.value === tone()">{{ t.label }}</option> }</select>
          </label>
        </div>
        <div class="row">
          <button type="button" class="primary" (click)="write()" [disabled]="busy() || about().trim().length < 3">{{ busy() ? 'Writing…' : result() ? 'Write three more' : 'Write three' }}</button>
          <label class="check"><input type="checkbox" [checked]="emojis()" (change)="emojis.set($any($event.target).checked)" />Use emojis</label>
          @if (result(); as r) { <span class="badge plain" [class.ok]="r.source === 'OpenAI'" [class.demo]="r.source !== 'OpenAI'">{{ r.sourceLabel }}</span> }
        </div>
        @if (result(); as r) {
          @if (r.notice) { <p class="small muted">{{ r.notice }}</p> }
          <ul>
            @for (o of r.options; track o) {
              <li><p>{{ o }}</p><div class="row"><span class="small muted">{{ count(o) }} characters</span><button type="button" (click)="use(o)">Use this</button></div></li>
            }
          </ul>
        }
      </div>
    }
  `,
  styles: `
    .start { color: var(--primary) !important; padding: 6px 12px !important; font-size: 0.85rem !important; }
    .box { display: grid; gap: 12px; padding: 14px; border: 1px solid #dccbfb; border-radius: 12px; background: #faf6ff; }
    .head { display: flex; justify-content: space-between; align-items: center; }
    .two { display: grid; grid-template-columns: repeat(auto-fit, minmax(170px, 1fr)); gap: 12px; }
    ul { list-style: none; margin: 0; padding: 0; display: grid; gap: 8px; }
    li { background: #fff; border: 1px solid var(--border); border-radius: 10px; padding: 10px 12px; display: grid; gap: 8px; }
    li p { white-space: pre-wrap; overflow-wrap: anywhere; }
    li .row { justify-content: space-between; }
    li button { padding: 5px 12px !important; font-size: 0.85rem !important; }
    mat-icon { font-size: 18px; width: 18px; height: 18px; }
  `,
})
export class TextIdeasComponent {
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);

  readonly for = input.required<ProfileSuggestRequest['for']>();
  readonly current = input('');
  readonly chosen = output<string>();

  protected readonly tones = TONES;
  protected readonly open = signal(false);
  protected readonly busy = signal(false);
  protected readonly result = signal<Suggestions | null>(null);
  protected readonly about = signal(last.about || (inject(AuthService).user()?.businessName ?? ''));
  protected readonly place = signal(last.place);
  protected readonly action = signal(last.action);
  protected readonly tone = signal<Tone>(last.tone);
  protected readonly emojis = signal(last.emojis);

  protected forBio(): boolean { return this.for() === 'instagram-bio'; }
  protected count(s: string): number { return [...s].length; }

  protected write(): void {
    if (this.busy()) return;
    Object.assign(last, { about: this.about(), place: this.place(), action: this.action(), tone: this.tone(), emojis: this.emojis() });
    this.busy.set(true);
    this.api.suggestProfile({
      for: this.for(), about: this.about().trim(), place: this.place().trim() || null, callToAction: this.forBio() ? this.action().trim() || null : null, tone: this.tone(), emojis: this.emojis(), current: this.current().trim() || null,
    }).subscribe({
      next: (r) => { this.busy.set(false); this.result.set(r); },
      error: (e) => { this.busy.set(false); this.toast.show(errorMessage(e), 'error'); },
    });
  }

  protected use(text: string): void {
    this.chosen.emit(text);
    this.open.set(false);
    this.result.set(null);
  }
}
