import { Component, computed, inject, input, output, signal } from '@angular/core';
import { MatIconModule } from '@angular/material/icon';
import { AccountStateService } from '../../core/account-state.service';
import { ApiService, errorMessage } from '../../core/api.service';
import { Post } from '../../core/models';
import { ToastService } from '../../core/toast.service';
import { TurnOnComponent } from '../../shared/turn-on.component';
import { ZonedDatePipe } from '../../shared/zoned-date.pipe';

/**
 * A post that is on Facebook or Instagram: where it is and what can still be done with it. Facebook lets apps change the text;
 * Instagram doesn't, so there the way to change something is to delete the post and publish it again. Said plainly, with what is
 * lost, before anything is deleted.
 */
@Component({
  selector: 'app-live-post',
  imports: [MatIconModule, ZonedDatePipe, TurnOnComponent],
  template: `
    @let p = post();
    @if (p.live; as live) {
      @if (live.removedAtUtc) {
        <p class="line"><mat-icon aria-hidden="true">delete</mat-icon><span>Deleted from {{ p.platform }} on {{ live.removedAtUtc | zonedDate }}. This copy stays here until you remove it.</span></p>
      } @else {
        <p class="line on">
          <mat-icon aria-hidden="true">check_circle</mat-icon>
          <span>Since {{ p.publishedAtUtc | zonedDate }}@if (live.editedAtUtc) {, text changed {{ live.editedAtUtc | zonedDate }}}</span>
          @if (live.link) { <a class="btn" [href]="live.link" target="_blank" rel="noopener noreferrer"><mat-icon aria-hidden="true">open_in_new</mat-icon>View the post</a> }
        </p>

        @if (step() === null) {
          <div class="row">
            @if (live.canEdit) { <button type="button" class="primary" (click)="editText.emit()" [disabled]="busy()"><mat-icon aria-hidden="true">edit</mat-icon>Change the text</button> }
            @else if (live.canDelete) { <button type="button" (click)="step.set('again')" [disabled]="busy()"><mat-icon aria-hidden="true">edit</mat-icon>Change it and post again</button> }
            @if (live.canSwitchComments && canComments()) {
              <button type="button" (click)="switchComments(live.commentsOff)" [disabled]="busy()"><mat-icon aria-hidden="true">{{ live.commentsOff ? 'chat' : 'comments_disabled' }}</mat-icon>{{ live.commentsOff ? 'Turn comments on' : 'Turn comments off' }}</button>
            }
            @if (live.canDelete) { <button type="button" class="danger" (click)="step.set('delete')" [disabled]="busy()"><mat-icon aria-hidden="true">delete</mat-icon>Delete from {{ p.platform }}</button> }
          </div>
          @if (p.platform === 'Instagram') { <p class="small muted">Instagram doesn’t let any app change a caption or picture after posting. You can change the caption in the Instagram app: open the post, tap the three dots, then Edit.</p> }
        } @else if (p.platform === 'Instagram' && !canDelete()) {
          <app-turn-on platform="Instagram" feature="delete" heading="Allow deleting posts first" text="Instagram asks you to allow this separately. You come back here afterwards." />
          <div class="row"><button type="button" (click)="step.set(null)">Cancel</button></div>
        } @else {
          <div class="alert warn" role="group" [attr.aria-label]="step() === 'again' ? 'Confirm posting again' : 'Confirm deleting'">
            <strong>{{ step() === 'again' ? 'Delete it from ' + p.platform + ' and make it a draft again?' : 'Delete this post from ' + p.platform + '?' }}</strong>
            <span>Its likes and comments are lost, and this can’t be undone.@if (step() === 'again') { You can then change anything and publish it as a new post. }</span>
            <div class="row">
              <button type="button" class="danger" (click)="remove(step() === 'again')" [disabled]="busy()">{{ busy() ? 'Deleting…' : step() === 'again' ? 'Delete it and open the draft' : 'Yes, delete it' }}</button>
              <button type="button" (click)="step.set(null)" [disabled]="busy()">Keep it</button>
            </div>
          </div>
        }
      }
    }
  `,
  styles: `
    :host { display: grid; gap: 12px; }
    .line { display: flex; gap: 8px; align-items: center; flex-wrap: wrap; }
    .line > span { flex: 1 1 0; min-width: 150px; }
    .line .btn { margin-left: auto; }
    .line.on mat-icon { color: var(--ok); }
    .alert .row { margin-top: 6px; }
    mat-icon { font-size: 18px; width: 18px; height: 18px; flex: none; }
    .line mat-icon { font-size: 20px; width: 20px; height: 20px; }
  `,
})
export class LivePostComponent {
  private readonly api = inject(ApiService);
  private readonly accounts = inject(AccountStateService);
  private readonly toast = inject(ToastService);

  readonly post = input.required<Post>();
  /** The person wants to change the text of a Facebook post. */
  readonly editText = output<void>();
  /** The post changed on the channel, or is a draft again. */
  readonly changed = output<Post>();

  protected readonly step = signal<'delete' | 'again' | null>(null);
  protected readonly busy = signal(false);
  protected readonly canComments = computed(() => this.accounts.has('Instagram', 'comments'));
  protected readonly canDelete = computed(() => this.accounts.has('Instagram', 'delete'));

  protected remove(reopen: boolean): void {
    if (this.busy()) return;
    this.busy.set(true);
    const platform = this.post().platform;
    this.api.deleteLivePost(this.post().id, reopen).subscribe({
      next: (now) => {
        this.busy.set(false);
        this.step.set(null);
        this.changed.emit(now);
        this.toast.show(reopen ? `Deleted from ${platform}. It is a draft again: change it, save, then publish.` : `Deleted from ${platform}.`, 'success');
      },
      error: (e) => {
        this.busy.set(false);
        this.toast.show(errorMessage(e), 'error');
      },
    });
  }

  protected switchComments(on: boolean): void {
    if (this.busy()) return;
    this.busy.set(true);
    this.api.switchComments(this.post().id, on).subscribe({
      next: (now) => {
        this.busy.set(false);
        this.changed.emit(now);
        this.toast.show(on ? 'People can comment on this post again.' : 'Comments are off for this post.', 'success');
      },
      error: (e) => {
        this.busy.set(false);
        this.toast.show(errorMessage(e), 'error');
      },
    });
  }
}
