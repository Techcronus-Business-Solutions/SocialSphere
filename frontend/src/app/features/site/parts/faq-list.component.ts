import { Component, input, signal } from '@angular/core';
import { Qa } from '../site.data';
import { RippleDirective, SpotlightDirective } from '../site.directives';

let next = 0;

/** Questions that open smoothly, one at a time. */
@Component({
  selector: 's-faq',
  imports: [SpotlightDirective, RippleDirective],
  template: `
    <div class="list">
      @for (item of items(); track item.q; let i = $index) {
        <section class="item" sSpotlight [class.open]="openAt() === i">
          <h3>
            <button type="button" sRipple [attr.aria-expanded]="openAt() === i" [attr.aria-controls]="uid + '-' + i" [id]="uid + '-b' + i" (click)="toggle(i)">
              <span>{{ item.q }}</span>
              <i class="plus" aria-hidden="true"></i>
            </button>
          </h3>
          <div class="panel" [id]="uid + '-' + i" role="region" [attr.aria-labelledby]="uid + '-b' + i">
            <div class="inner"><p>{{ item.a }}</p></div>
          </div>
        </section>
      }
    </div>
  `,
  styles: `
    :host { display: block; }
    .list { display: grid; gap: 0.75rem; }
    .item { border: 1px solid var(--line); border-radius: 1.3rem; background: rgba(255, 255, 255, 0.04); transition: background 0.3s, border-color 0.3s; }
    .item.open { background: rgba(255, 255, 255, 0.08); border-color: var(--line-2); }
    h3 { margin: 0; font-size: inherit; }
    button { all: unset; box-sizing: border-box; display: flex; width: 100%; align-items: center; justify-content: space-between; gap: 1.5rem; padding: 1.3rem 1.6rem; cursor: pointer; font-size: clamp(1.05rem, 1rem + 0.3vw, 1.35rem); font-weight: 620; line-height: 1.3; }
    button:focus-visible { outline: 2px solid #fff; outline-offset: -4px; border-radius: 1.3rem; }
    .plus { position: relative; flex: none; width: 2rem; height: 2rem; border-radius: 50%; background: rgba(255, 255, 255, 0.1); transition: background 0.3s, transform 0.45s var(--ease); }
    .plus::before, .plus::after { content: ''; position: absolute; left: 50%; top: 50%; width: 0.8rem; height: 2px; border-radius: 2px; background: #fff; transform: translate(-50%, -50%); transition: transform 0.45s var(--ease); }
    .plus::after { transform: translate(-50%, -50%) rotate(90deg); }
    .open .plus { background: var(--grad-ui); transform: rotate(180deg); }
    .open .plus::after { transform: translate(-50%, -50%) rotate(0deg); }
    .panel { display: grid; grid-template-rows: 0fr; transition: grid-template-rows 0.5s var(--ease); }
    .open .panel { grid-template-rows: 1fr; }
    .inner { overflow: hidden; }
    p { margin: 0; padding: 0 1.6rem 1.5rem; max-width: 46rem; color: var(--muted); line-height: 1.6; }
  `,
})
export class FaqListComponent {
  protected readonly uid = `faq-${next++}`;
  readonly items = input.required<Qa[]>();
  readonly firstOpen = input(false);
  protected readonly manual = signal<number | null | undefined>(undefined);
  protected openAt(): number | null {
    const m = this.manual();
    return m === undefined ? (this.firstOpen() ? 0 : null) : m;
  }
  protected toggle(i: number): void {
    this.manual.set(this.openAt() === i ? null : i);
  }
}
