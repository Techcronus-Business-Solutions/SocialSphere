import { Component, computed, input, output, signal } from '@angular/core';
import { MatIconModule } from '@angular/material/icon';
import { MatMenuModule } from '@angular/material/menu';
import { RouterLink } from '@angular/router';
import { StudioOption, VariationStyle } from '../core/models';

/** One idea written by the Content Studio, with the actions that can be taken on it. */
@Component({
  selector: 'app-option-card',
  imports: [RouterLink, MatIconModule, MatMenuModule],
  template: `
    <article class="idea" [attr.aria-label]="'Idea ' + number() + ': ' + option().angle">
      <header>
        <span class="num" aria-hidden="true">{{ number() }}</span>
        <span class="angle">{{ option().angle }}</span>
        <span class="spacer"></span>
        <span class="count small" [class.over]="option().characterCount > option().characterLimit">
          {{ option().characterCount }} / {{ option().characterLimit }}
        </span>
      </header>

      <div class="copy">
        @if (option().hook) { <p class="hook">{{ option().hook }}</p> }
        <p class="caption">{{ option().caption }}</p>
        @if (option().callToAction) { <p class="cta">{{ option().callToAction }}</p> }
        @if (option().hashtags.length) {
          <ul class="tags" aria-label="Hashtags">
            @for (t of option().hashtags; track t) { <li>{{ t }}</li> }
          </ul>
        }
      </div>

      <p class="image small muted">
        <mat-icon aria-hidden="true">image</mat-icon>
        <span><strong>Image idea:</strong> {{ option().imageIdea }}</span>
      </p>

      @for (w of option().warnings; track w) {
        <p class="warning small"><mat-icon aria-hidden="true">info</mat-icon><span>{{ w }}</span></p>
      }

      <footer>
        @if (savedId(); as id) {
          <span class="saved"><mat-icon aria-hidden="true">check_circle</mat-icon>Saved as a draft</span>
          <a class="btn" [routerLink]="['/composer', id]">Open in composer</a>
        } @else {
          <button type="button" class="primary" (click)="save.emit()" [disabled]="saving() || busy()">
            <mat-icon aria-hidden="true">bookmark_add</mat-icon>{{ saving() ? 'Saving…' : 'Save draft' }}
          </button>
          <button type="button" (click)="edit.emit()" [disabled]="busy()">
            <mat-icon aria-hidden="true">edit</mat-icon>Edit in composer
          </button>
        }
        <button type="button" [matMenuTriggerFor]="more" [disabled]="busy()" aria-label="More like this">
          <mat-icon aria-hidden="true">auto_awesome</mat-icon>More like this
        </button>
        <button type="button" class="link" (click)="copy()" [attr.aria-label]="copied() ? 'Copied to clipboard' : 'Copy post text'">
          <mat-icon aria-hidden="true">{{ copied() ? 'check' : 'content_copy' }}</mat-icon>{{ copied() ? 'Copied' : 'Copy' }}
        </button>
      </footer>

      <mat-menu #more="matMenu">
        <button mat-menu-item type="button" (click)="rewrite.emit('different')">
          <mat-icon>shuffle</mat-icon><span>A different angle</span>
        </button>
        <button mat-menu-item type="button" (click)="rewrite.emit('shorter')">
          <mat-icon>short_text</mat-icon><span>Shorter</span>
        </button>
        <button mat-menu-item type="button" [matMenuTriggerFor]="tones">
          <mat-icon>record_voice_over</mat-icon><span>Change the tone</span>
        </button>
      </mat-menu>
      <mat-menu #tones="matMenu">
        @for (t of toneChoices; track t.value) {
          <button mat-menu-item type="button" (click)="rewrite.emit(t.value)">{{ t.label }}</button>
        }
      </mat-menu>
    </article>
  `,
  styles: `
    :host { display: block; }
    .idea { background: var(--surface); border: 1px solid var(--border); border-radius: var(--radius); box-shadow: var(--shadow); padding: 16px 18px; display: grid; gap: 12px; }
    header { display: flex; align-items: center; gap: 10px; }
    .num { width: 24px; height: 24px; border-radius: 50%; background: var(--brand-ink); color: #fff; display: inline-grid; place-items: center; font-size: 0.78rem; font-weight: 700; }
    .angle { font-weight: 650; }
    .spacer { flex: 1; }
    .count { color: var(--muted); font-variant-numeric: tabular-nums; }
    .count.over { color: var(--bad); font-weight: 600; }
    .copy { display: grid; gap: 10px; }
    .copy p { white-space: pre-wrap; overflow-wrap: anywhere; line-height: 1.5; }
    .hook { font-weight: 650; font-size: 1.02rem; }
    .cta { color: var(--text); }
    .tags { list-style: none; margin: 0; padding: 0; display: flex; flex-wrap: wrap; gap: 6px; }
    .tags li { background: #f4edff; color: #44018a; border-radius: 999px; padding: 2px 10px; font-size: 0.8rem; }
    .image, .warning { display: flex; gap: 8px; align-items: flex-start; margin: 0; }
    .image mat-icon, .warning mat-icon { font-size: 18px; width: 18px; height: 18px; flex: none; margin-top: 1px; }
    .warning { color: var(--warn); background: var(--warn-bg); border-radius: 8px; padding: 8px 10px; }
    footer { display: flex; flex-wrap: wrap; gap: 6px; align-items: center; border-top: 1px solid var(--border); padding-top: 12px; }
    footer button, footer a.btn { padding: 7px 10px; font-size: 0.88rem; }
    footer mat-icon { font-size: 18px; width: 18px; height: 18px; }
    footer .link { margin-left: auto; }
    .saved { display: inline-flex; align-items: center; gap: 6px; color: var(--ok); font-weight: 600; font-size: 0.9rem; }
  `,
})
export class OptionCardComponent {
  readonly option = input.required<StudioOption>();
  readonly index = input(0);
  readonly savedId = input<string | null>(null);
  readonly saving = input(false);
  /** True while another request is running, so rewrites and saves don't overlap. */
  readonly busy = input(false);

  readonly save = output<void>();
  readonly edit = output<void>();
  readonly rewrite = output<VariationStyle>();

  protected readonly number = computed(() => this.index() + 1);
  protected readonly copied = signal(false);
  protected readonly toneChoices: { value: VariationStyle; label: string }[] = [
    { value: 'friendly', label: 'Friendly' },
    { value: 'professional', label: 'Professional' },
    { value: 'playful', label: 'Playful' },
    { value: 'urgent', label: 'Urgent / limited-time' },
  ];

  protected async copy(): Promise<void> {
    try {
      await navigator.clipboard.writeText(this.option().fullText);
    } catch {
      // Clipboard access can be blocked (for example on plain http). Fall back to a temporary textarea.
      const ta = document.createElement('textarea');
      ta.value = this.option().fullText;
      ta.style.position = 'fixed';
      ta.style.opacity = '0';
      document.body.appendChild(ta);
      ta.select();
      document.execCommand('copy');
      ta.remove();
    }
    this.copied.set(true);
    setTimeout(() => this.copied.set(false), 2000);
  }
}
