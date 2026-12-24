import { Injectable, OnDestroy, computed, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { ApiService, errorMessage } from '../../core/api.service';
import { MediaService } from '../../core/media.service';
import { MediaUpload, Post, PostMedia } from '../../core/models';
import { MAX_PICTURE_BYTES, MAX_RATIO, MIN_RATIO, bestFit, fitPicture, heightOf, openPicture, preparePicture, widthOf } from '../../core/picture-fit';
import { PlanStateService } from '../../core/plan-state.service';
import { ToastService } from '../../core/toast.service';
import { asJpegFile, frameAt } from '../../core/video-frame';

export const MAX_ITEMS = 10;

/** One picture or video of the post being written. */
export interface GalleryItem {
  /** The file's name on the server. */
  name: string;
  kind: 'image' | 'video';
  /** For people who can't see it. */
  alt: string;
  /** A video's cover picture. */
  cover: string | null;
  /** The picture, or the video's cover, ready to show. */
  url: string | null;
  /** Where the player gets the video. */
  videoUrl: string | null;
  width: number | null;
  height: number | null;
  bytes: number | null;
  seconds: number | null;
  warnings: string[];
  /** What was done to it, for example "Saved as a JPEG". */
  note: string | null;
  /** The picture before it was fitted for Instagram, so that can be undone. */
  before: GalleryItem | null;
}

/** Something Instagram won't take, and whether the composer can put it right by itself. */
export interface ItemIssue {
  text: string;
  fixable: boolean;
}

/**
 * The pictures and videos of the post in the composer: adding, ordering, describing and fitting them. Files uploaded here
 * that no saved post uses yet are deleted again when they are replaced, removed or discarded.
 */
@Injectable()
export class GalleryStore implements OnDestroy {
  private readonly api = inject(ApiService);
  private readonly media = inject(MediaService);
  private readonly plans = inject(PlanStateService);
  private readonly toast = inject(ToastService);

  readonly items = signal<GalleryItem[]>([]);
  readonly selected = signal(0);
  /** Names of the files being uploaded right now. */
  readonly uploading = signal<string[]>([]);
  readonly fixing = signal(false);
  /** Whether files should be made ready for Instagram as they come in. */
  readonly forInstagram = signal(true);

  readonly current = computed(() => this.items()[this.selected()] ?? null);
  readonly full = computed(() => this.items().length + this.uploading().length >= MAX_ITEMS);
  readonly hasVideo = computed(() => this.items().some((i) => i.kind === 'video'));
  readonly missingCover = computed(() => this.items().some((i) => i.kind === 'video' && !i.cover));
  /** Changes whenever something that is saved with the post changes. */
  readonly key = computed(() => JSON.stringify(this.items().map((i) => [i.name, i.cover, i.alt.trim()])));

  private readonly fresh = new Set<string>();
  private readonly made = new Set<string>();
  /** Counts up whenever another post is opened, so an upload that finishes late can't land in it. */
  private round = 0;

  ngOnDestroy(): void {
    for (const url of this.made) URL.revokeObjectURL(url);
  }

  // ------------------------------------------------------------------ opening and saving a post

  open(post: Post): void {
    const names: { name: string; alt: string | null; cover: string | null }[] = [];
    if (post.videoName) names.push({ name: post.videoName, alt: post.imageAltText, cover: post.imageName });
    else if (post.imageName) names.push({ name: post.imageName, alt: post.imageAltText, cover: null });
    names.push(...(post.more ?? []));

    // What is already showing stays as it is, so saving doesn't make the pictures blink.
    const now = new Map(this.items().map((i) => [i.name, i]));
    const mine = this.round;
    this.items.set(
      names.map((n) => {
        const known = now.get(n.name);
        if (known && known.cover === n.cover) return { ...known, alt: n.alt ?? '', before: null, note: null };
        return blank(n.name, isVideo(n.name) ? 'video' : 'image', n.alt ?? '', n.cover);
      }),
    );
    this.selected.update((s) => Math.min(s, Math.max(0, names.length - 1)));
    for (const item of this.items()) if (!item.url || (item.kind === 'video' && !item.videoUrl)) void this.fetch(item, mine);
  }

  private async fetch(item: GalleryItem, round: number): Promise<void> {
    const picture = item.kind === 'video' ? item.cover : item.name;
    try {
      if (picture) {
        const url = await this.media.objectUrl(picture);
        if (round !== this.round) return;
        this.patch(item.name, { url });
        if (item.kind === 'image') {
          const img = new Image();
          img.src = url;
          await img.decode().catch(() => undefined);
          if (round === this.round && img.naturalWidth) this.patch(item.name, { width: img.naturalWidth, height: img.naturalHeight });
        }
      }
      if (item.kind === 'video') {
        const videoUrl = await this.media.playUrl(item.name);
        if (round === this.round) this.patch(item.name, { videoUrl });
      }
    } catch {
      if (round === this.round) this.toast.show(item.kind === 'video' ? 'A video could not be loaded.' : 'A picture could not be loaded.', 'error');
    }
  }

  /** The parts of the post the server saves. */
  toInput(): { imageName: string | null; videoName: string | null; imageAltText: string | null; more: PostMedia[] } {
    const [first, ...rest] = this.items();
    return {
      imageName: first ? (first.kind === 'video' ? first.cover : first.name) : null,
      videoName: first?.kind === 'video' ? first.name : null,
      imageAltText: first?.alt.trim() || null,
      more: rest.map((i) => ({ name: i.name, alt: i.alt.trim() || null, cover: i.cover })),
    };
  }

  /** The post was saved: everything in it belongs to it now, and pictures that were only kept for "undo" can go. */
  saved(): void {
    const used = new Set(this.items().flatMap((i) => [i.name, i.cover ?? '']));
    for (const name of [...this.fresh]) if (!used.has(name)) this.drop(name);
    this.fresh.clear();
    this.items.update((l) => l.map((i) => ({ ...i, before: null })));
  }

  /** Throws away what was uploaded in this edit. */
  discard(): void {
    this.round++;
    for (const name of [...this.fresh]) this.drop(name);
    this.items.set([]);
    this.uploading.set([]);
    this.selected.set(0);
  }

  // ------------------------------------------------------------------ adding

  async add(files: readonly File[]): Promise<void> {
    const room = MAX_ITEMS - this.items().length - this.uploading().length;
    if (room <= 0) {
      this.toast.show(`A post can have up to ${MAX_ITEMS} pictures and videos.`, 'warn');
      return;
    }
    if (files.length > room) this.toast.show(`A post can have up to ${MAX_ITEMS} pictures and videos, so only the first ${room} were added.`, 'warn');
    const mine = this.round;
    const batch = files.slice(0, room);
    this.uploading.update((l) => [...l, ...batch.map((f) => f.name)]);
    // One after another keeps them in the order they were chosen.
    for (const file of batch) {
      try {
        const item = /^video\//.test(file.type) || /\.(mp4|mov|webm|avi|mkv|m4v)$/i.test(file.name) ? await this.takeVideo(file) : await this.takePicture(file);
        if (mine !== this.round) this.forgetItem(item);
        else {
          this.items.update((l) => [...l, item]);
          this.selected.set(this.items().length - 1);
        }
      } catch (e) {
        if (mine === this.round) this.toast.show((e as Error).message, 'error');
      }
      if (mine === this.round) this.uploading.update((l) => l.slice(1));
    }
  }

  private async takePicture(file: File): Promise<GalleryItem> {
    if (file.type === 'image/gif') throw new Error('Animated GIFs can’t be posted from an app. Save it as a video (MP4) and add that.');
    const ready = await preparePicture(file, this.forInstagram());
    const m = await this.upload(ready.file);
    return { ...blank(m.name, 'image', '', null), url: this.keepUrl(ready.file), width: m.width, height: m.height, bytes: m.sizeBytes, note: ready.note };
  }

  private async takeVideo(file: File): Promise<GalleryItem> {
    if (!/\.(mp4|mov|m4v)$/i.test(file.name)) throw new Error('Choose an MP4 or MOV video. Facebook and Instagram don’t take the other formats.');
    const max = this.plans.maxVideoMb();
    if (file.size > max * 1_048_576) {
      const next = this.plans.nextPlan();
      throw new Error(`That video is ${(file.size / 1_048_576).toFixed(1)} MB. Your ${this.plans.current()?.name ?? 'current'} plan allows up to ${max} MB.${next ? ` ${next.name} allows ${next.limits.maxVideoMb} MB.` : ''}`);
    }
    const m = await firstValueFrom(this.api.uploadVideo(file)).catch((e) => { throw new Error(errorMessage(e)); });
    this.fresh.add(m.name);
    const videoUrl = this.keepUrl(file);
    const item: GalleryItem = { ...blank(m.name, 'video', '', null), videoUrl, width: m.width, height: m.height, seconds: m.durationSeconds, bytes: m.sizeBytes, warnings: m.warnings ?? [] };
    try {
      // The first second of a video usually makes a good cover, and another frame can be picked later.
      const cover = await this.upload(asJpegFile(await frameAt(videoUrl, Math.min(1, (m.durationSeconds ?? 0) / 2)), file.name));
      return { ...item, cover: cover.name, url: this.lastUrl };
    } catch {
      return { ...item, note: 'Pick a cover for this video: pause on a frame you like and choose “Use this frame as cover”.' };
    }
  }

  private lastUrl: string | null = null;

  private async upload(file: File): Promise<MediaUpload> {
    const m = await firstValueFrom(this.api.uploadImage(file)).catch((e) => { throw new Error(errorMessage(e)); });
    this.fresh.add(m.name);
    this.lastUrl = this.keepUrl(file);
    return m;
  }

  // ------------------------------------------------------------------ changing one

  setAlt(index: number, alt: string): void {
    this.items.update((l) => l.map((i, n) => (n === index ? { ...i, alt } : i)));
  }

  remove(index: number): void {
    const item = this.items()[index];
    if (!item) return;
    this.items.update((l) => l.filter((_, n) => n !== index));
    this.selected.update((s) => Math.max(0, Math.min(s > index ? s - 1 : s, this.items().length - 1)));
    this.forgetItem(item);
  }

  move(from: number, to: number): void {
    const list = [...this.items()];
    if (from === to || from < 0 || to < 0 || from >= list.length || to >= list.length) return;
    list.splice(to, 0, ...list.splice(from, 1));
    this.items.set(list);
    this.selected.set(to);
  }

  /** Gives a video another cover: a frame of it, or a picture the person chose. */
  async setCover(index: number, picture: Blob): Promise<void> {
    const item = this.items()[index];
    if (!item) return;
    const ready = await preparePicture(picture instanceof File ? picture : asJpegFile(picture, 'cover'), true);
    const m = await this.upload(ready.file);
    this.patch(item.name, { cover: m.name, url: this.lastUrl, note: null });
    if (item.cover) this.dropIfFresh(item.cover);
  }

  /** Puts a fitted version in a picture's place. The one before is kept until the post is saved, so it can be undone. */
  async setFitted(name: string, blob: Blob, note: string): Promise<void> {
    const item = this.items().find((i) => i.name === name);
    if (!item) return;
    const m = await this.upload(asJpegFile(blob, 'picture'));
    const now: GalleryItem = { ...item, name: m.name, url: this.lastUrl, width: m.width, height: m.height, bytes: m.sizeBytes, note, before: item.before ?? item };
    if (item.before) this.dropIfFresh(item.name);     // a second try replaces the first one
    this.items.update((l) => l.map((i) => (i.name === name ? now : i)));
  }

  undoFit(index: number): void {
    const item = this.items()[index];
    if (!item?.before) return;
    const back = { ...item.before, alt: item.alt };
    this.items.update((l) => l.map((i, n) => (n === index ? back : i)));
    this.dropIfFresh(item.name);
  }

  // ------------------------------------------------------------------ Instagram's rules

  /** What Instagram won't take about a picture or video, or null. */
  issue(item: GalleryItem): ItemIssue | null {
    if (item.kind === 'video') {
      if (item.seconds !== null && item.seconds > 0 && item.seconds < 3) return { text: 'Instagram needs videos of at least 3 seconds.', fixable: false };
      if (this.items().length > 1 && (item.seconds ?? 0) > 60.5) return { text: 'Next to other pictures, Instagram takes videos of up to 60 seconds. Post this one by itself, or make it shorter.', fixable: false };
      if ((item.seconds ?? 0) > 900) return { text: 'Instagram takes videos of up to 15 minutes.', fixable: false };
      if ((item.width ?? 0) > 1920) return { text: `This video is ${item.width} pixels wide and Instagram takes up to 1920. Export it in 1080p.`, fixable: false };
      return null;
    }
    if (item.width && item.height) {
      const ratio = item.width / item.height;
      if (ratio < MIN_RATIO - 0.001) return { text: 'Too tall for Instagram, which takes pictures up to 4:5.', fixable: true };
      if (ratio > MAX_RATIO + 0.001) return { text: 'Too wide for Instagram, which takes pictures up to 1.91:1.', fixable: true };
    }
    if (!/\.jpe?g$/i.test(item.name)) return { text: `Instagram only takes JPEG pictures, and this is a ${/\.png$/i.test(item.name) ? 'PNG' : 'WebP'}.`, fixable: true };
    if ((item.bytes ?? 0) > MAX_PICTURE_BYTES) return { text: 'Instagram takes pictures of up to 8 MB.', fixable: true };
    return null;
  }

  readonly fixable = computed(() => this.items().filter((i) => this.issue(i)?.fixable).length);

  /** True when Instagram would cut the other pictures because they aren't shaped like the first one. */
  readonly mixedShapes = computed(() => {
    const [first, ...rest] = this.items().filter((i) => i.width && i.height);
    if (!first || rest.length === 0) return false;
    const ratio = first.width! / first.height!;
    return rest.some((i) => i.kind === 'image' && Math.abs(i.width! / i.height! - ratio) / ratio > 0.02);
  });

  /** "Fix for Instagram": every picture Instagram wouldn't take is made to fit, losing as little as possible. */
  async fixAll(): Promise<void> {
    await this.refit(this.items().filter((i) => this.issue(i)?.fixable), null);
  }

  /** Gives every picture the shape of the first one. */
  async matchShapes(): Promise<void> {
    const first = this.items().find((i) => i.width && i.height);
    if (!first) return;
    const ratio = Math.min(MAX_RATIO, Math.max(MIN_RATIO, first.width! / first.height!));
    await this.refit(this.items().filter((i) => i.kind === 'image' && i.width && Math.abs(i.width / i.height! - ratio) / ratio > 0.02), ratio);
  }

  private async refit(list: GalleryItem[], ratio: number | null): Promise<void> {
    if (this.fixing() || list.length === 0) return;
    this.fixing.set(true);
    try {
      for (const item of list) {
        const picture = await openPicture(await this.blobOf(item));
        const fit = bestFit(widthOf(picture), heightOf(picture), ratio ?? undefined);
        const { blob } = await fitPicture(picture, fit);
        await this.setFitted(item.name, blob, fit.ratio === null ? 'Saved the way Instagram takes it.' : fit.fill === 'crop' ? 'Cropped a little to fit Instagram.' : 'Placed on a soft background, so nothing is cut off.');
      }
      this.toast.show(list.length === 1 ? 'The picture fits now.' : `${list.length} pictures fit now.`, 'success');
    } catch (e) {
      this.toast.show((e as Error).message, 'error');
    } finally {
      this.fixing.set(false);
    }
  }

  /** The bytes of a picture, for drawing it. */
  async blobOf(item: GalleryItem): Promise<Blob> {
    const url = item.url ?? (await this.media.objectUrl(item.name));
    return fetch(url).then((r) => r.blob());
  }

  // ------------------------------------------------------------------ playing a saved video

  /** The address a saved video plays from only lasts a few minutes. When the player fails, ask for a new one. */
  async renewVideo(item: GalleryItem): Promise<boolean> {
    if (item.videoUrl?.startsWith('blob:')) return false;
    this.media.forget(item.name);
    try {
      this.patch(item.name, { videoUrl: await this.media.playUrl(item.name) });
      return true;
    } catch {
      return false;
    }
  }

  /** Notes what the player found out about a saved video (the server only tells at upload time). */
  learned(name: string, width: number, height: number, seconds: number): void {
    if (width) this.patch(name, { width, height, seconds: Number.isFinite(seconds) ? seconds : null });
  }

  // ------------------------------------------------------------------ helpers

  private patch(name: string, change: Partial<GalleryItem>): void {
    this.items.update((l) => l.map((i) => (i.name === name ? { ...i, ...change } : i)));
  }

  private keepUrl(blob: Blob): string {
    const url = URL.createObjectURL(blob);
    this.made.add(url);
    return url;
  }

  private forgetItem(item: GalleryItem): void {
    for (const name of [item.name, item.cover, item.before?.name]) if (name) this.dropIfFresh(name);
  }

  private dropIfFresh(name: string): void {
    if (this.fresh.has(name)) this.drop(name);
  }

  private drop(name: string): void {
    this.fresh.delete(name);
    this.media.forget(name);
    this.api.deleteImage(name).subscribe({ error: () => undefined });    // best effort: unused uploads are cleaned up later anyway
  }
}

const isVideo = (name: string) => /\.(mp4|mov)$/i.test(name);

const blank = (name: string, kind: 'image' | 'video', alt: string, cover: string | null): GalleryItem => ({
  name, kind, alt, cover, url: null, videoUrl: null, width: null, height: null, bytes: null, seconds: null, warnings: [], note: null, before: null,
});
