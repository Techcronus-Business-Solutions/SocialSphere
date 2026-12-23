import { Component, computed, inject, input, signal } from '@angular/core';
import { Router } from '@angular/router';
import { SignupSeedService } from '../../../core/signup-seed.service';
import { MagneticDirective, RippleDirective } from '../site.directives';

let next = 0;

/**
 * "Enter your email, then start". The email and business name are passed to the sign-up page in memory (never in the
 * address), so the visitor lands there with the first field already done. Leaving the email empty is fine.
 */
@Component({
  selector: 's-signup',
  imports: [RippleDirective, MagneticDirective],
  template: `
    <form class="su" (submit)="go($event)" novalidate>
      <label class="s-sr" [for]="id">Your email address</label>
      <div class="field" [class.bad]="!!error()">
        <i class="material-symbols-outlined s-i" aria-hidden="true">mail</i>
        <input
          [id]="id"
          type="email"
          name="email"
          inputmode="email"
          autocomplete="email"
          spellcheck="false"
          placeholder="you@yourbusiness.com"
          [value]="email()"
          (input)="onInput($event)"
          [attr.aria-invalid]="error() ? 'true' : null"
          [attr.aria-describedby]="error() ? id + '-err' : null"
        />
        <button class="s-btn s-btn-primary s-btn-lg" type="submit" sRipple sMagnetic>{{ label() }}</button>
      </div>
      @if (error()) {
        <p class="err" [id]="id + '-err'" role="alert">That doesn’t look like an email address. Check it, or leave it empty and carry on.</p>
      }
    </form>
  `,
  styles: `
    :host { display: block; }
    .field { display: flex; align-items: center; gap: 0.6rem; padding: 0.4rem 0.4rem 0.4rem 1.1rem; max-width: 36rem; border: 1px solid var(--line-2); border-radius: 999px; background: rgba(255, 255, 255, 0.07); backdrop-filter: blur(12px); transition: border-color 0.25s, box-shadow 0.3s, background 0.25s; }
    .field:focus-within { border-color: #fff; background: rgba(255, 255, 255, 0.11); box-shadow: 0 0 0 5px rgba(139, 61, 255, 0.45); }
    .field.bad { border-color: #ff6b9a; }
    .field .s-i { color: var(--muted); }
    input { flex: 1; min-width: 0; padding: 0.7rem 0.2rem; border: 0; outline: 0; background: transparent; color: #fff; font-size: 1.05rem; }
    input::placeholder { color: #a99bcb; }
    .err { margin-top: 0.6rem; padding-left: 1.1rem; font-size: 0.92rem; color: #ffb3cd; }
    @media (max-width: 34rem) {
      .field { flex-direction: column; align-items: stretch; border-radius: 1.4rem; padding: 0.4rem; gap: 0.2rem; }
      .field .s-i { display: none; }
      input { padding: 0.8rem 0.9rem; }
    }
  `,
})
export class SignupComponent {
  private readonly router = inject(Router);
  private readonly seed = inject(SignupSeedService);
  protected readonly id = `su-${next++}`;

  readonly label = input('Start free');
  /** A business name to carry over to the sign-up page (the hero demo passes the one the visitor tried). */
  readonly business = input('');

  protected readonly email = signal('');
  protected readonly error = signal(false);
  protected readonly valid = computed(() => /^[^\s@]+@[^\s@]+\.[^\s@]{2,}$/.test(this.email().trim()));

  protected onInput(e: Event): void {
    this.email.set((e.target as HTMLInputElement).value);
    this.error.set(false);
  }

  protected go(e: Event): void {
    e.preventDefault();
    if (this.email().trim() && !this.valid()) {
      this.error.set(true);
      return;
    }
    this.seed.put(this.valid() ? this.email() : '', this.business());
    void this.router.navigateByUrl('/register');
  }
}
