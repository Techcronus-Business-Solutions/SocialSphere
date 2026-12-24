import { Component, ElementRef, OnDestroy, afterNextRender, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { CtaBandComponent } from '../parts/cta-band.component';
import { DemoComponent } from '../parts/demo.component';
import { FaqListComponent } from '../parts/faq-list.component';
import { PlansComponent } from '../parts/plans.component';
import { ShotComponent } from '../parts/shot.component';
import { SignupComponent } from '../parts/signup.component';
import { FAQ, SHOTS, STEPS, TOUR } from '../site.data';
import { ParallaxDirective, ProgressDirective, ProximityDirective, RevealDirective, RippleDirective, SpotlightDirective, calm } from '../site.directives';

/** The public home page: the hero with the live demo, a tour of the app, how it works, what you get, and the plans. */
@Component({
  selector: 'app-home-page',
  imports: [
    RouterLink, DemoComponent, SignupComponent, ShotComponent, PlansComponent, FaqListComponent, CtaBandComponent,
    SpotlightDirective, RevealDirective, ParallaxDirective, ProgressDirective, ProximityDirective, RippleDirective,
  ],
  templateUrl: './home.page.html',
  styleUrl: './home.page.scss',
})
export class HomePage implements OnDestroy {
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);

  protected readonly tour = TOUR;
  protected readonly steps = STEPS;
  protected readonly faq = FAQ.filter((q) =>
    ['Do I need a card to sign up?', 'Will SocialSphere post without asking me?', 'Do you see my Facebook or Instagram password?', 'How does the AI writing work?', 'Can I post stories and videos?'].includes(q.q),
  );
  protected readonly verbs = ['Write', 'Preview', 'Schedule', 'Publish', 'Tell a story', 'Answer', 'See what works'];

  /** Which screen of the tour is open, and whether it moves on by itself. */
  protected readonly active = signal(0);
  protected readonly auto = signal(true);
  protected readonly inView = signal(false);
  protected readonly bento = signal<'instagram' | 'facebook'>('instagram');

  private io?: IntersectionObserver;

  constructor() {
    afterNextRender(() => {
      const el = this.host.nativeElement.querySelector('.tour');
      if (!el || typeof IntersectionObserver === 'undefined') return;
      this.io = new IntersectionObserver(
        (entries) => {
          const on = entries.some((e) => e.isIntersecting);
          this.inView.set(on);
          if (on) this.preload();
        },
        { threshold: 0.25 },
      );
      this.io.observe(el);
    });
  }

  ngOnDestroy(): void {
    this.io?.disconnect();
  }

  protected select(i: number, focus = false): void {
    this.active.set((i + this.tour.length) % this.tour.length);
    this.auto.set(false);
    if (focus) queueMicrotask(() => this.host.nativeElement.querySelector<HTMLElement>(`#tab-${this.tour[this.active()].id}`)?.focus());
  }

  protected next(): void {
    if (this.auto()) this.active.update((i) => (i + 1) % this.tour.length);
  }

  protected keys(e: KeyboardEvent): void {
    const k = e.key;
    const i = this.active();
    if (k === 'ArrowDown' || k === 'ArrowRight') this.select(i + 1, true);
    else if (k === 'ArrowUp' || k === 'ArrowLeft') this.select(i - 1, true);
    else if (k === 'Home') this.select(0, true);
    else if (k === 'End') this.select(this.tour.length - 1, true);
    else return;
    e.preventDefault();
  }

  /** Fetch the other screens in the background once the tour is on screen, so switching tabs never shows an empty frame. */
  private preloaded = false;
  private preload(): void {
    if (this.preloaded || calm()) return;
    this.preloaded = true;
    for (const t of this.tour) {
      const s = SHOTS[t.shot];
      const im = new Image();
      im.sizes = '(min-width: 64rem) 60vw, 100vw';
      im.srcset = `site/${s.name}-1440.webp 1440w, site/${s.name}-2880.webp 2880w`;
    }
  }
}
