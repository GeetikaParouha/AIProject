import { Component, inject, input, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatCardModule } from '@angular/material/card';
import { Router, RouterLink } from '@angular/router';
import { AuthService } from '../../../core/auth/auth.service';
import { ProblemDetails, parseProblemDetails } from '../../../core/auth/problem-details';
import { AuthShell } from '../auth-shell/auth-shell';

@Component({
  selector: 'app-login',
  imports: [ReactiveFormsModule, MatCardModule, RouterLink, AuthShell],
  templateUrl: './login.html',
})
export class Login {
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  private readonly formBuilder = inject(FormBuilder);

  readonly returnUrl = input<string>('');
  readonly form = this.formBuilder.nonNullable.group({
    email: ['', [Validators.required, Validators.email]],
    password: ['', [Validators.required]],
  });
  readonly isSubmitting = signal(false);
  readonly showPassword = signal(false);
  readonly problem = signal<ProblemDetails | null>(null);

  togglePassword(): void {
    this.showPassword.update((visible) => !visible);
  }

  emailError(): string | null {
    const control = this.form.controls.email;
    if (control.touched && control.invalid) {
      if (control.hasError('required')) {
        return 'Enter your email address.';
      }
      if (control.hasError('email')) {
        return 'Enter a valid email address.';
      }
      return 'Check your email address.';
    }

    return this.problem()?.errors['email']?.[0] ?? null;
  }

  passwordError(): string | null {
    const control = this.form.controls.password;
    if (control.touched && control.invalid) {
      if (control.hasError('required')) {
        return 'Enter your password.';
      }
      return 'Check your password.';
    }

    return this.problem()?.errors['password']?.[0] ?? null;
  }

  submit(): void {
    if (this.isSubmitting()) {
      return;
    }

    this.problem.set(null);
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }

    this.isSubmitting.set(true);
    const { email, password } = this.form.getRawValue();

    this.auth.login({ email: email.trim(), password }).subscribe({
      next: () => {
        this.isSubmitting.set(false);
        void this.router.navigateByUrl(this.destinationAfterLogin());
      },
      error: (error: unknown) => {
        this.isSubmitting.set(false);
        this.problem.set(parseProblemDetails(error));
      },
    });
  }

  private destinationAfterLogin(): string {
    const candidate = this.returnUrl().trim();
    const isSafeInternalPath =
      candidate.startsWith('/') && !candidate.startsWith('//') && !candidate.startsWith('/auth/');
    return isSafeInternalPath ? candidate : '/workspace';
  }
}
