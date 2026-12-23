import { Injectable, computed, inject, signal } from '@angular/core';
import { ApiService } from './api.service';
import { AuthService } from './auth.service';
import { Plan, PlanLimits } from './models';

/**
 * The list of plans (public, loaded once) and the signed-in user's own plan taken from it.
 * Pages use this to show what a plan allows; the server is what actually enforces it.
 */
@Injectable({ providedIn: 'root' })
export class PlanStateService {
  private readonly api = inject(ApiService);
  private readonly auth = inject(AuthService);

  readonly catalog = signal<Plan[] | null>(null);
  readonly failed = signal(false);
  private loading = false;

  /** The plan the signed-in user is on, once the list has loaded. */
  readonly current = computed<Plan | null>(() => {
    const user = this.auth.user();
    return user ? (this.catalog()?.find((p) => p.tier === user.plan) ?? null) : null;
  });

  /** The biggest video a person can upload (the smallest plan's size until the plan list has loaded). */
  readonly maxVideoMb = computed(() => this.current()?.limits.maxVideoMb ?? 25);

  /** The most slides a story can have (the smallest plan's until the plan list has loaded). */
  readonly maxSlides = computed(() => this.current()?.limits.slidesPerStory ?? 3);

  /** The next plan up, if there is one, for "upgrade to ..." hints. */
  readonly nextPlan = computed<Plan | null>(() => {
    const cur = this.current();
    const all = this.catalog();
    if (!cur || !all) return null;
    return [...all].sort((a, b) => a.priceMonthlyUsd - b.priceMonthlyUsd).find((p) => p.priceMonthlyUsd > cur.priceMonthlyUsd) ?? null;
  });

  /** How many ideas the Content Studio may write at once (4 until the plan list has loaded). */
  readonly maxIdeas = computed(() => this.current()?.limits.ideasPerGeneration ?? 4);

  load(force = false): void {
    if (this.loading || (this.catalog() && !force)) return;
    this.loading = true;
    this.failed.set(false);
    this.api.plans().subscribe({
      next: (plans) => {
        this.loading = false;
        this.catalog.set(plans);
      },
      error: () => {
        this.loading = false;
        this.failed.set(true);
      },
    });
  }
}

/** "30 days", "1 day", "1,500". Small helpers for showing limits. */
export const fmt = (n: number): string => n.toLocaleString('en-US');

export function priceLabel(usd: number): string {
  return usd === 0 ? 'Free' : `$${usd.toLocaleString('en-US')}`;
}

/** One line in a plan's list of rights: the sentence to show, and whether the plan has it (an "off" line is shown dimmed). */
export interface Right {
  key: string;
  text: (l: PlanLimits) => string;
  on: (l: PlanLimits) => boolean;
}

const always = () => true;

/** What each plan includes, in the order the pages show it. */
export const RIGHTS: Right[] = [
  { key: 'posts', text: (l) => `${fmt(l.posts)} posts you can keep`, on: always },
  { key: 'campaigns', text: (l) => `${fmt(l.campaigns)} campaigns`, on: always },
  { key: 'pictures', text: (l) => `${fmt(l.pictures)} pictures stored`, on: always },
  { key: 'videos', text: (l) => `${fmt(l.videos)} videos stored, up to ${fmt(l.maxVideoMb)} MB each`, on: always },
  { key: 'stories', text: (l) => `${fmt(l.stories)} stories, up to ${fmt(l.slidesPerStory)} slides each`, on: always },
  { key: 'scheduledPosts', text: (l) => `${fmt(l.scheduledPosts)} posts scheduled at once`, on: always },
  { key: 'scheduleDays', text: (l) => `Schedule up to ${fmt(l.scheduleDays)} days ahead`, on: always },
  { key: 'ideas', text: (l) => `${fmt(l.ideasPerGeneration)} AI ideas per request`, on: always },
  { key: 'ai', text: (l) => `${fmt(l.aiRequestsPerTenMinutes)} AI requests every 10 minutes`, on: always },
  { key: 'live', text: (l) => (l.livePublishing ? 'Post to your Facebook and Instagram accounts' : 'Practice publishing (nothing is posted)'), on: (l) => l.livePublishing },
];
