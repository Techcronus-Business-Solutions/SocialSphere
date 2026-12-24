import { Component, DestroyRef, computed, effect, inject, input, linkedSignal, output, signal, untracked } from '@angular/core';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { AccountStateService } from '../core/account-state.service';
import { ApiService, errorMessage } from '../core/api.service';
import { LiveOutcomeService, Target, saidBefore, wordsOf } from '../core/live-outcome.service';
import { Post, PostPublishResult, PublishProgress, PublishResult, SocialPlatform } from '../core/models';
import { progressText } from '../core/publish-progress';
import { ToastService } from '../core/toast.service';

/** One channel's part of a publish. */
interface Run {
  platform: SocialPlatform;
  postId: string;
  progress: PublishProgress | null;
  result: PublishResult | null;
  error: string | null;
}

/**
 * "Publish now" for a saved post, on one channel or on both at once, with a confirmation that says plainly what goes to a real
 * account and what is only practice. A video takes a while, so its progress is shown; it goes on when the page is closed. The
 * server makes the real decision (connected account, plan, sample text); this panel repeats the same rules so nobody is surprised.
 */
@Component({
  selector: 'app-publish-panel',
  imports: [MatIconModule, MatProgressBarModule],
  template: `
    <div class="stack">
      @for (r of runs(); track r.platform) {
        @if (r.result; as res) {
          @if (res.success) {
            <div class="alert" [class.ok]="!res.simulated" [class.info]="res.simulated" role="status">
              <strong>{{ res.simulated ? 'Practice publish done for ' + r.platform + '. Nothing was posted.' : 'Published on ' + r.platform }}</strong>
              <span>{{ res.message }}</span>
              @for (why of res.reasons; track why) { <span class="small">{{ why }}</span> }
              @if (res.permalinkHint) { <a [href]="res.permalinkHint" target="_blank" rel="noopener noreferrer">View the post on {{ r.platform }}</a> }
            </div>
          } @else if (res.unsure) {
            <div class="alert warn" role="alert">
              <strong>We’re not sure this reached {{ r.platform }}.</strong>
              <span>{{ res.message }}</span>
              <span class="small">Look at your {{ r.platform }} account before you publish it again, so it doesn’t go up twice.</span>
            </div>
          } @else {
            <div class="alert bad" role="alert">
              <strong>Not published on {{ r.platform }}. Nothing was posted there.</strong>
              <span>{{ res.message }}</span>
              @for (why of res.reasons; track why) { <span class="small">{{ why }}</span> }
            </div>
          }
        } @else if (r.error) {
          <div class="alert bad" role="alert"><strong>Not published on {{ r.platform }}.</strong><span>{{ r.error }}</span></div>
        } @else {
          <div class="sending" role="status">
            <div class="row"><span class="platform-dot" [class]="r.platform" aria-hidden="true">{{ r.platform[0] }}</span><strong>{{ text(r) }}</strong></div>
            <mat-progress-bar [mode]="r.progress?.stage === 'uploading' && r.progress?.percent ? 'determinate' : 'indeterminate'" [value]="r.progress?.percent ?? 0" [attr.aria-label]="'Publishing to ' + r.platform" />
            @if (r.progress) { <span class="small muted">Videos take a minute or two. You can leave this page; it carries on.</span> }
          </div>
        }
      }

      @if (!done() && !sending()) {
        @if (!confirming()) {
          <div class="row">
            <button type="button" class="primary" (click)="open()" [disabled]="!!blocker()">
              <mat-icon aria-hidden="true">send</mat-icon>{{ pair() ? 'Publish now…' : 'Publish now' }}
            </button>
            @if (live(post().platform)) { <span class="badge ok plain">Goes live</span> }
            @else if (offerLive()) { <span class="badge demo plain">Practice only unless you confirm</span> }
            @else { <span class="badge demo plain">Practice mode</span> }
          </div>
          @if (blocker(); as why) { <p class="small muted">{{ why }}</p> }
        } @else {
          <div class="confirm stack" role="group" aria-label="Confirm publishing">
            @if (pair(); as other) {
              <fieldset>
                <legend>Publish to</legend>
                <label class="check"><input type="checkbox" checked disabled /><span>{{ post().platform }}</span></label>
                <label class="check"><input type="checkbox" [checked]="alsoPair()" (change)="alsoPair.set($any($event.target).checked)" /><span>{{ other.platform }}@if (!other.sameContent) { <span class="muted small"> (its own version)</span> }</span></label>
              </fieldset>
            }
            @if (offerLive()) {
              <label class="check">
                <input type="checkbox" [checked]="allowDemo()" (change)="allowDemo.set($any($event.target).checked)" />
                <span>I’ve read this text and want it posted <strong>live</strong>. It came from our sample writer, so without this it is practice only.</span>
              </label>
            }
            @if (problem(); as p) { <div class="alert warn"><strong>This can't be posted live.</strong><span>{{ p }}</span></div> }
            @else {
              @if (liveTargets(); as names) {
                <div class="alert warn">
                  <strong>This will post to {{ names }} right now.</strong>
                  <span>{{ afterwards() }}</span>
                </div>
              }
              @if (outcome().practice; as why) {
                <div class="alert info"><strong>{{ why.title }}</strong><span>{{ why.text }}{{ outcome().waiting ? ' Tick the box above to post it for real.' : '' }}</span></div>
              }
            }
            <p class="snippet small">{{ snippet() }}</p>
            <div class="row">
              <button type="button" class="primary" (click)="confirm()" [disabled]="!!problem()">{{ anyLive() ? 'Yes, post it live' : 'Publish (practice)' }}</button>
              <button type="button" (click)="cancel()">Cancel</button>
            </div>
          </div>
        }
      }
    </div>
  `,
  styles: `
    .confirm { border: 1px solid var(--border); border-radius: 10px; padding: 12px; background: #fbfcfe; }
    .sending { display: grid; gap: 8px; padding: 12px 14px; border: 1px solid #dccbfb; border-radius: 10px; background: #faf6ff; }
    fieldset { border: none; margin: 0; padding: 0; display: flex; gap: 8px 18px; flex-wrap: wrap; align-items: center; }
    legend { float: left; margin-right: 12px; font-weight: 600; font-size: 0.88rem; }
    .check { display: flex; gap: 10px; align-items: flex-start; font-size: 0.9rem; cursor: pointer; }
    .check input { margin-top: 2px; width: 18px; height: 18px; flex: none; accent-color: var(--primary); }
    .snippet { white-space: pre-wrap; margin: 0; max-height: 7.5em; overflow: hidden; color: var(--muted); }
    mat-icon { width: 18px; height: 18px; font-size: 18px; vertical-align: -4px; }
  `,
})
export class PublishPanelComponent {
  private readonly api = inject(ApiService);
  private readonly accounts = inject(AccountStateService);
  private readonly outcomes = inject(LiveOutcomeService);
  private readonly toast = inject(ToastService);

  readonly post = input.required<Post>();
  /** Why publishing isn't possible right now (unsaved changes, a missing picture), or null. */
  readonly blocker = input<string | null>(null);
  /** Whenever this post has changed (it is being sent, or it went out), with the post as it is now. */
  readonly changed = output<PostPublishResult>();

  protected readonly confirming = signal(false);
  /** The person's tick on "I've read this text, post it live" (sample-writer text on a live account only). Starts with what they said when they scheduled it. */
  protected readonly allowDemo = linkedSignal(() => this.saidBefore());
  private readonly saidBefore = computed(() => saidBefore([this.post(), this.pair()]));
  protected readonly alsoPair = signal(true);
  protected readonly runs = signal<Run[]>([]);
  protected readonly sending = computed(() => this.runs().some((r) => !r.result && !r.error));
  private timer: ReturnType<typeof setTimeout> | null = null;

  /** The version for the other channel, while it can still be published. */
  protected readonly pair = computed(() => {
    const p = this.post().pair;
    return p && (p.status === 'Draft' || p.status === 'Scheduled') ? p : null;
  });
  /** Where it goes, and whose words go there. The version for the other channel can have its own. */
  private readonly targets = computed<Target[]>(() => {
    const p = this.post();
    const other = this.pair();
    return [p, ...(other && this.alsoPair() ? [other] : [])].map((x) => ({ platform: x.platform, words: wordsOf(x) }));
  });
  protected readonly outcome = computed(() => this.outcomes.of(this.targets(), this.allowDemo()));

  /** Sample-writer text on a live account can be sent live if the person confirms it. The sample posts never can. */
  protected readonly offerLive = computed(() => this.outcome().asks);
  protected readonly done = computed(() => ['Published', 'PublishedSimulated', 'Publishing'].includes(this.post().status));

  protected readonly live = (platform: SocialPlatform) => this.outcome().live.includes(platform);
  protected readonly anyLive = computed(() => this.outcome().live.length > 0);
  protected readonly liveTargets = computed(() => this.outcome().names);
  protected readonly afterwards = computed(() => {
    const t = this.outcome().live;
    if (t.length === 2) return 'Afterwards you can still delete it, and change the text on Facebook. Instagram doesn’t let apps change a caption.';
    return t[0] === 'Facebook' ? 'Afterwards you can still change the text or delete it from here.' : 'Read it through first: Instagram doesn’t let apps change a caption afterwards.';
  });

  /** A live publish the server would refuse, said before the click instead of after it. */
  protected readonly problem = computed(() => {
    if (!this.live('Instagram')) return null;
    const p = this.post();
    const pictures = (!p.videoName && !!p.imageName) || p.more.some((m) => !/\.(mp4|mov)$/i.test(m.name));
    // Instagram downloads pictures itself, so they need the server's public address. A video is sent to it directly.
    return pictures && this.accounts.system()?.publicMediaConfigured === false
      ? 'Live Instagram posting isn’t available right now, so this post can’t be sent there. Facebook posts are not affected. Please try again later.'
      : null;
  });

  protected readonly snippet = computed(() => {
    const t = this.post().fullText.trim();
    return t.length > 240 ? t.slice(0, 240).trimEnd() + '…' : t;
  });

  constructor() {
    inject(DestroyRef).onDestroy(() => { if (this.timer) clearTimeout(this.timer); });
    // Opening a post that is being sent (from another tab, or by the scheduler) picks up its progress.
    effect(() => {
      const p = this.post();
      untracked(() => {
        if (p.status === 'Publishing' && !this.runs().some((r) => r.postId === p.id)) this.follow(p.platform, p.id);
      });
    });
  }

  protected text(r: Run): string {
    return r.progress ? progressText(r.progress, r.platform) : `Publishing to ${r.platform}…`;
  }

  protected open(): void {
    this.allowDemo.set(this.saidBefore());
    this.alsoPair.set(true);
    this.runs.set([]);
    this.confirming.set(true);
  }

  protected cancel(): void {
    this.confirming.set(false);
    this.allowDemo.set(this.saidBefore());
  }

  protected confirm(): void {
    if (this.sending() || this.problem()) return;
    const other = this.pair();
    const list: { platform: SocialPlatform; postId: string }[] = [{ platform: this.post().platform, postId: this.post().id }];
    if (other && this.alsoPair()) list.push({ platform: other.platform, postId: other.id });
    const confirmed = this.offerLive() && this.allowDemo();
    this.confirming.set(false);
    this.runs.set(list.map((x) => ({ ...x, progress: null, result: null, error: null })));
    for (const x of list)
      this.api.publishPost(x.postId, confirmed).subscribe({
        next: (r) => this.answered(x.postId, r),
        error: (e) => this.set(x.postId, { error: errorMessage(e) }),
      });
  }

  private answered(postId: string, r: PostPublishResult): void {
    this.set(postId, { progress: r.progress, result: r.result });
    if (postId === this.post().id) this.changed.emit(r);
    if (!r.result) this.poll();
  }

  private follow(platform: SocialPlatform, postId: string): void {
    this.runs.update((l) => [...l, { platform, postId, progress: null, result: null, error: null }]);
    this.poll(0);
  }

  /** Asks how the ones that are still being sent are getting on, every couple of seconds. */
  private poll(after = 1500): void {
    if (this.timer) return;
    this.timer = setTimeout(() => {
      this.timer = null;
      for (const r of this.runs().filter((x) => !x.result && !x.error))
        this.api.publishProgress(r.postId).subscribe({
          next: (a) => {
            if (a.post.status === 'Publishing') this.set(r.postId, { progress: a.progress });
            else {
              this.set(r.postId, { result: a.result, error: a.result ? null : 'We couldn’t see how this went. Look at the Publish log.' });
              if (r.postId === this.post().id) this.changed.emit(a);
              if (a.result?.success && !a.result.simulated) this.toast.show(`Your post is on ${r.platform}.`, 'success');
            }
            if (this.sending()) this.poll();
          },
          error: () => this.poll(4000),      // a lost connection here doesn't stop the sending
        });
    }, after);
  }

  private set(postId: string, change: Partial<Run>): void {
    this.runs.update((l) => l.map((r) => (r.postId === postId ? { ...r, ...change } : r)));
  }
}
