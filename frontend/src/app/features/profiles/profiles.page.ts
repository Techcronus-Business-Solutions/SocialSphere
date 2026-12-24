import { Component, HostListener, inject, signal, viewChild } from '@angular/core';
import { ActivatedRoute, Router } from '@angular/router';
import { SocialPlatform } from '../../core/models';
import { HasUnsavedChanges } from '../../core/unsaved-changes.guard';
import { FacebookProfileComponent } from './facebook-profile.component';
import { InstagramProfileComponent } from './instagram-profile.component';

/** Profiles: what visitors see on the connected Facebook Page and Instagram account, edited in one place. */
@Component({
  selector: 'app-profiles-page',
  imports: [FacebookProfileComponent, InstagramProfileComponent],
  template: `
    <div class="page">
      <div class="page-head head">
        <p class="muted">What people see when they open your Page or your Instagram profile. Change it here and keep both saying the same.</p>
        <div class="segmented" role="tablist" aria-label="Profile">
          @for (p of platforms; track p) {
            <button type="button" role="tab" [class.active]="shown() === p" [attr.aria-selected]="shown() === p" (click)="show(p)"><span class="platform-dot" [class]="p" aria-hidden="true">{{ p[0] }}</span>{{ p === 'Facebook' ? 'Facebook Page' : 'Instagram' }}</button>
          }
        </div>
      </div>
      <!-- Both stay alive once opened, so text that isn't saved yet survives a look at the other one. -->
      @if (opened().includes('Facebook')) { <app-facebook-profile [hidden]="shown() !== 'Facebook'" /> }
      @if (opened().includes('Instagram')) { <app-instagram-profile [hidden]="shown() !== 'Instagram'" /> }
    </div>
  `,
  styles: `
    .head { display: flex; gap: 12px 24px; align-items: center; justify-content: space-between; flex-wrap: wrap; }
    .head p { flex: 1 1 320px; }
    .segmented .platform-dot { width: 18px; height: 18px; border-radius: 5px; font-size: 0.65rem; }
    [hidden] { display: none; }
  `,
})
export class ProfilesPage implements HasUnsavedChanges {
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  protected readonly platforms: SocialPlatform[] = ['Facebook', 'Instagram'];
  protected readonly shown = signal<SocialPlatform>(this.route.snapshot.queryParamMap.get('channel') === 'instagram' ? 'Instagram' : 'Facebook');
  protected readonly opened = signal<SocialPlatform[]>([this.shown()]);
  private readonly facebook = viewChild(FacebookProfileComponent);
  private readonly instagram = viewChild(InstagramProfileComponent);

  protected show(p: SocialPlatform): void {
    this.shown.set(p);
    this.opened.update((l) => (l.includes(p) ? l : [...l, p]));
    void this.router.navigate([], { relativeTo: this.route, queryParams: { channel: p === 'Instagram' ? 'instagram' : null }, replaceUrl: true });
  }

  hasUnsavedChanges(): boolean {
    return !!this.facebook()?.hasChanges() || !!this.instagram()?.hasChanges();
  }

  @HostListener('window:beforeunload', ['$event'])
  protected warnBeforeUnload(event: BeforeUnloadEvent): void {
    if (this.hasUnsavedChanges()) event.preventDefault();
  }
}
