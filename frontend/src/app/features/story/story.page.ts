import { DatePipe } from '@angular/common';
import { Component, DestroyRef, HostListener, computed, effect, inject, signal } from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { skip } from 'rxjs';
import { ApiService, errorMessage, isPlanLimit } from '../../core/api.service';
import {
  ContentSource, PLATFORMS, Story, StoryBackgroundType, StoryElement, StoryInput, StorySlide, StorySummary, StickerKind, StoryTextStyle, TONES,
} from '../../core/models';
import { MediaService } from '../../core/media.service';
import { PlanStateService, fmt } from '../../core/plan-state.service';
import { StoryStateService } from '../../core/story-state.service';
import { ToastService } from '../../core/toast.service';
import { STICKER_KINDS, STORY_LIMITS, STORY_THEMES, TEXT_COLORS, blankSlide, clamp, describeElement, freeY, newId, newSticker, newText, themeBackground } from '../../core/story-kit';
import { asJpegFile, frameAt } from '../../core/video-frame';
import { HasUnsavedChanges } from '../../core/unsaved-changes.guard';
import { StorySlideComponent, ElementChange } from '../../shared/story-slide.component';
import { StudioTabsComponent } from '../../shared/studio-tabs.component';
import { StoryPublishComponent, uploadFrames } from './story-publish.component';

const IMAGE_TYPES = ['image/jpeg', 'image/png', 'image/webp'];
const MAX_IMAGE_BYTES = 8 * 1024 * 1024;
const HISTORY_LIMIT = 40;

interface ChatMessage {
  who: 'you' | 'ai';
  text: string;
  /** Where an AI answer came from ("Written with OpenAI (…)" or "Demo content from the built-in writer"). */
  label?: string;
  source?: ContentSource;
  notice?: string | null;
  failed?: boolean;
}

const SOURCE_LABELS: Record<ContentSource, string | null> = { Manual: null, OpenAI: 'Written by AI', DemoFallback: 'Sample content', Seed: 'Sample story' };

/**
 * The Story maker: write a multi-slide vertical story with the AI, change it by chatting, and finish it by hand with
 * draggable text, interactive stickers and picture or video backgrounds. Opens as a brief and "My stories"; once a story
 * is written or opened it becomes the editor (/studio/story/:id). A saved story can be published or scheduled to Instagram and
 * Facebook as pictures and videos; polls, quizzes, question boxes, sliders and link stickers can't be published by any app.
 */
@Component({
  selector: 'app-story-page',
  imports: [ReactiveFormsModule, DatePipe, RouterLink, MatIconModule, MatProgressSpinnerModule, StorySlideComponent, StudioTabsComponent, StoryPublishComponent],
  templateUrl: './story.page.html',
  styleUrl: './story.page.scss',
})
export class StoryPage implements HasUnsavedChanges {
  private readonly api = inject(ApiService);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  private readonly media = inject(MediaService);
  private readonly state = inject(StoryStateService);
  private readonly toast = inject(ToastService);
  protected readonly plans = inject(PlanStateService);

  protected readonly platforms = PLATFORMS;
  protected readonly tones = TONES;
  protected readonly themes = STORY_THEMES;
  protected readonly colors = TEXT_COLORS;
  protected readonly stickerKinds = STICKER_KINDS;
  protected readonly limits = STORY_LIMITS;
  protected readonly fmt = fmt;
  protected readonly brief = this.state.brief;
  private readonly briefValues = toSignal(this.brief.valueChanges, { initialValue: this.brief.getRawValue() });

  // ---------- which page ----------
  protected readonly id = signal<string | null>(this.route.snapshot.paramMap.get('id'));
  /** True once a story is written or opened: the editor is shown instead of the brief and the list. */
  protected readonly editing = signal(!!this.id());
  protected readonly loading = signal(!!this.id());
  protected readonly loadError = signal<string | null>(null);

  // ---------- the list ----------
  protected readonly list = signal<StorySummary[] | null>(null);
  protected readonly listError = this.toast.slot('error');
  protected readonly listBusy = signal<string | null>(null);
  protected readonly confirmDeleteId = signal<string | null>(null);
  protected readonly storyLimit = computed(() => this.plans.current()?.limits.stories ?? null);

  // ---------- the story being edited ----------
  protected readonly title = signal('');
  protected readonly slides = signal<StorySlide[]>([]);
  protected readonly index = signal(0);
  protected readonly selectedId = signal<string | null>(null);
  protected readonly source = signal<ContentSource>('Manual');
  protected readonly isSample = signal(false);
  protected readonly savedAt = signal<string | null>(null);
  protected readonly current = computed<StorySlide | null>(() => this.slides()[this.index()] ?? null);
  protected readonly selected = computed<StoryElement | null>(() => this.current()?.elements.find((e) => e.id === this.selectedId()) ?? null);
  protected readonly stickerCount = computed(() => this.current()?.elements.filter((e) => e.type === 'sticker').length ?? 0);
  protected readonly elementCount = computed(() => this.current()?.elements.length ?? 0);
  protected readonly maxSlides = this.plans.maxSlides;
  protected readonly canAddSlide = computed(() => this.slides().length < Math.min(this.maxSlides(), 12));
  protected readonly selectedLabel = computed(() => (this.selected() ? describeElement(this.selected()!) : ''));
  protected readonly guides = signal(false);
  protected readonly stickerMenu = signal(false);
  protected readonly panel = signal<'edit' | 'ai' | 'publish'>('edit');
  /** The story as the server has it, for publishing. */
  protected readonly stored = signal<Story | null>(null);

  // ---------- writing, saving ----------
  protected readonly generating = signal(false);
  protected readonly genError = this.toast.slot('error');
  protected readonly round = signal(0);
  protected readonly writer = signal<{ source: ContentSource; label: string; notice: string | null; warnings: string[] } | null>(null);
  protected readonly saving = signal(false);
  protected readonly saveError = signal<string | null>(null);
  protected readonly saveLimit = signal(false);
  protected readonly notice = this.toast.slot('success');
  protected readonly confirmDelete = signal(false);
  protected readonly working = signal(false);

  // ---------- the AI chat ----------
  protected readonly messages = signal<ChatMessage[]>([]);
  protected readonly chatInput = new FormControl('', { nonNullable: true });
  protected readonly scope = signal<'slide' | 'story'>('slide');
  protected readonly thinking = signal(false);
  protected readonly changedMarks = signal<ReadonlySet<string>>(new Set());
  protected readonly suggestions = ['Make it shorter', 'Make it funnier', 'Add a poll to slide 2', 'Use the ocean colours', 'No emojis please'];

  // ---------- background media ----------
  protected readonly bgTab = signal<StoryBackgroundType>('gradient');
  protected readonly mediaBusy = signal(false);
  protected readonly mediaError = this.toast.slot('warn');
  /** Pictures and videos uploaded in this edit that nothing saved uses yet. They are deleted again if replaced or if the edit is thrown away. */
  private readonly fresh = new Set<string>();

  // ---------- undo ----------
  private history: StorySlide[][] = [];
  protected readonly canUndo = signal(false);
  private lastTyping = 0;

  // ---------- unsaved changes ----------
  private readonly snapshot = computed(() => {
    const b = this.briefValues();
    return JSON.stringify({ t: this.title(), s: this.slides(), b: [b.topic, b.audience, b.platform, b.tone, b.objective] });
  });
  private readonly baseline = signal('');
  protected readonly dirty = computed(() => this.editing() && !this.loading() && this.snapshot() !== this.baseline());

  protected readonly platform = computed(() => this.briefValues().platform ?? 'Instagram');
  protected readonly briefValid = computed(() => this.brief.valid && (this.briefValues(), true));
  protected readonly slideCounts = computed(() => Array.from({ length: Math.min(this.maxSlides(), 10) - 1 }, (_, i) => i + 2));
  protected readonly sourceLabel = computed(() => SOURCE_LABELS[this.source()]);

  constructor() {
    this.plans.load();
    effect(() => {
      // A remembered slide count can be more than this plan allows.
      const max = Math.min(this.maxSlides(), 10);
      const c = this.brief.controls.slides;
      if (Number(c.value) > max) c.setValue(max);
    });
    // Keep the background tab in step with the slide being looked at.
    effect(() => {
      const bg = this.current()?.background;
      if (bg) this.bgTab.set(bg.type);
    });

    this.notice.set(this.state.flash);
    this.state.flash = null;

    if (this.id()) this.load(this.id()!);
    else this.loadList();

    this.route.paramMap.pipe(skip(1), takeUntilDestroyed()).subscribe((m) => this.openId(m.get('id')));
    inject(DestroyRef).onDestroy(() => this.discardFresh());
  }

  hasUnsavedChanges(): boolean {
    return this.dirty();
  }

  @HostListener('window:beforeunload', ['$event'])
  protected warnBeforeUnload(event: BeforeUnloadEvent): void {
    if (this.dirty()) event.preventDefault();
  }

  // ================================================================== list

  private loadList(): void {
    this.listError.set(null);
    this.api.stories().subscribe({
      next: (l) => this.list.set(l),
      error: (e) => {
        this.list.set([]);
        this.listError.set(errorMessage(e));
      },
    });
  }

  protected duplicateFromList(s: StorySummary): void {
    this.listBusy.set(s.id);
    this.listError.set(null);
    this.api.duplicateStory(s.id).subscribe({
      next: () => {
        this.listBusy.set(null);
        this.notice.set('Copy created.');
        this.loadList();
      },
      error: (e) => {
        this.listBusy.set(null);
        this.listError.set(errorMessage(e));
      },
    });
  }

  protected deleteFromList(s: StorySummary): void {
    this.listBusy.set(s.id);
    this.listError.set(null);
    this.api.deleteStory(s.id).subscribe({
      next: () => {
        this.listBusy.set(null);
        this.confirmDeleteId.set(null);
        this.notice.set('Story deleted.');
        this.loadList();
      },
      error: (e) => {
        this.listBusy.set(null);
        this.confirmDeleteId.set(null);
        this.listError.set(errorMessage(e));
      },
    });
  }

  // ================================================================== open, write, save

  private openId(id: string | null): void {
    if (!id || id === this.id()) return;
    this.id.set(id);
    this.resetEditor();
    this.editing.set(true);
    this.notice.set(this.state.flash);
    this.state.flash = null;
    this.load(id);
  }

  private load(id: string): void {
    this.loading.set(true);
    this.loadError.set(null);
    this.api.story(id).subscribe({
      next: (s) => {
        this.apply(s);
        this.loading.set(false);
      },
      error: (e) => {
        this.loadError.set(errorMessage(e));
        this.loading.set(false);
      },
    });
  }

  private apply(s: Story): void {
    const c = this.brief.controls;
    c.topic.setValue(s.topic);
    c.audience.setValue(s.audience);
    c.platform.setValue(s.platform);
    c.tone.setValue(s.tone);
    c.objective.setValue(s.objective ?? '');
    this.stored.set(s);
    this.title.set(s.title);
    this.slides.set(s.slides);
    this.index.update((i) => Math.min(i, Math.max(0, s.slides.length - 1)));
    this.selectedId.set(null);
    this.source.set(s.source);
    this.isSample.set(s.isSample);
    this.savedAt.set(s.updatedAtUtc);
    this.fresh.clear();
    this.history = [];
    this.canUndo.set(false);
    this.changedMarks.set(new Set());
    this.baseline.set(this.snapshot());
  }

  private resetEditor(): void {
    this.discardFresh();
    this.stored.set(null);
    this.title.set('');
    this.slides.set([]);
    this.index.set(0);
    this.selectedId.set(null);
    this.source.set('Manual');
    this.isSample.set(false);
    this.savedAt.set(null);
    this.messages.set([]);
    this.changedMarks.set(new Set());
    this.history = [];
    this.canUndo.set(false);
    this.writer.set(null);
    this.round.set(0);
    this.genError.set(null);
    this.saveError.set(null);
    this.saveLimit.set(false);
    this.mediaError.set(null);
    this.confirmDelete.set(false);
    this.panel.set('edit');
    this.baseline.set('');
  }

  protected generate(): void {
    this.brief.markAllAsTouched();
    const b = this.brief.getRawValue();
    if (!this.brief.valid || this.generating()) return;
    this.generating.set(true);
    this.genError.set(null);
    this.api
      .storyGenerate({
        topic: b.topic.trim(),
        audience: b.audience.trim() || null,
        platform: b.platform,
        tone: b.tone,
        objective: b.objective.trim() || null,
        callToAction: b.callToAction.trim() || null,
        link: b.link.trim() || null,
        includeEmojis: b.includeEmojis,
        slides: Number(b.slides),
        stickers: b.stickers,
        round: this.round(),
      })
      .subscribe({
        next: (r) => {
          this.generating.set(false);
          this.discardFresh();
          this.title.set(r.title);
          this.slides.set(r.slides);
          this.index.set(0);
          this.selectedId.set(null);
          this.source.set(r.source);
          this.isSample.set(false);
          this.writer.set({ source: r.source, label: r.label, notice: r.notice, warnings: r.warnings });
          this.history = [];
          this.canUndo.set(false);
          this.changedMarks.set(new Set());
          this.messages.set([]);
          this.panel.set('edit');
          this.editing.set(true);
          // Not saved yet, so leaving should ask first. The baseline stays blank on purpose.
          if (!this.id()) this.baseline.set('');
        },
        error: (e) => {
          this.generating.set(false);
          this.genError.set(errorMessage(e));
        },
      });
  }

  /** "Write it again": the same brief, a different story. */
  protected writeAgain(): void {
    if (!this.dirty()) {
      this.writeAgainNow();
      return;
    }
    this.toast
      .confirm('Writing it again replaces the slides you see now, including your edits. Continue?', 'Write again')
      .subscribe((yes) => { if (yes) this.writeAgainNow(); });
  }

  private writeAgainNow(): void {
    this.round.update((n) => n + 1);
    this.generate();
  }

  protected toInput(): StoryInput {
    const b = this.brief.getRawValue();
    return {
      title: this.title().trim() || 'Untitled story',
      platform: b.platform,
      topic: b.topic.trim() || null,
      audience: b.audience.trim() || null,
      tone: b.tone,
      objective: b.objective.trim() || null,
      source: this.source() === 'Seed' ? 'Manual' : this.source(),
      slides: this.slides(),
    };
  }

  protected async save(): Promise<void> {
    if (this.saving() || !this.slides().length) return;
    this.saving.set(true);
    this.saveError.set(null);
    this.saveLimit.set(false);
    this.notice.set(null);
    const id = this.id();
    const input = this.toInput();
    // A scheduled story goes up as pictures, so they are drawn again: what goes up is always what was saved last.
    if (this.stored()?.status === 'Scheduled' && JSON.stringify(this.stored()!.slides) !== JSON.stringify(input.slides)) {
      try {
        input.frames = await uploadFrames(input.slides, this.media, this.api);
      } catch {
        this.saving.set(false);
        this.saveError.set('The new pictures for this scheduled story couldn’t be uploaded, so nothing was saved. Please try again.');
        return;
      }
    }
    const request = id ? this.api.updateStory(id, input) : this.api.createStory(input);
    request.subscribe({
      next: (s) => {
        this.saving.set(false);
        this.fresh.clear();      // whatever pictures and videos are used now belong to the saved story
        if (id) {
          this.apply(s);
          this.notice.set('Story saved.');
        } else {
          this.baseline.set(this.snapshot());
          this.state.flash = 'Story saved.';
          void this.router.navigate(['/studio/story', s.id], { replaceUrl: true });
        }
      },
      error: (e) => {
        this.saving.set(false);
        this.saveLimit.set(isPlanLimit(e));
        this.saveError.set(errorMessage(e));
      },
    });
  }

  /** The story was published, scheduled or taken off the schedule. The slides themselves didn't change. */
  protected onPublishChange(s: Story): void {
    this.stored.set(s);
  }

  protected duplicate(): void {
    const id = this.id();
    if (!id || this.working()) return;
    this.working.set(true);
    this.saveError.set(null);
    this.api.duplicateStory(id).subscribe({
      next: (copy) => {
        this.working.set(false);
        this.baseline.set(this.snapshot());
        this.state.flash = 'Copy created. You are now editing the new story.';
        void this.router.navigate(['/studio/story', copy.id]);
      },
      error: (e) => {
        this.working.set(false);
        this.saveLimit.set(isPlanLimit(e));
        this.saveError.set(errorMessage(e));
      },
    });
  }

  protected remove(): void {
    const id = this.id();
    if (!id || this.working()) return;
    this.working.set(true);
    this.api.deleteStory(id).subscribe({
      next: () => {
        this.working.set(false);
        this.baseline.set(this.snapshot());
        this.state.flash = 'Story deleted.';
        void this.router.navigate(['/studio/story']);
      },
      error: (e) => {
        this.working.set(false);
        this.confirmDelete.set(false);
        this.saveError.set(errorMessage(e));
      },
    });
  }

  protected discard(): void {
    this.discardFresh();
    const id = this.id();
    if (id) this.load(id);
    else this.backToList();
  }

  /** Leaves the editor for "My stories". The page asks first if there are unsaved changes. */
  protected backToList(): void {
    this.baseline.set(this.snapshot());     // the guard below asks instead
    if (this.id()) void this.router.navigate(['/studio/story']);
    else {
      this.resetEditor();
      this.editing.set(false);
      this.loadList();
    }
  }

  /** Opens the editor on one blank slide, for people who would rather start by hand. */
  protected startBlank(): void {
    this.resetEditor();
    const slide = blankSlide('berry');
    slide.elements.push(newText('Your headline', 0.38));
    this.slides.set([slide]);
    this.source.set('Manual');
    this.editing.set(true);
    this.selectedId.set(slide.elements[0].id);
    this.baseline.set('');
  }

  protected newStory(): void {
    if (!this.dirty()) {
      this.newStoryNow();
      return;
    }
    this.toast
      .confirm('You have unsaved changes. Start a new story and discard them?', 'Discard and start new')
      .subscribe((yes) => { if (yes) this.newStoryNow(); });
  }

  private newStoryNow(): void {
    this.baseline.set(this.snapshot());
    if (this.id()) void this.router.navigate(['/studio/story']);
    else {
      this.resetEditor();
      this.editing.set(false);
    }
  }

  // ================================================================== slides and history

  /** Takes a snapshot so Undo can come back to it. */
  private remember(): void {
    this.history.push(this.slides());
    if (this.history.length > HISTORY_LIMIT) this.history.shift();
    this.canUndo.set(true);
  }

  private setSlides(next: StorySlide[], remember = true): void {
    if (remember) this.remember();
    this.slides.set(next);
    if (this.index() >= next.length) this.index.set(Math.max(0, next.length - 1));
    this.changedMarks.set(new Set());
  }

  protected undo(): void {
    const prev = this.history.pop();
    if (!prev) return;
    this.canUndo.set(this.history.length > 0);
    this.slides.set(prev);
    if (this.index() >= prev.length) this.index.set(Math.max(0, prev.length - 1));
    if (!prev.some((s) => s.elements.some((e) => e.id === this.selectedId()))) this.selectedId.set(null);
    this.changedMarks.set(new Set());
  }

  protected goTo(i: number): void {
    if (i === this.index()) return;
    this.index.set(i);
    this.selectedId.set(null);
    this.stickerMenu.set(false);
    this.mediaError.set(null);
  }

  protected addSlide(): void {
    if (!this.canAddSlide()) return;
    const theme = this.current()?.background.theme ?? 'berry';
    const slide = blankSlide(theme);
    slide.elements.push(newText('Your headline', 0.38));
    const next = [...this.slides()];
    next.splice(this.index() + 1, 0, slide);
    this.setSlides(next);
    this.index.set(this.index() + 1);
    this.selectedId.set(slide.elements[0].id);
  }

  protected duplicateSlide(): void {
    const cur = this.current();
    if (!cur || !this.canAddSlide()) return;
    const copy: StorySlide = {
      ...structuredClone(cur),
      id: newId('s'),
    };
    copy.elements = copy.elements.map((e) => ({ ...e, id: newId('e') }));
    const next = [...this.slides()];
    next.splice(this.index() + 1, 0, copy);
    this.setSlides(next);
    this.index.set(this.index() + 1);
    this.selectedId.set(null);
  }

  protected deleteSlide(): void {
    if (this.slides().length <= 1) return;
    const i = this.index();
    const next = this.slides().filter((_, n) => n !== i);
    this.setSlides(next);
    this.index.set(Math.min(i, next.length - 1));
    this.selectedId.set(null);
  }

  protected moveSlide(dir: -1 | 1): void {
    const i = this.index();
    const j = i + dir;
    if (j < 0 || j >= this.slides().length) return;
    const next = [...this.slides()];
    [next[i], next[j]] = [next[j], next[i]];
    this.setSlides(next);
    this.index.set(j);
  }

  // ================================================================== items on the slide

  private updateCurrent(fn: (s: StorySlide) => StorySlide): void {
    const i = this.index();
    this.slides.update((all) => all.map((s, n) => (n === i ? fn(s) : s)));
  }

  protected patchElement(id: string, patch: Partial<StoryElement>): void {
    this.updateCurrent((s) => ({ ...s, elements: s.elements.map((e) => (e.id === id ? { ...e, ...patch } : e)) }));
  }

  /** A drag, resize or nudge on the slide. The first change of a gesture is remembered so one Undo takes the whole move back. */
  protected onGesture(c: ElementChange): void {
    if (c.start) this.remember();
    this.patchElement(c.id, c.patch);
  }

  /** Typing in a field: remembered at most once per pause, so Undo steps back by phrases, not letters. */
  protected edit(id: string, patch: Partial<StoryElement>): void {
    const now = Date.now();
    if (now - this.lastTyping > 900) this.remember();
    this.lastTyping = now;
    this.patchElement(id, patch);
  }

  /** A choice made by a click (colour, alignment, style): always its own Undo step. */
  protected choose(id: string, patch: Partial<StoryElement>): void {
    this.remember();
    this.lastTyping = 0;
    this.patchElement(id, patch);
  }

  protected addText(): void {
    if (this.elementCount() >= STORY_LIMITS.elementsPerSlide || !this.current()) return;
    const e = newText('Your text', freeY(this.current()!.elements, 0.4));
    this.remember();
    this.updateCurrent((s) => ({ ...s, elements: [...s.elements, e] }));
    this.selectedId.set(e.id);
    this.stickerMenu.set(false);
  }

  protected addSticker(kind: StickerKind): void {
    if (!this.stickerAllowed() || !this.current()) return;
    const e = newSticker(kind, freeY(this.current()!.elements, 0.55));
    this.remember();
    this.updateCurrent((s) => ({ ...s, elements: [...s.elements, e] }));
    this.selectedId.set(e.id);
    this.stickerMenu.set(false);
    this.panel.set('edit');
  }

  protected stickerAllowed(): boolean {
    return this.stickerCount() < STORY_LIMITS.stickersPerSlide && this.elementCount() < STORY_LIMITS.elementsPerSlide;
  }

  protected removeElement(id: string): void {
    this.remember();
    this.updateCurrent((s) => ({ ...s, elements: s.elements.filter((e) => e.id !== id) }));
    if (this.selectedId() === id) this.selectedId.set(null);
  }

  protected setOption(e: StoryElement, i: number, value: string): void {
    const options = [...(e.options ?? [])];
    options[i] = value;
    this.edit(e.id, { options });
  }

  protected addOption(e: StoryElement): void {
    const options = [...(e.options ?? [])];
    if (options.length >= 4) return;
    options.push(`Answer ${String.fromCharCode(65 + options.length)}`);
    this.choose(e.id, { options });
  }

  protected removeOption(e: StoryElement, i: number): void {
    const options = [...(e.options ?? [])];
    if (options.length <= 2) return;
    options.splice(i, 1);
    let correct = e.correctIndex ?? 0;
    if (i < correct) correct--;
    else if (i === correct) correct = 0;
    this.choose(e.id, { options, correctIndex: Math.min(correct, options.length - 1) });
  }

  protected linkProblem(e: StoryElement): string | null {
    const url = (e.url ?? '').trim();
    if (!url) return 'Enter the web address this button opens.';
    try {
      const u = new URL(url);
      if ((u.protocol !== 'http:' && u.protocol !== 'https:') || !u.hostname || /\s/.test(url) || u.username) return 'Use an address that starts with http:// or https://.';
    } catch {
      return 'Use an address that starts with http:// or https://.';
    }
    return null;
  }

  /** Reasons the story can't be saved yet, shown above the Save button. */
  protected readonly problems = computed(() => {
    const out: string[] = [];
    this.slides().forEach((s, i) => {
      for (const e of s.elements) {
        if (e.type === 'sticker' && e.kind === 'link' && this.linkProblem(e)) out.push(`Slide ${i + 1}: the link needs a web address starting with http:// or https://.`);
        if (e.type === 'sticker' && e.kind === 'poll' && (e.options ?? []).filter((o) => o.trim()).length !== 2) out.push(`Slide ${i + 1}: a poll needs two answers.`);
        if (e.type === 'sticker' && e.kind === 'quiz' && (e.options ?? []).filter((o) => o.trim()).length < 2) out.push(`Slide ${i + 1}: a quiz needs at least two answers.`);
        if (e.type === 'sticker' && e.kind !== 'link' && e.kind !== 'question' && !(e.question ?? '').trim()) out.push(`Slide ${i + 1}: a sticker needs a question.`);
      }
    });
    return [...new Set(out)];
  });

  protected pct(v: number | null | undefined, digits = 0): string {
    return ((v ?? 0) * 100).toFixed(digits);
  }

  protected num(event: Event): number {
    return Number((event.target as HTMLInputElement).value);
  }

  protected str(event: Event): string {
    return (event.target as HTMLInputElement).value;
  }

  protected x(e: StoryElement, v: number): void {
    this.edit(e.id, { x: clamp(v / 100, 0, 1 - e.w) });
  }

  protected y(e: StoryElement, v: number): void {
    this.edit(e.id, { y: clamp(v / 100, 0, 0.98) });
  }

  protected w(e: StoryElement, v: number): void {
    this.edit(e.id, { w: clamp(v / 100, 0.1, 1 - e.x) });
  }

  protected readonly bgTabs: { v: StoryBackgroundType; l: string }[] = [
    { v: 'gradient', l: 'Gradient' }, { v: 'color', l: 'Colour' }, { v: 'image', l: 'Picture' }, { v: 'video', l: 'Video' },
  ];
  protected readonly aligns: ('left' | 'center' | 'right')[] = ['left', 'center', 'right'];

  protected textStyles: { value: StoryTextStyle; label: string }[] = [
    { value: 'plain', label: 'Plain' },
    { value: 'highlight', label: 'Highlight' },
    { value: 'outline', label: 'Outline' },
    { value: 'shadow', label: 'Shadow' },
  ];

  // ================================================================== background

  protected patchBackground(patch: Partial<StorySlide['background']>, remember = true): void {
    if (remember) this.remember();
    this.updateCurrent((s) => ({ ...s, background: { ...s.background, ...patch } }));
  }

  protected applyTheme(name: string): void {
    const t = this.themes.find((x) => x.name === name);
    if (!t) return;
    this.remember();
    this.updateCurrent((s) => ({ ...s, background: { ...s.background, ...themeBackground(name), mediaName: null, posterName: null, dim: 0 } }));
    this.dropFreshMedia(this.current()?.background);
  }

  protected setBgTab(tab: StoryBackgroundType): void {
    const bg = this.current()?.background;
    if (!bg) return;
    if (tab === 'color' || tab === 'gradient') {
      this.patchBackground({ type: tab });
    } else if (bg.mediaName && ((tab === 'image') === (bg.type === 'image'))) {
      this.bgTab.set(tab);
    } else {
      this.bgTab.set(tab);       // shows the upload box; the slide keeps its look until a file is chosen
    }
  }

  protected hasMediaFor(tab: StoryBackgroundType): boolean {
    const bg = this.current()?.background;
    return !!bg && bg.type === tab && !!bg.mediaName;
  }

  protected chooseBackgroundPicture(input: HTMLInputElement): void {
    const file = input.files?.[0];
    input.value = '';
    if (!file) return;
    this.mediaError.set(null);
    if (!IMAGE_TYPES.includes(file.type)) return void this.mediaError.set('Choose a JPEG, PNG or WebP picture.');
    if (file.size > MAX_IMAGE_BYTES) return void this.mediaError.set(`That picture is ${(file.size / 1_048_576).toFixed(1)} MB. The limit is 8 MB.`);
    this.mediaBusy.set(true);
    this.api.uploadImage(file).subscribe({
      next: (m) => {
        this.mediaBusy.set(false);
        this.dropFreshMedia(this.current()?.background);
        this.fresh.add(m.name);
        this.patchBackground({ type: 'image', mediaName: m.name, posterName: null, dim: Math.max(this.current()?.background.dim ?? 0, 0.25) });
      },
      error: (e) => {
        this.mediaBusy.set(false);
        this.mediaError.set(errorMessage(e));
      },
    });
  }

  protected chooseBackgroundVideo(input: HTMLInputElement): void {
    const file = input.files?.[0];
    input.value = '';
    if (!file) return;
    this.mediaError.set(null);
    if (!/\.(mp4|mov)$/i.test(file.name) || !['video/mp4', 'video/quicktime', ''].includes(file.type)) {
      return void this.mediaError.set('Choose an MP4 or MOV video.');
    }
    const max = this.plans.maxVideoMb();
    if (file.size > max * 1_048_576) {
      const next = this.plans.nextPlan();
      return void this.mediaError.set(
        `That video is ${(file.size / 1_048_576).toFixed(1)} MB. Your ${this.plans.current()?.name ?? ''} plan allows up to ${max} MB.${next ? ` ${next.name} allows ${next.limits.maxVideoMb} MB.` : ''}`,
      );
    }
    this.mediaBusy.set(true);
    this.api.uploadVideo(file).subscribe({
      next: (m) => {
        this.dropFreshMedia(this.current()?.background);
        this.fresh.add(m.name);
        this.patchBackground({ type: 'video', mediaName: m.name, posterName: null, dim: Math.max(this.current()?.background.dim ?? 0, 0.25) });
        const slideId = this.current()?.id;
        // A still picture from the first moments, so thumbnails and the slide have something to show.
        const url = URL.createObjectURL(file);
        frameAt(url, Math.min(0.5, (m.durationSeconds ?? 1) / 2))
          .then((blob) => new Promise<string>((resolve, reject) => {
            const jpeg = asJpegFile(blob, file.name);
            this.api.uploadImage(jpeg).subscribe({ next: (p) => resolve(p.name), error: (e) => reject(e) });
          }))
          .then((poster) => {
            this.fresh.add(poster);
            this.slides.update((all) => all.map((s) => (s.id === slideId && s.background.mediaName === m.name ? { ...s, background: { ...s.background, posterName: poster } } : s)));
          })
          .catch(() => undefined)      // a missing still picture is fine: the slide shows a play badge instead
          .finally(() => {
            URL.revokeObjectURL(url);
            this.mediaBusy.set(false);
          });
        for (const w of m.warnings ?? []) this.mediaError.set(w);
      },
      error: (e) => {
        this.mediaBusy.set(false);
        this.mediaError.set(errorMessage(e));
      },
    });
  }

  protected removeBackgroundMedia(): void {
    const bg = this.current()?.background;
    if (!bg) return;
    this.dropFreshMedia(bg);
    this.remember();
    this.updateCurrent((s) => ({ ...s, background: { ...s.background, type: 'gradient', mediaName: null, posterName: null, dim: 0 } }));
    this.bgTab.set('gradient');
  }

  /** Deletes pictures and videos from the server if they were uploaded in this edit and so nothing saved uses them. */
  private dropFreshMedia(bg: StorySlide['background'] | undefined): void {
    for (const name of [bg?.mediaName, bg?.posterName]) {
      if (name && this.fresh.delete(name)) {
        // The names may still be in the undo history, so they are only released from the browser's cache, and the server
        // refuses (409) if a saved story still uses one. Unused uploads are cleaned up later anyway.
        this.media.forget(name);
        this.api.deleteImage(name).subscribe({ error: () => undefined });
      }
    }
  }

  private discardFresh(): void {
    for (const name of [...this.fresh]) {
      this.fresh.delete(name);
      this.media.forget(name);
      this.api.deleteImage(name).subscribe({ error: () => undefined });
    }
  }

  // ================================================================== AI chat

  protected ask(text?: string): void {
    const instruction = (text ?? this.chatInput.value).trim();
    if (!instruction || this.thinking() || !this.slides().length) return;
    const b = this.brief.getRawValue();
    this.messages.update((m) => [...m, { who: 'you', text: instruction }]);
    this.chatInput.setValue('');
    this.thinking.set(true);
    this.api
      .storyRefine({
        instruction,
        scope: this.scope(),
        slideIndex: this.scope() === 'slide' ? this.index() : null,
        slides: this.slides(),
        topic: b.topic.trim() || this.title() || null,
        audience: b.audience.trim() || null,
        platform: b.platform,
        tone: b.tone,
        objective: b.objective.trim() || null,
        callToAction: b.callToAction.trim() || null,
        link: b.link.trim() || null,
        includeEmojis: b.includeEmojis,
      })
      .subscribe({
        next: (r) => {
          this.thinking.set(false);
          if (JSON.stringify(r.slides) !== JSON.stringify(this.slides())) {
            this.remember();
            this.slides.set(r.slides);
            if (this.index() >= r.slides.length) this.index.set(r.slides.length - 1);
            if (!r.slides.some((s) => s.elements.some((e) => e.id === this.selectedId()))) this.selectedId.set(null);
            this.changedMarks.set(new Set(r.changedSlides.map((i) => r.slides[i]?.id).filter((x): x is string => !!x)));
          } else {
            this.changedMarks.set(new Set());
          }
          if (r.suggestedTitle && !this.title().trim()) this.title.set(r.suggestedTitle);
          this.messages.update((m) => [...m, { who: 'ai', text: r.reply, label: r.label, source: r.source, notice: r.notice }]);
        },
        error: (e) => {
          this.thinking.set(false);
          this.messages.update((m) => [...m, { who: 'ai', text: errorMessage(e), failed: true }]);
        },
      });
  }

  protected chatKey(event: KeyboardEvent): void {
    if (event.key === 'Enter' && !event.shiftKey) {
      event.preventDefault();
      this.ask();
    }
  }
}
