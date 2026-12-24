import { Component, computed, input, signal } from '@angular/core';
import { PreviewMedia, SwipeMediaComponent } from './preview-media';
import { RichTextComponent } from './rich-text';

/** Approximates an Instagram feed post: pictures to swipe through, action row, truncated caption with "more", first comment. */
@Component({
  selector: 'app-instagram-preview',
  imports: [RichTextComponent, SwipeMediaComponent],
  template: `
    <article class="ig">
      @if (isDemo()) { <div class="ribbon">DEMO</div> }
      <header>
        <span class="ring"><span class="avatar">{{ initial() }}</span></span>
        <div class="who">
          <strong>{{ handleNoAt() }}@if (collaborators().length) { <span class="with"> and {{ collaborators().join(', ') }}</span> }</strong>
          @if (isDemo()) { <span class="sub">Sample account</span> }
        </div>
        <span class="dots" [class.demo]="isDemo()">•••</span>
      </header>

      @if (media().length) {
        <app-swipe-media [media]="media()" />
      } @else {
        <div class="media">
          <div class="placeholder">
            <span class="ph-title">{{ topic() || 'Your picture here' }}</span>
            <span class="ph-sub">Add a picture or video to see it here</span>
          </div>
        </div>
      }

      <div class="actions">
        <svg viewBox="0 0 24 24"><path d="M16.8 3.5c-1.9 0-3.6 1-4.8 2.6C10.8 4.5 9.1 3.5 7.2 3.5 4 3.5 1.5 6.1 1.5 9.4c0 5.9 8.6 10.6 10.5 11.6 1.9-1 10.5-5.7 10.5-11.6 0-3.3-2.5-5.9-5.7-5.9z"/></svg>
        <svg viewBox="0 0 24 24"><path d="M20.7 16.9A10 10 0 1 0 17 20.6L22 22z"/></svg>
        <svg viewBox="0 0 24 24"><path d="M22 3 9.2 10.1M22 3l-7 18-4.8-9.6L2 9z"/></svg>
        <span class="spacer"></span>
        <svg viewBox="0 0 24 24"><path d="M20 21 12 14.5 4 21V3h16z"/></svg>
      </div>

      <div class="body">
        <p class="likes">Be the first to like this</p>
        <p class="caption">
          <strong>{{ handleNoAt() }}</strong>&nbsp;<app-rich-text [text]="shownCaption()" [linksClickable]="false" />@if (truncated()) {<button class="more" (click)="expanded.set(true)">… more</button>}
        </p>
        @if (firstComment()) {
          <p class="comment"><strong>{{ handleNoAt() }}</strong>&nbsp;<app-rich-text [text]="firstComment()" [linksClickable]="false" /></p>
        }
        <p class="time">JUST NOW</p>
      </div>
    </article>
  `,
  styles: `
    :host { display: block; --link-color: #00376b; }
    .ig { position: relative; width: 100%; max-width: 400px; margin: 0 auto; background: #fff; border: 1px solid #dbdbdb; border-radius: 10px; overflow: hidden; font-family: -apple-system, 'Segoe UI', Roboto, Helvetica, Arial, sans-serif; font-size: 14px; color: #000; }
    header { display: flex; align-items: center; gap: 10px; padding: 10px 12px; }
    .ring { padding: 2px; border-radius: 50%; background: var(--ig); display: inline-flex; }
    .avatar { width: 32px; height: 32px; border-radius: 50%; border: 2px solid #fff; background: #efefef; display: grid; place-items: center; font-weight: 700; font-size: 13px; }
    .who { display: grid; line-height: 1.2; }
    .who strong { font-size: 14px; }
    .sub { font-size: 11px; color: #737373; }
    .dots { margin-left: auto; letter-spacing: 1px; }
    .dots.demo { margin-right: 34px; }
    .media { position: relative; aspect-ratio: 4 / 5; background: #fafafa; }
    .with { font-weight: 400; }
    .comment { line-height: 1.4; margin: 0; color: #262626; font-size: 13px; overflow-wrap: anywhere; }
    .placeholder { width: 100%; height: 100%; display: grid; place-content: center; text-align: center; gap: 8px; padding: 24px; color: #fff; background: linear-gradient(160deg, #fdba74, #ec4899 55%, #7c3aed); }
    .ph-title { font-size: 22px; font-weight: 700; text-shadow: 0 1px 6px rgba(0,0,0,.2); }
    .ph-sub { font-size: 12px; opacity: .85; }
    .actions { display: flex; gap: 14px; padding: 10px 12px 4px; }
    .actions svg { width: 24px; height: 24px; fill: none; stroke: #000; stroke-width: 1.8; stroke-linejoin: round; }
    .spacer { flex: 1; }
    .body { padding: 2px 12px 14px; display: grid; gap: 6px; }
    .likes { font-weight: 600; }
    .caption { line-height: 1.4; margin: 0; }
    /* The extra selector parts outrank the app-wide button styles, which would otherwise draw a box around it. */
    .caption button.more { display: inline; border: none; background: none; padding: 0; border-radius: 0; color: #737373; font: inherit; cursor: pointer; }
    .caption button.more:hover:not(:disabled) { background: none; }
    .time { font-size: 10px; color: #737373; letter-spacing: .2px; }
    .ribbon { position: absolute; top: 14px; right: -34px; transform: rotate(45deg); background: var(--demo); color: #fff; font-size: 11px; font-weight: 700; padding: 3px 40px; z-index: 2; letter-spacing: 1px; }
  `,
})
export class InstagramPreviewComponent {
  readonly caption = input.required<string>();
  readonly handle = input('@yourbusiness');
  readonly media = input<PreviewMedia[]>([]);
  readonly collaborators = input<string[]>([]);
  readonly firstComment = input('');
  readonly topic = input('');
  readonly isDemo = input(false);

  readonly expanded = signal(false);

  // Instagram's feed truncates captions after about 125 characters.
  private static readonly CUTOFF = 125;

  readonly handleNoAt = computed(() => this.handle().replace(/^@/, ''));
  readonly initial = computed(() => (this.handleNoAt()[0] ?? '?').toUpperCase());
  readonly truncated = computed(() => !this.expanded() && this.caption().length > InstagramPreviewComponent.CUTOFF);
  readonly shownCaption = computed(() => {
    const c = this.caption();
    if (!this.truncated()) return c;
    const firstBreak = c.indexOf('\n');
    const cut = firstBreak > 0 && firstBreak < InstagramPreviewComponent.CUTOFF ? firstBreak : InstagramPreviewComponent.CUTOFF;
    return c.slice(0, cut).trimEnd();
  });
}
