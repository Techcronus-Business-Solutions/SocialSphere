import { Injectable, computed, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { Observable, tap } from 'rxjs';
import { AccountStateService } from './account-state.service';
import { ApiService } from './api.service';
import { MediaService } from './media.service';
import { AdvisorStateService } from './advisor-state.service';
import { StoryStateService } from './story-state.service';
import { StudioStateService } from './studio-state.service';
import { LoginResponse, RegisterRequest, User } from './models';

const STORAGE_KEY = 'socialsphere.session';

interface Session {
  token: string;
  expiresAt: string;
  user: User;
}

export type SignOutReason = 'signed-out' | 'expired' | 'invalid';

/**
 * Holds the signed-in user and their login token. The token lives in localStorage so a refresh keeps the
 * session; it expires on the server (see Jwt:ExpiryMinutes) and the app signs out as soon as that happens.
 * Passwords are only ever sent to POST /api/auth/login and are never stored.
 */
@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly api = inject(ApiService);
  private readonly router = inject(Router);
  private readonly accountState = inject(AccountStateService);
  private readonly studioState = inject(StudioStateService);
  private readonly storyState = inject(StoryStateService);
  private readonly advisorState = inject(AdvisorStateService);
  private readonly media = inject(MediaService);

  private readonly session = signal<Session | null>(this.read());
  private expiryTimer: ReturnType<typeof setTimeout> | undefined;

  readonly user = computed(() => this.session()?.user ?? null);
  readonly token = computed(() => this.session()?.token ?? null);

  constructor() {
    this.scheduleExpiry();
  }

  /** True while a session exists and its expiry time hasn't passed. */
  isAuthenticated(): boolean {
    const s = this.session();
    return !!s && Date.parse(s.expiresAt) > Date.now();
  }

  login(email: string, password: string): Observable<LoginResponse> {
    return this.api.login(email, password).pipe(tap((r) => this.start(r)));
  }

  /** Creates an account and signs it in. The password is sent once, to POST /api/auth/register, and never stored. */
  register(body: RegisterRequest): Observable<LoginResponse> {
    return this.api.register(body).pipe(tap((r) => this.start(r)));
  }

  demoLogin(): Observable<LoginResponse> {
    return this.api.demoLogin().pipe(tap((r) => this.start(r)));
  }

  /** Re-checks the session with the server and refreshes the user's details. */
  refreshUser(): void {
    this.api.me().subscribe({
      next: (user) => {
        const s = this.session();
        if (s) this.store({ ...s, user });
      },
      // 401s are handled centrally by the interceptor; other errors (server down) leave the session alone.
      error: () => undefined,
    });
  }

  signOut(reason: SignOutReason = 'signed-out'): void {
    this.clear();
    this.accountState.reset();
    this.studioState.reset();
    this.storyState.reset();
    this.advisorState.reset();
    this.media.clear();
    void this.router.navigate(['/login'], { queryParams: { reason } });
  }

  /** Called when the server rejects the token. Ignored if the user already signed out. */
  handleRejectedToken(code: string | undefined): void {
    if (!this.session()) return;
    this.signOut(code === 'token_expired' ? 'expired' : 'invalid');
  }

  private start(r: LoginResponse): void {
    this.store({ token: r.token, expiresAt: r.expiresAt, user: r.user });
  }

  private store(s: Session): void {
    this.session.set(s);
    try {
      localStorage.setItem(STORAGE_KEY, JSON.stringify(s));
    } catch {
      /* private mode or storage disabled: the session just won't survive a refresh */
    }
    this.scheduleExpiry();
  }

  private clear(): void {
    clearTimeout(this.expiryTimer);
    this.session.set(null);
    try {
      localStorage.removeItem(STORAGE_KEY);
    } catch {
      /* ignore */
    }
  }

  private read(): Session | null {
    try {
      const raw = localStorage.getItem(STORAGE_KEY);
      if (!raw) return null;
      const s = JSON.parse(raw) as Session;
      return s?.token && s.expiresAt && s.user && Date.parse(s.expiresAt) > Date.now() ? s : null;
    } catch {
      return null;
    }
  }

  /** Signs out on its own when the login runs out, even if the user is idle on a page. */
  private scheduleExpiry(): void {
    clearTimeout(this.expiryTimer);
    const s = this.session();
    if (!s) return;
    const ms = Date.parse(s.expiresAt) - Date.now();
    if (ms <= 0) return this.signOut('expired');
    // setTimeout can't wait longer than ~24.8 days; logins last hours.
    this.expiryTimer = setTimeout(() => this.signOut('expired'), Math.min(ms, 2_147_000_000));
  }
}
