import { Component, OnInit, computed, effect, inject, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators, AbstractControl } from '@angular/forms';
import { HttpErrorResponse } from '@angular/common/http';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { environment } from '../../../environments/environment';
import { ApiService, errorMessage } from '../../core/api.service';
import { AuthService } from '../../core/auth.service';
import { AuthOptions, Plan, PlanTier } from '../../core/models';
import { PlanStateService, RIGHTS, Right, fmt, priceLabel } from '../../core/plan-state.service';
import { SignupSeedService } from '../../core/signup-seed.service';
import { ToastService } from '../../core/toast.service';
import { zoneOptions } from '../../core/time-zones';

type TextField = 'displayName' | 'email' | 'organizationName' | 'password' | 'timeZone';
const TEXT_FIELDS: TextField[] = ['displayName', 'email', 'organizationName', 'password', 'timeZone'];

/** A password needs a letter and a number (the server also rejects very common ones and explains why). */
const letterAndNumber = (c: AbstractControl) => {
  const v = String(c.value ?? '');
  return /[A-Za-z]/.test(v) && /\d/.test(v) ? null : { letterAndNumber: true };
};

/** "Create your account": pick one of three plans (each with a price and its own rights), then sign up. */
@Component({
  selector: 'app-register-page',
  imports: [ReactiveFormsModule, RouterLink, MatButtonModule, MatFormFieldModule, MatIconModule, MatInputModule, MatProgressSpinnerModule],
  templateUrl: './register.page.html',
  styleUrl: './register.page.scss',
})
export class RegisterPage implements OnInit {
  private readonly auth = inject(AuthService);
  private readonly api = inject(ApiService);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  private readonly fb = inject(NonNullableFormBuilder);
  private readonly toast = inject(ToastService);
  private readonly seed = inject(SignupSeedService);
  protected readonly plans = inject(PlanStateService);

  protected readonly appName = environment.appName;
  protected readonly options = signal<AuthOptions | null>(null);
  protected readonly busy = signal(false);
  protected readonly error = this.toast.slot('error');
  protected readonly showPassword = signal(false);
  protected readonly rights = RIGHTS;
  protected readonly fmt = fmt;
  protected readonly priceLabel = priceLabel;

  private readonly browserZone = (() => {
    try { return Intl.DateTimeFormat().resolvedOptions().timeZone || 'UTC'; } catch { return 'UTC'; }
  })();
  protected readonly zones = zoneOptions(this.browserZone);

  protected readonly form = this.fb.group({
    plan: this.fb.control<PlanTier>('Demo'),
    displayName: ['', [Validators.required, Validators.minLength(2), Validators.maxLength(100)]],
    email: ['', [Validators.required, Validators.email, Validators.maxLength(254)]],
    organizationName: ['', [Validators.maxLength(120)]],
    password: ['', [Validators.required, Validators.minLength(8), Validators.maxLength(128), letterAndNumber]],
    timeZone: [this.browserZone, Validators.required],
    acknowledgeSimulatedBilling: [false],
    startWithSampleContent: [false],
  });

  private readonly tier = signal<PlanTier>('Demo');
  protected readonly selected = computed<Plan | null>(() => this.plans.catalog()?.find((p) => p.tier === this.tier()) ?? null);
  protected readonly paid = computed(() => this.tier() !== 'Demo');
  protected readonly submitLabel = computed(() => {
    const p = this.selected();
    if (!p) return 'Create account';
    return p.priceMonthlyUsd === 0 ? `Create my ${p.name} account` : `Start ${p.name} · $${p.priceMonthlyUsd}/month (not charged yet)`;
  });

  constructor() {
    // Business name is optional on Demo and required on the paid plans; the billing confirmation only exists on paid plans.
    effect(() => {
      const paid = this.paid();
      const org = this.form.controls.organizationName;
      const ack = this.form.controls.acknowledgeSimulatedBilling;
      org.setValidators(paid ? [Validators.required, Validators.minLength(2), Validators.maxLength(120)] : [Validators.maxLength(120)]);
      ack.setValidators(paid ? [Validators.requiredTrue] : []);
      if (!paid) ack.setValue(false);
      org.updateValueAndValidity({ emitEvent: false });
      ack.updateValueAndValidity({ emitEvent: false });
    });
  }

  ngOnInit(): void {
    this.plans.load();
    // The public site's "Start free" box hands over the email (and the business name tried in the demo) so it isn't typed twice.
    const carried = this.seed.take();
    if (carried.email) this.form.controls.email.setValue(carried.email);
    if (carried.business) this.form.controls.organizationName.setValue(carried.business);
    this.api.authOptions().subscribe({ next: (o) => this.options.set(o), error: () => this.options.set(null) });

    // /register?plan=Enterprise opens with that plan chosen.
    const asked = this.route.snapshot.queryParamMap.get('plan')?.toLowerCase();
    const match = (['Demo', 'Enterprise', 'Organization'] as PlanTier[]).find((t) => t.toLowerCase() === asked);
    if (match) this.choose(match);
    this.form.controls.plan.valueChanges.subscribe((t) => this.tier.set(t));
  }

  protected choose(tier: PlanTier): void {
    this.form.controls.plan.setValue(tier);
    this.tier.set(tier);
  }

  protected rightText(r: Right, p: Plan): string {
    return r.text(p.limits);
  }

  protected rightOn(r: Right, p: Plan): boolean {
    return r.on(p.limits);
  }

  /** The text for a field's error, from the form rules or from what the server said. */
  protected fieldError(name: TextField): string | null {
    const c = this.form.controls[name];
    if (!c.touched && !c.errors?.['server']) return null;
    const e = c.errors;
    if (!e) return null;
    if (e['server']) return e['server'] as string;
    switch (name) {
      case 'displayName': return 'Enter your name (at least 2 characters).';
      case 'email': return 'Enter a valid email address.';
      case 'organizationName': return this.paid() ? `Tell us which business or organization this ${this.tier()} account is for.` : 'That name is too long.';
      case 'password':
        return e['minlength'] ? 'Use at least 8 characters.' : e['maxlength'] ? 'Use at most 128 characters.' : e['letterAndNumber'] ? 'Include at least one letter and one number.' : 'Choose a password.';
      default: return 'Choose your time zone.';
    }
  }

  protected submit(): void {
    this.error.set(null);
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }
    const v = this.form.getRawValue();
    this.busy.set(true);
    this.auth
      .register({
        displayName: v.displayName.trim(),
        email: v.email.trim(),
        organizationName: v.organizationName.trim() || null,
        password: v.password,
        timeZone: v.timeZone,
        plan: v.plan,
        acknowledgeSimulatedBilling: v.plan !== 'Demo' && v.acknowledgeSimulatedBilling,
        startWithSampleContent: v.startWithSampleContent,
      })
      .subscribe({
        next: () => {
          this.busy.set(false);
          void this.router.navigate(['/dashboard'], { queryParams: { welcome: '1' } });
        },
        error: (e) => this.fail(e),
      });
  }

  private fail(e: unknown): void {
    this.busy.set(false);
    const body = e instanceof HttpErrorResponse ? e.error : null;
    const leftover: string[] = [];

    if (body?.errors && typeof body.errors === 'object') {
      // The server names the fields it didn't like (as "password" or "Password"): show each one under its field.
      for (const [key, messages] of Object.entries(body.errors as Record<string, string[]>)) {
        const field = TEXT_FIELDS.find((f) => f.toLowerCase() === key.toLowerCase());
        if (field) {
          this.form.controls[field].setErrors({ server: messages.join(' ') });
          this.form.controls[field].markAsTouched();
        } else {
          leftover.push(...messages);
        }
      }
      this.error.set(leftover.length ? leftover.join(' ') : 'Please fix the highlighted fields.');
      return;
    }
    if (e instanceof HttpErrorResponse && e.status === 409) {
      this.form.controls.email.setErrors({ server: 'An account with that email already exists.' });
      this.form.controls.email.markAsTouched();
    }
    this.error.set(errorMessage(e));
  }
}
