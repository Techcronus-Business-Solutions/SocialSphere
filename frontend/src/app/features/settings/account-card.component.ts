import { Component, computed, inject, input, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { AccountStateService } from '../../core/account-state.service';
import { ApiService, errorMessage } from '../../core/api.service';
import { AccountStatus, PublishResult, SocialPlatform } from '../../core/models';
import { ToastService } from '../../core/toast.service';
import { ZonedDatePipe } from '../../shared/zoned-date.pipe';

const HELP: Record<SocialPlatform, { idLabel: string; idHint: string; tokenHint: string; steps: string[] }> = {
  Instagram: {
    idLabel: 'Instagram account ID',
    idHint: 'The numeric ID of your Instagram professional (business or creator) account. It is not your @username.',
    tokenHint: 'A token from a Facebook Login app with instagram_basic and instagram_content_publish.',
    steps: [
      'Switch the Instagram account to a professional account and link it to a Facebook Page.',
      'In a Meta app, use Graph API Explorer to get a token with instagram_basic, instagram_content_publish and pages_show_list.',
      'Call /me/accounts?fields=instagram_business_account to find the numeric Instagram account ID.',
    ],
  },
  Facebook: {
    idLabel: 'Facebook Page ID',
    idHint: 'Shown under Page settings → About, or returned by /me/accounts.',
    tokenHint:
      'A user token with pages_manage_posts, pages_read_engagement and pages_show_list. The server turns it into a long-lived Page token and renews it when you sign in. A Page access token also works.',
    steps: [
      'In a Meta app, use Graph API Explorer to get a user token with pages_manage_posts, pages_read_engagement and pages_show_list.',
      'Paste the Page ID and that user token here. The server swaps it for a long-lived Page token and keeps it live (the server needs Meta__AppId and Meta__AppSecret set).',
      'Already have a long-lived Page access token from /me/accounts? Paste that instead and it is used as it is.',
    ],
  },
};

@Component({
  selector: 'app-account-card',
  imports: [ReactiveFormsModule, ZonedDatePipe],
  template: `
    @let a = account();
    <section class="card account" [class.configured]="a.configured">
      <header class="row">
        <span class="platform-dot big" [class]="a.platform">{{ a.platform[0] }}</span>
        <div class="title">
          <h2>{{ a.platform }}</h2>
          <p class="muted small">{{ a.configured ? a.displayName : 'Not set up yet' }}</p>
        </div>
        <span class="spacer"></span>
        <div class="row badges">
          @if (a.configured) {
            <span class="badge ok">Configured</span>
          } @else {
            <span class="badge">Not configured</span>
          }
          @if (a.configured) {
            @switch (a.verification) {
              @case ('Verified') { <span class="badge ok">Verified</span> }
              @case ('Failed') { <span class="badge bad">Verification failed</span> }
              @default { <span class="badge warn">Not verified</span> }
            }
          }
          @switch (a.publishMode) {
            @case ('Live') { <span class="badge ok plain">Live publishing</span> }
            @case ('Simulated') { <span class="badge warn plain">Simulated publishing</span> }
            @default { <span class="badge demo plain">Demo mode</span> }
          }
        </div>
      </header>

      @if (!editing()) {
        @if (a.configured) {
          <dl class="facts">
            <dt>Display name</dt><dd>{{ a.displayName }}</dd>
            <dt>{{ help().idLabel }}</dt><dd class="mono">{{ a.accountId }}</dd>
            <dt>Access token</dt>
            <dd>
              @if (a.hasAccessToken) {
                🔒 Stored encrypted on the backend
                <span class="muted small">· updated {{ a.tokenUpdatedAt | zonedDate }}</span>
              } @else {
                <span class="error-text">Not saved</span>
              }
            </dd>
            @if (a.remoteName) {
              <dt>Meta reports</dt><dd>{{ a.remoteName }}</dd>
            }
            @if (a.verifiedAt) {
              <dt>Last checked</dt><dd>{{ a.verifiedAt | zonedDate }}</dd>
            }
          </dl>

          <div class="perms">
            <h3>Permissions needed to publish</h3>
            <ul>
              @for (p of a.requiredPermissions; track p) {
                <li>
                  @if (a.verification !== 'Verified') {
                    <span class="mark unknown" title="Verify to check">–</span>
                  } @else if (!a.permissionsConfirmed) {
                    <span class="mark unknown" title="Meta did not report permissions">?</span>
                  } @else if (a.missingPermissions.includes(p)) {
                    <span class="mark no">✕</span>
                  } @else {
                    <span class="mark yes">✓</span>
                  }
                  <code>{{ p }}</code>
                </li>
              }
            </ul>
          </div>
        }

        @if (a.notices.length) {
          <div class="alert" [class]="a.publishMode === 'Demo' ? 'demo' : a.verification === 'Failed' ? 'bad' : 'warn'">
            <ul>
              @for (n of a.notices; track n) { <li>{{ n }}</li> }
            </ul>
          </div>
        } @else if (a.publishMode === 'Live') {
          <div class="alert ok">Ready. Posts you publish to {{ a.platform }} will go live.</div>
        }


        @if (testOpen()) {
          <div class="confirm stack" role="group" aria-label="Confirm test post">
            @if (a.publishMode === 'Live') {
              <div class="alert warn">
                <strong>This will post a short test message to your real Facebook Page “{{ a.remoteName || a.displayName }}” right now.</strong>
                <span>The message says it is a test. You can delete it on Facebook afterwards.</span>
              </div>
            } @else {
              <div class="alert info">
                <strong>Simulated test. Nothing will be posted to Facebook.</strong>
                <span>{{ a.notices.join(' ') || 'This account is not in live mode.' }}</span>
              </div>
            }
            <div class="row">
              <button class="primary" (click)="sendTest()" [disabled]="busy() === 'test'">
                {{ busy() === 'test' ? 'Sending…' : a.publishMode === 'Live' ? 'Yes, send the test post' : 'Run the simulated test' }}
              </button>
              <button (click)="testOpen.set(false)" [disabled]="busy() === 'test'">Cancel</button>
            </div>
          </div>
        }

        @if (testResult(); as r) {
          @if (r.success) {
            <div class="alert" [class.ok]="!r.simulated" [class.info]="r.simulated" role="status">
              <strong>{{ r.simulated ? 'Simulated test passed. Nothing was posted.' : 'Test post is live.' }}</strong>
              <span>{{ r.message }}</span>
              @if (r.permalinkHint) { <a [href]="r.permalinkHint" target="_blank" rel="noopener noreferrer">View the test post on Facebook</a> }
              @for (why of r.reasons; track why) { <span class="small">{{ why }}</span> }
            </div>
          } @else {
            <div class="alert bad" role="alert">
              <strong>The test post failed.</strong>
              <span>{{ r.message }}</span>
            </div>
          }
        }

        @if (a.platform === 'Facebook') {
          @if (!a.configured) {
            <p class="muted small">
              Approve SocialSphere on Facebook once. The server then keeps the connection alive, so nothing is pasted and
              you don't need Meta's Graph API Explorer.
            </p>
          }
          @if (loginUnavailable()) {
            <p class="alert warn small">
              Connect with Facebook needs <span class="mono">Meta__AppId</span> and <span class="mono">Meta__AppSecret</span>
              set on the server (see the README), then restart the API.
            </p>
          }
        }

        <footer class="row">
          @if (a.platform === 'Facebook') {
            <button class="primary" (click)="connectFacebook()" [disabled]="!!busy() || loginUnavailable()">
              {{ busy() === 'connect' ? 'Opening Facebook…' : a.configured ? 'Reconnect with Facebook' : 'Connect with Facebook' }}
            </button>
            <button (click)="startEdit()" [disabled]="!!busy()">{{ a.configured ? 'Edit manually' : 'Set up manually' }}</button>
          } @else {
            <button class="primary" (click)="startEdit()">{{ a.configured ? 'Edit' : 'Set up ' + a.platform }}</button>
          }
          @if (a.configured) {
            <button (click)="verify()" [disabled]="busy() || !a.hasAccessToken">
              {{ busy() === 'verify' ? 'Checking with Meta…' : 'Verify connection' }}
            </button>
            @if (a.platform === 'Facebook' && a.hasAccessToken) {
              <button (click)="openTest()" [disabled]="!!busy() || testOpen()">Send test post</button>
            }
            <span class="spacer"></span>
            <button class="danger" (click)="remove()" [disabled]="!!busy()">Remove</button>
          }
        </footer>
      } @else {
        <form class="stack" [formGroup]="form" (ngSubmit)="save()" autocomplete="off">
          <label class="field">
            Display name
            <span class="hint">How this account is labeled in SocialSphere and in previews.</span>
            <input type="text" formControlName="displayName" placeholder="e.g. Sunrise Café"
                   [class.invalid]="form.controls.displayName.touched && form.controls.displayName.invalid" />
          </label>

          <label class="field">
            {{ help().idLabel }}
            <span class="hint">{{ help().idHint }}</span>
            <input type="text" inputmode="numeric" formControlName="accountId" placeholder="e.g. 17841400000000000"
                   [class.invalid]="form.controls.accountId.touched && form.controls.accountId.invalid" />
            @if (form.controls.accountId.touched && form.controls.accountId.invalid) {
              <span class="error-text">Enter the numeric ID (digits only).</span>
            }
          </label>

          <label class="field">
            Access token
            <span class="hint">
              {{ help().tokenHint }} It's sent once to your backend, encrypted there and never shown again.
            </span>
            <input type="password" formControlName="accessToken" autocomplete="new-password" spellcheck="false"
                   [placeholder]="a.hasAccessToken ? 'Leave blank to keep the saved token' : 'Paste access token'" />
          </label>

          <details class="help">
            <summary>Where do I find these?</summary>
            <ol>
              @for (s of help().steps; track s) { <li>{{ s }}</li> }
            </ol>
            <p class="muted small">No credentials? Skip this. The app keeps working with labeled demo content and simulated publishing.</p>
          </details>


          <footer class="row">
            <button class="primary" type="submit" [disabled]="form.invalid || !!busy()">
              {{ busy() === 'save' ? 'Saving…' : 'Save' }}
            </button>
            <button type="button" (click)="cancel()">Cancel</button>
          </footer>
        </form>
      }
    </section>
  `,
  styles: `
    .account { display: grid; gap: 16px; align-content: start; }
    .account.configured { border-top: 3px solid var(--ok); }
    .platform-dot.big { width: 40px; height: 40px; border-radius: 11px; font-size: 1.1rem; }
    .title { display: grid; gap: 2px; }
    .badges { justify-content: flex-end; gap: 6px; }
    .facts { display: grid; grid-template-columns: 140px 1fr; gap: 8px 12px; margin: 0; font-size: 0.92rem; }
    .facts dt { color: var(--muted); }
    .facts dd { margin: 0; }
    .perms ul { list-style: none; padding: 0; margin: 8px 0 0; display: flex; flex-wrap: wrap; gap: 8px; }
    .perms li { display: flex; align-items: center; gap: 6px; padding: 4px 10px 4px 4px; border: 1px solid var(--border); border-radius: 8px; font-size: 0.85rem; }
    .mark { width: 20px; height: 20px; border-radius: 6px; display: grid; place-items: center; font-size: 0.75rem; font-weight: 700; }
    .mark.yes { background: var(--ok-bg); color: var(--ok); }
    .mark.no { background: var(--bad-bg); color: var(--bad); }
    .mark.unknown { background: #eef0f3; color: var(--muted); }
    .confirm { border: 1px solid var(--border); border-radius: 10px; padding: 12px; background: #fbfcfe; }
    .help { font-size: 0.88rem; background: #f8f9fb; border: 1px solid var(--border); border-radius: 8px; padding: 10px 12px; }
    .help summary { cursor: pointer; font-weight: 600; }
    .help ol { margin: 8px 0; padding-left: 20px; display: grid; gap: 4px; }
  `,
})
export class AccountCardComponent {
  private readonly api = inject(ApiService);
  private readonly state = inject(AccountStateService);
  private readonly toast = inject(ToastService);
  private readonly fb = inject(NonNullableFormBuilder);

  readonly account = input.required<AccountStatus>();
  readonly help = computed(() => HELP[this.account().platform]);
  /** True once the server has said it has no Meta app ID and secret, which "Connect with Facebook" needs. */
  readonly loginUnavailable = computed(() => this.state.system()?.appCredentialsConfigured === false);

  readonly editing = signal(false);
  readonly busy = signal<'save' | 'verify' | 'remove' | 'test' | 'connect' | null>(null);
  readonly testOpen = signal(false);
  readonly testResult = signal<PublishResult | null>(null);

  readonly form = this.fb.group({
    displayName: ['', [Validators.required, Validators.maxLength(100)]],
    accountId: ['', [Validators.required, Validators.pattern(/^\d{5,30}$/)]],
    accessToken: [''],
  });

  startEdit(): void {
    const a = this.account();
    this.form.reset({ displayName: a.displayName ?? '', accountId: a.accountId ?? '', accessToken: '' });
    this.testResult.set(null);
    this.testOpen.set(false);
    this.editing.set(true);
  }

  cancel(): void {
    this.form.controls.accessToken.setValue('');
    this.editing.set(false);
  }

  save(): void {
    if (this.form.invalid) return;
    const v = this.form.getRawValue();
    const body = { displayName: v.displayName, accountId: v.accountId, accessToken: v.accessToken || undefined };
    this.busy.set('save');
    this.api.saveAccount(this.account().platform, body).subscribe({
      next: (status) => {
        // Drop the token from the form as soon as the backend has it.
        this.form.controls.accessToken.setValue('');
        this.state.upsert(status);
        this.busy.set(null);
        this.editing.set(false);
        this.flash(status.hasAccessToken ? 'Saved.' : 'Saved. Add an access token to verify the account.', 'ok');
      },
      error: (e) => {
        this.busy.set(null);
        this.flash(errorMessage(e), 'bad');
      },
    });
  }

  verify(): void {
    this.busy.set('verify');
    this.api.verifyAccount(this.account().platform).subscribe({
      next: (status) => {
        this.state.upsert(status);
        this.busy.set(null);
        if (status.verification === 'Verified') this.flash(`Connected to ${status.remoteName ?? status.displayName}.`, 'ok');
      },
      error: (e) => {
        this.busy.set(null);
        this.flash(errorMessage(e), 'bad');
      },
    });
  }

  /** Opens Facebook's approval screen. The server makes the one-time state; the browser is only sent there and back. */
  connectFacebook(): void {
    if (this.busy()) return;
    this.busy.set('connect');
    this.api.startFacebookLogin().subscribe({
      next: ({ url }) => {
        // Only ever leave for Facebook itself, whatever the server answered.
        if (!/^https:\/\/www\.facebook\.com\//.test(url)) {
          this.busy.set(null);
          this.flash('The server gave an unexpected address, so Facebook was not opened.', 'bad');
          return;
        }
        window.location.assign(url);
      },
      error: (e) => {
        this.busy.set(null);
        this.flash(errorMessage(e), 'bad');
      },
    });
  }

  openTest(): void {
    this.testResult.set(null);
    this.testOpen.set(true);
  }

  sendTest(): void {
    if (this.busy()) return;
    this.busy.set('test');
    this.api.testPost(this.account().platform).subscribe({
      next: (r) => {
        this.busy.set(null);
        this.testOpen.set(false);
        this.testResult.set(r);
      },
      error: (e) => {
        this.busy.set(null);
        this.testOpen.set(false);
        this.flash(errorMessage(e), 'bad');
      },
    });
  }

  remove(): void {
    this.toast
      .confirm(`Remove the ${this.account().platform} account and delete its stored token?`, 'Remove')
      .subscribe((yes) => { if (yes) this.removeNow(); });
  }

  private removeNow(): void {
    this.busy.set('remove');
    this.api.removeAccount(this.account().platform).subscribe({
      next: (status) => {
        this.state.upsert(status);
        this.busy.set(null);
        this.flash('Removed. This platform is back in demo mode.', 'info');
      },
      error: (e) => {
        this.busy.set(null);
        this.flash(errorMessage(e), 'bad');
      },
    });
  }

  private flash(text: string, kind: 'ok' | 'bad' | 'info'): void {
    this.toast.show(text, kind === 'ok' ? 'success' : kind === 'bad' ? 'error' : 'info');
  }
}
