import { Component, computed, inject, input, output, signal } from '@angular/core';
import { MatIconModule } from '@angular/material/icon';
import { AccountStateService } from '../core/account-state.service';
import { ApiService, errorMessage } from '../core/api.service';
import { Post, PostPublishResult } from '../core/models';
import { ToastService } from '../core/toast.service';

/**
 * "Publish now" for a saved post, with a confirmation that says plainly whether this will post to the real account or is
 * only a simulation. The server makes the real decision (verified account, permissions, the live switch, the plan and
 * demo content); this panel repeats the same rules so nobody is surprised by what the button does.
 */
@Component({
  selector: 'app-publish-panel',
  imports: [MatIconModule],
  template: `
    <div class="stack">
      @if (result(); as r) {
        @if (r.result.success) {
          <div class="alert" [class.ok]="!r.result.simulated" [class.info]="r.result.simulated" role="status">
            <strong>{{ r.result.simulated ? 'Practice publish done. Nothing was posted.' : 'Published live' }}</strong>
            <span>{{ r.result.message }}</span>
            @for (why of r.result.reasons; track why) { <span class="small">{{ why }}</span> }
            @if (r.result.permalinkHint) {
              <a [href]="r.result.permalinkHint" target="_blank" rel="noopener noreferrer">View the post on {{ r.post.platform }}</a>
            }
          </div>
        } @else {
          <div class="alert bad" role="alert">
            <strong>Not published. Nothing was posted.</strong>
            <span>{{ r.result.message }}</span>
            @for (why of r.result.reasons; track why) { <span class="small">{{ why }}</span> }
          </div>
        }
      }

      @if (!done()) {
        @if (!confirming()) {
          <div class="row">
            <button type="button" class="primary" (click)="open()" [disabled]="busy() || !!blocker()">
              <mat-icon aria-hidden="true">send</mat-icon>Publish now
            </button>
            @if (live()) { <span class="badge ok plain">Goes live</span> }
            @else if (offerLive()) { <span class="badge demo plain">Practice only unless you confirm</span> }
            @else { <span class="badge demo plain">Practice mode</span> }
          </div>
          @if (blocker(); as why) { <p class="small muted">{{ why }}</p> }
        } @else {
          <div class="confirm stack" role="group" aria-label="Confirm publishing">
            @if (offerLive()) {
              <label class="check">
                <input type="checkbox" [checked]="allowDemo()" (change)="allowDemo.set($any($event.target).checked)" [disabled]="busy()" />
                <span>I've read this text and want it posted <strong>live</strong> to my real {{ target() }}. It came from our sample writer, so without this it is practice only.</span>
              </label>
            }
            @if (liveProblem(); as problem) {
              <div class="alert warn"><strong>This can't be posted live.</strong><span>{{ problem }}</span></div>
            } @else if (live()) {
              <div class="alert warn">
                <strong>This will post to your real {{ target() }} “{{ pageName() }}” right now.</strong>
                <span>Anyone who can see it will see this post. You can delete it on {{ post().platform }} afterwards.</span>
              </div>
            } @else {
              <div class="alert info">
                <strong>Practice publish. Nothing will be posted to {{ post().platform }}.</strong>
                <span>{{ whySimulated() }}</span>
              </div>
            }
            <p class="snippet small">{{ snippet() }}</p>
            @if (live() && !liveProblem() && post().imageName) {
              <p class="small muted">
                <mat-icon aria-hidden="true">image</mat-icon>
                @if (post().platform === 'Instagram') {
                  Instagram downloads the picture through a temporary link that works for about ten minutes, for this one picture only. It has to be a JPEG between 4:5 and 1.91:1.
                } @else {
                  The picture is uploaded to {{ post().platform }} with the post.
                }
              </p>
            }
            <div class="row">
              <button type="button" class="primary" (click)="confirm()" [disabled]="busy() || !!liveProblem()">
                {{ busy() ? 'Publishing…' : live() ? 'Yes, post it live' : 'Publish (practice)' }}
              </button>
              <button type="button" (click)="cancel()" [disabled]="busy()">Cancel</button>
            </div>
          </div>
        }
      }
    </div>
  `,
  styles: `
    .confirm { border: 1px solid var(--border); border-radius: 10px; padding: 12px; background: #fbfcfe; }
    .check { display: flex; gap: 10px; align-items: flex-start; font-size: 0.9rem; cursor: pointer; }
    .check input { margin-top: 3px; width: 18px; height: 18px; flex: none; }
    .snippet { white-space: pre-wrap; margin: 0; max-height: 7.5em; overflow: hidden; color: var(--muted); }
    mat-icon { width: 18px; height: 18px; font-size: 18px; vertical-align: -4px; }
  `,
})
export class PublishPanelComponent {
  private readonly api = inject(ApiService);
  private readonly accounts = inject(AccountStateService);
  private readonly toast = inject(ToastService);

  readonly post = input.required<Post>();
  /** Why publishing isn't possible right now (unsaved changes, a missing picture), or null. */
  readonly blocker = input<string | null>(null);
  /** Fires once a publish succeeded (live or simulated), with the post as it is now. */
  readonly published = output<PostPublishResult>();

  protected readonly confirming = signal(false);
  /** The person's tick on "I've read this text, post it live" (demo-writer text on a live account only). */
  protected readonly allowDemo = signal(false);
  protected readonly busy = signal(false);
  protected readonly error = this.toast.slot('error');
  protected readonly result = signal<PostPublishResult | null>(null);

  private readonly account = computed(() => this.accounts.accounts().find((a) => a.platform === this.post().platform));
  protected readonly target = computed(() => (this.post().platform === 'Facebook' ? 'Facebook Page' : 'Instagram account'));
  protected readonly pageName = computed(() => {
    const a = this.account();
    return a?.remoteName || a?.displayName || this.post().platform;
  });
  /** Text from the built-in demo writer and the sample posts are labeled demo content and are not sent live by default. */
  protected readonly demoText = computed(() => {
    const p = this.post();
    return p.isSample || p.source === 'DemoFallback' || p.source === 'Seed';
  });
  private readonly accountLive = computed(() => this.account()?.publishMode === 'Live');
  /** Demo-writer text on a live account can be sent live if the person confirms it. The sample posts never can. */
  protected readonly offerLive = computed(() => this.accountLive() && !this.post().isSample && this.post().source === 'DemoFallback');
  protected readonly live = computed(() => this.accountLive() && (!this.demoText() || (this.offerLive() && this.allowDemo())));
  protected readonly done = computed(() => this.post().status === 'Published' || this.post().status === 'PublishedSimulated');

  /** A live publish the server would refuse, said before the click instead of after it. */
  protected readonly liveProblem = computed(() => {
    if (!this.live()) return null;
    const p = this.post();
    if (p.videoName) return 'Videos can’t be posted live yet. Remove the video to post the picture and text.';
    if (p.platform === 'Instagram' && this.accounts.system()?.publicMediaConfigured === false) {
      return 'Live Instagram posting isn’t available right now, so this post can’t be sent. Facebook posts are not affected. Please try again later.';
    }
    return null;
  });

  protected readonly whySimulated = computed(() => {
    if (this.offerLive()) return 'This text came from our sample writer, so by default it is practice only. Tick the box above to post it to your real account.';
    if (this.demoText()) return 'This post is sample content (from our sample writer, or part of the sample data), so it is never sent to a real account.';
    const a = this.account();
    if (!a?.configured) return `You haven’t connected ${this.post().platform} yet, so this stays in practice mode.`;
    return a.notices.length ? a.notices.join(' ') : 'This account is in practice mode.';
  });

  protected readonly snippet = computed(() => {
    const t = this.post().fullText.trim();
    return t.length > 240 ? t.slice(0, 240).trimEnd() + '…' : t;
  });

  protected open(): void {
    this.allowDemo.set(false);
    this.result.set(null);
    this.error.set(null);
    this.confirming.set(true);
  }

  protected cancel(): void {
    this.confirming.set(false);
    this.allowDemo.set(false);
  }

  protected confirm(): void {
    if (this.busy() || this.liveProblem()) return;
    this.busy.set(true);
    this.error.set(null);
    this.api.publishPost(this.post().id, this.offerLive() && this.allowDemo()).subscribe({
      next: (r) => {
        this.busy.set(false);
        this.confirming.set(false);
        this.result.set(r);
        if (r.result.success) this.published.emit(r);
      },
      error: (e) => {
        this.busy.set(false);
        this.confirming.set(false);
        this.error.set(errorMessage(e));
      },
    });
  }
}
