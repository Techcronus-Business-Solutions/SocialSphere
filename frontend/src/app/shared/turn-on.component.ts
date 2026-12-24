import { Component, computed, inject, input } from '@angular/core';
import { MatIconModule } from '@angular/material/icon';
import { RouterLink } from '@angular/router';
import { AccountStateService } from '../core/account-state.service';
import { FeatureAccessService } from '../core/feature-access.service';
import { FeatureKey, SocialPlatform } from '../core/models';

/**
 * Shown where a feature isn't available yet: a sentence saying what it would do, and the button that gets it. Connects the
 * account first when it isn't connected.
 */
@Component({
  selector: 'app-turn-on',
  imports: [MatIconModule, RouterLink],
  template: `
    <div class="turn-on" [class.compact]="compact()">
      <span class="platform-dot" [class]="platform()" aria-hidden="true">{{ platform()[0] }}</span>
      <div class="text">
        <strong>{{ title() }}</strong>
        <span class="small muted">{{ text() || info()?.description }}</span>
      </div>
      @if (!connected()) {
        <a class="btn" routerLink="/settings/accounts"><mat-icon aria-hidden="true">link</mat-icon>Connect {{ platform() }}</a>
      } @else if (info()?.offered) {
        <button type="button" class="primary" (click)="access.turnOn(platform(), [feature()])" [disabled]="!!access.opening()">
          {{ access.opening() === platform() + ':' + feature() ? 'Opening Facebook…' : 'Turn on' }}
        </button>
      } @else {
        <span class="small muted">Not available yet</span>
      }
    </div>
  `,
  styles: `
    .turn-on { display: flex; align-items: center; gap: 12px; padding: 14px 16px; border: 1px solid #dccbfb; border-radius: 12px; background: #faf6ff; flex-wrap: wrap; }
    .turn-on.compact { padding: 10px 12px; }
    .text { display: grid; gap: 2px; flex: 1 1 220px; }
    button, .btn { flex: none; }
    mat-icon { font-size: 18px; width: 18px; height: 18px; }
  `,
})
export class TurnOnComponent {
  protected readonly access = inject(FeatureAccessService);
  private readonly accounts = inject(AccountStateService);

  readonly platform = input.required<SocialPlatform>();
  readonly feature = input.required<FeatureKey>();
  readonly heading = input<string | null>(null);
  readonly text = input<string | null>(null);
  readonly compact = input(false);

  private readonly account = computed(() => this.accounts.accounts().find((a) => a.platform === this.platform()));
  protected readonly connected = computed(() => !!this.account()?.configured);
  protected readonly info = computed(() => this.account()?.features.find((f) => f.key === this.feature()));
  protected readonly title = computed(() => this.heading() ?? (this.connected() ? `${this.info()?.name ?? 'This'} for ${this.platform()} is off` : `${this.platform()} isn’t connected`));
}
