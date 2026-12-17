import { Component, OnInit, inject, signal } from '@angular/core';
import { ActivatedRoute, Router } from '@angular/router';
import { AccountStateService } from '../../core/account-state.service';
import { ApiService, errorMessage } from '../../core/api.service';
import { FacebookPageChoice } from '../../core/models';
import { ToastService } from '../../core/toast.service';
import { AccountCardComponent } from './account-card.component';

/** What the server puts after "?facebook=" when Facebook sends the browser back (see FacebookConnectController). */
const RETURN_MESSAGES: Record<string, { text: string; kind: 'info' | 'warn' | 'error' }> = {
  denied: { text: 'The Facebook login was cancelled. Nothing was changed.', kind: 'info' },
  expired: { text: 'That Facebook login link expired or was already used. Click Connect with Facebook again.', kind: 'warn' },
  nopages: {
    text: 'Facebook didn’t share any Page with SocialSphere. Click Connect with Facebook again and tick your Page when Facebook asks.',
    kind: 'warn',
  },
  unreachable: { text: 'Couldn’t reach Facebook to finish the login. Try again in a moment.', kind: 'error' },
  failed: {
    text: 'Couldn’t finish the Facebook login. Check that this app’s return address is listed in your Meta app (see the README), then try again.',
    kind: 'error',
  },
};

@Component({
  selector: 'app-accounts-page',
  imports: [AccountCardComponent],
  template: `
    <div class="page">
      <div class="page-head">
        <p class="muted">
          Connect your business's Instagram and Facebook accounts. Credentials are stored and used only by the
          SocialSphere backend. The browser never receives them back.
        </p>
      </div>

      @if (state.backendError()) {
        <div class="alert bad">{{ state.backendError() }}</div>
      }

      @if (choosing(); as c) {
        <section class="card choose" role="group" aria-label="Choose a Facebook Page">
          <h2>Choose the Facebook Page to connect</h2>
          <p class="muted small">Facebook shared these Pages with SocialSphere. Posts will go to the one you pick.</p>
          <div class="options" role="radiogroup" aria-label="Facebook Pages">
            @for (p of c.pages; track p.id) {
              <label class="option">
                <input type="radio" name="facebook-page" [value]="p.id" [checked]="picked() === p.id" (change)="picked.set(p.id)" />
                <span><strong>{{ p.name }}</strong> <span class="muted small mono">{{ p.id }}</span></span>
              </label>
            }
          </div>
          <div class="row">
            <button class="primary" (click)="connectPicked()" [disabled]="!picked() || connecting()">
              {{ connecting() ? 'Connecting…' : 'Connect this Page' }}
            </button>
            <button (click)="cancelChoose()" [disabled]="connecting()">Cancel</button>
          </div>
        </section>
      }

      <div class="grid">
        @for (a of state.accounts(); track a.platform) {
          <app-account-card [account]="a" />
        }
      </div>

      @if (state.system(); as s) {
        <section class="card system">
          <h2>Backend publishing settings</h2>
          <div class="row">
            <span class="muted">Live publishing switch</span>
            @if (s.livePublishingEnabled) {
              <span class="badge ok">On</span>
            } @else {
              <span class="badge warn">Off: every publish is simulated</span>
            }
          </div>
          <div class="row"><span class="muted">Graph API version</span><span class="mono">{{ s.graphApiVersion }}</span></div>
          <div class="row">
            <span class="muted">Scheduled posts</span>
            @if (s.scheduledPublishingEnabled) {
              <span class="badge ok">Sent automatically (checked every {{ s.schedulePollSeconds }} seconds)</span>
            } @else {
              <span class="badge warn">Off: scheduled posts are not sent</span>
            }
          </div>
          <div class="row">
            <span class="muted">Meta app credentials (for permission checks)</span>
            @if (s.appCredentialsConfigured) {
              <span class="badge ok">Configured</span>
            } @else {
              <span class="badge">Not set (optional)</span>
            }
          </div>
          <p class="muted small">
            These are set on the server (appsettings / user-secrets), not here. See the README for
            <span class="mono">Meta:LivePublishingEnabled</span>, <span class="mono">Meta:AppId</span>,
            <span class="mono">Meta:AppSecret</span> and <span class="mono">Publishing:BackgroundEnabled</span>.
          </p>
        </section>
      }
    </div>
  `,
  styles: `
    .grid { display: grid; grid-template-columns: repeat(auto-fit, minmax(420px, 1fr)); gap: 20px; align-items: start; }
    .system { display: grid; gap: 10px; }
    .choose { display: grid; gap: 12px; margin-bottom: 20px; }
    .options { display: grid; gap: 8px; }
    .option { display: flex; align-items: center; gap: 10px; padding: 10px 12px; border: 1px solid var(--border); border-radius: 10px; cursor: pointer; }
    .option > span { display: flex; align-items: baseline; gap: 10px; flex-wrap: wrap; }
    .option:has(input:checked) { border-color: var(--ok); background: var(--ok-bg); }
    .system .row { display: grid; grid-template-columns: 300px auto; justify-items: start; }
    @media (max-width: 520px) { .grid { grid-template-columns: 1fr; } }
  `,
})
export class AccountsPage implements OnInit {
  protected readonly state = inject(AccountStateService);
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);

  /** The Pages Facebook offered after "Connect with Facebook", while the person picks one (several Pages only). */
  protected readonly choosing = signal<{ session: string; pages: FacebookPageChoice[] } | null>(null);
  protected readonly picked = signal<string | null>(null);
  protected readonly connecting = signal(false);

  ngOnInit(): void {
    this.state.refresh();
    this.finishFacebookLogin();
  }

  /**
   * Facebook sends the browser back here as /settings/accounts?facebook=<result>[&session=<id>]. The address holds only a
   * short result word and a random session ID, never a token. Act on it once, then take it out of the address bar.
   */
  private finishFacebookLogin(): void {
    const result = this.route.snapshot.queryParamMap.get('facebook');
    if (!result) return;
    const session = this.route.snapshot.queryParamMap.get('session');
    void this.router.navigate([], { queryParams: { facebook: null, session: null }, queryParamsHandling: 'merge', replaceUrl: true });

    if (result === 'choose' && session) {
      this.api.facebookLoginPages(session).subscribe({
        next: ({ pages }) => {
          if (pages.length === 1) this.connect(session, pages[0]);
          else if (pages.length > 1) {
            this.choosing.set({ session, pages });
            this.picked.set(pages[0].id);
          } else this.toast.show(RETURN_MESSAGES['nopages'].text, 'warn');
        },
        error: (e) => this.toast.show(errorMessage(e), 'error'),
      });
      return;
    }

    const m = RETURN_MESSAGES[result];
    if (m) this.toast.show(m.text, m.kind);
  }

  protected connectPicked(): void {
    const c = this.choosing();
    const page = c?.pages.find((p) => p.id === this.picked());
    if (c && page) this.connect(c.session, page);
  }

  protected cancelChoose(): void {
    this.choosing.set(null);
    this.picked.set(null);
  }

  private connect(session: string, page: FacebookPageChoice): void {
    this.connecting.set(true);
    this.api.selectFacebookPage(session, page.id).subscribe({
      next: (status) => {
        this.state.upsert(status);
        this.connecting.set(false);
        this.cancelChoose();
        if (status.verification === 'Verified') {
          this.toast.show(`Connected to ${status.remoteName ?? status.displayName}.`, 'success');
        } else {
          this.toast.show(`Saved ${status.displayName}, but Meta couldn't confirm it yet. See the notes on the card.`, 'warn');
        }
      },
      error: (e) => {
        this.connecting.set(false);
        this.toast.show(errorMessage(e), 'error');
      },
    });
  }
}
