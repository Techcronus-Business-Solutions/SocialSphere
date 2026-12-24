import { Component, ElementRef, computed, inject, input, signal, viewChild } from '@angular/core';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { SocialPlatform } from '../../core/models';
import { PlanStateService } from '../../core/plan-state.service';
import { ToastService } from '../../core/toast.service';
import { frameOf } from '../../core/video-frame';
import { EditedPicture, PictureEditorComponent } from '../../shared/picture-editor.component';
import { GalleryItem, GalleryStore, MAX_ITEMS } from './gallery.store';

/** The composer's pictures and videos: a strip to add and order them, and the details of the one that is selected. */
@Component({
  selector: 'app-media-gallery',
  imports: [MatIconModule, MatProgressSpinnerModule, PictureEditorComponent],
  template: `
    <div class="head">
      <span class="label" id="media-label">Pictures and videos</span>
      @if (!locked()) { <span class="hint">{{ hint() }}</span> }
      @if (store.items().length && !locked()) { <span class="count small muted">{{ store.items().length }} of {{ max }}</span> }
    </div>

    @if (store.items().length || store.uploading().length) {
      <ul class="strip" aria-labelledby="media-label">
        @for (item of store.items(); track item.name; let i = $index) {
          <li [class.over]="over() === i" [attr.draggable]="!locked()" (dragstart)="dragStart(i, $event)" (dragover)="dragOver(i, $event)" (dragleave)="over.set(null)" (drop)="dropOn(i, $event)" (dragend)="dragEnd()">
            <button type="button" class="tile" [class.on]="store.selected() === i" [attr.aria-pressed]="store.selected() === i" (click)="store.selected.set(i)" [attr.aria-label]="name(item, i)">
              @if (item.url) { <img [src]="item.url" alt="" /> } @else { <span class="empty"><mat-icon aria-hidden="true">{{ item.kind === 'video' ? 'movie' : 'image' }}</mat-icon></span> }
              @if (store.items().length > 1) { <span class="no">{{ i + 1 }}</span> }
              @if (item.kind === 'video') { <span class="play"><mat-icon aria-hidden="true">play_arrow</mat-icon>@if (item.seconds) { {{ duration(item.seconds) }} }</span> }
              @if (instagram() && store.issue(item)) { <span class="flag" title="Needs fitting for Instagram"><mat-icon aria-hidden="true">priority_high</mat-icon></span> }
            </button>
          </li>
        }
        @for (f of store.uploading(); track $index) {
          <li><span class="tile busy" role="status"><mat-spinner diameter="22" /><span class="sr-only">Uploading {{ f }}</span></span></li>
        }
        @if (!locked() && !store.full()) {
          <li><button type="button" class="tile add" (click)="filesEl.click()"><mat-icon aria-hidden="true">add</mat-icon><span>Add</span></button></li>
        }
      </ul>
    } @else if (!locked()) {
      <div class="dropzone" [class.dragging]="dropping()" (dragover)="zoneOver($event)" (dragleave)="dropping.set(false)" (drop)="zoneDrop($event)">
        <mat-icon aria-hidden="true">add_photo_alternate</mat-icon>
        <span>Drag pictures or a video here, or <button type="button" class="link" (click)="filesEl.click()">choose files</button></span>
      </div>
    } @else {
      <p class="small muted">This post has no picture or video.</p>
    }
    <input #filesEl type="file" multiple class="visually-hidden" [accept]="accept" tabindex="-1" aria-hidden="true" (change)="chosen()" />

    @if (instagram() && !locked() && store.fixable()) {
      <div class="alert warn small fix" role="status">
        <span>{{ store.fixable() === 1 ? 'One picture isn’t in a shape or format Instagram takes.' : store.fixable() + ' pictures aren’t in a shape or format Instagram takes.' }}</span>
        <button type="button" (click)="store.fixAll()" [disabled]="store.fixing()"><mat-icon aria-hidden="true">auto_fix_high</mat-icon>{{ store.fixing() ? 'Fixing…' : 'Fix for Instagram' }}</button>
      </div>
    } @else if (instagram() && !locked() && store.mixedShapes()) {
      <div class="alert info small fix" role="status">
        <span>Instagram shows every picture in the shape of the first one, so parts of the others may be cut off.</span>
        <button type="button" (click)="store.matchShapes()" [disabled]="store.fixing()"><mat-icon aria-hidden="true">auto_fix_high</mat-icon>{{ store.fixing() ? 'Matching…' : 'Make them match' }}</button>
      </div>
    }
    @if (facebook() && store.hasVideo() && store.items().length > 1) {
      <div class="alert warn small" role="status">Facebook doesn’t let any app put a video and other pictures in one post. For Facebook, keep the video or keep the pictures. Instagram takes both together.</div>
    }

    @if (store.current(); as item) {
      <div class="detail">
        @if (item.kind === 'video') {
          <div class="player">
            @if (item.videoUrl; as src) {
              <video #player [src]="src" [attr.poster]="item.url" controls playsinline preload="metadata" aria-label="Video preview" (loadedmetadata)="meta(item, $event)" (error)="failed(item)"></video>
            } @else { <mat-spinner diameter="22" /> }
          </div>
        }
        <div class="about">
          <div class="row tools">
            <span class="small muted size">{{ sizeOf(item) }}</span>
            @if (!locked()) {
              @if (item.kind === 'image') {
                <button type="button" (click)="editing.set(item)" [disabled]="!item.url"><mat-icon aria-hidden="true">crop</mat-icon>Crop or fit</button>
              } @else {
                <button type="button" (click)="useFrame()" [disabled]="coverBusy() || !item.videoUrl"><mat-icon aria-hidden="true">photo_camera</mat-icon>{{ coverBusy() ? 'Saving…' : 'Use this frame as cover' }}</button>
                <button type="button" (click)="coverEl.click()" [disabled]="coverBusy()"><mat-icon aria-hidden="true">image</mat-icon>Upload a cover</button>
              }
              @if (store.items().length > 1) {
                <button type="button" class="sq" (click)="store.move(store.selected(), store.selected() - 1)" [disabled]="store.selected() === 0" aria-label="Move it earlier"><mat-icon aria-hidden="true">arrow_back</mat-icon></button>
                <button type="button" class="sq" (click)="store.move(store.selected(), store.selected() + 1)" [disabled]="store.selected() === store.items().length - 1" aria-label="Move it later"><mat-icon aria-hidden="true">arrow_forward</mat-icon></button>
              }
              <button type="button" class="danger" (click)="store.remove(store.selected())" [disabled]="keepLast() && store.items().length === 1"><mat-icon aria-hidden="true">delete</mat-icon>Remove</button>
            }
          </div>
          <input #coverEl type="file" class="visually-hidden" accept="image/jpeg,image/png,image/webp" tabindex="-1" aria-hidden="true" (change)="coverChosen()" />

          @if (instagram() && !locked()) {
            @if (store.issue(item); as problem) { <p class="small problem"><mat-icon aria-hidden="true">info</mat-icon>{{ problem.text }}</p> }
          }
          @if (item.note) {
            <p class="small note"><mat-icon aria-hidden="true">check</mat-icon><span>{{ item.note }} @if (item.before) { <button type="button" class="link" (click)="store.undoFit(store.selected())">Undo</button> }</span></p>
          }
          @for (w of item.warnings; track w) { <p class="small muted">{{ w }}</p> }
          @if (keepLast() && store.items().length === 1) { <p class="small muted">This post is scheduled for Instagram, so it keeps a picture. Take it off the schedule to remove it.</p> }

          @if (item.kind === 'image') {
            <label class="field">
              Picture description <span class="hint">Read aloud to people who can’t see it. Optional.</span>
              <input type="text" maxlength="500" [value]="item.alt" [disabled]="locked()" (input)="store.setAlt(store.selected(), $any($event.target).value)" placeholder="e.g. A tray of almond croissants on a wooden counter" />
            </label>
          }
        </div>
      </div>
    }

    @if (editing(); as item) {
      <app-picture-editor [source]="item.url!" (done)="edited(item, $event)" (closed)="editing.set(null)" />
    }
  `,
  styles: `
    :host { display: grid; gap: 10px; }
    .head { display: flex; gap: 8px; align-items: baseline; flex-wrap: wrap; font-size: 0.88rem; }
    .label { font-weight: 600; }
    .hint { color: var(--muted); font-size: 0.8rem; font-weight: 400; }
    .count { margin-left: auto; }
    .strip { list-style: none; margin: 0; padding: 0; display: flex; gap: 8px; flex-wrap: wrap; }
    .strip li { border-radius: 10px; }
    .strip li.over { outline: 2px dashed var(--primary); outline-offset: 2px; }
    .tile { position: relative; width: 84px; height: 84px; padding: 0 !important; border-radius: 10px !important; overflow: hidden; display: grid !important; place-items: center; background: #f1eff7; }
    .tile.on { border-color: var(--primary) !important; box-shadow: 0 0 0 2px var(--primary); }
    .tile img { width: 100%; height: 100%; object-fit: cover; display: block; }
    .tile .empty { color: #9a93ab; }
    .tile.busy { border: 1px solid var(--border); }
    .tile.add { border: 2px dashed var(--border) !important; background: #fbfbfc; color: var(--muted) !important; align-content: center; gap: 2px !important; font-size: 0.8rem !important; }
    .no { position: absolute; top: 4px; left: 4px; min-width: 18px; height: 18px; padding: 0 4px; border-radius: 9px; background: rgba(20, 10, 45, 0.72); color: #fff; font-size: 0.68rem; line-height: 18px; }
    .play { position: absolute; bottom: 4px; left: 4px; display: inline-flex; align-items: center; padding: 0 6px 0 2px; border-radius: 9px; background: rgba(20, 10, 45, 0.72); color: #fff; font-size: 0.68rem; }
    .play mat-icon { font-size: 14px; width: 14px; height: 14px; }
    .flag { position: absolute; top: 4px; right: 4px; width: 18px; height: 18px; border-radius: 50%; background: #b36b00; color: #fff; display: grid; place-items: center; }
    .flag mat-icon { font-size: 13px; width: 13px; height: 13px; }
    .dropzone { display: flex; align-items: center; justify-content: center; gap: 10px; padding: 26px 16px; text-align: center; border: 2px dashed var(--border); border-radius: 10px; background: #fbfbfc; color: var(--muted); font-size: 0.9rem; }
    .dropzone.dragging { border-color: var(--primary); background: #f7f1ff; color: var(--text); }
    .dropzone mat-icon { font-size: 28px; width: 28px; height: 28px; flex: none; }
    .dropzone button.link { padding: 0 2px; }
    .fix { display: flex; align-items: center; gap: 12px; flex-wrap: wrap; justify-content: space-between; }
    .fix span { flex: 1 1 240px; }
    .detail { display: flex; gap: 14px; flex-wrap: wrap; padding: 12px; border: 1px solid var(--border); border-radius: 10px; background: #fbfbfc; }
    .player { width: 132px; aspect-ratio: 9 / 16; flex: none; border-radius: 8px; overflow: hidden; background: #111; display: grid; place-items: center; }
    .player video { width: 100%; height: 100%; object-fit: contain; display: block; background: #000; }
    .about { flex: 1 1 260px; display: grid; gap: 10px; align-content: start; min-width: 0; }
    .tools { gap: 6px; }
    .tools button { padding: 6px 10px !important; font-size: 0.82rem !important; }
    .tools .size { margin-right: auto; }
    .tools .sq { padding: 6px 8px !important; }
    .problem, .note { display: flex; gap: 6px; align-items: flex-start; }
    .problem { color: #7a4d00; }
    .note { color: #14613a; }
    .problem mat-icon, .note mat-icon { flex: none; margin-top: 1px; }
    mat-icon { font-size: 18px; width: 18px; height: 18px; }
    .visually-hidden, .sr-only { position: absolute; width: 1px; height: 1px; overflow: hidden; clip: rect(0 0 0 0); white-space: nowrap; }
  `,
})
export class MediaGalleryComponent {
  protected readonly store = inject(GalleryStore);
  private readonly plans = inject(PlanStateService);
  private readonly toast = inject(ToastService);

  /** The channels this post is for. */
  readonly targets = input.required<SocialPlatform[]>();
  /** The post can't be changed any more. */
  readonly locked = input(false);
  /** A scheduled Instagram post has to keep a picture. */
  readonly keepLast = input(false);

  protected readonly files = viewChild.required<ElementRef<HTMLInputElement>>('filesEl');
  protected readonly cover = viewChild<ElementRef<HTMLInputElement>>('coverEl');
  private readonly player = viewChild<ElementRef<HTMLVideoElement>>('player');

  protected readonly max = MAX_ITEMS;
  protected readonly accept = 'image/jpeg,image/png,image/webp,image/heic,image/heif,video/mp4,video/quicktime,.mp4,.mov,.heic';
  protected readonly instagram = computed(() => this.targets().includes('Instagram'));
  protected readonly facebook = computed(() => this.targets().includes('Facebook'));
  protected readonly hint = computed(() => `Up to ${MAX_ITEMS}. Videos up to ${this.plans.maxVideoMb()} MB on your plan.${this.instagram() ? ' Instagram needs at least one.' : ''}`);

  protected readonly dropping = signal(false);
  protected readonly over = signal<number | null>(null);
  protected readonly coverBusy = signal(false);
  protected readonly editing = signal<GalleryItem | null>(null);
  private from: number | null = null;
  private retries = 0;

  // ------------------------------------------------------------------ adding

  protected chosen(): void {
    const el = this.files().nativeElement;
    const list = [...(el.files ?? [])];
    el.value = '';      // so choosing the same file again still counts
    if (list.length) void this.store.add(list);
  }

  protected zoneOver(e: DragEvent): void {
    e.preventDefault();
    this.dropping.set(true);
  }

  protected zoneDrop(e: DragEvent): void {
    e.preventDefault();
    this.dropping.set(false);
    void this.store.add([...(e.dataTransfer?.files ?? [])]);
  }

  // ------------------------------------------------------------------ ordering by dragging (the arrow buttons do the same)

  protected dragStart(i: number, e: DragEvent): void {
    this.from = i;
    e.dataTransfer?.setData('text/plain', String(i));
    if (e.dataTransfer) e.dataTransfer.effectAllowed = 'move';
  }

  protected dragOver(i: number, e: DragEvent): void {
    if (this.locked()) return;
    e.preventDefault();
    this.over.set(i);
  }

  protected dropOn(i: number, e: DragEvent): void {
    e.preventDefault();
    this.over.set(null);
    if (this.locked()) return;
    if (this.from !== null) this.store.move(this.from, i);
    else if (e.dataTransfer?.files.length) void this.store.add([...e.dataTransfer.files]);
    this.from = null;
  }

  protected dragEnd(): void {
    this.from = null;
    this.over.set(null);
  }

  // ------------------------------------------------------------------ the selected one

  protected edited(item: GalleryItem, result: EditedPicture): void {
    this.store.setFitted(item.name, result.blob, result.note).catch((e) => this.toast.show((e as Error).message, 'error'));
  }

  /** "Use this frame as cover": what the player shows right now becomes the video's cover. */
  protected async useFrame(): Promise<void> {
    const el = this.player()?.nativeElement;
    if (!el || this.coverBusy()) return;
    this.coverBusy.set(true);
    try {
      el.pause();
      await this.store.setCover(this.store.selected(), await frameOf(el));
      this.toast.show('That frame is the cover now.', 'success');
    } catch (e) {
      this.toast.show((e as Error).message, 'error');
    } finally {
      this.coverBusy.set(false);
    }
  }

  protected async coverChosen(): Promise<void> {
    const el = this.cover()?.nativeElement;
    const file = el?.files?.[0];
    if (!el || !file) return;
    el.value = '';
    this.coverBusy.set(true);
    try {
      await this.store.setCover(this.store.selected(), file);
    } catch (e) {
      this.toast.show((e as Error).message, 'error');
    } finally {
      this.coverBusy.set(false);
    }
  }

  protected meta(item: GalleryItem, e: Event): void {
    const v = e.target as HTMLVideoElement;
    this.retries = 0;
    if (!item.width || !item.seconds) this.store.learned(item.name, v.videoWidth, v.videoHeight, Math.round(v.duration));
  }

  protected async failed(item: GalleryItem): Promise<void> {
    if (this.retries++ < 2 && (await this.store.renewVideo(item))) return;
    this.toast.show('The video could not be played here.', 'warn');
  }

  // ------------------------------------------------------------------ words

  protected name(item: GalleryItem, i: number): string {
    return `${item.kind === 'video' ? 'Video' : 'Picture'} ${i + 1}${item.alt ? ': ' + item.alt : ''}`;
  }

  protected sizeOf(item: GalleryItem): string {
    const parts: string[] = [];
    if (item.width && item.height) parts.push(`${item.width} × ${item.height}`);
    if (item.seconds) parts.push(this.duration(item.seconds));
    if (item.bytes) parts.push(item.bytes >= 1_048_576 ? `${(item.bytes / 1_048_576).toFixed(1)} MB` : `${Math.max(1, Math.round(item.bytes / 1024))} KB`);
    return parts.join(', ');
  }

  protected duration(seconds: number): string {
    return `${Math.floor(seconds / 60)}:${String(Math.round(seconds % 60)).padStart(2, '0')}`;
  }
}
