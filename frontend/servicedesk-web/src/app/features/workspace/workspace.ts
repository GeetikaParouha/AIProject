import { Component, OnInit, inject, signal } from '@angular/core';
import { MatCardModule } from '@angular/material/card';
import { Router } from '@angular/router';
import { AuthService } from '../../core/auth/auth.service';
import { ProblemDetails, parseProblemDetails } from '../../core/auth/problem-details';

@Component({
  selector: 'app-workspace',
  imports: [MatCardModule],
  templateUrl: './workspace.html',
  styleUrl: './workspace.scss',
})
export class Workspace implements OnInit {
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);

  readonly user = this.auth.user;
  readonly isLoading = signal(true);
  readonly isLoggingOut = signal(false);
  readonly pageProblem = signal<ProblemDetails | null>(null);
  readonly actionProblem = signal<ProblemDetails | null>(null);

  ngOnInit(): void {
    this.loadProfile();
  }

  loadProfile(): void {
    this.isLoading.set(true);
    this.pageProblem.set(null);

    this.auth.loadCurrentUser().subscribe({
      next: () => {
        this.isLoading.set(false);
      },
      error: (error: unknown) => {
        this.isLoading.set(false);
        const problem = parseProblemDetails(error);
        this.pageProblem.set(problem);

        if (problem.status === 401) {
          this.auth.clearSession();
          void this.router.navigate(['/auth/login'], {
            queryParams: { returnUrl: '/workspace' },
          });
        }
      },
    });
  }

  logout(): void {
    if (this.isLoggingOut()) {
      return;
    }

    this.isLoggingOut.set(true);
    this.actionProblem.set(null);

    this.auth.logout().subscribe({
      next: () => {
        this.isLoggingOut.set(false);
        void this.router.navigate(['/auth/login']);
      },
      error: (error: unknown) => {
        this.isLoggingOut.set(false);
        this.actionProblem.set(parseProblemDetails(error));
      },
    });
  }
}
