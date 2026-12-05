import { Component, OnInit, inject } from '@angular/core';
import { AccountStateService } from '../../core/account-state.service';
import { AccountCardComponent } from './account-card.component';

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
    .system .row { display: grid; grid-template-columns: 300px auto; justify-items: start; }
    @media (max-width: 520px) { .grid { grid-template-columns: 1fr; } }
  `,
})
export class AccountsPage implements OnInit {
  protected readonly state = inject(AccountStateService);

  ngOnInit(): void {
    this.state.refresh();
  }
}
