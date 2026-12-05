import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { API_BASE_URL } from './api-config';
import { ApiService } from './api.service';

/**
 * Images are private: the API only serves them to the signed-in owner, which means an <img src> can't fetch them
 * (it wouldn't send the sign-in token). They are downloaded here with the token and shown from an object URL.
 * Each image is downloaded once and kept until sign-out.
 */
@Injectable({ providedIn: 'root' })
export class MediaService {
  private readonly api = inject(ApiService);
  private readonly base = inject(API_BASE_URL);
  private readonly cache = new Map<string, Promise<string>>();
  private readonly tickets = new Map<string, Promise<{ url: string; expires: number }>>();

  /** An address the browser can show right away for the named image. */
  objectUrl(name: string): Promise<string> {
    let hit = this.cache.get(name);
    if (!hit) {
      hit = firstValueFrom(this.api.imageBlob(name)).then((blob) => URL.createObjectURL(blob));
      this.cache.set(name, hit);
      hit.catch(() => this.cache.delete(name));   // a failed download can be tried again later
    }
    return hit;
  }

  /**
   * An address a <video> can play from. Video files can be big, so they are streamed rather than downloaded: the API
   * hands out a short-lived ticket instead of needing the sign-in token on the request. A ticket is reused until a
   * minute before it runs out, then a fresh one is asked for.
   */
  playUrl(name: string): Promise<string> {
    const now = Date.now();
    let hit = this.tickets.get(name);
    const make = () =>
      firstValueFrom(this.api.videoTicket(name)).then((t) => ({ url: this.resolve(t.url), expires: Date.parse(t.expiresAtUtc) }));
    if (!hit) {
      hit = make();
      this.tickets.set(name, hit);
      hit.catch(() => this.tickets.delete(name));
    }
    return hit.then((t) => {
      if (t.expires - 60_000 > now) return t.url;
      const fresh = make();
      this.tickets.set(name, fresh);
      fresh.catch(() => this.tickets.delete(name));
      return fresh.then((x) => x.url);
    });
  }

  /** The API hands back a path starting with /api; this puts the API's own address in front when the API is on another host. */
  private resolve(path: string): string {
    return new URL(path, new URL(this.base, location.origin)).href;
  }

  /** Releases an image that is gone or replaced. */
  forget(name: string): void {
    const hit = this.cache.get(name);
    this.cache.delete(name);
    this.tickets.delete(name);
    hit?.then((url) => URL.revokeObjectURL(url)).catch(() => undefined);
  }

  /** Called on sign-out so the next person on this browser can't see the previous person's pictures. */
  clear(): void {
    for (const name of [...this.cache.keys(), ...this.tickets.keys()]) this.forget(name);
  }
}
