import { Injectable } from '@angular/core';

/**
 * Carries what a visitor typed on the public site (their email, and the business name they tried out) to the sign-up
 * page, so they don't have to type it twice. It lives only in memory: nothing goes into the address bar, the browser's
 * storage or a cookie, and the sign-up page empties it as soon as it has read it.
 */
@Injectable({ providedIn: 'root' })
export class SignupSeedService {
  private email = '';
  private business = '';

  put(email: string, business = ''): void {
    this.email = email.trim().slice(0, 254);
    this.business = business.trim().slice(0, 120);
  }

  /** Hands over what was saved, once. */
  take(): { email: string; business: string } {
    const seed = { email: this.email, business: this.business };
    this.email = '';
    this.business = '';
    return seed;
  }
}
