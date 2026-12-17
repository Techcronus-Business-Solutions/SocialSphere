import { DatePipe } from '@angular/common';
import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { ApiService, errorMessage } from '../../core/api.service';
import { AuthService } from '../../core/auth.service';
import { Plan, PlanLimits, PlanStatus, PlanTier, UsageItem } from '../../core/models';
import { PlanStateService, RIGHTS, Right, fmt, priceLabel } from '../../core/plan-state.service';
import { ToastService } from '../../core/toast.service';

const TIER_ORDER: PlanTier[] = ['Demo', 'Enterprise', 'Organization'];

/** The limit a usage row is measured against on another plan. */
const LIMIT_OF: Record<UsageItem['key'], (l: PlanLimits) => number> = {
  posts: (l) => l.posts,
  scheduledPosts: (l) => l.scheduledPosts,
  campaigns: (l) => l.campaigns,
  pictures: (l) => l.pictures,
  videos: (l) => l.videos,
  stories: (l) => l.stories,
  ai: (l) => l.aiRequestsPerTenMinutes,
};

/** "Plan & usage": what the current plan includes, how much is used, and a simulated way to switch plans. */
@Component({
  selector: 'app-plan-page',
  imports: [DatePipe, FormsModule, MatButtonModule, MatIconModule, MatProgressSpinnerModule],
  templateUrl: './plan.page.html',
  styleUrl: './plan.page.scss',
})
export class PlanPage implements OnInit {
  private readonly api = inject(ApiService);
  private readonly auth = inject(AuthService);
  private readonly toast = inject(ToastService);
  protected readonly plans = inject(PlanStateService);

  protected readonly status = signal<PlanStatus | null>(null);
  protected readonly loading = signal(true);
  protected readonly error = signal<string | null>(null);
  protected readonly notice = this.toast.slot('success');

  /** The plan the person is thinking about switching to (shows the confirmation), and what they've ticked. */
  protected readonly target = signal<PlanTier | null>(null);
  protected readonly understood = signal(false);
  protected readonly saving = signal(false);

  protected readonly rights = RIGHTS;
  protected readonly fmt = fmt;
  protected readonly priceLabel = priceLabel;

  protected readonly current = computed(() => this.status()?.plan ?? null);
  protected readonly targetPlan = computed<Plan | null>(() => this.plans.catalog()?.find((p) => p.tier === this.target()) ?? null);

  /** Things the person already has more of than the target plan allows. They are kept; they just can't add more. */
  protected readonly overTarget = computed(() => {
    const t = this.targetPlan();
    const s = this.status();
    if (!t || !s) return [];
    return s.usage.filter((u) => u.key !== 'ai' && u.used > LIMIT_OF[u.key](t.limits)).map((u) => ({ label: u.label.toLowerCase(), used: u.used, limit: LIMIT_OF[u.key](t.limits) }));
  });

  ngOnInit(): void {
    this.plans.load();
    this.refresh();
  }

  protected refresh(): void {
    this.loading.set(true);
    this.error.set(null);
    this.api.myPlan().subscribe({
      next: (s) => {
        this.status.set(s);
        this.loading.set(false);
      },
      error: (e) => {
        this.error.set(errorMessage(e));
        this.loading.set(false);
      },
    });
  }

  protected percent(u: UsageItem): number {
    return u.limit > 0 ? Math.min(100, Math.round((u.used / u.limit) * 100)) : 0;
  }

  protected level(u: UsageItem): 'ok' | 'warn' | 'bad' {
    const p = u.limit > 0 ? u.used / u.limit : 0;
    return p >= 1 ? 'bad' : p >= 0.8 ? 'warn' : 'ok';
  }

  protected direction(p: Plan): 'upgrade' | 'downgrade' | 'same' {
    const cur = this.current();
    if (!cur || cur.tier === p.tier) return 'same';
    return TIER_ORDER.indexOf(p.tier) > TIER_ORDER.indexOf(cur.tier) ? 'upgrade' : 'downgrade';
  }

  protected rightText(r: Right, p: Plan): string {
    return r.text(p.limits);
  }

  protected rightOn(r: Right, p: Plan): boolean {
    return r.on(p.limits);
  }

  protected startSwitch(p: Plan): void {
    this.notice.set(null);
    this.error.set(null);
    this.understood.set(false);
    this.target.set(p.tier);
  }

  protected cancelSwitch(): void {
    this.target.set(null);
  }

  protected confirmSwitch(): void {
    const t = this.target();
    if (!t) return;
    const paid = t !== 'Demo';
    if (paid && !this.understood()) return;
    this.saving.set(true);
    this.error.set(null);
    this.api.changePlan(t, paid && this.understood()).subscribe({
      next: (s) => {
        this.saving.set(false);
        this.status.set(s);
        this.target.set(null);
        this.notice.set(`You’re now on the ${s.plan.name} plan. Nothing was charged: billing is simulated in this demo.`);
        this.auth.refreshUser();
      },
      error: (e) => {
        this.saving.set(false);
        this.error.set(errorMessage(e));
      },
    });
  }
}
