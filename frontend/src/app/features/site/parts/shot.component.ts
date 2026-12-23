import { Component, computed, input } from '@angular/core';
import { SHOTS, Shot } from '../site.data';
import { TiltDirective } from '../site.directives';

/**
 * A real screenshot of the app, in a window frame that leans towards the pointer. The same picture can be cropped
 * and zoomed to the part that matters (fx and fy are where to look, as percentages; zoom is how close).
 */
@Component({
  selector: 's-shot',
  imports: [TiltDirective],
  template: `
    <figure class="shot" [class.framed]="framed()" [sTilt]="tilt()" [style.--z]="zoom()" [style.--fx]="fx() + '%'" [style.--fy]="fy() + '%'">
      @if (framed()) {
        <div class="bar" aria-hidden="true"><i></i><i></i><i></i></div>
      }
      <div class="view" [style.aspect-ratio]="aspect()">
        <img
          [src]="path(1440)"
          [attr.srcset]="path(1440) + ' 1440w, ' + path(2880) + ' 2880w'"
          [attr.sizes]="sizes()"
          [alt]="decorative() ? '' : shot().alt"
          [attr.width]="shot().w"
          [attr.height]="shot().h"
          [attr.loading]="eager() ? 'eager' : 'lazy'"
          [attr.fetchpriority]="eager() ? 'high' : null"
          decoding="async"
        />
      </div>
    </figure>
  `,
  styles: `
    :host { display: block; }
    .shot { position: relative; margin: 0; border-radius: 1.1rem; overflow: hidden; background: #f7f6fb; box-shadow: 0 0 0 1px rgba(255, 255, 255, 0.16), 0 2.4rem 6rem -1.6rem rgba(0, 0, 0, 0.7), 0 3rem 9rem -3rem rgba(107, 5, 228, 0.55); }
    .bar { display: flex; gap: 0.4rem; align-items: center; height: 1.9rem; padding-inline: 0.85rem; background: #150b2e; }
    .bar i { width: 0.6rem; height: 0.6rem; border-radius: 50%; background: rgba(255, 255, 255, 0.26); }
    .bar i:first-child { background: #ef0769; }
    .bar i:nth-child(2) { background: #fc9314; }
    .view { overflow: hidden; background: #f7f6fb; }
    img { width: 100%; height: 100%; object-fit: cover; object-position: var(--fx, 0%) var(--fy, 0%); transform: scale(var(--z, 1)); transform-origin: var(--fx, 0%) var(--fy, 0%); transition: transform 0.9s var(--ease, ease); }
    .shot:hover img { transform: scale(calc(var(--z, 1) * 1.025)); }
  `,
})
export class ShotComponent {
  readonly name = input.required<string>();
  readonly framed = input(true);
  readonly tilt = input<number | string>(4);
  readonly fx = input(0);
  readonly fy = input(0);
  readonly zoom = input(1);
  /** Shape of the visible window, like "16 / 10". The picture's own shape when left empty. */
  readonly ratio = input('');
  readonly eager = input(false);
  readonly decorative = input(false);
  readonly sizes = input('(min-width: 64rem) 60vw, 100vw');

  protected readonly shot = computed<Shot>(() => SHOTS[this.name()]);
  protected readonly aspect = computed(() => this.ratio() || `${this.shot().w} / ${this.shot().h}`);

  protected path(width: 1440 | 2880): string {
    return `site/${this.shot().name}-${width}.webp`;
  }
}
