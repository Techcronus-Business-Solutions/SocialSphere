import { Component, OnInit, computed, inject, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { PlanStateService, RIGHTS, priceLabel } from '../../../core/plan-state.service';
import { Plan } from '../../../core/models';
import { RevealDirective, RippleDirective, SpotlightDirective } from '../site.directives';

/**
 * The plans, straight from the server so the numbers here can never drift from what the app enforces. Nothing about
 * prices is decided here: the names, prices and limits are whatever the plan list says.
 */
@Component({
  selector: 's-plans',
  imports: [RouterLink, SpotlightDirective, RippleDirective, RevealDirective],
  template: `
    @if (state.catalog(); as plans) {
      <div class="grid">
        @for (p of plans; track p.tier; let i = $index) {
          <article class="plan s-glass" [class.hot]="p.recommended" sSpotlight sReveal="rise" [delay]="i * 90">
            @if (p.recommended) {
              <span class="flag">Recommended</span>
            }
            <h3 class="s-h3">{{ p.name }}</h3>
            <p class="tag">{{ p.tagline }}</p>
            <p class="price">
              <b>{{ price(p) }}</b>
              @if (p.priceMonthlyUsd > 0) {
                <span>a month</span>
              }
            </p>
            <p class="sub">{{ p.priceMonthlyUsd > 0 ? 'Shown as a preview. Nothing is charged yet.' : 'No card needed.' }}</p>
            <ul class="s-ticks">
              @for (r of lines(); track r.key) {
                <li [class.off]="!r.on(p.limits)">
                  <span class="material-symbols-outlined s-i" aria-hidden="true">{{ r.on(p.limits) ? 'check_circle' : 'do_not_disturb_on' }}</span>
                  <span>{{ r.text(p.limits) }}</span>
                </li>
              }
            </ul>
            <a class="s-btn s-btn-lg" [class.s-btn-primary]="p.recommended" routerLink="/register" [queryParams]="{ plan: p.tier }" sRipple>Start with {{ p.name }}</a>
          </article>
        }
      </div>
    } @else if (state.failed()) {
      <div class="s-glass oops">
        <span class="material-symbols-outlined s-i" aria-hidden="true">cloud_off</span>
        <p>We couldn’t load the plans just now. Check your connection and try again.</p>
        <button class="s-btn" type="button" (click)="state.load(true)">Try again</button>
      </div>
    } @else {
      <div class="grid" aria-busy="true" aria-label="Loading plans">
        @for (n of [1, 2, 3]; track n) {
          <div class="plan s-glass load"><i></i><i></i><i></i><i></i><i></i></div>
        }
      </div>
    }
  `,
  styles: `
    :host { display: block; }
    .grid { display: grid; gap: clamp(1rem, 2vw, 1.8rem); grid-template-columns: 1fr; align-items: stretch; }
    @media (min-width: 64rem) { .grid { grid-template-columns: repeat(3, 1fr); } }
    .plan { position: relative; display: flex; flex-direction: column; gap: 0.9rem; padding: clamp(1.5rem, 2.4vw, 2.4rem); transition: transform 0.35s var(--ease), border-color 0.3s; }
    .plan:hover { transform: translateY(-0.4rem); border-color: var(--line-2); }
    .plan.hot { border-color: rgba(239, 7, 105, 0.6); background: linear-gradient(180deg, rgba(239, 7, 105, 0.16), rgba(107, 5, 228, 0.1) 60%, rgba(255, 255, 255, 0.03)); box-shadow: 0 2rem 6rem -2rem rgba(239, 7, 105, 0.5); }
    .flag { position: absolute; top: -0.85rem; left: clamp(1.5rem, 2.4vw, 2.4rem); padding: 0.25rem 0.85rem; border-radius: 999px; background: var(--grad-ui); color: #fff; font-size: 0.8rem; font-weight: 700; }
    .tag { margin: 0; color: var(--muted); min-height: 3em; }
    .price { display: flex; align-items: baseline; gap: 0.5rem; margin: 0.3rem 0 0; }
    .price b { font-size: clamp(2.6rem, 2rem + 2vw, 4.2rem); font-weight: 760; font-stretch: 85%; line-height: 1; letter-spacing: -0.03em; }
    .price span { color: var(--muted); }
    .sub { margin: 0; color: var(--faint); font-size: 0.88rem; }
    .s-ticks { flex: 1; margin: 0.6rem 0 0.8rem; font-size: 0.97rem; }
    .s-ticks li { color: var(--text); }
    .s-ticks li.off { color: var(--faint); }
    .s-ticks li.off .s-i { color: var(--faint); }
    .plan .s-btn { margin-top: auto; }
    .load { display: grid; align-content: start; min-height: 28rem; gap: 1.2rem; }
    .load i { display: block; height: 1rem; border-radius: 0.5rem; background: linear-gradient(90deg, rgba(255, 255, 255, 0.05), rgba(255, 255, 255, 0.16), rgba(255, 255, 255, 0.05)) 0 0 / 200% 100%; animation: sh 1.2s linear infinite; }
    .load i:first-child { height: 2.4rem; width: 55%; }
    @keyframes sh { to { background-position: -200% 0; } }
    .oops { display: grid; justify-items: center; gap: 1rem; padding: 2.5rem 1.5rem; text-align: center; max-width: 36rem; margin-inline: auto; }
    .oops p { margin: 0; color: var(--muted); }
  `,
})
export class PlansComponent implements OnInit {
  protected readonly state = inject(PlanStateService);
  /** Show only the first few lines of what each plan includes (for the home page). */
  readonly compact = input(false);
  protected readonly lines = computed(() => (this.compact() ? [RIGHTS[0], RIGHTS[4], RIGHTS[5], RIGHTS[7], RIGHTS[9]] : RIGHTS));

  ngOnInit(): void {
    this.state.load();
  }

  protected price(p: Plan): string {
    return priceLabel(p.priceMonthlyUsd);
  }
}
