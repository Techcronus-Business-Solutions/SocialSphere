import { Component, ElementRef, OnDestroy, afterNextRender, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { CtaBandComponent } from '../parts/cta-band.component';
import { ShotComponent } from '../parts/shot.component';
import { FEATURES, FIT, MORE } from '../site.data';
import { ParallaxDirective, RevealDirective, SpotlightDirective, calm } from '../site.directives';

const LABELS: Record<string, string> = { studio: 'AI writer', composer: 'Posts', calendar: 'Calendar', story: 'Stories', inbox: 'Inbox', profiles: 'Your Page', analytics: 'Analytics', accounts: 'Connecting' };

/** Every part of the app, one long section at a time, each beside a real screen. */
@Component({
  selector: 'app-features-page',
  imports: [RouterLink, ShotComponent, CtaBandComponent, SpotlightDirective, RevealDirective, ParallaxDirective],
  templateUrl: './features.page.html',
  styleUrl: './features.page.scss',
})
export class FeaturesPage implements OnDestroy {
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  protected readonly features = FEATURES;
  protected readonly more = MORE;
  protected readonly fit = FIT;
  protected readonly current = signal(FEATURES[0].id);
  private io?: IntersectionObserver;

  constructor() {
    afterNextRender(() => {
      if (typeof IntersectionObserver === 'undefined') return;
      this.io = new IntersectionObserver(
        (entries) => {
          const hit = entries.filter((e) => e.isIntersecting).sort((a, b) => b.intersectionRatio - a.intersectionRatio)[0];
          if (hit) this.current.set(hit.target.id);
        },
        { rootMargin: '-35% 0px -50% 0px', threshold: [0, 0.2, 0.5] },
      );
      this.host.nativeElement.querySelectorAll('.feat').forEach((el) => this.io!.observe(el));
    });
  }

  ngOnDestroy(): void {
    this.io?.disconnect();
  }

  protected label(id: string): string {
    return LABELS[id] ?? id;
  }

  protected go(id: string): void {
    this.current.set(id);
    document.getElementById(id)?.scrollIntoView({ behavior: calm() ? 'auto' : 'smooth', block: 'start' });
  }
}
