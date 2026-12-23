import { Component, DestroyRef, ElementRef, Injector, afterNextRender, computed, inject, signal, viewChild } from '@angular/core';
import { Router } from '@angular/router';
import { SignupSeedService } from '../../../core/signup-seed.service';
import { RippleDirective, calm } from '../site.directives';
import { DEFAULT_BUSINESS, EXAMPLES, Example, Platform, build, length } from './demo.copy';

type Phase = 'idle' | 'writing' | 'typing' | 'ready' | 'scheduled';

/**
 * The "try it" box in the hero. A visitor types an idea (or taps an example), watches a post being written, flips
 * between the Instagram and Facebook previews, and schedules it onto a week. It plays once by itself when it first
 * scrolls into view. Everything happens in the browser; the text comes from the small sample writer in demo.copy.ts.
 */
@Component({
  selector: 's-demo',
  imports: [RippleDirective],
  templateUrl: './demo.component.html',
  styleUrl: './demo.component.scss',
})
export class DemoComponent {
  private readonly router = inject(Router);
  private readonly seed = inject(SignupSeedService);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly off = inject(DestroyRef);
  private readonly injector = inject(Injector);
  private readonly cta = viewChild<ElementRef<HTMLButtonElement>>('cta');

  protected readonly examples = EXAMPLES;
  protected readonly days = ['Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat', 'Sun'];
  protected readonly idea = signal(EXAMPLES[0].idea);
  protected readonly business = signal(DEFAULT_BUSINESS);
  protected readonly platform = signal<Platform>('instagram');
  protected readonly phase = signal<Phase>(calm() ? 'ready' : 'idle');
  protected readonly typed = signal(0);
  protected readonly liked = signal(false);
  protected readonly dropped = signal(false);
  /** The idea the draft on screen was written from (the text box can change without rewriting it). */
  private readonly written = signal(EXAMPLES[0].idea);

  private readonly built = computed(() => build(this.written(), this.platform(), this.business()));
  protected readonly kind = computed(() => this.built().kind);
  protected readonly segs = computed(() => this.built().segs);
  protected readonly total = computed(() => length(this.segs()));
  protected readonly initial = computed(() => (this.business().trim().charAt(0) || 'S').toUpperCase());
  protected readonly busy = computed(() => this.phase() === 'writing' || this.phase() === 'typing');
  protected readonly hasDraft = computed(() => this.phase() !== 'idle' && this.phase() !== 'writing');
  protected readonly count = computed(() => (this.phase() === 'ready' || this.phase() === 'scheduled' ? this.total() : Math.min(this.typed(), this.total())));
  protected readonly limit = computed(() => (this.platform() === 'instagram' ? '2,200' : ''));

  /** What is on screen right now: each piece of the post cut off at the letter being typed. */
  protected readonly shown = computed(() => {
    let left = this.phase() === 'ready' || this.phase() === 'scheduled' ? Infinity : this.typed();
    return this.segs().map((s) => {
      const text = s.text.slice(0, Math.max(0, left));
      left -= s.text.length + 2;
      return { cls: s.cls, text, full: s.text };
    });
  });
  protected readonly caretAt = computed(() => {
    if (this.phase() !== 'typing') return -1;
    let last = -1;
    this.shown().forEach((s, i) => s.text.length && (last = i));
    return last;
  });
  protected readonly announce = computed(() => {
    if (this.phase() === 'ready') return `Draft ready. ${this.segs().map((s) => s.text).join(' ')}`;
    if (this.phase() === 'scheduled') return 'Scheduled for Tuesday at 9:00 am.';
    return '';
  });

  private timer: ReturnType<typeof setTimeout> | undefined;
  private touched = false;
  private bizTouched = false;
  private autoplay = true;

  constructor() {
    afterNextRender(() => {
      if (calm()) return;
      const start = () => this.autoplay && !this.touched && this.run(this.idea());
      if (typeof IntersectionObserver === 'undefined') return void (this.timer = setTimeout(start, 600));
      const io = new IntersectionObserver(
        (entries) => {
          if (!entries.some((e) => e.isIntersecting)) return;
          io.disconnect();
          this.timer = setTimeout(start, 700);
        },
        { threshold: 0.45 },
      );
      io.observe(this.host.nativeElement);
      this.off.onDestroy(() => io.disconnect());
    });
    this.off.onDestroy(() => clearTimeout(this.timer));
  }

  protected onIdea(e: Event): void {
    this.touched = true;
    this.idea.set((e.target as HTMLTextAreaElement).value);
  }

  protected onBusiness(e: Event): void {
    this.bizTouched = true;
    this.business.set((e.target as HTMLInputElement).value.slice(0, 40));
  }

  protected selectAll(e: Event): void {
    this.touched = true;
    this.stopAutoplay();
    (e.target as HTMLInputElement | HTMLTextAreaElement).select();
  }

  protected submit(e: Event): void {
    e.preventDefault();
    this.touched = true;
    this.run(this.idea());
  }

  protected enter(e: KeyboardEvent): void {
    if (e.key !== 'Enter' || e.shiftKey || e.isComposing) return;
    e.preventDefault();
    this.touched = true;
    this.run(this.idea());
  }

  protected pick(ex: Example): void {
    this.touched = true;
    this.idea.set(ex.idea);
    this.run(ex.idea);
  }

  protected setPlatform(p: Platform): void {
    if (p === this.platform()) return;
    this.platform.set(p);
    // Switching while a post is being typed simply finishes it, so both previews are always complete.
    if (this.phase() === 'typing') this.finish();
  }

  protected like(): void {
    this.liked.update((v) => !v);
  }

  protected schedule(): void {
    this.phase.set('scheduled');
    this.dropped.set(false);
    this.timer = setTimeout(() => this.dropped.set(true), 60);
    afterNextRender(() => this.cta()?.nativeElement.focus({ preventScroll: true }), { injector: this.injector });
  }

  protected signup(): void {
    this.seed.put('', this.bizTouched ? this.business() : '');
    void this.router.navigateByUrl('/register');
  }

  private stopAutoplay(): void {
    this.autoplay = false;
  }

  private run(raw: string): void {
    clearTimeout(this.timer);
    this.autoplay = false;
    const idea = raw.trim() || EXAMPLES[0].idea;
    if (!raw.trim()) this.idea.set(idea);
    this.written.set(idea);
    this.liked.set(false);
    this.dropped.set(false);
    this.typed.set(0);
    if (calm()) {
      this.phase.set('ready');
      return;
    }
    this.phase.set('writing');
    this.timer = setTimeout(() => {
      this.phase.set('typing');
      this.tick();
    }, 650);
  }

  private tick(): void {
    this.timer = setTimeout(() => {
      const next = this.typed() + 6;
      if (next >= this.total()) return this.finish();
      this.typed.set(next);
      this.tick();
    }, 28);
  }

  private finish(): void {
    clearTimeout(this.timer);
    this.typed.set(this.total());
    this.phase.set('ready');
  }
}
