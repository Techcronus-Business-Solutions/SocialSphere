import { Component, DestroyRef, computed, effect, inject, input, linkedSignal, output, signal, untracked } from '@angular/core';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { firstValueFrom } from 'rxjs';
import { AccountStateService } from '../../core/account-state.service';
import { ApiService, errorMessage } from '../../core/api.service';
import { AuthService } from '../../core/auth.service';
import { LiveOutcomeService, Target, sameTimeConfirmed, wordsOf } from '../../core/live-outcome.service';
import { MediaService } from '../../core/media.service';
import { PLATFORMS, PublishProgress, PublishResult, ScheduleInput, SocialPlatform, Story, StorySlide } from '../../core/models';
import { progressText } from '../../core/publish-progress';
import { TEXT_OVER_VIDEO, leftOut, renderSlide } from '../../core/story-render';
import { formatInZone, safeZone, ymdInZone } from '../../core/time';
import { ToastService } from '../../core/toast.service';
import { asJpegFile } from '../../core/video-frame';
import { GoesLiveComponent } from '../../shared/goes-live.component';
import { MediaImageComponent } from '../../shared/media-image.component';
import { ScheduleFormComponent, ScheduleValue } from '../../shared/schedule-form.component';

interface Frame {
  /** The drawn slide; null for a video slide, whose own file goes up. */
  blob: Blob | null;
  url: string | null;
  poster: string | null;
}

/** Draws every slide of a story and uploads the pictures. Returns one file name per slide, in order. */
export async function uploadFrames(slides: StorySlide[], media: MediaService, api: ApiService, step?: (n: number) => void): Promise<string[]> {
  const names: string[] = [];
  for (const [i, s] of slides.entries()) {
    step?.(i + 1);
    const blob = await renderSlide(s, media);
    names.push(blob ? (await firstValueFrom(api.uploadImage(asJpegFile(blob, `slide-${i + 1}`)))).name : s.background.mediaName!);
  }
  return names;
}

/**
 * Publishing a story: choose the channels, see exactly what goes up, then send it now or at a time. What can't go with it
 * (interactive stickers, text over a video) is said before anything is sent. If a slide fails, the rest can be sent later.
 */
@Component({
  selector: 'app-story-publish',
  imports: [MatIconModule, MatProgressBarModule, ScheduleFormComponent, MediaImageComponent, GoesLiveComponent],
  template: `
    @let s = story();
    <div class="stack">
      @if (!s) {
        <p class="muted small">Save the story first. Then you can publish it from here, or choose when it goes up.</p>
      } @else if (dirty()) {
        <p class="muted small">Save your changes first, then publish.</p>
      } @else {
        @if (s.status === 'Published' && !results().length) {
          <div class="alert ok"><strong>This story went up {{ when(s.publishedAtUtc) }}</strong><span>on {{ s.channels.join(' and ') }}. Stories disappear after 24 hours. You can publish it again.</span></div>
        }
        @for (r of results(); track r.platform) {
          <div class="alert" [class.ok]="r.success && !r.simulated" [class.info]="r.success && r.simulated" [class.warn]="!r.success && r.unsure" [class.bad]="!r.success && !r.unsure" role="status">
            <strong>{{ r.success ? (r.simulated ? 'Practice done for ' + r.platform + '. Nothing was posted.' : 'Your story is on ' + r.platform) : 'Not finished on ' + r.platform }}</strong>
            <span>{{ r.message }}</span>
            @for (why of r.reasons; track why) { <span class="small">{{ why }}</span> }
          </div>
        }
        @if (partly() && !sending()) {
          <div class="alert warn"><span>{{ sent() }} of {{ total() }} slides are up. Send the rest within a few hours, so people see them together.</span><div class="row"><button type="button" class="primary" (click)="send(true)" [disabled]="busy()">Send the rest</button></div></div>
        }

        @if (sending()) {
          <div class="going" role="status"><strong>{{ progress() ? text(progress()!) : 'Publishing your story…' }}</strong><mat-progress-bar mode="indeterminate" /><span class="small muted">You can leave this page; it carries on.</span></div>
        } @else if (s.status === 'Scheduled') {
          <div class="alert ok"><strong>Scheduled for {{ when(s.scheduledAtUtc, s.scheduledTimeZone) }}</strong><span>on {{ s.channels.join(' and ') }}. If you change the story, save it and the new version is used.</span></div>
          <app-goes-live [targets]="scheduledFor()" [confirmed]="s.liveConfirmed" what="story" [offer]="true" [busy]="busy()" (confirm)="confirmLive()" />
          <div class="row"><button type="button" (click)="unschedule()" [disabled]="busy()"><mat-icon aria-hidden="true">event_busy</mat-icon>Take it off the schedule</button></div>
        } @else {
          <fieldset>
            <legend>Where should it go?</legend>
            @for (p of platforms; track p) {
              <label class="check"><input type="checkbox" [checked]="channels().includes(p)" [disabled]="busy()" (change)="toggle(p, $any($event.target).checked)" /><span class="platform-dot" [class]="p" aria-hidden="true">{{ p[0] }}</span>{{ p }} <span class="badge plain" [class.ok]="live(p)" [class.demo]="!live(p)">{{ live(p) ? 'Live' : 'Practice' }}</span></label>
            }
          </fieldset>

          @if (notes().length) {
            <div class="alert info small"><strong>What isn’t part of it</strong><ul>@for (n of notes(); track n) { <li>{{ n }}</li> }</ul>@for (w of reasonsLeftOut(); track w) { <span>{{ w }}</span> }</div>
          }

          @if (outcome().asks && step() !== 'later') {
            <label class="check"><input type="checkbox" [checked]="confirmed()" (change)="confirmed.set($any($event.target).checked)" /><span>I’ve read this story and want it posted <strong>live</strong>. It came from our sample writer, so without this it is practice only.</span></label>
          }

          @if (step() === null) {
            <div class="row">
              <button type="button" class="primary" (click)="prepare('now')" [disabled]="busy() || !channels().length"><mat-icon aria-hidden="true">send</mat-icon>{{ busy() ? working() : 'Publish now…' }}</button>
              <button type="button" (click)="prepare('later')" [disabled]="busy() || !channels().length"><mat-icon aria-hidden="true">schedule</mat-icon>Schedule…</button>
            </div>
          } @else {
            <div class="preview">
              <span class="small muted">This is exactly what goes up:</span>
              <div class="frames">
                @for (f of frames(); track $index) {
                  <span class="frame">@if (f.url) { <img [src]="f.url" [alt]="'Slide ' + ($index + 1)" /> } @else if (f.poster) { <app-media-image [name]="f.poster" [alt]="'Slide ' + ($index + 1) + ', a video'" /> }@if (!f.blob) { <mat-icon aria-hidden="true">play_arrow</mat-icon> }<i>{{ $index + 1 }}</i></span>
                }
              </div>
            </div>
            @if (step() === 'now') {
              @if (outcome().names; as names) {
                <div class="alert warn"><strong>This goes up on {{ names }} right now.</strong><span>It stays there for 24 hours.</span></div>
              }
              @if (outcome().practice; as why) {
                <div class="alert info"><strong>{{ why.title }}</strong><span>{{ why.text }}{{ outcome().waiting ? ' Tick the box above to post it for real.' : '' }}</span></div>
              }
              <div class="row"><button type="button" class="primary" (click)="send(false)" [disabled]="busy()">{{ busy() ? working() : goesLive() ? 'Yes, publish it' : 'Publish (practice)' }}</button><button type="button" (click)="cancel()" [disabled]="busy()">Cancel</button></div>
            } @else {
              <app-schedule-form [platform]="channels()[0] ?? null" [targets]="goesTo()" what="story" [(confirmed)]="confirmed" [initial]="start()" [busy]="busy()" [cancellable]="true" submitLabel="Schedule story" (submitted)="schedule($event)" (cancelled)="cancel()" />
            }
          }
        }
      }
    </div>
  `,
  styles: `
    fieldset { border: none; margin: 0; padding: 0; display: grid; gap: 8px; }
    legend { font-weight: 600; font-size: 0.88rem; margin-bottom: 8px; padding: 0; }
    .check { cursor: pointer; }
    .check input { width: 17px; height: 17px; flex: none; accent-color: var(--primary); }
    .check .platform-dot { width: 20px; height: 20px; }
    .going { display: grid; gap: 10px; padding: 14px; border: 1px solid #dccbfb; border-radius: 10px; background: #faf6ff; }
    .preview { display: grid; gap: 8px; }
    .frames { display: flex; gap: 8px; overflow-x: auto; padding-bottom: 4px; }
    .frame { position: relative; width: 86px; aspect-ratio: 9 / 16; border-radius: 8px; overflow: hidden; flex: none; background: #222; }
    .frame img { width: 100%; height: 100%; object-fit: cover; display: block; }
    .frame mat-icon { position: absolute; inset: 0; margin: auto; color: #fff; font-size: 28px; width: 28px; height: 28px; }
    .frame i { position: absolute; left: 5px; top: 5px; background: rgba(20, 10, 45, 0.7); color: #fff; font-style: normal; font-size: 0.68rem; padding: 1px 6px; border-radius: 8px; }
    .alert ul { margin: 2px 0; }
    mat-icon { font-size: 18px; width: 18px; height: 18px; }
  `,
})
export class StoryPublishComponent {
  private readonly api = inject(ApiService);
  private readonly media = inject(MediaService);
  private readonly accounts = inject(AccountStateService);
  private readonly auth = inject(AuthService);
  private readonly outcomes = inject(LiveOutcomeService);
  private readonly toast = inject(ToastService);

  /** The story as it was last saved, or null before that. */
  readonly story = input.required<Story | null>();
  readonly dirty = input(false);
  readonly changed = output<Story>();

  protected readonly platforms = PLATFORMS;
  protected readonly channels = linkedSignal<{ id?: string; from: SocialPlatform[] }, SocialPlatform[]>({
    source: () => { const s = this.story(); return { id: s?.id, from: s ? (s.channels.length ? s.channels : [s.platform]) : [] }; },
    computation: (now, before) => (before && before.source.id === now.id ? before.value : now.from),
  });
  protected readonly step = signal<'now' | 'later' | null>(null);
  protected readonly busy = signal(false);
  protected readonly working = signal('');
  /** "I've read this story and want it posted live", for a story from the sample writer. Starts with what was said before. */
  protected readonly confirmed = linkedSignal(() => this.story()?.liveConfirmed ?? false);
  protected readonly frames = signal<Frame[]>([]);
  protected readonly progress = signal<PublishProgress | null>(null);
  protected readonly results = signal<PublishResult[]>([]);
  private timer: ReturnType<typeof setTimeout> | null = null;

  protected readonly sending = computed(() => this.story()?.status === 'Publishing');
  private readonly on = (channels: SocialPlatform[]): Target[] => { const s = this.story(); return s ? channels.map((platform) => ({ platform, words: wordsOf(s) })) : []; };
  /** Where it goes with the channels ticked now, and where it was scheduled to go. */
  protected readonly goesTo = computed(() => this.on(this.channels()));
  protected readonly scheduledFor = computed(() => this.on(this.story()?.channels ?? []));
  protected readonly outcome = computed(() => this.outcomes.of(this.goesTo(), this.confirmed(), 'story'));
  protected readonly goesLive = computed(() => this.outcome().live.length > 0);
  protected readonly notes = computed(() => (this.story()?.slides ?? []).flatMap((s, i) => { const l = leftOut(s); return l.length ? [`Slide ${i + 1}: ${l.join(', and ')}.`] : []; }));
  protected readonly reasonsLeftOut = computed(() => {
    const slides = this.story()?.slides ?? [];
    const out: string[] = [];
    if (slides.some((s) => s.elements.some((e) => e.type === 'sticker'))) out.push('Facebook and Instagram don’t let any app add stickers people can tap. Add those in the Instagram app.');
    if (slides.some((s) => leftOut(s).includes(TEXT_OVER_VIDEO))) out.push('A video goes up as it is, without the words you put on it. To keep them, use a picture as the background.');
    return out;
  });
  protected readonly sent = computed(() => (this.story()?.sends ?? []).filter((x) => x.sent).length);
  protected readonly total = computed(() => (this.story()?.slides.length ?? 0) * (this.story()?.channels.length ?? 0));
  /** Some slides went up and some didn't. */
  protected readonly partly = computed(() => this.story()?.status === 'Draft' && this.sent() > 0 && this.sent() < this.total());
  protected readonly start = computed<ScheduleValue>(() => {
    const zone = safeZone(this.auth.user()?.timeZone);
    return { date: ymdInZone(new Date(Date.now() + 24 * 3600 * 1000), zone), time: '18:00', zone };
  });

  constructor() {
    inject(DestroyRef).onDestroy(() => { if (this.timer) clearTimeout(this.timer); this.release(); });
    // A story that is being sent (from another tab, or by the scheduler) shows how it is getting on.
    effect(() => { if (this.sending()) untracked(() => this.poll(300)); });
    // Another story was opened, or this one was changed.
    effect(() => { this.story()?.id; this.dirty(); untracked(() => { if (!this.busy()) this.cancel(); }); });
  }

  protected live(p: SocialPlatform): boolean { return this.accounts.isLive(p); }
  protected text(p: PublishProgress): string { return progressText(p, ''); }

  protected when(iso: string | null, zone?: string | null): string {
    if (!iso) return '';
    const w = formatInZone(iso, zone ?? this.auth.user()?.timeZone);
    return `${w.day} at ${w.time}`.replace(/^(Today|Tomorrow|Yesterday)/, (d) => d.toLowerCase());
  }

  protected toggle(p: SocialPlatform, on: boolean): void {
    this.channels.update((l) => PLATFORMS.filter((x) => (x === p ? on : l.includes(x))));
  }

  /** Draws the slides so the person sees exactly what goes up before saying yes. */
  protected async prepare(step: 'now' | 'later'): Promise<void> {
    const s = this.story();
    if (!s || this.busy()) return;
    this.busy.set(true);
    this.results.set([]);
    try {
      this.release();
      const out: Frame[] = [];
      for (const [i, slide] of s.slides.entries()) {
        this.working.set(`Drawing slide ${i + 1} of ${s.slides.length}…`);
        const blob = await renderSlide(slide, this.media);
        out.push({ blob, url: blob ? URL.createObjectURL(blob) : null, poster: slide.background.posterName ?? null });
      }
      this.frames.set(out);
      this.step.set(step);
    } catch (e) {
      this.toast.show((e as Error).message || 'The slides couldn’t be drawn. Please try again.', 'error');
    } finally {
      this.busy.set(false);
    }
  }

  private async upload(): Promise<string[]> {
    const s = this.story()!;
    const drawn = this.frames();
    if (drawn.length !== s.slides.length) return uploadFrames(s.slides, this.media, this.api, (n) => this.working.set(`Uploading slide ${n} of ${s.slides.length}…`));
    const names: string[] = [];
    for (const [i, f] of drawn.entries()) {
      this.working.set(`Uploading slide ${i + 1} of ${drawn.length}…`);
      names.push(f.blob ? (await firstValueFrom(this.api.uploadImage(asJpegFile(f.blob, `slide-${i + 1}`)))).name : s.slides[i].background.mediaName!);
    }
    return names;
  }

  protected async send(onlyMissing: boolean): Promise<void> {
    const s = this.story();
    if (!s || this.busy()) return;
    this.busy.set(true);
    this.working.set('Uploading…');
    try {
      const frames = await this.upload();
      const r = await firstValueFrom(this.api.publishStory(s.id, { channels: onlyMissing ? s.channels : this.channels(), frames, confirmDemoText: this.confirmed(), onlyMissing }));
      this.results.set([]);
      this.progress.set(r.progress);
      this.changed.emit(r.story);
      this.cancel();
    } catch (e) {
      this.toast.show(errorMessage(e), 'error');
    } finally {
      this.busy.set(false);
    }
  }

  private poll(after = 1200): void {
    if (this.timer) return;
    this.timer = setTimeout(() => {
      this.timer = null;
      const id = this.story()?.id;
      if (!id) return;
      this.api.storyProgress(id).subscribe({
        next: (r) => {
          if (this.story()?.id !== id) return;
          this.progress.set(r.progress);
          if (r.story.status === 'Publishing') return this.poll();
          this.results.set(r.results.filter((x) => r.story.channels.includes(x.platform)));
          this.changed.emit(r.story);
        },
        error: () => this.poll(4000),
      });
    }, after);
  }

  protected async schedule(value: ScheduleInput): Promise<void> {
    const s = this.story();
    if (!s || this.busy()) return;
    this.busy.set(true);
    try {
      const now = await firstValueFrom(this.api.scheduleStory(s.id, { channels: this.channels(), frames: await this.upload(), ...value }));
      this.scheduled(now);
    } catch (e) {
      this.toast.show(errorMessage(e), 'error');
    } finally {
      this.busy.set(false);
    }
  }

  /** "I've read it, post it live" on a story that is already scheduled: the same time and channels, now for real. */
  protected async confirmLive(): Promise<void> {
    const s = this.story();
    if (!s || this.busy()) return;
    this.busy.set(true);
    try {
      this.scheduled(await firstValueFrom(this.api.scheduleStory(s.id, { channels: s.channels, frames: await this.upload(), ...sameTimeConfirmed(s) })));
    } catch (e) {
      this.toast.show(errorMessage(e), 'error');
    } finally {
      this.busy.set(false);
    }
  }

  private scheduled(now: Story): void {
    this.changed.emit(now);
    this.cancel();
    const at = this.when(now.scheduledAtUtc, now.scheduledTimeZone);
    const live = this.outcomes.of(this.on(now.channels), now.liveConfirmed, 'story').live.length > 0;
    this.toast.show(live ? `Your story goes up ${at}.` : `Scheduled for ${at}. Practice only: nothing will be posted.`, 'success');
  }

  protected unschedule(): void {
    const s = this.story();
    if (!s || this.busy()) return;
    this.busy.set(true);
    this.api.unscheduleStory(s.id).subscribe({
      next: (now) => { this.busy.set(false); this.changed.emit(now); this.toast.show('Taken off the schedule. It is a draft again.', 'success'); },
      error: (e) => { this.busy.set(false); this.toast.show(errorMessage(e), 'error'); },
    });
  }

  protected cancel(): void {
    this.step.set(null);
    this.release();
  }

  private release(): void {
    for (const f of this.frames()) if (f.url) URL.revokeObjectURL(f.url);
    this.frames.set([]);
  }
}
