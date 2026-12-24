import { Component, computed, input, linkedSignal } from '@angular/core';

/** A picture or video as the previews show it. */
export interface PreviewMedia {
  kind: 'image' | 'video';
  url: string | null;
  videoUrl: string | null;
  alt: string;
  /** Width divided by height, when known. */
  ratio: number | null;
}

/** Instagram's way of showing pictures and videos: one at a time in the shape of the first, with arrows and dots. */
@Component({
  selector: 'app-swipe-media',
  template: `
    @let m = current();
    <div class="frame" [style.aspect-ratio]="shape()">
      @if (m?.kind === 'video' && m?.videoUrl) {
        <video [src]="m!.videoUrl!" [attr.poster]="m!.url" controls playsinline preload="none" [attr.aria-label]="m!.alt || 'Video'"></video>
      } @else if (m?.url) {
        <img [src]="m!.url!" [alt]="m!.alt" />
      } @else { <div class="wait"></div> }
      @if (media().length === 1 && m?.kind === 'video') { <span class="tag">Reel</span> }
      @if (media().length > 1) {
        <span class="count">{{ index() + 1 }}/{{ media().length }}</span>
        @if (index() > 0) { <button type="button" class="nav prev" (click)="index.set(index() - 1)" aria-label="Previous picture">‹</button> }
        @if (index() < media().length - 1) { <button type="button" class="nav next" (click)="index.set(index() + 1)" aria-label="Next picture">›</button> }
      }
    </div>
    @if (media().length > 1) {
      <div class="dots" aria-hidden="true">@for (x of media(); track $index) { <i [class.on]="$index === index()"></i> }</div>
    }
  `,
  styles: `
    :host { display: block; }
    .frame { position: relative; background: #111; overflow: hidden; }
    .frame img, .frame video { width: 100%; height: 100%; object-fit: cover; display: block; }
    .wait { width: 100%; height: 100%; background: #ececf2; }
    .count { position: absolute; top: 10px; right: 10px; padding: 3px 9px; border-radius: 999px; background: rgba(0, 0, 0, 0.65); color: #fff; font-size: 12px; }
    .tag { position: absolute; top: 10px; left: 10px; padding: 3px 9px; border-radius: 999px; background: rgba(0, 0, 0, 0.65); color: #fff; font-size: 11px; font-weight: 600; pointer-events: none; }
    .frame button.nav { position: absolute; top: calc(50% - 15px); width: 30px; height: 30px; border-radius: 50%; border: none; background: rgba(255, 255, 255, 0.85); color: #111; font-size: 20px; line-height: 1; padding: 0 0 2px; display: grid; place-items: center; }
    .frame button.nav:hover:not(:disabled) { background: #fff; }
    .prev { left: 8px; }
    .next { right: 8px; }
    .dots { display: flex; justify-content: center; gap: 4px; padding-top: 10px; }
    .dots i { width: 6px; height: 6px; border-radius: 50%; background: #d0d0d6; }
    .dots i.on { background: #0095f6; }
  `,
})
export class SwipeMediaComponent {
  readonly media = input.required<PreviewMedia[]>();

  /** Stays on the same picture while others are added, and never points past the end. */
  protected readonly index = linkedSignal<number, number>({ source: () => this.media().length, computation: (n, before) => Math.max(0, Math.min(before?.value ?? 0, n - 1)) });
  protected readonly current = computed(() => this.media()[this.index()] ?? null);
  /** The feed shows everything in the first one's shape, between 4:5 and 1.91:1. */
  protected readonly shape = computed(() => Math.min(1.91, Math.max(0.8, this.media()[0]?.ratio ?? 0.8)));
}

/** Facebook's way of showing several pictures: a grid of up to five, with a count on the last one. */
@Component({
  selector: 'app-grid-media',
  template: `
    @if (media().length === 1) {
      @let m = media()[0];
      @if (m.kind === 'video' && m.videoUrl) {
        <video class="one" [src]="m.videoUrl" [attr.poster]="m.url" controls playsinline preload="none" [attr.aria-label]="m.alt || 'Video'"></video>
      } @else if (m.url) {
        <img class="one" [src]="m.url" [alt]="m.alt" />
      }
    } @else {
      <div class="grid" [class]="'grid n' + shown().length">
        @for (m of shown(); track $index) {
          <div class="cell">
            @if (m.url) { <img [src]="m.url" [alt]="m.alt" /> }
            @if ($last && hidden()) { <span class="more">+{{ hidden() }}</span> }
          </div>
        }
      </div>
    }
  `,
  styles: `
    :host { display: block; }
    .one { display: block; width: 100%; max-height: 520px; object-fit: cover; }
    video.one { background: #000; object-fit: contain; }
    .grid { display: grid; gap: 3px; background: #fff; }
    .cell { position: relative; overflow: hidden; background: #ececf2; min-height: 0; }
    .cell img { width: 100%; height: 100%; object-fit: cover; display: block; position: absolute; inset: 0; }
    .n2 { grid-template-columns: 1fr 1fr; .cell { aspect-ratio: 3 / 4; } }
    .n3 { grid-template-columns: 1fr 1fr; .cell { aspect-ratio: 1; } .cell:first-child { grid-column: 1 / -1; aspect-ratio: 2 / 1; } }
    .n4 { grid-template-columns: repeat(3, 1fr); .cell { aspect-ratio: 1; } .cell:first-child { grid-column: 1 / -1; aspect-ratio: 2 / 1.1; } }
    .n5 { grid-template-columns: repeat(6, 1fr); .cell { aspect-ratio: 1; grid-column: span 2; } .cell:nth-child(-n + 2) { grid-column: span 3; } }
    .more { position: absolute; inset: 0; display: grid; place-items: center; background: rgba(0, 0, 0, 0.45); color: #fff; font-size: 30px; font-weight: 600; }
  `,
})
export class GridMediaComponent {
  readonly media = input.required<PreviewMedia[]>();
  protected readonly shown = computed(() => this.media().slice(0, 5));
  protected readonly hidden = computed(() => Math.max(0, this.media().length - 5));
}
