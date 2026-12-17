import { inject } from '@angular/core';
import { CanDeactivateFn } from '@angular/router';
import { ToastService } from './toast.service';

/** Pages that can hold unsaved edits implement this. */
export interface HasUnsavedChanges {
  hasUnsavedChanges(): boolean;
}

/**
 * Asks before leaving a page with unsaved edits, so nothing is lost by a stray click on the menu. The question is a
 * toast: press "Discard and leave" to go on, or ignore it to stay on the page.
 */
export const unsavedChangesGuard: CanDeactivateFn<HasUnsavedChanges> = (page) => {
  const toast = inject(ToastService);
  return !page.hasUnsavedChanges() || toast.confirm('You have unsaved changes. Leave this page and discard them?', 'Discard and leave');
};
