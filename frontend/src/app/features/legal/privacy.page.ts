import { Component, ElementRef, OnDestroy, afterNextRender, inject, signal } from '@angular/core';
import { environment } from '../../../environments/environment';
import { calm } from '../site/site.directives';

/**
 * Public privacy policy at /privacy (no sign-in needed, so Meta and customers can read it). It sits inside the public
 * site's frame, so the menu and footer come from there.
 *
 * The text describes what SocialSphere really stores and shares. Before real customers use the service, the person who
 * runs it sets `contactEmail` below and has the wording checked for the places they operate in.
 */
@Component({
  selector: 'app-privacy-page',
  templateUrl: './privacy.page.html',
  styleUrl: './privacy.page.scss',
})
export class PrivacyPage implements OnDestroy {
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  protected readonly appName = environment.appName;

  /** Set this to the address customers should write to about their data, for example privacy@yourcompany.com. */
  protected readonly contactEmail = '';

  /** Change this date whenever the policy text changes. */
  protected readonly updated = '18 December 2026';

  /** The part of the policy being read, for the list of sections beside it. */
  protected readonly current = signal('short');
  private io?: IntersectionObserver;

  constructor() {
    afterNextRender(() => {
      if (typeof IntersectionObserver === 'undefined') return;
      this.io = new IntersectionObserver(
        (entries) => {
          const hit = entries.find((e) => e.isIntersecting);
          if (hit) this.current.set(hit.target.id);
        },
        { rootMargin: '-20% 0px -65% 0px' },
      );
      this.host.nativeElement.querySelectorAll('.doc h2').forEach((el) => this.io!.observe(el));
    });
  }

  ngOnDestroy(): void {
    this.io?.disconnect();
  }

  protected go(event: Event, id: string): void {
    event.preventDefault();
    this.current.set(id);
    this.host.nativeElement.querySelector(`#${id}`)?.scrollIntoView({ behavior: calm() ? 'auto' : 'smooth', block: 'start' });
  }
}
