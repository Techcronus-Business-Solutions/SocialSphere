import { BreakpointObserver } from '@angular/cdk/layout';
import { Component, OnInit, computed, inject, isDevMode, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatDividerModule } from '@angular/material/divider';
import { MatIconModule } from '@angular/material/icon';
import { MatListModule } from '@angular/material/list';
import { MatMenuModule } from '@angular/material/menu';
import { MatSidenavModule } from '@angular/material/sidenav';
import { MatToolbarModule } from '@angular/material/toolbar';
import { MatTooltipModule } from '@angular/material/tooltip';
import { ActivatedRoute, NavigationEnd, Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { filter, map } from 'rxjs';
import { environment } from '../../environments/environment';
import { AccountStateService } from '../core/account-state.service';
import { AuthService } from '../core/auth.service';
import { HealthService } from '../core/health.service';
import { SERVER_VERSION } from '../core/models';
import { PlanStateService } from '../core/plan-state.service';

interface NavItem {
  path: string;
  label: string;
  icon: string;
}

/** App shell: side navigation, top bar with page title and account status, and system-status banners. */
@Component({
  selector: 'app-shell',
  imports: [
    RouterOutlet, RouterLink, RouterLinkActive,
    MatSidenavModule, MatToolbarModule, MatListModule, MatMenuModule, MatIconModule, MatButtonModule, MatDividerModule, MatTooltipModule,
  ],
  templateUrl: './shell.component.html',
  styleUrl: './shell.component.scss',
})
export class ShellComponent implements OnInit {
  protected readonly state = inject(AccountStateService);
  protected readonly health = inject(HealthService);
  protected readonly auth = inject(AuthService);
  protected readonly plans = inject(PlanStateService);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);

  protected readonly appName = environment.appName;

  protected readonly mainNav: NavItem[] = [
    { path: '/dashboard', label: 'Dashboard', icon: 'space_dashboard' },
    { path: '/studio', label: 'AI Content Studio', icon: 'auto_awesome' },
    { path: '/calendar', label: 'Content Calendar', icon: 'calendar_month' },
    { path: '/inbox', label: 'Inbox', icon: 'forum' },
    { path: '/analytics', label: 'Analytics', icon: 'monitoring' },
    { path: '/profiles', label: 'Profiles', icon: 'badge' },
    // Growth Advisor is switched off for now (planned for a later release). To bring it back, uncomment this line, the
    // /advisor route in app.routes.ts, and the two links in dashboard.page.html and analytics.page.html.
    // { path: '/advisor', label: 'Growth Advisor', icon: 'tips_and_updates' },
  ];
  protected readonly secondaryNav: NavItem[] = [
    { path: '/settings/accounts', label: 'Social accounts', icon: 'link' },
    { path: '/settings/plan', label: 'Plan & usage', icon: 'workspace_premium' },
    { path: '/publish-log', label: 'Publish log', icon: 'history' },
  ];

  /** In development the app picks up changes by itself and the server doesn't, which is easy to forget. Customers never see this. */
  protected readonly oldServer = computed(() => { const s = this.state.system(); return isDevMode() && !!s && (s.serverVersion ?? 0) < SERVER_VERSION; });

  /** Tablet/phone widths: navigation becomes an overlay drawer. */
  protected readonly compact = toSignal(
    inject(BreakpointObserver).observe('(max-width: 959.98px)').pipe(map((r) => r.matches)),
    { initialValue: false },
  );
  protected readonly drawerOpen = signal(false);
  protected readonly sidenavOpened = computed(() => !this.compact() || this.drawerOpen());

  protected readonly heading = toSignal(
    this.router.events.pipe(
      filter((e) => e instanceof NavigationEnd),
      map(() => this.currentHeading()),
    ),
    { initialValue: this.currentHeading() },
  );

  protected readonly initials = computed(() => {
    const name = this.auth.user()?.displayName?.trim() ?? '';
    const parts = name.split(/\s+/).filter(Boolean);
    return ((parts[0]?.[0] ?? '') + (parts.length > 1 ? parts[parts.length - 1][0] : '')).toUpperCase() || '?';
  });

  ngOnInit(): void {
    this.health.check();
    this.state.refresh();
    this.auth.refreshUser();
    this.plans.load();
  }

  protected onNavigate(): void {
    if (this.compact()) this.drawerOpen.set(false);
  }

  protected retry(): void {
    this.health.check();
    this.state.refresh();
  }

  private currentHeading(): string {
    let r = this.route.snapshot;
    while (r.firstChild) r = r.firstChild;
    return (r.data['heading'] as string | undefined) ?? '';
  }
}
