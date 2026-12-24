import { Component, inject, input, output } from '@angular/core';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { RouterLink } from '@angular/router';
import { FeatureAccessService } from '../../core/feature-access.service';
import { StatsChannel } from '../../core/models';

/** Where the numbers come from: each connected account with its followers and when it was last read, or the button that turns real numbers on. */
@Component({
  selector: 'app-stats-channels',
  imports: [MatIconModule, MatProgressSpinnerModule, RouterLink],
  template: `
    <ul>
      @for (c of channels(); track c.platform) {
        <li>
          <span class="platform-dot" [class]="c.platform" aria-hidden="true">{{ c.platform[0] }}</span>
          @if (c.on) {
            <span class="what"><strong>{{ c.name }}</strong><span class="small muted">{{ c.followers !== null ? c.followers.toLocaleString('en-US') + ' followers' : c.platform }}{{ c.updatedAt ? ', updated ' + ago(c.updatedAt) : '' }}</span>
              @if (c.note) { <span class="small note">{{ c.note }}</span> }</span>
          } @else if (c.connected) {
            <span class="what"><strong>{{ c.name }}</strong><span class="small muted">Your real reach, views and followers can show here.</span></span>
            @if (c.turnOn) { <button type="button" (click)="access.turnOn(c.platform, [c.turnOn!])" [disabled]="!!access.opening()">{{ access.opening()?.startsWith(c.platform) ? 'Opening Facebook…' : 'Turn on' }}</button> }
          } @else {
            <span class="what"><strong>{{ c.platform }}</strong><span class="small muted">Not connected</span></span><a class="btn" routerLink="/settings/accounts">Connect</a>
          }
        </li>
      }
    </ul>
    @if (anyOn()) {
      <button type="button" class="update" (click)="update.emit()" [disabled]="updating()">@if (updating()) { <mat-spinner diameter="16" />Updating… } @else { <mat-icon aria-hidden="true">refresh</mat-icon>Update now }</button>
    }
  `,
  styles: `
    :host { display: flex; gap: 12px; align-items: center; flex-wrap: wrap; }
    ul { list-style: none; margin: 0; padding: 0; display: flex; gap: 12px; flex: 1; flex-wrap: wrap; }
    li { display: flex; gap: 10px; align-items: center; flex: 1 1 280px; padding: 10px 14px; background: var(--surface); border: 1px solid var(--border); border-radius: 12px; }
    .what { display: grid; gap: 1px; flex: 1; min-width: 0; }
    .note { color: #7a4d00; }
    li button, li .btn { padding: 6px 12px !important; font-size: 0.85rem !important; }
    mat-icon { font-size: 18px; width: 18px; height: 18px; }
  `,
})
export class StatsChannelsComponent {
  protected readonly access = inject(FeatureAccessService);
  readonly channels = input.required<StatsChannel[]>();
  readonly updating = input(false);
  readonly update = output<void>();

  protected anyOn(): boolean { return this.channels().some((c) => c.on); }

  protected ago(iso: string): string {
    const min = Math.max(0, Math.round((Date.now() - Date.parse(iso)) / 60_000));
    if (min < 1) return 'just now';
    if (min < 60) return `${min} min ago`;
    if (min < 48 * 60) return `${Math.round(min / 60)} h ago`;
    return `${Math.round(min / 1440)} days ago`;
  }
}
