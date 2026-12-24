import { Component, ElementRef, OnDestroy, afterNextRender, inject, signal } from '@angular/core';
import { environment } from '../../../environments/environment';
import { calm } from '../site/site.directives';
import { LEGAL } from './legal.config';

/** The parts of the policy, in order. The list beside the text and the headings both come from here. */
const SECTIONS = [
  { id: 'short', label: 'In short' },
  { id: 'glance', label: 'Your information at a glance' },
  { id: 'collect', label: 'What we collect' },
  { id: 'use', label: 'How we use it, and why' },
  { id: 'share', label: 'Who we share it with' },
  { id: 'ai', label: 'The AI writer' },
  { id: 'meta', label: 'Your Facebook and Instagram connection' },
  { id: 'delete', label: 'Delete your information' },
  { id: 'rights', label: 'Your rights' },
  { id: 'safe', label: 'Keeping it safe' },
  { id: 'where', label: 'Where it is processed' },
  { id: 'storage', label: 'Cookies and browser storage' },
  { id: 'children', label: 'Children' },
  { id: 'changes', label: 'Changes to this policy' },
  { id: 'contact', label: 'Contact us' },
] as const;

/**
 * Public privacy policy at /privacy (no sign-in needed, so Meta and customers can read it). It sits inside the public
 * site's frame, so the menu and footer come from there.
 *
 * Every statement here was checked against what the app does today. When the app changes what it stores, who it sends
 * information to, or how long it keeps it, change the text in the same commit.
 *
 * The section with id "delete" is the page for Meta's "Data deletion instructions" field: use
 * https://your-address/privacy#delete.
 */
@Component({
  selector: 'app-privacy-page',
  templateUrl: './privacy.page.html',
  styleUrl: './privacy.page.scss',
})
export class PrivacyPage implements OnDestroy {
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  protected readonly appName = environment.appName;
  protected readonly legal = LEGAL;
  protected readonly sections = SECTIONS;

  /** The part of the policy being read, for the list of sections beside it. */
  protected readonly current = signal('short');

  constructor() {
    afterNextRender(() => {
      // A link such as /privacy#delete opens at that part, even when the page is the first one loaded.
      const target = decodeURIComponent(location.hash.slice(1));
      if (target && SECTIONS.some((s) => s.id === target)) {
        this.current.set(target);
        setTimeout(() => this.host.nativeElement.querySelector(`#${target}`)?.scrollIntoView({ block: 'start' }), 60);
      }

      addEventListener('scroll', this.onScroll, { passive: true });
    });
  }

  ngOnDestroy(): void {
    removeEventListener('scroll', this.onScroll);
  }

  private queued = false;
  /** Until then the list stays on the part that was clicked, while the page scrolls there. */
  private holdUntil = 0;

  private readonly onScroll = (): void => {
    if (this.queued) return;
    this.queued = true;
    requestAnimationFrame(() => {
      this.queued = false;
      if (performance.now() < this.holdUntil) return;
      const heads = [...this.host.nativeElement.querySelectorAll<HTMLElement>('.doc h2')];
      const passed = heads.filter((h) => h.getBoundingClientRect().top <= innerHeight * 0.3);
      const end = scrollY + innerHeight >= document.documentElement.scrollHeight - 4;
      this.current.set((end ? heads.at(-1) : (passed.at(-1) ?? heads[0]))?.id ?? 'short');
    });
  };

  protected go(event: Event, id: string): void {
    event.preventDefault();
    this.holdUntil = performance.now() + 1500;
    this.current.set(id);
    this.host.nativeElement.querySelector(`#${id}`)?.scrollIntoView({ behavior: calm() ? 'auto' : 'smooth', block: 'start' });
  }
}
