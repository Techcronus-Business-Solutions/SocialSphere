import { Component, computed, inject, input, output } from '@angular/core';
import { MatIconModule } from '@angular/material/icon';
import { AccountStateService } from '../core/account-state.service';
import { LiveOutcomeService, Target } from '../core/live-outcome.service';

/**
 * One plain line about something that is scheduled (or about to be): "Goes live on your real Facebook Page", or that it is only
 * practice and why. For text from the sample writer that nobody confirmed it can offer the button that changes that.
 */
@Component({
  selector: 'app-goes-live',
  imports: [MatIconModule],
  template: `
    @if (accounts.loaded() && targets().length) {
      @let o = outcome();
      @if (o.names) {
        <p class="small"><mat-icon aria-hidden="true">public</mat-icon><span>Goes live on {{ o.names }}.</span></p>
      }
      @if (o.practice; as p) {
        <div class="alert small" [class.warn]="o.waiting" [class.info]="!o.waiting">
          <strong>{{ p.title }}</strong>
          <span>{{ p.text }}{{ o.waiting && hint() ? ' ' + hint() : '' }}</span>
          @if (o.waiting && offer()) {
            <div class="row"><button type="button" (click)="confirm.emit()" [disabled]="busy()"><mat-icon aria-hidden="true">check</mat-icon>I’ve read it, post it live</button></div>
          }
        </div>
      }
    }
  `,
  styles: `
    :host { display: grid; gap: 8px; }
    :host:empty { display: none; }
    p { display: flex; gap: 8px; align-items: flex-start; margin: 0; color: #14613a; }
    .alert .row { margin-top: 4px; }
    mat-icon { font-size: 18px; width: 18px; height: 18px; flex: none; margin-top: 1px; }
    button mat-icon { margin: 0; vertical-align: -4px; }
  `,
})
export class GoesLiveComponent {
  protected readonly accounts = inject(AccountStateService);
  private readonly outcomes = inject(LiveOutcomeService);

  readonly targets = input.required<readonly Target[]>();
  /** What the person said about text from the sample writer. */
  readonly confirmed = input(false);
  readonly what = input<'post' | 'story'>('post');
  /** What to do about it, after the reason. */
  readonly hint = input('');
  /** Offer the button that confirms it. */
  readonly offer = input(false);
  readonly busy = input(false);
  readonly confirm = output<void>();

  protected readonly outcome = computed(() => this.outcomes.of(this.targets(), this.confirmed(), this.what()));
}
