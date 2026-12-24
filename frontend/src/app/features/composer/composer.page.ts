import { Component, HostListener, computed, effect, inject, linkedSignal, signal } from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { FormControl, NonNullableFormBuilder, ReactiveFormsModule } from '@angular/forms';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { firstValueFrom, map, skip } from 'rxjs';
import { AccountStateService } from '../../core/account-state.service';
import { ApiService, errorMessage } from '../../core/api.service';
import { AuthService } from '../../core/auth.service';
import { LiveOutcomeService, Target, saidBefore, sameTimeConfirmed, wordsOf } from '../../core/live-outcome.service';
import { Campaign, ContentSource, PLATFORM_LIMITS, PLATFORMS, Post, PostInput, PostPublishResult, PostStatus, ScheduleInput, SocialPlatform, StudioOption, StudioResult, Tone, VariationStyle } from '../../core/models';
import { PlanStateService } from '../../core/plan-state.service';
import { composeText, parseHashtags } from '../../core/post-text';
import { StudioStateService } from '../../core/studio-state.service';
import { formatInZone, localInputs, safeZone, ymdInZone } from '../../core/time';
import { ToastService } from '../../core/toast.service';
import { HasUnsavedChanges } from '../../core/unsaved-changes.guard';
import { FacebookPreviewComponent } from '../../shared/previews/facebook-preview.component';
import { InstagramPreviewComponent } from '../../shared/previews/instagram-preview.component';
import { PreviewMedia } from '../../shared/previews/preview-media';
import { GoesLiveComponent } from '../../shared/goes-live.component';
import { PublishPanelComponent } from '../../shared/publish-panel.component';
import { ScheduleFormComponent, ScheduleValue } from '../../shared/schedule-form.component';
import { StudioTabsComponent } from '../../shared/studio-tabs.component';
import { TurnOnComponent } from '../../shared/turn-on.component';
import { GalleryStore } from './gallery.store';
import { LivePostComponent } from './live-post.component';
import { MediaGalleryComponent } from './media-gallery.component';

const MAX_HASHTAGS = 30;
const MAX_COLLABORATORS = 3;

const SOURCE_LABELS: Record<ContentSource, string | null> = {
  Manual: null,
  OpenAI: 'Written by AI',
  DemoFallback: 'Sample content',
  Seed: 'Sample post',
};

const STATUS_LABELS: Record<PostStatus, string> = {
  Draft: 'Draft',
  Scheduled: 'Scheduled',
  Publishing: 'Being published',
  PublishedSimulated: 'Practice publish',
  Published: 'Published',
};

const other = (p: SocialPlatform): SocialPlatform => (p === 'Instagram' ? 'Facebook' : 'Instagram');

/** The words of a post without its line breaks, to tell a rewrite from a change of layout. The server compares the same way. */
const justWords = (text: string): string => text.replace(/\s+/g, ' ').trim();

/**
 * Post Composer: write a post for Instagram, Facebook or both, with up to ten pictures and videos, a live preview, character
 * limits and AI rewrites; then schedule or publish it. A post for both channels has two linked versions that can stay the same or
 * go their own way. Opens a saved post (/composer/:id) or a new one (/composer/new), which may start from an idea sent over by
 * the Content Studio.
 */
@Component({
  selector: 'app-composer-page',
  imports: [ReactiveFormsModule, RouterLink, MatIconModule, MatProgressSpinnerModule, InstagramPreviewComponent, FacebookPreviewComponent, ScheduleFormComponent, PublishPanelComponent, GoesLiveComponent, StudioTabsComponent, MediaGalleryComponent, LivePostComponent, TurnOnComponent],
  providers: [GalleryStore],
  templateUrl: './composer.page.html',
  styleUrl: './composer.page.scss',
})
export class ComposerPage implements HasUnsavedChanges {
  private readonly api = inject(ApiService);
  private readonly fb = inject(NonNullableFormBuilder);
  private readonly router = inject(Router);
  private readonly toast = inject(ToastService);
  private readonly studio = inject(StudioStateService);
  private readonly outcomes = inject(LiveOutcomeService);
  protected readonly accounts = inject(AccountStateService);
  protected readonly gallery = inject(GalleryStore);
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
    firstComment: [''],
    commentsOff: [false],
    reelOnly: [false],
  });
  protected readonly tagInput = new FormControl('', { nonNullable: true });
  protected readonly hashtags = signal<string[]>([]);
  protected readonly collabInput = new FormControl('', { nonNullable: true });
  protected readonly collaborators = signal<string[]>([]);
  protected readonly maxCollaborators = MAX_COLLABORATORS;
  private readonly changes = toSignal(this.form.valueChanges.pipe(map(() => ({}))), { initialValue: {} });
  /** Everything in the form, including the parts that are switched off at the moment (valueChanges leaves those out). */
  private readonly values = computed(() => (this.changes(), this.form.getRawValue()));

  protected readonly post = signal<Post | null>(null);
  protected readonly campaigns = signal<Campaign[]>([]);
  protected readonly loading = signal(!!this.id());
  protected readonly loadError = signal<string | null>(null);
  protected readonly saving = signal(false);
  protected readonly error = this.toast.slot('error');
  protected readonly notice = this.toast.slot('success');
  protected readonly confirmDelete = signal(false);
  protected readonly working = signal(false);

  // ---------- both channels ----------
  /** A new post for Instagram and Facebook at once. Saving it makes the two linked versions. */
  protected readonly both = signal(false);
  /** The version for the other channel, while it can still be changed. */
  protected readonly openPair = computed(() => {
    const p = this.post()?.pair;
    return p && (p.status === 'Draft' || p.status === 'Scheduled') ? p : null;
  });
  /** Saving makes the same change to the other version. On while the two are the same, until someone switches it off. */
  protected readonly keepSame = linkedSignal<{ id: string | null; same: boolean }, boolean>({
    source: () => ({ id: this.post()?.id ?? null, same: this.post()?.pair?.sameContent ?? false }),
    computation: (now, before) => (before && before.source.id === now.id && before.value && !now.same ? false : now.same),
  });
  /** The channels this edit is for. */
  protected readonly targets = computed<SocialPlatform[]>(() => {
    if (!this.post() && this.both()) return PLATFORMS;
    return this.openPair() && this.keepSame() ? PLATFORMS : [this.platform()];
  });
  protected readonly pairLabel = computed(() => {
    const p = this.post()?.pair;
    return p ? STATUS_LABELS[p.status] : '';
  });
  /** Which channel the preview shows. */
  protected readonly previewOf = linkedSignal(() => this.platform());

  // ---------- schedule ----------
  protected readonly scheduleOpen = signal(false);
  protected readonly scheduling = signal(false);
  protected readonly scheduleBoth = signal(true);
  protected readonly scheduleError = this.toast.slot('error');
  /** "I've read this text and want it posted live", for text from the sample writer. Starts with what was said before. */
  protected readonly readIt = linkedSignal(() => saidBefore([this.post(), this.openPair()]));
  /** Where the post goes at its time, and whose words go there. */
  protected readonly goesTo = computed<Target[]>(() => {
    const p = this.post();
    return p ? [{ platform: p.platform, words: wordsOf(p) }] : [];
  });
  protected readonly scheduleTargets = computed<Target[]>(() => {
    const pair = this.scheduleBoth() ? this.openPair() : null;
    return pair ? [...this.goesTo(), { platform: pair.platform, words: wordsOf(pair) }] : this.goesTo();
  });

  /** From the Content Studio, for a new post only. */
  private readonly seed = this.id() ? null : this.takeSeed();
  protected readonly imageIdea = this.seed?.imageIdea ?? null;
  /** The last words that came from the studio, a saved post or a suggestion, and who wrote them. */
  private readonly written = signal<{ words: string; source: ContentSource } | null>(null);

  // ---------- what is being edited ----------
  protected readonly platform = computed(() => this.values().platform);
  protected readonly forInstagram = computed(() => this.targets().includes('Instagram'));
  protected readonly text = computed(() => {
    const v = this.values();
    return composeText(v.hook, v.caption, v.callToAction, this.hashtags());
  });
  protected readonly charCount = computed(() => this.text().length);
  /** The tightest limit of the channels this is for. */
  protected readonly limit = computed(() => PLATFORM_LIMITS[this.forInstagram() ? 'Instagram' : 'Facebook']);
  protected readonly hashtagCount = computed(() => (this.text().match(/(?<!\w)#[\p{L}\p{N}_]+/gu) ?? []).length);
  protected readonly firstUrl = computed(() => this.text().match(/https?:\/\/[^\s]+/)?.[0] ?? null);
  /** One video on its own is published as a Reel. */
  protected readonly isReel = computed(() => this.gallery.items().length === 1 && this.gallery.items()[0].kind === 'video');

  protected readonly problems = computed(() => {
    const out: string[] = [];
    const lim = this.limit();
    const who = this.forInstagram() ? 'Instagram' : 'Facebook';
    if (!this.text().trim()) out.push('The post is empty. Write a caption first.');
    if (this.charCount() > lim.chars) out.push(`Too long for ${who}: ${this.charCount().toLocaleString('en-US')} of ${lim.chars.toLocaleString('en-US')} characters.`);
    if (lim.hashtags && this.hashtagCount() > lim.hashtags) out.push(`Instagram allows at most ${lim.hashtags} hashtags.`);
    if (this.hashtags().length > MAX_HASHTAGS) out.push(`Use at most ${MAX_HASHTAGS} hashtags in the hashtag list.`);
    if (this.gallery.missingCover()) out.push('A video needs a cover picture. Pause it on a frame you like and choose “Use this frame as cover”.');
    return out;
  });

  // ---------- status ----------
  /** The text of a live Facebook post is being changed. */
  protected readonly editingLive = signal(false);
  private readonly finished = computed(() => ['Published', 'PublishedSimulated', 'Publishing'].includes(this.post()?.status ?? ''));
  /** The text can't be changed. */
  protected readonly readOnly = computed(() => this.finished() && !this.editingLive());
  /** Everything except the text can't be changed (true while the text of a live post is being edited). */
  protected readonly locked = computed(() => this.finished());
  /** A finished post shows only the parts that have something in them. */
  protected readonly shows = computed(() => {
    const all = !this.readOnly();
    const v = this.values();
    return { campaign: all || !!v.campaignId, hook: all || !!v.hook.trim(), callToAction: all || !!v.callToAction.trim(), hashtags: all || this.hashtags().length > 0 };
  });
  /**
   * Who wrote what is in the form now. Sample text stops being sample text as soon as somebody rewrites it, unless the new words
   * are another idea from the sample writer. The server follows the same rule when the post is saved.
   */
  protected readonly source = computed<ContentSource>(() => {
    const before = this.post()?.source ?? this.seed?.source ?? 'Manual';
    if (before !== 'DemoFallback' && before !== 'Seed') return before;
    const w = this.written();
    return w?.words === justWords(this.text()) ? w.source : 'Manual';
  });
  protected readonly sourceLabel = computed(() => SOURCE_LABELS[this.source()]);
  protected readonly isDemoContent = computed(() => this.source() === 'DemoFallback' || this.source() === 'Seed');
  protected readonly statusLabel = computed(() => {
    const s = this.post()?.status;
    return s ? STATUS_LABELS[s] : 'New post';
  });
  protected readonly scheduledWhen = computed(() => {
    const p = this.post();
    return p?.scheduledAtUtc && p.status === 'Scheduled' ? formatInZone(p.scheduledAtUtc, p.scheduledTimeZone) : null;
  });
  /** A scheduled Instagram post has to keep a picture; unschedule it first to remove it. */
  protected readonly keepPicture = computed(() => (this.post()?.status === 'Scheduled' && this.platform() === 'Instagram') || (this.keepSame() && this.openPair()?.status === 'Scheduled' && this.openPair()?.platform === 'Instagram'));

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

  /** Why this post can't go out as it is, or null. `then` completes "Save your changes first, then …". */
  private blocker(then: string): string | null {
    if (!this.post()) return `Save the draft first, then ${then}.`;
    if (this.dirty()) return `Save your changes first, then ${then}.`;
    if (this.problems().length) return this.problems()[0];
    const items = this.gallery.items();
    if (this.platform() === 'Instagram') {
      if (items.length === 0) return 'Instagram posts need a picture or a video. Add one above and save.';
      if (this.accounts.isLive('Instagram')) {
        const issue = items.map((i) => this.gallery.issue(i)).find((i) => i !== null);
        if (issue) return `${issue.text}${issue.fixable ? ' Choose “Fix for Instagram” above, then save.' : ''}`;
      }
    } else if (this.accounts.isLive('Facebook') && items.length > 1 && this.gallery.hasVideo())
      return 'Facebook doesn’t take a video and other pictures in one post. Keep one or the other, then save.';
    return null;
  }
  protected readonly scheduleBlocker = computed(() => this.blocker('choose when it goes out'));
  protected readonly publishBlocker = computed(() => this.blocker('publish'));

  protected readonly showScheduleForm = computed(() => this.post()?.status !== 'Scheduled' || this.scheduleOpen());
  protected readonly scheduleStart = computed<ScheduleValue>(() => {
    const p = this.post();
    if (p?.scheduledAtUtc && p.scheduledTimeZone) return { ...localInputs(p.scheduledAtUtc, p.scheduledTimeZone), zone: safeZone(p.scheduledTimeZone) };
    const zone = this.workspaceZone();
    return { date: ymdInZone(new Date(Date.now() + 24 * 3600 * 1000), zone), time: '09:00', zone };
  });

  // ---------- preview ----------
  protected readonly previewMedia = computed<PreviewMedia[]>(() => this.gallery.items().map((i) => ({ kind: i.kind, url: i.url, videoUrl: i.videoUrl, alt: i.alt, ratio: i.width && i.height ? i.width / i.height : null })));
  private readonly account = computed(() => this.accounts.accounts().find((a) => a.platform === this.previewOf()));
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
  private readonly snapshot = computed(() => JSON.stringify({ ...this.values(), hashtags: this.hashtags(), collaborators: this.collaborators(), media: this.gallery.key() }));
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
    this.plans.load();
    this.api.campaigns().subscribe({ next: (l) => this.campaigns.set(l), error: () => undefined });

    this.notice.set(this.studio.flash);
    this.studio.flash = null;

    if (this.seed) {
      this.form.patchValue({
        platform: this.seed.platform, campaignId: this.seed.campaignId ?? '', hook: this.seed.hook ?? '', caption: this.seed.caption, callToAction: this.seed.callToAction ?? '',
      });
      this.hashtags.set(this.seed.hashtags);
      this.written.set({ words: justWords(composeText(this.seed.hook, this.seed.caption, this.seed.callToAction, this.seed.hashtags)), source: this.seed.source });
      this.altIdea = this.seed.altText ?? '';
      // Not saved yet, so leaving the page should ask first. The baseline stays blank on purpose.
    } else if (this.id()) {
      this.load(this.id()!);
    }

    // /composer/abc and /composer/xyz are the same page, so Angular keeps this instance and only the id changes.
    this.route.paramMap.pipe(skip(1), takeUntilDestroyed()).subscribe((m) => this.openPost(m.get('id')));

    // Published posts are read-only, except for the text of a live Facebook post while it is being changed.
    effect(() => {
      const on = !this.readOnly();
      const all = !this.locked();
      const text = [this.form.controls.hook, this.form.controls.caption, this.form.controls.callToAction, this.tagInput];
      const rest = [this.form.controls.platform, this.form.controls.campaignId, this.form.controls.firstComment, this.form.controls.commentsOff, this.form.controls.reelOnly, this.collabInput];
      for (const c of text) c[on ? 'enable' : 'disable']({ emitEvent: false });
      for (const c of rest) c[all ? 'enable' : 'disable']({ emitEvent: false });
    });
    // Pictures are made ready for Instagram as they come in, when the post is for Instagram.
    effect(() => this.gallery.forInstagram.set(this.forInstagram()));
  }

  /** The description that came with an AI idea: used for the first picture that is added. */
  private altIdea = '';

  private openPost(id: string | null): void {
    if (!id || id === this.id()) return;
    this.id.set(id);
    this.post.set(null);
    this.error.set(null);
    this.confirmDelete.set(false);
    this.assist.set(null);
    this.tonePicker.set(false);
    this.tagInput.setValue('');
    this.collabInput.setValue('');
    this.gallery.discard();
    this.both.set(false);
    this.editingLive.set(false);
    this.scheduleOpen.set(false);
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

  private fillFrom(p: Post): void {
    this.form.setValue({
      platform: p.platform, campaignId: p.campaignId ?? '', hook: p.hook ?? '', caption: p.caption, callToAction: p.callToAction ?? '',
      firstComment: p.firstComment ?? '', commentsOff: p.commentsOff, reelOnly: p.reelOnly,
    });
    this.hashtags.set([...p.hashtags]);
    this.written.set({ words: justWords(composeText(p.hook, p.caption, p.callToAction, p.hashtags)), source: p.source });
    this.collaborators.set([...p.collaborators]);
    this.gallery.open(p);
    this.baseline.set(this.snapshot());
  }

  private load(id: string): void {
    this.loading.set(true);
    this.loadError.set(null);
    this.api.post(id).subscribe({
      next: (p) => {
        if (this.id() !== id) return;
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

  // ------------------------------------------------------------------ channels

  /** For a new post: Instagram, Facebook or both. */
  protected pick(choice: SocialPlatform | 'Both'): void {
    this.both.set(choice === 'Both');
    if (choice !== 'Both') this.form.controls.platform.setValue(choice);
  }

  /** "Also make a Facebook version" for a saved post. */
  protected addPair(): void {
    const p = this.post();
    if (!p || this.working() || this.dirty()) return;
    this.working.set(true);
    this.api.addPair(p.id).subscribe({
      next: (now) => {
        this.working.set(false);
        this.post.set(now);
        this.notice.set(`There is a ${other(p.platform)} version now. Both have the same text and pictures.`);
      },
      error: (e) => {
        this.working.set(false);
        this.error.set(errorMessage(e));
      },
    });
  }

  protected separate(): void {
    const p = this.post();
    if (!p || this.working()) return;
    this.toast.confirm('Separate the two versions? Both are kept, and from now on each one is on its own.', 'Separate').subscribe((yes) => {
      if (!yes) return;
      this.working.set(true);
      this.api.removePair(p.id).subscribe({
        next: (now) => {
          this.working.set(false);
          this.post.set(now);
          this.notice.set('They are two separate posts now.');
        },
        error: (e) => {
          this.working.set(false);
          this.error.set(errorMessage(e));
        },
      });
    });
  }

  // ------------------------------------------------------------------ hashtags and collaborators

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

  /** Keeps the caption clean: the hashtags go into the first comment instead. */
  protected tagsToComment(): void {
    const now = this.form.controls.firstComment.value.trim();
    this.form.controls.firstComment.setValue([now, this.hashtags().join(' ')].filter(Boolean).join('\n\n'));
    this.hashtags.set([]);
  }

  protected addCollaborator(raw: string): void {
    const name = raw.trim().replace(/^@/, '').toLowerCase();
    this.collabInput.setValue('');
    if (!name || this.collaborators().includes(name)) return;
    if (!/^[a-z0-9._]{1,30}$/.test(name)) return this.toast.show('Write it as an Instagram username, for example maplebean.coffee.', 'warn');
    if (this.collaborators().length < MAX_COLLABORATORS) this.collaborators.update((l) => [...l, name]);
  }

  protected collabKey(event: KeyboardEvent): void {
    if (!['Enter', ',', ' '].includes(event.key)) return;
    event.preventDefault();
    this.addCollaborator((event.target as HTMLInputElement).value);
  }

  protected removeCollaborator(name: string): void {
    this.collaborators.update((l) => l.filter((x) => x !== name));
  }

  // ------------------------------------------------------------------ saving

  private toInput(): PostInput {
    const v = this.form.getRawValue();
    const media = this.gallery.toInput();
    return {
      campaignId: v.campaignId || null,
      platform: v.platform,
      hook: v.hook.trim() || null,
      caption: v.caption.trim(),
      callToAction: v.callToAction.trim() || null,
      hashtags: this.hashtags(),
      ...media,
      imageAltText: media.imageAltText ?? (media.imageName && !this.post() ? this.altIdea || null : null),
      firstComment: v.firstComment.trim() || null,
      collaborators: this.forInstagram() ? this.collaborators() : [],
      commentsOff: this.forInstagram() && v.commentsOff,
      reelOnly: this.forInstagram() && this.isReel() && v.reelOnly,
      source: this.source(),
      bothChannels: !this.post() && this.both(),
      applyToPair: !!this.openPair() && this.keepSame(),
    };
  }

  protected save(): void {
    if (this.readOnly() || this.problems().length || this.gallery.uploading().length) return;
    if (this.tagInput.value.trim()) this.addTags(this.tagInput.value);
    if (this.collabInput.value.trim()) this.addCollaborator(this.collabInput.value);
    if (this.editingLive()) return this.saveLive();
    this.saving.set(true);
    this.error.set(null);
    this.notice.set(null);
    const existing = this.post();
    const both = !existing && this.both();
    const pair = this.openPair();
    const request = existing ? this.api.updatePost(existing.id, this.toInput()) : this.api.createPost(this.toInput());
    request.subscribe({
      next: (p) => {
        this.saving.set(false);
        this.gallery.saved();
        this.post.set(p);
        this.fillFrom(p);
        if (existing) {
          this.notice.set(pair && this.keepSame() ? 'Changes saved for Instagram and Facebook.' : 'Changes saved.');
        } else {
          // The saved post gets its own address, which opens a fresh page, so the message travels with it.
          this.studio.flash = both ? 'Saved for Instagram and Facebook.' : 'Draft saved.';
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
    this.editingLive.set(false);
    if (p) {
      this.gallery.discard();
      this.fillFrom(p);
      this.tagInput.setValue('');
      this.collabInput.setValue('');
    } else {
      this.gallery.discard();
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

  /** On Facebook or Instagram right now, so deleting it here leaves it there. */
  protected readonly stillLive = computed(() => { const p = this.post(); return p?.status === 'Published' && !p.live?.removedAtUtc; });
  protected readonly deleteQuestion = computed(() => {
    const p = this.post();
    if (!p) return '';
    if (this.stillLive()) return `Remove it from SocialSphere only? It stays on ${p.platform}, but you can’t change or delete it from here any more.`;
    if (this.readOnly()) return 'Delete it from SocialSphere? This can’t be undone.';
    return p.pair ? `Delete the ${p.platform} version? The other one stays.` : 'Delete this post?';
  });

  protected remove(): void {
    const p = this.post();
    if (!p) return;
    this.working.set(true);
    this.error.set(null);
    this.api.deletePost(p.id, this.stillLive()).subscribe({
      next: () => {
        this.working.set(false);
        this.baseline.set(this.snapshot());
        this.toast.show('Deleted.', 'success');
        void this.router.navigate(['/dashboard']);
      },
      error: (e) => {
        this.working.set(false);
        this.confirmDelete.set(false);
        this.error.set(errorMessage(e));
      },
    });
  }

  // ------------------------------------------------------------------ after it is live

  protected editLive(): void {
    this.editingLive.set(true);
    document.getElementById('edit-title')?.scrollIntoView({ behavior: 'smooth', block: 'start' });
  }

  /** Changes the text of the post that is on Facebook. */
  private saveLive(): void {
    const p = this.post()!;
    const v = this.form.getRawValue();
    this.saving.set(true);
    this.api.editLivePost(p.id, { hook: v.hook.trim() || null, caption: v.caption.trim(), callToAction: v.callToAction.trim() || null, hashtags: this.hashtags() }).subscribe({
      next: (now) => {
        this.saving.set(false);
        this.editingLive.set(false);
        this.livePostChanged(now);
        this.notice.set('The text is changed on Facebook.');
      },
      error: (e) => {
        this.saving.set(false);
        this.error.set(errorMessage(e));
      },
    });
  }

  /** The post was changed on Facebook or Instagram (or deleted there, or opened again as a draft). */
  protected livePostChanged(now: Post): void {
    this.post.set({ ...now, pair: this.post()?.pair ?? null, campaignName: this.post()?.campaignName ?? null });
    this.fillFrom(now);
  }

  // ------------------------------------------------------------------ schedule

  protected async submitSchedule(value: ScheduleInput): Promise<void> {
    const p = this.post();
    if (!p || this.scheduleBlocker() || this.scheduling()) return;
    const pair = this.scheduleBoth() ? this.openPair() : null;
    this.scheduling.set(true);
    this.notice.set(null);
    try {
      const now = await firstValueFrom(this.api.schedulePost(p.id, value));
      let trouble: string | null = null;
      if (pair) await firstValueFrom(this.api.schedulePost(pair.id, value)).catch((e) => (trouble = errorMessage(e)));
      this.scheduleOpen.set(false);
      this.post.set(pair ? await firstValueFrom(this.api.post(p.id)) : now);
      const w = formatInZone(now.scheduledAtUtc!, now.scheduledTimeZone);
      const practice = this.outcomes.of(this.goesTo(), now.liveConfirmed).live.length === 0;
      if (trouble) this.toast.show(`${p.platform} is scheduled for ${w.day} at ${w.time}, but ${pair!.platform} isn’t: ${trouble}`, 'warn');
      else this.notice.set(`Scheduled for ${w.day} at ${w.time} · ${w.zone}${pair ? ', on Instagram and Facebook' : ''}.${practice ? ' Practice only: nothing will be posted.' : ''}`);
    } catch (e) {
      this.scheduleError.set(errorMessage(e));
    } finally {
      this.scheduling.set(false);
    }
  }

  /** "I've read it, post it live" on a post that is already on the schedule. Each version keeps its own time. */
  protected async confirmLive(): Promise<void> {
    const p = this.post();
    if (!p || this.scheduling()) return;
    const pair = this.scheduleBoth() ? this.openPair() : null;
    this.scheduling.set(true);
    this.notice.set(null);
    try {
      let now = await firstValueFrom(this.api.schedulePost(p.id, sameTimeConfirmed(p)));
      if (pair?.status === 'Scheduled' && pair.sameContent && !pair.liveConfirmed) {
        await firstValueFrom(this.api.schedulePost(pair.id, sameTimeConfirmed(await firstValueFrom(this.api.post(pair.id)))));
        now = await firstValueFrom(this.api.post(p.id));
      }
      this.post.set(now);
      const w = formatInZone(now.scheduledAtUtc!, now.scheduledTimeZone);
      this.notice.set(`It goes live ${w.day} at ${w.time} · ${w.zone}.`);
    } catch (e) {
      this.scheduleError.set(errorMessage(e));
    } finally {
      this.scheduling.set(false);
    }
  }

  protected async unschedule(): Promise<void> {
    const p = this.post();
    if (!p || this.scheduling()) return;
    const pair = this.scheduleBoth() && this.openPair()?.status === 'Scheduled' ? this.openPair() : null;
    this.scheduling.set(true);
    this.notice.set(null);
    try {
      const now = await firstValueFrom(this.api.unschedulePost(p.id));
      if (pair) await firstValueFrom(this.api.unschedulePost(pair.id));
      this.scheduleOpen.set(false);
      this.post.set(pair ? await firstValueFrom(this.api.post(p.id)) : now);
      this.notice.set(pair ? 'Both are off the calendar and are drafts again.' : 'Taken off the calendar. It is a draft again.');
    } catch (e) {
      this.scheduleError.set(errorMessage(e));
    } finally {
      this.scheduling.set(false);
    }
  }

  /** Keeps the publish result on screen after the post is out. */
  protected readonly justPublished = signal(false);

  protected onPublished(r: PostPublishResult): void {
    this.justPublished.set(true);
    this.post.set({ ...r.post, pair: this.post()?.pair ?? null, campaignName: this.post()?.campaignName ?? null });
    this.notice.set(null);
    // The other version may have gone out too: find out how it is now.
    if (r.post.status !== 'Publishing' && this.post()?.pair)
      setTimeout(() => this.api.post(r.post.id).subscribe({ next: (p) => { if (this.id() === p.id) this.post.set(p); }, error: () => undefined }), 1500);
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
    this.form.patchValue({ hook: o.hook ?? '', caption: o.caption, callToAction: o.callToAction ?? '' });
    this.hashtags.set([...o.hashtags]);
    this.written.set({ words: justWords(composeText(o.hook, o.caption, o.callToAction, o.hashtags)), source: this.assist()?.source ?? 'Manual' });
    this.assist.set(null);
    this.notice.set(this.editingLive() ? 'Rewrite applied. Save to change it on Facebook.' : 'Rewrite applied. Save to keep it.');
  }
}
