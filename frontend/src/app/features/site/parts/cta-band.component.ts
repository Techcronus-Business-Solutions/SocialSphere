import { Component, input } from '@angular/core';
import { OrbComponent } from './orb.component';
import { SignupComponent } from './signup.component';
import { RevealDirective } from '../site.directives';

/** The closing call to action at the bottom of a page: a promise, the email field and the sphere. */
@Component({
  selector: 's-cta-band',
  imports: [SignupComponent, OrbComponent, RevealDirective],
  template: `
    <section class="band s-wide" aria-labelledby="cta-title" sReveal="pop">
      <div class="copy">
        <h2 class="s-h2" id="cta-title">{{ title() }}</h2>
        <p class="s-lead">{{ text() }}</p>
        <s-signup label="Create my free account" />
        <p class="fine">Free plan, no card needed. Posting to your own accounts comes with the Enterprise and Organization plans.</p>
      </div>
      <s-orb size="min(24rem, 62vw)" />
    </section>
  `,
  styles: `
    :host { display: block; }
    .band { position: relative; display: grid; gap: 2.5rem; align-items: center; padding: clamp(2rem, 5vw, 5rem); border: 1px solid var(--line-2); border-radius: clamp(1.6rem, 3vw, 3rem); overflow: hidden;
      background: radial-gradient(80% 120% at 100% 0%, rgba(239, 7, 105, 0.32), transparent 60%), radial-gradient(70% 100% at 0% 100%, rgba(107, 5, 228, 0.45), transparent 60%), rgba(255, 255, 255, 0.04); }
    .copy { display: grid; gap: 1.4rem; justify-items: start; position: relative; z-index: 1; }
    .fine { font-size: 0.92rem; color: var(--faint); max-width: 34rem; }
    @media (min-width: 64rem) { .band { grid-template-columns: 1.4fr 1fr; } }
  `,
})
export class CtaBandComponent {
  readonly title = input('Your next post is one idea away.');
  readonly text = input('Make a free account, say what you are promoting and see your first draft for Facebook and Instagram in a minute.');
}
