import { Component, OnInit, inject, isDevMode, signal } from '@angular/core';
import { ActivatedRoute, Router } from '@angular/router';
import { AccountStateService } from '../../core/account-state.service';
import { ApiService, errorMessage } from '../../core/api.service';
import { FeatureAccessService, TurningOn } from '../../core/feature-access.service';
import { AccountStatus, FacebookPageChoice, SocialPlatform } from '../../core/models';
import { ToastService } from '../../core/toast.service';
import { AccountCardComponent } from './account-card.component';

type Tone = 'info' | 'warn' | 'error';

/**
 * What the server puts after "?facebook=" or "?instagram=" when Facebook sends the browser back (see
 * FacebookConnectController). Instagram uses the same Facebook login, so the words differ only where the platform matters.
 */
function returnMessage(platform: SocialPlatform, result: string): { text: string; kind: Tone } | null {
  const ig = platform === 'Instagram';
  switch (result) {
    case 'denied':
      return { text: `You cancelled the ${platform} connection, so nothing was changed.`, kind: 'info' };
    case 'expired':
      return { text: 'That connection attempt timed out. Click Connect to start again.', kind: 'warn' };
    case 'nopages':
      return {
        text: ig
          ? 'We didn’t get access to a Facebook Page. Click Connect with Instagram again and choose the Page your Instagram account is linked to.'
          : 'We didn’t get access to a Facebook Page. Click Connect with Facebook again and choose your Page when Facebook asks.',
        kind: 'warn',
      };
    case 'noinstagram':
      return {
        text: 'We couldn’t find an Instagram account linked to the Page you chose. Make sure it is a business or creator account, that it is linked to your Facebook Page in the Page’s settings, and that you manage that Page. Then click Connect with Instagram again.',
        kind: 'warn',
      };
    case 'nopermission':
      return {
        text: `Some permissions were left out, so SocialSphere can’t post to ${platform} yet. Click Connect with ${platform} again and keep every permission switched on.`,
        kind: 'warn',
      };
    case 'unreachable':
      return { text: 'We couldn’t reach Facebook to finish connecting. Please try again in a moment.', kind: 'error' };
    case 'failed':
      return { text: 'We couldn’t finish connecting to Facebook. Please try again in a few minutes.', kind: 'error' };
    default:
      return null;
  }
}

@Component({
  selector: 'app-accounts-page',
  imports: [AccountCardComponent],
  template: `
    <div class="page">
      <div class="page-head">
        <p class="muted">
          Connect your business’s Instagram and Facebook accounts so SocialSphere can post for you, then turn on the extras
          you want. We never see your Facebook or Instagram password, and you can disconnect at any time.
        </p>
      </div>

      @if (state.backendError()) {
        <div class="alert bad">{{ state.backendError() }}</div>
      }

      @if (choosing(); as c) {
        <section class="card choose" role="group" [attr.aria-label]="c.platform === 'Instagram' ? 'Choose an Instagram account' : 'Choose a Facebook Page'">
          @if (c.platform === 'Instagram') {
            <h2>Choose the Instagram account to connect</h2>
            <p class="muted small">
              Each of these Facebook Pages has an Instagram professional account linked to it. Posts will go to the Instagram account you pick.
            </p>
          } @else {
            <h2>Choose the Facebook Page to connect</h2>
            <p class="muted small">Facebook shared these Pages with SocialSphere. Posts will go to the one you pick.</p>
          }
          <div class="options" role="radiogroup" [attr.aria-label]="c.platform === 'Instagram' ? 'Instagram accounts' : 'Facebook Pages'">
            @for (p of c.pages; track p.id) {
              <label class="option">
                <input type="radio" name="facebook-page" [value]="p.id" [checked]="picked() === p.id" (change)="picked.set(p.id)" />
                @if (c.platform === 'Instagram' && p.instagramUsername) {
                  <span><strong>{{ '@' + p.instagramUsername }}</strong> <span class="muted small">via the Page {{ p.name }}</span></span>
                } @else {
                  <span><strong>{{ p.name }}</strong> <span class="muted small mono">{{ p.id }}</span></span>
                }
              </label>
            }
          </div>
          <div class="row">
            <button class="primary" (click)="connectPicked()" [disabled]="!picked() || connecting()">
              {{ connecting() ? 'Connecting…' : c.platform === 'Instagram' ? 'Connect this account' : 'Connect this Page' }}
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

      @if (admin && state.system(); as s) {
        <section class="card system">
          <h2>For administrators: publishing settings</h2>
          <div class="row">
            <span class="muted">Live publishing switch</span>
            @if (s.livePublishingEnabled) {
              <span class="badge ok">On</span>
            } @else {
              <span class="badge warn">Off: every publish is practice only</span>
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
          <div class="row">
            <span class="muted">Facebook login</span>
            @if (s.loginConfigurationUsed) {
              <span class="badge">Uses the configuration in <span class="mono">Meta:LoginConfigId</span>, which decides what Facebook asks for</span>
            } @else {
              <span class="badge">Asks for each permission by name</span>
            }
          </div>
          <div class="row">
            <span class="muted">Public picture address (Instagram posts)</span>
            @if (s.publicMediaConfigured) {
              <span class="badge ok">Set</span>
            } @else {
              <span class="badge warn">Not set: live Instagram posts can’t be sent</span>
            }
          </div>
          <p class="muted small">
            These are set on the server (appsettings / user-secrets), not here. See the README for
            <span class="mono">Meta:LivePublishingEnabled</span>, <span class="mono">Meta:AppId</span>,
            <span class="mono">Meta:AppSecret</span>, <span class="mono">Meta:PublicBaseUrl</span> and
            <span class="mono">Publishing:BackgroundEnabled</span>.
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
  /** The administrator panel is for whoever runs the service, so it only appears in development builds. */
  protected readonly admin = isDevMode();
  protected readonly state = inject(AccountStateService);
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);
  private readonly access = inject(FeatureAccessService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);

  /** What Facebook offered after "Connect with Facebook / Instagram", while the person picks one (several only). */
  protected readonly choosing = signal<{ platform: SocialPlatform; session: string; pages: FacebookPageChoice[] } | null>(null);
  protected readonly picked = signal<string | null>(null);
  protected readonly connecting = signal(false);

  ngOnInit(): void {
    this.state.refresh();
    this.finishFacebookLogin();
  }

  /**
   * Facebook sends the browser back here as /settings/accounts?facebook=<result> or ?instagram=<result>, with
   * &session=<id> when there is something to choose. The address holds only a short result word and a random session ID,
   * never a token. Act on it once, then take it out of the address bar.
   */
  private finishFacebookLogin(): void {
    const params = this.route.snapshot.queryParamMap;
    const platform: SocialPlatform | null = params.get('instagram') ? 'Instagram' : params.get('facebook') ? 'Facebook' : null;
    if (!platform) return;
    const result = params.get(platform.toLowerCase()) ?? '';
    const session = params.get('session');
    void this.router.navigate([], {
      queryParams: { facebook: null, instagram: null, session: null },
      queryParamsHandling: 'merge',
      replaceUrl: true,
    });

    const turning = this.access.take();
    if (result === 'choose' && session) {
      this.api.facebookLoginPages(session).subscribe({
        next: ({ pages, current }) => {
          // Turning on a feature: the account is chosen already, so go straight on with it and back to where the person was.
          const same = pages.find((p) => p.id === current);
          if (same && turning?.platform === platform) this.connect(session, same, turning);
          else if (pages.length === 1) this.connect(session, pages[0]);
          else if (pages.length > 1) {
            this.choosing.set({ platform, session, pages });
            this.picked.set(pages[0].id);
          } else this.toast.show(returnMessage(platform, 'nopages')!.text, 'warn');
        },
        error: (e) => this.toast.show(errorMessage(e), 'error'),
      });
      return;
    }

    const m = returnMessage(platform, result);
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

  /** The server saves whichever platform the login was started for, so only the session and Page are sent. */
  private connect(session: string, page: FacebookPageChoice, turning: TurningOn | null = null): void {
    this.connecting.set(true);
    this.api.selectFacebookPage(session, page.id).subscribe({
      next: (status) => {
        this.state.upsert(status);
        this.connecting.set(false);
        this.cancelChoose();
        if (turning) return this.turnedOn(status, turning);
        if (status.verification === 'Verified') {
          this.toast.show(`Connected to ${status.remoteName ?? status.displayName}.`, 'success');
        } else {
          this.toast.show(`Connected ${status.displayName}, but we couldn’t confirm it yet. See the notes on the card.`, 'warn');
        }
      },
      error: (e) => {
        this.connecting.set(false);
        this.toast.show(errorMessage(e), 'error');
      },
    });
  }

  /** Says whether the feature is on now, then goes back to the page that asked for it. */
  private turnedOn(status: AccountStatus, turning: TurningOn): void {
    const asked = status.features.filter((f) => turning.features.includes(f.key));
    const on = asked.filter((f) => f.on).map((f) => f.name);
    if (on.length === asked.length && on.length > 0) {
      this.toast.show(`${listed(on)} ${on.length === 1 && !/s$/.test(on[0]) ? 'is' : 'are'} on for ${status.platform}.`, 'success');
      if (turning.back !== '/settings/accounts') void this.router.navigateByUrl(turning.back);
    } else {
      const missing = asked.filter((f) => !f.on).map((f) => f.name);
      const still = `${listed(missing)} ${missing.length === 1 && !/s$/.test(missing[0]) ? 'is' : 'are'} still off`;
      // With a login configuration Facebook asks for everything in it or nothing, so what is missing was never asked for.
      const neverAsked = !!this.state.system()?.loginConfigurationUsed;
      this.toast.show(
        this.admin && asked.some((f) => f.missing?.length) ? `${still}, because ${neverAsked ? 'your Meta app doesn’t ask for the permissions yet' : 'Facebook didn’t give the permissions'}. The card below lists what to add. Everything else keeps working.`
        : neverAsked ? `${still}. Facebook doesn’t offer this to SocialSphere yet. Everything else keeps working.`
        : `${still}: Facebook didn’t give us the permission. Choose Turn on again and keep every switch on in Facebook’s window.`,
        'warn',
      );
    }
  }
}

const listed = (names: string[]) => (names.length < 2 ? names.join('') : `${names.slice(0, -1).join(', ')} and ${names[names.length - 1]}`);
