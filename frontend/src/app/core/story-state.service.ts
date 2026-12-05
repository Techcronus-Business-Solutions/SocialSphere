import { Injectable, inject } from '@angular/core';
import { NonNullableFormBuilder, Validators } from '@angular/forms';
import { SocialPlatform, Tone } from './models';

const URL_PATTERN = /^https?:\/\/\S+$/i;

/**
 * The Story maker's brief, kept while someone opens a saved story and comes back (and carried over when a new story is
 * saved and its page changes address). The AI chat uses it too, for the link and call to action. Forgotten on sign-out.
 */
@Injectable({ providedIn: 'root' })
export class StoryStateService {
  private readonly fb = inject(NonNullableFormBuilder);

  readonly brief = this.fb.group({
    topic: ['', [Validators.required, Validators.minLength(3), Validators.maxLength(300)]],
    audience: ['', Validators.maxLength(200)],
    platform: this.fb.control<SocialPlatform>('Instagram'),
    tone: this.fb.control<Tone>('friendly'),
    objective: ['', Validators.maxLength(1000)],
    callToAction: ['', Validators.maxLength(120)],
    link: ['', [Validators.maxLength(500), Validators.pattern(URL_PATTERN)]],
    includeEmojis: [true],
    slides: [4],
    stickers: [true],
  });

  /** A short message for the next story page to show once, for example after a new story is saved. */
  flash: string | null = null;

  reset(): void {
    this.brief.reset({ platform: 'Instagram', tone: 'friendly', includeEmojis: true, slides: 4, stickers: true });
    this.flash = null;
  }
}
