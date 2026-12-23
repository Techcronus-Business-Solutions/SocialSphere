import { DOCUMENT } from '@angular/common';
import { Component, DestroyRef, ElementRef, OnDestroy, OnInit, ViewEncapsulation, computed, inject, signal, viewChild } from '@angular/core';
import { Meta } from '@angular/platform-browser';
import { ActivatedRoute, NavigationEnd, Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { filter } from 'rxjs';
import { environment } from '../../../environments/environment';
import { AuthService } from '../../core/auth.service';
import { NAV } from './site.data';
import { GlowDirective, MagneticDirective, ParallaxDirective, RippleDirective, ScrollBus, calm, fine } from './site.directives';

/**
 * The frame around every public page: the header with its menu, the footer, the background that fills the screen,
 * and the small effects that belong to the whole site (the progress line, the glow that follows the pointer).
 * Signed-in visitors can read these pages too; the header then offers their dashboard.
 */
@Component({
  selector: 'app-site-layout',
  imports: [RouterOutlet, RouterLink, RouterLinkActive, ParallaxDirective, RippleDirective, MagneticDirective, GlowDirective],
  templateUrl: './site.layout.html',
  styleUrls: ['./site.base.scss', './site.layout.scss'],
  encapsulation: ViewEncapsulation.None,
  host: { class: 's-site' },
})
export class SiteLayout implements OnInit, OnDestroy {
  private readonly doc = inject(DOCUMENT);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  private readonly meta = inject(Meta);
  private readonly bus = inject(ScrollBus);
  private readonly auth = inject(AuthService);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly off = inject(DestroyRef);

  protected readonly appName = environment.appName;
  protected readonly year = new Date().getFullYear();
  protected readonly nav = NAV;
  protected readonly signedIn = computed(() => !!this.auth.user());
  protected readonly menuOpen = signal(false);
  protected readonly scrolled = signal(false);
  protected readonly sticky = signal(false);
  protected readonly glowOn = signal(false);

  private readonly navEl = viewChild<ElementRef<HTMLElement>>('navEl');
  private readonly cursorEl = viewChild<ElementRef<HTMLElement>>('cursorEl');
  private readonly pillEl = viewChild<ElementRef<HTMLElement>>('pillEl');
  private readonly themeColor = this.doc.querySelector('meta[name="theme-color"]')?.getAttribute('content') ?? '';

  constructor() {
    this.router.events.pipe(filter((e): e is NavigationEnd => e instanceof NavigationEnd)).subscribe(() => {
      this.menuOpen.set(false);
      this.doc.body.style.overflow = '';
      this.describe();
      if (!this.router.url.includes('#')) scrollTo({ top: 0, left: 0, behavior: 'instant' as ScrollBehavior });
      queueMicrotask(() => this.pillTo(this.navEl()?.nativeElement.querySelector<HTMLElement>('a.on') ?? null));
    });
  }

  ngOnInit(): void {
    this.doc.documentElement.classList.add('s-dark');
    this.doc.querySelector('meta[name="theme-color"]')?.setAttribute('content', '#0a0516');
    // Start loading the headline font straight away rather than when the first letter needs it.
    if (!this.doc.querySelector('link[data-s-font]')) {
      const link = this.doc.createElement('link');
      link.rel = 'preload';
      link.as = 'font';
      link.type = 'font/woff2';
      link.crossOrigin = 'anonymous';
      link.href = 'fonts/bricolage-grotesque-latin.woff2';
      link.setAttribute('data-s-font', '');
      this.doc.head.appendChild(link);
    }
    this.describe();

    const el = this.host.nativeElement;
    const stop = this.bus.on(() => {
      const y = scrollY;
      const max = Math.max(1, this.doc.documentElement.scrollHeight - innerHeight);
      this.scrolled.set(y > 24);
      this.sticky.set(y > innerHeight * 0.7 && max - y > innerHeight * 1.1);
      el.style.setProperty('--p', Math.min(1, y / max).toFixed(4));
    });
    this.off.onDestroy(stop);

    if (fine() && !calm()) {
      let frame = 0;
      const move = (e: PointerEvent) => {
        cancelAnimationFrame(frame);
        frame = requestAnimationFrame(() => {
          const c = this.cursorEl()?.nativeElement;
          if (c) c.style.transform = `translate3d(${e.clientX}px, ${e.clientY}px, 0)`;
          this.glowOn.set(true);
        });
      };
      addEventListener('pointermove', move, { passive: true });
      this.off.onDestroy(() => removeEventListener('pointermove', move));
    }
    const esc = (e: KeyboardEvent) => e.key === 'Escape' && this.menuOpen() && this.toggle();
    addEventListener('keydown', esc);
    this.off.onDestroy(() => removeEventListener('keydown', esc));
    queueMicrotask(() => this.pillTo(this.navEl()?.nativeElement.querySelector<HTMLElement>('a.on') ?? null));
  }

  ngOnDestroy(): void {
    this.doc.documentElement.classList.remove('s-dark');
    this.doc.body.style.overflow = '';
    if (this.themeColor) this.doc.querySelector('meta[name="theme-color"]')?.setAttribute('content', this.themeColor);
  }

  protected toggle(): void {
    const open = !this.menuOpen();
    this.menuOpen.set(open);
    this.doc.body.style.overflow = open ? 'hidden' : '';
  }

  protected skip(event: Event): void {
    event.preventDefault();
    const main = this.doc.getElementById('main');
    main?.focus({ preventScroll: true });
    main?.scrollIntoView({ behavior: calm() ? 'auto' : 'smooth', block: 'start' });
  }

  /** Slides the highlight behind the menu link the pointer is over, and back to the current page when it leaves. */
  protected hover(event: Event): void {
    this.pillTo(event.currentTarget as HTMLElement);
  }

  protected rest(): void {
    this.pillTo(this.navEl()?.nativeElement.querySelector<HTMLElement>('a.on') ?? null);
  }

  private pillTo(link: HTMLElement | null): void {
    const pill = this.pillEl()?.nativeElement;
    if (!pill) return;
    if (!link) {
      pill.classList.remove('show');
      return;
    }
    pill.style.setProperty('--x', `${link.offsetLeft}px`);
    pill.style.setProperty('--w', `${link.offsetWidth}px`);
    pill.classList.add('show');
  }

  /** Each page can describe itself in its route data; that text is what search results and shared links show. */
  private describe(): void {
    let r: ActivatedRoute | null = this.route;
    while (r?.firstChild) r = r.firstChild;
    const text = (r?.snapshot.data['description'] as string | undefined) ?? '';
    if (text) this.meta.updateTag({ name: 'description', content: text });
  }
}
