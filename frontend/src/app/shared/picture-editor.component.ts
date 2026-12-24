import { Component, ElementRef, afterNextRender, computed, effect, input, output, signal, viewChild } from '@angular/core';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { Drawable, PICTURE_SHAPES, PictureFill, PictureFit, bestFit, drawFit, fitPicture, fitSize, heightOf, openPicture, widthOf } from '../core/picture-fit';

export interface EditedPicture {
  blob: Blob;
  note: string;
}

/**
 * Changes a picture's shape: crop it (drag to choose the part, zoom in) or keep all of it on a soft, white or black background.
 * What is shown is exactly what is saved. Everything happens in the browser.
 */
@Component({
  selector: 'app-picture-editor',
  imports: [MatIconModule, MatProgressSpinnerModule],
  template: `
    <dialog #dialog class="editor" aria-labelledby="pe-title" (close)="closed.emit()" (cancel)="closed.emit()">
      <div class="head">
        <h2 id="pe-title">{{ title() }}</h2>
        <button type="button" class="icon" (click)="close()" aria-label="Close"><mat-icon aria-hidden="true">close</mat-icon></button>
      </div>

      @if (error(); as e) {
        <div class="alert bad" role="alert">{{ e }}</div>
      } @else if (!picture()) {
        <div class="wait" role="status"><mat-spinner diameter="28" /></div>
      }

      <div class="body" [hidden]="!picture()">
        <div class="stage">
          <canvas #canvas [class.grab]="movable()" [class.grabbing]="dragging()" [attr.aria-label]="'Preview of the picture. ' + (movable() ? 'Drag to choose the part that stays, or use the arrow keys.' : '')"
                  role="img" [attr.tabindex]="movable() ? 0 : null"
                  (pointerdown)="down($event)" (pointermove)="move($event)" (pointerup)="up()" (pointercancel)="up()" (keydown)="key($event)"></canvas>
        </div>
        <div class="controls">
          <fieldset>
            <legend>Shape</legend>
            <div class="choices">
              @for (s of shapes(); track s.key) {
                <button type="button" [class.on]="shape() === s.key" [attr.aria-pressed]="shape() === s.key" (click)="pickShape(s.key)">
                  <i class="shape" [style.aspect-ratio]="s.ratio ?? ownRatio()" aria-hidden="true"></i>
                  <span>{{ s.label }}</span>
                </button>
              }
            </div>
          </fieldset>

          @if (ratio() !== null) {
            <fieldset>
              <legend>How to fit it</legend>
              <div class="choices fills">
                @for (f of fills; track f.value) {
                  <button type="button" [class.on]="fill() === f.value" [attr.aria-pressed]="fill() === f.value" (click)="fill.set(f.value)">
                    <mat-icon aria-hidden="true">{{ f.icon }}</mat-icon><span>{{ f.label }}</span>
                  </button>
                }
              </div>
            </fieldset>
          }
          @if (movable()) {
            <label class="zoom">
              <span>Zoom</span>
              <input type="range" min="1" max="3" step="0.02" [value]="zoom()" (input)="zoom.set(+$any($event.target).value)" />
            </label>
            <p class="small muted">Drag the picture to choose the part that stays.</p>
          }
          @if (tooSmall()) { <p class="small warn">This part is small ({{ outWidth() }} pixels wide), so it may look soft.</p> }
        </div>
      </div>

      <div class="foot">
        <button type="button" (click)="close()">Cancel</button>
        <button type="button" class="primary" (click)="save()" [disabled]="!picture() || saving() || unchanged()">{{ saving() ? 'Saving…' : 'Use this picture' }}</button>
      </div>
    </dialog>
  `,
  styles: `
    .editor { width: min(820px, calc(100vw - 24px)); max-height: calc(100dvh - 24px); border: none; border-radius: 16px; padding: 0; color: var(--text); box-shadow: 0 24px 60px rgba(16, 10, 40, 0.35); }
    .editor::backdrop { background: rgba(20, 10, 45, 0.55); }
    .head, .foot { display: flex; align-items: center; gap: 10px; padding: 14px 18px; }
    .head { border-bottom: 1px solid var(--border); h2 { flex: 1; } }
    .foot { border-top: 1px solid var(--border); justify-content: flex-end; }
    button.icon { border: none; padding: 6px; }
    .wait { display: grid; place-items: center; min-height: 260px; }
    .alert { margin: 16px; }
    .body { display: grid; grid-template-columns: minmax(0, 1.2fr) minmax(220px, 0.8fr); gap: 18px; padding: 16px 18px; }
    .body[hidden] { display: none; }
    .stage { display: grid; place-items: center; background: #f1eff7; border-radius: 12px; min-height: 300px; padding: 12px; }
    canvas { max-width: 100%; max-height: 52dvh; border-radius: 6px; touch-action: none; box-shadow: 0 1px 6px rgba(20, 10, 45, 0.18); }
    canvas.grab { cursor: grab; }
    canvas.grabbing { cursor: grabbing; }
    .controls { display: grid; gap: 16px; align-content: start; }
    fieldset { border: none; margin: 0; padding: 0; min-width: 0; }
    legend { font-weight: 600; font-size: 0.88rem; margin-bottom: 8px; padding: 0; }
    .choices { display: grid; grid-template-columns: 1fr 1fr; gap: 8px; }
    .choices button { flex-direction: column; justify-content: center; gap: 6px; padding: 10px 6px !important; font-size: 0.82rem !important; min-height: 74px; }
    .choices.fills button { min-height: 62px; }
    .choices button.on { border-color: var(--primary) !important; box-shadow: inset 0 0 0 1px var(--primary); background: #f7f1ff !important; }
    .shape { display: block; height: 26px; border: 2px solid currentColor; border-radius: 3px; max-width: 48px; }
    .zoom { display: grid; gap: 6px; font-weight: 600; font-size: 0.88rem; }
    .zoom input { width: 100%; accent-color: var(--primary); }
    .warn { color: var(--warn); }
    @media (max-width: 700px) {
      .body { grid-template-columns: 1fr; }
      .stage { min-height: 200px; }
      canvas { max-height: 38dvh; }
      .choices { grid-template-columns: repeat(4, 1fr); }
      .choices button { font-size: 0.74rem !important; }
    }
  `,
})
export class PictureEditorComponent {
  /** The picture to change: its bytes, or an address the browser can fetch. */
  readonly source = input.required<Blob | string>();
  readonly title = input('Crop or fit the picture');
  /** Only these shapes are offered (keys of PICTURE_SHAPES). All by default. */
  readonly only = input<string[] | null>(null);
  readonly done = output<EditedPicture>();
  readonly closed = output<void>();

  private readonly dialog = viewChild.required<ElementRef<HTMLDialogElement>>('dialog');
  private readonly canvas = viewChild.required<ElementRef<HTMLCanvasElement>>('canvas');

  protected readonly fills: { value: PictureFill; label: string; icon: string }[] = [
    { value: 'crop', label: 'Crop', icon: 'crop' },
    { value: 'blur', label: 'Soft background', icon: 'blur_on' },
    { value: 'white', label: 'White background', icon: 'crop_portrait' },
    { value: 'black', label: 'Black background', icon: 'rectangle' },
  ];

  protected readonly picture = signal<Drawable | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly saving = signal(false);
  protected readonly shape = signal('original');
  protected readonly fill = signal<PictureFill>('crop');
  protected readonly zoom = signal(1);
  private readonly at = signal({ x: 0.5, y: 0.5 });
  protected readonly dragging = signal(false);
  private last = { x: 0, y: 0 };

  protected readonly shapes = computed(() => PICTURE_SHAPES.filter((s) => !this.only() || this.only()!.includes(s.key)));
  protected readonly ratio = computed(() => PICTURE_SHAPES.find((s) => s.key === this.shape())?.ratio ?? null);
  protected readonly ownRatio = computed(() => { const p = this.picture(); return p ? widthOf(p) / heightOf(p) : 1; });
  protected readonly movable = computed(() => this.ratio() !== null && this.fill() === 'crop');
  private readonly fit = computed<PictureFit>(() => ({ ratio: this.ratio(), fill: this.ratio() === null ? 'crop' : this.fill(), zoom: this.movable() ? this.zoom() : 1, ...this.at() }));
  protected readonly unchanged = computed(() => this.ratio() === null);
  protected readonly outWidth = computed(() => { const p = this.picture(); return p ? fitSize(p, this.fit()).width : 0; });
  protected readonly tooSmall = computed(() => this.ratio() !== null && this.outWidth() < 600);

  constructor() {
    afterNextRender(() => this.dialog().nativeElement.showModal());
    effect(() => {
      const source = this.source();
      this.picture.set(null);
      openPicture(source).then(
        (p) => {
          this.picture.set(p);
          // Start with what suits the picture best.
          const fit = bestFit(widthOf(p), heightOf(p));
          const first = PICTURE_SHAPES.find((s) => s.ratio === fit.ratio && this.shapes().includes(s)) ?? this.shapes().find((s) => s.ratio !== null) ?? this.shapes()[0];
          this.shape.set(fit.ratio === null && !this.only() ? 'original' : first.key);
          this.fill.set(fit.fill);
        },
        (e) => this.error.set((e as Error).message),
      );
    });
    effect(() => {
      const p = this.picture();
      const fit = this.fit();
      if (!p) return;
      const size = fitSize(p, fit);
      const el = this.canvas().nativeElement;
      const scale = Math.min(1, 900 / Math.max(size.width, size.height));
      el.width = Math.round(size.width * scale);
      el.height = Math.round(size.height * scale);
      drawFit(el.getContext('2d')!, p, el.width, el.height, fit);
    });
  }

  protected pickShape(key: string): void {
    this.shape.set(key);
    this.zoom.set(1);
    this.at.set({ x: 0.5, y: 0.5 });
  }

  // ------------------------------------------------------------------ choosing the part that stays

  protected down(e: PointerEvent): void {
    if (!this.movable()) return;
    (e.target as HTMLElement).setPointerCapture(e.pointerId);
    this.last = { x: e.clientX, y: e.clientY };
    this.dragging.set(true);
  }

  protected move(e: PointerEvent): void {
    if (!this.dragging()) return;
    this.shift(e.clientX - this.last.x, e.clientY - this.last.y);
    this.last = { x: e.clientX, y: e.clientY };
  }

  protected up(): void {
    this.dragging.set(false);
  }

  protected key(e: KeyboardEvent): void {
    const step: Record<string, [number, number]> = { ArrowLeft: [12, 0], ArrowRight: [-12, 0], ArrowUp: [0, 12], ArrowDown: [0, -12] };
    if (!this.movable() || !step[e.key]) return;
    e.preventDefault();
    this.shift(...step[e.key]);
  }

  /** Moves the picture under the frame by screen pixels. */
  private shift(dx: number, dy: number): void {
    const p = this.picture();
    if (!p) return;
    const box = this.canvas().nativeElement.getBoundingClientRect();
    const scale = Math.max(box.width / widthOf(p), box.height / heightOf(p)) * this.zoom();
    const spareX = widthOf(p) * scale - box.width;
    const spareY = heightOf(p) * scale - box.height;
    this.at.update((a) => ({ x: clamp(a.x - (spareX > 1 ? dx / spareX : 0)), y: clamp(a.y - (spareY > 1 ? dy / spareY : 0)) }));
  }

  protected close(): void {
    this.dialog().nativeElement.close();
  }

  protected async save(): Promise<void> {
    const p = this.picture();
    if (!p || this.saving()) return;
    this.saving.set(true);
    try {
      const { blob } = await fitPicture(p, this.fit());
      this.done.emit({ blob, note: this.fill() === 'crop' ? 'Cropped.' : 'Placed on a background, so nothing is cut off.' });
      this.close();
    } catch (e) {
      this.error.set((e as Error).message);
    } finally {
      this.saving.set(false);
    }
  }
}

const clamp = (n: number) => Math.min(1, Math.max(0, n));
