import { Component, ElementRef, effect, inject, input, output, signal, untracked } from '@angular/core';
import { MediaService } from '../core/media.service';
import { StoryElement, StorySlide } from '../core/models';
import { clamp, contrastOn, describeElement } from '../core/story-kit';
import { MediaImageComponent } from './media-image.component';

/** The change an editing gesture asks for: the item's id and the fields that are different. */
export interface ElementChange { id: string; patch: Partial<StoryElement>; /** true on the first change of a gesture, so one undo undoes the whole drag */ start: boolean }

/**
 * Draws one story slide, from a 40-pixel thumbnail to the full editor, because every size and position is a share of
 * the slide (and text sizes use container units). When `editable`, items can be selected, dragged, resized and moved
 * with the arrow keys. Stickers are drawn the way they will look but do nothing here: they are for planning, since
 * Instagram's API can't publish them.
 */
@Component({
  selector: 'app-story-slide',
  imports: [MediaImageComponent],
  template: `
    <div class="slide" [class.editable]="editable()" (pointerdown)="backgroundDown($event)" #surface>
      <div class="bg" [style.background]="bgCss()">
        @if (slide().background.type === 'image' && slide().background.mediaName) {
          <div class="media"><app-media-image [name]="slide().background.mediaName" /></div>
        } @else if (slide().background.type === 'video') {
          @if (videoSrc(); as src) {
            <video class="media" [src]="src" [attr.poster]="null" [muted]="true" [defaultMuted]="true" loop autoplay playsinline (error)="videoFailed.set(true)"></video>
          } @else if (slide().background.posterName) {
            <div class="media"><app-media-image [name]="slide().background.posterName" /></div>
          }
          @if (!playVideo()) { <span class="play" aria-hidden="true">▶</span> }
        }
        @if ((slide().background.dim ?? 0) > 0 && (slide().background.type === 'image' || slide().background.type === 'video')) {
          <div class="dim" [style.opacity]="slide().background.dim"></div>
        }
      </div>

      @if (guides()) {
        <div class="guide top" aria-hidden="true"><span>Profile bar covers this</span></div>
        <div class="guide bottom" aria-hidden="true"><span>Reply box covers this</span></div>
      }

      @for (e of slide().elements; track e.id) {
        <div class="el" [class.selected]="e.id === selectedId()" [class.sticker]="e.type === 'sticker'"
             [style.left.%]="e.x * 100" [style.top.%]="e.y * 100" [style.width.%]="e.w * 100"
             [attr.tabindex]="editable() ? 0 : null" [attr.role]="editable() ? 'button' : null"
             [attr.aria-label]="editable() ? label(e) : null" [attr.aria-pressed]="editable() ? e.id === selectedId() : null"
             (pointerdown)="elementDown($event, e)" (pointermove)="elementMove($event, e)" (pointerup)="elementUp($event)" (pointercancel)="elementUp($event)"
             (keydown)="elementKey($event, e)" (focus)="editable() && select.emit(e.id)">
          @if (e.type === 'text') {
            <div class="text" [style.font-size.cqw]="(e.fontSize ?? 0.06) * 100" [style.font-weight]="e.weight ?? 700"
                 [style.text-align]="e.align ?? 'center'" [style.color]="textColor(e)" [class]="'text ' + (e.style ?? 'plain')"
                 [style.background]="e.style === 'highlight' ? (e.color ?? '#ffffff') : null">{{ e.text }}</div>
          } @else {
            @switch (e.kind) {
              @case ('poll') {
                <div class="card poll">
                  <div class="q">{{ e.question }}</div>
                  <div class="opts"><span>{{ e.options?.[0] }}</span><span>{{ e.options?.[1] }}</span></div>
                </div>
              }
              @case ('quiz') {
                <div class="card quiz">
                  <div class="q">{{ e.question }}</div>
                  @for (o of e.options ?? []; track $index) {
                    <div class="opt" [class.right]="editable() && $index === e.correctIndex">{{ o }}@if (editable() && $index === e.correctIndex) { <b aria-hidden="true"> ✓</b> }</div>
                  }
                </div>
              }
              @case ('question') {
                <div class="card ask">
                  <div class="head">{{ e.question }}</div>
                  <div class="field">Type something…</div>
                </div>
              }
              @case ('slider') {
                <div class="card slide-s">
                  <div class="q">{{ e.question }}</div>
                  <div class="track"><span class="knob">{{ e.emoji }}</span></div>
                </div>
              }
              @case ('link') {
                <div class="card link"><span aria-hidden="true">🔗</span> {{ e.label }}</div>
              }
            }
          }
          @if (editable() && e.id === selectedId()) {
            <span class="handle" aria-hidden="true" (pointerdown)="resizeDown($event, e)" (pointermove)="resizeMove($event, e)" (pointerup)="elementUp($event)" (pointercancel)="elementUp($event)"></span>
          }
        </div>
      }
    </div>
  `,
  styles: `
    :host { display: block; width: 100%; }
    .slide { position: relative; width: 100%; aspect-ratio: 9 / 16; overflow: hidden; container-type: inline-size; background: #222; border-radius: var(--slide-radius, 0); user-select: none; touch-action: none; }
    .slide:not(.editable) { pointer-events: none; }
    .bg, .media, .dim { position: absolute; inset: 0; }
    video.media { width: 100%; height: 100%; object-fit: cover; }
    .media { overflow: hidden; }
    .dim { background: #000; }
    .play { position: absolute; left: 50%; top: 50%; transform: translate(-50%, -50%); color: #fff; background: rgba(0,0,0,.45); width: 14cqw; height: 14cqw; border-radius: 50%; display: grid; place-items: center; font-size: 6cqw; padding-left: 1cqw; }
    .guide { position: absolute; left: 0; right: 0; border: 0 dashed rgba(255,255,255,.7); background: rgba(0,0,0,.18); display: grid; place-items: center; pointer-events: none; }
    .guide.top { top: 0; height: 14%; border-bottom-width: 1px; }
    .guide.bottom { bottom: 0; height: 16%; border-top-width: 1px; }
    .guide span { font: 600 3cqw/1 system-ui, sans-serif; color: #fff; opacity: .85; }
    .el { position: absolute; box-sizing: border-box; cursor: default; outline: none; }
    .editable .el { cursor: grab; }
    .editable .el:active { cursor: grabbing; }
    .el.selected { outline: 0.5cqw dashed #fff; outline-offset: 1cqw; box-shadow: 0 0 0 0.5cqw rgba(0,0,0,.35); }
    .el:focus-visible { outline: 0.7cqw solid #7dd3fc; outline-offset: 1cqw; }
    .handle { position: absolute; right: -3cqw; bottom: -3cqw; width: 5cqw; height: 5cqw; border-radius: 50%; background: #fff; border: 0.6cqw solid #4f46e5; cursor: nwse-resize; box-shadow: 0 1px 4px rgba(0,0,0,.4); touch-action: none; }
    .text { white-space: pre-wrap; overflow-wrap: anywhere; line-height: 1.15; }
    .text.highlight { display: inline-block; padding: 0.4em 0.6em; border-radius: 0.35em; }
    .text.outline { -webkit-text-stroke: 0.12em #000; paint-order: stroke fill; text-shadow: none; }
    .text.shadow { text-shadow: 0 0.06em 0.25em rgba(0,0,0,.65); }
    .card { background: #fff; color: #111; border-radius: 4cqw; padding: 3cqw; font-family: system-ui, -apple-system, 'Segoe UI', sans-serif; font-size: 4cqw; line-height: 1.25; box-shadow: 0 1cqw 3cqw rgba(0,0,0,.25); overflow: hidden; }
    .card .q { font-weight: 700; text-align: center; margin-bottom: 2.5cqw; overflow-wrap: anywhere; }
    .poll .opts { display: grid; grid-template-columns: 1fr 1fr; gap: 2cqw; }
    .poll .opts span { background: #f1f1f4; border-radius: 3cqw; padding: 2.4cqw 1cqw; text-align: center; font-weight: 600; overflow-wrap: anywhere; }
    .poll .opts span:first-child { background: #e0e7ff; color: #3730a3; }
    .poll .opts span:last-child { background: #fee2e2; color: #991b1b; }
    .quiz .opt { background: #f1f1f4; border-radius: 3cqw; padding: 2.2cqw 3cqw; margin-top: 1.6cqw; font-weight: 600; overflow-wrap: anywhere; }
    .quiz .opt.right { background: #dcfce7; color: #166534; }
    .ask { padding: 0; }
    .ask .head { background: linear-gradient(135deg, #7c3aed, #db2777); color: #fff; font-weight: 700; text-align: center; padding: 3cqw; overflow-wrap: anywhere; }
    .ask .field { margin: 3cqw; background: #f1f1f4; border-radius: 2.5cqw; padding: 2.6cqw 3cqw; color: #6b7280; }
    .slide-s .track { position: relative; height: 2.4cqw; border-radius: 99px; background: linear-gradient(90deg, #fbbf24, #ec4899); margin: 4cqw 4cqw 3cqw; }
    .slide-s .knob { position: absolute; left: 62%; top: 50%; transform: translate(-50%, -50%); width: 9cqw; height: 9cqw; border-radius: 50%; background: #fff; box-shadow: 0 0.6cqw 2cqw rgba(0,0,0,.3); display: grid; place-items: center; font-size: 5.5cqw; }
    .link { display: flex; gap: 2cqw; align-items: center; justify-content: center; border-radius: 99px; font-weight: 700; color: #1d4ed8; padding: 2.6cqw 4cqw; overflow-wrap: anywhere; }
  `,
})
export class StorySlideComponent {
  private readonly media = inject(MediaService);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);

  readonly slide = input.required<StorySlide>();
  readonly editable = input(false);
  readonly selectedId = input<string | null>(null);
  /** Play a video background (only in the editor; thumbnails show its still picture). */
  readonly playVideo = input(false);
  readonly guides = input(false);

  readonly select = output<string | null>();
  readonly change = output<ElementChange>();
  readonly remove = output<string>();

  protected readonly videoSrc = signal<string | null>(null);
  protected readonly videoFailed = signal(false);

  private drag: { id: string; mode: 'move' | 'resize'; startX: number; startY: number; el: StoryElement; rect: DOMRect; started: boolean } | null = null;

  constructor() {
    effect((onCleanup) => {
      const bg = this.slide().background;
      const play = this.playVideo();
      untracked(() => this.videoSrc.set(null));
      if (!play || bg.type !== 'video' || !bg.mediaName) return;
      let current = true;
      onCleanup(() => (current = false));
      this.media.playUrl(bg.mediaName).then((u) => current && this.videoSrc.set(u), () => undefined);
    });
  }

  protected bgCss(): string {
    const b = this.slide().background;
    if (b.type === 'color') return b.color ?? '#7c3aed';
    return `linear-gradient(${b.angle ?? 160}deg, ${b.from ?? '#7c3aed'}, ${b.to ?? '#db2777'})`;
  }

  protected label(e: StoryElement): string {
    return describeElement(e);
  }

  protected textColor(e: StoryElement): string {
    return e.style === 'highlight' ? contrastOn(e.color) : (e.color ?? '#ffffff');
  }

  // ---------------------------------------------------------------- gestures

  protected backgroundDown(event: PointerEvent): void {
    if (this.editable() && !(event.target as HTMLElement).closest('.el')) this.select.emit(null);
  }

  private surfaceRect(): DOMRect {
    return this.host.nativeElement.querySelector('.slide')!.getBoundingClientRect();
  }

  protected elementDown(event: PointerEvent, e: StoryElement): void {
    if (!this.editable() || event.button !== 0 || (event.target as HTMLElement).classList.contains('handle')) return;
    event.stopPropagation();
    this.select.emit(e.id);
    (event.currentTarget as HTMLElement).setPointerCapture(event.pointerId);
    this.drag = { id: e.id, mode: 'move', startX: event.clientX, startY: event.clientY, el: e, rect: this.surfaceRect(), started: false };
  }

  protected resizeDown(event: PointerEvent, e: StoryElement): void {
    if (!this.editable() || event.button !== 0) return;
    event.stopPropagation();
    (event.currentTarget as HTMLElement).setPointerCapture(event.pointerId);
    this.drag = { id: e.id, mode: 'resize', startX: event.clientX, startY: event.clientY, el: e, rect: this.surfaceRect(), started: false };
  }

  protected elementMove(event: PointerEvent, e: StoryElement): void {
    const d = this.drag;
    if (!d || d.mode !== 'move' || d.id !== e.id) return;
    const dx = (event.clientX - d.startX) / d.rect.width;
    const dy = (event.clientY - d.startY) / d.rect.height;
    if (!d.started && Math.hypot(event.clientX - d.startX, event.clientY - d.startY) < 3) return;
    this.change.emit({ id: d.id, start: !d.started, patch: { x: clamp(d.el.x + dx, 0, 1 - d.el.w), y: clamp(d.el.y + dy, 0, 0.98) } });
    d.started = true;
  }

  protected resizeMove(event: PointerEvent, e: StoryElement): void {
    const d = this.drag;
    if (!d || d.mode !== 'resize' || d.id !== e.id) return;
    const dx = (event.clientX - d.startX) / d.rect.width;
    this.change.emit({ id: d.id, start: !d.started, patch: { w: clamp(d.el.w + dx, 0.1, 1 - d.el.x) } });
    d.started = true;
  }

  protected elementUp(event: PointerEvent): void {
    this.drag = null;
    const t = event.currentTarget as HTMLElement;
    if (t.hasPointerCapture?.(event.pointerId)) t.releasePointerCapture(event.pointerId);
  }

  protected elementKey(event: KeyboardEvent, e: StoryElement): void {
    if (!this.editable()) return;
    const step = event.shiftKey ? 0.05 : 0.01;
    const arrows: Record<string, [number, number]> = { ArrowLeft: [-step, 0], ArrowRight: [step, 0], ArrowUp: [0, -step], ArrowDown: [0, step] };
    const a = arrows[event.key];
    if (a) {
      event.preventDefault();
      this.change.emit({ id: e.id, start: true, patch: { x: clamp(e.x + a[0], 0, 1 - e.w), y: clamp(e.y + a[1], 0, 0.98) } });
    } else if (event.key === 'Delete' || event.key === 'Backspace') {
      event.preventDefault();
      this.remove.emit(e.id);
    } else if (event.key === 'Escape') {
      this.select.emit(null);
    }
  }
}
