import { Injectable, computed, inject, signal } from '@angular/core';
import { ApiService, errorMessage } from './api.service';
import { AccountStatus, FeatureKey, PLATFORMS, SocialPlatform, SystemStatus } from './models';

/** App-wide account and backend status, shared by the header, Accounts page and Create page. */
@Injectable({ providedIn: 'root' })
export class AccountStateService {
  private readonly api = inject(ApiService);

  readonly accounts = signal<AccountStatus[]>([]);
  readonly system = signal<SystemStatus | null>(null);
  readonly loaded = signal(false);
  readonly backendError = signal<string | null>(null);

  readonly anyLive = computed(() => this.accounts().some((a) => a.publishMode === 'Live'));
  readonly allDemo = computed(() => this.accounts().every((a) => !a.configured));

  account(platform: SocialPlatform) {
    return computed(() => this.accounts().find((a) => a.platform === platform));
  }

  /** True when the account's owner has allowed this. Reads signals, so it can be used in computed values and templates. */
  has(platform: SocialPlatform, feature: FeatureKey): boolean {
    return !!this.accounts().find((a) => a.platform === platform)?.features?.some((f) => f.key === feature && f.on);
  }

  isLive(platform: SocialPlatform): boolean {
    return this.accounts().find((a) => a.platform === platform)?.publishMode === 'Live';
  }

  refresh(): void {
    this.api.getAccounts().subscribe({
      next: (list) => {
        this.accounts.set(list);
        this.loaded.set(true);
        this.backendError.set(null);
      },
      error: (e) => {
        this.loaded.set(true);
        this.backendError.set(errorMessage(e));
      },
    });
    this.api.system().subscribe({ next: (s) => this.system.set(s), error: () => this.system.set(null) });
  }

  /** Forgets the previous user's data when someone signs out. */
  reset(): void {
    this.accounts.set([]);
    this.system.set(null);
    this.loaded.set(false);
    this.backendError.set(null);
  }

  upsert(status: AccountStatus): void {
    this.accounts.update((list) => {
      const others = list.filter((a) => a.platform !== status.platform);
      return [...others, status].sort((a, b) => PLATFORMS.indexOf(a.platform) - PLATFORMS.indexOf(b.platform));
    });
  }
}
