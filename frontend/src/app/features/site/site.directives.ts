import { DestroyRef, Directive, ElementRef, Injectable, afterNextRender, inject, input } from '@angular/core';

/** True when the visitor asked their device to reduce motion. Every effect on the public site checks this. */
export const calm = (): boolean => typeof matchMedia === 'function' && matchMedia('(prefers-reduced-motion: reduce)').matches;
/** True on a device with a mouse or trackpad (hover effects are pointless, and sometimes sticky, on touch screens). */
export const fine = (): boolean => typeof matchMedia === 'function' && matchMedia('(hover: hover) and (pointer: fine)').matches;

/** One scroll/resize listener for every parallax and progress effect on the page, run at most once per frame. */
@Injectable({ providedIn: 'root' })
export class ScrollBus {
  private readonly subs = new Set<() => void>();
  private queued = false;

  constructor() {
    const run = () => {
      if (this.queued) return;
      this.queued = true;
      requestAnimationFrame(() => {
        this.queued = false;
        this.subs.forEach((f) => f());
      });
    };
    addEventListener('scroll', run, { passive: true });
    addEventListener('resize', run, { passive: true });
  }

  on(fn: () => void): () => void {
    this.subs.add(fn);
    fn();
    return () => this.subs.delete(fn);
  }
}

/** Lights up a card around the pointer: a soft glow inside and a brighter edge (see .s-spot in the layout styles). */
@Directive({ selector: '[sSpotlight]', host: { class: 's-spot' } })
export class SpotlightDirective {
  constructor() {
    const el = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
    const off = inject(DestroyRef);
    afterNextRender(() => {
      if (!fine() || calm()) return;
      const move = (e: PointerEvent) => {
        const r = el.getBoundingClientRect();
        el.style.setProperty('--mx', `${e.clientX - r.left}px`);
        el.style.setProperty('--my', `${e.clientY - r.top}px`);
      };
      el.addEventListener('pointermove', move, { passive: true });
      off.onDestroy(() => el.removeEventListener('pointermove', move));
    });
  }
}

/** Only follows the pointer (sets --mx and --my on the element) for effects that draw their own glow. */
@Directive({ selector: '[sGlow]' })
export class GlowDirective {
  constructor() {
    const el = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
    const off = inject(DestroyRef);
    afterNextRender(() => {
      if (!fine() || calm()) return;
      const move = (e: PointerEvent) => {
        const r = el.getBoundingClientRect();
        el.style.setProperty('--mx', `${e.clientX - r.left}px`);
        el.style.setProperty('--my', `${e.clientY - r.top}px`);
      };
      const leave = () => {
        el.style.removeProperty('--mx');
        el.style.removeProperty('--my');
      };
      el.addEventListener('pointermove', move, { passive: true });
      el.addEventListener('pointerleave', leave);
      off.onDestroy(() => {
        el.removeEventListener('pointermove', move);
        el.removeEventListener('pointerleave', leave);
      });
    });
  }
}

/** Tilts a picture towards the pointer, with a glare that follows it. */
@Directive({ selector: '[sTilt]', host: { class: 's-tilt' } })
export class TiltDirective {
  readonly sTilt = input<number | string>(5);

  constructor() {
    const el = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
    const off = inject(DestroyRef);
    afterNextRender(() => {
      if (!fine() || calm()) return;
      const max = () => {
        const n = Number(this.sTilt());
        return Number.isNaN(n) ? 5 : n;
      };
      const move = (e: PointerEvent) => {
        if (max() <= 0) return;
        const r = el.getBoundingClientRect();
        const px = (e.clientX - r.left) / r.width;
        const py = (e.clientY - r.top) / r.height;
        el.classList.add('is-tilting');
        el.style.setProperty('--gx', `${px * 100}%`);
        el.style.setProperty('--gy', `${py * 100}%`);
        el.style.transform = `perspective(1400px) rotateX(${((0.5 - py) * max()).toFixed(2)}deg) rotateY(${((px - 0.5) * max() * 1.4).toFixed(2)}deg) scale3d(1.012, 1.012, 1)`;
      };
      const leave = () => {
        el.classList.remove('is-tilting');
        el.style.transform = '';
      };
      el.addEventListener('pointermove', move, { passive: true });
      el.addEventListener('pointerleave', leave);
      off.onDestroy(() => {
        el.removeEventListener('pointermove', move);
        el.removeEventListener('pointerleave', leave);
      });
    });
  }
}

/** Pulls a button a little towards the pointer. */
@Directive({ selector: '[sMagnetic]', host: { class: 's-magnetic' } })
export class MagneticDirective {
  constructor() {
    const el = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
    const off = inject(DestroyRef);
    afterNextRender(() => {
      if (!fine() || calm()) return;
      const move = (e: PointerEvent) => {
        const r = el.getBoundingClientRect();
        const x = (e.clientX - (r.left + r.width / 2)) / r.width;
        const y = (e.clientY - (r.top + r.height / 2)) / r.height;
        el.style.transform = `translate3d(${(x * 10).toFixed(1)}px, ${(y * 8).toFixed(1)}px, 0)`;
      };
      const leave = () => (el.style.transform = '');
      el.addEventListener('pointermove', move, { passive: true });
      el.addEventListener('pointerleave', leave);
      off.onDestroy(() => {
        el.removeEventListener('pointermove', move);
        el.removeEventListener('pointerleave', leave);
      });
    });
  }
}

/** A ripple that spreads from the point that was pressed. Works with a mouse, a finger and the keyboard. */
@Directive({ selector: '[sRipple]', host: { class: 's-ripple' } })
export class RippleDirective {
  constructor() {
    const el = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
    const off = inject(DestroyRef);
    afterNextRender(() => {
      if (calm()) return;
      const drop = (x: number, y: number) => {
        const r = el.getBoundingClientRect();
        const size = Math.max(r.width, r.height) * 2.4;
        const dot = document.createElement('span');
        dot.className = 's-ripple-dot';
        dot.setAttribute('aria-hidden', 'true');
        dot.style.cssText = `width:${size}px;height:${size}px;left:${x - r.left - size / 2}px;top:${y - r.top - size / 2}px`;
        el.appendChild(dot);
        dot.addEventListener('animationend', () => dot.remove(), { once: true });
      };
      const down = (e: PointerEvent) => drop(e.clientX, e.clientY);
      const key = (e: KeyboardEvent) => {
        if (e.key !== 'Enter' && e.key !== ' ') return;
        const r = el.getBoundingClientRect();
        drop(r.left + r.width / 2, r.top + r.height / 2);
      };
      el.addEventListener('pointerdown', down, { passive: true });
      el.addEventListener('keydown', key);
      off.onDestroy(() => {
        el.removeEventListener('pointerdown', down);
        el.removeEventListener('keydown', key);
      });
    });
  }
}

/** Brings an element in as it scrolls into view. The element is simply shown when motion is reduced. */
@Directive({ selector: '[sReveal]', host: { class: 's-reveal', '[style.--d]': 'delayCss()' } })
export class RevealDirective {
  readonly sReveal = input<'' | 'rise' | 'tilt' | 'pop'>('');
  readonly delay = input(0);
  protected delayCss(): string {
    return `${this.delay()}ms`;
  }

  constructor() {
    const el = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
    const off = inject(DestroyRef);
    afterNextRender(() => {
      const kind = this.sReveal();
      if (kind) el.classList.add(`s-reveal-${kind}`);
      if (calm() || typeof IntersectionObserver === 'undefined') {
        el.classList.add('s-in');
        return;
      }
      const io = new IntersectionObserver(
        (entries) => {
          if (entries.some((e) => e.isIntersecting)) {
            el.classList.add('s-in');
            io.disconnect();
          }
        },
        { rootMargin: '0px 0px -8% 0px', threshold: 0.12 },
      );
      io.observe(el);
      off.onDestroy(() => io.disconnect());
    });
  }
}

/** Sets --p on the element from 0 to 1 as it scrolls up through the screen (for lines that fill and things that travel). */
@Directive({ selector: '[sProgress]' })
export class ProgressDirective {
  constructor() {
    const el = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
    const bus = inject(ScrollBus);
    const off = inject(DestroyRef);
    afterNextRender(() => {
      const stop = bus.on(() => {
        const r = el.getBoundingClientRect();
        const start = innerHeight * 0.85;
        const end = innerHeight * 0.35;
        const p = calm() ? 1 : Math.min(1, Math.max(0, (start - r.top) / Math.max(1, r.height + start - end)));
        el.style.setProperty('--p', p.toFixed(3));
      });
      off.onDestroy(stop);
    });
  }
}

/** Moves an element at a different speed from the page as it scrolls (a gentle depth effect). */
@Directive({ selector: '[sParallax]', host: { class: 's-parallax' } })
export class ParallaxDirective {
  readonly sParallax = input<number | string>(0.1);

  constructor() {
    const el = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
    const bus = inject(ScrollBus);
    const off = inject(DestroyRef);
    afterNextRender(() => {
      if (calm()) return;
      const stop = bus.on(() => {
        const r = el.getBoundingClientRect();
        if (r.bottom < -200 || r.top > innerHeight + 200) return;
        const centre = r.top + r.height / 2 - innerHeight / 2;
        el.style.setProperty('--py', (centre * -Number(this.sParallax())).toFixed(1));
      });
      off.onDestroy(stop);
    });
  }
}

/**
 * Splits a line of a headline into letters that get heavier near the pointer. The visible letters are hidden from
 * screen readers, which get the whole line as one piece of text.
 */
@Directive({ selector: '[sProximity]', host: { class: 's-prox' } })
export class ProximityDirective {
  readonly sProximity = input<string>('');

  constructor() {
    const el = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
    const off = inject(DestroyRef);
    afterNextRender(() => {
      const text = el.textContent?.trim() ?? '';
      if (!text) return;
      el.textContent = '';
      const label = document.createElement('span');
      label.className = 's-sr';
      label.textContent = `${text} `;
      const visual = document.createElement('span');
      visual.setAttribute('aria-hidden', 'true');
      const letters: HTMLElement[] = [];
      let i = 0;
      for (const word of text.split(' ')) {
        const w = document.createElement('span');
        w.className = 's-prox-w';
        for (const ch of word) {
          const c = document.createElement('span');
          c.className = 's-prox-c';
          c.textContent = ch;
          c.style.setProperty('--i', String(i++));
          w.appendChild(c);
          letters.push(c);
        }
        visual.appendChild(w);
        visual.appendChild(document.createTextNode(' '));
      }
      el.append(label, visual);
      el.classList.add('is-split');
      if (!fine() || calm()) return;
      let boxes: { x: number; y: number }[] = [];
      const measure = () => {
        boxes = letters.map((c) => {
          const r = c.getBoundingClientRect();
          return { x: r.left + r.width / 2, y: r.top + r.height / 2 };
        });
      };
      let frame = 0;
      const move = (e: PointerEvent) => {
        if (!boxes.length) measure();
        cancelAnimationFrame(frame);
        frame = requestAnimationFrame(() => {
          const reach = Math.max(120, el.getBoundingClientRect().height * 1.6);
          letters.forEach((c, k) => {
            const d = Math.hypot(e.clientX - boxes[k].x, (e.clientY - boxes[k].y) * 1.4);
            const t = Math.max(0, 1 - d / reach);
            c.style.fontWeight = String(Math.round(640 + t * t * 160));
          });
        });
      };
      const leave = () => {
        cancelAnimationFrame(frame);
        boxes = [];
        letters.forEach((c) => (c.style.fontWeight = ''));
      };
      el.addEventListener('pointerenter', measure);
      el.addEventListener('pointermove', move, { passive: true });
      el.addEventListener('pointerleave', leave);
      addEventListener('resize', leave, { passive: true });
      off.onDestroy(() => {
        el.removeEventListener('pointerenter', measure);
        el.removeEventListener('pointermove', move);
        el.removeEventListener('pointerleave', leave);
        removeEventListener('resize', leave);
        cancelAnimationFrame(frame);
      });
    });
  }
}
