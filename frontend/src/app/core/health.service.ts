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
    if (this.apiReachable() === false) return 'The SocialSphere API isn’t reachable. Start the backend (dotnet run) and retry.';
    const db = this.status()?.database;
    if (db && !db.configured) return 'No database connection string. Copy .env.example to .env and restart the API.';
    if (db && !db.connected) return `PostgreSQL isn’t reachable. Start it with “docker compose up -d”. ${db.error ?? ''}`.trim();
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
