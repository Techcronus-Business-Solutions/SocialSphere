import { Component, computed, effect, inject, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { FormControl, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { Router } from '@angular/router';
import { ApiService, errorMessage } from '../../core/api.service';
import {
  Campaign, CampaignInput, PLATFORMS, SocialPlatform, StudioBrief, StudioOption, StudioStatus, TONES, VariationStyle,
} from '../../core/models';
import { PlanStateService } from '../../core/plan-state.service';
import { ToastService } from '../../core/toast.service';
import { StudioStateService } from '../../core/studio-state.service';
import { OptionCardComponent } from '../../shared/option-card.component';
import { StudioTabsComponent } from '../../shared/studio-tabs.component';

const STYLE_LABELS: Record<VariationStyle, string> = {
  different: 'a different angle',
  shorter: 'a shorter version',
  friendly: 'a friendly tone',
  professional: 'a professional tone',
  playful: 'a playful tone',
  urgent: 'an urgent tone',
};

/**
 * AI Content Studio: a campaign brief on the left, ideas on the right. Ideas can be saved as drafts, opened in the
 * composer, copied, or rewritten. Every set says whether OpenAI or the built-in demo writer produced it.
 */
@Component({
  selector: 'app-studio-page',
  imports: [ReactiveFormsModule, MatIconModule, MatProgressSpinnerModule, OptionCardComponent, StudioTabsComponent],
  templateUrl: './studio.page.html',
  styleUrl: './studio.page.scss',
})
export class StudioPage {
  private readonly api = inject(ApiService);
  private readonly router = inject(Router);
  private readonly toast = inject(ToastService);
  protected readonly studio = inject(StudioStateService);
  protected readonly plans = inject(PlanStateService);

  protected readonly platforms = PLATFORMS;
  protected readonly tones = TONES;
  protected readonly form = this.studio.brief;
  protected readonly platform = toSignal(this.form.controls.platform.valueChanges, { initialValue: this.form.controls.platform.value });

  protected readonly campaigns = signal<Campaign[]>([]);
  protected readonly ai = signal<StudioStatus | null>(null);
  protected readonly generating = signal(false);
  protected readonly savingKey = signal<string | null>(null);
  protected readonly error = this.toast.slot('error');
  protected readonly info = this.toast.slot('info');

  // Campaign management
  protected readonly selected = computed(() => this.campaigns().find((c) => c.id === this.studio.campaignId()) ?? null);
  protected readonly naming = signal(false);
  protected readonly confirmDelete = signal(false);
  protected readonly campaignBusy = signal(false);
  protected readonly campaignError = this.toast.slot('error');
  protected readonly campaignNotice = this.toast.slot('success');
  protected readonly campaignName = new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.minLength(3), Validators.maxLength(120)] });

  protected readonly result = this.studio.result;
  protected readonly stale = computed(() => {
    const r = this.result();
    return !!r && r.platform !== this.platform();
  });
  protected readonly busy = computed(() => this.generating() || this.savingKey() !== null);

  /** 1 up to the most ideas the user's plan writes at once. */
  protected readonly ideaCounts = computed(() => Array.from({ length: this.plans.maxIdeas() }, (_, i) => i + 1));

  constructor() {
    this.plans.load();
    // A remembered count can be more than the plan allows (a smaller plan, or another account): bring it down.
    effect(() => {
      const max = this.plans.maxIdeas();
      const c = this.form.controls.count;
      if (Number(c.value) > max) c.setValue(max);
    });
    this.loadCampaigns();
    this.api.studioStatus().subscribe({ next: (s) => this.ai.set(s), error: () => this.ai.set(null) });
  }

  // ------------------------------------------------------------------ campaigns

  private loadCampaigns(): void {
    this.api.campaigns().subscribe({
      next: (list) => {
        this.campaigns.set(list);
        // The remembered campaign may have been deleted elsewhere.
        if (this.studio.campaignId() && !list.some((c) => c.id === this.studio.campaignId())) this.studio.campaignId.set(null);
      },
      error: (e) => this.campaignError.set(errorMessage(e)),
    });
  }

  protected chooseCampaign(id: string): void {
    this.resetCampaignUi();
    if (!id) {
      this.studio.campaignId.set(null);
      return;
    }
    const c = this.campaigns().find((x) => x.id === id);
    if (!c) return;
    this.studio.campaignId.set(c.id);
    this.form.patchValue({ topic: c.topic, audience: c.audience, platform: c.platform, tone: c.tone, objective: c.objective ?? '' });
  }

  private resetCampaignUi(): void {
    this.naming.set(false);
    this.confirmDelete.set(false);
    this.campaignError.set(null);
    this.campaignNotice.set(null);
    this.campaignName.reset('');
  }

  /** The brief fields a campaign remembers. Returns null (and shows the problems) when they are incomplete. */
  private campaignFields(): Omit<CampaignInput, 'name'> | null {
    const f = this.form.controls;
    if (f.topic.invalid || f.audience.invalid || f.objective.invalid) {
      this.form.markAllAsTouched();
      this.campaignError.set('Fill in the topic and audience first. A campaign remembers them.');
      return null;
    }
    const v = this.form.getRawValue();
    return { topic: v.topic.trim(), audience: v.audience.trim(), platform: v.platform, tone: v.tone, objective: v.objective.trim() || null };
  }

  protected startNaming(): void {
    this.resetCampaignUi();
    if (this.campaignFields()) this.naming.set(true);
  }

  protected saveNewCampaign(): void {
    const fields = this.campaignFields();
    if (!fields) return;
    if (this.campaignName.invalid) {
      this.campaignName.markAsTouched();
      return;
    }
    this.campaignBusy.set(true);
    this.campaignError.set(null);
    this.api.createCampaign({ name: this.campaignName.value.trim(), ...fields }).subscribe({
      next: (c) => {
        this.campaignBusy.set(false);
        this.naming.set(false);
        this.campaignName.reset('');
        this.campaigns.update((l) => [c, ...l].sort((a, b) => a.name.localeCompare(b.name)));
        this.studio.campaignId.set(c.id);
        this.campaignNotice.set(`Saved “${c.name}”.`);
      },
      error: (e) => {
        this.campaignBusy.set(false);
        this.campaignError.set(errorMessage(e));
      },
    });
  }

  protected updateCampaign(): void {
    const c = this.selected();
    const fields = this.campaignFields();
    if (!c || !fields) return;
    this.campaignBusy.set(true);
    this.campaignError.set(null);
    this.campaignNotice.set(null);
    this.api.updateCampaign(c.id, { name: c.name, ...fields }).subscribe({
      next: (updated) => {
        this.campaignBusy.set(false);
        this.campaigns.update((l) => l.map((x) => (x.id === updated.id ? updated : x)));
        this.campaignNotice.set(`Updated “${updated.name}” with the current brief.`);
      },
      error: (e) => {
        this.campaignBusy.set(false);
        this.campaignError.set(errorMessage(e));
      },
    });
  }

  protected deleteCampaign(): void {
    const c = this.selected();
    if (!c) return;
    this.campaignBusy.set(true);
    this.campaignError.set(null);
    this.api.deleteCampaign(c.id).subscribe({
      next: () => {
        this.campaignBusy.set(false);
        this.confirmDelete.set(false);
        this.campaigns.update((l) => l.filter((x) => x.id !== c.id));
        this.studio.campaignId.set(null);
        this.campaignNotice.set(`Deleted “${c.name}”. Its posts were kept.`);
      },
      error: (e) => {
        this.campaignBusy.set(false);
        this.campaignError.set(errorMessage(e));
      },
    });
  }

  // ------------------------------------------------------------------ ideas

  private brief(round: number): StudioBrief {
    const v = this.form.getRawValue();
    return {
      topic: v.topic.trim(),
      audience: v.audience.trim(),
      platform: v.platform,
      tone: v.tone,
      objective: v.objective.trim() || undefined,
      callToAction: v.callToAction.trim() || undefined,
      link: v.link.trim() || undefined,
      includeEmojis: v.includeEmojis,
      count: Math.min(Number(v.count) || 3, this.plans.maxIdeas()),
      round,
    };
  }

  protected generate(): void {
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }
    // The same brief again means "write me different ideas"; an edited brief starts over.
    const key = JSON.stringify({ ...this.brief(0) });
    const again = !!this.result() && key === this.studio.briefKey;
    const round = again ? this.studio.round() + 1 : 0;

    this.generating.set(true);
    this.error.set(null);
    this.info.set(null);
    this.api.studioGenerate(this.brief(round)).subscribe({
      next: (r) => {
        this.generating.set(false);
        this.studio.briefKey = key;
        this.studio.round.set(round);
        this.studio.prefilledFrom.set(null);
        this.studio.result.set(r);
        this.studio.previousResult.set(null);
        this.studio.rewriteOf.set(null);
        this.studio.savedIds.set({});
      },
      error: (e) => {
        this.generating.set(false);
        this.error.set(errorMessage(e));
      },
    });
  }

  protected rewrite(option: StudioOption, style: VariationStyle): void {
    const current = this.result();
    if (!current || this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }
    this.generating.set(true);
    this.error.set(null);
    this.info.set(null);
    this.api
      .studioVariations({
        ...this.brief(0),
        platform: current.platform,
        count: Math.min(3, this.plans.maxIdeas()),
        style,
        base: { hook: option.hook, caption: option.caption, callToAction: option.callToAction, hashtags: option.hashtags, angle: option.angle },
      })
      .subscribe({
        next: (r) => {
          this.generating.set(false);
          if (r.options.length === 0) {
            this.info.set(r.notice ?? 'No rewrite came back for that one.');
            return;
          }
          if (!this.studio.previousResult()) this.studio.previousResult.set(current);
          this.studio.rewriteOf.set(`${option.angle} idea, as ${STYLE_LABELS[style]}`);
          this.studio.result.set(r);
        },
        error: (e) => {
          this.generating.set(false);
          this.error.set(errorMessage(e));
        },
      });
  }

  protected backToEarlier(): void {
    const previous = this.studio.previousResult();
    if (!previous) return;
    this.studio.result.set(previous);
    this.studio.previousResult.set(null);
    this.studio.rewriteOf.set(null);
    this.info.set(null);
  }

  // ------------------------------------------------------------------ saving

  protected keyOf(platform: SocialPlatform, option: StudioOption): string {
    return `${platform}\n${option.fullText}`;
  }

  protected savedIdFor(option: StudioOption): string | null {
    const r = this.result();
    return r ? (this.studio.savedIds()[this.keyOf(r.platform, option)] ?? null) : null;
  }

  protected save(option: StudioOption): void {
    const r = this.result();
    if (!r) return;
    const key = this.keyOf(r.platform, option);
    this.savingKey.set(key);
    this.error.set(null);
    this.api
      .createPost({
        campaignId: this.studio.campaignId(),
        platform: r.platform,
        hook: option.hook,
        caption: option.caption,
        callToAction: option.callToAction,
        hashtags: option.hashtags,
        imageAltText: option.altText,
        source: r.source,
      })
      .subscribe({
        next: (post) => {
          this.savingKey.set(null);
          this.studio.savedIds.update((m) => ({ ...m, [key]: post.id }));
          this.loadCampaigns();
        },
        error: (e) => {
          this.savingKey.set(null);
          this.error.set(errorMessage(e));
        },
      });
  }

  protected edit(option: StudioOption): void {
    const r = this.result();
    if (!r) return;
    this.studio.seed = {
      platform: r.platform,
      campaignId: this.studio.campaignId(),
      hook: option.hook,
      caption: option.caption,
      callToAction: option.callToAction,
      hashtags: option.hashtags,
      altText: option.altText,
      imageIdea: option.imageIdea,
      source: r.source,
    };
    void this.router.navigate(['/composer', 'new']);
  }
}
