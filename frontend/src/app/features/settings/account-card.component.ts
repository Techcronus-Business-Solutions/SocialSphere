import { Component, computed, inject, input, isDevMode, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatIconModule } from '@angular/material/icon';
import { AccountStateService } from '../../core/account-state.service';
import { ApiService, errorMessage } from '../../core/api.service';
import { FeatureAccessService } from '../../core/feature-access.service';
import { AccountStatus, FeatureKey, PublishResult, SocialPlatform } from '../../core/models';
import { ToastService } from '../../core/toast.service';
import { ZonedDatePipe } from '../../shared/zoned-date.pipe';

const HELP: Record<SocialPlatform, { idLabel: string; idHint: string; tokenHint: string; steps: string[] }> = {
  Instagram: {
    idLabel: 'Instagram account ID',
    idHint: 'The numeric ID of your Instagram professional (business or creator) account. It is not your @username.',
    tokenHint:
      'A user token with pages_show_list, pages_read_engagement, instagram_basic and instagram_content_publish. The server turns it into a long-lived Page token and renews it when you sign in. A Page access token also works.',
    steps: [
      'Switch the Instagram account to a professional account and link it to a Facebook Page.',
      'In a Meta app, use Graph API Explorer to get a user token with pages_show_list, pages_read_engagement, instagram_basic and instagram_content_publish.',
      'Call /me/accounts?fields=instagram_business_account to find the numeric Instagram account ID, then paste it here with that user token. The server swaps the token for a long-lived Page token and keeps it live.',
      'Easier: close this form and use Connect with Instagram. It finds the account ID for you and nothing is pasted.',
    ],
  },
  Facebook: {
    idLabel: 'Facebook Page ID',
    idHint: 'Shown under Page settings → About, or returned by /me/accounts.',
    tokenHint:
      'A user token with pages_manage_posts, pages_read_engagement and pages_show_list. The server turns it into a long-lived Page token and renews it when you sign in. A Page access token also works.',
    steps: [
      'In a Meta app, use Graph API Explorer to get a user token with pages_manage_posts, pages_read_engagement and pages_show_list.',
      'Paste the Page ID and that user token here. The server swaps it for a long-lived Page token and keeps it live.',
      'Already have a long-lived Page access token from /me/accounts? Paste that instead and it is used as it is.',
    ],
  },
};

@Component({
  selector: 'app-account-card',
  imports: [ReactiveFormsModule, ZonedDatePipe, MatIconModule],
  template: `
    @let a = account();
    <section class="card account" [class.configured]="a.configured">
      <header class="row">
        <span class="platform-dot big" [class]="a.platform">{{ a.platform[0] }}</span>
        <div class="title">
          <h2>{{ a.platform }}</h2>
          <p class="muted small">{{ a.configured ? a.displayName : 'Not connected yet' }}</p>
        </div>
        <span class="spacer"></span>
        <div class="row badges">
          @if (!a.configured) {
            <span class="badge">Not connected</span>
          } @else {
            @switch (a.verification) {
              @case ('Verified') { <span class="badge ok">Connected</span> }
              @case ('Failed') { <span class="badge bad">Needs attention</span> }
              @default { <span class="badge warn">Not checked yet</span> }
            }
          }
          @if (a.publishMode === 'Live') {
            <span class="badge ok plain">Posts go live</span>
          } @else {
            <span class="badge demo plain">Practice mode</span>
          }
        </div>
      </header>

      @if (!editing()) {
        @if (a.configured) {
          <dl class="facts">
            <dt>Account</dt><dd>{{ a.displayName }}</dd>
            @if (a.verifiedAt) {
              <dt>Last checked</dt><dd>{{ a.verifiedAt | zonedDate }}</dd>
            }
          </dl>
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
                <strong>Practice test. Nothing will be posted to Facebook.</strong>
                <span>{{ a.notices.join(' ') || 'This account is in practice mode.' }}</span>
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
              <strong>{{ r.simulated ? 'Practice test finished. Nothing was posted.' : 'Test post is live.' }}</strong>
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

        @if (!a.configured) {
          <p class="muted small">
            @if (a.platform === 'Instagram') {
              Click Connect with Instagram, approve SocialSphere on Facebook once, and choose the Facebook Page your Instagram
              business or creator account is linked to. We find the Instagram account for you, and there is nothing to copy or paste.
            } @else {
              Click Connect with Facebook and approve SocialSphere once. There is nothing to copy or paste, and we never see your password.
            }
          </p>
        }
        @if (loginUnavailable()) {
          <p class="alert warn small">
            Connecting {{ a.platform }} isn’t available right now. Please try again later.
          </p>
        }

        @if (a.configured && a.verification === 'Verified' && a.features.length) {
          <div class="features">
            <h3>What SocialSphere can do here</h3>
            <ul>
              <li class="on">
                <mat-icon aria-hidden="true">check_circle</mat-icon>
                <span class="what"><strong>Publish posts</strong><span class="small muted">{{ a.platform === 'Facebook' ? 'Pictures, videos, Reels and stories. Change or delete them afterwards.' : 'Pictures, videos, Reels and stories.' }}</span></span>
              </li>
              @for (f of a.features; track f.key) {
                <li [class.on]="f.on">
                  <mat-icon aria-hidden="true">{{ f.on ? 'check_circle' : 'radio_button_unchecked' }}</mat-icon>
                  <span class="what"><strong>{{ f.name }}</strong><span class="small muted">{{ f.description }}</span></span>
                  @if (!f.on) {
                    <button type="button" (click)="turnOn([f.key])" [disabled]="!!busy() || !!access.opening()">{{ access.opening() === a.platform + ':' + f.key ? 'Opening…' : 'Turn on' }}</button>
                  }
                </li>
              }
            </ul>
            @if (off().length > 1) {
              <div class="row"><button type="button" class="link" (click)="turnOn(off())" [disabled]="!!busy() || !!access.opening()">Turn on everything at once</button></div>
            }
            <p class="small muted">Facebook asks you to approve each one. Turn on only what you use; you can take any of it back in your Facebook settings.</p>
            @if (advanced && missing().length) {
              <details class="setup">
                <summary>For administrators: something won’t turn on?</summary>
                <p>{{ configured() ? 'Your login uses a configuration from your Meta app, and Facebook asks only for what is in it. Add these permissions to it: your app, Facebook Login for Business, Configurations.' : 'If Facebook’s window had no switch for these permissions, add them to a use case of your Meta app first: Dashboard, your use case, Customize, Add.' }}</p>
                <pre>{{ missing().join('\n') }}</pre>
                <div class="row"><button type="button" (click)="copyMissing()"><mat-icon aria-hidden="true">content_copy</mat-icon>Copy the list</button></div>
              </details>
            }
          </div>
        }

        <footer class="row">
          <button [class.primary]="!a.configured || a.verification !== 'Verified'" (click)="connect()" [disabled]="!!busy() || loginUnavailable()">
            {{ busy() === 'connect' ? 'Opening Facebook…' : (a.configured ? 'Reconnect with ' : 'Connect with ') + a.platform }}
          </button>
          @if (a.configured) {
            <button (click)="verify()" [disabled]="busy() || !a.hasAccessToken">
              {{ busy() === 'verify' ? 'Checking…' : 'Check connection' }}
            </button>
            @if (a.platform === 'Facebook' && a.hasAccessToken) {
              <button (click)="openTest()" [disabled]="!!busy() || testOpen()">Send test post</button>
            }
            <span class="spacer"></span>
            <button class="danger" (click)="remove()" [disabled]="!!busy()">Disconnect</button>
          }
        </footer>

        @if (advanced) {
          <details class="advanced">
            <summary>Advanced</summary>
            @if (a.configured) {
              <dl class="facts">
                <dt>{{ help().idLabel }}</dt><dd class="mono">{{ a.accountId }}</dd>
                <dt>Access token</dt>
                <dd>
                  @if (a.hasAccessToken) {
                    Stored encrypted
                    <span class="muted small">· updated {{ a.tokenUpdatedAt | zonedDate }}</span>
                  } @else {
                    <span class="error-text">Not saved</span>
                  }
                </dd>
                @if (a.remoteName) { <dt>Reported by Meta</dt><dd>{{ a.remoteName }}</dd> }
              </dl>
              <div class="perms">
                <h3>Permissions needed to publish</h3>
                <ul>
                  @for (p of a.requiredPermissions; track p) {
                    <li>
                      @if (a.verification !== 'Verified') {
                        <span class="mark unknown" title="Check the connection to see">–</span>
                      } @else if (!a.permissionsConfirmed) {
                        <span class="mark unknown" title="Not reported">?</span>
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
            <p class="muted small">Only needed if you can’t use the Connect button. You paste an access token instead.</p>
            <div class="row"><button (click)="startEdit()" [disabled]="!!busy()">{{ a.configured ? 'Edit manually' : 'Set up manually' }}</button></div>
          </details>
        }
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
              {{ help().tokenHint }} It is saved encrypted and never shown again.
            </span>
            <input type="password" formControlName="accessToken" autocomplete="new-password" spellcheck="false"
                   [placeholder]="a.hasAccessToken ? 'Leave blank to keep the saved token' : 'Paste access token'" />
          </label>

          <details class="help">
            <summary>Where do I find these?</summary>
            <ol>
              @for (s of help().steps; track s) { <li>{{ s }}</li> }
            </ol>
            <p class="muted small">Not sure? Close this form and use the Connect button instead.</p>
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
    .features { display: grid; gap: 10px; }
    .features ul { list-style: none; margin: 0; padding: 0; border: 1px solid var(--border); border-radius: 10px; }
    .features li { display: flex; gap: 10px; align-items: center; padding: 10px 12px; }
    .features li + li { border-top: 1px solid var(--border); }
    .features li > mat-icon { color: #a9a3b8; font-size: 20px; width: 20px; height: 20px; flex: none; }
    .features li.on > mat-icon { color: var(--ok); }
    .features .what { display: grid; gap: 1px; flex: 1; min-width: 0; font-size: 0.92rem; }
    .setup { font-size: 0.88rem; border: 1px solid var(--border); border-radius: 10px; padding: 10px 12px; background: #fbfcfe; }
    .setup summary { cursor: pointer; font-weight: 600; }
    .setup p { margin: 8px 0; }
    .setup pre { margin: 0 0 8px; padding: 8px 10px; border-radius: 8px; background: #f1f3f6; font-size: 0.85rem; overflow-x: auto; }
    .setup button mat-icon { font-size: 18px; width: 18px; height: 18px; }
    .features li button { flex: none; padding: 6px 12px !important; font-size: 0.85rem !important; }
    .confirm { border: 1px solid var(--border); border-radius: 10px; padding: 12px; background: #fbfcfe; }
    .advanced { font-size: 0.9rem; display: grid; gap: 12px; }
    .advanced summary { cursor: pointer; font-weight: 600; color: var(--muted); }
    .advanced[open] summary { margin-bottom: 8px; }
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

  /** Technical options (account ID, token, manual setup). Shown only in development builds. */
  protected readonly advanced = isDevMode();

  protected readonly access = inject(FeatureAccessService);

  readonly account = input.required<AccountStatus>();
  protected readonly off = computed(() => this.account().features.filter((f) => !f.on && f.offered).map((f) => f.key));
  /** What to add in the Meta app before the rest can be turned on. For whoever runs the server. */
  protected readonly missing = computed(() => [...new Set(this.account().features.filter((f) => !f.on && f.offered).flatMap((f) => f.missing ?? []))]);
  protected readonly configured = computed(() => !!this.state.system()?.loginConfigurationUsed);

  protected copyMissing(): void {
    navigator.clipboard.writeText(this.missing().join('\n')).then(
      () => this.toast.show('Copied.', 'success'),
      () => this.toast.show('Your browser didn’t allow copying. Select the list and copy it yourself.', 'warn'),
    );
  }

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
        this.flash(status.hasAccessToken ? 'Saved.' : 'Saved. Add an access token to check the connection.', 'ok');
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

  /** Opens Facebook's approval screen (Instagram uses Facebook Login too). The server makes the one-time state; the browser is only sent there and back. */
  connect(): void {
    if (this.busy()) return;
    this.busy.set('connect');
    this.api.startFacebookLogin(this.account().platform).subscribe({
      next: ({ url }) => {
        // Only ever leave for Facebook itself, whatever the server answered.
        if (!/^https:\/\/www\.facebook\.com\//.test(url)) {
          this.busy.set(null);
          this.flash('We couldn’t open Facebook. Please try again.', 'bad');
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

  protected turnOn(features: FeatureKey[]): void {
    this.access.turnOn(this.account().platform, features, '/settings/accounts');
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
      .confirm(`Disconnect ${this.account().platform}? SocialSphere stops posting to it and deletes its statistics here. Nothing changes on ${this.account().platform}.`, 'Disconnect')
      .subscribe((yes) => { if (yes) this.removeNow(); });
  }

  private removeNow(): void {
    this.busy.set('remove');
    this.api.removeAccount(this.account().platform).subscribe({
      next: (status) => {
        this.state.upsert(status);
        this.busy.set(null);
        this.flash(`Disconnected. Posts to ${this.account().platform} are practice only until you connect again.`, 'info');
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
