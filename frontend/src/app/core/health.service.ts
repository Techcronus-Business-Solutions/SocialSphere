import { HttpClient } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { API_BASE_URL } from './api-config';

export interface HealthStatus {
  api: string;
  database: { configured: boolean; connected: boolean; provider: string; users: number | null; error: string | null };
  environment: string;
  utcNow: string;
}

/** Checks that the API and PostgreSQL are reachable, for the shell's status indicator. */
@Injectable({ providedIn: 'root' })
export class HealthService {
  private readonly http = inject(HttpClient);
  private readonly base = inject(API_BASE_URL);

  readonly status = signal<HealthStatus | null>(null);
  readonly apiReachable = signal<boolean | null>(null);
  readonly checking = signal(false);

  readonly dbConnected = computed(() => this.status()?.database.connected ?? false);
  readonly problem = computed<string | null>(() => {
    if (this.apiReachable() === false) return 'We can’t reach SocialSphere right now. Check your internet connection, then try again.';
    const db = this.status()?.database;
    // The reason (missing settings, database down) is for whoever runs the service: it is in the server log, not on screen.
    if (db && (!db.configured || !db.connected)) return 'SocialSphere is having trouble right now. Please try again in a few minutes.';
    return null;
  });

  check(): void {
    this.checking.set(true);
    this.http.get<HealthStatus>(`${this.base}/health`).subscribe({
      next: (s) => {
        this.status.set(s);
        this.apiReachable.set(true);
        this.checking.set(false);
      },
      error: () => {
        this.apiReachable.set(false);
        this.checking.set(false);
      },
    });
  }
}
