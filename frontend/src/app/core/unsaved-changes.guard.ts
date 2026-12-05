import { CanDeactivateFn } from '@angular/router';

/** Pages that can hold unsaved edits implement this. */
export interface HasUnsavedChanges {
  hasUnsavedChanges(): boolean;
}

/** Asks before leaving a page with unsaved edits, so nothing is lost by a stray click on the menu. */
export const unsavedChangesGuard: CanDeactivateFn<HasUnsavedChanges> = (page) =>
  !page.hasUnsavedChanges() || confirm('You have unsaved changes. Leave this page and discard them?');
