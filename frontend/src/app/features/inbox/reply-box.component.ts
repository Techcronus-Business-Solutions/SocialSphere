import { Component, ElementRef, afterNextRender, computed, inject, input, output, signal, viewChild } from '@angular/core';
import { MatIconModule } from '@angular/material/icon';
import { ApiService, errorMessage } from '../../core/api.service';
import { Suggestions, TONES, Tone } from '../../core/models';
import { ToastService } from '../../core/toast.service';

const last = { tone: 'friendly' as Tone };

/** Where an answer is written, with AI ideas to start from. An idea only fills the box; the person reads it and sends it. */
@Component({
  selector: 'app-reply-box',
  imports: [MatIconModule],
  template: `
    <div class="box">
      <textarea #area rows="2" [value]="text()" [placeholder]="placeholder()" [disabled]="busy()" maxlength="2000" [attr.aria-label]="placeholder()"
                (input)="text.set($any($event.target).value)" (keydown.control.enter)="submit()" (keydown.meta.enter)="submit()"></textarea>
      @if (ideas(); as r) {
        <div class="ideas">
          @if (r.kind === 'complaint') { <p class="small care"><mat-icon aria-hidden="true">priority_high</mat-icon>This reads like a complaint. Check the facts before you send.</p> }
          @if (r.notice) { <p class="small muted">{{ r.notice }}</p> }
          @for (o of r.options; track o) { <button type="button" class="idea" (click)="take(o)">{{ o }}</button> }
          <span class="small muted">{{ r.sourceLabel }}. Tap one to put it in the box, then change what you like.</span>
        </div>
      }
      @if (helping()) {
        <div class="help">
          <label class="field">Anything it should mention? <input type="text" maxlength="500" [value]="notes()" (input)="notes.set($any($event.target).value)" placeholder="e.g. open till 8, delivery is free over 500" (keydown.enter)="suggest()" /></label>
          <label class="field">Tone <select [value]="tone()" (change)="tone.set($any($event.target).value)">@for (t of tones; track t.value) { <option [value]="t.value" [selected]="t.value === tone()">{{ t.label }}</option> }</select></label>
          <button type="button" (click)="suggest()" [disabled]="thinking()">{{ thinking() ? 'Thinking…' : ideas() ? 'More ideas' : 'Get ideas' }}</button>
        </div>
      }
      <div class="row">
        <button type="button" class="primary" (click)="submit()" [disabled]="busy() || !text().trim()"><mat-icon aria-hidden="true">send</mat-icon>{{ busy() ? 'Sending…' : 'Send' }}</button>
        @if (!helping()) { <button type="button" (click)="start()"><mat-icon aria-hidden="true">auto_awesome</mat-icon>Suggest an answer</button> }
        @if (cancellable()) { <button type="button" class="link" (click)="cancelled.emit()">Cancel</button> }
      </div>
    </div>
  `,
  styles: `
    .box { display: grid; gap: 10px; }
    textarea { min-height: 62px !important; }
    .ideas { display: grid; gap: 6px; }
    .idea { text-align: left; font-weight: 400 !important; background: #faf6ff !important; border-color: #dccbfb !important; white-space: pre-wrap; line-height: 1.4; }
    .idea:hover { background: #f1e7ff !important; }
    .care { display: flex; gap: 6px; align-items: center; color: #7a4d00; }
    .help { display: grid; grid-template-columns: minmax(0, 1fr) 150px auto; gap: 10px; align-items: end; }
    mat-icon { font-size: 18px; width: 18px; height: 18px; }
    @media (max-width: 620px) { .help { grid-template-columns: 1fr; } }
  `,
})
export class ReplyBoxComponent {
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);

  /** What is being answered. */
  readonly to = input.required<string>();
  readonly post = input<string | null>(null);
  readonly author = input<string | null>(null);
  readonly placeholder = input('Write an answer');
  readonly busy = input(false);
  readonly cancellable = input(true);
  readonly send = output<string>();
  readonly cancelled = output<void>();

  private readonly area = viewChild<ElementRef<HTMLTextAreaElement>>('area');
  protected readonly tones = TONES;
  readonly text = signal('');
  protected readonly helping = signal(false);
  protected readonly thinking = signal(false);
  protected readonly notes = signal('');
  protected readonly tone = signal<Tone>(last.tone);
  protected readonly ideas = signal<Suggestions | null>(null);
  protected readonly ready = computed(() => this.text().trim().length > 0);

  constructor() {
    afterNextRender(() => { if (this.cancellable()) this.area()?.nativeElement.focus(); });
  }

  /** Empties the box after an answer went out. */
  clear(): void {
    this.text.set('');
    this.ideas.set(null);
    this.helping.set(false);
  }

  protected submit(): void {
    if (this.ready() && !this.busy()) this.send.emit(this.text().trim());
  }

  protected start(): void {
    this.helping.set(true);
    this.suggest();
  }

  protected suggest(): void {
    if (this.thinking()) return;
    last.tone = this.tone();
    this.thinking.set(true);
    this.api.suggestReply({ text: this.to(), post: this.post(), author: this.author(), notes: this.notes().trim() || null, tone: this.tone() }).subscribe({
      next: (r) => { this.thinking.set(false); this.ideas.set(r); },
      error: (e) => { this.thinking.set(false); this.toast.show(errorMessage(e), 'error'); },
    });
  }

  protected take(option: string): void {
    this.text.set(option);
    this.area()?.nativeElement.focus();
  }
}
