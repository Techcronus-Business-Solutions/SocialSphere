import { Injectable, computed, inject, signal } from '@angular/core';
import { ApiService, errorMessage } from './api.service';
import { AdvisorResult } from './models';

export type AdvisorDays = 14 | 30;

/**
 * Keeps the Growth Advisor's advice for the session, so coming back to the page doesn't ask for it again (and doesn't
 * spend another AI request). "Refresh" asks again. Everything is forgotten on sign-out.
 */
@Injectable({ providedIn: 'root' })
export class AdvisorStateService {
  private readonly api = inject(ApiService);

  readonly days = signal<AdvisorDays>(30);
  readonly loading = signal(false);
  readonly error = signal<string | null>(null);

  private readonly cache = signal<Partial<Record<AdvisorDays, AdvisorResult>>>({});
  /** The advice for the chosen period, if it has been generated this session. */
  readonly result = computed(() => this.cache()[this.days()] ?? null);

  private seq = 0;

  /** Generates the advice for the chosen period unless it is already here or on its way. */
  ensure(): void {
    if (!this.result() && !this.loading()) this.generate();
  }

  setDays(days: AdvisorDays): void {
    if (days === this.days()) return;
    this.days.set(days);
    this.error.set(null);
    if (this.cache()[days]) {
      // Anything still on its way for the other period is no longer wanted.
      this.seq++;
      this.loading.set(false);
    } else {
      this.generate();
    }
  }

  generate(): void {
    const days = this.days();
    const mine = ++this.seq;
    this.loading.set(true);
    this.error.set(null);
    this.api.advisorGenerate(days).subscribe({
      next: (r) => {
        if (mine !== this.seq) return;
        this.cache.update((c) => ({ ...c, [days]: r }));
        this.loading.set(false);
      },
      error: (e) => {
        if (mine !== this.seq) return;
        this.error.set(errorMessage(e));
        this.loading.set(false);
      },
    });
  }

  reset(): void {
    this.seq++;
    this.cache.set({});
    this.days.set(30);
    this.loading.set(false);
    this.error.set(null);
  }
}
