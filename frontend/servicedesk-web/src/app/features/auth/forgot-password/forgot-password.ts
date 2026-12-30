import { Component, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatCardModule } from '@angular/material/card';
import { RouterLink } from '@angular/router';
import { AuthService } from '../../../core/auth/auth.service';
import { ProblemDetails, parseProblemDetails } from '../../../core/auth/problem-details';
import { AuthShell } from '../auth-shell/auth-shell';

const GENERIC_CONFIRMATION =
  'If an account exists for that email, password reset instructions have been sent.';

@Component({
  selector: 'app-forgot-password',
  imports: [ReactiveFormsModule, MatCardModule, RouterLink, AuthShell],
  templateUrl: './forgot-password.html',
})
export class ForgotPassword {
  private readonly auth = inject(AuthService);
  private readonly formBuilder = inject(FormBuilder);

  readonly form = this.formBuilder.nonNullable.group({
    email: ['', [Validators.required, Validators.email]],
  });
  readonly isSubmitting = signal(false);
  readonly problem = signal<ProblemDetails | null>(null);
  readonly confirmation = signal<string | null>(null);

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
    const email = this.form.controls.email.getRawValue().trim();

    this.auth.forgotPassword({ email }).subscribe({
      next: (response) => {
        this.isSubmitting.set(false);
        this.confirmation.set(response.message.trim() || GENERIC_CONFIRMATION);
      },
      error: (error: unknown) => {
        this.isSubmitting.set(false);
        this.problem.set(parseProblemDetails(error));
      },
    });
  }
}
