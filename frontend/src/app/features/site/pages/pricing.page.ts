import { Component, OnInit, computed, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { PlanLimits } from '../../../core/models';
import { PlanStateService, fmt } from '../../../core/plan-state.service';
import { CtaBandComponent } from '../parts/cta-band.component';
import { FaqListComponent } from '../parts/faq-list.component';
import { PlansComponent } from '../parts/plans.component';
import { FAQ } from '../site.data';
import { RevealDirective } from '../site.directives';

interface Row {
  label: string;
  value: (l: PlanLimits) => string;
}

const ROWS: Row[] = [
  { label: 'Posts you can keep', value: (l) => fmt(l.posts) },
  { label: 'Campaigns', value: (l) => fmt(l.campaigns) },
  { label: 'Pictures stored', value: (l) => fmt(l.pictures) },
  { label: 'Videos stored', value: (l) => `${fmt(l.videos)}, up to ${fmt(l.maxVideoMb)} MB each` },
  { label: 'Stories', value: (l) => `${fmt(l.stories)}, up to ${fmt(l.slidesPerStory)} slides each` },
  { label: 'Posts scheduled at once', value: (l) => fmt(l.scheduledPosts) },
  { label: 'Schedule ahead', value: (l) => `${fmt(l.scheduleDays)} days` },
  { label: 'AI ideas per request', value: (l) => fmt(l.ideasPerGeneration) },
  { label: 'AI requests every 10 minutes', value: (l) => fmt(l.aiRequestsPerTenMinutes) },
  { label: 'Post to your Facebook and Instagram accounts', value: (l) => (l.livePublishing ? 'Yes' : 'Practice only') },
];

/** The plans and a side-by-side table of what each one includes. Every number comes from the server's plan list. */
@Component({
  selector: 'app-pricing-page',
  imports: [RouterLink, PlansComponent, FaqListComponent, CtaBandComponent, RevealDirective],
  templateUrl: './pricing.page.html',
  styleUrl: './pricing.page.scss',
})
export class PricingPage implements OnInit {
  private readonly state = inject(PlanStateService);
  protected readonly plans = computed(() => this.state.catalog());
  protected readonly rows = ROWS;
  protected readonly faq = FAQ.filter((q) => q.group === 'Plans and billing' || q.q === 'Do I need a card to sign up?');

  ngOnInit(): void {
    this.state.load();
  }
}
