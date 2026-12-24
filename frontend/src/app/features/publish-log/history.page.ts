import { Component, OnInit, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ApiService, errorMessage } from '../../core/api.service';
import { PublishResult } from '../../core/models';
import { ZonedDatePipe } from '../../shared/zoned-date.pipe';

@Component({
  selector: 'app-history-page',
  imports: [RouterLink, ZonedDatePipe],
  template: `
    <div class="page">
      <div class="page-head row">
        <div>
          <p class="muted">Everything that was published or tried, live or practice. Times are shown in your time zone.</p>
        </div>
        <span class="spacer"></span>
        <button (click)="load()">Refresh</button>
      </div>

      @if (error()) { <div class="alert bad">{{ error() }}</div> }

      @if (items().length === 0 && !error()) {
        <div class="card muted">Nothing published yet.</div>
      } @else {
        <div class="card list">
          @for (r of items(); track r.id) {
            <div class="item">
              <span class="platform-dot" [class]="r.platform">{{ r.platform[0] }}</span>
              <div class="main">
                <div class="row">
                  @if (!r.success && r.unsure) { <span class="badge warn">Please check</span> }
                  @else if (!r.success) { <span class="badge bad">Failed</span> }
                  @else if (r.simulated) { <span class="badge demo">Practice</span> }
                  @else { <span class="badge ok">Live</span> }
                  @if (r.isDemoContent) { <span class="badge demo plain">Sample content</span> }
                  <span class="muted small">{{ r.at | zonedDate }}</span>
                </div>
                <p>{{ r.message }}</p>
                @for (why of r.reasons; track $index) { <p class="small">{{ why }}</p> }
                <p class="muted small preview">“{{ r.textPreview }}”</p>
                @if (r.permalinkHint || r.savedPostId) {
                  <p class="small links">
                    @if (r.permalinkHint) { <a [href]="r.permalinkHint" target="_blank" rel="noopener noreferrer">View the post on {{ r.platform }}</a> }
                    @if (r.savedPostId) { <a [routerLink]="['/composer', r.savedPostId]">Open in SocialSphere</a> }
                  </p>
                }
              </div>
            </div>
          }
        </div>
      }
    </div>
  `,
  styles: `
    .list { padding: 0; }
    .item { display: flex; gap: 12px; padding: 14px 18px; border-bottom: 1px solid var(--border); }
    .item:last-child { border-bottom: none; }
    .main { display: grid; gap: 4px; min-width: 0; }
    .preview { white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
    .links { display: flex; gap: 16px; flex-wrap: wrap; }
  `,
})
export class HistoryPage implements OnInit {
  private readonly api = inject(ApiService);
  readonly items = signal<PublishResult[]>([]);
  readonly error = signal<string | null>(null);

  ngOnInit(): void {
    this.load();
  }

  load(): void {
    this.api.history().subscribe({
      next: (list) => {
        this.items.set(list);
        this.error.set(null);
      },
      error: (e) => this.error.set(errorMessage(e)),
    });
  }
}
