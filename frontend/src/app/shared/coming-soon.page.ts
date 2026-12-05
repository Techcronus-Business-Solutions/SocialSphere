import { Component, input } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { RouterLink } from '@angular/router';

/**
 * Temporary page for areas scheduled in a later build step. Route data supplies the text,
 * so each area has an honest description of what it will do instead of a dead screen.
 */
@Component({
  selector: 'app-coming-soon',
  imports: [MatIconModule, MatButtonModule, RouterLink],
  template: `
    <div class="page">
      <section class="card empty">
        <mat-icon class="big" aria-hidden="true">{{ icon() }}</mat-icon>
        <h2>{{ heading() }}</h2>
        <p class="muted">{{ description() }}</p>
        <span class="badge plain">Built in step {{ step() }}</span>
        <a mat-flat-button routerLink="/studio">Open AI Content Studio</a>
      </section>
    </div>
  `,
  styles: `
    .empty { display: grid; justify-items: center; text-align: center; gap: 12px; padding: 56px 24px; max-width: 640px; margin: 24px auto; }
    .big { font-size: 44px; width: 44px; height: 44px; color: var(--mat-sys-primary); }
  `,
})
export class ComingSoonPage {
  // Bound from route data via withComponentInputBinding().
  readonly heading = input('');
  readonly description = input('');
  readonly icon = input('construction');
  readonly step = input(2);
}
