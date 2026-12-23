import { Component, DestroyRef, ElementRef, HostListener, computed, effect, inject, signal, viewChild } from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { FormControl, NonNullableFormBuilder, ReactiveFormsModule } from '@angular/forms';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { skip } from 'rxjs';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { AccountStateService } from '../../core/account-state.service';
import { ApiService, errorMessage } from '../../core/api.service';
import { AuthService } from '../../core/auth.service';
import {
  Campaign, ContentSource, MediaUpload, PLATFORM_LIMITS, PLATFORMS, Post, PostInput, PostPublishResult, ScheduleInput, SocialPlatform, StudioOption, StudioResult, Tone, VariationStyle,
} from '../../core/models';
import { MediaService } from '../../core/media.service';
import { PlanStateService } from '../../core/plan-state.service';
import { ToastService } from '../../core/toast.service';
import { asJpegFile, frameAt, frameOf } from '../../core/video-frame';
import { composeText, parseHashtags } from '../../core/post-text';
import { StudioStateService } from '../../core/studio-state.service';
import { formatInZone, localInputs, safeZone, ymdInZone } from '../../core/time';
import { HasUnsavedChanges } from '../../core/unsaved-changes.guard';
import { FacebookPreviewComponent } from '../../shared/previews/facebook-preview.component';
import { InstagramPreviewComponent } from '../../shared/previews/instagram-preview.component';
import { PublishPanelComponent } from '../../shared/publish-panel.component';
import { ScheduleFormComponent, ScheduleValue } from '../../shared/schedule-form.component';
import { StudioTabsComponent } from '../../shared/studio-tabs.component';

const MAX_HASHTAGS = 30;
const MAX_IMAGE_BYTES = 8 * 1024 * 1024;
const IMAGE_TYPES = ['image/jpeg', 'image/png', 'image/webp'];
const VIDEO_TYPES = ['video/mp4', 'video/quicktime'];

const SOURCE_LABELS: Record<ContentSource, string | null> = {
  Manual: null,
  OpenAI: 'Written by AI',
  DemoFallback: 'Sample content',
  Seed: 'Sample post',
};

/**
 * Post Composer: edit a post's hook, caption, call to action and hashtags with a live Instagram or Facebook preview,
 * character limits, and AI rewrites. Opens a saved post (/composer/:id) or a new one (/composer/new), which may start
 * from an idea sent over by the Content Studio.
 */
@Component({
  selector: 'app-composer-page',
  imports: [ReactiveFormsModule, RouterLink, MatIconModule, MatProgressSpinnerModule, InstagramPreviewComponent, FacebookPreviewComponent, ScheduleFormComponent, PublishPanelComponent, StudioTabsComponent],
  templateUrl: './composer.page.html',
  styleUrl: './composer.page.scss',
})
export class ComposerPage implements HasUnsavedChanges {
  private readonly api = inject(ApiService);
  private readonly fb = inject(NonNullableFormBuilder);
  private readonly router = inject(Router);
  private readonly toast = inject(ToastService);
  private readonly accounts = inject(AccountStateService);
  private readonly studio = inject(StudioStateService);
  private readonly media = inject(MediaService);
  protected readonly plans = inject(PlanStateService);
  protected readonly auth = inject(AuthService);

  private readonly route = inject(ActivatedRoute);
  /** The post being edited. It changes without a new page when someone moves from one saved post to another. */
  protected readonly id = signal<string | null>(this.route.snapshot.paramMap.get('id'));
  protected readonly platforms = PLATFORMS;
  /** True on the studio's Manual post tab (/studio/manual): a blank post written by hand, with the studio tabs on top. */
  protected readonly manual = this.route.snapshot.data['manual'] === true;

  protected readonly form = this.fb.group({
    platform: this.fb.control<SocialPlatform>('Instagram'),
    campaignId: [''],
    hook: [''],
    caption: [''],
    callToAction: [''],
    altText: [''],
  });
  protected readonly tagInput = new FormControl('', { nonNullable: true });
  protected readonly hashtags = signal<string[]>([]);
  private readonly values = toSignal(this.form.valueChanges, { initialValue: this.form.getRawValue() });

  protected readonly post = signal<Post | null>(null);
  protected readonly campaigns = signal<Campaign[]>([]);
  protected readonly loading = signal(!!this.id());
  protected readonly loadError = signal<string | null>(null);
  protected readonly saving = signal(false);
  protected readonly error = this.toast.slot('error');
  protected readonly notice = this.toast.slot('success');
  protected readonly confirmDelete = signal(false);
  protected readonly working = signal(false);

  // ---------- image ----------
  /** Name of the attached image (as the server knows it), or null. Part of what "unsaved changes" means. */
  protected readonly imageName = signal<string | null>(null);
  /** Address the previews and the thumbnail show. For a just-chosen file it is made here; for a saved one it comes from MediaService. */
  protected readonly imagePreview = signal<string | null>(null);
  protected readonly imageInfo = signal<{ width: number; height: number; sizeBytes: number | null } | null>(null);
  protected readonly uploading = signal(false);
  protected readonly imageError = this.toast.slot('error');
  protected readonly dragging = signal(false);
  protected readonly maxImageMb = MAX_IMAGE_BYTES / 1_048_576;
  /** Pictures uploaded during this edit that no saved post uses yet. They are deleted again if replaced, removed or discarded. */
  private readonly fresh = new Set<string>();
  private madeUrl: string | null = null;

  // ---------- video ----------
  /** Name of the attached video (as the server knows it), or null. Part of what "unsaved changes" means. */
  protected readonly videoName = signal<string | null>(null);
  /** Where the player gets the video: the file just chosen (a local address) or a short-lived playback ticket for a saved one. */
  protected readonly videoUrl = signal<string | null>(null);
  protected readonly videoInfo = signal<{ width: number; height: number; seconds: number; sizeBytes: number | null } | null>(null);
  protected readonly videoUploading = signal(false);
  protected readonly videoError = this.toast.slot('error');
  protected readonly videoWarnings = signal<string[]>([]);
  protected readonly videoDragging = signal(false);
  protected readonly coverBusy = signal(false);
  private readonly player = viewChild<ElementRef<HTMLVideoElement>>('player');
  private madeVideoUrl: string | null = null;
  private ticketRetries = 0;
  protected readonly maxVideoMb = this.plans.maxVideoMb;
  protected readonly planName = computed(() => this.plans.current()?.name ?? 'current');
  protected readonly videoLimitHint = computed(() => {
    const next = this.plans.nextPlan();
    return next ? ` ${next.name} allows ${next.limits.maxVideoMb} MB.` : '';
  });

  // ---------- schedule ----------
  protected readonly scheduleOpen = signal(false);
  protected readonly scheduling = signal(false);
  protected readonly scheduleError = this.toast.slot('error');

  /** From the Content Studio, for a new post only. */
  private readonly seed = this.id() ? null : this.takeSeed();
  protected readonly imageIdea = this.seed?.imageIdea ?? null;
  private readonly newSource = signal<ContentSource>(this.seed?.source ?? 'Manual');

  // ---------- what is being edited ----------
  protected readonly platform = computed(() => this.values().platform ?? 'Instagram');
  protected readonly text = computed(() => {
    const v = this.values();
    return composeText(v.hook, v.caption ?? '', v.callToAction, this.hashtags());
  });
  protected readonly charCount = computed(() => this.text().length);
  protected readonly limit = computed(() => PLATFORM_LIMITS[this.platform()]);
  protected readonly hashtagCount = computed(() => (this.text().match(/(?<!\w)#[\p{L}\p{N}_]+/gu) ?? []).length);
  protected readonly firstUrl = computed(() => this.text().match(/https?:\/\/[^\s]+/)?.[0] ?? null);

  protected readonly problems = computed(() => {
    const out: string[] = [];
    const lim = this.limit();
    if (!this.text().trim()) out.push('The post is empty. Write a caption first.');
    if (this.charCount() > lim.chars) out.push(`Too long for ${this.platform()}: ${this.charCount().toLocaleString('en-US')} of ${lim.chars.toLocaleString('en-US')} characters.`);
    if (lim.hashtags && this.hashtagCount() > lim.hashtags) out.push(`Instagram allows at most ${lim.hashtags} hashtags.`);
    if (this.hashtags().length > MAX_HASHTAGS) out.push(`Use at most ${MAX_HASHTAGS} hashtags in the hashtag list.`);
    if (this.videoName() && !this.imageName()) out.push('A post with a video needs a cover picture. Use a frame from the video, or upload a picture.');
    return out;
  });

  // ---------- status ----------
  protected readonly readOnly = computed(() => ['Published', 'PublishedSimulated'].includes(this.post()?.status ?? ''));
  protected readonly source = computed<ContentSource>(() => this.post()?.source ?? this.newSource());
  protected readonly sourceLabel = computed(() => SOURCE_LABELS[this.source()]);
  protected readonly isDemoContent = computed(() => this.source() === 'DemoFallback' || this.source() === 'Seed');
  protected readonly statusLabel = computed(() => {
    switch (this.post()?.status) {
      case 'Scheduled': return 'Scheduled';
      case 'PublishedSimulated': return 'Practice publish';
      case 'Published': return 'Published';
      case 'Draft': return 'Draft';
      default: return 'New post';
    }
  });
  protected readonly scheduledWhen = computed(() => {
    const p = this.post();
    return p?.scheduledAtUtc ? formatInZone(p.scheduledAtUtc, p.scheduledTimeZone) : null;
  });

  protected readonly imageWarnings = computed(() => {
    const info = this.imageInfo();
    if (!info) return [];
    const out: string[] = [];
    if (this.platform() === 'Instagram' && !this.videoName()) {
      const ratio = info.width / info.height;
      if (info.width < 320) out.push('Instagram needs pictures at least 320 pixels wide.');
      if (ratio < 0.8) out.push('This picture is taller than 4:5, which Instagram doesn’t accept for a live post. Crop it first.');
      else if (ratio > 1.91) out.push('This picture is wider than 1.91:1, which Instagram doesn’t accept for a live post. Crop it first.');
      const name = (this.imageName() ?? '').toLowerCase();
      if (name && !/\.jpe?g$/.test(name)) out.push('Instagram only accepts JPEG pictures for live posts. Save this one as a JPEG first (practice posts don’t mind).');
      if (info.sizeBytes !== null && info.sizeBytes > 8 * 1024 * 1024) out.push('Instagram accepts pictures up to 8 MB. This one is bigger.');
    }
    return out;
  });
  /** A scheduled Instagram post has to keep a picture; unschedule it first to remove it. */
  protected readonly imageLocked = computed(() => this.post()?.status === 'Scheduled' && this.platform() === 'Instagram');

  private readonly workspaceZone = computed(() => safeZone(this.auth.user()?.timeZone));
  protected readonly scheduledElsewhere = computed(() => {
    const p = this.post();
    if (!p?.scheduledAtUtc || !p.scheduledTimeZone || safeZone(p.scheduledTimeZone) === this.workspaceZone()) return null;
    const w = formatInZone(p.scheduledAtUtc, this.workspaceZone());
    return `On your calendar (${this.workspaceZone()}): ${w.day} at ${w.time}.`;
  });
  /** Opens the calendar on the day the post goes out (in the workspace's zone), with the post selected. */
  protected readonly calendarQuery = computed(() => {
    const p = this.post();
    if (!p?.scheduledAtUtc) return {};
    return { date: ymdInZone(new Date(p.scheduledAtUtc), this.workspaceZone()), post: p.id };
  });
  /** Why the post can't be scheduled right now, or null when it can. */
  protected readonly scheduleBlocker = computed(() => {
    if (!this.post()) return 'Save the draft first, then choose when it goes out.';
    if (this.dirty()) return 'Save your changes first, then schedule.';
    if (this.problems().length) return this.problems()[0];
    if (this.platform() === 'Instagram' && !this.imageName()) return 'Instagram posts need a picture. Add one above, save, then schedule.';
    return null;
  });
  /** Why "Publish now" is unavailable, or null when the post can be published exactly as saved. */
  protected readonly publishBlocker = computed(() => {
    if (this.dirty()) return 'Save your changes first, then publish.';
    if (this.problems().length) return this.problems()[0];
    if (this.platform() === 'Instagram' && !this.imageName()) return 'Instagram posts need a picture. Add one above, save, then publish.';
    return null;
  });
  /** Keeps the publish result on screen after the post turns read-only. */
  protected readonly justPublished = signal(false);
  protected readonly showScheduleForm = computed(() => this.post()?.status !== 'Scheduled' || this.scheduleOpen());
  protected readonly scheduleStart = computed<ScheduleValue>(() => {
    const p = this.post();
    if (p?.scheduledAtUtc && p.scheduledTimeZone) return { ...localInputs(p.scheduledAtUtc, p.scheduledTimeZone), zone: safeZone(p.scheduledTimeZone) };
    const zone = this.workspaceZone();
    return { date: ymdInZone(new Date(Date.now() + 24 * 3600 * 1000), zone), time: '09:00', zone };
  });

  // ---------- preview identity ----------
  private readonly account = computed(() => this.accounts.accounts().find((a) => a.platform === this.platform()));
  protected readonly pageName = computed(() => this.account()?.displayName || this.auth.user()?.businessName || 'Your business');
  protected readonly handle = computed(() => {
    const slug = this.pageName().toLowerCase().replace(/[^a-z0-9._]/g, '').slice(0, 30);
    return '@' + (slug || 'yourbusiness');
  });
  protected readonly previewTopic = computed(() => {
    const v = this.values();
    return (v.hook || v.caption || '').trim().slice(0, 60);
  });
  protected readonly selectedCampaign = computed(() => this.campaigns().find((c) => c.id === this.values().campaignId) ?? null);

  // ---------- unsaved changes ----------
  private readonly snapshot = computed(() => JSON.stringify({ ...this.values(), hashtags: this.hashtags(), imageName: this.imageName(), videoName: this.videoName() }));
  private readonly baseline = signal(this.snapshot());
  protected readonly dirty = computed(() => !this.readOnly() && !this.loading() && this.snapshot() !== this.baseline());

  // ---------- AI rewrites ----------
  protected readonly assisting = signal(false);
  protected readonly assist = signal<StudioResult | null>(null);
  protected readonly assistError = this.toast.slot('error');
  protected readonly assistInfo = this.toast.slot('info');
  protected readonly tonePicker = signal(false);
  protected readonly tones: { value: VariationStyle; label: string }[] = [
    { value: 'friendly', label: 'Friendly' },
    { value: 'professional', label: 'Professional' },
    { value: 'playful', label: 'Playful' },
    { value: 'urgent', label: 'Urgent / limited-time' },
  ];

  constructor() {
    inject(DestroyRef).onDestroy(() => { this.revokeMadeUrl(); this.revokeMadeVideoUrl(); });
    this.plans.load();
    this.api.campaigns().subscribe({ next: (l) => this.campaigns.set(l), error: () => undefined });

    this.notice.set(this.studio.flash);
    this.studio.flash = null;

    if (this.seed) {
      this.fill({
        platform: this.seed.platform, campaignId: this.seed.campaignId ?? '', hook: this.seed.hook ?? '', caption: this.seed.caption,
        callToAction: this.seed.callToAction ?? '', altText: this.seed.altText ?? '',
      }, this.seed.hashtags);
      // Not saved yet, so leaving the page should ask first. The baseline stays blank on purpose.
    } else if (this.id()) {
      this.load(this.id()!);
    }

    // /composer/abc and /composer/xyz are the same page, so Angular keeps this instance and only the id changes.
    this.route.paramMap.pipe(skip(1), takeUntilDestroyed()).subscribe((m) => this.openPost(m.get('id')));

    // Published posts are read-only.
    effect(() => {
      if (this.readOnly()) {
        this.form.disable({ emitEvent: false });
        this.tagInput.disable({ emitEvent: false });
      } else {
        this.form.enable({ emitEvent: false });
        this.tagInput.enable({ emitEvent: false });
      }
    });
  }

  private openPost(id: string | null): void {
    if (!id || id === this.id()) return;
    this.id.set(id);
    this.post.set(null);
    this.error.set(null);
    this.confirmDelete.set(false);
    this.assist.set(null);
    this.assistError.set(null);
    this.assistInfo.set(null);
    this.tonePicker.set(false);
    this.tagInput.setValue('');
    this.resetImageState();
    this.scheduleOpen.set(false);
    this.scheduleError.set(null);
    this.justPublished.set(false);
    this.notice.set(this.studio.flash);
    this.studio.flash = null;
    this.load(id);
  }

  private takeSeed() {
    const s = this.studio.seed;
    this.studio.seed = null;
    return s;
  }

  private fill(v: { platform: SocialPlatform; campaignId: string; hook: string; caption: string; callToAction: string; altText: string }, tags: string[]): void {
    this.form.setValue(v);
    this.hashtags.set(tags);
  }

  private fillFrom(p: Post): void {
    this.fill({
      platform: p.platform, campaignId: p.campaignId ?? '', hook: p.hook ?? '', caption: p.caption,
      callToAction: p.callToAction ?? '', altText: p.imageAltText ?? '',
    }, [...p.hashtags]);
    this.setSavedImage(p.imageName);
    this.setSavedVideo(p.videoName);
    this.baseline.set(this.snapshot());
  }

  private load(id: string): void {
    this.loading.set(true);
    this.loadError.set(null);
    this.api.post(id).subscribe({
      next: (p) => {
        this.post.set(p);
        this.fillFrom(p);
        this.loading.set(false);
      },
      error: (e) => {
        this.loadError.set(errorMessage(e));
        this.loading.set(false);
      },
    });
  }

  hasUnsavedChanges(): boolean {
    return this.dirty();
  }

  @HostListener('window:beforeunload', ['$event'])
  protected warnBeforeUnload(event: BeforeUnloadEvent): void {
    if (this.dirty()) event.preventDefault();
  }

  // ------------------------------------------------------------------ hashtags

  protected addTags(raw: string): void {
    const added = parseHashtags(raw, this.hashtags(), MAX_HASHTAGS);
    if (added.length) this.hashtags.update((l) => [...l, ...added]);
    this.tagInput.setValue('');
  }

  protected tagKey(event: KeyboardEvent): void {
    const input = event.target as HTMLInputElement;
    if (event.key === 'Enter' || event.key === ',' || event.key === ' ') {
      event.preventDefault();
      this.addTags(input.value);
    } else if (event.key === 'Backspace' && input.value === '' && this.hashtags().length) {
      this.hashtags.update((l) => l.slice(0, -1));
    }
  }

  protected removeTag(tag: string): void {
    this.hashtags.update((l) => l.filter((t) => t !== tag));
  }

  // ------------------------------------------------------------------ saving

  private toInput(): PostInput {
    const v = this.form.getRawValue();
    return {
      campaignId: v.campaignId || null,
      platform: v.platform,
      hook: v.hook.trim() || null,
      caption: v.caption.trim(),
      callToAction: v.callToAction.trim() || null,
      hashtags: this.hashtags(),
      imageAltText: v.altText.trim() || null,
      imageName: this.imageName(),
      videoName: this.videoName(),
      source: this.newSource(),
    };
  }

  protected save(): void {
    if (this.readOnly() || this.problems().length) return;
    if (this.tagInput.value.trim()) this.addTags(this.tagInput.value);
    this.saving.set(true);
    this.error.set(null);
    this.notice.set(null);
    const existing = this.post();
    const request = existing ? this.api.updatePost(existing.id, this.toInput()) : this.api.createPost(this.toInput());
    request.subscribe({
      next: (p) => {
        this.saving.set(false);
        this.post.set(p);
        this.fresh.clear();      // whatever picture is attached now belongs to the saved post
        if (existing?.imageName && existing.imageName !== p.imageName) this.media.forget(existing.imageName);
        if (existing?.videoName && existing.videoName !== p.videoName) this.media.forget(existing.videoName);
        this.fillFrom(p);
        if (existing) {
          this.notice.set('Changes saved.');
        } else {
          // The saved post gets its own address, which opens a fresh page, so the message travels with it.
          this.studio.flash = 'Draft saved.';
          void this.router.navigate(['/composer', p.id], { replaceUrl: true });
        }
      },
      error: (e) => {
        this.saving.set(false);
        this.error.set(errorMessage(e));
      },
    });
  }

  protected discard(): void {
    const p = this.post();
    this.error.set(null);
    this.notice.set(null);
    this.discardFresh();
    if (p) {
      this.fillFrom(p);
      this.tagInput.setValue('');
    } else {
      this.baseline.set(this.snapshot());
      void this.router.navigate(['/studio']);
    }
  }

  protected duplicate(): void {
    const p = this.post();
    if (!p) return;
    this.working.set(true);
    this.error.set(null);
    this.api.duplicatePost(p.id).subscribe({
      next: (copy) => {
        this.working.set(false);
        this.baseline.set(this.snapshot());
        this.studio.flash = 'Copy created. You are now editing the new draft.';
        void this.router.navigate(['/composer', copy.id]);
      },
      error: (e) => {
        this.working.set(false);
        this.error.set(errorMessage(e));
      },
    });
  }

  protected remove(): void {
    const p = this.post();
    if (!p) return;
    this.working.set(true);
    this.error.set(null);
    this.api.deletePost(p.id).subscribe({
      next: () => {
        this.working.set(false);
        this.baseline.set(this.snapshot());
        void this.router.navigate(['/dashboard']);
      },
      error: (e) => {
        this.working.set(false);
        this.confirmDelete.set(false);
        this.error.set(errorMessage(e));
      },
    });
  }

  // ------------------------------------------------------------------ image

  protected chooseFile(input: HTMLInputElement): void {
    const file = input.files?.[0];
    input.value = '';       // so choosing the same file again still counts
    if (file) this.upload(file);
  }

  protected dropFile(event: DragEvent): void {
    event.preventDefault();
    this.dragging.set(false);
    const file = event.dataTransfer?.files?.[0];
    if (file) this.upload(file);
  }

  protected dragOver(event: DragEvent): void {
    event.preventDefault();
    this.dragging.set(true);
  }

  private upload(file: File): void {
    if (this.readOnly() || this.uploading()) return;
    this.imageError.set(null);
    if (!IMAGE_TYPES.includes(file.type)) {
      this.imageError.set('Choose a JPEG, PNG or WebP picture.');
      return;
    }
    if (file.size > MAX_IMAGE_BYTES) {
      this.imageError.set(`That picture is ${(file.size / 1_048_576).toFixed(1)} MB. The limit is ${this.maxImageMb} MB.`);
      return;
    }
    this.uploading.set(true);
    this.api.uploadImage(file).subscribe({
      next: (m) => {
        this.uploading.set(false);
        this.attach(m, file);
      },
      error: (e) => {
        this.uploading.set(false);
        this.imageError.set(errorMessage(e));
      },
    });
  }

  private attach(m: MediaUpload, file: File): void {
    const previous = this.imageName();
    this.fresh.add(m.name);
    this.imageName.set(m.name);
    this.imageInfo.set({ width: m.width, height: m.height, sizeBytes: m.sizeBytes });
    this.setMadeUrl(URL.createObjectURL(file));
    this.dropIfFresh(previous);
  }

  protected removeImage(): void {
    if (this.readOnly() || this.imageLocked()) return;
    const previous = this.imageName();
    this.imageName.set(null);
    this.imageInfo.set(null);
    this.imageError.set(null);
    this.setMadeUrl(null);
    this.dropIfFresh(previous);
  }

  /** Learns a saved picture's size once the browser has loaded it (the server only tells us at upload time). */
  protected thumbLoaded(event: Event): void {
    const img = event.target as HTMLImageElement;
    if (!this.imageInfo() && img.naturalWidth) this.imageInfo.set({ width: img.naturalWidth, height: img.naturalHeight, sizeBytes: null });
  }

  protected sizeText(bytes: number): string {
    return bytes >= 1_048_576 ? `${(bytes / 1_048_576).toFixed(1)} MB` : `${Math.max(1, Math.round(bytes / 1024))} KB`;
  }

  private setSavedImage(name: string | null): void {
    if (name && name === this.imageName() && this.imagePreview()) return;      // already showing this one
    this.imageName.set(name);
    this.imageInfo.set(null);
    this.imageError.set(null);
    this.setMadeUrl(null);
    if (!name) return;
    this.media.objectUrl(name).then(
      (url) => { if (this.imageName() === name && !this.madeUrl) this.imagePreview.set(url); },
      () => { if (this.imageName() === name) this.imageError.set('The picture could not be loaded.'); },
    );
  }

  private resetImageState(): void {
    this.resetVideoState();
    this.fresh.clear();
    this.imageName.set(null);
    this.imageInfo.set(null);
    this.imageError.set(null);
    this.setMadeUrl(null);
  }

  /** Throws away pictures uploaded in this edit (used by "Discard changes"). */
  private discardFresh(): void {
    for (const name of [...this.fresh]) this.dropIfFresh(name);
  }

  /** Deletes a picture from the server if it was uploaded in this edit and so nothing else uses it. */
  private dropIfFresh(name: string | null): void {
    if (!name || !this.fresh.delete(name)) return;
    this.media.forget(name);
    this.api.deleteImage(name).subscribe({ error: () => undefined });   // best effort: unused uploads are cleaned up later anyway
  }

  private setMadeUrl(url: string | null): void {
    this.revokeMadeUrl();
    this.madeUrl = url;
    this.imagePreview.set(url);
  }

  private revokeMadeUrl(): void {
    if (this.madeUrl) URL.revokeObjectURL(this.madeUrl);
    this.madeUrl = null;
  }

  // ------------------------------------------------------------------ video

  protected chooseVideo(input: HTMLInputElement): void {
    const file = input.files?.[0];
    input.value = '';
    if (file) this.uploadVideoFile(file);
  }

  protected dropVideo(event: DragEvent): void {
    event.preventDefault();
    this.videoDragging.set(false);
    const file = event.dataTransfer?.files?.[0];
    if (file) this.uploadVideoFile(file);
  }

  protected dragOverVideo(event: DragEvent): void {
    event.preventDefault();
    this.videoDragging.set(true);
  }

  private uploadVideoFile(file: File): void {
    if (this.readOnly() || this.videoUploading()) return;
    this.videoError.set(null);
    const byName = /\.(mp4|mov)$/i.test(file.name);
    if (!(VIDEO_TYPES.includes(file.type) || (!file.type && byName)) || !byName) {
      this.videoError.set('Choose an MP4 or MOV video. Other formats (WebM, AVI, MKV) can’t be used for Instagram or Facebook.');
      return;
    }
    const max = this.maxVideoMb();
    if (file.size > max * 1_048_576) {
      this.videoError.set(`That video is ${(file.size / 1_048_576).toFixed(1)} MB. Your ${this.planName()} plan allows up to ${max} MB.${this.videoLimitHint()}`);
      return;
    }
    this.videoUploading.set(true);
    this.api.uploadVideo(file).subscribe({
      next: (m) => {
        this.videoUploading.set(false);
        this.attachVideo(m, file);
      },
      error: (e) => {
        this.videoUploading.set(false);
        this.videoError.set(errorMessage(e));
      },
    });
  }

  private attachVideo(m: MediaUpload, file: File): void {
    const previous = this.videoName();
    this.fresh.add(m.name);
    this.videoName.set(m.name);
    this.videoInfo.set({ width: m.width, height: m.height, seconds: m.durationSeconds ?? 0, sizeBytes: m.sizeBytes });
    this.videoWarnings.set(m.warnings ?? []);
    this.ticketRetries = 0;
    this.setMadeVideoUrl(URL.createObjectURL(file));
    this.dropIfFresh(previous);
    // A video post needs a cover picture. If there is none yet, the first second of the video makes a good one.
    if (!this.imageName()) void this.coverFromFile(file, m);
  }

  /** Takes a frame from the file just chosen (no need to wait for the player) and makes it the cover. */
  private async coverFromFile(file: File, m: MediaUpload): Promise<void> {
    this.coverBusy.set(true);
    try {
      const blob = await frameAt(this.madeVideoUrl!, Math.min(1, Math.max(0, (m.durationSeconds ?? 0) / 2)));
      if (this.videoName() !== m.name) return;     // the video was replaced or removed meanwhile
      await this.uploadCover(blob, file.name);
    } catch (e) {
      this.videoError.set((e as Error).message + ' Pick a frame yourself with “Use this frame as cover”, or upload a picture.');
    } finally {
      this.coverBusy.set(false);
    }
  }

  /** "Use this frame as cover": the picture the player is showing right now becomes the post's cover. */
  protected async useThisFrame(): Promise<void> {
    const el = this.player()?.nativeElement;
    if (!el || this.coverBusy() || this.readOnly()) return;
    this.coverBusy.set(true);
    this.videoError.set(null);
    try {
      el.pause();
      await this.uploadCover(await frameOf(el), this.videoName() ?? 'cover');
    } catch (e) {
      this.videoError.set((e as Error).message);
    } finally {
      this.coverBusy.set(false);
    }
  }

  private uploadCover(blob: Blob, baseName: string): Promise<void> {
    return new Promise((resolve, reject) => {
      const file = asJpegFile(blob, baseName);
      this.api.uploadImage(file).subscribe({
        next: (m) => {
          this.attach(m, file);
          resolve();
        },
        error: (e) => reject(new Error(errorMessage(e))),
      });
    });
  }

  protected removeVideo(): void {
    if (this.readOnly()) return;
    const previous = this.videoName();
    this.videoName.set(null);
    this.videoInfo.set(null);
    this.videoError.set(null);
    this.videoWarnings.set([]);
    this.setMadeVideoUrl(null);
    this.dropIfFresh(previous);
  }

  /** Learns a saved video's size and length once the player has opened it (the server only tells us at upload time). */
  protected playerMeta(event: Event): void {
    const v = event.target as HTMLVideoElement;
    if (!v.videoWidth) return;
    this.videoInfo.update((i) => ({ width: v.videoWidth, height: v.videoHeight, seconds: Math.round(v.duration), sizeBytes: i?.sizeBytes ?? null }));
  }

  /** A playback ticket only lasts a few minutes. If the player fails on a saved video, ask for a new one (once or twice, not forever). */
  protected playerFailed(): void {
    const name = this.videoName();
    if (!name || this.madeVideoUrl || this.ticketRetries >= 2) {
      if (name && !this.madeVideoUrl) this.videoError.set('The video could not be played.');
      return;
    }
    this.ticketRetries++;
    this.media.forget(name);
    this.media.playUrl(name).then(
      (url) => { if (this.videoName() === name && !this.madeVideoUrl) this.videoUrl.set(url); },
      () => { if (this.videoName() === name) this.videoError.set('The video could not be played.'); },
    );
  }

  protected durationText(seconds: number): string {
    const m = Math.floor(seconds / 60);
    const s = Math.round(seconds % 60);
    return `${m}:${String(s).padStart(2, '0')}`;
  }

  private setSavedVideo(name: string | null): void {
    if (name && name === this.videoName() && this.videoUrl()) return;
    this.videoName.set(name);
    this.videoInfo.set(null);
    this.videoError.set(null);
    this.videoWarnings.set([]);
    this.ticketRetries = 0;
    this.setMadeVideoUrl(null);
    if (!name) return;
    this.media.playUrl(name).then(
      (url) => { if (this.videoName() === name && !this.madeVideoUrl) this.videoUrl.set(url); },
      () => { if (this.videoName() === name) this.videoError.set('The video could not be loaded.'); },
    );
  }

  private resetVideoState(): void {
    this.videoName.set(null);
    this.videoInfo.set(null);
    this.videoError.set(null);
    this.videoWarnings.set([]);
    this.setMadeVideoUrl(null);
  }

  private setMadeVideoUrl(url: string | null): void {
    this.revokeMadeVideoUrl();
    this.madeVideoUrl = url;
    this.videoUrl.set(url);
  }

  private revokeMadeVideoUrl(): void {
    if (this.madeVideoUrl) URL.revokeObjectURL(this.madeVideoUrl);
    this.madeVideoUrl = null;
  }

  // ------------------------------------------------------------------ schedule

  protected submitSchedule(value: ScheduleInput): void {
    const p = this.post();
    if (!p || this.scheduleBlocker() || this.scheduling()) return;
    this.scheduling.set(true);
    this.scheduleError.set(null);
    this.notice.set(null);
    this.api.schedulePost(p.id, value).subscribe({
      next: (updated) => {
        this.scheduling.set(false);
        this.scheduleOpen.set(false);
        this.post.set(updated);
        const w = formatInZone(updated.scheduledAtUtc!, updated.scheduledTimeZone);
        this.notice.set(`Scheduled for ${w.day} at ${w.time} · ${w.zone}.`);
      },
      error: (e) => {
        this.scheduling.set(false);
        this.scheduleError.set(errorMessage(e));
      },
    });
  }

  protected onPublished(r: PostPublishResult): void {
    this.justPublished.set(true);
    this.post.set(r.post);
    this.notice.set(null);
  }

  protected unschedule(): void {
    const p = this.post();
    if (!p || this.scheduling()) return;
    this.scheduling.set(true);
    this.scheduleError.set(null);
    this.notice.set(null);
    this.api.unschedulePost(p.id).subscribe({
      next: (updated) => {
        this.scheduling.set(false);
        this.scheduleOpen.set(false);
        this.post.set(updated);
        this.notice.set('Taken off the calendar. It is a draft again.');
      },
      error: (e) => {
        this.scheduling.set(false);
        this.scheduleError.set(errorMessage(e));
      },
    });
  }

  // ------------------------------------------------------------------ AI rewrites

  protected canRewrite(): boolean {
    return !this.readOnly() && this.form.controls.caption.value.trim().length > 0;
  }

  protected rewrite(style: VariationStyle): void {
    if (!this.canRewrite()) return;
    const v = this.form.getRawValue();
    const campaign = this.selectedCampaign();
    const topicSource = campaign?.topic || v.hook.trim() || v.caption.trim();
    const tone: Tone = campaign?.tone ?? 'friendly';
    this.assisting.set(true);
    this.assistError.set(null);
    this.assistInfo.set(null);
    this.tonePicker.set(false);
    this.api
      .studioVariations({
        topic: topicSource.slice(0, 300).padEnd(3, '.'),
        audience: campaign?.audience ?? '',
        platform: v.platform,
        tone,
        objective: campaign?.objective ?? undefined,
        includeEmojis: true,
        count: 3,
        round: 0,
        style,
        base: { hook: v.hook.trim() || null, caption: v.caption.trim(), callToAction: v.callToAction.trim() || null, hashtags: this.hashtags(), angle: null },
      })
      .subscribe({
        next: (r) => {
          this.assisting.set(false);
          if (r.options.length === 0) {
            this.assist.set(null);
            this.assistInfo.set(r.notice ?? 'No rewrite came back for that one.');
          } else {
            this.assist.set(r);
          }
        },
        error: (e) => {
          this.assisting.set(false);
          this.assistError.set(errorMessage(e));
        },
      });
  }

  protected useSuggestion(o: StudioOption): void {
    this.form.patchValue({ hook: o.hook ?? '', caption: o.caption, callToAction: o.callToAction ?? '', altText: o.altText || this.form.controls.altText.value });
    this.hashtags.set([...o.hashtags]);
    this.assist.set(null);
    this.notice.set('Rewrite applied. Save to keep it.');
  }
}
