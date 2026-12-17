import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { environment } from '../../../environments/environment';
import { ApiService, errorMessage } from '../../core/api.service';
import { AuthService } from '../../core/auth.service';
import { HealthService } from '../../core/health.service';
import { AuthOptions } from '../../core/models';
import { ToastService } from '../../core/toast.service';

type Busy = 'password' | 'demo' | null;

/** Branded sign-in with a one-click demo account. */
@Component({
  selector: 'app-login-page',
  imports: [ReactiveFormsModule, RouterLink, MatButtonModule, MatFormFieldModule, MatIconModule, MatInputModule, MatProgressSpinnerModule],
  templateUrl: './login.page.html',
  styleUrl: './login.page.scss',
})
export class LoginPage implements OnInit {
  private readonly auth = inject(AuthService);
  private readonly api = inject(ApiService);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  private readonly fb = inject(NonNullableFormBuilder);
  private readonly toast = inject(ToastService);
  protected readonly health = inject(HealthService);

  protected readonly appName = environment.appName;
  protected readonly options = signal<AuthOptions | null>(null);
  protected readonly busy = signal<Busy>(null);
  protected readonly error = this.toast.slot('error');
  protected readonly showPassword = signal(false);

  protected readonly form = this.fb.group({
    email: ['', [Validators.required, Validators.email]],
    password: ['', Validators.required],
  });

  /** Why the user is here: an expired or rejected login, or a deliberate sign-out. */
  protected readonly notice = computed(() => {
    switch (this.route.snapshot.queryParamMap.get('reason')) {
      case 'expired':
        return { tone: 'warn', text: 'Your session expired, so you’ve been signed out. Sign in again to carry on.' };
      case 'invalid':
        return { tone: 'warn', text: 'Your sign-in is no longer valid (for example after a database reset). Please sign in again.' };
      case 'signed-out':
        return { tone: 'info', text: 'You’ve been signed out.' };
      default:
        return null;
    }
  });

  ngOnInit(): void {
    this.health.check();
    this.api.authOptions().subscribe({
      next: (o) => {
        this.options.set(o);
        if (o.demoEmail && !this.form.controls.email.value) this.form.controls.email.setValue(o.demoEmail);
      },
      error: () => this.options.set(null),
    });
  }

  protected submit(): void {
    this.error.set(null);
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }
    const { email, password } = this.form.getRawValue();
    this.busy.set('password');
    this.auth.login(email.trim(), password).subscribe({
      next: () => this.done(),
      error: (e) => this.fail(e),
    });
  }

  protected useDemo(): void {
    this.error.set(null);
    this.busy.set('demo');
    this.auth.demoLogin().subscribe({
      next: () => this.done(),
      error: (e) => this.fail(e),
    });
  }

  protected retry(): void {
    this.health.check();
  }

  private done(): void {
    this.busy.set(null);
    const returnUrl = this.route.snapshot.queryParamMap.get('returnUrl');
    // Only follow in-app paths, never an address someone put in the link.
    void this.router.navigateByUrl(returnUrl && returnUrl.startsWith('/') && !returnUrl.startsWith('//') ? returnUrl : '/dashboard');
  }

  private fail(e: unknown): void {
    this.busy.set(null);
    this.error.set(errorMessage(e));
    this.health.check();
  }
}
