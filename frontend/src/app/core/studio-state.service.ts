import { Injectable, inject, signal } from '@angular/core';
import { NonNullableFormBuilder, Validators } from '@angular/forms';
import { ContentSource, SocialPlatform, StudioResult, Tone } from './models';

const URL_PATTERN = /^https?:\/\/\S+$/i;

/** An idea on its way from the studio to the composer. It is used once, then cleared. */
export interface ComposerSeed {
  platform: SocialPlatform;
  campaignId: string | null;
  hook: string | null;
  caption: string;
  callToAction: string | null;
  hashtags: string[];
  altText: string | null;
  imageIdea: string | null;
  source: ContentSource;
}

/**
 * Keeps the studio's brief and ideas alive while someone opens the composer and comes back, so nothing they
 * typed is lost. It forgets everything on sign-out.
 */
@Injectable({ providedIn: 'root' })
export class StudioStateService {
  private readonly fb = inject(NonNullableFormBuilder);

  readonly brief = this.fb.group({
    topic: ['', [Validators.required, Validators.minLength(3), Validators.maxLength(300)]],
    audience: ['', [Validators.required, Validators.minLength(3), Validators.maxLength(200)]],
    platform: this.fb.control<SocialPlatform>('Instagram'),
    tone: this.fb.control<Tone>('friendly'),
    objective: ['', Validators.maxLength(1000)],
    callToAction: ['', Validators.maxLength(120)],
    link: ['', [Validators.maxLength(500), Validators.pattern(URL_PATTERN)]],
    includeEmojis: [true],
    count: [3],
  });

  readonly campaignId = signal<string | null>(null);
  readonly result = signal<StudioResult | null>(null);
  /** The set of ideas shown before the last rewrite, so "Back" can restore it. */
  readonly previousResult = signal<StudioResult | null>(null);
  readonly rewriteOf = signal<string | null>(null);
  readonly round = signal(0);
  /** Ideas already saved as drafts: idea text (with platform) to post id. */
  readonly savedIds = signal<Record<string, string>>({});
  /** Fingerprint of the brief behind the current ideas. The same brief again asks for a fresh set. */
  briefKey = '';

  /** Set by "Edit in composer" and read once by the composer. */
  seed: ComposerSeed | null = null;

  /** Set when the brief was filled in from a Growth Advisor suggestion, so the studio can say where it came from. */
  readonly prefilledFrom = signal<string | null>(null);

  /**
   * Starts a fresh brief from a Growth Advisor suggestion: the topic, platform and objective come from the advice and
   * everything generated before is cleared. The audience is only filled in when it is empty.
   */
  prefillFromAdvice(advice: { platform: SocialPlatform | null; topic: string; objective: string | null }): void {
    const c = this.brief.controls;
    c.topic.setValue(advice.topic.slice(0, 300));
    if (advice.platform) c.platform.setValue(advice.platform);
    c.objective.setValue((advice.objective ?? '').slice(0, 1000));
    if (!c.audience.value.trim()) c.audience.setValue('Our existing followers');
    this.campaignId.set(null);
    this.result.set(null);
    this.previousResult.set(null);
    this.rewriteOf.set(null);
    this.round.set(0);
    this.savedIds.set({});
    this.briefKey = '';
    this.seed = null;
    this.prefilledFrom.set('Growth Advisor');
  }

  /** A short message for the next composer page to show once, for example after a new post is saved. */
  flash: string | null = null;

  reset(): void {
    this.brief.reset({ platform: 'Instagram', tone: 'friendly', includeEmojis: true, count: 3 });
    this.campaignId.set(null);
    this.result.set(null);
    this.previousResult.set(null);
    this.rewriteOf.set(null);
    this.round.set(0);
    this.savedIds.set({});
    this.briefKey = '';
    this.seed = null;
    this.flash = null;
    this.prefilledFrom.set(null);
  }
}
