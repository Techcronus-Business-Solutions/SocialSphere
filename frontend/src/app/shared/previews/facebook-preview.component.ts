import { Component, computed, input, signal } from '@angular/core';
import { GridMediaComponent, PreviewMedia } from './preview-media';
import { RichTextComponent } from './rich-text';

/** Approximates a Facebook Page post: header, text with "See more", pictures, video or link card, reactions bar, first comment. */
@Component({
  selector: 'app-facebook-preview',
  imports: [RichTextComponent, GridMediaComponent],
  template: `
    <article class="fb">
      @if (isDemo()) { <div class="ribbon">DEMO</div> }
      <header>
        <span class="avatar">{{ initial() }}</span>
        <div class="who">
          <strong>{{ pageName() }}</strong>
          <span class="meta">Just now · <svg viewBox="0 0 16 16"><circle cx="8" cy="8" r="6.5"/><path d="M1.5 8h13M8 1.5c2 2 2 11 0 13M8 1.5c-2 2-2 11 0 13"/></svg></span>
        </div>
        <span class="dots" [class.demo]="isDemo()">•••</span>
      </header>

      <div class="text">
        <app-rich-text [text]="shownText()" />@if (truncated()) {<button class="more" (click)="expanded.set(true)">… See more</button>}
      </div>

      @if (media().length) {
        <app-grid-media [media]="media()" />
      } @else if (link()) {
        <a class="linkcard" [href]="link()" target="_blank" rel="noopener noreferrer">
          <div class="lc-img"><span>{{ domain() }}</span></div>
          <div class="lc-body">
            <span class="lc-domain">{{ domain().toUpperCase() }}</span>
            <span class="lc-title">{{ linkTitle() }}</span>
          </div>
        </a>
      }

      <div class="reactions"><span class="emo">👍</span><span class="muted">Be the first to react</span></div>
      <div class="buttons">
        <span>👍 Like</span><span>💬 Comment</span><span>↪ Share</span>
      </div>
      @if (firstComment()) {
        <div class="comment"><span class="avatar small">{{ initial() }}</span><div><strong>{{ pageName() }}</strong><app-rich-text [text]="firstComment()" /></div></div>
      }
    </article>
  `,
  styles: `
    :host { display: block; --link-color: #0064d1; }
    .fb { position: relative; overflow: hidden; width: 100%; max-width: 500px; margin: 0 auto; background: #fff; border-radius: 10px; border: 1px solid #dadde1; box-shadow: 0 1px 2px rgba(0,0,0,.1); font-family: 'Segoe UI', Helvetica, Arial, sans-serif; font-size: 15px; color: #050505; }
    header { display: flex; align-items: center; gap: 8px; padding: 12px 16px 0; }
    .avatar { width: 40px; height: 40px; border-radius: 50%; background: var(--fb); color: #fff; display: grid; place-items: center; font-weight: 700; }
    .who { display: grid; line-height: 1.25; }
    .who strong { font-size: 15px; }
    .meta { font-size: 13px; color: #65676b; display: inline-flex; align-items: center; gap: 4px; }
    .meta svg { width: 12px; height: 12px; fill: none; stroke: #65676b; stroke-width: 1.2; }
    .dots { margin-left: auto; color: #65676b; }
    .dots.demo { margin-right: 34px; }
    .text { padding: 10px 16px 12px; line-height: 1.38; }
    /* The extra selector parts outrank the app-wide button styles, which would otherwise draw a box around it. */
    .text button.more { display: inline; border: none; background: none; padding: 0; border-radius: 0; font: inherit; font-weight: 600; color: #050505; cursor: pointer; }
    .text button.more:hover:not(:disabled) { background: none; }
    .comment { display: flex; gap: 8px; padding: 4px 16px 14px; font-size: 13px; overflow-wrap: anywhere; }
    .comment > div { background: #f0f2f5; border-radius: 16px; padding: 8px 12px; display: grid; gap: 2px; }
    .avatar.small { width: 30px; height: 30px; font-size: 12px; flex: none; }
    .linkcard { display: block; text-decoration: none; color: inherit; border-top: 1px solid #dadde1; border-bottom: 1px solid #dadde1; }
    .lc-img { aspect-ratio: 1.91 / 1; background: linear-gradient(135deg, #dbeafe, #93c5fd); display: grid; place-items: center; color: #1e3a8a; font-weight: 700; font-size: 18px; }
    .lc-body { background: #f0f2f5; padding: 10px 12px; display: grid; gap: 2px; }
    .lc-domain { font-size: 12px; color: #65676b; }
    .lc-title { font-weight: 600; font-size: 16px; }
    .reactions { display: flex; align-items: center; gap: 6px; padding: 10px 16px; font-size: 14px; color: #65676b; }
    .emo { width: 18px; height: 18px; border-radius: 50%; background: var(--fb); display: grid; place-items: center; font-size: 10px; }
    .buttons { display: flex; justify-content: space-around; border-top: 1px solid #ced0d4; margin: 0 16px; padding: 6px 0 8px; color: #65676b; font-weight: 600; font-size: 14px; }
    .ribbon { position: absolute; top: 14px; right: -34px; transform: rotate(45deg); background: var(--demo); color: #fff; font-size: 11px; font-weight: 700; padding: 3px 40px; z-index: 2; letter-spacing: 1px; }
  `,
})
export class FacebookPreviewComponent {
  readonly text = input.required<string>();
  readonly pageName = input('Your Page');
  readonly link = input<string | null | undefined>(null);
  readonly media = input<PreviewMedia[]>([]);
  readonly firstComment = input('');
  readonly isDemo = input(false);

  readonly expanded = signal(false);

  // Facebook shows roughly the first 480 characters (or ~5 lines) before "See more".
  private static readonly CUTOFF = 480;

  readonly initial = computed(() => (this.pageName()[0] ?? '?').toUpperCase());
  readonly truncated = computed(() => !this.expanded() && this.text().length > FacebookPreviewComponent.CUTOFF);
  readonly shownText = computed(() => (this.truncated() ? this.text().slice(0, FacebookPreviewComponent.CUTOFF).trimEnd() : this.text()));
  readonly domain = computed(() => {
    try {
      return new URL(this.link() ?? '').hostname.replace(/^www\./, '');
    } catch {
      return '';
    }
  });
  readonly linkTitle = computed(() => {
    try {
      const path = new URL(this.link() ?? '').pathname.split('/').filter(Boolean).pop();
      return path ? decodeURIComponent(path).replace(/[-_]/g, ' ') : this.pageName();
    } catch {
      return this.pageName();
    }
  });
}
