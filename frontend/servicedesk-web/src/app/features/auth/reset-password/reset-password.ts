import { Component, computed, inject, input, signal } from '@angular/core';
import {
  AbstractControl,
  FormBuilder,
  ReactiveFormsModule,
  ValidationErrors,
  Validators,
} from '@angular/forms';
import { MatCardModule } from '@angular/material/card';
import { RouterLink } from '@angular/router';
import { AuthService } from '../../../core/auth/auth.service';
import { ProblemDetails, parseProblemDetails } from '../../../core/auth/problem-details';
import { AuthShell } from '../auth-shell/auth-shell';

const PASSWORD_PATTERN = /^(?=.*[a-z])(?=.*[A-Z])(?=.*\d)(?=.*[^A-Za-z0-9]).+$/;

function passwordsMatch(group: AbstractControl): ValidationErrors | null {
  const newPassword = group.get('newPassword')?.value as string | undefined;
  const confirmPassword = group.get('confirmPassword')?.value as string | undefined;
  return newPassword === confirmPassword ? null : { passwordMismatch: true };
}

@Component({
  selector: 'app-reset-password',
  imports: [ReactiveFormsModule, MatCardModule, RouterLink, AuthShell],
  templateUrl: './reset-password.html',
})
export class ResetPassword {
  private readonly auth = inject(AuthService);
  private readonly formBuilder = inject(FormBuilder);

  readonly userId = input<string>('');
  readonly token = input<string>('');
  readonly hasValidLink = computed(
    () => this.userId().trim().length > 0 && this.token().trim().length > 0,
  );
  readonly form = this.formBuilder.nonNullable.group(
    {
      newPassword: [
        '',
        [Validators.required, Validators.minLength(12), Validators.pattern(PASSWORD_PATTERN)],
      ],
      confirmPassword: ['', [Validators.required]],
    },
    { validators: passwordsMatch },
  );
  readonly isSubmitting = signal(false);
  readonly completed = signal(false);
  readonly problem = signal<ProblemDetails | null>(null);

  newPasswordError(): string | null {
    const control = this.form.controls.newPassword;
    if (control.touched && control.invalid) {
      if (control.hasError('required')) {
        return 'Enter a new password.';
      }
      if (control.hasError('minlength')) {
        return 'Use at least 12 characters.';
      }
      if (control.hasError('pattern')) {
        return 'Include uppercase, lowercase, a number and a symbol.';
      }
      return 'Check the new password.';
    }

    return this.problem()?.errors['newPassword']?.[0] ?? null;
  }

  confirmPasswordError(): string | null {
    const control = this.form.controls.confirmPassword;
    if (!control.touched) {
      return null;
    }
    if (control.hasError('required')) {
      return 'Confirm your new password.';
    }
    if (this.form.hasError('passwordMismatch')) {
      return 'The passwords do not match.';
    }
    return null;
  }

  invalidTokenProblem(): ProblemDetails | null {
    const error = this.problem();
    return error?.code === 'AUTH_INVALID_RESET_TOKEN' ? error : null;
  }

  submit(): void {
    if (!this.hasValidLink() || this.isSubmitting()) {
      return;
    }

    this.problem.set(null);
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }

    this.isSubmitting.set(true);
    const newPassword = this.form.controls.newPassword.getRawValue();

    this.auth
      .resetPassword({
        userId: this.userId().trim(),
        token: this.token().trim(),
        newPassword,
      })
      .subscribe({
        next: () => {
          this.isSubmitting.set(false);
          this.completed.set(true);
        },
        error: (error: unknown) => {
          this.isSubmitting.set(false);
          this.problem.set(parseProblemDetails(error));
        },
      });
  }
}
