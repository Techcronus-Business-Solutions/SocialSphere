import { Component, computed, inject, signal } from '@angular/core';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { AccountStateService } from '../../core/account-state.service';
import { ApiService, errorMessage } from '../../core/api.service';
import { InstagramPostSwitch, InstagramProfile } from '../../core/models';
import { ToastService } from '../../core/toast.service';
import { RemoteImageComponent } from '../../shared/remote-image.component';
import { TurnOnComponent } from '../../shared/turn-on.component';
import { TextIdeasComponent } from './text-ideas.component';

type Part = 'name' | 'bio' | 'website';

const EDIT_PAGE = 'https://www.instagram.com/accounts/edit/';

/**
 * The connected Instagram account's profile. Instagram lets no app change it, so the text is written here (with a preview and
 * AI ideas), copied with one tap, pasted in Instagram's own edit page, and then checked: the page shows which parts are live.
 * What Instagram does allow, switching comments on and off per post, is done right here.
 */
@Component({
  selector: 'app-instagram-profile',
  imports: [MatIconModule, MatProgressSpinnerModule, RemoteImageComponent, TurnOnComponent, TextIdeasComponent],
  templateUrl: './instagram-profile.component.html',
  styleUrl: './profiles.scss',
})
export class InstagramProfileComponent {
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);
  private readonly accounts = inject(AccountStateService);

  protected readonly editPage = EDIT_PAGE;
  protected readonly profile = signal<InstagramProfile | null>(null);
  protected readonly loading = signal(true);
  protected readonly loadError = signal<string | null>(null);
  protected readonly saving = signal(false);
  protected readonly checking = signal(false);
  private readonly draft = signal<Partial<Record<Part, string>>>({});
  protected readonly posts = signal<InstagramPostSwitch[] | null>(null);
  protected readonly switching = signal<string | null>(null);
  protected readonly loadPicture = () => this.api.profileImage('Instagram', 'picture');

  protected readonly name = computed(() => this.value('name'));
  protected readonly bio = computed(() => this.value('bio'));
  protected readonly website = computed(() => this.value('website'));
  /** Instagram counts an emoji as two, the way text length works in the browser. */
  protected readonly bioLeft = computed(() => 150 - this.bio().length);
  protected readonly changed = computed(() => (['name', 'bio', 'website'] as Part[]).filter((k) => this.value(k) !== this.saved(k)));
  /** The parts that still have to be put into Instagram. */
  protected readonly waiting = computed(() => {
    const p = this.profile()?.plan;
    if (!p) return [];
    return [...(p.name !== null && !p.nameLive ? ['name' as const] : []), ...(p.bio !== null && !p.bioLive ? ['bio' as const] : []), ...(p.website !== null && !p.websiteLive ? ['website' as const] : [])];
  });

  constructor() {
    this.load();
  }

  hasChanges(): boolean {
    return this.changed().length > 0;
  }

  /** The text being worked on: what is typed, else what was saved for later, else what is on Instagram now. */
  protected value(k: Part): string {
    return this.draft()[k] ?? this.saved(k);
  }

  private saved(k: Part): string {
    const p = this.profile();
    return p?.plan?.[k] ?? this.live(k);
  }

  protected live(k: Part): string {
    return this.profile()?.[k] ?? '';
  }

  protected set(k: Part, v: string): void {
    this.draft.update((d) => ({ ...d, [k]: v }));
  }

  protected load(quiet = false): void {
    if (!quiet) this.loading.set(true);
    this.loadError.set(null);
    this.api.instagramProfile().subscribe({
      next: (p) => {
        this.loading.set(false);
        this.checking.set(false);
        this.take(p);
        if (p.connected && p.canSwitchComments && this.posts() === null) this.loadPosts();
      },
      error: (e) => {
        this.loading.set(false);
        this.checking.set(false);
        if (quiet) this.toast.show(errorMessage(e), 'error');
        else this.loadError.set(errorMessage(e));
      },
    });
  }

  private take(p: InstagramProfile): void {
    // A plan that is fully on Instagram has done its job.
    if (p.plan?.allLive) {
      this.profile.set({ ...p, plan: null });
      this.api.forgetInstagramPlan().subscribe({ error: () => undefined });
      this.draft.set({});
      this.toast.show('It’s on Instagram. Your profile is up to date.', 'success');
    } else this.profile.set(p);
  }

  /** "Save and copy": keeps the text, so it is also there on the phone, and puts the first part on the clipboard. */
  protected save(): void {
    if (this.saving() || this.bioLeft() < 0) return;
    this.saving.set(true);
    const part = (k: Part) => (this.value(k).trim() !== this.live(k).trim() ? this.value(k).trim() || null : null);
    this.api.planInstagramProfile({ name: part('name'), bio: part('bio'), website: part('website') }).subscribe({
      next: (p) => {
        this.saving.set(false);
        this.draft.set({});
        this.profile.set(p);
        const first = this.waiting()[0];
        if (first) void this.copy(first);
      },
      error: (e) => {
        this.saving.set(false);
        this.toast.show(errorMessage(e), 'error');
      },
    });
  }

  protected check(): void {
    this.checking.set(true);
    const before = this.waiting().length;
    this.api.instagramProfile().subscribe({
      next: (p) => {
        this.checking.set(false);
        this.take(p);
        const left = this.waiting().length;
        if (left > 0) this.toast.show(left < before ? 'One part is there. Keep going with the rest.' : 'Not there yet. Paste it in Instagram, save it there, then check again.', 'info');
      },
      error: (e) => { this.checking.set(false); this.toast.show(errorMessage(e), 'error'); },
    });
  }

  protected forget(): void {
    this.api.forgetInstagramPlan().subscribe({ next: (p) => { this.draft.set({}); this.profile.set(p); }, error: (e) => this.toast.show(errorMessage(e), 'error') });
  }

  protected async copy(k: Part): Promise<void> {
    try {
      await navigator.clipboard.writeText(this.value(k));
      this.toast.show(`${this.title(k)} copied. Paste it in Instagram.`, 'success', { label: 'Open Instagram', url: EDIT_PAGE });
    } catch {
      this.toast.show('Your browser didn’t let us copy it. Select the text and copy it yourself.', 'warn');
    }
  }

  protected title(k: Part): string {
    return { name: 'Name', bio: 'Bio', website: 'Link' }[k];
  }

  // ------------------------------------------------------------------ comments on the newest posts

  private loadPosts(): void {
    this.api.instagramPosts().subscribe({ next: (l) => this.posts.set(l), error: () => this.posts.set([]) });
  }

  protected readonly live$ = computed(() => this.accounts.isLive('Instagram'));

  protected switchComments(p: InstagramPostSwitch): void {
    if (this.switching()) return;
    this.switching.set(p.id);
    const on = !p.commentsOn;
    this.api.switchInstagramComments(p.id, on).subscribe({
      next: () => {
        this.switching.set(null);
        this.posts.update((l) => (l ?? []).map((x) => (x.id === p.id ? { ...x, commentsOn: on } : x)));
        this.toast.show(on ? 'People can comment on that post again.' : 'Comments are off for that post.', 'success');
      },
      error: (e) => { this.switching.set(null); this.toast.show(errorMessage(e), 'error'); },
    });
  }
}
