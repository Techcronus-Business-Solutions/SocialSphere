import { Injectable, inject, signal } from '@angular/core';
import { MatSnackBar } from '@angular/material/snack-bar';
import { Observable, map } from 'rxjs';

export type ToastKind = 'success' | 'info' | 'warn' | 'error';

/** An optional button on a toast that opens an address in a new tab. */
export interface ToastLink {
  label: string;
  url: string;
}

/**
 * Stands in for a message signal. set(text) shows a toast and remembers the text; calling it reads the text back, so a
 * template can still ask "is there an error right now?". set(null) clears the text but leaves a toast to go away by itself.
 */
export interface ToastSlot {
  (): string | null;
  set(message: string | null): void;
}

/** Seconds a message stays up. Errors stay longest; a toast with a link gets a few seconds more. */
const SECONDS: Record<ToastKind, number> = { success: 4, info: 5, warn: 7, error: 8 };
const LINK_EXTRA_SECONDS = 4;
/** How long a question waits for an answer before it counts as "no". */
const QUESTION_MS = 10000;

/**
 * Toast messages, shown at the bottom of the screen. They replace the browser's own pop-up boxes (alert and confirm)
 * and the in-page banners that report what just happened. Only one toast shows at a time: a newer one replaces the
 * older one.
 */
@Injectable({ providedIn: 'root' })
export class ToastService {
  private readonly snackBar = inject(MatSnackBar);

  /** Shows a short message that goes away by itself. With a link, the button opens it in a new tab. */
  show(message: string, kind: ToastKind = 'info', link?: ToastLink): void {
    const ref = this.snackBar.open(message, link?.label ?? 'Dismiss', {
      duration: (SECONDS[kind] + (link ? LINK_EXTRA_SECONDS : 0)) * 1000,
      panelClass: ['toast', `toast-${kind}`],
      horizontalPosition: 'center',
      verticalPosition: 'bottom',
    });
    if (link) ref.onAction().subscribe(() => window.open(link.url, '_blank', 'noopener,noreferrer'));
  }

  /**
   * A drop-in for a message signal in a component: `error = toast.slot('error')` keeps every `error.set(text)` call
   * and every `error()` read working, but setting text now also shows it as a toast.
   */
  slot(kind: ToastKind): ToastSlot {
    const current = signal<string | null>(null);
    const slot = (() => current()) as ToastSlot;
    slot.set = (message) => {
      current.set(message);
      if (message) this.show(message, kind);
    };
    return slot;
  }

  /**
   * Asks a yes or no question. The toast has one button: pressing it answers yes (emits true). Letting the toast time
   * out, or anything else replacing it, answers no (emits false), so nothing destructive happens by accident.
   */
  confirm(message: string, actionLabel: string): Observable<boolean> {
    const ref = this.snackBar.open(message, actionLabel, {
      duration: QUESTION_MS,
      panelClass: ['toast', 'toast-question'],
      horizontalPosition: 'center',
      verticalPosition: 'bottom',
    });
    return ref.afterDismissed().pipe(map((result) => result.dismissedByAction));
  }
}
