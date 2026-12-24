import { Component } from '@angular/core';
import { MatIconModule } from '@angular/material/icon';
import { RouterLink, RouterLinkActive } from '@angular/router';

/** Switches between the parts of the AI Content Studio: AI-written posts, posts written by hand, and stories. */
@Component({
  selector: 'app-studio-tabs',
  imports: [RouterLink, RouterLinkActive, MatIconModule],
  template: `
    <nav class="tabs" aria-label="AI Content Studio sections">
      <a routerLink="/studio" routerLinkActive="active" [routerLinkActiveOptions]="{ exact: true }"><mat-icon aria-hidden="true">auto_awesome</mat-icon>AI posts</a>
      <a routerLink="/studio/manual" routerLinkActive="active"><mat-icon aria-hidden="true">edit_note</mat-icon>Manual post</a>
      <a routerLink="/studio/story" routerLinkActive="active"><mat-icon aria-hidden="true">auto_stories</mat-icon>Stories <span class="new">New</span></a>
    </nav>
  `,
  styles: `
    .tabs { display: inline-flex; gap: 4px; padding: 4px; border: 1px solid var(--border); border-radius: 12px; background: #fff; justify-self: start; }
    a { display: inline-flex; align-items: center; gap: 6px; padding: 7px 16px; border-radius: 8px; text-decoration: none; color: var(--text); font-weight: 600; font-size: 0.92rem; }
    a:hover { background: #f3f4f8; }
    a.active { background: var(--brand-ink); color: #fff; }
    mat-icon { font-size: 18px; width: 18px; height: 18px; }
    .new { font-size: 0.65rem; background: var(--demo-bg); color: var(--demo); border-radius: 99px; padding: 1px 7px; text-transform: uppercase; letter-spacing: .5px; }
    a.active .new { background: #fff; }
    @media (max-width: 520px) {
      .tabs { display: flex; }
      a { flex: 1; justify-content: center; text-align: center; padding: 8px 6px; font-size: 0.86rem; }
      mat-icon, .new { display: none; }
    }
  `,
})
export class StudioTabsComponent {}
