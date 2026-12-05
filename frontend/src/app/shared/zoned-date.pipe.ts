import { Pipe, PipeTransform, inject } from '@angular/core';
import { AuthService } from '../core/auth.service';
import { safeZone } from '../core/time';

/**
 * Formats an instant in the signed-in user's time zone and says which zone it is ("Dec 1, 2026, 8:30 AM GMT+5:30"),
 * so a time never silently changes to whatever zone the browser happens to be in.
 */
@Pipe({ name: 'zonedDate' })
export class ZonedDatePipe implements PipeTransform {
  private readonly auth = inject(AuthService);

  transform(iso: string | null | undefined, zone?: string | null): string {
    if (!iso) return '';
    return new Intl.DateTimeFormat('en-US', {
      timeZone: safeZone(zone ?? this.auth.user()?.timeZone),
      year: 'numeric', month: 'short', day: 'numeric',
      hour: 'numeric', minute: '2-digit',
      timeZoneName: 'shortOffset',
    }).format(new Date(iso));
  }
}
