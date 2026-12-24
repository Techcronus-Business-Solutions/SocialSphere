import { Injectable, inject, signal } from '@angular/core';
import { ApiService, errorMessage } from './api.service';
import { FeatureKey, SocialPlatform } from './models';
import { ToastService } from './toast.service';

/** What was being turned on, and the page to go back to afterwards. */
export interface TurningOn {
  platform: SocialPlatform;
  features: FeatureKey[];
  back: string;
}

const KEY = 'socialsphere.turning-on';

/**
 * "Turn on": asks the account's owner on Facebook for the extra access one feature needs, then brings them back to the page
 * they started from. Every feature is asked for separately, so nobody has to allow more than they use.
 */
@Injectable({ providedIn: 'root' })
export class FeatureAccessService {
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);

  /** The feature whose Facebook page is being opened. */
  readonly opening = signal<string | null>(null);

  turnOn(platform: SocialPlatform, features: FeatureKey[], back = location.pathname + location.search): void {
    if (this.opening()) return;
    this.opening.set(`${platform}:${features.join()}`);
    this.api.startFacebookLogin(platform, features).subscribe({
      next: ({ url }) => {
        // Only ever leave for Facebook itself, whatever the server answered.
        if (!/^https:\/\/www\.facebook\.com\//.test(url)) return this.failed('We couldn’t open Facebook. Please try again.');
        this.remember({ platform, features, back });
        window.location.assign(url);
      },
      error: (e) => this.failed(errorMessage(e)),
    });
  }

  /** What was being turned on before the trip to Facebook. Can be read once. */
  take(): TurningOn | null {
    try {
      const raw = sessionStorage.getItem(KEY);
      sessionStorage.removeItem(KEY);
      const t = raw ? (JSON.parse(raw) as TurningOn) : null;
      return t && typeof t.back === 'string' && /^\/(?!\/)/.test(t.back) ? t : null;
    } catch {
      return null;
    }
  }

  private remember(t: TurningOn): void {
    try {
      sessionStorage.setItem(KEY, JSON.stringify(t));
    } catch {
      // Without it the person simply lands on the Social accounts page.
    }
  }

  private failed(message: string): void {
    this.opening.set(null);
    this.toast.show(message, 'error');
  }
}
